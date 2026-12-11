using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The beats of the hoist clip-on, in order (<see cref="HoistClipOn"/>).</summary>
public enum HoistClipOnPhase
{
	/// <summary>The right hand reaches for the hook; the crew swings the hook in to the hand.</summary>
	Reach,

	/// <summary>The fingers close round the hook.</summary>
	Grab,

	/// <summary>The hand pulls the hook in to the chest; the left hand comes up to the harness's link.</summary>
	Pull,

	/// <summary>The hook's bow goes into the link (a short push, then the click).</summary>
	Clip,

	/// <summary>Clipped on: the cable takes the weight and the body goes into the harness pose.</summary>
	Settle,

	/// <summary>The clip-on is over: the winch lifts.</summary>
	Done,

	/// <summary>The player let go before the click: the hands go back to EFT's and the hook swings away.</summary>
	LetGo,
}

/// <summary>The length of each clip-on beat, seconds (the settings, or <see cref="HoistClipOn"/>'s defaults).</summary>
public readonly struct HoistClipOnTimings
{
	public HoistClipOnTimings(float reach, float grab, float pull, float clip, float settle)
	{
		Reach = Clamp(reach, HoistClipOn.ReachSeconds);
		Grab = Clamp(grab, HoistClipOn.GrabSeconds);
		Pull = Clamp(pull, HoistClipOn.PullSeconds);
		Clip = Clamp(clip, HoistClipOn.ClipSeconds);
		Settle = Clamp(settle, HoistClipOn.SettleSeconds);
	}

	public float Reach { get; }
	public float Grab { get; }
	public float Pull { get; }
	public float Clip { get; }
	public float Settle { get; }

	/// <summary>
	/// These beats with the reach made long enough for the crew to swing the hook in from <paramref name="hookDistance"/> (m, from
	/// where it hangs to where the hand takes it) at <see cref="HoistClipOn.HookSwingSpeed"/> on average: a far hook comes in at a
	/// believable speed instead of flying to the hand. Never longer than <see cref="HoistClipOn.MaxBeatSeconds"/>.
	/// </summary>
	public HoistClipOnTimings ForHookAt(float hookDistance)
	{
		float needed = float.IsFinite(hookDistance) && hookDistance > 0f ? hookDistance / HoistClipOn.HookSwingSpeed : 0f;
		return new HoistClipOnTimings(Math.Max(Reach, needed), Grab, Pull, Clip, Settle);
	}

	/// <summary>When the hook clicks into the link (the end of the clip beat).</summary>
	public float ClipEnd => Reach + Grab + Pull + Clip;

	/// <summary>When the clip-on is over and the winch lifts.</summary>
	public float Total => ClipEnd + Settle;

	public static HoistClipOnTimings Default => new(HoistClipOn.ReachSeconds, HoistClipOn.GrabSeconds, HoistClipOn.PullSeconds,
		HoistClipOn.ClipSeconds, HoistClipOn.SettleSeconds);

	private static float Clamp(float seconds, float fallback) =>
		float.IsFinite(seconds) ? Math.Clamp(seconds, HoistClipOn.MinBeatSeconds, HoistClipOn.MaxBeatSeconds) : fallback;
}

/// <summary>One moment of the clip-on: which beat, and how far each part of the body and the hook has come (0 to 1).</summary>
public readonly struct HoistClipOnFrame
{
	public HoistClipOnFrame(HoistClipOnPhase phase, float rightArm, float leftArm, float rightCurl, float hookIn, float pull, float push,
		float settle, bool clipped)
	{
		Phase = phase;
		RightArm = rightArm;
		LeftArm = leftArm;
		RightCurl = rightCurl;
		HookIn = hookIn;
		Pull = pull;
		Push = push;
		Settle = settle;
		Clipped = clipped;
	}

	public HoistClipOnPhase Phase { get; }

	/// <summary>How far each arm is posed by the solver (0: EFT's own animation; 1: on its target).</summary>
	public float RightArm { get; }
	public float LeftArm { get; }

	/// <summary>How far the right fingers are closed round the hook (open hand to fist).</summary>
	public float RightCurl { get; }

	/// <summary>How far the crew has swung the hook from where it hangs in to the hand's reach.</summary>
	public float HookIn { get; }

	/// <summary>How far the hook has come along its path from the hand's reach to the chest's link.</summary>
	public float Pull { get; }

	/// <summary>The push into the link: up to 1 and back to 0 over the clip beat.</summary>
	public float Push { get; }

	/// <summary>How far the body is in the harness pose and the cable has taken the weight: 0 until the click.</summary>
	public float Settle { get; }

	/// <summary>Whether the hook has clicked into the link.</summary>
	public bool Clipped { get; }
}

