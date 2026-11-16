/*
config.h: USRDIR/gbaforge.ini (docs/INTERFACE.md, format 1).
*/
#ifndef CONFIG_H
#define CONFIG_H

#include <stdint.h>

#define CONFIG_FORMAT 1

enum { SCALE_INTEGER, SCALE_FIT, SCALE_STRETCH };
enum { FILTER_NEAREST, FILTER_SMOOTH, FILTER_LCD };
enum { LAYOUT_PS, LAYOUT_NINTENDO };
enum { BIOS_AUTO, BIOS_HLE };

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

#endif
