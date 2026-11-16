/*
overlay.c: overlay.h.
*/
#include <string.h>
#include "overlay.h"
#include "font5x7.h"

void ov_clear(overlay_t *o)
{
	memset(o->px, 0, sizeof(o->px));
	o->changed = 1;
}

void ov_rect(overlay_t *o, int x, int y, int w, int h, uint32_t argb)
{
	if (x < 0) { w += x; x = 0; }
	if (y < 0) { h += y; y = 0; }
	if (x + w > OV_W) w = OV_W - x;
	if (y + h > OV_H) h = OV_H - y;
	for (int j = 0; j < h; j++)
		for (int i = 0; i < w; i++)
			o->px[(y + j) * OV_W + x + i] = argb;
	o->changed = 1;
}

static void Glyph(overlay_t *o, int x, int y, int c, uint32_t argb, int scale)
{
	if (c < 32 || c > 126) c = '?';
	const unsigned char *g = font5x7[c - 32];
	for (int r = 0; r < 7; r++)
		for (int col = 0; col < 5; col++) {
			if (!(g[r] & (0x10 >> col))) continue;
			for (int sy = 0; sy < scale; sy++)
				for (int sx = 0; sx < scale; sx++) {
					int px = x + col * scale + sx, py = y + r * scale + sy;
					if (px >= 0 && py >= 0 && px < OV_W && py < OV_H) o->px[py * OV_W + px] = argb;
				}
		}
}

int ov_text(overlay_t *o, int x, int y, const char *s, uint32_t argb, int scale)
{
	for (; *s; s++, x += 6 * scale)
		Glyph(o, x, y, (unsigned char)*s, argb, scale);
	o->changed = 1;
	return x;
}

int ov_text_width(const char *s, int scale) { return (int)strlen(s) * 6 * scale; }

int ov_text_wrap(overlay_t *o, int x, int y, int w, const char *s, uint32_t argb)
{
	int cols = w / 6;
	char line[64];
	if (cols < 1) return y;
	if (cols > 63) cols = 63;
	while (*s) {
		int n = (int)strlen(s);
		if (n > cols) {
			n = cols;
			while (n > 0 && s[n] != ' ') n--;		// back to the last space
			if (n == 0) n = cols;
		}
		memcpy(line, s, n);
		line[n] = 0;
		ov_text(o, x, y, line, argb, 1);
		y += 9;
		s += n;
		while (*s == ' ') s++;
	}
	return y;
}
