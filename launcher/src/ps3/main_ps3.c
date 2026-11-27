/*
main_ps3.c: the launcher. Boots USRDIR/rom.gba straight into the game, no menus.

  USRDIR is where EBOOT.BIN was started from (argv[0]): one EBOOT serves every game's PKG.
  The standalone launcher (USRDIR/standalone.txt, no gbaforge.ini: one PKG for every game) shows
  a list of the ROMs in /dev_hdd0/ROMS, a USB drive's ROMS and USRDIR/roms instead, and goes back
  to it when a game is left from the pause menu (docs/INTERFACE.md, "The standalone launcher").
  Each frame: the pad -> the core runs a frame (more when fast-forwarding: R2) -> its sound into the
  audio ring, at a rate nudged to keep the ring half full -> the picture on screen at the
  next vsync. The battery save is written by a thread of its own whenever mGBA says the
  game's writes have settled, and once more on the way out.

Buttons: see docs/INTERFACE.md. L3 shows/hides the frame rate. PS button > Quit Game leaves
(the battery save is written first, then the resume state).
*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <unistd.h>

#include <ppu-types.h>
#include <sys/thread.h>
#include <sys/mutex.h>
#include <sysutil/sysutil.h>
#include <sys/systime.h>

#include <mgba-util/crc32.h>

#include "../plat.h"
#include "../config.h"
#include "../emu.h"
#include "../overlay.h"
#include "../pad/pad.h"
#include "../menu.h"
#include "../statefile.h"
#include "../savecheck.h"
#include "../lang.h"
#include "../rewind.h"
#include "../text.h"
#include "../colour.h"
#include "../library.h"
#include "ps3.h"

#include <sys/file.h>
#include <lv2/sysfs.h>

#define ROM_MAX (32 * 1024 * 1024)
#define BIOS_SIZE 16384

static char usrdir[256];
static volatile int quit_requested;
static volatile int xmb_open;
static overlay_t ov;
static config_t cfg;
static uint32_t rom_crc;
static int standalone;				// one PKG, every game: the list (USRDIR/standalone.txt)
static char saves_dir[300];			// this game's saves: USRDIR/saves, or USRDIR/saves/<ROM file name> standalone
static volatile int back_to_list;	// the pause menu's Back to games (standalone)

/*
==================
System events
==================
*/
static void Sysutil_Callback(u64 status, u64 param, void *userdata)
{
	(void)param;
	(void)userdata;
	if (status == SYSUTIL_EXIT_GAME) quit_requested = 1;
	else if (status == SYSUTIL_MENU_OPEN) xmb_open = 1;
	else if (status == SYSUTIL_MENU_CLOSE) xmb_open = 0;
}

// USRDIR from argv[0] ("/dev_hdd0/game/GBAF12345/USRDIR/EBOOT.BIN")
static int Find_Usrdir(int argc, char **argv)
{
	if (argc < 1 || !argv[0] || argv[0][0] != '/') return 0;
	snprintf(usrdir, sizeof(usrdir), "%s", argv[0]);
	char *slash = strrchr(usrdir, '/');
	if (!slash || slash == usrdir) return 0;
	*slash = 0;
	return 1;
}

// the game's folder: /dev_hdd0/game/<this>/USRDIR (NULL if USRDIR isn't in one)
static const char *Game_Folder(void)
{
	static char name[64];
	const char *end = strrchr(usrdir, '/'), *start = end;
	if (!end || strcmp(end, "/USRDIR")) return NULL;
	while (start > usrdir && start[-1] != '/') start--;
	if (start == end || end - start >= (int)sizeof(name)) return NULL;
	snprintf(name, sizeof(name), "%.*s", (int)(end - start), start);
	return name;
}

static void Path(char *out, size_t size, const char *name)
{
	snprintf(out, size, "%s/%s", usrdir, name);
}

/*
==================
The error screen: shown until the player leaves
==================
*/
static uint32_t black[EMU_STRIDE * EMU_H];

// a screen waiting for a press, while the XMB is up: no presses read (the screen still drawn: the
// XMB is drawn on our flips), and once it's closed, what was held let go of and what's held then
// not a press (a report from before the XMB took the pads can't answer it, as in Run).
// 1: the XMB is (or was just) up, nothing to read this time
static int Xmb_Wait(uint32_t *was)
{
	static int open;
	if (xmb_open) { open = 1; return 1; }
	if (!open) return 0;
	open = 0;
	pad_forget();
	pad_poll();
	*was = 0xffffffff;		// (anything held now is the player's only once let go and pressed again)
	return 1;
}

static void Error_Screen(const char *msg)
{
	plat_crash("%s", msg);
	ov_clear(&ov);
	char line[160];
	ov_rect(&ov, 0, 0, OV_UW, OV_UH, 0xff0e1217);
	ov_rect(&ov, 16, 16, OV_UW - 32, 1, 0xff8fbeff);
	ov_text(&ov, 16, 22, "GBA Forge for PS3", 0xffe7ecf3, 2);
	ov_text(&ov, 16, 46, tr("This game can't start:"), 0xffc9d1dc, 1);
	int y = ov_text_wrap(&ov, 16, 60, OV_UW - 32, lang_error_shown(msg), 0xfff0b860);		// (the log has the English)
	ov_text_wrap(&ov, 16, y + 8, OV_UW - 32, tr("Details are in gbaforge_log.txt and gbaforge_crash.txt in the game's USRDIR."), 0xff95a0af);
	if (standalone) snprintf(line, sizeof(line), tr("Press %s or Start to go back to the games."), text_ok() ? "\xe2\x9c\x95" : "X");
	else snprintf(line, sizeof(line), tr("Press %s or Start to return to the XMB."), text_ok() ? "\xe2\x9c\x95" : "X");
	ov_text(&ov, 16, OV_UH - 22, line, 0xffc9d1dc, 1);
	ov.visible = 1;
	uint32_t was = pad_buttons_any();
	while (!quit_requested) {
		sysUtilCheckCallback();
		if (Xmb_Wait(&was)) { if (!video_frame(black, &ov)) usleep(1000000 / video_refresh_hz()); continue; }
		pad_poll();
		uint32_t b = pad_buttons_any();
		if ((b & ~was) & (PAD_CROSS | PAD_START | PAD_CIRCLE)) break;
		was = b;
		if (!video_frame(black, &ov)) usleep(1000000 / video_refresh_hz());
	}
}

/*
==================
The console's clock and settings, and a yes/no question before the game starts
==================
*/
static long tz_seconds;			// added to UTC for the console's local time
static int circle_confirms;		// Japanese/Asian consoles confirm with O
static char console_lang[8] = "en";	// the language the console's setting gives
static int picked_lang;			// the pause menu's Language: 0 the console's, n lang_choices[n - 1]

static void Read_Console_Settings(void)
{
	s32 tz = 0, summer = 0, a = 1;
	sysUtilGetSystemParamInt(SYSUTIL_SYSTEMPARAM_ID_TIMEZONE, &tz);
	sysUtilGetSystemParamInt(SYSUTIL_SYSTEMPARAM_ID_SUMMERTIME, &summer);
	tz_seconds = (long)tz * 60 + (summer ? 3600 : 0);
	circle_confirms = sysUtilGetSystemParamInt(SYSUTIL_SYSTEMPARAM_ID_ENTER_BUTTON_ASSIGN, &a) == 0 && a == 0;
	plat_log("console: time zone %+ld min%s, confirm with %s", (long)tz, summer ? " + summer time" : "", circle_confirms ? "O" : "X");
	// the PS3's language, and the fonts to write it in (DejaVu in USRDIR/fonts, the console's own for CJK)
	s32 l = SYSUTIL_LANG_ENGLISH_US;
	sysUtilGetSystemParamInt(SYSUTIL_SYSTEMPARAM_ID_LANG, &l);
	lang_set(lang_for_ps3(l));
	char fonts[300];
	snprintf(fonts, sizeof(fonts), "%s/fonts", usrdir);
	text_init(fonts);
	plat_log("console: language %d -> %s%s", (int)l, lang_code(0), text_bundled() ? "" : " (no USRDIR/fonts: English)");
	// without DejaVu, Arabic and Cyrillic have no letters to draw: English then (in the console's font)
	if (!text_bundled()) lang_set("en");
	snprintf(console_lang, sizeof(console_lang), "%s", lang_code(0));
	// the language picked in this game's pause menu, if one was (saves/language.txt: a code)
	char path[300], code[8] = "";
	size_t len;
	snprintf(path, sizeof(path), "%s/saves/language.txt", usrdir);
	unsigned char *d = fs_read_all(path, &len);
	if (d) {
		// (a code: letters and a dash, "zh-Hant"; it ends at anything else, a line end)
		for (size_t i = 0; i < len && i < sizeof(code) - 1 && ((d[i] >= 'a' && d[i] <= 'z') || (d[i] >= 'A' && d[i] <= 'Z') || d[i] == '-'); i++) { code[i] = (char)d[i]; code[i + 1] = 0; }
		free(d);
		for (int i = 0; i < lang_choice_count; i++)
			if (!strcmp(lang_choices[i].code, code)) picked_lang = i + 1;
		if (picked_lang && text_bundled() && lang_has(code)) lang_set(code);
		plat_log("console: language picked in the menu: %s -> %s", code[0] ? code : "(none)", lang_code(0));
	}
}

