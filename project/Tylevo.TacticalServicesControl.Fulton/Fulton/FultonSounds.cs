using Comfort.Common;
using EFT;
using System;
using UnityEngine;
using Object = UnityEngine.Object;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Small Fulton sounds synthesised at runtime (no recording ships with the plugin, see
/// <see cref="FultonAudioMath"/>): the carabiner's snap into the chest ring, the helium hiss while
/// the balloon fills, the line's snatch at the catch, and the suit-up's buckle clicks, cinch and
/// rustle. Each is made into a clip once and released with the raid. Playing them is cosmetic and never throws.
/// </summary>
internal static class FultonSounds
{
	private static AudioClip? s_click;
	private static AudioClip? s_hiss;
	private static AudioClip? s_launch;
	private static AudioClip? s_snatch;
	private static AudioClip? s_wind;
	private static AudioClip? s_squelch;
	private static AudioClip? s_buckle;
	private static AudioClip? s_cinch;
	private static AudioClip? s_rustle;

	public static AudioClip CarabinerClick() => s_click ??= Make("TSC Fulton carabiner", FultonAudioMath.CarabinerSamples());

	/// <summary>The suit-up: a side buckle clicking shut, the webbing cinched, the harness rustling.</summary>
	public static AudioClip BuckleClick() => s_buckle ??= Make("TSC Fulton buckle", FultonAudioMath.BuckleSamples());

	public static AudioClip Cinch() => s_cinch ??= Make("TSC Fulton cinch", FultonAudioMath.CinchSamples());

	public static AudioClip Rustle() => s_rustle ??= Make("TSC Fulton rustle", FultonAudioMath.RustleSamples());

	public static AudioClip HeliumHiss() => s_hiss ??= Make("TSC Fulton helium hiss", FultonAudioMath.HeliumHissSamples());

	public static AudioClip Launch() => s_launch ??= Make("TSC Fulton launch", FultonAudioMath.LaunchSamples());

	public static AudioClip Snatch() => s_snatch ??= Make("TSC Fulton line snatch", FultonAudioMath.SnatchSamples());

	public static AudioClip WindRoar() => s_wind ??= Make("TSC Fulton wind roar", FultonAudioMath.WindRoarLoopSamples());

	public static AudioClip RadioSquelch() => s_squelch ??= Make("TSC Fulton radio squelch", FultonAudioMath.RadioSquelchSamples());

	private static AudioClip Make(string name, float[] samples)
	{
		AudioClip clip = AudioClip.Create(name, samples.Length, 1, FultonAudioMath.SampleRate, false);
		clip.SetData(samples, 0);
		return clip;
	}

	/// <summary>
	/// Plays <paramref name="clip"/> from a new source on <paramref name="host"/> (removed with it), in
	/// EFT's technical-sounds mix. Returns the source, or null when it could not play.
	/// </summary>
	public static AudioSource? Play(GameObject? host, Func<AudioClip> clip, float volume, float minDistance, float maxDistance,
		float spatialBlend = 1f)
	{
		if (host == null)
		{
			return null;
		}

		try
		{
			AudioSource source = host.AddComponent<AudioSource>();
			source.playOnAwake = false;
			source.loop = false;
			source.spatialBlend = spatialBlend;
			source.rolloffMode = AudioRolloffMode.Logarithmic;
			source.minDistance = minDistance;
			source.maxDistance = maxDistance;
			source.dopplerLevel = 0f;
			source.volume = volume;
			BetterAudio betterAudio = Singleton<BetterAudio>.Instance;
			if (betterAudio != null)
			{
				source.outputAudioMixerGroup = betterAudio.EnvTechnicalSoundsGroup;
			}

			source.clip = clip();
			source.Play();
			return source;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton sound: {ex.Message}");
			return null;
		}
	}

	public static void Release()
	{
		foreach (AudioClip? clip in new[] { s_click, s_hiss, s_launch, s_snatch, s_wind, s_squelch, s_buckle, s_cinch, s_rustle })
		{
			if (clip != null)
			{
				Object.Destroy(clip);
			}
		}

		s_click = null;
		s_hiss = null;
		s_launch = null;
		s_snatch = null;
		s_wind = null;
		s_squelch = null;
		s_buckle = null;
		s_cinch = null;
		s_rustle = null;
	}
}
