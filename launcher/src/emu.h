/*
emu.h: the GBA core behind one small interface (mGBA today). Platform-free:
the PS3 build and the host tests use the same file.

  emu_init(rom, size, bios_or_NULL, save_or_NULL, save_size, err, len)
  every frame:  emu_run_frame(keys); emu_audio_read(...); emu_frame() → 240x160
  emu_save_pending() → the game's battery save changed and settled: emu_save_copy() and write it
*/
#ifndef GBAFORGE_EMU_H
#define GBAFORGE_EMU_H

#include <stdint.h>
#include <stddef.h>

// the frame buffer: big enough for a GBA's picture (240x160); a Game Boy's is 160x144 in its top left.
// emu_width()/emu_height() are the game's own
#define EMU_W 240
#define EMU_H 160
#define EMU_STRIDE 256		// pixels from one row of emu_frame() to the next

// which system a ROM is for (its header, as mGBA tells them apart)
enum { EMU_NONE, EMU_GBA, EMU_GB };
int emu_rom_kind(const uint8_t *rom, size_t size);

// GBA keys (the hardware's KEYINPUT bit order)
enum {
	EMU_KEY_A = 1 << 0, EMU_KEY_B = 1 << 1, EMU_KEY_SELECT = 1 << 2, EMU_KEY_START = 1 << 3,
	EMU_KEY_RIGHT = 1 << 4, EMU_KEY_LEFT = 1 << 5, EMU_KEY_UP = 1 << 6, EMU_KEY_DOWN = 1 << 7,
	EMU_KEY_R = 1 << 8, EMU_KEY_L = 1 << 9,
};

// the ROM is copied; bios (16384 bytes, a GBA's: ignored for a Game Boy game) and save may be NULL.
// 0 on failure, with a reason in err
int emu_init(const uint8_t *rom, size_t rom_size, const uint8_t *bios, size_t bios_size,
	const uint8_t *save, size_t save_size, char *err, int errlen);
void emu_shutdown(void);

const char *emu_bios_used(void);		// "HLE" or "gba_bios.bin"
int emu_width(void);					// the game's picture: 240x160 (GBA), 160x144 (Game Boy / Color)
int emu_height(void);
const char *emu_system(void);			// "GBA", "GB" or "GBC"
void emu_game_title(char out[17]);		// the ROM header's, as the core reads it (a Game Boy's: up to 16 letters)
void emu_game_code(char out[16]);		// e.g. "AGB-AXVE"

// an original Game Boy game's four shades, lightest first (0xRRGGBB each), for the background and the
// sprites alike. emu_palettes(): 1 if they apply (not a Super Game Boy, Color or GBA game)
int emu_palettes(void);
int emu_super_game_boy(void);			// a Game Boy game in the Super Game Boy's colours
void emu_set_palette(const uint32_t colours[4]);
// the colours a Game Boy Color gives this original Game Boy game (its built-in table): 1 if it has some
int emu_gbc_colours(void);
void emu_use_gbc_colours(void);		// (kept over state loads and resets, as emu_set_palette's are)

// a GBA cartridge's save chip and clock, overriding mGBA's detection (config.h's SAVE_*, RTC_*; SAVE_AUTO /
// RTC_AUTO leave it be). Kept over resets. Nothing for a Game Boy game (its cartridge type says). 0: not a GBA game
int emu_cartridge(int save_type, int rtc);
const char *emu_save_type(void);		// what the game's save is now: "SRAM", "Flash 128 KB"... ("" not known yet)
int emu_has_rtc(void);

void emu_run_frame(uint32_t keys);
void emu_reset(void);
// cartridge clocks (Pokemon Ruby/Sapphire/Emerald, Boktai...): seconds since 1970 in the console's
// local time (UTC + its time zone and summer time); the core turns it into a date with no zone.
// (A Game Boy cartridge's clock, MBC3's, keeps UTC whatever this says: its save holds a time)
void emu_set_clock(int64_t (*local_now)(void));				// the game from the start (the battery save stays)
// the last frame: EMU_W x EMU_H, EMU_STRIDE pixels a row, 0x00BBGGRR (mGBA's 32-bit colour)
const uint32_t *emu_frame(void);

// sound: emu_audio_rate sets the output rate the core resamples to (frames a second,
// adjusted a little by the caller to keep its buffer level); read interleaved stereo
void emu_audio_rate(double rate);
int emu_audio_read(int16_t *out, int max_frames);
void emu_audio_drop(void);			// fast-forward: throw away what's there

// battery save (SRAM / Flash / EEPROM, + RTC): the core has synced it (writes settled)
int emu_save_pending(void);
// a copy of the save as a .sav file holds it; caller frees. NULL if the game has none
uint8_t *emu_save_copy(size_t *len);

// save states
size_t emu_state_size(void);
int emu_state_save(void *buf);			// buf: emu_state_size() bytes
int emu_state_load(const void *buf);

#define GBA_FPS (16777216.0 / 280896.0)	// 59.7275

#endif
