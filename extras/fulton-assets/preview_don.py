"""The suit-up (FultonDonning) on EFT's real character: the plugin's own pose and harness (plan-export --don)
on the skinned meshes of your own install, at the kit, frame by frame, seen from the first-person eye and from
outside. Development only: the meshes come from your game files (body/extract_eft_character.py,
body/gear_from_glb.py) and nothing here is shipped.

    blender -b -P preview_don.py -- --don don.json --meshes <dir> --payload fulton_props.json --textures <fulton textures dir>
        --out <dir> [--views fp,tp,side,front (also kit; bag, bagside without the character)] [--fov 75] [--res 960x540] [--every 1] [--frames 0,12,30]
        [--outfit Tshirt_usec_CryeAC_lod0,Pants_usec_CryeAC_lod0,USEC_head_1_lod0_base] [--gear gear_vest_lv119,gear_helmet_exfil]
        [--char-textures <dir>] [--fp-headgear]

don.json comes with don.f32 beside it: every point of the harness, world, for every frame (the payload's
harness parts in order, without the carabiner, which stays on the line at the kit until the clip-in). The kit
is the payload's own, open, its bag straight ahead of the spot as the suit-up has it. Views: "fp" is the first
person with the body drawn as the plugin draws it while it poses the body (head off, headgear hidden unless
--fp-headgear), "tp" a camera behind and to the left, "side" from the right and "front" from in front and to the
left. Writes <view>_<frame>.png, frames.json (per frame: time, the pose's weight, holds, look, grip
errors and wrist bends; the last two mean something only where the weight is 1, while the pose takes the
body and hands it back they are measured against holds it is letting go of) and, with ffmpeg on the path,
<view>.mp4 and a 2 x 2 grid.mp4 (at the suit-up's rate, or 2 frames a second for picked frames).

Round 23: also plan-export --motion's files (the launch pull, the clip-in at the kit): the lid shut until the launch and
thrown open with it (`lid`), the launch handle out of its housing (`handle`), and at the clip-in the clip the player takes
gone from the can from the take (`kitHide`), the harness's carabiner where the motion has it (`clip`) and its lead from
the can (`lineEye` to `lineUpper`).
"""
import bpy
import bmesh
import json
import math
import subprocess
import sys
from pathlib import Path

import numpy as np
from mathutils import Matrix, Vector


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
OUT = Path(arg("--out", "don_preview"))
OUT.mkdir(parents=True, exist_ok=True)
VIEWS = arg("--views", "fp,tp,side,front").split(",")
FOV = float(arg("--fov", "75"))
W, H = (int(v) for v in arg("--res", "960x540").split("x"))
EVERY = int(arg("--every", "1"))
FRAMES = [int(v) for v in arg("--frames", "").split(",") if v]
OUTFIT = arg("--outfit", "Tshirt_usec_CryeAC_lod0,Pants_usec_CryeAC_lod0,USEC_head_1_lod0_base").split(",")
GEAR = [g for g in arg("--gear", "").split(",") if g]
FP_HEADGEAR = "--fp-headgear" in sys.argv
BONES = DON["bones"]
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


def to_blender(points):
    return np.ascontiguousarray(points[:, [0, 2, 1]])


def bvec(p):
    return Vector((p[0], p[2], p[1]))


def bmat(m_unity):
    return SWAP @ Matrix(m_unity.tolist()) @ SWAP


bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
shading = scene.display.shading
shading.light = "STUDIO"
shading.color_type = "TEXTURE"
shading.show_backface_culling = True
shading.show_shadows = False
shading.show_cavity = True
shading.cavity_type = "WORLD"
scene.display.light_direction = (0.45, -0.35, 0.82)
scene.render.resolution_x, scene.render.resolution_y = W, H
scene.render.image_settings.file_format = "PNG"
scene.world = bpy.data.worlds.new("Sky")
scene.world.color = (0.56, 0.66, 0.78)
scene.view_settings.view_transform = "Standard"
scene.display.render_aa = "8"


def image_material(name, image_path, rgb=(0.6, 0.6, 0.6)):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.use_backface_culling = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    mat.diffuse_color = (*rgb, 1)
    if image_path and Path(image_path).exists():
        tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(str(image_path))
        tex.image.alpha_mode = "NONE"
        mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        mat.node_tree.nodes.active = tex
    return mat


