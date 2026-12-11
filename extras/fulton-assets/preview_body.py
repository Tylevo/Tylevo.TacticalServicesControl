"""The body on the line on EFT's real character: the plugin's own pose (plan-export --body) on the
skinned meshes of your own install, seen from the first-person eye with what EFT draws there and
from outside. Development only: the meshes come from your game files (body/extract_eft_character.py,
body/gear_from_glb.py) and nothing here is shipped.

    blender -b -P preview_body.py -- --shots shots.json --meshes <dir> --payload fulton_props.json \\
        --textures <fulton textures dir> --out <dir> [--views fp,fpeft,side,front,follow] [--fov 75] [--near 0.01]
        [--outfit Tshirt_usec_CryeAC_lod0,Pants_usec_CryeAC_lod0,USEC_head_1_lod0_base] [--gear gear_vest_lv119,gear_helmet_exfil]
        [--res 960x540] [--only name,name] [--char-textures <dir of the outfit's PNGs>] [--fp-headgear]

Views: "fp" is the first person with the body drawn as the plugin draws it on the line (body and
body armour on, head off; EFT's first-person arms and watch off). Head gear (the helmet) is left as
EFT has it in first person, drawn but seen from inside, where EFT's single-sided shells do not show;
the preview's helmet comes from a GLB export with its inner faces, so it is hidden in first person
unless --fp-headgear is given (its distance from the lens is still measured). "fpeft" is what EFT itself draws
in first person (no torso, no armour, no head: the open waist of the playtests), "side" and "front"
are outside views of the same pose. "follow", "followside" and "followhigh" are the development follow
camera's view (FultonFollowCamera, placed as FultonFollowView does: behind the chest along the look, at
its default distance and height, looking at the chest) with the look along the tow, 90 degrees to its
right, and 45 degrees down. Linear blend skinning with the meshes' own bindposes, as Unity
skins them; back faces culled, as EFT's materials do. Writes one PNG per shot and view and
measurements.json (what is near the lens in each first-person view).
"""
import bpy
import bmesh
import json
import math
import sys
from pathlib import Path

import numpy as np
from mathutils import Matrix, Vector


def arg(name, default=None):
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    return argv[argv.index(name) + 1] if name in argv else default


SHOTS = json.load(open(arg("--shots")))
MESHES = Path(arg("--meshes"))
CHAR_TEXTURES = Path(arg("--char-textures", str(MESHES)))
PAYLOAD = arg("--payload")
TEXTURES = Path(arg("--textures", "."))
OUT = Path(arg("--out", "body_preview"))
OUT.mkdir(parents=True, exist_ok=True)
VIEWS = arg("--views", "fp,side").split(",")
FOV = float(arg("--fov", "75"))
NEAR = float(arg("--near", "0.01"))
OUTFIT = arg("--outfit", "Tshirt_usec_CryeAC_lod0,Pants_usec_CryeAC_lod0,USEC_head_1_lod0_base").split(",")
GEAR = [g for g in arg("--gear", "").split(",") if g]
W, H = (int(v) for v in arg("--res", "960x540").split("x"))
ONLY = set(arg("--only", "").split(",")) - {""}
FP_HEADGEAR = "--fp-headgear" in sys.argv
BONES = SHOTS["bones"]

# Unity (x, y, z) -> Blender (x, z, y): a mirror, so triangles are wound the other way round.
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


# The development follow camera (FultonFollowView, FultonSettings' defaults, FultonFlightPlanner.DefaultHarnessHeight).
FOLLOW_PIVOT_HEIGHT = 1.3
FOLLOW_MIN_PITCH, FOLLOW_MAX_PITCH = -45.0, 75.0
FOLLOW_DISTANCE, FOLLOW_HEIGHT = 3.0, 0.5
HARNESS_HEIGHT = 1.35
FOLLOW_LOOKS = {"follow": (0.0, 10.0), "followside": (90.0, 10.0), "followhigh": (0.0, 45.0)}


