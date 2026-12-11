using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The stages of a pickup the body on the line has its own pose for.</summary>
public enum FultonBodyPhase
{
	/// <summary>At the brace: the right hand takes the carabiner and clips it into the chest ring, the left holds its strap.</summary>
	ClipIn,
	/// <summary>Clipped in, waiting for the catch: both hands on the strap handles.</summary>
	Brace,
	/// <summary>The line goes taut and the body is yanked off its feet: curled, gripping hard, knees up.</summary>
	Snatch,
	/// <summary>Streaming back on the line behind the aircraft: settled, legs together, feet trailing.</summary>
	Tow,
	/// <summary>Reeled up under the aircraft: hanging nearly straight, still holding on.</summary>
	Winch,
}

/// <summary>
/// An authored pose: how a person being picked up holds themselves at one stage, on EFT's own
/// skeleton. The hands are not in it: they are on the harness's strap handles (or the carabiner)
/// wherever the body is, by inverse kinematics; the legs come from the body on the line
/// (FultonDangle (in the TSC Fulton add-on), whose hold is the tow's). Angles in degrees.
/// </summary>
public readonly struct FultonBodyKey
{
	public FultonBodyKey(float spineFlex, float clavicleRaise, float clavicleForward, float fingerCurl, float thumbWrap,
		float elbowOut, float footPoint, float toeCurl)
	{
		SpineFlex = spineFlex;
		ClavicleRaise = clavicleRaise;
		ClavicleForward = clavicleForward;
		FingerCurl = fingerCurl;
		ThumbWrap = thumbWrap;
		ElbowOut = elbowOut;
		FootPoint = footPoint;
		ToeCurl = toeCurl;
	}

	/// <summary>The spine curled forward (chest toward the belly), over its three bones; the pelvis takes half of it back.</summary>
	public float SpineFlex { get; }
	/// <summary>The shoulders drawn up.</summary>
	public float ClavicleRaise { get; }
	/// <summary>The shoulders drawn forward, round the hands at the chest.</summary>
	public float ClavicleForward { get; }
	/// <summary>How closed the hands are round the handles: 0 EFT's relaxed hand, 1 a full grip.</summary>
	public float FingerCurl { get; }
	/// <summary>The thumbs wrapped over the fingers: 0 relaxed, 1 a full grip.</summary>
	public float ThumbWrap { get; }
	/// <summary>How far the elbows point out from the sides (0 tucked in, 1 well out).</summary>
	public float ElbowOut { get; }
	/// <summary>The feet pointed (toes away from the shins), as feet hang when nothing holds them up.</summary>
	public float FootPoint { get; }
	/// <summary>The toes curled.</summary>
	public float ToeCurl { get; }

	public static FultonBodyKey Lerp(in FultonBodyKey a, in FultonBodyKey b, float t) => Mix(a, b, Math.Clamp(t, 0f, 1f));

	/// <summary>As <see cref="Lerp"/>, past <paramref name="b"/> when <paramref name="t"/> is over 1 (the clench's overshoot); the grips stay grips.</summary>
	public static FultonBodyKey LerpPast(in FultonBodyKey a, in FultonBodyKey b, float t)
	{
		FultonBodyKey k = Mix(a, b, Math.Clamp(t, 0f, 1.5f));
		return new FultonBodyKey(k.SpineFlex, k.ClavicleRaise, k.ClavicleForward, Math.Clamp(k.FingerCurl, 0f, 1f), Math.Clamp(k.ThumbWrap, 0f, 1f),
			Math.Clamp(k.ElbowOut, 0f, 1f), k.FootPoint, k.ToeCurl);
	}

	private static FultonBodyKey Mix(in FultonBodyKey a, in FultonBodyKey b, float t)
	{
		return new FultonBodyKey(
			a.SpineFlex + (b.SpineFlex - a.SpineFlex) * t,
			a.ClavicleRaise + (b.ClavicleRaise - a.ClavicleRaise) * t,
			a.ClavicleForward + (b.ClavicleForward - a.ClavicleForward) * t,
			a.FingerCurl + (b.FingerCurl - a.FingerCurl) * t,
			a.ThumbWrap + (b.ThumbWrap - a.ThumbWrap) * t,
			a.ElbowOut + (b.ElbowOut - a.ElbowOut) * t,
			a.FootPoint + (b.FootPoint - a.FootPoint) * t,
			a.ToeCurl + (b.ToeCurl - a.ToeCurl) * t);
	}
}

/// <summary>The authored poses and when each one holds (seconds after the catch).</summary>
public static class FultonBodyKeys
{
	public static readonly FultonBodyKey ClipIn = new(spineFlex: 8f, clavicleRaise: 2f, clavicleForward: 8f, fingerCurl: 0.9f,
		thumbWrap: 0.8f, elbowOut: 0.35f, footPoint: 0f, toeCurl: 0f);

	public static readonly FultonBodyKey Brace = new(spineFlex: 10f, clavicleRaise: 4f, clavicleForward: 10f, fingerCurl: 1f,
		thumbWrap: 1f, elbowOut: 0.3f, footPoint: 0f, toeCurl: 0f);

	public static readonly FultonBodyKey Snatch = new(spineFlex: 18f, clavicleRaise: 8f, clavicleForward: 12f, fingerCurl: 1f,
		thumbWrap: 1f, elbowOut: 0.25f, footPoint: 15f, toeCurl: 5f);

	public static readonly FultonBodyKey Tow = new(spineFlex: 6f, clavicleRaise: 5f, clavicleForward: 8f, fingerCurl: 1f,
		thumbWrap: 1f, elbowOut: 0.3f, footPoint: 32f, toeCurl: 8f);

	public static readonly FultonBodyKey Winch = new(spineFlex: 4f, clavicleRaise: 6f, clavicleForward: 6f, fingerCurl: 1f,
		thumbWrap: 1f, elbowOut: 0.35f, footPoint: 28f, toeCurl: 6f);

	/// <summary>The snatch pose comes in over this long as the line goes taut (as the body is yanked).</summary>
	public const float SnatchInSeconds = 0.19f;
	/// <summary>The snatch pose holds until this long after lift-off, then settles into the tow over <see cref="SettleSeconds"/>.</summary>
	public const float SnatchHoldAfterLiftOff = 0.6f;
	public const float SettleSeconds = 0.8f;
	/// <summary>The winch pose comes in over this long once the winch starts.</summary>
	public const float WinchInSeconds = 1f;

	public static FultonBodyKey Of(FultonBodyPhase phase) => phase switch
	{
		FultonBodyPhase.ClipIn => ClipIn,
		FultonBodyPhase.Brace => Brace,
		FultonBodyPhase.Snatch => Snatch,
		FultonBodyPhase.Tow => Tow,
		_ => Winch,
	};

	/// <summary>
	/// The jolt knocks the body slack for a beat before it clenches: the pose goes from the brace toward this for
	/// <see cref="ShockSeconds"/> as the line goes taut, then into the snatch. Round 14: the line yanks the chest ring up and
	/// the chest open with it, so the back straightens (no flex) for that beat before the clench curls it, a whip through the
	/// body rather than a slackening (as fast as the ride's poses may change, 3 degrees a frame at 60 a second).
	/// </summary>
	public static readonly FultonBodyKey Shock = new(spineFlex: 0f, clavicleRaise: 1f, clavicleForward: 6f, fingerCurl: 0.85f,
		thumbWrap: 0.9f, elbowOut: 0.4f, footPoint: 2f, toeCurl: 0f);

	public const float ShockSeconds = 0.09f;
	/// <summary>
	/// From the taut on, the spine follows the hands and shoulders by this long (round 14): the grip and the shoulders take
	/// the jolt first and the body a beat after them, so the whip runs through it instead of the whole body moving at once.
	/// </summary>
	public const float SpineLagSeconds = 0.04f;
	/// <summary>The clench overshoots the snatch pose by this share and settles back over <see cref="ClenchSettleSeconds"/>.</summary>
	public const float ClenchOvershoot = 0.18f;
	public const float ClenchSettleSeconds = 0.35f;
	/// <summary>Settling into the tow, a shiver: the spine's flex rings this much, degrees, at this period, dying away over about three cycles.</summary>
	public const float ShiverDegrees = 2.2f;
	public const float ShiverSeconds = 0.45f;
	/// <summary>Breathing after the snatch: hard and quick at first, easing to a calmer breath over <see cref="BreathCalmSeconds"/>.</summary>
	public const float BreathHardDegrees = 1.4f;
	public const float BreathCalmDegrees = 0.6f;
	public const float BreathHardSeconds = 2.0f;
	public const float BreathCalmSeconds = 20f;
	/// <summary>On the tow the grip eases a little and re-tightens now and then (an uneven rhythm, about every 4 s).</summary>
	public const float RegripDepth = 0.12f;

	/// <summary>
	/// The pose <paramref name="tau"/> seconds after the catch: the brace until the line is taut, a beat of shock, the
	/// snatch's clench (overshooting and settling) until a moment after lift-off, the tow (with a shiver as it settles),
	/// then the winch (each blended into the next), the whole ride breathing and re-gripping on top (<see cref="Alive"/>).
	/// </summary>
	public static FultonBodyKey At(float tau, float tautTime, float liftOffTime, float towSeconds, out FultonBodyPhase phase) =>
		Alive(Staged(tau, tautTime, liftOffTime, towSeconds, out phase), tau, tautTime, phase);

	/// <summary>
	/// The staged pose alone (the keys and their blends), without the living layer; from the taut on the spine's flex is the
	/// staged pose's <see cref="SpineLagSeconds"/> earlier (it follows the hands and shoulders).
	/// </summary>
	public static FultonBodyKey Staged(float tau, float tautTime, float liftOffTime, float towSeconds, out FultonBodyPhase phase)
	{
		FultonBodyKey lead = StagedAt(tau, tautTime, liftOffTime, towSeconds, out phase);
		if (!(tau >= tautTime))
		{
			return lead;
		}

		FultonBodyKey trail = StagedAt(tau - SpineLagSeconds, tautTime, liftOffTime, towSeconds, out _);
		return new FultonBodyKey(trail.SpineFlex, lead.ClavicleRaise, lead.ClavicleForward, lead.FingerCurl, lead.ThumbWrap, lead.ElbowOut,
			lead.FootPoint, lead.ToeCurl);
	}

	/// <summary>
	/// At the brace before the catch: the brace's pose, blended toward the clip-in's by how much the right hand holds the
	/// carabiner (round 14; the two keys used to switch on the first and last frame of the hold, and the shoulders jumped).
	/// </summary>
	public static FultonBodyKey Braced(float clipInHold) => FultonBodyKey.Lerp(Brace, ClipIn, clipInHold);

