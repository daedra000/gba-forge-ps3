# GBA Forge (working name)

Packs a GBA game you own into a standalone PS3 `.pkg` (HEN and CFW) that boots straight into the game through
a bundled open-source emulator (mGBA). No ROMs, BIOS files or scraped art are ever included.

| Path | What |
|---|---|
| `docs/DESIGN.md` | Phase 1 design: emulator, PKG tooling, app stack, UI mockup |
| `docs/INTERFACE.md` | the launcher ⇄ desktop app contract: USRDIR layout, `gbaforge.ini`, IDs |
| `launcher/` | PS3 launcher (PSL1GHT), from Phase 2 |
| `desktop/` | Windows app (.NET WinForms), from Phase 3 |

Local-only repository: never pushed.
