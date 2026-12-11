"""Weathered, Tarkov-style texture set for the Fulton Neptune.

Two steps, both reproducible from the repository:

1. ``bake_data_maps`` (inside Blender, called by build_neptune.py) bakes data in the source
   model's own UV layout: object-space position and normal, ambient occlusion, Cycles
   pointiness and island coverage, written to one ``.npz``.
2. ``composite`` (plain numpy; runs inside Blender or under a system Python with numpy) turns
   the source albedo and those maps into the shipped set:

   * ``fulton_neptune_albedo.jpg`` (2048): the helijah paint, desaturated and darkened toward a
     worn sea grey, per-panel tint patches, grime in occlusion and panel seams, exhaust soot
     aft of the R-3350 stacks and the J34 pods, oil runs under the cowls, belly dirt, rain and
     airflow streaks, sun bleaching on top, chipped paint to dull aluminium on leading edges
     and around panel seams; the US national and unit markings rolled over with patches of a
     different grey (the airframe flies for a private operator now, the old markings
     ghosting through) and a weathered red bort number, Soviet style, on the nose and fin;
   * ``fulton_neptune_normal.png`` (1024): recessed panel seams and paint-chip edges;
   * ``fulton_neptune_mask.png`` (1024): Standard metallic (R) and smoothness (A).

Everything is placed in the aircraft's own frame (metres; nose +Y, up +Z, right +X, as
build_neptune.py leaves it), so streaks run with the airflow and soot sits behind the engines
whatever the UV islands look like. The random fields are seeded, so a rebuild is identical.
"""
from __future__ import annotations

import math
from pathlib import Path

import numpy as np

SIZE = 2048
SMALL = 1024
SEED = 1958

# Engine stations in the final frame (nose +Y, up +Z), from the source model.
RADIAL_HUBS = ((-3.69, 8.66, -1.72), (3.69, 8.66, -1.72))
# The R-3350's exhaust leaves through short stacks on both sides of each nacelle behind the
# cowl flaps; the P2V's nacelles carry a sooted band aft of them.
STACK_Y = 6.2
STACK_SIDE = 0.95
STACK_DROP = -0.1
# Propeller blade plane (the source model's 4.7 m propellers), for the blades' own paint.
PROP_PLANE_Y = (8.25, 9.25)
PROP_TIP_RADIUS = 2.35
# Westinghouse J34 pods under the outer wings (tail pipe end), measured on the source model.
JET_PODS = ((-7.88, 2.22, -1.95), (7.88, 2.22, -1.95))
# The operator's bort number, Soviet style: red with a thin white outline, on both sides of the
# nose behind the glazing and of the fin (centre y, centre z, digit height in metres). The digits
# are the committed decal decals/neptune_bort.png (make_decals.py NEPTUNE_BORT_NUMBER).
BORT_DECAL = Path(__file__).resolve().parent / "decals" / "neptune_bort.png"
BORT_PLACES = (("nose", 9.55, -1.72, 0.72), ("fin", -7.65, 2.75, 0.95))
BORT_RED = (0.25, 0.028, 0.02)        # linear, sun-faded
BORT_OUTLINE = (0.50, 0.50, 0.47)     # linear
# Overpainted markings: how far the roller patches reach past the old markings (texels at 2048).
OVERPAINT_REACH = 26


