using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Proportions of the body that hangs on the line, from EFT's own skeleton ("Base Human", the
/// standing bind pose of skeleton.bundle). Body frame: +X right, +Y up the body, +Z the way it faces;
/// origin at the harness's chest ring, where the line clips in (high on the right chest, in front of
/// Spine3).
/// </summary>
public sealed class FultonBodyShape
{
	public static FultonBodyShape Eft { get; } = new();

	/// <summary>Spine3 (the chest bone the harness rides on) from the ring.</summary>
	public Vector3 Chest { get; } = new(-0.15f, -0.17f, -0.222f);
	public Vector3 Pelvis { get; } = new(-0.15f, -0.559f, -0.149f);
	public Vector3 Head { get; } = new(-0.149f, 0.144f, -0.155f);
	/// <summary>The first-person eye (EFT_EYE_FROM_SPINE3 in the asset builder).</summary>
	public Vector3 Eye { get; } = new(-0.15f, 0.214f, -0.065f);
	/// <summary>The left hip (Thigh1); the right one is mirrored about the spine.</summary>
	public Vector3 HipLeft { get; } = new(-0.241f, -0.552f, -0.128f);
	public Vector3 HipRight { get; } = new(-0.059f, -0.552f, -0.128f);
	/// <summary>The left shoulder joint (Upperarm).</summary>
	public Vector3 ShoulderLeft { get; } = new(-0.312f, -0.038f, -0.179f);
	public Vector3 ShoulderRight { get; } = new(0.013f, -0.038f, -0.179f);
	public float Thigh { get; } = 0.456f;
	public float Shin { get; } = 0.461f;
	public float UpperArm { get; } = 0.297f;
	public float Forearm { get; } = 0.251f;

	/// <summary>
	/// From the ring toward the body's centre of mass. The ring sits in front of the chest and to the
	/// right, so a hanging body leans back a little (feet forward) and rolls a little, the straps
	/// spreading half of the sideways offset.
	/// </summary>
	public Vector3 CentreOfMassDirection { get; } = Vector3.Normalize(new Vector3(-0.075f, -0.53f, -0.15f));

	/// <summary>A PMC with gear, kg.</summary>
	public float Mass { get; } = 95f;

	/// <summary>Drag area (Cd times frontal area) of the whole body, m².</summary>
	public float DragArea { get; } = 0.75f;

	/// <summary>Length of the simple pendulum that swings like the body hanging from its chest (a compound pendulum).</summary>
	public float SwingLength { get; } = 0.95f;

	/// <summary>The ring's height above the ground when standing (the bind pose's, its ankles 0.063 m up).</summary>
	public float RingStandingHeight { get; } = 1.487f;
}

/// <summary>The body on the line at one moment, in the site frame (FultonFlightSample's axes).</summary>
public readonly struct FultonDanglePose
{
	public FultonDanglePose(float time, float weight, Vector3 ring, Quaternion body, Vector3[] joints)
	{
		Time = time;
		Weight = weight;
		Ring = ring;
		Body = body;
		Joints = joints;
	}

	/// <summary>Seconds since the catch.</summary>
	public float Time { get; }

	/// <summary>How much of the pose replaces EFT's own animation: 0 until the line is taut, 1 a moment later.</summary>
	public float Weight { get; }

	/// <summary>The chest ring, where the line pulls (the planned harness point).</summary>
	public Vector3 Ring { get; }

	/// <summary>Body frame to site: +X right, +Y up the body, +Z the way it faces.</summary>
	public Quaternion Body { get; }

	/// <summary>Joint positions, indexed by <see cref="FultonDangleJoint"/>.</summary>
	public Vector3[] Joints { get; }

	public Vector3 this[FultonDangleJoint joint] => Joints[(int)joint];

	public Vector3 Right => Vector3.Transform(Vector3.UnitX, Body);
	public Vector3 Up => Vector3.Transform(Vector3.UnitY, Body);
	public Vector3 Forward => Vector3.Transform(Vector3.UnitZ, Body);

	/// <summary>A point given in the body frame (from the ring), in the site frame.</summary>
	public Vector3 BodyPoint(Vector3 fromRing) => Ring + Vector3.Transform(fromRing, Body);
}

public enum FultonDangleJoint
{
	HipLeft,
	KneeLeft,
	AnkleLeft,
	HipRight,
	KneeRight,
	AnkleRight,
	ShoulderLeft,
	ElbowLeft,
	WristLeft,
	ShoulderRight,
	ElbowRight,
	WristRight,
	Pelvis,
	Chest,
	Head,
	Eye,
}

/// <summary>The body on the line for one ride, sampled from the catch to the end of the hold at the hatch.</summary>
public sealed class FultonDanglePlan
{
	internal FultonDanglePlan(FultonDanglePose[] samples, float interval, float tautTime, float liftOffTime, float towSeconds)
	{
		Samples = samples;
		Interval = interval;
		TautTime = tautTime;
		LiftOffTime = liftOffTime;
		TowSeconds = towSeconds;
	}

