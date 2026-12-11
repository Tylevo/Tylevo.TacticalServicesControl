using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The go-around when the player is not braced in time: instead of catching the line, the pickup
/// aircraft pulls up over the balloon, flies a racetrack (the airdrop's pattern) back onto the
/// approach line and comes in again for one more try. Times are seconds since the break-off;
/// positions are in the site frame (brace point at the origin, +Z the catch heading).
/// </summary>
public sealed class FultonGoAroundPlan
{
	private readonly FultonFlightPath _path;

	internal FultonGoAroundPlan(FultonTuning tuning, int turnSide, float breakOffSecondsBeforeCatch, float balloonSeconds,
		float passHeight, float balloonTop, float turnRadius, FultonFlightPath path)
	{
		Tuning = tuning;
		TurnSide = turnSide;
		BreakOffSecondsBeforeCatch = breakOffSecondsBeforeCatch;
		BalloonSeconds = balloonSeconds;
		PassHeight = passHeight;
		BalloonTop = balloonTop;
		TurnRadius = turnRadius;
		_path = path;
	}

	public FultonTuning Tuning { get; }
	/// <summary>+1: the racetrack turns right (to the site's +X); -1 mirrored.</summary>
	public int TurnSide { get; }
	/// <summary>How long before the planned catch the aircraft broke off its approach.</summary>
	public float BreakOffSecondsBeforeCatch { get; }
	/// <summary>Seconds from the break-off until the aircraft passes over the balloon.</summary>
	public float BalloonSeconds { get; }
	/// <summary>Height of the yoke lock as it passes over the balloon.</summary>
	public float PassHeight { get; }
	/// <summary>Top of the balloon's envelope it climbs over.</summary>
	public float BalloonTop { get; }
	public float TurnRadius { get; }
	/// <summary>Seconds from the break-off until the aircraft is back at the start of the approach.</summary>
	public float JoinTime => _path.Duration;
	/// <summary>Seconds from the break-off to the new catch.</summary>
	public float SecondsToNewCatch => JoinTime + Tuning.AircraftApproachSeconds;
	/// <summary>How much later the new catch is than the one that was missed.</summary>
	public float AddedSeconds => SecondsToNewCatch - BreakOffSecondsBeforeCatch;
	public float MaxBankDegrees => _path.MaxBankDegrees;
	public float PathLength => _path.Length;

	public FultonDropAircraftPose Sample(float secondsSinceBreakOff) => _path.Sample(secondsSinceBreakOff);

	/// <summary>Poses every <paramref name="seconds"/> from the break-off to the join, for clearance checks.</summary>
	public IReadOnlyList<FultonDropAircraftPose> Track(float seconds) => _path.Track(seconds);
}

public static class FultonGoAroundPlanner
{
	/// <summary>The yoke lock passes at least this far above the top of the balloon.</summary>
	public const float ClearAboveBalloon = 14f;
	/// <summary>Straight on past the balloon this long before rolling into the turn.</summary>
	public const float PastBalloonSeconds = 2f;
	/// <summary>The go-around is decided at least this long before the catch, so the pull-up stays gentle.</summary>
	public const float MinBreakOffSeconds = 3f;
	/// <summary>Steepest climb planned for the pull-up.</summary>
	public const float MaxPullUpDegrees = 16f;
	/// <summary>How far the balloon's crown is above its middle, the point on its station (FultonBalloonProp.CrownAbove).</summary>
	public const float BalloonRadius = 1.4f;

	/// <summary>
	/// Plans the go-around for the approach of <paramref name="plan"/>, breaking off
	/// <paramref name="breakOffSecondsBeforeCatch"/> before the catch with the balloon
	/// <paramref name="balloonAboveCatch"/> metres up the line from the catch point, turning to
	/// <paramref name="turnSide"/>. Fails when the pull-up would be too steep.
	/// </summary>
	public static bool TryPlan(FultonFlightPlan plan, float breakOffSecondsBeforeCatch, float balloonAboveCatch, int turnSide,
		out FultonGoAroundPlan? goAround, out string reason)
	{
		goAround = null;
		FultonTuning tuning = plan.Tuning;
		int side = turnSide >= 0 ? 1 : -1;
		float v = tuning.AircraftSpeedMetersPerSecond;
		float b = Math.Max(0f, breakOffSecondsBeforeCatch);
		Vector3 start = plan.GetApproachPoint(b);
		Vector3 balloon = plan.PointAboveCatch(balloonAboveCatch);
		float balloonTop = balloon.Y + BalloonRadius;
		float passHeight = balloonTop + ClearAboveBalloon;
		float toBalloon = balloon.Z - start.Z;
		if (toBalloon <= 1f)
		{
			reason = "already past the balloon";
			return false;
		}

		// A smoothstep climb is steepest at its middle, at 1.5 times its mean slope.
		float climb = passHeight - plan.CatchHeight;
		float steepest = MathF.Atan(1.5f * climb / toBalloon) * (180f / MathF.PI);
		if (steepest > MaxPullUpDegrees)
		{
			reason = $"pull-up of {steepest:0} degrees over {toBalloon:0} m";
			return false;
		}

		float runLength = toBalloon + v * PastBalloonSeconds;
		float turnSpeed = FultonDropPlanner.TurnSpeed(v);
		float radius = FultonDropPlanner.TurnRadius(turnSpeed);
		float approachStartZ = plan.GetApproachPoint(tuning.AircraftApproachSeconds).Z;
		float catchHeight = plan.CatchHeight;
		FultonFlightPath path = FultonDropPlanner.BuildRacetrack(side, new Vector2(0f, start.Z), runLength, radius, radius,
			v * FultonDropPlanner.FinalMinSeconds, approachStartZ, v, turnSpeed, v, runLength,
			(layout, s) =>
			{
				if (s <= toBalloon)
				{
					return Lerp(catchHeight, passHeight, FultonDropPlan.Smooth(s / toBalloon));
				}

				if (s <= layout.Run.End)
				{
					return passHeight;
				}

				// Down again through the turns, level at the catch height for the final.
				return Lerp(passHeight, catchHeight,
					FultonDropPlan.Smooth((s - layout.Run.End) / Math.Max(1f, layout.Turn2.End - layout.Run.End)));
			},
			out float backLength);
		if (backLength < 0f)
		{
			reason = "the return leg would be negative";
			return false;
		}

		goAround = new FultonGoAroundPlan(tuning, side, b, toBalloon / v, passHeight, balloonTop, radius, path);
		reason = string.Empty;
		return true;
	}

	private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
