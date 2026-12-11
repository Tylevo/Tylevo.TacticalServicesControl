"""The suit-up as a Blender file an animator can scrub and key over (round 12).

    blender -b -P export_don_blend.py -- --don don.json --meshes <dir> --payload fulton_props.json --textures <harness textures dir>
        --out suitup.blend [--outfit Tshirt_usec_CryeAC_lod0,Pants_usec_CryeAC_lod0,USEC_head_1_lod0_base] [--gear gear_vest_lv119,gear_helmet_exfil]
        [--char-textures <dir>] [--kit-textures <dir>] [--every 1]

What it builds, in Blender's frame (Unity's x, y, z as Blender's x, z, y; metres):

* `EFT Skeleton`: an armature with every bone of EFT's player skeleton the plugin poses (`FultonSkeleton`, 59 bones, the
  game's own names such as `Base HumanSpine3`), parented as in game, at rest in EFT's bind pose (`don.json`'s `bind`).
  The suit-up (`plan-export --don`, the same `FultonDonning` timeline and `FultonBodySolver` the plugin runs) is baked
  on it as keyframes at the export's rate (60 a second by default: 451 frames over 7.5 s), location and rotation
  (quaternion) on every bone, in an action named `SuitUp`. Scrub it; key over it; `export_don_keys.py` turns the result
  back into an animation file for the plugin.
* Your character's meshes (`--meshes`, `--outfit`, `--gear`: the round 10 meshes read from your install), skinned to the
  armature by vertex groups with the game's own weights, so what he sees is what the game draws.
* The harness as the plugin bends and places it (every point of every part per frame, as shape keys stepping with the
  frame), the open kit with its bag and bottle, the ground, and two cameras: `FirstPerson` at the eyes following the
  head as the suit-up camera does, and `Side`.
* Custom properties on the armature: `fulton_fps`, `fulton_duration`, `fulton_kit`, `fulton_fit` and the frame times, for
  the key exporter.

Round 13: the same for `plan-export --scene brace|ride` (SceneExport: the brace with its clip-in, and the ride on the
line in place), whose files carry the harness worn on Spine3 once (`harnessFrames` 1: it is parented to the Spine3 bone
instead of stepping with shape keys), the carabiner and the line every frame, and on the ride where the ground and the
kit have gone (`site`: an empty they hang on).

Round 23: the same for `plan-export --motion pull|clip|suitup` (MotionExport: the launch pull, the clip-in at the kit,
the suit-up): the action is named for the motion (`LaunchPull`, `ClipIn`, `SuitUp`); the kit's parts are objects of their
own on a `Kit` empty, the lid keyed shut until the launch and thrown open with it (`lid`, degrees a frame) and the launch
handle keyed out of its housing with the pull (`handle`, metres a frame); at the clip-in the clip the player takes is
hidden on the can from the take (`kitHide`, `events`) and the harness's carabiner shown from then, keyed every frame.

The character meshes and textures are yours (read from the game): the file is for the animator, not for the repository
or the delivery's overlay.
"""
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector


def arg(name, default=None):
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    return argv[argv.index(name) + 1] if name in argv else default


DON = json.load(open(arg("--don")))
POINTS = np.fromfile(Path(arg("--don")).with_suffix(".f32"), dtype="<f4")
MESHES = Path(arg("--meshes"))
CHAR_TEXTURES = Path(arg("--char-textures", str(MESHES)))
PAYLOAD = json.load(open(arg("--payload")))
TEXTURES = Path(arg("--textures", "."))
KIT_TEXTURES = Path(arg("--kit-textures", str(TEXTURES)))
OUT = Path(arg("--out", "suitup.blend"))
OUTFIT = arg("--outfit", "Tshirt_usec_CryeAC_lod0,Pants_usec_CryeAC_lod0,USEC_head_1_lod0_base").split(",")
GEAR = [g for g in arg("--gear", "").split(",") if g]
EVERY = int(arg("--every", "1"))
BONES = DON["bones"]
PARENTS = DON["parents"]
SCENE = DON.get("scene", "suitup")
RIGID_HARNESS = DON.get("harnessFrames", 0) == 1
FPS = int(round(DON["fps"]))
FRAMES = DON["frames"][::EVERY]

