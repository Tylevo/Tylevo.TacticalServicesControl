"""Writes the Fulton sounds the plugin synthesises at runtime, for listening and review.

    python3 make_sounds.py <out_dir> [--check-loop <flyby.wav>]

* fulton_carabiner.wav: the carabiner snapping into the chest ring, sample for sample the
  waveform of FultonAudioMath.CarabinerSamples (48 kHz mono, peak 0.8), plus
  fulton_carabiner.png, its waveform, energy envelope and spectrogram.
* fulton_helium_hiss.wav / .png: FultonAudioMath.HeliumHissSamples, round 20's canister charging
  its launcher over the 2 s before the launch (peak 0.5). The launch's bang (LaunchSamples) is not
  mirrored here.
* fulton_snatch.wav / .png: FultonAudioMath.SnatchSamples, the line snatching taut at the catch
  (0.9 s, peak 0.85).
* With --check-loop and one of the A-10 flyby recordings exported from the TSC A-10 bundle (they
  are not part of this repository and must not be shipped), fulton_jet_loop.wav: the seamless
  roar loop FultonA10Assets.EngineLoop cuts from it (FultonAudioMath.CrossfadeLoop, 5 s from 4.6 s
  in, 1.2 s equal-power crossfade), played round three times, plus fulton_jet_loop.png showing
  the seam.

Needs numpy; the pictures also need matplotlib.
"""
import math
import struct
import sys
import wave
from pathlib import Path

import numpy as np

RATE = 48000
SECONDS = 0.32
SECOND_TICK = 0.055
PEAK = 0.8
LOOP_START, LOOP_SECONDS, LOOP_FADE = 4.6, 5.0, 1.2


def carabiner():
    """FultonAudioMath.CarabinerSamples, step for step (single-precision rounding aside)."""
    n = int(SECONDS * RATE)
    out = np.zeros(n, np.float64)
    state = 1958

    def noise():
        nonlocal state
        state = (state * 1664525 + 1013904223) & 0xFFFFFFFF
        return ((state >> 8) & 0xFFFF) / 32768.0 - 1.0

    partials = [(2870.0, 0.34, 0.05), (4410.0, 0.26, 0.038), (6130.0, 0.18, 0.028), (7760.0, 0.12, 0.02), (9930.0, 0.07, 0.012)]
    previous = 0.0
    for i in range(n):
        t = i / RATE
        v = sum(a * math.exp(-t / d) * math.sin(2 * math.pi * f * t + f * 0.001) for f, a, d in partials)
        burst = math.exp(-t / 0.0012) * noise()
        v += 0.9 * (burst - previous * 0.85)
        previous = burst
        t2 = t - SECOND_TICK
        if t2 > 0:
            v += 0.6 * math.exp(-t2 / 0.0012) * noise()
            v += 0.18 * math.exp(-t2 / 0.03) * math.sin(2 * math.pi * 3410 * t2)
        v += 0.3 * math.exp(-t / 0.018) * math.sin(2 * math.pi * 190 * t) * min(1.0, t / 0.002)
        out[i] = v
    return out * (PEAK / max(np.abs(out).max(), 1e-6))


class Biquad:
    """FultonAudioMath.Biquad: RBJ band-pass, 0 dB peak, direct form I."""

    def __init__(self):
        self.b0 = self.b2 = self.a1 = self.a2 = 0.0
        self.x1 = self.x2 = self.y1 = self.y2 = 0.0

    def band_pass(self, centre, q):
        w0 = 2 * math.pi * centre / RATE
        alpha = math.sin(w0) / (2 * q)
        a0 = 1 + alpha
        self.b0, self.b2 = alpha / a0, -alpha / a0
        self.a1, self.a2 = -2 * math.cos(w0) / a0, (1 - alpha) / a0

    def process(self, x):
        y = self.b0 * x + self.b2 * self.x2 - self.a1 * self.y1 - self.a2 * self.y2
        self.x2, self.x1, self.y2, self.y1 = self.x1, x, self.y1, y
        return y


def _lcg(seed):
    state = seed

    def noise():
        nonlocal state
        state = (state * 1664525 + 1013904223) & 0xFFFFFFFF
        return ((state >> 8) & 0xFFFF) / 32768.0 - 1.0
    return noise


HISS_SECONDS, HISS_FADE_FROM, HISS_PEAK = 2.0, 1.94, 0.5  # round 20: the charge before the launch
SNATCH_SECONDS, SNATCH_PEAK = 0.9, 0.85


