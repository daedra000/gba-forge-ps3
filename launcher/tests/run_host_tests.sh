#!/bin/sh
# Builds the launcher's platform-free parts with the PC's gcc and runs tests/host_test.c.
#   sh launcher/tests/run_host_tests.sh
set -e
HERE=$(cd "$(dirname "$0")/.." && pwd)
OUT=${TMPDIR:-/tmp}/gbaforge-host-tests
mkdir -p "$OUT"
cd "$HERE"
python3 -I tools/make_lang.py --out "$OUT/lang_data.c" > /dev/null		# (the translations, built where the test is: src is left as it is)
python3 -I tests/make_test_rom.py "$OUT/test.gba" > /dev/null
python3 -I tests/make_test_gb.py "$OUT/test.gb"
python3 -I tests/make_test_gb.py "$OUT/test.gbc" --color
python3 -I tests/make_test_gb.py "$OUT/colours.gb" --header-crc CBAA161B		# (a game the Game Boy Color has colours for: Alleyway's entry)
SRCS=$(sed -n '/^MGBA_SOURCES/,/^$/p' Makefile.ps3 | tr -d '\\' | tr ' \t' '\n\n' | grep '\.c$' | sed 's|$(MGBA)|third_party/mgba|')
# (CONSOLE_FONTS=dir/: a folder standing in for /dev_flash/data/font/, for the CJK previews)
[ -n "$CONSOLE_FONTS" ] && EXTRA="-DTEXT_CONSOLE_FONTS=\"$CONSOLE_FONTS\"" || EXTRA=
DEFS="$EXTRA -DM_CORE_GBA -DM_CORE_GB -DMINIMAL_CORE=2 -DDISABLE_THREADING -DHAVE_STRDUP -DHAVE_LOCALE -DBUILD_STATIC -DINI_ALLOW_INLINE_COMMENTS=0 -DINI_ALLOW_MULTILINE=0 -DINI_MAX_LINE=1024"
gcc -std=gnu99 -O1 -g -fwrapv -w $DEFS -Isrc -Ithird_party/mgba/include -Ithird_party/mgba/src -Ithird_party/mgba/src/third-party/inih \
	tests/host_test.c src/emu.c src/config.c src/colour.c src/mgba_glue.c src/statefile.c src/menu.c src/library.c src/overlay.c src/savecheck.c src/text.c src/lang.c "$OUT/lang_data.c" src/rewind.c $SRCS -lm -o "$OUT/host_test"
"$OUT/host_test" "$OUT/test.gba" "$OUT/test.gb" "$OUT/test.gbc" "$OUT/colours.gb"
# again with the TrueType fonts (the pause menu's text measured as on the PS3; Arabic mirrored)
FONTS="$HERE/fonts" "$OUT/host_test" "$OUT/test.gba" "$OUT/test.gb" "$OUT/test.gbc" "$OUT/colours.gb" | tail -1
# every overlay screen in every language: nothing cut, overflowing, overlapping or without a glyph
gcc -std=gnu99 -O1 -g -w $EXTRA -Isrc tests/layout_check.c src/overlay.c src/menu.c src/library.c src/lang.c "$OUT/lang_data.c" -lm \
	-Wl,--wrap=ov_text,--wrap=ov_text_bold,--wrap=ov_text_wrap -o "$OUT/layout_check"
"$OUT/layout_check" "$HERE/fonts"