	private static FultonBodyKey StagedAt(float tau, float tautTime, float liftOffTime, float towSeconds, out FultonBodyPhase phase)
	{
		if (tau < tautTime)
		{
			phase = FultonBodyPhase.Brace;
			return Brace;
		}

		float settleFrom = liftOffTime + SnatchHoldAfterLiftOff;
		if (tau < settleFrom)
		{
			phase = FultonBodyPhase.Snatch;
			float since = tau - tautTime;
			if (since < ShockSeconds)
			{
				// Knocked slack.
				return FultonBodyKey.Lerp(Brace, Shock, Smooth(since / ShockSeconds));
			}

			// The clench: past the snatch pose and back.
			float k = Smooth((since - ShockSeconds) / SnatchInSeconds);
			float over = since > ShockSeconds + SnatchInSeconds
				? ClenchOvershoot * (1f - Smooth((since - ShockSeconds - SnatchInSeconds) / ClenchSettleSeconds))
				: ClenchOvershoot * k;
			return FultonBodyKey.LerpPast(Shock, Snatch, k * (1f + over));
		}

		if (tau < towSeconds)
		{
			phase = FultonBodyPhase.Tow;
			return FultonBodyKey.Lerp(Snatch, Tow, Smooth((tau - settleFrom) / SettleSeconds));
		}

		phase = FultonBodyPhase.Winch;
		FultonBodyKey settled = FultonBodyKey.Lerp(Snatch, Tow, Smooth((towSeconds - settleFrom) / SettleSeconds));
		return FultonBodyKey.Lerp(settled, Winch, Smooth((tau - towSeconds) / WinchInSeconds));
	}

	/// <summary>
	/// The living layer over a staged pose: from the taut on, breathing (hard after the snatch, calming over the ride), a
	/// shiver dying away as the body settles into the tow, and the hands easing and re-tightening on the handles. Nothing
	/// before the taut (the brace is EFT's own stillness with the arms posed), nothing in the lab's frozen poses.
	/// </summary>
	public static FultonBodyKey Alive(in FultonBodyKey staged, float tau, float tautTime, FultonBodyPhase phase) =>
		Alive(staged, tau, tautTime, phase, 0);

	/// <summary>
	/// As <see cref="Alive(in FultonBodyKey, float, float, FultonBodyPhase)"/> for one hand (1 the left, 2 the right; 0 both, as
	/// one): each hand re-grips on its own rhythm (round 15), the breath is the same.
	/// </summary>
	private static FultonBodyKey Alive(in FultonBodyKey staged, float tau, float tautTime, FultonBodyPhase phase, int hand)
	{
		if (phase == FultonBodyPhase.Brace || phase == FultonBodyPhase.ClipIn || !(tau >= tautTime) || !float.IsFinite(tau))
		{
			return staged;
		}

		float since = tau - tautTime;
		float calm = Math.Clamp(since / BreathCalmSeconds, 0f, 1f);
		float breathAmplitude = BreathHardDegrees + (BreathCalmDegrees - BreathHardDegrees) * calm;
		float breathPeriod = BreathHardSeconds + (3.6f - BreathHardSeconds) * calm;
		float breath = MathF.Sin(since * (2f * MathF.PI / breathPeriod));
		float shiver = phase == FultonBodyPhase.Snatch ? 0f
			: ShiverDegrees * MathF.Exp(-since / (3f * ShiverSeconds) * 2f) * MathF.Sin(since * (2f * MathF.PI / ShiverSeconds));
		// Re-gripping: two slow unequal periods, so the dips come unevenly; the hand never opens past the dip.
		float regrip = phase == FultonBodyPhase.Snatch ? 0f : RegripDepth * Regrip(since, hand);
		return new FultonBodyKey(
			staged.SpineFlex + breathAmplitude * breath + shiver,
			staged.ClavicleRaise + 0.6f * breathAmplitude * breath,
			staged.ClavicleForward,
			Math.Clamp(staged.FingerCurl - regrip, 0f, 1f),
			Math.Clamp(staged.ThumbWrap - 0.5f * regrip, 0f, 1f),
			staged.ElbowOut,
			staged.FootPoint,
			staged.ToeCurl);
	}

	/// <summary>How far a hand has eased off its grip, 0 to 1 of <see cref="RegripDepth"/> (0 both hands as one, 1 the left, 2 the right).</summary>
	public static float Regrip(float since, int hand)
	{
		float wave = hand switch
		{
			1 => 0.5f * (MathF.Sin(since * 1.37f + 2.2f) + MathF.Sin(since * 2.11f + 4f)),
			2 => 0.5f * (MathF.Sin(since * 1.62f + 0.4f) + MathF.Sin(since * 2.47f + 1.9f)),
			_ => 0.5f * (MathF.Sin(since * 1.55f) + MathF.Sin(since * 2.3f + 1.1f)),
		};
		return Math.Max(0f, wave - 0.4f) / 0.6f;
	}

	/// <summary>
	/// Round 15, less mirrored: the two sides are not one pose and its mirror image. From the taut on the left side runs this long
	/// behind the right (the right shoulder and hand take the jolt a couple of frames first), each hand re-grips on its own uneven
	/// rhythm (<see cref="Regrip"/>), and the sides hold themselves a little differently (<see cref="Sided"/>).
	/// </summary>
	public const float SideLagSeconds = 0.035f;
	/// <summary>The left shoulder this much higher and further back than the key, degrees; the right a little lower and further forward.</summary>
	public const float LeftShoulderRaise = 1.2f;
	public const float LeftShoulderForward = -1f;
	public const float RightShoulderRaise = -0.6f;
	public const float RightShoulderForward = 0.8f;
	/// <summary>The left elbow further out than the key, the right a little further in (shares of <see cref="FultonBodyKey.ElbowOut"/>).</summary>
	public const float LeftElbowOut = 0.06f;
	public const float RightElbowOut = -0.04f;
	/// <summary>The left foot pointed more than the key and its toes curled less; the right foot less pointed and its toes curled more (factors).</summary>
	public const float LeftFootPoint = 1.15f;
	public const float LeftToeCurl = 0.6f;
	public const float RightFootPoint = 0.82f;
	public const float RightToeCurl = 1.3f;

	/// <summary>
	/// One side's key (its shoulder, arm, hand, leg and foot; the torso takes <see cref="At"/>'s) <paramref name="tau"/> seconds after
	/// the catch: the left side's staged pose <see cref="SideLagSeconds"/> behind from the taut on, the hand's own re-grip, and the side's
	/// own way of holding itself.
	/// </summary>
	public static FultonBodyKey SideAt(float tau, float tautTime, float liftOffTime, float towSeconds, bool left)
	{
		float t = left && tau >= tautTime ? tau - SideLagSeconds : tau;
		FultonBodyKey staged = Staged(t, tautTime, liftOffTime, towSeconds, out FultonBodyPhase phase);
		return Sided(Alive(staged, t, tautTime, phase, left ? 1 : 2), left);
	}

	/// <summary>How one side holds itself in <paramref name="key"/> (any key: the brace, the clip-in, the ride's); the torso is the key's.</summary>
	public static FultonBodyKey Sided(in FultonBodyKey key, bool left) => left
		? new FultonBodyKey(key.SpineFlex, key.ClavicleRaise + LeftShoulderRaise, key.ClavicleForward + LeftShoulderForward, key.FingerCurl, key.ThumbWrap,
			Math.Clamp(key.ElbowOut + LeftElbowOut, 0f, 1f), key.FootPoint * LeftFootPoint, key.ToeCurl * LeftToeCurl)
		: new FultonBodyKey(key.SpineFlex, key.ClavicleRaise + RightShoulderRaise, key.ClavicleForward + RightShoulderForward, key.FingerCurl, key.ThumbWrap,
			Math.Clamp(key.ElbowOut + RightElbowOut, 0f, 1f), key.FootPoint * RightFootPoint, key.ToeCurl * RightToeCurl);

	private static float Smooth(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}
}

/// <summary>
/// Round 15: the braced stance while waiting for the catch, under the arms on the handles, instead of EFT's own half crouch: the
/// knees bent and pointing a little out, the hips sat back and down over the feet, the pelvis tipped forward and the back rounded
/// over it (the brace's key), the head free to watch the aircraft. The feet stay where EFT plants them, so the stance stands on
/// EFT's own ground. It comes in over <see cref="InSeconds"/> from the brace and, at the catch, is what the ride's pose blends from
/// as the line goes taut (as it blended from EFT's crouch before).
/// </summary>
public static class FultonBraceStance
{
	public const float InSeconds = 0.6f;
	/// <summary>The pelvis this far below where the bind pose's straight legs carry it over the ankles, and this far behind their middle, metres.</summary>
	public const float HipDrop = 0.08f;
	public const float HipBack = 0.05f;
	/// <summary>The pelvis tipped forward from the hips, degrees (the back rounds over it by the brace's <see cref="FultonBodyKey.SpineFlex"/>).</summary>
	public const float PelvisTilt = 8f;
	/// <summary>Each knee pointing this far out from the way the body faces, degrees.</summary>
	public const float KneeOut = 15f;

	/// <summary>The bind pose's pelvis above the middle of its ankles, metres.</summary>
	public static readonly float StandingHipHeight = FultonSkeleton.BindPosition(FultonBone.Pelvis).Y -
	                                                 0.5f * (FultonSkeleton.BindPosition(FultonBone.LFoot).Y + FultonSkeleton.BindPosition(FultonBone.RFoot).Y);

	/// <summary>How much of the stance there is <paramref name="sinceBrace"/> seconds after the brace.</summary>
	public static float WeightAt(float sinceBrace)
	{
		float x = Math.Clamp(sinceBrace / InSeconds, 0f, 1f);
		return float.IsFinite(x) ? x * x * (3f - 2f * x) : 0f;
	}

	/// <summary>Where the stance puts the pelvis over ankles at <paramref name="footLeft"/> and <paramref name="footRight"/>, the body facing <paramref name="facing"/>.</summary>
	public static Vector3 PelvisOver(Vector3 footLeft, Vector3 footRight, Quaternion facing)
	{
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, facing);
		return (footLeft + footRight) * 0.5f + Vector3.UnitY * (StandingHipHeight - HipDrop) - forward * HipBack;
	}

	/// <summary>
	/// The standing part of the solver's input for the stance: the body facing <paramref name="facing"/> (a turn about +Y) over the
	/// ankles at <paramref name="footLeft"/> and <paramref name="footRight"/> (world), the pelvis from <paramref name="pelvisFrom"/>
	/// (where it is without the stance) by <paramref name="weight"/>, the knees forward and a little out. The torso and legs take
	/// <paramref name="weight"/> of it; the key, the arms and the look are the caller's.
	/// </summary>
	public static void Fill(FultonBodyInput input, Quaternion facing, Vector3 footLeft, Vector3 footRight, Vector3 pelvisFrom, float weight)
	{
		float w = Math.Clamp(weight, 0f, 1f);
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, facing);
		float outward = KneeOut * (MathF.PI / 180f);
		input.Standing = true;
		input.Body = Quaternion.Normalize(facing);
		input.PelvisTarget = Vector3.Lerp(pelvisFrom, PelvisOver(footLeft, footRight, facing), w);
		input.PelvisTilt = PelvisTilt;
		input.FootLeft = footLeft;
		input.FootRight = footRight;
		input.PlantFeet = true;
		// The left knee turned out to the body's left (about +Y, toward -X), the right to its right.
		input.KneePoleLeft = Vector3.Transform(forward, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -outward));
		input.KneePoleRight = Vector3.Transform(forward, Quaternion.CreateFromAxisAngle(Vector3.UnitY, outward));
		input.TorsoWeight = w;
		input.LegWeight = w;
		input.ThighLeft = default;
		input.ShinLeft = default;
		input.ThighRight = default;
		input.ShinRight = default;
	}
}

