"""Fast review renders (Workbench) for iteration between Blender Agent Studio evidence passes.

    blender -b <asset.blend> --python review_render.py -- <out.png> [--wire] [--xray] [--size 320]

Renders front, side (right), three-quarter and top views of every mesh in the
file, marks ANCHOR_* empties with bright spheres, and writes one labelled sheet.
"""
import math
import sys

import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:]
out_path = args[0]
wire = "--wire" in args
xray = "--xray" in args
size = int(args[args.index("--size") + 1]) if "--size" in args else 320

scene = bpy.context.scene
meshes = [o for o in scene.objects if o.type == "MESH"]
lo = Vector((min(v[i] for o in meshes for v in (o.matrix_world @ Vector(c) for c in o.bound_box)) for i in range(3)))
hi = Vector((max(v[i] for o in meshes for v in (o.matrix_world @ Vector(c) for c in o.bound_box)) for i in range(3)))
center, extent = (lo + hi) / 2, max((hi - lo).length, 0.1)

# Anchor markers.
marker_mat = bpy.data.materials.new("AnchorMarker")
marker_mat.diffuse_color = (1.0, 0.1, 0.6, 1.0)
for o in list(scene.objects):
    if o.type == "EMPTY" and o.name.startswith("ANCHOR_"):
        bpy.ops.mesh.primitive_uv_sphere_add(radius=extent * 0.012, location=o.matrix_world.translation)
        bpy.context.active_object.data.materials.append(marker_mat)

scene.render.engine = "BLENDER_WORKBENCH"
shading = scene.display.shading
shading.light = "STUDIO"
shading.color_type = "TEXTURE"
shading.show_xray = xray
shading.xray_alpha = 0.35
shading.show_cavity = True
shading.cavity_type = "BOTH"
shading.show_object_outline = True
scene.render.resolution_x = scene.render.resolution_y = size
scene.render.film_transparent = False
scene.world = scene.world or bpy.data.worlds.new("World")
scene.world.color = (0.18, 0.19, 0.2)
if wire:
    for o in meshes:
        mod = o.modifiers.new("ReviewWire", "WIREFRAME")
        mod.thickness = extent * 0.002
        mod.use_replace = False

cam_data = bpy.data.cameras.new("ReviewCam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = extent * 1.1
cam = bpy.data.objects.new("ReviewCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

views = {
    "front (+Y faces camera)": Vector((0, 1, 0)),
    "side (+X)": Vector((1, 0, 0)),
    "three-quarter": Vector((1, 1, 0.6)).normalized(),
    "top": Vector((0, 0.001, 1)),
}
paths = []
for i, (label, direction) in enumerate(views.items()):
    cam.location = center + direction * extent * 3
    cam.rotation_euler = (center - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = f"{out_path}.view{i}.png"
    bpy.ops.render.render(write_still=True)
    paths.append((label, scene.render.filepath))

try:
    from PIL import Image, ImageDraw
except ImportError:  # Blender's Python has no Pillow; the caller composes the sheet.
    print("REVIEW_VIEWS", ";".join(p for _, p in paths))
else:
    sheet = Image.new("RGB", (size * len(paths), size + 22), (20, 20, 20))
    for i, (label, p) in enumerate(paths):
        sheet.paste(Image.open(p).convert("RGB"), (i * size, 22))
        ImageDraw.Draw(sheet).text((i * size + 6, 4), label, fill=(230, 230, 230))
    sheet.save(out_path)
    print("REVIEW_SHEET", out_path)
