"""Renders the pickup aircraft and the airdropped kit from the shipped payload, the way the
plugin builds them (backface culling on, as Unity's Standard shader does).

    blender -b --factory-startup --python review_airdrop.py -- <fulton_props.json> <textures_dir> <out_dir>
            <drop.json> [--samples 32] [--scenes neptune,drop]

<drop.json> comes from plan-export --drop (FultonDropPlanner, the code the plugin runs, with
the Neptune's bomb bay). The site frame is the brace point at the origin with the pickup
heading +Y (Unity +Z); the player's eye is 1.7 m above it.

Writes <out_dir>/ctx_*.png:
  neptune_*   the Neptune with the Skyhook yoke and deflector cables (FultonAircraft layout):
              three-quarter, side, below, nose, top, and from behind
  drop_*      the drop run seen from the brace point (it comes along the approach line, from the
              direction the player faces), the kit leaving the bomb bay, the canopy open, the
              descent near the ground, landing, and the racetrack: the first turn behind the
              player, the return leg off to the side, the turn back in and the join;
              drop_arrival_* the aircraft on its arrival leg (FultonIngress, A-10 style: far out and
              above the drop run, descending onto it), times before the run starts
The canopy here is TSC's authored one; in game the kit uses EFT's own airdrop parachute by
default (FultonNativeChute), which only exists inside the game's bundles.
"""
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Quaternion, Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
ARGS = sys.argv[sys.argv.index("--") + 1:]
DROP = json.load(open(ARGS[3]))
SCENES = set(ARGS[ARGS.index("--scenes") + 1].split(",")) if "--scenes" in ARGS else {"neptune", "drop"}
import review_context as R  # noqa: E402  (scene helpers; renders nothing on import)

EYE = Vector((0.0, 0.0, 1.7))
YOKE_NOSE = None


def u2b(v):
    return Vector((v[0], v[2], v[1]))


def aircraft_matrix(heading, pitch, bank):
    """FultonSiteValidator.DropAttitude in Blender axes: heading from +Y toward +X, nose up, right wing down."""
    h, p, b = (math.radians(a) for a in (heading, pitch, bank))
    forward = Vector((math.sin(h) * math.cos(p), math.cos(h) * math.cos(p), math.sin(p)))
    right = Vector((math.cos(h), -math.sin(h), 0.0))
    up = right.cross(forward)
    right, up = right * math.cos(b) - up * math.sin(b), up * math.cos(b) + right * math.sin(b)
    return Matrix((right, forward, up)).transposed()


def build_aircraft():
    """The Neptune with the yoke at its CatchPoint and cables from the yoke's FendRoot to the wingtips."""
    root, anchors = R.build(R.payload, "Neptune")
    asset = R.payload["assets"]["Neptune"]
    local = {k: u2b(a["position"]) for k, a in asset["anchors"].items()}
    yoke, yoke_anchors = R.build(R.payload, "Yoke", tuple(local["CatchPoint"]))
    yoke.parent = root
    fend = local["CatchPoint"] + (u2b(R.payload["assets"]["Yoke"]["anchors"]["FendRoot"]["position"]))
    for tip in ("WingLeft", "WingRight"):
        cable = R.line(fend, local[tip], radius=0.03, colour=(0.17, 0.17, 0.16))
        cable.parent = root
    props = [o for o in bpy.data.objects if o.name in ("Neptune_PropLeft", "Neptune_PropRight")]
    return root, local, props


def place_aircraft(root, local, catch_point, heading, pitch=0.0, bank=0.0, prop_angle=0.0, props=()):
    rot = aircraft_matrix(heading, pitch, bank)
    root.rotation_mode = "QUATERNION"
    root.rotation_quaternion = rot.to_quaternion()
    root.location = Vector(catch_point) - rot @ local["CatchPoint"]
    for prop in props:
        prop.rotation_mode = "QUATERNION"
        prop.rotation_quaternion = Quaternion((0, 1, 0), math.radians(prop_angle))
    bpy.context.view_layer.update()


def scene_neptune():
    R.reset()
    R.ground(colour=(0.18, 0.18, 0.15))
    root, local, props = build_aircraft()
    place_aircraft(root, local, (0.0, 0.0, 20.0), 0.0, prop_angle=17.0, props=props)
    centre = Vector((0.0, -14.0, 22.0))
    for name, loc, fov in (
            ("neptune_three_quarter", (24.0, 14.0, 26.0), 40),
            ("neptune_side", (45.0, -14.0, 21.0), 42),
            ("neptune_below", (8.0, -4.0, 2.0), 55),
            ("neptune_top", (0.0, -14.0, 70.0), 40),
            ("neptune_behind", (-12.0, -50.0, 25.0), 38)):
        R.camera(loc, target=tuple(centre), lens_fov_v=fov)
        R.render(name)
    R.camera((6.0, 8.0, 18.5), target=(0.0, -1.5, 20.6), lens_fov_v=42)
    R.render("neptune_nose_yoke")


