"""Stencil and placard decals for the Fulton props (Russian and English, Tarkov style).

    python make_decals.py <output_dir> [--font <bold condensed .ttf with Cyrillic>]

Each decal is an RGBA PNG. Stencils are white on transparent (the build tints them)
with sprayed, worn edges; placards and plates carry their own colours. The shipped
decals in decals/ were made with DejaVu Sans Condensed Bold. Every pixel comes from
this script, so the output is original work with no third-party images. NumPy and
Pillow only; a fixed seed keeps it reproducible on one machine.
"""
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

FONT_CANDIDATES = [
    "/usr/share/fonts/truetype/dejavu/DejaVuSansCondensed-Bold.ttf",
    "C:/Windows/Fonts/bahnschrift.ttf",
    "C:/Windows/Fonts/arialbd.ttf",
]
RNG = np.random.default_rng(1945)
# The pickup aircraft's bort number (Soviet style, painted on the Neptune's nose and fin).
NEPTUNE_BORT_NUMBER = "17"


def font_path(args):
    if "--font" in args:
        return args[args.index("--font") + 1]
    for candidate in FONT_CANDIDATES:
        if Path(candidate).exists():
            return candidate
    raise SystemExit("No bold font with Cyrillic found; pass --font <file.ttf>.")


def noise(h, w, cell):
    """Smooth value noise in [0, 1]."""
    gh, gw = h // cell + 2, w // cell + 2
    grid = RNG.random((gh, gw)).astype(np.float32)
    img = Image.fromarray((grid * 255).astype(np.uint8)).resize((gw * cell, gh * cell), Image.BICUBIC)
    return np.asarray(img, np.float32)[:h, :w] / 255.0


def text_mask(size, lines, font_file, fill_ratio=0.86, spacing=0.18, align="center"):
    """White text lines centred in a (w, h) canvas, scaled to fit; returns an 'L' image."""
    w, h = size
    best = None
    for pt in range(8, 600, 2):
        f = ImageFont.truetype(font_file, pt)
        widths = [f.getbbox(t)[2] - f.getbbox(t)[0] for t, _ in lines]
        heights = [f.getbbox("ÁЙg")[3] - f.getbbox("ÁЙg")[1]] * len(lines)
        scaled = [wd * s for wd, (_, s) in zip(widths, lines)]
        total_h = sum(hh * s for hh, (_, s) in zip(heights, lines)) * (1 + spacing)
        if max(scaled) > w * fill_ratio or total_h > h * fill_ratio:
            break
        best = pt
    mask = Image.new("L", size, 0)
    d = ImageDraw.Draw(mask)
    y = None
    blocks = []
    for text, scale in lines:
        f = ImageFont.truetype(font_file, max(8, int(best * scale)))
        bbox = f.getbbox(text)
        blocks.append((text, f, bbox))
    total = sum(b[2][3] - b[2][1] for b in blocks) + spacing * best * (len(blocks) - 1)
    y = (h - total) / 2
    for text, f, bbox in blocks:
        tw = bbox[2] - bbox[0]
        x = (w - tw) / 2 if align == "center" else w * (1 - fill_ratio) / 2
        d.text((x - bbox[0], y - bbox[1]), text, font=f, fill=255)
        y += bbox[3] - bbox[1] + spacing * best
    return mask


