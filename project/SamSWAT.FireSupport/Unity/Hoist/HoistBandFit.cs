using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// A belt round the body in a prop's frame (Unity axes: +X right, +Y up, +Z forward): a squared
/// ellipse (as the Fulton chest belt) centred at <see cref="CentreZ"/> on the depth axis, measured
/// over the points between <see cref="Low"/> and <see cref="High"/>.
/// </summary>
public readonly struct HoistBelt
{
	public HoistBelt(float centreZ, float halfWidth, float halfDepth, float low, float high, float shape)
	{
		CentreZ = centreZ;
		HalfWidth = halfWidth;
		HalfDepth = halfDepth;
		Low = low;
		High = high;
		Shape = shape;
	}

	public float CentreZ { get; }
	public float HalfWidth { get; }
	public float HalfDepth { get; }
	public float Low { get; }
	public float High { get; }
	public float Shape { get; }

	/// <summary>The belt's half-depth as a share of <see cref="HalfDepth"/>, <paramref name="across"/> of the way out to its side.</summary>
	public float Depth(float across)
	{
		across = Math.Clamp(across, 0f, 1f);
		float sin = MathF.Pow(across, 1f / Shape);
		float cos = MathF.Sqrt(Math.Max(0f, 1f - sin * sin));
		return MathF.Pow(cos, Shape);
	}
}

/// <summary>The scales that fit a <see cref="HoistBelt"/> round what the player wears.</summary>
public readonly struct HoistBeltFit
{
	public HoistBeltFit(float side, float front, float back, int measured)
	{
		Side = side;
		Front = front;
		Back = back;
		Measured = measured;
	}

	public static HoistBeltFit None => new(1f, 1f, 1f, 0);

	public float Side { get; }
	public float Front { get; }
	public float Back { get; }
	public int Measured { get; }

	/// <summary>A point of the authored belt where the fitted belt has it.</summary>
	public Vector3 Apply(Vector3 p, in HoistBelt belt) =>
		new(p.X * Side, p.Y, belt.CentreZ + (p.Z - belt.CentreZ) * (p.Z >= belt.CentreZ ? Front : Back));

	public override string ToString() => $"side x{Side:0.00}, front x{Front:0.00}, back x{Back:0.00} ({Measured} points)";
}

/// <summary>
/// Fits the hoist harness round what the player wears, as the Fulton harness is fitted
/// (FultonHarnessFit), but both ways: a belt authored over EFT's USEC outfit closes in over a
/// slimmer body as well as widening over a plate carrier. The waist belt and the leg loops are
/// measured from the skin and gear near them; the chest harness keeps the Fulton fit's shape rules
/// (the shoulders are not reshaped, rigid parts ride on the surface) with these scales. Pure.
/// </summary>
public static class HoistBandFit
{
	/// <summary>How far outside the skin and gear a belt or loop sits, m.</summary>
	public const float Margin = 0.012f;

	/// <summary>How much a belt or loop may close in, and grow (bulkier gear than this is not followed).</summary>
	public const float MinScale = 0.8f;
	public const float MaxWidthScale = 1.35f;
	public const float MaxDepthScale = 1.7f;
	public const float MaxLoopScale = 1.5f;

	/// <summary>At least this many points must be measured, or the authored size stands.</summary>
	public const int MinPoints = 12;

	/// <summary>The waist belt (seat frame: from the pelvis as the bind pose has it), as build_hoist_assets.py authors it.</summary>
	public static HoistBelt Waist => new(0.028f, 0.182f, 0.146f, 0.055f, 0.14f, 0.85f);

	/// <summary>The chest belt of the Fulton harness (harness frame at Spine3), as FultonHarnessFit has it.</summary>
	public static HoistBelt Chest => new(FultonHarnessFit.BeltCentre, FultonHarnessFit.BeltHalfWidth, FultonHarnessFit.BeltHalfDepth,
		FultonHarnessFit.BandLow, FultonHarnessFit.BandHigh, FultonHarnessFit.BeltShape);

	/// <summary>
	/// The belt's scales for <paramref name="points"/> (the prop's frame): wide enough for the points beside the body,
	/// then deep enough, front and back, wherever the belt runs in front of or behind a point (the Fulton fit's rule),
	/// each between <see cref="MinScale"/> and its maximum.
	/// </summary>
	public static HoistBeltFit MeasureBelt(IReadOnlyList<Vector3> points, in HoistBelt belt)
	{
		float side = 0f;
		int measured = 0;
		for (int i = 0; i < points.Count; i++)
		{
			Vector3 p = points[i];
			if (!InBand(p, belt))
			{
				continue;
			}

			measured++;
			if (MathF.Abs(p.Z - belt.CentreZ) <= 0.6f * belt.HalfDepth)
			{
				side = Math.Max(side, (MathF.Abs(p.X) + Margin) / belt.HalfWidth);
			}
		}

		if (measured < MinPoints)
		{
			return HoistBeltFit.None;
		}

		side = Math.Clamp(side, MinScale, MaxWidthScale);
		float front = 0f;
		float back = 0f;
		for (int i = 0; i < points.Count; i++)
		{
			Vector3 p = points[i];
			if (!InBand(p, belt))
			{
				continue;
			}

			float across = MathF.Abs(p.X) / (belt.HalfWidth * side);
			if (across > 0.75f)
			{
				continue;
			}

			float need = (MathF.Abs(p.Z - belt.CentreZ) + Margin) / (belt.HalfDepth * belt.Depth(across));
			if (p.Z >= belt.CentreZ)
			{
				front = Math.Max(front, need);
			}
			else
			{
				back = Math.Max(back, need);
			}
		}

		return new HoistBeltFit(side, Math.Clamp(front, MinScale, MaxDepthScale), Math.Clamp(back, MinScale, MaxDepthScale), measured);
	}

