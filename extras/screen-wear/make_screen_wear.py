"""Makes the TSC phone and wrist tablet's screen wear layer: dust, finger smudges, wipe marks and fine scratches.

    python make_screen_wear.py <out.png> [--preview <preview.png>] [--seed 7]

The layer is a 1024 x 1024 RGBA picture drawn over the screen's whole picture (UavPhoneScreenRenderer's
wear canvas, in front of the UI, behind nothing): light, mostly see-through marks that show over the dark
UI as dirt on glass shows over a dark screen, and hardly change the bright text and icons. The game crops
it to the screen's shape at one texel to one pixel (no stretching) and scales its strength with the
"Screen dust and smudges" setting. Made from scratch with NumPy and Pillow; the same seed gives the same layer.
"""
import math
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

SIZE = 1024


def arg(name, default=None):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default


OUT = sys.argv[1]
PREVIEW = arg("--preview")
rng = np.random.default_rng(int(arg("--seed", 7)))
yy, xx = np.mgrid[0:SIZE, 0:SIZE].astype(np.float32)


def smooth_noise(cells, octaves=4):
    """Tileable value noise in 0..1: a few octaves of bilinear grids."""
    out = np.zeros((SIZE, SIZE), np.float32)
    amp, total = 1.0, 0.0
    for o in range(octaves):
        n = cells * (2 ** o)
        grid = rng.random((n, n)).astype(np.float32)
        u = xx / SIZE * n
        v = yy / SIZE * n
        x0 = np.floor(u).astype(int) % n
        y0 = np.floor(v).astype(int) % n
        fx = u - np.floor(u)
        fy = v - np.floor(v)
        fx = fx * fx * (3 - 2 * fx)
        fy = fy * fy * (3 - 2 * fy)
        a = grid[y0, x0] * (1 - fx) + grid[y0, (x0 + 1) % n] * fx
        b = grid[(y0 + 1) % n, x0] * (1 - fx) + grid[(y0 + 1) % n, (x0 + 1) % n] * fx
        out += amp * (a * (1 - fy) + b * fy)
        total += amp
        amp *= 0.5
    return out / total


# Alpha of each kind of mark, and its colour (dust a warm grey, the oily marks a neutral light grey).
haze = np.zeros((SIZE, SIZE), np.float32)
oil = np.zeros((SIZE, SIZE), np.float32)
dust = np.zeros((SIZE, SIZE), np.float32)
scratch = np.zeros((SIZE, SIZE), np.float32)

# 1. A faint film over the glass, never even.
film = smooth_noise(3, 5)
haze += 0.05 * np.clip((film - 0.3) / 0.45, 0, 1) ** 1.5

# 2. Finger smudges: soft oval patches with the ridges of a fingerprint, more of them low and to the middle
#    (where a thumb works the screen), a few anywhere.
grain = smooth_noise(64, 2)
for k in range(15):
    if k < 10:
        cx, cy = rng.normal(0.5, 0.2) * SIZE, rng.normal(0.62, 0.2) * SIZE
    else:
        cx, cy = rng.random() * SIZE, rng.random() * SIZE
    rx, ry = rng.uniform(38, 70), rng.uniform(52, 95)
    turn = rng.uniform(0, math.pi)
    c, s = math.cos(turn), math.sin(turn)
    dx, dy = xx - cx, yy - cy
    u = (dx * c + dy * s) / rx
    v = (-dx * s + dy * c) / ry
    r = np.sqrt(u * u + v * v)
    patch = np.exp(-(r ** 2) * 2.2)
    period = rng.uniform(4.2, 5.4)
    whorl = 0.5 + 0.5 * np.sin(2 * math.pi * (r * min(rx, ry)) / period + 3.0 * grain)
    broken = np.clip((smooth_noise(24, 2) - 0.3) / 0.4, 0, 1)
    oil += rng.uniform(0.07, 0.12) * patch * (0.6 + 0.4 * whorl * broken)

# 3. Wipe marks: long curved smears, fine streaks along them (a sleeve or a thumb dragged across).
for k in range(5):
    cx, cy = rng.uniform(0.2, 0.8) * SIZE, rng.uniform(0.25, 0.85) * SIZE
    radius = rng.uniform(260, 620)
    start = rng.uniform(0, 2 * math.pi)
    sweep = rng.uniform(0.5, 1.1)
    width = rng.uniform(22, 48)
    dx, dy = xx - cx, yy - cy
    dist = np.sqrt(dx * dx + dy * dy)
    ang = np.arctan2(dy, dx)
    rel = (ang - start) % (2 * math.pi)
    along = np.clip(rel / sweep, 0, 1) * (rel <= sweep)
    taper = np.sin(math.pi * along) ** 0.7
    band = np.exp(-((dist - radius) / width) ** 2 * 2.0)
    streaks = 0.55 + 0.45 * np.sin(2 * math.pi * (dist - radius) / rng.uniform(2.6, 3.6) + 2.5 * grain)
    oil += rng.uniform(0.05, 0.08) * band * taper * streaks

