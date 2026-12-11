using System;
using System.Collections.Generic;

// The regression tests compile this file with null checks on; the plugin does not.
#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>Where the arm tablet goes on the left forearm bone, and its straps shaped to that arm.</summary>
internal sealed class UplinkArmPlacement
{
	/// <summary>The tablet object's local place under "Base HumanLForearm1" (metres).</summary>
	public float PositionX;
	public float PositionY;
	public float PositionZ;

	/// <summary>The tablet object's local turn under the bone (a Unity quaternion x, y, z, w).</summary>
	public float TurnX;
	public float TurnY;
	public float TurnZ;
	public float TurnW;

	public float Scale;
	public float TiltDegrees;
	public float LiftMetres;

	/// <summary>The strap vertices after the fit, in the tablet object's own space (as the strap file's).</summary>
	public float[] StrapPositions = Array.Empty<float>();

	public bool ArmFound;
	public int StrapsShaped;
	public string Notes = string.Empty;
}

/// <summary>
/// Puts the strapped tablet on the first-person left forearm (bone "Base HumanLForearm1": x along the forearm,
/// the hand toward -x; y the back of the forearm; z across it). The device lies on the arm: it follows the slope of
/// the arm's top and sits a few millimetres over it. Each strap closes round the arm's outline (its convex hull, as
/// a strap bridges hollows) with a small gap, and stays fixed where it goes into the device.
/// The arm is given as points in the bone's space: the arm mesh in its bind pose. No Unity types (regression tests).
/// </summary>
internal static class UplinkArmFit
{
	public const float DefaultScale = 1.4f;
	public const float DefaultHandEndX = -0.222f;
	public const float Clearance = 0.003f;
	public const float Pad = 0.004f;
	public const float MaxTiltDegrees = 12f;
	public const float NoArmBaseY = 0.05f;
	public const int Bins = 120;
	private const float HookBand = 0.004f;
	private const float HookBlend = 0.015f;
	private const float MinShift = -0.03f;
	private const float MaxShift = 0.06f;

	/// <summary>Tablet axes to forearm axes: X to -x, Y to -z, Z to -y (the glass faces +y). A half turn about (0, 1, -1).</summary>
	public const float BaseTurnX = 0f;
	public const float BaseTurnY = 0.70710678f;
	public const float BaseTurnZ = -0.70710678f;
	public const float BaseTurnW = 0f;

