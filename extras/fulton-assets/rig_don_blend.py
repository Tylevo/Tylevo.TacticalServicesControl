"""A control rig on the suit-up's animator file (round 13).

    blender -b fulton_suitup_60fps.blend -P rig_don_blend.py -- --don don.json --out fulton_suitup_rig_60fps.blend
        [--ref 226] [--report rig_check.json] [--hands world|chest] [--feet world|hips]

--hands chest hangs the hand and elbow targets on the ribcage control (the hands on the harness's handles go with the
chest), --feet hips the foot and knee targets on the hips (legs hanging on the line go with the body): the brace and the
ride's files use them; the suit-up's hands and feet are in the world (they handle the harness, they stand on the ground).

`export_don_blend.py` bakes the suit-up on the game's 59 bones, a key per frame on every bone: exact, but any change is
a change to many bones by hand. This adds a control rig to the same armature, bakes the suit-up on the controls and has
the 59 bones follow them, so the animator works as on any character rig while `export_don_keys.py` still reads the 59:

* The arms set up as the community's EFT first-person rig sets them, with its names: the hand's IK target
  `IK_Mark.L/R`, the elbow's target `Goal.L/R`, the chain `Base HumanLUpperarm.IK` + `Straightener_L.IK`, the palm on
  its hand through `PalmHelperL`, the forearm's twist read off the hand (`Twist_Target.L`) and spread over EFT's twist
  bones as the mod's solver spreads it (none on Forearm1, a third on Forearm2, two thirds on Forearm3).
* What a first-person rig has no use for: leg IK (`Foot_IK.L/R`, the knees' targets `Knee.L/R`), the knees hinged
  across the hips as the solver hinges them; FK controls for the hips (`Hips` also moves the whole body), the spine,
  ribcage, neck, head, collarbones, every finger joint and the toes.
* The 59 game bones in a hidden collection, each copying a hidden helper (`HLP-<bone>`) on its control.
* The `FirstPerson` camera rides on the head bone (its offset from the head baked per frame), so it follows the head.

The elbows and knees are hinges as the solver's are, so the rig baked from the export gives the export's bones back;
`--report` says how closely, frame by frame. The one place no hinge can follow is where the solver blends the arms
between EFT's standing pose and its own (the first and last few tenths of a second): the forearm's roll differs there.

Round 23: the same on the launch pull's and the clip-in's files (`export_don_blend.py` on `plan-export --motion`); the
action keeps the motion's name (`LaunchPull`, `ClipIn`, `SuitUp`), and the kit's handle, lid and clip and the carabiner
keep their own keys.
"""
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Quaternion, Vector


def arg(name, default=None):
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    return argv[argv.index(name) + 1] if name in argv else default


DON = json.load(open(arg("--don")))
OUT = Path(arg("--out", "fulton_suitup_rig_60fps.blend"))
REF = int(arg("--ref", "226"))
REPORT = arg("--report")
HANDS = arg("--hands", "world")
FEET = arg("--feet", "world")
HAND_PARENT = "Ribcage" if HANDS == "chest" else None
FOOT_PARENT = "Hips" if FEET == "hips" else None

ARM_POLE = 0.35  # the elbow's target behind the elbow, metres
LEG_POLE = 0.45  # the knee's in front of the knee
HINGE_REACH = 0.3  # the mechanism's aim points off the joints

scene = bpy.context.scene
arm = bpy.data.objects["EFT Skeleton"]
cam = bpy.data.objects["FirstPerson"]
BONES = list(arm["fulton_bones"])
FRAMES = list(range(scene.frame_start, scene.frame_end + 1))
SWAP3 = Matrix(((1, 0, 0), (0, 0, 1), (0, 1, 0)))
UP = Vector((0, 0, 1))
FWD = Vector((0, 1, 0))
FINGER = {1: "Thumb", 2: "Index", 3: "Middle", 4: "Ring", 5: "Pinky"}
SIDES = ("L", "R")
dg = bpy.context.evaluated_depsgraph_get()


def D(n):
    return "Base Human" + n


def HLP(n):
    return "HLP-" + n


def evaluated_bones():
    ae = arm.evaluated_get(dg)
    return {n: (ae.matrix_world @ ae.pose.bones[n].matrix).copy() for n in BONES}


def P(m):
    return m.translation.copy()


def bind_local(name):
    x, y, z, w = DON["bind"][DON["bones"].index(name)][1]
    return SWAP3 @ Quaternion((w, x, y, z)).to_matrix() @ SWAP3


def frame(y, x=None, z=None, head=None):
    """A bone frame: Y along `y`, and X (or Z) toward `x` (or `z`) square to it, as Damped + Locked Track give."""
    y = y.normalized()
    if x is not None:
        x = (x - y * x.dot(y)).normalized()
        z = x.cross(y)
    else:
        z = (z - y * z.dot(y)).normalized()
        x = y.cross(z)
    m = Matrix((x, y, z)).transposed().to_4x4()
    m.translation = head if head is not None else Vector()
    return m


