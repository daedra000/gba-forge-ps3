/*
overlay.h: an ARGB canvas drawn by the CPU (menus, prompts, notes) and shown over the game.
1280x720 pixels, so text in any language is sharp on the TV; the drawing calls take
coordinates in 320x180 units (OV_UNIT pixels each), the layout the menus were drawn for.
Text is TrueType (text.h) when the fonts are there, else the 5x7 pixel font (English).

In a right-to-left language (Arabic: lang_rtl()) everything is mirrored: x counts from the right
edge, a rectangle, an image or a line of text placed at x lands at the same distance from the
right. Callers lay out left to right as always; images aren't flipped, only placed.
*/
#ifndef OVERLAY_H
#define OVERLAY_H

#include <stdint.h>

#define OV_UNIT 4
#define OV_UW 320		// units
#define OV_UH 180
#define OV_W (OV_UW * OV_UNIT)	// pixels
#define OV_H (OV_UH * OV_UNIT)

typedef struct {
	uint32_t px[OV_W * OV_H];		// 0xAARRGGBB; alpha 0 shows the game
	int visible;
	int changed;					// redrawn since the screen last took it
	// pixel rows [y0, y1) (empty when y0 >= y1): dirty, changed since the screen last took them
	// (only those are copied again); ink, drawn on since the last ov_clear (the rest is clear)
	int dirty_y0, dirty_y1, ink_y0, ink_y1;
} overlay_t;

void ov_taken(overlay_t *o);		// the screen has the dirty rows: none are dirty now

void ov_clear(overlay_t *o);
void ov_rect(overlay_t *o, int x, int y, int w, int h, uint32_t argb);
// UTF-8 text with its top at y; scale 1 (body) or 2 (headings); bold for titles. Returns the x after it
int ov_text(overlay_t *o, int x, int y, const char *s, uint32_t argb, int scale);
int ov_text_bold(overlay_t *o, int x, int y, const char *s, uint32_t argb, int scale);
int ov_text_width(const char *s, int scale);
int ov_text_width_bold(const char *s, int scale);	// (as ov_text_bold draws it)
// word-wrapped into width w (a long word or CJK breaks between characters); returns the y below it
int ov_text_wrap(overlay_t *o, int x, int y, int w, const char *s, uint32_t argb);
int ov_text_lines(int w, const char *s);		// how many lines ov_text_wrap makes of it
#define OV_LINE 10		// units from one wrapped line to the next
// an image (0xAARRGGBB, sw x sh) scaled into w x h units
void ov_image(overlay_t *o, int x, int y, int w, int h, const uint32_t *src, int sw, int sh);

#endif