/// <summary>
/// The hoist clip-on as a timed sequence (the procedural hands of HoistBodyRig on the Fulton body solver), in place of the
/// one-frame attach: the right hand reaches for the hook (the crew swings it in to the hand), grabs it, pulls it to the
/// chest while the left hand comes up to the harness's link, pushes it in and it clicks; only then does the cable take
/// the weight and the body go into the harness pose. Every weight starts at 0 and ends at 1 with no step, so nothing
/// snaps; the body stays where EFT stands it (its pose weight is 0) until the click, so nothing floats. The beat lengths
/// are the defaults here (also the settings' defaults, "Hoist clip-on timing"). Pure: the tests step it.
/// </summary>
public static class HoistClipOn
{
	/// <summary>The beats' default lengths, seconds (the one place to tune them, with the settings).</summary>
	public const float ReachSeconds = 0.55f;
	public const float GrabSeconds = 0.20f;
	public const float PullSeconds = 0.60f;
	public const float ClipSeconds = 0.35f;
	public const float SettleSeconds = 0.80f;

	/// <summary>Letting go before the click: the hands go back to EFT's over this long.</summary>
	public const float LetGoSeconds = 0.30f;

	/// <summary>No beat is shorter or longer than this (the settings' range).</summary>
	public const float MinBeatSeconds = 0.05f;
	public const float MaxBeatSeconds = 3f;

	/// <summary>The longest clip-on the settings allow, seconds (for the helicopter's hold).</summary>
	public const float MaxSeconds = 5f * MaxBeatSeconds;

	/// <summary>The right hand starts to open as it reaches, and holds the hook in a fist.</summary>
	public const float OpenCurl = 0.15f;

	/// <summary>The left hand is up at the link this far into the clip beat; its arm starts up this far into the pull.</summary>
	public const float LeftArmFrom = 0.55f;

	/// <summary>The crew swings the hook in to the hand at this speed on average, m/s (the reach beat lengthens for a far hook).</summary>
	public const float HookSwingSpeed = 1.1f;

	/// <summary>Where the hand takes the hook: this far out from the chest toward the hook, and this high above the feet, m.</summary>
	public const float ReachOut = 0.45f;
	public const float ReachHookTopHeight = 1.42f;

	/// <summary>The hook's path from the hand's reach to the link bows up by this much, m (it is lifted in, not slid in).</summary>
	public const float PullBow = 0.07f;

	/// <summary>The push into the link goes this far past it toward the body, m.</summary>
	public const float PushDepth = 0.025f;

	/// <summary>The clip-on at <paramref name="t"/> seconds from the interaction.</summary>
	public static HoistClipOnFrame At(float t, in HoistClipOnTimings timings)
	{
		if (!float.IsFinite(t) || t < 0f)
		{
			t = 0f;
		}

		float reachEnd = timings.Reach;
		float grabEnd = reachEnd + timings.Grab;
		float pullEnd = grabEnd + timings.Pull;
		float clipEnd = pullEnd + timings.Clip;
		float total = clipEnd + timings.Settle;

		// The right arm comes up over the reach and stays; the hook comes in to it over the same beat.
		float rightArm = Smoother(t / reachEnd);
		float hookIn = Smoother(t / reachEnd);
		float curl = OpenCurl + (1f - OpenCurl) * Smoother((t - reachEnd) / timings.Grab);
		float pull = Smoother((t - grabEnd) / timings.Pull);
		// The left arm comes up late in the pull and is on the link by part way into the clip.
		float leftFrom = grabEnd + timings.Pull * LeftArmFrom;
		float leftTo = pullEnd + timings.Clip * LeftArmFrom;
		float leftArm = Smoother((t - leftFrom) / (leftTo - leftFrom));
		float clipU = Clamp01((t - pullEnd) / timings.Clip);
		float push = MathF.Sin(MathF.PI * clipU) * (t < clipEnd ? 1f : 0f);
		float settle = Smoother((t - clipEnd) / timings.Settle);
		HoistClipOnPhase phase = t < reachEnd ? HoistClipOnPhase.Reach
			: t < grabEnd ? HoistClipOnPhase.Grab
			: t < pullEnd ? HoistClipOnPhase.Pull
			: t < clipEnd ? HoistClipOnPhase.Clip
			: t < total ? HoistClipOnPhase.Settle
			: HoistClipOnPhase.Done;
		return new HoistClipOnFrame(phase, rightArm, leftArm, curl, hookIn, pull, push, settle, t >= clipEnd);
	}

