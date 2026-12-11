"""Builds the v2 hoist harness (chest and seat) in Blender (4.2 LTS), next to the original (build_hoist_assets.py,
kept unchanged). Same pipeline, payload format and part contract; a new design.

    python make_hoist_decals_v2.py decals
    blender -b --factory-startup --python build_hoist_assets_v2.py -- <work> decals [--only Harness] [--fast]

Outputs, all regenerated from this file, build_hoist_assets.py, ../fulton-assets/build_fulton_assets.py and the decals:
  <work>/runtime/hoist_props_v2.json            the v2 harness payload (Harness and Seat only; the hook and the hoist
                                                unit stay in hoist_props.json)
  <work>/textures/hoist_<asset>_v2_{albedo.jpg,normal.png,mask.png}
  <work>/blend/HoistV2_<Asset>{_source,}.blend  the scenes before and after the bake
  <work>/fbx/HoistV2_<Asset>.fbx

The design: a military rescue harness in two pieces joined at the front, as hoist crews rig a survivor.
  Harness  an X-back chest harness: two 44 mm shoulder straps with padded sleeves over the shoulders, crossing on a
           padded back panel (a dorsal D-ring on its slider, the СПАС / RESCUE stencil), coming down the chest to a
           forged D-ring on each side of the sternum and on to the chest strap; the chest strap round the torso closes
           at a cobra buckle left of the middle; ladder locks with sewn-down tails on the shoulder straps; a sewn data
           label. Two short red lift loops (PART_RiserLeft, PART_RiserRight) run from the sternal D-rings to a steel
           screw link (PART_Link) a hand's breadth in front of the sternum: the hook's bow sits in its top
           (HARNESS_LINK_SEAT_V2 = HoistBodyPoseV2.RingInHarness), the seat's connecting strap rides its bottom bow.
           Each lift loop pivots at the link with its local +Y (Unity +Z) toward its D-ring (the runtime turns and
           stretches it to the ring wherever the fit over the gear moves it). Origin: Spine3 as the bind pose has it.
  Seat     a padded sit harness: the waist belt (padded round the back, a cobra buckle left of the middle, four gear
           loops, the tail under an elastic keeper), a steel front D-ring on a sewn tab where the straps meet (in the
           body), a padded loop round each thigh with a cobra buckle on its outside (PART_LoopLeft, PART_LoopRight),
           a strap from the front D-ring down to each leg loop (PART_SpanLegLeft, PART_SpanLegRight) and the connecting
           strap up to the chest's screw link (PART_SpanRiser), pivoted and faced as the original's.
           Origin: the pelvis as the bind pose has it.

Part and anchor names are the original's (HoistHarnessProp wears either payload): Harness: Ring, RingLeft, Link,
RiserLeft, RiserRight, BeltFront, BeltBack, BackPad, StrapLeft, StrapRight; anchors LinkSeat, LinkBottom,
RiserSeatLeft, RiserSeatRight. Seat: Belt, LoopLeft, LoopRight, SpanLegLeft, SpanLegRight, SpanRiser; anchors
LegTieLeft, LegTieRight, RiserTop. Surfaces are the Fulton ones plus a few v2 colours: worn coyote webbing, ranger
green padding, chipped black anodised hardware, a red lift marking.
"""
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent / "fulton-assets"))
import build_fulton_assets as B  # noqa: E402  (helpers only)
import build_hoist_assets as H  # noqa: E402  (helpers and the seat's body measurements only; it builds nothing on import)

PAYLOAD_ROOT = "TSC_HOIST_PROPS"

# The lift point: HoistBodyPoseV2.RingInHarness is Unity (0.025, 0.05, 0.29): Blender (x, z, y).
HARNESS_LINK_SEAT_V2 = (0.025, 0.29, 0.05)
LINK_INNER_LENGTH_V2 = 0.07
LINK_INNER_WIDTH_V2 = 0.04
LINK_ROD_V2 = 0.007
RISER_WIDTH_V2 = 0.032
RISER_THICKNESS_V2 = 0.006