# ----------------------------------------------------------------------------- Blender bake
def bake_data_maps(objects, skin_material_name: str, out_npz: Path, size: int = SIZE, ao_samples: int = 32,
                   ao_distance: float = 1.6, masks: dict | None = None) -> Path:
    """Bakes position, normal, AO, pointiness and coverage for every face using the skin material, plus
    a coverage mask per named group of objects in `masks` (the propellers, painted on their own)."""
    import bpy

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.seed = SEED
    scene.render.bake.margin = max(4, size // 256)
    scene.render.bake.margin_type = "EXTEND"
    if scene.world is None:
        scene.world = bpy.data.worlds.new("BakeWorld")
    scene.world.light_settings.distance = ao_distance

    target = bpy.data.images.new("WeatherBake", size, size, alpha=True, float_buffer=True)
    target.colorspace_settings.name = "Non-Color"
    dummy = bpy.data.images.new("WeatherDummy", 16, 16, alpha=True, float_buffer=True)
    dummy.colorspace_settings.name = "Non-Color"

    materials = sorted({m for o in objects for m in o.data.materials if m}, key=lambda m: m.name)
    saved_surface = {}
    for mat in materials:
        mat.use_nodes = True
        nt = mat.node_tree
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
        link = out.inputs["Surface"].links[0] if out.inputs["Surface"].is_linked else None
        saved_surface[mat.name] = link.from_socket if link else None
        node = nt.nodes.new("ShaderNodeTexImage")
        node.name = "WeatherTarget"
        node.image = target if mat.name == skin_material_name else dummy
        nt.nodes.active = node

    def route(kind):
        for mat in materials:
            nt = mat.node_tree
            out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
            geo = nt.nodes.get("WeatherGeo") or nt.nodes.new("ShaderNodeNewGeometry")
            geo.name = "WeatherGeo"
            emit = nt.nodes.get("WeatherEmit") or nt.nodes.new("ShaderNodeEmission")
            emit.name = "WeatherEmit"
            for lnk in list(emit.inputs["Color"].links):
                nt.links.remove(lnk)
            if kind == "coverage":
                emit.inputs["Color"].default_value = (1.0, 1.0, 1.0, 1.0)
            elif kind == "pointiness":
                nt.links.new(geo.outputs["Pointiness"], emit.inputs["Color"])
            else:
                nt.links.new(geo.outputs["Position" if kind == "position" else "Normal"], emit.inputs["Color"])
            nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])

    bpy.ops.object.select_all(action="DESELECT")
    for o in objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]

    maps = {}

    def grab():
        a = np.empty(size * size * 4, np.float32)
        target.pixels.foreach_get(a)
        return a.reshape(size, size, 4).copy()

    for name, group in (masks or {}).items():
        route("coverage")
        bpy.ops.object.select_all(action="DESELECT")
        for o in group:
            o.select_set(True)
        bpy.context.view_layer.objects.active = group[0]
        scene.cycles.samples = 1
        bpy.ops.object.bake(type="EMIT", margin=0, use_clear=True)
        maps[f"mask_{name}"] = grab()[..., 0]
        print(f"WEATHER_BAKE mask {name} done")
    bpy.ops.object.select_all(action="DESELECT")
    for o in objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]

    for kind in ("coverage", "position", "normal", "pointiness"):
        route(kind)
        scene.cycles.samples = 1
        # Coverage: clear to black first so the margin stays zero outside the islands.
        bpy.ops.object.bake(type="EMIT", margin=0 if kind == "coverage" else scene.render.bake.margin,
                            use_clear=True)
        maps[kind] = grab()[..., :3] if kind in ("position", "normal") else grab()[..., 0]
        print(f"WEATHER_BAKE {kind} done")

    for mat in materials:
        nt = mat.node_tree
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
        if saved_surface[mat.name] is not None:
            nt.links.new(saved_surface[mat.name], out.inputs["Surface"])
    scene.cycles.samples = ao_samples
    bpy.ops.object.bake(type="AO", margin=scene.render.bake.margin, use_clear=True)
    maps["ao"] = grab()[..., 0]
    print("WEATHER_BAKE ao done")

    for mat in materials:
        node = mat.node_tree.nodes.get("WeatherTarget")
        if node is not None:
            mat.node_tree.nodes.remove(node)
        for name in ("WeatherGeo", "WeatherEmit"):
            n = mat.node_tree.nodes.get(name)
            if n is not None:
                mat.node_tree.nodes.remove(n)
    bpy.data.images.remove(target)
    bpy.data.images.remove(dummy)
    out_npz = Path(out_npz)
    out_npz.parent.mkdir(parents=True, exist_ok=True)
    # Blender images are bottom-up; flip to top-down like the albedo file on disk.
    np.savez_compressed(out_npz, **{k: np.flipud(v).astype(np.float32) for k, v in maps.items()})
    return out_npz


# ----------------------------------------------------------------------------- numpy helpers
def _srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def _linear_to_srgb(c):
    c = np.clip(c, 0.0, 1.0)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def _smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


