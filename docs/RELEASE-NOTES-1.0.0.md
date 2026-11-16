# GBA Forge for PS3 1.0.0

Turn a Game Boy Advance, Game Boy or Game Boy Color game you own into its own PS3 package. Each game gets
its own icon and background on the XMB and boots straight into the game. It works on HEN and on custom
firmware.

The games run on mGBA 0.10.5 with its built-in HLE BIOS. GBA Forge includes no games, BIOS files or box art.

**Download:** `GBAForgeForPS3-1.0.0-win-x64.zip`. Unzip it anywhere and run `GBAForgeForPS3.exe`; nothing
needs to be installed. Keep the `launcher` folder next to the exe.

## What you need

- 64-bit Windows 10 or 11.
- A PS3 with HEN or custom firmware.
- For Send to PS3 and the On your PS3 tab: webMAN MOD running on the console, and the PS3's IP address.
  Without it, copy the `.pkg` files over by USB stick.
- Your own `.gba`, `.gb`, `.gbc` or `.mb` (GBA multiboot) files.

## The Windows app

- **Add games** by dropping them on the window or with Add games. You can have up to 100 in the list at
  once. Each ROM is checked the way mGBA checks it, and shown as homebrew or a licensed game.
- **Each game's settings:**
  - its title on the XMB and its title ID (kept the same every time you rebuild);
  - its icon (ICON0) and background (PIC1);
  - Picture (Fit, Integer or Stretch), Filter, which buttons are A and B, and frame blending;
  - Where you left off (Ask, Always or Off).
- **Filters:** Sharp, Smooth, LCD grid and, new in 1.0.0, CRT (scanlines with dimmer corners, like a tube TV).
- **Save type and clock** for GBA games whose own detection gets them wrong. Each save type has a short
  explanation. Pokémon Ruby, Sapphire and Emerald need Flash 128 KB with the clock on.
- **Art:**
  - The app draws an icon and background from the game's title.
  - You can use your own images instead.
  - Search online looks in libretro's thumbnails, and in SteamGridDB if you add your own free API key. You
    pick the picture, and only that picture is downloaded.
  - The search sends only the title and the ROM's CRC32 or game code.
- **Title checks:** the app warns about characters a PS3 title can't have, and about letters the PS3's fonts
  can't show.
- **Build and send:**
  - Build makes the PKGs.
  - Send to PS3 installs new games over the network and updates installed ones in place. Their saves are kept.
- **On your PS3 tab:**
  - lists the GBA Forge games installed on the console, each with Update, Back up and Remove;
  - Back up all saves copies every game's saves to this PC;
  - Restore saves puts a backup back.
- **17 languages,** including Arabic (mirrored, right to left) and Simplified and Traditional Chinese.
- **Sharp text on every monitor,** including setups that mix screens with different scaling.

## On the PS3

- **Saves:** the battery save is written safely on its own thread. If a save goes missing or gets damaged, the
  game offers to restore the backup.
- **Pause menu** (tap L2, press R3, or Start + Select):
  - nine save state slots with thumbnails;
  - Picture, Filter and frame blending;
  - Colours: Game Boy shades (grey, green, Pocket, or a Game Boy Color's own colours where it has them), or
    Vivid / Original for GBA and GBC games;
  - Fast-forward: ×2, ×3 or Max, held or toggled with R2;
  - Language;
  - Reset game and Quit to XMB.
- **Rewind** (hold L2), **quick save and load** (hold R3, then press L1 or R1), and **Continue where you left
  off**.
- Every screen is in all 17 languages, and Arabic is mirrored.
- **Error screens** say why a game can't start, in the player's language.

| DualShock 3 | Game |
|---|---|
| ✕ / ○ | A / B (it can be swapped per game) |
| L1 / R1, Start, Select, D-pad or left stick | L / R, Start, Select, D-pad |
| R2 | fast-forward |
| hold L2 | rewind |
| L3 | show the frame rate |
| PS button → Quit Game | back to the XMB (the save is written first) |

## Changes since 0.5.0

For anyone who tested 0.5.0:

- **Game Boy and Game Boy Color games**, with a Game Boy Color's colours for Game Boy games it has colours
  for.
- **On your PS3 tab:** Update, Back up and Remove for each game, plus Back up all saves and Restore saves.
- **Find art online** (libretro and SteamGridDB). The old Find art for all games button is gone, because it
  too often picked the wrong game.
- **Where you left off** can now be Ask, Always or Off.
- **GBA save type and clock** settings, with explanations.
- **CRT filter.**
- **Colours and Fast-forward** are in the pause menu.
- **Traditional Chinese.**
- Homebrew detection, title checks and a 100-game cap.
- **Layout:** Add games is now in the Your games header, and Open PKG folder sits with Build all and Send all.
- **Fixes from two full code reviews:**
  - A forced save type and clock now hold after loading a save state.
  - The game's save is written at quit only if it changed, so there's no needless "Continue?" after a short
    session.
  - An update over FTP removes files the new version no longer has.
  - A restore removes a "where you left off" state that isn't in the backup.
  - Safer builds and sends, plus fixes to art search and translations.

## Updating games already on your PS3

Games carry the launcher they were built with. To give an installed game the 1.0.0 launcher and the new
options, select it and use **Send to PS3**, or **Update** on the On your PS3 tab. Its saves are kept.

Don't install a new PKG by hand over an installed copy. Use Send to PS3, or delete the old one first: copy
`USRDIR/saves` off over FTP before you delete it, because deleting from the XMB deletes the saves too.

## Known limits

- **Filters on SD output (576 lines or fewer):** LCD grid and CRT show as Smooth.
- **Without the RSX graphics path:** if the launcher falls back to drawing with the CPU, the picture is always
  Sharp.
- **CRT is darker:** it darkens the picture a little overall, as CRT filters do. It draws scanlines and
  dimmer corners but no coloured phosphor pattern.
- **Arabic and Indonesian** have no PS3 system language, so pick them in the game's pause menu (Language).
- **BIOS:** mGBA's built-in BIOS is used. A dump of your own GBA's BIOS is optional: copy it as
  `gba_bios.bin` into a game's USRDIR over FTP. It is never put in a package.

## Credits and licences

- mGBA 0.10.5 (MPL-2.0), blip_buf (LGPL-2.1), inih (BSD), PSL1GHT (MIT) and the DejaVu fonts.
- The Windows app is GPL-3.0 and the PS3 launcher is GPL-2.0. The full texts and the source offer are in
  `LICENSES/`, and every PKG carries the launcher's.
- App icon: "Game boy advance" by Marcus Christensen, Flaticon, recoloured.
