/*
menu.c: menu.h, in PS3 World Deployer's colours (night theme), on the 320x180 overlay.
*/
#include <stdio.h>
#include <string.h>
#include <time.h>

#include "menu.h"
#include "config.h"
#include "pad/pad.h"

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

enum { IT_RESUME, IT_SAVE, IT_LOAD, IT_PICTURE, IT_FILTER, IT_BLEND, IT_RESET, IT_QUIT, IT_COUNT };
static const char *const labels[IT_COUNT] = {
	"Resume", "Save state", "Load state", "Picture", "Filter", "Frame blending", "Reset game", "Quit to XMB",
};
static const char *const scales[] = {"Integer", "Fit", "Stretch"};
static const char *const filters[] = {"Sharp", "Smooth", "LCD grid"};

void menu_open(menu_t *m)
{
	m->open = 1;
	m->cursor = IT_RESUME;
	m->reset_armed = 0;
	m->msg[0] = 0;
	m->held_prev = 0xffffffff;		// (the button that opened it is ignored until let go)
	m->repeat = 0;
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
	uint32_t pressed = held & ~m->held_prev;
	if (m->held_prev == 0xffffffff) pressed = 0;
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
		if (step || (pressed & ok)) { m->filter = (m->filter + 3 + (step ? step : 1)) % 3; return MENU_DISPLAY; }
		break;
	case IT_BLEND:
		if (step || (pressed & ok)) { m->blend = !m->blend; return MENU_DISPLAY; }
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

void menu_draw_prompt(overlay_t *ov, const char *title, const char *line1, const char *line2,
	const uint32_t *thumb, const char *ok_label, const char *back_label, int circle)
{
	char s[96];
	ov_clear(ov);
	ov_rect(ov, 0, 0, OV_W, OV_H, 0xff000000 | C_PAGE);
	const int pw = 256, ph = thumb ? 132 : 92, px = (OV_W - pw) / 2, py = (OV_H - ph) / 2;
	Frame(ov, px, py, pw, ph, C_PAPER, C_RULE2);
	ov_text(ov, px + 10, py + 10, title, C_INK, 1);
	int y = py + 26;
	if (thumb) {
		int tx = px + (pw - THUMB_W - 2) / 2;
		Frame(ov, tx, y, THUMB_W + 2, THUMB_H + 2, C_SUNK, C_RULE2);
		for (int j = 0; j < THUMB_H; j++)
			for (int i = 0; i < THUMB_W; i++) ov->px[(y + 1 + j) * OV_W + tx + 1 + i] = thumb[j * THUMB_W + i];
		y += THUMB_H + 8;
	}
	if (line1) { ov_text_wrap(ov, px + 10, y, pw - 20, line1, C_INK2); y += 11; }
	if (line2) ov_text_wrap(ov, px + 10, y, pw - 20, line2, C_SLATE);
	ov_rect(ov, px + 1, py + ph - 17, pw - 2, 1, C_RULE);
	snprintf(s, sizeof(s), "%s %s", circle ? "O" : "X", ok_label);
	ov_text(ov, px + 10, py + ph - 11, s, C_BLUE, 1);
	snprintf(s, sizeof(s), "%s %s", circle ? "X" : "O", back_label);
	Right(ov, px + pw - 10, py + ph - 11, s, C_SLATE);
	ov->visible = 1;
}

void menu_draw_note(overlay_t *ov, const char *text, int ok)
{
	int w = ov_text_width(text, 1) + 16;
	ov_rect(ov, 6, OV_H - 22, w, 16, 0xe0000000 | (C_PAPER & 0xffffff));
	ov_rect(ov, 6, OV_H - 22, 2, 16, ok ? C_LIVE : C_BAD);
	ov_text(ov, 13, OV_H - 17, text, C_INK, 1);
	ov->visible = 1;
}

void menu_draw(const menu_t *m, overlay_t *ov, const char *title, const slot_info_t *slots, long tz, double fps, double emu_ms)
{
	char s[64];
	ov_clear(ov);
	ov_rect(ov, 0, 0, OV_W, OV_H, 0xb8000000);		// the game, dimmed behind

	const int px = 22, py = 14, pw = 276, ph = 152;
	Frame(ov, px, py, pw, ph, C_PAPER, C_RULE2);
	// the title bar
	ov_rect(ov, px + 1, py + 1, pw - 2, 17, C_SUNK);
	ov_rect(ov, px + 1, py + 18, pw - 2, 1, C_RULE);
	snprintf(s, sizeof(s), "%.34s", title);
	ov_text(ov, px + 8, py + 6, s, C_INK, 1);
	Right(ov, px + pw - 9, py + 6, "Paused", C_BLUE);

	// the items
	int lx = px + 8, ly = py + 26;
	for (int i = 0; i < IT_COUNT; i++) {
		int y = ly + i * 13;
		int sel = i == m->cursor;
		if (sel) {
			ov_rect(ov, lx - 4, y - 3, 168, 13, C_BSOFT);
			ov_rect(ov, lx - 4, y - 3, 2, 13, C_BLUE);
		}
		uint32_t c = sel ? C_INK : C_INK2;
		if (i == IT_RESET && m->reset_armed) { ov_text(ov, lx + 2, y, "Press again to reset", C_BAD, 1); continue; }
		ov_text(ov, lx + 2, y, labels[i], c, 1);
		const char *v = NULL;
		if (i == IT_SAVE || i == IT_LOAD) { snprintf(s, sizeof(s), "< %d >", m->slot + 1); v = s; }
		if (i == IT_PICTURE) v = scales[m->scale % 3];
		if (i == IT_FILTER) v = filters[m->filter % 3];
		if (i == IT_BLEND) v = m->blend ? "On" : "Off";
		if (v) Right(ov, lx + 160, y, v, sel ? C_BLUE : C_SLATE);
	}

	// the slot: thumbnail and when
	const slot_info_t *sl = &slots[m->slot];
	int tx = px + pw - 8 - (THUMB_W + 2), ty = py + 26;
	Frame(ov, tx, ty, THUMB_W + 2, THUMB_H + 2, C_SUNK, C_RULE2);
	if (sl->used)
		for (int y = 0; y < THUMB_H; y++)
			for (int x = 0; x < THUMB_W; x++) ov->px[(ty + 1 + y) * OV_W + tx + 1 + x] = sl->thumb[y * THUMB_W + x];
	else
		ov_text(ov, tx + 1 + (THUMB_W - ov_text_width("Empty", 1)) / 2, ty + 24, "Empty", C_FAINT, 1);
	snprintf(s, sizeof(s), "Slot %d", m->slot + 1);
	ov_text(ov, tx, ty + THUMB_H + 6, s, C_INK, 1);
	if (sl->used) {
		time_t t = (time_t)(sl->saved + tz);
		struct tm tmv;
		static const char *const mon[] = {"Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"};
		if (gmtime_r(&t, &tmv)) {
			snprintf(s, sizeof(s), "%d %s %02d:%02d", tmv.tm_mday, mon[tmv.tm_mon % 12], tmv.tm_hour, tmv.tm_min);
			ov_text(ov, tx, ty + THUMB_H + 17, s, C_SLATE, 1);
		}
	} else {
		ov_text(ov, tx, ty + THUMB_H + 17, "Nothing saved", C_FAINT, 1);
	}
	ov_text(ov, tx, ty + THUMB_H + 30, "L1 R1: slot", C_FAINT, 1);

	// the bottom line: a message, or the buttons and the frame rate
	ov_rect(ov, px + 1, py + ph - 16, pw - 2, 1, C_RULE);
	if (m->msg[0]) {
		ov_text(ov, px + 8, py + ph - 11, m->msg, m->msg_ok ? C_LIVE : C_BAD, 1);
	} else {
		snprintf(s, sizeof(s), "%s choose  %s back", m->circle_confirms ? "O" : "X", m->circle_confirms ? "X" : "O");
		ov_text(ov, px + 8, py + ph - 11, s, C_SLATE, 1);
		snprintf(s, sizeof(s), "%.1f fps  %.1f ms", fps, emu_ms);
		Right(ov, px + pw - 9, py + ph - 11, s, C_FAINT);
	}
	ov->visible = 1;
}
