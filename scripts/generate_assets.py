#!/usr/bin/env python3
"""Generates the built-in cursor packs and the 'tiles' icon pack (original artwork, MIT).
Usage: python scripts/generate_assets.py     (needs: pip install pillow)
Output: cursors/<pack>/*.cur + pack.json, iconpacks/tiles/*.png + pack.json"""
import json, os, struct
from PIL import Image, ImageDraw, ImageFilter, ImageChops

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
SS = 8  # supersampling


def mask_from(draw_fn, size):
    m = Image.new("L", (size * SS, size * SS), 0)
    draw_fn(ImageDraw.Draw(m), size * SS / 32.0)
    return m


def compose(mask, fill, outline, size, outline_units=1.4):
    big = size * SS
    k = int(outline_units * big / 32.0) * 2 + 1
    dil = mask.filter(ImageFilter.MaxFilter(k if k % 2 else k + 1))
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    img.paste(Image.new("RGBA", (big, big), outline), mask=dil)
    img.paste(Image.new("RGBA", (big, big), fill), mask=mask)
    return img.resize((size, size), Image.LANCZOS)


def arrow(d, s):
    pts = [(2, 2), (2, 25), (8, 19.5), (12, 28.5), (15.5, 27), (11.5, 18), (19.5, 18)]
    d.polygon([(x * s, y * s) for x, y in pts], fill=255)


def hand(d, s):
    def rr(x0, y0, x1, y1, r): d.rounded_rectangle((x0 * s, y0 * s, x1 * s, y1 * s), radius=r * s, fill=255)
    rr(11, 2.5, 16.5, 17, 2.6); rr(16, 11, 20.2, 19, 2.1); rr(20, 12, 24.2, 20, 2.1); rr(8, 14, 26, 29, 4.2)
    d.ellipse((5 * s, 16 * s, 12 * s, 24 * s), fill=255)


def ibeam(d, s):
    d.rectangle((15 * s, 6 * s, 17 * s, 26 * s), fill=255)
    d.rectangle((11 * s, 5 * s, 21 * s, 7 * s), fill=255)
    d.rectangle((11 * s, 25 * s, 21 * s, 27 * s), fill=255)


def cross(d, s):
    for box in ((15, 3, 17, 13), (15, 19, 17, 29), (3, 15, 13, 17), (19, 15, 29, 17)):
        d.rectangle(tuple(v * s for v in box), fill=255)


SHAPES = {  # role: (mask function, hotspot in 32-unit space)
    "Arrow": (arrow, (2, 2)), "Hand": (hand, (13.5, 2.5)), "IBeam": (ibeam, (16, 16)), "Crosshair": (cross, (16, 16)),
}
PALETTES = {"linux-dark": ((255, 255, 255, 255), (16, 18, 24, 255), "Linux Dark"),
            "linux-light": ((16, 18, 24, 255), (255, 255, 255, 255), "Linux Light")}


