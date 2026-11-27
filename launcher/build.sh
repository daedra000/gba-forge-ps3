#!/bin/sh
# GBA Forge launcher, built in WSL with the toolchain in /opt/ps3:
#   sh launcher/build.sh                         EBOOT.BIN only  -> launcher/release/
#   TEST_ROM=/path/to/your.gba sh launcher/build.sh   + the two Phase 2 test PKGs
# Built from a copy in /opt/ps3/gbaforge (no spaces in its path, no Windows line endings).
# No ROM is ever stored in the repo: TEST_ROM is read from wherever you keep it.
set -e
TOP=/opt/ps3
STAGE=$TOP/gbaforge
HERE=$(cd "$(dirname "$0")" && pwd)
export PS3DEV=$TOP/ps3dev PSL1GHT=$TOP/ps3dev
export PATH="$PS3DEV/bin:$PS3DEV/ppu/bin:$PATH"
PY=$TOP/psl1ght-py/tools/ps3py
[ -x "$PS3DEV/ppu/bin/ppu-gcc" ] || { echo "no toolchain in $PS3DEV"; exit 1; }
[ -e "$PY/pkg.py" ] || { echo "no pkg.py in $PY (PS3 World's tools/wsl-build.sh sets it up)"; exit 1; }
VER=$(sed -n 's/.*LAUNCHER_VERSION "\([^"]*\)".*/\1/p' "$HERE/src/version.h")
EBOOT_CONTENTID=UP0001-GBAF00001_00-GBAFORGELAUNCHER

# the translations compiled in the source tree (so it and the tests have them too), then the
# source, without Windows line endings or old builds (only ever this one folder is cleared)
case "$STAGE" in /opt/ps3/gbaforge) ;; *) echo "refusing to clear $STAGE"; exit 1 ;; esac
(cd "$HERE" && python3 -I tools/make_lang.py)
mkdir -p "$STAGE"
(cd "$HERE" && tar cf - --exclude=./build --exclude=./release .) | (cd "$STAGE" && tar xf -)
find "$STAGE/src" "$STAGE/third_party" -type f \( -name '*.c' -o -name '*.h' \) -exec sed -i 's/\r$//' {} +
cd "$STAGE"

ppu-gcc --version | head -1
make -f Makefile.ps3 -j"$(nproc)" EBOOT_CONTENTID=$EBOOT_CONTENTID eboot > build.log 2>&1 || {
	grep -E 'error|undefined reference|multiple definition|No rule|Error [0-9]' build.log | awk '!seen[$0]++' | head -60
	exit 1
}
grep -E 'warning' build.log | awk '!seen[$0]++' | head -30 || true
echo "r2off stubs (must be 0): $(ppu-nm build/ps3/launcher.elf | grep -c r2off || true)"

OUT="$HERE/release"
mkdir -p "$OUT"
cp build/ps3/EBOOT.BIN "$OUT/EBOOT.BIN"
cp build/ps3/launcher.elf "$OUT/launcher-$VER.elf"		# (symbols, for reading a crash address)
rm -rf "${OUT:?}/fonts" && cp -r fonts "$OUT/fonts"			# (the desktop app ships them: USRDIR/fonts)
echo "EBOOT: $OUT/EBOOT.BIN ($(stat -c %s "$OUT/EBOOT.BIN") bytes, content ID $EBOOT_CONTENTID)"

# the standalone launcher: one PKG, a list of every game in the ROMS folders (docs/INTERFACE.md).
# No ROM in it: USRDIR/standalone.txt (what tells the EBOOT so) instead of gbaforge.ini
SA_ID=GBFL00001
SA_CONTENTID=UP0001-${SA_ID}_00-GBAFORGELIBRARY0
D=build/pkg-standalone
rm -rf "$D"
mkdir -p "$D/USRDIR/LICENSES" "$D/USRDIR/fonts"
cp build/ps3/EBOOT.BIN "$D/USRDIR/EBOOT.BIN"
cp pkg/standalone/standalone.txt "$D/USRDIR/standalone.txt"
cp LICENSES/* "$D/USRDIR/LICENSES/"
cp fonts/* "$D/USRDIR/fonts/"
cp pkg/standalone/ICON0.PNG pkg/standalone/PIC1.PNG "$D/"
python3 "$PY/sfo.py" --title "GBA Forge" --appid "$SA_ID" -f pkg/sfo.xml "$D/PARAM.SFO"
python3 "$PY/pkg.py" --contentid "$SA_CONTENTID" "$D/" "build/standalone.pkg" > /dev/null
SA_PKG="$OUT/GBAForge-standalone-$VER.pkg"
rm -f "$OUT"/GBAForge-standalone-*.pkg
cp build/standalone.pkg "$SA_PKG"
package_finalize "$SA_PKG"
echo "PKG: $SA_PKG ($(stat -c %s "$SA_PKG") bytes, $SA_CONTENTID)"

[ -n "$TEST_ROM" ] || exit 0
[ -f "$TEST_ROM" ] || { echo "TEST_ROM $TEST_ROM isn't a file"; exit 1; }

# test PKG: $1 title ID, $2 content ID, $3 title
make_pkg() {
	D=build/pkg-$1
	rm -rf "$D"
	mkdir -p "$D/USRDIR/LICENSES"
	cp build/ps3/EBOOT.BIN "$D/USRDIR/EBOOT.BIN"
	cp "$TEST_ROM" "$D/USRDIR/rom.gba"
	cp LICENSES/* "$D/USRDIR/LICENSES/"
	mkdir -p "$D/USRDIR/fonts"
	cp fonts/* "$D/USRDIR/fonts/"
	CRC=$(python3 -c "import zlib,sys;print('%08X'%(zlib.crc32(open(sys.argv[1],'rb').read())&0xffffffff))" "$TEST_ROM")
	printf '[gbaforge]\nformat = 1\n\n[game]\ntitle = %s\ntitle_id = %s\nrom = rom.gba\nrom_crc32 = %s\n\n[video]\nscale = fit\nfilter = nearest\nframe_blend = on\n\n[input]\nlayout = ps\n\n[emu]\nbios = auto\n' "$3" "$1" "$CRC" > "$D/USRDIR/gbaforge.ini"
	cp pkg/ICON0.PNG "$D/ICON0.PNG"
	python3 "$PY/sfo.py" --title "$3" --appid "$1" -f pkg/sfo.xml "$D/PARAM.SFO"
	python3 "$PY/pkg.py" --contentid "$2" "$D/" "build/$1.pkg" > /dev/null
	cp "build/$1.pkg" "$OUT/$1-test.pkg"
	package_finalize "$OUT/$1-test.pkg"
	echo "PKG: $OUT/$1-test.pkg ($(stat -c %s "$OUT/$1-test.pkg") bytes, $2)"
}
make_pkg GBAF00001 UP0001-GBAF00001_00-GBAFORGELAUNCHER "GBA Forge test 1"
make_pkg GBAF00002 UP0001-GBAF00002_00-GBAFORGETESTTWO0 "GBA Forge test 2"