/// <summary>
/// The clip-in's check (round 14): just after the click the right hand gives the carabiner a short tug down the line, as
/// anyone checks a clip has locked, and lets it come back before it is carried into the chest ring (FultonClipIn).
/// </summary>
public static class FultonClipInBeat
{
	/// <summary>Seconds after the brace the tug starts (the click is at 0.85 s), how long it pulls and how long it comes back.</summary>
	public const float TugFrom = 0.9f;
	public const float TugDownSeconds = 0.07f;
	public const float TugBackSeconds = 0.12f;
	/// <summary>How far down the line the carabiner is pulled, metres.</summary>
	public const float TugDepth = 0.035f;

	/// <summary>How far down the line the carabiner is pulled <paramref name="elapsed"/> seconds after the brace.</summary>
	public static float TugAt(float elapsed)
	{
		float t = elapsed - TugFrom;
		if (!(t > 0f) || t >= TugDownSeconds + TugBackSeconds)
		{
			return 0f;
		}

		return t < TugDownSeconds ? TugDepth * Ease(t / TugDownSeconds) : TugDepth * (1f - Ease((t - TugDownSeconds) / TugBackSeconds));
	}

	private static float Ease(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}
}

/// <summary>A handle (or anything held) as the hand sees it: its centre and its frame (+Y along it, +Z away from the body).</summary>
public readonly struct FultonGrip
{
	public FultonGrip(Vector3 position, Quaternion rotation)
	{
		Position = position;
		Rotation = rotation;
		Valid = true;
	}

	public Vector3 Position { get; }
	public Quaternion Rotation { get; }
	public bool Valid { get; }
}

/// <summary>What the body is posed from, one frame. World frame (Unity's in game; the site's in the preview).</summary>
public sealed class FultonBodyInput
{
	/// <summary>The body frame (right, up, forward) from the body on the line.</summary>
	public Quaternion Body = Quaternion.Identity;
	/// <summary>
	/// Where the chest ring must be (the line pulls there; the carrier keeps it on the planned path): EFT's
	/// own ring this frame, held at the facing the pose began with (<see cref="FultonBodySolver.RingPin"/>).
	/// </summary>
	public Vector3 RingTarget;
	/// <summary>The chest ring, in Spine3's frame (it rides on the harness).</summary>
	public Vector3 RingInSpine3;
	/// <summary>The strap handles, in Spine3's frame.</summary>
	public FultonGrip GripLeft;
	public FultonGrip GripRight;
	/// <summary>Something the right hand holds instead of its handle (the carabiner at the clip-in), world, and how much.</summary>
	public FultonGrip HoldRight;
	public float HoldRightWeight;
	/// <summary>The player's look, world. The head turns to it as far as the neck and chest allow.</summary>
	public Vector3 Look = Vector3.UnitZ;
	/// <summary>
	/// The first-person eye in the head bone's frame; zero: between the eyes of EFT's USEC head
	/// (<see cref="FultonBodySolver.EyeFromHeadBind"/>), which the game uses. EFT's own camera anchor is no eye
	/// for a drawn body: it hangs on Spine3 and sits in the neck, 6 cm below and 2 cm behind the head bone
	/// (measured in game, round 10 follow-up).
	/// </summary>
	public Vector3 EyeInHead;
	/// <summary>
	/// The front of what is worn on the upper chest (the shirt, a plate carrier, a rig): looking down, the
	/// head stops where the chin would meet it (<see cref="FultonBodySolver.ChinClearance"/>) and the chest
	/// and the eyes turn for the rest. Null: the neck's own range.
	/// </summary>
	public FultonChestSurface? Chest;
	/// <summary>Leg segments from the body on the line, world (zero: the bind pose's).</summary>
	public Vector3 ThighLeft;
	public Vector3 ShinLeft;
	public Vector3 ThighRight;
	public Vector3 ShinRight;
	public FultonBodyKey Key = FultonBodyKeys.Tow;
	/// <summary>
	/// Each side's own key for its shoulder, arm, hand, leg and foot (round 15, less mirrored: <see cref="FultonBodyKeys.SideAt"/>,
	/// <see cref="FultonBodyKeys.Sided"/>); null: <see cref="Key"/>. The torso always takes <see cref="Key"/>.
	/// </summary>
	public FultonBodyKey? KeyLeft;
	public FultonBodyKey? KeyRight;
	/// <summary>How much of the pose replaces EFT's: the torso (pelvis, spine, neck, head), the arms and hands, the legs and feet.</summary>
	public float TorsoWeight = 1f;
	public float ArmWeight = 1f;
	/// <summary>Each arm's own weight (the hoist clip-on: one hand reaches while the other is still EFT's); NaN: <see cref="ArmWeight"/>.</summary>
	public float ArmWeightLeft = float.NaN;
	public float ArmWeightRight = float.NaN;
	public float LegWeight = 1f;
	/// <summary>
	/// The bones as EFT has them this frame (local rotations; the pelvis's world rotation), to blend
	/// from. Null: the bind pose. Either way the pelvis goes where the chest ring lands on
	/// <see cref="RingTarget"/> (EFT's own ring this frame, in game).
	/// </summary>
	public Quaternion[]? Animated;
	/// <summary>
	/// Each bone's place on its parent to pose with (the pelvis's is not used). Null: the table's. In game EFT's
	/// own places blended toward the table's by how much of the pose each bone takes
	/// (<see cref="FultonSkeleton.PlacesToPose"/>), so the skeleton solved is the one drawn.
	/// </summary>
	public Vector3[]? Places;

	// The suit-up (FultonDonning): standing on the ground, not hanging from the ring. All off by default.

	/// <summary>
	/// On the ground: the pelvis goes to <see cref="PelvisTarget"/> (not where the ring lands on its target), tipped
	/// forward <see cref="PelvisTilt"/> degrees, and the legs reach the feet (<see cref="FootLeft"/>,
	/// <see cref="FootRight"/>) by two-bone inverse kinematics, the knees toward their poles, the soles flat.
	/// </summary>
	public bool Standing;
	public Vector3 PelvisTarget;
	public float PelvisTilt;
	/// <summary>The ankles (the foot bones), world, and where the knees point (world directions).</summary>
	public Vector3 FootLeft;
	public Vector3 FootRight;
	public Vector3 KneePoleLeft;
	public Vector3 KneePoleRight;
	/// <summary>
	/// Standing, the feet stay exactly where they stand at any <see cref="LegWeight"/> (the braced stance, round 15): part of the way
	/// from the animated legs to the solved ones, each leg is reached to its foot again with the knee where the blend has it, so
	/// nothing slides as the stance comes in. Off (the suit-up): the legs are blended by their weight alone.
	/// </summary>
	public bool PlantFeet;
	/// <summary>Something the left hand holds instead of its handle, world, and how much (as <see cref="HoldRight"/>).</summary>
	public FultonGrip HoldLeft;
	public float HoldLeftWeight;
	/// <summary>Each hand's own grip (as <see cref="FultonBodyKey.FingerCurl"/> and <see cref="FultonBodyKey.ThumbWrap"/>); NaN: the key's.</summary>
	public float FingerCurlLeft = float.NaN;
	public float FingerCurlRight = float.NaN;
	public float ThumbWrapLeft = float.NaN;
	public float ThumbWrapRight = float.NaN;
	/// <summary>Where each elbow points, in the chest's frame (+X right, +Y up, +Z forward); zero: down and out at the side.</summary>
	public Vector3 ElbowPoleLeft;
	public Vector3 ElbowPoleRight;
}

/// <summary>The pose solved for one frame.</summary>
public sealed class FultonBodyOutput
{
	/// <summary>Local rotations of every bone (the pelvis's is its world rotation), to write to the skeleton.</summary>
	public readonly Quaternion[] Local = new Quaternion[FultonSkeleton.Count];
	/// <summary>Each bone's place on its parent the pose was solved with (<see cref="FultonBodyInput.Places"/>, or the table's).</summary>
	public readonly Vector3[] Places = new Vector3[FultonSkeleton.Count];
	public readonly Quaternion[] WorldRotation = new Quaternion[FultonSkeleton.Count];
	public readonly Vector3[] WorldPosition = new Vector3[FultonSkeleton.Count];
	public Vector3 PelvisPosition;
	/// <summary>The first-person eye where the posed head carries it (EFT's Cam is placed by the skeleton in game).</summary>
	public Vector3 Eye;
	/// <summary>How far each fist's centre is from its handle, m (0 when it holds it).</summary>
	public float GripErrorLeft;
	public float GripErrorRight;
	/// <summary>The head's turn from the chest's forward toward the look, after the neck's limits, degrees.</summary>
	public float HeadYaw;
	public float HeadPitch;
	/// <summary>The look the head faces: the input's, or the nearest the neck and chest reach (world, unit).</summary>
	public Vector3 Look;
	/// <summary>Whether the input's look was beyond the range (and <see cref="Look"/> is the nearest one).</summary>
	public bool LookLimited;
	/// <summary>Whether the head stopped short of its range looking down, where the chin meets what is worn on the chest.</summary>
	public bool ChinStopped;
	/// <summary>How far the chin is in front of what is worn on the chest (<see cref="FultonBodyInput.Chest"/>), m (infinity where nothing is under it).</summary>
	public float ChinToChest;
	/// <summary>Where the chin is, in the harness's frame (Spine3 with the bind pose's axes), as the head is turned; zero with nothing worn measured.</summary>
	public Vector3 ChinInHarness;
	/// <summary>How far the eyes turn in the head, degrees, beyond what the neck and chest give (looking down at the hands, mostly).</summary>
	public float EyeYaw;
	public float EyePitch;
	/// <summary>Bend of each elbow and wrist, degrees (0 straight).</summary>
	public float ElbowLeft;
	public float ElbowRight;
	public float WristLeft;
	public float WristRight;
}

