/*
menu.c: menu.h, in PS3 World Deployer's colours (night theme), on the 320x180 overlay.
*/
#include <stdio.h>
#include <string.h>
#include <time.h>

#include "menu.h"
#include "config.h"
#include "colour.h"
#include "pad/pad.h"
#include "lang.h"
#include "text.h"

// the deployer's tokens
#define C_PAGE   0xff0e1217u
#define C_PAPER  0xff161c24u
#define C_SUNK   0xff11161du
#define C_RULE   0xff242c37u
#define C_RULE2  0xff323c49u
#define C_INK    0xffe7ecf3u
#define C_INK2   0xffc9d1dcu
#define C_SLATE  0xffb0bac8u
#define C_FAINT  0xff95a0afu
#define C_BLUE   0xff8fbeffu
#define C_BSOFT  0xff1a2a42u
#define C_LIVE   0xff52c98eu
#define C_BAD    0xffffa39bu

enum { IT_RESUME, IT_SAVE, IT_LOAD, IT_PICTURE, IT_FILTER, IT_BLEND, IT_COLOURS, IT_FASTFWD, IT_LANGUAGE, IT_RESET, IT_QUIT, IT_COUNT };
static const char *const labels[IT_COUNT] = {
	N_("Resume"), N_("Save state"), N_("Load state"), N_("Picture"), N_("Filter"), N_("Frame blending"), N_("Colours"),
	N_("Fast-forward"), N_("Language"), N_("Reset game"), N_("Quit to XMB"),
};
#define ITEM_H 11		// units from one item to the next (eleven of them above the bottom line)
static const char *const scales[] = {N_("Integer"), N_("Fit"), N_("Stretch")};
static const char *const filters[] = {N_("Sharp"), N_("Smooth"), N_("LCD grid"), N_("CRT")};
static const char *const shade_names[] = {N_("Grey"), N_("Green"), N_("Pocket")};
static const char *const look_names[] = {N_("Vivid"), N_("Original")};

void menu_open(menu_t *m)
{
	m->open = 1;
	m->cursor = IT_RESUME;
	m->reset_armed = 0;
	m->msg[0] = 0;
	m->held_prev = 0xffffffff;		// (the button that opened it is ignored until let go)
	m->repeat = 0;
}

int menu_combo(menu_combo_t *c, uint32_t held, uint32_t pressed, uint32_t *game)
{
	const uint32_t both = PAD_START | PAD_SELECT;
	*game = held;
	// A + B + Start + Select is the GBA's soft reset in many games: with Cross or Circle held,
	// Start and Select are the game's, at once and together (nothing held back, no menu)
	// (a tap already handed back keeps its frames; one held back and let go just now is a tap too)
	if (held & (PAD_CROSS | PAD_CIRCLE)) {
		if (c->waiting & ~held) { c->tap = c->waiting & ~held; c->tap_frames = 2; }
		c->waiting = 0;
		c->frames = 0;
	} else if ((held & both) == both && (pressed & both)) {
		memset(c, 0, sizeof(*c));
		*game = held & ~both;
		return 1;
	} else if (c->waiting) {
		if (!(held & c->waiting)) { c->tap = c->waiting; c->tap_frames = 2; c->waiting = 0; }	// a tap: the game gets it now
		else if (++c->frames >= COMBO_GRACE) c->waiting = 0;		// still held alone: the game's from here
		else *game &= ~c->waiting;
	} else if ((pressed & both) && (pressed & both) != both) {
		c->waiting = pressed & both;
		c->frames = 0;
		*game &= ~c->waiting;
	}
	if (c->tap_frames > 0) {
		*game |= c->tap;
		if (--c->tap_frames == 0) c->tap = 0;
	}
	return 0;
}

void menu_message(menu_t *m, const char *text, int ok)
{
	snprintf(m->msg, sizeof(m->msg), "%s", text);
	m->msg_ok = ok;
	m->msg_frames = 60 * 4;
}

