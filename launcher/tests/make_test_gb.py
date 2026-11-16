#!/usr/bin/env python3
"""Writes a tiny Game Boy program of our own, for the host tests: it switches the cartridge's RAM on
(MBC1 + RAM + battery, 8 KB), writes 0x42 0x43 to its first two bytes, then loops. --color marks it a
Game Boy Color game (header 0x143 = 0x80). No Nintendo data: of the header's logo only the four bytes
mGBA checks to tell a Game Boy ROM from others (src/gb/gb.c, GBIsROM) are there.
    python3 -I tests/make_test_gb.py out.gb [--color] [--header-crc HEX]
--header-crc: the header's last four bytes (0x14C-0x14F: version, checksums) chosen so the CRC32 of
0x100-0x14F, which mGBA looks games up by, is HEX: a game in the Game Boy Color's colour table, with no
data of that game's (the header checksum is then wrong: mGBA doesn't check it).
"""
import sys

rom = bytearray(32768)
rom[0x100:0x104] = bytes([0x00, 0xC3, 0x50, 0x01])			# nop; jp 0x0150
rom[0x104:0x108] = bytes([0xCE, 0xED, 0x66, 0x66])			# (what mGBA looks for)
title = b"GBFORGETEST"
rom[0x134:0x134 + len(title)] = title
rom[0x143] = 0x80 if "--color" in sys.argv else 0x00
rom[0x147] = 0x03		# MBC1 + RAM + battery
rom[0x148] = 0x00		# 32 KB
rom[0x149] = 0x02		# 8 KB of RAM
x = 0
for i in range(0x134, 0x14D): x = (x - rom[i] - 1) & 0xFF
rom[0x14D] = x			# header checksum
rom[0x150:0x150 + 17] = bytes([
	0x3E, 0x0A, 0xEA, 0x00, 0x00,		# ld a, 0x0A; ld (0x0000), a      RAM on
	0x3E, 0x42, 0xEA, 0x00, 0xA0,		# ld a, 0x42; ld (0xA000), a
	0x3E, 0x43, 0xEA, 0x01, 0xA0,		# ld a, 0x43; ld (0xA001), a
	0x18, 0xFE,							# jr -2
])

def forge(prefix, target):
    """Four bytes that, appended to prefix, make its CRC32 target (CRC32 is reversible a byte at a time)."""
    import zlib
    table = []
    for n in range(256):
        c = n
        for _ in range(8): c = (c >> 1) ^ 0xEDB88320 if c & 1 else c >> 1
        table.append(c)
    top = {t >> 24: i for i, t in enumerate(table)}
    reg = target ^ 0xFFFFFFFF
    for _ in range(4):			# the register four bytes earlier, the low byte of each step's index unknown
        i = top[reg >> 24]
        reg = ((reg ^ table[i]) << 8 | i) & 0xFFFFFFFF
    start = zlib.crc32(prefix) ^ 0xFFFFFFFF
    out = (reg ^ start).to_bytes(4, "little")
    assert zlib.crc32(prefix + out) == target
    return out

if "--header-crc" in sys.argv:
    target = int(sys.argv[sys.argv.index("--header-crc") + 1], 16)
    rom[0x14C:0x150] = forge(bytes(rom[0x100:0x14C]), target)
open(sys.argv[1], "wb").write(rom)
