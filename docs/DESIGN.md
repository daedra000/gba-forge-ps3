# GBA Forge: Phase 1 design

Status: **proposal, awaiting approval.** No code yet. "GBA Forge" is a working name, and the folder is this
working directory (`/home/ps3 projects/GBA PKG Creator`). Both are easy to change before Phase 2.

GBA Forge has two subprojects with one contract between them:

| Part | What | Built with | Output |
|---|---|---|---|
| `launcher/` | PS3 app: boots the ROM in its own USRDIR straight into the game | PSL1GHT in WSL (`/opt/ps3`) | `EBOOT.BIN` (NPDRM-signed once) + licence files |
| `desktop/` | Windows app: ROM + art + options → one `.pkg` per game | C# / .NET 10 WinForms | portable `GBAForge-<ver>-win-x64.zip` |
| `docs/INTERFACE.md` | the contract: USRDIR layout, `gbaforge.ini`, title/content ID rules | — | — |

---

## 1. Emulator core

### Candidates

| | **mGBA (standalone core, libmgba)** | RetroArch PS3 + mGBA core | gpSP | VBA-Next |
|---|---|---|---|---|
| Licence | MPL-2.0 (file-level copyleft) | RetroArch GPL-3.0 + core MPL-2.0 | GPL-2.0 | GPL-2.0 |
| Accuracy | best of the four; large test suite, accurate timing, save-type detection DB, RTC/solar/rumble | same core | low; many timing hacks | medium; some games break or glitch |
| PPU speed | no PPC dynarec; interpreter. **Official Wii port** (PPC Broadway, 729 MHz) runs most games at or near full speed, and the PPU is a 3.2 GHz PPC (in-order, 2 hw threads), so headroom is likely but **unmeasured**. A [libretro forum thread](https://forums.libretro.com/t/snes9x-genesis-plus-gx-and-final-burn-neo-slowndows-on-playstation-3/23638) warns the PPU is weak per clock. | same core plus RetroArch's overhead (menu, video driver, audio resampler) | **no PPC dynarec** (only ARM/MIPS/x86), so the interpreter is its slow path; gives up its main advantage | made for PS3/360 originally (`MSB_FIRST`, `BRANCHLESS_GBA_GFX`, `platform=psl1ght` in its Makefile). Fastest known option on the PPU |
| Big-endian | yes (`__BIG_ENDIAN__` paths in `mgba-util/common.h`; Wii/PPC is a supported target) | yes | `MSB_FIRST` | `MSB_FIRST` |
| HLE BIOS | yes: `src/gba/hle-bios.s` (its own open BIOS, MPL) | yes | yes (open replacement BIOS) | yes (HLE SWIs) |
| Build in PSL1GHT | no upstream PS3 target. The core is plain C99 with no SDL/GL needed; build `src/core`, `src/gba`, `src/arm`, `src/util`, `src/third-party/blip_buf` with our own Makefile (as the Wii/3DS ports do). Moderate effort. | heaviest: full RetroArch PSL1GHT build, file browser to suppress, boot-ROM-from-argv plumbing, settings that fight a "one game per icon" app | Makefile has `platform=psl1ght` | Makefile has `platform=ps3/psl1ght` |
| Fits "boot straight in, own pause menu" | yes, we own the frontend | fights it (RetroArch menu/config) | yes | yes |

### Recommendation: mGBA core + our own PSL1GHT frontend

* **Licence:** MPL-2.0 is not licence-restricted (no non-commercial clause). MPL obligations are file-scoped:
  ship the MPL text, keep mGBA's notices, and make the mGBA source (with any changes) available. The PKG
  carries the licence texts and a written source offer, and every release has a source zip, hosted on
  dl.ps3.world because GitHub isn't available. MPL-2.0 is GPL-compatible (§3.3), so the launcher can be
  GPL-2.0-or-later like PS3 World and reuse its RSX/pad code.
* **Accuracy:** the best option for "my games just work", including save types, which mGBA detects from its
  override DB plus heuristics.
* **Speed risk and mitigations:**
  1. Run the software renderer on the PPU's second hardware thread (mGBA's threaded "proxy" video
     renderer), so the CPU core and the PPU renderer overlap.
  2. `-O3 -mcpu=cell`, idle-loop detection (mGBA has this built in), no cheats engine. (Rewind came
     later, once the speed was known: a snapshot every few frames, kept within a fixed memory budget.)
  3. A frameskip of 0/1, set automatically only if the frame budget is missed.
  4. **Phase 2 is the gate.** The launcher logs average fps every 10 s and shows it (L3 over the game, and
     the pause menu's bottom line). If
     mGBA can't hold 60 on your library, I stop and propose porting ps3gba's JIT (see below), which works behind
     the launcher's `emu.h` interface.
* **Prior art: [ps3gba](https://github.com/Khoxle21/ps3gba)** (Khoxle, MPL-2.0, mGBA 0.11-dev on PSL1GHT,
  4-player menu app, tested on HEN 3.5.0 and Evilnat CFW). It was found after Phase 1 and measured on real
  hardware, with FireRed, one player:
  - plain mGBA runs at about 10.5–12.8 ms per frame (peaks around 16 ms), so it's **full speed for one game**,
    with the heaviest scenes borderline.
  - their ARM→PPC JIT (`source/jit/`, about 3.8k lines, no mGBA source changes) brings that to 5.9 ms, and
    their SPU renderer takes it to 3.9 ms.
  - **VBA-Next measured slower than mGBA** on the PPU (16.6 vs 12.1 ms), so it's dropped as the fallback.
    If Phase 2 fps falls short, the fallback becomes porting ps3gba's JIT (MPL-2.0, so the file-level
    licence is compatible; credited in LICENSES/ and SOURCE-OFFER).
  - We don't fork the app: it depends on Tiny3D, Cairo, Pixman, FreeType and libpng (not in this
    toolchain) and is built around multiplayer menus. We do take its hardware lessons: `-fwrapv`
    and identical defines for mGBA and the app; memory VFiles with a `sync` hook for saves; lv2
    rename won't replace a file; no drive I/O on the emulation loop; set the video buffer before
    `reset()`; GCC 13 store merging into RSX memory faults (use `-mstrict-align -fno-store-merging`
    there); PSL1GHT pthread condition variables are broken (use lv2 ones); reinstalling a PKG over
    an existing copy once froze a console.
