using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>What a hand holds during the suit-up.</summary>
public enum FultonDonHold
{
	/// <summary>A strap's top, where it goes over the shoulder: the hands lift the harness by them and put it over the head.</summary>
	StrapTop,
	/// <summary>The handle on a strap's front (the hands' handles on the line).</summary>
	Grip,
	/// <summary>The tongue at the end of a side of the belt, wrapped round to its buckle.</summary>
	SideEnd,
	/// <summary>The D-ring (the right hand checks it).</summary>
	Ring,
	/// <summary>Round 23: the kit's launch handle, its T-bar (the launch pull, FultonLaunchPull).</summary>
	LaunchHandle,
	/// <summary>Round 23: a hand resting on its thigh (the launch pull).</summary>
	Thigh,
	/// <summary>Round 23: the carabiner, on the can and then on its way to the D-ring (the clip-in, FultonClipMotion).</summary>
	Carabiner,
	/// <summary>Round 23: a hand hanging at its side, nothing in it (after the launch pull).</summary>
	Hang,
}

/// <summary>Where the head looks during the suit-up.</summary>
public enum FultonDonLook
{
	/// <summary>Into the kit, at the harness packed in it.</summary>
	Kit,
	/// <summary>At the middle of the shoulder line, in the hands.</summary>
	ShoulderLine,
	/// <summary>Straight ahead, level.</summary>
	Ahead,
	/// <summary>Down at the side buckles (both).</summary>
	Buckles,
	/// <summary>Down at the handles.</summary>
	Grips,
	/// <summary>Down at the D-ring.</summary>
	Ring,
	/// <summary>Round 23: at the launch handle (the launch pull).</summary>
	LaunchHandle,
	/// <summary>Round 23: at the carabiner (the clip-in).</summary>
	Carabiner,
	/// <summary>Round 23: up after the balloon as it leaves the mouth (the launch pull).</summary>
	Balloon,
}

/// <summary>The suit-up's sounds (<see cref="FultonDonning.Sounds"/>).</summary>
public enum FultonDonSound
{
	/// <summary>Webbing and padding rustling (out of the canister, onto the shoulders).</summary>
	Rustle,
	/// <summary>A side-release buckle clicking shut.</summary>
	Buckle,
	/// <summary>Webbing drawn through a buckle as the harness is cinched.</summary>
	Cinch,
}

/// <summary>Where the suit-up happens, in its own frame: the player's spot on the ground, +Z toward the kit, +Y up (metres).</summary>
public readonly struct FultonDonContext
{
	public FultonDonContext(Vector3 kit)
	{
		Kit = kit;
	}

	/// <summary>The kit's ground point under the canister's centre (it may sit a little higher or lower than the spot).</summary>
	public Vector3 Kit { get; }

	/// <summary>A kit straight ahead at <see cref="FultonDonning.KitDistance"/> on level ground.</summary>
	public static FultonDonContext Level => new(new Vector3(0f, 0f, FultonDonning.KitDistance));
}

/// <summary>What the harness's handles and D-ring are, as fitted, harness frame (they ride on the front piece).</summary>
public sealed class FultonDonHarness
{
	public FultonHarnessFit Fit = FultonHarnessFit.None;
	public FultonGrip GripLeft = new(new Vector3(-0.145f, 0.065f, 0.247f), Quaternion.Identity);
	public FultonGrip GripRight = new(new Vector3(0.145f, 0.065f, 0.247f), Quaternion.Identity);
	public Vector3 Ring = new(0.15f, 0.17f, 0.228f);
	/// <summary>Round 23: the carabiner's seat in the D-ring, its lower bow and turn (the payload's Harness/Clip), as fitted.</summary>
	public FultonGrip ClipSeat = new(new Vector3(0.15f, 0.152f, 0.228f), Quaternion.Identity);
}

/// <summary>One moment of the suit-up (<see cref="FultonDonning.Sample"/>): the body, the harness and what the hands and head do. Suit-up frame.</summary>
public sealed class FultonDonFrame
{
	public float Time;
	/// <summary>How much of the pose replaces EFT's (it comes in at the start and goes back to EFT at the end).</summary>
	public float Weight;
	/// <summary>Where the pelvis bone goes, and how far it tips forward from the hips (degrees).</summary>
	public Vector3 Pelvis;
	public float PelvisTilt;
	public FultonBodyKey Key = FultonBodyKeys.Brace;
	/// <summary>
	/// Round 20: how unfolded the harness is, across and front to back (1: as made; <see cref="FultonDonning.PackedSquash"/>
	/// folded up in the canister), about its shoulder line's middle, which stays where it is.
	/// </summary>
	public float Squash = 1f;
	public Vector3 FootLeft;
	public Vector3 FootRight;
	public Vector3 KneeLeft;
	public Vector3 KneeRight;

	/// <summary>The middle of the harness's shoulder line while it is in the hands, and the harness frame's turn (suit-up frame).</summary>
	public Vector3 ShoulderLine;
	public Quaternion Facing = Quaternion.Identity;
	/// <summary>0 where the hands have it, 1 on the body (on Spine3, as worn on the line); between, on its way.</summary>
	public float Worn;
	public FultonHarnessPose Pose = FultonHarnessPose.Worn;
	/// <summary>Whether it is still packed in the kit (hidden below the canister's mouth).</summary>
	public bool Packed;

	public FultonDonHold HoldLeft;
	public FultonDonHold HoldRight;
	/// <summary>What each hand moves to, and how far it is on its way (0 still on <see cref="HoldLeft"/>, 1 there).</summary>
	public FultonDonHold NextLeft;
	public FultonDonHold NextRight;
	public float MoveLeft;
	public float MoveRight;
	/// <summary>The straps' tops held from above (0, the harness low) or from the side with the arms up (1).</summary>
	public float GripUp;
	public float CurlLeft;
	public float CurlRight;
	public float ThumbLeft;
	public float ThumbRight;
	/// <summary>Where the elbows point, chest frame; zero: the solver's own.</summary>
	public Vector3 ElbowLeft;
	public Vector3 ElbowRight;
	/// <summary>The pull on the handles as the harness is cinched, and on the D-ring as it is checked (metres, down and forward).</summary>
	public float Cinch;
	public float RingTug;

