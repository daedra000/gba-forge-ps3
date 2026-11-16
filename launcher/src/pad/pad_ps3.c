/*
pad_ps3.c: pad.h on PSL1GHT's libio pad.

One thread owns every ioPad call (the poller: pad_poll's caller, or the
thread pad_thread_start makes); everyone else reads copies made under a lock,
and rumble is a request the poller carries out.

ioPadGetData only has news when something changed (len 0 otherwise), so
the last report is kept. With pressure mode on, a DualShock 3's report is
24 halfwords: digital (2, 3), sticks (4-7), pressure (8-19), motion (20-23).
*/
#include <string.h>
#include <unistd.h>
#include <ppu-types.h>
#include <io/pad.h>
#include <lv2/systime.h>
#include <sys/thread.h>
#include <sys/mutex.h>

#include "pad.h"

#ifndef PAD_LOG
// a game can define PAD_LOG(...) to its own log; quiet otherwise
extern void plat_log(const char *fmt, ...) __attribute__((weak));
#define PAD_LOG(...) do { if (plat_log) plat_log(__VA_ARGS__); } while (0)
#endif

#define INFO_EVERY_US	25000		// connections are checked this often
#define RUMBLE_EVERY_US	1000000		// a motor that's on is asked again (in case a request was lost)
#define MODE_RETRY_US	1000000		// pressure/motion not on yet: asked again this often
#define MODE_TRIES		5
#define DEAD_REPORTS	60			// reports with buttons held but every pressure 0: the mode isn't working

static const uint32_t press_bit[PAD_NUM_PRESS] = {
	PAD_RIGHT, PAD_LEFT, PAD_UP, PAD_DOWN, PAD_TRIANGLE, PAD_CIRCLE, PAD_CROSS, PAD_SQUARE,
	PAD_L1, PAD_R1, PAD_L2, PAD_R2,
};

static pad_state_t live[PAD_PORTS];		// the poller's own
static pad_state_t pub[PAD_PORTS];		// what pad_get copies (under the lock)
static sys_mutex_t lock;
static int lock_made, inited;
static uint64_t last_info;

// rumble requests, from any thread
static volatile int want_small[PAD_PORTS], want_large[PAD_PORTS], want_seq[PAD_PORTS];
static int done_seq[PAD_PORTS];
static uint64_t rumble_sent[PAD_PORTS];

// pressure and motion modes, per port
static int mode_tries[PAD_PORTS], press_seen[PAD_PORTS], press_zero_held[PAD_PORTS], press_dead[PAD_PORTS];
static uint64_t mode_asked[PAD_PORTS];

static volatile int thread_on, thread_stop, thread_done;
static unsigned thread_interval;

static void Lock(void) { if (lock_made) sysMutexLock(lock, 0); }
static void Unlock(void) { if (lock_made) sysMutexUnlock(lock); }

int pad_init(void)
{
	if (inited) return 1;
	sys_mutex_attr_t attr;
	sysMutexAttrInitialize(attr);
	if (sysMutexCreate(&lock, &attr) == 0) lock_made = 1;
	s32 r = ioPadInit(PAD_PORTS);
	PAD_LOG("pad: ioPadInit(%d) = 0x%08x", PAD_PORTS, (unsigned)r);
	if (r != 0) return 0;
	memset(live, 0, sizeof(live));
	memset(pub, 0, sizeof(pub));
	for (int p = 0; p < PAD_PORTS; p++) {
		live[p].lx = live[p].ly = live[p].rx = live[p].ry = 128;
		// asked of every port up front too (a port's setting stays for the pad that connects to it)
		ioPadSetPortSetting(p, PAD_SETTINGS_PRESS_ON | PAD_SETTINGS_SENSOR_ON);
	}
	inited = 1;
	return 1;
}

// asks for pressure and motion on port p (both ways libpad offers); the return codes for the log
static void Ask_Modes(int p, s32 *rs, s32 *rp, s32 *rm)
{
	*rs = ioPadSetPortSetting(p, PAD_SETTINGS_PRESS_ON | PAD_SETTINGS_SENSOR_ON);
	*rp = ioPadSetPressMode(p, PAD_PRESS_MODE_ON);
	*rm = ioPadSetSensorMode(p, PAD_SENSOR_MODE_ON);
	mode_asked[p] = sysGetSystemTime();
	mode_tries[p]++;
}

// whether the system says the modes are on (either report will do)
static void Read_Modes(int p, const padInfo2 *info)
{
	pad_state_t *s = &live[p];
	s->press_mode = ioPadInfoPressMode(p) == PAD_PRESS_MODE_ON || (info->port_setting[p] & PAD_SETTINGS_PRESS_ON);
	s->sensor_mode = ioPadInfoSensorMode(p) == PAD_SENSOR_MODE_ON || (info->port_setting[p] & PAD_SETTINGS_SENSOR_ON);
}

