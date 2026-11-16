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
    ├── rom.gba                 the user's ROM, always this name
    ├── LICENSES/               copied unchanged from the launcher build
    └── fonts/                  DejaVuSans.ttf, DejaVuSans-Bold.ttf, DejaVu.LICENSE (the launcher's text;
                                Japanese, Korean and Chinese come from the console's /dev_flash fonts)
        ├── launcher-GPL-2.0.txt
        ├── mGBA-MPL-2.0.txt
        └── SOURCE-OFFER.txt
```

The launcher creates these at runtime. They're never in the PKG, so reinstalling or updating a PKG keeps them:

```
USRDIR/saves/rom.sav            (named after [game] rom) battery save (SRAM / Flash / EEPROM, raw, mGBA format = standard .sav)
USRDIR/saves/slotN.ss           save state N = 1..9: "GBFS" header (the ROM's CRC32, when, an 80×53
                                thumbnail), then mGBA's state (launcher/src/statefile.h)
USRDIR/saves/auto.ss            where the player left off (same format), offered as "Continue" at the next start
USRDIR/saves/rom.sav.bak        the battery save as it was when the last session started (offered back if
                                rom.sav is missing, the wrong size or blank)
USRDIR/gbaforge_log.txt         log of this run; gbaforge_log_prev.txt = the run before
USRDIR/gbaforge_crash.txt       written only on a detected fatal error
USRDIR/gbaforge_gpu_log.txt     the RSX start-up self-test, each step synced first
USRDIR/gpu_trying               there until 120 frames were drawn: a freeze leaves it, and the next start
                                renames it gpu_failed and uses the CPU (hold R1 at start to try the RSX
                                again, L1 to use the CPU once)
USRDIR/gba_bios.bin             OPTIONAL, placed by the user via FTP; 16384 bytes; never shipped
```

## `gbaforge.ini`

The file is UTF-8 with no BOM and LF line endings. It uses `[section]` and `key = value`. Lines starting with `#` or `;` are comments.
There are **no inline comments**: everything after `=` is the value, so titles may contain `#` and `;`. (The comments in the example
below are documentation only; the desktop app writes none.)
Unknown keys are ignored and logged. A missing optional key falls back to its default. A missing required key, or a bad
value, is a fatal config error on the launcher's error screen.

```ini
[gbaforge]
format = 1                      # required; launcher refuses anything else

[game]
title     = Pocket Hero Adventure   # required; shown in the pause menu and log (UTF-8, ≤ 127 bytes)
title_id  = GBAF04121               # required; ^[A-Z]{4}[0-9]{5}$ ; must equal PARAM.SFO TITLE_ID
rom       = rom.gba                 # optional, default rom.gba; a bare filename only, no paths
rom_crc32 = 9A3F11C2                # optional; exactly 8 hex digits (else ignored); checked at boot, a mismatch logs a warning (not fatal).
                                    # The app's Send to PS3 also reads it: it only updates an installed game whose rom_crc32 is this ROM's
game_code = AXYE                    # optional, informational (ROM header 0xAC)

[video]
scale  = fit                    # integer | fit (full height, 3:2) | stretch (whole screen)   default fit
filter = nearest                # nearest | smooth | lcd           default nearest
frame_blend = on                # on | off: each frame mixed with the one before (stops flicker-transparency)   default on

[input]
layout = ps                     # ps (A=✕ B=○) | nintendo (A=○ B=✕) default ps

[emu]
bios = auto                     # auto (use USRDIR/gba_bios.bin if valid, else HLE) | hle   default auto

[launcher]
language = ar                   # optional; auto (the console's own) | a language code (en, ar, id, ja...)   default auto
                                # The PS3 has no Arabic or Indonesian setting: this is how a game plays in them.
                                # Never fatal: anything that isn't 2-3 letters is auto, and a code the launcher
                                # has no words for uses the console's language. Without USRDIR/fonts: English.
                                # The app only writes this section when it isn't auto (older launchers ignore it, as any unknown key)
```

Values are case-insensitive and trimmed.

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

## Controls (launcher 0.4.0)

| DualShock 3 | GBA |
|---|---|
| ✕ / ○ | A / B (`layout = ps`), or B / A (`layout = nintendo`) |
| L1 / R1, Start, Select | L / R, Start, Select |
| D-pad or left stick | D-pad |
| hold R2 | fast-forward ×4 (sound muted) |
| L3 | show/hide the frame rate and emulation time |
| L2, or R3 pressed alone | the pause menu |
| hold R3 + L1 / R1 | quick save / quick load (the menu's current slot) |
| PS button → Quit Game | back to the XMB (the save is written first) |

Pause menu (the game waits): Resume · Save state ◀ slot ▶ · Load state ◀ slot ▶ · Picture · Filter ·
Frame blending (these three for this session) · Reset game (press twice) · Quit to XMB. L1/R1 change
the slot anywhere in it; the slot's thumbnail and the time it was saved (the console's time zone) show
beside. ✕ chooses and ○ goes back (swapped on consoles set to confirm with ○).

## Send to PS3: updating an installed game

The app updates `/dev_hdd0/game/<title ID>/` over FTP only when that folder's `USRDIR/gbaforge.ini`
names the same ROM (`rom_crc32`). It uploads every file as `<name>.gbaforge-new` first, then deletes
each old file and renames the new one in (lv2 won't rename over a file). A transfer cut off before
the swap leaves the game as it was (and the `.gbaforge-new` files are deleted when possible); the
launcher ignores any that remain. `USRDIR/saves/` is never touched.