// the pause menu's Language: applied at once, and remembered for this game
static void Language_Picked(int choice)
{
	picked_lang = choice;
	const char *code = choice > 0 && choice <= lang_choice_count ? lang_choices[choice - 1].code : console_lang;
	lang_set(text_bundled() && lang_has(code) ? code : "en");
	char path[300];
	snprintf(path, sizeof(path), "%s/saves/language.txt", usrdir);
	const char *keep = choice > 0 ? code : "auto";
	if (!fs_write_atomic(path, keep, strlen(keep))) plat_log("menu: couldn't write %s", path);
	plat_log("menu: language %s (%s)", keep, lang_code(0));
}

static uint64_t Now_Utc(void)
{
	u64 sec = 0, nsec = 0;
	sysGetCurrentTime(&sec, &nsec);
	return sec;
}

// the cartridge clock's time: local, as the core reads it with no time zone of its own
static int64_t Local_Now(void) { return (int64_t)Now_Utc() + tz_seconds; }

static void When(char *out, size_t size, uint64_t utc)
{
	time_t t = (time_t)(utc + tz_seconds);
	struct tm tmv;
	if (utc && gmtime_r(&t, &tmv)) snprintf(out, size, "%04d-%02d-%02d %02d:%02d", tmv.tm_year + 1900, tmv.tm_mon + 1, tmv.tm_mday, tmv.tm_hour, tmv.tm_min);
	else snprintf(out, size, "?");
}

// 1: the confirm button; 0: the back button (or the console is quitting)
static int Prompt(const char *title, const char *line1, const char *line2, const uint32_t *thumb, const char *ok, const char *back)
{
	uint32_t okb = circle_confirms ? PAD_CIRCLE : PAD_CROSS, backb = circle_confirms ? PAD_CROSS : PAD_CIRCLE;
	plat_log("prompt: %s", title);
	menu_draw_prompt(&ov, title, line1, line2, thumb, ok, back, circle_confirms);
	pad_poll();
	uint32_t was = pad_buttons_any();
	while (!quit_requested) {
		sysUtilCheckCallback();
		if (Xmb_Wait(&was)) { if (!video_frame(black, &ov)) usleep(1000000 / video_refresh_hz()); continue; }
		pad_poll();
		uint32_t b = pad_buttons_any(), pressed = b & ~was;
		was = b;
		if (pressed & okb) { plat_log("prompt: yes"); ov_clear(&ov); ov.visible = 0; return 1; }
		if (pressed & backb) { plat_log("prompt: no"); ov_clear(&ov); ov.visible = 0; return 0; }
		if (!video_frame(black, &ov)) usleep(1000000 / video_refresh_hz());
	}
	return 0;
}

/*
==================
Saves: a thread writes them, so the game never waits for the drive
==================
*/
static char save_path[300];
static sys_mutex_t save_lock;
static uint8_t *save_next;			// the newest copy waiting to be written (or NULL)
static size_t save_next_len;
static volatile int save_quit;
static sys_ppu_thread_t save_thread;
static int save_thread_on;
static volatile unsigned saves_written, saves_failed;	// (the save thread counts; the main loop tells the player)
static volatile int save_last_failed;	// (the last write the thread tried failed: the quit tries again)
static uint32_t save_crc;			// the copy last queued, or the one the game started with: the quit writes
static size_t save_crc_len;			// only a save that's changed since (rom.sav newer than auto.ss asks
static int save_crc_set;			// "Continue?" at the next start, rightly only if the game saved)
static const char *start_note;		// something the player must know, shown once the game is running
static int start_note_ok;			// (good news: a green mark, not a red one)

static void Write_Save(uint8_t *buf, size_t len)
{
	uint64_t t0 = plat_time_us();
	if (fs_write_atomic(save_path, buf, len)) {
		saves_written++;
		save_last_failed = 0;
		plat_log("save: wrote %u bytes in %.1f ms", (unsigned)len, (plat_time_us() - t0) / 1000.0);
	} else {
		saves_failed++;
		save_last_failed = 1;
		plat_mark("save: WRITE FAILED (%s, %u bytes)", save_path, (unsigned)len);
	}
}

static void Save_Thread(void *arg)
{
	(void)arg;
	for (;;) {
		sysMutexLock(save_lock, 0);
		uint8_t *buf = save_next;
		size_t len = save_next_len;
		save_next = NULL;
		sysMutexUnlock(save_lock);
		if (buf) { Write_Save(buf, len); free(buf); continue; }
		if (save_quit) break;
		usleep(50000);
	}
	sysThreadExit(0);
}

// what the save is now, remembered as the copy written (or about to be)
static void Save_Mark(const uint8_t *buf, size_t len)
{
	save_crc = doCrc32(buf, len);
	save_crc_len = len;
	save_crc_set = 1;
}

static void Save_Queue(void)
{
	size_t len;
	uint8_t *buf = emu_save_copy(&len);
	if (!buf) return;
	Save_Mark(buf, len);
	if (!save_thread_on) { Write_Save(buf, len); free(buf); return; }
	sysMutexLock(save_lock, 0);
	free(save_next);		// (a newer copy replaces one not written yet)
	save_next = buf;
	save_next_len = len;
	sysMutexUnlock(save_lock);
}

static void Save_Start(void)
{
	static int lock_made;
	if (!lock_made) {
		sys_mutex_attr_t attr;
		sysMutexAttrInitialize(attr);
		if (sysMutexCreate(&save_lock, &attr) != 0) return;
		lock_made = 1;
	}
	if (save_thread_on) return;
	save_quit = 0;
	// below the main loop (1000): lv2 schedules strictly by priority
	if (sysThreadCreate(&save_thread, Save_Thread, NULL, 1500, 64 * 1024, THREAD_JOINABLE, (char *)"save") == 0)
		save_thread_on = 1;
	else
		plat_log("save: no thread: saves are written on the main loop");
}

// the thread finishes what it has, and stops
static void Save_Thread_Stop(void)
{
	if (save_thread_on) {
		u64 rv;
		save_quit = 1;
		sysThreadJoin(save_thread, &rv);
		save_thread_on = 0;
	}
}

// the last copy, written before we go, if the game has written to its save since the last one (mGBA
// says so only once the writes settle: one a moment before the quit isn't flagged yet, so it's the
// bytes that are compared), or the last write failed
static void Save_Stop(void)
{
	Save_Thread_Stop();
	size_t len;
	uint8_t *buf = emu_save_copy(&len);
	if (!buf) return;
	if (save_crc_set && len == save_crc_len && doCrc32(buf, len) == save_crc && !save_last_failed)
		plat_log("save: unchanged since the last copy: not written again");
	else
		Write_Save(buf, len);
	free(buf);
}

// (a write cut off between its unlink and rename is finished by fs_read_all: plat.h)
static uint8_t *Load_Save(size_t *len) { return fs_read_all(save_path, len); }

/*
==================
Input
==================
*/
static int active_port = -1;

// a button held or the left stick past half way
static int Pad_Touched(const pad_state_t *p)
{
	return p->buttons || p->lx < 64 || p->lx > 192 || p->ly < 64 || p->ly > 192;
}

