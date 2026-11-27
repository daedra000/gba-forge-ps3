/*
menu.h: the pause menu (L2 or R3 in game). Platform-free: it takes the pad's buttons and draws
on the overlay; main_ps3.c does what it asks (save, load, reset, quit).
*/
#ifndef MENU_H
#define MENU_H

#include <stdint.h>
#include "overlay.h"
#include "statefile.h"

enum { COLOURS_SHADES, COLOURS_LOOK, COLOURS_SGB };
typedef enum { MENU_NOTHING, MENU_RESUME, MENU_SAVE, MENU_LOAD, MENU_RESET, MENU_QUIT, MENU_DISPLAY, MENU_LANGUAGE, MENU_OPTIONS } menu_action_t;

typedef struct {
	int open;
	int cursor;
	int slot;					// 0..8
	int reset_armed;			// Reset pressed once: press again to reset
	int circle_confirms;		// the console's setting (Japanese/Asian consoles confirm with O)
	int scale, filter, blend;	// the picture (config.h's values; kept for the game by main_ps3.c)
	int colours;				// what Colours offers: COLOURS_SHADES, COLOURS_LOOK or COLOURS_SGB (fixed)
	int shades, look;			// colour.h's SHADES_*, LOOK_*
	int gbc_ok;					// the Game Boy Color has colours for this game: SHADES_GBC is offered
	int ff_speed, ff_toggle;	// fast-forward: 2 or 3 frames a frame, 0 as many as there's time for; R2 toggles it (else while held)
	int language;				// 0: the console's; n: lang_choices[n - 1] (remembered by main_ps3.c)
	int languages_ok;			// the bundled fonts are there: any language can be drawn (else English only)
	int standalone;				// the standalone launcher: Quit goes back to its list of games
	char msg[160];			// (a reason in Japanese is over 100 bytes)
	int msg_ok;
	int msg_frames;
	uint32_t held_prev;
	uint32_t ignore;			// held as it opened: ignored until let go
	int repeat;
} menu_t;

void menu_open(menu_t *m);

// Start + Select together open the menu too. So that the game doesn't see whichever came first
// (and open its own pause screen under ours), a lone Start or Select is held back for a few frames
// while the other may follow; a tap shorter than that still reaches the game, just late.
// With Cross or Circle held (A + B + Start + Select: the soft reset) it's all the game's.
typedef struct { uint32_t waiting; int frames; uint32_t tap; int tap_frames; } menu_combo_t;
// held/pressed: the pad's PAD_* now and newly; *game: what the game gets. 1: open the menu
int menu_combo(menu_combo_t *c, uint32_t held, uint32_t pressed, uint32_t *game);
#define COMBO_GRACE 3		// frames a lone Start or Select waits (50 ms)
// buttons: the pad's PAD_* held now. Returns what to do (MENU_DISPLAY: scale/filter/blend changed;
// MENU_OPTIONS: shades/look/fast-forward changed; MENU_LANGUAGE: language changed)
menu_action_t menu_input(menu_t *m, uint32_t buttons);
void menu_message(menu_t *m, const char *text, int ok);
// tz: seconds to add to UTC for the console's local time
void menu_draw(const menu_t *m, overlay_t *ov, const char *title, const slot_info_t *slots, long tz, double fps, double emu_ms);

// a question before the game starts (e.g. "Continue where you left off?"): a title, up to two
// lines, an optional thumbnail (THUMB_W x THUMB_H, 0xAARRGGBB), and the two buttons' meanings
void menu_draw_prompt(overlay_t *ov, const char *title, const char *line1, const char *line2,
	const uint32_t *thumb, const char *ok_label, const char *back_label, int circle_confirms);

// s cut to fit max units, with an ellipsis (bold: as ov_text_bold draws it); a static buffer
const char *menu_fit(const char *s, int max, int bold);
// a button's symbol (letters without the fonts): confirm and back as the console has them, and triangle
enum { MENU_BTN_OK, MENU_BTN_BACK, MENU_BTN_TRIANGLE };
const char *menu_button(int which, int circle_confirms);

// a short note at the bottom left, over the game ("Saved to slot 2")
void menu_draw_note(overlay_t *ov, const char *text, int ok);

#endif