static void Connected(int p, const padInfo2 *info)
{
	pad_state_t *s = &live[p];
	memset(s, 0, sizeof(*s));
	s->connected = 1;
	s->caps = info->device_capability[p] & 0x1f;
	s->type = (int)info->device_type[p];
	s->lx = s->ly = s->rx = s->ry = 128;
	for (int i = 0; i < 3; i++) s->accel[i] = 512;
	s->gyro = 512;
	s->connected_us = sysGetSystemTime();
	s32 rs, rp, rm;
	mode_tries[p] = press_seen[p] = press_zero_held[p] = press_dead[p] = 0;
	Ask_Modes(p, &rs, &rp, &rm);		// (whatever the caps say: some pads under-report)
	ioPadClearBuf(p);
	padInfo2 again;
	if (ioPadGetInfo2(&again) == 0) info = &again;
	Read_Modes(p, info);
	want_small[p] = want_large[p] = 0;
	done_seq[p] = want_seq[p];
	PAD_LOG("pad %d: connected, type %d, caps 0x%02x (%s%s%s%s), setting 0x%08x, press mode 0x%08x, sensor mode 0x%08x; "
		"now: port setting 0x%x, pressure %s, motion %s",
		p + 1, s->type, (unsigned)s->caps,
		s->caps & PAD_CAP_PS3SPEC ? "ps3spec " : "", s->caps & PAD_CAP_PRESSURE ? "pressure " : "",
		s->caps & PAD_CAP_SENSORS ? "sensors " : "", s->caps & PAD_CAP_RUMBLE ? "rumble" : "",
		(unsigned)rs, (unsigned)rp, (unsigned)rm, (unsigned)info->port_setting[p],
		s->press_mode ? "on" : "OFF", s->sensor_mode ? "on" : "OFF");
}

// connected, but the system doesn't say the modes are on: ask again, now and then
static void Modes_Check(int p, const padInfo2 *info, uint64_t now)
{
	pad_state_t *s = &live[p];
	Read_Modes(p, info);
	if ((s->press_mode && s->sensor_mode) || mode_tries[p] >= MODE_TRIES || now - mode_asked[p] < MODE_RETRY_US) return;
	s32 rs, rp, rm;
	Ask_Modes(p, &rs, &rp, &rm);
	PAD_LOG("pad %d: pressure %s, motion %s: asked again (%d of %d): 0x%08x 0x%08x 0x%08x", p + 1,
		s->press_mode ? "on" : "off", s->sensor_mode ? "on" : "off", mode_tries[p], MODE_TRIES,
		(unsigned)rs, (unsigned)rp, (unsigned)rm);
}

static void Rumble_Send(int p, int small_on, int large)
{
	padActParam act;
	memset(&act, 0, sizeof(act));
	act.small_motor = small_on ? 1 : 0;
	act.large_motor = (u8)(large < 0 ? 0 : large > 255 ? 255 : large);
	u32 r = ioPadSetActDirect(p, &act);
	if (r != 0) PAD_LOG("pad %d: ioPadSetActDirect = 0x%08x", p + 1, r);
	live[p].motor_small = act.small_motor;
	live[p].motor_large = act.large_motor;
	rumble_sent[p] = sysGetSystemTime();
}

static void Read_Port(int p, uint64_t now)
{
	pad_state_t *s = &live[p];
	padData d;
	if (ioPadGetData(p, &d) != 0 || d.len < 4) return;		// (the buttons are halfwords 2 and 3)
	if (!s->packets) PAD_LOG("pad %d: first report, %d halfwords", p + 1, (int)d.len);
	s->packets++;
	s->last_change_us = now;
	uint32_t b = ((uint32_t)(d.button[2] & 0xff) << 8) | (d.button[3] & 0xff);
	uint32_t down = b & ~s->buttons;
	if (down) {
		for (int i = 0; i < PAD_NUM_BUTTONS; i++)
			if (down & (1u << i)) { s->presses[i]++; s->total_presses++; }
	}
	s->buttons = b;
	if (d.len >= 8) {
		s->rx = d.button[4] & 0xff;
		s->ry = d.button[5] & 0xff;
		s->lx = d.button[6] & 0xff;
		s->ly = d.button[7] & 0xff;
	} else {		// (a short report, a BD remote's: no sticks, centred, not pushed)
		s->lx = s->ly = s->rx = s->ry = 128;
	}
	// pressure: from the pad when the mode's on and the report carries it. A pad that says it's on
	// but sends 0 for every button held, report after report, isn't measuring: on/off it is
	int carried = s->press_mode && d.len >= 20 && !press_dead[p];
	if (carried && !press_seen[p]) {
		int held = 0, any = 0;
		for (int i = 0; i < PAD_NUM_PRESS; i++)
			if (b & press_bit[i]) { held = 1; if (d.button[8 + i] & 0xff) any = 1; }
		if (any) press_seen[p] = 1;
		else if (held && ++press_zero_held[p] >= DEAD_REPORTS) {
			press_dead[p] = 1;
			carried = 0;
			PAD_LOG("pad %d: pressure mode on but every value stays 0 while held: showing on/off", p + 1);
		}
	}
	s->press_live = carried;
	for (int i = 0; i < PAD_NUM_PRESS; i++) {
		if (s->press_live) s->press[i] = d.button[8 + i] & 0xff;
		else s->press[i] = (b & press_bit[i]) ? 255 : 0;
	}
	s->sensors_live = s->sensor_mode && d.len >= 24;
	if (s->sensors_live) {
		for (int i = 0; i < 3; i++) s->accel[i] = d.button[20 + i] & 0x3ff;
		s->gyro = d.button[23] & 0x3ff;
	}
}

