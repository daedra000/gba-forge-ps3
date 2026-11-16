#!/bin/sh
# Makes the golden folder for the desktop app's tests, with PSL1GHT's own tools in WSL:
# a package tree (the launcher EBOOT, our test ROM, licences, art), PARAM.SFO from sfo.py, and
# the PKG from pkg.py (files listed in sorted order: GBA Forge sorts them too) and package_finalize.
#   sh desktop/tests/make_golden.sh <out folder>
set -e
OUT=${1:?out folder}
HERE=$(cd "$(dirname "$0")/../.." && pwd)
PY=/opt/ps3/psl1ght-py/tools/ps3py
export PATH="/opt/ps3/ps3dev/bin:$PATH"
[ -f "$HERE/launcher/release/EBOOT.BIN" ] || { echo "build the launcher first: sh launcher/build.sh"; exit 1; }
mkdir -p "$OUT"
case "$OUT" in */golden) ;; *) echo "the out folder must end in /golden"; exit 1 ;; esac
rm -rf "$OUT/tree"
mkdir -p "$OUT/tree/USRDIR/LICENSES"
T="$OUT/tree"
TITLE="GBA Forge golden test"
ID=GBAF00042
CID=UP0001-GBAF00042_00-GBAFORGEZGFT0000
printf '%s' "$TITLE" > "$OUT/title.txt"; printf '%s' "$ID" > "$OUT/titleid.txt"; printf '%s' "$CID" > "$OUT/contentid.txt"
cp "$HERE/launcher/release/EBOOT.BIN" "$T/USRDIR/EBOOT.BIN"
python3 -I "$HERE/launcher/tests/make_test_rom.py" "$T/USRDIR/rom.gba" > /dev/null
python3 -c "import zlib,sys;print('%08X'%(zlib.crc32(open(sys.argv[1],'rb').read())&0xffffffff))" "$T/USRDIR/rom.gba" > "$OUT/romcrc.txt"
printf '[gbaforge]\nformat = 1\n\n[game]\ntitle = %s\ntitle_id = %s\n' "$TITLE" "$ID" > "$T/USRDIR/gbaforge.ini"
cp "$HERE/launcher/LICENSES/"* "$T/USRDIR/LICENSES/"
cp "$HERE/launcher/pkg/ICON0.PNG" "$T/ICON0.PNG"
cp "$HERE/launcher/pkg/ICON0.PNG" "$T/PIC1.PNG"
python3 "$PY/sfo.py" --title "$TITLE" --appid "$ID" -f "$HERE/launcher/pkg/sfo.xml" "$T/PARAM.SFO"
# pkg.py with glob's results sorted (it otherwise lists in the file system's order)
python3 -c "
import glob, runpy, sys
_g = glob.glob
glob.glob = lambda p: sorted(_g(p))
sys.argv = ['pkg.py', '--contentid', sys.argv[1], sys.argv[2], sys.argv[3]]
sys.path.insert(0, '$PY')
runpy.run_path('$PY/pkg.py', run_name='__main__')
" "$CID" "$T/" "$OUT/expected-debug.pkg" > /dev/null
cp "$OUT/expected-debug.pkg" "$OUT/expected.pkg"
package_finalize "$OUT/expected.pkg"
# a launcher folder as the zip has it, for the end-to-end pack
rm -rf "$OUT/launcher"
mkdir -p "$OUT/launcher/LICENSES"
cp "$HERE/launcher/release/EBOOT.BIN" "$OUT/launcher/"
cp "$HERE/launcher/LICENSES/"* "$OUT/launcher/LICENSES/"
mkdir -p "$OUT/launcher/fonts"
cp "$HERE/launcher/fonts/"* "$OUT/launcher/fonts/"
LVER=$(sed -n 's/.*LAUNCHER_VERSION "\([^"]*\)".*/\1/p' "$HERE/launcher/src/version.h")
printf '{ "launcher_version": "%s", "interface_format": 1, "eboot_sha1": "%s" }\n' "$LVER" "$(sha1sum "$OUT/launcher/EBOOT.BIN" | cut -d' ' -f1)" > "$OUT/launcher/launcher.json"
ls -la "$OUT"
