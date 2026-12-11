using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>What the rider's hands do on the v2 hoist (<see cref="HoistBodyPoseV2"/>).</summary>
public enum HoistHandHold
{
	/// <summary>As made: the gun is put away, the right hand holds the hook, the left hangs slack.</summary>
	CableRight = 0,

	/// <summary>
	/// The gun stays in the right hand (the pistol grip, muzzle down at the side, the stock up inside the forearm); the left
	/// hand takes the hook for the clip-on, then holds the vest (<see cref="HoistGunHold"/>).
	/// </summary>
	GunRight = 1,
}

/// <summary>
/// The v2 hoist's gun hold (<see cref="HoistHandHold.GunRight"/>): the right hand keeps the gun the player held at the
/// clip-on, the left hand reaches for the hook, grabs it and clips it in, then holds the vest: the harness's strap on the
/// upper chest, just left of the hook's link (held at the chin, the forearm hid the face). The gun hangs muzzle down at the right
/// side, as a rifle carried in one hand by its pistol grip: the barrel down and a little forward and out (clear of the
/// thigh in the leg loops), the top of the gun forward, the stock up along the inside of the forearm.
/// <para>
/// The game puts the right palm bone on a gun's <c>weapon_R_hand_marker</c> (a gun's prefab holds its arms in that pose:
/// the palm sits exactly on the marker). So the gun is placed by that marker on the posed palm, and the palm is posed
/// from the gun's frame here: <see cref="PalmInGun"/> is the marker in the gun's frame (+X the gun's right, +Y its top,
/// +Z the barrel), read off the M4A1's prefab, the same for the game's rifles and pistols.
/// </para>
/// The grip is a handle on the chest (the solver's GripRight, in Spine3's frame), so the gun moves with the torso: as EFT
/// stands the body before the click, and in the harness after it. Pure (System.Numerics, Unity's axes).
/// </summary>
public static class HoistGunHold
{
	/// <summary>
	/// The fist's centre on the pistol grip, in the harness frame at Spine3 (+X right, +Y up, +Z forward), m: at the right
	/// hip, out from the side (the arm hangs with the elbow a little bent).
	/// </summary>
	public static readonly Vector3 FistInHarness = new(0.26f, -0.42f, 0.04f);

	/// <summary>
	/// The barrel's direction in the harness frame: down, a little out and forward. Lying back in the harness, it points about
	/// 40 degrees forward of straight down, 15 cm clear of the thigh in the leg loop.
	/// </summary>
	public static readonly Vector3 BarrelInHarness = Vector3.Normalize(new Vector3(0.15f, -0.92f, 0.15f));

	/// <summary>Where the top of the gun faces, in the harness frame (made square to the barrel): forward and a little out.</summary>
	public static readonly Vector3 TopInHarness = Vector3.Normalize(new Vector3(0.10f, 0.25f, 1f));

	/// <summary>
	/// The game's right-hand marker (where it puts the right palm bone) in the gun's frame (+X the gun's right, +Y its top,
	/// +Z the barrel): the palm's X back along the barrel, its Y to the gun's right, its Z down.
	/// </summary>
	public static readonly Quaternion PalmInGun = FultonBodyMath.Basis(new Vector3(0f, 0f, -1f), new Vector3(1f, 0f, 0f), new Vector3(0f, -1f, 0f));

	/// <summary>Where the right elbow points while it holds the gun, in the chest's frame: back and a little out.</summary>
	public static readonly Vector3 RightElbowPole = new(0.3f, -0.2f, -1f);

	/// <summary>
	/// The left fist on the hook during the clip-on, from the hook's top along the cable, m: round the hook's weight, where the
	/// right hand holds it without the gun.
	/// </summary>
	public const float LeftHandAboveHookTop = HoistBodyPoseV2.RightHandAboveHookTop;

	/// <summary>
	/// The left fist on the vest once clipped on, in the harness frame at Spine3, m: round the harness's strap on the upper
	/// chest just left of the master link, a little out from the chest (moved forward with the link by the fit over armour).
	/// The forearm comes in low across the chest, the hand about 15 cm below the chin, the elbow down at the side.
	/// </summary>
	public static readonly Vector3 VestFistInHarness = new(-0.05f, 0.04f, 0.21f);

	/// <summary>The left fingers on the vest strap (from the wrist to the knuckles, harness frame): to the right and up; the palm on the chest.</summary>
	public static readonly Vector3 VestFingers = Vector3.Normalize(new Vector3(1f, 0.6f, 0f));

	/// <summary>The left palm faces back toward the face this much more than to the right (round the line from in front).</summary>
	public const float LeftPalmBack = 2f;

	/// <summary>Where the left elbow points while the hand holds the vest (and the hook in the clip-on), in the chest's frame: down and out.</summary>
	public static readonly Vector3 LeftElbowPole = new(-0.6f, -1f, 0f);

	/// <summary>The right fingers round the pistol grip (a full grip).</summary>
	public const float RightHandCurl = 1f;