class _Noise:
    """Seeded 3D value noise (trilinear, smooth-stepped) and fBm, evaluated at points."""

    def __init__(self, seed):
        rng = np.random.default_rng(seed)
        self.table = rng.random(1 << 16).astype(np.float32)

    def _hash(self, i, j, k):
        h = (i * 73856093) ^ (j * 19349663) ^ (k * 83492791)
        return self.table[h & 0xFFFF]

    def value(self, p):
        f = np.floor(p)
        t = p - f
        t = t * t * (3.0 - 2.0 * t)
        i = f.astype(np.int64)
        out = 0.0
        for dx in (0, 1):
            wx = t[..., 0] if dx else 1.0 - t[..., 0]
            for dy in (0, 1):
                wy = t[..., 1] if dy else 1.0 - t[..., 1]
                for dz in (0, 1):
                    wz = t[..., 2] if dz else 1.0 - t[..., 2]
                    out = out + wx * wy * wz * self._hash(i[..., 0] + dx, i[..., 1] + dy, i[..., 2] + dz)
        return out

    def fbm(self, p, octaves=4, lacunarity=2.03, gain=0.5):
        total, amp, norm = 0.0, 1.0, 0.0
        for o in range(octaves):
            total = total + amp * self.value(p * (lacunarity ** o) + o * 17.13)
            norm += amp
            amp *= gain
        return total / norm

    def cell(self, p):
        """One random value per integer cell."""
        i = np.floor(p).astype(np.int64)
        return self._hash(i[..., 0], i[..., 1], i[..., 2])


def _dilate(values, coverage, steps=8):
    """Pushes island colours outward into the gutter so mipmaps never bleed the background."""
    out = values.copy()
    known = coverage.copy()
    for _ in range(steps):
        acc = np.zeros_like(out)
        cnt = np.zeros(known.shape, np.float32)
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            shifted = np.roll(np.roll(out, dy, 0), dx, 1)
            k = np.roll(np.roll(known, dy, 0), dx, 1)
            acc += shifted * k[..., None] if out.ndim == 3 else shifted * k
            cnt += k
        fill = (~known) & (cnt > 0)
        if out.ndim == 3:
            out[fill] = acc[fill] / cnt[fill][:, None]
        else:
            out[fill] = acc[fill] / cnt[fill]
        known = known | fill
    return out


def _square_dilate(mask, radius):
    """Grows a boolean mask by `radius` texels with a square footprint (roller-painted patches)."""
    out = mask.copy()
    for axis in (0, 1):
        grown = out.copy()
        for k in range(1, radius + 1):
            grown |= np.roll(out, k, axis) | np.roll(out, -k, axis)
        out = grown
    return out


def _box_blur(values, radius):
    out = values.astype(np.float32)
    for axis in (0, 1):
        acc = out.copy()
        for k in range(1, radius + 1):
            acc += np.roll(out, k, axis) + np.roll(out, -k, axis)
        out = acc / (2 * radius + 1)
    return out


def _load_alpha(path):
    """A decal's alpha (rows top-down), read with Pillow or, inside Blender, with bpy."""
    try:
        from PIL import Image
    except ImportError:
        import bpy

        img = bpy.data.images.load(str(path), check_existing=True)
        w, h = img.size
        px = np.empty(w * h * 4, np.float32)
        img.pixels.foreach_get(px)
        return np.ascontiguousarray(np.flipud(px.reshape(h, w, 4))[..., 3])
    return np.asarray(Image.open(path).convert("RGBA"), np.float32)[..., 3] / 255.0


def _project_decal(glyphs, pos, nrm, cov, centre_y, centre_z, height_m, side):
    """Projects `glyphs` (rows top-down) along X onto the skin facing `side` (-1 left, +1 right),
    its ink centred at (centre_y, centre_z) and `height_m` tall, reading from nose to tail on the
    left and tail to nose on the right, as aircraft markings do. Returns its coverage per texel."""
    h_px, w_px = glyphs.shape
    rows = np.nonzero(glyphs.max(1) > 0.5)[0]
    cols = np.nonzero(glyphs.max(0) > 0.5)[0]
    scale = height_m / max(1, rows[-1] - rows[0] + 1)
    centre_u, centre_v = (cols[0] + cols[-1]) * 0.5, (rows[0] + rows[-1]) * 0.5
    facing = (side * nrm[..., 0] > 0.55) & (side * pos[..., 0] > 0.05) & cov
    # Seen from the left the nose is on the viewer's left, so the text runs toward the tail (-Y);
    # from the right it runs toward the nose (+Y).
    u = (pos[..., 1] - centre_y) * side / scale + centre_u
    v = -(pos[..., 2] - centre_z) / scale + centre_v
    inside = facing & (u >= 0) & (u < w_px - 1) & (v >= 0) & (v < h_px - 1)
    out = np.zeros(pos.shape[:2], np.float32)
    ui, vi = u[inside], v[inside]
    u0, v0 = np.floor(ui).astype(int), np.floor(vi).astype(int)
    fu, fv = ui - u0, vi - v0
    out[inside] = (glyphs[v0, u0] * (1 - fu) * (1 - fv) + glyphs[v0, u0 + 1] * fu * (1 - fv) +
                   glyphs[v0 + 1, u0] * (1 - fu) * fv + glyphs[v0 + 1, u0 + 1] * fu * fv)
    return out