* **RetroArch rejected:** it adds overhead and needs patches to remove its menu and browser, and we'd be
  maintaining a fork of a very large codebase without push access.
* **gpSP rejected:** on PPC it has no dynarec, so it's both less accurate and not reliably faster.

Pinned version: the latest tagged release, **0.10.5** (`launcher/third_party/mgba/version.cmake`), chosen over
upstream `master` (`6c062d1` at design time) for stability. It's vendored as a copy under
`launcher/third_party/mgba/` with its LICENSE and an untouched-files list. Our changes stay in separate
files where possible, to keep MPL bookkeeping simple.

### BIOS

* The default is mGBA's HLE BIOS. **No Nintendo BIOS is ever in the repo, the PKG, or the tool.**
* Optional: if the user puts `gba_bios.bin` in USRDIR (FTP, after install), the launcher uses it after
  checking its size (16384 bytes). It logs which BIOS ran. The desktop app has no BIOS field at all.

---

## 2. PKG / SFO / signing

### What works on both HEN and CFW today

Your existing pipeline (dsTester, Lumina…) makes `make_self_npdrm` → `pkg` (debug PKG) → `package_finalize`
(→ `*.gnpdrm.pkg`, "pseudo-retail"). Those PKGs already install on HEN and on CFW. GBA Forge reproduces
exactly that output.

### Split of work

| Step | Where | Tool |
|---|---|---|
| ELF → NPDRM `EBOOT.BIN` (free licence) | **once**, in WSL, at launcher build | PSL1GHT `make_self_npdrm` (geohot ps3publictools, GPLv3) |
| `PARAM.SFO` | desktop app, per game | C# reimplementation of the SFO format (PSL1GHT `sfo.c`, MIT, as reference) |
| debug PKG (SHA-1 keystream) | desktop app, per game | C# port of PSL1GHT `pkg.c` (MIT) |
| finalize to retail (AES-128-CTR with the public retail PKG key + SHA-1 trailer) | desktop app, per game | C# port of `package_finalize.c` (GPLv3), about 40 lines |

Everything per-game uses only `System.Security.Cryptography` (SHA-1, AES), so the Windows app has no native
tools, no WSL and no Python. A **golden test** checks that the C# PKG/SFO writer gives byte-identical
output to the WSL `sfo`/`pkg`/`package_finalize` for the same input (fixed timestamps/keys), so we know it's
correct before your console ever sees it.

Because a GPLv3 routine is ported, **the desktop app is GPL-3.0-or-later**, with attribution to geohot and the
PSL1GHT team. The launcher stays GPL-2.0-or-later.

### The one open question: the EBOOT's content ID vs per-game content IDs

`make_self_npdrm` embeds a content ID in the NPDRM header of `EBOOT.BIN`. Every game PKG has its own
title/content ID, but the EBOOT is signed once. With a free licence, HEN/CFW shouldn't care about the
mismatch, and many forwarder tools rely on that. **I haven't verified it, so it's tested in Phase 2:**