def bend_direction(root, mid, end, previous=None):
    """Which way the middle joint stands off the root-to-end line (the pole's side)."""
    axis = (end - root).normalized()
    off = (mid - root) - axis * (mid - root).dot(axis)
    if off.length < 1e-5 and previous is not None:
        return previous
    return off.normalized()


PELVIS_BIND = bind_local(D("Pelvis"))  # the pelvis is the root: its local is its world


def body_right(pelvis_world):
    """The body's right as the solver carries it on the pelvis (FultonBodySolver.Leg)."""
    return pelvis_world.to_3x3() @ PELVIS_BIND.inverted() @ Vector((1, 0, 0))


def arm_frames(S, E, Wr, G):
    upper = frame(E - S, z=G - S, head=S)
    lower = frame(Wr - E, x=upper.col[0].xyz, head=E)
    return upper, lower


def leg_frames(H, K, A, right):
    thigh = frame(K - H, x=right, head=H)
    shin = frame(A - K, x=thigh.col[0].xyz, head=K)
    return thigh, shin


def twist_y(m3):
    q = m3.to_quaternion()
    t = 2.0 * math.atan2(q.y, q.w)
    return t - 2 * math.pi if t > math.pi else t + 2 * math.pi if t < -math.pi else t


def rot_y(angle):
    return Matrix.Rotation(angle, 4, "Y")


def angle_between(a, b):
    return math.degrees((a.to_3x3().inverted() @ b.to_3x3()).to_quaternion().angle)


# ------------------------------------------------------------ the export --
# The baked bones and the camera, every frame, before anything changes.
ORIG, CAM = {}, {}
for f in FRAMES:
    scene.frame_set(f)
    ORIG[f] = evaluated_bones()
    CAM[f] = cam.evaluated_get(dg).matrix_world.copy()
REST = {n: arm.data.bones[n].matrix_local.copy() for n in BONES}
RP = {n: P(REST[n]) for n in BONES}


def limb(W, s, kind):
    names = ("Upperarm", "Forearm1", "Palm") if kind == "arm" else ("Thigh1", "Calf", "Foot")
    return tuple(P(W[D(s + n)]) for n in names)


# The poles every frame: off the middle joint on its side of the limb (the previous frame's side when straight).
POLES = {f: {} for f in FRAMES}
last = {}
for f in FRAMES:
    for s in SIDES:
        for kind, name, reach in (("arm", "Goal", ARM_POLE), ("leg", "Knee", LEG_POLE)):
            a, b, c = limb(ORIG[f], s, kind)
            d = bend_direction(a, b, c, last.get((kind, s)))
            last[(kind, s)] = d
            POLES[f][f"{name}.{s}"] = b + d * reach
REST_POLES = {}
for s in SIDES:
    for kind, name, reach in (("arm", "Goal", ARM_POLE), ("leg", "Knee", LEG_POLE)):
        a, b, c = limb(REST, s, kind)
        REST_POLES[f"{name}.{s}"] = b + bend_direction(a, b, c) * reach

# The mechanism at the reference frame (arms and legs solved, nothing blending): the helpers' offsets from it.
R = ORIG[REF]
OFFSET = {}
TWIST_V = {}
for s in SIDES:
    S, E, Wr = limb(R, s, "arm")
    upper, lower = arm_frames(S, E, Wr, POLES[REF][f"Goal.{s}"])
    # The solver's untwisted hand: the forearm's frame carried through EFT's bind twist bones and palm.
    untwisted = R[D(s + "Forearm1")].to_3x3() @ bind_local(D(s + "Forearm2")) @ bind_local(D(s + "Forearm3")) @ bind_local(D(s + "Palm"))
    TWIST_V[s] = lower.to_3x3().inverted() @ untwisted
    tau = twist_y(lower.to_3x3().inverted() @ R[D(s + "Palm")].to_3x3() @ TWIST_V[s].inverted())
    OFFSET[D(s + "Upperarm")] = upper.inverted() @ R[D(s + "Upperarm")]
    OFFSET[D(s + "Forearm1")] = lower.inverted() @ R[D(s + "Forearm1")]
    OFFSET[D(s + "Forearm2")] = (lower @ rot_y(tau / 3)).inverted() @ R[D(s + "Forearm2")]
    OFFSET[D(s + "Forearm3")] = (lower @ rot_y(2 * tau / 3)).inverted() @ R[D(s + "Forearm3")]
    H, K, A = limb(R, s, "leg")
    thigh, shin = leg_frames(H, K, A, body_right(R[D("Pelvis")]))
    OFFSET[D(s + "Thigh1")] = thigh.inverted() @ R[D(s + "Thigh1")]
    OFFSET[D(s + "Thigh2")] = R[D(s + "Thigh1")].inverted() @ R[D(s + "Thigh2")]
    OFFSET[D(s + "Calf")] = shin.inverted() @ R[D(s + "Calf")]

