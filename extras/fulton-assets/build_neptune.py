"""Turns the Lockheed P2V Neptune by helijah (CC BY 4.0) into the Fulton pickup aircraft.

    blender -b --factory-startup --python build_neptune.py -- <out_dir> --glb <lockheed_p2v_neptune.glb>
            [--merge <runtime/fulton_props.json>] [--review <dir>]

Source: https://sketchfab.com/3d-models/lockheed-p2v-neptune-3ddd00be9a31482785c6882f36686171
("Lockheed P2V Neptune" by helijah, licensed CC BY 4.0). The GLB is not stored in this
repository; download it (glTF binary) and pass its path. A Navy P2V Neptune made the first
Fulton pickup of a person (12 August 1958).

Changes made to the original (credited as such in THIRD_PARTY_NOTICES):
* in flight: the landing gear and its open doors are removed and the bays are skinned over;
* the cockpit interior, instruments and seats are removed (the glazing is opaque in game);
* the ventral radome is removed (its opening skinned over) so the pickup line can trail clear
  under the belly;
* the radial engines behind the cowl rings are decimated (they were 650k of 765k triangles);
* the propellers are separate parts (PropLeft, PropRight) pivoting on their hubs, so the
  plugin can spin them;
* turned so the nose is +Y (Unity +Z) and anchored for the Skyhook yoke and its lights;
* repainted (neptune_weathering.py): the original paint desaturated and darkened to a worn sea
  grey with grime, exhaust soot, oil runs, belly dirt, streaks, chipped edges and black,
  yellow-tipped propeller blades; the US national and unit markings painted over in patches
  and a red bort number ("17") added on the nose and fin; plus a normal map (panel seams,
  chips) and a metallic-gloss mask the original did not have.

Writes <out_dir>/runtime/fulton_props.Neptune.json (merged into --merge when given),
<out_dir>/textures/fulton_neptune_{albedo.jpg,normal.png,mask.png}, <out_dir>/blend/Fulton_Neptune.blend
and <out_dir>/fbx/Fulton_Neptune.fbx.

Anchors (Unity axes in the payload): CatchPoint (the yoke lock: 0.6 m ahead of the nose,
0.4 m under the forward belly), WingLeft and WingRight (wingtip tanks, for the deflector
cables), Tail (aft end), DropHatch (bomb bay, where an airdropped kit leaves the aircraft),
PropLeft and PropRight (hub centres; left and right as seen from the cockpit), and the lights
(FultonAircraftLights): NavLeft (red) and NavRight (green) on the tip tanks' outboard sides,
StrobeLeft and StrobeRight at the tip tanks' tails, TailLight (white) on the tail stinger,
BeaconTop and BeaconBottom (red anti-collision beacons) on the fuselage, LandingLeft and
LandingRight in the wing leading edges, and Searchlight in the nose of the right tip tank
(the P2V-7 carried its searchlight there).
"""
import json
import math
import sys
from pathlib import Path

import bpy
import bmesh
from mathutils import Matrix, Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_fulton_assets as B  # noqa: E402  (helpers only; it builds nothing on import)
import neptune_weathering as W  # noqa: E402

ARGS = sys.argv[sys.argv.index("--") + 1:]
OUT = Path(ARGS[0]).resolve()
GLB = Path(ARGS[ARGS.index("--glb") + 1]).resolve()
MERGE = Path(ARGS[ARGS.index("--merge") + 1]).resolve() if "--merge" in ARGS else None
REVIEW = Path(ARGS[ARGS.index("--review") + 1]).resolve() if "--review" in ARGS else None

ENGINE_DECIMATE = 0.012
# In the source file's frame (nose -X, span Y, up Z): propeller hubs and the blade plane.
PROP_AXES = ((-8.66, 3.69, -1.72), (-8.66, -3.69, -1.72))
PROP_PLANE_X = (-9.2, -8.33)
PROP_RADIUS = 2.6
# Gear bay openings to skin over, in the source frame: x range, half-width about the bay
# centre line, the opening's edge height along x, and how far the skin sags below the edge
# at mid-width (the nacelle's and fuselage's own curvature there).
MAIN_BAY = {"x": (-6.23, -2.88), "centre": 3.69, "half": 0.54,
            "edge": ((-6.23, -2.49), (-4.92, -2.44), (-4.25, -2.32), (-3.58, -2.15), (-2.88, -2.01)),
            "sag": (0.17, 0.02)}
