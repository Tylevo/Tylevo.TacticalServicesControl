using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>Pose of the pickup aircraft on its drop run, in the pickup's site frame.</summary>
public readonly struct FultonDropAircraftPose
{
	public FultonDropAircraftPose(Vector3 catchPoint, float headingDegrees, float pitchDegrees, float bankDegrees, float speed)
	{
		CatchPoint = catchPoint;
		HeadingDegrees = headingDegrees;
		PitchDegrees = pitchDegrees;
		BankDegrees = bankDegrees;
		Speed = speed;
	}

	/// <summary>The yoke lock (the reference point the approach and tow use too).</summary>
	public Vector3 CatchPoint { get; }
	/// <summary>Yaw from site +Z toward site +X.</summary>
	public float HeadingDegrees { get; }
	/// <summary>Nose up is positive.</summary>
	public float PitchDegrees { get; }
	/// <summary>Right wing down is positive.</summary>
	public float BankDegrees { get; }
	public float Speed { get; }
}

/// <summary>State of the dropped kit and its parachute, in the site frame.</summary>
public readonly struct FultonDropKitPose
{
	public FultonDropKitPose(bool released, bool landed, Vector3 position, Vector3 velocity, float yawDegrees, float chuteOpen01,
		float chuteCollapse01)
	{
		Released = released;
		Landed = landed;
		Position = position;
		Velocity = velocity;
		YawDegrees = yawDegrees;
		ChuteOpen01 = chuteOpen01;
		ChuteCollapse01 = chuteCollapse01;
	}

	/// <summary>False while the kit is still aboard.</summary>
	public bool Released { get; }
	public bool Landed { get; }
	/// <summary>The kit's ground point (its root), falling or landed.</summary>
	public Vector3 Position { get; }
	public Vector3 Velocity { get; }
	public float YawDegrees { get; }
	public float ChuteOpen01 { get; }
	public float ChuteCollapse01 { get; }
}

/// <summary>
/// The airdropped kit: the pickup aircraft first flies the approach line itself, coming from the
/// direction the player is looking (as the pickup will), at the pickup's speed, and drops the kit
/// under a parachute beside the player. It then flies a racetrack (two half-circle turns the same
/// way, the return leg passing off to one side) back onto the normal approach line, arriving at
/// the approach start (level, at the catch height and approach speed, wings level) once the
/// balloon has raised the line. Times are seconds
/// since the pickup was launched; positions are in the site frame (brace point at the origin,
/// +Z the catch heading, +X the aircraft's right on the approach).
/// </summary>
public sealed class FultonDropPlan
{
	private readonly FultonFlightPath _path;

	internal FultonDropPlan(
		FultonTuning tuning,
		float catchHeight,
		int turnSide,
		Vector3 landing,
		float kitYawDegrees,
		float dropHeight,
		float dropSpeed,
		Vector3 releasePoint,
		float releaseTime,
		float landTime,
		float joinTime,
		float horizontalTravel,
		FultonFlightPath path,
		float firstTurnRadius,
		float secondTurnRadius)
	{
		Tuning = tuning;
		CatchHeight = catchHeight;
		TurnSide = turnSide;
		LandingPoint = landing;
		KitYawDegrees = kitYawDegrees;
		DropHeight = dropHeight;
		DropSpeed = dropSpeed;
		ReleasePoint = releasePoint;
		ReleaseTime = releaseTime;
		LandTime = landTime;
		JoinTime = joinTime;
		HorizontalTravel = horizontalTravel;
		_path = path;
		FirstTurnRadius = firstTurnRadius;
		SecondTurnRadius = secondTurnRadius;
	}

