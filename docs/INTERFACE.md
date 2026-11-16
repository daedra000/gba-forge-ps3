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
    └── LICENSES/               copied unchanged from the launcher build
        ├── launcher-GPL-2.0.txt
        ├── mGBA-MPL-2.0.txt
        └── SOURCE-OFFER.txt
```

The launcher creates these at runtime. They're never in the PKG, so reinstalling or updating a PKG keeps them:

```
USRDIR/saves/rom.sav            battery save (SRAM / Flash / EEPROM, raw, mGBA format = standard .sav)
USRDIR/saves/slotN.ss           save state N = 1..9 (mGBA state format)
USRDIR/saves/slotN.png          thumbnail 240×160
USRDIR/gbaforge_log.txt         log of this run; gbaforge_log_prev.txt = the run before
USRDIR/gbaforge_crash.txt       written only on a detected fatal error
USRDIR/gba_bios.bin             OPTIONAL, placed by the user via FTP; 16384 bytes; never shipped
```

## `gbaforge.ini`

The file is UTF-8 with no BOM and LF line endings. It uses `[section]` and `key = value`. Lines starting with `#` or `;` are comments.
Unknown keys are ignored and logged. A missing optional key falls back to its default. A missing required key, or a bad
value, is a fatal config error on the launcher's error screen.

```ini
[gbaforge]
format = 1                      # required; launcher refuses anything else

[game]
title     = Pocket Hero Adventure   # required; shown in the pause menu and log (UTF-8, ≤ 127 bytes)
title_id  = GBAF04121               # required; ^[A-Z]{4}[0-9]{5}$ ; must equal PARAM.SFO TITLE_ID
rom       = rom.gba                 # optional, default rom.gba; a bare filename only, no paths
rom_crc32 = 9A3F11C2                # optional; if present, it's checked at boot and a mismatch logs a warning (not fatal)
game_code = AXYE                    # optional, informational (ROM header 0xAC)

[video]
scale  = integer                # integer | fit | stretch          default integer
filter = nearest                # nearest | smooth | lcd           default nearest

[input]
layout = ps                     # ps (A=✕ B=○) | nintendo (A=○ B=✕) default ps

[emu]
bios = auto                     # auto (use USRDIR/gba_bios.bin if valid, else HLE) | hle   default auto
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
