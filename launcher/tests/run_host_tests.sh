#!/bin/sh
# Builds the launcher's platform-free parts with the PC's gcc and runs tests/host_test.c.
#   sh launcher/tests/run_host_tests.sh
set -e
HERE=$(cd "$(dirname "$0")/.." && pwd)
OUT=${TMPDIR:-/tmp}/gbaforge-host-tests
mkdir -p "$OUT"
cd "$HERE"
python3 -I tests/make_test_rom.py "$OUT/test.gba" > /dev/null
SRCS=$(sed -n '/^MGBA_SOURCES/,/^$/p' Makefile.ps3 | tr -d '\\' | tr ' \t' '\n\n' | grep '\.c$' | sed 's|$(MGBA)|third_party/mgba|')
DEFS="-DM_CORE_GBA -DMINIMAL_CORE=2 -DDISABLE_THREADING -DHAVE_STRDUP -DHAVE_LOCALE -DBUILD_STATIC -DINI_ALLOW_INLINE_COMMENTS=0"
gcc -std=gnu99 -O1 -g -fwrapv -w $DEFS -Isrc -Ithird_party/mgba/include -Ithird_party/mgba/src -Ithird_party/mgba/src/third-party/inih \
	tests/host_test.c src/emu.c src/config.c src/mgba_glue.c src/statefile.c src/menu.c src/overlay.c src/savecheck.c $SRCS -lm -o "$OUT/host_test"
"$OUT/host_test" "$OUT/test.gba"
