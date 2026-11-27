/*
library.h: the standalone launcher's game list (one PKG, every game: docs/INTERFACE.md, "The standalone
launcher"). Platform-free: main_ps3.c reads the folders and hands each file name in; this keeps the
games, sorts them, takes the pad's buttons and draws the list on the overlay.
*/
#ifndef LIBRARY_H
#define LIBRARY_H

#include <stdint.h>
#include <stddef.h>
#include "overlay.h"

#define LIB_MAX 2000			// games in the list (the rest of a bigger folder isn't shown)
#define LIB_PATH 256
#define LIB_ROWS 11				// rows on the screen at once

enum { LIB_GBA = 1, LIB_GB, LIB_GBC };		// what the file's extension says (the header decides at start)

typedef struct {
	char path[LIB_PATH];		// the ROM, a full path
	char name[128];				// the file name without its extension (what the list shows)
	char where[12];				// "HDD", "USB 0"... (the list's right column)
	int kind;					// LIB_*
} lib_game_t;

typedef struct {
	lib_game_t *games;
	int count, cap;
	int dropped;				// files past LIB_MAX, or paths too long
	int cursor, top;			// the picked row, the first row shown
	int circle_confirms;		// the console's setting (Japanese/Asian consoles confirm with O)
	uint32_t held_prev, ignore;
	int repeat;
} library_t;

// a ROM's extension (.gba .agb .mb, .gb .sgb, .gbc; any case): LIB_*, or 0 for anything else
int library_kind(const char *file);
// dir + "/" + file into the list, if it's a ROM (1 if added)
int library_add(library_t *l, const char *dir, const char *file, const char *where);
// A to Z by name (any case), each path once; the cursor kept on the game it was on
void library_sort(library_t *l);
void library_clear(library_t *l);			// no games (the memory kept, for a look again)
void library_free(library_t *l);
int library_find(const library_t *l, const char *path);	// the game's row, -1 if it isn't there
void library_pick(library_t *l, int row);			// the cursor on that row (kept in the list), shown

// the folder (under USRDIR/saves) for a game's saves: its file name (with the extension: a .gb and a
// .gbc of the same name are two games), without a path, never "." or "..", at most 96 bytes (whole UTF-8)
void library_save_name(const char *path, char *out, size_t size);

typedef enum { LIB_NOTHING, LIB_PLAY, LIB_RESCAN, LIB_QUIT } lib_action_t;
// the list waking up: what's held now is ignored until it's let go (the X that left a game)
void library_open(library_t *l);
// buttons: the pad's PAD_* held now. Up/down a row (repeating), left/right or L1/R1 a page
lib_action_t library_input(library_t *l, uint32_t buttons);
// the whole screen: "Looking for games" while scanning (looking 1), else the list, or how to fill it
void library_draw(const library_t *l, overlay_t *ov, int looking);

#endif
