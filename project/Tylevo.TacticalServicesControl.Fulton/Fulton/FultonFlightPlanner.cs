using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// One fixed-step sample of the post-catch flight in the pickup's local frame:
/// origin at the planted kit on flat ground, +Y up, +Z along the aircraft
/// heading, +X to the aircraft's right.
/// </summary>
public readonly struct FultonFlightSample
{
	public FultonFlightSample(
		float time,
		Vector3 aircraftCatchPoint,
		Vector3 harness,
		Vector3 harnessVelocity,
		float lineRestLength,
		float lineDistance,
		float liftAcceleration,
		bool lineTaut,
		bool grounded)
	{
		Time = time;
		AircraftCatchPoint = aircraftCatchPoint;
		Harness = harness;
		HarnessVelocity = harnessVelocity;
		LineRestLength = lineRestLength;
		LineDistance = lineDistance;
		LiftAcceleration = liftAcceleration;
		LineTaut = lineTaut;
		Grounded = grounded;
	}

	/// <summary>Seconds since the catch.</summary>
	public float Time { get; }
	public Vector3 AircraftCatchPoint { get; }
	public Vector3 Harness { get; }
	public Vector3 HarnessVelocity { get; }
	public float LineRestLength { get; }
	public float LineDistance { get; }
	/// <summary>Acceleration from the line alone (what the player "feels" from the snatch).</summary>
	public float LiftAcceleration { get; }
	public bool LineTaut { get; }
	public bool Grounded { get; }

	/// <summary>0 when the line is straight, positive with the length of unused line.</summary>
	public float Slack => Math.Max(0f, LineRestLength - LineDistance);
}

public sealed class FultonFlightPlan
{
	internal FultonFlightPlan(
		FultonTuning tuning,
		float harnessHeight,
		float catchHeight,
		float approachDistance,
		FultonFlightSample[] samples,
		float sampleInterval,
		float tautTime,
		float liftOffTime,
		float peakLiftAcceleration,
		float peakLiftTime,
		float groundTravel,
		float leanDegrees = 0f,
		float catchZ = 0f)
	{
		Tuning = tuning;
		HarnessHeight = harnessHeight;
		CatchHeight = catchHeight;
		ApproachDistance = approachDistance;
		Samples = samples;
		SampleInterval = sampleInterval;
		TautTime = tautTime;
		LiftOffTime = liftOffTime;
		PeakLiftAcceleration = peakLiftAcceleration;
		PeakLiftTime = peakLiftTime;
		GroundTravel = groundTravel;
		LeanDegrees = leanDegrees;
		CatchZ = catchZ;
	}

	public FultonTuning Tuning { get; }
	/// <summary>Height of the harness attachment above the player's feet.</summary>
	public float HarnessHeight { get; }
	/// <summary>Height above the kit where the aircraft yoke catches the line.</summary>
	public float CatchHeight { get; }
	/// <summary>Distance the aircraft flies, level, from its spawn to the catch.</summary>
	public float ApproachDistance { get; }
	public FultonFlightSample[] Samples { get; }
	public float SampleInterval { get; }
	public float Duration => Samples.Length == 0 ? 0f : Samples[Samples.Length - 1].Time;
	/// <summary>Seconds after the catch at which the slack line first becomes taut.</summary>
	public float TautTime { get; }
	/// <summary>Seconds after the catch at which the player's feet leave the ground.</summary>
	public float LiftOffTime { get; }
	public float PeakLiftAcceleration { get; }
	public float PeakLiftTime { get; }
	/// <summary>Horizontal distance the player is dragged before lift-off.</summary>
	public float GroundTravel { get; }
	/// <summary>
	/// How far the balloon line leans from vertical, downwind, toward the incoming aircraft (the
	/// approach is flown into the wind). Zero in calm air.
	/// </summary>
	public float LeanDegrees { get; }
	/// <summary>Where along the approach the yoke meets the leaning line (0 in calm air, negative: toward the aircraft).</summary>
	public float CatchZ { get; }