def follow_direction(yaw_deg, pitch_deg):
    """FultonFollowView.Direction: yaw from +Z toward +X, pitch positive down, held in its range (Unity's frame)."""
    yaw = math.radians(yaw_deg)
    pitch = math.radians(min(max(pitch_deg, FOLLOW_MIN_PITCH), FOLLOW_MAX_PITCH))
    return np.array([math.sin(yaw) * math.cos(pitch), -math.sin(pitch), math.cos(yaw) * math.cos(pitch)])


# ------------------------------------------------------------------ scene --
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


def image_material(name, image_path, rgb=(0.6, 0.6, 0.6), flip_v=False):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.use_backface_culling = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    mat.diffuse_color = (*rgb, 1)
    if image_path and Path(image_path).exists():
        tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(str(image_path))
        tex.image.alpha_mode = "NONE"  # EFT keeps gloss in the alpha: not transparency
        mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        mat.node_tree.nodes.active = tex
    return mat


def make_object(name, verts_b, tris, uvs, material, flip_v=False):
    me = bpy.data.meshes.new(name)
    tris_b = tris[:, ::-1]  # the mirror's winding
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
        uv = uvs[tris_b.reshape(-1)].copy()
        if flip_v:
            uv[:, 1] = 1.0 - uv[:, 1]
        layer.data.foreach_set("uv", uv.reshape(-1))
    me.polygons.foreach_set("use_smooth", np.ones(len(tris_b), dtype=bool))
    me.materials.append(material)
    obj = bpy.data.objects.new(name, me)
    scene.collection.objects.link(obj)
    return obj


# ------------------------------------------------------------- character --
class Skinned:
    def __init__(self, npz, texture, rgb, flip_v=False):
        d = np.load(npz)
        self.name = Path(npz).stem
        self.V = np.concatenate([d["V"], np.ones((len(d["V"]), 1), np.float32)], 1)
        self.BI = d["BI"]
        self.BW = d["BW"]
        self.BP = d["BP"]
        self.bones = [str(b).split("/")[-1] for b in d["bones"]]
        self.index = [BONES.index(b) for b in self.bones]
        mat = image_material(self.name, texture, rgb)
        self.obj = make_object(self.name, to_blender(self.V[:, :3]), d["T"], d["UV"], mat, flip_v)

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
TORSO = [n for n in character if n.lower().startswith("tshirt") or n.lower().startswith("top") or "vest" in n.lower()]

# ---------------------------------------------------------------- harness --
payload = json.load(open(PAYLOAD))
harness_asset = payload["assets"]["Harness"]
harness_mat = image_material("HarnessAtlas", TEXTURES / payload["materials"]["HarnessAtlas"]["texture"], (0.3, 0.3, 0.25))
harness_parts = []
FIT = SHOTS.get("fit", [1.0, 1.0, 1.0])
RIGID = {"Ring", "GripLeft", "GripRight", "Clip"}


def fit_apply(p):
    """FultonHarnessFit.Apply: the harness widened and deepened over the outfit (harness frame, Unity axes)."""
    side, front, back = FIT
    x = np.clip((p[:, 1] - 0.14) / (0.24 - 0.14), 0.0, 1.0)
    shoulders = x * x * (3 - 2 * x)
    s = side + (1 - side) * shoulders
    depth = np.where(p[:, 2] >= 0.02, front, back)
    depth = depth + (1 - depth) * shoulders
    return np.stack([p[:, 0] * s, p[:, 1], 0.02 + (p[:, 2] - 0.02) * depth], 1)


for part in harness_asset["parts"]:
    m = part["mesh"]
    P = np.array(m["positions"], np.float32).reshape(-1, 3)
    R = qmat(part["rotation"])
    pivot = np.array(part["position"], np.float64)
    if part["name"] in RIGID:
        # FultonHarnessProp.Apply: a rigid part rides on the fitted strap where it is fastened, moved and
        # turned with it (plan-export computes it with FultonHarnessFit.Rigid); the carabiner is placed per shot.
        placed = SHOTS.get("rigid", {}).get(part["name"])
        if placed is not None:
            part = dict(part, position=list(placed[0]), rotation=list(placed[1]))
        else:
            part = dict(part, position=list(fit_apply(pivot[None, :])[0]))
    else:
        P = ((R.T @ (fit_apply((R @ P.T).T + pivot) - pivot).T).T).astype(np.float32)
    T = np.array(m["indices"], np.int32).reshape(-1, 3)
    UV = np.array(m["uv"], np.float32).reshape(-1, 2)
    obj = make_object(f"Harness_{part['name']}", to_blender(P), T, UV, harness_mat)
    harness_parts.append((part, obj, P))