# Each finger's curl axis, from the clip: the turn of the joint at its most curled, in the joint's own frame.
CURL = {}
for s in SIDES:
    for fi in range(1, 6):
        for j in range(1, 4):
            n = D(f"{s}Digit{fi}{j}")
            parent = arm.data.bones[n].parent.name
            rest_local = REST[parent].inverted() @ REST[n]
            best = (0.0, None)
            for f in FRAMES[:: 3]:
                delta = (rest_local.inverted() @ (ORIG[f][parent].inverted() @ ORIG[f][n])).to_quaternion()
                if delta.angle > best[0]:
                    best = (delta.angle, delta.axis.copy())
            CURL[n] = REST[n].to_3x3() @ best[1] if best[0] > math.radians(5) else None

# ------------------------------------------------------------- the bones --
bpy.context.view_layer.objects.active = arm
arm.select_set(True)
bpy.ops.object.mode_set(mode="EDIT")
eb = arm.data.edit_bones


def add(name, head, tail, parent=None, x=None, z=None, connect=False):
    b = eb.new(name)
    b.head = head
    b.tail = tail
    if x is not None:
        b.align_roll(x.cross((tail - head).normalized()))  # Z = X x Y
    elif z is not None:
        b.align_roll(z)
    if parent:
        b.parent = eb[parent]
        b.use_connect = connect
    b.use_deform = False
    return b


def add_matrix(name, m, length, parent=None):
    b = eb.new(name)
    b.head = (0.0, 0.0, 0.0)
    b.tail = (0.0, length, 0.0)
    b.matrix = m
    if parent:
        b.parent = eb[parent]
    b.use_deform = False
    return b


def pole_angle(base, tip, pole):
    """The IK pole angle that leaves the chain where it stands at rest with its pole at `pole`."""
    axis = base.tail - base.head
    pole_normal = (tip.tail - base.head).cross(pole - base.head)
    projected = pole_normal.cross(axis)
    a = base.x_axis.angle(projected)
    return -a if base.x_axis.cross(projected).angle(axis) < 1 else a


FK_BODY = [("Hips", "Pelvis", None), ("Spine1", "Spine1", "Hips"), ("Spine2", "Spine2", "Spine1"), ("Spine3", "Spine3", "Spine2"),
           ("Ribcage", "Ribcage", "Spine3"), ("Neck", "Neck", "Spine3"), ("Head", "Head", "Neck"),
           ("Collarbone.L", "LCollarbone", "Ribcage"), ("Collarbone.R", "RCollarbone", "Ribcage")]
pelvis = RP[D("Pelvis")]
spine_up = (RP[D("Neck")] - RP[D("Spine3")]).normalized()
neck_up = (RP[D("Head")] - RP[D("Neck")]).normalized()
add("Hips", pelvis, pelvis + UP * 0.18, z=FWD)
add("Spine1", RP[D("Spine1")], RP[D("Spine2")], "Hips", z=FWD)
add("Spine2", RP[D("Spine2")], RP[D("Spine3")], "Spine1", z=FWD)
add("Spine3", RP[D("Spine3")], RP[D("Neck")], "Spine2", z=FWD)
add("Ribcage", RP[D("Ribcage")], RP[D("Ribcage")] + spine_up * 0.1, "Spine3", z=FWD)
add("Neck", RP[D("Neck")], RP[D("Head")], "Spine3", z=FWD)
add("Head", RP[D("Head")], RP[D("Head")] + neck_up * 0.2, "Neck", z=FWD)
for s in SIDES:
    add(f"Collarbone.{s}", RP[D(s + "Collarbone")], RP[D(s + "Upperarm")], "Ribcage", z=UP)
for control, bone, _ in FK_BODY:
    add_matrix(HLP(D(bone)), REST[D(bone)], 0.05, control)