	public Vector3 CatchPoint => new(0f, CatchHeight, CatchZ);

	/// <summary>Unit direction of the line from the braced harness up through the catch point (and on to the balloon).</summary>
	public Vector3 LineDirection => Vector3.Normalize(CatchPoint - new Vector3(0f, HarnessHeight, 0f));

	/// <summary>The point <paramref name="metres"/> further up the line than the catch point (the balloon rides there).</summary>
	public Vector3 PointAboveCatch(float metres) => CatchPoint + LineDirection * metres;

	/// <summary>Aircraft catch point (yoke) before the catch; <paramref name="secondsBeforeCatch"/> is positive.</summary>
	public Vector3 GetApproachPoint(float secondsBeforeCatch)
	{
		return new Vector3(0f, CatchHeight, CatchZ - Tuning.AircraftSpeedMetersPerSecond * Math.Max(0f, secondsBeforeCatch));
	}

	/// <summary>Aircraft catch point (yoke) <paramref name="time"/> seconds after the catch: level, then the climb.</summary>
	public Vector3 AircraftPointAt(float time)
	{
		return FultonFlightPlanner.AircraftPoint(Tuning, CatchHeight, time) + new Vector3(0f, 0f, CatchZ);
	}

	/// <summary>Interpolated post-catch sample. Times beyond the plan extrapolate the final state linearly.</summary>
	public FultonFlightSample Evaluate(float time)
	{
		if (Samples.Length == 0)
		{
			throw new InvalidOperationException("The Fulton flight plan has no samples.");
		}

		if (time <= 0f)
		{
			return Samples[0];
		}

		float index = time / SampleInterval;
		int i = (int)Math.Floor(index);
		if (i >= Samples.Length - 1)
		{
			FultonFlightSample last = Samples[Samples.Length - 1];
			float extra = time - last.Time;
			Vector3 aircraftVelocity = Samples.Length > 1
				? (last.AircraftCatchPoint - Samples[Samples.Length - 2].AircraftCatchPoint) / SampleInterval
				: Vector3.Zero;
			return new FultonFlightSample(
				time,
				last.AircraftCatchPoint + aircraftVelocity * extra,
				last.Harness + last.HarnessVelocity * extra,
				last.HarnessVelocity,
				last.LineRestLength,
				last.LineDistance,
				last.LiftAcceleration,
				last.LineTaut,
				last.Grounded);
		}

		float t = index - i;
		FultonFlightSample a = Samples[i];
		FultonFlightSample b = Samples[i + 1];
		return new FultonFlightSample(
			time,
			Vector3.Lerp(a.AircraftCatchPoint, b.AircraftCatchPoint, t),
			Vector3.Lerp(a.Harness, b.Harness, t),
			Vector3.Lerp(a.HarnessVelocity, b.HarnessVelocity, t),
			Lerp(a.LineRestLength, b.LineRestLength, t),
			Lerp(a.LineDistance, b.LineDistance, t),
			Lerp(a.LiftAcceleration, b.LiftAcceleration, t),
			t < 0.5f ? a.LineTaut : b.LineTaut,
			t < 0.5f ? a.Grounded : b.Grounded);
	}

	private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}