	/// <summary>
	/// Letting go <paramref name="since"/> seconds after the player cancelled at <paramref name="from"/> (before the click): the
	/// arms go back to EFT's, the fingers open; the body was never posed, so nothing else moves. Done after <see cref="LetGoSeconds"/>.
	/// </summary>
	public static HoistClipOnFrame LetGo(float since, in HoistClipOnFrame from)
	{
		float u = Smoother(float.IsFinite(since) ? since / LetGoSeconds : 1f);
		float keep = 1f - u;
		return new HoistClipOnFrame(u >= 1f ? HoistClipOnPhase.Done : HoistClipOnPhase.LetGo, from.RightArm * keep, from.LeftArm * keep,
			from.RightCurl + (OpenCurl - from.RightCurl) * u, from.HookIn * keep, from.Pull * keep, 0f, 0f, false);
	}

	/// <summary>
	/// Where the hook's top is when the hand takes it: <see cref="ReachOut"/> from the chest toward where the hook hangs, at
	/// <see cref="ReachHookTopHeight"/> above the feet (world; <paramref name="feet"/> the player's feet, <paramref name="hanging"/> the
	/// hook's top where it hangs; <paramref name="facing"/> is used when the hook hangs right over the player).
	/// </summary>
	public static Vector3 ReachSpot(Vector3 feet, Vector3 hanging, Vector3 facing)
	{
		var flat = new Vector3(hanging.X - feet.X, 0f, hanging.Z - feet.Z);
		Vector3 toward = flat.LengthSquared() > 1e-4f ? Vector3.Normalize(flat) : SafeFlat(facing);
		return new Vector3(feet.X, feet.Y + ReachHookTopHeight, feet.Z) + toward * ReachOut;
	}

	/// <summary>The hook's top on its way from the hand's reach (<paramref name="from"/>) to the link (<paramref name="to"/>), lifted on a bow.</summary>
	public static Vector3 PullPath(Vector3 from, Vector3 to, float u)
	{
		u = Clamp01(u);
		Vector3 control = (from + to) * 0.5f + Vector3.UnitY * PullBow;
		float a = 1f - u;
		return a * a * from + 2f * a * u * control + u * u * to;
	}

	/// <summary>The hook's top as it is pushed into the link at <paramref name="link"/> (its top there), toward the body at <paramref name="chest"/>.</summary>
	public static Vector3 Pushed(Vector3 link, Vector3 chest, float push)
	{
		var flat = new Vector3(chest.X - link.X, 0f, chest.Z - link.Z);
		Vector3 toward = flat.LengthSquared() > 1e-6f ? Vector3.Normalize(flat) : Vector3.Zero;
		return link + toward * (PushDepth * Clamp01(push));
	}

	/// <summary>
	/// The left hand's grip on the harness's link (its bottom bow, from below and to the left, the fingers round the bar), from the
	/// ring where the hook sits (harness frame at Spine3), in Spine3's frame: the solver's handle, so it rides on the chest.
	/// </summary>
	public static FultonGrip LinkGrip(Vector3 ringInHarness)
	{
		Vector3 position = ringInHarness + new Vector3(-0.035f, -0.075f, -0.005f);
		Vector3 fingers = Vector3.Normalize(new Vector3(1f, 0.35f, 0.15f));
		Vector3 palm = Vector3.Normalize(new Vector3(0.25f, 1f, 0f));
		FultonGrip grip = FultonBodySolver.HandGrip(position, fingers, palm, true);
		Quaternion toSpine3 = Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		return new FultonGrip(Vector3.Transform(grip.Position, toSpine3), Quaternion.Normalize(toSpine3 * grip.Rotation));
	}