SWAP = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))


def qmat(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def trs(p, q):
    m = np.eye(4)
    m[:3, :3] = qmat(q)
    m[:3, 3] = p
    return m


def bmat(m_unity):
    """A Unity world matrix as a Blender one (the same points, y and z swapped: a reflection on both sides keeps it a rotation)."""
    return SWAP @ Matrix(np.asarray(m_unity).tolist()) @ SWAP


def to_blender(points):
    return np.ascontiguousarray(points[:, [0, 2, 1]])


bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.fps = FPS
scene.render.fps_base = 1.0
scene.frame_start = 1
scene.frame_end = len(FRAMES)
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "TEXTURE"
scene.world = bpy.data.worlds.new("Sky")
scene.world.color = (0.56, 0.66, 0.78)
scene.view_settings.view_transform = "Standard"

# ------------------------------------------------------------- armature --
# The armature's rest pose: the standing body of the export's first frame (the suit-up's pose has no weight there: it is the
# skeleton as the solver was given it, EFT's own standing pose with its first-person ribcage turn taken out). The game's
# meshes each come with their own bind space (the shirt's z-up, the vest's y-up), so every mesh is skinned into this one
# pose below and bound to it. (The plugin's bone table composes to the same torso but the arms differ: the table was read
# off a first-person skeleton with EFT's ribcage turn in it.)
bind_world = [trs(p[:3], p[3:]) for p in DON["frames"][0]["bones"]]

arm_data = bpy.data.armatures.new("EFT Skeleton")
arm = bpy.data.objects.new("EFT Skeleton", arm_data)
scene.collection.objects.link(arm)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode="EDIT")
edit = {}
for i, name in enumerate(BONES):
    eb = arm_data.edit_bones.new(name)
    m = bmat(bind_world[i])
    # Blender bones point along their own +Y; the bone's frame is the bind matrix, so a pose matrix set later means the
    # same thing. A new bone has no length, and a matrix set on one is lost: the length first.
    eb.head = (0.0, 0.0, 0.0)
    eb.tail = (0.0, 0.05, 0.0)
    eb.matrix = m
    edit[name] = eb
for i, name in enumerate(BONES):
    if PARENTS[i] >= 0:
        edit[name].parent = edit[BONES[PARENTS[i]]]
bpy.ops.object.mode_set(mode="OBJECT")
for pb in arm.pose.bones:
    pb.rotation_mode = "QUATERNION"

# Bake every frame: the pose bone's matrix (armature space) is the bone's world matrix in Blender's frame.
ACTION = {"pull": "LaunchPull", "clipin": "ClipIn"}.get(SCENE, "SuitUp")
action = bpy.data.actions.new(ACTION)
arm.animation_data_create()
arm.animation_data.action = action
rest_inv = {name: bmat(bind_world[i]).inverted() for i, name in enumerate(BONES)}
n = len(FRAMES)
curves = {}
for name in BONES:
    path_l = f'pose.bones["{name}"].location'
    path_r = f'pose.bones["{name}"].rotation_quaternion'
    curves[name] = ([action.fcurves.new(path_l, index=k, action_group=name) for k in range(3)],
                    [action.fcurves.new(path_r, index=k, action_group=name) for k in range(4)])
    for fc in curves[name][0] + curves[name][1]:
        fc.keyframe_points.add(n)