	/// <summary>The gun's share of the body's mass in the balance (a rifle of about 3.5 kg on an 80 kg rider).</summary>
	public const float GunMass = 0.044f;

	/// <summary>
	/// A rifle's size from the right palm bone for the balance and the clearance checks, m: its centre of mass this far along
	/// the barrel, its muzzle this far (a long rifle) and the stock's butt this far behind.
	/// </summary>
	public const float GunCentreAlong = 0.16f;
	public const float MuzzleAlong = 0.62f;
	public const float StockBehind = 0.36f;

	/// <summary>The gun's frame in the harness frame (+X its right, +Y its top, +Z the barrel).</summary>
	public static Quaternion GunInHarness()
	{
		Vector3 barrel = BarrelInHarness;
		Vector3 top = Vector3.Normalize(TopInHarness - barrel * Vector3.Dot(TopInHarness, barrel));
		Vector3 right = Vector3.Cross(top, barrel);
		return FultonBodyMath.Basis(right, top, barrel);
	}

	/// <summary>The right palm bone's turn in the harness frame that holds the gun as <see cref="GunInHarness"/>.</summary>
	public static Quaternion PalmInHarness() => Quaternion.Normalize(GunInHarness() * PalmInGun);

	/// <summary>The right hand's handle on the gun's grip, in Spine3's frame (the solver's GripRight).</summary>
	public static FultonGrip GunHandle()
	{
		FultonGrip grip = FultonBodySolver.GripForPalm(FistInHarness, PalmInHarness(), false);
		Quaternion toSpine3 = Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		return new FultonGrip(Vector3.Transform(grip.Position, toSpine3), Quaternion.Normalize(toSpine3 * grip.Rotation));
	}

	/// <summary>
	/// The left hand's handle on the vest (<see cref="VestFistInHarness"/>, moved forward by the fit's <paramref name="linkShift"/>
	/// over armour), in Spine3's frame (the solver's GripLeft): it rides on the chest.
	/// </summary>
	public static FultonGrip VestHandle(Vector3 linkShift)
	{
		Vector3 fist = VestFistInHarness + new Vector3(0f, 0f, float.IsFinite(linkShift.Z) ? Math.Max(0f, linkShift.Z) : 0f);
		FultonGrip grip = FultonBodySolver.HandGrip(fist, VestFingers, new Vector3(0f, 0f, -1f), true);
		Quaternion toSpine3 = Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		return new FultonGrip(Vector3.Transform(grip.Position, toSpine3), Quaternion.Normalize(toSpine3 * grip.Rotation));
	}

	/// <summary>
	/// The left hand round the hook's weight in the clip-on (<see cref="LeftHandAboveHookTop"/>): the cable's line through the fist, the palm
	/// toward the face and a little right, the knuckles forward (world). Reaching across to the cable, which rises just right of
	/// the face, the arm holds it this way with the wrist near straight.
	/// </summary>
	public static FultonGrip LeftHookGrip(Vector3 hookTop, Vector3 cableUp, Quaternion body)
	{
		Vector3 up = SafeNormalize(cableUp, Vector3.UnitY);
		Vector3 position = hookTop + up * LeftHandAboveHookTop;
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, body);
		Vector3 facing = SafeNormalize(forward - up * Vector3.Dot(forward, up), Vector3.UnitZ);
		Vector3 right = SafeNormalize(Vector3.Cross(up, facing), Vector3.UnitX);
		Vector3 palm = Vector3.Normalize(right - facing * LeftPalmBack);
		return FultonBodySolver.HandGrip(position, facing, palm, true);
	}

	/// <summary>The gun's frame from the posed right palm bone (world): the palm turned back out of <see cref="PalmInGun"/>.</summary>
	public static Quaternion GunFromPalm(Quaternion palm) => Quaternion.Normalize(Quaternion.Normalize(palm) * Quaternion.Conjugate(PalmInGun));

	/// <summary>The gun's centre of mass, its muzzle and its butt from the posed bones (world), sized as <see cref="MuzzleAlong"/>.</summary>
	public static void Segment(FultonBodyOutput o, out Vector3 centre, out Vector3 muzzle, out Vector3 butt)
	{
		Quaternion palm = o.WorldRotation[(int)FultonBone.RPalm];
		Vector3 fist = o.WorldPosition[(int)FultonBone.RPalm] + Vector3.Transform(FultonBodySolver.GripCentreInPalm(false), palm);
		Quaternion gun = GunFromPalm(palm);
		Vector3 barrel = Vector3.Transform(Vector3.UnitZ, gun);
		Vector3 top = Vector3.Transform(Vector3.UnitY, gun);
		// The bore sits a few centimetres above the fist on the grip.
		Vector3 bore = fist + top * 0.06f;
		centre = bore + barrel * GunCentreAlong;
		muzzle = bore + barrel * MuzzleAlong;
		butt = bore - barrel * StockBehind;
	}

	private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;
}