static uint32_t Keys(uint32_t b, const pad_state_t *p)
{
	uint32_t k = 0;
	int ps = cfg.layout == LAYOUT_PS;
	if (b & PAD_CROSS) k |= ps ? EMU_KEY_A : EMU_KEY_B;
	if (b & PAD_CIRCLE) k |= ps ? EMU_KEY_B : EMU_KEY_A;
	if (b & PAD_L1) k |= EMU_KEY_L;
	if (b & PAD_R1) k |= EMU_KEY_R;
	if (b & PAD_START) k |= EMU_KEY_START;
	if (b & PAD_SELECT) k |= EMU_KEY_SELECT;
	if (b & PAD_UP) k |= EMU_KEY_UP;
	if (b & PAD_DOWN) k |= EMU_KEY_DOWN;
	if (b & PAD_LEFT) k |= EMU_KEY_LEFT;
	if (b & PAD_RIGHT) k |= EMU_KEY_RIGHT;
	if (p) {		// the left stick as the d-pad (past half way)
		if (p->lx < 64) k |= EMU_KEY_LEFT;
		if (p->lx > 192) k |= EMU_KEY_RIGHT;
		if (p->ly < 64) k |= EMU_KEY_UP;
		if (p->ly > 192) k |= EMU_KEY_DOWN;
	}
	if ((k & EMU_KEY_LEFT) && (k & EMU_KEY_RIGHT)) k &= ~(EMU_KEY_LEFT | EMU_KEY_RIGHT);	// (a GBA can't press both)
	if ((k & EMU_KEY_UP) && (k & EMU_KEY_DOWN)) k &= ~(EMU_KEY_UP | EMU_KEY_DOWN);
	return k;
}

/*
==================
Start-up: config, ROM, BIOS, save, core
==================
*/
/*
==================
The picture the player picked in the pause menu (Picture, Filter, Frame blending), kept for the game in
saves/picture.txt: "scale filter blend" picked, then the same three as the PKG had them then. A PKG
built again with other options (in the Windows app) wins: the player's pick is over those it was made on
==================
*/
static int pkg_scale, pkg_filter, pkg_blend;		// gbaforge.ini's, before the player's pick

static void Picture_Path(char *out, size_t size) { snprintf(out, size, "%s/saves/picture.txt", usrdir); }

static void Picture_Load(void)
{
	pkg_scale = cfg.scale; pkg_filter = cfg.filter; pkg_blend = cfg.frame_blend;
	char path[300];
	size_t len;
	Picture_Path(path, sizeof(path));
	char *d = (char *)fs_read_all(path, &len);
	if (!d) return;
	int pick[3];
	if (picture_read(d, pkg_scale, pkg_filter, pkg_blend, pick)) {
		cfg.scale = pick[0]; cfg.filter = pick[1]; cfg.frame_blend = pick[2];
		plat_log("picture: the menu's pick: scale %d filter %d frame blend %d", pick[0], pick[1], pick[2]);
	} else plat_log("picture: %s unreadable, or made over other PKG options: the PKG's", path);
	free(d);
}

static void Picture_Save(void)
{
	char path[300], text[64];
	Picture_Path(path, sizeof(path));
	int pick[3] = {cfg.scale, cfg.filter, cfg.frame_blend};
	int n = picture_write(text, sizeof(text), pick, pkg_scale, pkg_filter, pkg_blend);
	if (!n || !fs_write_atomic(path, text, (size_t)n)) plat_log("picture: couldn't write %s", path);
}

/*
==================
The menu's other choices (Colours, Fast-forward), kept for the game in saves/options.txt
==================
*/
static options_t opts;
static uint32_t *lcd_table;			// Original colours (a GBA or Game Boy Color game): built when first picked
static int lcd_on;

static void Options_Path(char *out, size_t size) { snprintf(out, size, "%s/saves/options.txt", usrdir); }

static void Options_Load(void)
{
	char path[300];
	size_t len;
	options_defaults(&opts);
	Options_Path(path, sizeof(path));
	char *d = (char *)fs_read_all(path, &len);
	if (!d) return;
	char *t = realloc(d, len + 1);		// (NUL-terminated for the reader)
	if (t) { t[len] = 0; options_read(t, &opts); d = t; }
	free(d);
	plat_log("options: shades %d look %d fast-forward %d%s", opts.shades, opts.look, opts.ff_speed, opts.ff_toggle ? " (toggle)" : "");
}

static void Options_Save(void)
{
	char path[300], text[96];
	Options_Path(path, sizeof(path));
	int n = options_write(text, sizeof(text), &opts);
	if (!n || !fs_write_atomic(path, text, (size_t)n)) plat_log("options: couldn't write %s", path);
}

// the game's colours as picked: an original Game Boy's shades, or a GBA / Color game's screen
static void Colours_Apply(void)
{
	if (emu_palettes()) {
		if (opts.shades == SHADES_GBC && emu_gbc_colours()) emu_use_gbc_colours();
		else emu_set_palette(colour_shades[opts.shades < SHADES_COUNT ? opts.shades : SHADES_GREY]);
		lcd_on = 0;
		return;
	}
	lcd_on = 0;
	if (emu_super_game_boy() || opts.look != LOOK_ORIGINAL) return;
	if (!lcd_table) {
		uint64_t t0 = plat_time_us();
		lcd_table = malloc(32768 * sizeof(uint32_t));
		if (!lcd_table) { plat_log("colours: no memory for the LCD table"); return; }
		colour_lcd_table(lcd_table, strcmp(emu_system(), "GBC") == 0);
		plat_log("colours: LCD table made in %.0f ms", (plat_time_us() - t0) / 1000.0);
	}
	lcd_on = 1;
}

