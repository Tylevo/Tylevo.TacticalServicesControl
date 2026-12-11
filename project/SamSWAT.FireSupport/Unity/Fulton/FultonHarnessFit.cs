using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Fits the chest harness over what the player wears: the harness is authored over a shirt
/// (build_fulton_assets.py, HARNESS_BELT), and a plate carrier or a rig is thicker, so its belt,
/// straps, ring and handles would sit inside the gear (with the hands gripping handles no one can
/// see). The torso and its gear are measured once at the brace, in the harness's frame (Unity
/// axes, origin at Spine3 as the bind pose has it: +X right, +Y up, +Z forward), and the harness is
/// widened and deepened just enough to go round them, front and back separately. Pure. Taken from
/// the Fulton work for the hoist harness, whose chest harness is the Fulton one: in TSC the hoist
/// harness measures the skinned meshes (HoistHarnessProp.Fit, through HoistBandFit.MeasureChest,
/// which also lets it close in over a slim body) and reshapes the harness with these rules.
/// </summary>
public readonly struct FultonHarnessFit
{
	/// <summary>The authored belt: its centre in front of Spine3, its half-width and half-depth, m.</summary>
	public const float BeltCentre = 0.02f;
	public const float BeltHalfWidth = 0.215f;
	public const float BeltHalfDepth = 0.20f;
	/// <summary>The belt's superellipse exponent (build_fulton_assets.py, belt_ring).</summary>
	public const float BeltShape = 0.8f;
	/// <summary>How far outside the gear the harness sits, m.</summary>
	public const float Margin = 0.012f;
	/// <summary>The chest band measured: from below the belt to the ring and handles, m above Spine3.</summary>
	public const float BandLow = -0.06f;
	public const float BandHigh = 0.20f;
	/// <summary>The most the harness is deepened or widened (bulkier gear than this is not followed).</summary>
	public const float MaxDepthScale = 1.7f;
	public const float MaxWidthScale = 1.35f;
	/// <summary>
	/// Above this the straps run up to and over the shoulders, which are neither widened (they would
	/// slide off) nor pushed forward (gear is thin there: the straps lie on it).
	/// </summary>
	public const float ShoulderFrom = 0.14f;
	public const float ShoulderTo = 0.24f;

	public FultonHarnessFit(float side, float front, float back, int measured)
	{
		Side = side;
		Front = front;
		Back = back;
		Measured = measured;
	}

	/// <summary>The fit of the authored harness: nothing measured, nothing changed.</summary>
	public static FultonHarnessFit None => new(1f, 1f, 1f, 0);

	public float Side { get; }
	public float Front { get; }
	public float Back { get; }
	/// <summary>How many points of the torso and its gear were in the chest band.</summary>
	public int Measured { get; }

	public bool IsIdentity => MathF.Abs(Side - 1f) < 1e-4f && MathF.Abs(Front - 1f) < 1e-4f && MathF.Abs(Back - 1f) < 1e-4f;

	/// <summary>A point of the authored harness, where the fitted harness has it (harness frame).</summary>
	public Vector3 Apply(Vector3 p)
	{
		float shoulders = Smooth((p.Y - ShoulderFrom) / (ShoulderTo - ShoulderFrom));
		float side = Side + (1f - Side) * shoulders;
		float depth = p.Z >= BeltCentre ? Front : Back;
		depth += (1f - depth) * shoulders;
		return new Vector3(p.X * side, p.Y, BeltCentre + (p.Z - BeltCentre) * depth);
	}

	/// <summary>
	/// How a rigid part fastened to the reshaped harness at <paramref name="on"/> (a point of its surface,
	/// harness frame: where the D-ring lies on its strap, where a handle is sewn on) moves with the fit: it
	/// goes where that point goes (<paramref name="to"/>) and turns as the surface turns there
	/// (<paramref name="turn"/>), so it lies on the fitted strap as it lay on the authored one. Moving a part
	/// by its own origin instead floated the handles, which stand out from their straps, up to 1.7 cm off
	/// them, and left the carabiner's seat 1.9 cm in front of the D-ring, which sits where the straps bend
	/// back toward the shoulders.
	/// </summary>
	public void Follow(Vector3 on, out Vector3 to, out Quaternion turn)
	{
		const float h = 0.004f;
		to = Apply(on);
		Vector3 up = Apply(on + new Vector3(0f, h, 0f)) - Apply(on - new Vector3(0f, h, 0f));
		Vector3 across = Apply(on + new Vector3(h, 0f, 0f)) - Apply(on - new Vector3(h, 0f, 0f));
		up = Vector3.Normalize(up);
		Vector3 normal = Vector3.Normalize(Vector3.Cross(across, up));
		Vector3 right = Vector3.Cross(up, normal);
		// The rotation taking +X, +Y and +Z to the surface's across, up and out there.
		var basis = new Matrix4x4(
			right.X, right.Y, right.Z, 0f,
			up.X, up.Y, up.Z, 0f,
			normal.X, normal.Y, normal.Z, 0f,
			0f, 0f, 0f, 1f);
		turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis));
	}

	/// <summary>
	/// The motion of a rigid part whose origin is <paramref name="origin"/> (harness frame) on the fitted
	/// harness: fastened where the authored surface (<paramref name="vertices"/>, <paramref name="triangles"/>:
	/// the belt, back pad and straps) is nearest it, it follows that point (<see cref="Follow"/>). A point of
	/// the part, or of what hangs on it, goes to <see cref="Carry"/>. The plugin (HoistHarnessProp in TSC)
	/// and the tests use this one rule.
	/// </summary>
	public void Rigid(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, Vector3 origin,
		out Vector3 on, out Vector3 to, out Quaternion turn)
	{
		if (!NearestOnSurface(vertices, triangles, origin, out on))
		{
			on = origin;
		}

		Follow(on, out to, out turn);
	}

	/// <summary>Where <paramref name="point"/> of a rigid part goes with its motion (<see cref="Rigid"/>).</summary>
	public static Vector3 Carry(Vector3 point, Vector3 on, Vector3 to, Quaternion turn) => to + Vector3.Transform(point - on, turn);

	/// <summary>
	/// The point of a surface (<paramref name="vertices"/>, <paramref name="triangles"/> three indices each)
	/// nearest <paramref name="point"/>: where a rigid part is fastened to the harness it rides on.
	/// False when there is no triangle.
	/// </summary>
	public static bool NearestOnSurface(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, Vector3 point, out Vector3 nearest)
	{
		nearest = point;
		float best = float.PositiveInfinity;
		for (int t = 0; t + 2 < triangles.Count; t += 3)
		{
			int ia = triangles[t];
			int ib = triangles[t + 1];
			int ic = triangles[t + 2];
			if ((uint)ia >= (uint)vertices.Count || (uint)ib >= (uint)vertices.Count || (uint)ic >= (uint)vertices.Count)
			{
				continue;
			}

			Vector3 q = ClosestOnTriangle(point, vertices[ia], vertices[ib], vertices[ic]);
			float d = Vector3.DistanceSquared(q, point);
			if (d < best)
			{
				best = d;
				nearest = q;
			}
		}

		return !float.IsPositiveInfinity(best);
	}

	/// <summary>The point of triangle abc nearest p (Ericson, Real-Time Collision Detection, 5.1.5).</summary>
	public static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
	{
		Vector3 ab = b - a;
		Vector3 ac = c - a;
		Vector3 ap = p - a;
		float d1 = Vector3.Dot(ab, ap);
		float d2 = Vector3.Dot(ac, ap);
		if (d1 <= 0f && d2 <= 0f)
		{
			return a;
		}

		Vector3 bp = p - b;
		float d3 = Vector3.Dot(ab, bp);
		float d4 = Vector3.Dot(ac, bp);
		if (d3 >= 0f && d4 <= d3)
		{
			return b;
		}

		float vc = d1 * d4 - d3 * d2;
		if (vc <= 0f && d1 >= 0f && d3 <= 0f)
		{
			return a + ab * (d1 / (d1 - d3));
		}

		Vector3 cp = p - c;
		float d5 = Vector3.Dot(ab, cp);
		float d6 = Vector3.Dot(ac, cp);
		if (d6 >= 0f && d5 <= d6)
		{
			return c;
		}

		float vb = d5 * d2 - d1 * d6;
		if (vb <= 0f && d2 >= 0f && d6 <= 0f)
		{
			return a + ac * (d2 / (d2 - d6));
		}

		float va = d3 * d6 - d5 * d4;
		if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
		{
			return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
		}

		float denom = va + vb + vc;
		if (!(MathF.Abs(denom) > 1e-20f))
		{
			// A degenerate triangle: its nearest corner.
			float da = Vector3.DistanceSquared(p, a);
			float db = Vector3.DistanceSquared(p, b);
			float dc = Vector3.DistanceSquared(p, c);
			return da <= db && da <= dc ? a : db <= dc ? b : c;
		}

		float v = vb / denom;
		float w = vc / denom;
		return a + ab * v + ac * w;
	}

	/// <summary>The fit for the torso and its gear, <paramref name="points"/> in the harness frame.</summary>
	public static FultonHarnessFit Measure(IReadOnlyList<Vector3> points)
	{
		float side = 1f;
		int measured = 0;
		// Wide enough first: points level with the belt's centre, beside the chest.
		for (int i = 0; i < points.Count; i++)
		{
			Vector3 p = points[i];
			if (!InBand(p))
			{
				continue;
			}

			measured++;
			if (MathF.Abs(p.Z - BeltCentre) <= 0.6f * BeltHalfDepth)
			{
				side = Math.Max(side, (MathF.Abs(p.X) + Margin) / BeltHalfWidth);
			}
		}

		side = Math.Min(side, MaxWidthScale);
		float front = 1f;
		float back = 1f;
		for (int i = 0; i < points.Count; i++)
		{
			Vector3 p = points[i];
			if (!InBand(p))
			{
				continue;
			}

			// Then deep enough, front and back, wherever the belt runs in front of or behind a point.
			float across = MathF.Abs(p.X) / (BeltHalfWidth * side);
			if (across > 0.75f)
			{
				continue;
			}

			float reach = BeltHalfDepth * Depth(across);
			float need = (MathF.Abs(p.Z - BeltCentre) + Margin) / reach;
			if (p.Z >= BeltCentre)
			{
				front = Math.Max(front, need);
			}
			else
			{
				back = Math.Max(back, need);
			}
		}

		return new FultonHarnessFit(side, Math.Min(front, MaxDepthScale), Math.Min(back, MaxDepthScale), measured);
	}

	/// <summary>How deep the belt is at <paramref name="across"/> (0 the middle, 1 the side) of its half-width, a fraction of its half-depth.</summary>
	public static float Depth(float across)
	{
		across = Math.Clamp(across, 0f, 1f);
		float sin = MathF.Pow(across, 1f / BeltShape);
		float cos = MathF.Sqrt(Math.Max(0f, 1f - sin * sin));
		return MathF.Pow(cos, BeltShape);
	}

	public override string ToString() =>
		$"side x{Side:0.00}, front x{Front:0.00}, back x{Back:0.00} ({Measured} points)";

	private static bool InBand(Vector3 p) => p.Y >= BandLow && p.Y <= BandHigh && float.IsFinite(p.X) && float.IsFinite(p.Z);

	private static float Smooth(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}
}
