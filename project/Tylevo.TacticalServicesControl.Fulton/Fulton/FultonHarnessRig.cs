using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// How the harness is opened and closed for the suit-up (<see cref="FultonDonning"/>), angles in degrees.
/// The harness is two pieces hinged at the shoulders, as a plate carrier is: the front piece (the belt
/// round the chest between the side buckles, the straps' fronts, the handles, the D-ring and the chest
/// buckle) and the back piece (the back pad, the belt round the back and the straps' backs); the back
/// piece's sides wrap round to buckles on the front piece. Worn, everything is where it is authored.
/// </summary>
public readonly struct FultonHarnessPose
{
	public FultonHarnessPose(float front, float back, float sideLeft, float sideRight)
	{
		Front = front;
		Back = back;
		SideLeft = sideLeft;
		SideRight = sideRight;
	}

	/// <summary>The front piece's turn about the shoulder line from where it is worn (+ swings its foot back under the shoulders).</summary>
	public float Front { get; }
	/// <summary>The back piece's turn about the shoulder line from where it is worn (+ swings its foot back and up, over the shoulders).</summary>
	public float Back { get; }
	/// <summary>How open each side of the back piece is: 0 wrapped round and buckled, 1 hanging from the back corner.</summary>
	public float SideLeft { get; }
	public float SideRight { get; }

	/// <summary>Buckled up, as it is worn on the line.</summary>
	public static FultonHarnessPose Worn => new(0f, 0f, 0f, 0f);

	public bool IsWorn => MathF.Abs(Front) < 1e-3f && MathF.Abs(Back) < 1e-3f && SideLeft < 1e-4f && SideRight < 1e-4f;

	public static FultonHarnessPose Lerp(in FultonHarnessPose a, in FultonHarnessPose b, float t)
	{
		t = Math.Clamp(t, 0f, 1f);
		return new FultonHarnessPose(a.Front + (b.Front - a.Front) * t, a.Back + (b.Back - a.Back) * t,
			a.SideLeft + (b.SideLeft - a.SideLeft) * t, a.SideRight + (b.SideRight - a.SideRight) * t);
	}

	public override string ToString() => $"front {Front:0} deg, back {Back:0} deg, sides {SideLeft:0.00}/{SideRight:0.00} open";
}

/// <summary>Which pieces a point of the harness rides on (<see cref="FultonHarnessRig.Skin"/>).</summary>
public readonly struct FultonHarnessSkin
{
	public FultonHarnessSkin(float back, float side, bool left, float degrees = 0f)
	{
		Back = back;
		Side = side;
		Left = left;
		Degrees = degrees;
	}

	/// <summary>0 on the front piece, 1 on the back piece; between, the strap bends over the shoulder.</summary>
	public float Back { get; }
	/// <summary>How much it goes with its side of the back piece as that opens (0 the back itself, 1 the side; between, the belt bends at the corner).</summary>
	public float Side { get; }
	/// <summary>The left side (for <see cref="Side"/>).</summary>
	public bool Left { get; }
	/// <summary>A point of a side: how far round the belt it is, as authored (degrees, <see cref="FultonHarnessRig.BeltDegrees"/>): where it is in the bend at the corner.</summary>
	public float Degrees { get; }

	public static FultonHarnessSkin FrontPiece => new(0f, 0f, false);
	public static FultonHarnessSkin BackPiece => new(1f, 0f, false);
}

/// <summary>
/// The harness's hinges set for one pose and fit (<see cref="FultonHarnessRig.Bend"/>): the shoulder line's two
/// turns and, for each side of the back piece, the belt's line through the bend at its corner, worked out once so
/// every point of the harness is posed with a few multiplications (<see cref="FultonHarnessRig.Deform(in FultonHarnessSkin, Vector3, FultonHarnessBend, out Quaternion)"/>).
/// </summary>
public sealed class FultonHarnessBend
{
	/// <summary>The belt's line through the bend is followed in steps of a degree.</summary>
	internal const int Steps = (int)FultonHarnessRig.CornerBendDegrees;

	internal FultonHarnessPose Pose = FultonHarnessPose.Worn;
	internal FultonHarnessFit Fit = FultonHarnessFit.None;
	internal Vector3 Shoulder;
	internal readonly Side Left = new(true);
	internal readonly Side Right = new(false);

	public FultonHarnessPose PoseOf => Pose;

	internal sealed class Side
	{
		public Side(bool left)
		{
			IsLeft = left;
		}

		public readonly bool IsLeft;
		/// <summary>How open, the axis and angle (radians) it opens about and by in full, and the turn it is open by past the bend.</summary>
		public float Open;
		public Vector3 Axis = Vector3.UnitX;
		public float Angle;
		public Quaternion Full = Quaternion.Identity;
		/// <summary>The fitted belt's line from the corner a degree at a time toward the side's end, as worn, and where the bend has it.</summary>
		public readonly Vector3[] Rest = new Vector3[Steps + 1];
		public readonly Vector3[] Bent = new Vector3[Steps + 1];
	}
}

