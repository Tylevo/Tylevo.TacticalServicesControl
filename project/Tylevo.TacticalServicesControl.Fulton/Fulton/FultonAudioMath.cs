using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Sample maths for the Fulton sounds, free of Unity so it can be tested: the synthesised carabiner
/// click, helium hiss and line snatch (no recording ships with the plugin;
/// extras/fulton-assets/make_sounds.py writes the same waveforms to WAVs for review) and the
/// seamless loop cut from a flyby recording.
/// </summary>
public static class FultonAudioMath
{
	public const int SampleRate = 48000;
	public const int CarabinerSampleRate = SampleRate;
	public const float CarabinerSeconds = 0.32f;
	/// <summary>The gate seating, a softer second tick after the snap.</summary>
	public const float CarabinerSecondTickSeconds = 0.055f;
	public const float CarabinerPeak = 0.8f;

	/// <summary>
	/// A locking carabiner snapping shut on a steel ring: the gate's click (a 1 ms high-passed noise
	/// burst), the ringing of a small steel part (inharmonic damped partials), the second, softer tick
	/// of the gate seating 55 ms later (standing about 5 dB clear of the ring) and a dull knock of the
	/// ring against the strap. Mono, deterministic (the same every pickup), normalised to
	/// <see cref="CarabinerPeak"/>.
	/// </summary>
	public static float[] CarabinerSamples()
	{
		int n = (int)(CarabinerSeconds * CarabinerSampleRate);
		var samples = new float[n];
		uint state = 1958u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		// Inharmonic partials of a small steel loop: frequency (Hz), level, decay (s).
		(float F, float A, float D)[] partials =
		{
			(2870f, 0.34f, 0.05f), (4410f, 0.26f, 0.038f), (6130f, 0.18f, 0.028f), (7760f, 0.12f, 0.02f), (9930f, 0.07f, 0.012f)
		};
		float previous = 0f;
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)CarabinerSampleRate;
			float v = 0f;
			foreach ((float f, float a, float d) in partials)
			{
				v += a * MathF.Exp(-t / d) * MathF.Sin(2f * MathF.PI * f * t + f * 0.001f);
			}

			// Gate click: a high-passed noise burst at the start.
			float burst = MathF.Exp(-t / 0.0012f) * Noise();
			float highPassed = burst - previous * 0.85f;
			previous = burst;
			v += 0.9f * highPassed;
			// The gate seating: a softer copy of the click and ring 55 ms later.
			float t2 = t - CarabinerSecondTickSeconds;
			if (t2 > 0f)
			{
				v += 0.6f * MathF.Exp(-t2 / 0.0012f) * Noise();
				v += 0.18f * MathF.Exp(-t2 / 0.03f) * MathF.Sin(2f * MathF.PI * 3410f * t2);
			}