	public static UplinkArmPlacement Fit(
		UplinkTabletData device,
		UplinkStrapData straps,
		float[]? armPoints,
		float scale = DefaultScale,
		float handEndX = DefaultHandEndX)
	{
		if (device == null || straps == null)
		{
			throw new ArgumentNullException(device == null ? nameof(device) : nameof(straps));
		}

		if (!(scale >= 0.5f && scale <= 3f) || float.IsNaN(handEndX) || handEndX < -0.5f || handEndX > 0f)
		{
			throw new ArgumentOutOfRangeException(nameof(scale), "the arm tablet's size or place is out of range");
		}

		var notes = new List<string>();
		float s = scale;
		// Before the fit: the hand end of the device at handEndX, its middle on the bone's axis (z = 0).
		float t0x = handEndX + s * device.BoundsMax[0];
		float t0z = s * (device.BoundsMin[1] + device.BoundsMax[1]) * 0.5f;
		float t0y = NoArmBaseY + s * device.BoundsMax[2];
		float x0 = -s * device.BoundsMax[0] + t0x;
		float x1 = -s * device.BoundsMin[0] + t0x;
		float zMin = -s * device.BoundsMax[1] + t0z;
		float zMax = -s * device.BoundsMin[1] + t0z;
		float zc = (zMin + zMax) * 0.5f;
		float half = (zMax - zMin) * 0.5f * 0.8f;
		float baseY = -s * device.BoundsMax[2] + t0y;
		float xm = (x0 + x1) * 0.5f;

		// The arm under the device.
		List<(float X, float Y)> under = new();
		int armCount = armPoints == null ? 0 : armPoints.Length / 3;
		for (int i = 0; i < armCount; i++)
		{
			float x = armPoints![i * 3];
			float y = armPoints[i * 3 + 1];
			float z = armPoints[i * 3 + 2];
			if (x >= x0 && x <= x1 && Math.Abs(z - zc) < half && IsFinite(x) && IsFinite(y) && IsFinite(z))
			{
				under.Add((x, y));
			}
		}

		float tilt = 0f;
		float lift = 0f;
		bool armFound = under.Count >= 30;
		if (armFound)
		{
			// The arm's top line (the 95th height in 1 cm steps) and the device turned to it.
			List<double> xs = new();
			List<double> tops = new();
			List<(float Mid, float High)> highs = new();
			for (float a = x0; a < x1; a += 0.01f)
			{
				float b = Math.Min(a + 0.01f, x1);
				List<float> ys = new();
				foreach ((float X, float Y) p in under)
				{
					if (p.X >= a && p.X < b)
					{
						ys.Add(p.Y);
					}
				}

				if (ys.Count < 3)
				{
					continue;
				}

				xs.Add((a + b) * 0.5);
				tops.Add(Percentile(ys, 95));
				highs.Add(((a + b) * 0.5f, Percentile(ys, 99)));
			}

			double slope = xs.Count >= 3 ? LineSlope(xs, tops) : 0.0;
			double maxSlope = Math.Tan(MaxTiltDegrees * Math.PI / 180.0);
			slope = Math.Max(-maxSlope, Math.Min(maxSlope, slope));
			tilt = (float)Math.Atan(slope);
			// Then up or down until the base is Pad over the arm everywhere under it.
			float minGap = float.MaxValue;
			foreach ((float mid, float high) in highs)
			{
				float line = baseY + (mid - xm) * (float)Math.Tan(tilt);
				minGap = Math.Min(minGap, line - high);
			}

			if (minGap == float.MaxValue)
			{
				List<float> all = new();
				foreach ((float X, float Y) p in under)
				{
					all.Add(p.Y);
				}

				minGap = baseY - Percentile(all, 99);
			}

			lift = Pad - minGap;
		}
		else
		{
			notes.Add($"only {under.Count} arm points under the device: no tilt, no strap shaping");
		}

		float cos = (float)Math.Cos(tilt);
		float sin = (float)Math.Sin(tilt);
		var pivot = new Vec(xm, baseY, zc);
		var placement = new UplinkArmPlacement
		{
			Scale = s,
			TiltDegrees = (float)(tilt * 180.0 / Math.PI),
			LiftMetres = lift,
			ArmFound = armFound
		};

		// The object's place: T0 turned about the pivot, then lifted.
		Vec origin = TurnZ(new Vec(t0x, t0y, t0z) - pivot, cos, sin) + pivot + new Vec(0f, lift, 0f);
		placement.PositionX = origin.X;
		placement.PositionY = origin.Y;
		placement.PositionZ = origin.Z;
		// The object's turn: the tilt about z after the base turn.
		float hz = tilt * 0.5f;
		Multiply(0f, 0f, (float)Math.Sin(hz), (float)Math.Cos(hz), BaseTurnX, BaseTurnY, BaseTurnZ, BaseTurnW,
			out placement.TurnX, out placement.TurnY, out placement.TurnZ, out placement.TurnW);

		// The straps into the forearm's space, with the same transform.
		int n = straps.VertexCount;
		var world = new Vec[n];
		for (int i = 0; i < n; i++)
		{
			var p = new Vec(straps.Positions[i * 3], straps.Positions[i * 3 + 1], straps.Positions[i * 3 + 2]);
			Vec f = new Vec(-p.X, -p.Z, -p.Y) * s + new Vec(t0x, t0y, t0z);
			world[i] = TurnZ(f - pivot, cos, sin) + pivot + new Vec(0f, lift, 0f);
		}

		float tan = (float)Math.Tan(tilt);
		float BaseLine(float x) => baseY + lift + (x - xm) * tan;

		if (armFound)
		{
			// Two straps: split where the x gap between strap vertices is widest.
			float[] sortedX = new float[n];
			for (int i = 0; i < n; i++)
			{
				sortedX[i] = world[i].X;
			}

			Array.Sort(sortedX);
			float split = sortedX[0];
			float widest = -1f;
			for (int i = 1; i < n; i++)
			{
				float d = sortedX[i] - sortedX[i - 1];
				if (d > widest)
				{
					widest = d;
					split = (sortedX[i] + sortedX[i - 1]) * 0.5f;
				}
			}

			for (int band = 0; band < 2; band++)
			{
				if (ShapeBand(world, band == 0 ? (Func<Vec, bool>)(v => v.X < split) : v => v.X >= split,
					    armPoints!, armCount, zMin, zMax, BaseLine, notes, band))
				{
					placement.StrapsShaped++;
				}
			}
		}

		// Back into the tablet object's own space.
		placement.StrapPositions = new float[n * 3];
		for (int i = 0; i < n; i++)
		{
			Vec f = TurnZ(world[i] - new Vec(0f, lift, 0f) - pivot, cos, -sin) + pivot - new Vec(t0x, t0y, t0z);
			// Inverse of (X, Y, Z) -> (-X, -Z, -Y): x = -fx, y = -fz, z = -fy.
			placement.StrapPositions[i * 3] = -f.X / s;
			placement.StrapPositions[i * 3 + 1] = -f.Z / s;
			placement.StrapPositions[i * 3 + 2] = -f.Y / s;
		}

		placement.Notes = string.Join("; ", notes);
		return placement;
	}