/// <summary>
/// Deterministic Fulton flight model. The line is a damped spring whose
/// acceleration and jerk are clamped, so the snatch is readable and the
/// first-person camera never receives an unbounded impulse. The plan is
/// computed once at authorization time; the same samples drive corridor
/// validation and the in-raid motion, so the validated path is the flown path.
/// </summary>
public static class FultonFlightPlanner
{
	public const float Gravity = 9.81f;
	public const float DefaultHarnessHeight = 1.35f;
	public const float SampleInterval = 0.02f;
	/// <summary>Quadratic drag per metre for a person in free air (terminal speed ~50 m/s).</summary>
	public const float BodyDragCoefficient = 0.0039f;
	/// <summary>Steady-tow line stretch as a fraction of the line length (sets the stiffness).</summary>
	public const float SteadyStretchFraction = 0.3f;
	public const float LineDampingRatio = 1.0f;
	/// <summary>
	/// While the snatch builds, the pull is never flatter than this. The real
	/// pickup line hangs almost vertically from the yoke, so the first motion is
	/// up rather than a drag along the ground.
	/// </summary>
	public const float MinSnatchPullElevationDegrees = 55f;
	public const float SnatchSeconds = 2.5f;
	/// <summary>Extra damping when the player closes on the aircraft, limiting overshoot and line bounce.</summary>
	public const float RecoilDampingMultiplier = 3f;
	/// <summary>Plan acceptance: at most this much horizontal travel below 3 m after the snatch.</summary>
	public const float MaxLowSkimMeters = 8f;
	public const float MinTowEndHeight = 15f;
	public const float MaxSpeedOvershoot = 1.45f;
	/// <summary>Maximum change of line acceleration per second (m/s^3).</summary>
	public const float MaxLiftJerk = 140f;
	public const float AircraftClimbRampSeconds = 2.5f;
	/// <summary>The winch starts once the snatch has settled.</summary>
	public const float ReelInDelaySeconds = 2.5f;
	public const float MinimumReeledFraction = 0.45f;
	public const float GroundFriction = 6f;
	/// <summary>Steepest the balloon line is planned to lean in the wind (FultonWindMath keeps within it).</summary>
	public const float MaxLeanDegrees = 20f;

	public static FultonFlightPlan Plan(FultonTuning tuning)
	{
		return Plan(tuning, DefaultHarnessHeight);
	}

