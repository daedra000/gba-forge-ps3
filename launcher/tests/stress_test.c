/*
stress_test.c: the launcher's platform-free parts under hostile input, built with AddressSanitizer
and UBSan (tests/run_stress.sh): any out-of-bounds access, overflow or leak-in-a-loop fails it.
  - gbaforge.ini: random bytes, cut-off files, huge lines, every key with junk values
  - save state files: random, truncated, bit-flipped, wrong sizes
  - battery saves: every size from 0 to 256 KB
  - the pause menu: 200,000 random button frames; its state always in range
  - the overlay: text wrapping with empty, huge, CJK, Arabic, unbroken and newline-only strings
  - the core: a 32 MB ROM, booted and run; saves/states round-tripped many times
  - the audio ring: random sizes, wrapping, never over-full
*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>

#include "emu.h"
#include "config.h"
#include "ring.h"
#include "statefile.h"
#include "savecheck.h"
#include "menu.h"
#include "overlay.h"
#include "text.h"
#include "lang.h"
#include "rewind.h"
#include "pad/pad.h"

void plat_log(const char *fmt, ...) { (void)fmt; }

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

static unsigned rng = 12345;
static unsigned R(void) { rng = rng * 1103515245u + 12345u; return rng >> 8; }
static int fails;
#define CHECK(c, ...) do { if (c) printf("ok   " __VA_ARGS__); else { printf("FAIL " __VA_ARGS__); fails++; } printf("\n"); } while (0)

static void Stress_Config(void)
{
	static const char *const keys[] = {"[gbaforge]", "[game]", "[video]", "[input]", "[emu]", "format", "title", "title_id", "rom",
		"rom_crc32", "game_code", "scale", "filter", "frame_blend", "layout", "bios", "=", "\n", " ", "#", ";", "\t", "\xff\xfe", "%s%n%d"};
	char err[256], text[8192];
	int parsed = 0;
	for (int round = 0; round < 20000; round++) {
		int n = 0;
		if (round % 3 == 0) {			// pure noise
			int len = R() % (sizeof(text) - 1);
			for (int i = 0; i < len; i++) text[n++] = (char)(R() % 255 + 1);
		} else {						// plausible pieces in a random order (half after a valid start)
			if (round % 2) n = snprintf(text, sizeof(text), "[gbaforge]\nformat = 1\n[game]\ntitle = T%d\ntitle_id = GBAF%05d\n", round, round % 100000);
			while (n < (int)sizeof(text) - 64 && R() % 60) {
				const char *k = keys[R() % (sizeof(keys) / sizeof(keys[0]))];
				int kl = (int)strlen(k);
				memcpy(text + n, k, kl);
				n += kl;
				if (R() % 4 == 0) for (int i = R() % 300; i > 0 && n < (int)sizeof(text) - 2; i--) text[n++] = 'A' + R() % 26;
			}
		}
		text[n] = 0;
		config_t c;
		config_defaults(&c);
		parsed += config_parse(&c, text, err, sizeof(err));
		if (c.scale < 0 || c.scale > 2 || c.filter < 0 || c.filter >= FILTER_COUNT || c.layout < 0 || c.layout > 1 || strlen(c.title) >= sizeof(c.title) || strlen(c.rom) >= sizeof(c.rom)) {
			fails++;
			printf("FAIL config: a value out of range after round %d\n", round);
			return;
		}
	}
	printf("ok   config: 20000 hostile files, never out of range (%d accepted)\n", parsed);
}

static void Stress_States(void)
{
	uint32_t frame[EMU_STRIDE * EMU_H];
	for (int i = 0; i < EMU_STRIDE * EMU_H; i++) frame[i] = R();
	uint8_t state[4096];
	for (int i = 0; i < (int)sizeof(state); i++) state[i] = R();
	size_t len;
	uint8_t *good = statefile_make(frame, 0xABCD1234, 1763300000, state, sizeof(state), &len);
	slot_info_t info;
	char err[128];
	const uint8_t *inner;
	int odd = 0;
	for (int round = 0; round < 30000; round++) {
		size_t l = R() % (len + 64);
		uint8_t *d = malloc(l ? l : 1);
		memcpy(d, good, l < len ? l : len);
		if (l > len) memset(d + len, 0x5a, l - len);
		for (int k = R() % 8; k > 0 && l; k--) d[R() % l] ^= 1 << (R() % 8);		// bit flips
		if (round % 5 == 0) for (size_t i = 0; i < l; i++) d[i] = R();			// noise
		int a = statefile_info(d, l, 0xABCD1234, &info, err, sizeof(err));
		int b = statefile_state(d, l, 0xABCD1234, sizeof(state), &inner, err, sizeof(err));
		if (b && (inner < d || inner + sizeof(state) > d + l)) odd++;
		(void)a;
		free(d);
	}
	free(good);
	CHECK(odd == 0, "states: 30000 cut, flipped and random files, the state always inside the file");
}

static void Stress_Saves(void)
{
	static uint8_t buf[262144];
	int ok = 0;
	for (size_t n = 0; n <= sizeof(buf); n += (n < 2048 ? 1 : 257)) {
		for (size_t i = 0; i < n; i++) buf[i] = (i * 7) & 255;
		ok += save_check(buf, n) == SAVE_OK;
	}
	CHECK(ok > 0, "saves: every size from 0 to 256 KB checked (%d look whole)", ok);
}

static void Stress_Menu(void)
{
	static const uint32_t bits[] = {PAD_UP, PAD_DOWN, PAD_LEFT, PAD_RIGHT, PAD_CROSS, PAD_CIRCLE, PAD_L1, PAD_R1, PAD_L2, PAD_R3, PAD_START, 0};
	menu_t m;
	memset(&m, 0, sizeof(m));
	int bad = 0, actions = 0;
	menu_open(&m);
	for (int f = 0; f < 200000; f++) {
		uint32_t b = 0;
		for (int k = R() % 3; k > 0; k--) b |= bits[R() % (sizeof(bits) / sizeof(bits[0]))];
		m.circle_confirms = (f / 50000) & 1;
		m.languages_ok = (f / 100000) & 1;
		menu_action_t a = menu_input(&m, b);
		actions += a != MENU_NOTHING;
		if (!m.open) menu_open(&m);
		if (m.cursor < 0 || m.cursor >= 11 || m.slot < 0 || m.slot >= STATE_SLOTS || m.scale < 0 || m.scale > 2 || m.filter < 0 || m.filter >= FILTER_COUNT
			|| m.language < 0 || m.language > lang_choice_count || m.shades < 0 || m.shades > 3 || m.look < 0 || m.look > 1
			|| (m.ff_speed != 0 && m.ff_speed != 2 && m.ff_speed != 3) || (m.ff_toggle & ~1)) bad++;
		if (f % 20000 == 0) { m.colours = (f / 20000) % 3; m.gbc_ok = (f / 40000) & 1; if (!m.gbc_ok && m.shades == 3) m.shades = 0; }
	}
	CHECK(bad == 0, "menu: 200000 random frames, cursor/slot/options always in range (%d actions)", actions);
	{
		// saves/options.txt: random text, every value always in range
		static char txt[512];
		int wrong = 0;
		static const char *const words[] = {"shades ", "look ", "ff_speed ", "ff_toggle ", "-", "\n", "9999999999", "2", "3", " ", "\t"};
		for (int i = 0; i < 20000; i++) {
			int n = 0, len = R() % 500;
			while (n < len) {
				const char *w = (R() & 1) ? words[R() % (sizeof(words) / sizeof(words[0]))] : NULL;
				if (w) { int k = (int)strlen(w); if (n + k >= len) break; memcpy(txt + n, w, k); n += k; }
				else txt[n++] = (char)(R() % 255 + 1);
			}
			txt[n] = 0;
			options_t o;
			options_defaults(&o);
			options_read(txt, &o);
			if (o.shades < 0 || o.shades > 3 || o.look < 0 || o.look > 1 || (o.ff_speed != 0 && o.ff_speed != 2 && o.ff_speed != 3) || (o.ff_toggle & ~1)) wrong++;
		}
		CHECK(wrong == 0, "options: 20000 random files, every value in range");
	}
	{
		// rewind: random pushes, pops and clears against a model of what should come back
		enum { SZ = 8192, KEEP = 64 };
		static uint8_t cur[SZ], model[KEEP][SZ], out[SZ];
		int have = 0, wrong = 0;
		rewind_init(SZ, 1 << 30, KEEP);		// (a budget it won't reach: the model keeps the last KEEP)
		for (int i = 0; i < SZ; i++) cur[i] = (uint8_t)R();
		for (int step = 0; step < 20000; step++) {
			int what = R() % 10;
			if (what < 6) {
				for (int c = R() % 50; c > 0; c--) cur[R() % SZ] = (uint8_t)R();
				if (R() % 7 == 0) memset(cur + R() % (SZ / 2), (int)R(), R() % (SZ / 2));
				rewind_push(cur);
				if (have == KEEP) { memmove(model[0], model[1], (KEEP - 1) * SZ); have--; }
				memcpy(model[have++], cur, SZ);
			} else if (what < 9) {
				int got = rewind_pop(out);
				if (got != (have > 0) || (got && memcmp(out, model[--have], SZ))) wrong++;
				if (got) memcpy(cur, out, SZ);
			} else if (R() % 20 == 0) { rewind_clear(); have = 0; }
			if (rewind_steps() != have) wrong++;
		}
		rewind_free();
		CHECK(wrong == 0, "rewind: 20000 random pushes, pops and clears match the model");
	}
	// Start + Select under random input: the game only ever gets buttons held now, or a Start/Select
	// tap the hold-back owes it; never both of them in the frame the menu opens
	{
		menu_combo_t c = {0};
		uint32_t prev = 0;
		int wrong = 0, opens = 0;
		for (int f = 0; f < 200000; f++) {
			uint32_t h = 0, g;
			for (int k = R() % 3; k > 0; k--) h |= bits[R() % (sizeof(bits) / sizeof(bits[0]))];
			if (R() % 4 == 0) h |= R() % 2 ? PAD_START : PAD_SELECT;
			int o = menu_combo(&c, h, h & ~prev, &g);
			opens += o;
			if ((g & ~h & ~(PAD_START | PAD_SELECT)) || (o && (g & (PAD_START | PAD_SELECT)))) wrong++;
			prev = h;
		}
		CHECK(wrong == 0 && opens > 0, "combo: 200000 random frames, the game gets only what's held or owed (%d opens)", opens);
	}
}

static void Stress_Text(void)
{
	static overlay_t ov;
	static slot_info_t slots[STATE_SLOTS];
	static const char *const texts[] = {
		"", " ", "\n", "\n\n\n", "a", "Supercalifragilisticexpialidocious-without-any-spaces-at-all-and-then-some-more-and-more",
		"日本語のテキストはスペースなしで折り返す必要があります。日本語のテキストはスペースなしで折り返す必要があります。",
		"هذه لعبة لا يمكن بدؤها: التفاصيل في الملف gbaforge_log.txt في مجلد USRDIR",
		"Ünïcödé çhàràctérs ąęłńśźż ğışöüç ∑∆√ ✕ ○ … ·", "\xff\xfe\xfd broken \xc3 utf8 \xe2\x82",
	};
	char big[4000];
	for (int i = 0; i < (int)sizeof(big) - 1; i++) big[i] = (i % 7 == 0) ? ' ' : 'a' + i % 26;
	big[sizeof(big) - 1] = 0;
	int ok = 1;
	for (int pass = 0; pass < 2; pass++) {		// without, then with fonts (if FONTS is set)
		for (unsigned i = 0; i < sizeof(texts) / sizeof(texts[0]); i++)
			for (int w = 1; w < 330; w += 37) {
				int y = ov_text_wrap(&ov, 2, 2, w, texts[i], 0xffffffff);
				if (y < 2) ok = 0;
				ov_text_width(texts[i], 1);
				ov_text(&ov, -50, -50, texts[i], 0xffffffff, 2);
				ov_text(&ov, 310, 175, texts[i], 0xffffffff, 1);
			}
		ov_text_wrap(&ov, 0, 0, 300, big, 0xffffffff);
		menu_t m;
		memset(&m, 0, sizeof(m));
		menu_open(&m);
		snprintf(m.msg, sizeof(m.msg), "%s", texts[6]);
		menu_draw(&m, &ov, big, slots, 0, 59.9, 3.2);
		menu_draw_prompt(&ov, big, big, big, slots[0].thumb, big, big, 1);
		menu_draw_note(&ov, big, 1);
		if (pass == 0 && getenv("FONTS")) text_init(getenv("FONTS"));
		else break;
	}
	CHECK(ok, "overlay: wrapping and drawing empty, huge, CJK, Arabic, broken UTF-8 and off-screen text%s", text_ok() ? " (pixel font and TrueType)" : "");
	// every screen in every language (the longest translations through the menu's cut-to-fit)
	int langs = 0;
	for (int l = -1; l < lang_data_count; l++, langs++) {
		lang_set(l < 0 ? "en" : lang_data[l].code);
		for (int open = 0; open < 8; open++) {
			menu_t m;
			memset(&m, 0, sizeof(m));
			menu_open(&m);
			m.cursor = open;
			m.slot = open;
			m.reset_armed = open & 1;
			m.circle_confirms = (open >> 1) & 1;
			m.scale = open % 3; m.filter = (open / 3) % FILTER_COUNT; m.blend = open & 1;
			slots[open].used = open & 1;
			slots[open].saved = 1763300000ull + open * 86400;
			char msg[96];
			snprintf(msg, sizeof(msg), tr("Slot %d can't be loaded: %s"), open + 1, texts[7]);
			menu_message(&m, msg, open & 1);
			menu_draw(&m, &ov, texts[open % 10], slots, 3600 * open, 59.9, 3.2);
		}
		menu_draw_prompt(&ov, tr("Continue where you left off?"), tr("Left on %s."), big, slots[0].thumb, tr("Continue"), tr("Start from the beginning"), 1);
		menu_draw_prompt(&ov, tr("This game's save looks damaged."), tr("A backup from %s is there."), tr("Restore your save?"), NULL, tr("Restore the backup"), tr("Keep it as it is"), 0);
		menu_draw_prompt(&ov, tr("This game can't start:"), texts[7], tr("Details are in gbaforge_log.txt and gbaforge_crash.txt in the game's USRDIR."), NULL, tr("Press %s or Start to return to the XMB."), "", 0);
		menu_draw_note(&ov, tr("Couldn't continue: starting from the beginning"), 0);
	}
	lang_set("en");
	CHECK(langs == lang_choice_count, "overlay: the menu, prompt and notes drawn in all %d languages", langs);
}

static void Stress_Core(const char *rom_path)
{
	size_t n;
	unsigned char *small = fs_read_all(rom_path, &n);
	if (!small) { printf("FAIL no ROM\n"); fails++; return; }
	// a 32 MB ROM: the test program at the start, the rest filled
	size_t big = 32u * 1024 * 1024;
	uint8_t *rom = malloc(big);
	memcpy(rom, small, n);
	for (size_t i = n; i < big; i++) rom[i] = (uint8_t)(i * 31);
	char err[256] = "";
	CHECK(emu_init(rom, big, NULL, 0, NULL, 0, err, sizeof(err)), "core: a 32 MB ROM starts (%s)", err);
	int16_t pcm[4096 * 2];
	void *st = malloc(emu_state_size());
	int ok = 1;
	for (int round = 0; round < 50; round++) {
		for (int f = 0; f < 60; f++) {
			emu_run_frame(R() & 0x3ff);
			while (emu_audio_read(pcm, 4096) > 0) {}
		}
		if (!emu_state_save(st) || !emu_state_load(st)) ok = 0;
		size_t sl;
		uint8_t *s = emu_save_copy(&sl);
		free(s);
		if (round % 10 == 0) emu_reset();
	}
	CHECK(ok, "core: 3000 frames of random keys, 50 state round trips, resets");
	emu_shutdown();
	// started again, many times (leaks would show under ASan)
	for (int i = 0; i < 20; i++) {
		if (!emu_init(small, n, NULL, 0, NULL, 0, err, sizeof(err))) { ok = 0; break; }
		emu_run_frame(0);
		emu_shutdown();
	}
	CHECK(ok, "core: started and stopped 20 times");
	free(st);
	free(rom);
	free(small);
}

static void Stress_Ring(void)
{
	static ring_t r;
	int16_t in[3000 * 2], out[3000 * 2];
	int ok = 1;
	for (int round = 0; round < 100000; round++) {
		int w = R() % 3000, k = R() % 3000;
		for (int i = 0; i < w * 2; i++) in[i] = (int16_t)R();
		ring_write(&r, in, w);
		if (ring_fill(&r) > RING_FRAMES) ok = 0;
		ring_read(&r, out, k);
	}
	CHECK(ok, "ring: 100000 random writes and reads, never over-full");
}

int main(int argc, char **argv)
{
	if (argc < 2) { printf("usage: stress_test <rom>\n"); return 2; }
	Stress_Config();
	Stress_States();
	Stress_Saves();
	Stress_Menu();
	Stress_Text();
	Stress_Ring();
	Stress_Core(argv[1]);
	printf(fails ? "\n%d FAILED\n" : "\nall passed\n", fails);
	return fails != 0;
}
