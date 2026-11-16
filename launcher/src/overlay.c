/*
overlay.c: overlay.h.
*/
#include <string.h>
#include "overlay.h"
#include "text.h"
#include "font5x7.h"
#include "lang.h"

// (Arabic: mirrored, x from the right edge; never for the pixel font, which is English only)
static int Mirrored(void) { return text_ok() && lang_rtl(); }

#define U OV_UNIT
#define TEXT_PX(scale) ((scale) > 1 ? 58 : 30)		// TrueType sizes for scale 1 and 2, in pixels

void ov_clear(overlay_t *o)
{
	memset(o->px, 0, sizeof(o->px));
	o->changed = 1;
}

static void Rect_Px(overlay_t *o, int x, int y, int w, int h, uint32_t argb)
{
	if (x < 0) { w += x; x = 0; }
	if (y < 0) { h += y; y = 0; }
	if (x + w > OV_W) w = OV_W - x;
	if (y + h > OV_H) h = OV_H - y;
	for (int j = 0; j < h; j++) {
		uint32_t *row = o->px + (y + j) * OV_W + x;
		for (int i = 0; i < w; i++) row[i] = argb;
	}
}

void ov_rect(overlay_t *o, int x, int y, int w, int h, uint32_t argb)
{
	if (Mirrored()) x = OV_UW - x - w;
	Rect_Px(o, x * U, y * U, w * U, h * U, argb);
	o->changed = 1;
}

// ---- the 5x7 pixel font (no fonts loaded): each font pixel U*scale pixels square
static void Glyph5x7(overlay_t *o, int x, int y, int c, uint32_t argb, int scale)
{
	if (c < 32 || c > 126) c = '?';
	const unsigned char *g = font5x7[c - 32];
	for (int r = 0; r < 7; r++)
		for (int col = 0; col < 5; col++)
			if (g[r] & (0x10 >> col)) Rect_Px(o, (x + col * scale) * U, (y + r * scale) * U, scale * U, scale * U, argb);
}

static int Text(overlay_t *o, int x, int y, const char *s, uint32_t argb, int scale, int bold)
{
	o->changed = 1;
	if (text_ok()) {
		int px = x * U;
		if (Mirrored()) px = OV_W - px - text_width(bold, TEXT_PX(scale), s);		// (its start at the right)
		int w = text_draw(o->px, OV_W, OV_W, OV_H, bold, TEXT_PX(scale), px, y * U, s, argb, 0);
		return x + (w + U - 1) / U;
	}
	for (; *s; s++) {
		unsigned char c = (unsigned char)*s;
		if (c >= 0x80) { while ((s[1] & 0xc0) == 0x80) s++; c = '?'; }		// (one '?' a character)
		Glyph5x7(o, x, y, c, argb, scale);
		x += 6 * scale;
	}
	return x;
}

int ov_text(overlay_t *o, int x, int y, const char *s, uint32_t argb, int scale) { return Text(o, x, y, s, argb, scale, scale > 1); }
int ov_text_bold(overlay_t *o, int x, int y, const char *s, uint32_t argb, int scale) { return Text(o, x, y, s, argb, scale, 1); }

static int Width(const char *s, int scale, int bold)
{
	if (text_ok()) return (text_width(bold, TEXT_PX(scale), s) + U - 1) / U;
	int n = 0;
	for (; *s; s++) n += ((unsigned char)*s & 0xc0) != 0x80;
	return n * 6 * scale;
}

int ov_text_width(const char *s, int scale) { return Width(s, scale, scale > 1); }
int ov_text_width_bold(const char *s, int scale) { return Width(s, scale, 1); }

// the length in bytes of the UTF-8 character at s: never past a byte that doesn't continue it
// (a cut-off character at the end of a string mustn't take its terminator with it: the stress test)
static int Char_Len(const char *s)
{
	unsigned char c = (unsigned char)*s;
	int n = c < 0x80 ? 1 : (c & 0xe0) == 0xc0 ? 2 : (c & 0xf0) == 0xe0 ? 3 : 4;
	for (int i = 1; i < n; i++)
		if (((unsigned char)s[i] & 0xc0) != 0x80) return i;
	return n;
}

// o NULL: only measures (the y it would end at)
static int Wrap(overlay_t *o, int x, int y, int w, const char *s, uint32_t argb)
{
	char line[256];
	while (*s) {
		// as many characters as fit, then back to the last space (if there's one on the line)
		int n = 0, fit = 0, space = -1;
		while (s[n] && s[n] != '\n') {
			int cl = Char_Len(s + n);
			if (n + cl >= (int)sizeof(line)) break;
			memcpy(line, s, n + cl);
			line[n + cl] = 0;
			if (ov_text_width(line, 1) > w && n > 0) break;
			n += cl;
			if (s[n - 1] == ' ') space = n - 1;
			fit = n;
		}
		int take = (s[fit] && s[fit] != '\n' && space > 0) ? space : fit;
		if (take == 0) take = Char_Len(s);
		memcpy(line, s, take);
		line[take] = 0;
		if (o) ov_text(o, x, y, line, argb, 1);
		y += OV_LINE;
		s += take;
		while (*s == ' ') s++;
		if (*s == '\n') s++;
	}
	return y;
}

int ov_text_wrap(overlay_t *o, int x, int y, int w, const char *s, uint32_t argb) { return Wrap(o, x, y, w, s, argb); }
int ov_text_lines(int w, const char *s) { return Wrap(NULL, 0, 0, w, s, 0) / OV_LINE; }

void ov_image(overlay_t *o, int x, int y, int w, int h, const uint32_t *src, int sw, int sh)
{
	if (Mirrored()) x = OV_UW - x - w;		// (placed mirrored, not flipped)
	int px = x * U, py = y * U, pw = w * U, ph = h * U;
	for (int j = 0; j < ph; j++) {
		int yy = py + j;
		if (yy < 0 || yy >= OV_H) continue;
		const uint32_t *row = src + (j * sh / ph) * sw;
		for (int i = 0; i < pw; i++) {
			int xx = px + i;
			if (xx >= 0 && xx < OV_W) o->px[yy * OV_W + xx] = row[i * sw / pw];
		}
	}
	o->changed = 1;
}