	/// <summary>
	/// The flight for <paramref name="tuning"/>. With <paramref name="leanDegrees"/> the balloon line
	/// leans that far from vertical toward the incoming aircraft (downwind, the approach being flown
	/// into the wind): the line is as long and as slack at the catch, so the catch point is lower and
	/// nearer the aircraft, where the yoke meets the leaning line.
	/// </summary>
	public static FultonFlightPlan Plan(FultonTuning tuning, float harnessHeight, float leanDegrees = 0f)
	{
		if (!FultonTimingPolicy.TryValidate(tuning, "fulton", out string error))
		{
			throw new ArgumentException(error, nameof(tuning));
		}

		if (float.IsNaN(leanDegrees) || leanDegrees < 0f || leanDegrees > MaxLeanDegrees)
		{
			throw new ArgumentOutOfRangeException(nameof(leanDegrees), $"The line lean ({leanDegrees}) must be between 0 and {MaxLeanDegrees} degrees.");
		}

		float lineLength = tuning.LineLengthMeters;
		float catchDistance = lineLength / tuning.SlackRatio;
		float lean = leanDegrees * MathF.PI / 180f;
		float catchHeight = harnessHeight + catchDistance * MathF.Cos(lean);
		float catchZ = leanDegrees > 0f ? -catchDistance * MathF.Sin(lean) : 0f;
		float speed = tuning.AircraftSpeedMetersPerSecond;
		float duration = EstimateTautTime(tuning, catchHeight - harnessHeight, catchZ) + tuning.TowSeconds + 1.5f;
		int count = (int)Math.Ceiling(duration / SampleInterval) + 1;
		var samples = new FultonFlightSample[count];

		float stiffness = LineStiffness(tuning);
		float damping = 2f * LineDampingRatio * (float)Math.Sqrt(stiffness);
		float minimumRest = lineLength * MinimumReeledFraction;
		Vector3 harness = new(0f, harnessHeight, 0f);
		Vector3 velocity = Vector3.Zero;
		float lift = 0f;
		float tautTime = -1f;
		float liftOffTime = -1f;
		float peakLift = 0f;
		float peakLiftTime = 0f;
		float groundTravel = 0f;
		bool grounded = true;

		for (int i = 0; i < count; i++)
		{
			float time = i * SampleInterval;
			Vector3 aircraft = AircraftPoint(tuning, catchHeight, time) + new Vector3(0f, 0f, catchZ);
			float rest = RestLength(tuning, lineLength, minimumRest, time);
			Vector3 toAircraft = aircraft - harness;
			float distance = toAircraft.Length();
			bool taut = distance > rest;

			samples[i] = new FultonFlightSample(time, aircraft, harness, velocity, rest, distance, lift, taut, grounded);
			if (i == count - 1)
			{
				break;
			}

			// Line force: damped spring on positive stretch only.
			float targetLift = 0f;
			Vector3 lineDirection = distance > 1e-4f ? toAircraft / distance : Vector3.UnitY;
			if (taut)
			{
				if (tautTime < 0f)
				{
					tautTime = time;
				}

				Vector3 aircraftVelocity = AircraftVelocity(tuning, time);
				float stretchRate = Vector3.Dot(aircraftVelocity - velocity, lineDirection);
				float dampingNow = stretchRate < 0f ? damping * RecoilDampingMultiplier : damping;
				targetLift = stiffness * (distance - rest) + dampingNow * stretchRate;
				targetLift = Math.Max(0f, Math.Min(tuning.MaxLiftAcceleration, targetLift));
			}

			float maxStep = MaxLiftJerk * SampleInterval;
			lift += Math.Max(-maxStep, Math.Min(maxStep, targetLift - lift));
			if (!taut && lift > 0f)
			{
				// A slack line cannot push; let the residual pull decay quickly.
				lift = Math.Max(0f, lift - maxStep * 2f);
			}

			Vector3 pullDirection = lineDirection;
			if (tautTime >= 0f && time - tautTime < SnatchSeconds)
			{
				pullDirection = ClampElevation(pullDirection, MinSnatchPullSin);
			}

			Vector3 acceleration = pullDirection * lift;
			acceleration.Y -= Gravity;
			float airSpeed = velocity.Length();
			if (airSpeed > 0.01f)
			{
				acceleration -= velocity * (BodyDragCoefficient * airSpeed);
			}

			if (grounded)
			{
				// The ground carries the weight until the line's vertical pull wins.
				if (acceleration.Y <= 0f)
				{
					acceleration.Y = 0f;
					Vector2 horizontal = new(velocity.X, velocity.Z);
					float horizontalSpeed = horizontal.Length();
					if (horizontalSpeed > 0f)
					{
						float frictionDelta = Math.Min(horizontalSpeed, GroundFriction * SampleInterval);
						Vector2 friction = horizontal / horizontalSpeed * frictionDelta;
						velocity.X -= friction.X;
						velocity.Z -= friction.Y;
					}
				}
			}

			Vector3 previous = harness;
			velocity += acceleration * SampleInterval;
			harness += velocity * SampleInterval;
			if (harness.Y <= harnessHeight)
			{
				harness.Y = harnessHeight;
				if (velocity.Y < 0f)
				{
					velocity.Y = 0f;
				}

				grounded = true;
			}
			else if (grounded)
			{
				grounded = false;
				if (liftOffTime < 0f)
				{
					liftOffTime = time + SampleInterval;
				}
			}

			if (grounded)
			{
				groundTravel += new Vector2(harness.X - previous.X, harness.Z - previous.Z).Length();
			}

			if (lift > peakLift)
			{
				peakLift = lift;
				peakLiftTime = time + SampleInterval;
			}
		}

		return new FultonFlightPlan(
			tuning,
			harnessHeight,
			catchHeight,
			speed * tuning.AircraftApproachSeconds,
			samples,
			SampleInterval,
			tautTime,
			liftOffTime,
			peakLift,
			peakLiftTime,
			groundTravel,
			leanDegrees,
			catchZ);
	}

	/// <summary>
	/// Line stiffness per unit mass (1/s^2), chosen so the steady tow (gravity
	/// plus air drag at aircraft speed) stretches the line by a fixed fraction of
	/// its length. A soft nylon line spreads the snatch; scaling with length keeps
	/// a short line from stretching so far that the player sinks back to the ground.
	/// </summary>
	public static float LineStiffness(FultonTuning tuning)
	{
		float v = tuning.AircraftSpeedMetersPerSecond;
		float drag = BodyDragCoefficient * v * v;
		float steadyTension = (float)Math.Sqrt(Gravity * Gravity + drag * drag);
		return steadyTension / (SteadyStretchFraction * tuning.LineLengthMeters);
	}

