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
#include "ring.h"

void plat_log(const char *fmt, ...)
{
	va_list ap;
	va_start(ap, fmt);
	printf("    log: ");
	vprintf(fmt, ap);
	printf("\n");
	va_end(ap);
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
	CHECK(c.frame_blend == 1, "config: frame blending on by default");
	config_defaults(&c);
	CHECK(config_parse(&c, "[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\n[video]\nframe_blend = OFF\n", err, sizeof(err)) && c.frame_blend == 0, "config: frame_blend = off");

	static const char *const bad[] = {
		"[gbaforge]\nformat = 2\n[game]\ntitle = x\ntitle_id = GBAF00001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle_id = GBAF00001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBA000001\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\nrom = ../x.gba\n",
		"[gbaforge]\nformat = 1\n[game]\ntitle = x\ntitle_id = GBAF00001\n[video]\nscale = huge\n",
		"[game]\ntitle = x\ntitle_id = GBAF00001\n",
	};
	for (unsigned i = 0; i < sizeof(bad) / sizeof(bad[0]); i++) {
		config_defaults(&c);
		err[0] = 0;
		CHECK(!config_parse(&c, bad[i], err, sizeof(err)) && err[0], "config: bad file %u refused: %s", i + 1, err);
	}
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

int main(int argc, char **argv)
{
	size_t n;
	unsigned char *rom = Read(argv[1], &n);
	char err[256] = "";
	Test_Config();
	Test_Ring();
	if (!rom) { printf("FAIL no ROM at %s\n", argv[1]); return 1; }

	CHECK(emu_init(rom, n, NULL, 0, NULL, 0, err, sizeof(err)), "emu: starts (%s)", err);
	char title[16], code[16];
	emu_game_title(title);
	emu_game_code(code);
	CHECK(!strcmp(title, "GBAFORGETEST") && !strcmp(code, "AGB-ZGFT"), "emu: header title \"%s\" code \"%s\"", title, code);
	CHECK(!strcmp(emu_bios_used(), "HLE"), "emu: HLE BIOS");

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

	printf(fails ? "\n%d FAILED\n" : "\nall passed\n", fails);
	return fails != 0;
}
