"""Blender preview of one Fulton pickup, driven by the runtime flight plan.

    blender -b --factory-startup --python preview_sequence.py -- \
        <blend_dir> <plan.json> <out_dir> [--times 3,9,14,...]
        [--views side,front,quarter,ground,fp,fpballoon,fpclip,kit,kitwide,clip,lights,abeam,winch]
        [--size 640x360] [--measure-only] [--player-at-site] [--dusk] [--darkness 0..1] [--samples 40]
        [--no-effects] [--neptune <fulton_props.json> <textures_dir>] [--go-around <goaround.json>]
        [--dangle <dangle.json>]

<plan.json> comes from plan-export (the same FultonFlightPlanner code the plugin
runs). The scene mirrors FultonSequence placement:

* the site is the origin and the aircraft heading is +Y (Unity +Z); the player
  braces at the origin facing -Y toward the approach;
* the kit prop sits beside the brace point (FultonSiteValidator.FindKitPropPosition);
* the balloon is the shipped payload mesh, reshaped every frame by fulton_envelope.py (the
  Python mirror of FultonEnvelope / FultonBalloonDeployment): limp fabric comes out of the
  open bag nose first and stands on it, leaning away from the bottle, while the nose fills;
  then the tail slides out and it tips over to level as it lifts off, as in PlaceRisingBalloon,
  growing to full size on the way to its station BALLOON_ABOVE_CATCH above the catch point; it
  sways as in BalloonSway and is released at the catch with the runtime drift (the marker
  flags, which the runtime hangs on the line, are hidden until then);
* the harness is parented to Spine3 facing the body; the line runs kit -> balloon,
  then from the line's carabiner -> balloon after the brace (as in FultonClipIn the view tips
  down, the carabiner rises from the kit to a seat held in the camera's frame, in shot, clicks in
  there and settles into the chest ring as the view comes back up; the fpclip view is the
  player's eye through it), then carabiner -> yoke lock after the catch with the planner's slack
  sag and the snatch kink of FultonTether, sized per point like UpdateWidth, then straight up to
  the hatch through the winch (FultonWinch: the plan's last columns), the first-person views
  fading to black as it reaches the hatch;
* in wind (a plan exported with --lean) the catch point and balloon lean downwind along the
  plan's line direction, the balloon noses into the wind, sways and drifts more, and the
  aircraft flies its approach into the wind (the site's +Z);
* the player root follows the plan's harness point minus the harness height;
* the balloon's night lights (FultonBalloonLights): white strobes on top and under the belly,
  carried with the envelope as it fills, red lamps 9, 18 and 30 m down the line, as bright as
  --darkness (1 under --dusk, otherwise 0) makes them;
* --go-around: the player is away from the kit when the aircraft decides, so it breaks off,
  pulls up over the balloon (flares and landing lights as FultonEffectSchedule.ForGoAround)
  and flies the racetrack round onto the approach again (FultonGoAroundPlanner's frames);
* with the Neptune, its lamps flash and fade as FultonAircraftLights (fulton_effects.py mirrors
  FultonLampPattern), landing lights on for the approach, and flares pop behind the tail after
  the catch as FultonCountermeasures plays the A-10's effect (an approximation built from that
  effect's particle settings: the real one only renders in game).

Unity (x, y, z) maps to Blender (x, z, y). Proxies (labelled in every output):
the aircraft is an IL-76 proportion proxy with the yoke lock at chin level as in
FultonAircraft (the EFT airdrop model only exists inside the game), or with
--neptune the shipped Neptune built from the payload, placed by its CatchPoint
anchor with its tail anchor setting the fairlead, as FultonAircraft does; the
mannequin is a 1.8 m PMC proportion proxy (in game the player's own body stays
upright and animated by EFT).

--dangle (plan-export --dangle, the same FultonDangle code the plugin runs): from the catch the
body is an articulated figure with EFT's proportions hanging from the harness's chest ring as the
body on the line does (FultonDangleRig turns the player's own skeleton the same way), the harness
riding on its chest; views "chase" (third person beside and a little behind it), "snatch" (a
bystander near the kit as the line takes it off the ground) and "fpsnatch" (the player's eye with
the snatch camera: FultonSnatchView swings the view down to the feet and follows them until two
seconds after lift-off, then as "fp").

Writes <out_dir>/<view>_<time>.png and <out_dir>/measurements.json.
"""
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, str(Path(__file__).resolve().parent))
import fulton_effects as FX  # noqa: E402
import fulton_envelope as FE  # noqa: E402

args = sys.argv[sys.argv.index("--") + 1:]
blend_dir, plan_path, out_dir = Path(args[0]), Path(args[1]), Path(args[2])
out_dir.mkdir(parents=True, exist_ok=True)


def option(name, default):
    return args[args.index(name) + 1] if name in args else default


TIMES = [float(t) for t in option("--times", "3,9,11.6,13.85,14,14.3,14.45,14.64,15,16,18.5").split(",")]
VIEWS = option("--views", "side,front,quarter,ground,fp").split(",")
WIDTH, HEIGHT = (int(v) for v in option("--size", "640x360").split("x"))
MEASURE_ONLY = "--measure-only" in args
# --dusk renders in Cycles under a dusk sky, where the aircraft's lamps glow, the beacons and landing
# lights light what they reach and the flares light their smoke; otherwise Workbench (a diagram).
DUSK = "--dusk" in args
ENGINE = "cycles" if DUSK else option("--engine", "workbench")
SAMPLES = int(option("--samples", "40"))
# --no-effects leaves out the aircraft's lamps and flares (fulton_effects.py).
NO_EFFECTS = "--no-effects" in args
# The player waits 1.1 m from the brace point by default; --player-at-site stands them on it
# (the closest a player can be to the kit, for the balloon clearance check).
PLAYER_AT_SITE = "--player-at-site" in args

# Runtime constants mirrored from FultonSequence / FultonSiteValidator / FultonTether.
BALLOON_ABOVE_CATCH = 9.0
KIT_PROP_OFFSET_UNITY = (0.75, 0.0, -0.3)
ATTACH_SLIDE_SECONDS = 0.5
BRACE_POSE_LEVEL = 0.45
BALLOON_RELEASE_VELOCITY_UNITY = (0.0, 10.0, 12.0)
TETHER_SEGMENTS = 28
VIA_SEGMENTS = 6
FAIRLEAD_FRACTION = 0.62
AIRCRAFT_TAIL_Y = -46.6
NEPTUNE = (Path(args[args.index("--neptune") + 1]), Path(args[args.index("--neptune") + 2])) if "--neptune" in args else None
# EFT's skeleton (build_fulton_assets.py EFT_EYE_FROM_SPINE3): the first-person eye is 0.384 m above
# and 0.157 m in front of Spine3, where the harness hangs; the proxy's eye is at 1.62 m standing.
EYE_FROM_SPINE3 = Vector((0.0, -0.157, 0.384))  # the body faces -Y
SPINE3_STANDING_HEIGHT = 1.62 - EYE_FROM_SPINE3.z
BRACE_START_ROOT = Vector((0.0, 0.0, 0.0)) if "--player-at-site" in sys.argv else Vector((-0.6, -0.9, 0.0))
# On a go-around the player is off looking round, 11 m from the kit, when the aircraft decides.
GO_AROUND_PLAYER_ROOT = Vector((-9.0, -6.5, 0.0))
KIT_MOUTH_HEIGHT = 0.26          # FultonKitProp.AuthoredMouthHeight
STOW_RING_CLEARANCE = 0.03       # FultonSequence.StowRingClearance
ENVELOPE_CENTRE_Z = (FE.NOSE_Z + FE.TAIL_Z) * 0.5  # FultonSequence.EnvelopeCentreZ
FULL_SWAY_LINE_METERS = 20.0
PAYLOAD = (Path(args[args.index("--payload") + 1]), Path(args[args.index("--payload") + 2])) if "--payload" in args else NEPTUNE
# How dark it is for the balloon's lights (FultonLampPattern.Darkness): night under --dusk.
DARKNESS = float(option("--darkness", "1" if DUSK else "0"))
# plan-export --go-around: the break-off and racetrack round for one more pass.
GO_AROUND = json.loads(Path(option("--go-around", "")).read_text()) if "--go-around" in args else None
BALLOON_DIAMETER = 2.3           # FultonBalloonProp.Diameter
# plan-export --dangle: the body on the line (FultonDangle), sampled from the catch.
DANGLE = json.loads(Path(option("--dangle", "")).read_text()) if "--dangle" in args else None

plan = json.loads(plan_path.read_text())
FRAMES = plan["frames"]
FPS = plan["fps"]
PRE_CATCH = plan["preCatch"]
KIT_END = plan["kitDeploy"]
RISE = plan["balloonRise"]
RISE_END = FE.rise_end_time(KIT_END, RISE)
APPEAR = FE.appear_time(KIT_END)
LIFT_OFF = FE.lift_off_time(KIT_END, RISE)
BRACE_TIME = PRE_CATCH - plan["braceLead"]
CATCH_HEIGHT = plan["catchHeight"]
HARNESS_HEIGHT = plan["harnessHeight"]
TAUT_TIME = PRE_CATCH + plan["tautTime"]
TOW_END = PRE_CATCH + plan["tow"]
WINCH_END = TOW_END + plan.get("winchSeconds", 0.0)
# Wind (plan-export --lean): the catch point and balloon station lean downwind along the line.
LEAN = plan.get("lean", 0.0)
CATCH_Z = plan.get("catchZ", 0.0)
LINE_DIR = plan.get("lineDir", [0.0, 1.0, 0.0])
# FultonWindMath.LeanDegrees (28 s^1.5) inverted: the wind strength that leans the line this far,
# blowing straight down the approach (toward the site's -Z: the aircraft flies into it).
WIND_STRENGTH = (LEAN / 28.0) ** (2.0 / 3.0) if LEAN > 0.0 else 0.0
WINDY = WIND_STRENGTH > 0.12     # FultonWindMath.CalmStrength
WIND_SWAY_SCALE = 1.0 + 1.2 * min(1.0, WIND_STRENGTH)
# With a go-around the first pass breaks off: nothing is caught in the window rendered.
if GO_AROUND is not None:
    GA_FRAMES = GO_AROUND["frames"]
    GA_START = PRE_CATCH - GO_AROUND["breakOff"]
    GA_OVERHEAD = GA_START + GO_AROUND["balloonSeconds"]
    GA_NEW_CATCH = GA_START + GO_AROUND["secondsToNewCatch"]
    CAUGHT_AT = math.inf
else:
    CAUGHT_AT = PRE_CATCH


def u2b(x, y, z):
    return Vector((x, z, y))


def plan_sample(t):
    f = max(0.0, min(t * FPS, len(FRAMES) - 1.0001))
    i = int(f)
    a, b, w = FRAMES[i], FRAMES[i + 1], f - int(f)
    v = [a[k] + (b[k] - a[k]) * w for k in range(len(a))]
    return {
        "air": u2b(v[1], v[2], v[3]),
        "harness": u2b(v[4], v[5], v[6]),
        "slack": v[7],
        "lift": v[8],
        "taut": v[9] > 0.5,
        "air_velocity": u2b(0.0, v[10], v[11]),
        # Plans exported before the arrival leg have no presence column: the aircraft appeared
        # when the balloon was up.
        "air_present": v[12] > 0.5 if len(v) > 12 else t >= RISE_END,
        # FultonWinch.Fade and the line's upper end (the yoke lock, then the hatch) from round 7 on.
        "fade": v[13] if len(v) > 13 else 0.0,
        "line_upper": u2b(v[14], v[15], v[16]) if len(v) > 16 else None,
    }


def aircraft_pose(t):
    """The aircraft's yoke lock, rotation and velocity at t: the plan's, or with --go-around the
    break-off, pull-up and racetrack round to the new approach (FultonGoAroundPlan.Sample: heading
    from site +Z toward +X, nose up and right wing down positive), then the final approach."""
    s = plan_sample(t)
    if GO_AROUND is None or t < GA_START:
        v = s["air_velocity"]
        return s["air"], Quaternion((1, 0, 0), math.atan2(v.z, v.y)), v
    k = t - GA_START
    if k <= GA_FRAMES[-1][0]:
        f = min(k * GO_AROUND["fps"], len(GA_FRAMES) - 1.0001)
        i, w = int(f), f - int(f)
        a, b = GA_FRAMES[i], GA_FRAMES[i + 1]
        v = [a[j] + (b[j] - a[j]) * w for j in range(len(a))]
        position = u2b(v[1], v[2], v[3])
        heading, pitch, bank = (math.radians(x) for x in v[4:7])
        speed = v[7]
    else:
        speed = plan["speed"]
        position = u2b(0.0, CATCH_HEIGHT, CATCH_Z - speed * (GA_NEW_CATCH - t))
        heading = pitch = bank = 0.0
    rotation = Quaternion((0, 0, 1), -heading) @ Quaternion((1, 0, 0), pitch) @ Quaternion((0, 1, 0), bank)
    return position, rotation, rotation @ Vector((0.0, speed, 0.0))