menu_action_t menu_input(menu_t *m, uint32_t held)
{
	if (m->msg_frames > 0 && --m->msg_frames == 0) m->msg[0] = 0;
	// what was held as it opened (the L2 that opened it, a direction the game was walking in) is
	// ignored until it's let go: it neither presses nor repeats
	if (m->held_prev == 0xffffffff) { m->ignore = held; m->held_prev = held; }
	m->ignore &= held;
	held &= ~m->ignore;
	uint32_t pressed = held & ~m->held_prev;
	// the d-pad repeats while held (after 0.4 s, then 8 times a second)
	uint32_t dirs = held & (PAD_UP | PAD_DOWN | PAD_LEFT | PAD_RIGHT);
	if (dirs && dirs == (m->held_prev & dirs)) {
		if (++m->repeat >= 24 && (m->repeat - 24) % 8 == 0) pressed |= dirs;
	} else {
		m->repeat = 0;
	}
	m->held_prev = held;
	if (!pressed) return MENU_NOTHING;

	uint32_t ok = m->circle_confirms ? PAD_CIRCLE : PAD_CROSS;
	uint32_t back = m->circle_confirms ? PAD_CROSS : PAD_CIRCLE;
	if (pressed & (back | PAD_L2 | PAD_R3 | PAD_START)) { m->open = 0; return MENU_RESUME; }
	if (pressed & PAD_UP) { m->cursor = (m->cursor + IT_COUNT - 1) % IT_COUNT; m->reset_armed = 0; }
	if (pressed & PAD_DOWN) { m->cursor = (m->cursor + 1) % IT_COUNT; m->reset_armed = 0; }

	int step = (pressed & PAD_RIGHT) ? 1 : (pressed & PAD_LEFT) ? -1 : 0;
	if (pressed & (PAD_L1 | PAD_R1)) {		// L1/R1 change the slot from anywhere
		m->slot = (m->slot + ((pressed & PAD_R1) ? 1 : STATE_SLOTS - 1)) % STATE_SLOTS;
	}
	switch (m->cursor) {
	case IT_SAVE:
	case IT_LOAD:
		if (step) m->slot = (m->slot + STATE_SLOTS + step) % STATE_SLOTS;
		break;
	case IT_PICTURE:
		if (step || (pressed & ok)) { m->scale = (m->scale + 3 + (step ? step : 1)) % 3; return MENU_DISPLAY; }
		break;
	case IT_FILTER:
		if (step || (pressed & ok)) { m->filter = (m->filter + FILTER_COUNT + (step ? step : 1)) % FILTER_COUNT; return MENU_DISPLAY; }
		break;
	case IT_BLEND:
		if (step || (pressed & ok)) { m->blend = !m->blend; return MENU_DISPLAY; }
		break;
	case IT_COLOURS:
		if (step || (pressed & ok)) {
			int d = step ? step : 1;
			if (m->colours == COLOURS_SHADES) {
				int n = m->gbc_ok ? 4 : 3;		// (grey, green, Pocket, and the Game Boy Color's where it has some)
				m->shades = ((m->shades + d) % n + n) % n;
				return MENU_OPTIONS;
			}
			if (m->colours == COLOURS_LOOK) { m->look = !m->look; return MENU_OPTIONS; }
		}
		break;
	case IT_FASTFWD:
		// x2, x3, as fast as it goes, while R2 is held; then the same with R2 turning it on and off
		if (step || (pressed & ok)) {
			static const int speeds[3] = {2, 3, 0};
			int i = (m->ff_speed == 2 ? 0 : m->ff_speed == 3 ? 1 : 2) + (m->ff_toggle ? 3 : 0);
			i = (i + 6 + (step ? step : 1)) % 6;
			m->ff_speed = speeds[i % 3];
			m->ff_toggle = i >= 3;
			return MENU_OPTIONS;
		}
		break;
	case IT_LANGUAGE:
		// the console's, then each language in turn (only with the fonts that have every one's letters)
		if (m->languages_ok && (step || (pressed & ok))) {
			int n = lang_choice_count + 1;
			m->language = ((m->language + (step ? step : 1)) % n + n) % n;
			return MENU_LANGUAGE;
		}
		break;
	}
	if (!(pressed & ok)) return MENU_NOTHING;
	switch (m->cursor) {
	case IT_RESUME: m->open = 0; return MENU_RESUME;
	case IT_SAVE: return MENU_SAVE;
	case IT_LOAD: return MENU_LOAD;
	case IT_RESET:
		if (!m->reset_armed) { m->reset_armed = 1; return MENU_NOTHING; }
		m->reset_armed = 0;
		m->open = 0;
		return MENU_RESET;
	case IT_QUIT: return MENU_QUIT;
	}
	return MENU_NOTHING;
}