			// Knock of ring and clip against the webbing.
			v += 0.3f * MathF.Exp(-t / 0.018f) * MathF.Sin(2f * MathF.PI * 190f * t) * MathF.Min(1f, t / 0.002f);
			samples[i] = v;
		}

		Normalise(samples, CarabinerPeak);
		return samples;
	}

	/// <summary>
	/// Round 20: the charge's hiss builds over the last two seconds of the kit's opening and is cut off by the launch's bang
	/// (it fades over the last 60 ms).
	/// </summary>
	public const float HissSeconds = 2f;
	public const float HissFadeFromSeconds = 1.94f;
	public const float HissPeak = 0.5f;
	public const float LaunchSeconds = 1.4f;
	public const float LaunchPeak = 0.9f;
	public const float SnatchSeconds = 0.9f;
	public const float SnatchPeak = 0.85f;

	/// <summary>
	/// Helium charging the canister's launcher: noise through a valve (high-passed, with a resonance that sinks from 5.2 to
	/// 3.8 kHz, softened above 9 kHz), a crack as the valve opens, turbulent flutter, building by 9 dB to the launch, which
	/// cuts it off. Mono at <see cref="SampleRate"/>, deterministic, peak <see cref="HissPeak"/>.
	/// </summary>
	public static float[] HeliumHissSamples()
	{
		int n = (int)(HissSeconds * SampleRate);
		var samples = new float[n];
		uint state = 4243u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		var band = new Biquad();
		float highPassed = 0f, previousNoise = 0f, flutterNoise = 0f, soft = 0f;
		float hp = MathF.Exp(-2f * MathF.PI * 1200f / SampleRate);
		float lp = 1f - MathF.Exp(-2f * MathF.PI * 9000f / SampleRate);
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			if (i % 256 == 0)
			{
				float centre = 5200f - 1400f * MathF.Min(1f, t / HissSeconds);
				band.SetBandPass(centre, 0.9f);
			}

			float white = Noise();
			// One-pole high-pass at 1.2 kHz, then the valve's resonance.
			highPassed = hp * (highPassed + white - previousNoise);
			previousNoise = white;
			// Softened above 9 kHz, so it hisses rather than fizzes.
			soft += (0.3f * highPassed + 0.7f * band.Process(white) - soft) * lp;
			float hiss = soft;
			// Turbulence: a wobble at about 11 Hz and slow random drift.
			flutterNoise += (Noise() - flutterNoise) * 0.0008f;
			float flutter = 1f + 0.12f * MathF.Sin(2f * MathF.PI * 11f * t + 0.7f * MathF.Sin(2f * MathF.PI * 2.3f * t)) + 2.5f * flutterNoise;
			float attack = 1f - MathF.Exp(-t / 0.05f);
			float hold = MathF.Pow(10f, -9f / 20f * (1f - MathF.Min(1f, t / HissFadeFromSeconds)));
			float release = t < HissFadeFromSeconds
				? 1f
				: 0.5f + 0.5f * MathF.Cos(MathF.PI * MathF.Min(1f, (t - HissFadeFromSeconds) / (HissSeconds - HissFadeFromSeconds)));
			// The valve cracking open: a short, louder burst.
			float crack = 1f + 1.6f * MathF.Exp(-t / 0.012f);
			samples[i] = hiss * flutter * attack * hold * release * crack;
		}

		Normalise(samples, HissPeak);
		return samples;
	}

	/// <summary>
	/// The canister firing the balloon (round 20): a deep pneumatic bang (a thump from 90 down to 38 Hz with a sharp
	/// broadband crack on top), the lid's clang as it is thrown against the wall (a ring of metal partials at 0.16 s, as
	/// FultonBalloonLaunch has it hit the wall), and the gas rushing out of the mouth into the balloon, dying away as it fills.
	/// Mono at <see cref="SampleRate"/>, deterministic, peak <see cref="LaunchPeak"/>.
	/// </summary>
	public static float[] LaunchSamples()
	{
		int n = (int)(LaunchSeconds * SampleRate);
		var samples = new float[n];
		uint state = 5101u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		var rush = new Biquad();
		rush.SetBandPass(1800f, 0.7f);
		var crackBand = new Biquad();
		crackBand.SetBandPass(3200f, 0.8f);
		float phase = 0f;
		const float clangAt = FultonBalloonLaunch.LidSwingSeconds;
		float[] partials = { 523f, 1187f, 1913f, 2741f };
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float f = 38f + 52f * MathF.Exp(-t / 0.05f);
			phase += 2f * MathF.PI * f / SampleRate;
			float thump = MathF.Sin(phase) * (1f - MathF.Exp(-t / 0.002f)) * MathF.Exp(-t / 0.16f);
			float white = Noise();
			float crack = crackBand.Process(white) * MathF.Exp(-t / 0.018f);
			float gas = rush.Process(white) * (1f - MathF.Exp(-t / 0.02f)) * MathF.Exp(-t / 0.45f);
			float clang = 0f;
			if (t > clangAt)
			{
				float u = t - clangAt;
				for (int k = 0; k < partials.Length; k++)
				{
					clang += MathF.Sin(2f * MathF.PI * partials[k] * u + k) * MathF.Exp(-u / (0.22f / (1f + k))) / (1f + k);
				}

				clang *= 0.7f * (1f - MathF.Exp(-u / 0.001f));
			}

			samples[i] = 1.6f * thump + 1.2f * crack + 0.55f * gas + clang;
		}

		Normalise(samples, LaunchPeak);
		return samples;
	}

	/// <summary>
	/// The line snatching taut on the yoke and the harness taking the jolt: a deep thump that drops
	/// from 95 to 48 Hz, the nylon line's zing, a short twang of the loaded line and the creak of
	/// webbing settling. Mono at <see cref="SampleRate"/>, deterministic, peak <see cref="SnatchPeak"/>.
	/// </summary>
	public static float[] SnatchSamples()
	{
		int n = (int)(SnatchSeconds * SampleRate);
		var samples = new float[n];
		uint state = 7717u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		var zing = new Biquad();
		zing.SetBandPass(900f, 2f);
		var creak = new Biquad();
		creak.SetBandPass(2400f, 3f);
		// Creaks: short grains as the webbing and stitching take the load.
		float[] grains = { 0.045f, 0.071f, 0.093f, 0.128f, 0.162f, 0.205f };
		float phase = 0f;
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float f = 48f + 47f * MathF.Exp(-t / 0.08f);
			phase += 2f * MathF.PI * f / SampleRate;
			float thump = MathF.Sin(phase) * (1f - MathF.Exp(-t / 0.003f)) * MathF.Exp(-t / 0.11f);
			float white = Noise();
			float zingLevel = t < 0.005f ? 0f : MathF.Exp(-(t - 0.005f) / 0.05f);
			float twang = 0f;
			if (t > 0.01f)
			{
				float u = t - 0.01f;
				float vibrato = 1f + 0.004f * MathF.Sin(2f * MathF.PI * 6f * u);
				twang = MathF.Sin(2f * MathF.PI * 140f * vibrato * u) * MathF.Exp(-u / 0.35f)
				        + 0.6f * MathF.Sin(2f * MathF.PI * 280f * vibrato * u) * MathF.Exp(-u / 0.2f)
				        + 0.35f * MathF.Sin(2f * MathF.PI * 420f * vibrato * u) * MathF.Exp(-u / 0.12f)
				        + 0.2f * MathF.Sin(2f * MathF.PI * 700f * vibrato * u) * MathF.Exp(-u / 0.08f);
			}

			float grain = 0f;
			foreach (float g in grains)
			{
				float d = t - g;
				if (d >= 0f && d < 0.01f)
				{
					grain += MathF.Exp(-d / 0.0025f);
				}
			}

			samples[i] = 1.0f * thump + 0.35f * zingLevel * zing.Process(white) * 3f + 0.25f * twang + 0.15f * grain * creak.Process(white) * 4f;
		}

		Normalise(samples, SnatchPeak);
		return samples;
	}

	public const float BuckleSeconds = 0.14f;
	/// <summary>The two prongs of a side-release buckle latch this far apart.</summary>
	public const float BuckleSecondProngSeconds = 0.006f;
	public const float BucklePeak = 0.7f;

	/// <summary>
	/// A side-release buckle of the harness clicking shut (the suit-up, round 11): the two prongs latching a few
	/// milliseconds apart (each a very short high-passed burst), the plastic housing's short, damped ring (much
	/// duller than the carabiner's steel) and the knock of the buckle against the vest. Mono at
	/// <see cref="SampleRate"/>, deterministic, peak <see cref="BucklePeak"/>.
	/// </summary>
	public static float[] BuckleSamples()
	{
		int n = (int)(BuckleSeconds * SampleRate);
		var samples = new float[n];
		uint state = 4519u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		// The plastic housing: frequency (Hz), level, decay (s).
		(float F, float A, float D)[] partials = { (1850f, 0.3f, 0.011f), (2730f, 0.22f, 0.008f), (3920f, 0.14f, 0.006f), (5400f, 0.08f, 0.004f) };
		float previous = 0f;
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float v = 0f;
			for (int k = 0; k < 2; k++)
			{
				float prong = k == 0 ? 0f : BuckleSecondProngSeconds;
				float u = t - prong;
				if (u < 0f)
				{
					continue;
				}

				float level = prong > 0f ? 0.8f : 1f;
				foreach ((float f, float a, float d) in partials)
				{
					v += level * a * MathF.Exp(-u / d) * MathF.Sin(2f * MathF.PI * f * (1f + 0.04f * prong / BuckleSecondProngSeconds) * u);
				}

				v += level * MathF.Exp(-u / 0.0007f) * Noise();
			}

			// High-passed, so the clicks are sharp and the noise has no thump in it.
			float highPassed = v - previous * 0.9f;
			previous = v;
			// The buckle knocking against the vest.
			float knock = 0.35f * MathF.Exp(-t / 0.02f) * MathF.Sin(2f * MathF.PI * 160f * t) * MathF.Min(1f, t / 0.0015f);
			samples[i] = highPassed + knock;
		}

		Normalise(samples, BucklePeak);
		return samples;
	}

	public const float CinchSeconds = 0.3f;
	public const float CinchPeak = 0.5f;

	/// <summary>
	/// Webbing drawn through a buckle as the harness is cinched: the nylon's rasp (noise around 2.6 kHz) chopped
	/// by its weave running over the buckle's bar, the bar's rate rising and falling with the speed of the pull,
	/// and a soft thud as it stops. Mono at <see cref="SampleRate"/>, deterministic, peak <see cref="CinchPeak"/>.
	/// </summary>
	public static float[] CinchSamples()
	{
		int n = (int)(CinchSeconds * SampleRate);
		var samples = new float[n];
		uint state = 6151u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		var rasp = new Biquad();
		rasp.SetBandPass(2600f, 1.2f);
		var body = new Biquad();
		body.SetBandPass(900f, 0.8f);
		const float pull = 0.22f;
		float phase = 0f;
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			// The pull's speed: up quickly, eased off to a stop.
			float speed = t < pull ? MathF.Sin(MathF.PI * MathF.Pow(t / pull, 0.7f)) : 0f;
			phase += 2f * MathF.PI * (25f + 85f * speed) / SampleRate;
			float weave = 0.55f + 0.45f * MathF.Pow(MathF.Abs(MathF.Sin(phase)), 6f);
			float white = Noise();
			float v = speed * weave * (1.4f * rasp.Process(white) + 0.6f * body.Process(white));
			// It stops against the buckle.
			float stop = t - pull;
			if (stop > 0f)
			{
				v += 0.25f * MathF.Exp(-stop / 0.015f) * MathF.Sin(2f * MathF.PI * 130f * stop);
			}

			samples[i] = v;
		}

		Normalise(samples, CinchPeak);
		return samples;
	}

	public const float RustleSeconds = 0.45f;
	public const float RustlePeak = 0.3f;

	/// <summary>
	/// The harness's webbing and padding moving (out of the canister, onto the shoulders): a soft swish of noise
	/// (600 Hz to 2 kHz) with the small crackles of nylon rubbing over it, swelling and dying away. Mono at
	/// <see cref="SampleRate"/>, deterministic, peak <see cref="RustlePeak"/>.
	/// </summary>
	public static float[] RustleSamples()
	{
		int n = (int)(RustleSeconds * SampleRate);
		var samples = new float[n];
		uint state = 3307u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		var swish = new Biquad();
		swish.SetBandPass(1100f, 0.6f);
		var crackle = new Biquad();
		crackle.SetBandPass(4200f, 2f);
		float grain = 0f;
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float envelope = MathF.Sin(MathF.PI * MathF.Min(1f, t / RustleSeconds)) * MathF.Exp(-t / 0.35f);
			float white = Noise();
			// A crackle now and then, more of them where the swish is loudest.
			if (Noise() > 0.9993f - 0.0006f * envelope)
			{
				grain = 1f;
			}

			grain *= 0.992f;
			samples[i] = envelope * (swish.Process(white) + 0.8f * grain * crackle.Process(white));
		}

		Normalise(samples, RustlePeak);
		return samples;
	}

	public const float WindLoopSeconds = 4f;
	/// <summary>Extra rendered past the loop's end and crossfaded over its head, so it plays round without a seam.</summary>
	public const float WindLoopFadeSeconds = 0.6f;
	public const float WindPeak = 0.6f;

	/// <summary>
	/// Air rushing past the player towed at up to 200 km/h, as a seamless loop the plugin raises with
	/// the speed of the tow: a deep rumble (brown noise), the roar of the slipstream (noise around
	/// 700 Hz), a hollow edge (2.2 kHz), the line humming at about 310 Hz, and buffeting (a slow,
	/// irregular swell). Mono at <see cref="SampleRate"/>, <see cref="WindLoopSeconds"/> long,
	/// deterministic, peak <see cref="WindPeak"/>.
	/// </summary>
	public static float[] WindRoarLoopSamples()
	{
		int loop = (int)(WindLoopSeconds * SampleRate);
		int fade = (int)(WindLoopFadeSeconds * SampleRate);
		int n = loop + fade;
		var raw = new float[n];
		uint state = 2026u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		var roar = new Biquad();
		roar.SetBandPass(700f, 0.7f);
		var edge = new Biquad();
		edge.SetBandPass(2200f, 1.5f);
		float brown = 0f;
		float gust = 0f;
		float gustTarget = 0f;
		float humPhase = 0f;
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float white = Noise();
			// Brown noise with a slight leak, so the rumble never drifts off.
			brown = brown * 0.9995f + white * 0.02f;
			// Buffeting: a new target swell every ~0.25 s, followed smoothly.
			if (i % (SampleRate / 4) == 0)
			{
				gustTarget = Noise();
			}

			gust += (gustTarget - gust) * 0.00012f;
			float swell = 1f + 0.35f * gust + 0.08f * MathF.Sin(2f * MathF.PI * 3.7f * t);
			float vibrato = 1f + 0.01f * MathF.Sin(2f * MathF.PI * 5.3f * t);
			humPhase += 2f * MathF.PI * 310f * vibrato / SampleRate;
			float hum = MathF.Sin(humPhase) + 0.4f * MathF.Sin(2f * humPhase);
			raw[i] = swell * (2.2f * brown + 0.9f * roar.Process(white) + 0.25f * edge.Process(white)) + 0.035f * hum * swell;
		}

		float[] samples = CrossfadeLoop(raw, loop, fade, 1);
		Normalise(samples, WindPeak);
		return samples;
	}

	public const float SquelchSeconds = 0.16f;
	public const float SquelchPeak = 0.4f;

	/// <summary>
	/// The radio's squelch as a pilot's call comes in: a click, then a short burst of band-limited
	/// static (1 to 3 kHz, like an aircraft radio's audio). Mono at <see cref="SampleRate"/>,
	/// deterministic, peak <see cref="SquelchPeak"/>.
	/// </summary>
	public static float[] RadioSquelchSamples()
	{
		int n = (int)(SquelchSeconds * SampleRate);
		var samples = new float[n];
		uint state = 1717u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		var band = new Biquad();
		band.SetBandPass(1800f, 0.9f);
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float click = t < 0.002f ? (1f - t / 0.002f) * (i % 2 == 0 ? 1f : -1f) : 0f;
			float envelope = MathF.Min(1f, t / 0.004f) * (t < 0.11f ? 1f : MathF.Max(0f, 1f - (t - 0.11f) / 0.05f));
			samples[i] = 0.8f * click + 1.6f * band.Process(Noise()) * envelope;
		}

		Normalise(samples, SquelchPeak);
		return samples;
	}

	private static void Normalise(float[] samples, float target)
	{
		float peak = 1e-6f;
		foreach (float s in samples)
		{
			peak = MathF.Max(peak, MathF.Abs(s));
		}

		float gain = target / peak;
		for (int i = 0; i < samples.Length; i++)
		{
			samples[i] *= gain;
		}
	}

	/// <summary>RBJ band-pass (0 dB peak), direct form I.</summary>
	private sealed class Biquad
	{
		private float _b0, _b2, _a1, _a2;
		private float _x1, _x2, _y1, _y2;

		public void SetBandPass(float centre, float q)
		{
			float w0 = 2f * MathF.PI * centre / SampleRate;
			float alpha = MathF.Sin(w0) / (2f * q);
			float a0 = 1f + alpha;
			_b0 = alpha / a0;
			_b2 = -alpha / a0;
			_a1 = -2f * MathF.Cos(w0) / a0;
			_a2 = (1f - alpha) / a0;
		}

		public float Process(float x)
		{
			float y = _b0 * x + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
			_x2 = _x1;
			_x1 = x;
			_y2 = _y1;
			_y1 = y;
			return y;
		}
	}

	/// <summary>
	/// A seamless loop of <paramref name="loopFrames"/> frames from <paramref name="section"/> (interleaved,
	/// <paramref name="channels"/> wide, at least <paramref name="loopFrames"/> + <paramref name="fadeFrames"/>
	/// frames): the frames after the loop's end are faded out over its head with an equal-power
	/// crossfade, so playing it round flows from the last frame into the first as the recording did.
	/// </summary>
	public static float[] CrossfadeLoop(float[] section, int loopFrames, int fadeFrames, int channels)
	{
		if (channels <= 0 || loopFrames <= 0 || fadeFrames < 0 || fadeFrames > loopFrames ||
		    section.Length < (loopFrames + fadeFrames) * channels)
		{
			throw new ArgumentException("The section is too short for the loop and its crossfade.");
		}

		var samples = new float[loopFrames * channels];
		Array.Copy(section, samples, samples.Length);
		for (int i = 0; i < fadeFrames; i++)
		{
			float t = (i + 0.5f) / fadeFrames;
			float headGain = MathF.Sin(t * MathF.PI * 0.5f);
			float tailGain = MathF.Cos(t * MathF.PI * 0.5f);
			for (int c = 0; c < channels; c++)
			{
				int k = i * channels + c;
				samples[k] = samples[k] * headGain + section[(loopFrames + i) * channels + c] * tailGain;
			}
		}

		return samples;
	}
}
