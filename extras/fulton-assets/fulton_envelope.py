"""Python mirror of FultonEnvelope.cs and FultonBalloonDeployment.cs (numpy, vectorised).

The Blender preview (preview_sequence.py) reshapes the shipped balloon mesh with these exact
functions, so its renders show what the plugin does in game; the regression tests pin a few
points computed here (FultonEnvelopeTests.PythonPreviewAgrees). Body frame as in Unity: long
axis +Z (nose), up +Y.
"""
from __future__ import annotations

import math

import numpy as np

LENGTH = 6.6
RADIUS = 1.2
TAIL_Z = -LENGTH * 0.45
NOSE_Z = TAIL_Z + LENGTH
NOSE_OVERHANG = 0.25
SLACK_RATIO = 0.11
SKIN_DEPTH = 0.08
FIN_ZONE_Z = TAIL_Z + 2.0
GAS_BAND = 0.07
WRINKLE_AMPLITUDE = 0.3
TAUT_SWELL = 0.3
NECK_LENGTH = 0.75
MOUTH_RADIUS = 0.11
PACK_DEPTH = 0.2

# FultonBalloonDeployment
APPEARS_AT_LID = 0.7
STAND_SHARE = 0.42
STAND_MAX_SECONDS = 3.4
STAND_OUT_LENGTH = 2.6
STAND_SWELL = 0.28
LIMP_BOTTOM_METERS = 0.9
STAND_GAS = (STAND_OUT_LENGTH - LIMP_BOTTOM_METERS) / LENGTH
LEVEL_SECONDS = 1.7
CLIMB_DELAY_SECONDS = 0.5
FULL_SIZE_BY_CLIMB = 0.6
LEAN_LIMP_METERS = 0.55
LEAN_STIFF_METERS = 0.25


def smooth(x):
    x = np.clip(x, 0.0, 1.0)
    return x * x * (3.0 - 2.0 * x)


def lerp(a, b, t):
    return a + (b - a) * t


def profile_radius(z):
    u_max = 0.62
    u = np.clip((np.asarray(z, np.float64) - TAIL_Z) / LENGTH, 0.0, 1.0)
    k = (u - u_max) / (1.0 - u_max)
    front = RADIUS * np.sqrt(np.maximum(0.0, 1.0 - k * k))
    t = (u_max - u) / u_max
    back = np.maximum(0.05, RADIUS * np.power(np.maximum(0.0, 1.0 - np.power(np.maximum(t, 0.0), 2.2)), 0.85))
    return np.where(u >= u_max, front, back)


def gas(u, extent):
    front = extent * (1.0 + 2.0 * GAS_BAND) - 2.0 * GAS_BAND
    return 1.0 - smooth((u - front) / (2.0 * GAS_BAND))


class State:
    def __init__(self, out_length, gas_extent, swell, bridle, lean=(0.0, 0.0), time=0.0):
        self.out_length = float(out_length)
        self.gas_extent = float(min(1.0, max(0.0, gas_extent)))
        self.swell = float(min(1.0, max(0.0, swell)))
        self.bridle = float(min(1.0, max(0.0, bridle)))
        self.lean = (float(lean[0]), float(lean[1]))
        self.time = float(time)

    @staticmethod
    def full():
        return State(LENGTH + 1.0, 1.0, 1.0, 1.0)

    @property
    def is_full(self):
        return (self.out_length >= LENGTH + NOSE_OVERHANG and self.gas_extent >= 1.0 and self.swell >= 1.0 and
                self.bridle >= 1.0 and self.lean == (0.0, 0.0))


def mouth_z(state):
    return NOSE_Z - max(0.0, state.out_length)


def deform(points, state):
    """points: (n, 3) body-frame Unity coordinates -> deformed (n, 3)."""
    p = np.asarray(points, np.float64)
    x, y, a = p[:, 0], p[:, 1], p[:, 2]
    r = np.sqrt(x * x + y * y)
    safe = np.where(r > 1e-5, r, 1.0)
    dx = np.where(r > 1e-5, x / safe, 0.0)
    dy = np.where(r > 1e-5, y / safe, 0.0)
    theta = np.arctan2(y, x)
    skin_radius = profile_radius(np.clip(a, TAIL_Z, NOSE_Z))
    nose_distance = NOSE_Z - a
    d = np.clip(nose_distance, 0.0, LENGTH)
    g = gas(d / LENGTH, state.gas_extent)
    k = lerp(SLACK_RATIO, lerp(SLACK_RATIO, 1.0, state.swell), g)
    limp = 1.0 - g * smooth(state.swell / TAUT_SWELL)
    t = state.time
    wrinkle = (0.55 * np.sin(6.0 * theta + 1.7 * a + 0.8 * t) + 0.3 * np.sin(11.0 * theta - 3.1 * a) +
               0.15 * np.sin(17.0 * theta + 5.3 * a - 0.5 * t))
    crease = 1.0 + WRINKLE_AMPLITUDE * limp * wrinkle
    over = r - (skin_radius + SKIN_DEPTH)
    m = np.where(a < FIN_ZONE_Z, k, state.bridle)
    radius = np.where(over > 0.0, (skin_radius + SKIN_DEPTH) * k * crease * (0.9 + 0.1 * m) + over * m, r * k * crease)
    qx = dx * radius * (1.0 + 0.18 * limp)
    qy = dy * radius * (1.0 - 0.18 * limp)
    z = a.copy()
    out_length = max(0.0, state.out_length)
    in_bag = nose_distance > out_length
    height = out_length - nose_distance
    if out_length < LENGTH + NOSE_OVERHANG:
        neck = smooth(height / NECK_LENGTH)
        qlen = np.sqrt(qx * qx + qy * qy)
        lim = np.minimum(MOUTH_RADIUS, qlen)
        qx = lerp(dx * lim, qx, neck)
        qy = lerp(dy * lim, qy, neck)
    h = height / max(out_length, 0.3)
    qx = qx + state.lean[0] * h * h
    qy = qy + state.lean[1] * h * h
    z = z + 0.025 * limp * np.sin(a * 9.0 + 0.7)
    # In the bag: packed under the mouth.
    zm = NOSE_Z - out_length
    packed = np.minimum(r, skin_radius) * 0.05
    zb = zm - np.minimum((nose_distance - out_length) * 0.04, PACK_DEPTH)
    qx = np.where(in_bag, dx * packed, qx)
    qy = np.where(in_bag, dy * packed, qy)
    z = np.where(in_bag, zb, z)
    return np.stack([qx, qy, z], -1)