values = {name: (np.zeros((n, 3)), np.zeros((n, 4))) for name in BONES}
for f, frame in enumerate(FRAMES):
    for i, name in enumerate(BONES):
        p = frame["bones"][i]
        world = bmat(trs(p[:3], p[3:]))
        parent = PARENTS[i]
        # Blender's pose basis: relative to the bone's rest, in the bone's own frame, with the parent's pose taken out.
        if parent >= 0:
            pw = frame["bones"][parent]
            parent_world = bmat(trs(pw[:3], pw[3:]))
            parent_rest = bmat(bind_world[parent])
            local = (parent_rest @ parent_world.inverted() @ world)
        else:
            local = world
        basis = rest_inv[name] @ local
        loc, rot, _ = basis.decompose()
        values[name][0][f] = loc
        q = rot
        if f > 0 and np.dot(values[name][1][f - 1], (q.w, q.x, q.y, q.z)) < 0:
            q = -q
        values[name][1][f] = (q.w, q.x, q.y, q.z)

frames_x = np.arange(1, n + 1, dtype=float)
for name in BONES:
    loc, rot = values[name]
    for k, fc in enumerate(curves[name][0]):
        data = np.empty(2 * n)
        data[0::2] = frames_x
        data[1::2] = loc[:, k]
        fc.keyframe_points.foreach_set("co", data)
        fc.update()
    for k, fc in enumerate(curves[name][1]):
        data = np.empty(2 * n)
        data[0::2] = frames_x
        data[1::2] = rot[:, k]
        fc.keyframe_points.foreach_set("co", data)
        fc.update()

arm["fulton_fps"] = FPS
arm["fulton_duration"] = DON["duration"]
arm["fulton_kit"] = DON["kit"]
arm["fulton_fit"] = DON["fit"]
arm["fulton_every"] = EVERY
arm["fulton_times"] = [fr["t"] for fr in FRAMES]
arm["fulton_bones"] = BONES
arm["fulton_clip"] = SCENE
if "events" in DON:
    arm["fulton_events"] = json.dumps(DON["events"])

# --------------------------------------------------------------- meshes --
def image_material(name, image_path, rgb):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    mat.use_backface_culling = True
    mat.diffuse_color = (*rgb, 1)
    if image_path and Path(image_path).exists():
        tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(str(image_path))
        # The game's textures carry a mask in their alpha: not transparency.
        tex.image.alpha_mode = "NONE"
        tex.image.pack()
        # Packed, the image keeps the path it was read from: a neutral one instead (the buffers filled first, so nothing of
        # the longer path is left past the end of the shorter one).
        neutral = "//textures/" + Path(image_path).name
        for packed in tex.image.packed_files:
            packed.filepath = "x" * 1000
            packed.filepath = neutral
        tex.image.filepath_raw = "x" * 1000
        tex.image.filepath_raw = neutral
        mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        mat.node_tree.nodes.active = tex
    return mat


def make_object(name, verts_b, tris, uvs, material):
    me = bpy.data.meshes.new(name)
    tris_b = np.asarray(tris)[:, ::-1]
    me.vertices.add(len(verts_b))
    me.vertices.foreach_set("co", np.asarray(verts_b, dtype=np.float32).reshape(-1))
    me.loops.add(len(tris_b) * 3)
    me.loops.foreach_set("vertex_index", tris_b.reshape(-1).astype(np.int32))
    me.polygons.add(len(tris_b))
    me.polygons.foreach_set("loop_start", np.arange(0, len(tris_b) * 3, 3, dtype=np.int32))
    me.polygons.foreach_set("loop_total", np.full(len(tris_b), 3, dtype=np.int32))
    me.update(calc_edges=True)
    if uvs is not None:
        layer = me.uv_layers.new(name="UV")
        layer.data.foreach_set("uv", np.asarray(uvs, dtype=np.float32)[tris_b.reshape(-1)].reshape(-1))
    me.polygons.foreach_set("use_smooth", np.ones(len(tris_b), dtype=bool))
    me.materials.append(material)
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob


