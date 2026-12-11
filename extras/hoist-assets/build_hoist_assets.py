"""Builds the TSC hoist props in Blender (4.2 LTS) with the Fulton asset pipeline.

    python make_hoist_decals.py decals
    blender -b --factory-startup --python build_hoist_assets.py -- <work> decals [--only Hook] [--fast]

With Blender as a Python module (bpy 4.2 on Python 3.11) the same runs as
``python blender_run.py build_hoist_assets.py -- <work> decals`` (blender_run.py imports bpy first).

Outputs, all regenerated from this file, ../fulton-assets/build_fulton_assets.py and the decals:
  <work>/runtime/hoist_props.json              TSC runtime mesh payload (loaded without bundles)
  <work>/textures/hoist_<asset>_{albedo.jpg,normal.png,mask.png}
  <work>/blend/Hoist_<Asset>{_source,}.blend   the scenes before and after the bake
  <work>/fbx/Hoist_<Asset>.fbx

The props use the Fulton surfaces (worn webbing, chipped paint on steel, rubber, bare steel),
the same atlas bake (colour x ambient occlusion, tangent normal, Unity metallic-gloss mask)
and the same payload format (schema 1; Unity (x, y, z) = Blender (x, z, y), triangles
reversed); only the root is TSC_HOIST_PROPS and the files are named hoist_*.

Assets
  Hook     the rescue hook block, hanging from its top (the cable's end, the origin): the
           cable's swaged ferrule, a rubber bumper, a painted weight, a swivel and a forged hook
           with a spring latch. ANCHOR_Seat is the inside of the hook's bow, where the harness's
           master link sits: HOOK_SEAT below the top (HoistBodyPose.RingBelowHookTop).
  Harness  the Fulton chest harness (belt, back pad, shoulder straps, chest D-ring) without its
           line carabiner and grab handles, with a second D-ring on the left strap, two lifting
           straps (PART_RiserLeft, PART_RiserRight) forward from the D-rings to a steel master
           link (PART_Link) in front of the chest. The link's top inside is HARNESS_LINK_SEAT
           (HoistBodyPose.RingInHarness): the hook hangs there; ANCHOR_LinkBottom is its bottom
           bow, where the seat's riser ends. Each riser pivots at the link with its local +Y
           (Unity +Z) toward its D-ring, so the runtime can turn and stretch it to the ring where
           the fit over the gear has moved it. Origin: Spine3 as the bind pose has it.
  Seat     the sit harness that carries the weight: a padded waist belt with a buckle and gear
           loops (PART_Belt), a belay loop at its front (in the body), a padded loop round each
           thigh (PART_LoopLeft, PART_LoopRight: the runtime hangs each on its thigh bone), a strap
           from the belay loop down to each leg loop (PART_SpanLegLeft, PART_SpanLegRight) and the
           third lifting strap from the belay loop up to the master link (PART_SpanRiser). The
           span straps pivot at the belay loop with their local +Y (Unity +Z) along them and their
           face's normal +Z (Unity +Y): the runtime aims and stretches them every frame to
           ANCHOR_LegTieLeft, ANCHOR_LegTieRight (on the leg loops) and the master link.
           Origin: the pelvis as the bind pose has it (axes the bind pose's world axes); sized over
           EFT's USEC outfit (waist and thigh bands measured on its meshes).
  Boom     the rescue hoist over the right cabin door: a painted drum with its motor, gearbox,
           junction box and level wind, on an arm from a mounting plate on the fuselage. The
           origin is where the cable leaves the level wind; +X is outboard, the arm runs inboard
           to the plate at BOOM_ROOT.
"""
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "fulton-assets"))
import build_fulton_assets as B  # noqa: E402  (helpers only; it builds nothing on import)

PAYLOAD_ROOT = "TSC_HOIST_PROPS"

# The hook block (metres, Blender: +Z up, the hook's bow in the XZ plane, opening to +X).
HOOK_SEAT = 0.225          # HoistBodyPose.RingBelowHookTop: the top to the inside of the bow
HOOK_BOW_RADIUS = 0.028    # the bow's centre line
HOOK_SEAT_HALF = 0.012     # half the bow's thickness at the seat
# The bow's centre: its centre line passes HOOK_SEAT + HOOK_SEAT_HALF below the top.
HOOK_BOW_CENTRE_Z = -(HOOK_SEAT + HOOK_SEAT_HALF) + HOOK_BOW_RADIUS