NOSE_BAY = {"x": (-11.21, -8.75), "centre": 0.0, "half": 0.38, "edge": ((-11.21, -2.77), (-8.75, -2.77)),
            "sag": (0.03, 0.03)}
# The ventral radome's opening in the fuselage halves: (x, half-width, edge height) along it,
# read from the halves' boundary edges, and the belly centre line height at its ends.
RADOME_HOLE = ((-8.6, 0.0, -2.81), (-8.55, 0.27, -2.80), (-8.48, 0.42, -2.78), (-8.33, 0.64, -2.74),
               (-8.19, 0.81, -2.69), (-8.03, 0.96, -2.63), (-7.8, 1.05, -2.58), (-7.3, 1.05, -2.56),
               (-6.88, 0.95, -2.62), (-6.58, 0.81, -2.67), (-6.29, 0.64, -2.71), (-6.04, 0.44, -2.74),
               (-5.98, 0.40, -2.75))
RADOME_KEEL = (-2.81, -2.77)
YOKE_AHEAD = 0.6       # FultonAircraft.NoseClearance
YOKE_BELOW = 0.4       # FultonAircraft.ChinDrop
BELLY_SLAB = 10.0      # FultonAircraft.BellySlabDepth
DROP_HATCH_BEHIND_NOSE = 9.5
SKIN, GLASS, ENGINE = "NeptuneSkin", "NeptuneGlass", "NeptuneEngine"


def bounds(obj):
    ws = [obj.matrix_world @ v.co for v in obj.data.vertices]
    mn = Vector((min(v.x for v in ws), min(v.y for v in ws), min(v.z for v in ws)))
    mx = Vector((max(v.x for v in ws), max(v.y for v in ws), max(v.z for v in ws)))
    return mn, mx