* `GBAF00001` PKG: EBOOT content ID **matches**
* `GBAF00002` PKG: same EBOOT, **different** title/content ID

If both boot on HEN and CFW, we're done. If the mismatched one fails, the fallback is to port the NPDRM SELF
wrapping (`make_self.c`, AES/SHA-1/HMAC + ECDSA via `BigInteger`) into the desktop app so it signs per game.
That's more work, but there's no new dependency. I'll raise it then rather than build it speculatively.

### IDs

* **Title ID:** `GBAF` + 5 digits, defaulting to `CRC32(ROM) mod 100000` (stable, so rebuilding the same
  game gives the same ID and an in-place update keeps saves). It's editable, validated as `^[A-Z]{4}[0-9]{5}$`,
  and unique across the batch, previous builds (`gbaforge-titles.json` next to the exe) and the output folder.
  On a collision, the next free number is suggested.
* **Content ID:** `UP0001-<TITLEID>_00-GBAFORGE<GAMECODE><0000>` (16-char label, padded).
  The `UP0001` publisher prefix is a placeholder, so tell me if you have a PS3 World convention.

### PARAM.SFO

`CATEGORY=HG`, `TITLE`, `TITLE_ID`, `APP_VER=01.00`, `VERSION=01.00`, `BOOTABLE=1`, `ATTRIBUTE=0`,
`LICENSE` (generic), `PARENTAL_LEVEL=0`, `RESOLUTION=0x3F` (480/576/720/1080),
`SOUND_FORMAT=1` (stereo only; ps3gba found that PSL1GHT's 0x117 can silence an app on some TVs). These are otherwise PSL1GHT's `sfo.xml` keys, so they're known good; `PS3_SYSTEM_VER` stays at PSL1GHT's `01.8000`.

---

## 3. Desktop app stack

**C# / .NET 10 (LTS) WinForms, zero NuGet packages**, published as a self-contained, single-file
`win-x64` exe inside a portable zip.

Why:
* Everything we need is in the base library: GDI+ for image load/resize/PNG and drawing default art, AES/SHA-1,
  CRC32 (`System.IO.Hashing` is a package, so I'll write a 20-line CRC32 instead), and zip.
* It runs on plain Windows 10/11 with no runtime install, because it's self-contained.
  It's about 50–70 MB compressed. A framework-dependent build of about 1 MB is possible too, but it needs the .NET 10 Desktop Runtime.
* It builds from WSL with the Windows `dotnet.exe` (staged to a `C:\` temp dir, like your `wsl-build.sh`
  stages to `/opt/ps3`).
* Alternatives considered: **Python + PySide6 + PyInstaller** needs several pip deps, a bigger exe and AV
  false positives. **Win32 C via mingw-w64** gives a tiny exe and could reuse `pkg.c`/`sfo.c` directly, but
  hand-made Win32 UI plus WIC image code is slower to build and polish.

**⚠ Needs an install (asking first):** your Windows has the .NET 10 runtime but **no .NET SDK**. I'd install
the **.NET 10 SDK on Windows** (`winget install Microsoft.DotNet.SDK.10`), which you'd run yourself or approve.
That's preferred over installing it in WSL, because it lets me run the built exe and the golden tests from WSL
via interop. I won't install anything until you say so.

### Portable zip layout

```
GBAForge-1.0.0-win-x64.zip
├── GBAForgeForPS3.exe
├── launcher/
│   ├── EBOOT.BIN              prebuilt, NPDRM-signed launcher
│   └── launcher.json          launcher version + interface format version (checked by the app)
├── LICENSES/
│   ├── GBAForge-GPL-3.0.txt
│   ├── launcher-GPL-2.0.txt
│   ├── mGBA-MPL-2.0.txt
│   ├── PSL1GHT-MIT.txt, ps3publictools-GPL-3.0.txt (attribution for ported code)
│   └── SOURCE-OFFER.txt       where the sources are (dl.ps3.world source zip + upstream mGBA commit)
└── README.txt
```

`launcher/` is a separate folder, not embedded in the exe, so the launcher can be updated without rebuilding
the app, and so "missing launcher" is a real, clear error.

---

## 4. USRDIR layout and config

These are fully specified in [`INTERFACE.md`](INTERFACE.md). In summary:

```
/dev_hdd0/game/GBAF12345/
├── PARAM.SFO  ICON0.PNG  PIC1.PNG
└── USRDIR/
    ├── EBOOT.BIN          launcher (identical in every game)
    ├── gbaforge.ini       per-game config (format=1)
    ├── rom.gba            the user's ROM (fixed name, so no Unicode/path issues on the PS3)
    ├── LICENSES/          mGBA MPL-2.0, launcher GPL-2.0, SOURCE-OFFER.txt
    ├── gba_bios.bin       OPTIONAL, user-placed, never in the PKG
    ├── saves/             created at runtime: rom.sav (+ rom.sav.bak), slot1-9.ss and auto.ss (each with its
    │                      thumbnail inside), picture.txt, options.txt, language.txt
    └── logs                gbaforge_log.txt, gbaforge_log_prev.txt, gbaforge_crash.txt
```

---

## 5. Launcher design (Phase 2 to 4)

* **Video:** RSX at the display's resolution (720p/1080p; 480/576 handled too), using PS3 World's
  `video_ps3.c`/`gfx.c` (your code, GPL-2.0). Each frame, the GBA 240×160 frame is uploaded to a texture and drawn as
  a quad.
  * `scale=integer`: the biggest whole multiple that fits. That's ×4 at 720p (960×640 centred) and ×6 at 1080p (1440×960 centred).
  * `scale=fit`: 3:2, the full height (1080×720 / 1620×1080).
  * `scale=stretch`: the full screen.
  * `filter=nearest | smooth` (RSX bilinear) `| lcd` (a small fragment program, compiled with your `cgcomp`, that darkens the
    sub-pixel grid at integer scale).
* **Audio:** mGBA's blip_buf resampled to 48 kHz stereo, into libaudio. Vsync-locked with a dynamic rate control
  of ±0.5%, to cover 59.73 Hz (GBA) vs 60 Hz without audio crackle or frame drops.
* **Input (DualShock 3):** the D-pad and the left stick both drive the GBA D-pad.

  | GBA | `layout=ps` (default) | `layout=nintendo` |
  |---|---|---|
  | A | ✕ | ○ |
  | B | ○ | ✕ |
  | L / R | L1 / R1 | L1 / R1 |
  | Start / Select | Start / Select | Start / Select |
  | Fast-forward | R2, held or on/off (×2, ×3 or Max; audio muted) | same |
  | Pause menu | **L2** tapped, **R3**, or Start + Select (the PS button stays the system's own menu, and its Quit Game saves first) | same |
  | Rewind | **L2** held | same |
  | Frame rate | **L3** shows/hides it over the game | same |

  (□/△ are unused by default rather than being turbo, since turbo isn't on the list.)
* **Pause menu:** Resume · Save state (slot 1–9, with a thumbnail and time) · Load state · Picture · Filter ·
  Frame blending · Colours · Fast-forward · Language · Reset · Quit to XMB. What's picked is kept for the game
  (`saves/picture.txt`, `options.txt`, `language.txt`); a PKG rebuilt with other options wins over an old pick.
  Its bottom line shows the frame rate.
* **Saves:** mGBA savedata (SRAM/Flash/EEPROM, auto-detected) goes to `saves/rom.sav`, written by a thread of its own
  a moment after the game stops writing, plus when the XMB is opened and at the quit (Quit to XMB, or the PS button →
  Quit Game). The quit writes it only if it changed since the last copy (or that copy failed): a session without a
  save leaves the file, and its time, as they were. Always via write-to-temp then rename.
* **Quit to XMB:** the battery save first, then where the game was left (`auto.ss`), then sound, video and pads are
  shut down and `main` returns. The sysutil exit event is handled the same way.
* **Logs/crash:** this follows dsTester's pattern. The log is synced line by line, with a rotated `_prev`. A periodic line every 10 s (fps,
  emulation time, the audio ring, underruns) means that after a freeze the log shows when it stopped. Fatal paths, like a ROM/config error or a core
  that won't start, write `gbaforge_crash.txt` and show a readable error screen, not a black screen. With no display at
  all (`video_init` failing) only `gbaforge_crash.txt` is written and the launcher returns to the XMB. An RSX that fails
  its start-up self-test isn't fatal: the CPU draws instead (logged in `gbaforge_gpu_log.txt`).
  PSL1GHT has no reliable hardware-exception hook, so a hard PPU crash shows up as a log that stops,
  not as a crash file. I'll say so rather than oversell it.

---

## 6. Desktop app UI (mockup)

```
┌─ GBA Forge 1.0.0 ───────────────────────────────────────────────────────────────────────┐
│ Launcher: v1.0.0 (format 1) ✓            Output folder: [D:\PS3\pkg              ] [...]│
├──────────────────────────────────────┬──────────────────────────────────────────────────┤
│ Games                    [+ Add .gba]│ Selected: Pocket Hero Adventure                  │
│ ┌──┬───────────────────────┬────────┐│                                                  │
│ │✓ │ Pocket Hero Adventure │GBAF0412││ ROM header   Internal title: POCKETHERO      │
│ │✓ │ Space Racer           │GBAF7781││              Game code: AXYE  Maker: 01  v0   │
│ │⚠ │ broken_dump           │   —    ││              Size: 16 MB   CRC32: 9A3F11C2    │
│ │✓ │ Puzzle Tower          │GBAF0413││              Header checksum: OK                 │
│ └──┴───────────────────────┴────────┘│                                                  │
│ [Remove] [Clear]                     │ Title     [Pocket Hero Adventure            ]    │
│                                      │ Title ID  [GBAF04121]  ✓ unique   [Regenerate]   │
│ ⚠ broken_dump.gba: bad header        │                                                  │
│   checksum (not a GBA ROM?)          │ ICON0 320×176          PIC1 1920×1080            │
│                                      │ ┌──────────┐ [Browse]  ┌──────────────┐ [Browse]  │
│                                      │ │ preview  │ [Auto]    │   preview    │ [Auto]    │
│                                      │ └──────────┘           └──────────────┘           │
│                                      │ (drag images here; resized to fit, letterboxed)  │
│                                      │                                                  │
│                                      │ Scale  (•) Integer ( ) Fit 3:2 ( ) Stretch       │
│                                      │ Filter (•) Sharp   ( ) Smooth  ( ) LCD grid      │
│                                      │ Buttons(•) A=✕ B=○ ( ) A=○ B=✕                   │
│                                      │ [Apply options to all games]                     │
├──────────────────────────────────────┴──────────────────────────────────────────────────┤
│ [ Build selected ]  [ Build all (3) ]                                                   │
│ ████████████████████░░░░░░░░░░  2/3  Space Racer: encrypting PKG… 64%                  │
│ ✓ Pocket Hero Adventure → D:\PS3\pkg\Pocket Hero Adventure [GBAF04121].pkg (16.4 MB)    │
└─────────────────────────────────────────────────────────────────────────────────────────┘
```

Drag-and-drop works for `.gba` files onto the list and for images onto the previews. Errors are shown per game
and in the log line, and each build is all-or-nothing: no half-written PKG is left behind.

**ROM validation:** the file must be 192 B–32 MB. The header complement checksum (0xBD over 0xA0–0xBC) and the fixed byte
0x96 at 0xB2 are checked. A failed checksum gives a warning, not a block, because some homebrew is like that.
The Nintendo logo bytes are **not** embedded or compared, so no copyrighted data is in the tool.

**Art:** PNG/JPG/BMP in, PNG out. Images are scaled to fit with letterbox fill (dominant edge colour), and anything under half
the target size gives a warning. Auto-art uses an original design: a two-tone gradient from a hash of the title,
a pixel-grid motif, the title in Segoe UI (a Windows system font that isn't bundled), and a small "GBA Forge" tag. There are no
console logos or trademarks.

---

## 7. Phase plan (unchanged from your brief)

1. **This doc.** STOP. ← we are here
2. **Launcher:** mGBA vendored, launcher with saves, fps logging and a crash log, plus `launcher/build.sh` → EBOOT
   and two test PKGs (`GBAF00001` matched / `GBAF00002` mismatched content ID). These are built from a ROM *you*
   point the script at (`TEST_ROM=/path/to/your.gba`). Nothing is downloaded and no ROM is committed. `*.gba`
   and `*.bin` are gitignored.
3. **Desktop app:** single game end-to-end, with golden tests against the WSL tools.
4. **Batch, art, per-game options, save-state UI polish, portable zip.**

## 8. Approvals I need from you

1. **Emulator:** mGBA (MPL-2.0). **Approved: pinned to the latest tag, 0.10.5.** The fallback is ps3gba's JIT
   (see above), asked again if Phase 2 fps falls short.
2. **New dependency:** vendor mGBA source into `launcher/third_party/mgba/` (cloned read-only from GitHub).
3. **Install:** .NET 10 SDK on Windows (`winget install Microsoft.DotNet.SDK.10`).
4. **Reuse:** PS3 World's `video_ps3.c`/`gfx.c`/pad code from dsTester in the launcher (GPL-2.0, your code).
5. **Names:** "GBA Forge", title prefix `GBAF`, content ID prefix `UP0001`, project folder (this one, or
   `/mnt/g/gba-forge`)?
6. **Licences:** launcher GPL-2.0-or-later, desktop app GPL-3.0-or-later (forced by the ported finalize code).