	public FultonDonLook Look;
	public FultonDonLook NextLook;
	public float LookMove;
	/// <summary>How much the view follows the suit-up's look (first person, with the setting on).</summary>
	public float LookWeight;
	/// <summary>Round 23: how far the kit's launch handle is out of its housing, m (the launch pull).</summary>
	public float HandlePull;
}

/// <summary>
/// The suit-up (round 11, from your idea of 2026-10-16: "an animation of our character putting that actual rig
/// on"). While the balloon climbs and the aircraft comes round, the player takes the harness out of the kit and
/// puts it on, as a plate carrier goes on: bent over the kit, both hands take the straps' tops where they
/// stick out of the mouth and lift the harness out, its front and back hanging from the shoulder line and the
/// sides of the belt falling open; a flick of the wrists tips the back up over the hands, the hands carry it up
/// and back over the head and lower it onto the shoulders, the back dropping down the back, the front onto the
/// chest; they run down the straps to the handles and settle it, reach back for the belt's loose sides, wrap them
/// round and click them into their buckles under the arms, cinch the harness with two pulls on the handles, and
/// the right hand checks the D-ring. Then the body is EFT's again, wearing the harness as it will on the line.
/// <para>
/// Pure and deterministic: a timeline of authored keys (the body as <see cref="FultonBodySolver"/>'s standing
/// pose, the harness as <see cref="FultonHarnessRig"/>'s hinges, what each hand holds, where the head looks), in
/// the suit-up's own frame (the player's spot on the ground, +Z toward the kit). The plugin
/// (FultonDangleRig), the tests and the preview (plan-export --don) sample the same keys.
/// </para>
/// </summary>
public static class FultonDonning
{
	/// <summary>The whole suit-up, from the pose taking the body to EFT having it back, seconds.</summary>
	public const float Duration = 7.5f;
	/// <summary>The kit's canister stands this far in front of the spot (round 20: the spot is on its arming panel's side).</summary>
	public const float KitDistance = 0.5f;
	/// <summary>The canister's mouth above the ground (build_fulton_assets.py: KIT_RIM 0.62).</summary>
	public const float MouthHeight = 0.62f;
	/// <summary>
	/// The packed harness's shoulder line above the ground: it hangs in the canister on its two pieces under it, its
	/// shoulders and the straps' tops out of the mouth, every piece clear of the can's floor and wall (fitted over a
	/// shirt or a plate carrier).
	/// </summary>
	public const float PackedShoulderHeight = 0.8f;
	/// <summary>
	/// Round 20: the harness is packed folded up to this share of its size across and front to back (it is wider than the
	/// canister as made, over a plate carrier 0.6 m), and unfolds as it comes clear of the mouth (<see cref="UnfoldFrom"/>
	/// to <see cref="UnfoldBy"/>). The straps' tops, at the shoulder line, barely move.
	/// </summary>
	public const float PackedSquash = 0.5f;
	public const float UnfoldFrom = 1.55f;
	public const float UnfoldBy = 2.35f;
	/// <summary>The straps' tops are taken here, out of the kit here, and the harness is on the shoulders here.</summary>
	public const float GrabAt = 1.15f;
	public const float OutAt = 2.1f;
	public const float OnShouldersAt = 4.1f;
	/// <summary>The side buckles click (left, right), the cinch's two pulls and the D-ring's check, seconds.</summary>
	public const float ClickLeftAt = 5.5f;
	public const float ClickRightAt = 5.58f;
	public const float CinchAt = 5.95f;
	public const float CinchAgainAt = 6.2f;
	public const float RingAt = 6.62f;
	/// <summary>The pose takes the body over this long at the start and hands it back over this long at the end.</summary>
	public const float InSeconds = 0.35f;
	public const float OutSeconds = 0.55f;

	/// <summary>
	/// The harness hanging from the straps' tops as it hangs by itself: each piece about straight down under them (the
	/// front piece's foot swung back under the shoulder line, the back piece's forward), as it is packed and lifted out.
	/// </summary>
	public const float FrontHanging = 49f;
	public const float BackHanging = -44f;
	/// <summary>The back piece flicked up, standing over the hands, as it goes up and over the head.</summary>
	public const float BackFlicked = 120f;

	/// <summary>
	/// The spot the suit-up is done from, in the kit's frame (Unity axes; round 20's canister has its arming panel on its
	/// -X side, its lid hinged on +Z and its clips on +X): off the arming panel's side, <see cref="KitDistance"/> from
	/// its centre, facing it (<see cref="FacingInKit"/>).
	/// </summary>
	public static readonly Vector3 SpotInKit = new(-KitDistance, 0f, 0f);

