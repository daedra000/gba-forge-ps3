/*
library.c: library.h, drawn as menu.c draws (PS3 World Deployer's night theme), on the 320x180 overlay.
*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>

#include "library.h"
#include "menu.h"
#include "pad/pad.h"
#include "lang.h"
#include "text.h"

#define C_PAGE   0xff0e1217u
#define C_SUNK   0xff11161du
#define C_RULE   0xff242c37u
#define C_INK    0xffe7ecf3u
#define C_INK2   0xffc9d1dcu
#define C_SLATE  0xffb0bac8u
#define C_FAINT  0xff95a0afu
#define C_BLUE   0xff8fbeffu
#define C_BSOFT  0xff1a2a42u

#define ROW_H 11
#define LIST_Y 34

/*
==================
The list
==================
*/
int library_kind(const char *file)
{
	const char *dot = file ? strrchr(file, '.') : NULL;
	if (!dot || dot == file) return 0;		// (".gba" alone: a hidden file, not a game)
	if (!strcasecmp(dot, ".gba") || !strcasecmp(dot, ".agb") || !strcasecmp(dot, ".mb")) return LIB_GBA;
	if (!strcasecmp(dot, ".gb") || !strcasecmp(dot, ".sgb")) return LIB_GB;
	if (!strcasecmp(dot, ".gbc")) return LIB_GBC;
	return 0;
}

int library_add(library_t *l, const char *dir, const char *file, const char *where)
{
	int kind = library_kind(file);
	if (!kind || file[0] == '.') return 0;		// (macOS's "._name.gba" beside each file on a USB drive)
	if (l->count >= LIB_MAX) { l->dropped++; return 0; }
	if (l->count == l->cap) {
		int cap = l->cap ? l->cap * 2 : 64;
		if (cap > LIB_MAX) cap = LIB_MAX;
		lib_game_t *g = realloc(l->games, (size_t)cap * sizeof(*g));
		if (!g) { l->dropped++; return 0; }
		l->games = g;
		l->cap = cap;
	}
	lib_game_t *g = &l->games[l->count];
	int n = snprintf(g->path, sizeof(g->path), "%s/%s", dir, file);
	if (n < 0 || n >= (int)sizeof(g->path)) { l->dropped++; return 0; }
	// the name: the file's, without its extension (cut on a whole UTF-8 character)
	int len = (int)(strrchr(file, '.') - file);
	if (len > (int)sizeof(g->name) - 1) {
		len = (int)sizeof(g->name) - 1;
		while (len > 0 && ((unsigned char)file[len] & 0xc0) == 0x80) len--;
	}
	snprintf(g->name, sizeof(g->name), "%.*s", len, file);
	snprintf(g->where, sizeof(g->where), "%s", where ? where : "");
	g->kind = kind;
	l->count++;
	return 1;
}

static int By_Name(const void *a, const void *b)
{
	const lib_game_t *x = a, *y = b;
	int c = strcasecmp(x->name, y->name);
	if (!c) c = strcmp(x->name, y->name);
	return c ? c : strcmp(x->path, y->path);
}

void library_sort(library_t *l)
{
	char keep[LIB_PATH] = "";
	if (l->cursor >= 0 && l->cursor < l->count) snprintf(keep, sizeof(keep), "%s", l->games[l->cursor].path);
	if (l->count > 1) qsort(l->games, (size_t)l->count, sizeof(*l->games), By_Name);
	// each path once (a folder looked in twice: /dev_hdd0/ROMS and /dev_hdd0/roms on the same disk)
	int n = 0;
	for (int i = 0; i < l->count; i++) {
		int dup = 0;
		for (int j = 0; j < n && !dup; j++) dup = !strcmp(l->games[j].path, l->games[i].path);
		if (!dup) { if (n != i) l->games[n] = l->games[i]; n++; }
	}
	l->count = n;
	int at = keep[0] ? library_find(l, keep) : -1;
	library_pick(l, at >= 0 ? at : l->cursor);
}

