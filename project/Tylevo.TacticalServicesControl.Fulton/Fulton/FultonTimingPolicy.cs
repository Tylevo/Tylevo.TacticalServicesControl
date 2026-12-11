using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Dependency-free Fulton timing and geometry values. The same snapshot drives
/// site validation, the flight plan, the runtime sequence, and the regression
/// tests, so a configured value can never differ between planning and flight.
/// </summary>
public readonly struct FultonTuning
{
	public FultonTuning(
		float kitDeploySeconds,
		float balloonRiseSeconds,
		float aircraftApproachSeconds,
		float braceLeadSeconds,
		float lineLengthMeters,
		float aircraftSpeedMetersPerSecond,
		float climbRateMetersPerSecond,
		float maxLiftAcceleration,
		float slackRatio,
		float towSeconds,
		float attachRadiusMeters,
		float reelInMetersPerSecond)
	{
		KitDeploySeconds = kitDeploySeconds;
		BalloonRiseSeconds = balloonRiseSeconds;
		AircraftApproachSeconds = aircraftApproachSeconds;
		BraceLeadSeconds = braceLeadSeconds;
		LineLengthMeters = lineLengthMeters;
		AircraftSpeedMetersPerSecond = aircraftSpeedMetersPerSecond;
		ClimbRateMetersPerSecond = climbRateMetersPerSecond;
		MaxLiftAcceleration = maxLiftAcceleration;
		SlackRatio = slackRatio;
		TowSeconds = towSeconds;
		AttachRadiusMeters = attachRadiusMeters;
		ReelInMetersPerSecond = reelInMetersPerSecond;
	}

	/// <summary>Seconds the kit takes to open and start inflating.</summary>
	public float KitDeploySeconds { get; }
	/// <summary>Seconds the balloon takes to raise the line to full length.</summary>
	public float BalloonRiseSeconds { get; }
	/// <summary>Seconds from a fully raised line to the aircraft catch.</summary>
	public float AircraftApproachSeconds { get; }
	/// <summary>Seconds before the catch at which control is taken and the player braces.</summary>
	public float BraceLeadSeconds { get; }
	/// <summary>Harness-to-catch-point line length.</summary>
	public float LineLengthMeters { get; }
	public float AircraftSpeedMetersPerSecond { get; }
	/// <summary>Climb rate the aircraft reaches after the catch.</summary>
	public float ClimbRateMetersPerSecond { get; }
	/// <summary>Upper bound of the line acceleration felt by the player (m/s^2).</summary>
	public float MaxLiftAcceleration { get; }
	/// <summary>Line rest length divided by the straight catch distance; above 1 shows slack.</summary>
	public float SlackRatio { get; }
	/// <summary>Seconds of tow after the catch before the extraction is completed.</summary>
	public float TowSeconds { get; }
	/// <summary>Maximum distance from the kit at which the harness can still be braced.</summary>
	public float AttachRadiusMeters { get; }
	/// <summary>Winch rate applied to the line during the tow.</summary>
	public float ReelInMetersPerSecond { get; }

	public float PreCatchSeconds =>
		KitDeploySeconds + BalloonRiseSeconds + AircraftApproachSeconds;
}

public static class FultonTimingPolicy
{
	public const float MinKitDeploySeconds = 1f;
	public const float MaxKitDeploySeconds = 10f;
	public const float MinBalloonRiseSeconds = 2f;
	public const float MaxBalloonRiseSeconds = 30f;
	public const float MinAircraftApproachSeconds = 4f;
	public const float MaxAircraftApproachSeconds = 60f;
	public const float MinBraceLeadSeconds = 1.5f;
	public const float MaxBraceLeadSeconds = 6f;
	public const float MinLineLengthMeters = 50f;
	public const float MaxLineLengthMeters = 150f;
	public const float MinAircraftSpeed = 35f;
	public const float MaxAircraftSpeed = 70f;
	public const float MinClimbRate = 4f;
	public const float MaxClimbRate = 25f;
	/// <summary>The line must out-pull gravity with margin or the player is never lifted.</summary>
	public const float MinLiftAcceleration = 20f;
	public const float MaxLiftAccelerationLimit = 45f;
	public const float MinSlackRatio = 1f;
	public const float MaxSlackRatio = 1.15f;
	public const float MinTowSeconds = 4f;
	public const float MaxTowSeconds = 12f;
	public const float MinAttachRadius = 1f;
	public const float MaxAttachRadius = 6f;
	public const float MinReelIn = 0f;
	public const float MaxReelIn = 8f;

