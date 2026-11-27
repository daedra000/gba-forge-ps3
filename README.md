# GBA Forge for PS3

Turns a Game Boy Advance, Game Boy or Game Boy Color game you own into its own PS3 `.pkg` (HEN and CFW),
with its own icon and background on the XMB. The PKG boots straight into the game through a bundled
open-source emulator (mGBA 0.10.5, with its built-in HLE BIOS).

GBA Forge never includes ROMs, BIOS files or box art. You add your own ROMs. A dump of your own GBA's BIOS
is optional and copied onto the PS3 by you. Art is either made by the app from the game's title, chosen
from your own files, or found online at your request. For the online search, only the picture you pick is
downloaded, and only the title and the ROM's CRC32 / game code are sent.

Version 1.0.0 (the Windows app); launcher 1.1.0 (the PS3 launcher, and the standalone launcher).

## The two parts

**Windows app** (`desktop/`, C# .NET 10 WinForms, a portable self-contained zip)
- Add games: `.gba`, `.gb`, `.gbc` and `.mb` (GBA multiboot). Up to 100 in the list at once. Each ROM is
  checked as mGBA checks it, and shown as homebrew or a licensed game.
- Per game: the title on the XMB, the title ID, the icon (ICON0) and background (PIC1), and how it plays
  (picture size, filter, buttons, frame blending), and Where you left off (Ask: the next start offers to
  continue; Always: it continues straight away; Off: it starts from the beginning).
- A GBA game's save type (Automatic, SRAM, EEPROM, Flash 64 or 128 KB) and its clock (RTC: Automatic, on
  or off), for a game whose own detection gets them wrong (Pokémon Ruby, Sapphire and Emerald want Flash
  128 KB and the clock on).
- Titles are checked for characters a PS3 title can't have. Characters the PS3's fonts have no letter
  for are pointed out.
- Art: built in from the title, your own image, or Find art online (libretro's thumbnails, and SteamGridDB
  with your own free API key), where you pick the picture.
- Build PKGs, or Send to PS3 over the network (webMAN MOD's FTP): new games install, installed ones update
  in place, and their saves are kept.
- On your PS3: the GBA Forge games installed there, each with Update, Back up and Remove. Save backups
  copy every game's saves to this PC, and Restore saves puts a backup back.
- In 17 languages, including Arabic (right to left) and Simplified and Traditional Chinese. Sharp on mixed
  monitors (per-monitor DPI).

**PS3 launcher** (`launcher/`, C on PSL1GHT): one `EBOOT.BIN` shared by every PKG.
- Boots the game in its own USRDIR, with the battery save written safely on a thread of its own and a
  backup offered back if the save goes missing or gets damaged.
- Pause menu (L2 tap, R3, or Start + Select):
  - nine save state slots with thumbnails;
  - picture size, filter (sharp, smooth, LCD grid, CRT) and frame blending;
  - Colours: Game Boy shades (grey, green, Pocket, or a Game Boy Color's own colours where it has some),
    or Vivid / Original for GBA and GBC games, Original being the handheld LCD's look;
  - fast-forward (×2, ×3, Max; held or toggled with R2);
  - the language;
  - reset and quit.
- Rewind (hold L2), quick save and load (R3 + L1 / R1), and Continue where you left off.
- Every screen in the 17 languages; Arabic is mirrored. Error screens say why a game can't start.

**Standalone launcher** (`launcher/release/GBAForge-standalone-<ver>.pkg`, made by `launcher/build.sh`): the
same launcher as one PKG with a list of games, for players who want one XMB icon for all of them. Copy
`.gba`, `.gb` and `.gbc` files to `/dev_hdd0/ROMS/GBA` (or `GB`, `GBC`), or to a `ROMS` folder on a USB drive;
each game keeps its own saves. See `docs/INTERFACE.md`, "The standalone launcher".

## Repository

| Path | What |
|---|---|
| `docs/INTERFACE.md` | the contract between the app and the launcher: USRDIR layout, `gbaforge.ini`, saves, IDs, controls |
| `docs/DESIGN.md` | the original design: emulator choice, PKG tooling, app stack |
| `launcher/` | the PS3 launcher (see [launcher/README.md](launcher/README.md)) |
| `desktop/` | the Windows app |
| `test-results/` | PS3 logs and measurements from real hardware (on this PC only: git-ignored) |

## Building and testing (in WSL)

    sh launcher/build.sh                    # the PS3 launcher -> launcher/release/EBOOT.BIN + the standalone PKG
    sh launcher/tests/run_host_tests.sh     # launcher: core, menu, saves, every screen in every language
    sh launcher/tests/run_stress.sh         # launcher: hostile input under AddressSanitizer
    sh desktop/build.sh                     # the app's tests, then desktop/release/GBAForgeForPS3-<ver>-win-x64.zip

`desktop/build.sh` needs the .NET 10 SDK on Windows. It runs its tests against a fake webMAN (Python on
Windows) and packs the launcher from `launcher/release/`, so build the launcher first. Add
`GBAFORGE_STRESS=1` to it for the stress tests, and `GBAFORGE_ONLINE=1` for the real online art search.
The zip is also unpacked to `desktop/release/GBAForgeForPS3-<ver>/`. A rebuild only replaces the app's
own files there, never your settings or backups.

Source: https://github.com/daedra000/gba-forge-ps3