def smoothstep(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


def phase_of(t):
    if GO_AROUND is not None and t >= GA_START:
        return "GoAround"
    if t < KIT_END:
        return "Deploying"
    if t < RISE_END:
        return "Inflating"
    if t < BRACE_TIME:
        return "Approaching"
    if t < PRE_CATCH:
        return "Bracing"
    return "Towing"


# ---------------------------------------------------------------- scene --
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
_solid_cache = {}


def solid_material(name, rgb):
    """Material with a tiny solid image so Workbench texture colour mode shows it."""
    if name in _solid_cache:
        return _solid_cache[name]
    image = bpy.data.images.new(f"{name}_px", 4, 4)
    image.pixels = [*rgb, 1.0] * 16
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = image
    mat.node_tree.links.new(tex.outputs["Color"], nodes["Principled BSDF"].inputs["Base Color"])
    nodes.active = tex
    mat.diffuse_color = (*rgb, 1.0)
    _solid_cache[name] = mat
    return mat


def mesh_object(name, bm, material, parent=None):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(material)
    for poly in me.polygons:
        poly.use_smooth = True
    obj = bpy.data.objects.new(name, me)
    scene.collection.objects.link(obj)
    obj.parent = parent
    return obj


def add_box(bm, center, size):
    bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation(center) @ Matrix.Diagonal((*size, 1.0)))


def add_ellipsoid(bm, center, radii, segments=24):
    bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=segments // 2, radius=1.0,
                              matrix=Matrix.Translation(center) @ Matrix.Diagonal((*radii, 1.0)))


def add_cylinder(bm, p1, p2, r1, r2=None, segments=16):
    p1, p2 = Vector(p1), Vector(p2)
    axis = p2 - p1
    rot = axis.to_track_quat("Z", "Y").to_matrix().to_4x4()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=segments, radius1=r1, radius2=r2 if r2 is not None else r1,
                          depth=axis.length, matrix=Matrix.Translation((p1 + p2) / 2) @ rot)


def empty(name, parent=None, location=(0, 0, 0)):
    obj = bpy.data.objects.new(name, None)
    obj.empty_display_size = 0.2
    scene.collection.objects.link(obj)
    obj.parent = parent
    obj.location = location
    return obj


def append_asset(asset, parent):
    path = blend_dir / f"Fulton_{asset}.blend"
    with bpy.data.libraries.load(str(path), link=False) as (src, dst):
        dst.collections = [c for c in src.collections if c == f"Fulton{asset}"]
    col = dst.collections[0]
    scene.collection.children.link(col)
    for obj in col.objects:
        if obj.parent is None:
            obj.parent = parent
    return col


def anchor(col, name):
    # Appended files can share anchor names; Blender suffixes duplicates (.001).
    for obj in col.objects:
        if obj.name.split(".")[0] == f"ANCHOR_{name}":
            return obj.matrix_world.translation.copy()
    raise KeyError(f"{col.name} has no ANCHOR_{name}")


# Ground with 5 m checks, scale posts and trees well outside the corridor.
checker = bpy.data.images.new("GroundChecker", 2, 2)
checker.pixels = [0.36, 0.38, 0.3, 1, 0.42, 0.44, 0.35, 1, 0.42, 0.44, 0.35, 1, 0.36, 0.38, 0.3, 1]
ground_mat = bpy.data.materials.new("Ground")
ground_mat.use_nodes = True
tex = ground_mat.node_tree.nodes.new("ShaderNodeTexImage")
tex.image = checker
tex.interpolation = "Closest"
ground_mat.node_tree.nodes.active = tex
bm = bmesh.new()
bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=1500.0)
uv = bm.loops.layers.uv.new()
for face in bm.faces:
    for loop in face.loops:
        loop[uv].uv = (loop.vert.co.x / 10.0, loop.vert.co.y / 10.0)
mesh_object("Ground", bm, ground_mat)

post_mat = solid_material("Post", (0.85, 0.55, 0.15))
bm = bmesh.new()
for x, y in ((-3, 3), (3, 3), (-3, -3), (3, -3), (0, 10), (0, 30), (0, 60)):
    add_box(bm, Vector((x, y, 1.0)), (0.12, 0.12, 2.0))
mesh_object("ScalePosts", bm, post_mat)
tree_mat = solid_material("Tree", (0.2, 0.3, 0.17))
bm = bmesh.new()
for i, (x, y) in enumerate(((-40, -30), (35, -60), (-55, 40), (45, 25), (-30, 120), (60, 160), (-70, -150), (50, -200))):
    h = 9.0 + (i % 3) * 3.0
    add_cylinder(bm, (x, y, 0.0), (x, y, h), 2.4, 0.2, segments=10)
mesh_object("Trees", bm, tree_mat)

# Mannequin: 1.8 m PMC proportion proxy facing -Y; rebuilt per pose.
player_root = empty("PlayerRoot")
spine3 = empty("Spine3", player_root)
mannequin_parts = []
gear = solid_material("Gear", (0.36, 0.35, 0.27))
plate = solid_material("PlateCarrier", (0.27, 0.29, 0.2))
skin = solid_material("Skin", (0.72, 0.58, 0.48))
boot = solid_material("Boot", (0.12, 0.11, 0.1))


def build_mannequin(pose):
    for obj in mannequin_parts:
        bpy.data.objects.remove(obj, do_unlink=True)
    mannequin_parts.clear()
    drop = (1.0 - pose) * 0.55
    hip_z = 0.92 - drop
    body = bmesh.new()
    legs = bmesh.new()
    for side in (-1, 1):
        hip = Vector((0.11 * side, 0.0, hip_z))
        ankle = Vector((0.11 * side, -0.02, 0.1))
        thigh = shin = 0.43
        d = min((hip - ankle).length, thigh + shin - 1e-3)
        mid = (hip + ankle) / 2
        bend = math.sqrt(max(0.0, thigh * thigh - (d / 2) ** 2))
        knee = mid + Vector((0, -bend, 0))
        add_cylinder(legs, hip, knee, 0.08)
        add_cylinder(legs, knee, ankle, 0.065)
        add_box(legs, Vector((0.11 * side, -0.06, 0.05)), (0.12, 0.28, 0.1))
    add_box(body, Vector((0, 0, hip_z + 0.06)), (0.34, 0.22, 0.2))
    add_box(body, Vector((0, 0, hip_z + 0.38)), (0.36, 0.22, 0.46))
    for side in (-1, 1):
        shoulder = Vector((0.23 * side, 0.0, hip_z + 0.56))
        elbow = shoulder + Vector((0.04 * side, -0.06, -0.28))
        hand = elbow + Vector((-0.01 * side, -0.12, -0.2))
        add_cylinder(body, shoulder, elbow, 0.05)
        add_cylinder(body, elbow, hand, 0.045)
    gear_obj = mesh_object("MannequinBody", body, gear, player_root)
    legs_obj = mesh_object("MannequinLegs", legs, boot, player_root)
    pc = bmesh.new()
    add_box(pc, Vector((0, 0, hip_z + 0.42)), (0.4, 0.3, 0.34))
    plate_obj = mesh_object("MannequinPlateCarrier", pc, plate, player_root)
    head = bmesh.new()
    add_cylinder(head, (0, 0, hip_z + 0.62), (0, 0, hip_z + 0.7), 0.06)
    add_ellipsoid(head, Vector((0, -0.01, hip_z + 0.79)), (0.1, 0.11, 0.12))
    for side in (-1, 1):
        add_ellipsoid(head, Vector((0.24 * side, -0.2, hip_z + 0.1)), (0.045, 0.05, 0.05), 10)
    head_obj = mesh_object("MannequinHead", head, skin, player_root)
    helmet = bmesh.new()
    add_ellipsoid(helmet, Vector((0, 0.0, hip_z + 0.83)), (0.13, 0.14, 0.1))
    helmet_obj = mesh_object("MannequinHelmet", helmet, plate, player_root)
    mannequin_parts.extend([gear_obj, legs_obj, plate_obj, head_obj, helmet_obj])
    spine3.location = (0, 0, SPINE3_STANDING_HEIGHT - drop)
    return head_obj, helmet_obj


# The body on the line: an articulated figure with EFT's proportions, posed per frame from the dangle.
figure_parts = []
figure_segments = []   # (object, start joint, end joint, kind)
figure_head = figure_helmet = None
if DANGLE is not None:
    DJ = {name: i for i, name in enumerate(DANGLE["joints"])}
    DFRAMES = DANGLE["frames"]
    DFPS = DANGLE["fps"]
    D_LIFT_OFF = DANGLE["liftOffTime"]


def dangle_sample(tau):
    """FultonDanglePlan.Sample at `tau` seconds after the catch: joints and the body's axes (Blender), weight."""
    f = max(0.0, min(tau * DFPS, len(DFRAMES) - 1.0001))
    i, w = int(f), f - int(f)
    a, b = DFRAMES[i], DFRAMES[i + 1]
    qa = Quaternion((a[8], a[5], a[6], a[7]))
    qb = Quaternion((b[8], b[5], b[6], b[7]))
    if qa.dot(qb) < 0.0:
        qb.negate()
    q = qa.slerp(qb, w)
    v = [a[k] + (b[k] - a[k]) * w for k in range(len(a))]
    joints = {name: u2b(*v[9 + 3 * j: 12 + 3 * j]) for name, j in DJ.items()}
    axis = lambda x, y, z: u2b(*(q @ Vector((x, y, z))))
    return {"tau": tau, "weight": v[1], "ring": u2b(v[2], v[3], v[4]), "joints": joints,
            "right": axis(1, 0, 0), "up": axis(0, 1, 0), "forward": axis(0, 0, 1)}


def build_figure():
    """Segments built along +Z from their start joint; torso parts in the body frame (x right, y forward, z up)."""
    global figure_head, figure_helmet
    first = dangle_sample(0.0)["joints"]

    def segment(name, start, end, radius, material, kind="limb"):
        bm = bmesh.new()
        length = (first[end] - first[start]).length
        add_cylinder(bm, (0, 0, 0), (0, 0, length), radius, radius * 0.85, 14)
        obj = mesh_object(name, bm, material)
        figure_parts.append(obj)
        figure_segments.append((obj, start, end, kind))

    for side in ("Left", "Right"):
        segment(f"FigThigh{side}", f"Hip{side}", f"Knee{side}", 0.085, gear)
        segment(f"FigShin{side}", f"Knee{side}", f"Ankle{side}", 0.066, gear)
        segment(f"FigUpperArm{side}", f"Shoulder{side}", f"Elbow{side}", 0.055, gear)
        segment(f"FigForearm{side}", f"Elbow{side}", f"Wrist{side}", 0.046, gear)
        bm = bmesh.new()
        add_box(bm, Vector((0.0, 0.07, -0.05)), (0.11, 0.27, 0.1))
        obj = mesh_object(f"FigFoot{side}", bm, boot)
        figure_parts.append(obj)
        figure_segments.append((obj, f"Knee{side}", f"Ankle{side}", "foot"))
        bm = bmesh.new()
        add_box(bm, Vector((0.0, 0.0, 0.07)), (0.08, 0.04, 0.15))
        obj = mesh_object(f"FigHand{side}", bm, skin)
        figure_parts.append(obj)
        figure_segments.append((obj, f"Elbow{side}", f"Wrist{side}", "hand"))
    # Torso (origin at the chest, Spine3): hips to shoulders, the plate carrier, the neck.
    bm = bmesh.new()
    add_box(bm, Vector((0.0, -0.02, -0.2)), (0.36, 0.22, 0.56))
    add_box(bm, Vector((0.0, -0.01, -0.45)), (0.34, 0.22, 0.2))
    add_cylinder(bm, (0, 0.02, 0.1), (0, 0.04, 0.24), 0.06)
    obj = mesh_object("FigTorso", bm, gear)
    figure_parts.append(obj)
    figure_segments.append((obj, "Chest", None, "torso"))
    bm = bmesh.new()
    add_box(bm, Vector((0.0, 0.03, -0.08)), (0.4, 0.3, 0.34))
    obj = mesh_object("FigPlateCarrier", bm, plate)
    figure_parts.append(obj)
    figure_segments.append((obj, "Chest", None, "torso"))
    bm = bmesh.new()
    add_ellipsoid(bm, Vector((0.0, 0.02, 0.08)), (0.1, 0.11, 0.12))
    figure_head = mesh_object("FigHead", bm, skin)
    figure_parts.append(figure_head)
    figure_segments.append((figure_head, "Head", None, "torso"))
    bm = bmesh.new()
    add_ellipsoid(bm, Vector((0.0, 0.01, 0.12)), (0.13, 0.14, 0.1))
    figure_helmet = mesh_object("FigHelmet", bm, plate)
    figure_parts.append(figure_helmet)
    figure_segments.append((figure_helmet, "Head", None, "torso"))


