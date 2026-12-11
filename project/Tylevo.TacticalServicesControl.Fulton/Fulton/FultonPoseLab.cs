using Comfort.Common;
using EFT;
using EFT.Communications;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Development only: the pose lab. One stationary pose on your own equipped player, with the harness
/// and the line, the normal first-person camera and an outside view of the same pose, so the body,
/// the hands and the view can be judged before any motion is (the outside review's first step).
/// Nothing moves: no swing, no buffeting, no jolt, no blur. The pose is the ride's own
/// (<see cref="FultonDangleRig"/>: the body on the line's frame and legs held at one moment of a
/// planned ride, the authored key of that stage, the hands on the harness's handles), the first-person
/// body is drawn as on the line, and each pose writes a report to the log: what is drawn, the camera,
/// the eye on the head (and where EFT's own camera anchor is), the hands on their handles, the harness's
/// parts, and how near the lens the body and its gear really come (baked from the game's own skinned
/// meshes as they are drawn).
/// <para>
/// With the development trigger enabled: Ctrl+F10 starts and stops it, Ctrl+F11 steps through the
/// poses (tow, snatch, winch, brace, clip-in), Ctrl+F8 switches between your eye and the side view,
/// Ctrl+F7 writes the report again. Stopping, dying and the raid ending hand everything back: EFT's
/// rendering, camera, stance, hands and movement.
/// </para>
/// </summary>
internal sealed class FultonPoseLab : MonoBehaviour
{
	public const string BusyMessage = "[DEV] The Fulton pose lab is running: stop it first.";

	/// <summary>Held this far above the ground for the poses off the ground, so the feet hang clear of it, m (less under a roof).</summary>
	private const float LiftMeters = 1.6f;
	/// <summary>From a sphere cast up from the waist: what the lifted body needs above it, m.</summary>
	private const float HeadroomMeters = 1.6f;
	/// <summary>The line drawn toward the aircraft, m (only its start matters).</summary>
	private const float LineMeters = 40f;
	/// <summary>The report is written this long after a pose is taken (EFT's stance and the eye settle).</summary>
	private const float ReportAfterSeconds = 0.8f;

	private static readonly FultonBodyPhase[] Poses =
	{
		FultonBodyPhase.Tow, FultonBodyPhase.Snatch, FultonBodyPhase.Winch, FultonBodyPhase.Brace, FultonBodyPhase.ClipIn,
	};

	private readonly FultonPlayerCarrier _carrier = new();
	private Player _player;
	private FultonHarnessProp _harness;
	private FultonTether _tether;
	private FultonDangleRig _rig;
	private FultonSite _site;
	private FultonFlightPlan _plan;
	private FultonDanglePlan _dangle;
	private Vector3 _ground;
	private float _yaw;
	private float _lift;
	private int _pose;
	private float _poseAt;
	private float _reportAt = -1f;
	private bool _clipSeatFixed;
	private Vector3 _clipSeatFromRoot;

	/// <summary>The lab running now, if any (a pickup cannot start while it runs, nor it during a pickup).</summary>
	public static FultonPoseLab Active { get; private set; }

	public static bool IsActive => Active != null && Active._player != null;

	/// <summary>Raid teardown: everything dropped at once, without touching a disposing player.</summary>
	public static void StopForTeardown(string reason)
	{
		if (Active != null)
		{
			Active.Stop(reason, alive: false);
		}
	}