static void Frame(overlay_t *ov, int x, int y, int w, int h, uint32_t fill, uint32_t line)
{
	ov_rect(ov, x, y, w, h, line);
	ov_rect(ov, x + 1, y + 1, w - 2, h - 2, fill);
}

static void Right(overlay_t *ov, int rx, int y, const char *s, uint32_t c)
{
	ov_text(ov, rx - ov_text_width(s, 1) + 1, y, s, c, 1);
}

// s cut to fit max units, with "…" (whole UTF-8 characters)
// s cut to fit max units, with an ellipsis (bold: measured as ov_text_bold draws it)
static const char *Fit_As(const char *s, int max, int bold)
{
	static char out[160];
	int (*width)(const char *, int) = bold ? ov_text_width_bold : ov_text_width;
	if (width(s, 1) <= max) return s;
	const char *ell = text_ok() ? "\xe2\x80\xa6" : "...";
	int n = (int)strlen(s);
	if (n > 150) n = 150;
	while (n > 0) {
		do n--; while (n > 0 && ((unsigned char)s[n] & 0xc0) == 0x80);
		snprintf(out, sizeof(out), "%.*s%s", n, s, ell);
		if (width(out, 1) <= max) return out;
	}
	return ell;
}

static const char *Fit(const char *s, int max) { return Fit_As(s, max, 0); }
const char *menu_fit(const char *s, int max, int bold) { return Fit_As(s, max, bold); }

// the face buttons: their own symbols with fonts, letters without
static const char *Btn_Ok(int circle) { return text_ok() ? (circle ? "\xe2\x97\x8b" : "\xe2\x9c\x95") : (circle ? "O" : "X"); }
static const char *Btn_Back(int circle) { return Btn_Ok(!circle); }
const char *menu_button(int which, int circle)
{
	if (which == MENU_BTN_TRIANGLE) return text_ok() ? "\xe2\x96\xb3" : "^";
	return which == MENU_BTN_OK ? Btn_Ok(circle) : Btn_Back(circle);
}

static void When(char *out, size_t size, uint64_t utc, long tz)
{
	time_t t = (time_t)(utc + tz);
	struct tm tmv;
	if (gmtime_r(&t, &tmv)) snprintf(out, size, "%04d-%02d-%02d %02d:%02d", tmv.tm_year + 1900, tmv.tm_mon + 1, tmv.tm_mday, tmv.tm_hour, tmv.tm_min);
	else out[0] = 0;
}