# The harness (Blender harness frame: x right, y forward, z up; Unity (x, y, z) = (x, z, y)).
# HoistBodyPose.RingInHarness is Unity (0.14, 0.05, 0.40): the link's top inside.
HARNESS_LINK_SEAT = (0.14, 0.40, 0.05)
LINK_INNER_LENGTH = 0.065
LINK_INNER_WIDTH = 0.048
LINK_ROD = 0.0065
RISER_WIDTH = 0.038
RISER_THICKNESS = 0.0045

# EFT's bind pose (Blender axes: FultonSkeleton's Unity (x, y, z) as (x, z, y)).
BIND_PELVIS = Vector((0.0, -0.0152, 0.928))
BIND_SPINE3 = Vector((0.0021, -0.0879, 1.3168))
BIND_THIGH = {-1: Vector((-0.0909, 0.0056, 0.9354)), 1: Vector((0.0909, 0.0056, 0.9354))}
BIND_KNEE = {-1: Vector((-0.1474, 0.1016, 0.4930)), 1: Vector((0.1474, 0.1016, 0.4930))}
# The waist belt (seat frame: from the pelvis): centre, half-width, half-depth (over the shirt and trousers'
# waist, measured: x +-0.17, front +0.145, back -0.12 in the world, plus a margin), and its tilt (lower in front).
SEAT_BELT_CENTRE = (0.0, 0.028, 0.097)
SEAT_BELT_HALF = (0.182, 0.146)
SEAT_BELT_TILT = 0.018
# The leg loops: this far down each thigh from the hip joint, this radius round its axis (the trousers' thigh band
# measured 0.112 to 0.120 on average about the axis), sitting square to the thigh.
LEG_LOOP_DOWN = 0.12
LEG_LOOP_RADIUS = 0.124
# The belay loop at the belt's front centre (seat frame): from the belt down to the leg loops' tie-in.
BELAY_TOP_Z = 0.07
BELAY_BOTTOM_Z = -0.035

# The hoist (Blender: +X outboard, +Y forward, +Z up; origin at the cable's exit).
DRUM_CENTRE_Z = 0.17
DRUM_RADIUS = 0.12
BOOM_ROOT = -1.15           # HoistPolicy.BoomRootRight - HoistPolicy.PulleyRight
BOOM_HEIGHT = 0.17

B.ATLAS.update({"Hook": (512, 0.04, 1.0), "Harness": (1024, 0.12, 1.0), "Seat": (1024, 0.12, 1.0), "Boom": (1024, 0.25, 1.0)})
# The hook's and the arm's paint: a worn, grimy rescue yellow (darker and duller than the Fulton hazard yellow).
B.SURFACES["HoistYellow"] = ("paint", B.srgb(150, 116, 40), 0.62)


# --------------------------------------------------------------------------- shared helpers

def sweep(name, path, radii, col, mat, verts=14, flat=1.0, normal_hint=(0, 1, 0)):
    """A tube along `path` (Vectors) with a radius per point; the section is `flat` times as deep
    along `normal_hint` (kept square to the path) as it is wide across it. Caps both ends."""
    pts = [Vector(p) for p in path]
    hint = Vector(normal_hint).normalized()
    sections = []
    for i, p in enumerate(pts):
        d = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        normal = (hint - d * hint.dot(d)).normalized()
        binormal = d.cross(normal).normalized()
        r = radii[i]
        sections.append([p + normal * math.cos(a) * r * flat + binormal * math.sin(a) * r
                         for a in (2 * math.pi * k / verts for k in range(verts))])
    return B.ring_solid(name, sections, col, mat, closed=False, smooth_angle=75)


def resample(points, step):
    """Points along a polyline every `step` metres (Catmull-Rom first, so corners round off)."""
    path = B.catmull(points, 8)
    out = [path[0]]
    acc = 0.0
    for a, b in zip(path, path[1:]):
        seg = (b - a).length
        acc += seg
        if acc >= step:
            out.append(b)
            acc = 0.0
    if (out[-1] - path[-1]).length > 1e-6:
        out.append(path[-1])
    return out


def pivot(obj, point, forward, up=(0, 0, 1)):
    """Puts the object's origin at `point` with its local +Y along `forward` (and +Z as near `up`
    as it can be), without moving its geometry."""
    f = Vector(forward).normalized()
    u = Vector(up)
    u = (u - f * u.dot(f))
    if u.length < 1e-6:
        u = f.orthogonal()
    u.normalize()
    x = f.cross(u).normalized()
    rot = Matrix((x, f, u)).transposed().to_4x4()
    frame = Matrix.Translation(Vector(point)) @ rot
    bpy.context.view_layer.update()
    obj.data.transform(frame.inverted() @ obj.matrix_world)
    obj.matrix_world = frame
    return obj