	private void Update()
	{
		try
		{
			bool enabled = FultonSettings.IsInitialized && (FultonSettings.DeveloperTriggerEnabled?.Value ?? false);
			if (!enabled)
			{
				if (IsActive && ReferenceEquals(Active, this))
				{
					Stop("development trigger turned off", alive: true);
				}

				return;
			}

			if (FultonHotkey.Pressed(FultonSettings.PoseLabKey))
			{
				if (IsActive)
				{
					Active.Stop("stopped", alive: true);
				}
				else
				{
					Begin();
				}

				return;
			}

			if (!IsActive || !ReferenceEquals(Active, this))
			{
				return;
			}

			if (_player.HealthController == null || !_player.HealthController.IsAlive)
			{
				Stop("the player died", alive: false);
				return;
			}

			if (FultonHotkey.Pressed(FultonSettings.PoseLabNextKey))
			{
				_pose = (_pose + 1) % Poses.Length;
				Hold();
			}

			if (FultonHotkey.Pressed(FultonSettings.PoseLabViewKey) && _rig != null)
			{
				if (FultonFollowCamera.IsOn)
				{
					// Both views are first person's: the follow camera has the view now.
					Notify($"[DEV] Pose lab: the follow camera has the view; {FultonSettings.FollowCameraKey.Value} for your eye or the side view.");
				}
				else
				{
					_rig.SetOutsideView(!_rig.IsOutsideView);
					Notify(_rig.IsOutsideView ? "[DEV] Pose lab: side view." : "[DEV] Pose lab: your eye.");
					_reportAt = Time.time + 0.3f;
				}
			}

			if (FultonHotkey.Pressed(FultonSettings.PoseLabReportKey))
			{
				_reportAt = Time.time;
			}

			_carrier.Carry(Root());
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogError($"TSC Fulton pose lab failed: {ex}");
			if (IsActive && ReferenceEquals(Active, this))
			{
				Stop("failed", alive: _player != null && _player.HealthController != null && _player.HealthController.IsAlive);
			}
		}
	}

	private void LateUpdate()
	{
		if (!IsActive || !ReferenceEquals(Active, this))
		{
			return;
		}

		try
		{
			Phase phase = Current();
			if (phase.Clip && _harness != null)
			{
				// The carabiner in the right hand, where the clip-in shows it just after the click.
				Vector3 seat = ClipSeat();
				Quaternion upright = Quaternion.Euler(0f, _yaw, 0f);
				_harness.PlaceClip(seat, upright);
				float turn = FultonBodySolver.CarabinerBackOfHandTurn * Mathf.Deg2Rad;
				Vector3 backOfHand = upright * new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn));
				if (_harness.TryGetClipGrip(backOfHand, out Vector3 grip, out Quaternion gripRotation))
				{
					_rig?.SetHold(grip, gripRotation, 1f);
				}
			}
			else
			{
				_rig?.SetHold(null, Quaternion.identity, 0f);
			}

			Camera camera = Camera.main;
			if (_harness != null)
			{
				if (camera != null && (_rig == null || !_rig.PlacedCameraRecently))
				{
					// EFT's camera (the brace and the clip-in): kept clear here. On the line the rig does it after the pose;
					// in the side view every part is far from the lens and shows.
					_harness.KeepClearOf(camera.transform.position);
				}

				if (_tether != null)
				{
					Vector3 lower = _harness.LineAttach;
					_tether.Draw(lower, lower + LineDirection() * LineMeters, 0f, Vector3.zero, Time.deltaTime);
				}
			}

