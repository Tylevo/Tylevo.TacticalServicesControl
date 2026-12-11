"""Development preview: the rider hanging on the hook in the harness, on EFT's character (Cycles).

    python blender_run.py preview_rider.py -- --rig <character rig .blend> --pose <pose.json> --work <work> --out <prefix>
        [--size 640] [--samples 48]

--rig is a Blender file with EFT's skeleton ("EFT Skeleton", the game's bone names) and the character's
skinned meshes, such as the Fulton animator rigs (fulton_*_rig_60fps.blend). Those meshes and textures come
from the owner's own game install: this preview is for development only, and nothing it reads or writes is
part of the mod. --pose is the hoist pose the plugin's solver gives (every bone's world place and turn and
the bind pose, Unity axes; written by a small console run of HoistBodyPose + FultonBodySolver). --work holds
the baked hoist props (build_hoist_assets.py: blend/Hoist_<Asset>.blend).

The props are placed as the plugin places them: the chest harness on Spine3 and the seat on the pelvis as
the bind pose has them, each leg loop on its thigh, the span straps aimed and stretched from the belay loop
to the leg loops and the master link, the hook at the hook's top. Writes <prefix>_views.png (side, front,
three-quarter, from below) and <prefix>_firstperson.png (looking level and looking down).
"""
import json
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default=None):
    return ARGS[ARGS.index(name) + 1] if name in ARGS else default


RIG, POSE, WORK, OUT = arg("--rig"), arg("--pose"), Path(arg("--work")), arg("--out")
HIDE = [n for n in arg("--hide", "").split(",") if n]
SIZE, SAMPLES = int(arg("--size", 640)), int(arg("--samples", 48))
SWAP = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))


def trs(p, q):
    """A Unity transform (position, quaternion x y z w) as a 4x4 Matrix in Unity's frame."""
    x, y, z, w = q
    m = Quaternion((w, x, y, z)).to_matrix().to_4x4()
    m.translation = Vector(p)
    return m


def bmat(m):
    """A Unity matrix as a Blender one (y and z swapped on both sides)."""
    return SWAP @ m @ SWAP


pose = json.load(open(POSE))
world = {b["name"]: trs(b["p"], b["q"]) for b in pose["bones"]}
bind = {b["name"]: trs(b["p"], b["q"]) for b in pose["bind"]}

bpy.ops.wm.open_mainfile(filepath=RIG)
scene = bpy.context.scene
for obj in list(scene.objects):
    if obj.name.startswith(("Harness_", "Kit_", "WGT-", "Ground", "Line", "Carabiner")) or obj.type in ("CAMERA", "LIGHT"):
        bpy.data.objects.remove(obj, do_unlink=True)

# The skeleton in the hoist pose: the control rig's constraints off, every deform bone at its solved place.
arm = bpy.data.objects["EFT Skeleton"]
if arm.animation_data is not None:
    arm.animation_data.action = None
for pb in arm.pose.bones:
    for c in pb.constraints:
        c.mute = True
bpy.context.view_layer.objects.active = arm
for b in pose["bones"]:
    pb = arm.pose.bones.get(b["name"])
    if pb is None:
        continue
    pb.rotation_mode = "QUATERNION"
    pb.matrix = bmat(world[b["name"]])
    bpy.context.view_layer.update()


def bone_root(bone):
    """A prop frame on `bone` as the plugin attaches it: at the bone, turned so its axes are the bind pose's world axes."""
    r = bind[bone].to_quaternion().inverted().to_matrix().to_4x4()
    return world[bone] @ r


def follow(bone, frame_bone):
    """For a part authored in `frame_bone`'s prop frame that rides on `bone`: its frame now (Unity)."""
    authored = Matrix.Translation(bind[frame_bone].translation)  # the prop frame at bind: the bone's place, world axes
    return world[bone] @ bind[bone].inverted() @ authored


def load(asset):
    path = WORK / "blend" / f"Hoist_{asset}.blend"
    with bpy.data.libraries.load(str(path), link=False) as (src, dst):
        dst.objects = [n for n in src.objects]
    objs = {}
    for o in dst.objects:
        if o is None:
            continue
        scene.collection.objects.link(o)
        objs[o.name] = o
    # Freshly loaded objects' world matrices are stale until the view layer updates.
    bpy.context.view_layer.update()
    return objs