	public FultonDanglePose[] Samples { get; }
	public float Interval { get; }
	public float TautTime { get; }
	public float LiftOffTime { get; }
	/// <summary>When the tow ends and the winch starts, seconds after the catch.</summary>
	public float TowSeconds { get; }
	public float Duration => Samples[Samples.Length - 1].Time;

	/// <summary>The pose <paramref name="time"/> seconds after the catch (held at the ends).</summary>
	public FultonDanglePose Sample(float time) => Sample(time, null);

	/// <summary>
	/// The pose <paramref name="time"/> seconds after the catch (held at the ends), its joints written
	/// into <paramref name="joints"/> when it falls between two samples (a buffer the caller reuses
	/// every frame, valid until the next call; a new array when null).
	/// </summary>
	public FultonDanglePose Sample(float time, Vector3[]? joints)
	{
		if (!Locate(time, out int i, out float t))
		{
			return Samples[i];
		}

		FultonDanglePose a = Samples[i];
		FultonDanglePose b = Samples[i + 1];
		if (joints == null || joints.Length < a.Joints.Length)
		{
			joints = new Vector3[a.Joints.Length];
		}

		for (int j = 0; j < a.Joints.Length; j++)
		{
			joints[j] = Vector3.Lerp(a.Joints[j], b.Joints[j], t);
		}

		return new FultonDanglePose(time, a.Weight + (b.Weight - a.Weight) * t, Vector3.Lerp(a.Ring, b.Ring, t),
			Quaternion.Slerp(a.Body, b.Body, t), joints);
	}

	/// <summary>How much of the pose replaces EFT's animation <paramref name="time"/> seconds after the catch (as <see cref="Sample(float)"/>'s).</summary>
	public float WeightAt(float time)
	{
		if (!Locate(time, out int i, out float t))
		{
			return Samples[i].Weight;
		}

		return Samples[i].Weight + (Samples[i + 1].Weight - Samples[i].Weight) * t;
	}

	/// <summary>The samples either side of <paramref name="time"/>: false, with the one to hold, at the ends.</summary>
	private bool Locate(float time, out int index, out float fraction)
	{
		fraction = 0f;
		if (time <= 0f)
		{
			index = 0;
			return false;
		}

		float at = time / Interval;
		index = (int)Math.Floor(at);
		if (index >= Samples.Length - 1)
		{
			index = Samples.Length - 1;
			return false;
		}

		fraction = at - index;
		return true;
	}
}

/// <summary>
/// The body on the line: how a player hangs and swings from the chest ring through the snatch, the
/// tow, the winch and the hold at the hatch. Until the line is taut the player stands as EFT animates
/// them; from then on the body is a pendulum hanging from the ring (the whole body, swinging like a
/// compound pendulum, under gravity, the pull of the line and the air rushing past), facing the way
/// the player faced the incoming aircraft, and the legs and arms are two-link chains from the hips
/// and shoulders with joint limits, held by muscle tone as someone holding on holds them (legs
/// together, knees a little bent, hands gripping the harness belt), with the ground under the feet
/// until they leave it, and a little buffeting in the airflow.
/// <para>
/// Computed once per pickup in fixed steps from the flight plan, so it does not depend on the frame
/// rate, and any client with the same plan gets the same pose (Fika later). Site frame as
/// FultonFlightSample: origin at the kit on the ground, +Y up, +Z the aircraft's heading.
/// </para>
/// </summary>
public static class FultonDangle
{
	/// <summary>Fixed simulation step, s.</summary>
	public const float Step = 1f / 240f;

	/// <summary>Samples kept, s apart.</summary>
	public const float SampleInterval = 1f / 60f;

	/// <summary>The pose takes over from EFT's animation over this long once the line is taut.</summary>
	public const float BlendInSeconds = 0.2f;

	/// <summary>How long the ride is followed after the winch (the hold at the hatch while the raid ends).</summary>
	public const float HoldSeconds = 6f;

	/// <summary>EFT's wind strength 1 as a wind speed, m/s.</summary>
	public const float WindSpeedPerStrength = 8f;

	public const float AirDensity = 1.2f;
	public const float Gravity = 9.81f;

	/// <summary>Lowest a knee or ankle comes to the ground (its own thickness), m.</summary>
	public const float GroundClearance = 0.06f;

	// Joint limits (degrees) in the body frame.
	public const float HipFlexMax = 115f;
	public const float HipExtendMax = 30f;
	public const float HipOutMax = 45f;
	public const float HipInMax = 12f;
	public const float KneeBendMax = 140f;
	public const float ElbowBendMax = 150f;
	public const float ShoulderBackMax = 50f;
	public const float ShoulderOutMax = 70f;

	/// <summary>
	/// Muscle tone, 1/s²: how hard a joint is pulled back toward the hold (legs together, knees a little
	/// bent, hands gripping the harness belt). A player being tugged is awake and holds on, so it
	/// is strong enough that gravity sags a leg only about 9 cm and the air bends the limbs without
	/// throwing them about.
	/// </summary>
	public const float LegTone = 110f;
	public const float ArmTone = 250f;

