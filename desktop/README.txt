GBA Forge for PS3
=================

Packs a Game Boy Advance game you own into a PS3 package (.pkg). Each game installs as its own
XMB icon on a PS3 with HEN or custom firmware and boots straight into the game.

1. Unzip this folder anywhere and run GBAForgeForPS3.exe. Keep the "launcher" folder next to it.
2. Drop a .gba file on the window (or click "Choose .gba...").
3. Check the title and title ID. Optionally drop your own ICON0 / PIC1 images on the previews;
   otherwise it draws plain ones from the title. The icon is fitted whole (transparency kept);
   the background fills the screen, cropped to 1920x1080 from the middle.
4. Click "Build PKG" (or "Build all"). The packages go to the PKG folder next to
   GBAForgeForPS3.exe (change it at the bottom of the window).
5. Copy the .pkg to a USB stick (or /dev_hdd0/packages/) and install it with Package Manager.
   Or: type your PS3's IP address (Settings > Network Settings > Settings and Connection Status
   List) and click "Send to PS3". With webMAN MOD running on the console (HEN or CFW), a new game
   is uploaded and installed for you; a game that's already installed is updated in place over
   FTP, keeping its saves (nothing is installed over an installed copy).

On the PS3, starting a game you left offers "Continue where you left off". Hold R3 and press L1 to
quick-save, R3 + R1 to quick-load; R3 alone or L2 opens the menu.

On the PS3: Cross/Circle are A/B, L1/R1 are L/R, hold R2 to fast-forward, L3 shows the frame
rate, PS button > Quit Game returns to the XMB (the game's save is written first). Saves live in
/dev_hdd0/game/<title ID>/USRDIR/saves/.

Optional BIOS: GBA Forge for PS3 uses mGBA's built-in BIOS. If you have a dump of your own GBA's BIOS,
copy it as gba_bios.bin into the game's USRDIR over FTP. It is never included in a package.

Updating a game: build it again with the same title ID and use "Send to PS3" (it updates the
installed copy and keeps its saves). Installing the PKG by hand over an existing copy isn't
recommended: delete the old one from the XMB first (that also deletes its saves: copy
USRDIR/saves off over FTP to keep them).

App icon: "Game boy advance" icon by Marcus Christensen, Flaticon
(https://www.flaticon.com/free-icons/game-boy-advance), recoloured.

Licences: LICENSES/. No games, BIOS files or box art are included or downloaded.