def cur_bytes(images):
    """images: list of (RGBA image, hotspot_x, hotspot_y). 32-bit BMP-encoded entries (supported by every Windows version)."""
    blobs = []
    for img, hx, hy in images:
        w, h = img.size
        px = img.load()
        rows = bytearray()
        for y in range(h - 1, -1, -1):
            for x in range(w):
                r, g, b, a = px[x, y]
                rows += bytes((b, g, r, a))
        and_mask = bytes(((w + 31) // 32) * 4 * h)
        header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(rows) + len(and_mask), 0, 0, 0, 0)
        blobs.append((w, h, hx, hy, header + bytes(rows) + and_mask))
    out = struct.pack("<HHH", 0, 2, len(blobs))
    offset = 6 + 16 * len(blobs)
    for w, h, hx, hy, data in blobs:
        out += struct.pack("<BBBBHHII", w % 256, h % 256, 0, 0, hx, hy, len(data), offset)
        offset += len(data)
    return out + b"".join(b[4] for b in blobs)


def make_cursor_packs():
    for pack, (fill, outline, title) in PALETTES.items():
        d = os.path.join(ROOT, "cursors", pack)
        os.makedirs(d, exist_ok=True)
        cursors = {}
        for role, (fn, (hx, hy)) in SHAPES.items():
            images = []
            for size in (32, 48, 64):
                img = compose(mask_from(fn, size), fill, outline, size)
                images.append((img, round(hx * size / 32), round(hy * size / 32)))
            fname = role.lower() + ".cur"
            open(os.path.join(d, fname), "wb").write(cur_bytes(images))
            cursors[role] = fname
        json.dump({"schemaVersion": 1, "id": pack, "name": title, "cursors": cursors}, open(os.path.join(d, "pack.json"), "w"), indent=2)


# ---------- tiles icon pack ----------
TILE = {"Internet": (53, 132, 228), "Development": (113, 89, 193), "Media": (224, 82, 99), "Office": (45, 156, 107),
        "Games": (230, 126, 34), "Utilities": (84, 110, 122), "System": (69, 90, 100), "Other": (120, 130, 145)}


def glyph(cat, d, s):
    w = (255, 255, 255, 255)
    c = 64 * s
    if cat == "Internet":
        d.ellipse((24 * s, 24 * s, 104 * s, 104 * s), outline=w, width=int(5 * s)); d.ellipse((46 * s, 24 * s, 82 * s, 104 * s), outline=w, width=int(4 * s))
        d.line((24 * s, 64 * s, 104 * s, 64 * s), fill=w, width=int(4 * s))
    elif cat == "Development":
        d.line((50 * s, 40 * s, 28 * s, 64 * s, 50 * s, 88 * s), fill=w, width=int(8 * s), joint="curve")
        d.line((78 * s, 40 * s, 100 * s, 64 * s, 78 * s, 88 * s), fill=w, width=int(8 * s), joint="curve")
    elif cat == "Media":
        d.polygon([(46 * s, 34 * s), (46 * s, 94 * s), (98 * s, 64 * s)], fill=w)
    elif cat == "Office":
        d.rounded_rectangle((34 * s, 24 * s, 94 * s, 104 * s), radius=6 * s, outline=w, width=int(5 * s))
        for y in (48, 64, 80): d.line((46 * s, y * s, 82 * s, y * s), fill=w, width=int(5 * s))
    elif cat == "Games":
        d.rounded_rectangle((22 * s, 40 * s, 106 * s, 88 * s), radius=22 * s, fill=w)
    elif cat == "Utilities":
        for y in (44, 64, 84):
            d.line((32 * s, y * s, 96 * s, y * s), fill=w, width=int(6 * s))
        for x, y in ((48, 44), (78, 64), (56, 84)): d.ellipse(((x - 9) * s, (y - 9) * s, (x + 9) * s, (y + 9) * s), fill=w)
    elif cat == "System":
        d.ellipse((38 * s, 38 * s, 90 * s, 90 * s), outline=w, width=int(8 * s))
        for a in range(0, 360, 45):
            import math
            x, y = c + math.cos(math.radians(a)) * 36 * s, c + math.sin(math.radians(a)) * 36 * s
            d.ellipse((x - 6 * s, y - 6 * s, x + 6 * s, y + 6 * s), fill=w)
    else:
        for x in (36, 68):
            for y in (36, 68): d.rounded_rectangle((x * s, y * s, (x + 24) * s, (y + 24) * s), radius=5 * s, fill=w)


def make_tiles():
    d = os.path.join(ROOT, "iconpacks", "tiles")
    os.makedirs(d, exist_ok=True)
    cats = {}
    for cat, rgb in TILE.items():
        size = 128
        img = Image.new("RGBA", (size * SS, size * SS), (0, 0, 0, 0))
        dr = ImageDraw.Draw(img)
        dr.rounded_rectangle((4 * SS, 4 * SS, 124 * SS, 124 * SS), radius=28 * SS, fill=rgb + (255,))
        if cat == "Games":
            dr.rounded_rectangle((4 * SS, 4 * SS, 124 * SS, 124 * SS), radius=28 * SS, fill=rgb + (255,))
        glyph(cat, dr, SS)
        if cat == "Games":   # d-pad and buttons cut out of the controller body
            k = rgb + (255,)
            dr.rectangle((38 * SS, 59 * SS, 56 * SS, 69 * SS), fill=k); dr.rectangle((43 * SS, 54 * SS, 51 * SS, 74 * SS), fill=k)
            dr.ellipse((78 * SS, 52 * SS, 88 * SS, 62 * SS), fill=k); dr.ellipse((90 * SS, 64 * SS, 100 * SS, 74 * SS), fill=k)
        img.resize((size, size), Image.LANCZOS).save(os.path.join(d, cat.lower() + ".png"), optimize=True)
        cats[cat] = cat.lower() + ".png"
    json.dump({"schemaVersion": 1, "id": "tiles", "name": "Tiles", "categories": cats, "apps": {}}, open(os.path.join(d, "pack.json"), "w"), indent=2)


if __name__ == "__main__":
    make_cursor_packs()
    make_tiles()
    print("cursor packs and icon pack written")
