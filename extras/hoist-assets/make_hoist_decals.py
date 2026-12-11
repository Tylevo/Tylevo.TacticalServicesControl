"""Stencils for the hoist props (English, as on US hardware; Tarkov style).

    python make_hoist_decals.py <output_dir> [--font <bold condensed .ttf>]

Uses the Fulton decal maker (../fulton-assets/make_decals.py): white sprayed stencils on
transparent; the build tints them where needed. Every pixel comes from these scripts.
The harness's own stencil (harness_lift.png) is the Fulton one, copied unchanged.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "fulton-assets"))
import make_decals as D  # noqa: E402


def main():
    out = Path(sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("--") else "decals")
    out.mkdir(parents=True, exist_ok=True)
    font = D.font_path(sys.argv)
    D.stencil(out / "hoist_rescue.png", (1024, 256), [("RESCUE HOIST", 1.0), ("SWL 600 LB · 272 KG", 0.5)], font, 0.3)
    D.stencil(out / "hoist_keep_clear.png", (1024, 160), [("KEEP CLEAR OF HOOK", 1.0)], font, 0.35)
    D.stencil(out / "hook_swl.png", (384, 256), [("600 LB", 1.0), ("272 KG", 0.8)], font, 0.4)
    print(f"hoist decals written to {out}")


if __name__ == "__main__":
    main()