# 4. Dust: fine specks in drifts (more in some places than others), some bigger soft ones, a few fibres;
#    a little more of it toward the edges. No speck under about 2 texels across: the screen shows the
#    layer about half size, and smaller specks would flicker.
edge = np.minimum(np.minimum(xx, SIZE - 1 - xx), np.minimum(yy, SIZE - 1 - yy)) / SIZE
edge_bias = 1.0 + 0.8 * np.exp(-edge / 0.06)
drift = smooth_noise(4, 3)
img = Image.new("L", (SIZE, SIZE), 0)
draw = ImageDraw.Draw(img)
placed = 0
while placed < 1400:
    x, y = rng.random() * SIZE, rng.random() * SIZE
    if rng.random() > drift[int(y), int(x)] ** 2.2 * 2.2:
        continue
    placed += 1
    r = rng.choice([1.0, 1.25, 1.5, 1.9], p=[0.4, 0.32, 0.2, 0.08])
    a = int(rng.uniform(60, 150))
    draw.ellipse([x - r, y - r, x + r, y + r], fill=a)
for _ in range(90):
    x, y = rng.random() * SIZE, rng.random() * SIZE
    r = rng.uniform(2.2, 4.2)
    a = int(rng.uniform(70, 140))
    draw.ellipse([x - r, y - r * rng.uniform(0.6, 1.0), x + r, y + r], fill=a)
for _ in range(28):
    x, y = rng.random() * SIZE, rng.random() * SIZE
    heading = rng.uniform(0, 2 * math.pi)
    pts = [(x, y)]
    for _ in range(int(rng.integers(6, 16))):
        heading += rng.normal(0, 0.35)
        x += 4.0 * math.cos(heading)
        y += 4.0 * math.sin(heading)
        pts.append((x, y))
    draw.line(pts, fill=int(rng.uniform(70, 120)), width=2)
specks = np.asarray(img.filter(ImageFilter.GaussianBlur(0.7)), np.float32) / 255.0
dust += 0.55 * specks * np.clip(edge_bias, 1, 2)

# 5. Fine scratches: thin straight or gently bent hairlines, broken in places.
img = Image.new("L", (SIZE, SIZE), 0)
draw = ImageDraw.Draw(img)
for _ in range(14):
    x, y = rng.random() * SIZE, rng.random() * SIZE
    heading = rng.uniform(0, 2 * math.pi)
    length = rng.uniform(40, 320)
    bend = rng.normal(0, 0.002)
    a = int(rng.uniform(40, 95))
    step = 3.0
    pts = []
    for i in range(int(length / step)):
        heading += bend * step
        x += step * math.cos(heading)
        y += step * math.sin(heading)
        if rng.random() < 0.08 and len(pts) > 1:
            draw.line(pts, fill=a, width=2)
            pts = []
        pts.append((x, y))
    if len(pts) > 1:
        draw.line(pts, fill=a, width=2)
scratch += np.asarray(img.filter(ImageFilter.GaussianBlur(0.6)), np.float32) / 255.0 * 0.6

# Together: the alpha of the marks and their colour where each kind shows most.
alpha = 1 - (1 - np.clip(haze, 0, 1)) * (1 - np.clip(oil, 0, 1)) * (1 - np.clip(dust, 0, 1)) * (1 - np.clip(scratch, 0, 1))
weights = np.stack([haze + oil + 1e-6, dust, scratch], 0)
colors = np.array([[226, 229, 232], [212, 204, 190], [222, 222, 222]], np.float32)
rgb = np.tensordot(colors.T, weights / weights.sum(0, keepdims=True), axes=1).transpose(1, 2, 0)
out = np.dstack([rgb, alpha * 255]).clip(0, 255).astype(np.uint8)
Image.fromarray(out, "RGBA").save(OUT, optimize=True)
print("SCREEN_WEAR_OK", OUT, f"mean alpha {alpha.mean():.3f}, 99th {np.percentile(alpha, 99):.3f}, max {alpha.max():.3f}")

if PREVIEW:
    # The layer at the setting's default strength over a dark TSC-like screen and a bright one, side by side.
    strength = 0.75
    w, h = 432, 768
    panels = []
    for background, text in (((6, 8, 8), (232, 146, 44)), ((200, 196, 186), (40, 40, 40))):
        screen = Image.new("RGB", (w, h), background)
        d = ImageDraw.Draw(screen)
        d.rectangle([24, 40, w - 24, 140], outline=text, width=3)
        for i in range(9):
            d.rectangle([40, 190 + i * 56, 40 + int(rng.uniform(120, 340)), 206 + i * 56], fill=text)
        d.ellipse([w / 2 - 70, 640 - 70, w / 2 + 70, 640 + 70], outline=text, width=4)
        layer = Image.fromarray(out[:h, :w], "RGBA")
        a = np.asarray(layer, np.float32)[..., 3:] / 255.0 * strength
        mixed = np.asarray(screen, np.float32) * (1 - a) + np.asarray(layer, np.float32)[..., :3] * a
        panels.append(Image.fromarray(mixed.clip(0, 255).astype(np.uint8)))
    sheet = Image.new("RGB", (w * 2 + 16, h), (128, 128, 128))
    sheet.paste(panels[0], (0, 0))
    sheet.paste(panels[1], (w + 16, 0))
    # And as the game shows it: about half size on the player's screen.
    half = sheet.resize((sheet.width // 2, sheet.height // 2), Image.BILINEAR)
    both = Image.new("RGB", (sheet.width + half.width + 16, sheet.height), (128, 128, 128))
    both.paste(sheet, (0, 0))
    both.paste(half, (sheet.width + 16, 0))
    both.save(PREVIEW)
    print("SCREEN_WEAR_PREVIEW", PREVIEW)
