"""Renders the shipped props in context, rebuilt from the runtime payload with its
materials and UVs (what the game builds), under flat overcast light.

    blender -b --factory-startup --python review_context.py -- <fulton_props.json> <textures_dir> <out_dir>
            [--compare <older fulton_props.json>] [--samples 48]

Writes <out_dir>/ctx_*.png:
  kit_*        the kit on the ground: the in-game first-person angle, three-quarter, bottle, lid closed
  balloon_*    the balloon from the ground, high and near, and its nose cone
  yoke_*       the yoke on an IL-76-sized nose proxy, from the ground and three-quarter
  chute_*      the airdropped kit under its canopy (streaming, open, from below and the side),
               tipping over and deflated beside the brace point, posed as FultonChuteProp.Pose does
  fp_*         first person while clipped in: a camera at EFT's eye (from the skeleton
               bundle's bind pose) looking forward, left, right, down and up. With
               --compare, the same views with the older payload's harness (fp_old_*).
"""
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Euler, Quaternion, Vector

args = sys.argv[sys.argv.index("--") + 1:]
payload = json.load(open(args[0]))
textures = Path(args[1])
out = Path(args[2])
out.mkdir(parents=True, exist_ok=True)
compare = json.load(open(args[args.index("--compare") + 1])) if "--compare" in args else None
samples = int(args[args.index("--samples") + 1]) if "--samples" in args else 48
scenes = set(args[args.index("--scenes") + 1].split(",")) if "--scenes" in args else {"kit", "balloon", "yoke", "chute", "fp"}

# EFT skeleton bind pose (Unity metres, y up): Spine3 1.317 m above the feet; the
# eye ~0.384 m above and ~0.157 m in front of Spine3; the head bone 0.314 / 0.067.
SPINE3 = Vector((0.0, -0.088, 1.317))
EYE = SPINE3 + Vector((0.0, 0.157, 0.384))
HEAD_BONE = SPINE3 + Vector((0.0, 0.067, 0.314))
FLAP_OPEN = 222.0


def u2b(v):
    return Vector((v[0], v[2], v[1]))


def uq2b(q):
    x, y, z, w = q
    return Quaternion((w, -x, -z, -y))


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _materials.clear()
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "Medium High Contrast"
    world = bpy.data.worlds.new("Overcast")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.60, 0.62, 0.64, 1)
    bg.inputs["Strength"].default_value = 1.1
    scene.world = world
    sun = bpy.data.lights.new("Sun", "SUN")
    sun.energy = 1.6
    sun.angle = math.radians(35)
    sun_obj = bpy.data.objects.new("Sun", sun)
    sun_obj.rotation_euler = Euler((math.radians(35), math.radians(10), math.radians(40)))
    scene.collection.objects.link(sun_obj)
    return scene


_materials = {}


def material(name, data):
    key = (id(data), name)
    if key in _materials:
        return _materials[key]
    spec = data["materials"][name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    tint = spec["tint"]
    bsdf.inputs["Roughness"].default_value = 1.0 - spec["smoothness"]
    bsdf.inputs["Metallic"].default_value = spec["metallic"]
    links = mat.node_tree.links
    if spec["texture"] and (textures / spec["texture"]).exists():
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(str(textures / spec["texture"]), check_existing=True)
        mix = nodes.new("ShaderNodeMixRGB")
        mix.blend_type = "MULTIPLY"
        mix.inputs["Fac"].default_value = 1.0
        links.new(tex.outputs["Color"], mix.inputs["Color1"])
        mix.inputs["Color2"].default_value = tint
        links.new(mix.outputs["Color"], bsdf.inputs["Base Color"])
    else:
        bsdf.inputs["Base Color"].default_value = tint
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
    _materials[key] = mat
    return mat


def build(data, asset_name, root_location=(0, 0, 0), root_rotation=None, scale=1.0, flap=None):
    """Instantiate an asset like FultonPropLibrary does; returns (root, anchors in world)."""
    asset = data["assets"][asset_name]
    root = bpy.data.objects.new(f"{asset_name}_root", None)
    bpy.context.scene.collection.objects.link(root)
    root.location = root_location
    root.rotation_mode = "QUATERNION"
    root.rotation_quaternion = root_rotation or Quaternion()
    root.scale = (scale, scale, scale)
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
            mesh.materials.append(material(sub["material"], data))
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
        q = uq2b(part["rotation"])
        if flap is not None and part["name"] == "Flap":
            q = q @ uq2b([0.0, 0.0, math.sin(math.radians(flap) / 2), math.cos(math.radians(flap) / 2)])
        obj.rotation_quaternion = q
    bpy.context.view_layer.update()
    anchors = {k: root.matrix_world @ u2b(a["position"]) for k, a in asset["anchors"].items()}
    return root, anchors


def ground(size=400.0, colour=(0.16, 0.15, 0.13)):
    bpy.ops.mesh.primitive_plane_add(size=size)
    plane = bpy.context.active_object
    mat = bpy.data.materials.new("Ground")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    noise = nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 18.0
    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (colour[0] * 0.7, colour[1] * 0.7, colour[2] * 0.7, 1)
    ramp.color_ramp.elements[1].color = (colour[0] * 1.4, colour[1] * 1.4, colour[2] * 1.4, 1)
    mat.node_tree.links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    mat.node_tree.links.new(ramp.outputs["Color"], nodes["Principled BSDF"].inputs["Base Color"])
    nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.95
    plane.data.materials.append(mat)
    return plane


def line(a, b, radius=0.0045, colour=(0.72, 0.68, 0.53)):
    a, b = Vector(a), Vector(b)
    d = b - a
    bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=radius, depth=d.length, location=(a + b) / 2)
    obj = bpy.context.active_object
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized())
    mat = bpy.data.materials.new("Line")
    mat.diffuse_color = (*colour, 1)
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*colour, 1)
    obj.data.materials.append(mat)
    return obj


