using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The steps of one hoist pickup.</summary>
public enum HoistPhase
{
	/// <summary>The cable pays out from the pulley to the hook's waiting height.</summary>
	Lowering,

	/// <summary>The hook waits at waist height for the player to clip on.</summary>
	Ready,

	/// <summary>The player clipped on: the hook goes to the chest and the cable takes the weight.</summary>
	TakingUp,

	/// <summary>The crew winches the player up to the cabin door.</summary>
	Lifting,

	/// <summary>The player is at the door and the extraction was called.</summary>
	Aboard,

	/// <summary>The pickup ended without a rider: the hook reels in.</summary>
	Retracting,

	/// <summary>Nothing left to do.</summary>
	Closed,
}

/// <summary>
/// Numbers and rules for the hoist pickup on the UH-60 extraction, free of Unity so they can be
/// tested: where the hoist sits on the helicopter, how the cable pays out, how fast the crew
/// winches the player up, when the player is close enough to clip on, and when the ground under
/// the hoist is good enough to lower the hook onto.
/// </summary>
public static class HoistPolicy
{
	/// <summary>The helicopter's body bone. Both looks (the UH-60 and the HH-60 add-on) hang on it.</summary>
	public const string BodyBoneName = "b_vhc_main";

	// The pulley at the end of the hoist boom, in the body bone's frame (x right, y up, z forward):
	// over the right cabin door, clear of both helicopter bodies and of a hanging player. The same
	// point served the earlier local rope add-on on both looks.
	public const float PulleyRight = 2.35f;
	public const float PulleyUp = 2.10f;
	public const float PulleyForward = 1.10f;

	/// <summary>The boom runs out from the cabin roof (this far right of the centre line) to the pulley.</summary>
	public const float BoomRootRight = 1.20f;

	/// <summary>The hook waits this far above the ground (waist height).</summary>
	public const float HookRestHeight = 1.0f;

	/// <summary>The cable pays out at this speed (m/s).</summary>
	public const float LowerSpeed = 2.5f;

	/// <summary>The winch takes this long to reach full speed, and to stop.</summary>
	public const float LowerRampSeconds = 0.7f;

	/// <summary>Clip-on reach: horizontal distance from the hook to the player.</summary>
	public const float ClipReach = 1.6f;

	/// <summary>Clip-on reach: height difference from the hook to the player's waist.</summary>
	public const float ClipHeightReach = 1.5f;

	/// <summary>The player's waist above the feet, for the clip-on reach.</summary>
	public const float WaistHeight = 1.0f;

	/// <summary>After the click, the hook goes to the chest and the cable takes the weight in this time.</summary>
	public const float TakeUpSeconds = 0.8f;

	/// <summary>The hook clips on at the chest: this high above the feet.</summary>
	public const float ChestRingHeight = 1.30f;

	/// <summary>The hook clips on this far in front of the player's centre line.</summary>
	public const float ChestRingForward = 0.20f;

	/// <summary>The hook clips on this far right of the player's centre line, so the cable runs past the face.</summary>
	public const float ChestRingRight = 0.16f;

	/// <summary>The slowest winch speed (m/s). The lift takes the extraction time inside these limits.</summary>
	public const float MinLiftSpeed = 0.8f;

	/// <summary>The fastest winch speed (m/s).</summary>
	public const float MaxLiftSpeed = 3.0f;

	/// <summary>The lift time when the extraction time is not usable.</summary>
	public const float DefaultLiftSeconds = 10f;

	/// <summary>The winch takes at most this long to reach full speed during the lift.</summary>
	public const float LiftRampSeconds = 0.8f;

	/// <summary>The hook stops this far below the pulley: the player is then beside the cabin door.</summary>
	public const float TopGap = 0.6f;

	/// <summary>The shortest cable the hoist accepts, from the pulley to the hook at rest.</summary>
	public const float MinCable = 3f;

	/// <summary>The longest cable the hoist accepts.</summary>
	public const float MaxCable = 45f;

	/// <summary>The ground under the hoist must be within this height of the landing point.</summary>
	public const float LevelTolerance = 3f;