# The chest (harness frame at Spine3: x right, y forward, z up), over a shirt as the original's sizes are.
STRAP_WIDTH = 0.044
STRAP_THICK = 0.0055
CHEST_BELT = (0.02, 0.205, 0.198)  # centre forward of Spine3, half-width, half-depth
CHEST_BELT_Z = -0.035
STERNAL_RING = (0.088, 0.232, 0.06)  # the right sternal D-ring's bar centre (the left one mirrored)
BACK_CROSS = (0.0, -0.226, 0.075)
COBRA_ANGLE = -22.0  # the chest strap's buckle, degrees round from the front centre (negative: the wearer's left)

B.ATLAS.update({"Harness": (1024, 0.12, 1.0), "Seat": (1024, 0.12, 1.0)})
B.SURFACES.update({
    "WebbingCoyote": ("webbing", B.srgb(86, 74, 55), 0.87),
    "PadRanger": ("fabric", B.srgb(58, 62, 46), 0.95),
    "CanvasCoyote": ("fabric", B.srgb(92, 79, 59), 0.93),
    "LiftRed": ("webbing", B.srgb(124, 38, 27), 0.86),
    "AnoBlack": ("paint", B.srgb(32, 32, 30), 0.46),
    "Elastic": ("rubber", B.srgb(30, 31, 27), 0.8),
})


# --------------------------------------------------------------------------- hardware helpers

def frame_euler(side, along, normal):
    """Euler rotation of a box whose local X runs along `side`, Y along `along` and Z along `normal`."""
    a = Vector(along).normalized()
    n = Vector(normal)
    n = (n - a * n.dot(a)).normalized()
    s = a.cross(n).normalized()
    if s.dot(Vector(side)) < 0:
        s = -s
        n = s.cross(a).normalized()
    return Matrix((s, a, n)).transposed().to_euler()


def d_ring(name, centre, bar_axis, out_dir, width, depth, rod, col, mat="Steel"):
    """A forged D-ring: a straight bar of `width` along `bar_axis` through `centre` and a bow `depth` out along `out_dir`."""
    c, ax, out = Vector(centre), Vector(bar_axis).normalized(), Vector(out_dir)
    out = (out - ax * out.dot(ax)).normalized()
    pts = []
    for k in range(5):  # the bar
        pts.append(c + ax * (-width / 2 + width * k / 4))
    for k in range(1, 14):  # the bow, a squared half ellipse
        t = math.pi * k / 14
        x = math.cos(t)
        y = math.sin(t)
        pts.append(c + ax * (width / 2 + rod) * math.copysign(abs(x) ** 0.8, x) + out * depth * (y ** 0.7))
    return B.loop_tube(name, pts, rod, col, mat, 8)


def cobra_buckle(name, centre, along, normal, width, col):
    """A cobra buckle: the female receiver and the male with its two spring arms and tongue, black anodised, closed."""
    c, a, n = Vector(centre), Vector(along).normalized(), Vector(normal).normalized()
    s = a.cross(n).normalized()
    rot = frame_euler(s, a, n)
    w = width + 0.012
    parts = [
        B.box(f"{name}F", (w, 0.032, 0.015), c - a * 0.018, col, "AnoBlack", 0.004, 1, rot=rot),
        B.box(f"{name}FBar", (w * 0.8, 0.008, 0.009), c - a * 0.039, col, "AnoBlack", rot=rot),
        B.box(f"{name}M", (w * 0.9, 0.026, 0.013), c + a * 0.012, col, "AnoBlack", 0.004, 1, rot=rot),
        B.box(f"{name}MBar", (w * 0.8, 0.008, 0.009), c + a * 0.031, col, "AnoBlack", rot=rot),
        B.box(f"{name}Tongue", (w * 0.36, 0.022, 0.006), c - a * 0.004 + n * 0.008, col, "SteelDull", rot=rot),
    ]
    for side in (-1, 1):  # the spring arms on the male's sides, the release tabs
        parts.append(B.box(f"{name}Arm{side}", (0.006, 0.03, 0.011), c + s * side * (w / 2 + 0.002) - a * 0.004, col, "AnoBlack",
                           rot=rot))
    return B.join(parts, name)