/// <summary>
/// The harness's hinges for the suit-up (round 11). The belt opens at a buckle on each side
/// (<see cref="SideBuckleDegrees"/>, build_fulton_assets.py's HARNESS_SIDE_BUCKLE): the front piece and
/// the back piece turn about the shoulder line through the straps' tops, the straps bending over it; each
/// side of the back piece swings from its corner, where the belt leaves the back pad, from hanging open to
/// wrapped round its buckle, the belt bending round the corner as webbing does (its line keeps its length
/// through the bend, the bend spread over <see cref="CornerBendDegrees"/> of it, the webbing's breadth twisting over
/// <see cref="CornerTwistDegrees"/>). Harness frame (Unity axes,
/// origin at Spine3 as the bind pose has it: +X right, +Y up, +Z forward); the hinges go with the fit over the
/// gear (<see cref="FultonHarnessFit"/>). Pure: the plugin (FultonHarnessProp), the tests and the preview
/// (plan-export) use the same code.
/// </summary>
public static class FultonHarnessRig
{
	/// <summary>The side buckles, this far round from the front centre (each side).</summary>
	public const float SideBuckleDegrees = 45f;

	/// <summary>The shoulder line the pieces hinge on: through the tops of the straps (the axis is +X).</summary>
	public static readonly Vector3 ShoulderPoint = new(0f, 0.234f, 0.06f);

	/// <summary>The straps' tops, where the hands take the harness to put it on.</summary>
	public static Vector3 StrapTop(bool left) => new(left ? -0.17f : 0.17f, 0.234f, 0.06f);

	/// <summary>Where the back pad leaves the belt, round from the front centre, degrees: the sides hinge there.</summary>
	public const float CornerDegrees = 157f;

	/// <summary>The bend at the corner, degrees of the belt's run, and over the shoulder, metres of the strap's depth.</summary>
	public const float CornerBendDegrees = 20f;
	/// <summary>The webbing's breadth turns with its side over this much of the belt from the corner (more gently than its line bends: it twists, it does not shear).</summary>
	public const float CornerTwistDegrees = 60f;
	private const float ShoulderBendFrom = 0.105f;
	private const float ShoulderBendTo = 0.015f;

	/// <summary>A side hangs open this way from its corner, before it is wrapped round: out to its side and down, beside the hip (+X out, -Y down).</summary>
	private static readonly Vector3 HangDirection = Vector3.Normalize(new Vector3(0.75f, -1f, 0.05f));

	/// <summary>The belt's middle line at <paramref name="degrees"/> round the chest (0 the front centre, +90 the right side), harness frame.</summary>
	public static Vector3 BeltPoint(float degrees)
	{
		float a = degrees * (MathF.PI / 180f);
		float s = MathF.Sin(a);
		float c = MathF.Cos(a);
		return new Vector3(
			FultonHarnessFit.BeltHalfWidth * WithSign(MathF.Pow(MathF.Abs(s), FultonHarnessFit.BeltShape), s),
			-0.012f * c,
			FultonHarnessFit.BeltCentre + FultonHarnessFit.BeltHalfDepth * WithSign(MathF.Pow(MathF.Abs(c), FultonHarnessFit.BeltShape), c));
	}

	/// <summary>How far round the belt a point is, degrees (0 the front centre, + the right side, to +/-180 at the back).</summary>
	public static float BeltDegrees(Vector3 p)
	{
		float x = p.X / FultonHarnessFit.BeltHalfWidth;
		float z = (p.Z - FultonHarnessFit.BeltCentre) / FultonHarnessFit.BeltHalfDepth;
		float s = WithSign(MathF.Pow(MathF.Abs(x), 1f / FultonHarnessFit.BeltShape), x);
		float c = WithSign(MathF.Pow(MathF.Abs(z), 1f / FultonHarnessFit.BeltShape), z);
		return MathF.Atan2(s, c) * (180f / MathF.PI);
	}

	/// <summary>The corner a side hinges on, harness frame (authored).</summary>
	public static Vector3 Corner(bool left) => BeltPoint(left ? -CornerDegrees : CornerDegrees);

	/// <summary>The tongue at the end of a side, where it clicks into its buckle when wrapped round (authored).</summary>
	public static Vector3 SideEnd(bool left) => BeltPoint(left ? -SideBuckleDegrees : SideBuckleDegrees);

	/// <summary>What the tongue at the end of a side rides on (the hands take it there to buckle it).</summary>
	public static FultonHarnessSkin SideEndSkin(bool left) => new(1f, 1f, left, left ? -SideBuckleDegrees : SideBuckleDegrees);