TEX = {"Tshirt": "Tshirt_usec_CryeAC_d.png", "Pants": "Pants_usec_CryeAC_d.png", "USEC_head": "USEC_head_1_d.png"}
for name in OUTFIT + GEAR:
    d = np.load(MESHES / f"{name}.npz")
    texture = next((CHAR_TEXTURES / f for k, f in TEX.items() if name.startswith(k)), None)
    rgb = (0.09, 0.09, 0.085) if "helmet" in name else (0.13, 0.13, 0.11) if name in GEAR else (0.45, 0.45, 0.4)
    # The vertices skinned once into the armature's rest pose (the game's inverse bind matrices take them out of the mesh's
    # own bind space, the rest pose puts them on the bones), as the game draws them standing.
    bones = [str(b).split("/")[-1] for b in d["bones"]]
    index = [BONES.index(b) for b in bones]
    rest = np.array([bind_world[i] for i in index]) @ d["BP"]
    V4 = np.concatenate([d["V"], np.ones((len(d["V"]), 1), np.float32)], 1)
    V = np.zeros((len(V4), 4))
    for j in range(4):
        w = d["BW"][:, j]
        sel = w > 0
        V[sel] += w[sel, None] * np.einsum("nij,nj->ni", rest[d["BI"][sel, j]], V4[sel])
    V = V[:, :3]
    ob = make_object(name, to_blender(V), d["T"], d["UV"], image_material(name, texture, rgb))
    groups = [ob.vertex_groups.new(name=b) for b in bones]
    BI, BW = d["BI"], d["BW"]
    for v in range(len(V)):
        for j in range(4):
            w = float(BW[v, j])
            if w > 0:
                groups[int(BI[v, j])].add([v], w, "REPLACE")
    mod = ob.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    ob.parent = arm

# -------------------------------------------------------------- harness --
harness_asset = PAYLOAD["assets"]["Harness"]
harness_mat = image_material("HarnessAtlas", TEXTURES / PAYLOAD["materials"]["HarnessAtlas"]["texture"], (0.3, 0.3, 0.25))
by_name = {p["name"]: p for p in harness_asset["parts"]}
offset = 0
per_frame = sum(count for _, count in DON["parts"]) * 3
assert len(POINTS) % per_frame == 0
all_frames = len(POINTS) // per_frame
harness_objects = []
for name, count in DON["parts"]:
    m = by_name[name]["mesh"]
    T = np.array(m["indices"], np.int32).reshape(-1, 3)
    UV = np.array(m["uv"], np.float32).reshape(-1, 2)
    first = POINTS[offset * 3: (offset + count) * 3].reshape(-1, 3)
    ob = make_object(f"Harness_{name}", to_blender(first), T, UV, harness_mat)
    ob.shape_key_add(name="Basis", from_mix=False)
    harness_objects.append((ob, offset, count))
    offset += count

# The scenes: the harness worn, riding on Spine3 (its points at the first frame, in the bone's frame: a child of the bone).
if RIGID_HARNESS:
    spine3 = BONES.index("Base HumanSpine3")
    at_tail = (bmat(bind_world[spine3]) @ Matrix.Translation((0.0, 0.05, 0.0))).inverted()
    for ob, _, _ in harness_objects:
        ob.shape_key_clear()
        ob.data.transform(at_tail)
        ob.parent = arm
        ob.parent_type = "BONE"
        ob.parent_bone = BONES[spine3]
        ob.matrix_parent_inverse = Matrix.Identity(4)
# One shape key per exported frame, switched on for its frame only (constant interpolation): the harness steps with the body.
for f in range(len(FRAMES) if not RIGID_HARNESS else 0):
    src = f * EVERY
    base = src * per_frame
    for ob, off, count in harness_objects:
        pts = POINTS[base + off * 3: base + (off + count) * 3].reshape(-1, 3)
        key = ob.shape_key_add(name=f"f{f + 1:04d}", from_mix=False)
        key.data.foreach_set("co", to_blender(pts).reshape(-1))
        key.value = 0.0
        for frame_no, value in ((f, 0.0), (f + 1, 1.0), (f + 2, 0.0)):
            if 1 <= frame_no <= len(FRAMES):
                key.value = value
                key.keyframe_insert("value", frame=frame_no)
        key.value = 0.0
for ob, _, _ in harness_objects:
    if ob.data.shape_keys and ob.data.shape_keys.animation_data:
        for fc in ob.data.shape_keys.animation_data.action.fcurves:
            for kp in fc.keyframe_points:
                kp.interpolation = "CONSTANT"

