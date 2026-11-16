/*
lang.c: lang.h.
*/
#include <string.h>
#include "lang.h"

static const lang_data_t *cur;
static const char *cur_code = "en";

const char *tr(const char *english)
{
	if (!cur || !english) return english;
	for (int i = 0; i < cur->count; i++)
		if (!strcmp(cur->pairs[i * 2], english)) return cur->pairs[i * 2 + 1];
	return english;
}

void lang_set(const char *code)
{
	cur = NULL;
	cur_code = "en";
	for (int i = 0; i < lang_data_count; i++)
		if (!strcmp(lang_data[i].code, code)) { cur = &lang_data[i]; cur_code = lang_data[i].code; }
}

int lang_has(const char *code)
{
	if (!strcmp(code, "en")) return 1;
	for (int i = 0; i < lang_data_count; i++)
		if (!strcmp(lang_data[i].code, code)) return 1;
	return 0;
}

const char *lang_code(int unused) { (void)unused; return cur_code; }
int lang_current(void) { return 0; }
int lang_rtl(void) { return !strcmp(cur_code, "ar"); }

const char *lang_for_ps3(int l)
{
	// SYSUTIL_LANG_*: 0 ja, 1 en-US, 2 fr, 3 es, 4 de, 5 it, 6 nl, 7 pt-PT, 8 ru, 9 ko, 10 zh-T, 11 zh-S,
	// 12 fi, 13 sv, 14 da, 15 no, 16 pl, 17 pt-BR, 18 en-GB, 19 tr
	static const char *const map[] = {"ja", "en", "fr", "es", "de", "it", "nl", "pt", "ru", "ko", "zh", "zh",
		"en", "en", "da", "en", "pl", "pt", "en", "tr"};
	return l >= 0 && l < (int)(sizeof(map) / sizeof(map[0])) ? map[l] : "en";
}