def _resize(img, size):
    """Box downsample by an integer factor, or bilinear upsample (numpy only)."""
    h = img.shape[0]
    if h == size:
        return img
    if h > size:
        f = h // size
        shape = (size, f, size, f) + img.shape[2:]
        return img.reshape(shape).mean(axis=(1, 3))
    src = np.arange(size, dtype=np.float32)
    coord = (src + 0.5) * h / size - 0.5
    i0 = np.clip(np.floor(coord).astype(int), 0, h - 1)
    i1 = np.clip(i0 + 1, 0, h - 1)
    w = np.clip(coord - i0, 0.0, 1.0).astype(np.float32)
    extra = (None,) * (img.ndim - 2)
    rows = img[i0] * (1 - w)[(slice(None), None) + extra] + img[i1] * w[(slice(None), None) + extra]
    return rows[:, i0] * (1 - w)[(None, slice(None)) + extra] + rows[:, i1] * w[(None, slice(None)) + extra]


# ----------------------------------------------------------------------------- composite
def composite(maps: dict, source_albedo_srgb: np.ndarray, size: int = SIZE):
    """Returns (albedo_srgb[size,size,3], mask[small,small,4], normal[small,small,3], layers)."""
    cov = maps["coverage"] > 0.5
    pos = maps["position"]
    nrm = maps["normal"]
    nrm = nrm / np.maximum(np.linalg.norm(nrm, axis=-1, keepdims=True), 1e-6)
    ao = np.clip(maps["ao"], 0.0, 1.0)
    point = maps["pointiness"]
    noise = _Noise(SEED)
    x, y, z = pos[..., 0], pos[..., 1], pos[..., 2]
    nx, ny, nz = nrm[..., 0], nrm[..., 1], nrm[..., 2]

    base = _srgb_to_linear(_resize(source_albedo_srgb.astype(np.float32), size))
    lum = (base * np.array([0.2126, 0.7152, 0.0722], np.float32)).sum(-1, keepdims=True)
    sat = base.max(-1) - base.min(-1)
    # Markings and trim are the saturated (or very dark) texels of the source paint.
    marking = _smooth(0.10, 0.25, sat)

    # 1. Paint: toward a worn, slightly green-grey sea grey; markings keep some colour but fade.
    sea_grey = np.array([0.098, 0.103, 0.094], np.float32)  # linear (about #585b56), a dark, worn gull grey
    grey_paint = sea_grey * (0.70 + 0.60 * np.clip(lum / 0.55, 0.0, 1.6))
    desat = lum + (base - lum) * 0.5
    paint = grey_paint * (1.0 - marking[..., None]) + (desat * 0.55 + grey_paint * 0.2) * marking[..., None]
    # Large, soft tonal drift across the airframe (repaints, fading).
    paint = paint * (0.9 + 0.2 * noise.fbm(pos * 0.12 + 3.1, 3))[..., None]
    # Per-panel tint patches: replaced and touched-up panels in a slightly different grey.
    cells = np.stack([np.floor(x / 1.35 + 0.3 * np.floor(y / 2.1)), np.floor(y / 2.1), np.floor(z / 1.6)], -1)
    patch = noise.cell(cells)
    tint = 1.0 + (patch - 0.5) * 0.22
    # A few panels resprayed in a fresher, slightly bluer grey, a few in an olive touch-up paint.
    fresh = np.where(patch > 0.86, 1.0, 0.0)[..., None] * np.array([-0.06, -0.03, 0.04], np.float32)
    olive = np.where(patch < 0.08, 1.0, 0.0)[..., None] * np.array([0.02, 0.05, -0.08], np.float32)
    paint = paint * tint[..., None] * (1.0 + fresh + olive)

    # 1b. The US markings rolled over (blue roundels, unit letters, fin cap and what they enclose):
    #     square-edged patches in a slightly different grey per patch, a hint of the old marking
    #     ghosting through and a faint darker overspray rim. Fresher paint: it weathers less below.
    src = _resize(source_albedo_srgb.astype(np.float32), size)
    blue = (src[..., 2] - np.maximum(src[..., 0], src[..., 1]) > 0.10) & cov
    reach = max(2, OVERPAINT_REACH * size // 2048)
    over_hard = _square_dilate(blue, reach) & cov
    over = np.clip(_box_blur(over_hard.astype(np.float32), max(1, size // 1024)), 0, 1) * cov
    rim_band = np.clip(_box_blur(over_hard.astype(np.float32), max(2, size // 512)) - over * 0.98, 0, 1) * 1.6
    patch_cell = noise.cell(np.stack([np.floor(x / 2.4) + 101, np.floor(y / 2.4) + 37, np.floor(z / 2.4) + 59], -1))
    patch_tone = 0.93 + 0.12 * patch_cell
    patch_hue = np.where(patch_cell[..., None] > 0.5, np.array([0.97, 1.0, 1.05], np.float32), np.array([1.0, 1.03, 0.95], np.float32))
    patch_paint = sea_grey * 1.35 * patch_tone[..., None] * patch_hue * (0.94 + 0.12 * noise.fbm(pos * 1.3 + 9.0, 2))[..., None]
    # The old marking only just shows through: a soft, faint relief of its shapes.
    ghost = (_box_blur(lum[..., 0], max(1, size // 1024)) - float(np.mean(lum[cov])))[..., None] * 0.03
    patch_paint = np.clip(patch_paint + ghost, 0.0, 1.0)
    paint = paint + (patch_paint - paint) * over[..., None]
    paint = paint * (1.0 - 0.18 * rim_band[..., None])

    # 1c. The bort number on both sides of the nose and the fin: red with a thin white outline.
    glyphs = _load_alpha(BORT_DECAL)
    ink_px = int(np.count_nonzero(glyphs.max(1) > 0.5))
    outline_glyphs = np.clip(_box_blur(_square_dilate(glyphs > 0.5, max(2, ink_px // 22)).astype(np.float32), 1), 0, 1)
    number = np.zeros_like(x)
    outline = np.zeros_like(x)
    for _, cy, cz, height in BORT_PLACES:
        for side in (-1, 1):
            number = np.maximum(number, _project_decal(glyphs, pos, nrm, cov, cy, cz, height, side))
            outline = np.maximum(outline, _project_decal(outline_glyphs, pos, nrm, cov, cy, cz, height, side))
    # Hand-sprayed and worn: a little patchy, faded where the sun reaches.
    wear_number = 0.85 + 0.15 * noise.fbm(pos * 6.0 + 4.0, 2)
    paint = paint + (np.array(BORT_OUTLINE, np.float32) - paint) * (np.clip(outline - number, 0, 1) * 0.8 * wear_number)[..., None]
    paint = paint + (np.array(BORT_RED, np.float32) - paint) * (number * 0.85 * wear_number)[..., None]

    # 2. Panel seams: planes of a skewed grid in the aircraft frame (frames along the fuselage,
    #    ribs and spars on the wings and tail), broken up so they read as seams, not a lattice.
    def seam(coord, spacing, width, cross):
        # Each seam line wanders a little along its length and the spacing varies line to line.
        k = np.floor(coord / spacing)
        jitter = (noise.cell(np.stack([k, k * 0.0 + 3.0, k * 0.0 + 7.0], -1)) - 0.5) * 0.35 * spacing
        wander = 0.04 * spacing * (noise.value(np.stack([cross * 0.4, k * 1.7, k * 0.0], -1)) - 0.5)
        c = (coord - jitter - wander) / spacing
        d = np.abs(c - np.round(c)) * spacing
        return 1.0 - _smooth(width * 0.5, width * 1.5, d)

    fuselage = _smooth(1.9, 1.5, np.abs(x))
    # Fuselage frames about every metre; wing and tail ribs about every 1.3 m (spanwise lines
    # come from the frames' planes crossing the wing); longerons on the fuselage sides.
    seams_y = seam(y + 0.08 * np.sin(x * 0.7), 1.05, 0.009, x + z)
    seams_x = seam(x, 1.3, 0.008, y + z) * (1.0 - fuselage)
    seams_z = seam(z + 0.05 * np.sin(y * 0.4), 0.72, 0.008, y) * _smooth(0.55, 0.85, np.abs(nx)) * fuselage
    gate = _smooth(0.30, 0.50, noise.fbm(np.stack([x * 0.3, y * 0.3, z * 0.3], -1), 3))
    seams = np.clip(np.maximum(np.maximum(seams_y, seams_x), seams_z * 0.8) * (0.25 + 0.75 * gate), 0, 1)

    # 3. Occlusion grime (the source paint already has a soft occlusion; this adds the dirt in it).
    grime_colour = np.array([0.050, 0.044, 0.035], np.float32)
    occl = 1.0 - ao
    grime = np.clip(_smooth(0.15, 0.85, occl) * (0.55 + 0.45 * noise.fbm(pos * 1.7, 3)), 0, 1)

    # 4. Exhaust soot aft of each R-3350's stacks, on both sides of the nacelle and the wing
    #    surfaces behind; spreading and fading with distance, streaky along the flow.
    soot = np.zeros_like(x)
    streak = noise.fbm(np.stack([x * 6.0, y * 0.22, z * 6.0], -1), 3)
    for hx, hy, hz in RADIAL_HUBS:
        for side in (-1.0, 1.0):
            sx = hx + side * STACK_SIDE
            behind = STACK_Y - y
            spread = 0.22 + 0.11 * np.clip(behind, 0, None)
            lateral = np.hypot(x - sx, (z - (hz + STACK_DROP)) * 1.25)
            core = np.exp(-(lateral / spread) ** 2) * _smooth(-0.15, 0.25, behind) * np.exp(-np.clip(behind, 0, None) / 6.0)
            # The stacks blow along the nacelle sides and under the wing; the upper skin only greys.
            facing = 0.25 + 0.75 * _smooth(0.55, 0.1, nz)
            # Below the nacelle's top line: the nacelle sides and the wing's under skin, not the
            # upper wing the nacelle fairs into.
            low = _smooth(hz + 1.25, hz + 0.85, z)
            soot = np.maximum(soot, core * facing * low * _smooth(0.3, 0.8, 0.3 + 0.7 * streak))
    for jx, jy, jz in JET_PODS:
        behind = jy - y
        lateral = np.hypot(x - jx, z - jz)
        soot = np.maximum(soot, np.exp(-(lateral / 0.42) ** 2) * _smooth(-0.6, 0.0, behind) * 0.85)
    soot = np.clip(soot * 1.4, 0, 1)
    soot_colour = np.array([0.018, 0.016, 0.014], np.float32)

    # 5. Oil runs from the bottom of each cowl, aft along the nacelle belly.
    oil = np.zeros_like(x)
    oil_streak = noise.fbm(np.stack([x * 14.0, y * 0.35, z * 9.0], -1), 2)
    for hx, hy, hz in RADIAL_HUBS:
        behind = (hy - 1.1) - y
        lateral = np.abs(x - hx)
        under = _smooth(-0.2, -0.75, nz)
        oil = np.maximum(oil, under * np.exp(-(lateral / 0.55) ** 2) * _smooth(0.0, 0.3, behind) *
                         np.exp(-np.clip(behind, 0, None) / 4.0) * _smooth(0.45, 0.7, oil_streak))
    oil_colour = np.array([0.030, 0.022, 0.012], np.float32)

    # 6. Belly dirt (spray from the gear and the field), heavier aft; rain and airflow streaks on
    #    the sides; sun bleaching on the upper surfaces.
    dirt_colour = np.array([0.095, 0.080, 0.058], np.float32)
    belly = _smooth(-0.15, -0.7, nz) * (0.35 + 0.35 * _smooth(8.0, -10.0, y))
    # Spray aft of the wheel wells (nose gear on the centre line, mains under the nacelles).
    for wx, wy in ((0.0, 9.6), (-3.69, 3.0), (3.69, 3.0)):
        behind = wy - y
        belly = belly + _smooth(-0.15, -0.6, nz) * np.exp(-((x - wx) / 1.1) ** 2) * _smooth(0.0, 0.5, behind) * \
            np.exp(-np.clip(behind, 0, None) / 5.0) * 0.5
    spray = noise.fbm(np.stack([x * 2.2, y * 0.35, z * 2.2], -1), 4)
    dirt = np.clip(belly * _smooth(0.35, 0.7, spray + 0.15 * noise.fbm(pos * 5.0, 2)), 0, 1) * 0.8
    rain = noise.fbm(np.stack([x * 9.0, y * 0.6 + z * 0.1, z * 0.45], -1), 3)
    sides = _smooth(0.3, 0.8, np.abs(nx)) * _smooth(-0.4, 0.4, nz + 0.3)
    streaks = np.clip(sides * _smooth(0.48, 0.74, rain) * 0.85, 0, 1)
    # Grime weeping down and aft from the seams on the sides.
    weep = np.clip(sides * _smooth(0.55, 0.8, noise.fbm(np.stack([x * 14.0, y * 2.5, z * 0.8], -1), 2)) *
                   _smooth(0.2, 0.6, noise.fbm(np.stack([x * 0.8, y * 0.8, z * 0.8], -1), 2)), 0, 1) * 0.45
    flow = noise.fbm(np.stack([x * 4.0, y * 0.18, z * 4.0], -1), 3)
    flow_streaks = np.clip(_smooth(0.3, 0.9, nz) * _smooth(0.55, 0.8, flow) * 0.35, 0, 1)
    bleach = _smooth(0.4, 0.95, nz) * (0.6 + 0.4 * noise.fbm(pos * 0.5, 2))

    # 7. Chips to bare aluminium: leading edges (forward-facing, convex), sharp convex edges and
    #    the edges of panels, sparser on the markings.
    convex = _smooth(0.52, 0.62, point)
    leading = _smooth(0.35, 0.85, ny) * _smooth(0.0, 0.15, np.abs(ny) - np.abs(nz) * 0.4 + 0.2)
    chip_noise = noise.fbm(pos * 9.0, 3)
    chip_big = noise.fbm(pos * 2.2, 2)
    # Wear: leading edges, sharp convex edges, and (lightly) panel seams; flat skin barely chips.
    wear = np.clip(0.95 * leading + 0.55 * convex + 0.18 * seams, 0, 1)
    field = chip_noise * (0.6 + 0.4 * chip_big)
    threshold = 0.78 - 0.33 * wear + 0.06 * marking
    # Break the chips up with a second scale, so edges wear in clusters rather than a dotted line.
    cluster = _smooth(0.35, 0.65, noise.fbm(pos * 4.3 + 21.0, 2))
    chips = np.clip(_smooth(threshold, threshold + 0.03, field), 0, 1) * cov * (0.35 + 0.65 * cluster)
    chips = chips * (1.0 - 0.75 * over)
    # Dull, oxidised aluminium rather than bright metal.
    metal = np.array([0.27, 0.28, 0.29], np.float32) * (0.85 + 0.3 * noise.fbm(pos * 30.0, 2))[..., None]
    primer = np.array([0.20, 0.215, 0.14], np.float32)  # zinc-chromate showing at chip rims
    rim = np.clip(_smooth(threshold - 0.05, threshold - 0.01, field) * (0.35 + 0.65 * cluster) - chips, 0, 1) * cov * (1.0 - 0.75 * over)

    # Propeller blades: flat black with yellow tips, worn at the leading edges (US Navy practice).
    blade = np.zeros_like(x)
    tip = np.zeros_like(x)
    props = maps.get("mask_props")
    for hx, hy, hz in RADIAL_HUBS:
        r_hub = np.hypot(x - hx, z - hz)
        on = (y > PROP_PLANE_Y[0]) & (y < PROP_PLANE_Y[1]) & (r_hub > 0.42) & (r_hub < 2.6)
        if props is not None:
            on &= props > 0.5
        blade = np.maximum(blade, on.astype(np.float32))
        tip = np.maximum(tip, (on & (r_hub > PROP_TIP_RADIUS - 0.2)).astype(np.float32))
    blade_colour = np.array([0.018, 0.018, 0.017], np.float32)
    tip_colour = np.array([0.55, 0.38, 0.03], np.float32)

    # Compose (linear).
    col = paint.copy()
    col = col * (1.0 + 0.06 * bleach[..., None]) + 0.012 * bleach[..., None]
    col = col + (np.mean(col, -1, keepdims=True) - col) * (0.25 * bleach[..., None])
    col = col * (0.62 + 0.38 * ao[..., None] ** 0.8)
    col = col + (grime_colour - col) * (0.7 * grime[..., None])
    col = col + (grime_colour - col) * (0.6 * seams[..., None])
    col = col + (dirt_colour * 0.8 - col) * (0.8 * dirt[..., None])
    col = col + (grime_colour * 1.4 - col) * (0.5 * (streaks * (1.0 - 0.4 * over))[..., None])
    col = col + (grime_colour * 1.2 - col) * (0.4 * weep[..., None])
    col = col + (grime_colour * 1.6 - col) * (0.35 * flow_streaks[..., None])
    col = col + (oil_colour - col) * (0.8 * oil[..., None])
    col = col + (soot_colour - col) * (0.88 * soot[..., None])
    col = col + (primer - col) * (0.65 * rim[..., None])
    col = col + (metal - col) * chips[..., None]
    blade_paint = blade_colour + (tip_colour - blade_colour) * tip[..., None]
    blade_paint = blade_paint * (0.8 + 0.4 * noise.fbm(pos * 6.0, 2))[..., None]
    blade_paint = blade_paint + (metal - blade_paint) * (chips * 0.6)[..., None]
    col = col + (blade_paint - col) * blade[..., None]
    col = np.clip(col, 0.0, 1.0)

    # Mask: metallic (R) and smoothness (A).
    smooth_ = 0.40 - 0.08 * bleach - 0.22 * grime - 0.2 * dirt - 0.25 * soot - 0.12 * seams + 0.15 * oil
    smooth_ = smooth_ + 0.03 * (noise.fbm(pos * 3.0, 2) - 0.5)
    smooth_ = smooth_ * (1 - chips) + 0.58 * chips
    metallic = 0.06 * (1 - chips) + 0.92 * chips
    smooth_ = smooth_ * (1 - blade) + 0.3 * blade
    mask = np.zeros((size, size, 4), np.float32)
    mask[..., 0] = np.clip(metallic, 0, 1)
    mask[..., 3] = np.clip(smooth_, 0.04, 0.95)

    # Height: recessed seams (0.5 mm), paint thickness at chips (0.12 mm), faint orange peel.
    height = -0.5e-3 * seams - 0.12e-3 * chips + 0.03e-3 * (noise.fbm(pos * 40.0, 2) - 0.5)
    height = _dilate(height, cov, 6)
    texel = 1.0 / 74.0 * (2048.0 / size)  # metres per texel on the fuselage strip
    gy, gx = np.gradient(height, texel)
    # Image rows run top-down while V runs bottom-up: flip the V derivative.
    n_ts = np.stack([-gx, gy, np.ones_like(gx)], -1) * np.array([1.0, 1.0, 1.0 / 6.0], np.float32)
    n_ts /= np.linalg.norm(n_ts, axis=-1, keepdims=True)
    normal = n_ts * 0.5 + 0.5

    col = _dilate(col, cov, 10)
    mask = _dilate(mask, cov, 10)
    normal = _dilate(normal, cov, 10)
    albedo_srgb = _linear_to_srgb(col)
    factor = size // SMALL
    small_mask = _resize(mask, SMALL) if factor > 1 else mask
    small_normal = _resize(normal, SMALL) if factor > 1 else normal
    xyz = small_normal * 2 - 1
    xyz /= np.maximum(np.linalg.norm(xyz, axis=-1, keepdims=True), 1e-6)
    small_normal = xyz * 0.5 + 0.5
    layers = {"soot": soot, "oil": oil, "dirt": dirt, "chips": chips, "seams": seams, "grime": grime, "bleach": bleach,
              "streaks": streaks, "marking": marking, "overpaint": over, "bort": np.maximum(number, outline * 0.5),
              "coverage": cov.astype(np.float32)}
    return albedo_srgb, small_mask, small_normal, layers


def write_set(out_dir: Path, albedo_srgb, mask, normal, save):
    """``save(name, array_float01, kind)`` writes one image (kind: 'jpg', 'png_rgba', 'png_rgb')."""
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    files = {
        "texture": save(out_dir / "fulton_neptune_albedo.jpg", albedo_srgb, "jpg"),
        "metallicGloss": save(out_dir / "fulton_neptune_mask.png", mask, "png_rgba"),
        "normal": save(out_dir / "fulton_neptune_normal.png", normal, "png_rgb"),
    }
    return {k: Path(v).name for k, v in files.items()}


def pil_save(path, arr, kind):
    from PIL import Image

    data = (np.clip(arr, 0, 1) * 255.0 + 0.5).astype(np.uint8)
    if kind == "jpg":
        Image.fromarray(data[..., :3], "RGB").save(path, quality=90, subsampling=0)
    elif kind == "png_rgba":
        Image.fromarray(data, "RGBA").save(path, optimize=True)
    else:
        Image.fromarray(data[..., :3], "RGB").save(path, optimize=True)
    return path


def main_cli(argv):
    """python neptune_weathering.py <maps.npz> <source_albedo.jpg> <out_dir> [--layers]"""
    from PIL import Image

    maps = dict(np.load(argv[0]))
    src = np.asarray(Image.open(argv[1]).convert("RGB"), np.float32) / 255.0
    albedo, mask, normal, layers = composite(maps, src)
    names = write_set(Path(argv[2]), albedo, mask, normal, pil_save)
    if "--layers" in argv:
        for k, v in layers.items():
            Image.fromarray((np.clip(v, 0, 1) * 255).astype(np.uint8)).resize((1024, 1024)).save(Path(argv[2]) / f"layer_{k}.png")
    print("WEATHER_SET", names)


if __name__ == "__main__":
    import sys

    main_cli(sys.argv[1:])
