#!/usr/bin/env python3
"""Writes a tiny GBA program of our own (hand-assembled ARM), for the host tests and as a
safe first boot on the console: it fills the screen red (mode 3), writes 0x42 0x43 to SRAM
offsets 0/1, then counts A presses: each press writes the count to SRAM offset 2 and
turns the screen green while A is held. No Nintendo data: the logo area is left zero
(mGBA's HLE BIOS doesn't check it).
    python3 -I tests/make_test_rom.py out.gba
"""
import struct, sys

base = 0xC0
def b(cond, at, to):  # ARM branch: target = at + 8 + off*4
    return (cond << 28) | (0b1010 << 24) | (((to - at - 8) // 4) & 0xFFFFFF)
# (word or label name, or (cond, label) for a branch)
prog = [
    0xE3A00301,  # mov r0, #0x04000000       IO
    0xE3A01B01,  # mov r1, #0x400            BG2 on
    0xE3811003,  # orr r1, r1, #3            mode 3
    0xE1C010B0,  # strh r1, [r0]             DISPCNT
    0xE280AE13,  # add r10, r0, #0x130       KEYINPUT's address
    0xE3A0540E,  # mov r5, #0x0E000000       SRAM
    0xE3A06042,  # mov r6, #0x42
    0xE5C56000,  # strb r6, [r5]
    0xE3A06043,  # mov r6, #0x43
    0xE5C56001,  # strb r6, [r5, #1]
    0xE3A07000,  # mov r7, #0                presses
    0xE3A08000,  # mov r8, #0                A was down
    "frame",
    0xE3A0301F,  # mov r3, #0x1F             red
    0xE1DA90B0,  # ldrh r9, [r10]            KEYINPUT (bit clear = pressed)
    0xE2199001,  # ands r9, r9, #1           Z: A pressed
    (0x1, "released"),
    0xE3A03E3E,  # mov r3, #0x3E0            green while held
    0xE3580000,  # cmp r8, #0                a new press?
    0x02877001,  # addeq r7, r7, #1
    0x05C57002,  # strbeq r7, [r5, #2]
    0xE3A08001,  # mov r8, #1
    (0xE, "draw"),
    "released",
    0xE3A08000,  # mov r8, #0
    "draw",
    0xE1833803,  # orr r3, r3, r3, lsl #16
    0xE3A02406,  # mov r2, #0x06000000       VRAM
    0xE3A04C4B,  # mov r4, #0x4B00           words
    "fill",
    0xE4823004,  # str r3, [r2], #4
    0xE2544001,  # subs r4, r4, #1
    (0x1, "fill"),
    (0xE, "frame"),
]
labels, words, at = {}, [], base
for x in prog:
    if isinstance(x, str): labels[x] = at
    else: at += 4
at = base
for x in prog:
    if isinstance(x, str): continue
    words.append(b(x[0], at, labels[x[1]]) if isinstance(x, tuple) else x)
    at += 4
code = words

rom = bytearray(0x400)
struct.pack_into("<I", rom, 0, b(0xE, 0, base))   # entry: b 0xC0
rom[0xA0:0xAC] = b"GBAFORGETEST"
rom[0xAC:0xB0] = b"ZGFT"
rom[0xB0:0xB2] = b"00"
rom[0xB2] = 0x96
chk = 0
for i in range(0xA0, 0xBD):
    chk = (chk - rom[i]) & 0xFF
rom[0xBD] = (chk - 0x19) & 0xFF
for i, w in enumerate(code):
    struct.pack_into("<I", rom, base + i * 4, w)
rom[0x300:0x309] = b"SRAM_V113"  # the save type, as mGBA's detection reads it
open(sys.argv[1], "wb").write(rom)
print("wrote", sys.argv[1], len(rom), "bytes")