def camera(location, target=None, rotation=None, lens_fov_v=None, lens_fov_h=None, size=(1280, 720)):
    scene = bpy.context.scene
    data = bpy.data.cameras.new("Cam")
    data.clip_start = 0.02
    data.clip_end = 2000
    data.sensor_fit = "VERTICAL" if lens_fov_v else "HORIZONTAL"
    data.angle = math.radians(lens_fov_v or lens_fov_h or 60)
    cam = bpy.data.objects.new("Cam", data)
    scene.collection.objects.link(cam)
    cam.location = location
    if target is not None:
        cam.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    else:
        cam.rotation_euler = rotation
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = size
    return cam


def render(name):
    path = out / f"ctx_{name}.png"
    bpy.context.scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)
    print("CONTEXT_RENDER", path)


def look(yaw_deg, pitch_deg):
    """Camera rotation for a view direction: yaw 0 = +Y (forward), positive yaw = to the left."""
    return Euler((math.radians(90 + pitch_deg), 0.0, math.radians(yaw_deg)))


# ----------------------------------------------------------------------------- kit
def scene_kit():
    reset()
    ground()
    _, anchors = build(payload, "Kit", (0.55, 0.0, 0.0), Quaternion((0, 0, 1), math.radians(-28)), flap=FLAP_OPEN)
    line(anchors["LineOrigin"], anchors["LineOrigin"] + Vector((0.4, 1.0, 12.0)))
    camera((0.15, -0.55, 1.68), target=(0.55, 0.15, 0.12), lens_fov_v=62)
    render("kit_first_person")
    camera((1.55, -1.05, 0.95), target=(0.55, 0.0, 0.22), lens_fov_v=38)
    render("kit_three_quarter")
    camera((-0.55, 1.15, 0.75), target=(0.5, 0.0, 0.2), lens_fov_v=40)
    render("kit_other_side")
    camera((0.62, -0.2, 0.62), target=(0.62, 0.15, 0.3), lens_fov_v=36)
    render("kit_close")
    camera((0.74, -0.82, 0.52), target=(0.78, -0.18, 0.38), lens_fov_v=34)  # the bottle's lettered side
    render("kit_bottle")
    reset()
    ground()
    build(payload, "Kit", (0.0, 0.0, 0.0), Quaternion((0, 0, 1), math.radians(-28)), flap=0.0)
    camera((1.0, -1.05, 0.95), target=(0.0, 0.0, 0.22), lens_fov_v=38)
    render("kit_lid_closed")


# ----------------------------------------------------------------------------- balloon
def scene_balloon():
    reset()
    ground()
    root, anchors = build(payload, "Balloon", (6.0, 22.0, 36.0), Quaternion((0, 0, 1), math.radians(35)))
    line((0.6, 0.2, 0.25), anchors["LineAttach"])
    camera((0.0, 0.0, 1.7), target=(6.0, 22.0, 35.0), lens_fov_v=55)
    render("balloon_from_ground")
    reset()
    ground()
    root, anchors = build(payload, "Balloon", (0.0, 0.0, 9.0), Quaternion((0, 0, 1), math.radians(35)))
    line((2.0, -4.0, 0.25), anchors["LineAttach"])
    camera((7.5, -11.0, 2.0), target=(0.0, 0.0, 8.0), lens_fov_v=42)
    render("balloon_near")
    camera((-9.0, 3.0, 7.0), target=(0.0, 0.0, 8.5), lens_fov_v=42)
    render("balloon_side")
    camera((-3.4, 7.0, 7.4), target=(-2.0, 2.9, 8.9), lens_fov_v=34)
    render("balloon_nose")