def place(objs, frame_b, only=None, skip=()):
    for name, o in objs.items():
        if only is not None and name not in only:
            continue
        if name in skip:
            continue
        o["authored"] = [list(r) for r in o.matrix_world]
        o.matrix_world = frame_b @ o.matrix_world


harness = load("Harness")
seat = load("Seat")
hook = load("Hook")

chest = bmat(bone_root("Base HumanSpine3"))
place(harness, chest)
pelvis_frame = bmat(bone_root("Base HumanPelvis"))
loops = {"PART_LoopLeft": "Base HumanLThigh1", "PART_LoopRight": "Base HumanRThigh1"}
ties = {"ANCHOR_LegTieLeft": "Base HumanLThigh1", "ANCHOR_LegTieRight": "Base HumanRThigh1"}
spans = {"PART_SpanLegLeft": "ANCHOR_LegTieLeft", "PART_SpanLegRight": "ANCHOR_LegTieRight", "PART_SpanRiser": None}
for name, o in seat.items():
    authored = o.matrix_world.copy()
    if name in loops or name in ties:
        bone = loops.get(name) or ties.get(name)
        o.matrix_world = bmat(follow(bone, "Base HumanPelvis")) @ authored
    else:
        o.matrix_world = pelvis_frame @ authored
    o["authored_len"] = 0.0
bpy.context.view_layer.update()
link_bottom = harness["ANCHOR_LinkBottom"].matrix_world.translation
for name, target_name in spans.items():
    o = seat[name]
    target = seat[target_name].matrix_world.translation if target_name else link_bottom
    # Authored length: the pivot to the target in the asset (the strap was built to reach it at bind).
    verts = [v.co.y for v in o.data.vertices]
    length0 = max(verts)
    pivot = o.matrix_world.translation.copy()
    d = target - pivot
    y = d.normalized()
    z = (o.matrix_world.to_3x3() @ Vector((0, 0, 1)))
    z = (z - y * z.dot(y)).normalized()
    x = y.cross(z).normalized()
    rot = Matrix((x, y, z)).transposed().to_4x4()
    o.matrix_world = Matrix.Translation(pivot) @ rot @ Matrix.Diagonal((1.0, d.length / max(length0, 1e-6), 1.0, 1.0))
    print(f"SPAN {name}: pivot {tuple(round(v, 3) for v in pivot)} target {tuple(round(v, 3) for v in target)} "
          f"length {d.length:.3f} authored {length0:.3f}")
if "--no-render" in ARGS:
    for name in ("PART_Link", "ANCHOR_LinkSeat", "ANCHOR_LinkBottom"):
        print("AT", name, tuple(round(v, 3) for v in harness[name].matrix_world.translation))
    for name in ("PART_Belt", "PART_LoopLeft", "ANCHOR_LegTieLeft", "PART_SpanRiser"):
        print("AT", name, tuple(round(v, 3) for v in seat[name].matrix_world.translation))
    sys.exit(0)
hook_top = Vector(pose["hookTop"])
place(hook, bmat(Matrix.Translation(hook_top)))

# The cable, up from the hook's top.
top_b = (SWAP @ hook_top.to_4d()).to_3d()
bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.0055, depth=3.0, location=top_b + Vector((0, 0, 1.5)))
cable = bpy.context.active_object
cmat = bpy.data.materials.new("Cable")
cmat.use_nodes = True
cmat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.32, 0.32, 0.31, 1)
cmat.node_tree.nodes["Principled BSDF"].inputs["Metallic"].default_value = 1.0
cmat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.45
cable.data.materials.append(cmat)

for name in HIDE:
    if name in bpy.data.objects:
        bpy.data.objects[name].hide_render = True