// game: the one picked in the standalone launcher's list (NULL: this PKG's, from gbaforge.ini)
static int Start_Game(const lib_game_t *game, char *err, int errlen)
{
	char path[300], rom_file[LIB_PATH], base[100];
	const char *rom_name;			// (the ROM as the player's told about it: its file name)
	size_t len;

	config_defaults(&cfg);
	if (!game) {
		Path(path, sizeof(path), "gbaforge.ini");
		unsigned char *text = fs_read_all(path, &len);
		// (none: an install or a Send to PS3 cut off; INTERFACE.md: its required keys are)
		if (!text) { lang_error(err, errlen, N_("gbaforge.ini isn't in USRDIR (install the PKG again, or Send to PS3 again).")); return 0; }
		int parsed = config_parse(&cfg, (char *)text, err, errlen);
		free(text);
		if (!parsed) return 0;
		// the folder it's installed in is named after its title ID (INTERFACE.md)
		const char *game_dir = Game_Folder();
		if (game_dir && strcmp(game_dir, cfg.title_id))
			plat_log("config: WARNING: title_id %s, but the game's folder is %s", cfg.title_id, game_dir);
		Path(rom_file, sizeof(rom_file), cfg.rom);
		rom_name = cfg.rom;
		Path(saves_dir, sizeof(saves_dir), "saves");
		// the save is named after the ROM: rom.gba -> saves/rom.sav
		snprintf(base, sizeof(base), "%s", cfg.rom);
	} else {
		// the defaults, the game's name as its title; its saves in a folder of its own
		snprintf(cfg.title, sizeof(cfg.title), "%s", game->name);
		snprintf(rom_file, sizeof(rom_file), "%s", game->path);
		rom_name = strrchr(game->path, '/') ? strrchr(game->path, '/') + 1 : game->path;
		snprintf(cfg.rom, sizeof(cfg.rom), "%.63s", rom_name);
		Path(path, sizeof(path), "saves");
		fs_mkdir(path);
		library_save_name(game->path, base, sizeof(base));
		snprintf(saves_dir, sizeof(saves_dir), "%s/%s", path, base);
	}
	plat_log("config: \"%s\" %s, rom %s, scale %d filter %d frame blend %d layout %d bios %d", cfg.title, cfg.title_id, rom_file,
		cfg.scale, cfg.filter, cfg.frame_blend, cfg.layout, cfg.bios);
	Picture_Load();
	Options_Load();
	video_set_mode(cfg.scale, cfg.filter);

	long long rs = fs_size(rom_file);
	if (rs < 0) {
		if (game) lang_error(err, errlen, N_("%s isn't there any more."), rom_name);
		else lang_error(err, errlen, N_("%s isn't in USRDIR."), rom_name);
		return 0;
	}
	if (rs < 192 || rs > ROM_MAX) { lang_error(err, errlen, N_("%s is %lld bytes: a ROM is 192 bytes to 32 MB."), rom_name, rs); return 0; }
	uint64_t t0 = plat_time_us();
	uint8_t *rom = fs_read_all(rom_file, &len);
	if (!rom) { lang_error(err, errlen, N_("%s couldn't be read (%lld bytes; out of memory?)."), rom_name, rs); return 0; }
	uint32_t crc = doCrc32(rom, len);
	rom_crc = crc;
	plat_mark("rom: %s, %u bytes, CRC32 %08X, read in %.0f ms", rom_file, (unsigned)len, (unsigned)crc, (plat_time_us() - t0) / 1000.0);
	if (cfg.have_crc && crc != cfg.rom_crc32)
		plat_log("rom: WARNING: CRC32 %08X, gbaforge.ini says %08X (a different ROM than the PKG was built with?)", (unsigned)crc, (unsigned)cfg.rom_crc32);
	// a GBA game, or a Game Boy / Game Boy Color one (its save is judged by its own cartridge's sizes)
	int kind = emu_rom_kind(rom, len);
	if (kind == EMU_NONE) { lang_error(err, errlen, N_("%s isn't a GBA, Game Boy or Game Boy Color ROM."), rom_name); free(rom); return 0; }

	uint8_t *bios = NULL;
	size_t bios_len = 0;
	if (cfg.bios == BIOS_AUTO && kind == EMU_GBA) {		// (gba_bios.bin is a GBA's: a Game Boy game runs without one)
		Path(path, sizeof(path), "gba_bios.bin");
		bios = fs_read_all(path, &bios_len);
		if (bios && bios_len != BIOS_SIZE) {
			plat_log("bios: gba_bios.bin is %u bytes, not %d: ignored, the HLE BIOS runs", (unsigned)bios_len, BIOS_SIZE);
			free(bios);
			bios = NULL;
		}
	}

	fs_mkdir(saves_dir);
	char *dot = strrchr(base, '.');
	if (dot && dot != base) *dot = 0;
	snprintf(save_path, sizeof(save_path), "%s/%s.sav", saves_dir, base);
	size_t save_len = 0, bak_len = 0;
	uint8_t *save = Load_Save(&save_len);
	char bak_path[320];
	snprintf(bak_path, sizeof(bak_path), "%s.bak", save_path);
	uint8_t *bak = fs_read_all(bak_path, &bak_len);
	int (*check)(const uint8_t *, size_t) = kind == EMU_GBA ? save_check : save_check_gb;
	int st = check(save, save_len), bst = check(bak, bak_len);
	plat_log("save: %s %s (%u bytes); backup %s", save_path, save_check_name(st), (unsigned)save_len, save_check_name(bst));
	// a save that's gone, the wrong size or wiped, with a good backup: offer the backup
	if (st != SAVE_OK && bst == SAVE_OK) {
		char when[48], line[96];
		When(when, sizeof(when), (uint64_t)fs_mtime(bak_path));
		snprintf(line, sizeof(line), tr("A backup from %s is there."), when);
		const char *what = st == SAVE_MISSING ? tr("This game's save is missing.") : st == SAVE_BLANK ? tr("This game's save is empty.") : tr("This game's save looks damaged.");
		if (Prompt(tr("Restore your save?"), what, line, NULL, tr("Restore the backup"), tr("Keep it as it is"))) {
			uint8_t *copy = malloc(bak_len);
			if (!copy) {
				plat_mark("save: RESTORE FAILED (no memory for %u bytes)", (unsigned)bak_len);
				start_note = tr("Couldn't restore the backup: the save is as it was.");
			} else {
				memcpy(copy, bak, bak_len);
				free(save);
				save = copy;
				save_len = bak_len;
				st = SAVE_OK;
				// the game plays from the backup either way; the next in-game save writes it again
				if (fs_write_atomic(save_path, save, save_len)) plat_mark("save: restored from the backup");
				else {
					plat_mark("save: RESTORE WRITE FAILED (%s)", save_path);
					start_note = tr("Couldn't write the game's save. Is the PS3's hard disk full?");
				}
			}
		}
	}
	// the backup: the save as it was when this session started (kept until the next good one)
	if (st == SAVE_OK && (bak_len != save_len || memcmp(bak, save, save_len) != 0)) {
		if (fs_write_atomic(bak_path, save, save_len)) plat_log("save: backed up to %s", bak_path);
		else plat_log("save: WARNING: backup not written");
	}
	free(bak);

	int ok = emu_init(rom, len, bios, bios_len, save, save_len, err, errlen);
	free(rom);
	free(bios);
	free(save);
	if (!ok) return 0;
	{
		// the save as the game starts with it (as on disk, or as the core sized it): nothing to write at the quit
		size_t n;
		uint8_t *now = emu_save_copy(&n);
		if (now) Save_Mark(now, n);
		free(now);
	}
	video_set_game_size(emu_width(), emu_height());
	char title[17], code[16];
	emu_game_title(title);
	emu_game_code(code);
	plat_mark("core: mGBA 0.10.5, %s game \"%s\" %s, %dx%d, BIOS %s", emu_system(), title, code, emu_width(), emu_height(), emu_bios_used());
	emu_set_clock(Local_Now);		// a GBA cartridge's clock in the console's local time (a Game Boy's: UTC, emu.c)
	if (emu_gbc_colours()) plat_log("colours: the Game Boy Color has colours for this game");
	// the save chip and clock the player set (a ROM hack mGBA doesn't know: Pokemon's clock)
	if (emu_cartridge(cfg.save_type, cfg.rtc) && (cfg.save_type || cfg.rtc))
		plat_log("cartridge: save type %d, clock %d set (save now \"%s\", clock %s)", cfg.save_type, cfg.rtc, emu_save_type(), emu_has_rtc() ? "on" : "off");
	Colours_Apply();
	return 1;
}

/*
==================
The game
==================
*/
#define AUDIO_TARGET 2400

/*
==================
Frame blending: each frame mixed 50/50 with the one before, as the GBA's slow LCD did. Games
that show a sprite every other frame for a see-through effect (water, shadows) flicker on a
TV without it. 0x00BBGGRR: each channel halved, the lost low bits added back when both had them.
==================
*/
static uint32_t prev_frame[EMU_STRIDE * EMU_H], blend_frame[EMU_STRIDE * EMU_H];

static const uint32_t *shown;		// the picture last shown (the menu keeps it, dimmed, behind)
static uint32_t lcd_frame[EMU_STRIDE * EMU_H];

static const uint32_t *Blend(const uint32_t *cur)
{
	int w = emu_width(), h = emu_height();		// (a Game Boy's picture: only its 160x144)
	for (int y = 0; y < h; y++) {
		const uint32_t *a = cur + y * EMU_STRIDE, *b = prev_frame + y * EMU_STRIDE;
		uint32_t *o = blend_frame + y * EMU_STRIDE;
		for (int x = 0; x < w; x++)
			o[x] = ((a[x] >> 1) & 0x7f7f7f7f) + ((b[x] >> 1) & 0x7f7f7f7f) + (a[x] & b[x] & 0x01010101);
	}
	return blend_frame;
}

// the game's frame as it's shown: blended with the one before, in the LCD's colours, as picked
static const uint32_t *Shown(void)
{
	const uint32_t *f = cfg.frame_blend ? Blend(emu_frame()) : emu_frame();
	if (lcd_on && lcd_table) {
		colour_apply(lcd_table, f, lcd_frame, emu_width(), emu_height(), EMU_STRIDE);
		f = lcd_frame;
	}
	return f;
}

static void Draw_Fps(double fps, double emu_ms)
{
	char s[64];
	snprintf(s, sizeof(s), "%.1f fps  %.1f ms", fps, emu_ms);
	ov_rect(&ov, 2, 2, ov_text_width(s, 1) + 4, 11, 0xa0000000);
	ov_text(&ov, 4, 4, s, 0xffffffff, 1);
}

/*
==================
The pause menu and save states (saves/slot1.ss .. slot9.ss)
==================
*/
static menu_t menu;
static menu_combo_t combo;
static slot_info_t slots[STATE_SLOTS];

// a short note over the game, bottom left, for 2.5 s ("Saved to slot 2")
static char note_text[320];			// (room for two: Offer_Continue's)
static int ov_dirty;			// the fps readout or a note changed: draw the overlay again
static int note_ok, note_frames;
static void Note(const char *text, int ok)
{
	snprintf(note_text, sizeof(note_text), "%s", text);
	note_ok = ok;
	note_frames = 150;
	ov_dirty = 1;
}

/*
==================
Resume where you left off: saves/auto.ss, written when the game is left, offered at the next start
==================
*/
static void Auto_Path(char *out, size_t size) { snprintf(out, size, "%s/auto.ss", saves_dir); }

