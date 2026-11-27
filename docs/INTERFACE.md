# Launcher ⇄ desktop app interface (format 1)

This is the only contract between `launcher/` and `desktop/`. Any change bumps `format`, and both sides
refuse a format they don't know, with a clear message.

## PKG / install layout

```
<TITLEID>/                      installs to /dev_hdd0/game/<TITLEID>/
├── PARAM.SFO                   written by the desktop app
├── ICON0.PNG                   320×176 PNG, required
├── PIC1.PNG                    1920×1080 PNG, optional (the desktop app always writes one)
└── USRDIR/
    ├── EBOOT.BIN               launcher, copied unchanged from the tool's launcher/ folder
    ├── gbaforge.ini            config (below)
    ├── rom.gba                 the user's ROM: rom.gba for a GBA game, rom.gb / rom.gbc for a Game Boy /
    │                           Game Boy Color one (named in gbaforge.ini; the launcher tells them apart by the header)
    ├── LICENSES/               copied unchanged from the launcher build
    │   ├── launcher-GPL-2.0.txt
    │   ├── mGBA-MPL-2.0.txt
    │   ├── blip_buf-LGPL-2.1.txt
    │   ├── inih-BSD.txt
    │   ├── NOTICE.txt
    │   └── SOURCE-OFFER.txt
    └── fonts/                  DejaVuSans.ttf, DejaVuSans-Bold.ttf, DejaVu.LICENSE (the launcher's text;
                                Japanese, Korean and Chinese come from the console's /dev_flash fonts)
```

In the PKG a folder's files come before its subfolders, so `LICENSES/` and `fonts/` are installed
after the ROM: the last file installed is the last entry of `fonts/`.

The launcher creates these at runtime. They're never in the PKG, so reinstalling or updating a PKG keeps them:

```
USRDIR/saves/rom.sav            (named after [game] rom) battery save (SRAM / Flash / EEPROM, raw, mGBA format = standard .sav;
                                a Game Boy game's cartridge RAM, 256 B to 128 KB, its clock after it where it has one)
USRDIR/saves/slotN.ss           save state N = 1..9: "GBFS" header (the ROM's CRC32, when, an 80×53
                                thumbnail, a CRC32 of the state), then mGBA's state (launcher/src/statefile.h)
USRDIR/saves/auto.ss            where the player left off (same format), offered as "Continue" at the next start
USRDIR/saves/rom.sav.bak        the battery save as it was when the last session started (offered back if
                                rom.sav is missing, the wrong size or blank)
USRDIR/saves/picture.txt        the pause menu's Picture, Filter and Frame blending: "scale filter blend" picked,
                                then gbaforge.ini's three when they were (0-based, config.h's order). Only used
                                while gbaforge.ini still has those: a PKG built again with other options wins
USRDIR/saves/options.txt        the pause menu's Colours and Fast-forward: "name value" lines - shades 0..3 (an
                                original Game Boy game's: grey, green, Pocket, the Game Boy Color's), look 0..1 (a GBA or Color game's:
                                vivid, original), ff_speed 2|3|0 (0: as fast as it goes), ff_toggle 0|1. A line
                                not understood, or out of range, keeps its default (grey, vivid, 0, 0)
USRDIR/saves/language.txt       the language picked in the pause menu: a code (en, ar, id, ja...) or auto (the
                                console's). Absent: the console's. Arabic and Indonesian aren't PS3 system
                                languages: this is how a game is played in them
USRDIR/gbaforge_log.txt         log of this run; gbaforge_log_prev.txt = the run before
USRDIR/gbaforge_crash.txt       written only on a detected fatal error
USRDIR/gbaforge_gpu_log.txt     the RSX start-up self-test, each step synced first
USRDIR/gpu_trying               there until 120 frames were drawn: a freeze leaves it, and the next start
                                renames it gpu_failed and uses the CPU (hold R1 at start to try the RSX
                                again, L1 to use the CPU once)
USRDIR/saves/<file>.part, .tmp  a write in progress: written as .part, synced, renamed .tmp, then over the
                                file. A .tmp with no file beside it is finished at the next read; a .part is
                                never used
USRDIR/gba_bios.bin             OPTIONAL, placed by the user via FTP; 16384 bytes; never shipped. GBA games only: a Game Boy
                                game runs without a boot ROM (none is used or looked for)
```