	/// <summary>
	/// A Fulton reservation is committed at the catch, so everything before the
	/// catch must fit inside the server pending-use window with the same
	/// settlement margin the helicopter services rely on.
	/// </summary>
	public static float MaxPreCatchSeconds => ExtractionTimingPolicy.MaxDispatchDelaySeconds;

	/// <summary>Defaults before the line was lengthened (settings still holding them are moved on).</summary>
	public const float PreviousDefaultLineLengthMeters = 70f;
	public const float PreviousDefaultBalloonRiseSeconds = 5f;
	/// <summary>The balloon rise default from the 100 m line until the envelope deployed from the bag (round 6).</summary>
	public const float Revision1DefaultBalloonRiseSeconds = 7f;
	/// <summary>The defaults while the dirigible came out of the bag (rounds 6 to 19), before the canister fired the balloon.</summary>
	public const float Revision2DefaultBalloonRiseSeconds = 9f;
	public const float Revision2DefaultAircraftApproachSeconds = 7f;

	/// <summary>
	/// A 100 m line puts the catch about 96 m up (the real system used about 150 m). Round 20: the canister fires the
	/// balloon out at the end of the kit's 2 s and it is on its station 4 s later, filled in the first second; the aircraft's
	/// approach is 10 s, so the suit-up (7.5 s) still fits between the launch and the brace.
	/// </summary>
	public static FultonTuning Defaults { get; } = new(
		kitDeploySeconds: 2f,
		balloonRiseSeconds: 4f,
		aircraftApproachSeconds: 10f,
		braceLeadSeconds: 3f,
		lineLengthMeters: 100f,
		aircraftSpeedMetersPerSecond: 52f,
		climbRateMetersPerSecond: 10f,
		maxLiftAcceleration: 26f,
		slackRatio: 1.06f,
		towSeconds: 5f,
		attachRadiusMeters: 2.5f,
		reelInMetersPerSecond: 2f);

	public static bool TryValidate(FultonTuning tuning, string path, out string error)
	{
		if (!InRange(tuning.KitDeploySeconds, MinKitDeploySeconds, MaxKitDeploySeconds, $"{path}.kitDeploySeconds", out error) ||
		    !InRange(tuning.BalloonRiseSeconds, MinBalloonRiseSeconds, MaxBalloonRiseSeconds, $"{path}.balloonRiseSeconds", out error) ||
		    !InRange(tuning.AircraftApproachSeconds, MinAircraftApproachSeconds, MaxAircraftApproachSeconds, $"{path}.aircraftApproachSeconds", out error) ||
		    !InRange(tuning.BraceLeadSeconds, MinBraceLeadSeconds, MaxBraceLeadSeconds, $"{path}.braceLeadSeconds", out error) ||
		    !InRange(tuning.LineLengthMeters, MinLineLengthMeters, MaxLineLengthMeters, $"{path}.lineLengthMeters", out error) ||
		    !InRange(tuning.AircraftSpeedMetersPerSecond, MinAircraftSpeed, MaxAircraftSpeed, $"{path}.aircraftSpeedMetersPerSecond", out error) ||
		    !InRange(tuning.ClimbRateMetersPerSecond, MinClimbRate, MaxClimbRate, $"{path}.climbRateMetersPerSecond", out error) ||
		    !InRange(tuning.MaxLiftAcceleration, MinLiftAcceleration, MaxLiftAccelerationLimit, $"{path}.maxLiftAcceleration", out error) ||
		    !InRange(tuning.SlackRatio, MinSlackRatio, MaxSlackRatio, $"{path}.slackRatio", out error) ||
		    !InRange(tuning.TowSeconds, MinTowSeconds, MaxTowSeconds, $"{path}.towSeconds", out error) ||
		    !InRange(tuning.AttachRadiusMeters, MinAttachRadius, MaxAttachRadius, $"{path}.attachRadiusMeters", out error) ||
		    !InRange(tuning.ReelInMetersPerSecond, MinReelIn, MaxReelIn, $"{path}.reelInMetersPerSecond", out error))
		{
			return false;
		}

		if (tuning.BraceLeadSeconds >= tuning.AircraftApproachSeconds)
		{
			error = $"{path}.braceLeadSeconds ({tuning.BraceLeadSeconds}) must be shorter than aircraftApproachSeconds ({tuning.AircraftApproachSeconds}).";
			return false;
		}

		if (tuning.PreCatchSeconds > MaxPreCatchSeconds)
		{
			error = $"{path}: kit, balloon and approach time ({tuning.PreCatchSeconds:0.##}s) must not exceed {MaxPreCatchSeconds:0.##}s so the reserved authorization cannot expire before the catch.";
			return false;
		}

		error = string.Empty;
		return true;
	}