	/// <summary>Which pieces a point of the authored harness rides on, by its part (the payload's names) and place.</summary>
	public static FultonHarnessSkin Skin(string part, Vector3 p)
	{
		switch (part)
		{
			case "BackPad":
				return FultonHarnessSkin.BackPiece;
			case "StrapLeft":
			case "StrapRight":
				// Over the shoulder the strap bends from the front piece's to the back piece's turn.
				return new FultonHarnessSkin(Smooth((ShoulderBendFrom - p.Z) / (ShoulderBendFrom - ShoulderBendTo)), 0f, p.X < 0f);
			case "BeltBack":
			{
				// The sides swing from their corners, the belt bending there; the back between the corners stays.
				float degrees = BeltDegrees(p);
				float round = MathF.Abs(degrees);
				return new FultonHarnessSkin(1f, Smooth((CornerDegrees - round) / CornerTwistDegrees), p.X < 0f, degrees);
			}
			default:
				// The belt round the chest, the chest buckle, the handles, the D-ring: the front piece.
				return FultonHarnessSkin.FrontPiece;
		}
	}

	/// <summary>The turn that opens a side fully: from its run when wrapped round to hanging from its corner.</summary>
	public static Quaternion SideOpen(bool left)
	{
		Vector3 corner = Corner(left);
		Vector3 run = Vector3.Normalize(SideEnd(left) - corner);
		Vector3 hang = left ? new Vector3(-HangDirection.X, HangDirection.Y, HangDirection.Z) : HangDirection;
		return FultonDangle.FromTo(run, hang);
	}

	/// <summary>The turn about the shoulder line by <paramref name="degrees"/> (+ swings what hangs below it backward).</summary>
	public static Quaternion ShoulderTurn(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * (MathF.PI / 180f));

	/// <summary>
	/// The hinges set for <paramref name="pose"/> on the harness fitted by <paramref name="fit"/>, into
	/// <paramref name="into"/> when given (no allocation): pose every point of the harness with it.
	/// </summary>
	public static FultonHarnessBend Bend(in FultonHarnessPose pose, in FultonHarnessFit fit, FultonHarnessBend? into = null)
	{
		FultonHarnessBend bend = into ?? new FultonHarnessBend();
		bend.Pose = pose;
		bend.Fit = fit;
		bend.Shoulder = fit.Apply(ShoulderPoint);
		SetSide(bend.Left, pose.SideLeft, fit);
		SetSide(bend.Right, pose.SideRight, fit);
		return bend;
	}

	/// <summary>
	/// A side's bend: from the corner the belt's line turns a little more at each degree toward the side (the share
	/// of the side's opening the bend has reached there), each step of it carried on from where the last ended, so
	/// the line keeps its length through the bend; past the bend the side is turned whole.
	/// </summary>
	private static void SetSide(FultonHarnessBend.Side side, float open, in FultonHarnessFit fit)
	{
		side.Open = Math.Clamp(open, 0f, 1f);
		Opening(side.IsLeft, out Vector3 axis, out float angle);
		side.Axis = axis;
		side.Angle = angle;
		float sign = side.IsLeft ? -1f : 1f;
		for (int k = 0; k <= FultonHarnessBend.Steps; k++)
		{
			side.Rest[k] = fit.Apply(BeltPoint(sign * (CornerDegrees - k)));
		}

		side.Bent[0] = side.Rest[0];
		for (int k = 1; k <= FultonHarnessBend.Steps; k++)
		{
			Quaternion turn = Quaternion.CreateFromAxisAngle(axis, side.Open * angle * Share(CornerDegrees - (k - 0.5f)));
			side.Bent[k] = side.Bent[k - 1] + Vector3.Transform(side.Rest[k] - side.Rest[k - 1], turn);
		}

		side.Full = Quaternion.CreateFromAxisAngle(axis, side.Open * angle);
	}

	/// <summary>The axis and angle (radians) a side turns about to open fully (<see cref="SideOpen"/>).</summary>
	private static void Opening(bool left, out Vector3 axis, out float angle)
	{
		Quaternion q = SideOpen(left);
		float w = Math.Clamp(q.W, -1f, 1f);
		angle = 2f * MathF.Acos(w);
		float s = MathF.Sqrt(Math.Max(0f, 1f - w * w));
		axis = s > 1e-6f ? new Vector3(q.X, q.Y, q.Z) / s : Vector3.UnitX;
	}

	/// <summary>How much of its side's opening the belt has turned by at <paramref name="round"/> degrees round (0 at the corner and behind it, 1 past the bend).</summary>
	private static float Share(float round) => Smooth((CornerDegrees - round) / CornerBendDegrees);

	/// <summary>How much of its side's opening the webbing's breadth has turned by at <paramref name="round"/> degrees round.</summary>
	private static float TwistShare(float round) => Smooth((CornerDegrees - round) / CornerTwistDegrees);