## The standalone launcher (launcher 1.1.0)

One PKG for every game, for players who'd rather have one XMB icon than one a game: `launcher/build.sh`
writes it as `launcher/release/GBAForge-standalone-<ver>.pkg`. The Windows app isn't involved.

```
GBFL00001/                      installs to /dev_hdd0/game/GBFL00001/ (content ID UP0001-GBFL00001_00-GBAFORGELIBRARY0)
├── PARAM.SFO                   TITLE "GBA Forge", sfo.xml's other values
├── ICON0.PNG, PIC1.PNG         launcher/pkg/standalone/ (tools/make_standalone_art.py)
└── USRDIR/
    ├── EBOOT.BIN               the same EBOOT as every game's PKG
    ├── standalone.txt          the marker (and where games go, for whoever opens it)
    ├── LICENSES/, fonts/       as a game's PKG
    └── roms/                   OPTIONAL, the player's: games here are listed too
```

The EBOOT shows its list of games when `USRDIR/standalone.txt` is there and `gbaforge.ini` isn't (with both,
it's a game's PKG). It lists the `.gba .agb .mb .gb .sgb .gbc` files (any case; not ones whose name starts
with `.`) in `/dev_hdd0/ROMS`, `/dev_hdd0/roms`, `/dev_usb000/ROMS` .. `/dev_usb007/ROMS` and `USRDIR/roms`, and in
those folders' subfolders named `GBA`, `GB`, `GBC`, `Game Boy Advance`, `Game Boy` or `Game Boy Color` (any case),
A to Z, up to 2000. ✕ (○ where the console confirms with ○) or Start plays, △ looks again, ○ quits to the XMB.
Each game plays as a PKG's would with gbaforge.ini's defaults, its title the file name's.

```
USRDIR/saves/<ROM file name>/   the game's own (the file name with its extension; / \ : and control
                                characters as _, at most 96 bytes): <name>.sav (+ .bak), slotN.ss, auto.ss
USRDIR/saves/picture.txt,       the pause menu's choices, kept for every game
  options.txt, language.txt
USRDIR/saves/last.txt           the path of the game played last (the list opens on it)
USRDIR/gba_bios.bin             OPTIONAL, as for a game's PKG
```

The pause menu's last item is Back to games (the list) instead of Quit to XMB; the PS button's Quit Game
still leaves for the XMB. A game that can't start shows the error screen, and ✕ goes back to the list.

## `gbaforge.ini`

The file is UTF-8 with no BOM and LF line endings. It uses `[section]` and `key = value`. Lines starting with `#` or `;` are comments.
There are **no inline comments**: everything after `=` is the value, so titles may contain `#` and `;`. (The comments in the example
below are documentation only; the desktop app writes none.)
Unknown keys are ignored and logged. A missing optional key falls back to its default. A missing `gbaforge.ini`, a
missing required key, or a bad value is a fatal config error on the launcher's error screen.
A line is at most 1024 bytes, `key = value` only (inih built with `INI_ALLOW_MULTILINE=0`: an indented line is a
key of its own, never more of the one before).