def helium_hiss():
    """FultonAudioMath.HeliumHissSamples."""
    n = int(HISS_SECONDS * RATE)
    out = np.zeros(n)
    noise = _lcg(4243)
    band = Biquad()
    high, previous, drift, soft = 0.0, 0.0, 0.0, 0.0
    hp = math.exp(-2 * math.pi * 1200 / RATE)
    lp = 1 - math.exp(-2 * math.pi * 9000 / RATE)
    for i in range(n):
        t = i / RATE
        if i % 256 == 0:
            band.band_pass(5200 - 1400 * min(1.0, t / HISS_SECONDS), 0.9)
        white = noise()
        high = hp * (high + white - previous)
        previous = white
        soft += (0.3 * high + 0.7 * band.process(white) - soft) * lp
        hiss = soft
        drift += (noise() - drift) * 0.0008
        flutter = 1 + 0.12 * math.sin(2 * math.pi * 11 * t + 0.7 * math.sin(2 * math.pi * 2.3 * t)) + 2.5 * drift
        attack = 1 - math.exp(-t / 0.05)
        hold = 10 ** (-9 / 20 * (1.0 - min(1.0, t / HISS_FADE_FROM)))  # round 20: builds to the launch
        release = 1.0 if t < HISS_FADE_FROM else 0.5 + 0.5 * math.cos(math.pi * min(1.0, (t - HISS_FADE_FROM) / (HISS_SECONDS - HISS_FADE_FROM)))
        crack = 1 + 1.6 * math.exp(-t / 0.012)
        out[i] = hiss * flutter * attack * hold * release * crack
    return out * (HISS_PEAK / max(np.abs(out).max(), 1e-6))


def snatch():
    """FultonAudioMath.SnatchSamples."""
    n = int(SNATCH_SECONDS * RATE)
    out = np.zeros(n)
    noise = _lcg(7717)
    zing, creak = Biquad(), Biquad()
    zing.band_pass(900, 2)
    creak.band_pass(2400, 3)
    grains = (0.045, 0.071, 0.093, 0.128, 0.162, 0.205)
    phase = 0.0
    for i in range(n):
        t = i / RATE
        phase += 2 * math.pi * (48 + 47 * math.exp(-t / 0.08)) / RATE
        thump = math.sin(phase) * (1 - math.exp(-t / 0.003)) * math.exp(-t / 0.11)
        white = noise()
        zing_level = 0.0 if t < 0.005 else math.exp(-(t - 0.005) / 0.05)
        twang = 0.0
        if t > 0.01:
            u = t - 0.01
            v = 1 + 0.004 * math.sin(2 * math.pi * 6 * u)
            twang = (math.sin(2 * math.pi * 140 * v * u) * math.exp(-u / 0.35) + 0.6 * math.sin(2 * math.pi * 280 * v * u) * math.exp(-u / 0.2)
                     + 0.35 * math.sin(2 * math.pi * 420 * v * u) * math.exp(-u / 0.12) + 0.2 * math.sin(2 * math.pi * 700 * v * u) * math.exp(-u / 0.08))
        grain = sum(math.exp(-(t - g) / 0.0025) for g in grains if 0 <= t - g < 0.01)
        out[i] = thump + 0.35 * zing_level * zing.process(white) * 3 + 0.25 * twang + 0.15 * grain * creak.process(white) * 4
    return out * (SNATCH_PEAK / max(np.abs(out).max(), 1e-6))


def plot_sound(samples, title, path, note):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    t = np.arange(len(samples)) / RATE
    fig, axes = plt.subplots(2, 1, figsize=(9, 6), constrained_layout=True)
    axes[0].plot(t, samples, lw=0.4, color="#333")
    axes[0].set(title=f"{title}: waveform", xlabel="s", ylim=(-1, 1))
    axes[1].specgram(samples, NFFT=1024, Fs=RATE, noverlap=768, cmap="magma")
    axes[1].set(title=f"Spectrogram: {note}", xlabel="s", ylabel="Hz")
    fig.savefig(path, dpi=110)


def crossfade_loop(section, loop, fade):
    """FultonAudioMath.CrossfadeLoop for a (frames, channels) array."""
    out = section[:loop].copy()
    t = (np.arange(fade) + 0.5) / fade
    out[:fade] = out[:fade] * np.sin(t * math.pi / 2)[:, None] + section[loop:loop + fade] * np.cos(t * math.pi / 2)[:, None]
    return out


def write_wav(path, samples, rate):
    data = np.clip(samples, -1, 1)
    if data.ndim == 1:
        data = data[:, None]
    with wave.open(str(path), "wb") as w:
        w.setnchannels(data.shape[1])
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes((data * 32767).astype("<i2").tobytes())


def read_wav(path):
    with wave.open(str(path), "rb") as w:
        rate, channels, width, frames = w.getframerate(), w.getnchannels(), w.getsampwidth(), w.getnframes()
        raw = w.readframes(frames)
    if width != 2:
        raise SystemExit(f"{path}: expected 16-bit PCM")
    return rate, np.frombuffer(raw, "<i2").astype(np.float64).reshape(-1, channels) / 32768.0