static void Auto_Save(unsigned frames_played)
{
	char path[300];
	if (cfg.resume == RESUME_OFF) { plat_log("auto state: off for this game"); return; }
	// (a session of a few seconds keeps the one before: "start from the beginning" and straight
	// back out shouldn't lose where the player really was)
	if (frames_played < 600) { plat_log("auto state: only %u frames played, the last one kept", frames_played); return; }
	size_t size = emu_state_size(), len = 0;
	void *state = size ? malloc(size) : NULL;
	uint64_t t0 = plat_time_us();
	if (!state || !emu_state_save(state)) { free(state); plat_log("auto state: core refused"); return; }
	uint8_t *file = statefile_make(emu_frame(), rom_crc, Now_Utc(), state, size, &len);
	free(state);
	Auto_Path(path, sizeof(path));
	int ok = file && fs_write_atomic(path, file, len);
	free(file);
	plat_mark("auto state: %s (%.0f ms)", ok ? "written" : "WRITE FAILED", (plat_time_us() - t0) / 1000.0);
}

static void Offer_Continue(void)
{
	char path[300], err[128] = "", when[48], line[80];
	size_t len;
	slot_info_t info;
	if (cfg.resume == RESUME_OFF) return;		// (from the beginning each time, as set in the Windows app)
	Auto_Path(path, sizeof(path));
	uint8_t *head = fs_read_part(path, STATE_HEAD_BYTES, &len);
	if (!head) return;
	int usable = statefile_info(head, len, rom_crc, &info, err, sizeof(err));
	size_t core_size = statefile_core_size(head, len);
	free(head);
	if (!usable) { plat_log("auto state: %s", err); return; }
	// (one from another launcher version can't load: not offered, rather than a yes that fails)
	if (core_size != emu_state_size()) { plat_log("auto state: from another emulator version (%u bytes, want %u): not offered", (unsigned)core_size, (unsigned)emu_state_size()); return; }
	When(when, sizeof(when), info.saved);
	snprintf(line, sizeof(line), tr("Left on %s."), when);
	// always: straight back in, said in a note; ask: the question, with where it was left. But a
	// battery save newer than where it was left (the game quit without one: a crash, the power; or
	// saves put back from the PC) is asked about even then: going back in would lose that save's
	// progress, the next time the game saves
	int ask = cfg.resume != RESUME_ALWAYS;
	long long save_time = fs_mtime(save_path);
	if (!ask && save_time > (long long)info.saved + 2) {
		plat_log("auto state: the save (%lld) is newer than where it was left (%llu): asked", save_time, (unsigned long long)info.saved);
		ask = 1;
	}
	if (ask && !Prompt(tr("Continue where you left off?"), line, NULL, info.thumb, tr("Continue"), tr("Start from the beginning"))) return;
	uint8_t *d = fs_read_all(path, &len);
	const uint8_t *state;
	if (d && statefile_state(d, len, rom_crc, emu_state_size(), &state, err, sizeof(err))
		&& (emu_state_load(state) || (snprintf(err, sizeof(err), "the emulator refused it"), 0))) {
		emu_audio_drop();
		plat_mark("auto state: continued");
		if (cfg.resume == RESUME_ALWAYS && !start_note) { start_note = tr("Continued where you left off"); start_note_ok = 1; }
	} else {
		plat_log("auto state: not loaded: %s", d ? err : "unreadable");
		// (shown as the game starts, as start_note is: with one already there, both, this first)
		static char both[sizeof(note_text)];
		const char *why = tr("Couldn't continue: starting from the beginning");
		if (start_note) { snprintf(both, sizeof(both), "%s %s", why, start_note); why = both; }
		start_note = why;
		start_note_ok = 0;
	}
	free(d);
}
static int slots_read;
static void Slot_Path(char *out, size_t size, int slot)
{
	snprintf(out, size, "%s/slot%d.ss", saves_dir, slot + 1);
}

static void Read_Slot(int i)
{
	char path[300], err[128];
	size_t len;
	Slot_Path(path, sizeof(path), i);
	uint8_t *d = fs_read_part(path, STATE_HEAD_BYTES, &len);
	memset(&slots[i], 0, sizeof(slots[i]));
	if (!d) return;
	if (!statefile_info(d, len, rom_crc, &slots[i], err, sizeof(err)))
		plat_log("state: slot %d: %s", i + 1, err);
	free(d);
}

static char menu_last[128];			// what the menu last drew (cleared: it's drawn again)

static void Menu_Open(void)
{
	menu_last[0] = 0;
	if (!slots_read) {
		uint64_t t0 = plat_time_us();
		for (int i = 0; i < STATE_SLOTS; i++) Read_Slot(i);
		slots_read = 1;
		plat_log("menu: slots read in %.0f ms", (plat_time_us() - t0) / 1000.0);
	}
	menu.circle_confirms = circle_confirms;
	menu.scale = cfg.scale;
	menu.filter = cfg.filter;
	menu.blend = cfg.frame_blend;
	menu.colours = emu_palettes() ? COLOURS_SHADES : emu_super_game_boy() ? COLOURS_SGB : COLOURS_LOOK;
	menu.gbc_ok = emu_gbc_colours();
	menu.shades = opts.shades == SHADES_GBC && !menu.gbc_ok ? SHADES_GREY : opts.shades;
	menu.look = opts.look;
	menu.ff_speed = opts.ff_speed;
	menu.ff_toggle = opts.ff_toggle;
	menu.language = picked_lang;
	menu.languages_ok = text_bundled();
	menu.standalone = standalone;
	menu_open(&menu);
	memset(&combo, 0, sizeof(combo));		// (a lone Start held back for the combo isn't the game's after it)
	ps3_audio_mute(1);
	plat_log("menu: opened");
}

static void Save_State(int slot)
{
	char path[300], msg[sizeof(menu.msg)];
	size_t size = emu_state_size(), len = 0;
	void *state = size ? malloc(size) : NULL;
	uint64_t t0 = plat_time_us();
	if (!state || !emu_state_save(state)) {
		free(state);
		plat_log("state: save to slot %d failed (core)", slot + 1);
		menu_message(&menu, tr("Couldn't save the state"), 0);
		return;
	}
	uint8_t *file = statefile_make(emu_frame(), rom_crc, Now_Utc(), state, size, &len);
	free(state);
	Slot_Path(path, sizeof(path), slot);
	int ok = file && fs_write_atomic(path, file, len);
	free(file);
	plat_mark("state: slot %d %s (%u bytes, %.0f ms)", slot + 1, ok ? "saved" : "WRITE FAILED", (unsigned)len, (plat_time_us() - t0) / 1000.0);
	if (ok) Read_Slot(slot);
	snprintf(msg, sizeof(msg), ok ? tr("Saved to slot %d") : tr("Couldn't write slot %d"), slot + 1);
	menu_message(&menu, msg, ok);
	Note(msg, ok);
}

static int Load_State(int slot)
{
	char path[300], err[128] = "", msg[sizeof(menu.msg)];
	size_t len;
	const uint8_t *state;
	Slot_Path(path, sizeof(path), slot);
	uint8_t *d = fs_read_all(path, &len);
	if (!d) {
		snprintf(msg, sizeof(msg), tr("Slot %d is empty"), slot + 1);
		menu_message(&menu, msg, 0);
		Note(msg, 0);
		return 0;
	}
	int ok = statefile_state(d, len, rom_crc, emu_state_size(), &state, err, sizeof(err)), emu_ok = 1;
	if (ok && !emu_state_load(state)) {
		ok = emu_ok = 0;
		snprintf(err, sizeof(err), "the emulator refused it (saved with a different BIOS?)");
	}
	free(d);
	if (!ok) {
		plat_log("state: slot %d not loaded: %s", slot + 1, err);
		// (the player's words: the reason in their language; the details went to the log)
		const char *why = emu_ok ? statefile_why() : N_("the emulator refused it");
		snprintf(msg, sizeof(msg), tr("Slot %d can't be loaded: %s"), slot + 1, tr(why));
		menu_message(&menu, msg, 0);
		Note(msg, 0);
		return 0;
	}
	emu_audio_drop();
	rewind_clear();		// (a jump: what came before isn't this game's past)
	plat_mark("state: slot %d loaded", slot + 1);
	snprintf(msg, sizeof(msg), tr("Loaded slot %d"), slot + 1);
	Note(msg, 1);
	return 1;
}

