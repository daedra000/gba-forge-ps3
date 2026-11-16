/*
colour.h: the pause menu's Colours. Platform-free (the host tests use it too).

  - an original Game Boy game: its four shades (colour_shades, given to emu_set_palette)
  - a GBA or Game Boy Color game: Vivid (the colours as the game has them, made for a backlit screen)
    or Original (as the handheld's own LCD showed them: darker, softer, warmer; what the artists saw)
*/
#ifndef COLOUR_H
#define COLOUR_H

#include <stdint.h>

enum { SHADES_GREY, SHADES_GREEN, SHADES_POCKET, SHADES_COUNT };
extern const uint32_t colour_shades[SHADES_COUNT][4];		// 0xRRGGBB, lightest first
#define SHADES_GBC SHADES_COUNT		// the Game Boy Color's own colours, for a game it has some for (emu_gbc_colours)

enum { LOOK_VIVID, LOOK_ORIGINAL, LOOK_COUNT };

// the LCD's colours for each of the 32768 a game can have (index: r | g << 5 | b << 10, 5 bits each),
// as 0x00BBGGRR; gbc: a Game Boy Color's screen, else a GBA's
void colour_lcd_table(uint32_t *table, int gbc);
// a w x h picture through the table (0x00BBGGRR in and out, stride pixels a row)
void colour_apply(const uint32_t *table, const uint32_t *in, uint32_t *out, int w, int h, int stride);

// the CRT filter's light at a point of the picture on screen (0..255: how much of the game's colour
// shows there): scanlines, dark between the game's rows (rows: its picture's height, 160 or 144),
// and the tube's corners a little dimmer. (x, y) in a w x h picture
uint8_t colour_crt(int x, int y, int w, int h, int rows);

#endif
