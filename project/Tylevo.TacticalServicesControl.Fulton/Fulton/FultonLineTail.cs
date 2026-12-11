using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Round 21, from your note of 2026-10-25 ("the hooks cant all grab everyone at the same time, it would need to deploy
/// one and then the others follow"): the line runs on below the player's clip as a <see cref="Length"/> tail, flaked in
/// the kit's line tube with the teammates' three clips spliced into it <see cref="ClipAt"/> (their carabiners parked down
/// the tube's face, build_fulton_assets.py KIT_CLIP_SLOTS). At the snatch the line takes the player first; the tail is
/// drawn out of the tube's top after them, straight and taut, each clip coming off the can as its splice leaves the
/// tube (<see cref="IsOut"/>: top to bottom), and once its end is out it hangs and streams below the player for the
/// ride (a follow-the-leader rope with its damping correction, Müller et al. 2012, pinned at the player's end).
/// Pure and deterministic; world axes, Y up.
/// </summary>
public sealed class FultonLineTail
{
	public const float Length = 5f;
	public const int Segments = 10;
	public const float SegmentLength = Length / Segments;
	public const int PointCount = Segments + 1;

	/// <summary>Where the teammates' clips (the kit's Clip2, Clip3, Clip4) are spliced in, metres below the player's.</summary>
	public static readonly float[] ClipAt = { 1.5f, 3f, 4.5f };

	/// <summary>Air drag on the tail, per second, on the difference between its speed and the wind's.</summary>
	public const float Drag = 1.6f;

	/// <summary>The damping correction of the follow-the-leader rope (0: the plain method's whip).</summary>
	private const float FollowDamping = 0.9f;

	private const float MaxStep = 1f / 90f;
	private const int MaxSubsteps = 6;

	public static readonly Vector3 Gravity = new(0f, -9.81f, 0f);

	/// <summary>The body the tail drapes round rather than passes through (<see cref="SetBody"/>): the torso's and the legs' radius.</summary>
	public const float TorsoRadius = 0.16f;
	public const float LegsRadius = 0.12f;

	private Vector3 _chest;
	private Vector3 _pelvis;
	private Vector3 _feet;
	private bool _hasBody;

	private readonly Vector3[] _points = new Vector3[PointCount];
	private readonly Vector3[] _velocities = new Vector3[PointCount];
	private readonly Vector3[] _predicted = new Vector3[PointCount];
	private readonly Vector3[] _corrections = new Vector3[PointCount];
	private bool _started;

	/// <summary>How much of the tail has left the tube, metres (all of it once <see cref="IsFree"/>).</summary>
	public float PaidOut { get; private set; }

	/// <summary>Its end has left the tube: the whole tail hangs from the player's end and flies.</summary>
	public bool IsFree { get; private set; }

	/// <summary>The point on the tail at <paramref name="index"/> (0: the player's end; <see cref="Segments"/>: its end).</summary>
	public Vector3 Point(int index) => _points[Math.Clamp(index, 0, Segments)];

	/// <summary>The point the teammate's clip <paramref name="clip"/> (0..2) is spliced in at.</summary>
	public static int ClipIndex(int clip) => (int)MathF.Round(ClipAt[clip] / SegmentLength);

	/// <summary>Whether the point at <paramref name="index"/> has left the tube.</summary>
	public bool IsOut(int index) => IsFree || (_started && index * SegmentLength <= PaidOut + 1e-4f);

	/// <summary>The direction down the tail at the point at <paramref name="index"/>, toward its end.</summary>
	public Vector3 Along(int index)
	{
		int i = Math.Clamp(index, 0, Segments);
		Vector3 d = _points[Math.Min(i + 1, Segments)] - _points[Math.Max(i - 1, 0)];
		float length = d.Length();
		if (length > 1e-5f)
		{
			return d / length;
		}

		// Still bunched at the guide (in the tube): straight down.
		return -Vector3.UnitY;
	}

	/// <summary>
	/// The player's body this frame, from the chest (Spine3) to the pelvis and on to the feet: once the tail flies it
	/// drapes round the torso and the legs (capsules of <see cref="TorsoRadius"/> and <see cref="LegsRadius"/>) rather than
	/// streaming back through them from the chest ring.
	/// </summary>
	public void SetBody(Vector3 chest, Vector3 pelvis, Vector3 feet)
	{
		_chest = chest;
		_pelvis = pelvis;
		_feet = feet;
		_hasBody = IsFinite(chest) && IsFinite(pelvis) && IsFinite(feet);
	}

	public void ClearBody() => _hasBody = false;

	/// <summary>
	/// The tail after <paramref name="deltaTime"/> with the player's end at <paramref name="top"/>: while it pays out it
	/// runs straight from the top to the tube's guide at <paramref name="guide"/> (the rest still in the tube); once its end
	/// is out it falls, drags in the <paramref name="wind"/> (m/s) and trails below the top, never below
	/// <paramref name="floor"/>.
	/// </summary>
	public void Step(Vector3 top, Vector3 guide, Vector3 wind, float deltaTime, float floor = float.NegativeInfinity)
	{
		float dt = deltaTime > 0f && !float.IsNaN(deltaTime) ? deltaTime : 0f;
		if (!IsFree)
		{
			PayOut(top, guide, dt);
			return;
		}

		if (!(dt > 0f))
		{
			_points[0] = top;
			return;
		}

		int steps = Math.Clamp((int)MathF.Ceiling(dt / MaxStep), 1, MaxSubsteps);
		float h = dt / steps;
		Vector3 from = _points[0];
		for (int k = 1; k <= steps; k++)
		{
			Substep(Vector3.Lerp(from, top, k / (float)steps), wind, h, floor);
		}
	}

	private void PayOut(Vector3 top, Vector3 guide, float dt)
	{
		float span = Vector3.Distance(top, guide);
		PaidOut = Math.Min(Length, Math.Max(PaidOut, span));
		Vector3 down = span > 1e-5f ? (guide - top) / span : -Vector3.UnitY;
		for (int i = 0; i <= Segments; i++)
		{
			float s = i * SegmentLength;
			Vector3 p = s <= PaidOut + 1e-4f ? top + down * Math.Min(s, span) : guide;
			_velocities[i] = _started && dt > 0f ? (p - _points[i]) / dt : Vector3.Zero;
			_points[i] = p;
		}

		_started = true;
		if (PaidOut >= Length - 1e-4f)
		{
			// The end is out of the tube: from the next step the tail flies.
			IsFree = true;
		}
	}

	private void Substep(Vector3 top, Vector3 wind, float h, float floor)
	{
		_predicted[0] = top;
		for (int i = 1; i <= Segments; i++)
		{
			Vector3 v = _velocities[i] + (Gravity - Drag * (_velocities[i] - wind)) * h;
			_predicted[i] = _points[i] + v * h;
		}

		_corrections[0] = Vector3.Zero;
		for (int i = 1; i <= Segments; i++)
		{
			Vector3 d = _predicted[i] - _predicted[i - 1];
			float length = d.Length();
			Vector3 target = length > 1e-6f
				? _predicted[i - 1] + d * (SegmentLength / length)
				: _predicted[i - 1] - Vector3.UnitY * SegmentLength;
			if (_hasBody)
			{
				target = OutOf(OutOf(target, _chest, _pelvis, TorsoRadius), _pelvis, _feet, LegsRadius);
			}

			if (target.Y < floor)
			{
				target.Y = floor;
			}

			_corrections[i] = target - _predicted[i];
			_predicted[i] = target;
		}

		_velocities[0] = (top - _points[0]) / h;
		_points[0] = top;
		for (int i = 1; i <= Segments; i++)
		{
			Vector3 v = (_predicted[i] - _points[i]) / h;
			if (i < Segments)
			{
				v -= FollowDamping * _corrections[i + 1] / h;
			}

			_velocities[i] = v;
			_points[i] = _predicted[i];
		}
	}

	/// <summary><paramref name="p"/> pushed out of the capsule from <paramref name="a"/> to <paramref name="b"/> of <paramref name="radius"/>.</summary>
	public static Vector3 OutOf(Vector3 p, Vector3 a, Vector3 b, float radius)
	{
		Vector3 axis = b - a;
		float lengthSquared = axis.LengthSquared();
		float t = lengthSquared > 1e-8f ? Math.Clamp(Vector3.Dot(p - a, axis) / lengthSquared, 0f, 1f) : 0f;
		Vector3 closest = a + axis * t;
		Vector3 away = p - closest;
		float distance = away.Length();
		if (distance >= radius || distance < 1e-6f)
		{
			return p;
		}

		return closest + away * (radius / distance);
	}

	private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}

/// <summary>
/// Round 22, from your note of 2026-10-25 ("a clip on each side ... so u can stand around it and not in the same
/// spot"): the kit's four clips, one on each side at its diagonals (build_fulton_assets.py KIT_CLIP_ANGLES). You take
/// the one on the side you brace at; the other three come off one after another at the snatch, on round the can from
/// yours, as their splices leave the can (<see cref="FultonLineTail.ClipAt"/>). Pure.
/// </summary>
public static class FultonKitClips
{
	public const int Count = 4;

	/// <summary>The clip whose rest is nearest <paramref name="player"/> across the ground: the one on their side (-1: none).</summary>
	public static int Nearest(Vector3?[] rests, Vector3 player)
	{
		int best = -1;
		float nearest = float.MaxValue;
		for (int k = 0; k < rests.Length; k++)
		{
			if (rests[k] is not Vector3 rest)
			{
				continue;
			}

			float dx = rest.X - player.X, dz = rest.Z - player.Z;
			float d = dx * dx + dz * dz;
			if (d < nearest)
			{
				nearest = d;
				best = k;
			}
		}

		return best;
	}

	/// <summary>
	/// Round 23: the clip the clip-in at the kit takes, from the one nearest the brace point (<see cref="Nearest"/>, 0..3): the
	/// spot beside the kit is on its -X side (the arming panel's), where clips 2 and 3 hang, so a clip on the far side is taken
	/// from the near one on the same side (1 to 2, 4 to 3).
	/// </summary>
	public static int AtTheSpot(int nearest) => nearest switch
	{
		0 => 1,
		3 => 2,
		_ => nearest,
	};

	/// <summary>The other clips in the order they come off at the snatch: on round the can from <paramref name="mine"/>.</summary>
	public static int[] Spares(int mine)
	{
		var spares = new int[Count - 1];
		for (int i = 1; i < Count; i++)
		{
			spares[i - 1] = ((mine % Count) + Count + i) % Count;
		}

		return spares;
	}
}
