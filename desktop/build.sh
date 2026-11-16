#!/bin/sh
# GBA Forge for PS3 (the Windows app), built from WSL with the Windows .NET 10 SDK (dotnet.exe):
#   sh desktop/build.sh            tests, then desktop/release/GBAForgeForPS3-<ver>-win-x64.zip
#   sh desktop/build.sh notest     skip the tests
# The project is copied to %TEMP%\gbaforge-build first (dotnet.exe on a \\wsl$ path is slow and
# trips over the spaces in this one). Needs the launcher built: sh launcher/build.sh
set -e
HERE=$(cd "$(dirname "$0")/.." && pwd)
command -v cmd.exe > /dev/null || { echo "no cmd.exe: run this in WSL on Windows"; exit 1; }
cmd.exe /c "dotnet --list-sdks" 2>/dev/null | grep -q '^10\.' || { echo "no .NET 10 SDK on Windows: winget install Microsoft.DotNet.SDK.10"; exit 1; }
[ -f "$HERE/launcher/release/EBOOT.BIN" ] || { echo "build the launcher first: sh launcher/build.sh"; exit 1; }
WTEMP=$(cmd.exe /c "echo %TEMP%" 2>/dev/null | tr -d '\r')
STAGE_W="$WTEMP\\gbaforge-build"
STAGE=$(wslpath -u "$STAGE_W")
case "$STAGE" in */gbaforge-build) ;; *) echo "odd stage path $STAGE"; exit 1 ;; esac
VER=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$HERE/desktop/src/GBAForge/GBAForge.csproj")
LVER=$(sed -n 's/.*LAUNCHER_VERSION "\([^"]*\)".*/\1/p' "$HERE/launcher/src/version.h")

# no telemetry, no banner (for these commands only)
DN="set DOTNET_CLI_TELEMETRY_OPTOUT=1&& set DOTNET_NOLOGO=1&&"
mkdir -p "$STAGE"
rm -rf "$STAGE/src" "$STAGE/tests" "$STAGE/out"
cp -r "$HERE/desktop/src" "$HERE/desktop/tests" "$STAGE/"

if [ "$1" != notest ]; then
	sh "$HERE/desktop/tests/make_golden.sh" "$STAGE/golden" > /dev/null
	echo "== tests"
	# a fake webMAN (FTP :21, web :80) for the Send to PS3 tests, reached from Windows on localhost
	# (Windows' own Python on 127.0.0.1: through WSL's localhost relay, uploads over ~384 KB
	# arrived cut short, which a real PS3 on the network never sees)
	cp "$HERE/desktop/tests/fake_webman.py" "$STAGE/fake_webman.py"
	# (it quits by itself after a while, in case nothing stops it: longer for the stress tests' long run)
	FAKEMIN=5; [ "$GBAFORGE_STRESS" = 1 ] && FAKEMIN=30
	(cd "$STAGE" && cmd.exe /c "python -I fake_webman.py 127.0.0.1 $FAKEMIN" > "$STAGE/fake_webman.log" 2>&1 &)
	sleep 2
	FAKEENV=""
	grep -q "fake webMAN" "$STAGE/fake_webman.log" || { echo "the fake PS3 didn't start (the Send to PS3 tests need it):"; cat "$STAGE/fake_webman.log"; exit 1; }
	FAKEENV="set GBAFORGE_FAKE_PS3=127.0.0.1&&"
	# (GBAFORGE_STRESS=1 ./build.sh: the stress tests too: hostile ROMs, titles and art, big PKGs, a 32 MB game)
	[ "$GBAFORGE_STRESS" = 1 ] && FAKEENV="$FAKEENV set GBAFORGE_STRESS=1&&"
	# (GBAFORGE_ONLINE=1: Find art online's real search and download too, over the network)
	[ "$GBAFORGE_ONLINE" = 1 ] && FAKEENV="$FAKEENV set GBAFORGE_ONLINE=1&&"
	(cd "$STAGE" && cmd.exe /c "$DN $FAKEENV dotnet run -c Release --project tests\\GBAForge.Tests -- golden" 2>&1 | tr -d '\r') | tee "$STAGE/tests.log"
	cmd.exe /c "curl -s http://127.0.0.1/fake-quit" > /dev/null 2>&1 || true
	grep -qx "all passed" "$STAGE/tests.log" || { echo "tests failed or didn't build: no release"; exit 1; }
	mkdir -p "$HERE/desktop/release"
	cp "$STAGE/golden/out/"*.pkg "$STAGE/golden/out-ICON0.PNG" "$STAGE/golden/out-PIC1.PNG" "$STAGE/golden/"sample-*.PNG "$HERE/desktop/release/" 2>/dev/null || true
fi