```ini
[gbaforge]
format = 1                      # required; launcher refuses anything else

[game]
title     = Pocket Hero Adventure   # required, not empty; shown in the pause menu and log (UTF-8, ≤ 127 bytes)
title_id  = GBAF04121               # required; ^[A-Z]{4}[0-9]{5}$ ; must equal PARAM.SFO TITLE_ID (a game folder
                                    # named otherwise logs a warning)
rom       = rom.gba                 # optional, default rom.gba; a bare filename only, no paths, not starting with ".".
                                    # The app writes rom.gba, rom.gb or rom.gbc; the system is the ROM header's, not the name's
rom_crc32 = 9A3F11C2                # optional; exactly 8 hex digits (else ignored); checked at boot, a mismatch logs a warning (not fatal).
                                    # The app's Send to PS3 also reads it: it only updates an installed game whose rom_crc32 is this ROM's
game_code = AXYE                    # optional, informational (GBA: ROM header 0xAC; a Game Boy Color game's
                                    # 4-letter code at 0x13F, when it has one; up to 7 bytes kept)

[video]
scale  = fit                    # integer | fit (full height, 3:2) | stretch (whole screen)   default fit
filter = nearest                # nearest | smooth | lcd | crt     default nearest
                                #   (crt: scanlines and dimmer corners over the game smoothed; on SD output, smooth)
frame_blend = on                # on | off: each frame mixed with the one before (stops flicker-transparency)   default on

[input]
layout = ps                     # ps (A=✕ B=○) | nintendo (A=○ B=✕) default ps

[emu]
bios = auto                     # auto (use USRDIR/gba_bios.bin if valid, else HLE) | hle   default auto
save_type = auto                # auto | sram | eeprom | eeprom512 | flash512 | flash1m: a GBA cartridge's save chip,
                                #   over mGBA's detection (a ROM hack it doesn't know)                       default auto
rtc = auto                      # auto | on | off: a GBA cartridge's clock (Pokemon Ruby/Sapphire/Emerald: "the internal
                                #   battery has run dry" without it); kept over resets                       default auto
resume = ask                    # ask | always | off: saves/auto.ss written on quitting and offered at the next start
                                #   (ask), loaded without asking (always), or neither (off). always still asks when
                                #   the battery save is newer than auto.ss (a crash, saves restored): going back
                                #   in would lose that progress. One of another mGBA state size isn't offered  default ask
```

Keys and section names are case-insensitive. The values that are one of a list (`scale`, `filter`, `frame_blend`,
`layout`, `bios`, `save_type`, `rtc`, `resume`) are too. `title_id` must be capitals, and `rom` is a file name on the PS3's disk, matched exactly. Every
value is trimmed. A UTF-8 BOM is tolerated.

## IDs

| Field | Rule | Example |
|---|---|---|
| Title ID | `^[A-Z]{4}[0-9]{5}$`. The default is `GBAF` + `CRC32(rom) mod 100000`, zero-padded | `GBAF04121` |
| Content ID | `UP0001-<TITLEID>_00-<16 chars [A-Z0-9]>`. The label is `GBAFORGE` + game code (or `XXXX`) + `0000` | `UP0001-GBAF04121_00-GBAFORGEAXYE0000` |
| PKG file name | `<title, sanitised for Windows> [<TITLEID>].pkg` | `Pocket Hero Adventure [GBAF04121].pkg` |

## `launcher/launcher.json` (in the desktop tool's zip, next to EBOOT.BIN)

```json
{ "launcher_version": "1.0.0", "interface_format": 1, "eboot_sha1": "<hex>" }
```

The desktop app refuses to build when the file is missing, the format differs, or the EBOOT's SHA-1 doesn't match.

## PARAM.SFO

