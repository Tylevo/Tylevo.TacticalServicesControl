using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The hoist rider's harnessed pose for the Fulton body solver (FultonBodySolver): the body hangs
/// in a sit harness and a chest harness whose lifting straps meet in a master link in front of
/// the chest, and lies back a little; the legs hang a little forward with the knees bent, the
/// right hand holds the hook under its top, to the right of the face, and the left hand holds the
/// left chest strap. Pure
/// (System.Numerics, in Unity's world axes: +X right, +Y up, +Z forward), so the tests solve it on
/// EFT's skeleton table.
/// </summary>
public static class HoistBodyPose
{
	/// <summary>
	/// The harness ring where the lifting straps meet and the hook clips in, in the harness frame at
	/// Spine3 (the bind pose's axes: +X right, +Y up, +Z forward), m: in front of the chest and to
	/// the right, so the cable goes up in front of the face but clear of the middle of the view.
	/// </summary>
	public static readonly Vector3 RingInHarness = new(0.14f, 0.05f, 0.40f);

	/// <summary>
	/// Where the two lifting straps leave the harness, in the harness frame at Spine3, m: on the chest
	/// below each collarbone. They run forward from there to the ring, so the hook hangs in front of
	/// the chest and the cable goes up in front of the face.
	/// </summary>
	public static Vector3 StrapInHarness(bool left) => new(left ? -0.13f : 0.13f, 0.04f, 0.17f);

