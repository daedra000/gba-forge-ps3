#!/usr/bin/env python3
"""Makes the app icon from assets/flaticon-game-boy-advance-512.png (Game boy advance icon by
Marcus Christensen, Flaticon: a white disc with the handheld cut out), recoloured: the disc in
PS3 World Deployer's blue, the handheld's lines in its night colour.
    python3 -I desktop/tools/make_icon.py
writes desktop/src/GBAForge/app.ico (16..256 px) and assets/app-256.png."""
import os
from PIL import Image, ImageDraw

here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = Image.open(os.path.join(here, "assets", "flaticon-game-boy-advance-512.png")).convert("RGBA")
W = src.width
DISC, LINES = (0x8F, 0xBE, 0xFF), (0x0E, 0x12, 0x17)

# under it, a disc of the line colour the size of the white one (antialiased: drawn 4x, scaled down)
big = Image.new("L", (W * 4, W * 4), 0)
ImageDraw.Draw(big).ellipse((0, 0, W * 4 - 1, W * 4 - 1), fill=255)
mask = big.resize((W, W), Image.LANCZOS)
out = Image.new("RGBA", (W, W), LINES + (0,))
out.putalpha(mask)
# on top, the original's white recoloured to the disc colour (its holes show the lines below)
top = Image.new("RGBA", (W, W), DISC + (0,))
top.putalpha(src.getchannel("A"))
out.alpha_composite(top)

out.resize((256, 256), Image.LANCZOS).save(os.path.join(here, "src", "GBAForge", "app-256.png"))
out.save(os.path.join(here, "src", "GBAForge", "app.ico"), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("wrote src/GBAForge/app.ico and app-256.png")