def tris(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def bake_transforms():
    for obj in list(bpy.data.objects):
        if obj.type == "MESH":
            mw = obj.matrix_world.copy()
            obj.parent = None
            obj.data.transform(mw)
            obj.matrix_world = Matrix.Identity(4)
    for obj in list(bpy.data.objects):
        if obj.type != "MESH":
            bpy.data.objects.remove(obj, do_unlink=True)


def material_kind(obj):
    names = {m.name for m in obj.data.materials if m}
    if "DefaultWhite_texture.png" in names:
        return SKIN
    if "transparent" in names:
        return GLASS
    if names == {"DefaultWhite"}:
        return ENGINE
    return None


def separate_loose(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.separate(type="LOOSE")
    bpy.ops.object.mode_set(mode="OBJECT")
    return list(bpy.context.selected_objects)


def bay_panel(name, bay, centre_y, uv, mat, stations=10, across=8):
    """Skin over a gear bay opening: a sagging panel between its two edges, mapped onto one
    texel of the surrounding skin (UV islands of the two nacelle halves differ, so blending
    neighbours' UVs would smear the atlas across the panel)."""
    edge = bay["edge"]

    def edge_z(x):
        for (x0, z0), (x1, z1) in zip(edge, edge[1:]):
            if x0 <= x <= x1:
                return z0 + (z1 - z0) * (x - x0) / (x1 - x0)
        return edge[0][1] if x < edge[0][0] else edge[-1][1]

    x0, x1 = bay["x"]
    bm = bmesh.new()
    layer = bm.loops.layers.uv.new("UVMap")
    grid = []
    for i in range(stations + 1):
        x = x0 + (x1 - x0) * i / stations
        t = 1.0 - i / stations
        sag = bay["sag"][1] + (bay["sag"][0] - bay["sag"][1]) * t
        row = []
        for j in range(across + 1):
            u = -1.0 + 2.0 * j / across
            y = centre_y + u * bay["half"]
            row.append(bm.verts.new((x, y, edge_z(x) - sag * (1.0 - u * u))))
        grid.append(row)
    for i in range(stations):
        for j in range(across):
            face = bm.faces.new((grid[i][j], grid[i][j + 1], grid[i + 1][j + 1], grid[i + 1][j]))
            for loop in face.loops:
                loop[layer].uv = uv
    # Facing down and out of the bay, whichever way the grid was wound.
    bm.normal_update()
    if sum(f.normal.z for f in bm.faces) > 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    assign(obj, mat)
    for poly in mesh.polygons:
        poly.use_smooth = True
    return obj


def radome_panel(uv, mat, across=10):
    """Skin over the radome's opening: stations along the outline, each a belly arc from one edge
    to the other through the keel line, on one texel of the surrounding skin."""
    bm = bmesh.new()
    layer = bm.loops.layers.uv.new("UVMap")
    x0, x1 = RADOME_HOLE[0][0], RADOME_HOLE[-1][0]
    rows = []
    for x, half, edge_z in RADOME_HOLE:
        t = (x - x0) / (x1 - x0)
        keel = RADOME_KEEL[0] + (RADOME_KEEL[1] - RADOME_KEEL[0]) * t - 0.03 * math.sin(math.pi * t)
        row = []
        for j in range(across + 1):
            u = -1.0 + 2.0 * j / across
            row.append(bm.verts.new((x, u * half, keel + (edge_z - keel) * u * u)))
        rows.append(row)
    for i in range(len(rows) - 1):
        for j in range(across):
            quad = (rows[i][j], rows[i][j + 1], rows[i + 1][j + 1], rows[i + 1][j])
            if (quad[0].co - quad[1].co).length < 1e-6:
                quad = (rows[i][j], rows[i + 1][j + 1], rows[i + 1][j])  # the pointed front end
            face = bm.faces.new(quad)
            for loop in face.loops:
                loop[layer].uv = uv
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.normal_update()
    if sum(f.normal.z for f in bm.faces) > 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new("RadomePanel")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("RadomePanel", mesh)
    bpy.context.scene.collection.objects.link(obj)
    assign(obj, mat)
    for poly in mesh.polygons:
        poly.use_smooth = True
    return obj


def skin_uv_index(objs):
    from mathutils.kdtree import KDTree
    loops = []
    for obj in objs:
        uv = obj.data.uv_layers.active.data
        for poly in obj.data.polygons:
            for li in poly.loop_indices:
                loops.append((obj.data.vertices[obj.data.loops[li].vertex_index].co.copy(), tuple(uv[li].uv)))
    tree = KDTree(len(loops))
    for i, (co, _) in enumerate(loops):
        tree.insert(co, i)
    tree.balance()
    return tree, [uv for _, uv in loops]


def classify_and_trim(parts):
    """Returns (body parts, prop parts by side); removes gear, radome and stray gear bits."""
    body, props = [], {1: [], -1: []}
    removed = closed = 0
    for obj in parts:
        mn, mx = bounds(obj)
        c, s = (mn + mx) / 2, mx - mn
        side = 1 if c.y > 0 else -1
        ay = abs(c.y)
        # Propellers: blades, hub and spinner in the propeller plane around each engine axis.
        axis = PROP_AXES[0 if side > 0 else 1]
        radial = math.hypot(c.y - axis[1], c.z - axis[2])
        if PROP_PLANE_X[0] <= c.x <= PROP_PLANE_X[1] and radial < PROP_RADIUS and ay > 1.2:
            props[side].append(obj)
            continue
        # Ventral radome under the forward fuselage.
        if -8.7 < c.x < -5.8 and ay < 1.5 and mn.z < -3.5:
            bpy.data.objects.remove(obj, do_unlink=True)
            removed += 1
            continue
        # Nose gear and main gear (wheels, legs, braces and the open doors) go; the bays are skinned over.
        if (-11.4 < c.x < -8.6 and ay < 0.55 and c.z < -2.6) or (-6.4 < c.x < -2.2 and 2.9 < ay < 4.6 and c.z < -2.2):
            bpy.data.objects.remove(obj, do_unlink=True)
            removed += 1
            continue
        body.append(obj)
    print(f"NEPTUNE_TRIM removed={removed} prop_parts={len(props[1])}+{len(props[-1])}")
    return body, props


def join_all(objs, name):
    obj = B.join(objs, name)
    return obj


def make_materials(skin_image):
    mats = {}
    for name in (SKIN, GLASS, ENGINE):
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        mats[name] = mat
    bsdf = mats[SKIN].node_tree.nodes["Principled BSDF"]
    tex = mats[SKIN].node_tree.nodes.new("ShaderNodeTexImage")
    tex.image = skin_image
    mats[SKIN].node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.55
    bsdf.inputs["Metallic"].default_value = 0.15
    g = mats[GLASS].node_tree.nodes["Principled BSDF"]
    g.inputs["Base Color"].default_value = GLASS_TINT
    g.inputs["Roughness"].default_value = 0.08
    e = mats[ENGINE].node_tree.nodes["Principled BSDF"]
    e.inputs["Base Color"].default_value = ENGINE_TINT
    e.inputs["Roughness"].default_value = 0.5
    e.inputs["Metallic"].default_value = 0.6
    return mats


GLASS_TINT = (0.07, 0.09, 0.11, 1.0)
ENGINE_TINT = (0.2, 0.2, 0.19, 1.0)


def assign(obj, mat):
    obj.data.materials.clear()
    obj.data.materials.append(mat)


def skin_image():
    mat = bpy.data.materials.get("DefaultWhite_texture.png")
    for node in mat.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image is not None:
            return node.image
    raise RuntimeError("texture.png image not found in the source material")


def anchor_points(body, props):
    """Anchors in the model's final frame (nose +Y, up +Z)."""
    pts = [body.matrix_world @ v.co for v in body.data.vertices]
    nose_y = max(p.y for p in pts)
    tail_y = min(p.y for p in pts)
    fuselage = [p for p in pts if abs(p.x) < 1.2]
    belly_fwd = min(p.z for p in fuselage if p.y >= nose_y - BELLY_SLAB)
    nose_slab = [p for p in pts if p.y >= nose_y - 2.5]
    nose_x = (min(p.x for p in nose_slab) + max(p.x for p in nose_slab)) / 2
    left = min(pts, key=lambda p: p.x)
    right = max(pts, key=lambda p: p.x)
    wing_left = Vector((left.x, sum(p.y for p in pts if p.x < left.x + 0.6) / max(1, len([p for p in pts if p.x < left.x + 0.6])), left.z))
    wing_right = Vector((right.x, sum(p.y for p in pts if p.x > right.x - 0.6) / max(1, len([p for p in pts if p.x > right.x - 0.6])), right.z))
    hatch_y = nose_y - DROP_HATCH_BEHIND_NOSE
    from mathutils.bvhtree import BVHTree
    tree = BVHTree.FromObject(body, bpy.context.evaluated_depsgraph_get())
    # From below: the wing centre section crosses the fuselage here, so a ray from inside would stop on it.
    hit, _, _, _ = tree.ray_cast(Vector((0.0, hatch_y, -12.0)), Vector((0.0, 0.0, 1.0)), 12.0)
    hatch_z = hit.z if hit is not None else min(p.z for p in fuselage if abs(p.y - hatch_y) < 2.0)
    out = {
        "CatchPoint": Vector((nose_x, nose_y + YOKE_AHEAD, belly_fwd - YOKE_BELOW)),
        "WingLeft": wing_left,
        "WingRight": wing_right,
        "Tail": Vector((0.0, tail_y, 0.0)),
        "DropHatch": Vector((0.0, hatch_y, hatch_z)),
    }
    out.update(light_points(pts, fuselage, tree))
    for name, obj in props.items():
        out[name] = obj.location.copy()
    return out


def light_points(pts, fuselage, tree):
    """Light positions measured on the airframe (final frame: nose +Y, up +Z), each a few
    centimetres proud of the skin."""
    out = {}
    for side, nav, strobe in ((-1, "NavLeft", "StrobeLeft"), (1, "NavRight", "StrobeRight")):
        tank = [p for p in pts if side * p.x > 14.0]
        outer = max(tank, key=lambda p: side * p.x)
        out[nav] = outer + Vector((side * 0.04, 0.25, 0.0))
        rear = min(tank, key=lambda p: p.y)
        out[strobe] = rear + Vector((0.0, -0.05, 0.0))
        if side > 0:
            out["Searchlight"] = max(tank, key=lambda p: p.y) + Vector((0.0, 0.05, 0.0))
        # Landing light in the leading edge between the nacelle and the jet pod.
        span = [p for p in pts if abs(p.x - side * 6.0) < 0.12 and -1.2 < p.z < 0.6]
        lead = max(span, key=lambda p: p.y)
        out[f"Landing{'Left' if side < 0 else 'Right'}"] = lead + Vector((0.0, 0.03, 0.0))
    tail = min(pts, key=lambda p: p.y)
    out["TailLight"] = tail + Vector((0.0, -0.04, 0.0))
    # Fuselage skin on the centre line, found by casting down from above and up from below.
    hit, _, _, _ = tree.ray_cast(Vector((0.0, -2.0, 12.0)), Vector((0.0, 0.0, -1.0)), 24.0)
    out["BeaconTop"] = hit + Vector((0.0, 0.0, 0.06))
    hit, _, _, _ = tree.ray_cast(Vector((0.0, 0.5, -12.0)), Vector((0.0, 0.0, 1.0)), 24.0)
    out["BeaconBottom"] = hit + Vector((0.0, 0.0, -0.06))
    return out


def weather(body, props, image, out_dir):
    """Bakes the data maps in the source UV layout and writes the weathered texture set
    (neptune_weathering.py); returns the payload material entry for the skin."""
    import numpy as np
    maps_path = W.bake_data_maps([body] + list(props.values()), SKIN, out_dir / "work" / "neptune_maps.npz",
                                 masks={"props": list(props.values())})
    maps = dict(np.load(maps_path))
    w, h = image.size
    src = np.empty(w * h * 4, np.float32)
    image.pixels.foreach_get(src)
    src = np.flipud(src.reshape(h, w, 4))[..., :3]  # top-down, sRGB-encoded as stored
    albedo, mask, normal, _ = W.composite(maps, src)

    def save(path, arr, kind):
        data = np.flipud(np.clip(arr, 0.0, 1.0))
        rgba = np.ones(data.shape[:2] + (4,), np.float32)
        rgba[..., :data.shape[2]] = data
        fmt = "JPEG" if kind == "jpg" else "PNG"
        # Already in the stored encoding: write the values as they are (no colour conversion).
        B.write_image(path.stem, rgba, path, fmt, colour=False, alpha=(kind == "png_rgba"))
        return path

    names = W.write_set(out_dir / "textures", albedo, mask, normal, save)
    return {"texture": names["texture"], "normal": names["normal"], "metallicGloss": names["metallicGloss"],
            "tint": [1.0, 1.0, 1.0, 1.0], "smoothness": round(float(mask[..., 3].mean()), 3),
            "metallic": round(float(mask[..., 0].mean()), 3)}


def use_weathered_set(source_image, skin_entry):
    """Swaps the skin material's packed source image for the weathered albedo, normal and mask."""
    textures = OUT / "textures"
    albedo = bpy.data.images.load(str(textures / skin_entry["texture"]))
    normal = bpy.data.images.load(str(textures / skin_entry["normal"]))
    mask = bpy.data.images.load(str(textures / skin_entry["metallicGloss"]))
    for img in (normal, mask):
        img.colorspace_settings.name = "Non-Color"
    mask.alpha_mode = "CHANNEL_PACKED"
    for mat in bpy.data.materials:
        if not mat.node_tree:
            continue
        nodes, links = mat.node_tree.nodes, mat.node_tree.links
        texs = [n for n in nodes if n.type == "TEX_IMAGE" and n.image == source_image]
        if not texs:
            continue
        for tex in texs:
            tex.image = albedo
        bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
        n_tex = nodes.new("ShaderNodeTexImage")
        n_tex.image = normal
        n_map = nodes.new("ShaderNodeNormalMap")
        links.new(n_tex.outputs["Color"], n_map.inputs["Color"])
        links.new(n_map.outputs["Normal"], bsdf.inputs["Normal"])
        m_tex = nodes.new("ShaderNodeTexImage")
        m_tex.image = mask
        split = nodes.new("ShaderNodeSeparateColor")
        links.new(m_tex.outputs["Color"], split.inputs["Color"])
        links.new(split.outputs["Red"], bsdf.inputs["Metallic"])
        rough = nodes.new("ShaderNodeMath")
        rough.operation = "SUBTRACT"
        rough.inputs[0].default_value = 1.0
        links.new(m_tex.outputs["Alpha"], rough.inputs[1])
        links.new(rough.outputs["Value"], bsdf.inputs["Roughness"])
        nodes.active = texs[0]
    if source_image.users == 0:
        bpy.data.images.remove(source_image)


def review(col_objects, out_dir, anchors):
    out_dir.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "TEXTURE"
    scene.display.shading.show_cavity = True
    scene.render.resolution_x, scene.render.resolution_y = 1280, 720
    for name, p in anchors.items():
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.15, location=p)
        bpy.context.active_object.name = f"REVIEW_{name}"
    cam = bpy.data.objects.new("ReviewCam", bpy.data.cameras.new("ReviewCam"))
    scene.collection.objects.link(cam)
    scene.camera = cam
    views = {
        "q3": ((22.0, 28.0, 8.0), (0.0, 1.0, -1.0), 40),
        "below": ((10.0, 14.0, -16.0), (0.0, 2.0, -2.0), 35),
        "maingear": ((11.0, 2.0, -6.0), (3.8, 4.0, -2.6), 40),
        "nose": ((4.5, 17.5, -4.2), (0.0, 12.0, -2.4), 40),
        "side": ((40.0, 0.0, -1.0), (0.0, 0.0, -1.0), 50),
    }
    for name, (loc, tgt, lens) in views.items():
        cam.location = loc
        cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
        cam.data.lens = lens
        scene.render.filepath = str(out_dir / f"neptune_{name}.png")
        bpy.ops.render.render(write_still=True)
    for obj in list(bpy.data.objects):
        if obj.name.startswith("REVIEW_") or obj.name == "ReviewCam":
            bpy.data.objects.remove(obj, do_unlink=True)


def main():
    for sub in ("blend", "fbx", "runtime", "textures"):
        (OUT / sub).mkdir(parents=True, exist_ok=True)
    B.reset_scene()
    bpy.ops.import_scene.gltf(filepath=str(GLB))
    bake_transforms()
    image = skin_image()
    mats = make_materials(image)
    keep = {SKIN: [], GLASS: [], ENGINE: []}
    before = sum(tris(o) for o in bpy.data.objects if o.type == "MESH")
    for obj in list(bpy.data.objects):
        kind = material_kind(obj)
        if kind is None:
            bpy.data.objects.remove(obj, do_unlink=True)  # cockpit interior, instruments, seats, yokes
        else:
            keep[kind].append(obj)
    for obj in keep[ENGINE]:
        mod = obj.modifiers.new("Decimate", "DECIMATE")
        mod.ratio = ENGINE_DECIMATE
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_apply(modifier=mod.name)
        assign(obj, mats[ENGINE])
    loose = []
    for kind in (SKIN, GLASS):
        for obj in keep[kind]:
            assign(obj, mats[kind])
            loose.extend(separate_loose(obj))
    body_parts, prop_parts = classify_and_trim(loose)
    # Skin colour beside each bay: the large outer-skin parts only (nacelle halves, fuselage halves).
    tree, uvs = skin_uv_index([o for o in body_parts if o.data.materials and o.data.materials[0] == mats[SKIN]
                               and len(o.data.polygons) >= 300])
    panels = [bay_panel("NoseBayPanel", NOSE_BAY, NOSE_BAY["centre"],
                        uvs[tree.find(Vector((-8.4, 0.35, -2.8)))[1]], mats[SKIN])]
    for side in (1, -1):
        panels.append(bay_panel(f"MainBayPanel{side}", MAIN_BAY, side * MAIN_BAY["centre"],
                                uvs[tree.find(Vector((-7.2, side * 3.4, -2.8)))[1]], mats[SKIN]))
    panels.append(radome_panel(uvs[tree.find(Vector((-5.6, 0.5, -2.76)))[1]], mats[SKIN]))
    body = join_all(body_parts + panels + keep[ENGINE], "NeptuneBody")
    props = {}
    for side, name in ((1, "PropRight"), (-1, "PropLeft")):
        # The source's +Y wing becomes +X (the right wing) once the nose points +Y.
        obj = join_all(prop_parts[side], f"PART_{name}")
        hub = Vector(PROP_AXES[0 if side > 0 else 1])
        obj.data.transform(Matrix.Translation(-hub))
        obj.matrix_world = Matrix.Translation(hub)
        props[name] = obj
    # Nose to +Y: turn -90 degrees about Z.
    turn = Matrix.Rotation(-math.pi / 2, 4, "Z")
    body.data.transform(turn)
    body.data.update()
    for obj in props.values():
        obj.data.transform(turn)
        obj.matrix_world = Matrix.Translation(turn @ obj.matrix_world.translation)
    bpy.context.view_layer.update()
    col = B.collection("FultonNeptune")
    for obj in [body] + list(props.values()):
        for c in list(obj.users_collection):
            c.objects.unlink(obj)
        col.objects.link(obj)
    anchors = anchor_points(body, props)
    for name, p in anchors.items():
        B.anchor(name, tuple(p), col)
    bpy.context.view_layer.update()
    after = sum(tris(o) for o in col.objects if o.type == "MESH")
    print(f"NEPTUNE_TRIANGLES before={before} after={after}")
    if REVIEW:
        review(list(col.objects), REVIEW, anchors)

    skin_entry = weather(body, props, image, OUT)
    tex_name = skin_entry["texture"]
    # The .blend and FBX carry the weathered set. The GLB's own image is packed into the scene, so
    # repointing it would keep the old pixels: the skin material gets the new files as new images,
    # with the normal map and the metallic/smoothness mask wired as the runtime uses them.
    use_weathered_set(image, skin_entry)
    B.save_blend(OUT / "blend" / "Fulton_Neptune.blend")
    B.export_fbx(col, OUT / "fbx" / "Fulton_Neptune.fbx")
    asset = B.export_asset("Neptune", col)
    payload = {"schema": B.PAYLOAD_SCHEMA, "root": "TSC_FULTON_PROPS", "generator": f"Blender {bpy.app.version_string}",
               "materials": {
                   SKIN: skin_entry,
                   GLASS: {"texture": None, "normal": None, "metallicGloss": None, "tint": list(GLASS_TINT),
                           "smoothness": 0.92, "metallic": 0.0},
                   ENGINE: {"texture": None, "normal": None, "metallicGloss": None, "tint": list(ENGINE_TINT),
                            "smoothness": 0.45, "metallic": 0.6},
               },
               "assets": {"Neptune": asset}}
    out = OUT / "runtime" / "fulton_props.Neptune.json"
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, separators=(",", ":"))
    summary = {"triangles": asset["triangles"], "parts": [p["name"] for p in asset["parts"]],
               "anchors": {k: v["position"] for k, v in asset["anchors"].items()},
               "vertices": sum(p["mesh"]["vertexCount"] for p in asset["parts"])}
    print("NEPTUNE_DONE", json.dumps(summary))
    if MERGE:
        full = json.loads(MERGE.read_text(encoding="utf-8"))
        full["materials"].update(payload["materials"])
        full["assets"]["Neptune"] = asset
        with open(MERGE, "w", encoding="utf-8") as fh:
            json.dump(full, fh, separators=(",", ":"))
        print("NEPTUNE_MERGED", MERGE)


main()