void menu_draw_prompt(overlay_t *ov, const char *title, const char *line1, const char *line2,
	const uint32_t *thumb, const char *ok_label, const char *back_label, int circle)
{
	char s[96];
	ov_clear(ov);
	ov_rect(ov, 0, 0, OV_UW, OV_UH, 0xff000000 | C_PAGE);
	const int pw = 256, ph = thumb ? 132 : 92, px = (OV_UW - pw) / 2, py = (OV_UH - ph) / 2;
	Frame(ov, px, py, pw, ph, C_PAPER, C_RULE2);
	ov_text_bold(ov, px + 10, py + 9, Fit_As(title, pw - 20, 1), C_INK, 1);
	int y = py + 26;
	if (thumb) {
		int tx = px + (pw - THUMB_W - 2) / 2;
		Frame(ov, tx, y, THUMB_W + 2, THUMB_H + 2, C_SUNK, C_RULE2);
		ov_image(ov, tx + 1, y + 1, THUMB_W, THUMB_H, thumb, THUMB_W, THUMB_H);
		y += THUMB_H + 8;
	}
	if (line1) y = ov_text_wrap(ov, px + 10, y, pw - 20, line1, C_INK2) + 1;		// (below all its lines)
	if (line2) ov_text_wrap(ov, px + 10, y, pw - 20, line2, C_SLATE);
	ov_rect(ov, px + 1, py + ph - 17, pw - 2, 1, C_RULE);
	snprintf(s, sizeof(s), "%s %s", Btn_Ok(circle), ok_label);
	ov_text(ov, px + 10, py + ph - 12, Fit(s, pw / 2 - 12), C_BLUE, 1);
	snprintf(s, sizeof(s), "%s %s", Btn_Back(circle), back_label);
	Right(ov, px + pw - 10, py + ph - 12, Fit(s, pw / 2 - 12), C_SLATE);
	ov->visible = 1;
}

void menu_draw_note(overlay_t *ov, const char *text, int ok)
{
	// one line if it fits across the screen; a longer one (a long language, a long reason) wraps,
	// the box growing upward from the bottom
	const int maxw = OV_UW - 12 - 16;
	int w = ov_text_width(text, 1), lines = 1;
	if (w > maxw) { lines = ov_text_lines(maxw, text); w = maxw; }
	int h = 6 + lines * OV_LINE, y = OV_UH - 6 - h;
	ov_rect(ov, 6, y, w + 16, h, 0xe0000000 | (C_PAPER & 0xffffff));
	ov_rect(ov, 6, y, 2, h, ok ? C_LIVE : C_BAD);
	if (lines == 1) ov_text(ov, 13, y + 4, text, C_INK, 1);
	else ov_text_wrap(ov, 13, y + 4, maxw, text, C_INK);
	ov->visible = 1;
}