def remove(name):
    obj = bpy.data.objects.get(name)
    if obj is not None:
        bpy.data.objects.remove(obj, do_unlink=True)


# --------------------------------------------------------------------------- hook

def build_hook(col):
    """The rescue hook block, hanging from the cable's end at the origin (see the module notes)."""
    # The cable's swaged ferrule, into the bumper.
    B.lathe("HookFerrule", [(0.0, 0.004), (0.0055, 0.004), (0.0068, 0.0), (0.0086, -0.010), (0.0090, -0.026),
                            (0.0085, -0.040), (0.0, -0.040)], col, "SteelDull", 20, "Z")
    # The rubber bumper bell: it meets the hoist's stop first when the hook comes home.
    B.lathe("HookBumper", [(0.0, -0.028), (0.0105, -0.028), (0.0125, -0.034), (0.020, -0.048), (0.031, -0.064),
                           (0.0375, -0.076), (0.0385, -0.083), (0.0355, -0.088), (0.0, -0.088)], col, "Rubber", 32, "Z")
    # The weight: painted steel, two black bands and its rating.
    B.lathe("HookWeight", [(0.0, -0.087), (0.0325, -0.087), (0.0355, -0.090), (0.0355, -0.142), (0.032, -0.146),
                           (0.019, -0.148), (0.0, -0.148)], col, "HoistYellow", 32, "Z")
    for k, (z0, z1) in enumerate(((-0.098, -0.104), (-0.130, -0.136))):
        B.lathe(f"HookBand{k}", [(0.0, z0), (0.0360, z0), (0.0360, z1), (0.0, z1)], col, "HazardBlack", 32, "Z", caps=True)
    B.decal("HoistYellow", "hook_swl.png", (0.0, 0.0356, -0.117), (0, 1, 0), (-1, 0, 0), 0.044, 0.026, 0.012,
            tint=B.srgb(26, 26, 24, ), opacity=0.9)
    # The swivel under the weight, and its nut.
    B.lathe("HookSwivel", [(0.0, -0.147), (0.0165, -0.147), (0.0175, -0.151), (0.0175, -0.160), (0.0135, -0.163),
                           (0.0135, -0.169), (0.0105, -0.172), (0.0, -0.172)], col, "Steel", 24, "Z")
    # The forged hook: its neck leaves the swivel, steps out to the bow's back, round the seat under the
    # load line and up to the point; thickest at the seat, a little flatter across than in its plane.
    c = HOOK_BOW_CENTRE_Z
    r = HOOK_BOW_RADIUS
    path = [Vector((0.0, 0.0, -0.166)), Vector((0.0, 0.0, -0.176)), Vector((-0.009, 0.0, -0.183)), Vector((-0.020, 0.0, -0.190))]
    for deg in range(160, 361, 10):
        a = math.radians(deg)
        path.append(Vector((r * math.cos(a) * (1.0 if deg >= 180 else 0.97), 0.0, c + r * math.sin(a))))
    path += [Vector((r + 0.0012, 0.0, c + 0.010)), Vector((r, 0.0, c + 0.019)), Vector((r - 0.0035, 0.0, c + 0.026))]
    radii = []
    for p in path:
        a = math.degrees(math.atan2(p.z - c, p.x)) % 360.0
        if p.x > r * 0.5 and p.z > c:
            radii.append(0.0095 - 0.0055 * min(1.0, (p.z - c) / 0.026))  # the point, tapering
        elif p.z > -0.186:
            radii.append(0.0095)  # the neck
        elif 180.0 <= a <= 360.0:
            radii.append(0.0105 + (HOOK_SEAT_HALF - 0.0105) * math.sin(math.radians(a - 180.0)))  # thickest at the seat
        else:
            radii.append(0.0100)
    sweep("HookBody", path, radii, col, "HoistYellow", verts=16, flat=0.82)
    # The spring latch across the throat: a pressed keeper from a pin on the neck to the point's inside.
    a = Vector((-0.010, 0.0, -0.181))
    b = Vector((r - 0.0075, 0.0, c + 0.024))
    keeper = B.flat_strap("HookLatch", [a, a.lerp(b, 0.5) + Vector((0.0, 0.0, 0.0015)), b], 0.011, 0.0024, col, "SteelDull",
                          outward=(0, 0, 1))
    pin = B.cylinder("HookLatchPin", 0.0024, 0.020, (a.x, 0.0, a.z), col, "Steel", 10, rot=(math.pi / 2, 0, 0))
    spring = B.torus("HookLatchSpring", 0.0045, 0.0011, (a.x, 0.0, a.z), col, "SteelDull", rot=(math.pi / 2, 0, 0),
                     major_seg=12, minor_seg=5)
    B.anchor("CableEnd", (0.0, 0.0, 0.0), col)
    B.anchor("Seat", (0.0, 0.0, -HOOK_SEAT), col)
    return col


