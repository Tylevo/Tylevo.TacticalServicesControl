using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The v2 hoist pose for the Fulton body solver (FultonBodySolver), next to the original
/// (<see cref="HoistBodyPose"/>, kept unchanged). The original pose turns the body to a fixed lean and
/// pins the harness ring 40 cm in front of the chest and 14 cm to the right; the body's centre of mass
/// then sits about 16 cm behind and 14 cm to the left of the cable, a hang no real body holds, and the
/// body stays rigid while the hook swings. v2 hangs the body as a weight does:
/// <list type="bullet">
/// <item>The lift point is the v2 harness's sternal master link (<see cref="RingInHarness"/>), close to
/// the chest and near the middle.</item>
/// <item>The lean and the roll are not set: <see cref="Balance"/> turns the body until its centre of
/// mass (a segment mass table on the posed bones, <see cref="CenterOfMass"/>) is straight under the
/// ring.</item>
/// <item>The thighs sit in the leg loops; the shins hang under the knees toward the ground and trail
/// the body's sway; the left arm hangs from the shoulder with weight; the right hand holds the hook (with the gun hold,
/// <see cref="HoistGunHold"/>: the right hand keeps the gun and the left holds the hook).</item>
/// <item>On top of the balance, <see cref="HoistBodyMotionV2"/> adds a damped pendulum sway about the
/// ring (driven by the hook's own motion), a slow damped turn on the cable and a little idle drift.</item>
/// </list>
/// Pure (System.Numerics, Unity's world axes: +X right, +Y up, +Z forward), so the tests solve it on
/// EFT's skeleton table.
/// </summary>
public static class HoistBodyPoseV2
{
	/// <summary>
	/// The v2 harness's master link (its top inside, where the hook's bow sits), in the harness frame at
	/// Spine3 (+X right, +Y up, +Z forward), m: on the sternum, a hand's breadth in front of the chest and
	/// a little right of the middle, so the cable rises just beside the face.
	/// build_hoist_assets_v2.py builds the link here (HARNESS_LINK_SEAT_V2).
	/// </summary>
	public static readonly Vector3 RingInHarness = new(0.025f, 0.05f, 0.29f);

	/// <summary>The ring in Spine3's own frame (what the solver pins on the ring target), as made.</summary>
	public static Vector3 RingInSpine3 => HoistBodyPose.InSpine3(RingInHarness);

	/// <summary>
	/// The link follows the sternal D-rings forward when the harness is fitted over armour (HoistHarnessProp: a plate
	/// carrier pushes the chest straps out), at most this far, m: the lift point then stays in front of the chest.
	/// </summary>
	public const float MaxLinkShift = 0.14f;

	/// <summary>The ring in Spine3's frame for a balance (the link moved by the fit, <see cref="HoistBalance.LinkShift"/>).</summary>
	public static Vector3 RingInSpine3For(in HoistBalance balance) => HoistBodyPose.InSpine3(RingInHarness + balance.LinkShift);

	/// <summary>A link shift kept forward and inside <see cref="MaxLinkShift"/> (harness frame).</summary>
	public static Vector3 ClampLinkShift(Vector3 shift)
	{
		float z = float.IsFinite(shift.Z) ? Math.Clamp(shift.Z, 0f, MaxLinkShift) : 0f;
		return new Vector3(0f, 0f, z);
	}

	/// <summary>
	/// How far each thigh sits forward of the body's line in the leg loops, degrees, and how far it turns
	/// out (the knees fall a little apart when the legs are slack). Not mirrored.
	/// </summary>
	public const float ThighForwardLeft = 28f;
	public const float ThighForwardRight = 20f;
	public const float ThighOutward = 5f;

	/// <summary>How far each shin hangs forward of straight down under its knee at rest, degrees.</summary>
	public const float ShinForwardLeft = 8f;
	public const float ShinForwardRight = 3f;

	/// <summary>The knee never bends less or more than this, degrees (the shins hang inside it).</summary>
	public const float KneeBendMin = 12f;
	public const float KneeBendMax = 105f;

	/// <summary>The balanced lean and roll are kept inside these limits, degrees.</summary>
	public const float MaxPitch = 50f;
	public const float MinPitch = -10f;
	public const float MaxRoll = 25f;