LIMB_UPPER = {"Hip": ("Hip", "Knee"), "Knee": ("Hip", "Knee"), "Shoulder": ("Shoulder", "Elbow"), "Elbow": ("Shoulder", "Elbow")}


def hinge_axis(j, start, right):
    """FultonDangle.HingeAxis (as FultonDangleRig turns the bones): the body's right across the limb's
    upper segment, the axis its knee or elbow bends about, for both of the limb's segments."""
    side = "Left" if start.endswith("Left") else "Right"
    root, mid = LIMB_UPPER[start[:-len(side)]]
    upper = (j[mid + side] - j[root + side]).normalized()
    h = right - right.dot(upper) * upper
    return h.normalized() if h.length > 1e-3 else upper.orthogonal().normalized()


def segment_rotation(along, hinge):
    """Local Z along the segment, X toward the hinge (square to it), Y = Z x X."""
    z = along.normalized() if along.length > 1e-6 else Vector((0, 0, -1))
    x = hinge - hinge.dot(z) * z
    if x.length < 1e-4:
        x = z.orthogonal()
    x.normalize()
    y = z.cross(x)
    return Matrix((x, y, z)).transposed()


def place_figure(d):
    j = d["joints"]
    body = Matrix((d["right"], d["forward"], d["up"])).transposed()
    for obj, start, end, kind in figure_segments:
        if kind == "torso":
            obj.matrix_world = Matrix.LocRotScale(j[start], body.to_quaternion(), None)
            continue
        hinge = hinge_axis(j, start, d["right"])
        along = j[end] - j[start]
        if kind == "limb":
            obj.matrix_world = Matrix.LocRotScale(j[start], segment_rotation(along, hinge).to_quaternion(), None)
        else:
            # Foot at the ankle, square to the shin, toes the way the knee bends the shin from (in front of
            # it when the leg hangs); hand at the wrist along the forearm. (Blender's axes are Unity's
            # mirrored, so the rig's shin x hinge is hinge x shin here.)
            if kind == "foot":
                z = -along.normalized()
                y = hinge.cross(along.normalized())
                y = y.normalized() if y.length > 1e-4 else z.orthogonal().normalized()
                x = y.cross(z)
                rot = Matrix((x, y, z)).transposed()
            else:
                rot = segment_rotation(along, hinge)
            obj.matrix_world = Matrix.LocRotScale(j[end], rot.to_quaternion(), None)


if DANGLE is not None:
    build_figure()
    for obj in figure_parts:
        obj.hide_render = True


def dangle_active(t):
    return DANGLE is not None and t >= CAUGHT_AT


# Riser on Spine3, facing the body (asset +Y is Unity +Z, the body faces -Y).
harness_root = empty("HarnessRoot", spine3)
harness_root.rotation_euler = (0, 0, math.pi)
harness = append_asset("Harness", harness_root)
# The line's carabiner (FultonHarnessProp): its seat in the chest ring and the line's eye on it.
harness_clip = next((o for o in harness.objects if o.name.split(".")[0] == "PART_Clip"), None)
if harness_clip is not None:
    CLIP_SEAT_BASIS = harness_clip.matrix_basis.copy()
    _line_anchor = next(o for o in harness.objects if o.name.split(".")[0] == "ANCHOR_LineAttach")
    CLIP_EYE_LOCAL = CLIP_SEAT_BASIS.inverted() @ _line_anchor.matrix_basis.translation


def clip_seat_world():
    """FultonHarnessProp.ClipSeatWorld (a matrix: where the seated carabiner sits)."""
    return harness_root.matrix_world @ CLIP_SEAT_BASIS


def clip_eye():
    """FultonHarnessProp.LineAttach: the carabiner's eye, wherever the carabiner is."""
    return harness_clip.matrix_world @ CLIP_EYE_LOCAL


def place_clip(position, rotation):
    harness_clip.matrix_world = Matrix.LocRotScale(position, rotation, None)
    bpy.context.view_layer.update()


def along_line(position, line_upper, twist_degrees):
    """FultonClipIn.AlongLine: the carabiner's long axis toward the balloon, twisted about it (Unity
    FromToRotation(up, along) * Euler(0, twist, 0); Blender turns the other way about Z)."""
    along = line_upper - position
    if along.length < 1e-3:
        return Quaternion()
    return Vector((0, 0, 1)).rotation_difference(along) @ Quaternion((0, 0, 1), -math.radians(twist_degrees))


def seat_and_aim_clip(toward):
    """FultonHarnessProp.SeatClip + AimClip: in the ring, swung up to 75 degrees toward the line."""
    seat = clip_seat_world()
    position, upright, _ = seat.decompose()
    upright_axis = upright @ Vector((0, 0, 1))
    direction = toward - position
    axis = upright_axis
    if direction.length > 1e-4:
        angle = upright_axis.angle(direction)
        limit = math.radians(FX.CLIP_SWING)
        axis = upright_axis.slerp(direction.normalized(), min(1.0, limit / angle)) if angle > 1e-4 else upright_axis
    place_clip(position, upright_axis.rotation_difference(axis) @ upright)

kit_root = empty("KitRoot", None, u2b(*KIT_PROP_OFFSET_UNITY))
kit_root.rotation_euler = (0, 0, -math.radians(90.0))  # Unity yaw heading + 90
kit = append_asset("Kit", kit_root)
flap = next(o for o in kit.objects if o.name.split(".")[0] == "PART_Flap")
flap_closed = flap.rotation_quaternion.copy() if flap.rotation_mode == "QUATERNION" else flap.rotation_euler.to_quaternion()
flap.rotation_mode = "QUATERNION"

def build_balloon(payload_path, textures_dir):
    """The shipped balloon from the payload: its Body mesh (welded at the UV seams, which the runtime
    re-welds too), reshaped every frame like FultonEnvelopeMesh, plus the three marker flags."""
    data = json.loads(payload_path.read_text())
    asset = data["assets"]["Balloon"]
    spec = data["materials"]["BalloonAtlas"]
    mat = bpy.data.materials.new("BalloonAtlasPreview")
    mat.use_nodes = True
    tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(str(textures_dir / spec["texture"]))
    mat.node_tree.links.new(tex.outputs["Color"], mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"])
    mat.node_tree.nodes.active = tex
    col = bpy.data.collections.new("FultonBalloonRuntime")
    scene.collection.children.link(col)
    root = bpy.data.objects.new("BalloonRoot", None)
    col.objects.link(root)
    root.rotation_mode = "QUATERNION"
    body = None
    for part in asset["parts"]:
        m = part["mesh"]
        pos, uv = m["positions"], m["uv"]
        verts = [u2b(pos[i], pos[i + 1], pos[i + 2]) for i in range(0, len(pos), 3)]
        faces, face_uvs = [], []
        for sub in m["submeshes"]:
            idx = m["indices"][sub["offset"]:sub["offset"] + sub["count"]]
            for k in range(0, len(idx), 3):
                faces.append((idx[k], idx[k + 2], idx[k + 1]))
                face_uvs.append([(uv[2 * j], uv[2 * j + 1]) for j in (idx[k], idx[k + 2], idx[k + 1])])
        me = bpy.data.meshes.new(f"Balloon{part['name']}")
        me.from_pydata([tuple(v) for v in verts], [], faces)
        layer = me.uv_layers.new(name="UV")
        for poly, corner in zip(me.polygons, face_uvs):
            poly.use_smooth = True
            for li, uv_ in zip(poly.loop_indices, corner):
                layer.data[li].uv = uv_
        me.materials.append(mat)
        if part["name"] == "Body":
            bm = bmesh.new()
            bm.from_mesh(me)
            bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
            bm.to_mesh(me)
            bm.free()
        name = "BalloonEnvelope" if part["name"] == "Body" else f"PART_{part['name']}"
        obj = bpy.data.objects.new(name, me)
        col.objects.link(obj)
        obj.parent = root
        obj.location = u2b(*part["position"])
        if part["name"] == "Body":
            body = obj
    ring = asset["anchors"]["LineAttach"]["position"]
    attach = bpy.data.objects.new("ANCHOR_LineAttach", None)
    col.objects.link(attach)
    co = np.empty(len(body.data.vertices) * 3, np.float64)
    body.data.vertices.foreach_get("co", co)
    blender = co.reshape(-1, 3)
    unity = blender[:, [0, 2, 1]].copy()  # Blender (x, y, z) is Unity (x, z, y)
    return col, root, body, attach, unity, np.array(ring, np.float64)


if PAYLOAD is None:
    raise SystemExit("preview_sequence.py needs --payload (or --neptune) <fulton_props.json> <textures_dir> for the balloon")
balloon, balloon_root, balloon_envelope, balloon_attach, BALLOON_UNITY, BALLOON_RING_UNITY = build_balloon(*PAYLOAD)

# IL-76 proportion proxy, lock at the origin: nose tip 0.6 m behind the lock,
# belly 0.4 m above it (FultonAircraft NoseClearance / ChinDrop).
aircraft_root = empty("AircraftRoot")
aircraft_root.rotation_mode = "QUATERNION"
CENTRE_Z, R = 0.4 + 2.4, 2.4
bm = bmesh.new()
add_ellipsoid(bm, Vector((0, -0.6 - 4.0, CENTRE_Z)), (R, 4.0, R), 28)
add_cylinder(bm, (0, -4.6, CENTRE_Z), (0, -34.6, CENTRE_Z), R, segments=28)
add_cylinder(bm, (0, -34.6, CENTRE_Z), (0, -46.6, CENTRE_Z + 1.4), R, 0.7, segments=28)
add_box(bm, Vector((0, -19.0, CENTRE_Z + R + 0.25)), (50.5, 6.5, 0.5))
for x in (-14.5, -8.0, 8.0, 14.5):
    add_cylinder(bm, (x, -13.5, CENTRE_Z + 1.3), (x, -18.7, CENTRE_Z + 1.3), 0.85, segments=16)
    add_box(bm, Vector((x, -16.5, CENTRE_Z + 2.2)), (0.3, 3.0, 1.4))
add_box(bm, Vector((0, -42.0, CENTRE_Z + R + 4.25)), (0.6, 7.0, 8.5))
add_box(bm, Vector((0, -43.5, CENTRE_Z + R + 8.4)), (17.4, 4.0, 0.4))
for side in (-1, 1):
    add_box(bm, Vector((2.3 * side, -20.0, CENTRE_Z - 1.6)), (1.2, 12.0, 1.6))
aircraft_body = mesh_object("AircraftIL76Proxy", bm, solid_material("Aircraft", (0.42, 0.44, 0.42)), aircraft_root)


def neptune_body(payload_path, textures_dir):
    """The shipped Neptune (body and propellers in one mesh) with its yoke lock at the root."""
    global AIRCRAFT_TAIL_Y
    data = json.loads(payload_path.read_text())
    asset = data["assets"]["Neptune"]
    lock = u2b(*asset["anchors"]["CatchPoint"]["position"])
    AIRCRAFT_TAIL_Y = u2b(*asset["anchors"]["Tail"]["position"]).y - lock.y
    image = bpy.data.images.load(str(textures_dir / data["materials"]["NeptuneSkin"]["texture"]))
    mats = {}
    for name, spec in data["materials"].items():
        if not name.startswith("Neptune"):
            continue
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        if spec.get("texture"):
            tex = nodes.new("ShaderNodeTexImage")
            tex.image = image
            bsdf = nodes["Principled BSDF"]
            mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
            nodes.active = tex
            if ENGINE == "cycles" and spec.get("normal") and spec.get("metallicGloss"):
                # The weathered set: tangent-space normal map; mask R metallic, A smoothness.
                normal = nodes.new("ShaderNodeTexImage")
                normal.image = bpy.data.images.load(str(textures_dir / spec["normal"]))
                normal.image.colorspace_settings.name = "Non-Color"
                normal_map = nodes.new("ShaderNodeNormalMap")
                mat.node_tree.links.new(normal.outputs["Color"], normal_map.inputs["Color"])
                mat.node_tree.links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])
                mask = nodes.new("ShaderNodeTexImage")
                mask.image = bpy.data.images.load(str(textures_dir / spec["metallicGloss"]))
                mask.image.colorspace_settings.name = "Non-Color"
                mask.image.alpha_mode = "CHANNEL_PACKED"
                rgb = nodes.new("ShaderNodeSeparateColor")
                mat.node_tree.links.new(mask.outputs["Color"], rgb.inputs["Color"])
                mat.node_tree.links.new(rgb.outputs["Red"], bsdf.inputs["Metallic"])
                rough = nodes.new("ShaderNodeMath")
                rough.operation = "SUBTRACT"
                rough.inputs[0].default_value = 1.0
                mat.node_tree.links.new(mask.outputs["Alpha"], rough.inputs[1])
                mat.node_tree.links.new(rough.outputs["Value"], bsdf.inputs["Roughness"])
        else:
            mat = solid_material(name, tuple(spec["tint"][:3]))
        mats[name] = mat
    verts, faces, uvs, face_mats = [], [], [], []
    order = list(mats)
    for part in asset["parts"]:
        m = part["mesh"]
        pivot = u2b(*part["position"])
        base = len(verts)
        pos, uv = m["positions"], m["uv"]
        for i in range(0, len(pos), 3):
            verts.append(u2b(pos[i], pos[i + 1], pos[i + 2]) + pivot - lock)
        for sub in m["submeshes"]:
            idx = m["indices"][sub["offset"]:sub["offset"] + sub["count"]]
            for k in range(0, len(idx), 3):
                faces.append((base + idx[k], base + idx[k + 2], base + idx[k + 1]))
                uvs.append([(uv[2 * j], uv[2 * j + 1]) for j in (idx[k], idx[k + 2], idx[k + 1])])
                face_mats.append(order.index(sub["material"]))
    me = bpy.data.meshes.new("Neptune")
    me.from_pydata([tuple(v) for v in verts], [], faces)
    layer = me.uv_layers.new(name="UV")
    for poly, corner_uvs, mi in zip(me.polygons, uvs, face_mats):
        poly.material_index = mi
        poly.use_smooth = True
        for li, uv_ in zip(poly.loop_indices, corner_uvs):
            layer.data[li].uv = uv_
    for name in order:
        me.materials.append(mats[name])
    obj = bpy.data.objects.new("AircraftNeptune", me)
    scene.collection.objects.link(obj)
    obj.parent = aircraft_root
    return obj