def make_object(name, verts_b, tris, uvs, material):
    me = bpy.data.meshes.new(name)
    tris_b = tris[:, ::-1]
    me.vertices.add(len(verts_b))
    me.vertices.foreach_set("co", verts_b.reshape(-1))
    me.loops.add(len(tris_b) * 3)
    me.loops.foreach_set("vertex_index", tris_b.reshape(-1).astype(np.int32))
    me.polygons.add(len(tris_b))
    me.polygons.foreach_set("loop_start", np.arange(0, len(tris_b) * 3, 3, dtype=np.int32))
    me.polygons.foreach_set("loop_total", np.full(len(tris_b), 3, dtype=np.int32))
    me.update(calc_edges=True)
    if uvs is not None:
        layer = me.uv_layers.new(name="UV")
        layer.data.foreach_set("uv", uvs[tris_b.reshape(-1)].reshape(-1))
    me.polygons.foreach_set("use_smooth", np.ones(len(tris_b), dtype=bool))
    me.materials.append(material)
    obj = bpy.data.objects.new(name, me)
    scene.collection.objects.link(obj)
    return obj


class Skinned:
    def __init__(self, npz, texture, rgb):
        d = np.load(npz)
        self.name = Path(npz).stem
        self.V = np.concatenate([d["V"], np.ones((len(d["V"]), 1), np.float32)], 1)
        self.BI = d["BI"]
        self.BW = d["BW"]
        self.BP = d["BP"]
        self.bones = [str(b).split("/")[-1] for b in d["bones"]]
        self.index = [BONES.index(b) for b in self.bones]
        self.obj = make_object(self.name, to_blender(self.V[:, :3]), d["T"], d["UV"], image_material(self.name, texture, rgb))

    def pose(self, mats):
        m = np.array([mats[i] for i in self.index]) @ self.BP
        out = np.zeros((len(self.V), 4))
        for j in range(4):
            w = self.BW[:, j]
            sel = w > 0
            out[sel] += w[sel, None] * np.einsum("nij,nj->ni", m[self.BI[sel, j]], self.V[sel])
        self.world = out[:, :3]
        self.obj.data.vertices.foreach_set("co", to_blender(self.world).reshape(-1))
        self.obj.data.update()


TEX = {"Tshirt": "Tshirt_usec_CryeAC_d.png", "Pants": "Pants_usec_CryeAC_d.png", "USEC_head": "USEC_head_1_d.png"}
character = {}
for name in OUTFIT:
    texture = next((CHAR_TEXTURES / f for k, f in TEX.items() if name.startswith(k)), None)
    character[name] = Skinned(MESHES / f"{name}.npz", texture, (0.45, 0.45, 0.4))
for name in GEAR:
    rgb = (0.09, 0.09, 0.085) if "helmet" in name else (0.13, 0.13, 0.11)
    character[name] = Skinned(MESHES / f"{name}.npz", None, rgb)
HEAD = [n for n in character if "head" in n.lower() and "helmet" not in n.lower()]
HEADGEAR = [n for n in character if "helmet" in n.lower()]

# ---------------------------------------------------------------- harness --
harness_asset = PAYLOAD["assets"]["Harness"]
harness_mat = image_material("HarnessAtlas", TEXTURES / PAYLOAD["materials"]["HarnessAtlas"]["texture"], (0.3, 0.3, 0.25))
harness = []
offset = 0
by_name = {p["name"]: p for p in harness_asset["parts"]}
for name, count in DON["parts"]:
    m = by_name[name]["mesh"]
    T = np.array(m["indices"], np.int32).reshape(-1, 3)
    UV = np.array(m["uv"], np.float32).reshape(-1, 2)
    obj = make_object(f"Harness_{name}", np.zeros((count, 3), np.float32), T, UV, harness_mat)
    harness.append((name, obj, offset, count))
    offset += count
PER_FRAME = offset * 3
assert len(POINTS) % PER_FRAME == 0, (len(POINTS), PER_FRAME)

# -------------------------------------------------------------------- kit --
kit_asset = PAYLOAD["assets"]["Kit"]
kit_mat = image_material("KitAtlas", KIT_TEXTURES / PAYLOAD["materials"]["KitAtlas"]["texture"], (0.3, 0.32, 0.2))
# The bag's -X side (the lid's) faces the spot: the kit's +X along the suit-up's +Z.
kit_root = trs(np.array(DON["kit"]), [0.0, math.sin(math.radians(-45)), 0.0, math.cos(math.radians(-45))])
kit_parts = {}


def lid_turn(degrees):
    # Round 20's canister: FultonKitProp.ShowLaunch's lid, thrown open about its hinge pin (local +X).
    a = math.radians(degrees) / 2
    return trs([0, 0, 0], [math.sin(a), 0.0, 0.0, math.cos(a)])


def place_part(name, local):
    obj, P = kit_parts[name]
    world = kit_root @ local
    pts = (world[:3, :3] @ P.T).T + world[:3, 3]
    obj.data.vertices.foreach_set("co", to_blender(pts.astype(np.float32)).reshape(-1))
    obj.data.update()


