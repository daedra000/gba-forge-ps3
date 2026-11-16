/*
text.h: TrueType text on the overlay, in any of the launcher's languages. PS3 World's font.c
(stb_truetype, a glyph cache, Arabic joined and laid right to left), adapted to draw straight
into the overlay's pixels.

Fonts: DejaVu Sans (regular and bold) from USRDIR/fonts for Latin, Cyrillic, Greek and Arabic;
the console's own /dev_flash fonts for Japanese, Korean and Chinese. Without fonts (the PC
tests) text_ok() is 0 and the overlay falls back to its 5x7 pixel font.
*/
#ifndef TEXT_H
#define TEXT_H

#include <stdint.h>

int text_init(const char *fonts_dir);		// 1 if the fonts loaded
int text_ok(void);
// draws UTF-8 at (x, y) = the top of the line, px tall; cut with "…" past maxw (0: no limit).
// Returns the width drawn. dst: 0xAARRGGBB pixels, stride pixels a row, w x h
int text_draw(uint32_t *dst, int stride, int w, int h, int bold, int px, int x, int y, const char *s, uint32_t argb, int maxw);
int text_width(int bold, int px, const char *s);

#endif