line_mat = image_material("Line", None, (0.86, 0.82, 0.62))
line_obj = None


def place_line(a, b):
    global line_obj
    if line_obj is not None:
        bpy.data.objects.remove(line_obj, do_unlink=True)
    bm = bmesh.new()
    a, b = bvec(a), bvec(b)
    d = b - a
    rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=10, radius1=0.006, radius2=0.006, depth=d.length,
                          matrix=Matrix.Translation((a + b) / 2) @ rot)
    me = bpy.data.meshes.new("Line")
    bm.to_mesh(me)
    me.materials.append(line_mat)
    line_obj = bpy.data.objects.new("Line", me)
    scene.collection.objects.link(line_obj)


# Ground: 5 m checks.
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
bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=2000)
gme = bpy.data.meshes.new("Ground")
bm.to_mesh(gme)
uvl = gme.uv_layers.new()
for loop in gme.loops:
    co = gme.vertices[loop.vertex_index].co
    uvl.data[loop.index].uv = (co.x / 10.0, co.y / 10.0)
gme.materials.append(ground_mat)
ground = bpy.data.objects.new("Ground", gme)
scene.collection.objects.link(ground)

cam_data = bpy.data.cameras.new("Cam")
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
cam_data.clip_end = 5000


def look(eye_b, direction_b, up=Vector((0, 0, 1))):
    cam.location = eye_b
    cam.rotation_euler = direction_b.to_track_quat("-Z", "Y").to_euler()


def set_visible(objects, hidden):
    for obj in objects:
        obj.hide_render = obj in hidden


def near_lens(eye_u, view_u, meshes):
    """What of each drawn mesh is near the lens: nearest point, and points in the view's frustum closer than 5, 8 and 12 cm."""
    f = np.array(view_u) / np.linalg.norm(view_u)
    up = np.array([0.0, 1.0, 0.0])
    r = np.cross(up, f)
    r /= np.linalg.norm(r)
    u = np.cross(f, r)
    tan_v = math.tan(math.radians(FOV) / 2)
    tan_h = tan_v * W / H
    report = {}
    for name, pts in meshes.items():
        d = pts - eye_u
        z = d @ f
        x = d @ r
        y = d @ u
        inside = (z > 0) & (np.abs(x) <= z * tan_h) & (np.abs(y) <= z * tan_v)
        dist = np.linalg.norm(d, axis=1)
        rep = {"nearest_m": round(float(dist.min()), 3)}
        if inside.any():
            rep["nearest_in_view_m"] = round(float(dist[inside].min()), 3)
            rep["nearest_in_view_depth_m"] = round(float(z[inside].min()), 3)
        for k in (0.05, 0.08, 0.12):
            rep[f"in_view_closer_than_{int(k * 100)}cm"] = int((inside & (z < k)).sum())
        report[name] = rep
    return report