	/// <summary>Clamps every value into its supported range and repairs the brace lead.</summary>
	public static FultonTuning Sanitize(FultonTuning tuning)
	{
		float approach = Clamp(tuning.AircraftApproachSeconds, MinAircraftApproachSeconds, MaxAircraftApproachSeconds, Defaults.AircraftApproachSeconds);
		float brace = Clamp(tuning.BraceLeadSeconds, MinBraceLeadSeconds, MaxBraceLeadSeconds, Defaults.BraceLeadSeconds);
		if (brace >= approach)
		{
			brace = Math.Max(MinBraceLeadSeconds, approach - 1f);
		}

		float kit = Clamp(tuning.KitDeploySeconds, MinKitDeploySeconds, MaxKitDeploySeconds, Defaults.KitDeploySeconds);
		float rise = Clamp(tuning.BalloonRiseSeconds, MinBalloonRiseSeconds, MaxBalloonRiseSeconds, Defaults.BalloonRiseSeconds);
		float overflow = kit + rise + approach - MaxPreCatchSeconds;
		if (overflow > 0f)
		{
			approach = Math.Max(MinAircraftApproachSeconds, approach - overflow);
			brace = Math.Min(brace, Math.Max(MinBraceLeadSeconds, approach - 1f));
		}

		return new FultonTuning(
			kit,
			rise,
			approach,
			brace,
			Clamp(tuning.LineLengthMeters, MinLineLengthMeters, MaxLineLengthMeters, Defaults.LineLengthMeters),
			Clamp(tuning.AircraftSpeedMetersPerSecond, MinAircraftSpeed, MaxAircraftSpeed, Defaults.AircraftSpeedMetersPerSecond),
			Clamp(tuning.ClimbRateMetersPerSecond, MinClimbRate, MaxClimbRate, Defaults.ClimbRateMetersPerSecond),
			Clamp(tuning.MaxLiftAcceleration, MinLiftAcceleration, MaxLiftAccelerationLimit, Defaults.MaxLiftAcceleration),
			Clamp(tuning.SlackRatio, MinSlackRatio, MaxSlackRatio, Defaults.SlackRatio),
			Clamp(tuning.TowSeconds, MinTowSeconds, MaxTowSeconds, Defaults.TowSeconds),
			Clamp(tuning.AttachRadiusMeters, MinAttachRadius, MaxAttachRadius, Defaults.AttachRadiusMeters),
			Clamp(tuning.ReelInMetersPerSecond, MinReelIn, MaxReelIn, Defaults.ReelInMetersPerSecond));
	}

	private static bool InRange(float value, float min, float max, string path, out string error)
	{
		if (float.IsNaN(value) || float.IsInfinity(value) || value < min || value > max)
		{
			error = $"{path} ({value}) must be between {min:0.##} and {max:0.##}.";
			return false;
		}

		error = string.Empty;
		return true;
	}

	private static float Clamp(float value, float min, float max, float fallback)
	{
		if (float.IsNaN(value) || float.IsInfinity(value))
		{
			return fallback;
		}

		return Math.Min(max, Math.Max(min, value));
	}
}
