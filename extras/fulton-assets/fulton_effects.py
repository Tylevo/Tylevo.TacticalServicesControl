"""Python mirror of the pickup aircraft's effects and the clip-in, for the Blender preview.

* LampPattern / LAMPS mirror FultonLampPattern and FultonAircraftLights.Create (patterns, colours,
  sizes, HDR gains) and the landing lights' 0.6 s fade.
* flare_burst approximates the TSC A-10's infrared-countermeasure effect as FultonCountermeasures
  plays it (four dispensers behind the tail for 1.6 s), from the effect's own particle settings
  read out of a10_warthog.bundle: two flares a second per dispenser after a 0.5 s build-up (the
  right pair 0.25 s late), cone ejection at 2 to 5 m/s within 16 degrees, a constant 20 m/s
  drop along each dispenser's -X, a downward force of 3.5 m/s^2 fading out over the first 5 % of
  life, speed damped 1 % a frame, a wobble for the first 6 %, a 1.75 to 2.25 m glow fully bright
  for 1 % of life and gone by 3 %, and a 5 m wide smoke trail. Lifetime 90 to 110 s.
  The real effect only renders in game; this places it and sizes it.
* ClipIn mirrors FultonClipIn (round 7): the look down (pitch only, to 38 degrees) and back up,
  and the carabiner's path from the kit to a seat held in the camera's frame (ViewSeat), so it is
  in shot when it clicks in, then its settle into the chest ring as the view comes up.
* balloon_strobe / darkness / the line lamp level mirror FultonLampPattern.BalloonStrobe,
  FultonLampPattern.Darkness and FultonBalloonLights.Tick.

All vectors here are Unity-style (x right, y up, z forward) tuples or numpy arrays.
"""
import math

import numpy as np

# ------------------------------------------------------------------ lamps --
BEACON_PERIOD = 1.1
STROBE_PERIOD = 1.3
LANDING_CONE_COS = 0.86
LANDING_FULL_COS = 0.985
LANDING_SIDE_GLOW = 0.15
LANDING_FADE_SECONDS = 0.6
MIN_ANGULAR_SIZE = 0.0045

# FultonAircraftLights.Create: anchor, kind, colour, size (m), phase, light intensity.
LAMPS = [
    ("NavLeft", "nav_left", (1.0, 0.08, 0.04), 0.55, 0.0, 0.0),
    ("NavRight", "nav_right", (0.15, 1.0, 0.35), 0.55, 0.0, 0.0),
    ("TailLight", "tail", (1.0, 0.95, 0.86), 0.5, 0.0, 0.0),
    ("BeaconTop", "beacon", (1.0, 0.12, 0.05), 0.9, 0.0, 2.6),
    ("BeaconBottom", "beacon", (1.0, 0.12, 0.05), 0.9, 0.5, 2.6),
    ("StrobeLeft", "strobe", (1.0, 0.95, 0.86), 1.3, 0.0, 0.0),
    ("StrobeRight", "strobe", (1.0, 0.95, 0.86), 1.3, 0.04, 0.0),
    ("LandingLeft", "landing", (1.0, 0.95, 0.86), 1.6, 0.0, 3.2),
    ("LandingRight", "landing", (1.0, 0.95, 0.86), 1.6, 0.0, 3.2),
    ("Searchlight", "landing", (1.0, 0.95, 0.86), 1.9, 0.0, 4.0),
]
# FultonAircraftLights.SetGlow: HDR gain per kind (EFT's bloom turns it into a glow).
GAINS = {"strobe": 8.0, "landing": 6.0, "beacon": 5.0}


def _clamp01(x):
    return max(0.0, min(1.0, x))


def _inverse_lerp(a, b, v):
    return 0.0 if a == b else _clamp01((v - a) / (b - a))


def _smooth(x):
    x = _clamp01(x)
    return x * x * (3 - 2 * x)


def _repeat(t, length):
    return t - math.floor(t / length) * length


def beacon(time, phase):
    t = _repeat(time / BEACON_PERIOD + phase, 1.0)
    return math.exp(-(((t - 0.1) / 0.07) ** 2))


def strobe(time, phase_seconds):
    t = _repeat(time + phase_seconds, STROBE_PERIOD)
    return 1.0 if t < 0.05 or 0.16 < t < 0.21 else 0.0


def navigation(to_eye_local, side):
    """`to_eye_local`: unit direction from the aircraft (not the lamp) to the viewer, aircraft frame."""
    x, _, z = to_eye_local
    sideways = -x if side < 0 else x
    if sideways < -0.14:
        return 0.0
    angle = math.degrees(math.atan2(sideways, z))
    return _smooth(_inverse_lerp(118.0, 104.0, angle)) * _smooth(_inverse_lerp(-0.14, 0.0, sideways))