static int ff_on;		// fast-forward turned on by R2 (ff_toggle)

// the still picture behind the menu again, in colours just picked: for new shades, the game's frame drawn
// again (one frame on, then back as it was: the game hasn't moved)
static void Show_Again(void)
{
	if (emu_palettes()) {
		size_t size = emu_state_size();
		void *st = size ? malloc(size) : NULL;
		if (st && emu_state_save(st)) {
			emu_run_frame(0);
			emu_state_load(st);
			emu_audio_drop();
			if (cfg.frame_blend) memcpy(prev_frame, emu_frame(), sizeof(prev_frame));		// (not mixed with the old shades)
		}
		free(st);
	}
	shown = Shown();
}

// one frame while the menu is up: the game is still, its last picture dimmed behind
static void Menu_Frame(uint32_t buttons, double fps, double ms)
{
	switch (menu_input(&menu, buttons)) {
	case MENU_SAVE: Save_State(menu.slot); break;
	case MENU_LOAD:
		if (Load_State(menu.slot)) {
			menu.open = 0;
			if (cfg.frame_blend) memcpy(prev_frame, emu_frame(), sizeof(prev_frame));	// (not blended with the old picture)
		}
		break;
	case MENU_RESET: emu_reset(); emu_audio_drop(); rewind_clear(); plat_mark("menu: game reset"); break;
	case MENU_QUIT:
		if (standalone) { plat_mark("menu: back to the games"); back_to_list = 1; menu.open = 0; }
		else { plat_mark("menu: quit to the XMB"); quit_requested = 1; }
		break;
	case MENU_DISPLAY:
		cfg.scale = menu.scale;
		cfg.filter = menu.filter;
		cfg.frame_blend = menu.blend;
		video_set_mode(cfg.scale, cfg.filter);
		Picture_Save();
		break;
	case MENU_LANGUAGE: Language_Picked(menu.language); break;
	case MENU_OPTIONS: {
		int recolour = opts.shades != menu.shades || opts.look != menu.look;
		opts.shades = menu.shades;
		opts.look = menu.look;
		opts.ff_speed = menu.ff_speed;
		if (opts.ff_toggle != menu.ff_toggle) ff_on = 0;
		opts.ff_toggle = menu.ff_toggle;
		if (recolour) { Colours_Apply(); Show_Again(); menu_last[0] = 0; }
		Options_Save();
		break;
	}
	default: break;
	}
	if (menu.open) {
		char now[128];
		snprintf(now, sizeof(now), "%d %d %d %d %d %d %d %d %s %.0f %s", menu.cursor, menu.slot, menu.reset_armed, menu.scale * 16 + menu.filter * 2 + menu.blend,
			menu.shades * 2 + menu.look, menu.ff_speed * 2 + menu.ff_toggle, slots[menu.slot].used, (int)slots[menu.slot].saved, menu.msg, fps * 10, lang_code(0));
		if (strcmp(now, menu_last) || !ov.visible) { menu_draw(&menu, &ov, cfg.title, slots, tz_seconds, fps, ms); snprintf(menu_last, sizeof(menu_last), "%s", now); }
	}
	if (!video_frame(shown ? shown : emu_frame(), &ov)) usleep(1000000 / video_refresh_hz());
}