	/// <summary>Aircraft yoke position after the catch: level, then a smooth climb.</summary>
	public static Vector3 AircraftPoint(FultonTuning tuning, float catchHeight, float time)
	{
		float climb = ClimbDistance(tuning.ClimbRateMetersPerSecond, time);
		return new Vector3(0f, catchHeight + climb, tuning.AircraftSpeedMetersPerSecond * time);
	}

	public static Vector3 AircraftVelocity(FultonTuning tuning, float time)
	{
		float ramp = SmoothStep(Math.Min(1f, Math.Max(0f, time / AircraftClimbRampSeconds)));
		return new Vector3(0f, tuning.ClimbRateMetersPerSecond * ramp, tuning.AircraftSpeedMetersPerSecond);
	}

	private static float ClimbDistance(float climbRate, float time)
	{
		if (time <= 0f)
		{
			return 0f;
		}

		// Integral of climbRate * smoothstep(t / ramp).
		float ramp = AircraftClimbRampSeconds;
		if (time >= ramp)
		{
			return climbRate * (ramp * 0.5f + (time - ramp));
		}

		float u = time / ramp;
		return climbRate * ramp * (u * u * u - 0.5f * u * u * u * u);
	}

	private static float RestLength(FultonTuning tuning, float lineLength, float minimumRest, float time)
	{
		float reelTime = Math.Max(0f, time - ReelInDelaySeconds);
		return Math.Max(minimumRest, lineLength - tuning.ReelInMetersPerSecond * reelTime);
	}

	private static float EstimateTautTime(FultonTuning tuning, float verticalSpan, float catchZ)
	{
		float lineLength = tuning.LineLengthMeters;
		float horizontal = (float)Math.Sqrt(Math.Max(0f, lineLength * lineLength - verticalSpan * verticalSpan));
		// A leaning line is caught short of the harness (catchZ < 0): the aircraft has further to go.
		return (horizontal - catchZ) / tuning.AircraftSpeedMetersPerSecond;
	}

	private static readonly float MinSnatchPullSin = (float)Math.Sin(MinSnatchPullElevationDegrees * Math.PI / 180.0);

	private static Vector3 ClampElevation(Vector3 direction, float minSin)
	{
		if (direction.Y >= minSin)
		{
			return direction;
		}

		Vector2 horizontal = new(direction.X, direction.Z);
		float length = horizontal.Length();
		float cos = (float)Math.Sqrt(1f - minSin * minSin);
		return length > 1e-5f
			? new Vector3(horizontal.X / length * cos, minSin, horizontal.Y / length * cos)
			: Vector3.UnitY;
	}

	/// <summary>
	/// Rejects plans that would skim the player along the ground, end the tow too
	/// low, or overshoot the aircraft hard. Callers fall back to the defaults.
	/// </summary>
	public static bool IsAcceptable(FultonFlightPlan plan, out string reason)
	{
		FultonTuning tuning = plan.Tuning;
		if (plan.LiftOffTime < 0f || plan.LiftOffTime > tuning.TowSeconds * 0.5f)
		{
			reason = $"lift-off at {plan.LiftOffTime:0.00}s";
			return false;
		}

		if (plan.GroundTravel > 1f)
		{
			reason = $"dragged {plan.GroundTravel:0.0} m before lift-off";
			return false;
		}

		float skim = 0f;
		float overshoot = 0f;
		Vector3 previous = plan.Samples[0].Harness;
		foreach (FultonFlightSample sample in plan.Samples)
		{
			if (sample.Harness.Y - plan.HarnessHeight < 3f)
			{
				skim += new Vector2(sample.Harness.X - previous.X, sample.Harness.Z - previous.Z).Length();
			}

			previous = sample.Harness;
			float aircraftSpeed = AircraftVelocity(tuning, sample.Time).Length();
			overshoot = Math.Max(overshoot, sample.HarnessVelocity.Length() / aircraftSpeed);
		}

		if (skim > MaxLowSkimMeters)
		{
			reason = $"skims {skim:0.0} m below 3 m";
			return false;
		}

		float endHeight = plan.Evaluate(tuning.TowSeconds).Harness.Y - plan.HarnessHeight;
		if (endHeight < MinTowEndHeight)
		{
			reason = $"tow ends {endHeight:0.0} m up";
			return false;
		}

		if (overshoot > MaxSpeedOvershoot)
		{
			reason = $"overshoots aircraft speed x{overshoot:0.00}";
			return false;
		}

		reason = string.Empty;
		return true;
	}