angles = {}
FINGERS = []
for s in SIDES:
    # Arm: the IK chain, the hand and elbow targets, the palm on the hand, the frames the bones hang on, the twist.
    S, E, Wr = limb(REST, s, "arm")
    hinge = (E - S).cross(Wr - E).normalized()
    add(D(s + "Upperarm.IK"), S, E, f"Collarbone.{s}", x=hinge)
    add(f"Straightener_{s}.IK", E, Wr, D(s + "Upperarm.IK"), x=hinge, connect=True)
    hand = (RP[D(s + "Digit31")] - Wr).normalized()
    palm_normal = (RP[D(s + "Digit21")] - Wr).cross(RP[D(s + "Digit51")] - Wr).normalized()
    add(f"IK_Mark.{s}", Wr, Wr + hand * 0.1, HAND_PARENT, z=palm_normal)
    G = REST_POLES[f"Goal.{s}"]
    add(f"Goal.{s}", G, G + UP * 0.05, HAND_PARENT)
    add_matrix(f"PalmHelper{s}", REST[D(s + "Palm")], 0.05, f"IK_Mark.{s}")
    upper, lower = arm_frames(S, E, Wr, G)
    add_matrix(f"MCH-UpperFrame.{s}", upper, (E - S).length, f"Collarbone.{s}")
    aim = E + upper.col[0].xyz * HINGE_REACH
    add(f"MCH-ElbowHinge.{s}", aim, aim + UP * 0.03, f"MCH-UpperFrame.{s}")
    add_matrix(f"MCH-LowerFrame.{s}", lower, (Wr - E).length, f"Straightener_{s}.IK")
    for name, length in ((f"MCH-TwistRead.{s}", 0.05), (f"MCH-Twist1.{s}", 0.08), (f"MCH-Twist2.{s}", 0.16)):
        add_matrix(name, lower, length, f"MCH-LowerFrame.{s}")
    target = (REST[D(s + "Palm")].to_3x3() @ TWIST_V[s].inverted()).to_4x4()
    target.translation = Wr
    add_matrix(f"Twist_Target.{s}", target, 0.05, f"PalmHelper{s}")
    add_matrix(HLP(D(s + "Upperarm")), upper @ OFFSET[D(s + "Upperarm")], 0.05, f"MCH-UpperFrame.{s}")
    add_matrix(HLP(D(s + "Forearm1")), lower @ OFFSET[D(s + "Forearm1")], 0.05, f"MCH-LowerFrame.{s}")
    add_matrix(HLP(D(s + "Forearm2")), lower @ OFFSET[D(s + "Forearm2")], 0.05, f"MCH-Twist1.{s}")
    add_matrix(HLP(D(s + "Forearm3")), lower @ OFFSET[D(s + "Forearm3")], 0.05, f"MCH-Twist2.{s}")
    angles[f"arm.{s}"] = pole_angle(eb[D(s + "Upperarm.IK")], eb[f"Straightener_{s}.IK"], G)

    # Fingers: FK, each joint to the next, curling about its own X.
    for fi in range(1, 6):
        for j in range(1, 4):
            n = D(f"{s}Digit{fi}{j}")
            head = RP[n]
            if j < 3:
                tail = RP[D(f"{s}Digit{fi}{j + 1}")]
            else:
                tail = head + (head - RP[D(f"{s}Digit{fi}{j - 1}")]) * 0.8
            along = (tail - head).normalized()
            x = CURL[n] if CURL[n] is not None else along.cross(palm_normal)
            name = f"{FINGER[fi]}{j}.{s}"
            add(name, head, tail, f"PalmHelper{s}" if j == 1 else f"{FINGER[fi]}{j - 1}.{s}", x=x)
            add_matrix(HLP(n), REST[n], 0.02, name)
            FINGERS.append((name, n, f"PalmHelper{s}" if j == 1 else f"{FINGER[fi]}{j - 1}.{s}"))

    # Leg: the IK chain, the foot and knee targets, the toe; the thigh and shin hinged across the hips.
    H, K, A = limb(REST, s, "leg")
    hinge = (K - H).cross(A - K).normalized()
    add(f"Thigh_IK.{s}", H, K, "Hips", x=hinge)
    add(f"Shin_IK.{s}", K, A, f"Thigh_IK.{s}", x=hinge, connect=True)
    toe = RP[D(s + "Toe")]
    ahead = toe - A
    ahead.z = 0.0
    ahead.normalize()
    add(f"Foot_IK.{s}", A, A + ahead * 0.16, FOOT_PARENT, z=UP)
    KP = REST_POLES[f"Knee.{s}"]
    add(f"Knee.{s}", KP, KP + UP * 0.05, FOOT_PARENT)
    add_matrix(HLP(D(s + "Foot")), REST[D(s + "Foot")], 0.05, f"Foot_IK.{s}")
    add(f"Toe.{s}", toe, toe + ahead * 0.07, HLP(D(s + "Foot")), z=UP)
    add_matrix(HLP(D(s + "Toe")), REST[D(s + "Toe")], 0.03, f"Toe.{s}")
    right = body_right(REST[D("Pelvis")])
    aim = H + right * HINGE_REACH
    add(f"MCH-HipRight.{s}", aim, aim + UP * 0.03, "Hips")
    thigh, shin = leg_frames(H, K, A, right)
    add_matrix(f"MCH-ThighFrame.{s}", thigh, (K - H).length, "Hips")
    aim = K + thigh.col[0].xyz * HINGE_REACH
    add(f"MCH-KneeHinge.{s}", aim, aim + UP * 0.03, f"MCH-ThighFrame.{s}")
    add_matrix(f"MCH-ShinFrame.{s}", shin, (A - K).length, f"Shin_IK.{s}")
    add_matrix(HLP(D(s + "Thigh1")), thigh @ OFFSET[D(s + "Thigh1")], 0.05, f"MCH-ThighFrame.{s}")
    add_matrix(HLP(D(s + "Thigh2")), thigh @ OFFSET[D(s + "Thigh1")] @ OFFSET[D(s + "Thigh2")], 0.05, HLP(D(s + "Thigh1")))
    add_matrix(HLP(D(s + "Calf")), shin @ OFFSET[D(s + "Calf")], 0.05, f"MCH-ShinFrame.{s}")
    angles[f"leg.{s}"] = pole_angle(eb[f"Thigh_IK.{s}"], eb[f"Shin_IK.{s}"], KP)