Written by the desktop app, with the values of `launcher/pkg/sfo.xml` (PSL1GHT's template):
`CATEGORY HG`, `BOOTABLE 1`, `ATTRIBUTE 0`, `APP_VER`/`VERSION 01.00`, `PARENTAL_LEVEL 0`,
`PS3_SYSTEM_VER 01.8000`, `RESOLUTION 63`, PSL1GHT's `LICENSE` text, `TITLE`, `TITLE_ID`, and
**`SOUND_FORMAT 1` (stereo PCM only)**. The PSL1GHT default of 279 also claims 5.1/7.1, Dolby and DTS, and ps3gba found
that this can leave an app silent on the TV.

## EBOOT.BIN

The EBOOT is NPDRM-signed once, with content ID `UP0001-GBAF00001_00-GBAFORGELAUNCHER`. It finds its USRDIR from
`argv[0]`, so the same EBOOT runs from any title ID. (Phase 2 tests whether HEN/CFW accept a PKG whose content ID
differs from the EBOOT's: that's `GBAF00002`.)

## Controls (launcher 1.0.0)

| DualShock 3 | GBA |
|---|---|
| ✕ / ○ | A / B (`layout = ps`), or B / A (`layout = nintendo`) |
| L1 / R1, Start, Select | L / R, Start, Select |
| D-pad or left stick | D-pad |
| R2 | fast-forward (sound muted): while held, or on and off with each press (the pause menu's Fast-forward). ×2, ×3 or Max (as many frames as ~14 ms a vsync holds: a frame takes ~5 ms, so about ×3) |
| L3 | show/hide the frame rate and emulation time |
| hold L2 | rewind: back through the last minute or so, about twice as fast as it was played (sound off) |
| L2 tapped, R3 pressed alone, or Start + Select | the pause menu (a lone Start or Select reaches the game 3 frames late: the other may be on its way). With ✕ or ○ held, Start and Select are the game's at once and never open the menu: A + B + Start + Select is many games' soft reset |
| hold R3 + L1 / R1 | quick save / quick load (the menu's current slot) |
| PS button → Quit Game | back to the XMB (the battery save is written first, then where the game was left: `auto.ss`) |

On a 50 Hz display (576i/576p, or HD set to 50 Hz) the game still runs at its own speed: 1.2 GBA frames a
vsync (one, then now and again two).

Pause menu (the game waits): Resume · Save state ◀ slot ▶ · Load state ◀ slot ▶ · Picture · Filter ·
Frame blending (these three kept for the game: saves/picture.txt) · Colours (an original Game Boy game: grey, green
or Pocket shades, or the colours a Game Boy Color gives it when it's one of the ~150 games in mGBA's table of those; a GBA or Game Boy Color game: Vivid, as the game has them, or Original, as the handheld's own screen
showed them; a Super Game Boy game keeps its Super Game Boy colours) · Fast-forward (×2, ×3, Max; held or on/off;
these two kept for the game: saves/options.txt) · Language (the console's, or any of the 17 (Simplified and Traditional Chinese among them), each in its
own words; remembered for this game; needs USRDIR/fonts, else English) · Reset game (press twice) · Quit to XMB. L1/R1 change
the slot anywhere in it; the slot's thumbnail and the time it was saved (the console's time zone) show
beside. ✕ chooses and ○ goes back (swapped on consoles set to confirm with ○).

## Send to PS3: updating an installed game

The app updates `/dev_hdd0/game/<title ID>/` over FTP only when that folder's `USRDIR/gbaforge.ini`
names the same ROM (`rom_crc32`; the ini read as the launcher reads it: a BOM and any case in names
tolerated). It uploads every file as `<name>.gbaforge-new` first, then deletes each old file and
renames the new one in (lv2 won't rename over a file), `gbaforge.ini` last. A transfer cut off before
the swap leaves the game as it was (and the `.gbaforge-new` files are deleted when possible); the
launcher ignores any that remain. One cut off during the swap is finished by sending again: a folder
with no `gbaforge.ini` but a `gbaforge.ini.gbaforge-new` naming the same ROM still counts as this
game's (and that copy is kept until the swap is done). `USRDIR/saves/` is never touched. After the swap,
what the old version had and the new one hasn't is deleted: `SND0.AT3` (the music taken off) and files in
`USRDIR/LICENSES/` and `USRDIR/fonts/`. Anything else in `USRDIR` (a `gba_bios.bin`, the logs) stays.

Restore saves swaps each backed-up file in the same way, and deletes `saves/auto.ss` when the backup has
none, so where the game was left since can't take it back past the restored saves.

A title ID not yet on the PS3 is installed from the PKG through webMAN (`/install.ps3`); the install
is done once the PKG's last file (not the ROM: see the layout above) is there at its full size, and
only then is the uploaded PKG deleted. Title IDs in Sony's ranges (`BC`/`BL`/`NP`/`NL`/`SC`/`SL`/`UC`/`UL`
+ two letters: disc games, PSN titles and their updates) are refused by Build and Send alike.