static void Show_Cursor(library_t *l)
{
	if (l->cursor < l->top) l->top = l->cursor;
	if (l->cursor >= l->top + LIB_ROWS) l->top = l->cursor - LIB_ROWS + 1;
	if (l->top > l->count - LIB_ROWS) l->top = l->count - LIB_ROWS;
	if (l->top < 0) l->top = 0;
}

void library_pick(library_t *l, int row)
{
	l->cursor = row >= l->count ? l->count - 1 : row;
	if (l->cursor < 0) l->cursor = 0;
	Show_Cursor(l);
}

void library_clear(library_t *l)
{
	l->count = 0;
	l->dropped = 0;
}

void library_free(library_t *l)
{
	free(l->games);
	l->games = NULL;
	l->count = l->cap = l->dropped = 0;
}

int library_find(const library_t *l, const char *path)
{
	for (int i = 0; i < l->count; i++)
		if (!strcmp(l->games[i].path, path)) return i;
	return -1;
}

void library_save_name(const char *path, char *out, size_t size)
{
	const char *f = strrchr(path, '/');
	f = f ? f + 1 : path;
	size_t n = 0, cap = size - 1 < 96 ? size - 1 : 96;
	for (; *f && n < cap; f++) {
		unsigned char c = (unsigned char)*f;
		out[n++] = c < 32 || c == '/' || c == '\\' || c == ':' ? '_' : (char)c;
	}
	// cut inside a character: the whole of it goes (its continuation bytes, then its first)
	if (*f && ((unsigned char)*f & 0xc0) == 0x80) {
		while (n > 0 && ((unsigned char)out[n - 1] & 0xc0) == 0x80) n--;
		if (n > 0) n--;
	}
	out[n] = 0;
	if (!n || !strcmp(out, ".") || !strcmp(out, "..")) snprintf(out, size, "_game");
	else if (out[0] == '.') out[0] = '_';
}

/*
==================
Input
==================
*/
void library_open(library_t *l)
{
	l->held_prev = 0xffffffff;
	l->repeat = 0;
}


lib_action_t library_input(library_t *l, uint32_t held)
{
	if (l->held_prev == 0xffffffff) { l->ignore = held; l->held_prev = held; }
	l->ignore &= held;
	held &= ~l->ignore;
	uint32_t pressed = held & ~l->held_prev;
	// the d-pad and L1/R1 repeat while held (after 0.4 s, then 8 times a second; up and down faster)
	uint32_t moves = held & (PAD_UP | PAD_DOWN | PAD_LEFT | PAD_RIGHT | PAD_L1 | PAD_R1);
	if (moves && moves == (l->held_prev & moves)) {
		int every = moves & (PAD_UP | PAD_DOWN) ? 4 : 8;
		if (++l->repeat >= 24 && (l->repeat - 24) % every == 0) pressed |= moves;
	} else {
		l->repeat = 0;
	}
	l->held_prev = held;
	if (!pressed) return LIB_NOTHING;

	uint32_t ok = l->circle_confirms ? PAD_CIRCLE : PAD_CROSS;
	uint32_t back = l->circle_confirms ? PAD_CROSS : PAD_CIRCLE;
	if (pressed & back) return LIB_QUIT;
	if (pressed & PAD_TRIANGLE) return LIB_RESCAN;
	if (!l->count) return LIB_NOTHING;
	int c = l->cursor;
	if (pressed & PAD_UP) c = c > 0 ? c - 1 : l->count - 1;		// (round from the top to the bottom)
	if (pressed & PAD_DOWN) c = c < l->count - 1 ? c + 1 : 0;
	if (pressed & (PAD_LEFT | PAD_L1)) c = c - LIB_ROWS < 0 ? 0 : c - LIB_ROWS;
	if (pressed & (PAD_RIGHT | PAD_R1)) c = c + LIB_ROWS >= l->count ? l->count - 1 : c + LIB_ROWS;
	l->cursor = c;
	Show_Cursor(l);
	if ((pressed & (ok | PAD_START)) && l->cursor >= 0 && l->cursor < l->count) return LIB_PLAY;
	return LIB_NOTHING;
}

