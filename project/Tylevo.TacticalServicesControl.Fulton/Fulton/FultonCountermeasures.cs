using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Infrared-countermeasure flare bursts from the pickup aircraft, using the TSC A-10's flare effect
/// unchanged: the same effect object, carried behind the tail the way A10Behaviour does it, emitting
/// for a short burst (about a dozen flares from four dispensers). The effect is timed by its own
/// particle lifetime (90 to 110 s): each flare burns for a second or two as it drops away, its
/// smoke trail hangs in the sky and fades over the next minute or so, and the effect is removed
/// only once all of that is spent, also when the aircraft goes first.
/// </summary>
internal sealed class FultonCountermeasures
{
	private sealed class Burst
	{
		public GameObject Effect;
		public ParticleSystem[] Systems;
		public float StopAt;
		public float RemoveAt;
		public bool Stopped;
	}

	/// <summary>Seconds a burst emits (four dispensers at two flares a second: about a dozen flares).</summary>
	public const float BurstSeconds = 1.6f;
	/// <summary>
	/// The A-10 effect's longest particle life: its over-lifetime curves (the flare's glow, the
	/// trail's fade) are fractions of it, so it is left as authored and outlived.
	/// </summary>
	private const float EffectLifeSeconds = 112f;
	/// <summary>Behind the yoke lock to the tail cone, along the fuselage (the A-10 uses 6.5 m from its centre).</summary>
	private readonly float _tailBehind;

	private readonly List<Burst> _bursts = new();

	public FultonCountermeasures(float tailBehindCatchPoint)
	{
		_tailBehind = Mathf.Max(6.5f, tailBehindCatchPoint);
	}

	/// <summary>Starts a burst behind <paramref name="aircraft"/>. False when the A-10 effect is not available.</summary>
	public bool Pop(Transform aircraft, Vector3 catchPoint)
	{
		GameObject prefab = FultonA10Assets.FlarePrefab;
		if (prefab == null || aircraft == null)
		{
			return false;
		}

		GameObject effect = Object.Instantiate(prefab, null);
		effect.name = "TSC Fulton flares";
		var burst = new Burst
		{
			Effect = effect,
			Systems = effect.GetComponentsInChildren<ParticleSystem>(true),
			StopAt = Time.time + BurstSeconds,
			RemoveAt = Time.time + BurstSeconds + EffectLifeSeconds
		};
		Follow(burst, aircraft, catchPoint);
		effect.SetActive(true);
		foreach (ParticleSystem system in burst.Systems)
		{
			system.Clear(false);
			system.Play(false);
		}

		_bursts.Add(burst);
		return true;
	}

	/// <summary>Keeps emitting bursts behind the aircraft until they stop; removes spent effects.</summary>
	public void Tick(Transform aircraft, Vector3 catchPoint)
	{
		for (int i = _bursts.Count - 1; i >= 0; i--)
		{
			Burst burst = _bursts[i];
			if (burst.Effect == null || Time.time >= burst.RemoveAt)
			{
				if (burst.Effect != null)
				{
					Object.Destroy(burst.Effect);
				}

				_bursts.RemoveAt(i);
				continue;
			}

			if (burst.Stopped)
			{
				continue;
			}

			if (Time.time >= burst.StopAt)
			{
				foreach (ParticleSystem system in burst.Systems)
				{
					if (system != null)
					{
						system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
					}
				}

				burst.Stopped = true;
				continue;
			}

			Follow(burst, aircraft, catchPoint);
		}
	}

	private void Follow(Burst burst, Transform aircraft, Vector3 catchPoint)
	{
		if (aircraft == null || burst.Effect == null)
		{
			return;
		}

		// As A10Behaviour: behind the airframe, pointing down, turned with its heading.
		Vector3 forward = aircraft.forward;
		burst.Effect.transform.position = catchPoint - forward * _tailBehind;
		burst.Effect.transform.eulerAngles = new Vector3(90f, aircraft.eulerAngles.y, 0f);
	}

	/// <summary>
	/// The aircraft is going: bursts stop emitting where they are and are removed once their flares
	/// and trails are spent, instead of vanishing from the sky with the aircraft.
	/// </summary>
	public void Dispose()
	{
		foreach (Burst burst in _bursts)
		{
			if (burst.Effect == null)
			{
				continue;
			}

			foreach (ParticleSystem system in burst.Systems)
			{
				if (system != null)
				{
					system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
				}
			}

			Object.Destroy(burst.Effect, Mathf.Max(0f, burst.RemoveAt - Time.time));
		}

		_bursts.Clear();
	}
}