	/// <summary>
	/// The slack left hand: its fist this far below the shoulder (m), a little forward and out; the fingers
	/// half open, the thumb loose.
	/// </summary>
	public const float LeftHandDrop = 0.535f;
	public const float LeftHandForward = 0.06f;
	public const float LeftHandOut = 0.05f;
	public const float LeftHandCurl = 0.35f;
	public const float LeftThumbWrap = 0.25f;

	/// <summary>Where the slack left elbow points, in the chest's frame (+X right, +Y up, +Z forward): back and a little out.</summary>
	public static readonly Vector3 LeftElbowPole = new(-0.3f, -0.25f, -1f);

	/// <summary>
	/// The right fist's centre along the cable from the hook's top, m: round the hook's painted weight, at the chin (the
	/// original pose holds the bumper's neck, higher).
	/// </summary>
	public const float RightHandAboveHookTop = -0.125f;

	/// <summary>The left arm reaches at most this far from the shoulder to the fist's centre, m.</summary>
	public const float LeftArmReach = 0.56f;

	/// <summary>The pose's key: the spine slumps a little in the harness, the shoulders drop, the right fist closed, the feet slack.</summary>
	public static readonly FultonBodyKey Key = new(spineFlex: 9f, clavicleRaise: 4f, clavicleForward: 6f, fingerCurl: 1f, thumbWrap: 1f,
		elbowOut: 0.25f, footPoint: 30f, toeCurl: 6f);

	/// <summary>
	/// The body frame (+X right, +Y up the body, +Z the way it faces) for a rider facing <paramref name="yawDegrees"/>
	/// (Unity's yaw), lying back <paramref name="pitchDegrees"/> about the right and rolled <paramref name="rollDegrees"/>
	/// about the way it faces (positive: the body's up toward its right, so what hangs below goes left).
	/// </summary>
	public static Quaternion BodyFrame(float yawDegrees, float pitchDegrees, float rollDegrees)
	{
		float yaw = Finite(yawDegrees) * Deg;
		float pitch = Math.Clamp(Finite(pitchDegrees), MinPitch - 20f, MaxPitch + 20f) * Deg;
		float roll = Math.Clamp(Finite(rollDegrees), -MaxRoll - 20f, MaxRoll + 20f) * Deg;
		var facing = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
		var right = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
		Vector3 up = Vector3.UnitY * MathF.Cos(pitch) - facing * MathF.Sin(pitch);
		Vector3 forward = Vector3.UnitY * MathF.Sin(pitch) + facing * MathF.Cos(pitch);
		Vector3 rolledUp = up * MathF.Cos(roll) + right * MathF.Sin(roll);
		Vector3 rolledRight = right * MathF.Cos(roll) - up * MathF.Sin(roll);
		return FultonBodyMath.Basis(rolledRight, rolledUp, forward);
	}

	/// <summary>
	/// The body's centre of mass from the posed bones (world): a segment mass table (head and neck, chest, belly, hips,
	/// upper arms, forearms, hands, thighs, shins, feet), each segment's centre along its bones.
	/// </summary>
	public static Vector3 CenterOfMass(FultonBodyOutput o, HoistHandHold hold = HoistHandHold.CableRight)
	{
		Vector3 sum = Vector3.Zero;
		float mass = 0f;
		foreach ((float m, Vector3 p) in Segments(o, hold))
		{
			sum += m * p;
			mass += m;
		}

		return mass > 0f ? sum / mass : o.PelvisPosition;
	}

	/// <summary>
	/// The body's radius of gyration about its centre of mass for a turn about <paramref name="axis"/> (world, unit), m:
	/// with the centre's distance from the ring, the pendulum's own period (<see cref="HoistBodyMotionV2"/>).
	/// </summary>
	public static float Gyration(FultonBodyOutput o, Vector3 com, Vector3 axis, HoistHandHold hold = HoistHandHold.CableRight)
	{
		float sum = 0f, mass = 0f;
		foreach ((float m, Vector3 p) in Segments(o, hold))
		{
			Vector3 d = p - com;
			d -= axis * Vector3.Dot(d, axis);
			sum += m * d.LengthSquared();
			mass += m;
		}

		// The segments' own size adds to the point masses (about a fifth for limbs this long).
		return mass > 0f ? MathF.Sqrt(sum / mass) * 1.1f : 0.3f;
	}

