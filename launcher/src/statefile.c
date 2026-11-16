/*
statefile.c: statefile.h.
*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include <mgba-util/crc32.h>

#include "statefile.h"
#include "emu.h"
#include "lang.h"

// the last failure in a few words for the player (translated by the caller: tr()); err has the details
static const char *why = "";
const char *statefile_why(void) { return why; }

static void Put32(uint8_t *p, uint32_t v) { p[0] = v >> 24; p[1] = v >> 16; p[2] = v >> 8; p[3] = v; }
static uint32_t Get32(const uint8_t *p) { return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3]; }

uint8_t *statefile_make(const uint32_t *frame, uint32_t rom_crc, uint64_t saved, const void *state, size_t state_size, size_t *out_len)
{
	size_t len = STATE_HEADER + THUMB_W * THUMB_H * 4 + state_size;
	uint8_t *f = calloc(1, len);
	if (!f) return NULL;
	memcpy(f, "GBFS", 4);
	Put32(f + 0x04, STATE_VERSION);
	Put32(f + 0x08, rom_crc);
	Put32(f + 0x10, (uint32_t)(saved >> 32));
	Put32(f + 0x14, (uint32_t)saved);
	Put32(f + 0x18, THUMB_W);
	Put32(f + 0x1C, THUMB_H);
	Put32(f + 0x20, (uint32_t)state_size);
	Put32(f + 0x24, doCrc32(state, state_size));
	// the thumbnail: the game's picture (emu_width x emu_height: a GBA's 240x160, a Game Boy's 160x144)
	// fitted into THUMB_W x THUMB_H in its own shape, each pixel the average of the block it covers;
	// the bars beside a squarer picture dark
	int fw = emu_width(), fh = emu_height();
	if (fw <= 0 || fw > EMU_W || fh <= 0 || fh > EMU_H) { fw = EMU_W; fh = EMU_H; }
	int tw = THUMB_W, th = THUMB_H;
	if (fw * THUMB_H > fh * THUMB_W) th = (fh * THUMB_W + fw / 2) / fw; else tw = (fw * THUMB_H + fh / 2) / fh;
	if (tw < 1) tw = 1;
	if (th < 1) th = 1;
	int ox = (THUMB_W - tw) / 2, oy = (THUMB_H - th) / 2;
	uint8_t *t = f + STATE_HEADER;
	for (int y = 0; y < THUMB_H; y++)
		for (int x = 0; x < THUMB_W; x++) {
			uint32_t px = 0xff11161du;		// (the menu's sunk colour)
			if (x >= ox && x < ox + tw && y >= oy && y < oy + th) {
				int x0 = (x - ox) * fw / tw, x1 = (x - ox + 1) * fw / tw, y0 = (y - oy) * fh / th, y1 = (y - oy + 1) * fh / th;
				if (x1 <= x0) x1 = x0 + 1;
				if (y1 <= y0) y1 = y0 + 1;
				unsigned r = 0, g = 0, b = 0, n = 0;
				for (int j = y0; j < y1; j++)
					for (int i = x0; i < x1; i++) {
						uint32_t c = frame[j * EMU_STRIDE + i];
						r += c & 0xff; g += (c >> 8) & 0xff; b += (c >> 16) & 0xff; n++;
					}
				px = 0xff000000u | (r / n) << 16 | (g / n) << 8 | (b / n);
			}
			Put32(t + (y * THUMB_W + x) * 4, px);
		}
	memcpy(f + STATE_HEADER + THUMB_W * THUMB_H * 4, state, state_size);
	*out_len = len;
	return f;
}

static int Header(const uint8_t *d, size_t len, uint32_t rom_crc, char *err, int errlen)
{
	if (len < STATE_HEADER || memcmp(d, "GBFS", 4) != 0) { why = N_("not a save state"); snprintf(err, errlen, "not a save state"); return 0; }
	uint32_t v = Get32(d + 4);
	if (v > STATE_VERSION) { why = N_("made by a newer launcher"); snprintf(err, errlen, "a save state from a newer launcher (format %u)", (unsigned)v); return 0; }
	if (v < 1) { why = N_("the file is damaged"); snprintf(err, errlen, "damaged save state (format %u)", (unsigned)v); return 0; }
	if (Get32(d + 8) != rom_crc) { why = N_("saved from another game"); snprintf(err, errlen, "saved from another game (ROM %08X)", (unsigned)Get32(d + 8)); return 0; }
	if (Get32(d + 0x18) != THUMB_W || Get32(d + 0x1C) != THUMB_H) { why = N_("the file is damaged"); snprintf(err, errlen, "damaged save state"); return 0; }
	return 1;
}

int statefile_info(const uint8_t *d, size_t len, uint32_t rom_crc, slot_info_t *info, char *err, int errlen)
{
	memset(info, 0, sizeof(*info));
	if (!Header(d, len, rom_crc, err, errlen)) return 0;
	info->used = 1;
	info->saved = (uint64_t)Get32(d + 0x10) << 32 | Get32(d + 0x14);
	if (len >= STATE_HEAD_BYTES)
		for (int i = 0; i < THUMB_W * THUMB_H; i++) info->thumb[i] = Get32(d + STATE_HEADER + i * 4);
	return 1;
}

size_t statefile_core_size(const uint8_t *d, size_t len)
{
	return len >= STATE_HEADER && memcmp(d, "GBFS", 4) == 0 ? Get32(d + 0x20) : 0;
}

int statefile_state(const uint8_t *d, size_t len, uint32_t rom_crc, size_t expect_size, const uint8_t **state, char *err, int errlen)
{
	if (!Header(d, len, rom_crc, err, errlen)) return 0;
	size_t size = Get32(d + 0x20);
	if (size != expect_size) { why = N_("made by another launcher version"); snprintf(err, errlen, "save state from another emulator version (%u bytes, want %u)", (unsigned)size, (unsigned)expect_size); return 0; }
	if (len < STATE_HEAD_BYTES + size) { why = N_("the file is damaged"); snprintf(err, errlen, "save state is cut short"); return 0; }
	// (format 1 had no checksum)
	if (Get32(d + 4) >= 2 && doCrc32(d + STATE_HEAD_BYTES, size) != Get32(d + 0x24)) {
		why = N_("the file is damaged");
		snprintf(err, errlen, "save state's checksum doesn't match (damaged)");
		return 0;
	}
	*state = d + STATE_HEAD_BYTES;
	return 1;
}
