/*
colour.c: colour.h.

The LCD's colours: the widely used formulas from byuu/Near's emulators (higan, bsnes): a GBA's screen
as gamma 4.0 light mixed between the channels, back to gamma 2.2 and dimmed; a Game Boy Color's as a
plain mix of the channels, its brightest kept under full.
*/
#include <math.h>

#include "colour.h"

const uint32_t colour_shades[SHADES_COUNT][4] = {
	{0xf8f8f8, 0xa8a8a8, 0x505050, 0x000000},		// grey (mGBA's own)
	{0x9bbc0f, 0x8bac0f, 0x306230, 0x0f380f},		// the first Game Boy's green
	{0xc4cfa1, 0x8b956d, 0x4d533c, 0x1f1f1f},		// the Game Boy Pocket's
};

static uint32_t Byte(double v)
{
	if (v < 0) v = 0;
	if (v > 1) v = 1;
	return (uint32_t)(v * 255.0 + 0.5);
}

void colour_lcd_table(uint32_t *table, int gbc)
{
	for (int i = 0; i < 32768; i++) {
		int r = i & 31, g = (i >> 5) & 31, b = (i >> 10) & 31;
		uint32_t R, G, B;
		if (gbc) {
			R = (uint32_t)(r * 26 + g * 4 + b * 2);
			G = (uint32_t)(g * 24 + b * 8);
			B = (uint32_t)(r * 6 + g * 4 + b * 22);
			R = (R > 960 ? 960 : R) * 255 / 960;
			G = (G > 960 ? 960 : G) * 255 / 960;
			B = (B > 960 ? 960 : B) * 255 / 960;
		} else {
			double lr = pow(r / 31.0, 4.0), lg = pow(g / 31.0, 4.0), lb = pow(b / 31.0, 4.0);
			const double dim = 255.0 / 280.0;
			R = Byte(pow((0 * lb + 50 * lg + 255 * lr) / 255.0, 1 / 2.2) * dim);
			G = Byte(pow((30 * lb + 230 * lg + 10 * lr) / 255.0, 1 / 2.2) * dim);
			B = Byte(pow((220 * lb + 10 * lg + 50 * lr) / 255.0, 1 / 2.2) * dim);
		}
		table[i] = B << 16 | G << 8 | R;
	}
}

void colour_apply(const uint32_t *table, const uint32_t *in, uint32_t *out, int w, int h, int stride)
{
	for (int y = 0; y < h; y++) {
		const uint32_t *a = in + y * stride;
		uint32_t *o = out + y * stride;
		for (int x = 0; x < w; x++) {
			uint32_t c = a[x];
			o[x] = table[((c >> 3) & 31) | ((c >> 6) & 0x3e0) | ((c >> 9) & 0x7c00)];
		}
	}
}