	/// <summary>
	/// The lean and roll that put the centre of mass straight under the ring (the cable straight up, the body at rest,
	/// the limbs as <see cref="Fill"/> poses them), with the pendulum's sizes. A few turns of the body about the ring
	/// converge on it: each moves the centre by the angle it is off.
	/// </summary>
	public static HoistBalance Balance() => Balance(Vector3.Zero);

	/// <summary>The balance with the hands as <paramref name="hold"/> (the gun's weight on the right with the gun hold).</summary>
	public static HoistBalance Balance(HoistHandHold hold) => Balance(Vector3.Zero, hold);

	/// <summary>
	/// The balance with the link moved <paramref name="linkShift"/> by the fit over the gear (harness frame) and the hands as
	/// <paramref name="hold"/>.
	/// </summary>
	public static HoistBalance Balance(Vector3 linkShift, HoistHandHold hold = HoistHandHold.CableRight)
	{
		linkShift = ClampLinkShift(linkShift);
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var motion = new HoistBodyMotionV2(new HoistBalance(0f, 0f, 0.5f, 0.3f, 0.3f, linkShift, hold), 0f);
		Vector3 hookTop = Vector3.UnitY * HoistBodyPose.RingBelowHookTop;
		float pitch = 25f, roll = 0f;
		Vector3 com = Vector3.Zero;
		for (int k = 0; k < 12; k++)
		{
			motion.Rest(pitch, roll);
			SolveStill(input, output, motion, hookTop);
			com = CenterOfMass(output, hold);
			// The ring is at the origin: the centre's angle off straight down, fore and aft and sideways.
			float fore = MathF.Atan2(com.Z, -com.Y) / Deg;
			float side = MathF.Atan2(com.X, -com.Y) / Deg;
			pitch = Math.Clamp(pitch - fore, MinPitch, MaxPitch);
			roll = Math.Clamp(roll + side, -MaxRoll, MaxRoll);
			if (MathF.Abs(fore) < 0.02f && MathF.Abs(side) < 0.02f)
			{
				break;
			}
		}

		float distance = com.Length();
		float kPitch = Gyration(output, com, Vector3.UnitX, hold);
		float kRoll = Gyration(output, com, Vector3.UnitZ, hold);
		return new HoistBalance(pitch, roll, distance, kPitch, kRoll, linkShift, hold);
	}

	/// <summary>
	/// The input for one frame: the ring on the hook, the body frame from <paramref name="motion"/> (its facing, the
	/// balance and the sway on it), the thighs in the leg loops, the shins hanging toward the ground with the sway's lag,
	/// the right hand on the hook, the left hanging where <paramref name="motion"/> carries it, the head to
	/// <paramref name="look"/>. With the gun hold (the balance's <see cref="HoistBalance.Hold"/>): the right hand on the gun's
	/// grip and the left on the vest (handles on the chest). The weights, EFT's animation and places are the caller's.
	/// </summary>
	public static void Fill(FultonBodyInput input, Vector3 hookTop, Vector3 cableUp, HoistBodyMotionV2 motion, Vector3 look)
	{
		Vector3 up = SafeNormalize(cableUp, Vector3.UnitY);
		Quaternion body = BodyFrame(motion.Yaw, motion.Balance.Pitch + motion.Pitch, motion.Balance.Roll + motion.Roll);
		input.Standing = false;
		input.PlantFeet = false;
		input.Body = body;
		input.RingTarget = HoistBodyPose.Ring(hookTop, up);
		input.RingInSpine3 = RingInSpine3For(motion.Balance);
		input.GripLeft = default;
		input.GripRight = default;
		if (motion.Balance.Hold == HoistHandHold.GunRight)
		{
			FillGunHold(input, motion.Balance.LinkShift);
		}
		else if (motion.HasHand)
		{
			input.HoldLeft = SlackHand(motion.HandLeft, motion.Yaw);
			input.HoldLeftWeight = 1f;
		}
		else
		{
			input.HoldLeft = default;
			input.HoldLeftWeight = 0f;
		}

		if (motion.Balance.Hold != HoistHandHold.GunRight)
		{
			input.HoldRight = HookGrip(hookTop, up, body);
			input.HoldRightWeight = 1f;
		}

		input.Look = look.LengthSquared() > 1e-8f ? Vector3.Normalize(look) : Vector3.Transform(Vector3.UnitZ, body);
		input.EyeInHead = default;
		input.Chest = null;
		Vector3 bodyRight = Vector3.Transform(Vector3.UnitX, body);
		input.ThighLeft = Vector3.Transform(Thigh(true), body);
		input.ThighRight = Vector3.Transform(Thigh(false), body);
		input.ShinLeft = Knee(input.ThighLeft, Shin(true, motion), bodyRight);
		input.ShinRight = Knee(input.ThighRight, Shin(false, motion), bodyRight);
		input.Key = Key;
		input.KeyLeft = null;
		input.KeyRight = null;
		if (motion.Balance.Hold == HoistHandHold.GunRight)
		{
			// The left fist on the vest, its elbow down at the side; the right on the gun's grip.
			input.FingerCurlLeft = float.NaN;
			input.FingerCurlRight = HoistGunHold.RightHandCurl;
			input.ThumbWrapLeft = float.NaN;
			input.ThumbWrapRight = float.NaN;
			input.ElbowPoleLeft = HoistGunHold.LeftElbowPole;
			input.ElbowPoleRight = HoistGunHold.RightElbowPole;
			return;
		}

		input.FingerCurlLeft = LeftHandCurl;
		input.FingerCurlRight = float.NaN;
		input.ThumbWrapLeft = LeftThumbWrap;
		input.ThumbWrapRight = float.NaN;
		input.ElbowPoleLeft = LeftElbowPole;
		input.ElbowPoleRight = default;
	}