// returns how many frames were played
static unsigned Run(void)
{
	static int16_t pcm[4096 * 2];
	// the game runs at 60 frames a second, whatever the display: one a vsync at 60 Hz, 1.2 at
	// 50 Hz (now one, now two); one GBA frame's sound in each 60th of a second
	const double base_rate = 48000.0 * GBA_FPS / 60.0;
	const int hz = video_refresh_hz();
	const double per_vsync = 60.0 / hz;
	const uint64_t vsync_us = 1000000 / hz;
	double frames_due = 0;
	int was_open = 0;			// the XMB
	int show_fps = 0;
	double rate_trim = 0;
	uint32_t prev_buttons = 0;
	uint64_t win_start = plat_time_us(), last_frame = win_start;
	unsigned win_frames = 0, win_emu = 0, win_drawn = 0, total_frames = 0;
	uint64_t win_emu_us = 0, win_emu_max = 0;
	double shown_fps = 0, shown_ms = 0;
	uint64_t sec_start = win_start, sec_mark_us = 0;
	unsigned sec_mark_drawn = 0, sec_mark_emu = 0;
	shown = NULL;
	int hold_off = 1, r3_combo = 0, prev_r3 = 0;		// (hold_off: the button that answered a prompt isn't the game's)
	// L2: a tap (let go within REWIND_HOLD frames) opens the menu; held, it rewinds (as R2 held
	// fast-forwards). l2_block: an L2 that closed the menu does neither until it's let go
	enum { REWIND_HOLD = 12 };
	int l2_frames = 0, l2_rewound = 0, l2_block = 0, since_snap = 0, rewind_tick = 0;
	uint8_t *rw_state = malloc(emu_state_size());
	int rewind_ok = rw_state && rewind_init(emu_state_size(), REWIND_BUDGET, REWIND_STEPS);
	plat_log("rewind: %s (%u KB a state, every %d frames, up to %d, %u MB)", rewind_ok ? "on" : "off (no memory)",
		(unsigned)(emu_state_size() / 1024), REWIND_EVERY, REWIND_STEPS, (unsigned)(REWIND_BUDGET >> 20));
	unsigned failed_shown = saves_failed;

	if (start_note) Note(start_note, start_note_ok);
	while (!quit_requested && !back_to_list) {
		sysUtilCheckCallback();
		if (xmb_open) {
			// the XMB gets the machine: the last frame flipped again ~30 times a second (the
			// system draws the XMB on our flips); the game waits
			if (!was_open) {
				plat_log("XMB open: paused");
				was_open = 1;
				ps3_audio_mute(1);		// (no sound is sent: the ring running dry isn't an underrun)
				if (emu_save_pending()) Save_Queue();
			}
			video_reflip();
			usleep(33000);
			last_frame = plat_time_us();
			continue;
		}
		int back_from_xmb = was_open;
		if (was_open) {
			// what was held as it opened was let go of in the XMB (its reports went to the system);
			// what's held now is the game's only once let go of and pressed again
			plat_log("XMB closed");
			was_open = 0;
			ps3_audio_mute(menu.open);		// (the menu keeps it; the game's next frame sets its own)
			pad_forget();
			hold_off = 1;
			memset(&combo, 0, sizeof(combo));
		}

		pad_poll();
		// the controller in use: the one last touched (one charging on its cable doesn't take over)
		int mask = pad_connected_mask();
		pad_state_t p, q;
		if (active_port < 0 || active_port >= PAD_PORTS || !(mask & (1 << active_port))) {
			active_port = 0;
			while (active_port < PAD_PORTS && !(mask & (1 << active_port))) active_port++;
		}
		int port = active_port;
		uint32_t b = 0;
		if (port < PAD_PORTS) {
			pad_get(port, &p);
			if (!Pad_Touched(&p))
				for (int o = 0; o < PAD_PORTS; o++)
					if (o != port && (mask & (1 << o)) && (pad_get(o, &q), Pad_Touched(&q))) {
						plat_log("pad: port %d in use now (was %d)", o + 1, port + 1);
						active_port = port = o;
						p = q;
						prev_buttons = p.buttons;		// (its first press isn't a menu shortcut)
						break;
					}
			b = p.buttons;
		}
		if (back_from_xmb) prev_buttons = b;		// (nothing held now is a fresh press)
		uint32_t pressed = b & ~prev_buttons;
		prev_buttons = b;
		if (pressed & PAD_L3) { show_fps = !show_fps; ov.visible = show_fps; ov_clear(&ov); ov_dirty = 1; menu_last[0] = 0; }

		// R3 held: + L1 saves to the menu's slot, + R1 loads it; R3 let go alone opens the menu
		if (pressed & PAD_R3) r3_combo = 0;
		if ((b & PAD_R3) && !menu.open) {		// (in the menu L1/R1 change its slot)
			if (pressed & PAD_L1) { r3_combo = 1; Save_State(menu.slot); }
			if (pressed & PAD_R1) { r3_combo = 1; if (Load_State(menu.slot) && cfg.frame_blend) memcpy(prev_frame, emu_frame(), sizeof(prev_frame)); }
		}
		int r3_released = (prev_r3 && !(b & PAD_R3));
		prev_r3 = (b & PAD_R3) != 0;

		int l2_tap = 0;
		if (b & PAD_L2) { if (l2_frames < 1000) l2_frames++; }
		else { l2_tap = l2_frames > 0 && l2_frames < REWIND_HOLD && !l2_rewound && !l2_block; l2_frames = l2_rewound = l2_block = 0; }

		// the pause menu: L2 (a tap), R3, or Start + Select. The game waits while it's up; after it, the
		// buttons are kept from the game until they're let go (the X that chose Resume isn't an A press)
		uint32_t game_b = b;
		int start_select = !menu.open && menu_combo(&combo, b, pressed, &game_b);
		if (!menu.open && (l2_tap || (r3_released && !r3_combo) || start_select)) Menu_Open();
		if (menu.open) {
			Menu_Frame(b, shown_fps, shown_ms);
			if (!menu.open) {
				ov_clear(&ov);
				ov.visible = show_fps;
				ov_dirty = 1;
				hold_off = 1;
				r3_combo = 1;		// (an R3 that closed it doesn't open it again when let go)
				l2_block = (b & PAD_L2) != 0;		// (nor an L2: no tap, no rewind)
				plat_log("menu: closed");
			}
			last_frame = plat_time_us();
			continue;
		}
		// (the stick too: one held as the menu closed isn't the game's until let go)
		int stick = port < PAD_PORTS;
		if (hold_off) { if (stick && Pad_Touched(&p)) { b = 0; stick = 0; } else hold_off = 0; }
		else b = game_b;		// (a lone Start or Select held back a moment: menu_combo)
		if (b & PAD_R3) b &= ~(PAD_L1 | PAD_R1);		// (the combo's L1/R1 aren't the game's L/R)

		// fast-forward: while R2 is held, or turned on and off by it (the menu's Fast-forward)
		if (opts.ff_toggle && (pressed & b & PAD_R2)) {
			ff_on = !ff_on;
			Note(ff_on ? tr("Fast-forward on") : tr("Fast-forward off"), 1);
		}
		int ff = opts.ff_toggle ? ff_on : (b & PAD_R2) != 0;
		// L2 held: the game steps back, a snapshot every other vsync (about twice as fast as it was
		// played), silent; "Rewinding" shows while it does. Where it's let go, the game goes on from
		int rewinding = rewind_ok && l2_frames >= REWIND_HOLD && !l2_block;
		if (rewinding) {
			if (!l2_rewound) { l2_rewound = 1; Note(tr("Rewinding"), 1); plat_log("rewind: %d steps, %u KB", rewind_steps(), (unsigned)(rewind_bytes() / 1024)); }
			if (note_frames < 20) note_frames = 20;		// (kept up while it rewinds, without redrawing)
			if ((rewind_tick++ & 1) == 0 && rewind_pop(rw_state) && emu_state_load(rw_state)) {
				emu_run_frame(0);		// (a state has no picture: one frame draws it)
				if (cfg.frame_blend) memcpy(prev_frame, emu_frame(), sizeof(prev_frame));
			}
			since_snap = 0;
		}
		ps3_audio_mute(ff || rewinding);
		uint32_t keys = Keys(b, stick ? &p : NULL);
		frames_due += per_vsync;
		int runs = (int)frames_due;
		frames_due -= runs;
		// fast-forward: x2, x3, or as many as there's time for (Max); never more than ~14 ms of them a
		// vsync, past the frames due, so the picture keeps up (a frame takes ~5 ms on a PS3)
		int due = runs;
		if (ff) runs *= opts.ff_speed ? opts.ff_speed : 16;
		if (rewinding) runs = due = 0;
		uint64_t run_start = plat_time_us();
		for (int i = 0; i < runs; i++) {
			if (ff && i >= due && plat_time_us() - run_start > 14000) { runs = i; break; }
			// (the frame before the one shown; fast-forwarding, which one that is isn't known ahead)
			if (cfg.frame_blend && (ff || i == runs - 1)) memcpy(prev_frame, emu_frame(), sizeof(prev_frame));
			uint64_t t0 = plat_time_us();
			emu_run_frame(keys);
			uint64_t dt = plat_time_us() - t0;
			win_emu_us += dt;
			if (dt > win_emu_max) win_emu_max = dt;
			win_emu++;
			// a snapshot for rewinding every REWIND_EVERY frames
			if (rewind_ok && ++since_snap >= REWIND_EVERY) {
				since_snap = 0;
				if (emu_state_save(rw_state)) rewind_push(rw_state);
			}
		}
		total_frames += runs;

		// sound: dropped while fast-forwarding or rewinding; else into the ring, the rate nudged
		// (+-0.5%) towards AUDIO_TARGET so the ring neither runs dry nor fills
		if (ff || rewinding) {
			emu_audio_drop();
		} else {
			int n;
			while ((n = emu_audio_read(pcm, 4096)) > 0) ps3_audio_push(pcm, n);
			int fill = ps3_audio_fill();
			if (fill >= 0) {
				// proportional (+-0.5%) plus a slow integral (+-0.5%): the TV's refresh is rarely
				// exactly 60 Hz, and the proportional part alone settled ~half way below the target
				// (console, 0.2.0: ~1230 frames for a 2400 target)
				double d = (double)(fill - AUDIO_TARGET) / AUDIO_TARGET;
				if (d > 1) d = 1;
				if (d < -1) d = -1;
				rate_trim += 0.00002 * d;
				if (rate_trim > 0.005) rate_trim = 0.005;
				if (rate_trim < -0.005) rate_trim = -0.005;
				emu_audio_rate(base_rate * (1.0 - 0.005 * d - rate_trim));
			}
		}

		if (emu_save_pending()) Save_Queue();
		// a save the thread couldn't write: the player believes the game saved, so say so
		if (saves_failed != failed_shown) {
			failed_shown = saves_failed;
			Note(tr("Couldn't write the game's save. Is the PS3's hard disk full?"), 0);
		}

		// the overlay over the game is drawn again only when it changes (1280x720: not every frame)
		if (note_frames > 0 && --note_frames == 0) ov_dirty = 1;
		if (ov_dirty) {
			ov_dirty = 0;
			ov_clear(&ov);
			if (show_fps) Draw_Fps(shown_fps, shown_ms);
			if (note_frames > 0) menu_draw_note(&ov, note_text, note_ok);
			ov.visible = show_fps || note_frames > 0;
		}
		shown = Shown();
		if (video_frame(shown, &ov)) {
			win_drawn++;
		} else {
			// not drawn (the system holds the display): keep to the display's rate ourselves
			uint64_t now = plat_time_us();
			if (now - last_frame < vsync_us) usleep(vsync_us - (now - last_frame));
		}
		last_frame = plat_time_us();
		win_frames++;

		// the L3 readout, every second; the log, every 10 s
		uint64_t now = plat_time_us();
		if (now - sec_start >= 1000000) {
			shown_fps = (win_drawn - sec_mark_drawn) * 1e6 / (now - sec_start);
			if (show_fps) ov_dirty = 1;
			shown_ms = win_emu > sec_mark_emu ? (win_emu_us - sec_mark_us) / 1000.0 / (win_emu - sec_mark_emu) : 0;
			sec_start = now;
			sec_mark_drawn = win_drawn;
			sec_mark_emu = win_emu;
			sec_mark_us = win_emu_us;
		}
		if (now - win_start >= 10000000) {
			double secs = (now - win_start) / 1e6;
			plat_log("perf: %.1f fps shown, %.1f emulated/s, emu %.2f ms avg %.2f max, audio ring %d, underruns %u, rate trim %+.3f%%, forced flips %d%s",
				win_drawn / secs, win_emu / secs, win_emu ? win_emu_us / 1000.0 / win_emu : 0, win_emu_max / 1000.0,
				ps3_audio_fill(), ps3_audio_underruns(), rate_trim * 100, video_forced_flips(), ff ? ", fast-forward" : "");
			win_start = sec_start = now;
			win_frames = win_emu = win_drawn = 0;
			win_emu_us = win_emu_max = 0;
			sec_mark_drawn = sec_mark_emu = 0;
			sec_mark_us = 0;
		}
	}
	rewind_free();
	free(rw_state);
	plat_mark("leaving after %u frames", total_frames);
	return total_frames;
}