	/// <summary>A harness point (the harness frame at Spine3) in Spine3's own frame.</summary>
	public static Vector3 InSpine3(Vector3 harness) => Vector3.Transform(harness, Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3)));

	/// <summary>From the hook's top (the cable's end) down to where the harness ring sits in the hook's ring, m.</summary>
	public const float RingBelowHookTop = 0.225f;

	/// <summary>How far the body lies back from upright, degrees: the default, and the most the setting allows.</summary>
	public const float DefaultLean = 20f;
	public const float MaxLean = 30f;

	/// <summary>
	/// How far each thigh hangs forward of the body's line and how far each knee is bent, degrees: a
	/// little seated in the harness, the left leg drawn up a little more than the right (not mirrored).
	/// </summary>
	public const float ThighForwardLeft = 34f;
	public const float ThighForwardRight = 26f;
	public const float KneeBendLeft = 46f;
	public const float KneeBendRight = 34f;
	/// <summary>Each thigh turned in toward the middle, degrees, so the knees come together.</summary>
	public const float ThighInward = 3f;

	/// <summary>The right fist's centre along the cable from the hook's top, m: round the neck of the hook's rubber bumper.</summary>
	public const float RightHandAboveHookTop = -0.035f;

	/// <summary>
	/// How far the right hand's fingers turn from straight ahead toward the middle (as a tangent): it then lines
	/// up with its forearm, so the wrist bends least (its limit would keep the fist off the hook).
	/// </summary>
	public const float RightHandAcross = 0.4f;

	/// <summary>
	/// The left chest strap (harness frame): from its loop on the left chest D-ring to the master link's bottom
	/// bow (build_hoist_assets.py: ANCHOR_RiserSeatLeft and the link). The left hand holds it this far along from
	/// the D-ring, its palm toward the chest and its knuckles forward.
	/// </summary>
	public static readonly Vector3 LeftRiserSeat = new(-0.15f, 0.146f, 0.23f);
	public static readonly Vector3 LeftRiserEnd = new(0.14f, -0.015f, 0.384f);
	public const float LeftHandAlongRiser = 0.4f;

	/// <summary>
	/// The body turns on the cable only when the look goes further than this from where it faces,
	/// degrees; the head and chest turn the rest. It then turns toward the look at this rate (1/s),
	/// never faster than the top speed (degrees per second).
	/// </summary>
	public const float FreeTurnDegrees = 45f;
	public const float TurnRate = 3f;
	public const float MaxTurnSpeed = 150f;

	/// <summary>Below the foot and toe bones to the sole, m (from the bind pose standing on the ground).</summary>
	public const float FootToSole = 0.085f;
	public const float ToeToSole = 0.03f;

	/// <summary>The pose's key: a little curl of the spine, the shoulders up for the hands above, fists closed, feet relaxed.</summary>
	public static readonly FultonBodyKey Key = new(spineFlex: 4f, clavicleRaise: 10f, clavicleForward: 8f, fingerCurl: 1f, thumbWrap: 1f,
		elbowOut: 0.35f, footPoint: 22f, toeCurl: 5f);

	/// <summary>The harness ring in Spine3's own frame (what the solver pins on the ring target).</summary>
	public static Vector3 RingInSpine3 => InSpine3(RingInHarness);

	/// <summary>
	/// The body frame (+X right, +Y up the body, +Z the way it faces) for a rider facing
	/// <paramref name="yawDegrees"/> (Unity's yaw: 0 along +Z, 90 along +X) and lying back
	/// <paramref name="leanDegrees"/> about the right.
	/// </summary>
	public static Quaternion BodyFrame(float yawDegrees, float leanDegrees)
	{
		float yaw = float.IsFinite(yawDegrees) ? yawDegrees * Deg : 0f;
		float lean = Math.Clamp(float.IsFinite(leanDegrees) ? leanDegrees : DefaultLean, 0f, MaxLean) * Deg;
		var facing = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
		var right = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
		Vector3 up = Vector3.UnitY * MathF.Cos(lean) - facing * MathF.Sin(lean);
		Vector3 forward = Vector3.UnitY * MathF.Sin(lean) + facing * MathF.Cos(lean);
		return FultonBodyMath.Basis(right, up, forward);
	}

	/// <summary>A thigh's direction in the body frame.</summary>
	public static Vector3 Thigh(bool left) => Vector3.Normalize(Lean(left ? ThighForwardLeft : ThighForwardRight, ThighInward, left));

	/// <summary>A shin's direction in the body frame: the knee bent about its hinge, the foot back under it.</summary>
	public static Vector3 Shin(bool left) => Bend(Thigh(left), left ? KneeBendLeft : KneeBendRight);

	/// <summary>Where the harness ring is for a hook whose top is at <paramref name="hookTop"/>, the cable going up along <paramref name="cableUp"/>.</summary>
	public static Vector3 Ring(Vector3 hookTop, Vector3 cableUp) => hookTop - SafeNormalize(cableUp, Vector3.UnitY) * RingBelowHookTop;

	/// <summary>
	/// The right hand round the hook's neck, in a handshake grip: the cable's line through the fist, the
	/// thumb and index finger on top, the palm toward the middle of the body (world).
	/// </summary>
	public static FultonGrip HookGrip(Vector3 hookTop, Vector3 cableUp, Quaternion body)
	{
		Vector3 up = SafeNormalize(cableUp, Vector3.UnitY);
		Vector3 position = hookTop + up * RightHandAboveHookTop;
		Vector3 facing = SafeNormalize(Reject(Vector3.Transform(Vector3.UnitZ, body), up), Vector3.UnitZ);
		Vector3 right = SafeNormalize(Vector3.Cross(up, facing), Vector3.UnitX);
		Vector3 fingers = Vector3.Normalize(facing - right * RightHandAcross);
		Vector3 palm = Vector3.Normalize(-right - facing * RightHandAcross);
		return FultonBodySolver.HandGrip(position, fingers, palm, false);
	}

	/// <summary>
	/// The left hand round the left chest strap from <paramref name="seat"/> (its D-ring end, harness frame) to
	/// <see cref="LeftRiserEnd"/>: the strap through the fist, the palm toward the chest. In Spine3's frame (the
	/// solver's handle: the strap rides on the chest).
	/// </summary>
	public static FultonGrip RiserGrip(Vector3 seat)
	{
		Vector3 d = SafeNormalize(LeftRiserEnd - seat, Vector3.UnitX);
		Vector3 across = SafeNormalize(Vector3.Cross(d, Vector3.UnitY), Vector3.UnitZ);
		Vector3 palm = -across;
		Vector3 fingers = Vector3.Cross(d, palm);
		FultonGrip grip = FultonBodySolver.HandGrip(Vector3.Lerp(seat, LeftRiserEnd, LeftHandAlongRiser), fingers, palm, true);
		Quaternion toSpine3 = Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		return new FultonGrip(Vector3.Transform(grip.Position, toSpine3), Quaternion.Normalize(toSpine3 * grip.Rotation));
	}

	/// <summary>
	/// The input for one frame: the ring on the hook, the body facing <paramref name="bodyYaw"/> and lying
	/// back <paramref name="lean"/> degrees, the legs, the right hand on the hook and the left on its chest
	/// strap (whose D-ring end the fit over the gear may have moved: <paramref name="leftRiserSeat"/>, harness
	/// frame), the head to <paramref name="look"/>. The weights, EFT's animation and places are the caller's.
	/// </summary>
	public static void Fill(FultonBodyInput input, Vector3 hookTop, Vector3 cableUp, float bodyYaw, float lean, Vector3 look,
		Vector3? leftRiserSeat = null)
	{
		Vector3 up = SafeNormalize(cableUp, Vector3.UnitY);
		Quaternion body = BodyFrame(bodyYaw, lean);
		input.Standing = false;
		input.PlantFeet = false;
		input.Body = body;
		input.RingTarget = Ring(hookTop, up);
		input.RingInSpine3 = RingInSpine3;
		input.GripLeft = RiserGrip(leftRiserSeat ?? LeftRiserSeat);
		input.GripRight = default;
		input.HoldLeft = default;
		input.HoldLeftWeight = 0f;
		input.HoldRight = HookGrip(hookTop, up, body);
		input.HoldRightWeight = 1f;
		input.Look = look.LengthSquared() > 1e-8f ? Vector3.Normalize(look) : Vector3.Transform(Vector3.UnitZ, body);
		input.EyeInHead = default;
		input.Chest = null;
		input.ThighLeft = Vector3.Transform(Thigh(true), body);
		input.ShinLeft = Vector3.Transform(Shin(true), body);
		input.ThighRight = Vector3.Transform(Thigh(false), body);
		input.ShinRight = Vector3.Transform(Shin(false), body);
		input.Key = Key;
		input.KeyLeft = null;
		input.KeyRight = null;
		input.FingerCurlLeft = float.NaN;
		input.FingerCurlRight = float.NaN;
		input.ThumbWrapLeft = float.NaN;
		input.ThumbWrapRight = float.NaN;
		input.ElbowPoleLeft = default;
		input.ElbowPoleRight = default;
	}

	/// <summary>How far the soles clear the ground at the end of the take-up, m.</summary>
	public const float SoleClearance = 0.03f;

	/// <summary>
	/// The pose's shape for <paramref name="lean"/>, solved once on the bind pose's bones with the cable
	/// straight up: how high the ring hangs above the soles, and where the pelvis is from the ring
	/// (to the body's right and forward, m). The take-up lifts the rider until the feet clear the
	/// ground, and the player's feet (EFT's root) are carried under the pelvis.
	/// </summary>
	public static HoistHang Hang(float lean)
	{
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		Fill(input, Vector3.UnitY * RingBelowHookTop, Vector3.UnitY, 0f, lean, Vector3.Zero);
		FultonBodySolver.Solve(input, output);
		float lowest = float.PositiveInfinity;
		foreach (FultonBone foot in new[] { FultonBone.LFoot, FultonBone.RFoot })
		{
			lowest = MathF.Min(lowest, output.WorldPosition[(int)foot].Y - FootToSole);
		}

		foreach (FultonBone toe in new[] { FultonBone.LToe, FultonBone.RToe })
		{
			lowest = MathF.Min(lowest, output.WorldPosition[(int)toe].Y - ToeToSole);
		}

		Vector3 pelvis = output.PelvisPosition;
		return new HoistHang(-lowest, pelvis.X, pelvis.Z);
	}

	/// <summary>Where the player's feet (EFT's root) go for the ring at <paramref name="ring"/>, the body facing <paramref name="yaw"/>.</summary>
	public static Vector3 FeetUnderRing(Vector3 ring, float yaw, HoistHang hang) =>
		ring + Flat(yaw, hang.PelvisRight, hang.PelvisForward) - Vector3.UnitY * (hang.RingAboveSoles + SoleClearance);

	/// <summary>Where the ring is when the feet clear the ground at <paramref name="feet"/>: the inverse of <see cref="FeetUnderRing"/>.</summary>
	public static Vector3 RingOverFeet(Vector3 feet, float yaw, HoistHang hang) =>
		feet - Flat(yaw, hang.PelvisRight, hang.PelvisForward) + Vector3.UnitY * (hang.RingAboveSoles + SoleClearance);

	/// <summary>A horizontal offset <paramref name="right"/> and <paramref name="forward"/> of a body facing <paramref name="yaw"/>.</summary>
	private static Vector3 Flat(float yaw, float right, float forward)
	{
		float y = float.IsFinite(yaw) ? yaw * Deg : 0f;
		return new Vector3(MathF.Cos(y), 0f, -MathF.Sin(y)) * right + new Vector3(MathF.Sin(y), 0f, MathF.Cos(y)) * forward;
	}

	/// <summary>
	/// The body's facing after <paramref name="dt"/> seconds, from <paramref name="bodyYaw"/> with the
	/// player looking along <paramref name="lookYaw"/> (degrees): it stays put while the look is within
	/// <see cref="FreeTurnDegrees"/>, and past that turns smoothly after it.
	/// </summary>
	public static float FollowYaw(float bodyYaw, float lookYaw, float dt)
	{
		if (!float.IsFinite(bodyYaw))
		{
			return float.IsFinite(lookYaw) ? Wrap(lookYaw) : 0f;
		}

		float delta = DeltaDegrees(bodyYaw, lookYaw);
		float excess = MathF.Abs(delta) - FreeTurnDegrees;
		if (!(excess > 0f) || !(dt > 0f))
		{
			return Wrap(bodyYaw);
		}

		float step = MathF.Min(excess * (1f - MathF.Exp(-TurnRate * dt)), MaxTurnSpeed * dt);
		return Wrap(bodyYaw + MathF.Sign(delta) * step);
	}

	/// <summary>The signed turn from <paramref name="from"/> to <paramref name="to"/>, degrees in (-180, 180].</summary>
	public static float DeltaDegrees(float from, float to)
	{
		float d = (to - from) % 360f;
		if (d > 180f)
		{
			d -= 360f;
		}
		else if (d <= -180f)
		{
			d += 360f;
		}

		return float.IsFinite(d) ? d : 0f;
	}

	private static float Wrap(float degrees)
	{
		float d = degrees % 360f;
		return d < 0f ? d + 360f : d;
	}

	/// <summary>A direction in the body frame <paramref name="forward"/> degrees forward of straight down and <paramref name="inward"/> toward the middle.</summary>
	private static Vector3 Lean(float forward, float inward, bool left)
	{
		float f = forward * Deg;
		float i = inward * Deg * (left ? 1f : -1f);
		return new Vector3(MathF.Sin(i), -MathF.Cos(f) * MathF.Cos(i), MathF.Sin(f) * MathF.Cos(i));
	}

	/// <summary>The shin from the thigh <paramref name="upper"/>, the knee bent <paramref name="degrees"/> about its hinge (FultonBodyMath.HingeAxis).</summary>
	private static Vector3 Bend(Vector3 upper, float degrees)
	{
		Vector3 front = Vector3.Cross(upper, FultonBodyMath.HingeAxis(upper, Vector3.UnitX));
		float bend = degrees * Deg;
		return Vector3.Normalize(upper * MathF.Cos(bend) - front * MathF.Sin(bend));
	}

	private static Vector3 Reject(Vector3 v, Vector3 unitAxis) => v - unitAxis * Vector3.Dot(v, unitAxis);

	private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;

	private const float Deg = MathF.PI / 180f;
}

/// <summary>The harnessed pose's shape (HoistBodyPose.Hang), m.</summary>
public readonly struct HoistHang
{
	public HoistHang(float ringAboveSoles, float pelvisRight, float pelvisForward)
	{
		RingAboveSoles = ringAboveSoles;
		PelvisRight = pelvisRight;
		PelvisForward = pelvisForward;
	}

	/// <summary>How high the ring hangs above the soles.</summary>
	public float RingAboveSoles { get; }

	/// <summary>Where the pelvis is from the ring: to the body's right and forward (negative: left and back).</summary>
	public float PelvisRight { get; }
	public float PelvisForward { get; }

	public bool IsValid => float.IsFinite(RingAboveSoles) && RingAboveSoles > 0.5f && float.IsFinite(PelvisRight) && float.IsFinite(PelvisForward);
}