	public FultonTuning Tuning { get; }
	public float CatchHeight { get; }
	/// <summary>+1: both turns are to the right and the return leg passes on the site's +X side; -1 mirrored.</summary>
	public int TurnSide { get; }
	/// <summary>Where the kit lands (its ground point).</summary>
	public Vector3 LandingPoint { get; }
	/// <summary>The landed kit's yaw: its line reel faces the brace point.</summary>
	public float KitYawDegrees { get; }
	/// <summary>Height of the drop run above the brace point.</summary>
	public float DropHeight { get; }
	public float DropSpeed { get; }
	/// <summary>Where the kit leaves the ramp.</summary>
	public Vector3 ReleasePoint { get; }
	public float ReleaseTime { get; }
	public float LandTime { get; }
	/// <summary>When the aircraft reaches the approach start; the normal approach takes over there.</summary>
	public float JoinTime { get; }
	/// <summary>Seconds from launch until the kit starts to open (the normal sequence's time zero): landed and settled.</summary>
	public float DeliverySeconds => LandTime + FultonDropPlanner.SettleSeconds;
	/// <summary>
	/// How long the raised balloon waits for the aircraft to finish its turn: the normal sequence's
	/// approach starts this much later, so its catch is at PreCatchSeconds + HoldSeconds.
	/// </summary>
	public float HoldSeconds => JoinTime - DeliverySeconds - Tuning.KitDeploySeconds - Tuning.BalloonRiseSeconds;
	/// <summary>Launch to catch.</summary>
	public float TotalPreCatchSeconds => JoinTime + Tuning.AircraftApproachSeconds;
	/// <summary>Horizontal distance the kit carries forward from the ramp to the ground.</summary>
	public float HorizontalTravel { get; }
	public float FirstTurnRadius { get; }
	public float SecondTurnRadius { get; }
	public float PathLength => _path.Length;

	public float MaxBankDegrees => _path.MaxBankDegrees;

	public FultonDropAircraftPose SampleAircraft(float time) => _path.Sample(time);

	public FultonDropKitPose SampleKit(float time)
	{
		if (time < ReleaseTime)
		{
			float h = FultonDropPlanner.DropHeadingDegrees * MathF.PI / 180f;
			return new FultonDropKitPose(false, false, ReleasePoint, new Vector3(MathF.Sin(h), 0f, MathF.Cos(h)) * DropSpeed,
				FultonDropPlanner.DropHeadingDegrees, 0f, 0f);
		}

		float fall = LandTime - ReleaseTime;
		float t = Math.Min(time - ReleaseTime, fall);
		bool landed = time >= LandTime;
		float groundY = LandingPoint.Y;
		float y = landed ? groundY : FultonDropPlanner.FallHeight(ReleasePoint.Y - groundY, t, out _) + groundY;
		FultonDropPlanner.FallHeight(ReleasePoint.Y - groundY, t, out float verticalSpeed);

		// Horizontal: exponential decay of the ramp's forward speed, scaled to end exactly on the landing point.
		float tau = FultonDropPlanner.HorizontalTau;
		float share = (1f - MathF.Exp(-t / tau)) / (1f - MathF.Exp(-fall / tau));
		float z = ReleasePoint.Z + (LandingPoint.Z - ReleasePoint.Z) * share;
		float vz = (LandingPoint.Z - ReleasePoint.Z) * MathF.Exp(-t / tau) / (tau * (1f - MathF.Exp(-fall / tau)));
		var position = new Vector3(LandingPoint.X, y, z);
		var velocity = landed ? Vector3.Zero : new Vector3(0f, verticalSpeed, vz);

		float turn = Smooth(t / fall);
		float yaw = FultonDropPlanner.DropHeadingDegrees + DeltaAngle(FultonDropPlanner.DropHeadingDegrees, KitYawDegrees) * turn;
		float open = Smooth((t - FultonDropPlanner.FreefallSeconds) / FultonDropPlanner.CanopyOpenSeconds);
		float collapse = landed ? Smooth((time - LandTime) / FultonDropPlanner.ChuteCollapseSeconds) : 0f;
		return new FultonDropKitPose(true, landed, position, velocity, yaw, open, collapse);
	}

	/// <summary>Aircraft catch-point positions every <paramref name="seconds"/> from launch to the join, for clearance checks.</summary>
	public IReadOnlyList<FultonDropAircraftPose> AircraftTrack(float seconds)
	{
		var poses = new List<FultonDropAircraftPose>();
		for (float t = 0f; t < JoinTime; t += seconds)
		{
			poses.Add(SampleAircraft(t));
		}

		poses.Add(SampleAircraft(JoinTime));
		return poses;
	}

	/// <summary>Kit positions every <paramref name="seconds"/> from release to landing.</summary>
	public IReadOnlyList<Vector3> KitTrack(float seconds)
	{
		var points = new List<Vector3>();
		for (float t = ReleaseTime; t < LandTime; t += seconds)
		{
			points.Add(SampleKit(t).Position);
		}

		points.Add(LandingPoint);
		return points;
	}

	internal static float Smooth(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}

	internal static float DeltaAngle(float from, float to)
	{
		float d = (to - from) % 360f;
		if (d > 180f)
		{
			d -= 360f;
		}
		else if (d < -180f)
		{
			d += 360f;
		}

		return d;
	}
}

