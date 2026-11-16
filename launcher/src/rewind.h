/*
rewind.h: the last minute or so of the game, to step back through (L2 held). Platform-free.

The core's own save state (emu_state_save: the game's memory and registers, not the battery save, so
rewinding never undoes an in-game save) taken every REWIND_EVERY frames. The newest is kept whole;
each older one as its difference from the one after it (XOR, runs of unchanged words skipped), which
for 4 frames of a GBA game is a few KB rather than the state's ~400 KB. The oldest are let go to stay
within a byte budget and a step count.
*/
#ifndef REWIND_H
#define REWIND_H

#include <stddef.h>
#include <stdint.h>

#define REWIND_EVERY 4				// frames between snapshots (15 a second)
#define REWIND_STEPS 900			// at most a minute of them
#define REWIND_BUDGET (24u << 20)	// bytes for the differences (the newest, whole, is beside this)

// state_size: emu_state_size() (a multiple of 4). 0 if there's no memory for it (rewind then off)
int rewind_init(size_t state_size, size_t budget, int max_steps);
void rewind_free(void);
void rewind_clear(void);			// a jump (a state loaded, a reset): what was before isn't the past now

// a snapshot (state_size bytes). 0 if it couldn't be kept (no memory even after letting old ones go)
int rewind_push(const uint8_t *state);
// the newest snapshot into out (state_size bytes), then it's gone: the next one is older. 0 when none
int rewind_pop(uint8_t *out);

int rewind_steps(void);				// snapshots held
size_t rewind_bytes(void);			// the differences' bytes

#endif
