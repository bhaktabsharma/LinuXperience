#!/usr/bin/env python3
"""Generates the built-in LinuXperience wallpapers (original, procedural, MIT-licensed).
Usage: python scripts/generate_wallpapers.py   (needs: pip install pillow numpy)
Output: themes/<theme-id>/wallpaper.jpg  (2560x1440, JPEG)"""
import os
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H = 2560, 1440
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "themes")
rng = np.random.default_rng(7)


def hexrgb(h):
    h = h.lstrip("#")
    return np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)], dtype=np.float32)


def gradient(c1, c2, angle_deg=65):
    ys, xs = np.mgrid[0:H, 0:W].astype(np.float32)
    a = np.deg2rad(angle_deg)
    t = (xs / W * np.cos(a) + ys / H * np.sin(a))
    t = (t - t.min()) / (t.max() - t.min())
    return hexrgb(c1)[None, None, :] * (1 - t[..., None]) + hexrgb(c2)[None, None, :] * t[..., None]


def glow(img, cx, cy, radius, color, strength):
    ys, xs = np.mgrid[0:H, 0:W].astype(np.float32)
    d2 = ((xs - cx) ** 2 + (ys - cy) ** 2) / (radius ** 2)
    a = np.exp(-d2) * strength
    return img * (1 - a[..., None]) + hexrgb(color)[None, None, :] * a[..., None]


def ridges(img, colors, base, amp, seed):
    r = np.random.default_rng(seed)
    xs = np.arange(W, dtype=np.float32)
    ys = np.arange(H, dtype=np.float32)[:, None]
    for i, (col, alpha) in enumerate(colors):
        y = np.full(W, base + i * (H * 0.09), dtype=np.float32)
        for k in range(1, 4):
            y += amp / k * np.sin(xs / W * 2 * np.pi * (k * 0.9 + i * 0.35) + r.uniform(0, 6.28))
        mask = (ys >= y[None, :]).astype(np.float32) * alpha
        img = img * (1 - mask[..., None]) + hexrgb(col)[None, None, :] * mask[..., None]
    return img


def overlay(img, draw_fn, blur=0):
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    draw_fn(ImageDraw.Draw(layer))
    if blur:
        layer = layer.filter(ImageFilter.GaussianBlur(blur))
    base = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).convert("RGBA")
    return np.asarray(Image.alpha_composite(base, layer).convert("RGB"), dtype=np.float32)


def save(img, theme_id, noise=0.9):
    if noise:
        img = img + rng.normal(0, noise, img.shape).astype(np.float32)  # dithers away colour banding
    out = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8))
    d = os.path.join(ROOT, theme_id)
    os.makedirs(d, exist_ok=True)
    out.save(os.path.join(d, "wallpaper.jpg"), "JPEG", quality=82, optimize=True, progressive=True)


def arch_dark():
    img = gradient("#090d13", "#13202f", 60)
    img = glow(img, W * 0.78, H * 0.72, 700, "#1793D1", 0.22)
    img = ridges(img, [("#0f1a27", 0.85), ("#0b1420", 0.92), ("#070d15", 1.0)], H * 0.62, 70, 3)
    save(img, "arch-dark")


def ubuntu():
    img = gradient("#2b0a24", "#4f1f42", 70)
    img = glow(img, W * 0.2, H * 0.85, 800, "#E95420", 0.30)
    img = ridges(img, [("#3a1432", 0.7), ("#2a0c24", 0.85), ("#1d071a", 1.0)], H * 0.66, 60, 11)
    save(img, "ubuntu-inspired")


def gnome():
    img = gradient("#dbe7fb", "#f0e3f4", 40)
    def shapes(d):
        d.ellipse((W * 0.55, -H * 0.2, W * 1.15, H * 0.75), fill=(53, 132, 228, 70))
        d.ellipse((-W * 0.1, H * 0.35, W * 0.45, H * 1.2), fill=(145, 65, 172, 55))
        d.ellipse((W * 0.35, H * 0.55, W * 0.8, H * 1.15), fill=(246, 211, 45, 40))
    img = overlay(img, shapes, blur=90)
    save(img, "gnome-inspired", noise=0.6)


def kde():
    img = gradient("#0d1827", "#1c3a58", 55)
    def shards(d):
        d.polygon([(W * 0.55, 0), (W, 0), (W, H * 0.62)], fill=(61, 174, 233, 46))
        d.polygon([(W * 0.7, H), (W, H * 0.35), (W, H)], fill=(61, 174, 233, 34))
        d.polygon([(0, H * 0.7), (W * 0.36, H), (0, H)], fill=(61, 174, 233, 28))
    img = overlay(img, shards)
    img = glow(img, W * 0.9, H * 0.15, 650, "#3DAEE9", 0.15)
    save(img, "kde-inspired")


def fedora():
    img = gradient("#08183a", "#24508f", 75)
    def rings(d):
        cx, cy = W * 0.72, H * 0.58
        for i, r in enumerate(range(260, 1500, 190)):
            d.ellipse((cx - r, cy - r, cx + r, cy + r), outline=(110, 165, 225, max(14, 70 - i * 9)), width=3)
    img = overlay(img, rings)
    img = glow(img, W * 0.72, H * 0.58, 520, "#51A2DA", 0.20)
    save(img, "fedora-inspired")


def minimal():
    img = gradient("#e6e9ed", "#f7f8f9", 80)
    def ring(d):
        d.ellipse((W * 0.62, H * 0.18, W * 0.62 + 900, H * 0.18 + 900), outline=(120, 130, 145, 60), width=3)
        d.ellipse((W * 0.62 + 140, H * 0.18 + 140, W * 0.62 + 760, H * 0.18 + 760), outline=(120, 130, 145, 38), width=2)
    img = overlay(img, ring)
    save(img, "minimal-linux", noise=0.5)


def amoled():
    img = np.zeros((H, W, 3), dtype=np.float32)       # pure black: pixels off on OLED panels
    img = glow(img, W * 0.5, H * 1.02, 400, "#00D1B2", 0.16)
    save(img, "amoled-black", noise=0.0)


for fn in (arch_dark, ubuntu, gnome, kde, fedora, minimal, amoled):
    fn()
print("wallpapers written to", os.path.abspath(ROOT))
