using EFT;
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The clip-in as the player braces (after the clip in Call of Duty's Fulton): the view tips down,
/// the player's locking carabiner swings up off the kit on its lanyard into view and clicks in, in front of the
/// chest, with a metallic click and a jolt, then the view comes back up toward the incoming aircraft
/// (when it is roughly where the player was looking; otherwise back to that) and the carabiner
/// settles into the harness's chest ring below the view.
///
/// Round 7, after the third playtest: the carabiner used to fly to the chest ring itself, which EFT
/// keeps out of sight (looking down bends the body forward, so the view found the ground and the
/// knees). It now clips in at a seat held in the camera's own frame, low and a little right of
/// centre at about an arm's length (<see cref="ViewSeat"/>), so it is always in shot, and hands over
/// to the ring as the view comes up. With the clip-in camera off the view is left alone and the
/// carabiner clips straight into the chest ring.
/// <para>
/// Round 20: it starts where it hangs on the canister (FultonKitProp.TryTakeClip), turned as it hangs there, and turns
/// onto its lanyard (toward the can's master link, the line's upper end it is given) as it rises.
/// </para>
/// <para>
/// Round 10: the right hand catches it. The body on the line poses the arms from the brace
/// (<see cref="FultonDangleRig.BeginArms"/>): both hands on the harness's handles, and the right one
/// rising to meet the carabiner over the second half of its way up, holding it through the click
/// and, in view, while it is shown, then letting go onto its handle as it seats (<see cref="HandWeightAt"/>).
/// </para>
/// </summary>
internal sealed class FultonClipIn
{
	public const float Duration = 1.7f;
	private const float LookDownSeconds = 0.4f;
	private const float TravelFrom = 0.15f;
	public const float SnapAt = 0.85f;
	private const float LookUpFrom = 1.1f;
	/// <summary>How far below the horizon the view tips (it stays lower if the player was already looking lower).</summary>
	public const float LookDownPitch = 38f;
	private const float MaxLookUpDegrees = -55f;
	/// <summary>The view only turns to the aircraft when it is within this much of where the player was looking.</summary>
	private const float MaxLookUpTurnDegrees = 45f;
	/// <summary>The right hand starts to reach for the carabiner this long after the brace.</summary>
	public const float ReachFrom = 0.45f;
	/// <summary>The right hand lets go of the seated carabiner over this long.</summary>
	public const float LetGoSeconds = 0.35f;

	/// <summary>
	/// Where the carabiner clips in, in the camera's frame (+Z ahead, +Y up, metres): 0.42 m ahead,
	/// 0.13 m below and 0.09 m right of the eye. With the view tipped down 38 degrees that is about
	/// 0.3 m in front of the chest at its height, 17 degrees below and 12 degrees right of the centre
	/// of the view, clear of the body and of the camera's near plane.
	/// </summary>
	public static readonly Vector3 ViewSeat = new(0.09f, -0.13f, 0.42f);

	private readonly Player _player;
	private readonly FultonHarnessProp _harness;
	private readonly Vector3 _from;
	private readonly Quaternion _fromRotation;
	private readonly bool _moveCamera;
	private readonly Vector2 _startRotation;
	private AudioSource _audio;
	private bool _snapped;
	private bool _done;

	public FultonClipIn(Player player, FultonHarnessProp harness, Vector3 from, Quaternion fromRotation, bool moveCamera)
	{
		_player = player;
		_harness = harness;
		_from = from;
		_fromRotation = fromRotation;
		_moveCamera = moveCamera;
		_startRotation = player != null ? player.Rotation : Vector2.zero;
		// Start on the kit, so the line never shows from the chest ring before the first tick.
		harness?.PlaceClip(from, fromRotation);
	}

	/// <summary>Share of the way up over which the carabiner turns from how it hung on the can onto its lanyard.</summary>
	private const float TurnOntoLineBy = 0.35f;

	public bool IsSnapped => _snapped;
	public bool IsDone => _done;

	/// <summary>How much the right hand holds the carabiner now (0: on its handle).</summary>
	public float HandWeight { get; private set; }

	/// <summary>
	/// How much the right hand holds the carabiner <paramref name="elapsed"/> seconds after the brace:
	/// it rises to meet it over the second half of its way up, holds it through the click and (with
	/// the carabiner shown in view) while it is shown and carried into the ring, and lets go as it seats.
	/// </summary>
	public static float HandWeightAt(float elapsed, bool inView)
	{
		if (elapsed < SnapAt)
		{
			return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ReachFrom, SnapAt, elapsed));
		}

		float letGoFrom = inView ? Duration - LetGoSeconds : SnapAt;
		return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(letGoFrom, letGoFrom + LetGoSeconds, elapsed));
	}

	/// <summary>
	/// Advances the beat to <paramref name="elapsed"/> seconds since the brace. Returns true on the
	/// frame the carabiner snaps in. <paramref name="lineUpper"/> is where the line goes (the
	/// balloon); <paramref name="lookAt"/> is what the view comes back up to (the aircraft).
	/// </summary>
	public bool Tick(float elapsed, Vector3 lineUpper, Vector3? lookAt)
	{
		if (_done || _harness == null || !_harness.HasClip)
		{
			_done = true;
			HandWeight = 0f;
			return false;
		}

		// In view in first person only: seen from outside (a third-person view, the development follow camera) the
		// carabiner goes up into the ring and the view is left alone.
		bool firstPerson = _player != null && _player.PointOfView == EPointOfView.FirstPerson;
		Camera camera = _moveCamera && firstPerson ? Camera.main : null;
		bool inView = camera != null;
		HandWeight = HandWeightAt(elapsed, inView);
		Vector3 seat = inView ? camera.transform.TransformPoint(ViewSeat) : _harness.ClipSeatWorld;
		bool snappedNow = false;
		if (!_snapped)
		{
			float travel = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TravelFrom, SnapAt, elapsed));
			// Up from the reel in an arc, swinging into the seat from below.
			Vector3 control = Vector3.Lerp(_from, seat, 0.55f) + Vector3.up * 0.45f;
			Vector3 a = Vector3.Lerp(_from, control, travel);
			Vector3 b = Vector3.Lerp(control, seat, travel);
			Vector3 position = Vector3.Lerp(a, b, travel);
			Quaternion along = AlongLine(position, lineUpper, 40f * (1f - travel));
			_harness.PlaceClip(position, Quaternion.Slerp(_fromRotation, along, Mathf.SmoothStep(0f, 1f, travel / TurnOntoLineBy)));
			if (elapsed >= SnapAt)
			{
				Snap(inView);
				snappedNow = true;
			}
		}

		if (_snapped && inView)
		{
			// Held in view, a tug down the line to check it has locked (FultonClipInBeat), then settling into the chest ring as
			// the view comes up and leaves it.
			Vector3 held = seat;
			float tug = FultonClipInBeat.TugAt(elapsed);
			Vector3 upLine = lineUpper - seat;
			if (tug > 0f && upLine.sqrMagnitude > 1e-6f)
			{
				held -= upLine.normalized * tug;
			}

			Quaternion heldRotation = AlongLine(seat, lineUpper, 0f);
			float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(LookUpFrom, Duration, elapsed));
			if (settle >= 1f)
			{
				_harness.SeatClip();
			}
			else
			{
				_harness.PlaceClip(Vector3.Lerp(held, _harness.ClipSeatWorld, settle),
					Quaternion.Slerp(heldRotation, _harness.ClipSeatRotationWorld, settle));
			}
		}
		else if (_snapped)
		{
			// Out of view after the click (the view changed): in the ring.
			_harness.SeatClip();
		}

		if (_moveCamera && firstPerson)
		{
			DriveCamera(elapsed, lookAt);
		}

		if (elapsed >= Duration)
		{
			if (_snapped)
			{
				_harness.SeatClip();
			}

			_done = true;
			HandWeight = 0f;
		}

		return snappedNow;
	}

	/// <summary>Seats the carabiner in the chest ring at once (the catch came first, or the beat was cut short).</summary>
	public void Finish()
	{
		if (!_snapped)
		{
			Snap(false);
		}

		_harness?.SeatClip();
		_done = true;
		HandWeight = 0f;
	}

	private void Snap(bool inView)
	{
		_snapped = true;
		if (!inView)
		{
			_harness.SeatClip();
		}

		_audio = FultonSounds.Play(_harness.Root, FultonSounds.CarabinerClick, 0.9f, 0.6f, 25f, 0.7f);
	}

	/// <summary>The carabiner hanging on its line: its long axis toward the line's upper end, twisted <paramref name="twist"/> degrees.</summary>
	private static Quaternion AlongLine(Vector3 position, Vector3 lineUpper, float twist)
	{
		Vector3 along = lineUpper - position;
		return along.sqrMagnitude > 1e-6f
			? Quaternion.FromToRotation(Vector3.up, along.normalized) * Quaternion.Euler(0f, twist, 0f)
			: Quaternion.identity;
	}

	private void DriveCamera(float elapsed, Vector3? lookAt)
	{
		if (_player == null || elapsed > Duration + 0.05f)
		{
			return;
		}

		try
		{
			Vector3 eye = _player.CameraPosition != null ? _player.CameraPosition.position : _player.Position + Vector3.up * 1.5f;
			// Down by pitch alone, keeping the player's yaw: the seat is in the view's own frame.
			var down = new Vector2(_startRotation.x, Mathf.Max(_startRotation.y, LookDownPitch));
			Vector2 up = _startRotation;
			if (lookAt.HasValue)
			{
				Vector2 toAircraft = LookAngles(lookAt.Value - eye, _startRotation);
				if (Mathf.Abs(Mathf.DeltaAngle(_startRotation.x, toAircraft.x)) <= MaxLookUpTurnDegrees)
				{
					up = new Vector2(toAircraft.x, Mathf.Max(toAircraft.y, MaxLookUpDegrees));
				}
			}

			Vector2 target;
			if (elapsed < LookUpFrom)
			{
				float k = Mathf.SmoothStep(0f, 1f, elapsed / LookDownSeconds);
				target = new Vector2(Mathf.LerpAngle(_startRotation.x, down.x, k), Mathf.Lerp(_startRotation.y, down.y, k));
			}
			else
			{
				float k = Mathf.SmoothStep(0f, 1f, (elapsed - LookUpFrom) / (Duration - LookUpFrom));
				target = new Vector2(Mathf.LerpAngle(down.x, up.x, k), Mathf.Lerp(down.y, up.y, k));
			}

			_player.Rotation = target;
		}
		catch (Exception ex)
		{
			// The beat is cosmetic: leave the view to the player.
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton clip-in camera stopped: {ex.Message}");
			_done = true;
		}
	}

	/// <summary>EFT look angles (yaw, pitch; pitch positive looking down) toward a direction.</summary>
	private static Vector2 LookAngles(Vector3 direction, Vector2 fallback)
	{
		if (direction.sqrMagnitude < 1e-6f)
		{
			return fallback;
		}

		direction.Normalize();
		float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
		float pitch = -Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
		return new Vector2(yaw, pitch);
	}

	public void Dispose()
	{
		if (_audio != null)
		{
			Object.Destroy(_audio);
		}
	}
}