	/// <summary>
	/// Where a point of the (fitted) harness goes for the bend's pose: <paramref name="p"/> is the point as worn,
	/// <paramref name="skin"/> what it rides on; the hinges are moved by the fit as the harness is. Harness frame.
	/// <paramref name="turn"/> is the point's own turn (for its normal, or a part's rotation).
	/// </summary>
	public static Vector3 Deform(in FultonHarnessSkin skin, Vector3 p, FultonHarnessBend bend, out Quaternion turn)
	{
		turn = Quaternion.Identity;
		FultonHarnessPose pose = bend.Pose;
		if (skin.Side > 0f)
		{
			FultonHarnessBend.Side side = skin.Left ? bend.Left : bend.Right;
			float round = MathF.Abs(skin.Degrees);
			float from = CornerDegrees - round;
			if (side.Open > 0f && from > 0f)
			{
				int last = FultonHarnessBend.Steps;
				if (from >= CornerTwistDegrees)
				{
					// Past the bend and the twist: the side turned whole, from where the bend leaves it.
					p = side.Bent[last] + Vector3.Transform(p - side.Rest[last], side.Full);
					turn = side.Full;
				}
				else
				{
					// The belt's line where the bend has it at the point's own place on it ...
					float sign = side.IsLeft ? -1f : 1f;
					Vector3 line = bend.Fit.Apply(BeltPoint(sign * round));
					Vector3 centre;
					if (from >= CornerBendDegrees)
					{
						centre = side.Bent[last] + Vector3.Transform(line - side.Rest[last], side.Full);
					}
					else
					{
						// (carried on from the last whole degree of the bend)
						int k = Math.Min(last - 1, (int)MathF.Floor(from));
						Quaternion half = Quaternion.CreateFromAxisAngle(side.Axis, side.Open * side.Angle * Share(CornerDegrees - 0.5f * (k + from)));
						centre = side.Bent[k] + Vector3.Transform(line - side.Rest[k], half);
					}

					// ... and the webbing's breadth round it, turned more gently (it twists over a longer run than the line bends).
					Quaternion own = Quaternion.CreateFromAxisAngle(side.Axis, side.Open * side.Angle * TwistShare(round));
					p = centre + Vector3.Transform(p - line, own);
					turn = own;
				}
			}
		}

		float degrees = pose.Front + (pose.Back - pose.Front) * Math.Clamp(skin.Back, 0f, 1f);
		if (MathF.Abs(degrees) > 1e-4f)
		{
			Quaternion over = ShoulderTurn(degrees);
			p = bend.Shoulder + Vector3.Transform(p - bend.Shoulder, over);
			turn = Quaternion.Normalize(over * turn);
		}

		return p;
	}

	/// <summary>
	/// Where a point of the (fitted) harness goes for <paramref name="pose"/> (<see cref="Bend"/> and
	/// <see cref="Deform(in FultonHarnessSkin, Vector3, FultonHarnessBend, out Quaternion)"/> in one, for a few points).
	/// </summary>
	public static Vector3 Deform(in FultonHarnessSkin skin, Vector3 p, in FultonHarnessPose pose, in FultonHarnessFit fit, out Quaternion turn)
	{
		if (skin.Side > 0f && (skin.Left ? pose.SideLeft : pose.SideRight) > 0f)
		{
			return Deform(skin, p, Bend(pose, fit, s_scratch ??= new FultonHarnessBend()), out turn);
		}

		// No side open under the point: only the shoulder line's turn.
		turn = Quaternion.Identity;
		float degrees = pose.Front + (pose.Back - pose.Front) * Math.Clamp(skin.Back, 0f, 1f);
		if (MathF.Abs(degrees) > 1e-4f)
		{
			Vector3 shoulder = fit.Apply(ShoulderPoint);
			Quaternion over = ShoulderTurn(degrees);
			p = shoulder + Vector3.Transform(p - shoulder, over);
			turn = over;
		}

		return p;
	}

	/// <summary><see cref="Deform(in FultonHarnessSkin, Vector3, in FultonHarnessPose, in FultonHarnessFit, out Quaternion)"/> without the turn.</summary>
	public static Vector3 Deform(in FultonHarnessSkin skin, Vector3 p, in FultonHarnessPose pose, in FultonHarnessFit fit) =>
		Deform(skin, p, pose, fit, out _);

	[ThreadStatic] private static FultonHarnessBend? s_scratch;

	/// <summary><paramref name="magnitude"/> with the sign of <paramref name="sign"/> (MathF.CopySign is not in netstandard2.1).</summary>
	private static float WithSign(float magnitude, float sign) => sign < 0f ? -MathF.Abs(magnitude) : MathF.Abs(magnitude);

	private static float Smooth(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}
}