/*
==================
The screen
==================
*/
static void Right(overlay_t *ov, int rx, int y, const char *s, uint32_t c)
{
	ov_text(ov, rx - ov_text_width(s, 1) + 1, y, s, c, 1);
}

static const char *const systems[] = {"", "GBA", "GB", "GBC"};

void library_draw(const library_t *l, overlay_t *ov, int looking)
{
	char s[200];
	ov_clear(ov);
	ov_rect(ov, 0, 0, OV_UW, OV_UH, C_PAGE);
	ov_rect(ov, 0, 0, OV_UW, 27, C_SUNK);
	ov_rect(ov, 0, 27, OV_UW, 1, C_RULE);
	ov_text_bold(ov, 16, 7, "GBA Forge", C_INK, 2);
	if (looking) {
		const char *t = tr("Looking for games");
		ov_text(ov, (OV_UW - ov_text_width(t, 1)) / 2, 86, t, C_SLATE, 1);
		ov->visible = 1;
		return;
	}
	int head_x = 16 + ov_text_width_bold("GBA Forge", 2) + 12;
	if (l->count) {
		snprintf(s, sizeof(s), tr("Games: %d"), l->count);
		int w = ov_text_width(s, 1);
		Right(ov, OV_UW - 16, 11, menu_fit(s, OV_UW - 16 - head_x, 0), C_SLATE);
		// where the list is, when it's longer than the screen
		if (l->count > LIB_ROWS) {
			char at[32];
			snprintf(at, sizeof(at), "%d / %d", l->cursor + 1, l->count);
			if (OV_UW - 16 - w - 12 - ov_text_width(at, 1) > head_x) Right(ov, OV_UW - 16 - w - 12, 11, at, C_FAINT);
		}
	}

	if (!l->count) {
		ov_text_bold(ov, 16, LIST_Y + 6, menu_fit(tr("No games found."), OV_UW - 32, 1), C_INK, 1);
		snprintf(s, sizeof(s), tr("Put your .gba, .gb and .gbc files in /dev_hdd0/ROMS/GBA, GB or GBC (FTP), or in a ROMS folder on a USB drive. Then press %s to look again."),
			menu_button(MENU_BTN_TRIANGLE, l->circle_confirms));
		ov_text_wrap(ov, 16, LIST_Y + 22, OV_UW - 32, s, C_INK2);
	}

	for (int r = 0; r < LIB_ROWS && l->top + r < l->count; r++) {
		const lib_game_t *g = &l->games[l->top + r];
		int y = LIST_Y + r * ROW_H, sel = l->top + r == l->cursor;
		if (sel) {
			ov_rect(ov, 10, y - 3, OV_UW - 20, ROW_H, C_BSOFT);
			ov_rect(ov, 10, y - 3, 2, ROW_H, C_BLUE);
		}
		snprintf(s, sizeof(s), "%s  %s", systems[g->kind & 3], g->where);
		int vw = ov_text_width(s, 1);
		Right(ov, OV_UW - 16, y - 1, s, sel ? C_BLUE : C_FAINT);
		ov_text(ov, 18, y - 1, menu_fit(g->name, OV_UW - 16 - vw - 10 - 18, 0), sel ? C_INK : C_INK2, 1);
	}

	// the bottom line: the buttons
	ov_rect(ov, 0, OV_UH - 21, OV_UW, 1, C_RULE);
	int c = l->circle_confirms;
	if (l->count)
		snprintf(s, sizeof(s), "%s %s   %s %s   %s %s", menu_button(MENU_BTN_OK, c), tr("play"), menu_button(MENU_BTN_TRIANGLE, c), tr("look again"),
			menu_button(MENU_BTN_BACK, c), tr("quit"));
	else
		snprintf(s, sizeof(s), "%s %s   %s %s", menu_button(MENU_BTN_TRIANGLE, c), tr("look again"), menu_button(MENU_BTN_BACK, c), tr("quit"));
	ov_text(ov, 16, OV_UH - 16, menu_fit(s, OV_UW - 32, 0), C_SLATE, 1);
	ov->visible = 1;
}