	/// <summary>The gun hold's hands: the right on the gun's grip, the left on the vest (both handles that ride on the chest).</summary>
	private static void FillGunHold(FultonBodyInput input, Vector3 linkShift)
	{
		input.GripRight = HoistGunHold.GunHandle();
		input.HoldRight = default;
		input.HoldRightWeight = 0f;
		input.GripLeft = HoistGunHold.VestHandle(linkShift);
		input.HoldLeft = default;
		input.HoldLeftWeight = 0f;
	}

	/// <summary>Where the slack left fist hangs from a shoulder at <paramref name="shoulder"/> (world), the body facing <paramref name="yaw"/>.</summary>
	public static Vector3 SlackHandTarget(Vector3 shoulder, float yaw)
	{
		Flat(yaw, out Vector3 facing, out Vector3 right);
		return shoulder - Vector3.UnitY * LeftHandDrop + facing * LeftHandForward - right * LeftHandOut;
	}

	/// <summary>
	/// The pose's shape (cable straight up, at rest, balanced): how high the ring hangs above the soles and where the
	/// pelvis is from the ring (to the body's right and forward, m), as <see cref="HoistBodyPose.Hang"/> gives it for the
	/// original pose: the take-up and the carry use it the same way.
	/// </summary>
	public static HoistHang Hang(HoistBalance balance)
	{
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var motion = new HoistBodyMotionV2(balance, 0f);
		SolveStill(input, output, motion, Vector3.UnitY * HoistBodyPose.RingBelowHookTop);
		float lowest = float.PositiveInfinity;
		foreach (FultonBone foot in new[] { FultonBone.LFoot, FultonBone.RFoot })
		{
			lowest = MathF.Min(lowest, output.WorldPosition[(int)foot].Y - HoistBodyPose.FootToSole);
		}

		foreach (FultonBone toe in new[] { FultonBone.LToe, FultonBone.RToe })
		{
			lowest = MathF.Min(lowest, output.WorldPosition[(int)toe].Y - HoistBodyPose.ToeToSole);
		}

		Vector3 pelvis = output.PelvisPosition;
		return new HoistHang(-lowest, pelvis.X, pelvis.Z);
	}