public static class FultonDropPlanner
{
	/// <summary>
	/// The drop run flies the pickup heading along the approach line: the aircraft comes from the
	/// direction the player was looking, in sight from far out (its arrival leg), not from behind.
	/// </summary>
	public const float DropHeadingDegrees = 0f;
	public const float DropHeightAboveCatch = 15f;
	/// <summary>Straight and level on the drop run this long before it drops (its arrival leg, in sight, comes before).</summary>
	public const float InboundSeconds = 4f;
	/// <summary>Default release point behind and above the yoke lock: the IL-76's cargo ramp.</summary>
	public const float RampBehindCatchPoint = 30f;
	public const float RampAboveCatchPoint = 1.4f;
	public const float FreefallSeconds = 1f;
	public const float CanopyOpenSeconds = 1.2f;
	/// <summary>Time constant of the canopy's braking to the steady descent rate.</summary>
	public const float CanopyBrakeTau = 0.5f;
	/// <summary>Steady descent of a 25 kg load under a 3.6 m round canopy.</summary>
	public const float DescentRate = 7f;
	/// <summary>Time constant of the forward throw lost to drag.</summary>
	public const float HorizontalTau = 0.8f;
	public const float ChuteCollapseSeconds = 2.5f;
	/// <summary>Landing to the lid opening: the chute has collapsed and been cut away.</summary>
	public const float SettleSeconds = 3f;
	/// <summary>
	/// A steep 60 degree bank and a 185 m radius keep each half-circle near 10 s at the turn speed:
	/// the racetrack is a brisk working pattern rather than a wide, slow orbit.
	/// </summary>
	public const float MaxBankDegrees = 60f;
	public const float MinTurnRadius = 185f;
	/// <summary>Never turn slower than this (or the approach speed, if higher).</summary>
	public const float MinTurnSpeed = 56f;
	/// <summary>
	/// The straight return leg, away from the player and off to one side, is flown faster: the aircraft
	/// accelerates out of the first turn and slows to the turn speed again before the second.
	/// </summary>
	public const float ReturnLegSpeed = 66f;
	/// <summary>Share of the return leg spent accelerating, and again decelerating.</summary>
	private const float ReturnLegEaseShare = 0.35f;
	/// <summary>Wings level and lined up on the approach line at least this long before it starts.</summary>
	public const float FinalMinSeconds = 3f;
	/// <summary>Wings stay level about this long after the release, before the aircraft rolls into its turn.</summary>
	public const float ClearOfLoadSeconds = 2f;
	/// <summary>Roll in and out over about this long.</summary>
	public const float RollSeconds = 2.4f;
	/// <summary>Kept clear of the server's pending-payment window.</summary>
	public const float PreCatchMarginSeconds = 5f;
	private const float Gravity = 9.81f;
	private const float PathStep = 1f;

