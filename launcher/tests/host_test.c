/*
host_test.c: the launcher's platform-free parts (emu.c on mGBA, config.c, ring.h) run on the
PC against tests/make_test_rom.py's ROM. Built and run by tests/run_host_tests.sh.
*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>

#include "emu.h"
#include "config.h"
#include "colour.h"
#include "ring.h"
#include "statefile.h"
#include "menu.h"
#include "rewind.h"
#include "savecheck.h"
#include "library.h"
#include "text.h"
#include "lang.h"
#include "pad/pad.h"

void plat_log(const char *fmt, ...)
{
	va_list ap;
	va_start(ap, fmt);
	printf("    log: ");
	vprintf(fmt, ap);
	printf("\n");
	va_end(ap);
}

// plat.h's file read, for text.c's fonts on the PC
unsigned char *fs_read_all(const char *path, size_t *len)
{
	FILE *f = fopen(path, "rb");
	if (!f) return NULL;
	fseek(f, 0, SEEK_END);
	long n = ftell(f);
	fseek(f, 0, SEEK_SET);
	unsigned char *b = malloc(n + 1);
	if (!b || fread(b, 1, n, f) != (size_t)n) { fclose(f); free(b); return NULL; }
	fclose(f);
	b[n] = 0;
	if (len) *len = n;
	return b;
}

static int fails;
#define CHECK(c, ...) do { if (c) printf("ok   " __VA_ARGS__); else { printf("FAIL " __VA_ARGS__); fails++; } printf("\n"); } while (0)

static unsigned char *Read(const char *p, size_t *n)
{
	FILE *f = fopen(p, "rb");
	if (!f) return NULL;
	fseek(f, 0, SEEK_END);
	*n = ftell(f);
	fseek(f, 0, SEEK_SET);
	unsigned char *b = malloc(*n);
	if (fread(b, 1, *n, f) != *n) { fclose(f); free(b); return NULL; }
	fclose(f);
	return b;
}

static void Test_Config(void)
{
	config_t c;
	char err[256];
	config_defaults(&c);
	const char *good = "[gbaforge]\nformat = 1\n[game]\ntitle = Pocket #1; the best\ntitle_id = GBAF04121\nrom_crc32 = 9a3f11c2\n"
		"[video]\nscale = FIT\nfilter = lcd\n[input]\nlayout = nintendo\n[emu]\nbios = hle\n[extra]\nfuture = 1\n";
	CHECK(config_parse(&c, good, err, sizeof(err)), "config: a good file parses (%s)", err);
	CHECK(!strcmp(c.title, "Pocket #1; the best"), "config: # and ; stay in values (\"%s\")", c.title);
	CHECK(!strcmp(c.title_id, "GBAF04121") && c.have_crc && c.rom_crc32 == 0x9A3F11C2, "config: id and crc");
	CHECK(c.scale == SCALE_FIT && c.filter == FILTER_LCD && c.layout == LAYOUT_NINTENDO && c.bios == BIOS_HLE, "config: options, any case");
	CHECK(!strcmp(c.rom, "rom.gba"), "config: rom defaults to rom.gba");
	{
		config_t k;
		config_defaults(&k);
		CHECK(config_parse(&k, "[gbaforge]\nformat = 1\n[game]\ntitle = T\ntitle_id = GBAF04121\n[video]\nfilter = CRT\n", err, sizeof(err)) && k.filter == FILTER_CRT,
			"config: filter = crt (%s)", err);
		char t[64];
		int pick[3] = {SCALE_FIT, FILTER_CRT, 1}, got[3] = {-1, -1, -1};
		CHECK(picture_write(t, sizeof(t), pick, SCALE_FIT, FILTER_NEAREST, 1) > 0 && picture_read(t, SCALE_FIT, FILTER_NEAREST, 1, got) && got[1] == FILTER_CRT,
			"picture: CRT picked in the menu is kept");
	}
	{
		// the CRT mask at 1080p, a GBA's 160 rows at 6 screen rows each (integer): bright along each row's
		// middle, darker at the gap, the corners a little dimmer, never black; too few screen rows: no lines
		int w = 1440, h = 960, mid = colour_crt(w / 2, 6 * 40 + 2, w, h, 160), gap = colour_crt(w / 2, 6 * 40, w, h, 160);
		int corner = colour_crt(0, 2, w, h, 160), edge = colour_crt(0, h / 2 + 2, w, h, 160);
		int flat0 = colour_crt(w / 2, 0, w, 320, 160), flat1 = colour_crt(w / 2, 1, w, 320, 160);
		CHECK(mid >= 245 && gap < mid - 50 && gap > 120 && corner < mid - 30 && corner > 100 && edge > corner && abs(flat0 - flat1) <= 2,
			"crt: scanlines (middle %d, gap %d), the corners dimmer (%d, an edge %d), none at 2 rows a line (%d %d)", mid, gap, corner, edge, flat0, flat1);
	}
	CHECK(c.frame_blend == 1, "config: frame blending on by default");
	config_defaults(&c);
	CHECK(config_parse(&c, "[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\n[video]\nframe_blend = OFF\n", err, sizeof(err)) && c.frame_blend == 0, "config: frame_blend = off");
	CHECK(c.save_type == SAVE_AUTO && c.rtc == RTC_AUTO && c.resume == RESUME_ASK, "config: save type, clock auto and resume ask by default");
	config_defaults(&c);
	CHECK(config_parse(&c, "[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\n[emu]\nsave_type = flash1m\nrtc = on\nresume = always\n", err, sizeof(err))
		&& c.save_type == SAVE_FLASH1M && c.rtc == RTC_ON && c.resume == RESUME_ALWAYS, "config: save_type, rtc, resume read (%s)", err);
	config_defaults(&c);
	CHECK(!config_parse(&c, "[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\n[emu]\nsave_type = floppy\n", err, sizeof(err)), "config: an unknown save type is refused: %s", err);
	{
		// saves/picture.txt: the menu's pick comes back over the same PKG options, not over others
		char t[64];
		int pick[3] = {SCALE_STRETCH, FILTER_LCD, 0}, got[3] = {-1, -1, -1};
		int n = picture_write(t, sizeof(t), pick, SCALE_FIT, FILTER_NEAREST, 1);
		CHECK(n > 0 && picture_read(t, SCALE_FIT, FILTER_NEAREST, 1, got) && got[0] == SCALE_STRETCH && got[1] == FILTER_LCD && got[2] == 0,
			"picture: the menu's pick is kept for the game");
		CHECK(!picture_read(t, SCALE_INTEGER, FILTER_NEAREST, 1, got), "picture: a PKG rebuilt with other options wins over the old pick");
		CHECK(!picture_read("7 0 1\n1 0 1\n", SCALE_FIT, FILTER_NEAREST, 1, got) && !picture_read("garbage", 1, 0, 1, got) && !picture_read("", 1, 0, 1, got),
			"picture: a damaged file is ignored");
	}
	{
		// saves/options.txt: written and read back; a damaged or out-of-range line keeps the default
		options_t o, back;
		char t[96];
		options_defaults(&o);
		CHECK(o.shades == SHADES_GREY && o.look == LOOK_VIVID && o.ff_speed == 0 && !o.ff_toggle, "options: defaults (grey, vivid, fast-forward as fast as it goes while held)");
		o.shades = SHADES_POCKET; o.look = LOOK_ORIGINAL; o.ff_speed = 3; o.ff_toggle = 1;
		int n = options_write(t, sizeof(t), &o);
		options_defaults(&back);
		options_read(t, &back);
		CHECK(n > 0 && !memcmp(&o, &back, sizeof(o)), "options: kept for the game (%s)", t);
		options_defaults(&back);
		options_read("shades 7\nlook -1\nff_speed 4\nff_toggle 2\nnonsense\n\nfuture 3\nff_speed 2", &back);
		CHECK(back.shades == 0 && back.look == 0 && back.ff_speed == 2 && back.ff_toggle == 0, "options: values out of range skipped, the good ones read");
		options_read(NULL, &back);
		options_read("", &back);
	}
	{
		// the LCD's colours: black stays black, white is dimmed, a pure red is softened; a picture through the table
		static uint32_t lut[32768], in[EMU_STRIDE * 2], out[EMU_STRIDE * 2];
		colour_lcd_table(lut, 0);
		uint32_t white = lut[32767], red = lut[31], mid = lut[16 | 16 << 5 | 16 << 10];
		CHECK(lut[0] == 0 && white != 0xffffff && (white & 0xff) > 0xe0 && (mid & 0xff) < 0x60 && ((red >> 8) & 0xff) > 0 && (red & 0xff) > ((red >> 8) & 0xff),
			"colour: a GBA's LCD: mid-tones darker, colours mixed (white %06x, grey %06x, red %06x)", (unsigned)white, (unsigned)mid, (unsigned)red);
		colour_lcd_table(lut, 1);
		CHECK(lut[0] == 0 && lut[32767] == 0xffffff, "colour: a Game Boy Color's LCD (white %06x)", (unsigned)lut[32767]);
		in[0] = 0x00f8f8f8; in[1] = 0x000000f8; in[EMU_STRIDE] = 0x00f80000;
		colour_apply(lut, in, out, 2, 2, EMU_STRIDE);
		CHECK(out[0] == lut[32767] && out[1] == lut[31] && out[EMU_STRIDE] == lut[31 << 10], "colour: each pixel through the table (0x00BBGGRR)");
	}
	CHECK(!config_parse(&c, "[gbaforge]\nformat = 1abc\n[game]\ntitle = x\ntitle_id = GBAF00001\n", err, sizeof(err)), "config: format = 1abc refused: %s", err);
	static const char *const crcs[] = {"0x1234567", "-1", "123456789", " 1234567", "1234567"};
	int crc_bad = 0;
	for (unsigned i = 0; i < sizeof(crcs) / sizeof(crcs[0]); i++) {
		char t[200];
		snprintf(t, sizeof(t), "[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\nrom_crc32 = %s\n", crcs[i]);
		config_parse(&c, t, err, sizeof(err));
		crc_bad += c.have_crc;
	}
	config_parse(&c, "[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\nrom_crc32 = 89abCDEF\n", err, sizeof(err));
	CHECK(crc_bad == 0 && c.have_crc && c.rom_crc32 == 0x89ABCDEF, "config: rom_crc32 is exactly 8 hex digits (0x.., -1, 9 digits, spaces refused)");

	// no line continues the one before (an indented key is a key of its own), and a long line is one line
	config_defaults(&c);
	CHECK(config_parse(&c, "[gbaforge]\nformat = 1\n[game]\ntitle = x\nrom = r.gba\n  title_id = GBAF00001\n", err, sizeof(err)) && !strcmp(c.rom, "r.gba") && !strcmp(c.title_id, "GBAF00001"),
		"config: an indented line is a key, not more of the one before (%s)", err);
	{
		char t[700];
		snprintf(t, sizeof(t), "; %0500d\n[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\n", 0);
		config_defaults(&c);
		CHECK(config_parse(&c, t, err, sizeof(err)), "config: a 500-byte comment line is one line (%s)", err);
	}

	static const char *const bad[] = {
		"[gbaforge]\nformat = 2\n[game]\ntitle = x\ntitle_id = GBAF00001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle_id = GBAF00001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBA000001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\nrom = ../x.gba\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\n[video]\nscale = huge\n",
		"[game]\ntitle = x\ntitle_id = GBAF00001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle =\ntitle_id = GBAF00001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\nrom = ..\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\nrom = .gba\n",
	};
	for (unsigned i = 0; i < sizeof(bad) / sizeof(bad[0]); i++) {
		config_defaults(&c);
		err[0] = 0;
		CHECK(!config_parse(&c, bad[i], err, sizeof(err)) && err[0], "config: bad file %u refused: %s", i + 1, err);
	}
}

// rewind: snapshots come back exactly, newest first; old ones go to stay within the budget
static void Test_Rewind(void)
{
	enum { SZ = 4096, N = 40 };
	static uint8_t snaps[N][SZ], out[SZ];
	uint32_t r = 12345;
	for (int i = 0; i < SZ; i++) snaps[0][i] = (uint8_t)(r = r * 1103515245 + 12345) >> 3;
	for (int k = 1; k < N; k++) {
		memcpy(snaps[k], snaps[k - 1], SZ);
		for (int c = 0; c < 20; c++) { r = r * 1103515245 + 12345; snaps[k][(r >> 8) % SZ] ^= (uint8_t)(r >> 20) | 1; }		// a few bytes change
	}
	CHECK(rewind_init(SZ, 1 << 20, 100), "rewind: set up");
	for (int k = 0; k < N; k++) rewind_push(snaps[k]);
	int exact = 1, popped = 0;
	for (int k = N - 1; k >= 0; k--) { if (!rewind_pop(out) || memcmp(out, snaps[k], SZ)) exact = 0; popped++; }
	CHECK(exact && popped == N && !rewind_pop(out), "rewind: %d snapshots come back exactly, newest first, then none", N);
	// a tight budget: the oldest go, the newest still come back right
	CHECK(rewind_init(SZ, 600, 100), "rewind: set up with a small budget");
	for (int k = 0; k < N; k++) rewind_push(snaps[k]);
	int steps = rewind_steps(), ok = 1;
	CHECK(steps > 1 && steps < N && rewind_bytes() <= 600, "rewind: within its budget (%d steps, %u bytes)", steps, (unsigned)rewind_bytes());
	for (int k = N - 1; k > N - 1 - steps; k--) if (!rewind_pop(out) || memcmp(out, snaps[k], SZ)) ok = 0;
	CHECK(ok && !rewind_pop(out), "rewind: the ones kept are the newest, exact");
	// the same state again and again costs nothing; clear forgets everything
	rewind_init(SZ, 1 << 20, 10);
	for (int k = 0; k < 30; k++) rewind_push(snaps[0]);
	CHECK(rewind_steps() == 10 && rewind_bytes() == 0, "rewind: a still game takes no memory (%d steps)", rewind_steps());
	rewind_clear();
	CHECK(rewind_steps() == 0 && !rewind_pop(out), "rewind: cleared");
	rewind_free();
}

// Game Boy and Game Boy Color games: told apart from GBA ones, their own picture size, saves and states
// a game the Game Boy Color has colours for (its header made to match Alleyway's entry in mGBA's table:
// background, both sprite palettes PAL9, its lightest 0x7E74): those colours on screen, kept over a reset
static void Test_Gbc_Colours(const char *path)
{
	size_t n;
	char err[256] = "";
	uint8_t *rom = Read(path, &n);
	if (!rom || !emu_init(rom, n, NULL, 0, NULL, 0, err, sizeof(err))) { CHECK(0, "gbc colours: %s starts (%s)", path, err); free(rom); return; }
	CHECK(emu_palettes() && emu_gbc_colours(), "gbc colours: the Game Boy Color's table has this game");
	#define IS_7E74(c) ((((c) >> 3) & 31) == 0x14 && (((c) >> 11) & 31) == 0x13 && (((c) >> 19) & 31) == 0x1F)
	emu_use_gbc_colours();
	emu_run_frame(0);
	uint32_t c = emu_frame()[70 * EMU_STRIDE + 80];
	CHECK(IS_7E74(c), "gbc colours: the game in them (%08x)", (unsigned)c);
	emu_reset();
	emu_run_frame(0);
	c = emu_frame()[70 * EMU_STRIDE + 80];
	CHECK(IS_7E74(c), "gbc colours: still after a reset (%08x)", (unsigned)c);
	emu_set_palette(colour_shades[SHADES_GREEN]);
	emu_run_frame(0);
	c = emu_frame()[70 * EMU_STRIDE + 80];
	CHECK(!IS_7E74(c), "gbc colours: and shades picked after them replace them");
	#undef IS_7E74
	emu_shutdown();
	free(rom);
	// the menu: a fourth choice for such a game, three for any other
	menu_t m = {0};
	menu_open(&m);
	m.cursor = 6; m.colours = COLOURS_SHADES; m.shades = SHADES_POCKET; m.gbc_ok = 1;
	menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_RIGHT) == MENU_OPTIONS && m.shades == SHADES_GBC, "gbc colours: offered after Pocket");
	menu_input(&m, 0);
	m.gbc_ok = 0; m.shades = SHADES_POCKET;
	CHECK(menu_input(&m, PAD_RIGHT) == MENU_OPTIONS && m.shades == SHADES_GREY, "gbc colours: not offered for a game without them");
}

// a GBA cartridge's save chip and clock, as set in the Windows app: applied, kept over a reset, nothing for a Game Boy game
static void Test_Cartridge(const uint8_t *gba, size_t n, const char *gb_path)
{
	char err[256] = "";
	if (!emu_init(gba, n, NULL, 0, NULL, 0, err, sizeof(err))) { CHECK(0, "cartridge: the GBA test ROM starts (%s)", err); return; }
	CHECK(emu_cartridge(SAVE_FLASH1M, RTC_ON) && !strcmp(emu_save_type(), "Flash 128 KB") && emu_has_rtc(), "cartridge: Flash 128 KB and a clock, as set (%s)", emu_save_type());
	for (int f = 0; f < 30; f++) emu_run_frame(0);
	emu_reset();
	CHECK(!strcmp(emu_save_type(), "Flash 128 KB") && emu_has_rtc(), "cartridge: still after a reset (mGBA's own detection doesn't win back)");
	emu_cartridge(SAVE_EEPROM, RTC_OFF);
	CHECK(!strcmp(emu_save_type(), "EEPROM 8 KB") && !emu_has_rtc(), "cartridge: EEPROM, no clock");
	size_t ss = emu_state_size();
	uint8_t *st = malloc(ss);
	CHECK(st && emu_state_save(st) && emu_state_load(st), "cartridge: a state saves and loads with them");
	// a state saved under other settings (mGBA's guess, before the player set them): loading it brings
	// its own save chip and clock back, and the ones set win again
	emu_cartridge(SAVE_FLASH512, RTC_OFF);
	if (st) emu_state_save(st);
	emu_cartridge(SAVE_FLASH1M, RTC_ON);
	CHECK(st && emu_state_load(st) && !strcmp(emu_save_type(), "Flash 128 KB") && emu_has_rtc(),
		"cartridge: a state saved with Flash 64 KB and no clock loads with the ones set (%s, clock %d)", emu_save_type(), emu_has_rtc());
	free(st);
	emu_shutdown();
	size_t gn;
	uint8_t *gb = Read(gb_path, &gn);
	if (gb && emu_init(gb, gn, NULL, 0, NULL, 0, err, sizeof(err))) { CHECK(!emu_cartridge(SAVE_FLASH1M, RTC_ON), "cartridge: nothing to set for a Game Boy game"); emu_shutdown(); }
	free(gb);
}

static void Test_GameBoy(const char *gb_path, const char *gbc_path, const uint8_t *gba, size_t gba_len)
{
	size_t n, n2;
	uint8_t *gb = Read(gb_path, &n), *gbc = Read(gbc_path, &n2);
	char err[256] = "";
	if (!gb || !gbc) { CHECK(0, "gb: test ROMs at %s, %s", gb_path, gbc_path); return; }
	static uint8_t zeros[32768];
	CHECK(emu_rom_kind(gba, gba_len) == EMU_GBA && emu_rom_kind(gb, n) == EMU_GB && emu_rom_kind(gbc, n2) == EMU_GB && emu_rom_kind(zeros, sizeof(zeros)) == EMU_NONE,
		"gb: GBA, Game Boy and Game Boy Color ROMs told apart, a non-ROM none of them");
	CHECK(emu_init(gb, n, NULL, 0, NULL, 0, err, sizeof(err)), "gb: a Game Boy game starts (%s)", err);
	CHECK(emu_width() == 160 && emu_height() == 144 && !strcmp(emu_system(), "GB"), "gb: its picture is 160x144, the system GB (%dx%d %s)", emu_width(), emu_height(), emu_system());
	for (int f = 0; f < 60; f++) emu_run_frame(0);
	size_t slen = 0;
	uint8_t *save = emu_save_copy(&slen);
	CHECK(save && slen >= 8192 && save[0] == 0x42 && save[1] == 0x43 && save_check_gb(save, slen) == SAVE_OK, "gb: its cartridge RAM is the battery save, written and judged whole (%u bytes)", (unsigned)slen);
	free(save);
	// a state: saved and loaded; its thumbnail the 10:9 picture between dark bars
	size_t ss = emu_state_size(), flen;
	uint8_t *st = malloc(ss);
	CHECK(st && emu_state_save(st), "gb: a state is saved (%u bytes)", (unsigned)ss);
	for (int f = 0; f < 30; f++) emu_run_frame(0);
	CHECK(st && emu_state_load(st), "gb: and loaded again");
	uint8_t *file = statefile_make(emu_frame(), 1, 1763300000, st, ss, &flen);
	slot_info_t info;
	char serr[96];
	int got = file && statefile_info(file, flen, 1, &info, serr, sizeof(serr));
	CHECK(got && info.thumb[26 * THUMB_W + 2] == 0xff11161du && info.thumb[26 * THUMB_W + THUMB_W - 3] == 0xff11161du && info.thumb[26 * THUMB_W + THUMB_W / 2] != 0xff11161du,
		"gb: the state's thumbnail is the picture in its own shape, bars beside it");
	free(file);
	// its shades: the picture (all the lightest, a blank screen) in the ones picked, at once and after a
	// state loads (the state holds the shades it was saved with)
	{
		#define SHADE_IS(c, rgb) ((((c) >> 3) & 31) == (((rgb) >> 19) & 31) && (((c) >> 11) & 31) == (((rgb) >> 11) & 31) && (((c) >> 19) & 31) == (((rgb) >> 3) & 31))
		CHECK(emu_palettes() && !emu_super_game_boy() && !emu_gbc_colours(), "gb: an original Game Boy game's shades can be picked (the Game Boy Color has none of its own for this one)");
		emu_set_palette(colour_shades[SHADES_GREEN]);
		emu_run_frame(0);
		uint32_t c = emu_frame()[70 * EMU_STRIDE + 80];
		CHECK(SHADE_IS(c, colour_shades[SHADES_GREEN][0]), "gb: green shades show (%08x)", (unsigned)c);
		emu_set_palette(colour_shades[SHADES_POCKET]);
		CHECK(emu_state_load(st), "gb: a state loads over picked shades");
		emu_run_frame(0);
		c = emu_frame()[70 * EMU_STRIDE + 80];
		CHECK(SHADE_IS(c, colour_shades[SHADES_POCKET][0]), "gb: the picked shades stay after a state loads (%08x)", (unsigned)c);
		emu_reset();
		emu_run_frame(0);
		c = emu_frame()[70 * EMU_STRIDE + 80];
		CHECK(SHADE_IS(c, colour_shades[SHADES_POCKET][0]), "gb: and after a reset (%08x)", (unsigned)c);
		#undef SHADE_IS
	}
	free(st);
	emu_shutdown();
	// a Game Boy Color game
	CHECK(emu_init(gbc, n2, NULL, 0, NULL, 0, err, sizeof(err)) && !strcmp(emu_system(), "GBC") && emu_width() == 160, "gb: a Game Boy Color game starts, the system GBC (%s)", err);
	CHECK(!emu_palettes() && !emu_super_game_boy(), "gb: a Color game has its own colours (no shades to pick)");
	for (int f = 0; f < 10; f++) emu_run_frame(0);
	emu_shutdown();
	// a title of all 16 letters (an original Game Boy's header has room for them): none cut
	{
		uint8_t *t = malloc(n);
		memcpy(t, gb, n);
		memcpy(t + 0x134, "SIXTEENLETTERSGB", 16);
		uint8_t x = 0;
		for (int i = 0x134; i < 0x14D; i++) x = (uint8_t)(x - t[i] - 1);
		t[0x14D] = x;
		char title[17];
		CHECK(emu_init(t, n, NULL, 0, NULL, 0, err, sizeof(err)), "gb: a 16-letter title starts (%s)", err);
		emu_game_title(title);
		CHECK(!strcmp(title, "SIXTEENLETTERSGB"), "gb: its title whole (\"%s\")", title);
		emu_shutdown();
		free(t);
	}
	// a GBA BIOS given to a Game Boy game is left out, not refused
	static uint8_t bios[16384];
	CHECK(emu_init(gb, n, bios, sizeof(bios), NULL, 0, err, sizeof(err)) && !strcmp(emu_bios_used(), "HLE"), "gb: gba_bios.bin is left out for a Game Boy game (%s)", err);
	emu_shutdown();
	// cartridge RAM sizes: 256 B to 128 KB, a clock record after some
	static uint8_t sv[131072 + 64];
	memset(sv, 0, sizeof(sv));
	sv[10] = 1;
	CHECK(save_check_gb(sv, 8192) == SAVE_OK && save_check_gb(sv, 8192 + 48) == SAVE_OK && save_check_gb(sv, 32768 + 44) == SAVE_OK && save_check_gb(sv, 512) == SAVE_OK
		&& save_check_gb(sv, 256) == SAVE_OK && save_check_gb(sv, 2048) == SAVE_OK && save_check_gb(sv, 131072) == SAVE_OK,
		"gb: save check: cartridge RAM sizes, with or without a clock record");
	CHECK(save_check_gb(sv, 1000) == SAVE_DAMAGED && save_check_gb(sv, 8192 + 100) == SAVE_DAMAGED && save_check_gb(NULL, 0) == SAVE_MISSING, "gb: save check: odd sizes are damaged");
	memset(sv, 0xff, 8192);
	CHECK(save_check_gb(sv, 8192) == SAVE_BLANK, "gb: save check: a blank one");
	free(gb);
	free(gbc);
}

static void Test_Ring(void)
{
	static ring_t r;
	int16_t in[200], out[200];
	for (int i = 0; i < 200; i++) in[i] = i;
	int total_ok = 1;
	for (int round = 0; round < 1000; round++) {	// wraps the indices many times
		ring_write(&r, in, 100);
		int got = ring_read(&r, out, 100);
		if (got != 100 || memcmp(in, out, sizeof(in))) total_ok = 0;
	}
	CHECK(total_ok, "ring: 1000 writes and reads, wrapping, intact");
	CHECK(ring_fill(&r) == 0, "ring: empty after");
}

// the standalone launcher's list: which files are games, their names, the order, the saves' folder, the pad
static void Test_Library(void)
{
	library_t l;
	memset(&l, 0, sizeof(l));
	CHECK(library_kind("a.GBA") == LIB_GBA && library_kind("b.gb") == LIB_GB && library_kind("c.Gbc") == LIB_GBC && library_kind("d.mb") == LIB_GBA
		&& !library_kind("e.zip") && !library_kind("gba") && !library_kind(".gba") && !library_kind("f.gba.txt"), "library: ROMs by their extension");
	library_add(&l, "/dev_hdd0/ROMS/GBA", "zelda.gba", "HDD");
	library_add(&l, "/dev_hdd0/ROMS/GB", "Alleyway.gb", "HDD");
	library_add(&l, "/dev_usb000/ROMS", "._Alleyway.gb", "USB 0");
	library_add(&l, "/dev_usb000/ROMS", "notes.txt", "USB 0");
	library_add(&l, "/dev_usb000/ROMS", "Bomber.gbc", "USB 0");
	library_add(&l, "/dev_hdd0/ROMS/GBA", "zelda.gba", "HDD");		// (the same file seen twice)
	CHECK(l.count == 4, "library: games added, the rest skipped (%d)", l.count);
	l.cursor = 3;		// (zelda's second sighting)
	library_sort(&l);
	CHECK(l.count == 3 && !strcmp(l.games[0].name, "Alleyway") && !strcmp(l.games[1].name, "Bomber") && !strcmp(l.games[2].name, "zelda")
		&& !strcmp(l.games[2].path, "/dev_hdd0/ROMS/GBA/zelda.gba") && l.cursor == 2, "library: A to Z in any case, once each, the cursor kept (%d)", l.cursor);
	CHECK(library_find(&l, "/dev_usb000/ROMS/Bomber.gbc") == 1 && library_find(&l, "/nowhere.gba") == -1, "library: found by path");
	char n[100];
	library_save_name("/dev_hdd0/ROMS/GBA/Pocket: Hero.gba", n, sizeof(n));
	CHECK(!strcmp(n, "Pocket_ Hero.gba"), "library: saves folder \"%s\"", n);
	library_save_name("/x/..", n, sizeof(n));
	CHECK(!strcmp(n, "_game"), "library: never .. (\"%s\")", n);
	char longname[300];
	memset(longname, 0, sizeof(longname));
	for (int i = 0; i < 60; i++) strcat(longname, "\xc3\xa9");		// (120 bytes of two-byte letters)
	library_save_name(longname, n, sizeof(n));
	CHECK(strlen(n) == 96 && ((unsigned char)n[95] & 0xc0) == 0x80, "library: a long name cut on a whole letter (%u bytes)", (unsigned)strlen(n));
	for (int i = 0; i < 10; i++) strcat(longname, "\xc3\xa9");		// (140 bytes: past the 127 a name keeps)
	strcat(longname, ".gba");
	library_clear(&l);
	library_add(&l, "/d", longname, "HDD");
	CHECK(l.count == 1 && strlen(l.games[0].name) == 126, "library: a long name cut on a whole letter (%u bytes)", (unsigned)strlen(l.games[0].name));
	// the pad: down past the end comes round; a page; the held X that left a game isn't a press
	library_clear(&l);
	for (int i = 0; i < 30; i++) { char f[16]; snprintf(f, sizeof(f), "g%02d.gba", i); library_add(&l, "/d", f, "HDD"); }
	library_sort(&l);
	library_pick(&l, 0);
	library_open(&l);
	CHECK(library_input(&l, PAD_CROSS) == LIB_NOTHING && library_input(&l, 0) == LIB_NOTHING, "library: a button held as it opens isn't a press");
	library_input(&l, PAD_UP);
	CHECK(l.cursor == 29 && l.top == 30 - LIB_ROWS, "library: up from the top goes to the bottom (%d, top %d)", l.cursor, l.top);
	library_input(&l, 0);
	library_input(&l, PAD_L1);
	library_input(&l, 0);
	CHECK(l.cursor == 29 - LIB_ROWS && l.top <= l.cursor, "library: L1 a page up (%d)", l.cursor);
	CHECK(library_input(&l, PAD_CROSS) == LIB_PLAY && library_input(&l, 0) == LIB_NOTHING, "library: X plays");
	CHECK(library_input(&l, PAD_TRIANGLE) == LIB_RESCAN && library_input(&l, 0) == LIB_NOTHING && library_input(&l, PAD_CIRCLE) == LIB_QUIT, "library: triangle looks again, O quits");
	l.circle_confirms = 1;
	library_input(&l, 0);
	CHECK(library_input(&l, PAD_CIRCLE) == LIB_PLAY, "library: O plays on a console that confirms with O");
	library_free(&l);
}

int main(int argc, char **argv)
{
	size_t n;
	unsigned char *rom = Read(argv[1], &n);
	char err[256] = "";
	// (FONTS=launcher/fonts LANGCODE=fr: the menu pictures in TrueType, in a language)
	if (getenv("FONTS")) text_init(getenv("FONTS"));
	if (getenv("LANGCODE")) lang_set(getenv("LANGCODE"));
	Test_Config();
	Test_Ring();
	Test_Rewind();
	Test_Library();
	if (!rom) { printf("FAIL no ROM at %s\n", argv[1]); return 1; }

	CHECK(emu_init(rom, n, NULL, 0, NULL, 0, err, sizeof(err)), "emu: starts (%s)", err);
	char title[17], code[16];
	emu_game_title(title);
	emu_game_code(code);
	CHECK(!strcmp(title, "GBAFORGETEST") && !strcmp(code, "AGB-ZGFT"), "emu: header title \"%s\" code \"%s\"", title, code);
	CHECK(!strcmp(emu_bios_used(), "HLE"), "emu: HLE BIOS");
	emu_shutdown();
	// an empty ROM file, or one shorter than a header: not a game (not "out of memory")
	{
		static const uint8_t none[1];
		char e[256] = "";
		CHECK(!emu_init(none, 0, NULL, 0, NULL, 0, e, sizeof(e)) && strstr(e, "isn't a GBA") && !strstr(e, "memory"), "emu: a 0-byte ROM isn't a game: %s", e);
		e[0] = 0;
		CHECK(!emu_init(rom, 0xBF, NULL, 0, NULL, 0, e, sizeof(e)) && strstr(e, "isn't a GBA"), "emu: nor one shorter than a header: %s", e);
	}
	CHECK(emu_init(rom, n, NULL, 0, NULL, 0, err, sizeof(err)), "emu: starts again (%s)", err);

	int16_t pcm[4096 * 2];
	long samples = 0;
	for (int f = 0; f < 120; f++) {
		emu_run_frame(0);
		int k;
		while ((k = emu_audio_read(pcm, 4096)) > 0) samples += k;
	}
	const uint32_t *px = emu_frame();
	printf("    pixel 0,0 = %08x, 239,159 = %08x\n", px[0], px[159 * EMU_STRIDE + 239]);
	CHECK((px[0] & 0xffffff) == 0x0000ff && (px[159 * EMU_STRIDE + 239] & 0xffffff) == 0x0000ff, "emu: the screen is red (0x00BBGGRR)");
	samples = 0;		// (steady state: the first frames include the resampler's start-up)
	for (int f = 0; f < 600; f++) {
		emu_run_frame(0);
		int k;
		while ((k = emu_audio_read(pcm, 4096)) > 0) samples += k;
	}
	double per_frame = samples / 600.0;
	CHECK(per_frame > 798 && per_frame < 802, "emu: %.2f sound frames per frame at the 60 Hz rate (want 800 +-2)", per_frame);

	// A pressed for 5 frames: green while held, one press counted
	for (int f = 0; f < 5; f++) emu_run_frame(EMU_KEY_A);
	CHECK((emu_frame()[0] & 0xffffff) == 0x00ff00, "emu: green while A is held (%08x)", emu_frame()[0]);
	for (int f = 0; f < 5; f++) emu_run_frame(0);

	// the save settles a few frames after the last write; mGBA then syncs
	int pending = 0;
	for (int f = 0; f < 300 && !pending; f++) { emu_run_frame(0); pending = emu_save_pending(); }
	CHECK(pending, "emu: the save was synced after the writes settled");
	size_t slen;
	uint8_t *save = emu_save_copy(&slen);
	CHECK(save && slen == 32768 && save[0] == 0x42 && save[1] == 0x43 && save[2] == 1,
		"emu: save copy %u bytes, %02x %02x %02x (want 32768, 42 43 01)", (unsigned)slen, save ? save[0] : 0, save ? save[1] : 0, save ? save[2] : 0);

	// a state: save, change the game (another press), load: the press is undone
	size_t ss = emu_state_size();
	void *st = malloc(ss);
	CHECK(ss > 0 && emu_state_save(st), "emu: state saved (%u bytes)", (unsigned)ss);
	for (int f = 0; f < 3; f++) emu_run_frame(EMU_KEY_A);
	CHECK((emu_frame()[0] & 0xffffff) == 0x00ff00, "emu: green again");
	CHECK(emu_state_load(st), "emu: state loaded");
	// the same through a state file: made, read back, refused for another ROM
	size_t flen;
	uint8_t *file = statefile_make(emu_frame(), 0x12345678, 1763300000, st, ss, &flen);
	slot_info_t info;
	const uint8_t *inner;
	char serr[128] = "";
	CHECK(file && statefile_info(file, flen, 0x12345678, &info, serr, sizeof(serr)) && info.used && info.saved == 1763300000,
		"state file: header read back (%u bytes)", (unsigned)flen);
	CHECK((info.thumb[0] & 0xffffff) == 0x00ff00 || (info.thumb[0] & 0xffffff) == 0xff0000, "state file: thumbnail is the picture (%08x)", info.thumb[0]);
	CHECK(statefile_info(file, STATE_HEAD_BYTES, 0x12345678, &info, serr, sizeof(serr)), "state file: the menu's partial read is enough");
	CHECK(statefile_core_size(file, STATE_HEAD_BYTES) == ss && statefile_core_size((const uint8_t *)"nope", 4) == 0, "state file: the core state's size from the header alone");
	CHECK(statefile_state(file, flen, 0x12345678, ss, &inner, serr, sizeof(serr)) && !memcmp(inner, st, ss), "state file: the core state inside is intact");
	CHECK(!statefile_state(file, flen, 0x87654321, ss, &inner, serr, sizeof(serr)), "state file: another game's state is refused: %s", serr);
	CHECK(!strcmp(statefile_why(), "saved from another game"), "state file: the player's reason for it: %s", statefile_why());
	CHECK(!statefile_state(file, flen - 10, 0x12345678, ss, &inner, serr, sizeof(serr)), "state file: a cut-short file is refused: %s", serr);
	CHECK(!strcmp(statefile_why(), "the file is damaged"), "state file: the player's reason for it: %s", statefile_why());
	// format 2: a checksum over the core state; format 1 (none) still loads; format 0 is damage
	file[STATE_HEAD_BYTES + ss / 2] ^= 0x40;
	CHECK(!statefile_state(file, flen, 0x12345678, ss, &inner, serr, sizeof(serr)) && !strcmp(statefile_why(), "the file is damaged"), "state file: a changed byte in the state is refused: %s", serr);
	file[7] = 1;
	CHECK(statefile_state(file, flen, 0x12345678, ss, &inner, serr, sizeof(serr)), "state file: a format 1 state (no checksum) still loads");
	file[STATE_HEAD_BYTES + ss / 2] ^= 0x40;
	file[7] = 0;
	CHECK(!statefile_info(file, flen, 0x12345678, &info, serr, sizeof(serr)) && !strcmp(statefile_why(), "the file is damaged"), "state file: format 0 is damage, not a newer launcher's: %s", serr);
	file[7] = 3;
	CHECK(!statefile_info(file, flen, 0x12345678, &info, serr, sizeof(serr)) && !strcmp(statefile_why(), "made by a newer launcher"), "state file: format 3 is a newer launcher's");
	file[7] = STATE_VERSION;
	free(file);
	emu_run_frame(0);
	CHECK((emu_frame()[0] & 0xffffff) == 0x0000ff, "emu: red after loading the state");
	emu_shutdown();

	// the save comes back: start again with it, the game reads its own writes
	CHECK(emu_init(rom, n, NULL, 0, save, slen, err, sizeof(err)), "emu: starts again with the save (%s)", err);
	for (int f = 0; f < 10; f++) emu_run_frame(0);
	size_t slen2;
	uint8_t *save2 = emu_save_copy(&slen2);
	CHECK(save2 && slen2 == slen && save2[2] == 1, "emu: the save survived the restart");
	emu_shutdown();

	// not a ROM
	memset(rom, 0, 0x100);
	CHECK(!emu_init(rom, n, NULL, 0, NULL, 0, err, sizeof(err)), "emu: a non-ROM is refused: %s", err);

	// save files: whole, blank, odd sizes
	{
		static uint8_t sv[131072 + 16];
		memset(sv, 0xff, sizeof(sv));
		CHECK(save_check(sv, 32768) == SAVE_BLANK && save_check(NULL, 0) == SAVE_MISSING && save_check(sv, 1000) == SAVE_DAMAGED, "save check: blank, missing, odd size");
		sv[100] = 0x42;
		CHECK(save_check(sv, 32768) == SAVE_OK && save_check(sv, 65536 + 16) == SAVE_OK && save_check(sv, 512) == SAVE_OK, "save check: real saves, with or without the clock record");
	}

	// the menu: opens on Resume, the opening button doesn't count, down/OK walk it
	menu_t m;
	memset(&m, 0, sizeof(m));
	menu_open(&m);
	CHECK(menu_input(&m, PAD_L2) == MENU_NOTHING && m.open, "menu: the button that opened it is ignored");
	menu_input(&m, 0);
	menu_input(&m, PAD_DOWN); menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_CROSS) == MENU_SAVE, "menu: Save state");
	menu_input(&m, 0);
	menu_input(&m, PAD_RIGHT); menu_input(&m, 0);
	CHECK(m.slot == 1, "menu: right picks slot 2");
	for (int i = 0; i < 8; i++) { menu_input(&m, PAD_DOWN); menu_input(&m, 0); }
	CHECK(menu_input(&m, PAD_CROSS) == MENU_NOTHING && m.reset_armed, "menu: Reset asks first");
	menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_CROSS) == MENU_RESET && !m.open, "menu: Reset on the second press, menu closed");
	menu_open(&m); menu_input(&m, 0); menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_CIRCLE) == MENU_RESUME && !m.open, "menu: O goes back to the game");
	// a direction held as the menu opens (the game was walking) doesn't move or repeat the cursor
	menu_open(&m);
	for (int f = 0; f < 120; f++) menu_input(&m, PAD_DOWN | (f < 2 ? PAD_L2 : 0));
	CHECK(m.open && m.cursor == 0, "menu: a direction held as it opens doesn't scroll (cursor %d)", m.cursor);
	menu_input(&m, 0);
	menu_input(&m, PAD_DOWN);
	CHECK(m.cursor == 1, "menu: once let go, it moves the cursor");
	// Start + Select: together (or one then the other within the grace) open the menu and the game
	// sees neither; a lone tap or hold still reaches the game, a little late
	{
		menu_combo_t c = {0};
		uint32_t g, prev = 0, seen = 0;
		int opened = 0;
		#define FRAME(h) do { uint32_t h_ = (h); opened |= menu_combo(&c, h_, h_ & ~prev, &g); seen |= g; prev = h_; } while (0)
		FRAME(PAD_START | PAD_SELECT);
		CHECK(opened && !(seen & (PAD_START | PAD_SELECT)), "combo: Start + Select together open the menu, the game sees neither");
		memset(&c, 0, sizeof(c)); prev = seen = 0; opened = 0;
		FRAME(PAD_SELECT); FRAME(PAD_SELECT); FRAME(PAD_SELECT | PAD_START);
		CHECK(opened && !(seen & (PAD_START | PAD_SELECT)), "combo: Select then Start two frames later: the menu, the game saw neither");
		memset(&c, 0, sizeof(c)); prev = seen = 0; opened = 0;
		FRAME(PAD_START); FRAME(0); FRAME(0); FRAME(0);
		CHECK(!opened && (seen & PAD_START), "combo: a one-frame Start tap still reaches the game");
		memset(&c, 0, sizeof(c)); prev = seen = 0; opened = 0;
		int first = -1;
		for (int f = 0; f < 10; f++) { FRAME(PAD_START | PAD_SQUARE); if ((g & PAD_START) && first < 0) first = f; }
		CHECK(!opened && first == COMBO_GRACE && (g & PAD_SQUARE), "combo: Start held alone reaches the game after %d frames (at %d), other buttons at once", COMBO_GRACE, first);
		// A + B + Start + Select (the soft reset): no menu, the game gets all four at once
		memset(&c, 0, sizeof(c)); prev = seen = 0; opened = 0;
		FRAME(PAD_CROSS | PAD_CIRCLE); FRAME(PAD_CROSS | PAD_CIRCLE | PAD_START);
		CHECK(!opened && (g & PAD_START), "combo: with A + B held, Start is the game's at once");
		FRAME(PAD_CROSS | PAD_CIRCLE | PAD_START | PAD_SELECT);
		CHECK(!opened && (g & (PAD_START | PAD_SELECT)) == (PAD_START | PAD_SELECT), "combo: A + B + Start + Select reach the game (its soft reset), no menu");
		// a Start tap handed back, then Cross pressed: the game still gets both of the tap's frames
		memset(&c, 0, sizeof(c)); prev = seen = 0; opened = 0;
		int tapped = 0;
		FRAME(PAD_START); FRAME(0); tapped += (g & PAD_START) != 0;
		FRAME(PAD_CROSS); tapped += (g & PAD_START) != 0;
		FRAME(PAD_CROSS); tapped += (g & PAD_START) != 0;
		CHECK(!opened && tapped == 2, "combo: a Start tap owed to the game isn't lost to a Cross press (%d frames of it)", tapped);
		// and a Start held back, let go as Cross comes: a tap, not nothing
		memset(&c, 0, sizeof(c)); prev = seen = 0; opened = 0;
		FRAME(PAD_START); FRAME(PAD_CROSS); FRAME(PAD_CROSS); FRAME(0);
		CHECK(!opened && (g & PAD_START) == 0 && (seen & PAD_START), "combo: a held-back Start let go as Cross is pressed still reaches the game");
		#undef FRAME
	}

	// Colours: an original Game Boy game's three shades round; a GBA / Color game's Vivid, Original;
	// a Super Game Boy game's own (nothing to change)
	m.open = 1; m.cursor = 6; m.colours = COLOURS_SHADES; m.shades = 0;
	menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_LEFT) == MENU_OPTIONS && m.shades == SHADES_POCKET, "menu: Colours left wraps to Pocket");
	menu_input(&m, 0);
	m.colours = COLOURS_LOOK; m.look = 0;
	CHECK(menu_input(&m, PAD_CROSS) == MENU_OPTIONS && m.look == LOOK_ORIGINAL, "menu: Colours: Original");
	menu_input(&m, 0);
	m.colours = COLOURS_SGB;
	CHECK(menu_input(&m, PAD_RIGHT) == MENU_NOTHING && m.look == LOOK_ORIGINAL, "menu: a Super Game Boy game's colours stay");
	menu_input(&m, 0);
	// Fast-forward: x2, x3, Max while held, then toggled
	m.cursor = 7; m.ff_speed = 0; m.ff_toggle = 0;
	CHECK(menu_input(&m, PAD_RIGHT) == MENU_OPTIONS && m.ff_speed == 2 && m.ff_toggle, "menu: Fast-forward after Max-hold: x2, toggle");
	menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_LEFT) == MENU_OPTIONS && m.ff_speed == 0 && !m.ff_toggle, "menu: and back");
	menu_input(&m, 0);
	// Language: the console's, then each of the seventeen, round and round; inert without the fonts
	m.cursor = 8; m.languages_ok = 1; m.language = 0;
	menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_RIGHT) == MENU_LANGUAGE && m.language == 1, "menu: Language right picks the first language");
	menu_input(&m, 0); menu_input(&m, PAD_LEFT); menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_LEFT) == MENU_LANGUAGE && m.language == lang_choice_count, "menu: Language left wraps to the last (%d)", m.language);
	CHECK(!strcmp(lang_choices[11].code, "ar") && lang_has("ar") && lang_has("id"), "menu: Arabic and Indonesian can be picked");
	CHECK(!strcmp(lang_for_ps3(10), "zh-Hant") && !strcmp(lang_for_ps3(11), "zh") && lang_has("zh-Hant") && lang_choice_count == 17, "lang: a console set to Traditional Chinese gets it (Simplified: Simplified)");
	CHECK(!strcmp(lang_for_ps3(15), "da") && !strcmp(lang_for_ps3(14), "da") && !strcmp(lang_for_ps3(12), "en"), "lang: a Norwegian console gets Danish (Finnish, Swedish: English)");
	m.languages_ok = 0; menu_input(&m, 0);
	CHECK(menu_input(&m, PAD_RIGHT) == MENU_NOTHING && m.language == lang_choice_count, "menu: no fonts, no language change (English only)");
	m.open = 0;
	static overlay_t ov;
	static slot_info_t sl[STATE_SLOTS];
	menu_open(&m);
	// slot 1 holds the state saved above (its thumbnail), slot 2 is picked and empty
	{
		static uint32_t frame[EMU_STRIDE * EMU_H];		// (the core is shut down: its picture is gone)
		for (int i = 0; i < EMU_STRIDE * EMU_H; i++) frame[i] = 0x0000ff00 + (i & 0xff);
		uint8_t *f2 = statefile_make(frame, 1, 1763300000, st, ss, &flen);
		statefile_info(f2, flen, 1, &sl[0], serr, sizeof(serr));
		free(f2);
	}
	m.cursor = 1;
	menu_draw(&m, &ov, "Pocket Hero Adventure", sl, 0, 59.9, 3.2);
	if (getenv("MENU_RAW")) { FILE *f = fopen(getenv("MENU_RAW"), "wb"); fwrite(ov.px, 4, OV_W * OV_H, f); fclose(f); }
	char left[96];
	snprintf(left, sizeof(left), tr("Left on %s."), "2026-11-16 14:32");
	menu_draw_prompt(&ov, tr("Continue where you left off?"), left, NULL, sl[0].thumb, tr("Continue"), tr("Start from the beginning"), 0);
	CHECK(ov.visible, "prompt: drawn");
	if (getenv("PROMPT_RAW")) { FILE *f = fopen(getenv("PROMPT_RAW"), "wb"); fwrite(ov.px, 4, OV_W * OV_H, f); fclose(f); }
	menu_draw_note(&ov, "Saved to slot 2", 1);
	if (getenv("NOTE_RAW")) { FILE *f = fopen(getenv("NOTE_RAW"), "wb"); fwrite(ov.px, 4, OV_W * OV_H, f); fclose(f); }
	CHECK(ov.visible && ov.px[90 * OV_W + 160] != 0, "menu: drawn on the overlay");
	if (text_ok()) {
		// Arabic: the overlay mirrored, a note at the bottom right (not left)
		const char *was = lang_code(0);
		char keep[8];
		snprintf(keep, sizeof(keep), "%s", was);
		lang_set("ar");
		ov_clear(&ov);
		menu_draw_note(&ov, tr("Loaded slot %d"), 1);
		int y = OV_H - 14 * OV_UNIT;
		CHECK(ov.px[y * OV_W + OV_W - 10 * OV_UNIT] != 0 && ov.px[y * OV_W + 10 * OV_UNIT] == 0, "overlay: Arabic is mirrored (the note at the right)");
		lang_set("en");
		ov_clear(&ov);
		menu_draw_note(&ov, "Loaded slot 1", 1);
		CHECK(ov.px[y * OV_W + 10 * OV_UNIT] != 0 && ov.px[y * OV_W + OV_W - 10 * OV_UNIT] == 0, "overlay: English isn't (the note at the left)");
		lang_set(keep);
	}

	if (argc > 3) {
		size_t gn;
		uint8_t *gba = Read(argv[1], &gn);		// (a fresh copy: the one above was zeroed for the non-ROM test)
		Test_GameBoy(argv[2], argv[3], gba, gba ? gn : 0);
		if (gba) Test_Cartridge(gba, gn, argv[2]);
		free(gba);
	}
	if (argc > 4) Test_Gbc_Colours(argv[4]);
	printf(fails ? "\n%d FAILED\n" : "\nall passed\n", fails);
	return fails != 0;
}