/// <summary>
/// Poses EFT's whole skeleton for the body on the line, from an authored pose (<see cref="FultonBodyKey"/>)
/// with the procedural motion over it: the pendulum's body frame and the legs from
/// FultonDangle (in the TSC Fulton add-on), the hands held on the harness's strap handles by two-bone inverse
/// kinematics with the fingers closed round them and the forearms' twist spread over EFT's twist
/// bones, the head turned toward the player's look within the neck's range, and the whole body
/// moved so the chest ring stays where the line has it (the carrier does the travelling; nothing
/// here moves the player). Pure and deterministic: the plugin, the tests and the preview
/// (plan-export) run the same code.
/// </summary>
public static class FultonBodySolver
{
	/// <summary>The neck and head turn this far from the chest toward the look, degrees.</summary>
	public const float HeadYawLimit = 70f;
	public const float HeadPitchUpLimit = 55f;
	public const float HeadPitchDownLimit = 60f;
	/// <summary>How much of the head's turn the neck takes.</summary>
	public const float NeckShare = 0.4f;
	/// <summary>
	/// Beyond the neck's range the chest helps: it curls forward this much more to look down, arches
	/// this much to look up and turns this much either way. The look is held inside the range
	/// (<see cref="FultonBodyOutput.Look"/>), so the head always faces the view: the camera never looks
	/// out of the head past its helmet.
	/// </summary>
	public const float SpineLookDown = 25f;
	public const float SpineLookUp = 20f;
	public const float SpineLookTurn = 15f;
	/// <summary>The fist round a handle: the full bend of each finger joint over EFT's relaxed hand, degrees (base, middle, tip).</summary>
	public static readonly Vector3 FingerGripBend = new(55f, 62f, 32f);
	/// <summary>The thumb round a handle: across the palm at its base, then its two joints bent, degrees.</summary>
	public static readonly Vector3 ThumbGripBend = new(30f, 20f, 25f);
	/// <summary>The wrist bends at most this far off the forearm (beyond it the elbow turns instead).</summary>
	public const float WristLimit = 70f;
	/// <summary>
	/// Looking down, the chin stops this far from what is worn on the chest (FultonBodyInput.Chest): on EFT's
	/// short-necked character it meets the collar of a shirt at about 25 degrees and a plate carrier sooner,
	/// long before the neck's own range, and the first-person camera at the eye would otherwise sink into it.
	/// </summary>
	public const float ChinClearance = 0.02f;
	/// <summary>The chin from the head bone in the bind pose, m: the point of EFT's USEC head's chin.</summary>
	public static readonly Vector3 ChinFromHeadBind = new(-0.008f, -0.069f, 0.116f);
	/// <summary>
	/// The eyes turn in the head this far beyond the neck and chest (people look down at their hands with
	/// their eyes as much as their head): the view, not the head, turns these last degrees.
	/// </summary>
	public const float EyeLookDown = 35f;
	public const float EyeLookUp = 25f;
	public const float EyeLookTurn = 30f;
	/// <summary>The chin stop's steps down from level, degrees (refined between the last two).</summary>
	private const float ChinStep = 2.5f;
	/// <summary>How far the elbow comes out and up (of its usual pole) while the right hand holds something in front.</summary>
	public const float HoldElbowOut = 0.9f;
	public const float HoldElbowLift = 0.5f;
	/// <summary>
	/// The right hand on the carabiner holds it upright in front of the chest as it would a pole, thumb up:
	/// the back of the hand faces this far round from the player's right toward the front, so with the
	/// elbow out to the side the wrist stays near straight (about 10 degrees, against 60-70 with the back
	/// of the hand square to the right). <see cref="CarabinerBackOfHand"/>.
	/// </summary>
	public const float CarabinerBackOfHandTurn = 50f;

	/// <summary>Where the back of the right hand faces on the carabiner, from the player's (horizontal) right and forward.</summary>
	public static Vector3 CarabinerBackOfHand(Vector3 right, Vector3 forward)
	{
		float turn = Deg(CarabinerBackOfHandTurn);
		return Vector3.Normalize(right * MathF.Cos(turn) + forward * MathF.Sin(turn));
	}