def tail(to_eye_local):
    return _smooth(_inverse_lerp(-0.25, -0.4, to_eye_local[2]))


def landing(to_eye_local):
    z = to_eye_local[2]
    beam = _smooth(_inverse_lerp(LANDING_CONE_COS, LANDING_FULL_COS, z))
    side = _smooth(_inverse_lerp(0.0, 0.5, z))
    return min(1.0, LANDING_SIDE_GLOW * side + (1 - LANDING_SIDE_GLOW) * beam)


def lamp_level(kind, phase, time, to_eye_local, landing_level):
    if kind == "nav_left":
        return navigation(to_eye_local, -1)
    if kind == "nav_right":
        return navigation(to_eye_local, 1)
    if kind == "tail":
        return tail(to_eye_local)
    if kind == "beacon":
        return beacon(time, phase)
    if kind == "strobe":
        return strobe(time, phase)
    if kind == "landing":
        return landing_level * landing(to_eye_local)
    return 0.0


def landing_level(time, windows):
    """The landing lights' level with FultonAircraftLights' 0.6 s fade, for on-windows [(on, off), ...]."""
    level = 0.0
    for on, off in windows:
        if time < on:
            continue
        rise = _clamp01((time - on) / LANDING_FADE_SECONDS)
        fall = _clamp01(1 - (time - off) / LANDING_FADE_SECONDS) if time >= off else 1.0
        level = max(level, min(rise, fall))
    return level


def lamp_size(size, level, distance):
    """FultonAircraftLights.Tick: the glow quad's size (m)."""
    return max(size * (0.6 + 0.4 * level), distance * MIN_ANGULAR_SIZE)


# ----------------------------------------------------------------- flares --
BURST_SECONDS = 1.6          # FultonCountermeasures.BurstSeconds
EMISSION_RATE = 2.0          # per dispenser per second
DROP_SPEED = 20.0            # velocity over lifetime, along each dispenser's -X
CONE_DEGREES = 16.0
CONE_RADIUS = 0.88
FORCE_DOWN = 3.5             # m/s^2 at emission, fading to 0 at 5 % of life
DAMPING_PER_FRAME = 0.01     # limit velocity's dampen, at 60 frames a second
TRAIL_WIDTH = 5.0
# InfraredCountermeasure_FX children: position in the effect's frame, yaw (degrees) about the
# effect's Y, start delay (s). The effect's frame is the aircraft's yaw then 90 degrees about X
# (its +Z points down), as A10Behaviour and FultonCountermeasures set it.
DISPENSERS = [
    ((2.77, 0.0, 0.0), 90.0, 0.25),
    ((-2.80, 0.0, 0.0), 60.0, 0.0),
    ((2.77, -0.30, 0.0), 87.6, 0.25),
    ((-2.80, -0.30, 0.0), 62.3, 0.0),
]


def _ry(deg, v):
    """Unity rotation about +Y (left-handed): forward turns toward right."""
    a = math.radians(deg)
    x, y, z = v
    return np.array((x * math.cos(a) + z * math.sin(a), y, -x * math.sin(a) + z * math.cos(a)))


def _rx90(v):
    """Unity Quaternion.Euler(90, 0, 0): forward becomes down, up becomes forward."""
    x, y, z = v
    return np.array((x, -z, y))


def effect_to_world(v, yaw):
    """A vector in the flare effect's frame to the world (rotation only)."""
    return _ry(yaw, _rx90(v))


def flare_burst(pop_time, emitter, seed=1):
    """Particles of one burst. `emitter(t)` gives (root position, aircraft yaw in degrees) of the
    effect at sequence time t (FultonCountermeasures.Follow: the tail point under the aircraft's
    yaw). Returns a list of particles: dicts with emission time, lifetime and a `state(t)`
    function returning (position, glow size, glow alpha, trail points)."""
    rng = np.random.default_rng(seed)
    particles = []
    for local_pos, child_yaw, delay in DISPENSERS:
        k = 1
        while True:
            emit = delay + k / EMISSION_RATE
            if emit >= BURST_SECONDS:
                break
            k += 1
            t_emit = pop_time + emit
            root, yaw = emitter(t_emit)
            pos0 = np.asarray(root, float) + effect_to_world(local_pos, yaw)
            axis = effect_to_world(_ry(child_yaw, (0.0, 0.0, 1.0)), yaw)
            drop = effect_to_world(_ry(child_yaw, (-DROP_SPEED, 0.0, 0.0)), yaw)
            # Spawn on the cone's base disc, leave within 16 degrees of its axis.
            helper = np.array((0.0, 1.0, 0.0)) if abs(axis[1]) < 0.9 else np.array((1.0, 0.0, 0.0))
            u = np.cross(axis, helper)
            u /= np.linalg.norm(u)
            w = np.cross(axis, u)
            r, a = CONE_RADIUS * math.sqrt(rng.random()), 2 * math.pi * rng.random()
            pos0 = pos0 + u * r * math.cos(a) + w * r * math.sin(a)
            tilt = math.radians(CONE_DEGREES) * math.sqrt(rng.random())
            spin = 2 * math.pi * rng.random()
            direction = axis * math.cos(tilt) + (u * math.cos(spin) + w * math.sin(spin)) * math.sin(tilt)
            speed = 2.0 + 3.0 * rng.random()
            life = 90.0 + 20.0 * rng.random()
            size = 1.75 + 0.5 * rng.random()
            wobble = rng.random(4) * 2 * math.pi
            particles.append(_Flare(t_emit, life, size, pos0, direction * speed, drop, wobble))
    return particles