	/// <summary>
	/// Shapes the pose's input (filled for the harness pose by HoistBodyPose or HoistBodyPoseV2) for the clip-on moment
	/// <paramref name="f"/>: the body as EFT has it until the click, then into the pose; the right hand on
	/// <paramref name="hookGrip"/> (the hook in its hand) handing over to the pose's own hold as the body settles; the left
	/// hand from EFT's arm to <paramref name="linkGrip"/> and on to the pose's own left hand. Call after the weights are set.
	/// </summary>
	public static void Shape(FultonBodyInput input, in HoistClipOnFrame f, FultonGrip hookGrip, FultonGrip linkGrip)
	{
		float settle = Clamp01(f.Settle);
		input.TorsoWeight = settle;
		input.LegWeight = settle;
		input.ArmWeightRight = Clamp01(MathF.Max(f.RightArm, settle));
		input.ArmWeightLeft = Clamp01(MathF.Max(f.LeftArm, settle));
		input.ArmWeight = MathF.Max(input.ArmWeightRight, input.ArmWeightLeft);

		// The right hand holds the hook; as the body settles it hands over to where the pose holds it.
		FultonGrip poseRight = input.HoldRight;
		input.HoldRight = poseRight.Valid ? Lerp(hookGrip, poseRight, settle) : hookGrip;
		input.HoldRightWeight = 1f;
		float poseCurl = float.IsNaN(input.FingerCurlRight) ? input.Key.FingerCurl : input.FingerCurlRight;
		input.FingerCurlRight = f.RightCurl + (poseCurl - f.RightCurl) * settle;

		// The left hand holds the link; as the body settles it goes to the pose's own hold or handle.
		FultonGrip poseHandle = input.GripLeft;
		bool poseHolds = input.HoldLeft.Valid && input.HoldLeftWeight > 0f;
		if (poseHolds)
		{
			// v2: the slack hand, a world hold: the solver blends from the handle to it.
			input.GripLeft = linkGrip;
			input.HoldLeftWeight *= settle;
		}
		else
		{
			// The original pose: the left lifting strap, a handle on the chest like the link.
			input.GripLeft = poseHandle.Valid ? Lerp(linkGrip, poseHandle, settle) : linkGrip;
			input.HoldLeftWeight = 0f;
		}

		float poseCurlLeft = float.IsNaN(input.FingerCurlLeft) ? input.Key.FingerCurl : input.FingerCurlLeft;
		input.FingerCurlLeft = 0.9f + (poseCurlLeft - 0.9f) * settle;
	}

	/// <summary>
	/// Shapes the gun hold's input (filled by HoistBodyPoseV2 with <see cref="HoistHandHold.GunRight"/>) for the clip-on moment
	/// <paramref name="f"/>, mirrored: the left hand takes the hook (the frame's reaching arm and fingers, <see
	/// cref="HoistClipOnFrame.RightArm"/> and <see cref="HoistClipOnFrame.RightCurl"/>, are the left's here) on
	/// <paramref name="hookGrip"/>, pulls it in and pushes it into the link itself, then lets go and takes the vest (the pose's
	/// own handle) as the body settles. The right hand keeps the gun: it comes from EFT's arm down to the pose's grip (a handle on
	/// the chest) over the reach, as the gun is lowered to free the other hand. The body as EFT has it until the click.
	/// </summary>
	public static void ShapeGunHold(FultonBodyInput input, in HoistClipOnFrame f, FultonGrip hookGrip)
	{
		float settle = Clamp01(f.Settle);
		float reach = Clamp01(MathF.Max(f.RightArm, settle));
		input.TorsoWeight = settle;
		input.LegWeight = settle;
		input.ArmWeightLeft = reach;
		input.ArmWeightRight = reach;
		input.ArmWeight = reach;

		// The left hand holds the hook; once clipped in it lets go and takes the vest (the pose's handle) as the body settles.
		input.HoldLeft = hookGrip;
		input.HoldLeftWeight = input.GripLeft.Valid ? 1f - settle : 1f;
		float poseCurl = float.IsNaN(input.FingerCurlLeft) ? input.Key.FingerCurl : input.FingerCurlLeft;
		input.FingerCurlLeft = f.RightCurl + (poseCurl - f.RightCurl) * settle;
	}

	/// <summary>A grip part way from <paramref name="a"/> to <paramref name="b"/>.</summary>
	public static FultonGrip Lerp(FultonGrip a, FultonGrip b, float t)
	{
		t = Clamp01(t);
		return new FultonGrip(Vector3.Lerp(a.Position, b.Position, t), Quaternion.Normalize(Quaternion.Slerp(a.Rotation, b.Rotation, t)));
	}

	/// <summary>Smootherstep: 0 to 1 with no jump in speed or acceleration at either end.</summary>
	public static float Smoother(float x)
	{
		x = Clamp01(x);
		return x * x * x * (x * (x * 6f - 15f) + 10f);
	}

	private static float Clamp01(float x) => float.IsFinite(x) ? Math.Clamp(x, 0f, 1f) : 0f;

	private static Vector3 SafeFlat(Vector3 v)
	{
		var flat = new Vector3(v.X, 0f, v.Z);
		return flat.LengthSquared() > 1e-6f ? Vector3.Normalize(flat) : Vector3.UnitZ;
	}
}