# --------------------------------------------------------------------------- harness

def link_loop(lx, ly, lz):
    """The master link's centre line: a pear-shaped loop in the YZ plane, its top inside at (lx, ly, lz)."""
    w, rod = LINK_INNER_WIDTH / 2 + LINK_ROD, LINK_ROD
    # Pear-shaped: a tight top bow (where the hook sits) and a wider bottom bow (where the straps' loops
    # ride), joined by straight sides.
    pts = []
    top_r, bot_r = w * 0.55, w
    top_c = lz + rod - top_r
    bot_c = lz - LINK_INNER_LENGTH - rod + bot_r
    for k in range(13):  # top bow, from the right side (+Y) over to the left (-Y)
        t = math.pi * k / 12
        pts.append(Vector((lx, ly + top_r * math.cos(t), top_c + top_r * math.sin(t))))
    for k in range(1, 6):  # left side, widening downward
        f = k / 6
        pts.append(Vector((lx, ly - (top_r + (bot_r - top_r) * f), top_c + (bot_c - top_c) * f)))
    for k in range(13):  # bottom bow
        t = math.pi + math.pi * k / 12
        pts.append(Vector((lx, ly + bot_r * math.cos(t), bot_c + bot_r * math.sin(t))))
    for k in range(1, 6):  # right side, narrowing upward
        f = k / 6
        pts.append(Vector((lx, ly + (bot_r + (top_r - bot_r) * f), bot_c + (top_c - bot_c) * f)))
    return pts, bot_c - bot_r


