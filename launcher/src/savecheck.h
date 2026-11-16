/*
savecheck.h: does a battery save file look whole? Platform-free.
*/
#ifndef SAVECHECK_H
#define SAVECHECK_H

#include <stddef.h>
#include <stdint.h>

enum { SAVE_MISSING, SAVE_DAMAGED, SAVE_BLANK, SAVE_OK };

// SAVE_DAMAGED: a size no cartridge save has. SAVE_BLANK: every byte the same (erased, or never
// written). The sizes are the GBA's save chips (EEPROM 512 B / 8 KB, SRAM 32 KB, Flash 64 / 128 KB),
// each also with mGBA's 16-byte clock record after it
int save_check(const uint8_t *data, size_t len);
// the same for a Game Boy / Color game's cartridge RAM: 256 B (MBC7's EEPROM) to 128 KB, a power of two,
// with up to 63 bytes after it (an MBC3's or HuC3's clock: mGBA writes 44 or 48)
int save_check_gb(const uint8_t *data, size_t len);
const char *save_check_name(int result);

#endif