	/// <summary>
	/// Plans the drop run, the kit's fall onto <paramref name="landing"/> and the racetrack back onto
	/// the approach. The drop is flown at the approach speed, so the pass is no faster than the
	/// pickup. Fails when the whole pickup would not fit the pending-payment window.
	/// <paramref name="catchOffsetZ"/> is the flight plan's CatchZ (non-zero when the balloon line
	/// leans in the wind): the approach, and so the join, moves with the catch point.
	/// </summary>
	public static bool TryPlan(FultonTuning tuning, float catchHeight, Vector3 landing, int turnSide, out FultonDropPlan? plan,
		out string reason, float releaseBehindCatchPoint = RampBehindCatchPoint, float releaseAboveCatchPoint = RampAboveCatchPoint,
		float catchOffsetZ = 0f)
	{
		plan = null;
		int side = turnSide >= 0 ? 1 : -1;
		float approachSpeed = tuning.AircraftSpeedMetersPerSecond;
		float dropSpeed = approachSpeed;
		float turnSpeed = TurnSpeed(approachSpeed);
		float radius = TurnRadius(turnSpeed);
		float dropHeight = catchHeight + DropHeightAboveCatch;

		// The kit's fall, and so where the bay must be when it lets go.
		float rampHeight = dropHeight + releaseAboveCatchPoint - landing.Y;
		float fall = FallTime(rampHeight);
		float throw_ = dropSpeed * HorizontalTau * (1f - MathF.Exp(-fall / HorizontalTau));
		// Heading +Z: the kit carries on toward +Z, so it leaves the bay throw_ short of the landing point.
		var release = new Vector3(landing.X, dropHeight + releaseAboveCatchPoint, landing.Z - throw_);
		float releaseCatchZ = release.Z + releaseBehindCatchPoint;
		float x0 = landing.X;

		// Both turns go the same way: the first ends 2 r1 to the side heading -Z, the second 2 r2 back
		// heading +Z. Their difference absorbs the landing spot's offset, so the pattern ends on x = 0.
		float offset = -side * x0 * 0.5f;
		float r1 = radius + Math.Max(0f, offset);
		float r2 = radius + Math.Max(0f, -offset);

		float approachStartZ = catchOffsetZ - approachSpeed * tuning.AircraftApproachSeconds;
		float inbound = dropSpeed * InboundSeconds;
		// Straight and level past the drop until the load is clear of the tail, then roll.
		float clear = dropSpeed * ClearOfLoadSeconds;
		float easeFrom = inbound + dropSpeed * 1f;
		float descendFrom = inbound + dropSpeed * 2f;
		float extraFinal = 0f;
		for (int attempt = 0; attempt < 64; attempt++)
		{
			FultonFlightPath path = BuildRacetrack(side, new Vector2(x0, releaseCatchZ - inbound), inbound + clear, r1, r2,
				approachSpeed * FinalMinSeconds + extraFinal, approachStartZ, dropSpeed, turnSpeed, approachSpeed, easeFrom,
				(layout, s) => s <= descendFrom
					? dropHeight
					: Lerp(dropHeight, catchHeight, FultonDropPlan.Smooth((s - descendFrom) / Math.Max(1f, layout.Turn2.End - descendFrom))),
				out float backLength);
			if (backLength < 0f)
			{
				reason = "the return leg would be negative";
				return false;
			}

			float releaseTime = InboundSeconds;
			float landTime = releaseTime + fall;
			float joinTime = path.Duration;
			// The aircraft may not arrive before the line is up: the kit lands, settles, opens and
			// raises the balloon first. If it would, the second turn is pushed further out (every metre
			// adds a metre out and a metre back); if it is later, the balloon waits on station.
			float lineUp = landTime + SettleSeconds + tuning.KitDeploySeconds + tuning.BalloonRiseSeconds;
			if (joinTime < lineUp)
			{
				extraFinal += (lineUp - joinTime) * approachSpeed * 0.5f + 1f;
				continue;
			}

			float kitYaw = MathF.Atan2(landing.X, landing.Z) * (180f / MathF.PI);
			plan = new FultonDropPlan(tuning, catchHeight, side, landing, kitYaw, dropHeight, dropSpeed, release, releaseTime,
				landTime, joinTime, throw_, path, r1, r2);
			// The aircraft's arrival leg (FultonIngress) flies before the drop run, so it is reserved too.
			if (plan.TotalPreCatchSeconds + FultonIngress.MaxSeconds > FultonTimingPolicy.MaxPreCatchSeconds - PreCatchMarginSeconds)
			{
				reason = $"drop and pickup take {plan.TotalPreCatchSeconds + FultonIngress.MaxSeconds:0}s, over the {FultonTimingPolicy.MaxPreCatchSeconds - PreCatchMarginSeconds:0}s window";
				plan = null;
				return false;
			}

			reason = string.Empty;
			return true;
		}

		reason = "could not fit the racetrack";
		return false;
	}

	/// <summary>Never turn slower than <see cref="MinTurnSpeed"/> or the approach speed.</summary>
	internal static float TurnSpeed(float approachSpeed) => Math.Max(MinTurnSpeed, approachSpeed);

	/// <summary>The racetrack's turn radius at <paramref name="turnSpeed"/>: <see cref="MaxBankDegrees"/>, at least <see cref="MinTurnRadius"/>.</summary>
	internal static float TurnRadius(float turnSpeed)
	{
		float tanBank = MathF.Tan(MaxBankDegrees * MathF.PI / 180f);
		return Math.Max(MinTurnRadius, turnSpeed * turnSpeed / (Gravity * tanBank));
	}

	/// <summary>The five pieces of a racetrack back onto the approach line.</summary>
	internal readonly struct RacetrackLayout
	{
		public RacetrackLayout(FultonFlightPath.Segment run, FultonFlightPath.Segment turn1, FultonFlightPath.Segment back,
			FultonFlightPath.Segment turn2, FultonFlightPath.Segment final)
		{
			Run = run;
			Turn1 = turn1;
			Back = back;
			Turn2 = turn2;
			Final = final;
		}

		public FultonFlightPath.Segment Run { get; }
		public FultonFlightPath.Segment Turn1 { get; }
		public FultonFlightPath.Segment Back { get; }
		public FultonFlightPath.Segment Turn2 { get; }
		public FultonFlightPath.Segment Final { get; }
	}

