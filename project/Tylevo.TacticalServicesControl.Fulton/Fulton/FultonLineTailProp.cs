using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The line's tail below the player after the snatch (round 21, <see cref="FultonLineTail"/>): drawn out of the kit
/// after the player, the clips on the can's other three sides coming off in turn as their splices leave it (each
/// yanked up over the rim and onto the line in <see cref="YankSeconds"/>, round 22), then hanging and streaming below
/// the player for the ride.
/// It takes the clips from the kit (<see cref="FultonKitProp.TakeSpares"/>) and owns them from then on.
/// </summary>
internal sealed class FultonLineTailProp : IDisposable
{
	/// <summary>From parked on the can to riding the line, as its splice leaves the can.</summary>
	public const float YankSeconds = 0.08f;

	/// <summary>Round 22: a clip yanked off its side goes up over the rim first, through a point this far over where it hung.</summary>
	public const float OverRim = 0.3f;

	private readonly FultonLineTail _tail = new();
	private readonly FultonTether _line = new();
	private readonly GameObject _root;
	private readonly Transform[] _clips;
	private readonly Vector3[] _parkedPosition;
	private readonly Quaternion[] _parkedRotation;
	private readonly float[] _outAt;
	private readonly Vector3[] _drawn = new Vector3[FultonLineTail.PointCount];
	private float _clock;
	private float _allOutAt = -1f;

	public FultonLineTailProp(Transform[] spares)
	{
		_root = new GameObject("TSC Fulton Line Tail");
		int count = FultonLineTail.ClipAt.Length;
		_clips = new Transform[count];
		_parkedPosition = new Vector3[count];
		_parkedRotation = new Quaternion[count];
		_outAt = new float[count];
		for (int k = 0; k < count; k++)
		{
			_outAt[k] = -1f;
			Transform clip = spares != null && k < spares.Length ? spares[k] : null;
			if (clip == null)
			{
				continue;
			}

			_clips[k] = clip;
			_parkedPosition[k] = clip.position;
			_parkedRotation[k] = clip.rotation;
			clip.SetParent(_root.transform, worldPositionStays: true);
		}
	}

	/// <summary>Seconds from the start of the payout to the clip <paramref name="clip"/> coming off the can (-1: not yet).</summary>
	public float ClipOutAt(int clip) => clip >= 0 && clip < _outAt.Length ? _outAt[clip] : -1f;

	/// <summary>Seconds from the start of the payout to its end leaving the tube (-1: not yet).</summary>
	public float AllOutAt => _allOutAt;

	public bool IsFullyOut => _tail.IsFree;

	/// <summary>The player's body this frame (chest, pelvis, feet), which the flying tail drapes round.</summary>
	public void SetBody(Vector3 chest, Vector3 pelvis, Vector3 feet) => _tail.SetBody(Numerics(chest), Numerics(pelvis), Numerics(feet));

	public void ClearBody() => _tail.ClearBody();

	/// <summary>
	/// The tail from the player's end at <paramref name="top"/>, paying out of the tube's guide at <paramref name="guide"/>,
	/// in <paramref name="wind"/> (m/s), above <paramref name="floor"/> (the kit's ground).
	/// </summary>
	public void Tick(Vector3 top, Vector3 guide, Vector3 wind, float floor, float deltaTime)
	{
		_clock += Mathf.Max(0f, deltaTime);
		_tail.Step(Numerics(top), Numerics(guide), Numerics(wind), deltaTime, floor);
		if (_tail.IsFree && _allOutAt < 0f)
		{
			_allOutAt = _clock;
		}

		int count;
		if (_tail.IsFree)
		{
			for (int i = 0; i < FultonLineTail.PointCount; i++)
			{
				_drawn[i] = Unity(_tail.Point(i));
			}

			count = FultonLineTail.PointCount;
		}
		else
		{
			// Paying out: taut from the player to the tube's top, the rest still inside.
			_drawn[0] = top;
			_drawn[1] = guide;
			count = 2;
		}

		_line.DrawPolyline(_drawn, count);
		for (int k = 0; k < _clips.Length; k++)
		{
			PlaceClip(k);
		}
	}

	private void PlaceClip(int k)
	{
		Transform clip = _clips[k];
		int index = FultonLineTail.ClipIndex(k);
		if (clip == null || !_tail.IsOut(index))
		{
			return;
		}

		if (_outAt[k] < 0f)
		{
			_outAt[k] = _clock;
		}

		if (!clip.gameObject.activeSelf)
		{
			clip.gameObject.SetActive(true);
		}

		float yank = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((_clock - _outAt[k]) / YankSeconds));
		Vector3 splice = Unity(_tail.Point(index));
		Vector3 along = Unity(_tail.Along(index));
		// Hung from its splice by its lead (the part's origin, where the lead went over the rim), the carabiner trails down
		// the line and flutters on it. On its way there it is pulled up over the rim before it is pulled in to the line.
		float flutter = 25f * Mathf.Sin(9f * _clock + 2.1f * k) * yank;
		Quaternion onLine = Quaternion.AngleAxis(flutter, along) * Quaternion.FromToRotation(Vector3.down, along) * _parkedRotation[k];
		Vector3 over = _parkedPosition[k] + Vector3.up * OverRim;
		float u = 1f - yank;
		Vector3 path = u * u * _parkedPosition[k] + 2f * u * yank * over + yank * yank * splice;
		clip.SetPositionAndRotation(path, Quaternion.Slerp(_parkedRotation[k], onLine, yank));
	}

	/// <summary>The tail gone with the line (the ride over or the line lost): the clips still on the can stay there.</summary>
	public void Hide()
	{
		_line.Visible = false;
		for (int k = 0; k < _clips.Length; k++)
		{
			if (_clips[k] != null && _outAt[k] >= 0f && _clips[k].gameObject.activeSelf)
			{
				_clips[k].gameObject.SetActive(false);
			}
		}
	}

	private static System.Numerics.Vector3 Numerics(Vector3 v) => new(v.x, v.y, v.z);

	private static Vector3 Unity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

	public void Dispose()
	{
		_line.Dispose();
		if (_root != null)
		{
			Object.Destroy(_root);
		}
	}
}