	private static bool ShapeBand(
		Vec[] world,
		Func<Vec, bool> inBand,
		float[] armPoints,
		int armCount,
		float zMin,
		float zMax,
		Func<float, float> baseLine,
		List<string> notes,
		int band)
	{
		List<int> members = new();
		float xa = float.MaxValue;
		float xb = float.MinValue;
		for (int i = 0; i < world.Length; i++)
		{
			if (!inBand(world[i]))
			{
				continue;
			}

			members.Add(i);
			xa = Math.Min(xa, world[i].X);
			xb = Math.Max(xb, world[i].X);
		}

		if (members.Count == 0)
		{
			notes.Add($"strap {band}: no vertices");
			return false;
		}

		float baseMid = baseLine((xa + xb) * 0.5f);
		// The arm's cross-section here, closed at the top by the device's base (the strap's two ends meet there).
		List<(float Y, float Z)> section = new() { (baseMid, zMin), (baseMid, zMax) };
		for (int i = 0; i < armCount; i++)
		{
			float x = armPoints[i * 3];
			float y = armPoints[i * 3 + 1];
			if (x >= xa && x <= xb && y < baseMid && IsFinite(y) && IsFinite(armPoints[i * 3 + 2]))
			{
				section.Add((y, armPoints[i * 3 + 2]));
			}
		}

		List<(float Y, float Z)> hull = Hull(section);
		if (hull.Count < 3 || section.Count < 12)
		{
			notes.Add($"strap {band}: too little arm under it ({section.Count - 2} points)");
			return false;
		}

		float cy = 0f;
		float cz = 0f;
		foreach ((float Y, float Z) p in hull)
		{
			cy += p.Y;
			cz += p.Z;
		}

		cy /= hull.Count;
		cz /= hull.Count;
		float[] target = HullRadius(hull, cy, cz);
		for (int i = 0; i < Bins; i++)
		{
			target[i] += Clearance;
		}

		float[] inner = new float[Bins];
		for (int i = 0; i < Bins; i++)
		{
			inner[i] = float.NaN;
		}

		foreach (int i in members)
		{
			Vec v = world[i];
			if (v.Y >= baseLine(v.X) - HookBand)
			{
				continue;
			}

			float a = (float)Math.Atan2(v.Z - cz, v.Y - cy);
			float r = (float)Math.Sqrt((v.Y - cy) * (v.Y - cy) + (v.Z - cz) * (v.Z - cz));
			int k = BinOf(a);
			if (float.IsNaN(inner[k]) || r < inner[k])
			{
				inner[k] = r;
			}
		}

		if (!FillCircular(inner))
		{
			notes.Add($"strap {band}: no free strap under the device");
			return false;
		}

		float[] shift = new float[Bins];
		for (int i = 0; i < Bins; i++)
		{
			shift[i] = target[i] - inner[i];
		}

		shift = Smooth(shift);
		for (int i = 0; i < Bins; i++)
		{
			shift[i] = Math.Max(MinShift, Math.Min(MaxShift, shift[i]));
		}

		foreach (int i in members)
		{
			Vec v = world[i];
			float w = (baseLine(v.X) - HookBand - v.Y) / HookBlend;
			w = Math.Max(0f, Math.Min(1f, w));
			w = w * w * (3f - 2f * w);
			if (w <= 0f)
			{
				continue;
			}

			float dy = v.Y - cy;
			float dz = v.Z - cz;
			float a = (float)Math.Atan2(dz, dy);
			float r = (float)Math.Sqrt(dy * dy + dz * dz) + Interpolate(shift, a) * w;
			world[i] = new Vec(v.X, cy + (float)Math.Cos(a) * r, cz + (float)Math.Sin(a) * r);
		}

		return true;
	}