# ----------------------------------------------------------------------------- yoke on a nose proxy
def nose_proxy(radius=1.75, length=18.0):
    """IL-76-sized forward fuselage: tip at y=0 (drooped to a chin), belly line at z=-radius."""
    bm = bmesh.new()
    rings = []
    stations = [i / 20 for i in range(21)]
    for s in stations:
        y = -s * 4.0
        r = radius * math.sqrt(max(0.0, 1 - (1 - s) ** 2)) if s < 1 else radius
        zc = -0.9 * (1 - s) ** 2
        rings.append([bm.verts.new((r * math.cos(a), y, zc + r * math.sin(a)))
                      for a in (2 * math.pi * k / 32 for k in range(32))])
    rings.append([bm.verts.new((radius * math.cos(a), -length, radius * math.sin(a)))
                  for a in (2 * math.pi * k / 32 for k in range(32))])
    for j in range(len(rings) - 1):
        for k in range(32):
            bm.faces.new((rings[j][k], rings[j][(k + 1) % 32], rings[j + 1][(k + 1) % 32], rings[j + 1][k]))
    bm.faces.new(rings[-1])
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-4)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("Nose")
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new("NoseProxy", me)
    bpy.context.scene.collection.objects.link(obj)
    mat = bpy.data.materials.new("Fuselage")
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.42, 0.43, 0.44, 1)
    obj.data.materials.append(mat)
    for poly in me.polygons:
        poly.use_smooth = True
    return obj


def scene_yoke():
    reset()
    nose_proxy()
    lock = Vector((0.0, 0.6, -1.75 - 0.4))
    build(payload, "Yoke", lock)
    camera((-6.0, 30.0, -62.0), target=(0.0, 2.0, -2.0), lens_fov_v=30)
    render("yoke_from_ground")
    camera((9.0, 12.0, -6.0), target=(0.0, 1.5, -1.8), lens_fov_v=45)
    render("yoke_three_quarter")
    camera((2.2, 1.8, -2.9), target=(0.0, 0.3, -2.1), lens_fov_v=40)
    render("yoke_lock_close")


# ----------------------------------------------------------------------------- first person harness
def torso_proxy():
    """Plain stand-in for the PMC's torso and neck around EFT's bind-pose bones."""
    mat = bpy.data.materials.new("Body")
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.20, 0.21, 0.19, 1)
    bpy.ops.mesh.primitive_uv_sphere_add(segments=32, ring_count=16, location=(0, -0.07, 1.20))
    torso = bpy.context.active_object
    torso.scale = (0.175, 0.125, 0.31)
    torso.data.materials.append(mat)
    bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=0.06, depth=0.16, location=(0, -0.06, 1.52))
    bpy.context.active_object.data.materials.append(mat)
    for side in (-1, 1):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=16, ring_count=8, location=(side * 0.17, -0.06, 1.43))
        sh = bpy.context.active_object
        sh.scale = (0.075, 0.075, 0.07)
        sh.data.materials.append(mat)
    return torso


def scene_fp():
    views = [("forward", 0, -8), ("left", 85, -15), ("right", -85, -15), ("down", 0, -62), ("up", 0, 70),
             ("up_left", 70, 50)]
    for tag, data in (("", payload), ("old_", compare)):
        if data is None:
            continue
        reset()
        ground(colour=(0.20, 0.20, 0.17))
        torso_proxy()
        _, anchors = build(data, "Harness", SPINE3)
        line(anchors["LineAttach"], anchors["LineAttach"] + Vector((0.0, 40.0, 30.0)))
        for name, yaw, pitch in views:
            camera(EYE, rotation=look(yaw, pitch), lens_fov_v=75, size=(960, 540))
            render(f"fp_{tag}{name}")
    reset()
    torso_proxy()
    build(payload, "Harness", SPINE3)
    camera((0.9, -1.4, 1.75), target=(0.0, -0.1, 1.55), lens_fov_v=40)
    render("harness_third_person")


# ----------------------------------------------------------------------------- airdropped kit and chute
KIT_MOUTH = 0.26          # FultonKitProp.AuthoredMouthHeight: the chute's lift point
CHUTE_LEAN_MAX = 32.0     # FultonChuteProp constants
CHUTE_LIE_DOWN = 91.0