# ------------------------------------------------------------------ kit --
kit_asset = PAYLOAD["assets"]["Kit"]
kit_mat = image_material("KitAtlas", KIT_TEXTURES / PAYLOAD["materials"]["KitAtlas"]["texture"], (0.3, 0.32, 0.2))
kit_root = trs(np.array(DON["kit"]), [0.0, math.sin(math.radians(-45)), 0.0, math.cos(math.radians(-45))])
LID = [fr.get("lid") for fr in FRAMES]
HANDLE = [fr.get("handle") for fr in FRAMES]


def lid_turn(degrees):
    # Round 20's canister: FultonKitProp.ShowLaunch's lid, thrown open about its hinge pin (local +X).
    a = math.radians(degrees) / 2
    return trs([0, 0, 0], [math.sin(a), 0.0, 0.0, math.cos(a)])


def key_matrices(ob, worlds):
    """Keys `ob` every frame from its world matrices (Blender's frame)."""
    ob.rotation_mode = "QUATERNION"
    for f, w in enumerate(worlds):
        loc, rot, _ = w.decompose()
        ob.location = loc
        ob.rotation_quaternion = rot
        ob.keyframe_insert("location", frame=f + 1)
        ob.keyframe_insert("rotation_quaternion", frame=f + 1)


kit_objects = {}
for part in kit_asset["parts"]:
    m = part["mesh"]
    P = np.array(m["positions"], np.float32).reshape(-1, 3)
    T = np.array(m["indices"], np.int32).reshape(-1, 3)
    UV = np.array(m["uv"], np.float32).reshape(-1, 2)
    local = trs(part["position"], part["rotation"])
    if part["name"] == "Flap":
        a = math.radians(222.0) / 2
        local = local @ trs([0, 0, 0], [0.0, 0.0, math.sin(a), math.cos(a)])
    elif part["name"] == "Lid" and LID[0] is None:
        local = local @ lid_turn(253.0)
    # Each part an object of its own at its place on the kit (its mesh in its own frame): the lid and the handle move.
    ob = make_object(f"Kit_{part['name']}", to_blender(P), T, UV, kit_mat)
    ob.matrix_world = bmat(kit_root @ local)
    kit_objects[part["name"]] = (ob, part)

if LID[0] is not None and "Lid" in kit_objects:
    # Round 23: the launch pull: shut until the launch, then thrown open (MotionExport's lid, degrees a frame).
    ob, part = kit_objects["Lid"]
    key_matrices(ob, [bmat(kit_root @ trs(part["position"], part["rotation"]) @ lid_turn(d)) for d in LID])
if HANDLE[0] is not None and "LaunchHandle" in kit_objects:
    # Round 23: the launch handle out of its housing with the hand (along the kit's -X, metres a frame).
    ob, part = kit_objects["LaunchHandle"]
    p0 = np.array(part["position"], dtype=float)
    key_matrices(ob, [bmat(kit_root @ trs(p0 - np.array([h, 0.0, 0.0]), part["rotation"])) for h in HANDLE])

TAKE = next((e["t"] for e in DON.get("events", []) if e["name"] == "take"), None)


def take_frame():
    return next((f + 1 for f, fr in enumerate(FRAMES) if fr["t"] > TAKE), len(FRAMES) + 1)


def key_shown(ob, from_frame):
    """`ob` hidden until `from_frame` (or from it, when shown_after is false): keyed on the viewport and the render."""
    for frame_no, hidden in ((1, True), (from_frame, False)):
        if 1 <= frame_no <= len(FRAMES):
            ob.hide_viewport = hidden
            ob.hide_render = hidden
            ob.keyframe_insert("hide_viewport", frame=frame_no)
            ob.keyframe_insert("hide_render", frame=frame_no)