	private static float SmoothStep(float x) => x * x * (3f - 2f * x);
}

/// <summary>
/// The winch after the tow: the crew reel the player up the line to the aircraft's hatch (the
/// Neptune's bomb bay, the IL-76's ramp), the screen fades to black as they reach it and only then
/// does the raid end (or, on a development run, the player is set down at the pickup point).
/// Positions are in the site frame, times in seconds since the winch started (the end of the tow).
/// The real crews took minutes; the game takes <see cref="Seconds"/>.
/// </summary>
public static class FultonWinch
{
	public const float Seconds = 6f;
	/// <summary>The view fades to black over the last part of the winch, as the player reaches the hatch.</summary>
	public const float FadeSeconds = 1.3f;
	/// <summary>
	/// The harness ends this far below the hatch (the open bay in the belly), in the aircraft's frame:
	/// the player's head just under the opening as the view goes black. The camera stays outside the
	/// airframe, which has no interior to show.
	/// </summary>
	public const float BelowHatch = 0.9f;

	/// <summary>
	/// The hatch <paramref name="behindCatch"/> metres behind and <paramref name="aboveCatch"/> above the
	/// yoke lock, in the climbing aircraft's frame, <paramref name="towTime"/> seconds after the catch.
	/// </summary>
	public static Vector3 Hatch(FultonFlightPlan plan, float behindCatch, float aboveCatch, float towTime)
	{
		Frame(plan, towTime, out Vector3 forward, out Vector3 up);
		return plan.AircraftPointAt(towTime) + up * aboveCatch - forward * behindCatch;
	}

	/// <summary>The harness <paramref name="winchTime"/> seconds into the winch.</summary>
	public static Vector3 Harness(FultonFlightPlan plan, float behindCatch, float aboveCatch, float winchTime)
	{
		float start = plan.Tuning.TowSeconds;
		float t = Math.Clamp(winchTime, 0f, Seconds);
		Vector3 fromAircraft = plan.Evaluate(start).Harness - plan.AircraftPointAt(start);
		float towTime = start + t;
		Frame(plan, towTime, out Vector3 forward, out Vector3 up);
		Vector3 aircraft = plan.AircraftPointAt(towTime);
		Vector3 toHatch = Hatch(plan, behindCatch, aboveCatch, towTime) - up * BelowHatch - aircraft;
		// Held relative to the aircraft, reeled in along a straight line: smooth at both ends. The
		// harness also keeps the speed it had relative to the aircraft at the end of the tow (still
		// rising toward it), in a term that starts with that speed and is gone at the hatch, so the
		// reel-in starts without a jolt.
		float u = t / Seconds;
		float left = 1f - u;
		Vector3 carried = CarriedVelocity(plan, toHatch - fromAircraft, forward, up) * (t * left * left * left);
		return aircraft + Vector3.Lerp(fromAircraft, toHatch, SmootherStep(u)) + carried;
	}

	/// <summary>
	/// How fast an axis may carry on toward where it ends, as a multiple of the distance it has left
	/// over <see cref="Seconds"/>: with the carried term c t (1 - t/T)^3 beside the smootherstep, an
	/// axis that has D to go moves only toward its end, and never past it, while c T is at most
	/// 7.5 D. (The (1 - t/T)^3 is what keeps the end itself from being passed: it dies away faster than
	/// the distance left.)
	/// </summary>
	public const float MaxCarriedTowardEnd = 7.5f;

