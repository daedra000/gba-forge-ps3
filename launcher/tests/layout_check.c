/*
layout_check.c: every overlay screen (the pause menu in all its states, the prompts, the notes,
the error screen) drawn in every language, both confirm buttons. Fails on text that's cut short
with an ellipsis, outside its panel or the screen, overlapping other text, or without a glyph.
  sh launcher/tests/run_host_tests.sh      (CONSOLE_FONTS=dir/: CJK fonts standing in for /dev_flash)
  OUT=dir: the screens as .raw too (1280x720 0xAARRGGBB)

Built with -Wl,--wrap=ov_text,--wrap=ov_text_bold,--wrap=ov_text_wrap: each piece of text the
screens draw is recorded with its box. text.c is included (not linked) for its face lookup.
*/
#include "text.c"
#include <stdarg.h>
#include "overlay.h"
#include "menu.h"
#include "config.h"
#include "statefile.h"
#include "library.h"

typedef struct { int x0, y0, x1, y1, wrap; char s[200]; } box_t;
static box_t boxes[64]; static int nb;
static int bx0, by0, bx1, by1;		// the panel text must stay in
static char screen[80];
static int issues;
static const char *L;
static FILE *rep;

int __real_ov_text(overlay_t *, int, int, const char *, uint32_t, int);
int __real_ov_text_bold(overlay_t *, int, int, const char *, uint32_t, int);
int __real_ov_text_wrap(overlay_t *, int, int, int, const char *, uint32_t);
static void Add(int x0, int y0, int x1, int y1, int wrap, const char *s)
{ if (nb < 64) { box_t *b = &boxes[nb++]; b->x0 = x0; b->y0 = y0; b->x1 = x1; b->y1 = y1; b->wrap = wrap; snprintf(b->s, sizeof b->s, "%s", s); } }
int __wrap_ov_text(overlay_t *o, int x, int y, const char *s, uint32_t c, int sc)
{ int r = __real_ov_text(o, x, y, s, c, sc); Add(x, y, r, y + (sc > 1 ? 15 : 8), 0, s); return r; }
int __wrap_ov_text_bold(overlay_t *o, int x, int y, const char *s, uint32_t c, int sc)
{ int r = __real_ov_text_bold(o, x, y, s, c, sc); Add(x, y, r, y + (sc > 1 ? 15 : 8), 0, s); return r; }
int __wrap_ov_text_wrap(overlay_t *o, int x, int y, int w, const char *s, uint32_t c)
{
	int r = __real_ov_text_wrap(o, x, y, w, s, c);
	// the widest line it drew: re-measured the same way
	Add(x, y, x + w, r - 2, 1, s); return r;
}

static void Issue(const char *fmt, ...)
{
	char m[400]; va_list a; va_start(a, fmt); vsnprintf(m, sizeof m, fmt, a); va_end(a);
	if (issues < 200) fprintf(rep, "FAIL %s %s: %s\n", L, screen, m);
	issues++;
}

static void Begin(const char *name, int x0, int y0, int x1, int y1) { nb = 0; snprintf(screen, sizeof screen, "%s", name); bx0 = x0; by0 = y0; bx1 = x1; by1 = y1; }
static void End(void)
{
	for (int i = 0; i < nb; i++) {
		box_t *b = &boxes[i];
		if (strstr(b->s, "\xe2\x80\xa6") || (!text_ok() && strstr(b->s, "..."))) Issue("cut: \"%s\"", b->s);
		if (b->x0 < bx0 || b->x1 > bx1 || b->y0 < by0 || b->y1 > by1)
			Issue("outside its panel (x %d..%d, y %d..%d; panel x %d..%d, y %d..%d): \"%s\"", b->x0, b->x1, b->y0, b->y1, bx0, bx1, by0, by1, b->s);
		for (int j = i + 1; j < nb; j++) {
			box_t *c = &boxes[j];
			if (b->x0 < c->x1 && c->x0 < b->x1 && b->y0 < c->y1 && c->y0 < b->y1)
				Issue("overlaps: \"%s\" and \"%s\"", b->s, c->s);
		}
	}
}