# ----------------------------------------------------------------- render --
measurements = []
all_objects = [c.obj for c in character.values()] + [o for _, o, _ in harness_parts] + [ground]
for shot in SHOTS["shots"]:
    if ONLY and shot["name"] not in ONLY:
        continue
    mats = [trs(p[:3], p[3:]) for p in shot["pose"]]
    for c in character.values():
        c.pose(mats)
    hm = trs(shot["harness"][0], shot["harness"][1])
    clip_m = trs(shot["clip"][0], shot["clip"][1])
    harness_world = {}
    for part, obj, P in harness_parts:
        if part["name"] == "Clip":
            m = clip_m
        else:
            m = hm @ trs(part["position"], part["rotation"])
        obj.matrix_world = bmat(m)
        harness_world[f"harness_{part['name']}"] = (m[:3, :3] @ P.T).T + m[:3, 3]
    place_line(shot["lineEye"], shot["lineUpper"])
    eye = np.array(shot["eye"])
    view = np.array(shot["view"])
    record = {"name": shot["name"], "tau": shot["tau"], "phase": shot["phase"], "look": shot["look"],
              "grip_error_m": shot["gripError"], "elbow_deg": shot["elbow"], "wrist_deg": shot["wrist"], "head_deg": shot["head"]}
    spine3 = np.array(shot["pose"][BONES.index("Base HumanSpine3")][:3])
    body_q = shot["body"]
    right = qmat(body_q) @ np.array([1.0, 0, 0])
    up = qmat(body_q) @ np.array([0, 1.0, 0])
    fwd = qmat(body_q) @ np.array([0, 0, 1.0])
    for view_name in VIEWS:
        objects = all_objects + ([line_obj] if line_obj else [])
        if view_name in ("fp", "fpeft"):
            hidden = {character[n].obj for n in HEAD}
            if view_name == "fpeft":
                hidden |= {character[n].obj for n in TORSO}
            measured = set(hidden)
            if not FP_HEADGEAR:
                hidden |= {character[n].obj for n in HEADGEAR}
            set_visible(objects, hidden)
            cam_data.sensor_fit = "VERTICAL"
            cam_data.angle = math.radians(FOV)
            cam_data.clip_start = NEAR
            look(bvec(eye), bvec(view))
            drawn = {n: c.world for n, c in character.items() if c.obj not in measured}
            drawn.update(harness_world)
            record[view_name] = near_lens(eye, view, drawn)
        elif view_name in FOLLOW_LOOKS:
            # The player's feet are the harness height under the ring on the carried path (the tow carries them
            # there); the pivot is the follow camera's height above them. Nothing in the way up on the line.
            set_visible(objects, set())
            cam_data.sensor_fit = "VERTICAL"
            cam_data.angle = math.radians(FOV)
            cam_data.clip_start = 0.05
            ring = np.array(shot["ring"])
            pivot = ring + np.array([0, FOLLOW_PIVOT_HEIGHT - HARNESS_HEIGHT, 0])
            towards = np.array(shot["lineUpper"]) - ring
            tow_yaw = math.degrees(math.atan2(towards[0], towards[2]))
            yaw_offset, pitch = FOLLOW_LOOKS[view_name]
            ahead = follow_direction(tow_yaw + yaw_offset, pitch)
            where = pivot - ahead * FOLLOW_DISTANCE + np.array([0, FOLLOW_HEIGHT, 0])
            look(bvec(where), bvec(pivot - where))
            record[view_name] = {"camera": [round(float(v), 3) for v in where], "pivot": [round(float(v), 3) for v in pivot],
                                 "distance_m": round(float(np.linalg.norm(pivot - where)), 3)}
        else:
            set_visible(objects, set())
            cam_data.sensor_fit = "VERTICAL"
            cam_data.angle = math.radians(32)
            cam_data.clip_start = 0.05
            if view_name == "side":
                target = spine3 - up * 0.25
                where = target + right * 2.6 + fwd * 0.4
            elif view_name == "front":
                target = spine3 - up * 0.25
                where = target + fwd * 2.6 + right * 0.5 + up * 0.3
            elif view_name == "hands":
                # Close on the hands and handles, from in front of the chest and a little to the right.
                palms = [np.array(shot["pose"][BONES.index(f"Base Human{s}Palm")][:3]) for s in "LR"]
                target = (palms[0] + palms[1]) / 2
                where = target + fwd * 0.75 + up * 0.2 + right * 0.25
                cam_data.angle = math.radians(40)
            else:  # "back3q"
                target = spine3 - up * 0.2
                where = target - fwd * 2.2 + right * 1.2 + up * 0.6
            look(bvec(where), bvec(target - where))
        scene.render.filepath = str(OUT / f"{shot['name']}_{view_name}.png")
        bpy.ops.render.render(write_still=True)
    measurements.append(record)
    print("BODY_SHOT", json.dumps(record))

json.dump({"fov": FOV, "near": NEAR, "outfit": OUTFIT, "gear": GEAR, "shots": measurements}, open(OUT / "measurements.json", "w"), indent=1)
print("BODY_PREVIEW_DONE", OUT)
