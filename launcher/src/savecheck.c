/*
savecheck.c: savecheck.h.
*/
#include "savecheck.h"

int save_check(const uint8_t *d, size_t len)
{
	static const size_t sizes[] = {512, 8192, 32768, 65536, 131072};
	if (!d || len == 0) return SAVE_MISSING;
	int ok = 0;
	for (unsigned i = 0; i < sizeof(sizes) / sizeof(sizes[0]); i++)
		if (len == sizes[i] || len == sizes[i] + 16) ok = 1;
	if (!ok) return SAVE_DAMAGED;
	size_t body = len > 16 && (len - 16) % 512 == 0 ? len - 16 : len;
	for (size_t i = 1; i < body; i++)
		if (d[i] != d[0]) return SAVE_OK;
	return SAVE_BLANK;
}

int save_check_gb(const uint8_t *d, size_t len)
{
	if (!d || len == 0) return SAVE_MISSING;
	size_t body = 0;
	for (size_t p = 256; p <= 131072; p <<= 1)
		if (len >= p && len - p < 64) body = p;
	if (!body) return SAVE_DAMAGED;
	for (size_t i = 1; i < body; i++)
		if (d[i] != d[0]) return SAVE_OK;
	return SAVE_BLANK;
}

const char *save_check_name(int r)
{
	return r == SAVE_OK ? "ok" : r == SAVE_BLANK ? "blank" : r == SAVE_DAMAGED ? "damaged (odd size)" : "missing";
}
