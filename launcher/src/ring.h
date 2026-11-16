/*
ring.h: the sound between the emulation (one writer) and the audio thread (one reader):
interleaved stereo int16 frames, lock-free (each side moves only its own index).
*/
#ifndef RING_H
#define RING_H

#include <stdint.h>

#define RING_FRAMES 8192		// a power of two: 170 ms at 48 kHz

typedef struct {
	int16_t buf[RING_FRAMES * 2];
	volatile uint32_t wr, rd;	// frames written / read, ever (they wrap together)
} ring_t;

static inline uint32_t ring_fill(const ring_t *r) { return r->wr - r->rd; }

// what fits; the rest is dropped (the caller keeps the level well below full)
static inline int ring_write(ring_t *r, const int16_t *src, int frames)
{
	uint32_t room = RING_FRAMES - ring_fill(r);
	if ((uint32_t)frames > room) frames = room;
	uint32_t w = r->wr;
	for (int i = 0; i < frames; i++, w++) {
		uint32_t k = (w & (RING_FRAMES - 1)) * 2;
		r->buf[k] = src[i * 2];
		r->buf[k + 1] = src[i * 2 + 1];
	}
	__sync_synchronize();
	r->wr = w;
	return frames;
}

// up to frames; returns how many there were (the caller pads with silence)
static inline int ring_read(ring_t *r, int16_t *dst, int frames)
{
	uint32_t have = ring_fill(r);
	if ((uint32_t)frames > have) frames = have;
	__sync_synchronize();
	uint32_t rd = r->rd;
	for (int i = 0; i < frames; i++, rd++) {
		uint32_t k = (rd & (RING_FRAMES - 1)) * 2;
		dst[i * 2] = r->buf[k];
		dst[i * 2 + 1] = r->buf[k + 1];
	}
	__sync_synchronize();
	r->rd = rd;
	return frames;
}

#endif
