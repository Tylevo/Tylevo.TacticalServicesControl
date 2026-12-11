using Cysharp.Threading.Tasks;
using SamSWAT.FireSupport.ArysReloaded.Utils;
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Borrows the TSC A-10's flyby recordings and infrared-countermeasure flares (its own bundle,
/// shipped with the plugin) for the Fulton pickup aircraft: the P2V-7 flew with two Westinghouse
/// J34 jet pods beside its radials, so a jet roar over the piston drone is in character. The bundle
/// is loaded (or found already loaded) in the background when a pickup launches; until then, or if
/// it is missing, the aircraft keeps the transport's engine loop and simply drops no flares. The
/// bundle is unloaded with the raid (FireSupportRuntime.Dispose), so everything is re-checked.
/// </summary>
internal static class FultonA10Assets
{
	private const string Bundle = "assets/content/vehicles/a10_warthog.bundle";
	/// <summary>The steady, still-distant roar before the pass, crossfaded into a seamless loop.</summary>
	private const float LoopStartSeconds = 4.6f;
	private const float LoopSeconds = 5f;
	private const float LoopCrossfadeSeconds = 1.2f;

	private static A10Behaviour s_prefab;
	private static AudioClip s_engineLoop;
	private static AudioClip s_loopSource;
	/// <summary>A recording the loop could not be cut from (not readable): not tried again every frame.</summary>
	private static AudioClip s_loopFailedFor;
	private static bool s_loading;
	private static bool s_failed;

	public static bool IsLoaded => s_prefab != null;

	public static AudioClip[] FlybyClips => s_prefab != null ? s_prefab.engineSounds : null;

	public static GameObject FlarePrefab => s_prefab != null ? s_prefab.FlareCountermeasurePrefab : null;

	/// <summary>Starts loading the A-10 bundle if it is not loaded yet. Never throws.</summary>
	public static void Preload()
	{
		if (s_prefab != null || s_loading)
		{
			return;
		}

		if (s_failed)
		{
			// A failed load is retried once per raid at most (the flag is cleared with the bundle).
			return;
		}

		s_loading = true;
		Load().Forget();
	}

	private static async UniTaskVoid Load()
	{
		try
		{
			GameObject asset = await AssetLoader.LoadAssetAsync(Bundle);
			s_prefab = asset != null ? asset.GetComponent<A10Behaviour>() : null;
			if (s_prefab == null)
			{
				s_failed = true;
				FireSupportPlugin.LogSource?.LogWarning("TSC Fulton: the A-10 bundle has no A10Behaviour; no jet sound or flares.");
				return;
			}

			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton: A-10 sounds ({s_prefab.engineSounds?.Length ?? 0} flyby clips) and flares ({(FlarePrefab != null ? "yes" : "no")}) ready.");
		}
		catch (Exception ex)
		{
			s_failed = true;
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton: the A-10 bundle could not be loaded; no jet sound or flares. {ex.Message}");
		}
		finally
		{
			s_loading = false;
		}
	}

	/// <summary>Raid teardown: the bundle goes with the raid, so forget what was borrowed from it.</summary>
	public static void Reset()
	{
		if (s_engineLoop != null)
		{
			Object.Destroy(s_engineLoop);
		}

		s_engineLoop = null;
		s_loopSource = null;
		s_loopFailedFor = null;
		s_prefab = null;
		s_failed = false;
	}

	/// <summary>One flyby recording, picked by <paramref name="seed"/>.</summary>
	public static AudioClip PickFlyby(int seed)
	{
		AudioClip[] clips = FlybyClips;
		if (clips == null || clips.Length == 0)
		{
			return null;
		}

		AudioClip clip = clips[Math.Abs(seed) % clips.Length];
		return clip != null ? clip : Array.Find(clips, c => c != null);
	}

	/// <summary>
	/// A seamless loop of the A-10's steady roar (cut from a flyby recording before the pass and
	/// crossfaded end into start), or null when the recordings are not available or not readable.
	/// </summary>
	public static AudioClip EngineLoop()
	{
		AudioClip source = PickFlyby(0);
		if (source == null)
		{
			return null;
		}

		if (s_engineLoop != null && s_loopSource == source)
		{
			return s_engineLoop;
		}

		if (s_loopFailedFor == source)
		{
			return null;
		}

		try
		{
			int channels = source.channels;
			int rate = source.frequency;
			int loop = Mathf.RoundToInt(LoopSeconds * rate);
			int fade = Mathf.RoundToInt(LoopCrossfadeSeconds * rate);
			int start = Mathf.RoundToInt(LoopStartSeconds * rate);
			if (channels <= 0 || rate <= 0 || start + loop + fade > source.samples)
			{
				s_loopFailedFor = source;
				return null;
			}

			var section = new float[(loop + fade) * channels];
			if (!source.GetData(section, start))
			{
				s_loopFailedFor = source;
				return null;
			}

			float[] samples = FultonAudioMath.CrossfadeLoop(section, loop, fade, channels);
			AudioClip clip = AudioClip.Create("TSC Fulton jet roar loop", loop, channels, rate, false);
			clip.SetData(samples, 0);
			if (s_engineLoop != null)
			{
				Object.Destroy(s_engineLoop);
			}

			s_engineLoop = clip;
			s_loopSource = source;
			return clip;
		}
		catch (Exception ex)
		{
			s_loopFailedFor = source;
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton: could not cut the jet roar loop. {ex.Message}");
			return null;
		}
	}
}
