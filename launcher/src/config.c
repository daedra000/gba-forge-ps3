/*
config.c: gbaforge.ini, parsed with inih (third_party/mgba/src/third-party/inih, BSD).
*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "ini.h"
#include "config.h"
#include "lang.h"

extern void plat_log(const char *fmt, ...) __attribute__((format(printf, 1, 2)));

typedef struct {
	config_t *c;
	char *err;
	int errlen;
	int failed;
	int have_format, have_title, have_id;
} parse_t;

static int Eq(const char *a, const char *b)
{
	for (; *a && *b; a++, b++)
		if (tolower((unsigned char)*a) != tolower((unsigned char)*b)) return 0;
	return *a == *b;
}

static void Copy(char *dst, size_t size, const char *src)
{
	snprintf(dst, size, "%s", src);
}

static int Fail(parse_t *p, const char *fmt, const char *a, const char *b)
{
	if (!p->failed) lang_error(p->err, p->errlen, fmt, a, b);		// (fmt: one or two %s)
	p->failed = 1;
	return 0;
}

// one of a list of names, or a fatal error
static int Pick(parse_t *p, const char *key, const char *v, const char *const *names, int *out)
{
	for (int i = 0; names[i]; i++)
		if (Eq(v, names[i])) { *out = i; return 1; }
	return Fail(p, N_("gbaforge.ini: %s = \"%s\" isn't a value it knows"), key, v);
}

static int Valid_Title_Id(const char *s)
{
	if (strlen(s) != 9) return 0;
	for (int i = 0; i < 4; i++) if (s[i] < 'A' || s[i] > 'Z') return 0;
	for (int i = 4; i < 9; i++) if (s[i] < '0' || s[i] > '9') return 0;
	return 1;
}

static int Handler(void *user, const char *section, const char *name, const char *value)
{
	parse_t *p = user;
	config_t *c = p->c;
	static const char *const scales[] = {"integer", "fit", "stretch", NULL};
	static const char *const filters[] = {"nearest", "smooth", "lcd", "crt", NULL};
	static const char *const layouts[] = {"ps", "nintendo", NULL};
	static const char *const bioses[] = {"auto", "hle", NULL};
	static const char *const offon[] = {"off", "on", NULL};
	static const char *const save_types[] = {"auto", "sram", "eeprom", "eeprom512", "flash512", "flash1m", NULL};
	static const char *const rtcs[] = {"auto", "on", "off", NULL};
	static const char *const resumes[] = {"ask", "always", "off", NULL};
	char key[96];
	snprintf(key, sizeof(key), "[%s] %s", section, name);

	if (Eq(section, "gbaforge") && Eq(name, "format")) {
		// digits only (INTERFACE.md: no inline comments; "1abc" isn't format 1)
		int n = 0, len = 0;
		for (; value[len] >= '0' && value[len] <= '9' && len < 6; len++) n = n * 10 + (value[len] - '0');
		c->format = (len > 0 && !value[len]) ? n : -1;
		p->have_format = 1;
	} else if (Eq(section, "game") && Eq(name, "title")) {
		if (strlen(value) > 127) return Fail(p, N_("gbaforge.ini: %s is longer than 127 bytes"), key, "");
		if (!*value) return Fail(p, N_("gbaforge.ini: %s is empty"), key, "");
		Copy(c->title, sizeof(c->title), value);
		p->have_title = 1;
	} else if (Eq(section, "game") && Eq(name, "title_id")) {
		if (!Valid_Title_Id(value)) return Fail(p, N_("gbaforge.ini: title_id \"%s\" isn't 4 capitals and 5 digits"), value, "");
		Copy(c->title_id, sizeof(c->title_id), value);
		p->have_id = 1;
	} else if (Eq(section, "game") && Eq(name, "rom")) {
		// (not ".", "..", or a hidden ".gba" whose save would be saves/.sav)
		if (!*value || value[0] == '.' || strchr(value, '/') || strchr(value, '\\') || strlen(value) >= sizeof(c->rom))
			return Fail(p, N_("gbaforge.ini: rom = \"%s\" must be a plain file name"), value, "");
		Copy(c->rom, sizeof(c->rom), value);
	} else if (Eq(section, "game") && Eq(name, "rom_crc32")) {
		// exactly 8 hex digits (strtoul would take "0x", "-1", spaces and more than 32 bits)
		uint32_t v = 0;
		int len = 0;
		for (; len < 9 && value[len]; len++) {
			char ch = value[len];
			int d = ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'a' && ch <= 'f' ? ch - 'a' + 10 : ch >= 'A' && ch <= 'F' ? ch - 'A' + 10 : -1;
			if (d < 0) break;
			v = v << 4 | (uint32_t)d;
		}
		c->have_crc = len == 8 && !value[len];
		c->rom_crc32 = c->have_crc ? v : 0;
		if (!c->have_crc) plat_log("config: rom_crc32 \"%s\" isn't 8 hex digits: ignored", value);
	} else if (Eq(section, "game") && Eq(name, "game_code")) {
		if (strlen(value) >= sizeof(c->game_code)) plat_log("config: game_code \"%s\" is longer than %d: cut", value, (int)sizeof(c->game_code) - 1);
		Copy(c->game_code, sizeof(c->game_code), value);
	} else if (Eq(section, "video") && Eq(name, "scale")) {
		return Pick(p, key, value, scales, &c->scale);
	} else if (Eq(section, "video") && Eq(name, "filter")) {
		return Pick(p, key, value, filters, &c->filter);
	} else if (Eq(section, "video") && Eq(name, "frame_blend")) {
		return Pick(p, key, value, offon, &c->frame_blend);
	} else if (Eq(section, "input") && Eq(name, "layout")) {
		return Pick(p, key, value, layouts, &c->layout);
	} else if (Eq(section, "emu") && Eq(name, "bios")) {
		return Pick(p, key, value, bioses, &c->bios);
	} else if (Eq(section, "emu") && Eq(name, "save_type")) {
		return Pick(p, key, value, save_types, &c->save_type);
	} else if (Eq(section, "emu") && Eq(name, "rtc")) {
		return Pick(p, key, value, rtcs, &c->rtc);
	} else if (Eq(section, "emu") && Eq(name, "resume")) {
		return Pick(p, key, value, resumes, &c->resume);
	} else {
		plat_log("config: unknown key %s: ignored", key);
	}
	return 1;
}

int picture_read(const char *text, int scale, int filter, int blend, int pick[3])
{
	int s, f, b, ps, pf, pb;
	if (!text || sscanf(text, "%d %d %d %d %d %d", &s, &f, &b, &ps, &pf, &pb) != 6) return 0;
	if (s < 0 || s > 2 || f < 0 || f >= FILTER_COUNT || b < 0 || b > 1) return 0;
	if (ps != scale || pf != filter || pb != blend) return 0;
	pick[0] = s; pick[1] = f; pick[2] = b;
	return 1;
}

int picture_write(char *out, int size, const int pick[3], int scale, int filter, int blend)
{
	int n = snprintf(out, size, "%d %d %d\n%d %d %d\n", pick[0], pick[1], pick[2], scale, filter, blend);
	return n < size ? n : 0;
}

void options_defaults(options_t *o)
{
	o->shades = 0;
	o->look = 0;
	o->ff_speed = 0;		// (as before there was a choice: as fast as it goes, while R2 is held)
	o->ff_toggle = 0;
}

void options_read(const char *text, options_t *o)
{
	while (text && *text) {
		char name[16];
		int v, used = 0;
		if (sscanf(text, "%15s %d%n", name, &v, &used) == 2 && used > 0) {
			if (!strcmp(name, "shades") && v >= 0 && v <= 3) o->shades = v;
			else if (!strcmp(name, "look") && v >= 0 && v <= 1) o->look = v;
			else if (!strcmp(name, "ff_speed") && (v == 2 || v == 3 || v == 0)) o->ff_speed = v;
			else if (!strcmp(name, "ff_toggle") && (v == 0 || v == 1)) o->ff_toggle = v;
		}
		const char *nl = strchr(text, '\n');
		if (!nl) break;
		text = nl + 1;
	}
}

int options_write(char *out, int size, const options_t *o)
{
	int n = snprintf(out, size, "shades %d\nlook %d\nff_speed %d\nff_toggle %d\n", o->shades, o->look, o->ff_speed, o->ff_toggle);
	return n > 0 && n < size ? n : 0;
}

void config_defaults(config_t *c)
{
	memset(c, 0, sizeof(*c));
	c->format = CONFIG_FORMAT;
	Copy(c->title, sizeof(c->title), "GBA game");
	Copy(c->rom, sizeof(c->rom), "rom.gba");
	c->scale = SCALE_FIT;		// the full height, the GBA's 3:2 shape kept (the player's choice)
	c->filter = FILTER_NEAREST;
	c->layout = LAYOUT_PS;
	c->bios = BIOS_AUTO;
	c->frame_blend = 1;		// on: games that flicker sprites for transparency (water, shadows) look as on a GBA
}

int config_parse(config_t *c, const char *text, char *err, int errlen)
{
	parse_t p = {c, err, errlen, 0, 0, 0, 0};
	c->format = 0;
	int line = ini_parse_string(text, Handler, &p);
	if (p.failed) return 0;
	if (line > 0) { lang_error(err, errlen, N_("gbaforge.ini: line %d can't be read"), line); return 0; }
	if (!p.have_format) { lang_error(err, errlen, N_("gbaforge.ini: [gbaforge] format is missing")); return 0; }
	if (c->format < 0) {
		lang_error(err, errlen, N_("gbaforge.ini: [gbaforge] format isn't a plain number (rebuild the PKG with GBA Forge)"));
		return 0;
	}
	if (c->format != CONFIG_FORMAT) {
		lang_error(err, errlen, N_("gbaforge.ini is format %d; this launcher reads format %d (rebuild the PKG with a matching GBA Forge)"), c->format, CONFIG_FORMAT);
		return 0;
	}
	if (!p.have_title) { lang_error(err, errlen, N_("gbaforge.ini: [game] title is missing")); return 0; }
	if (!p.have_id) { lang_error(err, errlen, N_("gbaforge.ini: [game] title_id is missing")); return 0; }
	return 1;
}