	/// <summary>
	/// The hands grip the straps: the wrist is held to its place on the chest far harder than the
	/// elbow, so the air rushing along the body cannot peel the hands off (only the elbows give a little).
	/// </summary>
	public const float GripTone = 1500f;

	/// <summary>The tone is damped a little short of critically: the limbs settle back into the hold without bouncing.</summary>
	public const float ToneDampingRatio = 0.8f;
	/// <summary>Drag per unit mass of a limb across its own length; along it, a fraction.</summary>
	private const float LimbDrag = 0.011f;
	private const float LimbDragAlong = 0.15f;
	/// <summary>The arms, tucked in at the sides with the hands on the belt, are half in the body's lee.</summary>
	private const float ArmDragShare = 0.5f;
	/// <summary>Buffeting of the air past a limb, and past the whole body, as a fraction of the airspeed: enough to keep it alive.</summary>
	private const float LimbBuffet = 0.05f;
	private const float BodyBuffet = 0.015f;
	private const float SwingDamping = 3.2f;
	private const int Iterations = 4;

	/// <summary>
	/// The body on the line for <paramref name="plan"/>, flown by <paramref name="airframe"/> (its winch
	/// path), in <paramref name="windSite"/> (m/s, site frame), the player facing
	/// <paramref name="facingSite"/> (horizontal, site frame; the way they looked at the incoming
	/// aircraft: -Z).
	/// </summary>
	public static FultonDanglePlan Plan(FultonFlightPlan plan, FultonAirframe airframe, Vector3 windSite, Vector3 facingSite,
		FultonBodyShape? shape = null)
	{
		FultonBodyShape body = shape ?? FultonBodyShape.Eft;
		Vector3 facing = new(facingSite.X, 0f, facingSite.Z);
		facing = facing.LengthSquared() > 1e-6f ? Vector3.Normalize(facing) : -Vector3.UnitZ;
		float duration = plan.Tuning.TowSeconds + FultonWinch.Seconds + HoldSeconds;
		int steps = (int)Math.Ceiling(duration / Step);
		int every = (int)Math.Round(SampleInterval / Step);
		var samples = new FultonDanglePose[steps / every + 1];
		var sim = new Simulation(plan, airframe, body, windSite, facing);
		int n = 0;
		for (int k = 0; k <= steps; k++)
		{
			float time = k * Step;
			if (k > 0)
			{
				sim.Advance(time);
			}

			if (k % every == 0 && n < samples.Length)
			{
				samples[n++] = sim.Pose(time);
			}
		}

		if (n < samples.Length)
		{
			Array.Resize(ref samples, n);
		}

		return new FultonDanglePlan(samples, every * Step, plan.TautTime, plan.LiftOffTime, plan.Tuning.TowSeconds);
	}