	/// <summary>
	/// The harness's speed relative to the aircraft as the tow ends, which the reel-in carries on
	/// with, in the aircraft's forward and up only, and never so fast up or forward that it would take
	/// the harness higher or further forward than both where the tow left it and where the winch ends
	/// (into the airframe): still rising fast toward the aircraft at the end of a short tow, it is held
	/// to <see cref="MaxCarriedTowardEnd"/>; already above or ahead of the end, it does not go on up or
	/// forward at all. Falling back or dropping away it carries on, and turns back.
	/// </summary>
	private static Vector3 CarriedVelocity(FultonFlightPlan plan, Vector3 travel, Vector3 forward, Vector3 up)
	{
		float start = plan.Tuning.TowSeconds;
		Vector3 relative = plan.Evaluate(start).HarnessVelocity - FultonFlightPlanner.AircraftVelocity(plan.Tuning, start);
		return forward * CarriedAtMost(Vector3.Dot(relative, forward), Vector3.Dot(travel, forward)) +
		       up * CarriedAtMost(Vector3.Dot(relative, up), Vector3.Dot(travel, up));
	}

	private static float CarriedAtMost(float speed, float travel) => Math.Min(speed, Math.Max(0f, MaxCarriedTowardEnd * travel / Seconds));

	/// <summary>Black over the view, 0 to 1, <paramref name="winchTime"/> seconds into the winch.</summary>
	public static float Fade(float winchTime)
	{
		float u = (winchTime - (Seconds - FadeSeconds)) / FadeSeconds;
		u = Math.Clamp(u, 0f, 1f);
		return u * u * (3f - 2f * u);
	}

	private static void Frame(FultonFlightPlan plan, float towTime, out Vector3 forward, out Vector3 up)
	{
		Vector3 v = FultonFlightPlanner.AircraftVelocity(plan.Tuning, towTime);
		forward = v.LengthSquared() > 1e-6f ? Vector3.Normalize(v) : Vector3.UnitZ;
		// The aircraft only pitches (it flies the site's +Z): up is forward turned 90 degrees in the Y-Z plane.
		up = new Vector3(0f, forward.Z, -forward.Y);
	}

	private static float SmootherStep(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * x * (x * (6f * x - 15f) + 10f);
	}
}

/// <summary>
/// Where the harness is through the whole ride after the catch, in the site frame: the planned tow,
/// the winch up to the hatch, then riding there until the raid ends. The sequence carries the player
/// along it, the site check clears it, and the body on the line hangs from it (FultonDangle).
/// </summary>
public static class FultonRidePath
{
	/// <summary>
	/// Half the span over which the ride crosses from the tow to the winch on a cubic, at the least. In
	/// the default tunings the winch starts at the speed the tow left the harness with; in hard ones (a
	/// sharp lift with a slow climb, where the tow swings the harness up past the end of the reel) the
	/// winch has to start slower, so as not to carry it into the airframe, and the player, the camera
	/// and the body on the line take that change up over the crossing instead of in one frame.
	/// </summary>
	public const float HandOverBlendSeconds = 0.12f;

	/// <summary>
	/// The most the crossing itself changes the harness's speed by, per second (m/s², about 7.6 g): where
	/// the winch starts more than 18 m/s slower than the tow left the harness, the crossing is longer
	/// (<see cref="HandOver"/>), up to <see cref="MaxHandOverBlendSeconds"/> either side.
	/// </summary>
	public const float HandOverMostAcceleration = 75f;

	/// <summary>The longest the crossing gets, either side of the hand-over (tows last 4 s or more).</summary>
	public const float MaxHandOverBlendSeconds = 0.5f;