for part in kit_asset["parts"]:
    m = part["mesh"]
    P = np.array(m["positions"], np.float32).reshape(-1, 3)
    T = np.array(m["indices"], np.int32).reshape(-1, 3)
    UV = np.array(m["uv"], np.float32).reshape(-1, 2)
    local = trs(part["position"], part["rotation"])
    if part["name"] == "Flap":
        # FultonKitProp.SetOpen: the lid turned FlapOpenDegrees about its hinge (local +Z), lying open on the ground.
        a = math.radians(222.0) / 2
        local = local @ trs([0, 0, 0], [0.0, 0.0, math.sin(a), math.cos(a)])
    elif part["name"] == "Lid":
        local = local @ lid_turn(253.0)
    obj = make_object(f"Kit_{part['name']}", np.zeros((len(P), 3), np.float32), T, UV, kit_mat)
    kit_parts[part["name"]] = (obj, P)
    place_part(part["name"], local)
KIT_PART = {p["name"]: p for p in kit_asset["parts"]}
TAKE = next((e["t"] for e in DON.get("events", []) if e["name"] == "take"), None)
carabiner = None
lanyard = None
if "clip" in DON["frames"][0]:
    cm = by_name["Clip"]["mesh"]
    CP = np.array(cm["positions"], np.float32).reshape(-1, 3)
    carabiner = (make_object("Carabiner", np.zeros((len(CP), 3), np.float32), np.array(cm["indices"], np.int32).reshape(-1, 3),
                             np.array(cm["uv"], np.float32).reshape(-1, 2), harness_mat), CP)
    lmat = bpy.data.materials.new("Lanyard")
    lmat.diffuse_color = (0.12, 0.11, 0.09, 1)
    lmat.use_nodes = True
    lmat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.12, 0.11, 0.09, 1)
    sides = 8
    verts = [(0.005 * math.cos(2 * math.pi * k / sides), 0.005 * math.sin(2 * math.pi * k / sides), z) for z in (0.0, 1.0) for k in range(sides)]
    faces = [(k, (k + 1) % sides, sides + (k + 1) % sides, sides + k) for k in range(sides)]
    lme = bpy.data.meshes.new("Lanyard")
    lme.from_pydata(verts, [], faces)
    lme.materials.append(lmat)
    lanyard = bpy.data.objects.new("Lanyard", lme)
    scene.collection.objects.link(lanyard)
    lanyard.rotation_mode = "QUATERNION"


def pose_kit(f):
    """Round 23: what the motion moves of the kit, the carabiner and its lead this frame."""
    if "lid" in f and "Lid" in KIT_PART:
        place_part("Lid", trs(KIT_PART["Lid"]["position"], KIT_PART["Lid"]["rotation"]) @ lid_turn(f["lid"]))
    if "handle" in f and "LaunchHandle" in KIT_PART:
        p0 = np.array(KIT_PART["LaunchHandle"]["position"], dtype=float)
        place_part("LaunchHandle", trs(p0 - np.array([f["handle"], 0.0, 0.0]), KIT_PART["LaunchHandle"]["rotation"]))
    taken = TAKE is not None and f["t"] > TAKE
    for name in DON.get("kitHide", []):
        if name in kit_parts:
            kit_parts[name][0].hide_render = taken
    if carabiner is not None:
        obj, CP = carabiner
        world = trs(f["clip"][0], f["clip"][1])
        pts = (world[:3, :3] @ CP.T).T + world[:3, 3]
        obj.data.vertices.foreach_set("co", to_blender(pts.astype(np.float32)).reshape(-1))
        obj.data.update()
        obj.hide_render = not taken
        e, u = bvec(f["lineEye"]), bvec(f["lineUpper"])
        d = u - e
        lanyard.location = e
        lanyard.rotation_quaternion = Vector((0.0, 0.0, 1.0)).rotation_difference(d.normalized())
        lanyard.scale = (1.0, 1.0, d.length)
        lanyard.hide_render = not taken

# ----------------------------------------------------------------- ground --
checker = bpy.data.images.new("GroundChecker", 2, 2)
checker.pixels = [0.36, 0.38, 0.3, 1, 0.42, 0.44, 0.35, 1, 0.42, 0.44, 0.35, 1, 0.36, 0.38, 0.3, 1]
ground_mat = bpy.data.materials.new("Ground")
ground_mat.use_nodes = True
gtex = ground_mat.node_tree.nodes.new("ShaderNodeTexImage")
gtex.image = checker
gtex.interpolation = "Closest"
ground_mat.node_tree.links.new(gtex.outputs["Color"], ground_mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"])
ground_mat.node_tree.nodes.active = gtex
bm = bmesh.new()
bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=500)
gme = bpy.data.meshes.new("Ground")
bm.to_mesh(gme)
uvl = gme.uv_layers.new()
for loop in gme.loops:
    co = gme.vertices[loop.vertex_index].co
    uvl.data[loop.index].uv = (co.x / 1.0, co.y / 1.0)
