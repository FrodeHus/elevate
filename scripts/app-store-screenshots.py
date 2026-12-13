#!/usr/bin/env python3
"""Compose the Mac App Store screenshots (2880x1800, no alpha) from the site's panel renders.

Run from anywhere: python3 scripts/app-store-screenshots.py (needs Pillow, macOS system font).
The panel pictures are the fictional-data renders in site/assets; retake those first if the UI
changed.
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "docs/app-store/screenshots"
W, H, MARGIN = 2880, 1800, 200
MIST, INK, MUTED = "#f5f7fb", "#101d32", "#526176"  # site/styles.css
SHOTS = [
    ("1-active-access", "panel-home.png", "Everything live,\nin one glance.",
     "Active roles, countdowns and\npending approvals in your menu bar."),
    ("2-roles", "panel-entra.png", "Your roles,\nwithin reach.",
     "Entra roles, Azure roles and\nPIM for Groups, across tenants."),
    ("3-activate", "panel-select.png", "Several roles.\nOne activation.",
     "Tick what you need, give a reason\nonce, and get back to work."),
    ("4-profiles", "panel-profile.png", "Same task tomorrow?\nRun a profile.",
     "Save a set of roles and activate\nthem together with one click."),
    ("5-access-packages", "access-packages.png", "Access packages,\ntoo.",
     "Request and track entitlement\nmanagement access packages."),
]


def font(size, weight):
    f = ImageFont.truetype("/System/Library/Fonts/SFNS.ttf", size)
    f.set_variation_by_axes([100, 96, 400, weight])  # SF's axes: width, optical size, grade, weight
    return f


def compose(panel_file, title, text):
    canvas = Image.new("RGB", (W, H), MIST)
    panel = Image.open(ROOT / "site/assets" / panel_file).convert("RGB")
    assert panel.height <= H - 2 * MARGIN and panel.width <= W / 2, panel_file
    x, y = W - MARGIN - panel.width, (H - panel.height) // 2
    mask = Image.new("L", panel.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, *panel.size), 36, fill=255)
    shadow = Image.new("RGB", (W, H), MIST)
    ImageDraw.Draw(shadow).rounded_rectangle((x, y + 30, x + panel.width, y + panel.height + 30), 36, fill="#c3cddb")
    canvas.paste(shadow.filter(ImageFilter.GaussianBlur(40)))
    canvas.paste(panel, (x, y), mask)
    draw = ImageDraw.Draw(canvas)
    for xy, body, f, fill, anchor in [((MARGIN, H // 2 - 60), title, font(108, 700), INK, "ld"),
                                      ((MARGIN, H // 2 + 20), text, font(58, 400), MUTED, "la")]:
        assert draw.multiline_textbbox(xy, body, font=f, anchor=anchor, spacing=24)[2] < x - 80, body
        draw.multiline_text(xy, body, font=f, fill=fill, anchor=anchor, spacing=24)
    return canvas


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    for name, panel_file, title, text in SHOTS:
        shot = compose(panel_file, title, text)
        assert shot.size == (W, H) and shot.mode == "RGB"
        shot.save(OUT / f"{name}.png")
        print(OUT / f"{name}.png")