	/// <summary>
	/// The helicopter waits at most this long beyond its window while the hoist works: the longest
	/// lowering, the longest clip-on the settings allow (HoistClipOn.MaxSeconds), the slowest lift of the
	/// longest cable and the wait at the door fit inside it.
	/// </summary>
	public const float MaxDepartureHoldSeconds = 115f;

	/// <summary>The raid should end this soon after the extraction at the door; if not, the player is set down.</summary>
	public const float AboardTimeoutSeconds = 20f;

	/// <summary>The hook reels in this fast when the pickup ends without a rider (m/s).</summary>
	public const float RetractSpeed = 6f;

	/// <summary>A pulley that moves faster than this (m/s) means the helicopter left or was moved: the pickup stops.</summary>
	public const float MaxPulleySpeed = 25f;

	/// <summary>The player's start offset from under the pulley goes to zero over this part of the lift.</summary>
	public const float CentringFraction = 0.4f;

	/// <summary>... but over no more than this time.</summary>
	public const float MaxCentringSeconds = 3f;

	/// <summary>The part of the start offset that becomes a free swing.</summary>
	public const float SwingFromOffset = 0.3f;

	/// <summary>The swing amplitude halves in this time (the crew steadies the cable).</summary>
	public const float SwingHalfLifeSeconds = 2.5f;

	/// <summary>The swing never takes the hook further than this from under the pulley.</summary>
	public const float MaxSwingOffset = 0.6f;

	/// <summary>Gravity for the swing (m/s²).</summary>
	public const float Gravity = 9.81f;

	/// <summary>The exit name EFT records, the same as the ground extraction's.</summary>
	public const string ExitName = "UH-60 Black Hawk";

	/// <summary>
	/// How long the winch takes to lift <paramref name="liftLength"/> metres: the extraction time,
	/// kept so that the winch's full speed (after its start-up) stays between
	/// <see cref="MinLiftSpeed"/> and <see cref="MaxLiftSpeed"/>.
	/// </summary>
	public static float LiftSeconds(float liftLength, float extractSeconds)
	{
		if (!IsFinite(liftLength) || liftLength <= 0f)
		{
			return 0f;
		}

		float seconds = IsFinite(extractSeconds) && extractSeconds > 0f ? extractSeconds : DefaultLiftSeconds;
		float fastest = LiftSecondsAtSpeed(liftLength, MaxLiftSpeed);
		float slowest = LiftSecondsAtSpeed(liftLength, MinLiftSpeed);
		return Math.Min(Math.Max(seconds, fastest), slowest);
	}

	/// <summary>
	/// The lift time whose full speed is <paramref name="speed"/>, with the lift's start-up of
	/// <see cref="LiftRampSeconds"/> (cut to a third of a short lift, as in <see cref="LiftedLength"/>).
	/// </summary>
	public static float LiftSecondsAtSpeed(float liftLength, float speed)
	{
		if (!IsFinite(liftLength) || liftLength <= 0f || !IsFinite(speed) || speed <= 0f)
		{
			return 0f;
		}

		float cruise = liftLength / speed;
		return cruise >= 2f * LiftRampSeconds ? cruise + LiftRampSeconds : 1.5f * cruise;
	}

	/// <summary>How long the cable takes to pay out <paramref name="length"/> metres.</summary>
	public static float LowerSeconds(float length)
	{
		return TrapezoidSecondsForSpeed(length, LowerSpeed, LowerRampSeconds);
	}

	/// <summary>How far the cable has paid out <paramref name="elapsed"/> seconds after it started.</summary>
	public static float LoweredLength(float elapsed, float length)
	{
		float seconds = LowerSeconds(length);
		return TrapezoidPosition(elapsed, length, seconds, LowerRampSeconds);
	}

	/// <summary>How far the winch has lifted <paramref name="elapsed"/> seconds into a lift of <paramref name="liftSeconds"/>.</summary>
	public static float LiftedLength(float elapsed, float liftLength, float liftSeconds)
	{
		return TrapezoidPosition(elapsed, liftLength, liftSeconds, Math.Min(LiftRampSeconds, liftSeconds / 3f));
	}

