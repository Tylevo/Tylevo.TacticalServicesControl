using System;
using System.Collections.Generic;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// A ground track the pickup aircraft flies (straight and circular pieces), with its speed, height
/// and bank along it, sampled by time. The airdrop's drop run and racetrack (FultonDropPlan) and
/// the go-around after a missed pass (FultonGoAroundPlan) are both one of these. Positions are in
/// the pickup's site frame (brace point at the origin, +Y up, +Z the catch heading).
/// </summary>
internal sealed class FultonFlightPath
{
	private const float Gravity = 9.81f;

	private readonly Segment[] _segments;
	private readonly float[] _time;     // time at each step of path
	private readonly float[] _speed;
	private readonly float[] _height;
	private readonly float[] _bank;
	private readonly float _step;

	private FultonFlightPath(Segment[] segments, float[] time, float[] speed, float[] height, float[] bank, float step)
	{
		_segments = segments;
		_time = time;
		_speed = speed;
		_height = height;
		_bank = bank;
		_step = step;
	}

	/// <summary>Seconds from the start of the path to its end.</summary>
	public float Duration => _time[^1];

	public float Length => _segments.Length == 0 ? 0f : _segments[^1].End;

	public IReadOnlyList<Segment> Segments => _segments;

	public float MaxBankDegrees
	{
		get
		{
			float max = 0f;
			foreach (float b in _bank)
			{
				max = Math.Max(max, Math.Abs(b));
			}

			return max;
		}
	}

	/// <summary>
	/// Builds the time, speed, height and bank tables along <paramref name="segments"/>, one entry per
	/// <paramref name="pathStep"/> metres (evenly spaced, ending exactly on the path's end).
	/// <paramref name="speedAt"/> and <paramref name="heightAt"/> give the speed and height at a
	/// distance along the path. The bank is that of a coordinated turn for each piece's curvature,
	/// rolled in and out over <paramref name="rollSeconds"/> (a moving average sized at
	/// <paramref name="fastestSpeed"/>, so no roll is quicker), and wings level at the end.
	/// </summary>
	public static FultonFlightPath Build(Segment[] segments, Func<float, float> speedAt, Func<float, float> heightAt, float rollSeconds,
		float fastestSpeed, float pathStep = 1f)
	{
		float total = segments[^1].End;
		int count = (int)MathF.Ceiling(total / pathStep) + 1;
		float step = total / (count - 1);
		var time = new float[count];
		var speed = new float[count];
		var height = new float[count];
		var bank = new float[count];
		var curvature = new float[count];
		for (int i = 0; i < count; i++)
		{
			float s = Math.Min(i * step, total);
			speed[i] = speedAt(s);
			height[i] = heightAt(s);
			foreach (Segment segment in segments)
			{
				if (s <= segment.End)
				{
					curvature[i] = segment.Curvature;
					break;
				}
			}

			if (i > 0)
			{
				time[i] = time[i - 1] + step / (0.5f * (speed[i] + speed[i - 1]));
			}
		}

		var target = new float[count];
		for (int i = 0; i < count; i++)
		{
			target[i] = MathF.Atan(speed[i] * speed[i] * curvature[i] / Gravity) * (180f / MathF.PI);
		}

		int half = Math.Max(1, (int)(rollSeconds * fastestSpeed * 0.5f / step));
		var prefix = new double[count + 1];
		for (int i = 0; i < count; i++)
		{
			prefix[i + 1] = prefix[i] + target[i];
		}

		for (int i = 0; i < count; i++)
		{
			int a = Math.Max(0, i - half);
			int b = Math.Min(count - 1, i + half);
			bank[i] = (float)((prefix[b + 1] - prefix[a]) / (b - a + 1));
		}

		// The path hands over to level, wings-level flight: its last step must be too.
		bank[count - 1] = 0f;
		return new FultonFlightPath(segments, time, speed, height, bank, step);
	}

