using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// How bright each of the pickup aircraft's lamps is (0 to 1) for a viewer, after the manner of
/// EFT's airdrop transport and real practice: steady red and green navigation lights each lit from
/// dead ahead round to 110 degrees on its own side, a white tail light over the 140 degrees astern,
/// red rotating beacons, white double-flash strobes and landing lights that only show to someone the
/// aircraft is flying toward. Shared by FultonAircraftLights and the Blender preview
/// (extras/fulton-assets/preview_sequence.py mirrors it).
/// </summary>
public static class FultonLampPattern
{
	public const float BeaconPeriod = 1.1f;
	public const float StrobePeriod = 1.3f;
	/// <summary>The landing lights' beam: they start to show inside this cone (about 31 degrees) ...</summary>
	public const float LandingConeCos = 0.86f;
	/// <summary>... and are full on inside this one (about 10 degrees).</summary>
	public const float LandingFullCos = 0.985f;
	/// <summary>Seen from the side, ahead of the wing, a landing light is a dim glow of this much.</summary>
	public const float LandingSideGlow = 0.15f;

	/// <summary>A rotating beacon: a quick swell and fade, about a fifth of its period. <paramref name="phase"/> is in periods.</summary>
	public static float Beacon(float time, float phase)
	{
		float t = Repeat(time / BeaconPeriod + phase, 1f);
		float x = (t - 0.1f) / 0.07f;
		return MathF.Exp(-x * x);
	}

	/// <summary>A double flash (50 ms, a 110 ms gap, 50 ms) every period. <paramref name="phaseSeconds"/> offsets it.</summary>
	public static float Strobe(float time, float phaseSeconds)
	{
		float t = Repeat(time + phaseSeconds, StrobePeriod);
		return t < 0.05f || (t > 0.16f && t < 0.21f) ? 1f : 0f;
	}

	/// <summary>
	/// A wingtip navigation light: <paramref name="side"/> -1 is the left (red), +1 the right (green).
	/// <paramref name="toEyeLocal"/> is the unit direction from the aircraft to the viewer in its frame
	/// (+X right, +Z forward). Both show to someone dead ahead, fading out a few degrees across the
	/// centre line, as real fixtures overlap.
	/// </summary>
	public static float Navigation(Vector3 toEyeLocal, int side)
	{
		float sideways = side < 0 ? -toEyeLocal.X : toEyeLocal.X;
		if (sideways < -0.14f)
		{
			return 0f;
		}

		float angle = MathF.Atan2(sideways, toEyeLocal.Z) * 180f / MathF.PI;
		return SmoothStep(InverseLerp(118f, 104f, angle)) * SmoothStep(InverseLerp(-0.14f, 0f, sideways));
	}

	/// <summary>The white tail light, seen from astern.</summary>
	public static float Tail(Vector3 toEyeLocal) => SmoothStep(InverseLerp(-0.25f, -0.4f, toEyeLocal.Z));

	/// <summary>A landing light or the searchlight, switched on: full in its beam, a dim glow from ahead of abeam, dark from behind.</summary>
	public static float Landing(Vector3 toEyeLocal)
	{
		float beam = SmoothStep(InverseLerp(LandingConeCos, LandingFullCos, toEyeLocal.Z));
		float side = SmoothStep(InverseLerp(0f, 0.5f, toEyeLocal.Z));
		return MathF.Min(1f, LandingSideGlow * side + (1f - LandingSideGlow) * beam);
	}

	/// <summary>The balloon's night strobe: one bright 70 ms flash a second, as the Fulton kit's own light.</summary>
	public const float BalloonStrobePeriod = 1.0f;

	public static float BalloonStrobe(float time)
	{
		float t = Repeat(time, BalloonStrobePeriod);
		// A sharp flash with a short afterglow, so it reads at any frame rate.
		return t < 0.07f ? 1f : MathF.Max(0f, 1f - (t - 0.07f) / 0.08f) * 0.35f;
	}

	/// <summary>
	/// How dark it is for the pickup's own lights, 0 (day) to 1 (night), from the sun's height above
	/// the horizon in degrees: day above +6 degrees, full night below -6 degrees, dusk between.
	/// </summary>
	public static float Darkness(float sunAltitudeDegrees)
	{
		if (float.IsNaN(sunAltitudeDegrees))
		{
			return 0f;
		}

		return SmoothStep(InverseLerp(6f, -6f, sunAltitudeDegrees));
	}

	internal static float Repeat(float t, float length) => t - MathF.Floor(t / length) * length;

	internal static float InverseLerp(float a, float b, float v) => a == b ? 0f : Math.Clamp((v - a) / (b - a), 0f, 1f);

	internal static float SmoothStep(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}
}