	/// <summary>The time a ramp-cruise-ramp motion at <paramref name="speed"/> takes for <paramref name="distance"/>.</summary>
	public static float TrapezoidSecondsForSpeed(float distance, float speed, float rampSeconds)
	{
		if (!IsFinite(distance) || distance <= 0f || !IsFinite(speed) || speed <= 0f)
		{
			return 0f;
		}

		float ramp = IsFinite(rampSeconds) && rampSeconds > 0f ? rampSeconds : 0f;
		if (distance >= speed * ramp)
		{
			return distance / speed + ramp;
		}

		// Too short to reach full speed: a triangle with the same acceleration.
		float acceleration = ramp > 0f ? speed / ramp : float.PositiveInfinity;
		return 2f * (float)Math.Sqrt(distance / acceleration);
	}

	/// <summary>
	/// Position on a ramp-cruise-ramp motion over <paramref name="distance"/> that takes exactly
	/// <paramref name="duration"/>, with ramps of <paramref name="rampSeconds"/> (cut to a third of
	/// the duration). Starts and ends at rest; clamped to [0, distance].
	/// </summary>
	public static float TrapezoidPosition(float elapsed, float distance, float duration, float rampSeconds)
	{
		if (!IsFinite(distance) || distance <= 0f)
		{
			return 0f;
		}

		if (!IsFinite(duration) || duration <= 0f || !IsFinite(elapsed) || elapsed >= duration)
		{
			return distance;
		}

		if (elapsed <= 0f)
		{
			return 0f;
		}

		float ramp = IsFinite(rampSeconds) ? Math.Max(0f, Math.Min(rampSeconds, duration / 3f)) : 0f;
		float cruise = distance / (duration - ramp);
		if (ramp <= 0f)
		{
			return Math.Min(distance, cruise * elapsed);
		}

		float acceleration = cruise / ramp;
		float position;
		if (elapsed < ramp)
		{
			position = 0.5f * acceleration * elapsed * elapsed;
		}
		else if (elapsed <= duration - ramp)
		{
			position = 0.5f * cruise * ramp + cruise * (elapsed - ramp);
		}
		else
		{
			float left = duration - elapsed;
			position = distance - 0.5f * acceleration * left * left;
		}

		return Math.Max(0f, Math.Min(distance, position));
	}

	/// <summary>
	/// Whether the player can clip on: within <see cref="ClipReach"/> of the hook across the ground
	/// and within <see cref="ClipHeightReach"/> of it in height (from the waist).
	/// </summary>
	public static bool IsWithinClipReach(float horizontalDistance, float hookAboveWaist)
	{
		return IsFinite(horizontalDistance) && IsFinite(hookAboveWaist) &&
		       horizontalDistance >= 0f && horizontalDistance <= ClipReach &&
		       Math.Abs(hookAboveWaist) <= ClipHeightReach;
	}

	/// <summary>
	/// Checks the ground the hook would go down to. <paramref name="cableLength"/> is then the cable
	/// from the pulley to the hook at rest. False, with a reason, when the ground is not at the
	/// landing point's level or the cable would be too short or too long.
	/// </summary>
	public static bool TryAcceptGround(float pulleyY, float groundY, float landingY, out float cableLength, out string reason)
	{
		cableLength = 0f;
		if (!IsFinite(pulleyY) || !IsFinite(groundY) || !IsFinite(landingY))
		{
			reason = "no ground under the hoist";
			return false;
		}

		float level = groundY - landingY;
		if (Math.Abs(level) > LevelTolerance)
		{
			reason = level > 0f
				? $"the ground under the hoist is {level:0.0} m above the landing point"
				: $"the ground under the hoist is {-level:0.0} m below the landing point";
			return false;
		}

		float cable = pulleyY - (groundY + HookRestHeight);
		if (cable < MinCable)
		{
			reason = $"the helicopter hovers too low for the hoist ({cable:0.0} m of cable)";
			return false;
		}

		if (cable > MaxCable)
		{
			reason = $"the helicopter hovers too high for the hoist ({cable:0.0} m of cable)";
			return false;
		}

		cableLength = cable;
		reason = string.Empty;
		return true;
	}