void menu_draw(const menu_t *m, overlay_t *ov, const char *title, const slot_info_t *slots, long tz, double fps, double emu_ms)
{
	char s[64];
	ov_clear(ov);
	ov_rect(ov, 0, 0, OV_UW, OV_UH, 0xb8000000);		// the game, dimmed behind

	const int px = 22, py = 6, pw = 276, ph = 166;
	Frame(ov, px, py, pw, ph, C_PAPER, C_RULE2);
	// the title bar
	ov_rect(ov, px + 1, py + 1, pw - 2, 17, C_SUNK);
	ov_rect(ov, px + 1, py + 18, pw - 2, 1, C_RULE);
	const char *paused = tr("Paused");
	ov_text_bold(ov, px + 8, py + 5, Fit_As(title, pw - 30 - ov_text_width(paused, 1), 1), C_INK, 1);
	Right(ov, px + pw - 9, py + 5, paused, C_BLUE);

	// the items
	int lx = px + 8, ly = py + 26;
	for (int i = 0; i < IT_COUNT; i++) {
		int y = ly + i * ITEM_H;
		int sel = i == m->cursor;
		if (sel) {
			ov_rect(ov, lx - 4, y - 3, 168, ITEM_H, C_BSOFT);
			ov_rect(ov, lx - 4, y - 3, 2, ITEM_H, C_BLUE);
		}
		uint32_t c = sel ? C_INK : C_INK2;
		if (i == IT_RESET && m->reset_armed) { ov_text(ov, lx + 2, y - 1, Fit(tr("Press again to reset"), 158), C_BAD, 1); continue; }
		const char *v = NULL;
		if (i == IT_SAVE || i == IT_LOAD) { snprintf(s, sizeof(s), "< %d >", m->slot + 1); v = s; }
		if (i == IT_PICTURE) v = tr(scales[m->scale % 3]);
		if (i == IT_FILTER) v = tr(filters[m->filter % FILTER_COUNT]);
		if (i == IT_BLEND) v = m->blend ? tr("On") : tr("Off");
		if (i == IT_COLOURS) v = m->colours == COLOURS_SGB ? "Super Game Boy" : m->colours == COLOURS_SHADES ? (m->shades == SHADES_GBC ? tr("Game Boy Color") : tr(shade_names[m->shades % 3])) : tr(look_names[m->look % 2]);
		if (i == IT_FASTFWD) {
			// (the multiplication sign with the fonts; an x in the built-in one)
			if (!m->ff_speed) snprintf(s, sizeof(s), "%s", m->ff_toggle ? tr("Max, toggle") : tr("Max, hold"));
			else if (text_ok()) snprintf(s, sizeof(s), m->ff_toggle ? tr("\xc3\x97%d, toggle") : tr("\xc3\x97%d, hold"), m->ff_speed);
			else snprintf(s, sizeof(s), m->ff_toggle ? "x%d, toggle" : "x%d, hold", m->ff_speed);
			v = s;
		}
		if (i == IT_LANGUAGE) v = !m->languages_ok ? "English" : m->language > 0 && m->language <= lang_choice_count ? lang_choices[m->language - 1].native : tr("Console's own");
		int vw = v ? ov_text_width(v, 1) + 6 : 0;
		const char *label = i == IT_QUIT && m->standalone ? N_("Back to games") : labels[i];
		ov_text(ov, lx + 2, y - 1, Fit(tr(label), 158 - vw), c, 1);
		if (v) Right(ov, lx + 160, y - 1, v, sel ? C_BLUE : C_SLATE);
	}

	// the slot: thumbnail and when
	const slot_info_t *sl = &slots[m->slot];
	int tx = px + pw - 8 - (THUMB_W + 2), ty = py + 26;
	Frame(ov, tx, ty, THUMB_W + 2, THUMB_H + 2, C_SUNK, C_RULE2);
	if (sl->used) {
		ov_image(ov, tx + 1, ty + 1, THUMB_W, THUMB_H, sl->thumb, THUMB_W, THUMB_H);
	} else {
		const char *e = Fit(tr("Empty"), THUMB_W - 4);
		ov_text(ov, tx + 1 + (THUMB_W - ov_text_width(e, 1)) / 2, ty + 23, e, C_FAINT, 1);
	}
	snprintf(s, sizeof(s), tr("Slot %d"), m->slot + 1);
	ov_text(ov, tx, ty + THUMB_H + 5, Fit(s, THUMB_W + 4), C_INK, 1);
	if (sl->used) {
		When(s, sizeof(s), sl->saved, tz);
		ov_text(ov, tx, ty + THUMB_H + 16, Fit(s, THUMB_W + 4), C_SLATE, 1);
	} else {
		ov_text(ov, tx, ty + THUMB_H + 16, Fit(tr("Nothing saved"), THUMB_W + 4), C_FAINT, 1);
	}
	ov_text(ov, tx, ty + THUMB_H + 29, Fit(tr("L1 R1: slot"), THUMB_W + 4), C_FAINT, 1);

	// the bottom line: a message, or the buttons and the frame rate
	ov_rect(ov, px + 1, py + ph - 16, pw - 2, 1, C_RULE);
	if (m->msg[0]) {
		ov_text(ov, px + 8, py + ph - 12, Fit(m->msg, pw - 16), m->msg_ok ? C_LIVE : C_BAD, 1);
	} else {
		snprintf(s, sizeof(s), "%s %s   %s %s", Btn_Ok(m->circle_confirms), tr("choose"), Btn_Back(m->circle_confirms), tr("back"));
		ov_text(ov, px + 8, py + ph - 12, Fit(s, pw - 90), C_SLATE, 1);
		snprintf(s, sizeof(s), "%.1f fps  %.1f ms", fps, emu_ms);
		Right(ov, px + pw - 9, py + ph - 12, s, C_FAINT);
	}
	ov->visible = 1;
}