	/// <summary>
	/// The body frame (as a rotation) of a body whose centre of mass hangs along
	/// <paramref name="towardCentre"/> from the ring, its right kept as near as it can be to the right of
	/// a player facing <paramref name="facing"/>: hanging straight down it faces <paramref name="facing"/>,
	/// and streaming back from the ring it lies back about that same axis, face up, head toward the
	/// aircraft. (Keeping the facing itself would turn it over the moment the body streams level with
	/// the ring, where the facing runs along the hang.) The right only runs along the hang if the body
	/// were blown straight out sideways.
	/// </summary>
	public static Quaternion BodyFrame(Vector3 towardCentre, Vector3 facing, Vector3 centreOfMassDirection)
	{
		Vector3 standingRight = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, facing));
		Quaternion upright = Basis(standingRight, Vector3.UnitY, facing);
		Vector3 reference = Vector3.Transform(centreOfMassDirection, upright);
		Quaternion body = Quaternion.Normalize(FromTo(reference, towardCentre) * upright);
		// Twist about the hanging axis so the body's right is as near to the standing right as it can be.
		Vector3 right = Reject(Vector3.Transform(Vector3.UnitX, body), towardCentre);
		Vector3 wanted = Reject(standingRight, towardCentre);
		if (right.LengthSquared() > 1e-6f && wanted.LengthSquared() > 1e-6f)
		{
			right = Vector3.Normalize(right);
			wanted = Vector3.Normalize(wanted);
			float angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(right, wanted), towardCentre), Vector3.Dot(right, wanted));
			body = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(towardCentre, angle) * body);
		}

		return body;
	}

	/// <summary>The rotation whose body axes (+X, +Y, +Z) are the given orthonormal vectors.</summary>
	public static Quaternion Basis(Vector3 right, Vector3 up, Vector3 forward)
	{
		var m = new Matrix4x4(
			right.X, right.Y, right.Z, 0f,
			up.X, up.Y, up.Z, 0f,
			forward.X, forward.Y, forward.Z, 0f,
			0f, 0f, 0f, 1f);
		return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
	}

	/// <summary>The shortest rotation taking unit <paramref name="from"/> to unit <paramref name="to"/>.</summary>
	public static Quaternion FromTo(Vector3 from, Vector3 to)
	{
		float d = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
		if (d > 0.999999f)
		{
			return Quaternion.Identity;
		}

		Vector3 axis = Vector3.Cross(from, to);
		if (d < -0.999999f || axis.LengthSquared() < 1e-12f)
		{
			axis = Vector3.Cross(from, Vector3.UnitX);
			if (axis.LengthSquared() < 1e-6f)
			{
				axis = Vector3.Cross(from, Vector3.UnitZ);
			}

			return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
		}

		return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(d));
	}

	/// <summary>
	/// The hold's thigh, in the body frame: <see cref="HoldThighForward"/> forward and 3 degrees in, so the knees come
	/// together (the hips are 18 cm apart).
	/// </summary>
	public static Vector3 HoldThigh(bool left) => Vector3.Normalize(Lean(HoldThighForward(left), 3f, left));

	/// <summary>The hold's shin: the knee bent <see cref="HoldKneeBend"/> about its hinge, the feet under the knees.</summary>
	public static Vector3 HoldShin(bool left) => Bend(HoldThigh(left), HoldKneeBend(left), true);

	/// <summary>
	/// How far forward each thigh hangs and how far each knee is bent in the hold, degrees. Round 15, less mirrored: not one leg
	/// and its mirror image but the left drawn up a little (20 forward, the knee 34) and the right hanging straighter (10, 16),
	/// about the 15 and 25 both legs had before.
	/// </summary>
	public static float HoldThighForward(bool left) => left ? 20f : 10f;

	public static float HoldKneeBend(bool left) => left ? 34f : 16f;

	/// <summary>
	/// The hold's upper arm: down along the side, the elbow 10 degrees out from the ribs and a little
	/// back. With <see cref="HoldForearm"/> the hand grips the harness belt at the side of the belly,
	/// 32 cm below the ring and just in front of the body: below the view when you look down at your
	/// feet, and to either side of it.
	/// </summary>
	public static Vector3 HoldUpperArm(bool left) => Vector3.Normalize(new Vector3(left ? -0.165f : 0.165f, -0.937f, -0.309f));

	/// <summary>The hold's forearm: forward to the belt, the elbow bent 111 degrees about its hinge.</summary>
	public static Vector3 HoldForearm(bool left) => Bend(HoldUpperArm(left), 111f, false);

	/// <summary>
	/// The lower segment of a limb whose upper segment is along unit <paramref name="upper"/>, bent
	/// <paramref name="degrees"/> about its hinge (<see cref="HingeAxis"/>, body frame): knees back,
	/// elbows forward, exactly as the joints allow.
	/// </summary>
	private static Vector3 Bend(Vector3 upper, float degrees, bool leg)
	{
		Vector3 front = Vector3.Cross(upper, HingeAxis(upper, Vector3.UnitX));
		float bend = Deg(degrees);
		return Vector3.Normalize(upper * MathF.Cos(bend) + front * ((leg ? -1f : 1f) * MathF.Sin(bend)));
	}

	/// <summary>A thigh or shin direction in the body frame, <paramref name="forward"/> degrees forward of straight down and <paramref name="inward"/> degrees toward the body's middle.</summary>
	private static Vector3 Lean(float forward, float inward, bool left)
	{
		float f = Deg(forward);
		float i = Deg(inward) * (left ? 1f : -1f);
		return new Vector3(MathF.Sin(i), -MathF.Cos(f) * MathF.Cos(i), MathF.Sin(f) * MathF.Cos(i));
	}

	/// <summary>
	/// The axis a knee or an elbow bends about, for the limb whose upper segment (thigh, upper arm) is
	/// along unit <paramref name="upper"/>: the body's <paramref name="right"/> across that segment.
	/// The lower segment stays square to it (knees bend back, elbows forward, whichever way the limb
	/// points: a thigh drawn up past level still folds the shin under it), and the rig turns both
	/// bones about it. Never along the segment: the hip and shoulder limits keep thighs and upper arms
	/// well off the body's right.
	/// </summary>
	public static Vector3 HingeAxis(Vector3 upper, Vector3 right)
	{
		Vector3 hinge = Reject(right, upper);
		if (hinge.LengthSquared() > 1e-6f)
		{
			return Vector3.Normalize(hinge);
		}

		// Straight along the right (outside the limits): any axis square to it.
		hinge = Vector3.Cross(upper, Vector3.UnitY);
		return hinge.LengthSquared() > 1e-6f ? Vector3.Normalize(hinge) : Vector3.UnitZ;
	}

	private static Vector3 Reject(Vector3 v, Vector3 unitAxis) => v - unitAxis * Vector3.Dot(v, unitAxis);

	private static float SmoothStep(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}

	private static float Deg(float degrees) => degrees * (MathF.PI / 180f);

	/// <summary>One limb: a root joint carried by the body and two particles (the middle joint and the end).</summary>
	private sealed class Limb
	{
		public Limb(bool leg, bool left, Vector3 rootFromRing, float upper, float lower, Vector3 restUpper, Vector3 restLower, int seed)
		{
			Leg = leg;
			Left = left;
			RootFromRing = rootFromRing;
			Upper = upper;
			Lower = lower;
			RestUpper = Vector3.Normalize(restUpper);
			RestLower = Vector3.Normalize(restLower);
			Seed = seed;
		}

		public bool Leg { get; }
		public bool Left { get; }
		public Vector3 RootFromRing { get; }
		public float Upper { get; }
		public float Lower { get; }
		/// <summary>Rest directions of the two segments in the body frame (a hanging body's, with a little tone).</summary>
		public Vector3 RestUpper { get; }
		public Vector3 RestLower { get; }
		public int Seed { get; }
		public Vector3 Root;
		public Vector3 Mid;
		public Vector3 MidPrevious;
		public Vector3 End;
		public Vector3 EndPrevious;
		/// <summary>Where the hold had the middle joint and the end a step ago, and two steps ago.</summary>
		public Vector3 MidRestPrevious;
		public Vector3 EndRestPrevious;
		public Vector3 MidRestOlder;
		public Vector3 EndRestOlder;
	}

	private sealed class Simulation
	{
		private readonly FultonFlightPlan _plan;
		private readonly FultonAirframe _airframe;
		private readonly FultonBodyShape _body;
		private readonly Vector3 _wind;
		private readonly Vector3 _facing;
		private readonly Limb[] _limbs;
		private readonly float _bodyDrag;
		private readonly Vector3 _ringAboveHarness;
		private Vector3 _ring;
		private Vector3 _ringPrevious;
		private Vector3 _centre;
		private Vector3 _centrePrevious;
		private Quaternion _frame;
		private bool _free;
		private float _time;

		public Simulation(FultonFlightPlan plan, FultonAirframe airframe, FultonBodyShape body, Vector3 wind, Vector3 facing)
		{
			_plan = plan;
			_airframe = airframe;
			_body = body;
			_wind = wind;
			_facing = facing;
			_bodyDrag = AirDensity * body.DragArea / (2f * body.Mass);
			// The plan's harness point is a nominal height above the feet; the ring hangs where this
			// body carries it, the feet on the ground when standing.
			_ringAboveHarness = new Vector3(0f, body.RingStandingHeight - plan.HarnessHeight, 0f);
			_limbs = new[]
			{
				// The hold: legs together, thighs 15 degrees forward and knees bent 25 degrees; hands gripping
				// the harness belt at the sides of the belly, elbows at the sides.
				new Limb(true, true, body.HipLeft, body.Thigh, body.Shin, HoldThigh(true), HoldShin(true), 1),
				new Limb(true, false, body.HipRight, body.Thigh, body.Shin, HoldThigh(false), HoldShin(false), 2),
				new Limb(false, true, body.ShoulderLeft, body.UpperArm, body.Forearm, HoldUpperArm(true), HoldForearm(true), 3),
				new Limb(false, false, body.ShoulderRight, body.UpperArm, body.Forearm, HoldUpperArm(false), HoldForearm(false), 4),
			};

			_ring = Pivot(0f);
			_ringPrevious = _ring;
			_frame = Standing();
			_centre = _ring + Vector3.Transform(_body.CentreOfMassDirection, _frame) * _body.SwingLength;
			_centrePrevious = _centre;
			foreach (Limb limb in _limbs)
			{
				PlaceStanding(limb);
			}
		}

		private Vector3 Pivot(float time) => FultonRidePath.SmoothHarnessAt(_plan, _airframe, time) + _ringAboveHarness;

		private Quaternion Standing() => Basis(Vector3.Normalize(Vector3.Cross(Vector3.UnitY, _facing)), Vector3.UnitY, _facing);

		/// <summary>
		/// Standing before the snatch: the bind pose's legs, and the hands already on the harness belt
		/// (clipped in, the player holds on), so the hold takes over at the snatch without the arms swinging into it.
		/// </summary>
		private void PlaceStanding(Limb limb)
		{
			limb.Root = _ring + Vector3.Transform(limb.RootFromRing, _frame);
			Vector3 upper = limb.Leg ? new Vector3(limb.Left ? -0.12f : 0.12f, -0.97f, 0.21f) : limb.RestUpper;
			Vector3 lower = limb.Leg ? new Vector3(limb.Left ? -0.11f : 0.11f, -0.94f, -0.34f) : limb.RestLower;
			limb.Mid = limb.Root + Vector3.Transform(Vector3.Normalize(upper), _frame) * limb.Upper;
			limb.End = limb.Mid + Vector3.Transform(Vector3.Normalize(lower), _frame) * limb.Lower;
			limb.MidPrevious = limb.Mid;
			limb.EndPrevious = limb.End;
			limb.MidRestPrevious = limb.Mid;
			limb.EndRestPrevious = limb.End;
			limb.MidRestOlder = limb.Mid;
			limb.EndRestOlder = limb.End;
		}

		public void Advance(float time)
		{
			float h = time - _time;
			_time = time;
			_ringPrevious = _ring;
			_ring = Pivot(time);
			if (!_free)
			{
				if (time < _plan.TautTime)
				{
					// Standing on the ground under a slack line: carried as one with the ring.
					Vector3 shift = _ring - _ringPrevious;
					_centre += shift;
					_centrePrevious = _centre;
					foreach (Limb limb in _limbs)
					{
						PlaceStanding(limb);
					}

					return;
				}

				_free = true;
			}

			Vector3 ringVelocity = (_ring - _ringPrevious) / h;
			float airspeed = (ringVelocity - _wind).Length();

			// The whole body: a pendulum hanging from the ring, in gravity and the air.
			Vector3 centreVelocity = (_centre - _centrePrevious) / h;
			Vector3 relative = centreVelocity - _wind + Buffet(time, 0, airspeed * BodyBuffet);
			Vector3 acceleration = new Vector3(0f, -Gravity, 0f) - relative * (_bodyDrag * relative.Length());
			Vector3 swing = centreVelocity - ringVelocity;
			acceleration -= swing * SwingDamping;
			Vector3 next = _centre + (_centre - _centrePrevious) + acceleration * (h * h);
			Vector3 hang = next - _ring;
			hang = hang.LengthSquared() > 1e-8f ? Vector3.Normalize(hang) : Vector3.Transform(_body.CentreOfMassDirection, _frame);
			_centrePrevious = _centre;
			_centre = _ring + hang * _body.SwingLength;

			// Facing: as the player faced the incoming aircraft, swaying a little more the faster the air.
			float sway = Deg(4f + 8f * Math.Min(1f, airspeed / 50f)) * (MathF.Sin(1.3f * time) + 0.5f * MathF.Sin(2.9f * time + 1.1f)) / 1.5f;
			Vector3 facing = Vector3.Transform(_facing, Quaternion.CreateFromAxisAngle(Vector3.UnitY, sway));
			_frame = BodyFrame(hang, facing, _body.CentreOfMassDirection);

			foreach (Limb limb in _limbs)
			{
				StepLimb(limb, h, time, airspeed);
			}
		}

		private void StepLimb(Limb limb, float h, float time, float airspeed)
		{
			limb.Root = _ring + Vector3.Transform(limb.RootFromRing, _frame);
			Vector3 midHold = limb.Root + Vector3.Transform(limb.RestUpper, _frame) * limb.Upper;
			Vector3 endHold = midHold + Vector3.Transform(limb.RestLower, _frame) * limb.Lower;
			// The joints are where they were a step ago: the tone pulls them toward the hold as it was then,
			// not as it is now, a step of the flight further on (22 cm at 52 m/s, which held every hand
			// and foot that far ahead of its place), and damps them against the hold's speed over the same step.
			Vector3 midRest = limb.MidRestPrevious;
			Vector3 endRest = limb.EndRestPrevious;
			Vector3 midRestVelocity = (limb.MidRestPrevious - limb.MidRestOlder) / h;
			Vector3 endRestVelocity = (limb.EndRestPrevious - limb.EndRestOlder) / h;
			limb.MidRestOlder = limb.MidRestPrevious;
			limb.EndRestOlder = limb.EndRestPrevious;
			limb.MidRestPrevious = midHold;
			limb.EndRestPrevious = endHold;
			float tone = limb.Leg ? LegTone : ArmTone;
			float endTone = limb.Leg ? LegTone : GripTone;
			Vector3 upperAxis = SafeDirection(limb.Mid - limb.Root);
			Vector3 lowerAxis = SafeDirection(limb.End - limb.Mid);
			float drag = limb.Leg ? LimbDrag : LimbDrag * ArmDragShare;
			Vector3 midNext = Integrate(limb.Mid, limb.MidPrevious, midRest, midRestVelocity, tone, Damping(tone), drag, h,
				Buffet(time, limb.Seed * 2, airspeed * LimbBuffet), upperAxis);
			Vector3 endNext = Integrate(limb.End, limb.EndPrevious, endRest, endRestVelocity, endTone, Damping(endTone), drag, h,
				Buffet(time, limb.Seed * 2 + 1, airspeed * LimbBuffet), lowerAxis);
			limb.MidPrevious = limb.Mid;
			limb.EndPrevious = limb.End;
			limb.Mid = midNext;
			limb.End = endNext;
			for (int i = 0; i < Iterations; i++)
			{
				Constrain(limb);
			}

			// Feet on the ground drag: they keep most of their place until lifted.
			if (limb.Leg && limb.End.Y <= GroundClearance + 1e-4f)
			{
				limb.End = new Vector3(limb.End.X * 0.4f + limb.EndPrevious.X * 0.6f, limb.End.Y, limb.End.Z * 0.4f + limb.EndPrevious.Z * 0.6f);
				Constrain(limb);
			}
		}

		private Vector3 Integrate(Vector3 position, Vector3 previous, Vector3 rest, Vector3 restVelocity, float tone, float damping, float drag,
			float h, Vector3 buffet, Vector3 axis)
		{
			Vector3 velocity = (position - previous) / h;
			Vector3 relative = velocity - _wind + buffet;
			// A limb is a long cylinder: the air pushes it mostly across its length.
			Vector3 along = axis * Vector3.Dot(relative, axis);
			Vector3 across = relative - along;
			float speed = relative.Length();
			Vector3 acceleration = new Vector3(0f, -Gravity, 0f) - (across + along * LimbDragAlong) * (drag * speed) +
			                       (rest - position) * tone - (velocity - restVelocity) * damping;
			return position + (position - previous) + acceleration * (h * h);
		}

		private static float Damping(float tone) => 2f * ToneDampingRatio * MathF.Sqrt(tone);

		private static Vector3 SafeDirection(Vector3 v) => v.LengthSquared() > 1e-8f ? Vector3.Normalize(v) : -Vector3.UnitY;

		private void Constrain(Limb limb)
		{
			Quaternion inverse = Quaternion.Conjugate(_frame);
			// Upper segment: its length, then the joint's range in the body frame.
			Vector3 upper = limb.Mid - limb.Root;
			upper = upper.LengthSquared() > 1e-8f ? Vector3.Normalize(upper) : Vector3.Transform(limb.RestUpper, _frame);
			Vector3 local = Vector3.Transform(upper, inverse);
			local = limb.Leg ? LimitHip(local, limb.Left) : LimitShoulder(local, limb.Left);
			upper = Vector3.Transform(local, _frame);
			limb.Mid = limb.Root + upper * limb.Upper;

			// Lower segment: its length, bending only one way (knees back, elbows forward), within reach,
			// square to the hinge.
			Vector3 lower = limb.End - limb.Mid;
			lower = lower.LengthSquared() > 1e-8f ? Vector3.Normalize(lower) : upper;
			Vector3 front = Vector3.Cross(upper, HingeAxis(upper, Vector3.Transform(Vector3.UnitX, _frame)));
			float along = Vector3.Dot(lower, upper);
			float across = Vector3.Dot(lower, front);
			// Knees bend backward (the shin goes behind the thigh's line), elbows forward.
			across = limb.Leg ? Math.Min(across, 0f) : Math.Max(across, 0f);
			float bend = MathF.Atan2(MathF.Abs(across), along);
			float maxBend = Deg(limb.Leg ? KneeBendMax : ElbowBendMax);
			if (bend > maxBend)
			{
				bend = maxBend;
			}

			float sign = limb.Leg ? -1f : 1f;
			lower = upper * MathF.Cos(bend) + front * (sign * MathF.Sin(bend));
			limb.End = limb.Mid + lower * limb.Lower;

			// The ground.
			if (limb.Mid.Y < GroundClearance)
			{
				limb.Mid = new Vector3(limb.Mid.X, GroundClearance, limb.Mid.Z);
			}

			if (limb.End.Y < GroundClearance)
			{
				limb.End = new Vector3(limb.End.X, GroundClearance, limb.End.Z);
			}
		}

		/// <summary>The thigh's direction in the body frame, within the hip's range.</summary>
		private static Vector3 LimitHip(Vector3 d, bool left)
		{
			float outward = left ? -d.X : d.X;
			float sagittal = MathF.Sqrt(d.Y * d.Y + d.Z * d.Z);
			float side = MathF.Atan2(outward, sagittal);
			float flex = MathF.Atan2(d.Z, -d.Y);
			side = Math.Clamp(side, -Deg(HipInMax), Deg(HipOutMax));
			flex = Math.Clamp(flex, -Deg(HipExtendMax), Deg(HipFlexMax));
			float c = MathF.Cos(side);
			float x = MathF.Sin(side) * (left ? -1f : 1f);
			return Vector3.Normalize(new Vector3(x, -c * MathF.Cos(flex), c * MathF.Sin(flex)));
		}

		/// <summary>
		/// The upper arm's direction in the body frame: anywhere but far across the chest, far behind the
		/// back, or near straight out to the side (the elbow's hinge is the body's right across the arm:
		/// <see cref="HingeAxis"/>). Each limit turns the arm straight off its axis, so the last one holds
		/// exactly and none undoes it.
		/// </summary>
		private static Vector3 LimitShoulder(Vector3 d, bool left)
		{
			d = d.LengthSquared() > 1e-8f ? Vector3.Normalize(d) : -Vector3.UnitY;
			Vector3 outward = left ? -Vector3.UnitX : Vector3.UnitX;
			d = OffAxis(d, -outward, Deg(70f));
			d = OffAxis(d, -Vector3.UnitZ, Deg(90f - ShoulderBackMax));
			return OffAxis(d, outward, Deg(90f - ShoulderOutMax));
		}

		/// <summary>Unit <paramref name="d"/> at least <paramref name="angle"/> from unit <paramref name="axis"/>: turned straight away from it when nearer.</summary>
		private static Vector3 OffAxis(Vector3 d, Vector3 axis, float angle)
		{
			float cos = MathF.Cos(angle);
			float along = Vector3.Dot(d, axis);
			if (along <= cos)
			{
				return d;
			}

			Vector3 across = d - axis * along;
			across = across.LengthSquared() > 1e-10f ? Vector3.Normalize(across) : Vector3.Normalize(Reject(-Vector3.UnitY, axis));
			return axis * cos + across * MathF.Sin(angle);
		}

		/// <summary>Smooth, repeatable buffeting of the air past one part of the body.</summary>
		private static Vector3 Buffet(float time, int seed, float amplitude)
		{
			if (amplitude <= 0f)
			{
				return Vector3.Zero;
			}

			float p = seed * 1.618034f;
			return amplitude * new Vector3(
				MathF.Sin(10.7f * time + p) + 0.5f * MathF.Sin(18.3f * time + 2.1f * p),
				MathF.Sin(12.9f * time + 0.7f * p) + 0.5f * MathF.Sin(21.1f * time + 1.3f * p),
				MathF.Sin(9.1f * time + 1.9f * p) + 0.5f * MathF.Sin(16.7f * time + 0.4f * p)) / 1.5f;
		}

		public FultonDanglePose Pose(float time)
		{
			var joints = new Vector3[16];
			Limb legL = _limbs[0], legR = _limbs[1], armL = _limbs[2], armR = _limbs[3];
			joints[(int)FultonDangleJoint.HipLeft] = legL.Root;
			joints[(int)FultonDangleJoint.KneeLeft] = legL.Mid;
			joints[(int)FultonDangleJoint.AnkleLeft] = legL.End;
			joints[(int)FultonDangleJoint.HipRight] = legR.Root;
			joints[(int)FultonDangleJoint.KneeRight] = legR.Mid;
			joints[(int)FultonDangleJoint.AnkleRight] = legR.End;
			joints[(int)FultonDangleJoint.ShoulderLeft] = armL.Root;
			joints[(int)FultonDangleJoint.ElbowLeft] = armL.Mid;
			joints[(int)FultonDangleJoint.WristLeft] = armL.End;
			joints[(int)FultonDangleJoint.ShoulderRight] = armR.Root;
			joints[(int)FultonDangleJoint.ElbowRight] = armR.Mid;
			joints[(int)FultonDangleJoint.WristRight] = armR.End;
			joints[(int)FultonDangleJoint.Pelvis] = _ring + Vector3.Transform(_body.Pelvis, _frame);
			joints[(int)FultonDangleJoint.Chest] = _ring + Vector3.Transform(_body.Chest, _frame);
			joints[(int)FultonDangleJoint.Head] = _ring + Vector3.Transform(_body.Head, _frame);
			joints[(int)FultonDangleJoint.Eye] = _ring + Vector3.Transform(_body.Eye, _frame);
			float weight = SmoothStep((time - _plan.TautTime) / BlendInSeconds);
			return new FultonDanglePose(time, weight, _ring, _frame, joints);
		}
	}
}