	/// <summary>The angle bin of an angle (-pi to pi), as the Python prototype has it.</summary>
	public static int BinOf(float angle)
	{
		int k = (int)Math.Floor((angle + Math.PI) / (2 * Math.PI) * Bins);
		return ((k % Bins) + Bins) % Bins;
	}

	private static float Interpolate(float[] values, float angle)
	{
		double pos = (angle + Math.PI) / (2 * Math.PI) * Bins - 0.5;
		int i0 = (int)Math.Floor(pos);
		float f = (float)(pos - i0);
		i0 = ((i0 % Bins) + Bins) % Bins;
		return values[i0] * (1f - f) + values[(i0 + 1) % Bins] * f;
	}

	private static bool FillCircular(float[] values)
	{
		List<int> known = new();
		for (int i = 0; i < values.Length; i++)
		{
			if (!float.IsNaN(values[i]))
			{
				known.Add(i);
			}
		}

		if (known.Count == 0)
		{
			return false;
		}

		for (int i = 0; i < values.Length; i++)
		{
			if (!float.IsNaN(values[i]))
			{
				continue;
			}

			int before = -1;
			int after = -1;
			for (int d = 1; d < values.Length && (before < 0 || after < 0); d++)
			{
				if (before < 0 && !float.IsNaN(values[((i - d) % values.Length + values.Length) % values.Length]))
				{
					before = d;
				}

				if (after < 0 && !float.IsNaN(values[(i + d) % values.Length]))
				{
					after = d;
				}
			}

			float vb = values[((i - before) % values.Length + values.Length) % values.Length];
			float va = values[(i + after) % values.Length];
			values[i] = vb + (va - vb) * before / (before + after);
		}

		return true;
	}

	private static float[] Smooth(float[] values)
	{
		const int Reach = 6;
		const double Sigma = 3.0;
		var weights = new double[Reach * 2 + 1];
		double total = 0;
		for (int j = -Reach; j <= Reach; j++)
		{
			weights[j + Reach] = Math.Exp(-0.5 * (j / Sigma) * (j / Sigma));
			total += weights[j + Reach];
		}

		var result = new float[values.Length];
		for (int i = 0; i < values.Length; i++)
		{
			double sum = 0;
			for (int j = -Reach; j <= Reach; j++)
			{
				sum += weights[j + Reach] * values[((i + j) % values.Length + values.Length) % values.Length];
			}

			result[i] = (float)(sum / total);
		}

		return result;
	}