	/// <summary>The suit-up's frame turned in the kit's frame: its +Z (toward the kit) along the kit's +X.</summary>
	public static Quaternion FacingInKit => Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);

	/// <summary>The harness as it is packed in the kit: as the suit-up has it before the hands take it.</summary>
	public static FultonHarnessPose PackedPose => new(FrontTurn.At(0f), BackTurn.At(0f), SideLeft.At(0f), SideRight.At(0f));

	/// <summary>
	/// The packed harness's frame in the kit's frame: its shoulder line across the canister's centre
	/// <see cref="PackedShoulderHeight"/> up (the straps' tops out of the mouth), turned as the suit-up's frame
	/// is, so the timeline takes it from exactly there (<see cref="Sample"/> at 0 s).
	/// </summary>
	public static void PackedPlacement(in FultonHarnessFit fit, out Vector3 position, out Quaternion rotation)
	{
		rotation = FacingInKit;
		position = new Vector3(0f, PackedShoulderHeight, 0f) - Vector3.Transform(Squashed(fit.Apply(FultonHarnessRig.ShoulderPoint), PackedSquash), rotation);
	}

	/// <summary>A point of the harness (its frame) folded up to <paramref name="squash"/>: across (X) and front to back (Z) about its frame's origin.</summary>
	public static Vector3 Squashed(Vector3 local, float squash) => squash >= 1f ? local : new Vector3(local.X * squash, local.Y, local.Z * squash);

	/// <summary>What the suit-up sounds like, and when (seconds into it): the harness pulled out of the canister and settling on the shoulders, the side buckles clicking shut, the two pulls of the cinch.</summary>
	public static readonly (float At, FultonDonSound Sound)[] Sounds =
	{
		(GrabAt + 0.1f, FultonDonSound.Rustle),
		(OnShouldersAt - 0.05f, FultonDonSound.Rustle),
		(ClickLeftAt, FultonDonSound.Buckle),
		(ClickRightAt, FultonDonSound.Buckle),
		(CinchAt - 0.08f, FultonDonSound.Cinch),
		(CinchAgainAt - 0.08f, FultonDonSound.Cinch),
	};

	/// <summary>
	/// The next sound due by <paramref name="time"/> seconds into the suit-up, each once and in order: called until
	/// it returns false, every frame, with <paramref name="next"/> kept between calls (0 at the start). No allocation.
	/// </summary>
	public static bool NextSound(float time, ref int next, out FultonDonSound sound)
	{
		if (next >= 0 && next < Sounds.Length && Sounds[next].At <= time)
		{
			sound = Sounds[next].Sound;
			next++;
			return true;
		}

		sound = default;
		return false;
	}

	/// <summary>EFT's bind pose stands the pelvis here over the spot (FultonSkeleton).</summary>
	private static readonly Vector3 StandingPelvis = new(0f, 0.928f, -0.015f);
	/// <summary>Breathing: the spine's flex and the shoulders' raise swing this much, degrees, once a breath.</summary>
	public const float BreathSeconds = 3.6f;
	public const float BreathFlex = 0.5f;
	public const float BreathRaise = 0.4f;
	/// <summary>The stance's sway, m, side to side and fore and aft (slow, unequal periods, so it never repeats).</summary>
	public const float SwayX = 0.004f;
	public const float SwayZ = 0.003f;
	private static readonly Vector3 Foot = new(0.14f, 0.063f, -0.03f);

	// ---------------------------------------------------------------- the timeline

	private static readonly Track Weight = new((0f, 0f), (InSeconds, 1f), (Duration - OutSeconds, 1f), (Duration, 0f));
	/// <summary>The bend over the canister: the pelvis down and back, the hips hinged forward, the back curled.</summary>
	private static readonly Track Drop = new((0.1f, 0f), (1.0f, 0.07f), (GrabAt + 0.15f, 0.07f), (1.95f, 0.01f), (2.3f, 0f), (4.5f, 0f), (4.9f, 0.04f),
		(5.5f, 0.03f), (6.3f, 0f));
	private static readonly Track Back = new((0.1f, 0f), (1.0f, 0.05f), (GrabAt + 0.15f, 0.05f), (1.95f, 0.01f), (2.3f, 0f), (2.6f, 0f), (2.95f, -0.015f),
		(3.3f, -0.012f), (3.6f, 0f));
	private static readonly Track Tilt = new((0.1f, 0f), (1.0f, 30f), (GrabAt + 0.15f, 30f), (1.95f, 6f), (2.3f, 2f), (3.0f, -3f), (3.8f, 0f), (4.5f, 1f),
		(4.9f, 3f), (5.6f, 2f), (6.0f, 3f), (6.9f, 0f));
	private static readonly Track Flex = new((0.1f, 0f), (1.0f, 18f), (GrabAt + 0.15f, 18f), (1.95f, 5f), (2.5f, 2f), (3.1f, -5f), (3.7f, 2f), (4.5f, 3f),
		(4.9f, 5f), (5.6f, 4f), (6.3f, 6f), (7.0f, 0f));
	/// <summary>The shoulders raised as the arms go up, and the shrug that settles the straps.</summary>
	private static readonly Track Raise = new((2.4f, 0f), (3.0f, 12f), (3.6f, 10f), (4.0f, 2f), (4.15f, 12f), (4.35f, 0f));
	private static readonly Track Forward = new((0.1f, 0f), (1.0f, 9f), (2.0f, 6f), (3.2f, 0f), (5.0f, 4f), (6.3f, 8f), (7.0f, 0f));

	/// <summary>The middle of the shoulder line in the hands, after it is out of the canister (suit-up frame, the kit straight ahead).</summary>
	private static readonly PathTrack Line = new(
		(OutAt, new Vector3(0f, 1.18f, 0.48f)),
		(2.4f, new Vector3(0f, 1.26f, 0.5f)),
		(2.7f, new Vector3(0f, 1.36f, 0.48f)),
		(3.25f, new Vector3(0f, 1.9f, 0.24f)),
		(3.6f, new Vector3(0f, 1.8f, 0.07f)),
		(3.85f, new Vector3(0f, 1.66f, 0.01f)));

	private static readonly Track SquashTrack = new((0f, PackedSquash), (UnfoldFrom, PackedSquash), (UnfoldBy, 1f));

	/// <summary>Out of the canister, then onto the body (Spine3) as it comes down onto the shoulders.</summary>
	private static readonly Track Worn = new((3.62f, 0f), (OnShouldersAt, 1f));
	private static readonly Track FrontTurn = new((GrabAt, FrontHanging), (2.4f, FrontHanging), (2.7f, FrontHanging + 6f), (3.6f, FrontHanging - 4f),
		(OnShouldersAt, 0f));
	private static readonly Track BackTurn = new((GrabAt, BackHanging), (2.3f, BackHanging), (2.7f, BackFlicked), (3.2f, BackFlicked - 2f),
		(3.55f, 80f), (3.9f, 6f), (OnShouldersAt, 0f));
	/// <summary>The sides: tucked in while packed, falling open as they leave the canister, wrapped round to the buckles.</summary>
	private static readonly Track SideLeft = new((1.5f, 0f), (2.2f, 1f), (4.95f, 1f), (ClickLeftAt, 0f));
	private static readonly Track SideRight = new((1.5f, 0f), (2.2f, 1f), (5.0f, 1f), (ClickRightAt, 0f));
	private static readonly Track GripUpTrack = new((2.7f, 0f), (3.2f, 1f), (3.65f, 1f), (3.95f, 0f));

	/// <summary>The fingers open on the way and close round each hold <see cref="CurlAfterLanding"/> after the hand lands, not as it lands.</summary>
	private static readonly Track CurlLeftTrack = new((0.5f, 0.15f), (GrabAt - 0.1f, 0.3f), (GrabAt + 0.02f, 0.45f), (GrabAt + CurlAfterLanding, 1f), (3.55f, 1f), (3.7f, 0.6f),
		(4.05f, 0.6f), (4.05f + CurlAfterLanding, 1f), (4.55f, 1f), (4.7f, 0.3f), (4.9f, 0.45f), (4.9f + CurlAfterLanding, 1f), (5.65f, 1f), (5.8f, 0.5f),
		(5.85f, 0.55f), (5.85f + CurlAfterLanding, 1f), (6.95f, 1f), (7.2f, 0.2f));
	private static readonly Track CurlRightTrack = new((0.5f, 0.15f), (GrabAt - 0.1f, 0.3f), (GrabAt + 0.02f, 0.45f), (GrabAt + CurlAfterLanding + 0.04f, 1f), (3.55f, 1f),
		(3.7f, 0.6f), (4.05f, 0.6f), (4.05f + CurlAfterLanding + 0.04f, 1f), (4.55f, 1f), (4.7f, 0.3f), (4.95f, 0.45f), (4.95f + CurlAfterLanding, 1f),
		(5.65f, 1f), (5.8f, 0.5f), (5.9f, 0.55f), (5.9f + CurlAfterLanding, 1f), (6.4f, 1f), (6.48f, 0.4f), (6.58f, 0.9f), (6.8f, 0.9f),
		(6.88f, 0.4f), (6.98f, 1f), (7.2f, 0.2f));
	public const float CurlAfterLanding = 0.16f;
	private static readonly Track CinchTrack = new((5.85f, 0f), (CinchAt, 0.03f), (6.05f, 0f), (CinchAgainAt, 0.035f), (6.32f, 0f));
	private static readonly Track RingTrack = new((6.55f, 0f), (RingAt, 0.025f), (6.72f, 0f));

	/// <summary>What each hand holds from when (the move from the last hold takes <see cref="Hold.Move"/> seconds before it).</summary>
	private static readonly Hold[] LeftHolds =
	{
		new(0f, FultonDonHold.StrapTop, 0f),
		new(4.05f, FultonDonHold.Grip, 0.5f),
		new(4.9f, FultonDonHold.SideEnd, 0.55f),
		new(5.85f, FultonDonHold.Grip, 0.28f),
	};

	/// <summary>
	/// The right hand a little behind the left (<see cref="HandLag"/>): two hands never land together. Not at the hand-over
	/// from the straps' tops, which both hands make as the harness drops (one left behind folds its elbow past what an arm does).
	/// </summary>
	private static readonly Hold[] RightHolds =
	{
		new(0f, FultonDonHold.StrapTop, 0f),
		new(4.05f, FultonDonHold.Grip, 0.5f),
		new(4.95f, FultonDonHold.SideEnd, 0.55f),
		new(5.9f, FultonDonHold.Grip, 0.28f),
		new(6.52f, FultonDonHold.Ring, 0.2f),
		new(7.0f, FultonDonHold.Grip, 0.18f),
	};

	/// <summary>How far the right hand trails the left where both go for the same kind of hold, s.</summary>
	public const float HandLag = 0.07f;

	/// <summary>The eyes go first (<see cref="LookLead"/> before the hand lands): you look at the handle, then take it.</summary>
	private static readonly LookKey[] Looks =
	{
		new(0f, FultonDonLook.Kit, 0f),
		new(1.75f, FultonDonLook.ShoulderLine, 0.5f),
		new(3.8f, FultonDonLook.Ahead, 0.25f),
		// The handles: the eyes come down to them as the hands do (looking down sooner, during the hand-over, folds the elbows past what an arm does).
		new(4.05f, FultonDonLook.Grips, 0.3f),
		new(4.7f, FultonDonLook.Ahead, 0.35f),
		new(5.5f - LookLead - 0.1f, FultonDonLook.Buckles, 0.35f),
		new(6.0f, FultonDonLook.Grips, 0.3f),
		new(6.52f - LookLead, FultonDonLook.Ring, 0.25f),
		new(7.25f, FultonDonLook.Ahead, 0.4f),
	};

	/// <summary>How long before a hand lands the eyes are on its hold, s.</summary>
	public const float LookLead = 0.2f;

	private static readonly Track LookWeightTrack = new((0f, 0f), (0.4f, 1f), (Duration - 0.5f, 1f), (Duration, 0f));

	/// <summary>The suit-up at <paramref name="time"/> seconds since it began, for a kit where <paramref name="context"/> has it.</summary>
	public static void Sample(float time, in FultonDonContext context, FultonDonFrame frame)
	{
		float t = Math.Clamp(time, 0f, Duration);
		frame.Time = t;
		frame.Weight = Weight.At(t);
		// Alive: a breath every 3.6 s in the chest and shoulders, and the stance swaying a few millimetres (nothing in a body is still).
		float breath = MathF.Sin(t * (2f * MathF.PI / BreathSeconds));
		frame.Pelvis = StandingPelvis + new Vector3(SwayX * MathF.Sin(t * 1.23f + 0.7f), -Drop.At(t), -Back.At(t) + SwayZ * MathF.Sin(t * 1.46f));
		frame.PelvisTilt = Tilt.At(t);
		frame.Key = new FultonBodyKey(spineFlex: Flex.At(t) + BreathFlex * breath, clavicleRaise: Raise.At(t) + BreathRaise * breath, clavicleForward: Forward.At(t),
			fingerCurl: 1f, thumbWrap: 1f, elbowOut: 0.3f, footPoint: 0f, toeCurl: 0f);
		frame.FootLeft = new Vector3(-Foot.X, Foot.Y, Foot.Z);
		frame.FootRight = Foot;
		frame.KneeLeft = Vector3.Normalize(new Vector3(-0.25f, 0f, 1f));
		frame.KneeRight = Vector3.Normalize(new Vector3(0.25f, 0f, 1f));

		// The harness: packed with its straps' tops at the canister's mouth, lifted out (straight up out of the mouth first,
		// then toward the chest), over the head, onto the body.
		var packed = new Vector3(context.Kit.X, context.Kit.Y + PackedShoulderHeight, context.Kit.Z);
		if (t < OutAt)
		{
			float lift = Smooth(Unit(t, GrabAt, OutAt));
			float toward = Smooth(Unit(lift, 0.35f, 1f));
			Vector3 held = Line.At(OutAt);
			frame.ShoulderLine = new Vector3(Lerp(packed.X, held.X, toward), Lerp(packed.Y, held.Y, lift), Lerp(packed.Z, held.Z, toward));
		}
		else
		{
			frame.ShoulderLine = Line.At(t);
		}

		frame.Facing = Quaternion.Identity;
		frame.Squash = SquashTrack.At(t);
		frame.Worn = Worn.At(t);
		frame.Packed = t < GrabAt + 0.05f;
		frame.Pose = new FultonHarnessPose(FrontTurn.At(t), BackTurn.At(t), SideLeft.At(t), SideRight.At(t));

		Holding(LeftHolds, t, out frame.HoldLeft, out frame.NextLeft, out frame.MoveLeft);
		Holding(RightHolds, t, out frame.HoldRight, out frame.NextRight, out frame.MoveRight);
		frame.GripUp = GripUpTrack.At(t);
		frame.CurlLeft = CurlLeftTrack.At(t);
		frame.CurlRight = CurlRightTrack.At(t);
		frame.ThumbLeft = Math.Min(1f, frame.CurlLeft + 0.1f);
		frame.ThumbRight = Math.Min(1f, frame.CurlRight + 0.1f);
		Elbows(t, out frame.ElbowLeft, out frame.ElbowRight);
		frame.Cinch = CinchTrack.At(t);
		frame.RingTug = RingTrack.At(t);

		Looking(t, out frame.Look, out frame.NextLook, out frame.LookMove);
		frame.LookWeight = LookWeightTrack.At(t);
	}

	/// <summary>Where the elbows point (chest frame): out and back while reaching down and back, up and out with the arms raised.</summary>
	private static void Elbows(float t, out Vector3 left, out Vector3 right)
	{
		var down = new Vector3(0.75f, -1f, -0.35f);
		var low = new Vector3(0.9f, -1f, -0.6f);
		var raised = new Vector3(1f, 0.15f, 0.35f);
		var behind = new Vector3(0.9f, -0.6f, -0.9f);
		Vector3 r;
		if (t < 2.7f)
		{
			r = Vector3.Lerp(low, down, Smooth(Unit(t, 1.3f, 2.2f)));
		}
		else if (t < 3.9f)
		{
			r = Vector3.Lerp(down, raised, Smooth(Unit(t, 2.7f, 3.15f)));
			r = Vector3.Lerp(r, down, Smooth(Unit(t, 3.6f, 3.9f)));
		}
		else
		{
			r = Vector3.Lerp(down, behind, Smooth(Unit(t, 4.35f, 4.8f)));
			r = Vector3.Lerp(r, down, Smooth(Unit(t, 5.2f, 5.7f)));
		}

		right = Vector3.Normalize(r);
		left = new Vector3(-right.X, right.Y, right.Z);
	}

	// ---------------------------------------------------------------- the harness and the hands

	/// <summary>The harness's frame where the hands have it: its shoulder line at <see cref="FultonDonFrame.ShoulderLine"/>, turned <see cref="FultonDonFrame.Facing"/>.</summary>
	public static void HeldPlacement(FultonDonFrame frame, in FultonHarnessFit fit, out Vector3 position, out Quaternion rotation)
	{
		rotation = frame.Facing;
		position = frame.ShoulderLine - Vector3.Transform(Squashed(fit.Apply(FultonHarnessRig.ShoulderPoint), frame.Squash), rotation);
	}

	/// <summary>A point of the harness (harness frame, as fitted) where the harness has it, posed and placed (world).</summary>
	public static Vector3 PointOf(in FultonHarnessSkin skin, Vector3 point, in FultonHarnessPose pose, in FultonHarnessFit fit, Vector3 position, Quaternion rotation,
		out Quaternion turn, float squash = 1f)
	{
		Vector3 local = FultonHarnessRig.Deform(skin, point, pose, fit, out Quaternion own);
		turn = Quaternion.Normalize(rotation * own);
		return position + Vector3.Transform(Squashed(local, squash), rotation);
	}

	/// <summary>The same with the hinges already set for the pose (<see cref="FultonHarnessRig.Bend"/>): for every point of the harness at once.</summary>
	public static Vector3 PointOf(in FultonHarnessSkin skin, Vector3 point, FultonHarnessBend bend, Vector3 position, Quaternion rotation, out Quaternion turn,
		float squash = 1f)
	{
		Vector3 local = FultonHarnessRig.Deform(skin, point, bend, out Quaternion own);
		turn = Quaternion.Normalize(rotation * own);
		return position + Vector3.Transform(Squashed(local, squash), rotation);
	}

	/// <summary>
	/// Where a hand is on what it holds (world), with the harness placed at <paramref name="position"/>,
	/// <paramref name="rotation"/> in <paramref name="pose"/>, <paramref name="parts"/> its fitted handles and
	/// ring. <paramref name="gripUp"/>: the straps' tops held from above (0) or from the side with the arms up (1).
	/// </summary>
	public static FultonGrip Target(FultonDonHold hold, bool left, FultonDonHarness parts, in FultonHarnessPose pose, Vector3 position, Quaternion rotation,
		float gripUp, float cinch, float ringTug, Vector3 shoulder, float squash = 1f)
	{
		FultonHarnessFit fit = parts.Fit;
		Vector3 right = Vector3.Transform(Vector3.UnitX, rotation);
		Vector3 up = Vector3.Transform(Vector3.UnitY, rotation);
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, rotation);
		Vector3 inward = left ? right : -right;
		switch (hold)
		{
			case FultonDonHold.StrapTop:
			{
				Vector3 top = PointOf(FultonHarnessSkin.FrontPiece, fit.Apply(FultonHarnessRig.StrapTop(left)), pose, fit, position, rotation, out _, squash);
				// Held as a vest is by its shoulders: the fingers on along the arm and over the strap from outside, the palm in
				// and a little down (with the arms up, in).
				Vector3 arm = top - shoulder;
				Vector3 fingers = arm.LengthSquared() > 1e-6f ? Vector3.Normalize(arm) : -up;
				Vector3 palm = Vector3.Normalize(inward - up * (0.6f * (1f - gripUp)));
				return FultonBodySolver.HandGrip(top - inward * 0.016f + up * 0.008f, fingers, palm, left);
			}
			case FultonDonHold.Grip:
			{
				FultonGrip grip = left ? parts.GripLeft : parts.GripRight;
				Vector3 at = PointOf(FultonHarnessSkin.FrontPiece, grip.Position, pose, fit, position, rotation, out Quaternion turn, squash);
				return new FultonGrip(at - up * cinch + forward * (cinch * 0.3f), Quaternion.Normalize(turn * grip.Rotation));
			}
			case FultonDonHold.SideEnd:
			{
				FultonHarnessSkin skin = FultonHarnessRig.SideEndSkin(left);
				Vector3 end = fit.Apply(FultonHarnessRig.SideEnd(left));
				Vector3 at = PointOf(skin, end, pose, fit, position, rotation, out Quaternion turn, squash);
				// Holding the belt's end like a handle: along its width (up the side), the back of the hand outward.
				Vector3 outward = Vector3.Normalize(new Vector3(end.X, 0f, end.Z - FultonHarnessFit.BeltCentre));
				Vector3 along = Vector3.Transform(Vector3.UnitY, turn);
				Vector3 back = Vector3.Transform(outward, turn);
				Vector3 behind = -Vector3.Transform(Vector3.Normalize(FultonHarnessRig.SideEnd(left) - FultonHarnessRig.Corner(left)), turn);
				return new FultonGrip(at + back * 0.03f + behind * 0.035f, FultonDangle.Basis(Vector3.Cross(along, back), along, back));
			}
			default:
			{
				Vector3 at = PointOf(FultonHarnessSkin.FrontPiece, parts.Ring, pose, fit, position, rotation, out Quaternion turn, squash);
				Vector3 along = Vector3.Transform(Vector3.UnitY, turn);
				Vector3 back = Vector3.Transform(Vector3.Normalize(new Vector3(0.35f, 0f, 1f)), turn);
				return new FultonGrip(at + back * (0.025f + ringTug) - along * 0.01f, FultonDangle.Basis(Vector3.Cross(along, back), along, back));
			}
		}
	}

	/// <summary>A hand on its way from one hold to the next: <paramref name="move"/> of the way, along a smooth arc.</summary>
	public static FultonGrip Blend(in FultonGrip from, in FultonGrip to, float move)
	{
		// A little below 0 is the pull back before a reach (Reach): the hand goes a touch the other way, its turn unchanged.
		float k = Math.Clamp(move, -ReachAnticipation, 1f);
		if (k == 0f)
		{
			return from;
		}

		if (k >= 1f)
		{
			return to;
		}

		return new FultonGrip(Vector3.Lerp(from.Position, to.Position, k), Quaternion.Normalize(Quaternion.Slerp(from.Rotation, to.Rotation, Math.Max(0f, k))));
	}

	/// <summary>
	/// Where a hand is this frame (world): on what it holds, or on its way to the next hold (round the body,
	/// out beside the hip, when it goes for a side of the belt or comes back from one; out in front of the shoulder
	/// when it comes off a strap's top down to the handle as the harness drops on). The harness is placed at
	/// <paramref name="position"/>, <paramref name="rotation"/> (world); <paramref name="shoulder"/> is the hand's
	/// shoulder (the straps' tops are held along the arm).
	/// </summary>
	public static FultonGrip HandAt(FultonDonFrame frame, bool left, FultonDonHarness parts, Vector3 position, Quaternion rotation, Vector3 shoulder)
	{
		FultonDonHold now = left ? frame.HoldLeft : frame.HoldRight;
		FultonDonHold next = left ? frame.NextLeft : frame.NextRight;
		float move = left ? frame.MoveLeft : frame.MoveRight;
		FultonGrip from = Target(now, left, parts, frame.Pose, position, rotation, frame.GripUp, frame.Cinch, frame.RingTug, shoulder, frame.Squash);
		if (move <= 0f || next == now)
		{
			return from;
		}

		FultonGrip to = Target(next, left, parts, frame.Pose, position, rotation, frame.GripUp, frame.Cinch, frame.RingTug, shoulder, frame.Squash);
		FultonGrip blended = Blend(from, to, move);
		// The arcs on the way (out beside the hip, in front of the shoulder) over the forward part of the move only.
		move = Math.Max(0f, move);
		if (next == FultonDonHold.SideEnd || now == FultonDonHold.SideEnd)
		{
			Vector3 side = Vector3.Transform(left ? -Vector3.UnitX : Vector3.UnitX, rotation);
			blended = new FultonGrip(blended.Position + side * (ReachOut * 4f * move * (1f - move)), blended.Rotation);
		}
		else if (now == FultonDonHold.StrapTop && next == FultonDonHold.Grip)
		{
			// Off the strap's top and down to the handle in front of the shoulder, not past it.
			Vector3 ahead = Vector3.Transform(Vector3.UnitZ, rotation);
			blended = new FultonGrip(blended.Position + ahead * (ReachForward * 4f * move * (1f - move)), blended.Rotation);
		}

		return blended;
	}

	/// <summary>A hand going for a side of the belt swings out this far beside the hip at the middle of its way, m.</summary>
	public const float ReachOut = 0.12f;

	/// <summary>
	/// A hand letting go of a strap's top as the harness drops onto the shoulders swings this far out in front of the
	/// shoulder at the middle of its way down to the handle, m: straight down the strap from the top of the shoulder
	/// would fold the elbow past what an arm does.
	/// </summary>
	public const float ReachForward = 0.15f;

	/// <summary>
	/// Where the head looks this frame (a world direction from <paramref name="eye"/>), toward what the suit-up
	/// looks at: the kit's mouth (<paramref name="kitMouth"/>), the harness in the hands, the buckles, the handles,
	/// the D-ring or straight ahead along <paramref name="ahead"/> (horizontal); with a wander: the eyes never hold perfectly still on a thing (a slow drift of a
	/// degree or two on two unequal periods), least while they are on their way between things.
	/// </summary>
	public static Vector3 LookDirection(FultonDonFrame frame, FultonDonHarness parts, Vector3 position, Quaternion rotation, Vector3 eye, Vector3 ahead,
		Vector3 kitMouth)
	{
		Vector3 steady = LookDirectionSteady(frame, parts, position, rotation, eye, ahead, kitMouth);
		if (!(steady.LengthSquared() > 1e-8f))
		{
			return steady;
		}

		float t = frame.Time;
		float settled = 1f - 4f * frame.LookMove * (1f - frame.LookMove);
		float yaw = LookWanderDegrees * (MathF.PI / 180f) * settled * MathF.Sin(t * 1.9f + 0.4f);
		float pitch = LookWanderDegrees * (MathF.PI / 180f) * settled * 0.7f * MathF.Sin(t * 2.7f + 2.1f);
		Vector3 up = Vector3.Transform(Vector3.UnitY, rotation);
		Vector3 right = Vector3.Cross(up, steady);
		if (right.LengthSquared() < 1e-8f)
		{
			return steady;
		}

		Quaternion wander = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.Normalize(right), pitch), Quaternion.CreateFromAxisAngle(up, yaw));
		return Vector3.Normalize(Vector3.Transform(steady, wander));
	}

	/// <summary>How far the eyes wander off what they look at, degrees.</summary>
	public const float LookWanderDegrees = 1.5f;

	/// <summary>The look without the wander: exactly on what it looks at.</summary>
	public static Vector3 LookDirectionSteady(FultonDonFrame frame, FultonDonHarness parts, Vector3 position, Quaternion rotation, Vector3 eye, Vector3 ahead,
		Vector3 kitMouth)
	{
		Vector3 a = Toward(frame.Look);
		if (frame.LookMove <= 0f || frame.NextLook == frame.Look)
		{
			return a;
		}

		return Vector3.Normalize(Vector3.Lerp(a, Toward(frame.NextLook), frame.LookMove));

		Vector3 Toward(FultonDonLook look)
		{
			Vector3 target = LookTarget(look, frame, parts, position, rotation, eye, ahead, kitMouth);
			Vector3 d = target - eye;
			return d.LengthSquared() > 1e-8f ? Vector3.Normalize(d) : ahead;
		}
	}

	/// <summary>What the head looks at (world).</summary>
	private static Vector3 LookTarget(FultonDonLook look, FultonDonFrame frame, FultonDonHarness parts, Vector3 position, Quaternion rotation, Vector3 eye,
		Vector3 ahead, Vector3 kitMouth)
	{
		FultonHarnessFit fit = parts.Fit;
		Vector3 Front(Vector3 p) => PointOf(FultonHarnessSkin.FrontPiece, p, frame.Pose, fit, position, rotation, out _, frame.Squash);
		switch (look)
		{
			case FultonDonLook.Kit:
				return kitMouth;
			case FultonDonLook.ShoulderLine:
				return Front(fit.Apply(FultonHarnessRig.ShoulderPoint));
			case FultonDonLook.Buckles:
				// Down at the front of the chest, where the sides come round to their buckles (they click by feel).
				return (Front(fit.Apply(FultonHarnessRig.SideEnd(true))) + Front(fit.Apply(FultonHarnessRig.SideEnd(false)))) * 0.5f + ahead * 0.25f;
			case FultonDonLook.Grips:
				return (Front(parts.GripLeft.Position) + Front(parts.GripRight.Position)) * 0.5f;
			case FultonDonLook.Ring:
				return Front(parts.Ring);
			default:
				return eye + ahead * 4f;
		}
	}

	// ---------------------------------------------------------------- keys

	private static void Holding(Hold[] holds, float t, out FultonDonHold now, out FultonDonHold next, out float move)
	{
		now = holds[0].What;
		next = now;
		move = 0f;
		for (int i = 1; i < holds.Length; i++)
		{
			Hold h = holds[i];
			if (t >= h.At)
			{
				now = h.What;
				next = h.What;
				move = 0f;
				continue;
			}

			if (t > h.At - h.Move)
			{
				next = h.What;
				// The hands leave the straps' tops as the harness drops onto the shoulders: that move is timed to the drop
				// (the elbows fold past 150 degrees if it starts quicker), so it keeps its even curve; every other is a reach.
				float x = Unit(t, h.At - h.Move, h.At);
				move = holds[i - 1].What == FultonDonHold.StrapTop ? Smooth(x) : Reach(x);
			}

			break;
		}
	}

	/// <summary>
	/// A hand's way to a hold, 0 to 1 over its move: a small pull back first (<see cref="ReachAnticipation"/>, the arm
	/// gathering before it goes), then quick away and slowing into the hold, landing without a bounce (a hand stops on what
	/// it takes). Negative for the pull back; never past 1.
	/// </summary>
	public const float ReachAnticipation = 0.05f;
	public const float ReachAnticipationShare = 0.18f;

	public static float Reach(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		if (x < ReachAnticipationShare)
		{
			// Back a little and forward again, at rest at both ends.
			return -ReachAnticipation * MathF.Sin(MathF.PI * x / ReachAnticipationShare);
		}

		float u = (x - ReachAnticipationShare) / (1f - ReachAnticipationShare);
		// Quick off the mark, slow into the hold: a smooth start blended into an ease-out.
		float eased = 1f - (1f - u) * (1f - u) * (1f - u);
		float smooth = u * u * (3f - 2f * u);
		return Lerp(smooth, eased, 0.6f);
	}

	private static void Looking(float t, out FultonDonLook now, out FultonDonLook next, out float move)
	{
		now = Looks[0].What;
		next = now;
		move = 0f;
		for (int i = 1; i < Looks.Length; i++)
		{
			LookKey l = Looks[i];
			if (t >= l.At)
			{
				now = l.What;
				next = l.What;
				move = 0f;
				continue;
			}

			if (t > l.At - l.Move)
			{
				next = l.What;
				move = Smooth(Unit(t, l.At - l.Move, l.At));
			}

			break;
		}
	}

	private static float Unit(float t, float a, float b) => b > a ? Math.Clamp((t - a) / (b - a), 0f, 1f) : t >= b ? 1f : 0f;

	private static float Lerp(float a, float b, float t) => a + (b - a) * t;

	private static float Smooth(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}

	private readonly struct Hold
	{
		public Hold(float at, FultonDonHold what, float move)
		{
			At = at;
			What = what;
			Move = move;
		}

		public float At { get; }
		public FultonDonHold What { get; }
		public float Move { get; }
	}

	private readonly struct LookKey
	{
		public LookKey(float at, FultonDonLook what, float move)
		{
			At = at;
			What = what;
			Move = move;
		}

		public float At { get; }
		public FultonDonLook What { get; }
		public float Move { get; }
	}

	/// <summary>A value through keys: eased between them, with no overshoot (a key that is a peak or a dip is passed at rest).</summary>
	private sealed class Track
	{
		private readonly float[] _t;
		private readonly float[] _v;
		private readonly float[] _m;

		public Track(params (float T, float V)[] keys)
		{
			_t = new float[keys.Length];
			_v = new float[keys.Length];
			_m = new float[keys.Length];
			for (int i = 0; i < keys.Length; i++)
			{
				_t[i] = keys[i].T;
				_v[i] = keys[i].V;
			}

			// Monotone tangents (Fritsch-Carlson): zero at the ends and at peaks and dips.
			for (int i = 1; i < keys.Length - 1; i++)
			{
				float d0 = (_v[i] - _v[i - 1]) / Math.Max(1e-4f, _t[i] - _t[i - 1]);
				float d1 = (_v[i + 1] - _v[i]) / Math.Max(1e-4f, _t[i + 1] - _t[i]);
				_m[i] = d0 * d1 <= 0f ? 0f : 2f / (1f / d0 + 1f / d1);
			}
		}

		public float At(float t)
		{
			if (t <= _t[0])
			{
				return _v[0];
			}

			int n = _t.Length;
			if (t >= _t[n - 1])
			{
				return _v[n - 1];
			}

			int i = 0;
			while (i < n - 2 && t >= _t[i + 1])
			{
				i++;
			}

			float h = _t[i + 1] - _t[i];
			float s = (t - _t[i]) / h;
			float s2 = s * s;
			float s3 = s2 * s;
			return (2f * s3 - 3f * s2 + 1f) * _v[i] + (s3 - 2f * s2 + s) * h * _m[i] + (-2f * s3 + 3f * s2) * _v[i + 1] + (s3 - s2) * h * _m[i + 1];
		}
	}

	/// <summary>A point through keys: a Catmull-Rom curve, at rest at its first and last key.</summary>
	private sealed class PathTrack
	{
		private readonly float[] _t;
		private readonly Vector3[] _p;

		public PathTrack(params (float T, Vector3 P)[] keys)
		{
			_t = new float[keys.Length];
			_p = new Vector3[keys.Length];
			for (int i = 0; i < keys.Length; i++)
			{
				_t[i] = keys[i].T;
				_p[i] = keys[i].P;
			}
		}

		public Vector3 At(float t)
		{
			int n = _t.Length;
			if (t <= _t[0])
			{
				return _p[0];
			}

			if (t >= _t[n - 1])
			{
				return _p[n - 1];
			}

			int i = 0;
			while (i < n - 2 && t >= _t[i + 1])
			{
				i++;
			}

			float h = _t[i + 1] - _t[i];
			float s = (t - _t[i]) / h;
			Vector3 m0 = i > 0 ? (_p[i + 1] - _p[i - 1]) / (_t[i + 1] - _t[i - 1]) * h : Vector3.Zero;
			Vector3 m1 = i < n - 2 ? (_p[i + 2] - _p[i]) / (_t[i + 2] - _t[i]) * h : Vector3.Zero;
			float s2 = s * s;
			float s3 = s2 * s;
			return (2f * s3 - 3f * s2 + 1f) * _p[i] + (s3 - 2f * s2 + s) * m0 + (-2f * s3 + 3f * s2) * _p[i + 1] + (s3 - s2) * m1;
		}
	}
}
