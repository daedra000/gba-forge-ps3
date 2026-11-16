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
const char *save_check_name(int result);

#endif
