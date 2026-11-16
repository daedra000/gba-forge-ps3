/*
pad.h: PS3 controllers through PSL1GHT's libio pad (io/pad.h), every port.

Self-contained (no UI, no plat.h): copy src/pad/ into a game and link -lio.

  pad_init();                         once
  pad_poll();                         every frame (or pad_thread_start once, and it polls itself)
  pad_state_t s; pad_get(0, &s);      a copy of port 0, whole (safe from any thread)
  if (s.buttons & PAD_CROSS) ...

Pressure and motion are switched on for every pad as it connects, whatever
it says it can do, and asked again (a few times, a second apart) if the
system doesn't report them on (L2/R2 are only analog in pressure mode). Each pressure value is
always there: from the pad's sensor when it has one, else 0 or 255 from the
button's on/off (press_live says which).
*/
#ifndef PAD_H
#define PAD_H

#include <stdint.h>

#define PAD_PORTS		7

// the digital buttons, as one 16-bit word (libpad's DIGITAL1 << 8 | DIGITAL2)
enum {
	PAD_L2 = 1 << 0, PAD_R2 = 1 << 1, PAD_L1 = 1 << 2, PAD_R1 = 1 << 3,
	PAD_TRIANGLE = 1 << 4, PAD_CIRCLE = 1 << 5, PAD_CROSS = 1 << 6, PAD_SQUARE = 1 << 7,
	PAD_SELECT = 1 << 8, PAD_L3 = 1 << 9, PAD_R3 = 1 << 10, PAD_START = 1 << 11,
	PAD_UP = 1 << 12, PAD_RIGHT = 1 << 13, PAD_DOWN = 1 << 14, PAD_LEFT = 1 << 15,
};
#define PAD_NUM_BUTTONS	16

// the pressure-sensitive buttons, in libpad's order
enum {
	PRESS_RIGHT, PRESS_LEFT, PRESS_UP, PRESS_DOWN,
	PRESS_TRIANGLE, PRESS_CIRCLE, PRESS_CROSS, PRESS_SQUARE,
	PRESS_L1, PRESS_R1, PRESS_L2, PRESS_R2,
	PAD_NUM_PRESS
};

// what a pad can do (libpad's device_capability bits)
enum {
	PAD_CAP_PS3SPEC = 1 << 0, PAD_CAP_PRESSURE = 1 << 1, PAD_CAP_SENSORS = 1 << 2,
	PAD_CAP_HPS = 1 << 3, PAD_CAP_RUMBLE = 1 << 4,
};

typedef struct {
	int connected;
	uint32_t caps;				// PAD_CAP_*
	int type;					// 0 standard, 4 BD remote, 5 custom (LDD)
	int press_mode, sensor_mode;	// the system says the mode's on for this port
	int press_live;				// pressure mode is on and reporting (else press[] is 0/255 from the buttons)
	int sensors_live;			// motion mode is on and reporting
	uint32_t buttons;			// PAD_* held
	uint8_t lx, ly, rx, ry;		// sticks: 0 left/up .. 255 right/down, ~128 centre
	uint8_t press[PAD_NUM_PRESS];	// 0..255
	uint16_t accel[3];			// X, Y, Z: 0..1023, ~512 at rest (about 113 a g)
	uint16_t gyro;				// yaw rate: 0..1023, ~512 still
	uint32_t presses[PAD_NUM_BUTTONS];	// presses counted (every edge the poller saw) since it connected
	uint32_t total_presses;
	uint32_t packets;			// reports with news, since it connected
	uint64_t last_change_us;	// when the last report with news came
	uint64_t connected_us;		// when it connected
	int motor_small, motor_large;	// what it was last asked for
} pad_state_t;

int pad_init(void);					// 0 if libpad wouldn't start
void pad_poll(void);				// reads every port once (the thread does it, if started)
// what's held is let go of (the XMB took the pads: their reports stop, the last one would stay
// held until the next): released until a new report says otherwise
void pad_forget(void);
// polls by itself every interval_us (e.g. 2000) on a thread of its own: presses shorter
// than a frame are still counted. prio: PS3 style (0 highest; the main thread ~1000)
int pad_thread_start(unsigned interval_us, int prio);
void pad_get(int port, pad_state_t *out);
int pad_connected_mask(void);		// bit n: port n has a pad
uint32_t pad_buttons_any(void);		// held on any pad
// rumble: small on (1) or off (0); large 0 (off) .. 255. Kept until changed; off on disconnect
void pad_rumble(int port, int small_on, int large);
void pad_shutdown(void);			// motors off, thread stopped, libpad ended

// a stick value as -1..1 (128 centre)
static inline float pad_axis(uint8_t v) { return ((int)v - 128) / (v < 128 ? 128.0f : 127.0f); }

#endif
