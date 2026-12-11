using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Sample maths for the hoist sounds, free of Unity so it can be tested. No recording ships with
/// the plugin: the winch motor is a seamless loop made from whole-hertz tones and cross-faded
/// noise, the clip-on is the carabiner click from the Fulton work, and the stop is a short knock
/// of the hook against the boom. Mono, deterministic (the same every pickup).
/// </summary>
public static class HoistAudioMath
{
	public const int SampleRate = 48000;

	/// <summary>One second: every tone below is a whole number of hertz, so the loop has no seam.</summary>
	public const float MotorLoopSeconds = 1f;

	public const float MotorPeak = 0.6f;
	public const float ClickSeconds = 0.32f;
	public const float ClickPeak = 0.8f;
	public const float StopSeconds = 0.35f;
	public const float StopPeak = 0.7f;

	/// <summary>The noise part is made this much longer and its tail cross-faded into its head.</summary>
	private const float NoiseCrossFadeSeconds = 0.2f;

	/// <summary>
	/// The hoist's electric motor and gearbox: a mains-like hum (100 Hz and three harmonics), a gear
	/// whine at 1240 Hz with a slow 6 Hz wobble and its octave, a 12 Hz chug, and band-limited noise
	/// for the brushes and the cable on the drum. Loops without a click.
	/// </summary>
	public static float[] MotorLoopSamples()
	{
		int n = (int)(MotorLoopSeconds * SampleRate);
		int fade = (int)(NoiseCrossFadeSeconds * SampleRate);
		float[] noise = BandNoise(n + fade, 3301u, 380f, 2600f);
		var samples = new float[n];
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float hum = 0.34f * Sin(100f, t) + 0.22f * Sin(200f, t) + 0.12f * Sin(300f, t) + 0.06f * Sin(400f, t);
			// The wobble's phase term returns to zero after a whole second, so the whine loops too.
			float wobble = 8f / 6f * MathF.Sin(2f * MathF.PI * 6f * t);
			float whine = 0.12f * MathF.Sin(2f * MathF.PI * 1240f * t + wobble) +
			              0.05f * MathF.Sin(2f * MathF.PI * 2480f * t + 2f * wobble);
			float chug = 1f + 0.08f * Sin(12f, t);
			// The noise's last part fades into its first, so the loop's ends meet.
			float n0 = noise[i];
			if (i < fade)
			{
				float w = i / (float)fade;
				n0 = noise[i] * w + noise[n + i] * (1f - w);
			}

			samples[i] = (hum + whine + 0.16f * n0) * chug;
		}

		Normalise(samples, MotorPeak);
		return samples;
	}

	/// <summary>
	/// A locking carabiner snapping shut on a steel ring (the Fulton carabiner): the gate's click, the
	/// ringing of a small steel part, the softer tick of the gate seating 55 ms later and a dull knock
	/// against the webbing.
	/// </summary>
	public static float[] ClickSamples()
	{
		int n = (int)(ClickSeconds * SampleRate);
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
			float t = i / (float)SampleRate;
			float v = 0f;
			foreach ((float f, float a, float d) in partials)
			{
				v += a * MathF.Exp(-t / d) * MathF.Sin(2f * MathF.PI * f * t + f * 0.001f);
			}

			float burst = MathF.Exp(-t / 0.0012f) * Noise();
			float highPassed = burst - previous * 0.85f;
			previous = burst;
			v += 0.9f * highPassed;
			float t2 = t - 0.055f;
			if (t2 > 0f)
			{
				v += 0.6f * MathF.Exp(-t2 / 0.0012f) * Noise();
				v += 0.18f * MathF.Exp(-t2 / 0.03f) * MathF.Sin(2f * MathF.PI * 3410f * t2);
			}

			v += 0.3f * MathF.Exp(-t / 0.018f) * MathF.Sin(2f * MathF.PI * 190f * t) * MathF.Min(1f, t / 0.002f);
			samples[i] = v;
		}

		Normalise(samples, ClickPeak);
		return samples;
	}

	/// <summary>
	/// The hook coming up against the boom's stop: a low knock (85 Hz falling to 60 Hz), a metal
	/// clank on top and a short scrape of noise.
	/// </summary>
	public static float[] StopSamples()
	{
		int n = (int)(StopSeconds * SampleRate);
		var samples = new float[n];
		uint state = 7717u;
		float Noise()
		{
			state = state * 1664525u + 1013904223u;
			return ((state >> 8) & 0xFFFF) / 32768f - 1f;
		}

		float phase = 0f;
		for (int i = 0; i < n; i++)
		{
			float t = i / (float)SampleRate;
			float frequency = 60f + 25f * MathF.Exp(-t / 0.05f);
			phase += 2f * MathF.PI * frequency / SampleRate;
			float knock = MathF.Exp(-t / 0.09f) * MathF.Sin(phase) * MathF.Min(1f, t / 0.003f);
			float clank = 0.35f * MathF.Exp(-t / 0.04f) * (MathF.Sin(2f * MathF.PI * 1730f * t) + 0.6f * MathF.Sin(2f * MathF.PI * 2610f * t));
			float scrape = 0.25f * MathF.Exp(-t / 0.015f) * Noise();
			samples[i] = knock + clank + scrape;
		}

		Normalise(samples, StopPeak);
		return samples;
	}

	private static float Sin(float hertz, float t)
	{
		return MathF.Sin(2f * MathF.PI * hertz * t);
	}

	/// <summary>Deterministic white noise through a simple band-pass (one-pole high-pass then low-pass).</summary>
	private static float[] BandNoise(int count, uint seed, float lowHertz, float highHertz)
	{
		var result = new float[count];
		uint state = seed;
		float hp = MathF.Exp(-2f * MathF.PI * lowHertz / SampleRate);
		float lp = 1f - MathF.Exp(-2f * MathF.PI * highHertz / SampleRate);
		float highPassed = 0f, previous = 0f, low = 0f;
		for (int i = 0; i < count; i++)
		{
			state = state * 1664525u + 1013904223u;
			float white = ((state >> 8) & 0xFFFF) / 32768f - 1f;
			highPassed = hp * (highPassed + white - previous);
			previous = white;
			low += (highPassed - low) * lp;
			result[i] = low;
		}

		Normalise(result, 1f);
		return result;
	}

	private static void Normalise(float[] samples, float peak)
	{
		float max = 0f;
		foreach (float sample in samples)
		{
			max = MathF.Max(max, MathF.Abs(sample));
		}

		if (max <= 0f)
		{
			return;
		}

		float scale = peak / max;
		for (int i = 0; i < samples.Length; i++)
		{
			samples[i] *= scale;
		}
	}
}
