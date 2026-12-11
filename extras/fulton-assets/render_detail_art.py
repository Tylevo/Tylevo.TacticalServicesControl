"""Renders the Pilot Services detail artwork (2000x500, transparent) for Fulton.

    blender -b --factory-startup --python render_detail_art.py -- <blend_dir> <out.png> [samples]

Composition: the lift balloon flying at the left, the pickup line running down
to the deployed kit at the right, matching the side-on framing of the other
detail renders (uh60-detail.png, a10-detail.png).
"""
import math
import sys
from pathlib import Path

import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:]
blend_dir, out_path = Path(args[0]), args[1]
samples = int(args[2]) if len(args) > 2 else 48

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


def append_collection(asset):
    path = blend_dir / f"Fulton_{asset}.blend"
    with bpy.data.libraries.load(str(path), link=False) as (src, dst):
        dst.collections = [c for c in src.collections if c == f"Fulton{asset}"]
    col = dst.collections[0]
    scene.collection.children.link(col)
    return col


def place(col, location, rotation_z=0.0, scale=1.0):
    pivot = bpy.data.objects.new(f"{col.name}_Pivot", None)
    scene.collection.objects.link(pivot)
    for obj in col.objects:
        if obj.parent is None:
            obj.parent = pivot
    pivot.location = location
    pivot.rotation_euler = (0, 0, rotation_z)
    pivot.scale = (scale, scale, scale)
    bpy.context.view_layer.update()
    return pivot


def anchor_world(col, name):
    return col.objects[f"ANCHOR_{name}"].matrix_world.translation.copy()


balloon = append_collection("Balloon")
kit = append_collection("Kit")
place(balloon, (-4.3, 0.0, 1.0), math.radians(-90.0), 0.42)
place(kit, (4.1, 0.0, -1.55), math.radians(-28.0), 1.8)

# The marker flags hang from the line at runtime; at rest under the ring they read as stray red marks here.
for obj in balloon.objects:
    if obj.name.startswith("PART_Flag"):
        obj.hide_render = True

# Render-only smoothing of the envelope silhouette (the runtime mesh is unchanged).
for obj in balloon.objects:
    if obj.type == "MESH" and obj.name in ("BalloonEnvelope", "BalloonNoseCap"):
        mod = obj.modifiers.new("ArtSmooth", "SUBSURF")
        mod.levels = mod.render_levels = 2

# Pickup line as a bevelled curve with a gentle sag between ring and reel.
a = anchor_world(balloon, "LineAttach")
b = anchor_world(kit, "LineOrigin")
curve = bpy.data.curves.new("PickupLine", "CURVE")
curve.dimensions = "3D"
curve.bevel_depth = 0.012
spline = curve.splines.new("BEZIER")
spline.bezier_points.add(1)
for p, co in zip(spline.bezier_points, (a, b)):
    p.co = co
    p.handle_left_type = p.handle_right_type = "AUTO"
mid = (a + b) / 2 + Vector((0, 0, -0.35))
spline.bezier_points[0].handle_right = a + (mid - a) * 0.6
spline.bezier_points[1].handle_left = b + (mid - b) * 0.6
line_obj = bpy.data.objects.new("PickupLine", curve)
line_mat = bpy.data.materials.get("Line") or bpy.data.materials.new("Line")
line_obj.data.materials.append(line_mat)
scene.collection.objects.link(line_obj)

# Camera: side-on orthographic band like the other detail renders.
cam_data = bpy.data.cameras.new("DetailCam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = 14.0
cam = bpy.data.objects.new("DetailCam", cam_data)
scene.collection.objects.link(cam)
cam.location = (0.0, -20.0, 1.4)
cam.rotation_euler = (math.radians(86.0), 0.0, 0.0)
scene.camera = cam

# Studio lighting: warm key, cool rim, soft fill.
for name, loc, energy, color in (
        ("Key", (-4, -8, 8), 1800.0, (1.0, 0.95, 0.88)),
        ("Rim", (6, 6, 5), 1400.0, (0.8, 0.88, 1.0)),
        ("Fill", (2, -10, -2), 500.0, (1.0, 1.0, 1.0))):
    light = bpy.data.lights.new(name, "AREA")
    light.energy = energy
    light.size = 6.0
    light.color = color
    obj = bpy.data.objects.new(name, light)
    obj.location = loc
    obj.rotation_euler = (Vector((0.4, 0, 0.6)) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    scene.collection.objects.link(obj)

world = bpy.data.worlds.new("World")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.05, 0.05, 0.05, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.6
scene.world = world

scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = samples
scene.cycles.use_denoising = True
scene.render.film_transparent = True
scene.render.resolution_x, scene.render.resolution_y = 2000, 500
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.view_settings.view_transform = "AgX"
scene.render.filepath = out_path
bpy.ops.render.render(write_still=True)
print("DETAIL_ART_OK", out_path)