			if (_reportAt >= 0f && Time.time >= _reportAt)
			{
				_reportAt = -1f;
				Report();
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton pose lab draw failed: {ex.Message}");
		}
	}

	private void Begin()
	{
		string restriction = FultonAvailability.RestrictionReason;
		if (!string.IsNullOrEmpty(restriction))
		{
			Warn(restriction);
			return;
		}

		if (FultonSequence.AnyInProgress)
		{
			Warn("[DEV] Pose lab: a Fulton pickup is in progress.");
			return;
		}

		// As at the brace: the carrier puts the weapon away, which must not cut into the Uplink's own hand swap.
		if (UavPhoneHotkeyController.IsAnyPhonePresentationActive || UavDeviceActivationController.IsActive)
		{
			Warn("[DEV] Pose lab: put the Uplink away first.");
			return;
		}

		Player player = Singleton<GameWorld>.Instance?.MainPlayer;
		if (player == null || player.HealthController == null || !player.HealthController.IsAlive)
		{
			return;
		}

		if (!_carrier.TryAcquire(player, out string error))
		{
			Warn($"[DEV] Pose lab unavailable: {error}.");
			return;
		}

		_player = player;
		Active = this;
		_ground = player.Position;
		_yaw = player.Rotation.x;
		_lift = Headroom(_ground);
		try
		{
			_plan = FultonSettings.CapturePlan();
			// The player faces the incoming aircraft (the site's -Z), as at a pickup in calm air.
			_site = new FultonSite(_ground, _yaw + 180f);
			_dangle = FultonDangle.Plan(_plan, _site.Airframe, System.Numerics.Vector3.Zero, -System.Numerics.Vector3.UnitZ);
			_harness = FultonHarnessProp.Attach(player.PlayerBones?.Spine3?.Original);
			_harness?.Fit(player);
			_tether = new FultonTether();
			_rig = FultonDangleRig.Create(player, _dangle, _site, AimClip);
			if (_rig == null)
			{
				throw new InvalidOperationException("this body cannot be posed (see the log)");
			}

			_pose = 0;
			Hold();
			Notify("[DEV] Pose lab on: Ctrl+F11 next pose, Ctrl+F8 side view, Ctrl+F7 report, Ctrl+F10 off.");
			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton pose lab on at {_ground}, facing {_yaw:0} degrees, held {_lift:0.0} m up off the ground; " +
				$"harness {(_harness != null ? _harness.Fitted.ToString() : "unavailable (no props payload)")}.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton pose lab could not start: {ex.Message}");
			Warn($"[DEV] Pose lab could not start: {ex.Message}");
			Stop("could not start", alive: true);
		}
	}

	/// <summary>Takes the current pose and holds it (no motion), and asks for a report once it has settled.</summary>
	private void Hold()
	{
		Phase phase = Current();
		_poseAt = Time.time;
		_clipSeatFixed = false;
		if (!phase.Clip && _harness != null)
		{
			_harness.SeatClip();
		}

		try
		{
			// The brace crouches as the pickup does; off the ground the stance is EFT's standing one, as after the catch.
			_player.MovementContext.SetPoseLevel(phase.Airborne ? 1f : FultonSequence.BracePoseLevel, force: true);
		}
		catch (Exception)
		{
		}

		_rig?.Freeze(_harness, phase.Pose, phase.Tau);
		_carrier.Carry(Root());
		Notify($"[DEV] Pose lab: {phase.Pose}{(phase.Airborne ? $", {phase.Tau:0.0} s after the catch, held still" : ", your stance, the hands posed")}.");
		_reportAt = Time.time + ReportAfterSeconds;
	}

	private Vector3 Root() => _ground + (Current().Airborne ? Vector3.up * _lift : Vector3.zero);

	private Phase Current()
	{
		FultonBodyPhase pose = Poses[_pose];
		float tow = _plan?.Tuning.TowSeconds ?? 5f;
		float liftOff = _dangle?.LiftOffTime ?? 0.7f;
		return pose switch
		{
			FultonBodyPhase.Snatch => new Phase(pose, SnatchMoment(liftOff), true, false),
			FultonBodyPhase.Tow => new Phase(pose, TowMoment(liftOff, tow), true, false),
			FultonBodyPhase.Winch => new Phase(pose, WinchMoment(tow), true, false),
			FultonBodyPhase.ClipIn => new Phase(pose, 0f, false, true),
			_ => new Phase(pose, 0f, false, false),
		};
	}

	/// <summary>The snatch: yanked off the feet, just after lift-off.</summary>
	public static float SnatchMoment(float liftOff) => liftOff + 0.15f;

	/// <summary>The settled tow: streaming back from the ring late in the tow, the swing of the snatch spent.</summary>
	public static float TowMoment(float liftOff, float towSeconds) => Math.Max(liftOff + 2.5f, towSeconds - 0.5f);

	/// <summary>The recovery: reeled in to hang under the bay at the end of the winch.</summary>
	public static float WinchMoment(float towSeconds) => towSeconds + FultonWinch.Seconds - 0.5f;

	/// <summary>
	/// Where the clip-in holds the carabiner just after the click: <see cref="FultonClipIn.ViewSeat"/>
	/// from the eye with the view tipped down <see cref="FultonClipIn.LookDownPitch"/> degrees, fixed
	/// in the stance once the crouch has settled (so it does not follow the look about).
	/// </summary>
	private Vector3 ClipSeat()
	{
		Quaternion yaw = Quaternion.Euler(0f, _yaw, 0f);
		if (_clipSeatFixed)
		{
			return Root() + yaw * _clipSeatFromRoot;
		}

		Transform cam = _player.CameraPosition;
		Vector3 eye = cam != null ? cam.position : Root() + Vector3.up * 1.2f;
		Vector3 seat = eye + Quaternion.Euler(FultonClipIn.LookDownPitch, _yaw, 0f) * FultonClipIn.ViewSeat;
		if (Time.time - _poseAt >= ReportAfterSeconds * 0.75f)
		{
			_clipSeatFromRoot = Quaternion.Inverse(yaw) * (seat - Root());
			_clipSeatFixed = true;
		}

		return seat;
	}

	/// <summary>How high the poses off the ground can be held here (less under a roof or a tree).</summary>
	private static float Headroom(Vector3 ground)
	{
		Vector3 from = ground + Vector3.up * 1f;
		if (Physics.SphereCast(from, 0.35f, Vector3.up, out RaycastHit hit, LiftMeters + HeadroomMeters + 1f, FultonSiteValidator.AirObstacleMask,
			    QueryTriggerInteraction.Ignore))
		{
			return Mathf.Clamp(hit.distance - HeadroomMeters, 0f, LiftMeters);
		}

		return LiftMeters;
	}

	/// <summary>The line from the ring toward the aircraft at the held moment (straight up to the balloon before the catch).</summary>
	private Vector3 LineDirection()
	{
		Phase phase = Current();
		if (!phase.Airborne || _plan == null || _dangle == null)
		{
			return Vector3.up;
		}

		System.Numerics.Vector3 ring = _dangle.Sample(phase.Tau).Ring;
		System.Numerics.Vector3 upper = phase.Tau <= _plan.Tuning.TowSeconds
			? _plan.AircraftPointAt(phase.Tau)
			: FultonWinch.Hatch(_plan, _site.Airframe.ReleaseBehindCatch, _site.Airframe.ReleaseAboveCatch, phase.Tau);
		Vector3 d = _site.ToWorldDirection(upper - ring);
		return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.up;
	}

	/// <summary>Once the body is posed, the seated carabiner points up the line (the clip-in pose holds it in the hand instead).</summary>
	private void AimClip()
	{
		if (_harness != null && IsActive && !Current().Clip)
		{
			_harness.AimClip(_harness.LineAttach + LineDirection() * 10f);
		}
	}

	private void Stop(string why, bool alive)
	{
		Player player = _player;
		_player = null;
		try
		{
			_rig?.Stop($"pose lab {why}");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton pose lab: the pose was not handed back cleanly: {ex.Message}");
		}

		_rig = null;
		try
		{
			_tether?.Dispose();
			_harness?.Dispose();
		}
		catch (Exception)
		{
		}

		_tether = null;
		_harness = null;
		try
		{
			bool living = alive && player != null && player.HealthController != null && player.HealthController.IsAlive;
			if (living)
			{
				// Back on the ground where it started, stance and hands as they were.
				_carrier.Carry(_ground);
			}

			_carrier.Release(restoreHands: living);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton pose lab: the player was not released cleanly: {ex.Message}");
		}

		if (ReferenceEquals(Active, this))
		{
			Active = null;
		}

		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton pose lab off ({why}).");
		if (alive)
		{
			Notify("[DEV] Pose lab off.");
		}
	}

	/// <summary>
	/// Everything the review asked to see, in the log: the pose, what is drawn, the camera, the eye,
	/// the hands, the harness's parts, and how near the lens the real skinned body and its gear come.
	/// </summary>
	private void Report()
	{
		if (_rig == null || _player == null)
		{
			return;
		}

		FultonBodyOutput o = _rig.Output;
		Camera camera = Camera.main;
		Vector3 lens = camera != null ? camera.transform.position : Vector3.zero;
		Vector3 ahead = camera != null ? camera.transform.forward : Vector3.forward;
		System.Numerics.Vector3 anchor = _rig.EftAnchorOnHead;
		System.Numerics.Vector3 eye = FultonDangleRig.EyeOnHead;
		Phase phase = Current();
		var sb = new StringBuilder();
		sb.Append($"TSC Fulton pose lab report: {phase.Pose}{(phase.Airborne ? $" ({phase.Tau:0.00} s after the catch)" : string.Empty)}, ");
		sb.Append($"{(_rig.IsOutsideView ? "side view" : "first person")}, point of view {_player.PointOfView}, look {_player.Rotation.x:0}/{_player.Rotation.y:0} degrees.");
		sb.Append($"\n  camera: {FultonRideCamera.Describe(camera)}; the eye on the head ({eye.X:0.000}, {eye.Y:0.000}, {eye.Z:0.000}) m, the camera {FultonDangleRig.Millimetres(_rig.CameraFromEye)} mm from it; ");
		sb.Append($"EFT's camera anchor from the head ({anchor.X:0.000}, {anchor.Y:0.000}, {anchor.Z:0.000}) m (not used);");
		sb.Append($" head turned {o.HeadYaw:0}/{o.HeadPitch:0} degrees, eyes {o.EyeYaw:0}/{o.EyePitch:0}");
		sb.Append(o.ChinStopped ? $", the chin stopped {o.ChinToChest * 100f:0.0} cm in front of what is worn" : string.Empty);
		sb.Append(o.LookLimited ? ", the look held at the edge of its range." : ".");
		sb.Append($"\n  hands: {o.GripErrorLeft * 1000f:0}/{o.GripErrorRight * 1000f:0} mm from their handles as solved, ");
		sb.Append($"{FultonDangleRig.Millimetres(_rig.MeasuredGripLeft)}/{FultonDangleRig.Millimetres(_rig.MeasuredGripRight)} mm on EFT's skeleton as drawn (left/right); ");
		sb.Append($"elbows {o.ElbowLeft:0}/{o.ElbowRight:0}, wrists {o.WristLeft:0}/{o.WristRight:0} degrees.");
		sb.Append($"\n  EFT's camera anchor: {_rig.CameraAnchorChain}; EFT's ribcage turned {_rig.RibcageTurnDegrees:0} degrees from the arms ");
		sb.Append($"(field-of-view compensation, taken out of the pose; the collarbones fit it within {FultonDangleRig.Millimetres(_rig.RibcageTurnMisfit)} mm); ");
		sb.Append($"EFT had the upper arms {FultonDangleRig.Millimetres(_rig.UpperArmMovedLeft)}/{FultonDangleRig.Millimetres(_rig.UpperArmMovedRight)} mm from their places (its first-person shoulders, put back while posed).");
		if (_harness != null)
		{
			sb.Append($"\n  harness: fit {_harness.Fitted}, {_harness.ChestPoints.Length} points of the upper chest; parts from the lens: {_harness.Describe(lens)}.");
		}

		try
		{
			PlayerBody body = _player.PlayerBody;
			sb.Append($"\n  drawn: {DescribeRenders(body)}");
			if (!_rig.IsOutsideView && camera != null)
			{
				sb.Append($"\n  in front of the lens: {NearLens(_player, lens, ahead, camera.nearClipPlane)}");
			}
		}
		catch (Exception ex)
		{
			sb.Append($"\n  (render report failed: {ex.Message})");
		}

		FireSupportPlugin.LogSource?.LogInfo(sb.ToString());
	}

	private static string DescribeRenders(PlayerBody body)
	{
		var sb = new StringBuilder();
		foreach (KeyValuePair<EBodyModelPart, EFT.Visual.LoddedSkin> pair in body.BodySkins)
		{
			if (pair.Value == null || pair.Value._lods == null)
			{
				continue;
			}

			foreach (var lod in pair.Value._lods)
			{
				SkinnedMeshRenderer r = lod != null ? lod.SkinnedMeshRenderer : null;
				if (r != null)
				{
					sb.Append($"{pair.Key} {(r.enabled ? r.shadowCastingMode.ToString() : "off")}; ");
					break;
				}
			}
		}

		foreach (PlayerBody.SlotView view in body.SlotViews.GetValuesEnumerator())
		{
			if (view?.Dresses == null || view.Dresses.Length == 0)
			{
				continue;
			}

			int drawn = 0;
			int total = 0;
			foreach (EFT.Visual.Dress dress in view.Dresses)
			{
				if (dress?.Renderers == null)
				{
					continue;
				}

				foreach (Renderer r in dress.Renderers)
				{
					if (r == null)
					{
						continue;
					}

					total++;
					if (r.enabled && r.gameObject.activeInHierarchy && r.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
					{
						drawn++;
					}
				}
			}

			sb.Append($"{view.EquipmentSlot} {drawn}/{total} drawn; ");
		}

		return sb.ToString();
	}

	/// <summary>
	/// For each drawn renderer of the player (body, gear, harness), skinned meshes baked as posed now:
	/// its nearest point to the lens in front of it, and how many of its points lie less than 5 and 8 cm ahead.
	/// </summary>
	private static string NearLens(Player player, Vector3 lens, Vector3 ahead, float nearClip)
	{
		var sb = new StringBuilder();
		var baked = new Mesh();
		int clipped = 0;
		try
		{
			foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(includeInactive: false))
			{
				if (renderer == null || !renderer.enabled || renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
				{
					continue;
				}

				Vector3[] vertices;
				Transform t = renderer.transform;
				bool skinned = renderer is SkinnedMeshRenderer;
				if (renderer is SkinnedMeshRenderer smr)
				{
					if (smr.sharedMesh == null || !smr.sharedMesh.isReadable)
					{
						continue;
					}

					smr.BakeMesh(baked);
					vertices = baked.vertices;
				}
				else
				{
					MeshFilter filter = renderer.GetComponent<MeshFilter>();
					if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
					{
						continue;
					}

					vertices = filter.sharedMesh.vertices;
				}

				float nearest = float.MaxValue;
				int within5 = 0;
				int within8 = 0;
				Matrix4x4 rigid = t.localToWorldMatrix;
				foreach (Vector3 v in vertices)
				{
					// BakeMesh gives the skinned points without the renderer's scale.
					Vector3 world = skinned ? t.position + t.rotation * v : rigid.MultiplyPoint3x4(v);
					Vector3 d = world - lens;
					float depth = Vector3.Dot(d, ahead);
					if (depth <= 0f)
					{
						continue;
					}

					nearest = Mathf.Min(nearest, d.magnitude);
					if (depth < nearClip)
					{
						clipped++;
					}

					if (depth < 0.05f)
					{
						within5++;
					}

					if (depth < 0.08f)
					{
						within8++;
					}
				}

				if (nearest < 0.5f)
				{
					sb.Append($"{renderer.name} {nearest:0.000} m ({within5} points < 5 cm, {within8} < 8 cm ahead); ");
				}
			}
		}
		finally
		{
			Object.Destroy(baked);
		}

		sb.Append(clipped > 0 ? $"{clipped} points cut by the near plane." : "nothing cut by the near plane.");
		return sb.ToString();
	}

	private static void Notify(string message)
	{
		try
		{
			NotificationManager.DisplayMessageNotification(message, ENotificationDurationType.Default, ENotificationIconType.Default, null);
		}
		catch (Exception)
		{
		}
	}

	private static void Warn(string message)
	{
		try
		{
			NotificationManager.DisplayWarningNotification(message, ENotificationDurationType.Default);
		}
		catch (Exception)
		{
		}
	}

	private readonly struct Phase
	{
		public Phase(FultonBodyPhase pose, float tau, bool airborne, bool clip)
		{
			Pose = pose;
			Tau = tau;
			Airborne = airborne;
			Clip = clip;
		}

		public FultonBodyPhase Pose { get; }
		public float Tau { get; }
		public bool Airborne { get; }
		public bool Clip { get; }
	}
}