/// <summary>
/// The snatch camera's aim: from the hook-up the view swings down to the player's feet and follows
/// them as the line sweeps them off the ground (FultonSequence.DriveSnatchCamera).
/// </summary>
public static class FultonSnatchView
{
	/// <summary>Seconds the view takes to swing from where the player was looking to their feet.</summary>
	public const float SwingSeconds = 0.5f;

	/// <summary>How long after lift-off the view is handed back.</summary>
	public const float HoldAfterLiftOffSeconds = 2f;

	/// <summary>Time constant of the view following the feet once on them.</summary>
	public const float FollowSeconds = 0.12f;

	/// <summary>Pitch range while it follows the feet (EFT's: positive looking down).</summary>
	public const float MinPitch = 20f;
	public const float MaxPitch = 62f;

	/// <summary>
	/// EFT look angles (yaw from +Z toward +X, pitch positive looking down, degrees) along
	/// <paramref name="direction"/>. Looking nearly straight down the yaw is <paramref name="facing"/>'s,
	/// so the view does not spin when the feet are right below the eye.
	/// </summary>
	public static Vector2 Angles(Vector3 direction, Vector3 facing)
	{
		float length = direction.Length();
		if (!(length > 1e-5f))
		{
			direction = facing;
			length = Math.Max(1e-5f, facing.Length());
		}

		Vector3 d = direction / length;
		float horizontal = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
		// Blend toward the facing's yaw as the direction turns straight down.
		float w = Math.Clamp((horizontal - 0.15f) / 0.25f, 0f, 1f);
		var h = new Vector2(d.X, d.Z);
		var f = new Vector2(facing.X, facing.Z);
		f = f.LengthSquared() > 1e-8f ? Vector2.Normalize(f) : new Vector2(0f, 1f);
		Vector2 blended = horizontal > 1e-5f ? Vector2.Normalize(h) * w + f * (1f - w) : f;
		float yaw = MathF.Atan2(blended.X, blended.Y) * (180f / MathF.PI);
		float pitch = -MathF.Asin(Math.Clamp(d.Y, -1f, 1f)) * (180f / MathF.PI);
		return new Vector2(yaw, pitch);
	}

	/// <summary>Whether the view is still the snatch camera's <paramref name="tau"/> seconds after the catch.</summary>
	public static bool IsHeld(float tau, float liftOffTime) => tau >= 0f && tau <= liftOffTime + HoldAfterLiftOffSeconds;
}
