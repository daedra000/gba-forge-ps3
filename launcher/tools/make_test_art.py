#!/usr/bin/env python3
"""Draws pkg/ICON0.PNG (320x176) for the launcher's test PKGs: a gradient and "GBA FORGE" in the
launcher's own 5x7 font (src/font5x7.h). Original art, no logos.
    python3 -I tools/make_test_art.py
"""
import os, re
from PIL import Image

here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
rows = [int(x, 16) for x in re.findall(r"0x([0-9A-Fa-f]{2})", open(os.path.join(here, "src", "font5x7.h")).read())]
glyphs = [rows[i:i + 7] for i in range(0, len(rows), 7)]

def text(img, x, y, s, scale, col):
    for ch in s:
        g = glyphs[ord(ch) - 32]
        for r in range(7):
            for c in range(5):
                if g[r] & (0x10 >> c):
                    for dy in range(scale):
                        for dx in range(scale):
                            img.putpixel((x + c * scale + dx, y + r * scale + dy), col)
        x += 6 * scale

W, H = 320, 176
img = Image.new("RGB", (W, H))
for y in range(H):
    for x in range(W):
        t = (x + y) / (W + H)
        img.putpixel((x, y), (int(24 + 40 * t), int(28 + 30 * t), int(60 + 90 * t)))
# a grid of faint "pixels" behind the title
for y in range(0, H, 8):
    for x in range(0, W, 8):
        if (x // 8 + y // 8) % 3 == 0:
            for dy in range(6):
                for dx in range(6):
                    r, g, b = img.getpixel((x + dx, y + dy))
                    img.putpixel((x + dx, y + dy), (r + 10, g + 10, b + 16))
s = "GBA FORGE"
scale = 5
tw = len(s) * 6 * scale - scale
text(img, (W - tw) // 2 + 3, 58 + 3, s, scale, (10, 12, 30))
text(img, (W - tw) // 2, 58, s, scale, (240, 240, 250))
s2 = "LAUNCHER TEST"
text(img, (W - (len(s2) * 12 - 2)) // 2, 112, s2, 2, (150, 190, 255))
img.save(os.path.join(here, "pkg", "ICON0.PNG"))
print("wrote pkg/ICON0.PNG")