if NEPTUNE:
    bpy.data.objects.remove(aircraft_body, do_unlink=True)
    aircraft_body = neptune_body(*NEPTUNE)
yoke = append_asset("Yoke", aircraft_root)


# ---------------------------------------------------------------- lamps --
def emission_material(name, rgb, strength):
    """A glowing material: emission in Cycles, a flat colour image in Workbench (updated per frame)."""
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Color"].default_value = (*rgb, 1.0)
    emit.inputs["Strength"].default_value = strength
    mat.node_tree.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    image = bpy.data.images.new(f"{name}_px", 4, 4)
    image.pixels = [*rgb, 1.0] * 16
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = image
    nodes.active = tex
    mat.diffuse_color = (*rgb, 1.0)
    return mat


def set_glow(mat, rgb, strength, level):
    mat.node_tree.nodes["Emission"].inputs["Color"].default_value = (*rgb, 1.0)
    mat.node_tree.nodes["Emission"].inputs["Strength"].default_value = strength
    # Workbench shows the image: the lamp's colour when lit, a dark lens when not.
    shown = [0.06 + (c - 0.06) * level for c in rgb]
    mat.node_tree.nodes["Image Texture"].image.pixels = [*shown, 1.0] * 16


def no_shadow(obj):
    obj.visible_shadow = False
    obj.visible_diffuse = False
    obj.visible_glossy = False


lamps = []
if NEPTUNE and not NO_EFFECTS:
    _payload = json.loads(NEPTUNE[0].read_text())["assets"]["Neptune"]
    _lock = u2b(*_payload["anchors"]["CatchPoint"]["position"])
    for name, kind, colour, size, phase, light_intensity in FX.LAMPS:
        if name not in _payload["anchors"]:
            continue
        local = u2b(*_payload["anchors"][name]["position"]) - _lock
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=1.0)
        mat = emission_material(f"Lamp{name}", colour, 0.0)
        obj = mesh_object(f"Lamp{name}", bm, mat, aircraft_root)
        obj.location = local
        no_shadow(obj)
        light = None
        if light_intensity > 0:
            if kind == "landing":
                data = bpy.data.lights.new(f"LampLight{name}", "SPOT")
                data.spot_size = math.radians(28.0)
                data.spot_blend = 0.3
            else:
                data = bpy.data.lights.new(f"LampLight{name}", "POINT")
            data.color = colour
            data.shadow_soft_size = 0.15
            data.energy = 0.0
            light = bpy.data.objects.new(f"LampLight{name}", data)
            scene.collection.objects.link(light)
            light.parent = aircraft_root
            light.location = local
            if kind == "landing":
                # Ahead and 8 degrees down (FultonAircraftLights: Euler(8, 0, 0) in the aircraft's frame).
                light.rotation_euler = Vector((0.0, math.cos(math.radians(8)), -math.sin(math.radians(8)))).to_track_quat("-Z", "Y").to_euler()
            light.visible_camera = False
        lamps.append({"name": name, "kind": kind, "colour": colour, "size": size, "phase": phase,
                      "intensity": light_intensity, "obj": obj, "mat": mat, "light": light})


def landing_windows():
    """FultonEffectSchedule without an airdrop: on from 4 s before the approach to 1 s after the catch;
    with a go-around (ForGoAround) on through the pull-up until 1 s past the balloon, off round the
    racetrack and on again for the new approach."""
    if GO_AROUND is not None:
        return [(PRE_CATCH - plan["approach"] - 4.0, GA_OVERHEAD + 1.0),
                (GA_NEW_CATCH - plan["approach"] - 4.0, GA_NEW_CATCH + 1.0)]
    return [(PRE_CATCH - plan["approach"] - 4.0, PRE_CATCH + 1.0)]


def update_lamps(eye, t, visible):
    """FultonAircraftLights.Tick for a camera at `eye`: sectors, flashes, landing beams and glow sizes."""
    inverse = aircraft_root.matrix_world.to_3x3().inverted()
    landing_level = FX.landing_level(t, landing_windows())
    # Sectors from the aircraft, as FultonAircraftLights judges them (the root is the yoke lock here).
    from_centre = eye - aircraft_root.matrix_world.translation
    local = inverse @ (from_centre / max(from_centre.length, 1e-3))
    lit = []
    for lamp in lamps:
        distance = (eye - lamp["obj"].matrix_world.translation).length
        level = FX.lamp_level(lamp["kind"], lamp["phase"], t, (local.x, local.z, local.y), landing_level) if visible else 0.0
        gain = FX.GAINS.get(lamp["kind"], 3.0)
        size = FX.lamp_size(lamp["size"], level, distance)
        # The billboard's hot core is about a fifth of its size; the halo is the render's glare.
        lamp["obj"].scale = Vector((1, 1, 1)) * (size * (0.2 if ENGINE == "cycles" else 0.3))
        lamp["obj"].hide_render = level <= 0.02
        set_glow(lamp["mat"], lamp["colour"], gain * level * 4.0, level)
        if lamp["light"] is not None:
            on = landing_level if lamp["kind"] == "landing" else level
            # Beacons light about 14 m round them; the landing lights reach the ground from the run in.
            lamp["light"].data.energy = (900.0 if lamp["kind"] == "beacon" else 2.5e5) * lamp["intensity"] / 3.0 * on if visible else 0.0
        if level > 0.02:
            lit.append(f"{lamp['name']}:{level:.2f}")
    return lit


# -------------------------------------------------------- balloon lamps --
# FultonBalloonLights: white strobes on top of the balloon and under its belly (a real light under
# the belly at night) and red lamps down the line. On short masts amidships, as EnsureBalloonLights
# places them on the deployed envelope (Unity, the balloon's root frame).
STROBE_MAST = BALLOON_DIAMETER * 0.5 + 0.12
STROBE_LOCALS_UNITY = {"StrobeTop": np.array((0.0, STROBE_MAST, ENVELOPE_CENTRE_Z)),
                       "StrobeBelly": np.array((0.0, -STROBE_MAST, ENVELOPE_CENTRE_Z))}
balloon_lamps = []
strobe_light = None
if not NO_EFFECTS:
    for _name, _colour, _size, _gain in [(n, FX.STROBE_WHITE, FX.STROBE_SIZE, FX.STROBE_GAIN) for n in STROBE_LOCALS_UNITY] + [
            (f"Line{int(d)}", FX.LAMP_RED, FX.LINE_LAMP_SIZE, FX.LINE_LAMP_GAIN) for d in FX.LINE_LAMP_DEPTHS]:
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=1.0)
        _mat = emission_material(f"BalloonLamp{_name}", _colour, 0.0)
        _obj = mesh_object(f"BalloonLamp{_name}", bm, _mat)
        no_shadow(_obj)
        _obj.hide_render = True
        balloon_lamps.append({"name": _name, "colour": _colour, "size": _size, "gain": _gain, "obj": _obj, "mat": _mat})
    _data = bpy.data.lights.new("BalloonStrobeLight", "POINT")
    _data.color = FX.STROBE_WHITE
    _data.shadow_soft_size = 0.1
    _data.energy = 0.0
    strobe_light = bpy.data.objects.new("BalloonStrobeLight", _data)
    strobe_light.visible_camera = False
    scene.collection.objects.link(strobe_light)


def envelope_point(local_unity):
    """FultonBalloonProp.EnvelopePoint: a point on the deployed envelope, carried with it while it fills."""
    state = CURRENT_ENVELOPE[0]
    local = FE.deform(local_unity[None, :], state)[0] if not state.is_full else local_unity
    return balloon_root.matrix_world @ u2b(*local)


def update_balloon_lamps(eye, t, state):
    """FultonBalloonLights.Tick for a camera at `eye` (the strobe's phase runs on the sequence clock here)."""
    lit = []
    if not balloon_lamps:
        return lit
    on = state["balloon_lit"]
    strobe_level = FX.strobe_level(t, DARKNESS) if on else 0.0
    line_level = FX.line_lamp_level(DARKNESS) if on and state["t"] < CAUGHT_AT and state["line_visible"] else 0.0
    line_unity = [b2u(p) for p in state["line_points"]]
    for lamp in balloon_lamps:
        if lamp["name"] in STROBE_LOCALS_UNITY:
            position, level = envelope_point(STROBE_LOCALS_UNITY[lamp["name"]]), strobe_level
        else:
            depth = float(lamp["name"][4:])
            point = FX.point_from_upper(line_unity, depth) if line_level > 0.0 else None
            position, level = (u2b(*point), line_level) if point is not None else (None, 0.0)
        obj = lamp["obj"]
        obj.hide_render = position is None or level <= 0.02
        if obj.hide_render:
            continue
        obj.location = position
        size = FX.balloon_lamp_size(lamp["size"], level, (eye - position).length)
        obj.scale = Vector((1, 1, 1)) * (size * (0.2 if ENGINE == "cycles" else 0.3))
        set_glow(lamp["mat"], lamp["colour"], lamp["gain"] * level * 4.0, level)
        lit.append(f"balloon {lamp['name']}:{level:.2f}")
    if strobe_light is not None:
        strobe_light.location = envelope_point(STROBE_LOCALS_UNITY["StrobeBelly"])
        # Unity intensity 3.5, range 9 m, scaled like the aircraft's beacons.
        strobe_light.data.energy = 900.0 * 3.5 / 3.0 * (FX.strobe_light_level(t, DARKNESS) if on else 0.0)
    return lit


# --------------------------------------------------------------- flares --
def b2u(v):
    return (v.x, v.z, v.y)


# FultonEffectSchedule: CatchFlareDelay after the catch, or PullUpFlareDelay over the balloon on a go-around.
FLARE_POPS = [] if NO_EFFECTS else ([GA_OVERHEAD + 0.3] if GO_AROUND is not None else [PRE_CATCH + 0.7])


def flare_emitter(t):
    """FultonCountermeasures.Follow: behind the yoke lock along the fuselage, under the aircraft's yaw."""
    air, _, velocity = aircraft_pose(t)
    forward = velocity.normalized() if velocity.length > 1e-3 else Vector((0, 1, 0))
    behind = max(6.5, -AIRCRAFT_TAIL_Y * 0.9)
    root = air - forward * behind
    return b2u(root), math.degrees(math.atan2(forward.x, forward.y))