bpy.ops.object.mode_set(mode="OBJECT")

# ------------------------------------------------------ constraints, drivers --
pbs = arm.pose.bones
FOLLOW = {n: HLP(n) for n in BONES}
for s in SIDES:
    FOLLOW[D(s + "Palm")] = f"PalmHelper{s}"
for n in BONES:
    pb = pbs[n]
    pb.location = (0, 0, 0)
    pb.rotation_quaternion = (1, 0, 0, 0)
    pb.scale = (1, 1, 1)
    c = pb.constraints.new("COPY_TRANSFORMS")
    c.name = "Follow the rig"
    c.target = arm
    c.subtarget = FOLLOW[n]


def track(owner, sub, kind, axis):
    c = pbs[owner].constraints.new(kind)
    c.target = arm
    c.subtarget = sub
    if kind == "DAMPED_TRACK":
        c.track_axis = "TRACK_Y"
    else:
        c.lock_axis = "LOCK_Y"
        c.track_axis = axis
    return c


def ik(owner, target, pole, angle):
    c = pbs[owner].constraints.new("IK")
    c.target = arm
    c.subtarget = target
    c.pole_target = arm
    c.pole_subtarget = pole
    c.pole_angle = angle
    c.chain_count = 2
    c.use_stretch = False
    pbs[owner].lock_ik_y = True
    pbs[owner].lock_ik_z = True


def follow_tip(owner, chain_tip):
    c = pbs[owner].constraints.new("COPY_LOCATION")
    c.target = arm
    c.subtarget = chain_tip
    c.head_tail = 1.0


for s in SIDES:
    ik(f"Straightener_{s}.IK", f"IK_Mark.{s}", f"Goal.{s}", angles[f"arm.{s}"])
    ik(f"Shin_IK.{s}", f"Foot_IK.{s}", f"Knee.{s}", angles[f"leg.{s}"])
    track(f"MCH-UpperFrame.{s}", f"Straightener_{s}.IK", "DAMPED_TRACK", None)
    track(f"MCH-UpperFrame.{s}", f"Goal.{s}", "LOCKED_TRACK", "TRACK_Z")
    track(f"MCH-LowerFrame.{s}", f"MCH-ElbowHinge.{s}", "LOCKED_TRACK", "TRACK_X")
    track(f"MCH-ThighFrame.{s}", f"Shin_IK.{s}", "DAMPED_TRACK", None)
    track(f"MCH-ThighFrame.{s}", f"MCH-HipRight.{s}", "LOCKED_TRACK", "TRACK_X")
    track(f"MCH-ShinFrame.{s}", f"MCH-KneeHinge.{s}", "LOCKED_TRACK", "TRACK_X")
    follow_tip(f"PalmHelper{s}", f"Straightener_{s}.IK")
    follow_tip(HLP(D(s + "Foot")), f"Shin_IK.{s}")
    c = pbs[f"MCH-TwistRead.{s}"].constraints.new("COPY_ROTATION")
    c.target = arm
    c.subtarget = f"Twist_Target.{s}"
    for name, expression in ((f"MCH-Twist1.{s}", "var / 3"), (f"MCH-Twist2.{s}", "var * 2 / 3")):
        pbs[name].rotation_mode = "XYZ"
        driver = pbs[name].driver_add("rotation_euler", 1).driver
        driver.type = "SCRIPTED"
        driver.expression = expression
        v = driver.variables.new()
        v.name = "var"
        v.type = "TRANSFORMS"
        t = v.targets[0]
        t.id = arm
        t.bone_target = f"MCH-TwistRead.{s}"
        t.transform_type = "ROT_Y"
        t.rotation_mode = "SWING_TWIST_Y"
        t.transform_space = "LOCAL_SPACE"
        assert driver.is_simple_expression, expression