for name in DON.get("kitHide", []):
    # Round 23: the clip the player takes, on the can until the hand takes it.
    if name in kit_objects and TAKE is not None:
        ob = kit_objects[name][0]
        for frame_no, hidden in ((1, False), (take_frame(), True)):
            if 1 <= frame_no <= len(FRAMES):
                ob.hide_viewport = hidden
                ob.hide_render = hidden
                ob.keyframe_insert("hide_viewport", frame=frame_no)
                ob.keyframe_insert("hide_render", frame=frame_no)

# --------------------------------------------------------------- ground --
bm = bmesh.new()
MOVING_SITE = any(any(abs(v) > 1e-4 for v in fr.get("site", (0, 0, 0))) for fr in FRAMES)
bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=4000 if MOVING_SITE else 20)
gme = bpy.data.meshes.new("Ground")
bm.to_mesh(gme)
ground_mat = bpy.data.materials.new("Ground")
ground_mat.diffuse_color = (0.38, 0.4, 0.32, 1)
gme.materials.append(ground_mat)
ground = bpy.data.objects.new("Ground", gme)
ground.location.z = -0.002
scene.collection.objects.link(ground)

# -------------------------------------------- the scenes' carabiner, line, site --
def key_object(ob, channels):
    """Keys `ob` every frame: {data path: per-frame tuples}."""
    ob.animation_data_create()
    act = bpy.data.actions.new(ob.name + "Action")
    ob.animation_data.action = act
    xs = np.arange(1, len(FRAMES) + 1, dtype=float)
    for path, values in channels.items():
        values = np.asarray(values, dtype=float)
        for k in range(values.shape[1]):
            fc = act.fcurves.new(path, index=k)
            fc.keyframe_points.add(len(FRAMES))
            data = np.empty(2 * len(FRAMES))
            data[0::2] = xs
            data[1::2] = values[:, k]
            fc.keyframe_points.foreach_set("co", data)
            fc.update()


def continuous(quats):
    out = []
    for q in quats:
        if out and q.dot(out[-1]) < 0:
            q = -q
        out.append(q)
    return [(q.w, q.x, q.y, q.z) for q in out]


if "clip" in FRAMES[0]:
    part = next(p for p in harness_asset["parts"] if p["name"] == "Clip")
    m = part["mesh"]
    clip = make_object("Carabiner", to_blender(np.array(m["positions"], np.float32).reshape(-1, 3)),
                       np.array(m["indices"], np.int32).reshape(-1, 3), np.array(m["uv"], np.float32).reshape(-1, 2), harness_mat)
    clip.rotation_mode = "QUATERNION"
    worlds = [bmat(trs(fr["clip"][0], fr["clip"][1])) for fr in FRAMES]
    key_object(clip, {"location": [tuple(w.translation) for w in worlds], "rotation_quaternion": continuous([w.to_quaternion() for w in worlds])})
    if TAKE is not None:
        # Round 23: the harness's carabiner from the take (until then it is the kit's, hanging on the can).
        key_shown(clip, take_frame())

if "lineEye" in FRAMES[0]:
    # The line from the carabiner's eye toward where it goes (the balloon, the aircraft, the hatch), shown up to 15 m.
    sides = 8
    verts = [(0.006 * math.cos(2 * math.pi * k / sides), 0.006 * math.sin(2 * math.pi * k / sides), z) for z in (0.0, 1.0) for k in range(sides)]
    faces = [(k, (k + 1) % sides, sides + (k + 1) % sides, sides + k) for k in range(sides)]
    lme = bpy.data.meshes.new("Line")
    lme.from_pydata(verts, [], faces)
    line_mat = bpy.data.materials.new("Line")
    line_mat.diffuse_color = (0.12, 0.11, 0.09, 1)
    lme.materials.append(line_mat)
    line = bpy.data.objects.new("Line", lme)
    scene.collection.objects.link(line)
    line.rotation_mode = "QUATERNION"
    eyes, turns, lengths = [], [], []
    for fr in FRAMES:
        e = Vector(to_blender(np.array([fr["lineEye"]]))[0])
        u = Vector(to_blender(np.array([fr["lineUpper"]]))[0])
        d = u - e
        eyes.append(tuple(e))
        turns.append(Vector((0.0, 0.0, 1.0)).rotation_difference(d.normalized()))
        lengths.append((1.0, 1.0, min(d.length, 15.0)))
    key_object(line, {"location": eyes, "rotation_quaternion": continuous(turns), "scale": lengths})