class _Flare:
    def __init__(self, born, life, size, pos0, v0, drop, wobble):
        self.born, self.life, self.size = born, life, size
        self._pos0, self._v0, self._drop, self._wobble = pos0, v0, drop, wobble
        self._path = None

    def _simulate(self, until):
        dt = 1.0 / 60.0
        pos, vel = self._pos0.copy(), self._v0.copy()
        path = [(0.0, pos.copy())]
        tau = 0.0
        noise_end = 0.06 * self.life
        while tau < until:
            force_left = 1.0 - tau / (0.05 * self.life)
            if force_left > 0:
                vel = vel + np.array((0.0, -FORCE_DOWN * force_left, 0.0)) * dt
            vel = vel * (1.0 - DAMPING_PER_FRAME)
            wob = max(0.0, 1.0 - tau / noise_end) * 2.1
            noise = np.array((math.sin(1.7 * tau + self._wobble[0]), 0.4 * math.sin(1.3 * tau + self._wobble[1]),
                              math.sin(2.1 * tau + self._wobble[2])))
            pos = pos + (vel + self._drop + noise * wob) * dt
            tau += dt
            path.append((tau, pos.copy()))
        self._path = path

    def state(self, t):
        tau = t - self.born
        if tau < 0:
            return None
        if self._path is None or self._path[-1][0] < tau:
            self._simulate(max(tau, 1.0) + 2.0)
        i = min(int(tau * 60.0), len(self._path) - 1)
        position = self._path[i][1]
        x = tau / self.life
        size = self.size * (1.0 - (1.0 - 0.016) * x / 0.225 if x < 0.225 else 0.016 * (1 - (x - 0.225) / 0.775))
        alpha = 1.0 if x < 0.01 else max(0.0, 1.0 - (x - 0.01) / 0.02)
        trail = [p for _, p in self._path[:i + 1:6]] + [position]
        return position, size, alpha, trail


# ---------------------------------------------------------------- clip-in --
CLIP_DURATION = 1.7                   # FultonClipIn.Duration
CLIP_LOOK_DOWN = 0.4                  # LookDownSeconds
CLIP_TRAVEL_FROM = 0.15               # TravelFrom
CLIP_SNAP_AT = 0.85                   # SnapAt
CLIP_LOOK_UP_FROM = 1.1               # LookUpFrom
CLIP_LOOK_DOWN_PITCH = 38.0           # LookDownPitch
CLIP_MAX_UP = -55.0                   # MaxLookUpDegrees
CLIP_MAX_UP_TURN = 45.0               # MaxLookUpTurnDegrees
CLIP_VIEW_SEAT = (0.09, -0.13, 0.42)  # ViewSeat: camera frame, +X right, +Y up, +Z ahead (metres)
CLIP_SWING = 75.0                     # FultonHarnessProp.AimClip's swing toward the line


def clip_travel(elapsed):
    return _smooth(_inverse_lerp(CLIP_TRAVEL_FROM, CLIP_SNAP_AT, elapsed))


def clip_settle(elapsed):
    """After the snap the carabiner is held in view, then settles into the chest ring as the view comes up."""
    return _smooth(_inverse_lerp(CLIP_LOOK_UP_FROM, CLIP_DURATION, elapsed))


def clip_path(start, seat, travel):
    """FultonClipIn.Tick: the carabiner on a quadratic arc from the kit, lifted 0.45 m, to its seat."""
    start, seat = np.asarray(start, float), np.asarray(seat, float)
    control = start + (seat - start) * 0.55 + np.array((0.0, 0.45, 0.0))
    a = start + (control - start) * travel
    b = control + (seat - control) * travel
    return a + (b - a) * travel


def camera_axes(yaw, pitch):
    """Right, up and forward of a camera at EFT look angles (Unity Quaternion.Euler(pitch, yaw, 0))."""
    y, p = math.radians(yaw), math.radians(pitch)
    forward = np.array((math.sin(y) * math.cos(p), -math.sin(p), math.cos(y) * math.cos(p)))
    up = np.array((math.sin(y) * math.sin(p), math.cos(p), math.cos(y) * math.sin(p)))
    right = np.array((math.cos(y), 0.0, -math.sin(y)))
    return right, up, forward


