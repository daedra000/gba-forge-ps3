/*
lang.c: lang.h.
*/
#include <stdarg.h>
#include <stdio.h>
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

const lang_choice_t lang_choices[] = {
	{"en", "English"}, {"es", "Espa\xc3\xb1ol"}, {"pt", "Portugu\xc3\xaas"}, {"fr", "Fran\xc3\xa7" "ais"}, {"de", "Deutsch"},
	{"it", "Italiano"}, {"nl", "Nederlands"}, {"pl", "Polski"}, {"tr", "T\xc3\xbcrk\xc3\xa7" "e"}, {"da", "Dansk"},
	{"id", "Bahasa Indonesia"}, {"ar", "\xd8\xa7\xd9\x84\xd8\xb9\xd8\xb1\xd8\xa8\xd9\x8a\xd8\xa9"},
	{"ru", "\xd0\xa0\xd1\x83\xd1\x81\xd1\x81\xd0\xba\xd0\xb8\xd0\xb9"}, {"zh", "\xe7\xae\x80\xe4\xbd\x93\xe4\xb8\xad\xe6\x96\x87"},
	{"zh-Hant", "\xe7\xb9\x81\xe9\xab\x94\xe4\xb8\xad\xe6\x96\x87"},
	{"ja", "\xe6\x97\xa5\xe6\x9c\xac\xe8\xaa\x9e"}, {"ko", "\xed\x95\x9c\xea\xb5\xad\xec\x96\xb4"},
};
const int lang_choice_count = sizeof(lang_choices) / sizeof(lang_choices[0]);

const char *lang_code(int unused) { (void)unused; return cur_code; }
int lang_current(void) { return 0; }
int lang_rtl(void) { return !strcmp(cur_code, "ar"); }

const char *lang_for_ps3(int l)
{
	// SYSUTIL_LANG_*: 0 ja, 1 en-US, 2 fr, 3 es, 4 de, 5 it, 6 nl, 7 pt-PT, 8 ru, 9 ko, 10 zh-T, 11 zh-S,
	// 12 fi, 13 sv, 14 da, 15 no, 16 pl, 17 pt-BR, 18 en-GB, 19 tr. Norwegian reads Danish best (as the
	// Windows app has it)
	static const char *const map[] = {"ja", "en", "fr", "es", "de", "it", "nl", "pt", "ru", "ko", "zh-Hant", "zh",
		"en", "en", "da", "da", "pl", "pt", "en", "tr"};
	return l >= 0 && l < (int)(sizeof(map) / sizeof(map[0])) ? map[l] : "en";
}

static char err_english[512], err_shown[512];

void lang_error(char *err, int errlen, const char *fmt, ...)
{
	va_list ap;
	va_start(ap, fmt);
	vsnprintf(err_english, sizeof(err_english), fmt, ap);
	va_end(ap);
	va_start(ap, fmt);
	vsnprintf(err_shown, sizeof(err_shown), tr(fmt), ap);		// (make_lang.py kept only translations with fmt's conversions)
	va_end(ap);
	if (errlen > 0) snprintf(err, errlen, "%s", err_english);
}

const char *lang_error_shown(const char *err)
{
	return err && err_english[0] && !strcmp(err, err_english) ? err_shown : err;
}