echo "== publish"
# Self-contained by default: the .NET runtime inside the exe, so it runs on plain Windows.
# Its runtime packs (Microsoft's) come from nuget.org: a nuget.config in the build folder names
# that source for this build only (the PC's own NuGet settings are left alone). The project
# itself has no NuGet packages. SELFCONTAINED=0: a small exe that needs the .NET 10 Desktop Runtime.
SC=${SELFCONTAINED:-1}
cat > "$STAGE/nuget.config" <<'NUGET'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
NUGET
COMMON="-r win-x64 -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false"
if [ "$SC" = 1 ]; then PUBARGS="$COMMON --self-contained true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true"
else PUBARGS="$COMMON --self-contained false"; fi
(cd "$STAGE" && cmd.exe /c "$DN dotnet publish src\\GBAForge -c Release -o out\\app $PUBARGS" 2>&1 | tr -d '\r' | grep -E 'error|warn|->' || true)
[ -f "$STAGE/out/app/GBAForgeForPS3.exe" ] || { echo "publish failed"; exit 1; }

# the portable folder: the exe, the launcher (+ launcher.json), the licences, a readme
PKGDIR="$STAGE/out/GBAForgeForPS3-$VER"
rm -rf "$PKGDIR"
mkdir -p "$PKGDIR/launcher/LICENSES" "$PKGDIR/LICENSES"
cp "$STAGE/out/app/GBAForgeForPS3.exe" "$PKGDIR/"
cp "$HERE/launcher/release/EBOOT.BIN" "$PKGDIR/launcher/"
cp "$HERE/launcher/LICENSES/"* "$PKGDIR/launcher/LICENSES/"
mkdir -p "$PKGDIR/launcher/fonts"
cp "$HERE/launcher/fonts/"* "$PKGDIR/launcher/fonts/"
SHA=$(sha1sum "$PKGDIR/launcher/EBOOT.BIN" | cut -d' ' -f1)
printf '{ "launcher_version": "%s", "interface_format": 1, "eboot_sha1": "%s" }\n' "$LVER" "$SHA" > "$PKGDIR/launcher/launcher.json"
cp "$HERE/desktop/LICENSES/"* "$PKGDIR/LICENSES/"
cp "$HERE/launcher/LICENSES/"* "$PKGDIR/LICENSES/"
cp "$HERE/desktop/README.txt" "$PKGDIR/README.txt"
mkdir -p "$HERE/desktop/release"
OUTZIP="$HERE/desktop/release/GBAForgeForPS3-$VER-win-x64.zip"
rm -f "$OUTZIP"
(cd "$STAGE/out" && python3 -I -c "
import os, sys, zipfile
src, out = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for d, _, fs in os.walk(src):
        for f in sorted(fs):
            p = os.path.join(d, f)
            z.write(p, os.path.relpath(p, os.path.dirname(src)))
" "GBAForgeForPS3-$VER" "$OUTZIP")
# the unpacked copy is refreshed in place: only what the package ships is replaced (the exe, LICENSES,
# README.txt, launcher). What the app made beside them while being used - settings.json, the error log,
# Art cache, Save backups, a PKG folder - is never touched (a whole-folder rm once took a user's settings)
UNPACKED="$HERE/desktop/release/GBAForgeForPS3-$VER"
mkdir -p "$UNPACKED"
# never under a running copy: it loads parts of itself from its exe as it goes (replaced, its next
# settings save failed). Running: the zip is new, the unpacked copy is left as it is
RUNNING=$(powershell.exe -NoProfile -Command "Get-Process GBAForgeForPS3 -ErrorAction SilentlyContinue | Where-Object { \$_.Path -like '*\\desktop\\release\\GBAForgeForPS3-$VER\\GBAForgeForPS3.exe' } | Measure-Object | Select-Object -ExpandProperty Count" 2>/dev/null | tr -d '\r')
# (only a plain "0" means not running: no answer - PowerShell missing, failing, or not allowed to see an
# elevated copy's path - is taken as running, never as safe)
if [ "$RUNNING" = "0" ] && ! tasklist.exe /FI "IMAGENAME eq GBAForgeForPS3.exe" 2>/dev/null | grep -qi "GBAForgeForPS3.exe"; then
	# each entry copied in beside the old one first, then swapped: a copy that fails leaves the old one
	for entry in "$PKGDIR"/*; do
		name=$(basename "$entry")
		rm -rf "$UNPACKED/$name.new"
		cp -r "$entry" "$UNPACKED/$name.new" || { rm -rf "$UNPACKED/$name.new"; echo "unpacked: $name couldn't be copied: left as it was"; continue; }
		rm -rf "$UNPACKED/$name.old"
		[ -e "$UNPACKED/$name" ] && mv "$UNPACKED/$name" "$UNPACKED/$name.old"
		mv "$UNPACKED/$name.new" "$UNPACKED/$name" && rm -rf "$UNPACKED/$name.old"
	done
elif [ "$RUNNING" = "0" ]; then
	echo "unpacked: NOT refreshed: a GBAForgeForPS3.exe is running (close it and build again; the zip is up to date)"
else
	[ -n "$RUNNING" ] && WHY="it's running from $UNPACKED" || WHY="Windows couldn't be asked whether it's running"
	echo "unpacked: NOT refreshed: $WHY (close it and build again; the zip is up to date)"
fi
ls -la "$OUTZIP"
echo "unpacked: $HERE/desktop/release/GBAForgeForPS3-$VER/GBAForgeForPS3.exe"
