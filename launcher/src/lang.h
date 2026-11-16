/*
lang.h: the launcher's words in the player's language (PS3 World's tr()).

tr("English text") gives the current language's version, or the English when there's none.
The translations are launcher/lang/<code>.txt ("English<TAB>translation" a line), compiled into
the EBOOT by tools/make_lang.py (src/lang_data.c). The language follows the PS3's own setting.
*/
#ifndef LANG_H
#define LANG_H

const char *tr(const char *english);
#define N_(s) s		// marks a string for translation where tr() is applied later (tools/make_lang.py --keys)

typedef struct {
	const char *code;					// "fr"
	const char *const *pairs;			// English, translation, English, translation...
	int count;							// pairs
} lang_data_t;
extern const lang_data_t lang_data[];
extern const int lang_data_count;

void lang_set(const char *code);		// "en" (or unknown): English
int lang_has(const char *code);			// there are words for it ("en", or a translation)

// the languages a player can pick in the pause menu (the Windows app's sixteen, in its order),
// each in its own words: what the PS3's own setting can't reach (Arabic, Indonesian) included
typedef struct { const char *code, *native; } lang_choice_t;
extern const lang_choice_t lang_choices[];
extern const int lang_choice_count;
const char *lang_code(int unused);		// the current one ("en"...); (the argument: PS3 World's signature)
int lang_current(void);
int lang_rtl(void);						// the current language reads right to left (Arabic): the overlay is mirrored
// the PS3's language setting (SYSUTIL_LANG_*) -> a code ("en" for the ones without a translation)
const char *lang_for_ps3(int sysutil_lang);

#endif
