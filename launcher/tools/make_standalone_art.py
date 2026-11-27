#!/usr/bin/env python3
"""Draws the standalone launcher's XMB art: pkg/standalone/ICON0.PNG (320x176) and PIC1.PNG (1920x1080),
in the launcher's own colours, the text in the DejaVu it ships (fonts/). Original art, no logos.
    python3 -I tools/make_standalone_art.py
"""
import os
from PIL import Image, ImageDraw, ImageFont

here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
out = os.path.join(here, "pkg", "standalone")
os.makedirs(out, exist_ok=True)
bold = os.path.join(here, "fonts", "DejaVuSans-Bold.ttf")
regular = os.path.join(here, "fonts", "DejaVuSans.ttf")
PAGE, SUNK, INK, BLUE, SLATE = (14, 18, 23), (17, 22, 29), (231, 236, 243), (143, 190, 255), (176, 186, 200)


def backdrop(w, h, cell):
    """The page colour, a little bluer to the bottom right, and a faint grid of 'pixels'."""
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            t = (x / w + y / h) / 2
            px[x, y] = (int(PAGE[0] + 10 * t), int(PAGE[1] + 16 * t), int(PAGE[2] + 40 * t))
    d = ImageDraw.Draw(img)
    for gy in range(0, h, cell):
        for gx in range(0, w, cell):
            if (gx // cell * 7 + gy // cell * 3) % 5 == 0:
                r, g, b = px[gx, gy]
                d.rectangle([gx + 1, gy + 1, gx + cell - 2, gy + cell - 2], fill=(r + 6, g + 9, b + 16))
    return img


def centred(d, y, text, font, fill, w):
    x = (w - d.textlength(text, font=font)) / 2
    d.text((x + 2, y + 2), text, font=font, fill=(4, 6, 10))
    d.text((x, y), text, font=font, fill=fill)


# ICON0: the name, what it plays, a rule in the launcher's blue
W, H = 320, 176
icon = backdrop(W, H, 8)
d = ImageDraw.Draw(icon)
centred(d, 44, "GBA Forge", ImageFont.truetype(bold, 50), INK, W)
d.rectangle([(W - 150) // 2, 108, (W + 150) // 2, 110], fill=BLUE)
centred(d, 120, "GBA  ·  GB  ·  GBC", ImageFont.truetype(regular, 20), BLUE, W)
icon.save(os.path.join(out, "ICON0.PNG"), optimize=True)

# PIC1: the backdrop, the name small at the bottom right (the XMB's own text sits top left)
W, H = 1920, 1080
pic = backdrop(W, H, 24)
d = ImageDraw.Draw(pic)
f = ImageFont.truetype(bold, 64)
d.text((W - 120 - d.textlength("GBA Forge", font=f), H - 200), "GBA Forge", font=f, fill=(60, 72, 92))
pic.save(os.path.join(out, "PIC1.PNG"), optimize=True)
print("wrote pkg/standalone/ICON0.PNG and PIC1.PNG")