	/// <summary>
	/// Solves the still pose (cable straight up, facing +Z) twice: once to find the left shoulder, then with the slack hand
	/// hanging from it.
	/// </summary>
	public static void SolveStill(FultonBodyInput input, FultonBodyOutput output, HoistBodyMotionV2 motion, Vector3 hookTop)
	{
		for (int pass = 0; pass < 2; pass++)
		{
			Fill(input, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
			input.TorsoWeight = input.LegWeight = input.ArmWeight = 1f;
			input.Places = null;
			input.Animated = null;
			FultonBodySolver.Solve(input, output);
			motion.SettleHand(output.WorldPosition[(int)FultonBone.LUpperarm]);
		}
	}

	/// <summary>A thigh's direction in the body frame: forward of the body's line and turned a little out.</summary>
	public static Vector3 Thigh(bool left)
	{
		float f = (left ? ThighForwardLeft : ThighForwardRight) * Deg;
		float o = ThighOutward * Deg * (left ? -1f : 1f);
		return Vector3.Normalize(new Vector3(MathF.Sin(o), -MathF.Cos(f) * MathF.Cos(o), MathF.Sin(f) * MathF.Cos(o)));
	}

	/// <summary>
	/// A shin's direction in the world: straight down, a little forward of the body's facing, trailing the sway (the sway
	/// the body had a moment ago: <see cref="HoistBodyMotionV2.LagPitch"/>, <see cref="HoistBodyMotionV2.LagRoll"/>).
	/// </summary>
	public static Vector3 Shin(bool left, HoistBodyMotionV2 motion)
	{
		Flat(motion.Yaw, out Vector3 facing, out Vector3 right);
		float forward = ((left ? ShinForwardLeft : ShinForwardRight) + motion.LagPitch) * Deg;
		float sideways = -motion.LagRoll * Deg;
		var d = new Vector3(0f, -1f, 0f) * (MathF.Cos(forward) * MathF.Cos(sideways)) + facing * MathF.Sin(forward) + right * MathF.Sin(sideways);
		return Vector3.Normalize(d);
	}

	/// <summary>
	/// The shin <paramref name="shin"/> under the thigh <paramref name="thigh"/>, the knee's bend kept between
	/// <see cref="KneeBendMin"/> and <see cref="KneeBendMax"/> (a shin forward of the thigh's line would bend it the wrong way).
	/// </summary>
	public static Vector3 Knee(Vector3 thigh, Vector3 shin, Vector3 bodyRight)
	{
		Vector3 t = SafeNormalize(thigh, -Vector3.UnitY);
		Vector3 s = SafeNormalize(shin, -Vector3.UnitY);
		float bend = MathF.Acos(Math.Clamp(Vector3.Dot(t, s), -1f, 1f)) / Deg;
		bool flexed = Vector3.Dot(Vector3.Cross(t, s), bodyRight) > 0f;
		float wanted = flexed ? Math.Clamp(bend, KneeBendMin, KneeBendMax) : KneeBendMin;
		if (flexed && MathF.Abs(wanted - bend) < 1e-3f)
		{
			return s;
		}

		// Turn the thigh's direction about the knee's hinge (the body's right, square to the thigh) by the wanted bend.
		Vector3 hinge = SafeNormalize(bodyRight - t * Vector3.Dot(bodyRight, t), Vector3.UnitX);
		return Vector3.Normalize(Vector3.Transform(t, Quaternion.CreateFromAxisAngle(hinge, wanted * Deg)));
	}

	/// <summary>
	/// The right hand round the hook's weight in a handshake grip (as <see cref="HoistBodyPose.HookGrip"/>, lower down the
	/// hook): the cable's line through the fist, the palm toward the middle of the body (world).
	/// </summary>
	public static FultonGrip HookGrip(Vector3 hookTop, Vector3 cableUp, Quaternion body)
	{
		Vector3 up = SafeNormalize(cableUp, Vector3.UnitY);
		Vector3 position = hookTop + up * RightHandAboveHookTop;
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, body);
		Vector3 facing = SafeNormalize(forward - up * Vector3.Dot(forward, up), Vector3.UnitZ);
		Vector3 right = SafeNormalize(Vector3.Cross(up, facing), Vector3.UnitX);
		Vector3 fingers = Vector3.Normalize(facing - right * HoistBodyPose.RightHandAcross);
		Vector3 palm = Vector3.Normalize(-right - facing * HoistBodyPose.RightHandAcross);
		return FultonBodySolver.HandGrip(position, fingers, palm, false);
	}

