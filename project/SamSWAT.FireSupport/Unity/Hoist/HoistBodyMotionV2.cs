using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The v2 hoist pose's motion, one rider (<see cref="HoistBodyPoseV2"/>): what keeps the hanging body from looking
/// frozen, in pure maths so the tests and the preview step it the same way as the game.
/// <list type="bullet">
/// <item>Sway: the body is a pendulum about the ring (its centre of mass <see cref="HoistBalance.ComBelowRing"/>
/// under it, its own radius of gyration), driven by the hook's horizontal acceleration (the cable's swing, the
/// helicopter's drift) and a light gust, lightly damped, so it swings a little behind the hook and settles.</item>
/// <item>Turn: the body's facing follows the look past <see cref="HoistBodyPose.FreeTurnDegrees"/> as before, but
/// through a damped spring (a hanging body turns, overshoots a little and settles), plus a slow idle drift on the cable.</item>
/// <item>Weight: the shins trail the sway (they hang from the knees), and the slack left hand hangs from the shoulder
/// on a spring, so the arm swings after the body.</item>
/// </list>
/// </summary>
public sealed class HoistBodyMotionV2
{
	/// <summary>Damping of the sway, as a share of critical (light: a few swings before it settles).</summary>
	public const float SwayDamping = 0.10f;

	/// <summary>The sway never takes the body further than this from its balance, degrees.</summary>
	public const float MaxSway = 15f;

	/// <summary>The hook's acceleration is smoothed over this long (s) and never taken above this (m/s²).</summary>
	public const float AccelSmoothing = 0.06f;
	public const float MaxAccel = 8f;

	/// <summary>A hook that moves further than this in one frame was moved, not swung: the motion starts again from it (m).</summary>
	public const float JumpDistance = 1.5f;

	/// <summary>The light gust on the body (m/s² at the pivot, two slow waves on each axis).</summary>
	public const float GustAccel = 0.22f;

	/// <summary>The turn on the cable: the spring's own rate (rad/s) and damping (share of critical: about 20 % overshoot).</summary>
	public const float TurnRate = 2.2f;
	public const float TurnDamping = 0.45f;

	/// <summary>The slow idle turn on the cable, degrees.</summary>
	public const float IdleTurn = 3f;

	/// <summary>How long the shins take to follow the body's sway, s.</summary>
	public const float LegLag = 0.22f;

	/// <summary>The slack hand's spring: its rate (rad/s) and damping (share of critical).</summary>
	public const float HandRate = 8f;
	public const float HandDamping = 0.4f;

	/// <summary>The integration step is never longer than this (s): stable on a slow frame.</summary>
	public const float MaxStep = 1f / 120f;

	private const float Gravity = 9.81f;
	private const float Deg = MathF.PI / 180f;

	private readonly float _omegaPitch;
	private readonly float _omegaRoll;
	private float _pitchVelocity;
	private float _rollVelocity;
	private float _turnTarget;
	private float _turnVelocity;
	private Vector3 _handVelocity;
	private bool _hasHook;
	private Vector3 _lastHook;
	private Vector3 _hookVelocity;
	private Vector3 _hookAccel;
	private bool _hasShoulder;
	private Vector3 _shoulder;
	private float _time;

	public HoistBodyMotionV2(HoistBalance balance, float yaw)
	{
		Balance = balance;
		Yaw = Wrap(float.IsFinite(yaw) ? yaw : 0f);
		_turnTarget = Yaw;
		float d = Math.Clamp(balance.ComBelowRing, 0.2f, 1.2f);
		_omegaPitch = Omega(d, balance.GyrationPitch);
		_omegaRoll = Omega(d, balance.GyrationRoll);
	}

	/// <summary>The balance the sway is about.</summary>
	public HoistBalance Balance { get; private set; }

	/// <summary>The way the body faces now (Unity's yaw, degrees).</summary>
	public float Yaw { get; private set; }

	/// <summary>The sway on top of the balance: lying back more (positive) or less, and the roll, degrees.</summary>
	public float Pitch { get; private set; }
	public float Roll { get; private set; }