def build_hoist_harness(col):
    """The Fulton chest harness, rigged for the hoist (see the module notes)."""
    B.build_harness(col)
    bpy.context.view_layer.update()
    # Not on the hoist: the line's carabiner, the grab handles (the hands are on the cable) and their anchors.
    for name in ("PART_Clip", "PART_GripLeft", "PART_GripRight", "ANCHOR_LineAttach", "ANCHOR_GripLeft", "ANCHOR_GripRight",
                 "ANCHOR_HangLoop"):
        remove(name)
    rx, ry, rz = B.HARNESS_CHEST_RING
    # A second D-ring on the left strap, as the right one, for the left lifting strap.
    tab = B.box("HarnessRingTabLeft", (0.03, 0.012, 0.032), (-rx, ry - 0.002, rz - 0.018), col, "Webbing", 0.003, 1)
    left_strap = bpy.data.objects["PART_StrapLeft"]
    B.join([left_strap, tab], "PART_StrapLeft")
    ring = B.torus("HarnessChestRingLeft", 0.026, 0.006, (-rx, ry + 0.006, rz), col, "Steel", rot=(math.pi / 2, 0, 0),
                   major_seg=20, minor_seg=8)
    ring.name = "PART_RingLeft"
    # The master link in front of the chest: the hook hangs in its top, the straps' loops ride its bottom.
    lx, ly, lz = HARNESS_LINK_SEAT
    loop, bottom = link_loop(lx, ly, lz)
    link = B.loop_tube("HarnessMasterLink", loop, LINK_ROD, col, "Steel", 10)
    link.name = "PART_Link"
    B.anchor("LinkSeat", HARNESS_LINK_SEAT, col)
    B.anchor("LinkBottom", (lx, ly, bottom + LINK_ROD), col)
    # The lifting straps: from each D-ring's bottom bar forward to the link's bottom bow, each sewn into a loop
    # round the ring and round the link (bar tacks), side by side on the link.
    bar = Vector((lx, ly, bottom + LINK_ROD))
    for side, label in ((1, "Right"), (-1, "Left")):
        seat = Vector((side * rx, ry + 0.008, rz - 0.024))
        end = bar + Vector((0.0, side * 0.016, 0.0))
        along = (end - seat).normalized()
        pts = [seat + (end - seat) * t for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
        strap = B.flat_strap(f"HarnessRiser{label}", pts, RISER_WIDTH, RISER_THICKNESS, col, "Webbing", outward=(0, 0, 1))
        tack_a = B.box(f"HarnessRiserTackRing{label}", (RISER_WIDTH * 0.9, 0.03, RISER_THICKNESS * 2.4),
                       seat + along * 0.035, col, "Webbing", 0.002, 1,
                       rot=(0.0, 0.0, math.atan2(along.y, along.x) - math.pi / 2))
        tack_b = B.box(f"HarnessRiserTackLink{label}", (RISER_WIDTH * 0.9, 0.03, RISER_THICKNESS * 2.4),
                       end - along * 0.035, col, "Webbing", 0.002, 1,
                       rot=(0.0, 0.0, math.atan2(along.y, along.x) - math.pi / 2))
        riser = B.join([strap, tack_a, tack_b], f"PART_Riser{label}")
        pivot(riser, end, seat - end)
        B.anchor(f"RiserSeat{label}", tuple(seat), col)
    return col


# --------------------------------------------------------------------------- seat

def seat_belt_point(a, grow=0.0):
    """The waist belt's middle line at angle `a` round the waist (0 the front centre, +90 degrees the right side),
    seat frame; a squared ellipse, as the Fulton chest belt, lower in front by the tilt."""
    cx, cy, cz = SEAT_BELT_CENTRE
    rx, ry = SEAT_BELT_HALF
    sx, cxa = math.sin(a), math.cos(a)
    return Vector((cx + (rx + grow) * math.copysign(abs(sx) ** 0.85, sx),
                   cy + (ry + grow) * math.copysign(abs(cxa) ** 0.85, cxa),
                   cz - SEAT_BELT_TILT * cxa))


def thigh_frame(side):
    """A leg loop's centre and axes (seat frame): along the thigh from the hip joint, and two directions square to it
    (forward and outward)."""
    hip = BIND_THIGH[side] - BIND_PELVIS
    axis = (BIND_KNEE[side] - BIND_THIGH[side]).normalized()
    centre = hip + axis * LEG_LOOP_DOWN
    forward = Vector((0.0, 1.0, 0.0))
    forward = (forward - axis * forward.dot(axis)).normalized()
    outward = forward.cross(axis).normalized()
    if outward.x * side < 0:
        outward = -outward
    return centre, axis, forward, outward


def leg_loop_point(side, a, grow=0.0):
    """A point of a leg loop's middle line at angle `a` (0 the front, +90 degrees the outside)."""
    centre, axis, forward, outward = thigh_frame(side)
    r = LEG_LOOP_RADIUS + grow
    return centre + forward * (math.cos(a) * r) + outward * (math.sin(a) * r)


def build_seat(col):
    """The sit harness that carries the weight (see the module notes). Built in the seat frame (the pelvis's bind
    position as origin, the world's axes)."""
    # The waist belt: webbing all round, padding round the back and sides, a buckle left of the front, gear loops.
    belt = [B.loop_strap("SeatBelt", [seat_belt_point(2 * math.pi * k / 72) for k in range(72)], 0.045, 0.007, col, "Webbing",
                         up=(0, 0, 1))]
    belt.append(B.open_strap("SeatBeltPad", [seat_belt_point(math.radians(55 + 250 * k / 47), -0.007) for k in range(48)], 0.07,
                             0.013, col, "Padding"))
    a = math.radians(-24)
    p = seat_belt_point(a, 0.006)
    along = (seat_belt_point(a + 0.01) - seat_belt_point(a - 0.01)).normalized()
    yaw = math.atan2(along.y, along.x)
    belt.append(B.box("SeatBuckle", (0.052, 0.012, 0.05), p, col, "SteelDull", 0.004, 2, rot=(0, 0, yaw)))
    belt.append(B.box("SeatBuckleBar", (0.044, 0.008, 0.012), p + Vector((0.0, 0.0, 0.0)) + along.cross(Vector((0, 0, 1))) * -0.008,
                      col, "Steel", 0.002, 1, rot=(0, 0, yaw)))
    for k, deg in enumerate((70, 110, -70, -110)):
        q = math.radians(deg)
        c = seat_belt_point(q, 0.012)
        o = Vector((c.x, c.y - SEAT_BELT_CENTRE[1], 0.0)).normalized()
        t = (seat_belt_point(q + 0.01) - seat_belt_point(q - 0.01)).normalized()
        pts = [c - t * 0.03 + Vector((0, 0, -0.012)), c - t * 0.03 + o * 0.012 + Vector((0, 0, -0.03)),
               c + t * 0.03 + o * 0.012 + Vector((0, 0, -0.03)), c + t * 0.03 + Vector((0, 0, -0.012))]
        belt.append(B.fixed_strap(f"SeatGearLoop{k}", pts, 0.012, 0.003, col, "Webbing", width_axis=(0, 0, 1)))
    B.join(belt, "PART_Belt")
    # The belay loop at the front centre, from the belt down to the leg loops' tie-in.
    front = seat_belt_point(0.0, 0.010)
    top = Vector((0.0, front.y + 0.004, BELAY_TOP_Z))
    bottom = Vector((0.0, front.y - 0.010, BELAY_BOTTOM_Z))
    belay = []
    loop_pts = []
    for k in range(24):
        t = 2 * math.pi * k / 24
        loop_pts.append(top.lerp(bottom, 0.5 - 0.5 * math.cos(t)) + Vector((0.0, 0.012 * math.sin(t), 0.0)))
    belay.append(B.loop_strap("SeatBelayLoop", loop_pts, 0.024, 0.006, col, "Webbing", up=(1, 0, 0)))
    belay.append(B.box("SeatBelayTack", (0.026, 0.016, 0.03), top + Vector((0.0, 0.004, -0.02)), col, "Webbing", 0.002, 1))
    B.join(belay, "SeatBelay")
    # The leg loops: padded webbing round each thigh, a buckle on the outside.
    for side, label in ((-1, "Left"), (1, "Right")):
        centre, axis, forward, outward = thigh_frame(side)
        parts = [B.loop_strap(f"SeatLegLoop{label}", [leg_loop_point(side, 2 * math.pi * k / 48) for k in range(48)], 0.045, 0.007,
                              col, "Webbing", up=tuple(axis))]
        parts.append(B.open_strap(f"SeatLegPad{label}", [leg_loop_point(side, math.radians(70 + 220 * k / 39), -0.007)
                                                       for k in range(40)], 0.062, 0.012, col, "Padding", up=tuple(axis)))
        bp = leg_loop_point(side, math.radians(90), 0.006)
        rot = Matrix((forward, axis, outward)).transposed().to_euler()
        parts.append(B.box(f"SeatLegBuckle{label}", (0.045, 0.05, 0.012), bp, col, "SteelDull", 0.004, 2, rot=tuple(rot)))
        loop = B.join(parts, f"PART_Loop{label}")
        # Where the tie-in strap meets the loop: its front, a little inside.
        tie = leg_loop_point(side, math.radians(-28), 0.004)
        B.anchor(f"LegTie{label}", tuple(tie), col)
        # The tie-in strap, pivoted at the belay loop's bottom, along its local +Y to the loop, its face forward.
        start = bottom + Vector((side * 0.008, 0.006, 0.006))
        pts = [start.lerp(tie, t) for t in (0.0, 0.33, 0.66, 1.0)]
        strap = B.flat_strap(f"SeatLegTie{label}", pts, 0.024, 0.005, col, "Webbing", outward=(0, 1, 0))
        strap.name = f"PART_SpanLeg{label}"
        pivot(strap, start, tie - start, up=(0, 1, 0))
    # The third lifting strap: from the belay loop's top up to the master link's bottom bow (in the bind pose: the
    # harness's link, from Spine3, in the seat frame), its face forward and up.
    lx, ly, lz = HARNESS_LINK_SEAT
    link_bottom = (BIND_SPINE3 - BIND_PELVIS) + Vector((lx, ly, lz - LINK_INNER_LENGTH))
    start = top + Vector((0.0, 0.008, -0.006))
    pts = [start.lerp(link_bottom, t) for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
    riser = B.flat_strap("SeatRiser", pts, RISER_WIDTH, RISER_THICKNESS, col, "Webbing", outward=(0, 1, 0.4))
    tack = B.box("SeatRiserTack", (RISER_WIDTH * 0.9, 0.012, 0.03), start + (link_bottom - start).normalized() * 0.04, col,
                 "Webbing", 0.002, 1)
    riser = B.join([riser, tack], "PART_SpanRiser")
    pivot(riser, start, link_bottom - start, up=(0, 1, 0))
    B.anchor("RiserTop", tuple(link_bottom), col)
    return col


# --------------------------------------------------------------------------- boom

def build_boom(col):
    """The rescue hoist over the right cabin door (see the module notes)."""
    zc = DRUM_CENTRE_Z
    # The drum housing along the aircraft (Y), chamfered end caps.
    B.lathe("HoistDrum", [(0.0, -0.30), (0.088, -0.30), (0.108, -0.292), (DRUM_RADIUS, -0.275), (DRUM_RADIUS, 0.255),
                          (0.108, 0.272), (0.088, 0.280), (0.0, 0.280)], col, "PaintOlive", 40, "Y", location=(0.0, 0.0, zc))
    for k, y in enumerate((-0.24, 0.0, 0.22)):  # stiffening bands
        B.lathe(f"HoistBand{k}", [(0.0, y - 0.012), (DRUM_RADIUS + 0.006, y - 0.012), (DRUM_RADIUS + 0.006, y + 0.012),
                                  (0.0, y + 0.012)], col, "PaintOlive", 40, "Y", location=(0.0, 0.0, zc))
    # The motor forward of the drum, with cooling fins, and its cover.
    B.lathe("HoistMotor", [(0.0, 0.28), (0.070, 0.28), (0.078, 0.29), (0.078, 0.46), (0.068, 0.475), (0.030, 0.48),
                           (0.0, 0.48)], col, "PaintGrey", 32, "Y", location=(0.0, 0.0, zc))
    for k in range(6):
        y = 0.305 + k * 0.026
        B.lathe(f"HoistFin{k}", [(0.0, y), (0.088, y), (0.088, y + 0.006), (0.0, y + 0.006)], col, "PaintGrey", 32, "Y",
                location=(0.0, 0.0, zc), caps=True)
    # The gearbox aft, the junction box and its conduit on top.
    B.box("HoistGearbox", (0.17, 0.10, 0.19), (0.0, -0.345, zc), col, "PaintOlive", 0.012, 2)
    for k, (x, z) in enumerate(((-0.06, 0.07), (0.06, 0.07), (-0.06, -0.07), (0.06, -0.07))):
        B.cylinder(f"HoistGearboxBolt{k}", 0.008, 0.012, (x, -0.398, zc + z), col, "SteelDull", 8, rot=(math.pi / 2, 0, 0))
    B.box("HoistJunction", (0.10, 0.15, 0.06), (0.0, 0.06, zc + DRUM_RADIUS + 0.025), col, "PaintOlive", 0.008, 2)
    B.curve_tube("HoistConduit", [(-0.05, 0.10, zc + DRUM_RADIUS + 0.04), (-0.25, 0.10, zc + DRUM_RADIUS + 0.05),
                                  (-0.6, 0.05, zc + 0.11)], 0.011, col, "Rubber", 10, 6)
    # The level wind and the cable's exit under the drum: a housing, a guide roller and a flared nozzle.
    B.box("HoistLevelWind", (0.085, 0.22, 0.075), (0.0, 0.0, 0.072), col, "PaintOlive", 0.008, 2)
    B.cylinder("HoistGuideRoller", 0.016, 0.16, (0.0, 0.0, 0.035), col, "Steel", 16, rot=(math.pi / 2, 0, 0))
    B.lathe("HoistNozzle", [(0.0, 0.040), (0.022, 0.040), (0.024, 0.020), (0.030, 0.004), (0.034, 0.0), (0.014, 0.0),
                            (0.0, 0.0)], col, "SteelDull", 24, "Z")
    B.torus("HoistNozzleStop", 0.030, 0.007, (0.0, 0.0, 0.004), col, "Rubber", major_seg=24, minor_seg=8)
    # The arm: a box beam inboard to the mounting plate, a brace under it, and clamp straps round the drum.
    span = -BOOM_ROOT - DRUM_RADIUS + 0.02
    B.box("HoistArm", (span, 0.09, 0.11), ((BOOM_ROOT + (-DRUM_RADIUS + 0.02)) / 2, 0.0, BOOM_HEIGHT), col, "PaintOlive",
          0.01, 2)
    B.box("HoistArmCap", (0.03, 0.13, 0.15), (-DRUM_RADIUS + 0.005, 0.0, BOOM_HEIGHT), col, "PaintOlive", 0.006, 2)
    B.box("HoistMountPlate", (0.04, 0.34, 0.36), (BOOM_ROOT - 0.02, 0.0, BOOM_HEIGHT - 0.04), col, "PaintOlive", 0.01, 2)
    for k, (y, z) in enumerate(((-0.13, 0.08), (0.13, 0.08), (-0.13, -0.16), (0.13, -0.16))):
        B.cylinder(f"HoistMountBolt{k}", 0.011, 0.016, (BOOM_ROOT + 0.006, y, BOOM_HEIGHT + z), col, "SteelDull", 8,
                   rot=(0, math.pi / 2, 0))
    B.taper_between("HoistBrace", (BOOM_ROOT + 0.01, 0.0, BOOM_HEIGHT - 0.20), (-0.55, 0.0, BOOM_HEIGHT - 0.05), 0.022,
                    0.018, col, "PaintOlive", 12)
    # Hazard bands on the arm's outboard end; the stencils on the drum's outboard face and the arm.
    for k in range(4):
        x = -0.20 - k * 0.05
        B.box(f"HoistArmHazard{k}", (0.025, 0.092, 0.112), (x, 0.0, BOOM_HEIGHT), col,
              "HoistYellow" if k % 2 == 0 else "HazardBlack", 0.002, 1)
    B.decal("PaintOlive", "hoist_rescue.png", (DRUM_RADIUS + 0.002, -0.01, zc), (1, 0, 0), (0, 1, 0), 0.40, 0.10, 0.04)
    B.decal("PaintOlive", "hoist_keep_clear.png", (-0.55, 0.046, BOOM_HEIGHT), (0, 1, 0), (-1, 0, 0), 0.34, 0.053, 0.02)
    B.anchor("CableExit", (0.0, 0.0, 0.0), col)
    B.anchor("BoomRoot", (BOOM_ROOT, 0.0, BOOM_HEIGHT), col)
    return col


BUILDERS = {"Hook": build_hook, "Harness": build_hoist_harness, "Seat": build_seat, "Boom": build_boom}


def bake(name, col):
    """The Fulton atlas bake, its files renamed hoist_<asset>_*."""
    files = B.bake_atlas(name, col)
    tex = B.OUT / "textures"
    for key in ("texture", "normal", "metallicGloss"):
        old = tex / files[key]
        new = tex / files[key].replace("fulton_", "hoist_", 1)
        if new.exists():
            new.unlink()
        old.rename(new)
        files[key] = new.name
        # The baked material in the saved scenes points at the file by name.
        for image in bpy.data.images:
            if Path(bpy.path.abspath(image.filepath)).name == old.name:
                image.filepath = str(new)
                image.reload()
    return files


def main():
    for sub in ("blend", "fbx", "runtime", "textures"):
        (B.OUT / sub).mkdir(parents=True, exist_ok=True)
    payload = {"schema": B.PAYLOAD_SCHEMA, "root": PAYLOAD_ROOT, "generator": f"Blender {bpy.app.version_string}",
               "materials": {}, "assets": {}}
    summary = {}
    for name, builder in BUILDERS.items():
        if B.ONLY and name != B.ONLY:
            continue
        B.reset_scene()
        col = B.collection(f"Hoist{name}")
        builder(col)
        B.save_blend(B.OUT / "blend" / f"Hoist_{name}_source.blend")
        files = bake(name, col)
        payload["materials"][f"{name}Atlas"] = {
            "texture": files["texture"], "normal": files["normal"], "metallicGloss": files["metallicGloss"],
            "tint": [1.0, 1.0, 1.0, 1.0], "smoothness": files["smoothness"], "metallic": files["metallic"],
        }
        asset = B.export_asset(name, col)
        payload["assets"][name] = asset
        summary[name] = {"triangles": asset["triangles"], "anchors": list(asset["anchors"].keys()),
                         "parts": [p["name"] for p in asset["parts"]],
                         "vertices": sum(p["mesh"]["vertexCount"] for p in asset["parts"])}
        B.save_blend(B.OUT / "blend" / f"Hoist_{name}.blend")
        B.export_fbx(col, B.OUT / "fbx" / f"Hoist_{name}.fbx")
        print(f"HOIST_ASSET_DONE {name} {json.dumps(summary[name])}")
    out = B.OUT / "runtime" / (f"hoist_props.{B.ONLY}.json" if B.ONLY else "hoist_props.json")
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, separators=(",", ":"))
    with open(B.OUT / "runtime" / "hoist_props.summary.json", "w", encoding="utf-8") as fh:
        json.dump(summary, fh, indent=2)
    print("HOIST_ASSETS_OK", json.dumps(summary))


if __name__ == "__main__":
    main()