def arrival_at(t):
    """Arrival-leg pose at t seconds before the drop run starts (t < 0): catch point and velocity."""
    frames = DROP["arrival"]["frames"]
    i = max(0, min(len(frames) - 1, int(round((t + DROP["arrival"]["seconds"]) * DROP["fps"]))))
    f = frames[i]
    return f[1:4], f[4:7]


def frame_at(t):
    frames = DROP["frames"]
    i = max(0, min(len(frames) - 1, int(round(t * DROP["fps"]))))
    return frames[i]


def scene_drop():
    R.reset()
    R.ground(size=4000.0, colour=(0.2, 0.2, 0.16))
    root, local, props = build_aircraft()
    kit, _ = R.build(R.payload, "Kit", (0.0, 0.0, 0.0), flap=0.0)
    chute, _ = R.build(R.payload, "Chute")
    landing = u2b(DROP["landing"])
    away = Vector((landing.x, landing.y, 0.0)).normalized()

    def pose(t):
        if t < 0.0:
            p, v = arrival_at(t)
            heading = math.degrees(math.atan2(v[0], v[2]))
            pitch = math.degrees(math.atan2(v[1], math.hypot(v[0], v[2])))
            place_aircraft(root, local, u2b(p), heading, pitch, 0.0, prop_angle=t * 7200.0, props=props)
            for obj in [kit, chute, *kit.children, *chute.children]:
                obj.hide_render = True
            return u2b(p), None
        f = frame_at(t)
        place_aircraft(root, local, u2b(f[1:4]), f[4], f[5], f[6], prop_angle=t * 7200.0, props=props)
        released, landed = f[8] == 1, f[9] == 1
        kit.hide_render = chute.hide_render = not released
        for child in list(kit.children) + list(chute.children):
            child.hide_render = not released
        if not released:
            return u2b(f[1:4]), None
        pos = u2b(f[10:13])
        kit.location = pos
        kit.rotation_mode = "QUATERNION"
        # Unity yaw (from +Z toward +X) is a clockwise turn seen from above in Blender.
        kit.rotation_quaternion = Quaternion((0, 0, 1), -math.radians(f[13]))
        velocity = u2b(f[16:19])
        speed = velocity.length
        lean = 0.0
        lean_dir = (0.0, 1.0)
        if speed > 0.1 and not landed:
            trail = -velocity.normalized()
            lean = math.degrees(math.acos(max(-1.0, min(1.0, trail.z))))
            horizontal = Vector((trail.x, trail.y))
            if horizontal.length > 1e-4:
                horizontal.normalize()
                lean_dir = (horizontal.x, horizontal.y)
        R.pose_chute(chute, f[13], pos + Vector((0.0, 0.0, R.KIT_MOUTH)), f[14], f[15], lean_deg=lean, lean_dir=lean_dir,
                     away=(away.x, away.y))
        return u2b(f[1:4]), pos

    arrival = DROP.get("arrival", {}).get("seconds", 0.0)
    shots = tuple((f"drop_arrival_{k}", -arrival + o, "aircraft", fov) for k, o, fov in
                  (("appears", 0.3, 20), ("descending", arrival * 0.55, 30)) if arrival > 0.0) + (
        ("drop_inbound", DROP["releaseTime"] - 2.0, "aircraft", 50),
        ("drop_release", DROP["releaseTime"] + 0.4, "kit", 55),
        ("drop_canopy_open", DROP["releaseTime"] + 4.0, "kit", 40),
        ("drop_descent", DROP["landTime"] - 2.5, "kit", 60),
        ("drop_landed", DROP["landTime"] + 1.0, "landing", 60),
        ("drop_down", DROP["landTime"] + 2.9, "landing", 60),
        ("drop_turn", DROP["releaseTime"] + 8.0, "aircraft", 30),
        ("drop_return", DROP["landTime"] + 5.0, "aircraft", 30),
        ("drop_turn_in", DROP["joinTime"] - 10.0, "aircraft", 30),
        ("drop_join", DROP["joinTime"] - 2.0, "aircraft", 40),
    )
    for name, t, target, fov in shots:
        aircraft, kit_pos = pose(t)
        if t < 0.0:
            R.camera(tuple(EYE), target=tuple(aircraft), lens_fov_v=fov)
            R.render(name)
            print("DROP_SHOT", name, f"t={t:.2f}", "aircraft", tuple(round(c, 1) for c in aircraft))
            continue
        if target == "aircraft":
            aim = aircraft + Vector((0.0, -10.0, 1.0))
        elif target == "kit":
            aim = kit_pos + Vector((0.0, 0.0, 2.5))
        else:
            aim = landing + Vector((0.6, -0.4, 0.4))
        R.camera(tuple(EYE), target=tuple(aim), lens_fov_v=fov)
        R.render(name)
        print("DROP_SHOT", name, f"t={t:.2f}", "aircraft", tuple(round(c, 1) for c in aircraft),
              "kit", tuple(round(c, 2) for c in kit_pos) if kit_pos is not None else None)


if "neptune" in SCENES:
    scene_neptune()
if "drop" in SCENES:
    scene_drop()
print("AIRDROP_REVIEW_DONE")