def view_seat(eye, yaw, pitch):
    """FultonClipIn's seat in the world: camera.transform.TransformPoint(ViewSeat)."""
    right, up, forward = camera_axes(yaw, pitch)
    x, y, z = CLIP_VIEW_SEAT
    return np.asarray(eye, float) + right * x + up * y + forward * z


def look_angles(direction):
    d = np.asarray(direction, float)
    d = d / np.linalg.norm(d)
    return math.degrees(math.atan2(d[0], d[2])), -math.degrees(math.asin(max(-1.0, min(1.0, d[1]))))


def _delta_angle(a, b):
    return (b - a + 180.0) % 360.0 - 180.0


def clip_camera(elapsed, start, eye, aircraft):
    """FultonClipIn.DriveCamera: (yaw, pitch) at `elapsed` seconds into the beat. The view tips down
    by pitch alone to 38 degrees (lower if the player was already looking lower), then comes back
    up toward the aircraft when it is within 45 degrees of where the player was looking."""
    down = (start[0], max(start[1], CLIP_LOOK_DOWN_PITCH))
    up = start
    if aircraft is not None:
        yaw, pitch = look_angles(np.asarray(aircraft) - np.asarray(eye))
        if abs(_delta_angle(start[0], yaw)) <= CLIP_MAX_UP_TURN:
            up = (yaw, max(pitch, CLIP_MAX_UP))
    if elapsed < CLIP_LOOK_UP_FROM:
        k = _smooth(elapsed / CLIP_LOOK_DOWN)
        return start[0] + _delta_angle(start[0], down[0]) * k, start[1] + (down[1] - start[1]) * k
    k = _smooth((elapsed - CLIP_LOOK_UP_FROM) / (CLIP_DURATION - CLIP_LOOK_UP_FROM))
    return down[0] + _delta_angle(down[0], up[0]) * k, down[1] + (up[1] - down[1]) * k


def view_direction(yaw, pitch):
    """Unity direction for EFT look angles."""
    y, p = math.radians(yaw), math.radians(pitch)
    return np.array((math.sin(y) * math.cos(p), -math.sin(p), math.cos(y) * math.cos(p)))


# --------------------------------------------------------- balloon lights --
BALLOON_STROBE_PERIOD = 1.0           # FultonLampPattern.BalloonStrobePeriod
LINE_LAMP_DEPTHS = (9.0, 18.0, 30.0)  # FultonBalloonLights.LineLampDepths, metres down the line
STROBE_WHITE = (1.0, 0.97, 0.92)
LAMP_RED = (1.0, 0.1, 0.04)
STROBE_GAIN, LINE_LAMP_GAIN = 7.0, 4.0
STROBE_SIZE, LINE_LAMP_SIZE = 0.6, 0.35
BALLOON_MIN_ANGULAR_SIZE = 0.004


def balloon_strobe(time):
    """FultonLampPattern.BalloonStrobe: a 70 ms flash once a second with a short afterglow."""
    t = _repeat(time, BALLOON_STROBE_PERIOD)
    return 1.0 if t < 0.07 else max(0.0, 1.0 - (t - 0.07) / 0.08) * 0.35


def darkness(sun_altitude_degrees):
    """FultonLampPattern.Darkness: 0 with the sun above +6 degrees, 1 below -6 degrees."""
    return _smooth(_inverse_lerp(6.0, -6.0, sun_altitude_degrees))


def strobe_level(time, dark):
    """FultonBalloonLights.Tick: the strobe is faint by day, full at night."""
    return balloon_strobe(time) * (0.3 + 0.7 * _clamp01(dark))


def strobe_light_level(time, dark):
    """The strobe's real light (range 9 m) only shines in the dark."""
    return balloon_strobe(time) * _clamp01(dark)


def line_lamp_level(dark):
    """The line lamps are off by day and come up through dusk."""
    return _inverse_lerp(0.15, 0.6, dark)


def balloon_lamp_size(size, level, distance):
    """FultonBalloonLights.Place: the glow's size, never smaller than 0.004 rad across."""
    return max(size * (0.6 + 0.4 * _clamp01(level)), distance * BALLOON_MIN_ANGULAR_SIZE)


def point_from_upper(points, metres):
    """FultonTether.TryPointFromUpper: the point `metres` down the drawn line from its upper end."""
    remaining = metres
    for i in range(len(points) - 1, 0, -1):
        a, b = np.asarray(points[i], float), np.asarray(points[i - 1], float)
        segment = float(np.linalg.norm(a - b))
        if segment > 1e-5 and segment >= remaining:
            return a + (b - a) * (remaining / segment)
        remaining -= segment
    return None