gme.materials.append(ground_mat)
ground = bpy.data.objects.new("Ground", gme)
ground.location.z = -0.002
scene.collection.objects.link(ground)

cam_data = bpy.data.cameras.new("Cam")
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
cam_data.clip_end = 2000
cam_data.sensor_fit = "VERTICAL"


def look(eye_u, target_u):
    cam.location = bvec(eye_u)
    cam.rotation_euler = (bvec(target_u) - bvec(eye_u)).to_track_quat("-Z", "Y").to_euler()


OUTSIDE = {"kit": ((0.75, 1.05, -0.05), (0.0, 0.32, 0.5), 30),
           "tp": ((-1.5, 1.95, -2.1), (0.0, 1.05, 0.2), 38),
           "side": ((2.5, 1.25, 0.35), (0.0, 1.05, 0.25), 36),
           "front": ((-1.25, 1.55, 2.7), (0.0, 1.1, 0.15), 36),
           # The harness in the kit with the character left out: from beyond the bag and from its right.
           "bag": ((0.25, 1.15, 1.45), (0.0, 0.28, 0.52), 34),
           "bagside": ((1.05, 0.62, 0.62), (0.0, 0.26, 0.52), 40),
           # Round 23: the launch handle on the arming panel close up (without the character, who is all round it), and the
           # can from the left.
           "handle": ((0.42, 0.66, 0.08), (0.03, 0.53, 0.24), 24),
           "left": ((-1.1, 0.95, 0.55), (0.0, 0.6, 0.45), 40)}
NO_BODY = {"bag", "bagside", "handle"}

frames = DON["frames"]
chosen = FRAMES or list(range(0, len(frames), EVERY))
records = []
for k in chosen:
    f = frames[k]
    mats = [trs(p[:3], p[3:]) for p in f["bones"]]
    for c in character.values():
        c.pose(mats)
    block = POINTS[k * PER_FRAME:(k + 1) * PER_FRAME].reshape(-1, 3)
    pose_kit(f)
    for name, obj, start, count in harness:
        obj.data.vertices.foreach_set("co", to_blender(block[start:start + count]).reshape(-1))
        obj.data.update()
    for view in VIEWS:
        everything = [c.obj for c in character.values()] + [o for _, o, _, _ in harness]
        hidden = {c.obj for c in character.values()} if view in NO_BODY else set()
        if view == "fp":
            hidden = {character[n].obj for n in HEAD}
            if not FP_HEADGEAR:
                hidden |= {character[n].obj for n in HEADGEAR}
            cam_data.angle = math.radians(FOV)
            cam_data.clip_start = 0.01
            eye = np.array(f["eye"])
            look(eye, eye + np.array(f["view"]))
        else:
            where, target, fov = OUTSIDE[view]
            cam_data.angle = math.radians(fov)
            cam_data.clip_start = 0.05
            look(np.array(where), np.array(target))
        for obj in everything:
            obj.hide_render = obj in hidden
        scene.render.filepath = str(OUT / f"{view}_{k:04d}.png")
        bpy.ops.render.render(write_still=True)
    records.append({"frame": k, "t": f["t"], "weight": f["weight"], "holds": f["holds"], "look": f["look"], "gripError": f["gripError"], "wrist": f["wrist"]})
    print("DON_FRAME", k, json.dumps(records[-1]))

json.dump(records, open(OUT / "frames.json", "w"), indent=1)
# A run of consecutive frames plays at the suit-up's own rate; a few picked frames at 2 a second.
consecutive = bool(FRAMES) and FRAMES == list(range(FRAMES[0], FRAMES[0] + len(FRAMES)))
fps = DON["fps"] / max(1, EVERY) if not FRAMES or consecutive else 2
try:
    for view in VIEWS:
        subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-framerate", str(fps), "-pattern_type", "glob", "-i", str(OUT / f"{view}_*.png"),
                        "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "20", str(OUT / f"{view}.mp4")], check=True)
    if len(VIEWS) == 4:
        ins = sum((["-i", str(OUT / f"{v}.mp4")] for v in VIEWS), [])
        subprocess.run(["ffmpeg", "-y", "-loglevel", "error"] + ins + ["-filter_complex", "[0:v][1:v]hstack[top];[2:v][3:v]hstack[bot];[top][bot]vstack",
                        "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "21", str(OUT / "grid.mp4")], check=True)
except Exception as e:  # ffmpeg is optional: the frames are the preview
    print("DON_VIDEO_SKIPPED", e)
print("DON_PREVIEW_DONE", OUT)
