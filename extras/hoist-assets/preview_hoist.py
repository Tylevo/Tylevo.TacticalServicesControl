"""Textured review renders of a baked hoist prop (Cycles, outdoor light).

    blender -b <work>/blend/Hoist_<Asset>.blend --python preview_hoist.py -- <out.png> [--size 480] [--samples 48]
    (bpy module: python blender_run.py preview_hoist.py -- <out.png> --blend <work>/blend/Hoist_<Asset>.blend)

Opens the scene with the baked atlas material (as the game shows it: albedo, normal and the
metallic-gloss mask), lights it with a sky and a low sun, and writes one sheet of four views:
front, three-quarter from above, side and three-quarter from below.
"""
import math
import sys

import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
out_path = args[0]
size = int(args[args.index("--size") + 1]) if "--size" in args else 480
samples = int(args[args.index("--samples") + 1]) if "--samples" in args else 48
if "--blend" in args:
    bpy.ops.wm.open_mainfile(filepath=args[args.index("--blend") + 1])

scene = bpy.context.scene
for obj in list(scene.objects):
    if obj.type == "EMPTY" and obj.name.startswith("DECAL_"):
        bpy.data.objects.remove(obj, do_unlink=True)
meshes = [o for o in scene.objects if o.type == "MESH"]
pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
lo = Vector([min(v[i] for v in pts) for i in range(3)])
hi = Vector([max(v[i] for v in pts) for i in range(3)])
centre, extent = (lo + hi) / 2, max((hi - lo).length, 0.05)

world = bpy.data.worlds.new("PreviewSky")
world.use_nodes = True
nodes, links = world.node_tree.nodes, world.node_tree.links
nodes.clear()
sky = nodes.new("ShaderNodeTexSky")
sky.sky_type = "NISHITA"
sky.sun_elevation = math.radians(18)
sky.sun_rotation = math.radians(135)
sky.air_density = 2.0
sky.dust_density = 3.0
bg = nodes.new("ShaderNodeBackground")
bg.inputs["Strength"].default_value = 0.35
out = nodes.new("ShaderNodeOutputWorld")
links.new(sky.outputs["Color"], bg.inputs["Color"])
links.new(bg.outputs["Background"], out.inputs["Surface"])
scene.world = world

sun_data = bpy.data.lights.new("Sun", "SUN")
sun_data.energy = 3.2
sun_data.angle = math.radians(2.0)
sun = bpy.data.objects.new("Sun", sun_data)
sun.rotation_euler = (math.radians(62), 0.0, math.radians(135))
scene.collection.objects.link(sun)

# A ground plane well below, for bounce light and a horizon (snow-grey, rough).
bpy.ops.mesh.primitive_plane_add(size=extent * 60, location=(centre.x, centre.y, lo.z - extent * 0.8))
ground = bpy.context.active_object
gmat = bpy.data.materials.new("Ground")
gmat.use_nodes = True
gmat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.42, 0.43, 0.44, 1)
gmat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.95
ground.data.materials.append(gmat)

cam_data = bpy.data.cameras.new("Cam")
cam_data.lens = 70
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = samples
scene.cycles.use_denoising = True
scene.view_settings.view_transform = "AgX" if "AgX" in [i.identifier for i in scene.view_settings.bl_rna.properties["view_transform"].enum_items] else "Filmic"
scene.view_settings.look = "None"
scene.render.resolution_x = size
scene.render.resolution_y = size
scene.render.film_transparent = False

views = [Vector((0.0, 1.0, 0.15)), Vector((0.8, 0.7, 0.55)), Vector((1.0, 0.0, 0.1)), Vector((-0.7, 0.8, -0.45))]
tiles = []
for i, direction in enumerate(views):
    d = direction.normalized()
    cam.location = centre + d * extent * 2.0
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = f"{out_path}.view{i}.png"
    bpy.ops.render.render(write_still=True)
    tiles.append(scene.render.filepath)

try:
    from PIL import Image
    ims = [Image.open(p) for p in tiles]
    sheet = Image.new("RGB", (size * 2, size * 2))
    for i, im in enumerate(ims):
        sheet.paste(im.convert("RGB"), ((i % 2) * size, (i // 2) * size))
    sheet.save(out_path)
    print("PREVIEW_OK", out_path)
except ImportError:
    print("PREVIEW_VIEWS", ";".join(tiles))