	/// <summary>
	/// Where the chest ring is pinned while the whole body is posed: <paramref name="ring"/> (EFT's own ring
	/// this frame) turned about the carried root's vertical from the player's facing now
	/// (<paramref name="yawNow"/>, degrees) back to the facing when the pose took the body
	/// (<paramref name="yawPinned"/>). EFT turns the body toward the look once it is past its hands-to-body
	/// angle, which swings the ring, a fifth of a metre in front of the root, round the root; the posed body
	/// faces the way the plan has it, so without this the whole hanging body, the line's end and the eye would
	/// slide round with the mouse (0.29 m for a look 90 degrees to the side). Unity's axes: +Y up, a facing
	/// of yaw degrees is (sin, 0, cos).
	/// </summary>
	public static Vector3 RingPin(Vector3 ring, Vector3 root, float yawNow, float yawPinned)
	{
		Quaternion back = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Deg(yawPinned - yawNow));
		return root + Vector3.Transform(ring - root, back);
	}

	/// <summary>
	/// The ring held for the posed body: where EFT's pelvis is now (<paramref name="pelvis"/>), turned back
	/// about the root to the facing the pose began with (<see cref="RingPin"/>), plus where the ring was from
	/// the pelvis then (<paramref name="ringFromPelvis"/>, world). The pelvis's own turn is left out, so
	/// EFT turning the body on the spot toward the look before the root follows moves nothing; its
	/// height is kept, so EFT standing up from the brace's crouch raises the body with it.
	/// </summary>
	public static Vector3 RingHeld(Vector3 pelvis, Vector3 root, float yawNow, float yawPinned, Vector3 ringFromPelvis) =>
		RingPin(pelvis, root, yawNow, yawPinned) + ringFromPelvis;
	/// <summary>
	/// The first-person eye from the head bone in the bind pose, m: between the eyes of EFT's USEC
	/// head (1.675 m up, 0.085 m in front of the spine in the bind pose). The game uses it too: EFT's own
	/// camera anchor hangs on Spine3 and, measured on the head in game, sits in the neck (round 10 put the
	/// view there, inside the drawn shirt), so it is logged but not used (<see cref="FultonBodyInput.EyeInHead"/>).
	/// </summary>
	public static readonly Vector3 EyeFromHeadBind = new(-0.001f, 0.045f, 0.105f);

	private static readonly Rig s_rig = new();

	/// <summary>The fist's centre (where a handle sits in a full grip), in the palm bone's frame.</summary>
	public static Vector3 GripCentreInPalm(bool left) => s_rig.GripInPalm[left ? 0 : 1];

	/// <summary>The first-person eye in the head bone's frame, between the eyes (<see cref="EyeFromHeadBind"/>).</summary>
	public static Vector3 EyeInHeadBind => s_rig.EyeInHead;

	/// <summary>
	/// What a hand holds as the solver puts it there (<see cref="FultonBodyInput.HoldLeft"/>): its fist's centre at
	/// <paramref name="position"/>, its fingers pointing <paramref name="fingers"/> (from the wrist to the knuckles)
	/// and its palm facing <paramref name="palm"/> before they close (world).
	/// </summary>
	public static FultonGrip HandGrip(Vector3 position, Vector3 fingers, Vector3 palm, bool left)
	{
		Vector3 n = SafeNormalize(palm, -Vector3.UnitY);
		Vector3 h = fingers - n * Vector3.Dot(fingers, n);
		h = SafeNormalize(h, SafeNormalize(Vector3.Cross(n, Vector3.UnitX), Vector3.UnitZ));
		// The solver's hand: its axis is HandSign x (lateral x palm normal), lateral running from the index to the little finger.
		Vector3 lateral = s_rig.HandSign[left ? 0 : 1] * Vector3.Cross(n, h);
		Vector3 along = -lateral;
		Vector3 outward = -n;
		return new FultonGrip(position, FultonBodyMath.Basis(Vector3.Cross(along, outward), along, outward));
	}

	/// <summary>
	/// The grip that puts a hand's palm bone at <paramref name="palm"/> with its fist's centre at <paramref name="fist"/>: the
	/// inverse of how <see cref="Solve"/> turns the palm onto a grip (inside the wrist's limit the palm lands there). Any frame
	/// will do, the palm and the grip in the same one (world for a hold, the chest's for a handle).
	/// </summary>
	public static FultonGrip GripForPalm(Vector3 fist, Quaternion palm, bool left)
	{
		Rig rig = s_rig;
		int s = left ? 0 : 1;
		FultonBone palmBone = FultonSkeleton.Side(FultonBone.LPalm, left);
		// The solver's palm: Basis(handAxis, lateral, handAxis x lateral) * HandBasisInverse * bind. Its basis back out:
		Quaternion basis = Quaternion.Normalize(Quaternion.Normalize(palm) * Quaternion.Conjugate(FultonSkeleton.BindRotation(palmBone)) *
		                                        Quaternion.Conjugate(rig.HandBasisInverse[s]));
		Vector3 lateral = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, basis));
		// handAxis = HandSign (lateral x palmNormal), so handAxis x lateral = HandSign palmNormal.
		Vector3 palmNormal = Vector3.Normalize(rig.HandSign[s] * Vector3.Transform(Vector3.UnitZ, basis));
		Vector3 along = -lateral;
		Vector3 outward = -palmNormal;
		return new FultonGrip(fist, FultonBodyMath.Basis(Vector3.Cross(along, outward), along, outward));
	}

	/// <summary>Solves the pose for <paramref name="input"/> into <paramref name="output"/> (no allocation).</summary>
	public static void Solve(FultonBodyInput input, FultonBodyOutput output)
	{
		Rig rig = s_rig;
		Quaternion[] local = output.Local;
		Quaternion[]? animated = input.Animated;
		float wTorso = Clamp01(input.TorsoWeight);
		float wArms = Clamp01(input.ArmWeight);
		float wLegs = Clamp01(input.LegWeight);
		FultonBodyKey key = input.Key;
		Vector3[]? places = input.Places is { Length: FultonSkeleton.Count } given ? given : null;
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			local[i] = animated != null ? animated[i] : FultonSkeleton.LocalRotation((FultonBone)i);
			Vector3 place = places != null ? places[i] : FultonSkeleton.LocalPosition((FultonBone)i);
			output.Places[i] = float.IsFinite(place.X + place.Y + place.Z) ? place : FultonSkeleton.LocalPosition((FultonBone)i);
		}

		Quaternion body = Quaternion.Normalize(input.Body);
		if (animated == null)
		{
			// No animation to blend from: the bind pose, turned to the body frame.
			local[(int)FultonBone.Pelvis] = Quaternion.Normalize(body * rig.PelvisInBody);
		}

		Vector3 right = Vector3.Transform(Vector3.UnitX, body);

		// The torso: the pelvis in the body frame, tipped back by half the spine's curl so the body's
		// middle stays on the frame (standing: tipped forward from the hips as asked), and the spine curled
		// forward over its three bones.
		float flex = Deg(key.SpineFlex);
		Quaternion pelvis = Quaternion.CreateFromAxisAngle(right, input.Standing ? Deg(input.PelvisTilt) : -0.5f * flex) * body * rig.PelvisInBody;
		local[(int)FultonBone.Pelvis] = Slerp(local[(int)FultonBone.Pelvis], pelvis, wTorso);
		for (int s = 0; s < 3; s++)
		{
			FultonBone bone = FultonBone.Spine1 + s;
			Quaternion curled = FultonSkeleton.LocalRotation(bone) * Quaternion.CreateFromAxisAngle(rig.SpineFlexAxis[s], flex * rig.SpineShare[s]);
			local[(int)bone] = Slerp(local[(int)bone], curled, wTorso);
		}

		local[(int)FultonBone.Ribcage] = Slerp(local[(int)FultonBone.Ribcage], FultonSkeleton.LocalRotation(FultonBone.Ribcage), wTorso);

		// Where the ring is with the pelvis at the origin: the pelvis is then moved to put it on its target
		// (standing, the pelvis goes where it is asked).
		output.PelvisPosition = Vector3.Zero;
		Forward(output, FultonBone.Pelvis, FultonBone.Spine3);
		Vector3 ring = output.WorldPosition[(int)FultonBone.Spine3] + Vector3.Transform(input.RingInSpine3, output.WorldRotation[(int)FultonBone.Spine3]);
		output.PelvisPosition = input.Standing ? input.PelvisTarget : input.RingTarget - ring;
		Forward(output, FultonBone.Pelvis, FultonBone.Spine3);

		// The look: the neck turns the head first, as far as its range and (looking down) the chin stop allow;
		// past that the chest curls, arches or turns; past that the eyes turn in the head; past that the look
		// is held at the edge of the range.
		Quaternion spine3 = output.WorldRotation[(int)FultonBone.Spine3];
		Quaternion chest = spine3 * rig.InverseSpine3Bind;
		Vector3 look = input.Look.LengthSquared() > 1e-8f ? Vector3.Normalize(input.Look) : Vector3.Transform(Vector3.UnitZ, chest);
		Vector3 inChest = Vector3.Transform(look, Quaternion.Conjugate(chest));
		// The look as a swing from the chest's forward (its turn toward the right and up, radians): it has no
		// turn flipping round as the look passes straight up or down, or past them (looking down at the
		// hands from above them is down, never round and back).
		Swing(inChest, out float yawWanted, out float pitchWanted);
		float headPitch = Math.Clamp(pitchWanted, -Deg(HeadPitchDownLimit), Deg(HeadPitchUpLimit));
		float headYaw = Math.Clamp(yawWanted, -Deg(HeadYawLimit), Deg(HeadYawLimit));
		Vector3 eyeInHead = input.EyeInHead.LengthSquared() > 1e-8f ? input.EyeInHead : rig.EyeInHead;
		output.ChinStopped = false;
		output.ChinToChest = float.PositiveInfinity;
		output.ChinInHarness = Vector3.Zero;
		if (input.Chest is { IsEmpty: false } worn)
		{
			// The chin stop: what is worn on the chest rides on Spine3, so only the neck and head's turn brings
			// the chin to it. Down from level in steps until the chin would come nearer than its clearance.
			if (headPitch < 0f && wTorso > 0f)
			{
				float stop = ChinStop(rig, worn, headYaw, headPitch);
				if (stop > headPitch)
				{
					headPitch = stop;
					output.ChinStopped = true;
				}
			}

			output.ChinInHarness = ChinInHarness(rig, headYaw, headPitch);
			output.ChinToChest = worn.InFront(output.ChinInHarness);
		}

		float chestPitch = Math.Clamp(pitchWanted - headPitch, -Deg(SpineLookDown), Deg(SpineLookUp));
		float chestYaw = Math.Clamp(yawWanted - headYaw, -Deg(SpineLookTurn), Deg(SpineLookTurn));
		float eyePitch = Math.Clamp(pitchWanted - headPitch - chestPitch, -Deg(EyeLookDown), Deg(EyeLookUp));
		float eyeYaw = Math.Clamp(yawWanted - headYaw - chestYaw, -Deg(EyeLookTurn), Deg(EyeLookTurn));
		if (wTorso > 0f && (MathF.Abs(chestPitch) > 1e-5f || MathF.Abs(chestYaw) > 1e-5f))
		{
			// The chest's share, over Spine2 and Spine3: curled (down) or arched (up) about the right, turned about the spine.
			for (int s = 1; s < 3; s++)
			{
				FultonBone bone = FultonBone.Spine1 + s;
				float share = s == 1 ? 0.4f : 0.6f;
				Quaternion helped = local[(int)bone] *
				                    Quaternion.CreateFromAxisAngle(rig.SpineFlexAxis[s], -chestPitch * share * wTorso) *
				                    Quaternion.CreateFromAxisAngle(rig.SpineTurnAxis[s], chestYaw * share * wTorso);
				local[(int)bone] = Quaternion.Normalize(helped);
			}

			// The ring stays where it is: the body moves round it (standing, the pelvis stays and the chest turns).
			output.PelvisPosition = Vector3.Zero;
			Forward(output, FultonBone.Pelvis, FultonBone.Spine3);
			ring = output.WorldPosition[(int)FultonBone.Spine3] + Vector3.Transform(input.RingInSpine3, output.WorldRotation[(int)FultonBone.Spine3]);
			output.PelvisPosition = input.Standing ? input.PelvisTarget : input.RingTarget - ring;
			Forward(output, FultonBone.Pelvis, FultonBone.Spine3);
			spine3 = output.WorldRotation[(int)FultonBone.Spine3];
			chest = spine3 * rig.InverseSpine3Bind;
		}

		output.HeadYaw = headYaw * (180f / MathF.PI);
		output.HeadPitch = headPitch * (180f / MathF.PI);
		output.EyeYaw = eyeYaw * (180f / MathF.PI);
		output.EyePitch = eyePitch * (180f / MathF.PI);
		Quaternion neckTurn = chest * Turn(headYaw * NeckShare, headPitch * NeckShare);
		Quaternion headTurn = chest * Turn(headYaw, headPitch);
		Quaternion neckWorld = neckTurn * FultonSkeleton.BindRotation(FultonBone.Neck);
		Quaternion headWorld = headTurn * FultonSkeleton.BindRotation(FultonBone.Head);
		local[(int)FultonBone.Neck] = Slerp(local[(int)FultonBone.Neck], Quaternion.Conjugate(spine3) * neckWorld, wTorso);
		Forward(output, FultonBone.Ribcage, FultonBone.Neck);
		local[(int)FultonBone.Head] = Slerp(local[(int)FultonBone.Head], Quaternion.Conjugate(output.WorldRotation[(int)FultonBone.Neck]) * headWorld, wTorso);
		Forward(output, FultonBone.Head, FultonBone.Head);
		output.Eye = output.WorldPosition[(int)FultonBone.Head] + Vector3.Transform(eyeInHead, output.WorldRotation[(int)FultonBone.Head]);
		// The look reached: the head's, turned by the eyes (the input's when it was in range).
		Vector3 reachable = Vector3.Transform(Vector3.Transform(Vector3.UnitZ, Turn(headYaw, headPitch) * Turn(eyeYaw, eyePitch)), chest);
		float reachedPitch = headPitch + chestPitch + eyePitch;
		float reachedYaw = headYaw + chestYaw + eyeYaw;
		bool limited = MathF.Abs(reachedPitch - pitchWanted) > 1e-4f || MathF.Abs(reachedYaw - yawWanted) > 1e-4f;
		output.LookLimited = wTorso > 0f && limited;
		output.Look = wTorso >= 1f
			? (limited ? Vector3.Normalize(reachable) : look)
			: Vector3.Normalize(Vector3.Lerp(look, limited ? reachable : look, wTorso));

		// The arms: shoulders, then each hand on its handle.
		for (int side = 0; side < 2; side++)
		{
			bool left = side == 0;
			float own = left ? input.ArmWeightLeft : input.ArmWeightRight;
			Arm(input, output, rig, left, (left ? input.KeyLeft : input.KeyRight) ?? key, float.IsNaN(own) ? wArms : Clamp01(own), chest);
		}

		// The legs from the body on the line, the feet pointed and the toes curled over them; standing, to the
		// feet on the ground, the soles flat.
		for (int side = 0; side < 2; side++)
		{
			bool left = side == 0;
			Vector3 thigh = left ? input.ThighLeft : input.ThighRight;
			Vector3 shin = left ? input.ShinLeft : input.ShinRight;
			if (input.Standing)
			{
				StandingLeg(input, output, rig, left, out thigh, out shin);
			}

			Leg(input, output, rig, left, (left ? input.KeyLeft : input.KeyRight) ?? key, wLegs, thigh, shin);
		}

		Forward(output, FultonBone.Pelvis, FultonBone.RToe);
	}

	/// <summary>Standing: the thigh and shin reaching the foot from the hip, the knee toward its pole (world directions).</summary>
	private static void StandingLeg(FultonBodyInput input, FultonBodyOutput output, Rig rig, bool left, out Vector3 thigh, out Vector3 shin)
	{
		FultonBone thigh1 = FultonSkeleton.Side(FultonBone.LThigh1, left);
		Quaternion pelvisWorld = output.WorldRotation[(int)FultonBone.Pelvis];
		Vector3 hip = output.PelvisPosition + Vector3.Transform(output.Places[(int)thigh1], pelvisWorld);
		Vector3 ankle = left ? input.FootLeft : input.FootRight;
		Vector3 pole = left ? input.KneePoleLeft : input.KneePoleRight;
		if (pole.LengthSquared() < 1e-8f)
		{
			pole = Vector3.Transform(Vector3.UnitZ, input.Body);
		}

		Vector3 knee = TwoBone(hip, ankle, rig.Thigh, rig.Shin, pole, out Vector3 reached);
		thigh = knee - hip;
		shin = reached - knee;
	}

	/// <summary>World transforms of the bones from <paramref name="from"/> to <paramref name="to"/> (in hierarchy order) from their locals.</summary>
	private static void Forward(FultonBodyOutput output, FultonBone from, FultonBone to)
	{
		for (int i = (int)from; i <= (int)to; i++)
		{
			FultonBone bone = (FultonBone)i;
			if (bone == FultonBone.Pelvis)
			{
				output.WorldRotation[i] = Quaternion.Normalize(output.Local[i]);
				output.WorldPosition[i] = output.PelvisPosition;
				continue;
			}

			int p = (int)FultonSkeleton.Parent(bone);
			output.WorldRotation[i] = Quaternion.Normalize(output.WorldRotation[p] * output.Local[i]);
			output.WorldPosition[i] = output.WorldPosition[p] + Vector3.Transform(output.Places[i], output.WorldRotation[p]);
		}
	}

	private static void Arm(FultonBodyInput input, FultonBodyOutput output, Rig rig, bool left, in FultonBodyKey key, float weight, Quaternion chest)
	{
		int s = left ? 0 : 1;
		Quaternion[] local = output.Local;
		FultonBone collar = FultonSkeleton.Side(FultonBone.LCollarbone, left);
		FultonBone upper = FultonSkeleton.Side(FultonBone.LUpperarm, left);
		FultonBone fore1 = FultonSkeleton.Side(FultonBone.LForearm1, left);
		FultonBone fore2 = FultonSkeleton.Side(FultonBone.LForearm2, left);
		FultonBone fore3 = FultonSkeleton.Side(FultonBone.LForearm3, left);
		FultonBone palm = FultonSkeleton.Side(FultonBone.LPalm, left);

		Quaternion collarPosed = FultonSkeleton.LocalRotation(collar) *
		                         Quaternion.CreateFromAxisAngle(rig.ClavicleRaiseAxis[s], Deg(key.ClavicleRaise)) *
		                         Quaternion.CreateFromAxisAngle(rig.ClavicleForwardAxis[s], Deg(key.ClavicleForward));
		local[(int)collar] = Slerp(local[(int)collar], collarPosed, weight);
		Forward(output, collar, upper);

		// What the hand holds: its handle on the harness, or (the right hand at the clip-in) the carabiner.
		FultonGrip handle = left ? input.GripLeft : input.GripRight;
		Quaternion spine3 = output.WorldRotation[(int)FultonBone.Spine3];
		Vector3 spine3Position = output.WorldPosition[(int)FultonBone.Spine3];
		bool hasHandle = handle.Valid;
		Vector3 gripPosition = hasHandle ? spine3Position + Vector3.Transform(handle.Position, spine3) : Vector3.Zero;
		Quaternion gripRotation = hasHandle ? spine3 * handle.Rotation : Quaternion.Identity;
		float holding = 0f;
		FultonGrip hold = left ? input.HoldLeft : input.HoldRight;
		float holdWeight = left ? input.HoldLeftWeight : input.HoldRightWeight;
		if (hold.Valid && holdWeight > 0f)
		{
			float h = Clamp01(holdWeight);
			holding = h;
			if (!hasHandle)
			{
				gripPosition = hold.Position;
				gripRotation = hold.Rotation;
				hasHandle = true;
			}
			else
			{
				gripPosition = Vector3.Lerp(gripPosition, hold.Position, h);
				gripRotation = Quaternion.Slerp(gripRotation, hold.Rotation, h);
			}
		}

		if (!hasHandle)
		{
			// Nothing to hold: EFT's arm (blended in by the caller's weight only for the shoulders).
			Forward(output, upper, FultonSkeleton.Side(FultonBone.LDigit53, left));
			return;
		}

		// The hand round the handle: index on top, palm toward the body, the fist's centre on it.
		Vector3 along = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, gripRotation));
		Vector3 outward = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, gripRotation));
		Vector3 lateral = -along;
		Vector3 palmNormal = -outward;
		Vector3 handAxis = rig.HandSign[s] * Vector3.Cross(lateral, palmNormal);
		Quaternion palmTarget = FultonBodyMath.Basis(handAxis, lateral, Vector3.Cross(handAxis, lateral)) * rig.HandBasisInverse[s] *
		                        FultonSkeleton.BindRotation(palm);
		Vector3 wristTarget = gripPosition - Vector3.Transform(rig.GripInPalm[s], palmTarget);

		// Two bones from the shoulder to the wrist, the elbow down and out at the side.
		Vector3 shoulder = output.WorldPosition[(int)upper];
		float a = rig.UpperArm;
		float b = rig.Forearm;
		Vector3 bodyOut = left ? -Vector3.UnitX : Vector3.UnitX;
		// Holding something up in front (the carabiner), the elbow comes up and out to the side, so the
		// forearm points in across the chest and the wrist stays near straight.
		Vector3 poleBody = Vector3.Normalize(bodyOut * (0.35f + key.ElbowOut + HoldElbowOut * holding) - (1f - HoldElbowLift * holding) * Vector3.UnitY -
		                                     0.35f * Vector3.UnitZ);
		Vector3 asked = left ? input.ElbowPoleLeft : input.ElbowPoleRight;
		if (asked.LengthSquared() > 1e-8f)
		{
			poleBody = Vector3.Normalize(asked);
		}

		Vector3 pole = Vector3.Transform(poleBody, chest);
		Vector3 elbow = TwoBone(shoulder, wristTarget, a, b, pole, out Vector3 wrist);
		Vector3 upperAlong = elbow - shoulder;
		Vector3 lowerAlong = wrist - elbow;
		Vector3 hinge = Vector3.Cross(upperAlong, lowerAlong);
		if (hinge.LengthSquared() < 1e-10f)
		{
			hinge = Vector3.Cross(upperAlong, pole);
		}

		hinge = SafeNormalize(hinge, Vector3.UnitY);
		Quaternion upperWorld = Frame(upperAlong, hinge) * rig.ArmUpperOffset[s];
		Quaternion lowerWorld = Frame(lowerAlong, hinge) * rig.ArmLowerOffset[s];
		Quaternion collarWorld = output.WorldRotation[(int)collar];
		local[(int)upper] = Slerp(local[(int)upper], Quaternion.Conjugate(collarWorld) * upperWorld, weight);
		Forward(output, upper, upper);
		local[(int)fore1] = Slerp(local[(int)fore1], Quaternion.Conjugate(output.WorldRotation[(int)upper]) * lowerWorld, weight);
		Forward(output, fore1, fore1);

		// The forearm's twist toward the hand, a third on each twist bone; the wrist bends the rest.
		Quaternion f1 = output.WorldRotation[(int)fore1];
		Quaternion untwisted = f1 * FultonSkeleton.LocalRotation(fore2) * FultonSkeleton.LocalRotation(fore3) * FultonSkeleton.LocalRotation(palm);
		Vector3 forearmAxis = SafeNormalize(lowerAlong, Vector3.UnitY);
		float twist = TwistAbout(palmTarget * Quaternion.Conjugate(untwisted), forearmAxis);
		Quaternion t1 = Quaternion.CreateFromAxisAngle(forearmAxis, twist / 3f);
		Quaternion f2World = t1 * f1 * FultonSkeleton.LocalRotation(fore2);
		Quaternion f3World = t1 * t1 * f1 * FultonSkeleton.LocalRotation(fore2) * FultonSkeleton.LocalRotation(fore3);
		local[(int)fore2] = Slerp(local[(int)fore2], Quaternion.Conjugate(f1) * f2World, weight);
		local[(int)fore3] = Slerp(local[(int)fore3], Quaternion.Conjugate(f2World) * f3World, weight);
		Forward(output, fore2, fore3);
		Quaternion palmWorld = LimitBend(palmTarget, output.WorldRotation[(int)fore3] * FultonSkeleton.LocalRotation(palm), Deg(WristLimit));
		local[(int)palm] = Slerp(local[(int)palm], Quaternion.Conjugate(output.WorldRotation[(int)fore3]) * palmWorld, weight);
		Forward(output, palm, palm);

		// The fingers and thumb closed round it.
		float curl = left ? input.FingerCurlLeft : input.FingerCurlRight;
		float wrap = left ? input.ThumbWrapLeft : input.ThumbWrapRight;
		curl = float.IsNaN(curl) ? key.FingerCurl : curl;
		wrap = float.IsNaN(wrap) ? key.ThumbWrap : wrap;
		for (int finger = 1; finger <= 5; finger++)
		{
			for (int joint = 1; joint <= 3; joint++)
			{
				FultonBone digit = FultonSkeleton.Digit(left, finger, joint);
				float bend = finger == 1
					? wrap * (joint == 1 ? ThumbGripBend.X : joint == 2 ? ThumbGripBend.Y : ThumbGripBend.Z)
					: curl * (joint == 1 ? FingerGripBend.X : joint == 2 ? FingerGripBend.Y : FingerGripBend.Z);
				Quaternion curled = FultonSkeleton.LocalRotation(digit) * Quaternion.CreateFromAxisAngle(rig.DigitAxis[s, (finger - 1) * 3 + joint - 1], Deg(bend));
				local[(int)digit] = Slerp(local[(int)digit], curled, weight);
			}
		}

		Forward(output, FultonSkeleton.Digit(left, 1, 1), FultonSkeleton.Digit(left, 5, 3));
		Vector3 fist = output.WorldPosition[(int)palm] + Vector3.Transform(rig.GripInPalm[s], output.WorldRotation[(int)palm]);
		float error = Vector3.Distance(fist, gripPosition);
		float elbowBend = Angle(upperAlong, lowerAlong);
		float wristBend = Angle(Vector3.Transform(rig.HandAxisInPalm[s], output.WorldRotation[(int)palm]), lowerAlong);
		if (left)
		{
			output.GripErrorLeft = error;
			output.ElbowLeft = elbowBend;
			output.WristLeft = wristBend;
		}
		else
		{
			output.GripErrorRight = error;
			output.ElbowRight = elbowBend;
			output.WristRight = wristBend;
		}
	}

	private static void Leg(FultonBodyInput input, FultonBodyOutput output, Rig rig, bool left, in FultonBodyKey key, float weight, Vector3 thigh,
		Vector3 shin)
	{
		int s = left ? 0 : 1;
		Quaternion[] local = output.Local;
		FultonBone thigh1 = FultonSkeleton.Side(FultonBone.LThigh1, left);
		FultonBone calf = FultonSkeleton.Side(FultonBone.LCalf, left);
		FultonBone foot = FultonSkeleton.Side(FultonBone.LFoot, left);
		FultonBone toe = FultonSkeleton.Side(FultonBone.LToe, left);
		FultonBone thigh2 = FultonSkeleton.Side(FultonBone.LThigh2, left);
		local[(int)thigh2] = Slerp(local[(int)thigh2], FultonSkeleton.LocalRotation(thigh2), weight);
		Forward(output, thigh1, thigh1);
		if (thigh.LengthSquared() > 1e-8f && shin.LengthSquared() > 1e-8f)
		{
			// Both bones turn about the knee's hinge (the body's right across the thigh: FultonBodyMath.HingeAxis).
			Quaternion pelvis = output.WorldRotation[(int)FultonBone.Pelvis];
			Vector3 right = Vector3.Transform(Vector3.UnitX, pelvis * rig.InversePelvisInBody);
			Vector3 hinge = FultonBodyMath.HingeAxis(Vector3.Normalize(thigh), right);
			Quaternion thighWorld = Frame(thigh, hinge) * rig.LegUpperOffset[s];
			Quaternion shinWorld = Frame(shin, hinge) * rig.LegLowerOffset[s];
			local[(int)thigh1] = Slerp(local[(int)thigh1], Quaternion.Conjugate(pelvis) * thighWorld, weight);
			Forward(output, thigh1, thigh2);
			local[(int)calf] = Slerp(local[(int)calf], Quaternion.Conjugate(output.WorldRotation[(int)thigh2]) * shinWorld, weight);
			if (input.Standing && input.PlantFeet && weight < 1f)
			{
				PlantFoot(input, output, left, thigh1, thigh2, calf, foot);
			}
		}

		Quaternion pointed = FultonSkeleton.LocalRotation(foot) * Quaternion.CreateFromAxisAngle(rig.FootPointAxis[s], Deg(key.FootPoint));
		if (input.Standing)
		{
			// The sole flat on the ground, the foot turned with the body: the bind pose's foot in the body frame.
			Forward(output, thigh1, calf);
			Quaternion flat = Quaternion.Normalize(input.Body) * FultonSkeleton.BindRotation(foot);
			pointed = Quaternion.Normalize(Quaternion.Conjugate(output.WorldRotation[(int)calf]) * flat);
		}

		local[(int)foot] = Slerp(local[(int)foot], pointed, weight);
		Quaternion curled = FultonSkeleton.LocalRotation(toe) * Quaternion.CreateFromAxisAngle(rig.ToeCurlAxis[s], Deg(key.ToeCurl));
		local[(int)toe] = Slerp(local[(int)toe], curled, weight);
		Forward(output, thigh1, toe);
	}

	/// <summary>
	/// A leg blended part of the way between two that each reach the foot reaches it no longer (the foot slides): reached to it again,
	/// the knee kept toward where the blend has it and each bone turned the least that does it (its roll kept).
	/// </summary>
	private static void PlantFoot(FultonBodyInput input, FultonBodyOutput output, bool left, FultonBone thigh1, FultonBone thigh2, FultonBone calf,
		FultonBone foot)
	{
		Quaternion[] local = output.Local;
		Forward(output, thigh1, foot);
		Vector3 hip = output.WorldPosition[(int)thigh1];
		Vector3 knee = output.WorldPosition[(int)calf];
		Vector3 ankle = output.WorldPosition[(int)foot];
		Vector3 target = left ? input.FootLeft : input.FootRight;
		Vector3 line = SafeNormalize(target - hip, Vector3.UnitY);
		Vector3 toward = knee - hip - line * Vector3.Dot(knee - hip, line);
		if (toward.LengthSquared() < 1e-10f)
		{
			return;
		}

		Vector3 kneeTo = TwoBone(hip, target, Vector3.Distance(hip, knee), Vector3.Distance(knee, ankle), toward, out Vector3 reached);
		Quaternion thighWorld = Quaternion.Normalize(FultonBodyMath.FromTo(SafeNormalize(knee - hip, line), SafeNormalize(kneeTo - hip, line)) *
		                                             output.WorldRotation[(int)thigh1]);
		local[(int)thigh1] = Quaternion.Normalize(Quaternion.Conjugate(output.WorldRotation[(int)FultonBone.Pelvis]) * thighWorld);
		Forward(output, thigh1, foot);
		Vector3 kneeNow = output.WorldPosition[(int)calf];
		Quaternion calfWorld = Quaternion.Normalize(FultonBodyMath.FromTo(SafeNormalize(output.WorldPosition[(int)foot] - kneeNow, line),
			                                            SafeNormalize(reached - kneeNow, line)) * output.WorldRotation[(int)calf]);
		local[(int)calf] = Quaternion.Normalize(Quaternion.Conjugate(output.WorldRotation[(int)thigh2]) * calfWorld);
		Forward(output, thigh1, calf);
	}

	/// <summary>
	/// Two bones of lengths <paramref name="a"/> and <paramref name="b"/> from <paramref name="root"/>
	/// toward <paramref name="target"/>, bending toward <paramref name="pole"/>: returns the middle
	/// joint; <paramref name="end"/> is where the end reaches (the target, or as near as the bones go).
	/// </summary>
	public static Vector3 TwoBone(Vector3 root, Vector3 target, float a, float b, Vector3 pole, out Vector3 end)
	{
		Vector3 d = target - root;
		float length = d.Length();
		Vector3 u = length > 1e-6f ? d / length : SafeNormalize(pole, -Vector3.UnitY);
		float reach = Math.Clamp(length, MathF.Abs(a - b) + 1e-4f, a + b - 1e-4f);
		float cos = Math.Clamp((a * a + reach * reach - b * b) / (2f * a * reach), -1f, 1f);
		float sin = MathF.Sqrt(Math.Max(0f, 1f - cos * cos));
		Vector3 v = pole - u * Vector3.Dot(pole, u);
		if (v.LengthSquared() < 1e-10f)
		{
			v = Vector3.Cross(u, MathF.Abs(u.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
		}

		v = Vector3.Normalize(v);
		end = root + u * reach;
		return root + a * (cos * u + sin * v);
	}

	/// <summary>A segment's frame: +X along it, +Y the hinge square to it, +Z across both.</summary>
	private static Quaternion Frame(Vector3 along, Vector3 hinge)
	{
		Vector3 x = SafeNormalize(along, -Vector3.UnitY);
		Vector3 y = hinge - x * Vector3.Dot(hinge, x);
		if (y.LengthSquared() < 1e-8f)
		{
			y = Vector3.Cross(x, MathF.Abs(x.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
		}

		y = Vector3.Normalize(y);
		return FultonBodyMath.Basis(x, y, Vector3.Cross(x, y));
	}

	/// <summary>
	/// The head pitch (radians, negative down) at which the chin would come within <see cref="ChinClearance"/>
	/// of <paramref name="worn"/>, going down from level to <paramref name="wanted"/> (which is returned when
	/// it never does). Stepped, not bisected: past the surface the chin would be inside the chest, where
	/// its distance to the surface's points grows again.
	/// </summary>
	private static float ChinStop(Rig rig, FultonChestSurface worn, float yaw, float wanted)
	{
		float step = Deg(ChinStep);
		float previous = 0f;
		if (worn.InFront(ChinInHarness(rig, yaw, 0f)) < ChinClearance)
		{
			return 0f;
		}

		for (float pitch = -step; ; pitch -= step)
		{
			bool last = pitch <= wanted;
			float at = last ? wanted : pitch;
			if (worn.InFront(ChinInHarness(rig, yaw, at)) < ChinClearance)
			{
				// Between the last clear step and this one.
				float clear = previous;
				float blocked = at;
				for (int i = 0; i < 6; i++)
				{
					float mid = 0.5f * (clear + blocked);
					if (worn.InFront(ChinInHarness(rig, yaw, mid)) < ChinClearance)
					{
						blocked = mid;
					}
					else
					{
						clear = mid;
					}
				}

				return clear;
			}

			if (last)
			{
				return wanted;
			}

			previous = at;
		}
	}

	/// <summary>
	/// The chin with the neck and head turned <paramref name="yaw"/>, <paramref name="pitch"/> from the chest
	/// (as the solver turns them), in the harness's frame: Spine3 with the bind pose's axes (+X right, +Y up, +Z forward).
	/// </summary>
	private static Vector3 ChinInHarness(Rig rig, float yaw, float pitch)
	{
		Quaternion neck = rig.InverseSpine3Bind * Turn(yaw * NeckShare, pitch * NeckShare) * FultonSkeleton.BindRotation(FultonBone.Neck);
		Vector3 head = FultonSkeleton.LocalPosition(FultonBone.Neck) + Vector3.Transform(FultonSkeleton.LocalPosition(FultonBone.Head), neck);
		Quaternion headRotation = rig.InverseSpine3Bind * Turn(yaw, pitch) * FultonSkeleton.BindRotation(FultonBone.Head);
		Vector3 chin = head + Vector3.Transform(rig.ChinInHead, headRotation);
		return Vector3.Transform(chin, FultonSkeleton.BindRotation(FultonBone.Spine3));
	}

	/// <summary>
	/// <paramref name="direction"/> (unit, the chest's frame) as a swing from forward: how far it turns toward
	/// the right (<paramref name="yaw"/>) and up (<paramref name="pitch"/>), radians, their combined length the
	/// whole angle from forward. Straight back is a turn to the right.
	/// </summary>
	public static void Swing(Vector3 direction, out float yaw, out float pitch)
	{
		float side = MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
		float angle = MathF.Atan2(side, direction.Z);
		if (side < 1e-6f)
		{
			yaw = direction.Z < 0f ? MathF.PI : 0f;
			pitch = 0f;
			return;
		}

		yaw = angle * direction.X / side;
		pitch = angle * direction.Y / side;
	}

	/// <summary>
	/// The turn from the chest that <see cref="Swing"/> describes: about the axis square to forward, toward the
	/// right by <paramref name="yaw"/> and up by <paramref name="pitch"/> (radians) together, with no twist.
	/// </summary>
	private static Quaternion Turn(float yaw, float pitch)
	{
		float angle = MathF.Sqrt(yaw * yaw + pitch * pitch);
		if (angle < 1e-7f)
		{
			return Quaternion.Identity;
		}

		// Up is a turn about -X (forward toward +Y), right a turn about +Y (forward toward +X).
		return Quaternion.CreateFromAxisAngle(new Vector3(-pitch / angle, yaw / angle, 0f), angle);
	}

	/// <summary>The twist of <paramref name="q"/> about unit <paramref name="axis"/>, radians (swing-twist).</summary>
	private static float TwistAbout(Quaternion q, Vector3 axis)
	{
		float along = q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z;
		float angle = 2f * MathF.Atan2(along, q.W);
		// The shortest way round.
		if (angle > MathF.PI)
		{
			angle -= 2f * MathF.PI;
		}
		else if (angle < -MathF.PI)
		{
			angle += 2f * MathF.PI;
		}

		return angle;
	}

	/// <summary><paramref name="target"/>, or as near as <paramref name="limit"/> from <paramref name="neutral"/> (a joint's range).</summary>
	private static Quaternion LimitBend(Quaternion target, Quaternion neutral, float limit)
	{
		Quaternion delta = Quaternion.Normalize(target * Quaternion.Conjugate(neutral));
		float w = Math.Clamp(MathF.Abs(delta.W), 0f, 1f);
		float angle = 2f * MathF.Acos(w);
		if (angle <= limit || angle < 1e-6f)
		{
			return target;
		}

		return Quaternion.Slerp(neutral, target, limit / angle);
	}

	private static Quaternion Slerp(Quaternion from, Quaternion to, float weight)
	{
		if (weight >= 1f)
		{
			return Quaternion.Normalize(to);
		}

		return weight <= 0f ? from : Quaternion.Normalize(Quaternion.Slerp(from, to, weight));
	}

	private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : fallback;

	private static float Angle(Vector3 a, Vector3 b)
	{
		float la = a.Length();
		float lb = b.Length();
		if (la < 1e-8f || lb < 1e-8f)
		{
			return 0f;
		}

		return MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / (la * lb), -1f, 1f)) * (180f / MathF.PI);
	}

	private static float Clamp01(float v) => float.IsNaN(v) ? 0f : Math.Clamp(v, 0f, 1f);

	private static float Deg(float degrees) => degrees * (MathF.PI / 180f);

	/// <summary>What the solver needs from the bind pose, worked out once from <see cref="FultonSkeleton"/>.</summary>
	private sealed class Rig
	{
		public readonly Quaternion PelvisInBody;
		public readonly Quaternion InversePelvisInBody;
		public readonly Quaternion InverseSpine3Bind;
		public readonly Vector3[] SpineFlexAxis = new Vector3[3];
		public readonly Vector3[] SpineTurnAxis = new Vector3[3];
		/// <summary>The spine's curl shared over Spine1, Spine2 and Spine3.</summary>
		public readonly float[] SpineShare = { 0.3f, 0.35f, 0.35f };
		public readonly Vector3 EyeInHead;
		public readonly Vector3 ChinInHead;
		public readonly Vector3[] ClavicleRaiseAxis = new Vector3[2];
		public readonly Vector3[] ClavicleForwardAxis = new Vector3[2];
		public readonly float UpperArm;
		public readonly float Forearm;
		public readonly float Thigh;
		public readonly float Shin;
		public readonly Quaternion[] ArmUpperOffset = new Quaternion[2];
		public readonly Quaternion[] ArmLowerOffset = new Quaternion[2];
		public readonly Quaternion[] LegUpperOffset = new Quaternion[2];
		public readonly Quaternion[] LegLowerOffset = new Quaternion[2];
		public readonly Quaternion[] HandBasisInverse = new Quaternion[2];
		/// <summary>+1 where the hand's axes (along, across, out of the palm) turn as X, Y, Z do; -1 where they are mirrored (the other hand).</summary>
		public readonly float[] HandSign = new float[2];
		public readonly Vector3[] GripInPalm = new Vector3[2];
		public readonly Vector3[] HandAxisInPalm = new Vector3[2];
		public readonly Vector3[,] DigitAxis = new Vector3[2, 15];
		public readonly Vector3[] FootPointAxis = new Vector3[2];
		public readonly Vector3[] ToeCurlAxis = new Vector3[2];

		public Rig()
		{
			// The bind pose stands facing +Z, up +Y: its body frame is the identity.
			PelvisInBody = FultonSkeleton.BindRotation(FultonBone.Pelvis);
			InversePelvisInBody = Quaternion.Conjugate(PelvisInBody);
			InverseSpine3Bind = Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
			for (int s = 0; s < 3; s++)
			{
				FultonBone bone = FultonBone.Spine1 + s;
				FultonBone above = s < 2 ? bone + 1 : FultonBone.Neck;
				// Curled forward: what is above the bone moves forward.
				SpineFlexAxis[s] = Signed(bone, Vector3.UnitX, above, Vector3.UnitZ);
				// Turned about the spine's own up, positive toward the right (+X from +Z), as the look's yaw.
				SpineTurnAxis[s] = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(FultonSkeleton.BindRotation(bone)));
			}

			FultonBone headBone = FultonBone.Head;
			EyeInHead = Vector3.Transform(EyeFromHeadBind, Quaternion.Conjugate(FultonSkeleton.BindRotation(headBone)));
			ChinInHead = Vector3.Transform(ChinFromHeadBind, Quaternion.Conjugate(FultonSkeleton.BindRotation(headBone)));
			UpperArm = FultonSkeleton.LocalPosition(FultonBone.LForearm1).Length();
			Forearm = Vector3.Distance(FultonSkeleton.BindPosition(FultonBone.LForearm1), FultonSkeleton.BindPosition(FultonBone.LPalm));
			Thigh = Vector3.Distance(FultonSkeleton.BindPosition(FultonBone.LThigh1), FultonSkeleton.BindPosition(FultonBone.LCalf));
			Shin = Vector3.Distance(FultonSkeleton.BindPosition(FultonBone.LCalf), FultonSkeleton.BindPosition(FultonBone.LFoot));
			for (int s = 0; s < 2; s++)
			{
				bool left = s == 0;
				FultonBone collar = FultonSkeleton.Side(FultonBone.LCollarbone, left);
				FultonBone upper = FultonSkeleton.Side(FultonBone.LUpperarm, left);
				// Raised: the shoulder moves up; drawn forward: it moves forward.
				ClavicleRaiseAxis[s] = Signed(collar, Vector3.UnitZ, upper, Vector3.UnitY);
				ClavicleForwardAxis[s] = Signed(collar, Vector3.UnitY, upper, Vector3.UnitZ);

				FultonBone fore1 = FultonSkeleton.Side(FultonBone.LForearm1, left);
				FultonBone palm = FultonSkeleton.Side(FultonBone.LPalm, left);
				Vector3 shoulder = FultonSkeleton.BindPosition(upper);
				Vector3 elbow = FultonSkeleton.BindPosition(fore1);
				Vector3 wrist = FultonSkeleton.BindPosition(palm);
				Vector3 armHinge = Vector3.Normalize(Vector3.Cross(elbow - shoulder, wrist - elbow));
				ArmUpperOffset[s] = Quaternion.Conjugate(Frame(elbow - shoulder, armHinge)) * FultonSkeleton.BindRotation(upper);
				ArmLowerOffset[s] = Quaternion.Conjugate(Frame(wrist - elbow, armHinge)) * FultonSkeleton.BindRotation(fore1);

				FultonBone thigh = FultonSkeleton.Side(FultonBone.LThigh1, left);
				FultonBone calf = FultonSkeleton.Side(FultonBone.LCalf, left);
				FultonBone foot = FultonSkeleton.Side(FultonBone.LFoot, left);
				FultonBone toe = FultonSkeleton.Side(FultonBone.LToe, left);
				Vector3 hip = FultonSkeleton.BindPosition(thigh);
				Vector3 knee = FultonSkeleton.BindPosition(calf);
				Vector3 ankle = FultonSkeleton.BindPosition(foot);
				// As the body on the line turns them: about the body's right across the thigh.
				Vector3 legHinge = FultonBodyMath.HingeAxis(Vector3.Normalize(knee - hip), Vector3.UnitX);
				LegUpperOffset[s] = Quaternion.Conjugate(Frame(knee - hip, legHinge)) * FultonSkeleton.BindRotation(thigh);
				LegLowerOffset[s] = Quaternion.Conjugate(Frame(ankle - knee, legHinge)) * FultonSkeleton.BindRotation(calf);
				// Pointed: the toes go down and back, away from the shin's front; curled: the toe tips down.
				FootPointAxis[s] = Signed(foot, Vector3.UnitX, toe, -Vector3.UnitY);
				ToeCurlAxis[s] = Signed(toe, Vector3.UnitX, toe, -Vector3.UnitY, tipOffset: new Vector3(-0.06f, 0f, 0f));

				// The hand's own frame in the bind pose: along it (wrist to the middle knuckle), across
				// it (index to little finger) and out of the palm (the side the fingers curl to).
				Vector3 palmPosition = FultonSkeleton.BindPosition(palm);
				Vector3 handAxis = Vector3.Normalize(FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 3, 1)) - palmPosition);
				Vector3 across = FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 5, 1)) - FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 2, 1));
				Vector3 lateral = Vector3.Normalize(across - handAxis * Vector3.Dot(across, handAxis));
				Vector3 normal = Vector3.Normalize(Vector3.Cross(handAxis, lateral));
				Vector3 curl = FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 3, 3)) - FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 3, 2));
				if (Vector3.Dot(curl, normal) < 0f)
				{
					normal = -normal;
				}

				HandBasisInverse[s] = Quaternion.Conjugate(FultonBodyMath.Basis(handAxis, lateral, Vector3.Cross(handAxis, lateral)));
				HandSign[s] = Vector3.Dot(Vector3.Cross(lateral, normal), handAxis) >= 0f ? 1f : -1f;
				Quaternion palmBind = FultonSkeleton.BindRotation(palm);
				HandAxisInPalm[s] = Vector3.Transform(handAxis, Quaternion.Conjugate(palmBind));
				// The fist's centre: at the knuckles, a little short of them, on the palm's side.
				Vector3 knuckles = (FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 2, 1)) + FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 3, 1)) +
				                    FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 4, 1)) + FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, 5, 1))) / 4f;
				Vector3 fist = knuckles - 0.012f * handAxis + 0.028f * normal;
				GripInPalm[s] = Vector3.Transform(fist - palmPosition, Quaternion.Conjugate(palmBind));

				for (int finger = 1; finger <= 5; finger++)
				{
					for (int joint = 1; joint <= 3; joint++)
					{
						FultonBone digit = FultonSkeleton.Digit(left, finger, joint);
						Vector3 at = FultonSkeleton.BindPosition(digit);
						Vector3 next = joint < 3
							? FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, finger, joint + 1))
							: at + (at - FultonSkeleton.BindPosition(FultonSkeleton.Digit(left, finger, joint - 1)));
						Vector3 direction = Vector3.Normalize(next - at);
						// Fingers close toward the palm; the thumb comes across it toward the little finger's side.
						Vector3 toward = finger == 1 ? Vector3.Normalize(normal + 0.6f * lateral) : normal;
						Vector3 axis = Vector3.Cross(direction, toward);
						axis = axis.LengthSquared() > 1e-10f ? Vector3.Normalize(axis) : lateral;
						DigitAxis[s, (finger - 1) * 3 + joint - 1] = Vector3.Transform(axis, Quaternion.Conjugate(FultonSkeleton.BindRotation(digit)));
					}
				}
			}
		}

		/// <summary>
		/// <paramref name="worldAxis"/> (bind pose) in <paramref name="bone"/>'s frame, signed so that a
		/// small positive turn about it moves <paramref name="moved"/> (or a point
		/// <paramref name="tipOffset"/> from it) toward <paramref name="toward"/>.
		/// </summary>
		private static Vector3 Signed(FultonBone bone, Vector3 worldAxis, FultonBone moved, Vector3 toward, Vector3 tipOffset = default)
		{
			Quaternion bind = FultonSkeleton.BindRotation(bone);
			Vector3 pivot = FultonSkeleton.BindPosition(bone);
			Vector3 point = FultonSkeleton.BindPosition(moved) + Vector3.Transform(tipOffset, FultonSkeleton.BindRotation(moved));
			Vector3 axis = Vector3.Transform(worldAxis, Quaternion.Conjugate(bind));
			Vector3 turned = pivot + Vector3.Transform(point - pivot, Quaternion.CreateFromAxisAngle(worldAxis, 0.05f));
			return Vector3.Dot(turned - point, toward) >= 0f ? axis : -axis;
		}
	}
}

