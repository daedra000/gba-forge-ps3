#!/bin/sh
# The launcher's platform-free parts under hostile input, with AddressSanitizer and UBSan.
#   sh launcher/tests/run_stress.sh          (FONTS=launcher/fonts is set: TrueType too)
set -e
HERE=$(cd "$(dirname "$0")/.." && pwd)
OUT=${TMPDIR:-/tmp}/gbaforge-stress
mkdir -p "$OUT"
cd "$HERE"
python3 -I tools/make_lang.py --out "$OUT/lang_data.c" > /dev/null		# (the translations, built where the test is: src is left as it is)
python3 -I tests/make_test_rom.py "$OUT/test.gba" > /dev/null
SRCS=$(sed -n '/^MGBA_SOURCES/,/^$/p' Makefile.ps3 | tr -d '\\' | tr ' \t' '\n\n' | grep '\.c$' | sed 's|$(MGBA)|third_party/mgba|')
DEFS="-DM_CORE_GBA -DM_CORE_GB -DMINIMAL_CORE=2 -DDISABLE_THREADING -DHAVE_STRDUP -DHAVE_LOCALE -DBUILD_STATIC -DINI_ALLOW_INLINE_COMMENTS=0 -DINI_ALLOW_MULTILINE=0 -DINI_MAX_LINE=1024"
gcc -std=gnu99 -O1 -g -fwrapv -w -fsanitize=address,undefined -fno-sanitize-recover=undefined $DEFS \
	-Isrc -Ithird_party/mgba/include -Ithird_party/mgba/src -Ithird_party/mgba/src/third-party/inih \
	tests/stress_test.c src/emu.c src/config.c src/mgba_glue.c src/statefile.c src/menu.c src/overlay.c src/savecheck.c \
	src/text.c src/lang.c "$OUT/lang_data.c" src/rewind.c $SRCS -lm -o "$OUT/stress_test"
FONTS="$HERE/fonts" ASAN_OPTIONS=detect_leaks=1 "$OUT/stress_test" "$OUT/test.gba"