/// <summary>
/// When the pickup aircraft's borrowed A-10 effects belong, on the sequence clock (seconds; zero is
/// the kit open on the ground, so an airdrop's run is before it): the flyby recordings are lined up
/// so their loudest moment falls on each pass over the player (the drop run's closest approach and
/// the catch), flare bursts follow the kit leaving the bay and the catch, and the landing lights are
/// on for the runs toward the player and off on the racetrack's way round.
/// </summary>
public sealed class FultonEffectSchedule
{
	/// <summary>The A-10 flyby recordings peak (the jet overhead) about this far in.</summary>
	public const float FlybyPeakSeconds = 14.4f;
	/// <summary>Flares just after the kit leaves the bay ...</summary>
	public const float DropFlareDelay = 0.9f;
	/// <summary>... and as the aircraft climbs away with the player.</summary>
	public const float CatchFlareDelay = 0.7f;
	/// <summary>The landing lights come on this long before the approach starts and go off this long after the catch ...</summary>
	public const float ApproachLightsLead = 4f;
	public const float LightsAfterCatch = 1f;
	/// <summary>... and on the drop run they stay on until just past the release.</summary>
	public const float LightsAfterRelease = 1.5f;

	private readonly float _approachLightsOn;
	private readonly float _approachLightsOff;
	private readonly float? _dropLightsOff;
	/// <summary>A go-around's pull-up: the landing lights stay on until it has passed over the balloon.</summary>
	private readonly float? _pullUpLightsOff;

	private FultonEffectSchedule(float[] passes, float[] flares, float approachLightsOn, float approachLightsOff, float? dropLightsOff,
		float? pullUpLightsOff = null)
	{
		PassTimes = passes;
		FlareTimes = flares;
		_approachLightsOn = approachLightsOn;
		_approachLightsOff = approachLightsOff;
		_dropLightsOff = dropLightsOff;
		_pullUpLightsOff = pullUpLightsOff;
	}

	/// <summary>Clock times of the passes over the player, in order.</summary>
	public IReadOnlyList<float> PassTimes { get; }

	/// <summary>Clock times of the flare bursts, in order.</summary>
	public IReadOnlyList<float> FlareTimes { get; }

	/// <summary>
	/// The schedule for a pickup whose catch is at <paramref name="catchTime"/> after an approach of
	/// <paramref name="approachSeconds"/>, with the airdrop run <paramref name="drop"/> (null without
	/// one). <paramref name="harnessHeight"/> is the player's harness above the brace point.
	/// </summary>
	public static FultonEffectSchedule Build(FultonDropPlan? drop, float catchTime, float approachSeconds, float harnessHeight)
	{
		var passes = new List<float>();
		var flares = new List<float>();
		float? dropLightsOff = null;
		if (drop != null)
		{
			float best = float.MaxValue;
			float bestTime = drop.ReleaseTime;
			var player = new Vector3(0f, harnessHeight, 0f);
			for (float t = 0f; t <= drop.ReleaseTime + 8f; t += 0.1f)
			{
				float d = Vector3.Distance(drop.SampleAircraft(t).CatchPoint, player);
				if (d < best)
				{
					best = d;
					bestTime = t;
				}
			}

			passes.Add(bestTime - drop.DeliverySeconds);
			flares.Add(drop.ReleaseTime - drop.DeliverySeconds + DropFlareDelay);
			dropLightsOff = drop.ReleaseTime - drop.DeliverySeconds + LightsAfterRelease;
		}

		passes.Add(catchTime);
		flares.Add(catchTime + CatchFlareDelay);
		return new FultonEffectSchedule(passes.ToArray(), flares.ToArray(), catchTime - approachSeconds - ApproachLightsLead,
			catchTime + LightsAfterCatch, dropLightsOff);
	}

	/// <summary>
	/// The schedule from a go-around on: the aircraft broke off at <paramref name="breakOffClock"/> and
	/// passes over the balloon <paramref name="balloonSeconds"/> later (a pass, with a flare burst as
	/// it pulls up), flies its racetrack with the landing lights off, and catches at
	/// <paramref name="newCatchClock"/> after an approach of <paramref name="approachSeconds"/>.
	/// </summary>
	public static FultonEffectSchedule ForGoAround(float breakOffClock, float balloonSeconds, float newCatchClock, float approachSeconds)
	{
		float overhead = breakOffClock + balloonSeconds;
		return new FultonEffectSchedule(new[] { overhead, newCatchClock }, new[] { overhead + PullUpFlareDelay, newCatchClock + CatchFlareDelay },
			newCatchClock - approachSeconds - ApproachLightsLead, newCatchClock + LightsAfterCatch, null, overhead + LightsAfterCatch);
	}

	/// <summary>Flares as the aircraft pulls up over the balloon on a go-around.</summary>
	public const float PullUpFlareDelay = 0.3f;

	/// <summary>When to start the flyby recording for pass <paramref name="index"/> so it peaks on the pass.</summary>
	public float FlybyStart(int index) => PassTimes[index] - FlybyPeakSeconds;

	/// <summary>Whether the landing lights are on at <paramref name="clock"/>.</summary>
	public bool LandingLightsOn(float clock) =>
		(clock >= _approachLightsOn && clock < _approachLightsOff) || (_dropLightsOff.HasValue && clock < _dropLightsOff.Value) ||
		(_pullUpLightsOff.HasValue && clock < _pullUpLightsOff.Value);
}