/// <summary>
/// The front of what is worn on the upper chest, as the chin stop needs it: from points of the shirt and the
/// armour or rig (harness frame: Spine3 with the bind pose's axes, +X right, +Y up, +Z forward), how far
/// forward the front reaches over each 2 cm square of the chest, the squares widened by one so a few
/// sampled points cover the surface between them. A point is behind the front, and so inside what is worn,
/// when it is less far forward than the front over it. Pure; built once per harness fit.
/// </summary>
public sealed class FultonChestSurface
{
	public const float Cell = 0.02f;
	private const float MinX = -0.3f;
	private const float MinY = -0.05f;
	private const int Columns = 30;
	private const int Rows = 20;
	private readonly float[] _front = new float[Columns * Rows];

	public FultonChestSurface(IReadOnlyList<Vector3> points)
	{
		var measured = new float[Columns * Rows];
		for (int i = 0; i < measured.Length; i++)
		{
			measured[i] = float.NegativeInfinity;
		}

		int count = 0;
		for (int i = 0; i < points.Count; i++)
		{
			Vector3 p = points[i];
			if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) || !TryCell(p, out int c, out int r))
			{
				continue;
			}

			int k = r * Columns + c;
			measured[k] = Math.Max(measured[k], p.Z);
			count++;
		}

		Points = count;
		for (int r = 0; r < Rows; r++)
		{
			for (int c = 0; c < Columns; c++)
			{
				float front = float.NegativeInfinity;
				for (int dr = -1; dr <= 1; dr++)
				{
					for (int dc = -1; dc <= 1; dc++)
					{
						int rr = r + dr;
						int cc = c + dc;
						if (rr >= 0 && rr < Rows && cc >= 0 && cc < Columns)
						{
							front = Math.Max(front, measured[rr * Columns + cc]);
						}
					}
				}

				_front[r * Columns + c] = front;
			}
		}
	}

	/// <summary>How many of the points were on the chest.</summary>
	public int Points { get; }

	public bool IsEmpty => Points == 0;

	/// <summary>How far forward the front reaches over <paramref name="p"/>, or negative infinity where nothing is worn there.</summary>
	public float FrontAt(Vector3 p) => TryCell(p, out int c, out int r) ? _front[r * Columns + c] : float.NegativeInfinity;

	/// <summary>How far <paramref name="p"/> is in front of what is worn (negative: behind its front, inside it); infinity where nothing is.</summary>
	public float InFront(Vector3 p)
	{
		float front = FrontAt(p);
		return float.IsNegativeInfinity(front) ? float.PositiveInfinity : p.Z - front;
	}

	private static bool TryCell(Vector3 p, out int column, out int row)
	{
		column = (int)MathF.Floor((p.X - MinX) / Cell);
		row = (int)MathF.Floor((p.Y - MinY) / Cell);
		return column >= 0 && column < Columns && row >= 0 && row < Rows;
	}
}
