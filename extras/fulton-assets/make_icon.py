"""Draws the Fulton service icon in the TSC phone icon style (flat white mask,
thick strokes) and writes the mask, amber and neutral variants.

    python make_icon.py <icons_dir>   # icons_dir contains mask_512/amber_512/neutral_512
"""
import sys
from pathlib import Path

from PIL import Image, ImageDraw

S = 2048  # supersampled canvas
W = 88    # stroke width at 2048 px (~22 px at 512)


def draw_mask() -> Image.Image:
    im = Image.new("L", (S, S), 0)
    d = ImageDraw.Draw(im)
    # Balloon: filled blimp upper-left with a cut-out band and three tail fins.
    d.ellipse((330, 170, 1150, 600), fill=255)
    d.ellipse((380, 300, 1080, 470), fill=0)
    d.ellipse((430, 330, 1030, 440), fill=255)
    d.polygon([(380, 300), (150, 160), (240, 390)], fill=255)
    d.polygon([(380, 470), (150, 610), (240, 380)], fill=255)
    # Bridle down to the line.
    d.line([(600, 590), (740, 760)], fill=255, width=W // 2)
    d.line([(880, 590), (740, 760)], fill=255, width=W // 2)
    # Pickup line down to the person.
    d.line([(740, 740), (740, 1460)], fill=255, width=int(W * 0.7))
    # Transport crossing the line, yoke whiskers catching it.
    d.polygon([(830, 980), (1900, 860), (1940, 990), (860, 1130)], fill=255)          # fuselage
    d.ellipse((780, 975, 940, 1135), fill=255)                                          # nose
    d.polygon([(1250, 930), (1420, 520), (1600, 530), (1500, 920)], fill=255)          # far wing
    d.polygon([(1270, 1080), (1480, 1440), (1680, 1430), (1520, 1060)], fill=255)      # near wing
    d.polygon([(1760, 890), (1890, 650), (1990, 660), (1930, 920)], fill=255)          # tail fin
    d.line([(800, 1050), (740, 930)], fill=255, width=W // 2)                          # whiskers
    d.line([(800, 1060), (740, 1180)], fill=255, width=W // 2)
    # Person hanging from the line.
    d.ellipse((650, 1460, 830, 1640), fill=255)
    d.rounded_rectangle((665, 1650, 815, 1880), radius=40, fill=255)
    d.line([(690, 1690), (560, 1830)], fill=255, width=W)
    d.line([(790, 1690), (920, 1830)], fill=255, width=W)
    d.line([(705, 1860), (640, 2010)], fill=255, width=W)
    d.line([(775, 1860), (840, 2010)], fill=255, width=W)
    return im.resize((512, 512), Image.LANCZOS)


def main() -> None:
    root = Path(sys.argv[1])
    alpha = draw_mask()
    for folder, rgb in (("mask_512", (255, 255, 255)), ("amber_512", (232, 185, 103)), ("neutral_512", (220, 216, 200))):
        out = Image.new("RGBA", (512, 512), rgb + (0,))
        out.putalpha(alpha)
        (root / folder).mkdir(parents=True, exist_ok=True)
        out.save(root / folder / "fulton.png", optimize=True)
    print("icons written")


if __name__ == "__main__":
    main()