flares = []
for k, pop in enumerate(FLARE_POPS):
    for particle in FX.flare_burst(pop, flare_emitter, seed=7 + k):
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=1.0)
        head_mat = emission_material(f"FlareHead{len(flares)}", (1.0, 0.82, 0.55), 0.0)
        head = mesh_object(f"FlareHead{len(flares)}", bm, head_mat)
        no_shadow(head)
        def trail_object(name, material):
            curve = bpy.data.curves.new(name, "CURVE")
            curve.dimensions = "3D"
            curve.bevel_depth = 1.0
            curve.bevel_resolution = 2
            obj = bpy.data.objects.new(name, curve)
            scene.collection.objects.link(obj)
            curve.materials.append(material)
            obj.visible_shadow = False
            return obj

        smoke = bpy.data.materials.new(f"FlareSmoke{len(flares)}")
        smoke.use_nodes = True
        bsdf = smoke.node_tree.nodes["Principled BSDF"]
        bsdf.inputs["Base Color"].default_value = (0.62, 0.62, 0.63, 1.0)
        bsdf.inputs["Roughness"].default_value = 1.0
        bsdf.inputs["Alpha"].default_value = 0.42
        smoke.diffuse_color = (0.7, 0.7, 0.72, 1.0)
        # The A-10 trail's shader glows where it leaves the burning flare (_FlareEmissionColor).
        hot_mat = emission_material(f"FlareHot{len(flares)}", (1.0, 0.7, 0.42), 0.0)
        flares.append({"particle": particle, "head": head, "mat": head_mat, "hot_mat": hot_mat,
                       "trail": trail_object(f"FlareTrail{len(flares)}", smoke),
                       "hot": trail_object(f"FlareTrailHot{len(flares)}", hot_mat)})


def update_flares(t):
    """Places every flare of the bursts popped by `t`: glow, its light and its smoke trail."""
    shown = 0
    for flare in flares:
        state = flare["particle"].state(t)
        if state is None:
            flare["head"].hide_render = flare["trail"].hide_render = flare["hot"].hide_render = True
            continue
        position, size, alpha, trail = state
        head = flare["head"]
        head.location = u2b(*position)
        # The particle quad's hot centre; the soft remainder is the render's glare. The A-10 effect's
        # light is switched off, so the flares light nothing round them.
        head.scale = Vector((1, 1, 1)) * size * (0.18 if ENGINE == "cycles" else 0.3)
        head.hide_render = alpha <= 0.01
        set_glow(flare["mat"], (1.0, 0.82, 0.55), 60.0 * alpha, alpha)
        # Smoke trail: 5 m wide in game, soft edged; transparent at the flare and at its oldest end,
        # glowing for its first stretch while the flare burns.
        points = [u2b(*p) for p in trail]
        n = len(points) - 1
        hot_points, smoke_points = [], []
        for i, co in enumerate(points):
            u = 1.0 - i / max(n, 1)  # 0 at the flare, 1 at the oldest end
            radius = 0.5 * FX.TRAIL_WIDTH * 0.55 * min(1.0, u / 0.03) * min(1.0, max(0.0, (0.94 - u) / 0.30))
            burning = alpha > 0.01
            (hot_points if burning and u < 0.25 else smoke_points).append((co, radius))
            if burning and 0.25 - 1.0 / max(n, 1) <= u < 0.25:
                smoke_points.append((co, radius))  # overlap one point so the two join
        for key, pts in (("trail", smoke_points), ("hot", hot_points)):
            spline_data = flare[key].data
            spline_data.splines.clear()
            # Translucent smoke has no honest Workbench look: the diagram shows the flares only.
            show = len(pts) >= 2 and (key == "trail" or alpha > 0.01) and ENGINE == "cycles"
            if show:
                spline = spline_data.splines.new("POLY")
                spline.points.add(len(pts) - 1)
                for point, (co, radius) in zip(spline.points, pts):
                    point.co = (*co, 1.0)
                    point.radius = radius * (0.7 if key == "hot" else 1.0)
            flare[key].hide_render = not show
        set_glow(flare["hot_mat"], (1.0, 0.7, 0.42), 8.0 * alpha, alpha)
        shown += 1 if n >= 1 else 0
    return shown

line_curve = bpy.data.curves.new("PickupLine", "CURVE")
line_curve.dimensions = "3D"
line_spline = line_curve.splines.new("POLY")
line_spline.points.add(TETHER_SEGMENTS + VIA_SEGMENTS)
line_obj = bpy.data.objects.new("PickupLine", line_curve)
line_obj.data.materials.append(solid_material("LineMat", (0.86, 0.82, 0.62)))
scene.collection.objects.link(line_obj)
bpy.context.view_layer.update()


# ------------------------------------------------------------- dynamics --
def balloon_sway(t, rise01):
    amount = (0.2 + (1.6 - 0.2) * rise01) * WIND_SWAY_SCALE  # FultonSequence.BalloonSway
    return u2b(math.sin(t * 0.5) * amount, math.sin(t * 0.9) * 0.3, math.cos(t * 0.35) * amount)


# FultonSequence.BalloonRotation: nose into the wind (the site's +Z here), or in calm air into the
# approach (Unity yaw heading + 180).
BASE_ROT = Quaternion() if WINDY else Quaternion((0, 0, 1), math.pi)
# FultonSequence.BalloonStation: up the (leaning) line from the catch point.
STATION = u2b(LINE_DIR[0] * BALLOON_ABOVE_CATCH, CATCH_HEIGHT + LINE_DIR[1] * BALLOON_ABOVE_CATCH,
              CATCH_Z + LINE_DIR[2] * BALLOON_ABOVE_CATCH)
DOWNWIND = u2b(0.0, 0.0, -1.0) if WINDY else Vector((0, 0, 0))


CURRENT_ENVELOPE = [FE.State.full()]


def set_envelope(state):
    """FultonBalloonProp.SetEnvelope: reshape the envelope (or restore it) and move the deformed line ring."""
    CURRENT_ENVELOPE[0] = state
    deformed = FE.deform(BALLOON_UNITY, state) if not state.is_full else BALLOON_UNITY
    balloon_envelope.data.vertices.foreach_set("co", np.ascontiguousarray(deformed[:, [0, 2, 1]], np.float64).ravel())
    balloon_envelope.data.update()
    ring = FE.deform(BALLOON_RING_UNITY[None, :], state)[0] if not state.is_full else BALLOON_RING_UNITY
    balloon_attach.location = balloon_root.matrix_world @ u2b(*ring)


def place_balloon(position, rotation, state):
    balloon_root.location = position
    balloon_root.rotation_quaternion = rotation
    bpy.context.view_layer.update()
    set_envelope(state)


def ground_fill_rotation():
    """FultonSequence.GroundFillRotation: broadside to the player, turned the way it will weathervane."""
    away = kit_root.matrix_world.translation - BRACE_START_ROOT
    away.z = 0.0
    if away.length < 1e-2:
        return BASE_ROT.copy()
    across = Vector((0, 0, 1)).cross(away.normalized())
    if across.dot(BASE_ROT @ Vector((0, 1, 0))) < 0:
        across = -across
    return Vector((0, 1, 0)).rotation_difference(across)


# Unity Quaternion.Euler(-90, 0, 0) (nose up) is a +90 degree turn about Blender X.
STAND_PITCH = Quaternion((1, 0, 0), math.radians(90.0))


def standing_lean(stand_rot):
    """FultonSequence.StandingLean: away from the bottle (the authored kit's -X), in the standing body's X/Y."""
    away = kit_root.matrix_world.to_quaternion() @ Vector((-1.0, 0.0, 0.0))
    away.z = 0.0
    local = stand_rot.inverted() @ away.normalized()
    lx, ly = local.x, local.z  # Unity body (x, y) is Blender (x, z)
    n = math.hypot(lx, ly)
    return (lx / n, ly / n) if n > 1e-3 else (1.0, 0.0)


def pose_balloon(t):
    """FultonSequence.PlaceRisingBalloon / TickBrace / the released drift. Returns (centre, released,
    visible, lights: FultonBalloonLights are created as it lifts off the bag)."""
    top = STATION.copy()
    if t < APPEAR:
        return balloon_root.location.copy(), False, False, False
    ground_rot = ground_fill_rotation()
    stand_rot = ground_rot @ STAND_PITCH
    if t < BRACE_TIME:
        phase = FE.evaluate(t, KIT_END, RISE, standing_lean(stand_rot))
        state = phase["state"]
        mouth = kit_root.matrix_world @ Vector((0, 0, KIT_MOUTH_HEIGHT))
        stand_pos = mouth - stand_rot @ u2b(0.0, 0.0, FE.mouth_z(state))
        if phase["stand"] >= 1.0:
            place_balloon(stand_pos, stand_rot, state)
            return stand_pos + stand_rot @ u2b(0.0, 0.0, FE.NOSE_Z - min(state.out_length, FE.LENGTH) * 0.5), False, True, False
        fly_rot = ground_rot.slerp(BASE_ROT, smoothstep(phase["climb_raw"] * 2))
        ring_at_mouth = mouth + Vector((0, 0, STOW_RING_CLEARANCE))
        fly_start = ring_at_mouth - fly_rot @ u2b(*BALLOON_RING_UNITY)
        fly_pos = fly_start.lerp(top, phase["climb_eased"]) + balloon_sway(t, 1.0) * phase["climb_eased"]
        w = 1.0 - phase["stand"]
        centre = u2b(0.0, 0.0, ENVELOPE_CENTRE_Z)
        middle = (stand_pos + stand_rot @ centre).lerp(fly_pos + fly_rot @ centre, w)
        rot = stand_rot.slerp(fly_rot, w)
        place_balloon(middle - rot @ centre, rot, state)
        return middle, False, True, True
    if t < CAUGHT_AT:
        position = top + balloon_sway(t, 1.0)  # TickBrace
        place_balloon(position, BASE_ROT.copy(), FE.State.full())
        return position, False, True, True
    position = top + balloon_sway(PRE_CATCH, 1.0)
    # Released with the runtime's kick, carried downwind in wind.
    velocity = u2b(*BALLOON_RELEASE_VELOCITY_UNITY) + DOWNWIND * (8.0 * min(1.0, WIND_STRENGTH))
    rotation = BASE_ROT.copy()
    dt, clock = 1.0 / 120.0, PRE_CATCH
    while clock < t - 1e-6:
        step = min(dt, t - clock)
        velocity = velocity.lerp(Vector((0, 0, 6.0)), step * 0.8)
        position += velocity * step
        rotation = rotation @ Quaternion((0, 0, 1), -math.radians(25 * step)) @ Quaternion((0, 1, 0), -math.radians(40 * step))
        clock += step
    place_balloon(position, rotation, FE.State.full())
    return position, True, True, True


def belly_route(harness_point):
    """FultonAircraft.TryGetBellyRoute: fairlead when the straight line would rise into the airframe."""
    inv = aircraft_root.matrix_world.inverted()
    h = inv @ harness_point
    fairlead = Vector((0.0, FAIRLEAD_FRACTION * AIRCRAFT_TAIL_Y, 0.0))
    if h.y >= fairlead.y or -h.y < 1e-3:
        return None
    u = (0.0 - fairlead.y) / (0.0 - h.y)
    line_z = h.z * u
    if line_z <= fairlead.z:
        return None
    return aircraft_root.matrix_world @ fairlead


def tether_points(lower, upper, slack, sway, kink_time, via=None):
    span_end = via if via is not None else upper
    span = span_end - lower
    length = span.length
    sag = min(math.sqrt(3 * length * slack / 8) if slack > 0 else 0.0, length * 0.45)
    direction = span / length
    sag_dir = Vector((0, 0, -1)) - direction * Vector((0, 0, -1)).dot(direction)
    if sag_dir.length < 1e-2:
        sag_dir = sway.normalized() if sway.length > 1e-3 else Vector((1, 0, 0))
    else:
        sag_dir.normalize()
    # Unity Cross(span, up) is Blender -(span x up).
    kink_axis = -direction.cross(Vector((0, 0, 1)))
    kink_axis = kink_axis.normalized() if kink_axis.length > 1e-2 else Vector((1, 0, 0))
    pts = []
    for i in range(TETHER_SEGMENTS + 1):
        u = i / TETHER_SEGMENTS
        p = lower + span * u
        bow = 4 * u * (1 - u)
        p = p + sag_dir * (sag * bow) + sway * bow
        if 0 <= kink_time <= 0.9:
            front = 1 - kink_time / 0.6
            envelope = math.exp(-(((u - front) / 0.08) ** 2))
            amplitude = 1.6 * (1 - kink_time / 0.9)
            p = p + kink_axis * (amplitude * envelope * math.sin(u * 40) * math.sin(u * math.pi))
        pts.append(p)
    if via is not None:
        pts += [span_end.lerp(upper, i / VIA_SEGMENTS) for i in range(1, VIA_SEGMENTS + 1)]
    return pts