	public FultonDropAircraftPose Sample(float time)
	{
		float s = ArcAt(time);
		Vector2 xz = PointAt(s, out float heading);
		float y = Interpolate(_height, s);
		float pitch = MathF.Atan2(Interpolate(_height, s + 2f) - Interpolate(_height, s - 2f), 4f) * (180f / MathF.PI);
		return new FultonDropAircraftPose(new Vector3(xz.X, y, xz.Y), heading * (180f / MathF.PI), pitch,
			Interpolate(_bank, s), Interpolate(_speed, s));
	}

	/// <summary>Poses every <paramref name="seconds"/> from the start to the end, for clearance checks.</summary>
	public IReadOnlyList<FultonDropAircraftPose> Track(float seconds)
	{
		var poses = new List<FultonDropAircraftPose>();
		for (float t = 0f; t < Duration; t += seconds)
		{
			poses.Add(Sample(t));
		}

		poses.Add(Sample(Duration));
		return poses;
	}

	private float ArcAt(float time)
	{
		if (time <= 0f)
		{
			return 0f;
		}

		int last = _time.Length - 1;
		if (time >= _time[last])
		{
			// Past the end: straight and level along the last heading.
			return _step * last + (time - _time[last]) * _speed[last];
		}

		int lo = 0;
		int hi = last;
		while (hi - lo > 1)
		{
			int mid = (lo + hi) / 2;
			if (_time[mid] <= time)
			{
				lo = mid;
			}
			else
			{
				hi = mid;
			}
		}

		float span = _time[hi] - _time[lo];
		float u = span > 1e-6f ? (time - _time[lo]) / span : 0f;
		return _step * (lo + u);
	}

	private Vector2 PointAt(float s, out float heading)
	{
		foreach (Segment segment in _segments)
		{
			if (s <= segment.End)
			{
				return segment.Point(s - segment.Start, out heading);
			}
		}

		// Past the end the aircraft carries on along its last (straight) piece.
		Segment end = _segments[^1];
		Vector2 last = end.Point(end.Length, out heading);
		return last + new Vector2(MathF.Sin(heading), MathF.Cos(heading)) * (s - end.End);
	}

	private float Interpolate(float[] table, float s)
	{
		float index = Math.Clamp(s / _step, 0f, table.Length - 1);
		int i = (int)MathF.Floor(index);
		int j = Math.Min(i + 1, table.Length - 1);
		float u = index - i;
		return table[i] + (table[j] - table[i]) * u;
	}

	/// <summary>A straight (curvature 0) or circular piece of the ground track.</summary>
	internal readonly struct Segment
	{
		public Segment(Vector2 start, float heading, float curvature, float startArc, float length)
		{
			StartPoint = start;
			Heading = heading;
			Curvature = curvature;
			Start = startArc;
			Length = length;
		}

		public Vector2 StartPoint { get; }
		/// <summary>Radians from +Z toward +X.</summary>
		public float Heading { get; }
		/// <summary>dHeading/ds; positive turns right (toward +X when heading +Z).</summary>
		public float Curvature { get; }
		public float Start { get; }
		public float Length { get; }
		public float End => Start + Length;

		public Vector2 Point(float s, out float heading)
		{
			s = Math.Clamp(s, 0f, Length);
			heading = Heading + Curvature * s;
			if (MathF.Abs(Curvature) < 1e-7f)
			{
				return StartPoint + new Vector2(MathF.Sin(Heading), MathF.Cos(Heading)) * s;
			}

			return StartPoint + new Vector2(
				(MathF.Cos(Heading) - MathF.Cos(heading)) / Curvature,
				(MathF.Sin(heading) - MathF.Sin(Heading)) / Curvature);
		}

		public Segment Then(float curvature, float length)
		{
			Vector2 end = Point(Length, out float heading);
			return new Segment(end, heading, curvature, End, length);
		}
	}
}