	/// <summary>
	/// The Fulton chest harness's fit for <paramref name="points"/> (its frame at Spine3), closing in over a slim body
	/// as well as widening over gear; the Fulton rules then reshape it (FultonHarnessFit.Apply, Rigid).
	/// </summary>
	public static FultonHarnessFit MeasureChest(IReadOnlyList<Vector3> points)
	{
		HoistBeltFit fit = MeasureBelt(points, Chest);
		return fit.Measured == 0 ? FultonHarnessFit.None : new FultonHarnessFit(fit.Side, fit.Front, fit.Back, fit.Measured);
	}

	/// <summary>
	/// A leg loop round the thigh as build_hoist_assets.py authors it (seat frame): its centre this far down the thigh
	/// from the hip joint, on the line from the hip joint to the knee (Thigh1 to Calf, the bind pose).
	/// </summary>
	public const float LegLoopDown = 0.12f;

	/// <summary>The thigh is measured this far either side of the loop's centre, along the thigh, m.</summary>
	public const float LoopHalfLength = 0.05f;

	/// <summary>A leg loop goes round this share of the thigh's points (a cargo pocket's corner does not blow it up).</summary>
	public const float LoopPercentile = 0.75f;

	/// <summary>
	/// That share of the thigh's points of the pants the loops are authored round (EFT's USEC CryeAC pants, the bind
	/// pose: 0.121 m left, 0.123 m right) is this far from the thigh's line: a thigh as big as that keeps the loop as
	/// authored (radius 0.124 m), a bigger or a slimmer one scales it.
	/// </summary>
	public const float LoopReferenceRadius = 0.122f;

	/// <summary>The leg loop's centre and the thigh's line through it (seat frame, the bind pose).</summary>
	public static void LoopFrame(bool left, out Vector3 centre, out Vector3 axis)
	{
		FultonBone thigh = left ? FultonBone.LThigh1 : FultonBone.RThigh1;
		FultonBone knee = left ? FultonBone.LCalf : FultonBone.RCalf;
		Vector3 hip = FultonSkeleton.BindPosition(thigh) - FultonSkeleton.BindPosition(FultonBone.Pelvis);
		axis = Vector3.Normalize(FultonSkeleton.BindPosition(knee) - FultonSkeleton.BindPosition(thigh));
		centre = hip + axis * LegLoopDown;
	}

	/// <summary>
	/// A leg loop's scale round its thigh: <paramref name="points"/> of the thigh in the seat frame as the bind pose
	/// has it (the plugin carries each point back from where the thigh is now), those within <see cref="LoopHalfLength"/>
	/// of the loop along the thigh; <see cref="LoopPercentile"/> of them against the reference pants'. 1 when too few are measured.
	/// </summary>
	public static float MeasureLoop(IReadOnlyList<Vector3> points, Vector3 centre, Vector3 axis)
	{
		var distances = new List<float>();
		for (int i = 0; i < points.Count; i++)
		{
			Vector3 d = points[i] - centre;
			if (!float.IsFinite(d.X + d.Y + d.Z))
			{
				continue;
			}

			float along = Vector3.Dot(d, axis);
			if (MathF.Abs(along) > LoopHalfLength)
			{
				continue;
			}

			float r = (d - axis * along).Length();
			if (r < 0.4f)
			{
				distances.Add(r);
			}
		}

		if (distances.Count < MinPoints)
		{
			return 1f;
		}

		distances.Sort();
		float covered = distances[Math.Min(distances.Count - 1, (int)(LoopPercentile * (distances.Count - 1)))];
		return Math.Clamp(covered / LoopReferenceRadius, MinScale, MaxLoopScale);
	}

	/// <summary>A point of a leg loop (seat frame) where the loop scaled round its thigh by <paramref name="scale"/> has it.</summary>
	public static Vector3 ApplyLoop(Vector3 p, Vector3 centre, Vector3 axis, float scale)
	{
		Vector3 d = p - centre;
		float along = Vector3.Dot(d, axis);
		return centre + axis * along + (d - axis * along) * scale;
	}

	private static bool InBand(Vector3 p, in HoistBelt belt) =>
		p.Y >= belt.Low && p.Y <= belt.High && float.IsFinite(p.X) && float.IsFinite(p.Z);
}