def plot_click(samples, path):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    t = np.arange(len(samples)) / RATE * 1000
    fig, axes = plt.subplots(3, 1, figsize=(9, 8), constrained_layout=True)
    axes[0].plot(t, samples, lw=0.5, color="#333")
    axes[0].set(title="Carabiner click (FultonAudioMath.CarabinerSamples): waveform", xlabel="ms", ylim=(-1, 1))
    ms = len(samples) // (RATE // 1000)
    energy = [float((samples[k * RATE // 1000:(k + 1) * RATE // 1000] ** 2).sum()) for k in range(ms)]
    axes[1].semilogy(range(ms), np.maximum(energy, 1e-9), color="#a33")
    axes[1].axvline(SECOND_TICK * 1000, ls="--", color="#555")
    axes[1].set(title="Energy per millisecond: the snap, then the gate seating at 55 ms", xlabel="ms")
    axes[2].specgram(samples, NFFT=256, Fs=RATE, noverlap=192, cmap="magma")
    axes[2].set(title="Spectrogram: steel partials at 2.9 to 9.9 kHz, the knock at 190 Hz", xlabel="s", ylabel="Hz")
    fig.savefig(path, dpi=110)


def plot_loop(section, looped, rate, path):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    mono = looped.mean(axis=1)
    round3 = np.concatenate([mono] * 3)
    window = rate // 20
    rms = [math.sqrt(float((round3[i:i + window] ** 2).mean())) for i in range(0, len(round3) - window, window)]
    seam = len(mono)
    fig, axes = plt.subplots(2, 1, figsize=(9, 6), constrained_layout=True)
    axes[0].plot(np.arange(len(rms)) * window / rate, 20 * np.log10(np.maximum(rms, 1e-6)), color="#333")
    for k in (1, 2):
        axes[0].axvline(k * seam / rate, ls="--", color="#a33")
    axes[0].set(title="Jet roar loop played round three times: level (dB, 50 ms windows); seams dashed", xlabel="s")
    zoom = slice(seam - rate // 50, seam + rate // 50)
    axes[1].plot(np.arange(zoom.start, zoom.stop) / rate, round3[zoom], lw=0.6, color="#333")
    axes[1].axvline(seam / rate, ls="--", color="#a33")
    axes[1].set(title="Around the first seam (±20 ms)", xlabel="s")
    fig.savefig(path, dpi=110)


def main():
    args = sys.argv[1:]
    if not args:
        raise SystemExit(__doc__)
    out = Path(args[0])
    out.mkdir(parents=True, exist_ok=True)
    click = carabiner()
    write_wav(out / "fulton_carabiner.wav", click, RATE)
    try:
        plot_click(click, out / "fulton_carabiner.png")
    except ImportError:
        print("matplotlib missing: no picture")
    for name, samples, title, note in (
            ("fulton_helium_hiss", helium_hiss(), "Helium hiss (FultonAudioMath.HeliumHissSamples)",
             "valve resonance sinking from 5.2 to 3.8 kHz as the bottle empties"),
            ("fulton_snatch", snatch(), "Line snatch (FultonAudioMath.SnatchSamples)",
             "thump 95 to 48 Hz, line twang at 140 Hz and harmonics, zing at 900 Hz")):
        write_wav(out / f"{name}.wav", samples, RATE)
        try:
            plot_sound(samples, title, out / f"{name}.png", note)
        except ImportError:
            pass
        print(f"{name}: {len(samples) / RATE:.2f} s, peak {np.abs(samples).max():.3f}")
    energy = lambda a, b: float((click[int(a * RATE):int(b * RATE)] ** 2).sum())
    print(f"carabiner: {len(click)} samples, peak {np.abs(click).max():.3f}, "
          f"first 20 ms {energy(0, 0.02) / energy(0, SECONDS):.0%} of the energy, "
          f"second tick {10 * math.log10(energy(SECOND_TICK, SECOND_TICK + 0.004) / energy(SECOND_TICK - 0.008, SECOND_TICK - 0.004)):.1f} dB over the ring")
    if "--check-loop" in args:
        rate, flyby = read_wav(Path(args[args.index("--check-loop") + 1]))
        start, loop, fade = (int(round(s * rate)) for s in (LOOP_START, LOOP_SECONDS, LOOP_FADE))
        section = flyby[start:start + loop + fade]
        looped = crossfade_loop(section, loop, fade)
        write_wav(out / "fulton_jet_loop.wav", np.concatenate([looped] * 3), rate)
        try:
            plot_loop(section, looped, rate, out / "fulton_jet_loop.png")
        except ImportError:
            print("matplotlib missing: no picture")
        jump = np.abs(looped[0] - looped[-1]).max()
        step = np.abs(np.diff(looped, axis=0)).mean()
        print(f"jet loop: {loop / rate:.1f} s, seam step {jump:.4f} (typical step {step:.4f})")


if __name__ == "__main__":
    main()