def sprayed(mask, wear=0.25, blur=1.2, speckle=0.06):
    """Stencil spray look: soft edges, overspray speckle and worn patches."""
    a = np.asarray(mask.filter(ImageFilter.GaussianBlur(blur)), np.float32) / 255.0
    h, w = a.shape
    grain = RNG.random((h, w)).astype(np.float32)
    worn = noise(h, w, max(8, w // 24))
    fine = noise(h, w, max(3, w // 160))
    a = a * np.clip(1.0 - np.clip((wear - worn) * 5.0, 0, 1) * 0.6, 0, 1)
    a = a * (0.82 + 0.18 * fine)
    a = np.where(grain < speckle * a, 0.0, a)
    over = np.asarray(mask.filter(ImageFilter.GaussianBlur(blur * 5)), np.float32) / 255.0
    a = np.maximum(a, over * 0.10 * (grain > 0.6))
    return np.clip(a, 0, 1)


def save_rgba(path, rgb, alpha):
    h, w = alpha.shape
    out = np.zeros((h, w, 4), np.uint8)
    out[..., :3] = np.asarray(rgb, np.uint8)
    out[..., 3] = (alpha * 255).astype(np.uint8)
    Image.fromarray(out, "RGBA").save(path, optimize=True)


def stencil(path, size, lines, font_file, wear=0.25):
    a = sprayed(text_mask(size, lines, font_file), wear)
    save_rgba(path, (255, 255, 255), a)


def plate(path, size, lines, font_file, ink=(28, 28, 26)):
    """Printed data plate text (dark ink, crisp, lightly scuffed)."""
    m = text_mask(size, lines, font_file, fill_ratio=0.9, spacing=0.35, align="left")
    a = np.asarray(m.filter(ImageFilter.GaussianBlur(0.6)), np.float32) / 255.0
    a *= 0.75 + 0.25 * noise(*a.shape, max(4, size[0] // 64))
    save_rgba(path, ink, np.clip(a, 0, 1))


def arrow(d, points, ink, width=6, head=18):
    """A polyline with an arrowhead at its last point."""
    d.line(points, fill=ink, width=width, joint="curve")
    (x0, y0), (x1, y1) = points[-2], points[-1]
    a = math.atan2(y1 - y0, x1 - x0)
    d.polygon([(x1 + 4 * math.cos(a), y1 + 4 * math.sin(a)), (x1 - head * math.cos(a - 0.5), y1 - head * math.sin(a - 0.5)),
               (x1 - head * math.cos(a + 0.5), y1 - head * math.sin(a + 0.5))], fill=ink)


def teardrop(d, cx, top, r, ink, band=None, width=5):
    """The kit's balloon: round above, tapering to its neck, with a red band."""
    pts = []
    for k in range(49):
        t = math.pi * k / 48  # right side, crown to neck
        if t <= math.pi / 2:
            x, y = r * math.sin(t), r - r * math.cos(t)
        else:
            u = (t - math.pi / 2) / (math.pi / 2)
            x, y = r * (1 - u) ** 1.4 + 0.08 * r * u, r + 1.25 * r * u
        pts.append((x, y))
    outline = [(cx + x, top + y) for x, y in pts] + [(cx - x, top + y) for x, y in reversed(pts)]
    d.polygon(outline, fill=(214, 208, 184, 255), outline=ink)
    d.line(outline + [outline[0]], fill=ink, width=width, joint="curve")
    if band is not None:
        y = top + 0.45 * r
        half = r * math.sin(math.acos(1 - 0.45))
        d.line((cx - half + 4, y, cx + half - 4, y), fill=band, width=max(6, int(r * 0.22)))


def figure(d, cx, foot, ink, scale=1.0, harness=True, ring=None):
    """A standing figure in the harness, feet at `foot`; returns the chest ring's point."""
    s = scale
    head = foot - 250 * s
    d.ellipse((cx - 22 * s, head, cx + 22 * s, head + 44 * s), outline=ink, width=5)
    neck, hip = head + 44 * s, foot - 110 * s
    d.line((cx, neck, cx, hip), fill=ink, width=7)
    d.line((cx, neck + 22 * s, cx - 42 * s, neck + 86 * s), fill=ink, width=6)
    d.line((cx, neck + 22 * s, cx + 42 * s, neck + 86 * s), fill=ink, width=6)
    d.line((cx, hip, cx - 32 * s, foot), fill=ink, width=6)
    d.line((cx, hip, cx + 32 * s, foot), fill=ink, width=6)
    chest = (cx + 10 * s, neck + 40 * s)
    if harness:
        d.line((cx - 16 * s, neck + 4 * s, cx + 14 * s, hip - 8 * s), fill=ink, width=8)
        d.line((cx + 16 * s, neck + 4 * s, cx - 14 * s, hip - 8 * s), fill=ink, width=8)
        d.line((cx - 26 * s, hip - 6 * s, cx + 26 * s, hip - 6 * s), fill=ink, width=11)
        d.ellipse((chest[0] - 8 * s, chest[1] - 8 * s, chest[0] + 8 * s, chest[1] + 8 * s), outline=ring or ink, width=4)
    return chest


def aircraft(d, nose_x, y, ink, length=170, yoke=True):
    """Side view of the pickup aircraft flying left, its nose yoke's forks ahead of the nose."""
    d.line((nose_x, y, nose_x + length, y), fill=ink, width=12)
    d.polygon([(nose_x + length - 30, y), (nose_x + length, y - 46), (nose_x + length + 12, y - 46), (nose_x + length + 6, y)],
              fill=ink)
    d.line((nose_x + 0.36 * length, y + 2, nose_x + 0.62 * length, y + 2), fill=ink, width=max(10, int(length * 0.12)))
    if yoke:
        d.line((nose_x, y, nose_x - 46, y - 22), fill=ink, width=4)
        d.line((nose_x, y, nose_x - 46, y + 22), fill=ink, width=4)


def placard(path, font_file):
    """Instruction card inside the canister's lid (round 20): pale card, four pictogram panels with numbered steps."""
    w, h = 1024, 640
    card = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(card)
    d.rounded_rectangle((8, 8, w - 8, h - 8), radius=28, fill=(196, 188, 158, 255), outline=(60, 58, 50, 255), width=6)
    title = ImageFont.truetype(font_file, 44)
    small = ImageFont.truetype(font_file, 30)
    d.text((40, 30), "STARS — ИНСТРУКЦИЯ / INSTRUCTIONS", font=title, fill=(36, 34, 30, 255))
    ink = (40, 38, 33, 255)
    red = (150, 42, 30, 255)
    steps = [("1", "ДЁРНУТЬ: ПУСК ШАРА", "PULL: BALLOON LAUNCHES"), ("2", "НАДЕТЬ ПОДВЕСКУ", "DON HARNESS"),
             ("3", "ПРИСТЕГНУТЬСЯ", "CLIP IN, FACE AIRCRAFT"), ("4", "РЫВОК: ВВЕРХ, ВПЕРЁД", "SNATCH: UP, THEN FORWARD")]
    pw = (w - 100) // 4
    # One size for every label: the largest at which the longest fits its panel.
    size = 30
    while size > 12 and max(ImageFont.truetype(font_file, size).getbbox(t)[2] for _, ru, en in steps for t in (ru, en)) > pw - 16:
        size -= 1
    small = ImageFont.truetype(font_file, size)
    for i, (num, ru, en) in enumerate(steps):
        x0 = 40 + i * (pw + 7)
        d.rectangle((x0, 110, x0 + pw, 470), outline=ink, width=4)
        d.text((x0 + 12, 118), num, font=title, fill=ink)
        cx = x0 + pw // 2
        if i == 0:  # the canister: the red handle pulled, the lid thrown open, the balloon fired out of the top
            d.rectangle((cx - 20, 340, cx + 60, 452), outline=ink, width=6)
            d.line((cx - 26, 340, cx + 66, 340), fill=ink, width=6)
            d.line((cx + 66, 336, cx + 104, 300), fill=ink, width=8)
            d.line((cx - 20, 372, cx - 44, 372), fill=ink, width=5)
            d.line((cx - 44, 356, cx - 44, 388), fill=red, width=9)
            arrow(d, [(cx - 56, 372), (cx - 92, 372)], red, 5, 16)
            for k, x in enumerate((cx + 4, cx + 20, cx + 36)):
                d.line((x, 324 - 6 * (k % 2), x, 292 - 6 * (k % 2)), fill=ink, width=3)
            teardrop(d, cx + 20, 168, 34, ink, red)
            arrow(d, [(cx + 72, 250), (cx + 72, 170)], ink, 5, 16)
        elif i == 1:  # the figure putting on the harness
            figure(d, cx, 452, ink, 1.0)
        elif i == 2:  # clipped to the line under the balloon, facing the aircraft coming in
            chest = figure(d, cx - 42, 452, ink, 0.82)
            teardrop(d, cx - 30, 150, 26, ink, red)
            d.line((cx - 30, 150 + 26 * 2.25, chest[0], chest[1]), fill=ink, width=3)
            d.ellipse((chest[0] - 6, chest[1] - 12, chest[0] + 6, chest[1] + 4), outline=red, width=4)
            aircraft(d, cx + 30, 300, ink, 60, yoke=False)
            arrow(d, [(cx + 60, 330), (cx + 8, 330)], ink, 5, 16)
        else:  # the yoke snags the line: straight up first, then forward behind the aircraft
            aircraft(d, cx - 36, 186, ink, 110)
            body = (cx + 46, 440)
            d.line((cx - 82, 186, body[0], body[1] - 104), fill=ink, width=3)
            d.ellipse((body[0] - 14, body[1] - 148, body[0] + 14, body[1] - 120), outline=ink, width=4)
            d.line((body[0], body[1] - 120, body[0], body[1] - 40), fill=ink, width=6)
            d.line((body[0], body[1] - 40, body[0] - 18, body[1]), fill=ink, width=5)
            d.line((body[0], body[1] - 40, body[0] + 18, body[1]), fill=ink, width=5)
            curve = [(cx - 2, 440)] + [(cx - 2 - 60 * (1 - math.cos(t)), 300 - 70 * math.sin(t))
                                       for t in np.linspace(0.0, math.pi / 2, 10)]
            arrow(d, [(cx - 2, 440), (cx - 2, 300)] + curve[1:], red, 7, 20)
        for k, line in enumerate((ru, en)):
            d.text((x0 + 8, 482 + k * 36), line, font=small, fill=ink)
    d.text((40, 580), "ТРОС 150 М · LINE 500 FT · НЕ ОТСТЁГИВАТЬСЯ / STAY CLIPPED IN", font=ImageFont.truetype(font_file, 26),
           fill=(120, 40, 30, 255))
    arr = np.asarray(card, np.float32)
    dirt = noise(h, w, 40)[..., None]
    arr[..., :3] *= (0.86 + 0.14 * dirt)
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(path, optimize=True)


def main():
    out = Path(sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("--") else "decals")
    out.mkdir(parents=True, exist_ok=True)
    f = font_path(sys.argv)
    stencil(out / "kit_lid_stars.png", (1024, 400), [("FULTON  STARS", 1.0), ("SURFACE-TO-AIR RECOVERY", 0.42)], f)
    stencil(out / "kit_side_ru.png", (1024, 256), [("КОМПЛЕКТ ЭВАКУАЦИИ", 1.0), ("RECOVERY KIT · 1 PERS", 0.62)], f, 0.3)
    plate(out / "kit_plate.png", (768, 256), [("ТРОС 150 М · 1800 КГ", 1.0), ("LIFT LINE 500 FT / 4000 LB", 1.0),
                                              ("ПАРТ. 0347-91", 0.8)], f)
    placard(out / "kit_placard.png", f)
    stencil(out / "helium_ru.png", (1024, 300), [("ГЕЛИЙ", 1.0)], f, 0.28)
    stencil(out / "helium_en.png", (1024, 160), [("HELIUM · He · 150 kgf/cm²", 1.0)], f, 0.3)
    plate(out / "helium_stamp.png", (1024, 128), [("ГОСТ 949-73   40 Л   06·19   № 41872", 1.0)], f, ink=(40, 40, 40))
    plate(out / "balloon_flank.png", (1024, 220), [("ОПАСНО — ГЕЛИЙ", 1.0), ("DANGER — HELIUM — DO NOT PUNCTURE", 0.62)], f,
          ink=(46, 46, 44))
    stencil(out / "balloon_number.png", (512, 256), [("STARS-2", 1.0)], f, 0.2)
    stencil(out / "harness_lift.png", (512, 256), [("ПОДЪЁМ", 1.0), ("LIFT", 0.8)], f, 0.35)
    plate(out / "yoke_anchor.png", (1024, 160), [("SKY ANCHOR · НЕ ПОДХОДИТЬ", 1.0)], f, ink=(24, 24, 22))
    # The Neptune's bort number: crisp glyphs; neptune_weathering.py outlines, paints and wears it.
    bort = text_mask((512, 320), [(NEPTUNE_BORT_NUMBER, 1.0)], f, fill_ratio=0.9)
    save_rgba(out / "neptune_bort.png", (255, 255, 255), np.asarray(bort, np.float32) / 255.0)
    print(f"decals written to {out}")


if __name__ == "__main__":
    main()