/*
==================
The standalone launcher: a list of the games in the ROMS folders, each played with its saves in a
folder of its own; the pause menu's Back to games comes back to the list
==================
*/
// a folder's ROMs, and (at the top) those in its subfolders named for the systems
static void Scan_Dir(library_t *l, const char *dir, const char *where, int depth)
{
	static const char *const systems[] = {"GBA", "GB", "GBC", "Game Boy Advance", "Game Boy", "Game Boy Color"};
	char subs[6][20];
	int nsub = 0;
	s32 fd = -1;
	if (sysLv2FsOpenDir(dir, &fd) != 0 || fd < 0) return;
	sysFSDirent e;
	u64 n = 0;
	int files = 0;
	while (sysLv2FsReadDir(fd, &e, &n) == 0 && n > 0) {
		char name[256];
		snprintf(name, sizeof(name), "%.*s", e.d_namlen < 255 ? e.d_namlen : 255, e.d_name);
		if (name[0] == '.') continue;
		if (e.d_type == 1) {		// (a folder)
			if (depth == 0 && nsub < 6)
				for (int i = 0; i < 6; i++)
					if (!strcasecmp(name, systems[i])) { snprintf(subs[nsub++], sizeof(subs[0]), "%s", name); break; }
			continue;
		}
		files += library_add(l, dir, name, where);
	}
	sysLv2FsCloseDir(fd);
	plat_log("library: %s: %d games", dir, files);
	for (int i = 0; i < nsub; i++) {
		char sub[300];
		snprintf(sub, sizeof(sub), "%s/%s", dir, subs[i]);
		Scan_Dir(l, sub, where, 1);
	}
}

static void Library_Scan(library_t *l)
{
	// (a USB drive waking up can take a moment: say what's happening)
	library_draw(l, &ov, 1);
	for (int i = 0; i < 2; i++) if (!video_frame(black, &ov)) usleep(1000000 / video_refresh_hz());
	uint64_t t0 = plat_time_us();
	char dir[300];
	library_clear(l);
	snprintf(dir, sizeof(dir), "%s/roms", usrdir);
	Scan_Dir(l, dir, "HDD", 0);
	Scan_Dir(l, "/dev_hdd0/ROMS", "HDD", 0);
	Scan_Dir(l, "/dev_hdd0/roms", "HDD", 0);		// (the hard disk's names have a case: both are looked in)
	for (int u = 0; u < 8; u++) {
		char where[12];
		snprintf(dir, sizeof(dir), "/dev_usb%03d/ROMS", u);
		snprintf(where, sizeof(where), "USB %d", u);
		Scan_Dir(l, dir, where, 0);
	}
	library_sort(l);
	plat_mark("library: %d games%s in %.0f ms", l->count, l->dropped ? " (some left out: too many, or paths too long)" : "", (plat_time_us() - t0) / 1000.0);
}

// until a game is picked (LIB_PLAY: l->cursor) or the player leaves (LIB_QUIT)
static lib_action_t Library_Screen(library_t *l)
{
	char drawn[64] = "", now[64];
	ps3_audio_mute(1);
	l->circle_confirms = circle_confirms;
	library_open(l);
	uint32_t was = 0;
	while (!quit_requested) {
		sysUtilCheckCallback();
		if (Xmb_Wait(&was)) {
			library_open(l);		// (what's held as it closes isn't a press)
			if (!video_frame(black, &ov)) usleep(1000000 / video_refresh_hz());
			continue;
		}
		pad_poll();
		lib_action_t a = library_input(l, pad_buttons_any());
		if (a == LIB_RESCAN) { plat_log("library: looking again"); Library_Scan(l); library_open(l); drawn[0] = 0; continue; }
		if (a != LIB_NOTHING) { plat_log("library: %s", a == LIB_PLAY ? l->games[l->cursor].path : "quit"); return a; }
		snprintf(now, sizeof(now), "%d %d %d %s", l->cursor, l->top, l->count, lang_code(0));
		if (strcmp(now, drawn) || !ov.visible) { library_draw(l, &ov, 0); snprintf(drawn, sizeof(drawn), "%s", now); }
		if (!video_frame(black, &ov)) usleep(1000000 / video_refresh_hz());
	}
	return LIB_QUIT;
}

// what one game left behind, cleared for the next
static void Game_Clear(void)
{
	back_to_list = 0;
	start_note = NULL;
	start_note_ok = 0;
	save_crc_set = 0;
	save_last_failed = 0;
	rom_crc = 0;
	slots_read = 0;
	memset(slots, 0, sizeof(slots));
	memset(&menu, 0, sizeof(menu));
	memset(&combo, 0, sizeof(combo));
	ff_on = 0;
	free(lcd_table);		// (a GBA's and a Game Boy Color's LCD differ)
	lcd_table = NULL;
	lcd_on = 0;
	memset(prev_frame, 0, sizeof(prev_frame));
	note_frames = 0;
	ov_dirty = 0;
	menu_last[0] = 0;
	ov_clear(&ov);
	ov.visible = 0;
}

static void Standalone(void)
{
	static library_t lib;
	char last[300], err[512];
	size_t len;
	Path(last, sizeof(last), "saves");
	fs_mkdir(last);
	Path(last, sizeof(last), "saves/last.txt");		// (the game played last: the list opens on it)
	Library_Scan(&lib);
	char *was = (char *)fs_read_all(last, &len);
	if (was) { int at = library_find(&lib, was); if (at >= 0) library_pick(&lib, at); free(was); }
	while (!quit_requested) {
		if (Library_Screen(&lib) != LIB_PLAY) break;
		lib_game_t game = lib.games[lib.cursor];
		if (!fs_write_atomic(last, game.path, strlen(game.path))) plat_log("library: couldn't write %s", last);
		Game_Clear();
		Save_Start();
		if (!Start_Game(&game, err, sizeof(err))) {
			Save_Thread_Stop();
			Error_Screen(err);
			continue;
		}
		Offer_Continue();
		plat_mark("running");
		unsigned played = Run();
		Save_Stop();
		plat_log("save: %u written, %u failed", saves_written, saves_failed);
		Auto_Save(played);
		emu_shutdown();
	}
	Game_Clear();
	library_free(&lib);
}

int main(int argc, char **argv)
{
	char err[512];
	int have_dir = Find_Usrdir(argc, argv);
	if (!have_dir) snprintf(usrdir, sizeof(usrdir), "/dev_hdd0/tmp");	// (somewhere to log to)
	ps3_log_open(usrdir);
	plat_mark("GBA Forge launcher %s (interface format %d) starting in %s", LAUNCHER_VERSION, INTERFACE_FORMAT, usrdir);
	if (sysUtilRegisterCallback(SYSUTIL_EVENT_SLOT0, Sysutil_Callback, NULL) != 0)
		plat_log("WARNING: sysUtilRegisterCallback failed");
	Read_Console_Settings();
	if (!pad_init()) plat_log("WARNING: pad_init failed");
	plat_mark("video init");
	if (!video_init(usrdir)) {
		plat_crash("no video (see gbaforge_gpu_log.txt)");
		ps3_log_close();
		return 1;
	}
	if (!ps3_audio_init()) plat_log("WARNING: no sound");
	// the standalone launcher: no gbaforge.ini of its own (a game's PKG cut off mid-install has none
	// either, and is told so), and its marker
	char path[300];
	Path(path, sizeof(path), "standalone.txt");
	standalone = have_dir && fs_exists(path);
	Path(path, sizeof(path), "gbaforge.ini");
	if (standalone && fs_exists(path)) { plat_log("standalone.txt and gbaforge.ini: a game's PKG"); standalone = 0; }

	if (!standalone) Save_Start();

	if (standalone) {
		plat_mark("standalone: the list of games");
		Standalone();
	} else if (!have_dir) {
		Save_Thread_Stop();		// (nothing to write)
		Error_Screen(tr("The launcher couldn't tell which folder it was started from (no argv[0])."));
	} else if (!Start_Game(NULL, err, sizeof(err))) {
		Save_Thread_Stop();
		Error_Screen(err);
	} else {
		Offer_Continue();
		plat_mark("running");
		unsigned played = Run();
		// the battery save first: the console gives a quitting game only a few seconds, and the
		// game's own save matters more than where it was left
		Save_Stop();
		plat_log("save: %u written, %u failed", saves_written, saves_failed);
		Auto_Save(played);
		emu_shutdown();
	}

	ps3_audio_shutdown();
	video_shutdown();
	pad_shutdown();
	sysUtilUnregisterCallback(SYSUTIL_EVENT_SLOT0);
	ps3_log_close();
	return 0;
}