def smooth(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


def lerp(a, b, t):
    return a + (b - a) * t


def pose_chute(root, kit_yaw_deg, lift, open01, collapse01, lean_deg=0.0, lean_dir=(0.0, 1.0), away=(1.0, 0.0)):
    """FultonChuteProp.Pose in Blender axes. away: horizontal (x, y) the canopy falls over toward;
    lean: the canopy trailing the kit's motion while it hangs."""
    asset = payload["assets"]["Chute"]
    rest = {p["name"]: u2b(p["position"]) for p in asset["parts"]}
    o, c = max(0.0, min(1.0, open01)), smooth(collapse01)
    spread = lerp(0.08, 1.0, o ** 0.7)
    reach = lerp(0.35, 1.0, smooth(o * 1.6))
    dome = lerp(2.2, 1.0, o)
    flat = lerp(1.0, 0.12, c)
    away_v = Vector((away[0], away[1], 0.0)).normalized()
    # Hanging frame: local +Y (Blender, Unity +Z) toward `away`, tilted by the lean; lying: tipped about the across axis.
    yaw = math.atan2(-away_v.x, away_v.y)
    base = Quaternion((0, 0, 1), yaw)
    lean_axis = Vector((-lean_dir[1], lean_dir[0], 0.0)).normalized()
    hanging = Quaternion(lean_axis, math.radians(min(lean_deg, CHUTE_LEAN_MAX))) @ base
    lying = base @ Quaternion((1, 0, 0), -math.radians(CHUTE_LIE_DOWN))
    root.location = lift
    root.rotation_mode = "QUATERNION"
    root.rotation_quaternion = hanging.slerp(lying, c)
    # Unity part scale (x across, y along the chute, z along `away`) -> Blender local (x, y=away, z=chute axis).
    canopy = bpy.data.objects["Chute_Canopy"]
    lines = bpy.data.objects["Chute_Lines"]
    canopy.location = rest["Lines"] + (rest["Canopy"] - rest["Lines"]) * reach * lerp(1.0, 0.92, c)
    canopy.scale = (spread * lerp(1.0, 1.1, c), spread * flat, dome * lerp(1.0, 0.55, c))
    lines.location = rest["Lines"]
    lines.scale = (spread, spread * flat, reach * lerp(1.0, 0.92, c))
    bpy.context.view_layer.update()


def kit_and_chute(location, kit_yaw_deg):
    kit, _ = build(payload, "Kit", location, Quaternion((0, 0, 1), math.radians(kit_yaw_deg)), flap=0.0)
    chute, _ = build(payload, "Chute")
    lift = Vector(location) + Vector((0.0, 0.0, KIT_MOUTH))
    return kit, chute, lift


def scene_chute():
    reset()
    ground()
    # Open and hanging 38 m up, seen by the player waiting 25 m away.
    _, chute, lift = kit_and_chute((6.0, 18.0, 38.0), 20.0)
    pose_chute(chute, 20.0, lift, 1.0, 0.0, lean_deg=4.0)
    camera((0.0, 0.0, 1.7), target=(6.0, 18.0, 40.0), lens_fov_v=40)
    render("chute_from_ground")
    camera((-22.0, 6.0, 36.0), target=(6.0, 18.0, 40.0), lens_fov_v=26)
    render("chute_side")
    pose_chute(chute, 20.0, lift, 0.35, 0.0, lean_deg=30.0, lean_dir=(0.0, 1.0))
    render("chute_streaming")
    # Landed 1.9 m beside the brace point; tipping over away from the player, then lying deflated.
    reset()
    ground(colour=(0.2, 0.19, 0.15))
    kit_pos = (1.8, -0.6, 0.0)
    away = Vector((1.8, -0.6, 0.0)).normalized()
    yaw = math.degrees(math.atan2(-away.x, away.y))
    _, chute, lift = kit_and_chute(kit_pos, yaw)
    for name, c in (("chute_collapsing", 0.45), ("chute_down", 1.0)):
        pose_chute(chute, yaw, lift, 1.0, c, away=(away.x, away.y))
        camera((-0.2, 0.3, 1.62), target=(2.6, -1.0, 0.4), lens_fov_v=60)
        render(name)
    camera((4.5, 3.5, 2.6), target=(2.4, -1.0, 0.3), lens_fov_v=45)
    render("chute_down_three_quarter")


if __name__ == "__main__":  # review_airdrop.py imports the scene helpers
    for key, fn in (("kit", scene_kit), ("balloon", scene_balloon), ("yoke", scene_yoke), ("chute", scene_chute), ("fp", scene_fp)):
        if key in scenes:
            fn()
    print("CONTEXT_DONE")
