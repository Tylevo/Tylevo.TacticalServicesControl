"""Renders the Fulton kit's inventory icon from the shipped runtime payload, the way EFT draws
item icons: the item alone on a transparent background, lit from the upper left, seen from a
little above, filling its cells (the kit is 4 x 2 cells: 253 x 127 px at scale 1).

    blender -b --factory-startup --python render_kit_icon.py -- <fulton_props.json> <textures_dir> <out.png>
            [--scale 4] [--yaw -16] [--pitch 18] [--roll 90] [--spin 90] [--samples 96]

The PNG is <scale> times EFT's size (1012 x 508 by default); FultonKitIcon resamples it to the
exact size EFT asks for. The kit is built from the payload as FultonPropLibrary builds it (closed
lid), with its baked textures and its four clips, one on each side (round 22). Round 20's
canister lies on its side to fill the 4 x 2 cells: turned --spin degrees about its axis (its stencil
toward the viewer), laid down --roll degrees, then turned --yaw degrees.
"""
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Euler, Matrix, Quaternion, Vector

args = sys.argv[sys.argv.index("--") + 1:]
payload = json.load(open(args[0]))
textures = Path(args[1])
out = Path(args[2])


def option(name, default):
    return args[args.index(name) + 1] if name in args else default


SCALE = int(option("--scale", "4"))
YAW = float(option("--yaw", "-16"))
ROLL = float(option("--roll", "90"))
SPIN = float(option("--spin", "90"))
PITCH = float(option("--pitch", "18"))
SAMPLES = int(option("--samples", "96"))
CELLS = (4, 2)
WIDTH, HEIGHT = (SCALE * (CELLS[0] * 63 + 1), SCALE * (CELLS[1] * 63 + 1))
# EFT leaves a little room round the model inside its cells.
MARGIN = 0.94


def u2b(v):
    return Vector((v[0], v[2], v[1]))


def uq2b(q):
    x, y, z, w = q
    return Quaternion((w, -x, -z, -y))


def material(name):
    spec = payload["materials"][name]
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 1.0 - spec["smoothness"]
    bsdf.inputs["Metallic"].default_value = spec["metallic"]
    if spec["texture"] and (textures / spec["texture"]).exists():
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(str(textures / spec["texture"]), check_existing=True)
        mix = nodes.new("ShaderNodeMixRGB")
        mix.blend_type = "MULTIPLY"
        mix.inputs["Fac"].default_value = 1.0
        links.new(tex.outputs["Color"], mix.inputs["Color1"])
        mix.inputs["Color2"].default_value = spec["tint"]
        links.new(mix.outputs["Color"], bsdf.inputs["Base Color"])
    else:
        bsdf.inputs["Base Color"].default_value = spec["tint"]
    if spec.get("normal") and (textures / spec["normal"]).exists():
        ntex = nodes.new("ShaderNodeTexImage")
        ntex.image = bpy.data.images.load(str(textures / spec["normal"]), check_existing=True)
        ntex.image.colorspace_settings.name = "Non-Color"
        nmap = nodes.new("ShaderNodeNormalMap")
        links.new(ntex.outputs["Color"], nmap.inputs["Color"])
        links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    if spec.get("metallicGloss") and (textures / spec["metallicGloss"]).exists():
        mtex = nodes.new("ShaderNodeTexImage")
        mtex.image = bpy.data.images.load(str(textures / spec["metallicGloss"]), check_existing=True)
        mtex.image.colorspace_settings.name = "Non-Color"
        sep = nodes.new("ShaderNodeSeparateColor")
        links.new(mtex.outputs["Color"], sep.inputs["Color"])
        links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
        inv = nodes.new("ShaderNodeMath")
        inv.operation = "SUBTRACT"
        inv.inputs[0].default_value = 1.0
        links.new(mtex.outputs["Alpha"], inv.inputs[1])
        links.new(inv.outputs[0], bsdf.inputs["Roughness"])
    mat.use_backface_culling = True
    return mat