static void Poll(void)
{
	if (!inited) return;
	uint64_t now = sysGetSystemTime();
	if (now - last_info >= INFO_EVERY_US || !last_info) {
		padInfo2 info;
		last_info = now;
		if (ioPadGetInfo2(&info) == 0) {
			for (int p = 0; p < PAD_PORTS; p++) {
				int on = info.port_status[p] & 1;
				if (on && !live[p].connected) Connected(p, &info);
				else if (on) Modes_Check(p, &info, now);
				else if (!on && live[p].connected) {
					PAD_LOG("pad %d: disconnected (%u presses, %u reports)", p + 1, live[p].total_presses, live[p].packets);
					memset(&live[p], 0, sizeof(live[p]));
					live[p].lx = live[p].ly = live[p].rx = live[p].ry = 128;
				}
			}
		}
	}
	for (int p = 0; p < PAD_PORTS; p++) {
		if (!live[p].connected) continue;
		Read_Port(p, now);
		int seq = want_seq[p];
		int ws = want_small[p], wl = want_large[p];
		if (seq != done_seq[p]) {
			done_seq[p] = seq;
			if (live[p].caps & PAD_CAP_RUMBLE) Rumble_Send(p, ws, wl);
		} else if ((live[p].motor_small || live[p].motor_large) && now - rumble_sent[p] > RUMBLE_EVERY_US)
			Rumble_Send(p, live[p].motor_small, live[p].motor_large);
	}
	Lock();
	memcpy(pub, live, sizeof(pub));
	Unlock();
}

void pad_forget(void)
{
	Lock();
	for (int p = 0; p < PAD_PORTS; p++) {
		pad_state_t *s = &live[p];
		s->buttons = 0;
		s->lx = s->ly = s->rx = s->ry = 128;
		memset(s->press, 0, sizeof(s->press));
		pub[p] = *s;
	}
	Unlock();
}

void pad_poll(void)
{
	if (!thread_on) Poll();
}

static void Thread_Main(void *arg)
{
	(void)arg;
	while (!thread_stop) {
		Poll();
		usleep(thread_interval);
	}
	thread_done = 1;
	sysThreadExit(0);
}

int pad_thread_start(unsigned interval_us, int prio)
{
	if (!inited || thread_on) return thread_on;
	sys_ppu_thread_t id;
	thread_interval = interval_us ? interval_us : 2000;
	thread_stop = thread_done = 0;
	thread_on = 1;
	s32 r = sysThreadCreate(&id, Thread_Main, NULL, prio, 64 * 1024, 0, (char *)"pad");
	if (r != 0) {
		PAD_LOG("pad: thread = 0x%08x: polling from the frame instead", (unsigned)r);
		thread_on = 0;
		return 0;
	}
	PAD_LOG("pad: polling every %u us on its own thread", thread_interval);
	return 1;
}

void pad_get(int port, pad_state_t *out)
{
	if (port < 0 || port >= PAD_PORTS) { memset(out, 0, sizeof(*out)); return; }
	Lock();
	*out = pub[port];
	Unlock();
}

int pad_connected_mask(void)
{
	int m = 0;
	Lock();
	for (int p = 0; p < PAD_PORTS; p++)
		if (pub[p].connected) m |= 1 << p;
	Unlock();
	return m;
}

uint32_t pad_buttons_any(void)
{
	uint32_t b = 0;
	Lock();
	for (int p = 0; p < PAD_PORTS; p++)
		if (pub[p].connected) b |= pub[p].buttons;
	Unlock();
	return b;
}

void pad_rumble(int port, int small_on, int large)
{
	if (port < 0 || port >= PAD_PORTS) return;
	want_small[port] = small_on;
	want_large[port] = large;
	__sync_synchronize();
	want_seq[port]++;
}

void pad_shutdown(void)
{
	if (!inited) return;
	if (thread_on) {
		thread_stop = 1;
		for (int i = 0; i < 200 && !thread_done; i++) usleep(1000);
		thread_on = 0;
	}
	for (int p = 0; p < PAD_PORTS; p++)
		if (live[p].connected && (live[p].motor_small || live[p].motor_large)) Rumble_Send(p, 0, 0);
	ioPadEnd();
	inited = 0;
	PAD_LOG("pad: ended");
}