# ------------------------------------------------- shapes, colours, layers --
widgets = bpy.data.collections.new("Rig widgets")
scene.collection.children.link(widgets)


def widget(name, verts, edges):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, edges, [])
    ob = bpy.data.objects.new(name, me)
    widgets.objects.link(ob)
    return ob


ring = [(math.cos(2 * math.pi * k / 32), 0.0, math.sin(2 * math.pi * k / 32)) for k in range(32)]
WGT_CIRCLE = widget("WGT-Circle", ring, [(k, (k + 1) % 32) for k in range(32)])
corners = [(x, y, z) for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
WGT_BOX = widget("WGT-Box", corners, [(a, b) for a in range(8) for b in range(a + 1, 8) if sum(corners[a][i] != corners[b][i] for i in range(3)) == 1])
sphere = ring + [(c, s, 0.0) for c, _, s in ring] + [(0.0, c, s) for c, _, s in ring]
WGT_SPHERE = widget("WGT-Sphere", sphere, [(o + k, o + (k + 1) % 32) for o in (0, 32, 64) for k in range(32)])
widgets.hide_viewport = True
widgets.hide_render = True

COLOURS = {"L": "THEME04", "R": "THEME01", "C": "THEME09", "P": "THEME06"}


def shape(name, ob, scale, offset=(0, 0, 0), colour="C"):
    pb = pbs[name]
    pb.custom_shape = ob
    pb.use_custom_shape_bone_size = False
    pb.custom_shape_scale_xyz = scale if isinstance(scale, tuple) else (scale, scale, scale)
    pb.custom_shape_translation = offset
    pb.color.palette = COLOURS[colour]
    arm.data.bones[name].color.palette = COLOURS[colour]
    arm.data.bones[name].show_wire = True


def mid(name, factor=0.5):
    return (0.0, arm.data.bones[name].length * factor, 0.0)


shape("Hips", WGT_CIRCLE, 0.27, (0.0, 0.03, 0.0))
for name, radius in (("Spine1", 0.15), ("Spine2", 0.16), ("Spine3", 0.17)):
    shape(name, WGT_CIRCLE, radius, mid(name))
shape("Ribcage", WGT_CIRCLE, 0.2, (0.0, -0.07, 0.0))
shape("Neck", WGT_CIRCLE, 0.07, mid("Neck"))
shape("Head", WGT_CIRCLE, 0.13, (0.0, 0.09, 0.0))
for s in SIDES:
    shape(f"Collarbone.{s}", WGT_CIRCLE, 0.045, mid(f"Collarbone.{s}", 0.6), s)
    shape(f"IK_Mark.{s}", WGT_BOX, (0.045, 0.06, 0.02), (0.0, 0.035, 0.0), s)
    shape(f"Goal.{s}", WGT_SPHERE, 0.035, colour="P")
    shape(f"Foot_IK.{s}", WGT_BOX, (0.05, 0.13, 0.025), (0.0, 0.05, -0.05), s)
    shape(f"Knee.{s}", WGT_SPHERE, 0.04, colour="P")
    shape(f"Toe.{s}", WGT_CIRCLE, 0.025, mid(f"Toe.{s}"), s)
for name, _, _ in FINGERS:
    shape(name, WGT_CIRCLE, 0.011, mid(name), name[-1])

layers = {}
for name, visible in (("Body", True), ("Arms.L", True), ("Arms.R", True), ("Fingers.L", True), ("Fingers.R", True),
                      ("Legs.L", True), ("Legs.R", True), ("Mechanism", False), ("Helpers", False), ("Game bones (export)", False)):
    layers[name] = arm.data.collections.new(name)
    layers[name].is_visible = visible
CONTROLS = []
for b in arm.data.bones:
    n = b.name
    if n in BONES:
        layer = "Game bones (export)"
    elif n.startswith("HLP-") or n.startswith("PalmHelper"):
        layer = "Helpers"
    elif n.startswith("MCH-") or n.endswith(".IK") or n.startswith("Twist_Target") or n.startswith("Thigh_IK") or n.startswith("Shin_IK"):
        layer = "Mechanism"
    elif n.split(".")[0] in ("IK_Mark", "Goal", "Collarbone"):
        layer = "Arms." + n[-1]
    elif n.split(".")[0] in ("Foot_IK", "Knee", "Toe"):
        layer = "Legs." + n[-1]
    elif n.rstrip(".LR123").rstrip("123") in FINGER.values():
        layer = "Fingers." + n[-1]
    else:
        layer = "Body"
    layers[layer].assign(b)
    if layer not in ("Game bones (export)", "Helpers", "Mechanism"):
        CONTROLS.append(n)
for n in CONTROLS:
    pb = pbs[n]
    pb.rotation_mode = "QUATERNION"
    pb.lock_scale = (True, True, True)
    if n.split(".")[0] in ("Goal", "Knee"):
        pb.lock_rotation = (True, True, True)
        pb.lock_rotation_w = True
    elif n not in ("Hips",) and n.split(".")[0] not in ("IK_Mark", "Foot_IK"):
        pb.lock_location = (True, True, True)
arm.show_in_front = True
arm["fulton_rig"] = "tsc-fulton-rig-1"
arm["fulton_rig_ref"] = REF
arm["fulton_rig_hands"] = HANDS
arm["fulton_rig_feet"] = FEET

# ------------------------------------------------------------------ bake --
old = arm.animation_data.action
# The motion's own name (round 23: LaunchPull, ClipIn; SuitUp before), kept for the rig's action.
action_name = old.name if old is not None else "SuitUp"
bpy.data.actions.remove(old)
action = bpy.data.actions.new(action_name)
arm.animation_data.action = action
rest_of = {b.name: b.matrix_local.copy() for b in arm.data.bones}
world = {}  # the controls' world matrices, every frame


def basis(name, f, parent_world, parent_rest):
    c = world[name][f]
    if parent_world is None:
        return rest_of[name].inverted() @ c
    return rest_of[name].inverted() @ parent_rest @ parent_world.inverted() @ c


def parent_of(name, f):
    """The world and rest of a control's parent: another control, or a helper whose game bone it equals."""
    p = arm.data.bones[name].parent
    if p is None:
        return None, None
    if p.name in world:
        return world[p.name][f], rest_of[p.name]
    bone = D(p.name[-1] + "Palm") if p.name.startswith("PalmHelper") else p.name[len("HLP-"):]
    return ORIG[f][bone], REST[bone]


FK = [(c, D(b)) for c, b, _ in FK_BODY] + [(c, n) for c, n, _ in FINGERS] + [(f"Toe.{s}", D(s + "Toe")) for s in SIDES]
for name, bone in FK:
    world[name] = {f: ORIG[f][bone] @ REST[bone].inverted() @ rest_of[name] for f in FRAMES}
for s in SIDES:
    for name, bone in ((f"IK_Mark.{s}", D(s + "Palm")), (f"Foot_IK.{s}", D(s + "Foot"))):
        world[name] = {f: ORIG[f][bone] @ REST[bone].inverted() @ rest_of[name] for f in FRAMES}
    for name in (f"Goal.{s}", f"Knee.{s}"):
        world[name] = {f: Matrix.Translation(POLES[f][name]) @ rest_of[name].to_3x3().to_4x4() for f in FRAMES}

keys = {}
drift = {}
for name in CONTROLS:
    locs, quats = [], []
    for f in FRAMES:
        pw, pr = parent_of(name, f)
        loc, q, _ = basis(name, f, pw, pr).decompose()
        if quats and q.dot(quats[-1]) < 0:
            q = -q
        locs.append(loc)
        quats.append(q)
    keys[name] = (locs, quats)
    drift[name] = max(l.length for l in locs)

n_frames = len(FRAMES)
frames_x = [float(f) for f in FRAMES]
for name in CONTROLS:
    locs, quats = keys[name]
    pb = pbs[name]
    channels = []
    if not pb.lock_location[0]:
        channels += [("location", k, [l[k] for l in locs]) for k in range(3)]
    if not pb.lock_rotation[0]:
        channels += [("rotation_quaternion", k, [q[k] for q in quats]) for k in range(4)]
    for path, index, values in channels:
        fc = action.fcurves.new(f'pose.bones["{name}"].{path}', index=index, action_group=name)
        fc.keyframe_points.add(n_frames)
        co = [v for pair in zip(frames_x, values) for v in pair]
        fc.keyframe_points.foreach_set("co", co)
        fc.update()

# The first-person camera on the head: its offset from the head's tail, per frame.
head = arm.data.bones[D("Head")]
cam.parent = arm
cam.parent_type = "BONE"
cam.parent_bone = head.name
cam.matrix_parent_inverse = Matrix.Identity(4)
tail = Matrix.Translation((0.0, head.length, 0.0))
cam_action = cam.animation_data.action
by_path = {(fc.data_path, fc.array_index): fc for fc in cam_action.fcurves}
local = [(ORIG[f][head.name] @ tail).inverted() @ CAM[f] for f in FRAMES]
cam_quats = []
for m in local:
    q = m.to_quaternion()
    if cam_quats and q.dot(cam_quats[-1]) < 0:
        q = -q
    cam_quats.append(q)
for (path, index), fc in by_path.items():
    if path not in ("location", "rotation_quaternion"):
        continue
    values = [m.translation[index] for m in local] if path == "location" else [q[index] for q in cam_quats]
    assert len(fc.keyframe_points) == n_frames, (path, len(fc.keyframe_points))
    fc.keyframe_points.foreach_set("co", [v for pair in zip(frames_x, values) for v in pair])
    fc.update()

# ----------------------------------------------------------------- check --
report = {"ref": REF, "pole_angles_deg": {k: round(math.degrees(v), 3) for k, v in angles.items()},
          "fk_location_drift_mm": round(1000 * max(d for n, d in drift.items() if pbs[n].lock_location[0]), 4)}
worst_pos = {n: 0.0 for n in BONES}
worst_rot = {n: 0.0 for n in BONES}
per_frame = []
cam_err = [0.0, 0.0]
for f in FRAMES:
    scene.frame_set(f)
    now = evaluated_bones()
    fp, fr = 0.0, 0.0
    for n in BONES:
        p = (P(now[n]) - P(ORIG[f][n])).length * 1000
        r = angle_between(now[n], ORIG[f][n])
        worst_pos[n] = max(worst_pos[n], p)
        worst_rot[n] = max(worst_rot[n], r)
        fp, fr = max(fp, p), max(fr, r)
    per_frame.append((f, round(fp, 3), round(fr, 3)))
    cm = cam.evaluated_get(dg).matrix_world
    cam_err = [max(cam_err[0], (P(cm) - P(CAM[f])).length * 1000), max(cam_err[1], angle_between(cm, CAM[f]))]
report["camera_max"] = {"mm": round(cam_err[0], 4), "deg": round(cam_err[1], 4)}
report["bones_max"] = {n.replace("Base Human", ""): [round(worst_pos[n], 3), round(worst_rot[n], 3)] for n in BONES}
report["frames"] = per_frame

# The rig at rest (every control cleared): where the game bones stand against their rest.
arm.animation_data.action = None
for n in CONTROLS:
    pbs[n].location = (0, 0, 0)
    pbs[n].rotation_quaternion = (1, 0, 0, 0)
bpy.context.view_layer.update()
now = evaluated_bones()
report["rest_max"] = {"mm": round(max((P(now[n]) - RP[n]).length * 1000 for n in BONES), 3),
                      "deg": round(max(angle_between(now[n], REST[n]) for n in BONES), 3)}
arm.animation_data.action = action

# The left hand moved 8 cm toward the shoulder and 5 cm up at the reference frame, its elbow target 15 cm up: the
# chain must reach it, the palm stay on the wrist and the elbow keep to the plane of shoulder, hand and target.
scene.frame_set(REF)
k = REF - FRAMES[0]
shoulder = P(ORIG[REF][D("LUpperarm")])
hand_at = P(world["IK_Mark.L"][REF])
move = (shoulder - hand_at).normalized() * 0.08 + Vector((0.0, 0.0, 0.05))
for name, by in (("IK_Mark.L", move), ("Goal.L", Vector((0.0, 0.0, 0.15)))):
    # A move in the world, in the bone's own channels whatever it hangs on.
    moved = Matrix.Translation(by) @ pbs[name].matrix
    pbs[name].location = arm.convert_space(pose_bone=pbs[name], matrix=moved, from_space="POSE", to_space="LOCAL").translation
bpy.context.view_layer.update()
ae = arm.evaluated_get(dg)
m = {n: (ae.matrix_world @ ae.pose.bones[n].matrix) for n in ("IK_Mark.L", "Goal.L", D("LUpperarm"), D("LForearm1"), D("LPalm"), "Straightener_L.IK")}
tip = ae.matrix_world @ ae.pose.bones["Straightener_L.IK"].tail
S, E, Wr, G = P(m[D("LUpperarm")]), P(m[D("LForearm1")]), P(m[D("LPalm")]), P(m["Goal.L"])
plane = (Wr - S).cross(G - S).normalized()
report["ik_test"] = {"tip_to_target_mm": round((tip - P(m["IK_Mark.L"])).length * 1000, 3),
                     "palm_on_wrist_mm": round((Wr - tip).length * 1000, 3),
                     "elbow_off_plane_mm": round(abs((E - S).dot(plane)) * 1000, 3),
                     "elbow_bend_deg": round(math.degrees((E - S).angle(Wr - E)), 2)}
scene.frame_set(REF + 1)
scene.frame_set(1)

summary = {k: v for k, v in report.items() if k not in ("frames", "bones_max")}
worst = sorted(report["bones_max"].items(), key=lambda kv: -kv[1][1])[:8]
blend = [row for row in per_frame if row[2] > 1.0]
print("RIG", json.dumps(summary))
print("RIG worst bones (mm, deg):", worst)
print("RIG frames over 1 deg:", len(blend), blend[:3], blend[-3:])
if REPORT:
    Path(REPORT).write_text(json.dumps(report, indent=1))
bpy.ops.wm.save_as_mainfile(filepath=str(OUT), compress=True)
print(f"saved {OUT}: {len(CONTROLS)} controls, {len(arm.data.bones)} bones")