	/// <summary>
	/// Whether the helicopter waits for the hoist in this step (the hold time is counted by the
	/// caller): while the cable goes down, while it carries the player, and at the door while it
	/// holds the player there until the raid ends (<paramref name="holdingAtDoor"/>).
	/// </summary>
	public static bool HoldsDeparture(HoistPhase phase, float heldSeconds, bool holdingAtDoor)
	{
		bool working = phase == HoistPhase.Lowering || phase == HoistPhase.TakingUp || phase == HoistPhase.Lifting ||
		               (phase == HoistPhase.Aboard && holdingAtDoor);
		return working && IsFinite(heldSeconds) && heldSeconds < MaxDepartureHoldSeconds;
	}

	/// <summary>The part of the player's start offset that is left <paramref name="elapsed"/> seconds into the lift.</summary>
	public static float CentringLeft(float elapsed, float liftSeconds)
	{
		float span = Math.Min(MaxCentringSeconds, Math.Max(0.1f, liftSeconds * CentringFraction));
		if (!IsFinite(elapsed) || elapsed >= span)
		{
			return 0f;
		}

		if (elapsed <= 0f)
		{
			return 1f;
		}

		float u = elapsed / span;
		// Smoothstep down from 1 to 0.
		return 1f - u * u * (3f - 2f * u);
	}

	/// <summary>The rate that halves the swing in <see cref="SwingHalfLifeSeconds"/> (per second, on the velocity).</summary>
	public static float SwingDamping => 2f * (float)Math.Log(2.0) / SwingHalfLifeSeconds;

	/// <summary>
	/// Advances a small pendulum swing of the hook under the pulley: horizontal offset (x, z) and its
	/// velocity, on a cable of <paramref name="length"/>. Damped and kept inside
	/// <see cref="MaxSwingOffset"/>. Small steps keep it stable on a short cable at a low frame rate.
	/// </summary>
	public static void StepSwing(ref float x, ref float z, ref float velocityX, ref float velocityZ, float length, float deltaTime)
	{
		if (!IsFinite(x) || !IsFinite(z) || !IsFinite(velocityX) || !IsFinite(velocityZ))
		{
			x = z = velocityX = velocityZ = 0f;
			return;
		}

		if (!IsFinite(deltaTime) || deltaTime <= 0f)
		{
			return;
		}

		float cable = IsFinite(length) ? Math.Max(0.5f, length) : 0.5f;
		float stiffness = Gravity / cable;
		float damping = SwingDamping;
		float remaining = Math.Min(deltaTime, 0.25f);
		while (remaining > 0f)
		{
			float step = Math.Min(remaining, 1f / 120f);
			remaining -= step;
			velocityX += (-stiffness * x - damping * velocityX) * step;
			velocityZ += (-stiffness * z - damping * velocityZ) * step;
			x += velocityX * step;
			z += velocityZ * step;
		}

		float limit = Math.Min(MaxSwingOffset, 0.8f * cable);
		float size = (float)Math.Sqrt(x * x + z * z);
		if (size > limit)
		{
			float scale = limit / size;
			x *= scale;
			z *= scale;
			// Moving outward at the limit: drop that part of the velocity.
			float outward = (velocityX * x + velocityZ * z) / limit;
			if (outward > 0f)
			{
				velocityX -= outward * x / limit;
				velocityZ -= outward * z / limit;
			}
		}
	}

	/// <summary>
	/// The cable width at a distance from the camera: the true width, or wider far away so it stays
	/// visible (about two pixels at 1080p), but never wider than <paramref name="maximum"/>.
	/// </summary>
	public static float CableWidth(float cameraDistance, float trueWidth, float maximum)
	{
		if (!IsFinite(cameraDistance) || cameraDistance < 0f)
		{
			return trueWidth;
		}

		return Math.Min(maximum, Math.Max(trueWidth, cameraDistance * 0.0016f));
	}

	public static bool IsFinite(float value)
	{
		return !float.IsNaN(value) && !float.IsInfinity(value);
	}
}
