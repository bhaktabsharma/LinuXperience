#!/usr/bin/env python3
"""Builds docs/images from the shipped assets: a wallpaper gallery and a cursor/icon preview.
These are the real built-in assets, NOT screenshots of the application window (those must be captured on Windows).
Usage: python scripts/make_gallery.py   (needs: pip install pillow)"""
import json, os, struct
from PIL import Image, ImageDraw

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
OUT = os.path.join(ROOT, "docs", "images")
os.makedirs(OUT, exist_ok=True)


def parse_cur(path, pick=-1):
    d = open(path, "rb").read()
    _, typ, count = struct.unpack_from("<HHH", d, 0)
    assert typ == 2
    w, h, _, _, hx, hy, size, off = struct.unpack_from("<BBBBHHII", d, 6 + 16 * (count + pick if pick < 0 else pick))
    w, h = w or 256, h or 256
    pix = d[off + 40: off + 40 + w * h * 4]
    img = Image.new("RGBA", (w, h)); px = img.load()
    for y in range(h):
        for x in range(w):
            b, g, r, a = pix[((h - 1 - y) * w + x) * 4: ((h - 1 - y) * w + x) * 4 + 4]
            px[x, y] = (r, g, b, a)
    return img


def gallery():
    themes = sorted((json.load(open(os.path.join(ROOT, "themes", t, "theme.json"))) for t in os.listdir(os.path.join(ROOT, "themes"))), key=lambda t: t["order"])
    tw, th, pad, label = 480, 270, 14, 28
    cols = 3
    rows = (len(themes) + cols - 1) // cols
    sheet = Image.new("RGB", (cols * (tw + pad) + pad, rows * (th + label + pad) + pad), (24, 27, 33))
    dr = ImageDraw.Draw(sheet)
    for i, t in enumerate(themes):
        im = Image.open(os.path.join(ROOT, "themes", t["id"], t["wallpaper"])).convert("RGB").resize((tw, th), Image.LANCZOS)
        x, y = pad + (i % cols) * (tw + pad), pad + (i // cols) * (th + label + pad)
        sheet.paste(im, (x, y))
        dr.text((x, y + th + 6), f'{t["name"]}  ({t["mode"]}, accent {t["accent"]})', fill=(210, 214, 222))
    sheet.save(os.path.join(OUT, "theme-gallery.jpg"), quality=88)


def cursors_and_icons():
    W = 160
    sheet = Image.new("RGB", (W * 8, W * 3), (30, 33, 40))
    for r, (pack, bg) in enumerate((("linux-dark", (70, 80, 95)), ("linux-light", (235, 238, 242)))):
        row = Image.new("RGBA", (W * 8, W), bg + (255,))
        for c, role in enumerate(["arrow", "hand", "ibeam", "crosshair"]):
            big = parse_cur(os.path.join(ROOT, "cursors", pack, role + ".cur")).resize((128, 128), Image.NEAREST)
            row.alpha_composite(big, (c * W + 16, 16))
        sheet.paste(row.convert("RGB"), (0, r * W))
    cats = ["internet", "development", "media", "office", "games", "utilities", "system", "other"]
    row = Image.new("RGBA", (W * 8, W), (30, 33, 40, 255))
    for c, name in enumerate(cats):
        row.alpha_composite(Image.open(os.path.join(ROOT, "iconpacks", "tiles", name + ".png")).convert("RGBA"), (c * W + 16, 16))
    sheet.paste(row.convert("RGB"), (0, 2 * W))
    sheet.save(os.path.join(OUT, "cursors-and-icons.png"), optimize=True)


if __name__ == "__main__":
    gallery()
    cursors_and_icons()
    print("docs/images written")