if MOVING_SITE:
    # In place: the chest ring stays where it was at the catch; the ground and the kit go away under it.
    site = bpy.data.objects.new("Site", None)
    scene.collection.objects.link(site)
    for ob in [ground] + [o for o in bpy.data.objects if o.name.startswith("Kit_")]:
        ob.parent = site
    key_object(site, {"location": [tuple(to_blender(np.array([fr["site"]]))[0]) for fr in FRAMES]})

# -------------------------------------------------------------- cameras --
def camera(name, fov_degrees):
    data = bpy.data.cameras.new(name)
    data.sensor_fit = "VERTICAL"
    data.lens_unit = "FOV"
    data.angle = math.radians(fov_degrees)
    data.clip_start = 0.02
    ob = bpy.data.objects.new(name, data)
    scene.collection.objects.link(ob)
    ob.rotation_mode = "QUATERNION"
    return ob


def look_quaternion(eye_u, direction_u):
    eye = Vector((eye_u[0], eye_u[2], eye_u[1]))
    d = Vector((direction_u[0], direction_u[2], direction_u[1])).normalized()
    return eye, d.to_track_quat("-Z", "Y")


fp = camera("FirstPerson", 75)
for f, frame in enumerate(FRAMES):
    eye, q = look_quaternion(frame["eye"], frame["view"])
    fp.location = eye
    fp.rotation_quaternion = q
    fp.keyframe_insert("location", frame=f + 1)
    fp.keyframe_insert("rotation_quaternion", frame=f + 1)
def look_up_quaternion(eye_u, look_u, up_u):
    """A camera at eye_u looking along look_u with up_u as its up (Unity's axes), as Unity's LookRotation(look, up)."""
    eye = Vector((eye_u[0], eye_u[2], eye_u[1]))
    f = Vector((look_u[0], look_u[2], look_u[1])).normalized()
    u = Vector((up_u[0], up_u[2], up_u[1]))
    r = f.cross(u)
    if r.length < 1e-6:
        return look_quaternion(eye_u, look_u)
    r.normalize()
    u2 = r.cross(f).normalized()
    return eye, Matrix((r, u2, -f)).transposed().to_quaternion()


# The aircraft camera (round 17), when the scene has it: its close-up and its wide lens, each frame (plan-export --scene).
for key, name in (("acam", "AircraftCam"), ("acamWide", "AircraftCamWide")):
    if key not in FRAMES[0]:
        continue
    ac = camera(name, 50)
    for f, frame in enumerate(FRAMES):
        position, look, up, fov, _distance = frame[key]
        ac.location, ac.rotation_quaternion = look_up_quaternion(position, look, up)
        ac.data.angle = math.radians(fov)
        ac.keyframe_insert("location", frame=f + 1)
        ac.keyframe_insert("rotation_quaternion", frame=f + 1)
        ac.data.keyframe_insert("lens", frame=f + 1)
    ac.data.clip_end = 5000.0
side = camera("Side", 40)
side.location, side.rotation_quaternion = look_quaternion([2.6, 1.1, 0.25], [-1.0, -0.05, 0.0])
front = camera("Front", 40)
front.location, front.rotation_quaternion = look_quaternion([-1.6, 1.2, 2.3], [0.6, -0.1, -0.8])
scene.camera = side

scene.frame_set(1)
bpy.ops.wm.save_as_mainfile(filepath=str(OUT), compress=True)
print(f"saved {OUT}: {SCENE} (action {ACTION}), {len(BONES)} bones, {len(FRAMES)} frames at {FPS} fps, {len(OUTFIT) + len(GEAR)} meshes, {len(harness_objects)} harness parts"
      f"{' (worn on Spine3)' if RIGID_HARNESS else ''}")