	/// <summary>
	/// A racetrack from <paramref name="start"/> (heading +Z): a straight run of
	/// <paramref name="runLength"/>, a half circle to <paramref name="side"/>, the straight return
	/// leg (flown faster), a second half circle the same way back onto x = 0 and a straight final
	/// of <paramref name="finalLength"/> ending at <paramref name="approachStartZ"/>, where the
	/// normal approach takes over. The speed holds <paramref name="entrySpeed"/> until
	/// <paramref name="easeFrom"/> metres along, eases to the turn speed through the first turn,
	/// dashes on the return leg and eases to the approach speed through the second turn.
	/// <paramref name="heightAt"/> gives the height at a distance along the path.
	/// </summary>
	internal static FultonFlightPath BuildRacetrack(int side, Vector2 start, float runLength, float r1, float r2, float finalLength,
		float approachStartZ, float entrySpeed, float turnSpeed, float approachSpeed, float easeFrom,
		Func<RacetrackLayout, float, float> heightAt, out float backLength)
	{
		var run = new FultonFlightPath.Segment(start, 0f, 0f, 0f, runLength);
		// Curvature is positive turning right: side +1 turns right (toward +X) twice.
		FultonFlightPath.Segment turn1 = run.Then(side / r1, MathF.PI * r1);
		float turn2Z = approachStartZ - finalLength;
		backLength = turn1.Point(turn1.Length, out _).Y - turn2Z;
		FultonFlightPath.Segment back = turn1.Then(0f, Math.Max(0f, backLength));
		FultonFlightPath.Segment turn2 = back.Then(side / r2, MathF.PI * r2);
		FultonFlightPath.Segment final = turn2.Then(0f, finalLength);
		var layout = new RacetrackLayout(run, turn1, back, turn2, final);

		float SpeedAt(float s)
		{
			if (s <= easeFrom)
			{
				return entrySpeed;
			}

			if (s <= turn1.End)
			{
				return Lerp(entrySpeed, turnSpeed, FultonDropPlan.Smooth((s - easeFrom) / Math.Max(1f, turn1.End - easeFrom)));
			}

			if (s <= turn2.Start)
			{
				// Return leg: up to the dash speed and back down to the turn speed before the second turn.
				float u = (s - back.Start) / Math.Max(1f, back.Length);
				float rise = FultonDropPlan.Smooth(u / ReturnLegEaseShare) * FultonDropPlan.Smooth((1f - u) / ReturnLegEaseShare);
				return Lerp(turnSpeed, Math.Max(turnSpeed, ReturnLegSpeed), rise);
			}

			if (s <= turn2.End)
			{
				return Lerp(turnSpeed, approachSpeed, FultonDropPlan.Smooth((s - turn2.Start) / turn2.Length));
			}

			return approachSpeed;
		}

		// The roll window is sized at the fastest speed flown, so no roll is quicker than RollSeconds.
		return FultonFlightPath.Build(new[] { run, turn1, back, turn2, final }, SpeedAt, s => heightAt(layout, s), RollSeconds,
			Math.Max(Math.Max(entrySpeed, turnSpeed), ReturnLegSpeed), PathStep);
	}

	private static float Lerp(float a, float b, float t) => a + (b - a) * t;

	/// <summary>Height fallen after <paramref name="t"/> seconds: free fall, then the canopy brakes to the descent rate.</summary>
	internal static float FallHeight(float startHeight, float t, out float verticalSpeed)
	{
		float g = Gravity;
		if (t <= FreefallSeconds)
		{
			verticalSpeed = -g * t;
			return startHeight - 0.5f * g * t * t;
		}

		float d = t - FreefallSeconds;
		float excess = g * FreefallSeconds - DescentRate;
		float decay = MathF.Exp(-d / CanopyBrakeTau);
		verticalSpeed = -DescentRate - excess * decay;
		return startHeight - 0.5f * g * FreefallSeconds * FreefallSeconds - DescentRate * d - excess * CanopyBrakeTau * (1f - decay);
	}

	internal static float FallTime(float height)
	{
		float lo = 0f;
		float hi = 120f;
		for (int i = 0; i < 60; i++)
		{
			float mid = 0.5f * (lo + hi);
			if (FallHeight(height, mid, out _) > 0f)
			{
				lo = mid;
			}
			else
			{
				hi = mid;
			}
		}

		return hi;
	}
}