static overlay_t ov;
static void Save(const char *name)
{
	if (!getenv("OUT")) return;
	char p[300]; snprintf(p, sizeof p, "%s/%s_%s.raw", getenv("OUT"), name, L);
	FILE *f = fopen(p, "wb"); if (f) { fwrite(ov.px, 4, OV_W * OV_H, f); fclose(f); }
}

static void Glyphs(void)
{
	// every translated string (and the button symbols, the ellipsis) has its glyphs in some face
	extern const lang_data_t lang_data[]; extern const int lang_data_count;
	int cjk = 0, g0;
	Face_For(0, 0x3042, &g0); cjk = g0 != 0;		// (the Japanese font loaded: CONSOLE_FONTS)
	const char *extra[] = { "\xe2\x9c\x95\xe2\x97\x8b\xe2\x96\xb3\xe2\x80\xa6<>0123456789:-./ fps ms GBA Forge HDD USB" };
	for (int k = 0; k < lang_data_count; k++) if (!strcmp(lang_data[k].code, L))
		for (int i = 0; i <= lang_data[k].count; i++) {
			const char *s = i < lang_data[k].count ? lang_data[k].pairs[i * 2 + 1] : extra[0];
			for (int bold = 0; bold < 2; bold++) {
				const char *p = s;
				while (*p) {
					uint32_t cp = Utf8_Next(&p); int g;
					if (cp == ' ' || cp == '\n') continue;
					if (cp >= 0x2e80 && !cjk) continue;		// (no console fonts here: the CJK can't be checked)
					face_t *f = Face_For(bold, cp, &g);
					if (!f || !g) Issue("no glyph for U+%04X%s in \"%s\"", cp, bold ? " (bold)" : "", s);
				}
			}
		}
}

