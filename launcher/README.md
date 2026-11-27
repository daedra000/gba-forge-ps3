# GBA Forge launcher (PS3)

One EBOOT.BIN for every game: it starts the `rom.gba` in its own USRDIR with mGBA 0.10.5 (HLE BIOS),
no menus. The contract with the desktop app is in [../docs/INTERFACE.md](../docs/INTERFACE.md).

## Build (WSL, toolchain in /opt/ps3)

    sh launcher/build.sh                                   # EBOOT only
    TEST_ROM=/path/to/your.gba sh launcher/build.sh        # + the two test PKGs

Output in `launcher/release/`: `EBOOT.BIN`, `launcher-<ver>.elf` (symbols), `GBAForge-standalone-<ver>.pkg`
(the standalone launcher: one PKG, a list of the games in `/dev_hdd0/ROMS` and a USB drive's `ROMS`), and with `TEST_ROM`
`GBAF00001-test.pkg` (EBOOT and PKG content IDs match) and `GBAF00002-test.pkg` (they don't).
The build runs in a copy at `/opt/ps3/gbaforge` (make can't take the spaces in this path).

`tests/make_test_rom.py` writes a 1 KB GBA program of our own (red screen, green while A is held,
writes SRAM, counts A presses into it): a safe first boot that needs no game.

## Host tests (PC gcc)

    sh launcher/tests/run_host_tests.sh

They check config parsing, the audio ring, and mGBA through `emu.c`: boot, picture, input, sound rate
(800 frames a 60 Hz frame), battery save sync and reload, save states.

## Layout

| Path | What |
|---|---|
| `src/emu.c` | mGBA behind `emu.h`; ROM, BIOS and save as memory VFiles, the save's sync hooked |
| `src/config.c` | `gbaforge.ini` (inih) |
| `src/library.c` | the standalone launcher's list of games (the folders are read in `main_ps3.c`) |
| `pkg/standalone/` | its `standalone.txt`, ICON0 and PIC1 (`tools/make_standalone_art.py`) |
| `src/overlay.c`, `src/font5x7.h` | CPU-drawn text (error screen, frame rate), our own 5x7 font |
| `src/ps3/main_ps3.c` | start-up, the frame loop, saves on their own thread, the error screen |
| `src/ps3/video_ps3.c` | RSX (PS3 World's, with Grid Siege 3D's flip gate, fence and SD fit), CPU fallback |
| `src/ps3/audio_ps3.c` | libaudio port fed from the ring (`src/ring.h`) |
| `src/ps3/sys_ps3.c` | log, crash file, files (atomic writes) |
| `src/pad/` | DualShock 3 (PS3 World's, unchanged) |
| `third_party/mgba/` | mGBA 0.10.5, the files it needs, unmodified |
| `LICENSES/` | what goes in every PKG's USRDIR/LICENSES |