def ladder_lock(name, centre, along, normal, width, col):
    """A ladder lock adjuster (black anodised) with its two bars."""
    c, a, n = Vector(centre), Vector(along).normalized(), Vector(normal).normalized()
    s = a.cross(n).normalized()
    rot = frame_euler(s, a, n)
    w = width + 0.01
    parts = [B.box(f"{name}Frame", (w, 0.03, 0.006), c, col, "AnoBlack", 0.0015, 1, rot=rot)]
    for k, off in enumerate((-0.008, 0.008)):
        parts.append(B.box(f"{name}Bar{k}", (w * 0.92, 0.005, 0.009), c + a * off + n * 0.002, col, "AnoBlack", rot=rot))
    return B.join(parts, name)


def bartack(name, centre, along, normal, width, col, mat="WebbingCoyote", length=0.028):
    """A box-X stitch block: a slightly raised patch of the strap's own webbing (its stitching reads in the bake's occlusion)."""
    c, a, n = Vector(centre), Vector(along).normalized(), Vector(normal).normalized()
    s = a.cross(n).normalized()
    return B.box(name, (width * 0.86, length, 0.0035), c + n * 0.002, col, mat, rot=frame_euler(s, a, n))


def keeper(name, centre, along, normal, width, col):
    """An elastic keeper round a strap and its tail."""
    c, a, n = Vector(centre), Vector(along).normalized(), Vector(normal).normalized()
    s = a.cross(n).normalized()
    return B.box(name, (width + 0.006, 0.014, 0.017), c, col, "Elastic", 0.0025, 1, rot=frame_euler(s, a, n))


def path_frame(points, i):
    """The direction of a polyline at point i."""
    p = [Vector(q) for q in points]
    return (p[min(i + 1, len(p) - 1)] - p[max(i - 1, 0)]).normalized()


def along_path(points, t):
    """The point a share `t` along a polyline (by length) and its direction there."""
    p = [Vector(q) for q in points]
    lengths = [(b - a).length for a, b in zip(p, p[1:])]
    total = sum(lengths)
    goal = t * total
    for a, b, l in zip(p, p[1:], lengths):
        if goal <= l or l == lengths[-1]:
            f = goal / max(l, 1e-9)
            return a.lerp(b, min(1.0, f)), (b - a).normalized()
        goal -= l
    return p[-1], (p[-1] - p[-2]).normalized()


# --------------------------------------------------------------------------- chest harness

def chest_belt_point(a, grow=0.0):
    """The chest strap's middle line at angle `a` round the torso (0 the front centre, +90 degrees the right side)."""
    cy, rx, ry = CHEST_BELT
    sx, cx = math.sin(a), math.cos(a)
    return Vector(((rx + grow) * math.copysign(abs(sx) ** 0.8, sx), cy + (ry + grow) * math.copysign(abs(cx) ** 0.8, cx),
                   CHEST_BELT_Z - 0.008 * cx))


def shoulder_path(side):
    """A shoulder strap's middle line: from the chest strap in front, up past the sternal D-ring, over the shoulder,
    down the back across the panel to the chest strap on the other side (X back)."""
    rx, ry, rz = STERNAL_RING
    pts = [(0.075, 0.225, CHEST_BELT_Z + 0.012), (0.082, 0.229, 0.02), (rx, ry - 0.004, rz), (0.108, 0.226, 0.115),
           (0.135, 0.212, 0.168), (0.158, 0.165, 0.205), (0.17, 0.08, 0.227), (0.168, -0.03, 0.226), (0.152, -0.13, 0.198),
           (0.10, -0.197, 0.152), (0.035, -0.222, 0.098), (BACK_CROSS[0], BACK_CROSS[1], BACK_CROSS[2]),
           (-0.05, -0.222, 0.045), (-0.10, -0.213, 0.0), (-0.135, -0.198, CHEST_BELT_Z + 0.01)]
    return [Vector((side * x, y, z)) for x, y, z in pts]


def strap_outward(points, i, side):
    """Which way a shoulder strap's face looks at point i: away from the body's axis (out of the chest, up, out of the back)."""
    p = Vector(points[i])
    out = Vector((p.x * 0.5, p.y - 0.0, max(0.0, p.z - 0.12) * 1.6))
    return out.normalized() if out.length > 1e-6 else Vector((0, 1, 0))