	/// <summary>The sway as the shins follow it (a moment behind), degrees.</summary>
	public float LagPitch { get; private set; }
	public float LagRoll { get; private set; }

	/// <summary>Where the slack left fist is (world), once the shoulder has been seen.</summary>
	public Vector3 HandLeft { get; private set; }
	public bool HasHand { get; private set; }

	/// <summary>The sway's own period fore and aft, s.</summary>
	public float SwayPeriod => 2f * MathF.PI / _omegaPitch;

	/// <summary>Holds the body still at a lean and roll (the balance search), with no sway on it.</summary>
	internal void Rest(float pitch, float roll)
	{
		Balance = new HoistBalance(pitch, roll, Balance.ComBelowRing, Balance.GyrationPitch, Balance.GyrationRoll, Balance.LinkShift, Balance.Hold);
		Pitch = Roll = LagPitch = LagRoll = 0f;
	}

	/// <summary>
	/// Advances the motion by <paramref name="dt"/> seconds with the hook's top at <paramref name="hookTop"/> (world) and the
	/// player looking along <paramref name="lookYaw"/> (degrees).
	/// </summary>
	public void Step(Vector3 hookTop, float lookYaw, float dt)
	{
		if (!float.IsFinite(dt) || dt <= 0f || !Finite(hookTop))
		{
			return;
		}

		dt = MathF.Min(dt, 0.25f);
		if (!_hasHook || Vector3.Distance(hookTop, _lastHook) > JumpDistance)
		{
			_hasHook = true;
			_lastHook = hookTop;
			_hookVelocity = Vector3.Zero;
			_hookAccel = Vector3.Zero;
		}
		else
		{
			Vector3 velocity = (hookTop - _lastHook) / dt;
			Vector3 accel = (velocity - _hookVelocity) / dt;
			accel.Y = 0f;
			if (accel.Length() > MaxAccel * 4f)
			{
				accel = Vector3.Zero; // a hitch in the frame times, not a swing
			}

			_hookVelocity = velocity;
			_lastHook = hookTop;
			_hookAccel += (accel - _hookAccel) * (1f - MathF.Exp(-dt / AccelSmoothing));
			if (_hookAccel.Length() > MaxAccel)
			{
				_hookAccel = Vector3.Normalize(_hookAccel) * MaxAccel;
			}
		}

		// The facing the body turns toward: the look past the free range, as the original pose (its smooth follow).
		_turnTarget = HoistBodyPose.FollowYaw(_turnTarget, lookYaw, dt);
		float remaining = dt;
		while (remaining > 1e-6f)
		{
			float h = MathF.Min(remaining, MaxStep);
			remaining -= h;
			_time += h;
			Integrate(h);
		}
	}

	/// <summary>
	/// No sway from this step's hook motion (the clip-on: the hand moves the hook, the cable does not swing the body yet). The
	/// facing keeps following the look; the hook's speed is measured afresh from the next step.
	/// </summary>
	public void Calm()
	{
		Pitch = Roll = LagPitch = LagRoll = 0f;
		_pitchVelocity = _rollVelocity = 0f;
		_hasHook = false;
		_hookAccel = Vector3.Zero;
	}

	/// <summary>The posed body's left shoulder this frame (world): the slack hand hangs from it from the next step.</summary>
	public void SeeShoulder(Vector3 shoulder)
	{
		if (!Finite(shoulder))
		{
			return;
		}

		_shoulder = shoulder;
		_hasShoulder = true;
		if (!HasHand)
		{
			SettleHand(shoulder);
		}
	}

	/// <summary>Puts the slack hand where it hangs at rest from <paramref name="shoulder"/>, not moving.</summary>
	public void SettleHand(Vector3 shoulder)
	{
		if (!Finite(shoulder))
		{
			return;
		}

		_shoulder = shoulder;
		_hasShoulder = true;
		HandLeft = HoistBodyPoseV2.SlackHandTarget(shoulder, Yaw);
		_handVelocity = Vector3.Zero;
		HasHand = true;
	}

