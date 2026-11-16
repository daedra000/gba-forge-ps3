/*
overlay.h: a small ARGB canvas drawn by the CPU (text, panels) and shown over the game,
scaled up to the screen with sharp pixels. 320x180 = 16:9; the 5x7 font in 6x9 cells
gives 53 columns and 20 rows.
*/
#ifndef OVERLAY_H
#define OVERLAY_H

#include <stdint.h>

#define OV_W 320
#define OV_H 180

typedef struct {
	uint32_t px[OV_W * OV_H];		// 0xAARRGGBB; alpha 0 shows the game
	int visible;
	int changed;					// redrawn since the screen last took it
} overlay_t;

void ov_clear(overlay_t *o);
void ov_rect(overlay_t *o, int x, int y, int w, int h, uint32_t argb);
// draws ASCII (others as '?'), scale 1 or 2; returns the x after it
int ov_text(overlay_t *o, int x, int y, const char *s, uint32_t argb, int scale);
int ov_text_width(const char *s, int scale);
// word-wrapped into width w; returns the y below the last line
int ov_text_wrap(overlay_t *o, int x, int y, int w, const char *s, uint32_t argb);

#endif