def faced_strap(name, points, width, thickness, col, mat, outward_fn):
    """A flat strap along a polyline whose face turns with the body (`outward_fn(points, i)`)."""
    pts = [Vector(p) for p in points]
    sections = []
    for i, p in enumerate(pts):
        d = path_frame(pts, i)
        out = outward_fn(pts, i)
        side = d.cross(out)
        if side.length < 1e-4:
            side = d.cross(Vector((1, 0, 0)))
        side.normalize()
        normal = side.cross(d).normalized()
        hw, ht = side * (width / 2), normal * (thickness / 2)
        sections.append([p - hw - ht, p + hw - ht, p + hw + ht, p - hw + ht])
    return B.ring_solid(name, sections, col, mat, closed=False, smooth_angle=30)


def build_harness_v2(col):
    """The v2 chest harness (see the module notes)."""
    # The chest strap: front piece between the side seams (with the cobra buckle), back piece round the back.
    cut = math.radians(50)
    front_pts = [chest_belt_point(-cut + 2 * cut * i / 17) for i in range(18)]
    back_pts = [chest_belt_point(cut + (2 * math.pi - 2 * cut) * i / 33) for i in range(34)]
    front = [B.open_strap("ChestStrapFront", front_pts, STRAP_WIDTH, STRAP_THICK, col, "WebbingCoyote")]
    back = [B.open_strap("ChestStrapBack", back_pts, STRAP_WIDTH, STRAP_THICK, col, "WebbingCoyote")]
    a = math.radians(COBRA_ANGLE)
    p = chest_belt_point(a, 0.009)
    t = (chest_belt_point(a + 0.01) - chest_belt_point(a - 0.01)).normalized()
    out = Vector((p.x, p.y - CHEST_BELT[0], 0.0)).normalized()
    front.append(cobra_buckle("ChestCobra", p, t, out, STRAP_WIDTH, col))
    # The buckle's tail, tucked under an elastic keeper.
    tail = [chest_belt_point(a - 0.06 - 0.02 * k, 0.012) for k in range(6)]
    front.append(B.open_strap("ChestStrapTail", tail, STRAP_WIDTH * 0.96, STRAP_THICK, col, "WebbingCoyote"))
    kp = chest_belt_point(a - 0.12, 0.013)
    front.append(keeper("ChestKeeper", kp, (chest_belt_point(a - 0.11) - chest_belt_point(a - 0.13)).normalized(),
                        Vector((kp.x, kp.y - CHEST_BELT[0], 0)).normalized(), STRAP_WIDTH, col))
    # The side adjusters ride on the back piece, where the X straps come round.
    for s in (-1, 1):
        q = chest_belt_point(s * math.radians(100), 0.007)
        tq = (chest_belt_point(s * math.radians(100) + 0.01) - chest_belt_point(s * math.radians(100) - 0.01)).normalized()
        oq = Vector((q.x, q.y - CHEST_BELT[0], 0.0)).normalized()
        back.append(ladder_lock(f"ChestSideLock{s}", q, tq, oq, STRAP_WIDTH, col))
    B.join(front, "PART_BeltFront")
    B.join(back, "PART_BeltBack")

    # The back panel where the straps cross: padded canvas, a dorsal D-ring on its slider plate, the stencil.
    bx, by, bz = BACK_CROSS
    pad = B.soft_box("HarnessV2BackPanel", (0.15, 0.022, 0.19), (0.0, by + 0.008, bz - 0.01), col, "CanvasCoyote", 0.012, 0.12, 9)
    plate = B.box("HarnessV2DorsalPlate", (0.05, 0.008, 0.05), (0.0, by - 0.012, bz + 0.045), col, "AnoBlack", 0.003, 1)
    dorsal = d_ring("HarnessV2DorsalRing", (0.0, by - 0.018, bz + 0.062), (1, 0, 0), (0, -0.25, 1), 0.044, 0.036, 0.0048, col)
    pals = []
    for r, z in enumerate((bz - 0.09, bz - 0.069)):
        row = [(x, by - 0.004, z) for x in (-0.06, -0.03, 0.0, 0.03, 0.06)]
        pals.append(B.flat_strap(f"HarnessV2Pals{r}", row, 0.02, 0.004, col, "WebbingCoyote", outward=(0, -1, 0)))
    B.join([pad, plate, dorsal] + pals, "PART_BackPad")
    B.decal("CanvasCoyote", "harness_v2_back.png", (0.0, by - 0.006, bz - 0.02), (0, -1, 0), (1, 0, 0), 0.11, 0.065, 0.02)

    # The shoulder straps (X back), each with its padded sleeve over the shoulder, its ladder lock and tail in front.
    for side, label in ((1, "Right"), (-1, "Left")):
        pts = B.catmull(shoulder_path(side), 3)
        parts = [faced_strap(f"HarnessV2Shoulder{label}", pts, STRAP_WIDTH, STRAP_THICK, col, "WebbingCoyote",
                             lambda P, i, s=side: strap_outward(P, i, s))]
        sleeve = [q for q in pts if q.z > 0.16 and -0.11 < q.y < 0.18]
        if len(sleeve) >= 3:
            def under(P, i):
                return strap_outward(P, i, side)
            pad_pts = [q - under(sleeve, i) * 0.006 for i, q in enumerate(sleeve)]
            parts.append(faced_strap(f"HarnessV2ShoulderPad{label}", pad_pts, 0.066, 0.014, col, "PadRanger", under))
        lock_p, lock_d = along_path(pts, 0.17)
        n = strap_outward(pts, max(0, min(len(pts) - 1, int(0.17 * len(pts)))), side)
        parts.append(ladder_lock(f"HarnessV2Lock{label}", lock_p + n * 0.005, lock_d, n, STRAP_WIDTH, col))
        tail = [lock_p + n * 0.009 - lock_d * 0.01 * k + Vector((0, 0.002 * k, 0)) for k in range(7)]
        parts.append(B.flat_strap(f"HarnessV2Tail{label}", tail, STRAP_WIDTH * 0.95, STRAP_THICK, col, "WebbingCoyote", outward=n))
        parts.append(keeper(f"HarnessV2TailKeeper{label}", tail[4], -lock_d, n, STRAP_WIDTH, col))
        for k, tt in enumerate((0.04, 0.27, 0.86)):
            bp, bd = along_path(pts, tt)
            parts.append(bartack(f"HarnessV2Tack{label}{k}", bp, bd, strap_outward(pts, int(tt * (len(pts) - 1)), side),
                                 STRAP_WIDTH, col))
        # The sternal D-ring's tab, sewn on the strap.
        rx, ry, rz = STERNAL_RING
        parts.append(B.box(f"HarnessV2RingTab{label}", (0.032, 0.008, 0.03), (side * rx, ry + 0.001, rz - 0.016), col, "WebbingCoyote",
                           0.002, 1))
        B.join(parts, f"PART_Strap{label}")
        ring = d_ring(f"HarnessV2SternalRing{label}", (side * rx, ry + 0.004, rz - 0.028), (1, 0, 0), (0, 0.35, -1), 0.036, 0.03,
                      0.0052, col)
        # Pivot at the bar's middle (as the original's rings): the runtime fit carries each ring by its pivot.
        B.set_origin(ring, (side * rx, ry + 0.004, rz - 0.028))
        ring.name = "PART_Ring" if side > 0 else "PART_RingLeft"

    # A sewn data label on the left chest strap's front, below the D-ring.
    lab = B.box("HarnessV2Label", (0.052, 0.003, 0.03), (-0.083, 0.2315, -0.008), col, "Label", 0.0008, 1)
    lab["tsc_texel"] = 2.5
    B.decal("Label", "harness_v2_label.png", (-0.083, 0.233, -0.008), (0, 1, 0), (-1, 0, 0), 0.05, 0.026, 0.01)

    # The screw link at the lift point: a pear link in the YZ plane with its gate sleeve, the hook in its top.
    lx, ly, lz = HARNESS_LINK_SEAT_V2
    old = (H.LINK_INNER_LENGTH, H.LINK_INNER_WIDTH, H.LINK_ROD)
    H.LINK_INNER_LENGTH, H.LINK_INNER_WIDTH, H.LINK_ROD = LINK_INNER_LENGTH_V2, LINK_INNER_WIDTH_V2, LINK_ROD_V2
    try:
        loop, bottom = H.link_loop(lx, ly, lz)
    finally:
        H.LINK_INNER_LENGTH, H.LINK_INNER_WIDTH, H.LINK_ROD = old
    link = B.loop_tube("HarnessV2Link", loop, LINK_ROD_V2, col, "Steel", 10)
    gate_y = ly + LINK_INNER_WIDTH_V2 / 2 + LINK_ROD_V2 * 0.7
    sleeve = B.cylinder("HarnessV2LinkGate", LINK_ROD_V2 * 1.75, 0.026, (lx, gate_y, lz - LINK_INNER_LENGTH_V2 * 0.42), col, "SteelDull", 12)
    B.join([link, sleeve], "PART_Link")
    B.anchor("LinkSeat", HARNESS_LINK_SEAT_V2, col)
    B.anchor("LinkBottom", (lx, ly, bottom + LINK_ROD_V2), col)

    # The red lift loops: from each sternal D-ring's bow forward to the link's bottom bow, sewn into a loop at each end.
    bar = Vector((lx, ly, bottom + LINK_ROD_V2 + 0.004))
    rx, ry, rz = STERNAL_RING
    for side, label in ((1, "Right"), (-1, "Left")):
        seat = Vector((side * rx, ry + 0.032, rz - 0.04))
        end = bar + Vector((side * 0.012, 0.0, 0.0))
        along = (end - seat).normalized()
        pts = [seat + (end - seat) * t for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
        strap = B.flat_strap(f"HarnessV2Riser{label}", pts, RISER_WIDTH_V2, RISER_THICKNESS_V2, col, "LiftRed", outward=(0, 0.3, 1))
        tack_a = bartack(f"HarnessV2RiserTackA{label}", seat + along * 0.022, along, Vector((0, 0.3, 1)), RISER_WIDTH_V2, col, "LiftRed", 0.02)
        tack_b = bartack(f"HarnessV2RiserTackB{label}", end - along * 0.022, along, Vector((0, 0.3, 1)), RISER_WIDTH_V2, col, "LiftRed", 0.02)
        riser = B.join([strap, tack_a, tack_b], f"PART_Riser{label}")
        H.pivot(riser, end, seat - end)
        B.anchor(f"RiserSeat{label}", tuple(seat), col)
    B.decal("LiftRed", "harness_v2_lift.png", (0.068, 0.262, 0.035), (0.3, 0.2, 1), (1, 0.6, 0), 0.04, 0.013, 0.012)
    eye_check(col)
    return col


def eye_check(col):
    """Nothing in front of the first-person eye closer than the Fulton harness allows, nothing in the straight-ahead view."""
    bpy.context.view_layer.update()
    eye = Vector(B.EFT_EYE_FROM_SPINE3)
    worst_front = worst_view = 9.0
    for o in col.objects:
        if o.type != "MESH":
            continue
        for v in o.data.vertices:
            p = o.matrix_world @ v.co - eye
            if p.y > -0.02:
                worst_front = min(worst_front, p.length)
                down = math.degrees(math.atan2(-p.z, max(p.y, 1e-6)))
                side = math.degrees(math.atan2(abs(p.x), max(p.y, 1e-6)))
                if down < 35.0 and side < 50.0:
                    worst_view = min(worst_view, p.length)
    print(f"HARNESS_V2_EYE_CLEARANCE front {worst_front:.3f} m (minimum {B.HARNESS_EYE_CLEARANCE}), "
          f"straight-ahead view {worst_view:.3f} m (minimum {B.HARNESS_VIEW_CLEARANCE})")
    if worst_front < B.HARNESS_EYE_CLEARANCE or worst_view < B.HARNESS_VIEW_CLEARANCE:
        raise RuntimeError("the v2 harness would sit in the first-person view")


# --------------------------------------------------------------------------- seat

def build_seat_v2(col):
    """The v2 sit harness (see the module notes), in the seat frame (the pelvis's bind position, the world's axes)."""
    sbp = H.seat_belt_point
    belt = [B.loop_strap("SeatV2Belt", [sbp(2 * math.pi * k / 56) for k in range(56)], 0.044, 0.006, col, "WebbingCoyote", up=(0, 0, 1))]
    belt.append(B.open_strap("SeatV2BeltPad", [sbp(math.radians(60 + 240 * k / 35), -0.008) for k in range(36)], 0.072, 0.014, col,
                             "PadRanger"))
    # Piping along the pad's edges.
    for e, dz in enumerate((-0.036, 0.036)):
        belt.append(B.open_strap(f"SeatV2PadEdge{e}", [sbp(math.radians(62 + 236 * k / 35), -0.0085) + Vector((0, 0, dz)) for k in range(36)],
                                 0.006, 0.016, col, "WebbingCoyote"))
    a = math.radians(-24)
    p = sbp(a, 0.008)
    t = (sbp(a + 0.01) - sbp(a - 0.01)).normalized()
    out = Vector((p.x, p.y - H.SEAT_BELT_CENTRE[1], 0.0)).normalized()
    belt.append(cobra_buckle("SeatV2Cobra", p, t, out, 0.044, col))
    tail = [sbp(a - 0.07 - 0.022 * k, 0.012) for k in range(6)]
    belt.append(B.open_strap("SeatV2BeltTail", tail, 0.042, 0.006, col, "WebbingCoyote"))
    kp = sbp(a - 0.15, 0.013)
    belt.append(keeper("SeatV2Keeper", kp, (sbp(a - 0.14) - sbp(a - 0.16)).normalized(),
                       Vector((kp.x, kp.y - H.SEAT_BELT_CENTRE[1], 0)).normalized(), 0.044, col))
    for k, deg in enumerate((75, 112, -75, -112)):
        q = math.radians(deg)
        c = sbp(q, 0.012)
        o = Vector((c.x, c.y - H.SEAT_BELT_CENTRE[1], 0.0)).normalized()
        tt = (sbp(q + 0.01) - sbp(q - 0.01)).normalized()
        pts = [c - tt * 0.028 + Vector((0, 0, -0.012)), c - tt * 0.028 + o * 0.013 + Vector((0, 0, -0.032)),
               c + tt * 0.028 + o * 0.013 + Vector((0, 0, -0.032)), c + tt * 0.028 + Vector((0, 0, -0.012))]
        belt.append(B.fixed_strap(f"SeatV2GearLoop{k}", pts, 0.014, 0.003, col, "AnoBlack" if k % 2 else "WebbingCoyote",
                                  width_axis=(0, 0, 1)))
    B.join(belt, "PART_Belt")

    # The front D-ring on its sewn tab, where the three straps meet.
    front = sbp(0.0, 0.010)
    ring_c = Vector((0.0, front.y + 0.016, 0.035))
    tab = B.box("SeatV2RingTab", (0.05, 0.010, 0.05), (0.0, front.y + 0.004, 0.06), col, "WebbingCoyote", 0.003, 1)
    ring = d_ring("SeatV2FrontRing", ring_c, (1, 0, 0), (0, 0.45, -1), 0.046, 0.042, 0.0058, col)
    tack = bartack("SeatV2TabTack", (0.0, front.y + 0.0105, 0.07), (0, 0, 1), (0, 1, 0), 0.05, col)
    B.join([tab, ring, tack], "SeatV2Front")
    ring_bottom = ring_c + Vector((0.0, 0.42, -1.0)).normalized() * 0.042
    ring_top = Vector((0.0, front.y + 0.012, 0.062))

    # The leg loops: padded webbing round each thigh, a cobra buckle on the outside, a bartack each side of it.
    for side, label in ((-1, "Left"), (1, "Right")):
        centre, axis, forward, outward = H.thigh_frame(side)
        lp = H.leg_loop_point
        parts = [B.loop_strap(f"SeatV2Leg{label}", [lp(side, 2 * math.pi * k / 40) for k in range(40)], 0.044, 0.006, col,
                              "WebbingCoyote", up=tuple(axis))]
        parts.append(B.open_strap(f"SeatV2LegPad{label}", [lp(side, math.radians(-150 + 260 * k / 31), -0.008) for k in range(32)],
                                  0.064, 0.013, col, "PadRanger", up=tuple(axis)))
        bpos = lp(side, math.radians(60), 0.008)
        bt = (lp(side, math.radians(61)) - lp(side, math.radians(59))).normalized()
        bout = (bpos - centre - axis * (bpos - centre).dot(axis)).normalized()
        parts.append(cobra_buckle(f"SeatV2LegCobra{label}", bpos, bt, bout, 0.044, col))
        for k, deg in enumerate((30, 95)):
            q = lp(side, math.radians(deg), 0.002)
            qt = (lp(side, math.radians(deg + 1)) - lp(side, math.radians(deg - 1))).normalized()
            qo = (q - centre - axis * (q - centre).dot(axis)).normalized()
            parts.append(bartack(f"SeatV2LegTack{label}{k}", q, qt, qo, 0.044, col))
        B.join(parts, f"PART_Loop{label}")
        tie = lp(side, math.radians(-28), 0.004)
        B.anchor(f"LegTie{label}", tuple(tie), col)
        start = ring_bottom + Vector((side * 0.01, 0.004, 0.004))
        pts = [start.lerp(tie, t) for t in (0.0, 0.33, 0.66, 1.0)]
        strap = B.flat_strap(f"SeatV2LegTie{label}", pts, 0.03, 0.0055, col, "WebbingCoyote", outward=(0, 1, 0))
        tk = bartack(f"SeatV2LegTieTack{label}", start.lerp(tie, 0.2), (tie - start).normalized(), Vector((0, 1, 0)), 0.03, col)
        span = B.join([strap, tk], f"PART_SpanLeg{label}")
        H.pivot(span, start, tie - start, up=(0, 1, 0))

    # The connecting strap: from the front D-ring's top up to the chest's screw link (in the bind pose: from Spine3).
    lx, ly, lz = HARNESS_LINK_SEAT_V2
    link_bottom = (H.BIND_SPINE3 - H.BIND_PELVIS) + Vector((lx, ly, lz - LINK_INNER_LENGTH_V2))
    start = ring_top + Vector((0.0, 0.008, -0.004))
    pts = [start.lerp(link_bottom, t) for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
    riser = B.flat_strap("SeatV2Riser", pts, RISER_WIDTH_V2 + 0.006, RISER_THICKNESS_V2, col, "WebbingCoyote", outward=(0, 1, 0.4))
    d = (link_bottom - start).normalized()
    tacks = [bartack(f"SeatV2RiserTack{k}", start + d * dd, d, Vector((0, 1, 0.4)), RISER_WIDTH_V2 + 0.006, col)
             for k, dd in enumerate((0.04, (link_bottom - start).length - 0.04))]
    riser = B.join([riser] + tacks, "PART_SpanRiser")
    H.pivot(riser, start, link_bottom - start, up=(0, 1, 0))
    B.anchor("RiserTop", tuple(link_bottom), col)
    return col


BUILDERS = {"Harness": build_harness_v2, "Seat": build_seat_v2}


def bake(name, col):
    """The Fulton atlas bake, its files renamed hoist_<asset>_v2_*."""
    files = B.bake_atlas(name, col)
    tex = B.OUT / "textures"
    for key in ("texture", "normal", "metallicGloss"):
        old = tex / files[key]
        stem, ext = old.stem, old.suffix
        kind = stem.rsplit("_", 1)[1]
        new = tex / f"hoist_{name.lower()}_v2_{kind}{ext}"
        if new.exists():
            new.unlink()
        old.rename(new)
        files[key] = new.name
        for image in bpy.data.images:
            if Path(bpy.path.abspath(image.filepath)).name == old.name:
                image.filepath = str(new)
                image.reload()
    return files


def main():
    for sub in ("blend", "fbx", "runtime", "textures"):
        (B.OUT / sub).mkdir(parents=True, exist_ok=True)
    payload = {"schema": B.PAYLOAD_SCHEMA, "root": PAYLOAD_ROOT, "generator": f"Blender {bpy.app.version_string} (hoist v2)",
               "materials": {}, "assets": {}}
    summary = {}
    for name, builder in BUILDERS.items():
        if B.ONLY and name != B.ONLY:
            continue
        B.reset_scene()
        col = B.collection(f"HoistV2{name}")
        builder(col)
        B.save_blend(B.OUT / "blend" / f"HoistV2_{name}_source.blend")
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
        B.save_blend(B.OUT / "blend" / f"HoistV2_{name}.blend")
        B.export_fbx(col, B.OUT / "fbx" / f"HoistV2_{name}.fbx")
        print(f"HOIST_V2_ASSET_DONE {name} {json.dumps(summary[name])}")
    out = B.OUT / "runtime" / (f"hoist_props_v2.{B.ONLY}.json" if B.ONLY else "hoist_props_v2.json")
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, separators=(",", ":"))
    with open(B.OUT / "runtime" / "hoist_props_v2.summary.json", "w", encoding="utf-8") as fh:
        json.dump(summary, fh, indent=2)
    print("HOIST_V2_ASSETS_OK", json.dumps(summary))


if __name__ == "__main__":
    main()