# Light and render.
world_sky = bpy.data.worlds.new("Sky")
world_sky.use_nodes = True
nt = world_sky.node_tree
nt.nodes.clear()
sky = nt.nodes.new("ShaderNodeTexSky")
sky.sky_type = "NISHITA"
sky.sun_elevation = math.radians(25)
sky.sun_rotation = math.radians(140)
sky.dust_density = 4.0
bg = nt.nodes.new("ShaderNodeBackground")
bg.inputs["Strength"].default_value = 0.3
out = nt.nodes.new("ShaderNodeOutputWorld")
nt.links.new(sky.outputs["Color"], bg.inputs["Color"])
nt.links.new(bg.outputs["Background"], out.inputs["Surface"])
scene.world = world_sky
sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
sun.data.energy = 3.0
sun.rotation_euler = (math.radians(55), 0, math.radians(140))
scene.collection.objects.link(sun)
bpy.ops.mesh.primitive_plane_add(size=40, location=(0, 0, -0.01))
ground = bpy.context.active_object
gm = bpy.data.materials.new("Snow")
gm.use_nodes = True
gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.7, 0.72, 0.75, 1)
ground.data.materials.append(gm)
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True
scene.render.resolution_x = SIZE
scene.render.resolution_y = SIZE
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "AgX - Medium High Contrast"
scene.view_settings.exposure = -0.4
cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
scene.collection.objects.link(cam)
scene.camera = cam


def shoot(path, location, target, lens=50, roll_up=Vector((0, 0, 1))):
    cam.location = location
    cam.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = lens
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return path


centre = (SWAP @ Vector((0.0, 1.12, -0.05, 1.0))).to_3d()
if arg("--views", "full") == "close":
    # Close: the harness on the chest and hips (front-left, front-right, side, behind).
    centre = (SWAP @ Vector((0.0, 1.1, 0.0, 1.0))).to_3d()
    tiles = [
        shoot(f"{OUT}_c1.png", centre + Vector((-1.0, 1.25, 0.35)), centre, lens=60),
        shoot(f"{OUT}_c2.png", centre + Vector((1.05, 1.2, 0.2)), centre, lens=60),
        shoot(f"{OUT}_c3.png", centre + Vector((1.6, 0.0, 0.1)), centre, lens=60),
        shoot(f"{OUT}_c4.png", centre + Vector((-0.9, -1.3, 0.45)), centre, lens=60),
    ]
else:
    tiles = [
        shoot(f"{OUT}_side.png", centre + Vector((3.4, 0.0, 0.25)), centre),
        shoot(f"{OUT}_front.png", centre + Vector((0.0, 3.4, 0.35)), centre),
        shoot(f"{OUT}_quarter.png", centre + Vector((2.3, 2.3, 1.1)), centre),
        shoot(f"{OUT}_below.png", centre + Vector((1.6, 2.4, -0.55)), centre + Vector((0, 0, 0.25))),
    ]
# First person (unless --no-fp): at the posed eyes, the head and helmet hidden as EFT does; looking level and looking down.
fp = []
if "--no-fp" not in ARGS:
    for name in ("USEC_head_1_lod0_base", "gear_helmet_exfil"):
        if name in bpy.data.objects:
            bpy.data.objects[name].hide_render = True
    eye = (SWAP @ Vector(pose["eye"] + [1.0])).to_3d()
    look = (SWAP @ Vector(pose["look"] + [0.0])).to_3d().normalized()
    cam.data.sensor_fit = "VERTICAL"
    cam.data.angle = math.radians(72)
    scene.render.resolution_x = int(SIZE * 16 / 9)
    for k, pitch in enumerate((0.0, -40.0)):
        flat = Vector((look.x, look.y, 0.0)).normalized()
        d = flat * math.cos(math.radians(pitch)) + Vector((0, 0, math.sin(math.radians(pitch))))
        cam.location = eye
        cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = f"{OUT}_fp{k}.png"
        bpy.ops.render.render(write_still=True)
        fp.append(scene.render.filepath)

from PIL import Image  # noqa: E402

ims = [Image.open(p).convert("RGB") for p in tiles]
sheet = Image.new("RGB", (SIZE * 2, SIZE * 2))
for i, im in enumerate(ims):
    sheet.paste(im, ((i % 2) * SIZE, (i // 2) * SIZE))
sheet.save(f"{OUT}_views.png")
if fp:
    fps = [Image.open(p).convert("RGB") for p in fp]
    w, h = fps[0].size
    strip = Image.new("RGB", (w, h * 2))
    for i, im in enumerate(fps):
        strip.paste(im, (0, i * h))
    strip.save(f"{OUT}_firstperson.png")
print("RIDER_PREVIEW_OK", f"{OUT}_views.png", f"{OUT}_firstperson.png")