def pose_scene(t):
    s = plan_sample(t)
    phase = phase_of(t)
    # Kit lid.
    pop = smoothstep(t / KIT_END)
    flap.rotation_quaternion = flap_closed @ Quaternion((0, 1, 0), -math.radians(222.0 * pop))
    # Player root and pose.
    pose = 1.0
    if GO_AROUND is not None:
        # Away from the kit when the aircraft decides: the reason it goes round.
        root = GO_AROUND_PLAYER_ROOT.copy()
    elif t < BRACE_TIME:
        root = BRACE_START_ROOT.copy()
    elif t < CAUGHT_AT:
        root = BRACE_START_ROOT.lerp(Vector((0, 0, 0)), smoothstep((t - BRACE_TIME) / ATTACH_SLIDE_SECONDS))
        pose = BRACE_POSE_LEVEL
    else:
        root = s["harness"] - Vector((0, 0, HARNESS_HEIGHT))
    player_root.location = root
    # EFT keeps mouse look while carried and the body yaws with it; after the catch
    # the preview player turns (0.8 s) to watch the aircraft. Before it they face the approach.
    yaw = math.pi * smoothstep((t - PRE_CATCH) / 0.8) if t >= CAUGHT_AT else 0.0
    player_root.rotation_euler = (0, 0, yaw)
    head, helmet = build_mannequin(pose)
    dangle = None
    if dangle_active(t):
        # The body on the line: the figure hangs from the ring; Spine3 (and the harness on it) rides with it.
        dangle = dangle_sample(t - PRE_CATCH)
        place_figure(dangle)
        # Spine3's parent (the player root) moved this frame: its world matrix must be current first.
        bpy.context.view_layer.update()
        body = Matrix((dangle["right"], dangle["forward"], dangle["up"])).transposed()
        spine3.matrix_world = Matrix.LocRotScale(dangle["joints"]["Chest"], (body @ Matrix.Rotation(math.pi, 3, "Z")).to_quaternion(), None)
        for part in mannequin_parts:
            part.hide_render = True
        for part in figure_parts:
            part.hide_render = False
        head, helmet = figure_head, figure_helmet
    elif DANGLE is not None:
        for part in figure_parts:
            part.hide_render = True
    harness_visible = t >= BRACE_TIME and GO_AROUND is None
    for obj in harness.objects:
        obj.hide_render = not harness_visible
    # Balloon (posed after the kit so its ring can be held at the bag mouth).
    bpy.context.view_layer.update()
    b_pos, released, balloon_visible, balloon_lit = pose_balloon(t)
    for obj in balloon.objects:
        is_flag = obj.name.split(".")[0].startswith("PART_Flag")
        obj.hide_render = not balloon_visible or (is_flag and not released)
    # Aircraft.
    # It appears on its arrival leg (far out and high, descending onto the approach line).
    aircraft_visible = s["air_present"]
    s["air"], air_rotation, s["air_velocity"] = aircraft_pose(t)
    aircraft_root.location = s["air"]
    aircraft_root.rotation_quaternion = air_rotation
    for obj in [aircraft_body, *yoke.objects]:
        obj.hide_render = not aircraft_visible
    bpy.context.view_layer.update()
    # The clip-in (FultonClipIn): the view tips down, the carabiner rises from the kit to a seat held in
    # the camera's frame and clicks in there, in shot; it settles into the chest ring as the view comes
    # up, then sits in it.
    clip = None
    if harness_visible and harness_clip is not None:
        elapsed = t - BRACE_TIME
        if elapsed < FX.CLIP_DURATION and t < CAUGHT_AT:
            eye = fp_eye_for(yaw)
            aircraft = anchor(yoke, "CatchPoint") if aircraft_visible else None
            cam_yaw, cam_pitch = FX.clip_camera(elapsed, clip_start_angles(), b2u(eye),
                                                b2u(aircraft) if aircraft is not None else None)
            seat = u2b(*FX.view_seat(b2u(eye), cam_yaw, cam_pitch))
            balloon_ring = anchor(balloon, "LineAttach")
            if elapsed < FX.CLIP_SNAP_AT:
                start = anchor(kit, "LineOrigin")
                travel = FX.clip_travel(elapsed)
                position = u2b(*FX.clip_path(b2u(start), b2u(seat), travel))
                place_clip(position, along_line(position, balloon_ring, 40.0 * (1 - travel)))
                clip = {"elapsed": round(elapsed, 3), "travel": round(travel, 3), "snapped": False}
            else:
                # Held in view, then settling into the chest ring as the view comes up and leaves it.
                settle = FX.clip_settle(elapsed)
                ring_position, ring_rotation, _ = clip_seat_world().decompose()
                place_clip(seat.lerp(ring_position, settle), along_line(seat, balloon_ring, 0.0).slerp(ring_rotation, settle))
                clip = {"elapsed": round(elapsed, 3), "travel": 1.0, "snapped": True, "settle": round(settle, 3)}
            clip.update({"done": False, "camera": (round(cam_yaw, 2), round(cam_pitch, 2)),
                         "seat_from_eye_m": round((clip_eye() - eye).length, 3)})
        else:
            place_clip(*clip_seat_world().decompose()[:2])
            clip = {"elapsed": round(elapsed, 3), "travel": 1.0, "snapped": True, "done": True}
    # Line endpoints exactly as FultonSequence.DrawLine.
    if harness_visible:
        if harness_clip is not None:
            lower, lower_name = clip_eye(), "carabiner eye"
        else:
            lower, lower_name = anchor(harness, "LineAttach"), "harness LineAttach"
    else:
        lower, lower_name = anchor(kit, "LineOrigin"), "kit LineOrigin"
    sway = Vector((0, 0, 0))
    kink = -1.0
    winching = t >= max(TOW_END, CAUGHT_AT) and s["line_upper"] is not None
    if t < CAUGHT_AT:
        upper, upper_name = anchor(balloon, "LineAttach"), "balloon LineAttach"
        paid_out = min(1.0, (upper - lower).length / FULL_SWAY_LINE_METERS)
        slack = 0.4 * paid_out
        sway = u2b(0.6 * math.sin(t * 0.7), 0.0, 0.4) * (paid_out * WIND_SWAY_SCALE)
        line_visible = balloon_visible
    elif winching:
        # FultonSequence.DrawLine: the winch line runs straight up into the hatch.
        upper, upper_name = s["line_upper"], "hatch"
        slack = 0.0
        line_visible = True
    else:
        upper, upper_name = anchor(yoke, "CatchPoint"), "yoke CatchPoint"
        slack = s["slack"]
        kink = t - TAUT_TIME
        line_visible = True
    via = belly_route(lower) if (line_visible and t >= CAUGHT_AT and not winching) else None
    if clip is not None and clip["done"]:
        # Seated, the carabiner swings toward where the line goes (AimClip), and the line hangs from its eye.
        seat_and_aim_clip(via if via is not None else upper)
        lower = clip_eye()
    pts = tether_points(lower, upper, slack, sway, kink, via) if line_visible else [lower] * (TETHER_SEGMENTS + 1)
    # Unused trailing points collapse onto the last point.
    padded = pts + [pts[-1]] * (len(line_spline.points) - len(pts))
    for p, co in zip(line_spline.points, padded):
        p.co = (*co, 1.0)
    line_obj.hide_render = not line_visible
    bpy.context.view_layer.update()
    return {
        "t": t, "phase": phase, "sample": s, "lower": lower, "lower_name": lower_name, "upper": upper,
        "upper_name": upper_name, "root": root, "pose": pose, "head": head, "helmet": helmet,
        "balloon": b_pos, "balloon_released": released, "line_points": pts, "line_visible": line_visible,
        "via": via, "yaw": yaw, "clip": clip,
        "aircraft_visible": aircraft_visible, "balloon_visible": balloon_visible, "balloon_lit": balloon_lit,
        "winching": winching, "dangle": dangle,
    }


# ---------------------------------------------------------- measurement --
def world_vertices(objects, stride=1):
    out = []
    for obj in objects:
        if obj.type != "MESH":
            continue
        mw = obj.matrix_world
        verts = obj.data.vertices
        out.extend(mw @ verts[i].co for i in range(0, len(verts), stride))
    return out


def aircraft_tree():
    depsgraph = bpy.context.evaluated_depsgraph_get()
    return BVHTree.FromObject(aircraft_body, depsgraph), aircraft_body.matrix_world.inverted()


def min_distance(tree, inverse, points, report=None):
    best = None
    for p in points:
        local = inverse @ p
        hit = tree.find_nearest(local)
        if hit[0] is not None and (best is None or hit[3] < best):
            best = hit[3]
            if report is not None:
                report[:] = [tuple(round(c, 2) for c in local), tuple(round(c, 2) for c in hit[0])]
    return best


def measure(state):
    s = state["sample"]
    m = {
        "t": round(state["t"], 3),
        "phase": state["phase"],
        "lower_endpoint": state["lower_name"],
        "lower_xyz_blender": [round(c, 3) for c in state["lower"]],
        "upper_endpoint": state["upper_name"],
        "upper_xyz_blender": [round(c, 3) for c in state["upper"]],
        "span_m": round((state["upper"] - state["lower"]).length, 2),
        "plan_slack_m": round(s["slack"], 2),
        "plan_lift_accel": round(s["lift"], 2),
        "feet_height_m": round(state["root"].z, 3),
        "pose_level": state["pose"],
        "belly_route": state["via"] is not None,
    }
    if state["line_visible"]:
        pts = state["line_points"]
        m["line_endpoint_error_m"] = round(max((pts[0] - state["lower"]).length, (pts[-1] - state["upper"]).length), 4)
        span = state["upper"] - state["lower"]
        m["line_elevation_deg_at_lower"] = round(math.degrees(math.atan2(span.z, Vector((span.x, span.y)).length)), 1)
    if state["t"] < BRACE_TIME and any(not o.hide_render for o in balloon.objects):
        envelope = world_vertices([o for o in balloon.objects if not o.hide_render], 2)
        body = world_vertices([o for o in mannequin_parts], 2)
        eye = fp_eye(state)
        m["balloon_to_eye_m"] = round(min((v - eye).length for v in envelope), 2)
        m["balloon_to_body_m"] = round(min(min((v - b).length for b in body) for v in envelope), 2)
        if state["t"] < LIFT_OFF + 0.5:
            gear = world_vertices([o for o in kit.objects if o.name.split(".")[0].startswith("KitBottle")
                                   or o.name.split(".")[0].startswith("KitValve")
                                   or o.name.split(".")[0].startswith("KitGauge")
                                   or o.name.split(".")[0].startswith("KitRegulator")], 1)
            if gear:
                m["balloon_to_bottle_m"] = round(min(min((v - g).length for g in gear) for v in envelope[::3]), 3)
    d = state.get("dangle")
    if d is not None:
        lowest = min(v.z for v in d["joints"].values())
        m["dangle"] = {
            "weight": round(d["weight"], 3),
            "body_tilt_deg": round(math.degrees(math.acos(max(-1.0, min(1.0, d["up"].z)))), 1),
            "lowest_joint_above_ground_m": round(lowest, 3),
            "feet_from_ring_m": [round(c, 2) for c in ((d["joints"]["AnkleLeft"] + d["joints"]["AnkleRight"]) / 2 - d["ring"])],
            "first_person_eye_clearance_m": fp_clearance(d, fp_eye(state)),
        }
    if state["aircraft_visible"]:
        tree, inv = aircraft_tree()
        body = world_vertices([o for o in (figure_parts if d is not None else mannequin_parts)], 3)
        m["aircraft_to_body_m"] = round(min_distance(tree, inv, body), 2)
        if state["line_visible"] and state["t"] < CAUGHT_AT and GO_AROUND is not None:
            # The go-around pulls up over the balloon: the whole line is clear of the airframe.
            m["aircraft_to_line_m"] = round(min_distance(tree, inv, state["line_points"]), 2)
        if state["line_visible"] and state["t"] >= CAUGHT_AT and not state["winching"]:
            # Line points more than 1.5 m from the lock (the lock itself touches the chin).
            lock = state["upper"]
            # The belly run is meant to bear on the airframe; check the free span only.
            free = state["line_points"][:TETHER_SEGMENTS + 1]
            far = [p for p in free if (p - lock).length > 1.5 and (state["via"] is None or (p - state["via"]).length > 1.5)]
            where = []
            m["aircraft_to_line_m"] = round(min_distance(tree, inv, far, where), 2) if far else None
            m["aircraft_to_line_where_local"] = where
        if any(not o.hide_render for o in balloon.objects):
            # The marker flags ride on the line in game (FultonBalloonProp.PlaceFlags); here they keep
            # their rest pose under the ring, so they are not part of the envelope clearance.
            envelope = [o for o in balloon.objects if not o.name.split(".")[0].startswith("PART_Flag")]
            m["aircraft_to_balloon_m"] = round(min_distance(tree, inv, world_vertices(envelope, 4)), 2)
    return m


