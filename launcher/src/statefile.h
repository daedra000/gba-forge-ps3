/*
statefile.h: save state files (USRDIR/saves/slotN.ss, N = 1..9). Platform-free.

  0x00  "GBFS"
  0x04  u32 version (2; 1 had no checksum, still read)
  0x08  u32 the ROM's CRC32 (a state only loads into the game that made it)
  0x0C  u32 0
  0x10  u64 when it was saved: seconds since 1970, UTC
  0x18  u32 thumbnail width, u32 height (80 x 53)
  0x20  u32 core state size
  0x24  u32 CRC32 of mGBA's state (version 2)
  0x28  thumbnail, 0xAARRGGBB, rows top first
  ....  mGBA's state (core->saveState)
All numbers big-endian.
*/
#ifndef STATEFILE_H
#define STATEFILE_H

#include <stdint.h>
#include <stddef.h>

#define STATE_VERSION 2
#define STATE_SLOTS 9
#define THUMB_W 80
#define THUMB_H 53
#define STATE_HEADER 0x28
#define STATE_HEAD_BYTES (STATE_HEADER + THUMB_W * THUMB_H * 4)	// enough to show a slot in the menu

typedef struct {
	int used;
	uint64_t saved;					// UTC seconds
	uint32_t thumb[THUMB_W * THUMB_H];	// 0xAARRGGBB
} slot_info_t;

// frame: emu_frame() (0x00BBGGRR, stride 256). Caller frees.
uint8_t *statefile_make(const uint32_t *frame, uint32_t rom_crc, uint64_t saved, const void *state, size_t state_size, size_t *out_len);

// reads a slot's header (+ thumbnail, if there). 0 with a reason if it isn't a state of this game
int statefile_info(const uint8_t *data, size_t len, uint32_t rom_crc, slot_info_t *info, char *err, int errlen);

// the core state's size a file says it holds (its header is enough); 0 if it isn't a state
size_t statefile_core_size(const uint8_t *data, size_t len);

// the core state inside a whole file; 0 with a reason if it can't be used
int statefile_state(const uint8_t *data, size_t len, uint32_t rom_crc, size_t expect_size,
	const uint8_t **state, char *err, int errlen);

// why the last statefile_info/statefile_state failed, in a few words for the player: an English
// N_() key to pass through tr() (err has the details, for the log)
const char *statefile_why(void);

#endif
