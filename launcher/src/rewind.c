/*
rewind.c: rewind.h.

A difference is a list of records, each "skip" words left as they are, then "copy" words to XOR in
(two uint32_t, then the words). Applying the difference between newer and older to newer gives older.
*/
#include <stdlib.h>
#include <string.h>
#include "rewind.h"

typedef struct { uint32_t *data; size_t words; } diff_t;

static size_t words;			// a state, in uint32_t
static uint32_t *newest;		// the newest snapshot, whole
static int have_newest;
static uint32_t *scratch;		// a difference being made (worst case: every other word changed)
static diff_t *ring;			// the differences, oldest at tail
static int cap, head, count;
static size_t budget, bytes;

int rewind_init(size_t state_size, size_t budget_bytes, int max_steps)
{
	rewind_free();
	if (!state_size || state_size % 4 || max_steps < 1) return 0;
	words = state_size / 4;
	newest = malloc(state_size);
	scratch = malloc((words + 2) * 2 * sizeof(uint32_t));
	ring = calloc((size_t)max_steps, sizeof(diff_t));
	if (!newest || !scratch || !ring) { rewind_free(); return 0; }
	cap = max_steps;
	budget = budget_bytes;
	return 1;
}

static void Drop_Oldest(void)
{
	int tail = (head - count + cap) % cap;
	bytes -= ring[tail].words * sizeof(uint32_t);
	free(ring[tail].data);
	ring[tail].data = NULL;
	count--;
}

void rewind_clear(void)
{
	while (count) Drop_Oldest();
	head = 0;
	have_newest = 0;
}

void rewind_free(void)
{
	if (ring) rewind_clear();
	free(newest); free(scratch); free(ring);
	newest = scratch = NULL;
	ring = NULL;
	cap = count = head = have_newest = 0;
	bytes = 0;
}

// the difference between a and b (XOR), runs of equal words skipped; returns its length in words
static size_t Diff(const uint32_t *a, const uint32_t *b, uint32_t *out)
{
	size_t n = 0, i = 0;
	while (i < words) {
		size_t s = i;
		while (i < words && a[i] == b[i]) i++;
		if (i == words) break;		// (equal to the end: nothing more to say)
		size_t c = i;
		// a run of changes; a single equal word in it is cheaper copied than a new record
		while (i < words && (a[i] != b[i] || (i + 1 < words && a[i + 1] != b[i + 1]))) i++;
		out[n++] = (uint32_t)(c - s);
		out[n++] = (uint32_t)(i - c);
		for (size_t k = c; k < i; k++) out[n++] = a[k] ^ b[k];
	}
	return n;
}

static void Apply(uint32_t *state, const uint32_t *d, size_t n)
{
	size_t i = 0, w = 0;
	while (i + 2 <= n) {
		w += d[i++];
		uint32_t c = d[i++];
		for (uint32_t k = 0; k < c && i < n && w < words; k++) state[w++] ^= d[i++];
	}
}

int rewind_push(const uint8_t *state)
{
	if (!ring) return 0;
	if (have_newest) {
		size_t n = Diff(newest, (const uint32_t *)state, scratch);
		// room: in steps (the newest, whole, is one of them), and in bytes (the oldest go first)
		while (count && (count >= cap - 1 || bytes + n * sizeof(uint32_t) > budget)) Drop_Oldest();
		if (cap < 2) { memcpy(newest, state, words * 4); return 1; }		// (one step: only the newest)
		uint32_t *copy = n ? malloc(n * sizeof(uint32_t)) : NULL;
		while (n && !copy && count) { Drop_Oldest(); copy = malloc(n * sizeof(uint32_t)); }
		if (n && !copy) { rewind_clear(); memcpy(newest, state, words * 4); have_newest = 1; return 0; }
		if (n) memcpy(copy, scratch, n * sizeof(uint32_t));
		ring[head].data = copy;
		ring[head].words = n;
		head = (head + 1) % cap;
		count++;
		bytes += n * sizeof(uint32_t);
	}
	memcpy(newest, state, words * 4);
	have_newest = 1;
	return 1;
}

int rewind_pop(uint8_t *out)
{
	if (!ring || !have_newest) return 0;
	memcpy(out, newest, words * 4);
	if (count) {
		head = (head - 1 + cap) % cap;
		Apply(newest, ring[head].data, ring[head].words);		// the one before it
		bytes -= ring[head].words * sizeof(uint32_t);
		free(ring[head].data);
		ring[head].data = NULL;
		count--;
	} else {
		have_newest = 0;
	}
	return 1;
}

int rewind_steps(void) { return have_newest ? count + 1 : 0; }
size_t rewind_bytes(void) { return bytes; }