	private static float[] HullRadius(List<(float Y, float Z)> hull, float cy, float cz)
	{
		var radius = new float[Bins];
		for (int i = 0; i < Bins; i++)
		{
			radius[i] = float.NaN;
		}

		for (int e = 0; e < hull.Count; e++)
		{
			(float ay, float az) = hull[e];
			(float by, float bz) = hull[(e + 1) % hull.Count];
			float length = (float)Math.Sqrt((by - ay) * (by - ay) + (bz - az) * (bz - az));
			int steps = Math.Max(2, (int)(length / 0.0005f));
			for (int k = 0; k < steps; k++)
			{
				float t = k / (float)steps;
				float y = ay + (by - ay) * t - cy;
				float z = az + (bz - az) * t - cz;
				int bin = BinOf((float)Math.Atan2(z, y));
				float r = (float)Math.Sqrt(y * y + z * z);
				if (float.IsNaN(radius[bin]) || r > radius[bin])
				{
					radius[bin] = r;
				}
			}
		}

		FillCircular(radius);
		return radius;
	}

	/// <summary>Convex hull (monotone chain), corners in order.</summary>
	public static List<(float Y, float Z)> Hull(List<(float Y, float Z)> points)
	{
		var sorted = new List<(float Y, float Z)>(points);
		sorted.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z.CompareTo(b.Z));
		var lower = new List<(float Y, float Z)>();
		foreach ((float Y, float Z) p in sorted)
		{
			while (lower.Count >= 2 && Cross(lower[lower.Count - 2], lower[lower.Count - 1], p) <= 0)
			{
				lower.RemoveAt(lower.Count - 1);
			}

			lower.Add(p);
		}

		var upper = new List<(float Y, float Z)>();
		for (int i = sorted.Count - 1; i >= 0; i--)
		{
			(float Y, float Z) p = sorted[i];
			while (upper.Count >= 2 && Cross(upper[upper.Count - 2], upper[upper.Count - 1], p) <= 0)
			{
				upper.RemoveAt(upper.Count - 1);
			}

			upper.Add(p);
		}

		lower.RemoveAt(lower.Count - 1);
		upper.RemoveAt(upper.Count - 1);
		lower.AddRange(upper);
		return lower;
	}

	private static float Cross((float Y, float Z) o, (float Y, float Z) a, (float Y, float Z) b) =>
		(a.Y - o.Y) * (b.Z - o.Z) - (a.Z - o.Z) * (b.Y - o.Y);

	private static float Percentile(List<float> values, double percent)
	{
		values.Sort();
		double rank = percent / 100.0 * (values.Count - 1);
		int lo = (int)Math.Floor(rank);
		int hi = Math.Min(lo + 1, values.Count - 1);
		return (float)(values[lo] + (values[hi] - values[lo]) * (rank - lo));
	}

	private static double LineSlope(List<double> xs, List<double> ys)
	{
		double mx = 0;
		double my = 0;
		for (int i = 0; i < xs.Count; i++)
		{
			mx += xs[i];
			my += ys[i];
		}

		mx /= xs.Count;
		my /= xs.Count;
		double sxy = 0;
		double sxx = 0;
		for (int i = 0; i < xs.Count; i++)
		{
			sxy += (xs[i] - mx) * (ys[i] - my);
			sxx += (xs[i] - mx) * (xs[i] - mx);
		}

		return sxx > 1e-12 ? sxy / sxx : 0.0;
	}

	private static void Multiply(float ax, float ay, float az, float aw, float bx, float by, float bz, float bw,
		out float x, out float y, out float z, out float w)
	{
		x = aw * bx + ax * bw + ay * bz - az * by;
		y = aw * by - ax * bz + ay * bw + az * bx;
		z = aw * bz + ax * by - ay * bx + az * bw;
		w = aw * bw - ax * bx - ay * by - az * bz;
	}

	private static Vec TurnZ(Vec v, float cos, float sin) => new(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos, v.Z);

	private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

	private readonly struct Vec
	{
		public readonly float X;
		public readonly float Y;
		public readonly float Z;

		public Vec(float x, float y, float z)
		{
			X = x;
			Y = y;
			Z = z;
		}

		public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
		public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
		public static Vec operator *(Vec a, float s) => new(a.X * s, a.Y * s, a.Z * s);
	}
}