	/// <summary>The slack fist at <paramref name="position"/>: the fingers down and a little forward, the palm toward the thigh.</summary>
	private static FultonGrip SlackHand(Vector3 position, float yaw)
	{
		Flat(yaw, out Vector3 facing, out Vector3 right);
		Vector3 fingers = Vector3.Normalize(-Vector3.UnitY + facing * 0.35f);
		return FultonBodySolver.HandGrip(position, fingers, right, true);
	}

	private static IEnumerable<(float, Vector3)> Segments(FultonBodyOutput o, HoistHandHold hold = HoistHandHold.CableRight)
	{
		if (hold == HoistHandHold.GunRight)
		{
			HoistGunHold.Segment(o, out Vector3 gun, out _, out _);
			yield return (HoistGunHold.GunMass, gun);
		}

		Vector3 P(FultonBone b) => o.WorldPosition[(int)b];
		yield return (0.081f, P(FultonBone.Head) + 0.5f * (P(FultonBone.Head) - P(FultonBone.Neck)));
		yield return (0.216f, 0.5f * (P(FultonBone.Spine3) + P(FultonBone.Neck)));
		yield return (0.139f, 0.5f * (P(FultonBone.Spine1) + P(FultonBone.Spine3)));
		yield return (0.142f, 0.5f * (P(FultonBone.Pelvis) + P(FultonBone.Spine1)));
		foreach (bool left in new[] { true, false })
		{
			FultonBone S(FultonBone b) => FultonSkeleton.Side(b, left);
			yield return (0.028f, Vector3.Lerp(P(S(FultonBone.LUpperarm)), P(S(FultonBone.LForearm1)), 0.436f));
			yield return (0.016f, Vector3.Lerp(P(S(FultonBone.LForearm1)), P(S(FultonBone.LPalm)), 0.43f));
			yield return (0.006f, Vector3.Lerp(P(S(FultonBone.LPalm)), P(S(FultonBone.LDigit31)), 0.5f));
			yield return (0.100f, Vector3.Lerp(P(S(FultonBone.LThigh1)), P(S(FultonBone.LCalf)), 0.433f));
			yield return (0.0465f, Vector3.Lerp(P(S(FultonBone.LCalf)), P(S(FultonBone.LFoot)), 0.433f));
			yield return (0.0145f, Vector3.Lerp(P(S(FultonBone.LFoot)), P(S(FultonBone.LToe)), 0.5f));
		}
	}

	internal static void Flat(float yawDegrees, out Vector3 facing, out Vector3 right)
	{
		float y = Finite(yawDegrees) * Deg;
		facing = new Vector3(MathF.Sin(y), 0f, MathF.Cos(y));
		right = new Vector3(MathF.Cos(y), 0f, -MathF.Sin(y));
	}

	private static float Finite(float v) => float.IsFinite(v) ? v : 0f;

	private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;

	private const float Deg = MathF.PI / 180f;
}

/// <summary>The v2 pose's balance at rest (<see cref="HoistBodyPoseV2.Balance"/>): degrees and metres.</summary>
public readonly struct HoistBalance
{
	public HoistBalance(float pitch, float roll, float comBelowRing, float gyrationPitch, float gyrationRoll, Vector3 linkShift = default,
		HoistHandHold hold = HoistHandHold.CableRight)
	{
		LinkShift = linkShift;
		Hold = hold;
		Pitch = pitch;
		Roll = roll;
		ComBelowRing = comBelowRing;
		GyrationPitch = gyrationPitch;
		GyrationRoll = gyrationRoll;
	}

	/// <summary>How far the body lies back, and how far it is rolled (positive: its up toward its right), degrees.</summary>
	public float Pitch { get; }
	public float Roll { get; }

	/// <summary>How far the fit over the gear moved the link from where it is made (harness frame), m.</summary>
	public Vector3 LinkShift { get; }

	/// <summary>What the hands do (the gun hold puts the gun's weight in the right hand and the hook in the left).</summary>
	public HoistHandHold Hold { get; }

	/// <summary>The centre of mass's distance from the ring, m.</summary>
	public float ComBelowRing { get; }

	/// <summary>The radius of gyration about the centre of mass, for a sway fore and aft and for one sideways, m.</summary>
	public float GyrationPitch { get; }
	public float GyrationRoll { get; }

	public bool IsValid => float.IsFinite(Pitch) && float.IsFinite(Roll) && ComBelowRing > 0.1f && ComBelowRing < 1.5f;
}
