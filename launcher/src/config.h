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
	char language[8];		// [launcher] language: "auto" (the console's) or a code ("ar"); lowercase
} config_t;

void config_defaults(config_t *c);
// parses the file's text (NUL-terminated). 0 on a fatal error, with the reason in err;
// a missing optional key keeps its default
int config_parse(config_t *c, const char *text, char *err, int errlen);

#endif
