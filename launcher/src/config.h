/*
config.h: USRDIR/gbaforge.ini (docs/INTERFACE.md, format 1).
*/
#ifndef CONFIG_H
#define CONFIG_H

#include <stdint.h>

#define CONFIG_FORMAT 1

enum { SCALE_INTEGER, SCALE_FIT, SCALE_STRETCH };
enum { FILTER_NEAREST, FILTER_SMOOTH, FILTER_LCD, FILTER_CRT, FILTER_COUNT };
enum { LAYOUT_PS, LAYOUT_NINTENDO };
enum { BIOS_AUTO, BIOS_HLE };
// [emu] save_type, rtc: a GBA game's cartridge as mGBA should take it, where its own detection gets it wrong
// (a ROM hack whose game code isn't in mGBA's list: Pokemon Ruby's clock missing, "the internal battery
// has run dry"). Auto: mGBA's detection and its list of games
enum { SAVE_AUTO, SAVE_SRAM, SAVE_EEPROM, SAVE_EEPROM512, SAVE_FLASH512, SAVE_FLASH1M };
enum { RTC_AUTO, RTC_ON, RTC_OFF };
// [emu] resume: where the game was left, kept on quitting (saves/auto.ss) and at the next start offered
// (ask), loaded straight away (always), or neither (off)
enum { RESUME_ASK, RESUME_ALWAYS, RESUME_OFF };

typedef struct {
	int format;
	char title[128];
	char title_id[10];
	char rom[64];
	int have_crc;
	uint32_t rom_crc32;
	char game_code[8];
	int scale, filter, layout, bios;
	int frame_blend;		// each frame shown mixed 50/50 with the one before (the GBA screen's ghosting)
	int save_type, rtc, resume;
} config_t;

void config_defaults(config_t *c);
// parses the file's text (NUL-terminated). 0 on a fatal error, with the reason in err;
// a missing optional key keeps its default
int config_parse(config_t *c, const char *text, char *err, int errlen);

// saves/picture.txt: the pause menu's Picture, Filter and Frame blending, kept for the game. Two lines,
// "scale filter blend" picked, then gbaforge.ini's three when they were picked.
// picture_read: 1 (and pick[3]) if it's readable and was made over these gbaforge.ini options (a PKG
// built again with others wins); picture_write: the text, its length returned
int picture_read(const char *text, int scale, int filter, int blend, int pick[3]);
int picture_write(char *out, int size, const int pick[3], int scale, int filter, int blend);

// saves/options.txt: the pause menu's other choices, kept for the game. "name value" lines (an unknown
// name, or a value out of range, is skipped: its default stays)
//   shades 0..3    an original Game Boy game's (colour.h's SHADES_*; 3: the Game Boy Color's, where it has some)
//   look 0..1      a GBA or Game Boy Color game's (LOOK_*)
//   ff_speed 2|3|0 fast-forward: the game's frames a frame shown (0: as many as there's time for)
//   ff_toggle 0|1  R2 turns it on and off (else: while held)
typedef struct { int shades, look, ff_speed, ff_toggle; } options_t;
void options_defaults(options_t *o);
void options_read(const char *text, options_t *o);
int options_write(char *out, int size, const options_t *o);

#endif
