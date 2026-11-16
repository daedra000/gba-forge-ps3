/*
text.h: TrueType text on the overlay, in any of the launcher's languages. PS3 World's font.c
(stb_truetype, a glyph cache, Arabic joined and laid right to left), adapted to draw straight
into the overlay's pixels.

Fonts: DejaVu Sans (regular and bold) from USRDIR/fonts for Latin, Cyrillic, Greek and Arabic;
the console's own /dev_flash fonts for Japanese, Korean and Chinese. Without USRDIR/fonts, the
console's own Latin font draws everything (English). Only with no font at all (the PC tests,
an emulator without /dev_flash) is text_ok() 0 and the overlay's 5x7 pixel font the last resort.
*/
#ifndef TEXT_H
#define TEXT_H

#include <stdint.h>

int text_init(const char *fonts_dir);		// 1 if the fonts loaded
// 1 if the fonts that came with the launcher (DejaVu: every language) are the ones drawing;
// 0 if the console's own stand in (Latin and CJK only) or none could be read
int text_bundled(void);
int text_ok(void);
// draws UTF-8 at (x, y) = the top of the line, px tall; cut with "…" past maxw (0: no limit).
// Returns the width drawn. dst: 0xAARRGGBB pixels, stride pixels a row, w x h
int text_draw(uint32_t *dst, int stride, int w, int h, int bold, int px, int x, int y, const char *s, uint32_t argb, int maxw);
int text_width(int bold, int px, const char *s);

#endif
