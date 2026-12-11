"""Composes preview_sequence.py renders into labelled review sheets (needs Pillow).

    python3 compose_preview.py <preview_dir> [--times 14,14.3,...] [--views side,front,...]

Writes <preview_dir>/sheet_<view>.png (every time for one view) and
<preview_dir>/sheet_matrix.png (rows = times, columns = views).
"""
import json
import sys
from pathlib import Path

from PIL import Image, ImageDraw

args = sys.argv[1:]
root = Path(args[0])


def option(name, default):
    return args[args.index(name) + 1] if name in args else default


data = json.loads((root / "measurements.json").read_text())
frames = {round(m["t"], 2): m for m in data["frames"]}
views = option("--views", "side,front,quarter,ground,fp").split(",")
times = [float(t) for t in option("--times", ",".join(str(t) for t in frames)).split(",")]
LABELS = {
    "side": "side (ortho)",
    "front": "front",
    "quarter": "three-quarter",
    "ground": "ground bystander",
    "fp": "first person (60 deg vFOV)",
}


def tile(view, t, scale=0.5):
    path = root / f"{view}_{t:06.2f}.png"
    image = Image.open(path).convert("RGB")
    image = image.resize((int(image.width * scale), int(image.height * scale)), Image.LANCZOS)
    m = frames[round(t, 2)]
    caption = f"t={t:.2f}s {m['phase']} | {LABELS[view]}"
    detail = f"lift {m['plan_lift_accel']:.1f} m/s2  span {m['span_m']:.1f} m  slack {m['plan_slack_m']:.2f}  feet {m['feet_height_m']:.1f} m"
    if m.get("belly_route"):
        detail += "  belly route"
    canvas = Image.new("RGB", (image.width, image.height + 30), (18, 18, 18))
    canvas.paste(image, (0, 30))
    draw = ImageDraw.Draw(canvas)
    draw.text((4, 2), caption, fill=(240, 240, 240))
    draw.text((4, 15), detail, fill=(190, 200, 170))
    return canvas


def grid(tiles, columns, title):
    w, h = tiles[0].size
    rows = (len(tiles) + columns - 1) // columns
    sheet = Image.new("RGB", (w * columns, h * rows + 24), (10, 10, 10))
    ImageDraw.Draw(sheet).text((6, 5), title, fill=(255, 210, 120))
    for i, image in enumerate(tiles):
        sheet.paste(image, ((i % columns) * w, 24 + (i // columns) * h))
    return sheet


proxy_note = "Blender preview from the runtime flight plan; " + data["proxies"]
for view in views:
    sheet = grid([tile(view, t) for t in times], 4, f"Fulton sequence - {LABELS[view]} - {proxy_note}")
    sheet.save(root / f"sheet_{view}.png")
    print("SHEET", root / f"sheet_{view}.png", sheet.size)

# Rows default to the rendered times from the brace on (the plan's brace, catch and the tow).
plan = data["plan"]
brace = plan["preCatch"] - plan["braceLead"]
matrix_times = [float(t) for t in option("--matrix-times", ",".join(str(t) for t in times if t >= brace - 1e-3)).split(",")]
tiles = [tile(view, t, 0.36) for t in matrix_times for view in views]
sheet = grid(tiles, len(views), f"Fulton key moments (rows: {', '.join(f'{t:g}s' for t in matrix_times)}; brace {brace:g}s, "
                                 f"catch {plan['preCatch']:g}s) - {proxy_note}")
sheet.save(root / "sheet_matrix.png")
print("SHEET", root / "sheet_matrix.png", sheet.size)
