using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Lays the v2 chest harness on the body it is worn over (HoistHarnessProp, v2 only; the original harness keeps the
/// Fulton fit alone). The Fulton fit (FultonHarnessFit) scales the harness as a whole between limits, so over a slim
/// shirt the straps stand off the back and the front. This conform works round the body's middle line (a vertical axis
/// through Spine3, the top capped over the shoulders): for each direction round the axis and each height it measures
/// how far out the body (and any gear on it) reaches, and how far in the harness reaches, and moves the harness in or
/// out by the difference, so its inside lies <see cref="Margin"/> off the outermost layer. The moves are smoothed over
/// neighbouring directions and heights, and every point of one direction and height moves alike, so straps and pads
/// keep their thickness and their curves; a stiff piece moves whole (<see cref="MeanMove"/>). Pure (System.Numerics, Unity axes in the chest frame: +X right, +Y up,
/// +Z forward).
/// </summary>
public sealed class HoistHarnessConformV2
{
	/// <summary>The body's middle line in the chest frame: forward of Spine3 by <see cref="AxisForward"/>, up to <see cref="AxisTop"/>.</summary>
	public const float AxisForward = 0.0f;
	public const float AxisTop = 0.17f;

	/// <summary>Above the axis's top, the angle up from level (0 to 90 degrees) maps onto this much more height, m.</summary>
	public const float CapSpan = 0.20f;

	/// <summary>The grid: directions round the axis, and height steps, m, from <see cref="Low"/>.</summary>
	public const int Directions = 36;
	public const float Step = 0.02f;
	public const float Low = -0.30f;
	public const int Heights = 36;

	/// <summary>The harness's inside lies this far off the outermost measured layer, m (the webbing is not drawn into the cloth).</summary>
	public const float Margin = 0.007f;

	/// <summary>No point moves further than this, m: an odd measurement never throws the harness off.</summary>
	public const float MaxMove = 0.10f;

	/// <summary>The moves are smoothed over this many cells either way.</summary>
	public const int Smooth = 3;

	private readonly float[] _move = new float[Directions * Heights];

	private HoistHarnessConformV2()
	{
	}

	/// <summary>How many cells had both body and harness in them.</summary>
	public int Matched { get; private set; }

	public bool IsIdentity { get; private set; } = true;

	/// <summary>No conform: the harness as the Fulton fit left it.</summary>
	public static HoistHarnessConformV2 None => new();

	/// <summary>
	/// The conform for the harness points <paramref name="harness"/> (as the Fulton fit has reshaped them) over the body and gear
	/// points <paramref name="body"/>, both in the chest frame. Too few matched cells: <see cref="None"/>.
	/// </summary>
	public static HoistHarnessConformV2 Build(IReadOnlyList<Vector3> body, IReadOnlyList<Vector3> harness)
	{
		var conform = new HoistHarnessConformV2();
		if (body == null || harness == null || body.Count < 50 || harness.Count < 50)
		{
			return conform;
		}

		int n = Directions * Heights;
		var outer = new float[n];
		var inner = new float[n];
		for (int i = 0; i < n; i++)
		{
			outer[i] = float.NaN;
			inner[i] = float.NaN;
		}

		foreach (Vector3 p in body)
		{
			if (Map(p, out float d, out float h, out float r, out _))
			{
				int c = Cell(d, h);
				outer[c] = float.IsNaN(outer[c]) ? r : MathF.Max(outer[c], r);
			}
		}

		foreach (Vector3 p in harness)
		{
			if (Map(p, out float d, out float h, out float r, out _))
			{
				int c = Cell(d, h);
				inner[c] = float.IsNaN(inner[c]) ? r : MathF.Min(inner[c], r);
			}
		}

		var raw = new float[n];
		var has = new bool[n];
		int matched = 0;
		for (int i = 0; i < n; i++)
		{
			if (!float.IsNaN(outer[i]) && !float.IsNaN(inner[i]))
			{
				raw[i] = Math.Clamp(outer[i] + Margin - inner[i], -MaxMove, MaxMove);
				has[i] = true;
				matched++;
			}
		}

		conform.Matched = matched;
		if (matched < 12)
		{
			return conform;
		}

		// Smoothed over the neighbouring cells (round the axis it wraps); a cell with no match takes its neighbours' move.
		for (int hi = 0; hi < Heights; hi++)
		{
			for (int di = 0; di < Directions; di++)
			{
				float sum = 0f, weight = 0f;
				for (int dh = -Smooth; dh <= Smooth; dh++)
				{
					int h2 = hi + dh;
					if (h2 < 0 || h2 >= Heights)
					{
						continue;
					}

					for (int dd = -Smooth; dd <= Smooth; dd++)
					{
						int d2 = ((di + dd) % Directions + Directions) % Directions;
						int c = h2 * Directions + d2;
						if (!has[c])
						{
							continue;
						}

						float w = MathF.Exp(-(dh * dh + dd * dd) / (float)(Smooth * Smooth));
						sum += raw[c] * w;
						weight += w;
					}
				}

				conform._move[hi * Directions + di] = weight > 1e-4f ? sum / weight : 0f;
			}
		}

		conform.IsIdentity = false;
		return conform;
	}

	/// <summary>How far, and which way, the point <paramref name="p"/> of the harness moves (chest frame).</summary>
	public Vector3 Move(Vector3 p)
	{
		if (IsIdentity || !Map(p, out float d, out float h, out _, out Vector3 dir))
		{
			return Vector3.Zero;
		}

		// Bilinear between the cell centres.
		float fd = d * Directions - 0.5f;
		float fh = (h - Low) / Step - 0.5f;
		int d0 = (int)MathF.Floor(fd);
		int h0 = (int)MathF.Floor(fh);
		float td = fd - d0, th = fh - h0;
		float m = 0f;
		for (int a = 0; a < 2; a++)
		{
			for (int b = 0; b < 2; b++)
			{
				int di = ((d0 + a) % Directions + Directions) % Directions;
				int hi = Math.Clamp(h0 + b, 0, Heights - 1);
				m += _move[hi * Directions + di] * (a == 0 ? 1f - td : td) * (b == 0 ? 1f - th : th);
			}
		}

		return dir * Math.Clamp(m, -MaxMove, MaxMove);
	}

	/// <summary>The point moved (chest frame).</summary>
	public Vector3 Apply(Vector3 p) => p + Move(p);

	/// <summary>
	/// One move for a stiff piece (the padded back panel with its plate and D-ring): the mean of its points' moves, so it
	/// goes onto the body whole instead of bending cell by cell.
	/// </summary>
	public Vector3 MeanMove(IReadOnlyList<Vector3> points)
	{
		if (IsIdentity || points == null || points.Count == 0)
		{
			return Vector3.Zero;
		}

		Vector3 sum = Vector3.Zero;
		foreach (Vector3 p in points)
		{
			sum += Move(p);
		}

		return sum / points.Count;
	}

	/// <summary>
	/// A point's place round the axis: its direction (0 to 1 round the axis), its height (above the top: the angle up, mapped
	/// onto <see cref="CapSpan"/>), its distance out from the axis, and the way out. False on the axis or off the grid.
	/// </summary>
	private static bool Map(Vector3 p, out float direction, out float height, out float radius, out Vector3 outward)
	{
		direction = height = radius = 0f;
		outward = Vector3.Zero;
		if (!(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)))
		{
			return false;
		}

		float x = p.X, z = p.Z - AxisForward;
		float flat = MathF.Sqrt(x * x + z * z);
		if (flat < 1e-4f)
		{
			return false;
		}

		direction = (MathF.Atan2(x, z) + MathF.PI) / (2f * MathF.PI);
		if (direction >= 1f)
		{
			direction -= 1f;
		}

		if (p.Y <= AxisTop)
		{
			height = p.Y;
			radius = flat;
			outward = new Vector3(x / flat, 0f, z / flat);
		}
		else
		{
			float up = p.Y - AxisTop;
			radius = MathF.Sqrt(flat * flat + up * up);
			height = AxisTop + MathF.Atan2(up, flat) / (MathF.PI / 2f) * CapSpan;
			outward = new Vector3(x, up, z) / radius;
		}

		return height >= Low && height < Low + Heights * Step;
	}

	private static int Cell(float direction, float height)
	{
		int di = Math.Clamp((int)(direction * Directions), 0, Directions - 1);
		int hi = Math.Clamp((int)((height - Low) / Step), 0, Heights - 1);
		return hi * Directions + di;
	}
}
