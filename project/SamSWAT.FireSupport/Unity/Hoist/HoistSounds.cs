using Comfort.Common;
using EFT;
using System;
using UnityEngine;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The hoist's sounds, made at runtime from <see cref="HoistAudioMath"/> (no recording ships with
/// the plugin): the winch motor loop, the clip-on click and the stop at the boom. Each is made
/// into a clip once. Playing them is cosmetic and never throws.
/// </summary>
internal static class HoistSounds
{
	private static AudioClip? s_motor;
	private static AudioClip? s_click;
	private static AudioClip? s_stop;

	// Unity's null checks: EFT unloads unused assets between raids, which destroys a clip kept only here.
	public static AudioClip Motor() => s_motor != null ? s_motor : s_motor = Make("TSC hoist motor", HoistAudioMath.MotorLoopSamples());

	public static AudioClip Click() => s_click != null ? s_click : s_click = Make("TSC hoist click", HoistAudioMath.ClickSamples());

	public static AudioClip Stop() => s_stop != null ? s_stop : s_stop = Make("TSC hoist stop", HoistAudioMath.StopSamples());

	private static AudioClip Make(string name, float[] samples)
	{
		AudioClip clip = AudioClip.Create(name, samples.Length, 1, HoistAudioMath.SampleRate, false);
		clip.SetData(samples, 0);
		return clip;
	}

	/// <summary>A looping source on <paramref name="host"/> for the winch motor, not yet playing.</summary>
	public static AudioSource? CreateMotor(GameObject? host)
	{
		AudioSource? source = CreateSource(host, 0.55f, 4f, 70f);
		if (source == null)
		{
			return null;
		}

		try
		{
			source.clip = Motor();
			source.loop = true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist motor sound unavailable: {ex.Message}");
		}

		return source;
	}

	/// <summary>Plays <paramref name="clip"/> once from a new source on <paramref name="host"/>.</summary>
	public static void PlayOnce(GameObject? host, Func<AudioClip> clip, float volume, float minDistance, float maxDistance)
	{
		AudioSource? source = CreateSource(host, volume, minDistance, maxDistance);
		if (source == null)
		{
			return;
		}

		try
		{
			source.loop = false;
			source.PlayOneShot(clip(), volume);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist sound could not play: {ex.Message}");
		}
	}

	private static AudioSource? CreateSource(GameObject? host, float volume, float minDistance, float maxDistance)
	{
		if (host == null)
		{
			return null;
		}

		try
		{
			AudioSource source = host.AddComponent<AudioSource>();
			source.playOnAwake = false;
			source.spatialBlend = 1f;
			source.rolloffMode = AudioRolloffMode.Logarithmic;
			source.minDistance = minDistance;
			source.maxDistance = maxDistance;
			source.dopplerLevel = 0f;
			source.volume = volume;
			if (Singleton<BetterAudio>.Instantiated && Singleton<BetterAudio>.Instance != null)
			{
				source.outputAudioMixerGroup = Singleton<BetterAudio>.Instance.EnvTechnicalSoundsGroup;
			}

			return source;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist sound source unavailable: {ex.Message}");
			return null;
		}
	}
}