int main(int argc, char **argv)
{
	rep = stdout;
	if (!text_init(argc > 1 ? argv[1] : "fonts")) { printf("FAIL layout: no fonts in %s\n", argc > 1 ? argv[1] : "fonts"); return 1; }
	static const char *langs[] = {"en","de","fr","es","it","nl","pt","pl","ru","tr","da","id","ar","ja","ko","zh","zh-Hant"};
	static slot_info_t sl[STATE_SLOTS];
	sl[0].used = 1; sl[0].saved = 1763300000;
	for (int li = 0; li < (int)(sizeof(langs) / sizeof(langs[0])); li++) {
		L = langs[li]; lang_set(L);
		if (text_bundled()) Glyphs();
		for (int circle = 0; circle < 2; circle++) {
			menu_t m = {0}; m.circle_confirms = circle;
			const char *titles[] = {"Pocket Hero Adventure", "The Legend of a Very Long Game Title Indeed Deluxe"};
			// every value of every option, each item picked, both slots, reset armed, a message
			for (int t = 0; t < 2; t++) for (int sc = 0; sc < 3; sc++) for (int fi = 0; fi < FILTER_COUNT; fi++) for (int bl = 0; bl < 2; bl++)
			for (int slot = 0; slot < 2; slot++) for (int arm = 0; arm < 2; arm++) for (int msg = 0; msg < 2; msg++) {
				m.languages_ok = 1;
				m.scale = sc; m.filter = fi; m.blend = bl; m.slot = slot; m.reset_armed = arm; m.cursor = arm ? 9 : 3;
				m.msg[0] = 0; if (msg) menu_message(&m, tr("Couldn't save the state"), 0);
				Begin("menu", 22, 6, 298, 172);
				menu_draw(&m, &ov, titles[t], sl, 0, 59.9, 13.2);
				// (a long title is meant to be cut)
				for (int i = 0; i < nb; i++) if (t == 1 && strstr(boxes[i].s, "The Legend")) boxes[i].s[0] = 0;
				End();
				if (!t && !sc && !fi && !bl && !slot && !msg && !circle) Save(arm ? "menu_arm" : "menu");
			}
			// the Language item with each choice as its value (the console's, then every language's name)
			for (int lg = 0; lg <= lang_choice_count; lg++) {
				menu_t lm = {0}; lm.circle_confirms = circle; lm.languages_ok = 1; lm.language = lg; lm.cursor = 8;
				Begin("menu-language", 22, 6, 298, 172);
				menu_draw(&lm, &ov, titles[0], sl, 0, 59.9, 13.2);
				End();
			}
			// Colours and Fast-forward with each of their values (each item picked in turn)
			for (int k = 0; k < 3; k++) for (int v = 0; v < 4; v++) for (int sp = 0; sp < 3; sp++) for (int tg = 0; tg < 2; tg++) {
				menu_t om = {0}; om.circle_confirms = circle; om.languages_ok = 1;
				om.colours = k; om.shades = v; om.gbc_ok = 1; om.look = v % 2; om.ff_speed = sp == 2 ? 0 : sp + 2; om.ff_toggle = tg; om.cursor = 6 + (v & 1);
				Begin("menu-options", 22, 6, 298, 172);
				menu_draw(&om, &ov, titles[0], sl, 0, 59.9, 13.2);
				End();
				if (!circle && k == COLOURS_SHADES && v == 1 && sp == 2 && !tg) Save("menu_options");
			}
			// the standalone launcher: its menu's Back to games, picked
			{ menu_t sm = {0}; sm.circle_confirms = circle; sm.languages_ok = 1; sm.standalone = 1; sm.cursor = 10;
			  Begin("menu-standalone", 22, 6, 298, 172); menu_draw(&sm, &ov, titles[0], sl, 0, 59.9, 13.2); End(); }
			// its list: looking, none found, a few games, a long list scrolled (long names are meant to be cut)
			{
				static library_t lib;
				library_clear(&lib);
				lib.circle_confirms = circle;
				Begin("library-looking", 0, 0, OV_UW, OV_UH); library_draw(&lib, &ov, 1); End();
				Begin("library-empty", 16, 0, OV_UW - 16, OV_UH - 6); library_draw(&lib, &ov, 0); End(); if (!circle) Save("library_empty");
				const char *names[] = {"Pocket Hero Adventure.gba", "Alleyway.gb", "Bomber Kid (Europe) (En,Fr,De,Es,It).gbc",
					"The Legend of a Very Long Game Title Indeed - Deluxe Edition with Everything (Europe) (En,Fr,De,Es,It,Nl,Sv).gba"};
				for (int g = 0; g < 4; g++) library_add(&lib, "/dev_hdd0/ROMS/GBA", names[g], g == 2 ? "USB 7" : "HDD");
				library_sort(&lib); library_pick(&lib, 1);
				Begin("library", 10, 0, OV_UW - 10, OV_UH - 6); library_draw(&lib, &ov, 0);
				for (int i = 0; i < nb; i++) if (strstr(boxes[i].s, "The Legend")) boxes[i].s[0] = 0;
				End(); if (!circle) Save("library");
				for (int g = 0; g < 1990; g++) { char f[32]; snprintf(f, sizeof f, "Game %04d.gba", g); library_add(&lib, "/dev_usb000/ROMS", f, "USB 0"); }
				library_sort(&lib); library_pick(&lib, 1500);
				Begin("library-long", 10, 0, OV_UW - 10, OV_UH - 6); library_draw(&lib, &ov, 0);
				for (int i = 0; i < nb; i++) if (strstr(boxes[i].s, "The Legend")) boxes[i].s[0] = 0;
				End();
			}
			static uint32_t thumb[THUMB_W * THUMB_H];
			char left[120], backup[120];
			snprintf(left, sizeof left, tr("Left on %s."), "2026-11-16 14:32");
			snprintf(backup, sizeof backup, tr("A backup from %s is there."), "2026-11-16 14:32");
			Begin("prompt-continue", 32, 24, 288, 156);
			menu_draw_prompt(&ov, tr("Continue where you left off?"), left, NULL, thumb, tr("Continue"), tr("Start from the beginning"), circle);
			End(); if (!circle) Save("continue");
			const char *what[] = {tr("This game's save is missing."), tr("This game's save is empty."), tr("This game's save looks damaged.")};
			for (int w = 0; w < 3; w++) {
				Begin("prompt-restore", 32, 44, 288, 136);
				menu_draw_prompt(&ov, tr("Restore your save?"), what[w], backup, NULL, tr("Restore the backup"), tr("Keep it as it is"), circle);
				End(); if (!circle && w == 2) Save("restore");
			}
		}
		// the notes (bottom left, over the game)
		const char *errs[] = {"not a save state", "made by a newer launcher", "saved from another game", "the file is damaged",
			"made by another launcher version", "the emulator refused it", "the emulator refused it"};
		char note[300];
		const char *plain[] = {"Couldn't continue: starting from the beginning", "Couldn't restore the backup: the save is as it was.",
			"Couldn't write the game's save. Is the PS3's hard disk full?"};
		for (int i = 0; i < 3 + 4 + 7; i++) {
			if (i < 3) snprintf(note, sizeof note, "%s", tr(plain[i]));
			else if (i == 3) snprintf(note, sizeof note, tr("Saved to slot %d"), 9);
			else if (i == 4) snprintf(note, sizeof note, tr("Couldn't write slot %d"), 9);
			else if (i == 5) snprintf(note, sizeof note, tr("Slot %d is empty"), 9);
			else if (i == 6) snprintf(note, sizeof note, tr("Loaded slot %d"), 9);
			else snprintf(note, sizeof note, tr("Slot %d can't be loaded: %s"), 9, tr(errs[i - 7]));
			note[159] = 0;		// (Note()'s buffer)
			ov_clear(&ov);
			Begin("note", 6, 0, OV_UW - 6, OV_UH);
			menu_draw_note(&ov, note, 0);
			End();
			if (i == 2 || i == 11) Save(i == 2 ? "note" : "note_load");
			{ menu_t m = {0}; menu_message(&m, note, 0); Begin("menu-message", 22, 6, 298, 172); menu_draw(&m, &ov, "Pocket Hero Adventure", sl, 0, 59.9, 13.2); End(); }
		}
		snprintf(note, sizeof note, "%s %s", tr("Couldn't write the game's save. Is the PS3's hard disk full?"), tr("Couldn't restore the backup: the save is as it was."));
		ov_clear(&ov); Begin("note-2-lines", 6, 0, OV_UW - 6, OV_UH); menu_draw_note(&ov, note, 0); End(); Save("note_long");
		// the error screen (main_ps3.c's Error_Screen, as it draws)
		// every reason, in this language, as lang_error makes it (the longest ROM name a PKG can have)
		const char *rom = "Pocket Hero Adventure - Deluxe Edition (Europe) (En,Fr,De).gba";
		char err[512];
		enum { REASONS = 24 };
		for (int e = 0; e < REASONS; e++) {
			char line[160];
			switch (e) {
			case 0: lang_error(err, sizeof err, N_("gbaforge.ini: %s = \"%s\" isn't a value it knows"), "[video] filter", "very-sharp-indeed"); break;
			case 1: lang_error(err, sizeof err, N_("gbaforge.ini: %s is longer than 127 bytes"), "[game] title", ""); break;
			case 2: lang_error(err, sizeof err, N_("gbaforge.ini: %s is empty"), "[game] title", ""); break;
			case 3: lang_error(err, sizeof err, N_("gbaforge.ini: title_id \"%s\" isn't 4 capitals and 5 digits"), "GBAF0001X", ""); break;
			case 4: lang_error(err, sizeof err, N_("gbaforge.ini: rom = \"%s\" must be a plain file name"), "../roms/pocket-hero-adventure.gba", ""); break;
			case 5: lang_error(err, sizeof err, N_("gbaforge.ini: line %d can't be read"), 12); break;
			case 6: lang_error(err, sizeof err, N_("gbaforge.ini: [gbaforge] format is missing")); break;
			case 7: lang_error(err, sizeof err, N_("gbaforge.ini: [gbaforge] format isn't a plain number (rebuild the PKG with GBA Forge)")); break;
			case 8: lang_error(err, sizeof err, N_("gbaforge.ini is format %d; this launcher reads format %d (rebuild the PKG with a matching GBA Forge)"), 3, 2); break;
			case 9: lang_error(err, sizeof err, N_("gbaforge.ini: [game] title is missing")); break;
			case 10: lang_error(err, sizeof err, N_("gbaforge.ini: [game] title_id is missing")); break;
			case 11: lang_error(err, sizeof err, N_("out of memory for the ROM (%u bytes)"), 33554432u); break;
			case 12: lang_error(err, sizeof err, N_("the ROM isn't a GBA, Game Boy or Game Boy Color game the emulator recognises")); break;
			case 13: lang_error(err, sizeof err, N_("the emulator core didn't start")); break;
			case 14: lang_error(err, sizeof err, N_("the ROM isn't a game the %s emulator recognises"), "GBC"); break;
			case 15: lang_error(err, sizeof err, N_("the emulator couldn't load the ROM")); break;
			case 16: lang_error(err, sizeof err, N_("the game's picture is %ux%u, more than %dx%d"), 256u, 224u, 240, 160); break;
			case 17: lang_error(err, sizeof err, N_("gbaforge.ini isn't in USRDIR (install the PKG again, or Send to PS3 again).")); break;
			case 18: lang_error(err, sizeof err, N_("%s isn't in USRDIR."), rom); break;
			case 19: lang_error(err, sizeof err, N_("%s is %lld bytes: a ROM is 192 bytes to 32 MB."), rom, 33554433LL); break;
			case 20: lang_error(err, sizeof err, N_("%s couldn't be read (%lld bytes; out of memory?)."), rom, 33554432LL); break;
			case 21: lang_error(err, sizeof err, N_("%s isn't a GBA, Game Boy or Game Boy Color ROM."), rom); break;
			case 22: lang_error(err, sizeof err, N_("%s isn't there any more."), rom); break;
			default: snprintf(err, sizeof err, "%s", tr("The launcher couldn't tell which folder it was started from (no argv[0]).")); break;
			}
			const char *shown = lang_error_shown(err);
			if (e < REASONS - 1 && strcmp(L, "en") && lang_has(L) && !strcmp(shown, err)) Issue("error %d not translated: \"%s\"", e, err);
			ov_clear(&ov);
			Begin("error-screen", 16, 16, OV_UW - 16, OV_UH - 6);
			__wrap_ov_text(&ov, 16, 22, "GBA Forge for PS3", 0xffe7ecf3, 2);
			__wrap_ov_text(&ov, 16, 46, tr("This game can't start:"), 0xffc9d1dc, 1);
			int y = __wrap_ov_text_wrap(&ov, 16, 60, OV_UW - 32, shown, 0xfff0b860);
			__wrap_ov_text_wrap(&ov, 16, y + 8, OV_UW - 32, tr("Details are in gbaforge_log.txt and gbaforge_crash.txt in the game's USRDIR."), 0xff95a0af);
			snprintf(line, sizeof(line), tr("Press %s or Start to return to the XMB."), text_ok() ? "\xe2\x9c\x95" : "X");
			__wrap_ov_text(&ov, 16, OV_UH - 22, line, 0xffc9d1dc, 1);
			End(); if (e == 19) Save("error");
			// (the standalone launcher's last line)
			nb = 0;
			snprintf(line, sizeof(line), tr("Press %s or Start to go back to the games."), text_ok() ? "\xe2\x9c\x95" : "X");
			__wrap_ov_text(&ov, 16, OV_UH - 22, line, 0xffc9d1dc, 1);
			End();
		}
	}
	printf(issues ? "\n%d FAILED (layout)\n" : "layout: every language, every screen: all passed\n", issues);
	return issues != 0;
}
void plat_log(const char *fmt, ...) { (void)fmt; }
unsigned char *fs_read_all(const char *path, size_t *len)
{
	FILE *f = fopen(path, "rb"); if (!f) return NULL;
	fseek(f, 0, SEEK_END); long n = ftell(f); fseek(f, 0, SEEK_SET);
	unsigned char *d = malloc(n + 1); if (fread(d, 1, n, f) != (size_t)n) { free(d); fclose(f); return NULL; }
	d[n] = 0; fclose(f); *len = n; return d;
}