# ------------------------------------------------------------------------- deployment timeline
def appear_time(kit):
    return kit * APPEARS_AT_LID


def rise_end_time(kit, rise):
    return kit + rise


def lift_off_time(kit, rise):
    appear = appear_time(kit)
    return appear + min(STAND_MAX_SECONDS, STAND_SHARE * (rise_end_time(kit, rise) - appear))


def level_duration(kit, rise):
    return min(LEVEL_SECONDS, 0.5 * (rise_end_time(kit, rise) - lift_off_time(kit, rise)))


def evaluate(clock, kit, rise, lean_direction=(1.0, 0.0)):
    """Returns dict(visible, state, stand, climb_raw, climb_eased) as FultonBalloonDeployment.Evaluate."""
    appear = appear_time(kit)
    if clock < appear:
        return {"visible": False, "state": State.full(), "stand": 1.0, "climb_raw": 0.0, "climb_eased": 0.0}
    rise_end = rise_end_time(kit, rise)
    lift_off = lift_off_time(kit, rise)
    level = max(0.05, level_duration(kit, rise))
    full_out = LENGTH + NOSE_OVERHANG + 0.05
    if clock < lift_off:
        f = min(1.0, max(0.0, (clock - appear) / max(0.01, lift_off - appear)))
        out = lerp(0.05, STAND_OUT_LENGTH, 1.0 - (1.0 - f) * (1.0 - f))
        g = min(1.0, max(0.02, (out - LIMP_BOTTOM_METERS) / LENGTH))
        swell = STAND_SWELL * float(smooth((f - 0.15) / 0.85))
        bridle = 0.0
        stand = 1.0
    else:
        gg = min(1.0, max(0.0, (clock - lift_off) / level))
        out = lerp(STAND_OUT_LENGTH, full_out, float(smooth(gg / 0.6)))
        g = lerp(STAND_GAS, 1.0, float(smooth(gg)))
        full_size_at = lift_off + FULL_SIZE_BY_CLIMB * max(level, rise_end - lift_off)
        swell = lerp(STAND_SWELL, 1.0, float(smooth((clock - lift_off) / max(0.01, full_size_at - lift_off))))
        bridle = float(smooth((gg - 0.4) / 0.6))
        stand = 1.0 - float(smooth(gg / 0.85))
    stiff = min(1.0, max(0.0, swell / STAND_SWELL)) if STAND_SWELL > 0 else 1.0
    lean = lerp(LEAN_LIMP_METERS, LEAN_STIFF_METERS, stiff) * min(1.0, out / 1.2) * stand
    lx, ly = lean_direction
    sway = (-ly * 0.08 * math.sin(clock * 1.7) + lx * 0.06 * math.sin(clock * 1.1 + 0.6),
            lx * 0.08 * math.sin(clock * 1.7) + ly * 0.06 * math.sin(clock * 1.1 + 0.6))
    grown = min(1.0, out / 1.2)
    lean_offset = (lx * lean + sway[0] * stand * grown, ly * lean + sway[1] * stand * grown)
    state = State(out, g, swell, bridle, lean_offset, clock)
    climb_raw = min(1.0, max(0.0, (clock - lift_off - CLIMB_DELAY_SECONDS) / max(0.01, rise_end - lift_off - CLIMB_DELAY_SECONDS)))
    return {"visible": True, "state": state, "stand": stand, "climb_raw": climb_raw, "climb_eased": float(smooth(climb_raw))}


if __name__ == "__main__":
    # Parity points for FultonEnvelopeTests.PythonPreviewAgrees.
    pts = np.array([[0.0, -1.2, 0.33], [0.85, 0.85, 2.0], [0.0, 0.0, NOSE_Z + 0.17], [0.0, -2.5, 0.25],
                    [0.0, 1.5, TAIL_Z + 1.0], [0.6, -0.5, -2.0]])
    states = {
        "standing": State(2.2, 0.5, 0.15, 0.0, (0.3, -0.1), 1.3),
        "levelling": State(5.0, 0.9, 0.4, 0.5, (0.1, 0.0), 4.0),
        "full": State.full(),
    }
    for name, st in states.items():
        out = deform(pts, st)
        for p, q in zip(pts, out):
            print(name, [round(float(c), 4) for c in p], [round(float(c), 4) for c in q])
    for t in (1.0, 2.5, 4.0, 5.2, 6.0, 7.5, 11.0):
        e = evaluate(t, 2.0, 9.0, (1.0, 0.0))
        s = e["state"]
        print("phase", t, e["visible"], round(s.out_length, 4), round(s.gas_extent, 4), round(s.swell, 4), round(s.bridle, 4),
              round(e["stand"], 4), round(e["climb_raw"], 4), [round(c, 4) for c in s.lean])