def build(asset_name):
    asset = payload["assets"][asset_name]
    root = bpy.data.objects.new(f"{asset_name}_root", None)
    bpy.context.scene.collection.objects.link(root)
    objects = []
    for part in asset["parts"]:
        m = part["mesh"]
        p, n, uv, idx = m["positions"], m["normals"], m["uv"], m["indices"]
        mesh = bpy.data.meshes.new(part["name"])
        verts = [u2b(p[i:i + 3]) for i in range(0, len(p), 3)]
        faces = [(idx[k], idx[k + 2], idx[k + 1]) for k in range(0, len(idx), 3)]
        mesh.from_pydata([tuple(v) for v in verts], [], faces)
        mesh.update()
        layer = mesh.uv_layers.new(name="UV")
        for poly in mesh.polygons:
            for li in poly.loop_indices:
                vi = mesh.loops[li].vertex_index
                layer.data[li].uv = (uv[2 * vi], uv[2 * vi + 1])
        normals = [u2b(n[i:i + 3]).normalized() for i in range(0, len(n), 3)]
        mesh.normals_split_custom_set_from_vertices(normals)
        for sub in m["submeshes"]:
            mesh.materials.append(material(sub["material"]))
        for fi, poly in enumerate(mesh.polygons):
            poly.use_smooth = True
            first = fi * 3
            for si, sub in enumerate(m["submeshes"]):
                if sub["offset"] <= first < sub["offset"] + sub["count"]:
                    poly.material_index = si
                    break
        obj = bpy.data.objects.new(f"{asset_name}_{part['name']}", mesh)
        bpy.context.scene.collection.objects.link(obj)
        obj.parent = root
        obj.location = u2b(part["position"])
        obj.rotation_mode = "QUATERNION"
        obj.rotation_quaternion = uq2b(part["rotation"])
        objects.append(obj)
    bpy.context.view_layer.update()
    return root, objects


bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True
scene.render.film_transparent = True
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.render.resolution_x, scene.render.resolution_y = WIDTH, HEIGHT
scene.view_settings.view_transform = "Standard"
scene.view_settings.look = "Medium High Contrast"
world = bpy.data.worlds.new("Studio")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.55, 0.56, 0.58, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.9
scene.world = world

# Key light from the upper left and behind the viewer, a soft fill from the right, a rim from behind.
for name, energy, rotation, size in (("Key", 3.2, (50, 0, -35), 25), ("Fill", 1.0, (60, 0, 70), 45), ("Rim", 1.6, (-55, 0, 170), 20)):
    light = bpy.data.lights.new(name, "SUN")
    light.energy = energy
    light.angle = math.radians(size)
    obj = bpy.data.objects.new(name, light)
    obj.rotation_euler = Euler([math.radians(a) for a in rotation])
    scene.collection.objects.link(obj)

root, parts = build("Kit")
root.matrix_world = (Matrix.Rotation(math.radians(YAW), 4, "Z") @ Matrix.Rotation(math.radians(ROLL), 4, "Y") @
                     Matrix.Rotation(math.radians(SPIN), 4, "Z"))
bpy.context.view_layer.update()

cam_data = bpy.data.cameras.new("Icon")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("Icon", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
direction = Vector((0.0, -math.cos(math.radians(PITCH)), math.sin(math.radians(PITCH))))
points = [o.matrix_world @ Vector(c) for o in parts for c in o.bound_box]
centre = sum(points, Vector()) / len(points)
cam.location = centre + direction * 10.0
cam.rotation_euler = (-direction).to_track_quat("-Z", "Y").to_euler()
bpy.context.view_layer.update()
# Fit the projected model into the cells, as EFT's IconCreator centres by bounds.
inv = cam.matrix_world.inverted()
local = [inv @ p for p in points]
xs = [p.x for p in local]
ys = [p.y for p in local]
w, h = max(xs) - min(xs), max(ys) - min(ys)
aspect = WIDTH / HEIGHT
cam_data.ortho_scale = max(w, h * aspect) / MARGIN
cam.location = cam.matrix_world @ Vector(((max(xs) + min(xs)) / 2, (max(ys) + min(ys)) / 2, 0.0))
scene.render.filepath = str(out)
bpy.ops.render.render(write_still=True)
print("KIT_ICON", out, WIDTH, HEIGHT)