	private void Integrate(float h)
	{
		// The hook's acceleration and a light gust, along the body's facing and its right.
		HoistBodyPoseV2.Flat(Yaw, out Vector3 facing, out Vector3 right);
		Vector3 gust = new Vector3(
			MathF.Sin(2f * MathF.PI * _time / 3.9f) + 0.5f * MathF.Sin(2f * MathF.PI * _time / 2.3f + 0.7f), 0f,
			MathF.Sin(2f * MathF.PI * _time / 4.7f + 2.1f) + 0.5f * MathF.Sin(2f * MathF.PI * _time / 2.9f + 0.3f)) * GustAccel;
		Vector3 a = _hookAccel + gust;
		float aForward = Vector3.Dot(a, facing);
		float aRight = Vector3.Dot(a, right);

		// A pendulum on a moving pivot (small angles): it settles where the pivot's pull and gravity balance. The pivot
		// pulled forward leaves the body behind it (less lean back); pulled right, what hangs below goes left (roll on).
		float wp = _omegaPitch, wr = _omegaRoll;
		float pitchAccel = -wp * wp * (Pitch * Deg + aForward / Gravity) - 2f * SwayDamping * wp * _pitchVelocity * Deg;
		float rollAccel = -wr * wr * (Roll * Deg - aRight / Gravity) - 2f * SwayDamping * wr * _rollVelocity * Deg;
		_pitchVelocity += pitchAccel / Deg * h;
		_rollVelocity += rollAccel / Deg * h;
		Pitch = Math.Clamp(Pitch + _pitchVelocity * h, -MaxSway, MaxSway);
		Roll = Math.Clamp(Roll + _rollVelocity * h, -MaxSway, MaxSway);
		if (MathF.Abs(Pitch) >= MaxSway)
		{
			_pitchVelocity = 0f;
		}

		if (MathF.Abs(Roll) >= MaxSway)
		{
			_rollVelocity = 0f;
		}

		float follow = 1f - MathF.Exp(-h / LegLag);
		LagPitch += (Pitch - LagPitch) * follow;
		LagRoll += (Roll - LagRoll) * follow;

		// The turn on the cable: a damped spring toward the target, with a slow idle drift on it.
		float idle = IdleTurn * (0.6f * MathF.Sin(2f * MathF.PI * _time / 9.3f) + 0.4f * MathF.Sin(2f * MathF.PI * _time / 5.9f + 1.3f));
		float off = HoistBodyPose.DeltaDegrees(Yaw, _turnTarget + idle);
		float turnAccel = TurnRate * TurnRate * off - 2f * TurnDamping * TurnRate * _turnVelocity;
		_turnVelocity = Math.Clamp(_turnVelocity + turnAccel * h, -HoistBodyPose.MaxTurnSpeed, HoistBodyPose.MaxTurnSpeed);
		Yaw = Wrap(Yaw + _turnVelocity * h);

		// The slack hand on its spring toward where it hangs from the shoulder, never out of the arm's reach.
		if (_hasShoulder && HasHand)
		{
			Vector3 target = HoistBodyPoseV2.SlackHandTarget(_shoulder, Yaw);
			Vector3 handAccel = HandRate * HandRate * (target - HandLeft) - 2f * HandDamping * HandRate * _handVelocity;
			_handVelocity += handAccel * h;
			HandLeft += _handVelocity * h;
			Vector3 reach = HandLeft - _shoulder;
			if (reach.Length() > HoistBodyPoseV2.LeftArmReach)
			{
				HandLeft = _shoulder + Vector3.Normalize(reach) * HoistBodyPoseV2.LeftArmReach;
				_handVelocity -= Vector3.Normalize(reach) * MathF.Max(0f, Vector3.Dot(_handVelocity, Vector3.Normalize(reach)));
			}
		}
	}

	/// <summary>A physical pendulum's rate: centre <paramref name="d"/> below the pivot, radius of gyration <paramref name="k"/> about the centre.</summary>
	private static float Omega(float d, float k)
	{
		float kk = float.IsFinite(k) ? Math.Clamp(k, 0.1f, 0.8f) : 0.3f;
		return MathF.Sqrt(Gravity * d / (kk * kk + d * d));
	}

	private static float Wrap(float degrees)
	{
		float d = degrees % 360f;
		return d < 0f ? d + 360f : d;
	}

	private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