# --------------------------------------------------------------- render --
scene.render.engine = "BLENDER_WORKBENCH"
shading = scene.display.shading
shading.light = "STUDIO"
shading.color_type = "TEXTURE"
shading.show_shadows = True
shading.shadow_intensity = 0.55
shading.show_cavity = True
shading.cavity_type = "WORLD"
shading.show_object_outline = True
shading.object_outline_color = (0.08, 0.08, 0.08)
scene.display.light_direction = (0.45, -0.35, 0.82)
scene.render.resolution_x, scene.render.resolution_y = WIDTH, HEIGHT
scene.render.film_transparent = False
scene.render.image_settings.file_format = "PNG"
scene.world = bpy.data.worlds.new("Sky")
scene.world.color = (0.56, 0.66, 0.78)
scene.view_settings.view_transform = "Standard"
if ENGINE == "cycles":
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 4
    scene.render.use_compositing = True
    scene.view_settings.view_transform = "AgX"
    world = scene.world
    world.use_nodes = True
    wn = world.node_tree.nodes
    background = wn["Background"]
    if DUSK:
        # A dusk sky: warm at the horizon, deep blue overhead, a low moon for the silhouettes.
        coords = wn.new("ShaderNodeTexCoord")
        xyz = wn.new("ShaderNodeSeparateXYZ")
        ramp = wn.new("ShaderNodeValToRGB")
        world.node_tree.links.new(coords.outputs["Generated"], xyz.inputs["Vector"])
        world.node_tree.links.new(xyz.outputs["Z"], ramp.inputs["Fac"])
        ramp.color_ramp.interpolation = "EASE"
        ramp.color_ramp.elements[0].position = 0.0
        ramp.color_ramp.elements[0].color = (0.22, 0.11, 0.075, 1.0)
        ramp.color_ramp.elements[1].position = 0.7
        ramp.color_ramp.elements[1].color = (0.012, 0.02, 0.05, 1.0)
        middle = ramp.color_ramp.elements.new(0.18)
        middle.color = (0.05, 0.045, 0.09, 1.0)
        # Dusk ground: darker than the daylight diagram's checks.
        ground_mat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 1.0
        _dim = ground_mat.node_tree.nodes.new("ShaderNodeMixRGB")
        _dim.blend_type = "MULTIPLY"
        _dim.inputs["Fac"].default_value = 1.0
        _dim.inputs["Color2"].default_value = (0.45, 0.45, 0.45, 1.0)
        ground_mat.node_tree.links.new(ground_mat.node_tree.nodes["Image Texture"].outputs["Color"], _dim.inputs["Color1"])
        ground_mat.node_tree.links.new(_dim.outputs["Color"], ground_mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"])
        world.node_tree.links.new(ramp.outputs["Color"], background.inputs["Color"])
        background.inputs["Strength"].default_value = 1.0
        moon = bpy.data.objects.new("Moon", bpy.data.lights.new("Moon", "SUN"))
        moon.data.energy = 0.12
        moon.data.color = (0.62, 0.7, 0.95)
        moon.data.angle = math.radians(1.0)
        moon.rotation_euler = Vector((-0.5, 0.6, 0.45)).to_track_quat("Z", "Y").to_euler()
        scene.collection.objects.link(moon)
        scene.view_settings.exposure = 0.8
    else:
        background.inputs["Color"].default_value = (0.56, 0.66, 0.78, 1.0)
        background.inputs["Strength"].default_value = 1.0
        sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
        sun.data.energy = 3.5
        sun.rotation_euler = Vector((0.45, -0.35, 0.82)).to_track_quat("Z", "Y").to_euler()
        scene.collection.objects.link(sun)
    # Bloom: EFT's post-processing turns the lamps' HDR colour into a glow; the glare does it here.
    scene.use_nodes = True
    tree = scene.node_tree
    tree.nodes.clear()
    layers = tree.nodes.new("CompositorNodeRLayers")
    glare = tree.nodes.new("CompositorNodeGlare")
    glare.glare_type = "FOG_GLOW"
    glare.quality = "HIGH"
    glare.threshold = 1.0
    glare.size = 7
    composite = tree.nodes.new("CompositorNodeComposite")
    tree.links.new(layers.outputs["Image"], glare.inputs["Image"])
    tree.links.new(glare.outputs["Image"], composite.inputs["Image"])

cam_data = bpy.data.cameras.new("PreviewCam")
cam = bpy.data.objects.new("PreviewCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
cam_data.clip_start = 0.05
cam_data.clip_end = 5000


def look(from_point, target):
    cam.location = from_point
    cam.rotation_euler = (target - from_point).to_track_quat("-Z", "Y").to_euler()


LINE_NEAR_WIDTH = 0.009
LINE_EYE_WIDTH = 0.006
LINE_EYE_REACH = 0.6


def set_line_width(eye, state, fixed=None):
    """FultonTether.UpdateWidth: each point max(true width, distance * 0.0016), thinner within reach of the eye."""
    line_curve.bevel_depth = 1.0
    line_curve.bevel_resolution = 2
    pts = state["line_points"]
    for i, point in enumerate(line_spline.points):
        if fixed:
            width = fixed
        else:
            d = (eye - pts[min(i, len(pts) - 1)]).length
            near = LINE_EYE_WIDTH + (LINE_NEAR_WIDTH - LINE_EYE_WIDTH) * min(1.0, d / LINE_EYE_REACH)
            width = max(near, d * 0.0016)
        point.radius = width / 2


def frame_side(state):
    pts = [state["lower"], state["upper"], state["root"], state["root"] + Vector((0, 0, 1.8))]
    if state["t"] < CAUGHT_AT:
        pts.append(state["balloon"] + Vector((0, 0, 1.5)))
    if state["aircraft_visible"] and (state["sample"]["air"] - state["root"]).length < 180:
        pts += [state["sample"]["air"] + Vector((0, 6, 6)), state["sample"]["air"] + Vector((0, -47, 14))]
    lo = Vector((min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.y for p in pts), max(p.z for p in pts)))
    centre = (lo + hi) / 2
    aspect = WIDTH / HEIGHT
    scale = max((hi.x - lo.x) * 1.15, (hi.y - lo.y) * 1.15 * aspect, 12.0)
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = scale
    eye = Vector((400.0, centre.x, centre.y))
    look(eye, Vector((0.0, centre.x, centre.y)))
    return Vector((60.0, centre.x, centre.y))


def fp_eye(state):
    """The first-person eye, placed from Spine3 as in EFT (so the harness sits where it does in game);
    on the line, where the turned body carries it (FultonDangleRig.View), inside the head and helmet."""
    d = state.get("dangle")
    if d is not None:
        return d["joints"]["Eye"]
    return fp_eye_for(state["yaw"])


# What first person draws of you on the line. EFT alone draws your legs and boots, a separate pair of
# first-person arms and the helmet, but not the body, its gear or the head (PlayerBody.UpdatePlayerRenders,
# Dress.AdjustShadowMode). Round 10 (FultonFirstPersonBody): while the body is posed on the line the body
# and the gear on it are drawn too, the first-person arms are off, and the head and headgear stay as EFT
# has them: hidden, the camera inside the single-sided helmet. This figure is a stand-in posed from the
# body on the line's joints; the real character, rig and gear are previewed by preview_body.py.
FP_HIDDEN = ("FigHead", "FigHelmet")
# The drawn limb segments for the first-person clearance, with their radii (build_figure).
LIMB_SEGMENTS = [("thigh", "Hip", "Knee", 0.085), ("shin", "Knee", "Ankle", 0.066), ("forearm", "Elbow", "Wrist", 0.046)]


def fp_clearance(d, eye):
    """How far the first-person eye is from the limbs EFT draws in first person (m, negative inside
    one), and which is nearest: they must not sit on the lens."""
    j = d["joints"]
    best, where = 9.0, ""
    for side in ("Left", "Right"):
        for name, a, b, radius in LIMB_SEGMENTS:
            p, q = j[a + side], j[b + side]
            ab = q - p
            k = max(0.0, min(1.0, (eye - p).dot(ab) / max(ab.length_squared, 1e-9)))
            dist = (eye - (p + ab * k)).length - radius
            if dist < best:
                best, where = dist, f"{name} ({side.lower()})"
    return round(best, 3), where


def snatch_angles(direction, facing):
    """FultonSnatchView.Angles (Unity vectors): yaw from +Z toward +X, pitch positive down; straight
    down the yaw is the facing's."""
    d = np.asarray(direction, float)
    length = np.linalg.norm(d)
    if length < 1e-5:
        d, length = np.asarray(facing, float), max(1e-5, np.linalg.norm(facing))
    d = d / length
    horizontal = math.hypot(d[0], d[2])
    w = min(1.0, max(0.0, (horizontal - 0.15) / 0.25))
    f = np.array([facing[0], facing[2]], float)
    f = f / np.linalg.norm(f)
    blended = np.array([d[0], d[2]]) / horizontal * w + f * (1.0 - w) if horizontal > 1e-5 else f
    return math.degrees(math.atan2(blended[0], blended[1])), -math.degrees(math.asin(max(-1.0, min(1.0, d[1]))))


SNATCH_SWING, SNATCH_HOLD, SNATCH_MIN_PITCH, SNATCH_MAX_PITCH = 0.5, 2.0, 20.0, 62.0  # FultonSnatchView


def snatch_view(state, eye):
    """FultonSequence.DriveSnatchCamera: from where the player looked at the catch (the aircraft) to the
    feet over SwingSeconds, then on the feet (the follow's 0.12 s smoothing left out)."""
    tau = state["t"] - PRE_CATCH
    feet = (state["dangle"]["joints"]["AnkleLeft"] + state["dangle"]["joints"]["AnkleRight"]) / 2
    yaw, pitch = snatch_angles(b2u(feet - eye), (0.0, 0.0, -1.0))
    pitch = min(SNATCH_MAX_PITCH, max(SNATCH_MIN_PITCH, pitch))
    if tau < SNATCH_SWING:
        s0 = plan_sample(PRE_CATCH)
        start_yaw, start_pitch = FX.look_angles(b2u(s0["air"] + Vector((0, -20, 3)) - eye))
        k = smoothstep(tau / SNATCH_SWING)
        yaw = start_yaw + FX._delta_angle(start_yaw, yaw) * k
        pitch = start_pitch + (pitch - start_pitch) * k
    return yaw, pitch


def fp_eye_for(yaw):
    return spine3.matrix_world.translation + Quaternion((0, 0, 1), yaw) @ EYE_FROM_SPINE3


def clip_start_angles():
    """Where the player is looking when the brace starts (FultonClipIn's start rotation): the aircraft."""
    s = plan_sample(BRACE_TIME)
    eye = BRACE_START_ROOT + Vector((0, EYE_FROM_SPINE3.y, 1.62))
    return FX.look_angles(b2u(s["air"] + Vector((0, -20, 3)) - eye))


def frame_view(view, state):
    harness_point = state["root"] + Vector((0, 0, 1.25))
    cam_data.type = "PERSP"
    cam_data.sensor_fit = "AUTO"
    if view == "side":
        return frame_side(state)
    if view == "front":
        cam_data.lens = 35
        eye = harness_point + Quaternion((0, 0, 1), state["yaw"]) @ Vector((0.4, -5.2, 0.2))
        look(eye, harness_point + Vector((0, 0, 0.1)))
        return eye
    if view == "quarter":
        cam_data.lens = 30
        eye = harness_point + Quaternion((0, 0, 1), state["yaw"]) @ Vector((4.6, 3.8, 1.0))
        look(eye, harness_point + Vector((0, 0, 0.15)))
        return eye
    if view == "kit":
        # A bystander a few metres off the kit's far side, so the player proxy does not block it.
        cam_data.lens = 28
        kit_pos = kit_root.matrix_world.translation
        eye = kit_pos + Vector((3.2, -2.6, 1.6))
        target = kit_pos + Vector((0, 0, 0.6)) if state["t"] < LIFT_OFF + 0.6 else kit_pos.lerp(state["balloon"], 0.5)
        look(eye, target)
        return eye
    if view == "kitwide":
        # A bystander 7 m off the kit, framing the whole envelope as it stands, tips and lifts off.
        cam_data.lens = 30
        kit_pos = kit_root.matrix_world.translation
        target = kit_pos + Vector((0, 0, 1.6)) if state["t"] < LIFT_OFF + 1.6 else kit_pos.lerp(state["balloon"], 0.6)
        eye = kit_pos + Vector((6.2, -3.8, 1.7))
        look(eye, target)
        return eye
    if view == "fpballoon":
        # The player's own eye watching the balloon (in game you can look where you like).
        cam_data.sensor_fit = "VERTICAL"
        cam_data.angle = math.radians(60.0)
        eye = fp_eye(state)
        target = state["balloon"] if state["t"] >= APPEAR else kit_root.matrix_world.translation
        direction = target - eye
        horizontal = Vector((direction.x, direction.y)).length
        max_rise = math.tan(math.radians(85.0)) * max(horizontal, 1e-3)
        if direction.z > max_rise:
            target = eye + Vector((direction.x, direction.y, max_rise))
        look(eye, target)
        return eye
    if view == "fpsnatch":
        # The player's eye on the line with the snatch camera (FultonSnatchView), then as fp.
        cam_data.sensor_fit = "VERTICAL"
        cam_data.angle = math.radians(60.0)
        eye = fp_eye(state)
        if state.get("dangle") is not None and state["t"] - PRE_CATCH <= D_LIFT_OFF + SNATCH_HOLD:
            yaw, pitch = snatch_view(state, eye)
            state["camera_angles"] = (round(yaw, 1), round(pitch, 1))
            look(eye, eye + u2b(*FX.view_direction(yaw, pitch)))
            return eye
        return frame_view("fp", state)
    if view == "fpfeet":
        # The player's eye on the line looking down at their own feet, as you would during the tow.
        cam_data.sensor_fit = "VERTICAL"
        cam_data.angle = math.radians(60.0)
        eye = fp_eye(state)
        d = state.get("dangle")
        if d is None:
            return frame_view("fp", state)
        # Straight at them (the snatch camera's pitch limits are for the snatch, not for a body lying back).
        feet = (d["joints"]["AnkleLeft"] + d["joints"]["AnkleRight"]) / 2
        yaw, pitch = snatch_angles(b2u(feet - eye), (0.0, 0.0, -1.0))
        state["camera_angles"] = (round(yaw, 1), round(pitch, 1))
        look(eye, eye + u2b(*FX.view_direction(yaw, pitch)))
        return eye
    if view == "chase":
        # Third person beside the body on the line and a little behind it (a free camera's view).
        cam_data.lens = 30
        d = state.get("dangle")
        centre = (d["ring"] + (d["joints"]["AnkleLeft"] + d["joints"]["AnkleRight"]) / 2) / 2 if d else state["root"] + Vector((0, 0, 1.0))
        eye = centre + Vector((-4.2, -1.6, 0.9))
        look(eye, centre)
        return eye
    if view == "snatch":
        # A bystander near the kit as the line takes the player off the ground, following them up.
        cam_data.lens = 26
        d = state.get("dangle")
        centre = d["joints"]["Pelvis"] if d else state["root"] + Vector((0, 0, 1.0))
        eye = Vector((-6.5, -4.5, 1.3))
        look(eye, centre)
        return eye
    if view == "fpclip":
        # The player's eye through the clip-in (FultonClipIn.DriveCamera), as fp before and after it.
        cam_data.sensor_fit = "VERTICAL"
        cam_data.angle = math.radians(60.0)
        eye = fp_eye(state)
        clip = state["clip"]
        if clip is not None and not clip["done"]:
            # The camera FultonClipIn drove (pose_scene placed the carabiner in its frame).
            yaw, pitch = clip["camera"]
            state["camera_angles"] = (round(yaw, 1), round(pitch, 1))
            look(eye, eye + u2b(*FX.view_direction(yaw, pitch)))
            return eye
        return frame_view("fp", state)
    if view == "clip":
        # A bystander a couple of metres off the player's right front, on the chest.
        cam_data.lens = 28
        chest = spine3.matrix_world.translation
        eye = chest + Quaternion((0, 0, 1), state["yaw"]) @ Vector((-1.0, -2.1, 0.4))
        look(eye, chest + Quaternion((0, 0, 1), state["yaw"]) @ Vector((0.28, -0.3, -0.22)))
        return eye
    if view == "airside":
        # Off the aircraft's left side, a little ahead and below: lamps, beacons on the skin.
        cam_data.lens = 35
        air = state["sample"]["air"]
        eye = air + Vector((-38.0, 6.0, -9.0))
        look(eye, air + Vector((0, -13.0, 0.5)))
        return eye
    if view == "flares":
        # A bystander 130 m off the flight path, abeam: the aircraft climbing away and its flares.
        cam_data.lens = 30
        air = state["sample"]["air"]
        eye = Vector((-130.0, air.y - 30.0, 2.0))
        look(eye, air + Vector((0, -35.0, -30.0)))
        return eye
    if view == "flarefix":
        # A fixed bystander 150 m off the flight path where the catch's flares pop: they fall away
        # behind the climbing aircraft and their smoke stays.
        cam_data.lens = 24
        pop = aircraft_pose(FLARE_POPS[0] if FLARE_POPS else PRE_CATCH + 0.7)[0]
        eye = Vector((-150.0, pop.y + 30.0, 2.0))
        look(eye, Vector((0.0, pop.y + 35.0, pop.z * 0.62)))
        return eye
    if view == "lights":
        # A bystander 60 m off the approach line, ahead of the aircraft: its front left quarter.
        cam_data.lens = 40
        air = state["sample"]["air"]
        eye = Vector((-60.0, air.y + 70.0, 2.0))
        look(eye, air + Vector((0, -8.0, 0)))
        return eye
    if view == "abeam":
        # A bystander 75 m off the approach line abeam the balloon: the leaning line, the balloon and
        # the aircraft meeting it (or pulling up over it on a go-around).
        cam_data.lens = 22
        target = Vector((0.0, STATION.y, STATION.z * 0.55))
        eye = Vector((-75.0, STATION.y - 10.0, 1.8))
        look(eye, target)
        return eye
    if view == "winch":
        # Abeam on the aircraft's left and a little below, framing the line from the player up to the
        # bay: the player winched up into it.
        cam_data.lens = 35
        top = state["upper"] if state["winching"] else state["sample"]["air"]
        target = top.lerp(state["lower"], 0.5)
        distance = 24.0 + 1.1 * (top - state["lower"]).length
        eye = target + Vector((-1.0, 0.12, -0.1)) * distance
        look(eye, target)
        return eye
    if view == "ground":
        cam_data.lens = 22
        eye = Vector((24.0, -20.0, 1.7))
        target = state["root"] + (state["upper"] - state["root"]) * 0.35
        look(eye, target)
        return eye
    if view == "fp":
        cam_data.sensor_fit = "VERTICAL"
        cam_data.angle = math.radians(60.0)
        eye = fp_eye(state)
        if state["aircraft_visible"]:
            target = state["sample"]["air"] + Vector((0, -20, 3))
        elif state["t"] >= APPEAR:
            target = state["balloon"]
        else:
            target = state["root"] + Vector((0.75, -3.0, 0.0))
        # EFT clamps look pitch; keep the preview inside +-85 degrees.
        direction = target - eye
        horizontal = Vector((direction.x, direction.y)).length
        max_rise = math.tan(math.radians(85.0)) * max(horizontal, 1e-3)
        if direction.z > max_rise:
            target = eye + Vector((direction.x, direction.y, max_rise))
        look(eye, target)
        return eye
    raise ValueError(view)


def apply_fade(path, fade):
    """FultonRideEffects' black canvas over the view, `fade` (0 to 1) opaque."""
    image = bpy.data.images.load(str(path))
    pixels = np.empty(len(image.pixels), np.float32)
    image.pixels.foreach_get(pixels)
    pixels = pixels.reshape(-1, 4)
    pixels[:, :3] *= 1.0 - fade
    image.pixels.foreach_set(pixels.ravel())
    image.filepath_raw = str(path)
    image.file_format = "PNG"
    image.save()
    bpy.data.images.remove(image)


measurements = []
for t in TIMES:
    state = pose_scene(t)
    m = measure(state)
    m["clip"] = state["clip"]
    m["flares_shown"] = update_flares(t)
    m["views"] = {}
    measurements.append(m)
    if MEASURE_ONLY:
        print("MEASURE", json.dumps(m))
        continue
    for view in VIEWS:
        hide_head = view in ("fp", "fpballoon", "fpclip", "fpsnatch", "fpfeet")
        state["head"].hide_render = hide_head
        state["helmet"].hide_render = hide_head
        # Before the brace the first-person view looks down at the kit; the blocky proxy body
        # would fill it, where in game only the arms and weapon show.
        for part in mannequin_parts:
            if part not in (state["head"], state["helmet"]):
                part.hide_render = state.get("dangle") is not None or (
                    view in ("fp", "fpballoon", "fpclip", "fpsnatch", "fpfeet") and state["t"] < BRACE_TIME)
        if state.get("dangle") is not None:
            # In first person, what the game draws of you on the line (FP_HIDDEN).
            first_person = view in ("fp", "fpballoon", "fpclip", "fpsnatch", "fpfeet")
            for part in figure_parts:
                stem = part.name.split(".")[0]
                part.hide_render = first_person and stem in FP_HIDDEN
        eye = frame_view(view, state)
        lit = update_lamps(eye, t, state["aircraft_visible"])
        lit += update_balloon_lamps(eye, t, state)
        m["views"][view] = {"lamps_lit": lit, "camera_angles": state.pop("camera_angles", None)}
        # Orthographic diagram: keep the line about two pixels wide.
        set_line_width(eye, state, 2 * cam_data.ortho_scale / WIDTH if view == "side" else None)
        path = out_dir / f"{view}_{t:06.2f}.png"
        scene.render.filepath = str(path)
        bpy.ops.render.render(write_still=True)
        if view in ("fp", "fpballoon", "fpclip", "fpsnatch", "fpfeet") and state["sample"]["fade"] > 1e-3 and t >= CAUGHT_AT:
            # FultonRideEffects: the view fades to black as the winch reaches the hatch.
            apply_fade(path, state["sample"]["fade"])
            m["views"][view]["fade"] = round(state["sample"]["fade"], 3)
    print("MEASURE", json.dumps(m))

# Dense sweep around the catch for clearance and the endpoint-error check (no renders).
sweep = []
t, sweep_end = (GA_START, GA_START + 8.0) if GO_AROUND is not None else (PRE_CATCH - 0.3, PRE_CATCH + 3.0)
while t <= sweep_end + 1e-6:
    state = pose_scene(t)
    sweep.append(measure(state))
    t += 0.05

summary = {
    "proxies": ("shipped Neptune (payload) with the yoke at its CatchPoint" if NEPTUNE else
                "IL-76 proportion proxy with chin yoke lock") + "; 1.8 m mannequin proxy" +
               ("; from the catch an articulated figure with EFT's proportions posed by FultonDangle" if DANGLE is not None else ""),
    "plan": {k: v for k, v in plan.items() if k != "frames"},
    "balloonAboveCatch": BALLOON_ABOVE_CATCH,
    "balloonStationBlender": [round(c, 3) for c in STATION],
    "wind": {"lean": LEAN, "strength": round(WIND_STRENGTH, 3), "windy": WINDY, "catchZ": CATCH_Z},
    "darkness": DARKNESS,
    "goAround": {k: v for k, v in GO_AROUND.items() if k != "frames"} if GO_AROUND is not None else None,
    "kitPropOffsetUnity": KIT_PROP_OFFSET_UNITY,
    "frames": measurements,
    "sweep": sweep,
    "sweep_min": {
        key: min((m[key] for m in sweep if m.get(key) is not None), default=None)
        for key in ("aircraft_to_body_m", "aircraft_to_line_m", "aircraft_to_balloon_m")
    },
    "max_line_endpoint_error_m": max(m.get("line_endpoint_error_m", 0.0) for m in sweep + measurements),
}
(out_dir / "measurements.json").write_text(json.dumps(summary, indent=1))
print("PREVIEW_OK", out_dir, json.dumps(summary["sweep_min"]), summary["max_line_endpoint_error_m"])
