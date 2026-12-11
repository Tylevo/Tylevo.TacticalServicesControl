"""Stencils and labels for the v2 hoist harness (Russian and English, Tarkov style).

    python make_hoist_decals_v2.py <output_dir> [--font <bold condensed .ttf>]

Uses the Fulton decal maker (../fulton-assets/make_decals.py). Writes, next to the original decals:
  harness_v2_back.png   the back panel's sprayed stencil
  harness_v2_label.png  the sewn data label's print (dark ink)
  harness_v2_lift.png   the lift point's small print on its red sleeve (white)
Every pixel comes from these scripts.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "fulton-assets"))
import make_decals as D  # noqa: E402


def main():
    out = Path(sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("--") else "decals")
    out.mkdir(parents=True, exist_ok=True)
    font = D.font_path(sys.argv)
    D.stencil(out / "harness_v2_back.png", (512, 320), [("СПАС", 1.0), ("RESCUE", 0.62)], font, 0.4)
    D.plate(out / "harness_v2_label.png", (512, 256),
            [("ПСС-2  СИСТЕМА ПОДВЕСНАЯ", 1.0), ("RESCUE HARNESS MOD.2", 0.9), ("SWL 136 KG    08/2019", 0.9)], font)
    D.stencil(out / "harness_v2_lift.png", (384, 128), [("ПОДЪЁМ", 1.0)], font, 0.2)
    print(f"v2 harness decals written to {out}")


if __name__ == "__main__":
    main()