	/// <summary>
	/// Half the span of this ride's crossing from the tow to the winch: <see cref="HandOverBlendSeconds"/>,
	/// or longer where the change in speed it takes up is larger (<see cref="HandOverMostAcceleration"/>).
	/// </summary>
	public static float HandOver(FultonFlightPlan plan, FultonAirframe airframe)
	{
		float tow = plan.Tuning.TowSeconds;
		const float e = 1e-3f;
		Vector3 winch = (Winch(plan, airframe, tow + e) - Winch(plan, airframe, tow)) / e;
		float jump = Vector3.Distance(plan.Evaluate(tow).HarnessVelocity, winch);
		return Math.Min(MaxHandOverBlendSeconds, Math.Max(HandOverBlendSeconds, jump / (2f * HandOverMostAcceleration)));
	}

	/// <summary>
	/// The harness <paramref name="time"/> seconds after the catch: on the tow, then reeled up to
	/// the hatch, then riding there (FultonWinch), crossing from the tow to the winch over
	/// <see cref="HandOver"/> either side of the hand-over.
	/// </summary>
	public static Vector3 HarnessAt(FultonFlightPlan plan, FultonAirframe airframe, float time) =>
		Ride(plan, airframe, time, false);

	/// <summary>
	/// The same path with a continuous velocity, for what hangs from it: the tow between the plan's
	/// samples is a cubic through their positions and velocities rather than straight segments.
	/// </summary>
	public static Vector3 SmoothHarnessAt(FultonFlightPlan plan, FultonAirframe airframe, float time) =>
		Ride(plan, airframe, time, true);

	private static Vector3 Ride(FultonFlightPlan plan, FultonAirframe airframe, float time, bool smooth)
	{
		float tow = plan.Tuning.TowSeconds;
		float blend = Math.Abs(time - tow) < MaxHandOverBlendSeconds ? HandOver(plan, airframe) : 0f;
		if (Math.Abs(time - tow) < blend && tow > 2f * blend)
		{
			const float e = 1e-3f;
			float from = tow - blend;
			float to = tow + blend;
			Vector3 v0 = (Tow(plan, from + e, smooth) - Tow(plan, from - e, smooth)) / (2f * e);
			Vector3 v1 = (Winch(plan, airframe, to + e) - Winch(plan, airframe, to - e)) / (2f * e);
			return Hermite(Tow(plan, from, smooth), v0, Winch(plan, airframe, to), v1, to - from, (time - from) / (to - from));
		}

		return time <= tow ? Tow(plan, time, smooth) : Winch(plan, airframe, time);
	}

	private static Vector3 Tow(FultonFlightPlan plan, float time, bool smooth)
	{
		if (!smooth || time <= 0f || plan.Samples.Length < 2)
		{
			return plan.Evaluate(time).Harness;
		}

		float h = plan.SampleInterval;
		int i = Math.Min((int)(time / h), plan.Samples.Length - 2);
		FultonFlightSample a = plan.Samples[i];
		FultonFlightSample b = plan.Samples[i + 1];
		return Hermite(a.Harness, a.HarnessVelocity, b.Harness, b.HarnessVelocity, h, Math.Clamp((time - a.Time) / h, 0f, 1f));
	}

	private static Vector3 Winch(FultonFlightPlan plan, FultonAirframe airframe, float time)
	{
		float tow = plan.Tuning.TowSeconds;
		if (time <= tow + FultonWinch.Seconds)
		{
			return FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, time - tow);
		}

		// Held at the end of the winch, relative to the aircraft.
		Vector3 end = FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, FultonWinch.Seconds);
		return end + (plan.AircraftPointAt(time) - plan.AircraftPointAt(tow + FultonWinch.Seconds));
	}

	/// <summary>The cubic from p0 (velocity v0) to p1 (velocity v1) over <paramref name="span"/> seconds, at fraction s.</summary>
	private static Vector3 Hermite(Vector3 p0, Vector3 v0, Vector3 p1, Vector3 v1, float span, float s)
	{
		float s2 = s * s;
		float s3 = s2 * s;
		return p0 * (2f * s3 - 3f * s2 + 1f) + v0 * (span * (s3 - 2f * s2 + s)) + p1 * (-2f * s3 + 3f * s2) + v1 * (span * (s3 - s2));
	}
}
