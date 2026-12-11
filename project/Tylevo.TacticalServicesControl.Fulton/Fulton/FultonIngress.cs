using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// How the pickup aircraft arrives, borrowed from TSC's A-10 strike, which appears far out and
/// high and flies straight in: the aircraft shows up well out along its run and above it, then
/// descends and slows onto the run (the pickup approach, or the airdrop run), arriving level, on
/// heading and at the run's speed exactly where the run begins. It is never conjured close by at
/// low level. Times are seconds from the moment the aircraft appears; positions are in the
/// pickup's site frame (brace point at the origin, +Y up, +Z the catch heading).
/// </summary>
public sealed class FultonIngress
{
	/// <summary>Longest arrival leg. The pickup approach gets at most the kit and balloon time (9 s by default).</summary>
	public const float MaxSeconds = 9f;
	/// <summary>Shorter than this and the aircraft simply appears on its run, as before.</summary>
	public const float MinSeconds = 2f;
	/// <summary>Speed it slows from as it descends (about 235 km/h); never slower than the run.</summary>
	public const float StartSpeed = 65f;
	/// <summary>How far above the run the aircraft appears.</summary>
	public const float HeightAboveRun = 60f;
	/// <summary>Steepest point of the descent (mid-leg); a short leg starts lower to stay under it.</summary>
	public const float MaxDescentDegrees = 10f;

	private FultonIngress(Vector3 entry, float headingDegrees, float entrySpeed, float startSpeed, float seconds, float distance,
		float height)
	{
		Entry = entry;
		HeadingDegrees = headingDegrees;
		EntrySpeed = entrySpeed;
		StartSpeedOfLeg = startSpeed;
		Seconds = seconds;
		Distance = distance;
		Height = height;
	}

	/// <summary>Where the run begins (the end of the arrival).</summary>
	public Vector3 Entry { get; }
	/// <summary>Yaw from site +Z toward site +X, the run's heading.</summary>
	public float HeadingDegrees { get; }
	public float EntrySpeed { get; }
	public float StartSpeedOfLeg { get; }
	public float Seconds { get; }
	/// <summary>Ground distance flown on the arrival.</summary>
	public float Distance { get; }
	/// <summary>Height above the run's entry at which the aircraft appears.</summary>
	public float Height { get; }

	public Vector3 Start => Sample(0f, out _);

	/// <summary>
	/// The arrival onto a run that starts at <paramref name="entry"/>, or null when there is less than
	/// <see cref="MinSeconds"/> for it.
	/// </summary>
	public static FultonIngress? Plan(Vector3 entry, float headingDegrees, float entrySpeed, float availableSeconds)
	{
		if (float.IsNaN(availableSeconds) || availableSeconds < MinSeconds || entrySpeed <= 0f)
		{
			return null;
		}

		float seconds = Math.Min(MaxSeconds, availableSeconds);
		float startSpeed = Math.Max(StartSpeed, entrySpeed);
		// The speed eases from startSpeed to entrySpeed (smoothstep), so the mean is their midpoint.
		float distance = seconds * 0.5f * (startSpeed + entrySpeed);
		// A smoothstep descent is steepest at mid-leg, at 1.5 times its mean slope.
		float maxHeight = distance * MathF.Tan(MaxDescentDegrees * MathF.PI / 180f) / 1.5f;
		float height = Math.Min(HeightAboveRun, maxHeight);
		return new FultonIngress(entry, headingDegrees, entrySpeed, startSpeed, seconds, distance, height);
	}

	/// <summary>Catch-point position <paramref name="time"/> seconds after the aircraft appears, and its velocity.</summary>
	public Vector3 Sample(float time, out Vector3 velocity)
	{
		float t = Math.Clamp(time, 0f, Seconds);
		float u = t / Seconds;
		float speed = StartSpeedOfLeg + (EntrySpeed - StartSpeedOfLeg) * Smooth(u);
		// Integral of the eased speed: startSpeed * t + (entry - start) * T * (u^3 - u^4 / 2).
		float flown = StartSpeedOfLeg * t + (EntrySpeed - StartSpeedOfLeg) * Seconds * (u * u * u - 0.5f * u * u * u * u);
		float share = Math.Clamp(flown / Distance, 0f, 1f);
		float heading = HeadingDegrees * MathF.PI / 180f;
		var direction = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
		Vector2 ground = new Vector2(Entry.X, Entry.Z) - direction * (Distance - flown);
		float y = Entry.Y + Height * (1f - Smooth(share));
		float slope = -Height * 6f * share * (1f - share) / Distance;
		velocity = new Vector3(direction.X * speed, slope * speed, direction.Y * speed);
		return new Vector3(ground.X, y, ground.Y);
	}

	/// <summary>Nose-down pitch at <paramref name="time"/>, in degrees (positive descending).</summary>
	public float DescentDegrees(float time)
	{
		Sample(time, out Vector3 v);
		return MathF.Atan2(-v.Y, MathF.Sqrt(v.X * v.X + v.Z * v.Z)) * (180f / MathF.PI);
	}

	/// <summary>Positions every <paramref name="seconds"/> from appearing to the run, for clearance checks.</summary>
	public IReadOnlyList<Vector3> Track(float seconds)
	{
		var points = new List<Vector3>();
		for (float t = 0f; t < Seconds; t += seconds)
		{
			points.Add(Sample(t, out _));
		}

		points.Add(Sample(Seconds, out _));
		return points;
	}

	private static float Smooth(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}
}
