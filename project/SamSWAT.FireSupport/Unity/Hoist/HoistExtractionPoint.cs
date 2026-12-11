using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.UI;
using SamSWAT.FireSupport.ArysReloaded.Utils;
using System;
using System.Threading;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The hoist pickup on the UH-60 extraction (both looks, and the covered extraction). When the
/// helicopter reaches its hover, the crew lowers a cable from the right cabin door to waist height
/// over the ground. The local player clips on at the hook with the interact key ("CLIP ON TO
/// HOIST") and is winched up to the door; EFT's extraction countdown runs on the way up and the
/// extraction is called at the door, through the same endpoint as the ground zone (Fika's extract
/// in a Fika raid, otherwise the session stop). While the hoist works the landing point's ground
/// zone is off; it stays on when the hoist cannot reach the ground. The helicopter keeps its
/// hover while the cable goes down and while it carries the player. Local-player only: in Fika
/// each player has their own hook, and others see the player go up without the cable.
/// </summary>
public sealed class HoistExtractionPoint : MonoBehaviour, IInteractive
{
	private static readonly Vector3 PulleyLocal = new(HoistPolicy.PulleyRight, HoistPolicy.PulleyUp, HoistPolicy.PulleyForward);

	/// <summary>The hook starts this far under the pulley before the cable pays out.</summary>
	private const float StartDepth = 0.3f;

	private static HoistExtractionPoint s_current;

	private readonly HoistPlayerCarrier _carrier = new();
	private GameWorld _world;
	private Player _player;
	private Transform _aircraft;
	private Transform _body;
	private Collider _groundZone;
	private CancellationToken _cancellation;
	private HoistVisual _visual;
	private System.Random _random;
	private HoistPhase _phase = HoistPhase.Closed;
	private float _phaseTime;
	private float _groundY;
	private float _restDepth;
	private float _extractSeconds;
	private float _depth;
	private float _swingX, _swingZ, _swingVelocityX, _swingVelocityZ;
	private float _nextGustAt;
	private float _hookYaw;
	private Vector3 _clipRoot;
	private Vector3 _clipOffset;
	private Vector3 _takeUpFrom;
	private float _liftStartDepth;
	private float _liftLength;
	private float _liftSeconds;
	private Vector3 _lastPulley;
	private Vector3 _forward = Vector3.forward;
	private bool _nearHook;
	private float _heldSeconds;
	private bool _pickedUp;
	private bool _carryAtTop;
	private BattleUIPanelExitTrigger _panel;
	private float _panelEndsAt;
	private int _panelShownAgain;
	private bool _shutDown;
	private HoistBodyRig _rig;
	private HoistHang _hang;
	private Vector3 _takeUpTo;
	private Vector3 _rideHookTop;
	private bool _clipping;
	private HoistClipOnTimings _clipTimings = HoistClipOnTimings.Default;
	private bool _clicked;
	private bool _pullFromSet;
	private Vector3 _pullFrom;
	private bool _settleFromSet;
	private Vector3 _settleFrom;
	private bool _letGo;
	private float _letGoAt;
	private HoistClipOnFrame _letGoFrom;
	private Vector3 _letGoHook;

	public string Description => "HoistExtractionPoint";

	internal HoistPhase Phase => _phase;

	/// <summary>
	/// The helicopter keeps its hover while the cable goes down, while it carries the player, and
	/// while it holds the player at the door until the raid ends.
	/// </summary>
	internal bool HoldsDeparture => !_shutDown && HoistPolicy.HoldsDeparture(_phase, _heldSeconds, HoldingAtDoor);

	private bool HoldingAtDoor => _carryAtTop && _carrier.IsAcquired;

	/// <summary>The player reached the door and the extraction was called.</summary>
	internal bool HasPickedUp => _pickedUp;

	/// <summary>The hoist whose hook waits for <paramref name="player"/>, with the player in reach; else null.</summary>
	internal static HoistExtractionPoint WaitingFor(Player player)
	{
		HoistExtractionPoint current = s_current;
		return current != null && current.CanClipOn(player) ? current : null;
	}

	/// <summary>
	/// Puts a hoist on the landing point the UH-60 just made at its hover, when the setting is on and
	/// this PC has a living local player. False keeps the ground zone as before: the hoist is off, the
	/// helicopter's body bone is missing, or the cable cannot reach the ground at the landing point
	/// (the player gets a notice for that).
	/// </summary>
	internal static bool TryAttach(
		GameObject landingPoint,
		Transform aircraft,
		float extractTimeSeconds,
		CancellationToken cancellationToken)
	{
		if (landingPoint == null || aircraft == null || cancellationToken.IsCancellationRequested ||
		    !(PluginSettings.HoistPickup?.Value ?? true))
		{
			return false;
		}

		try
		{
			GameWorld world = Singleton<GameWorld>.Instance;
			Player player = world != null ? world.MainPlayer : null;
			if (player == null || !player.IsYourPlayer || !world.IsMainPlayerAlive())
			{
				// No living local player here (a dedicated host): the ground zone as before.
				return false;
			}

			Transform body = FindBody(aircraft);
			if (body == null)
			{
				FireSupportPlugin.LogSource?.LogWarning(
					$"TSC hoist: the helicopter has no {HoistPolicy.BodyBoneName} bone; the ground zone is used.");
				return false;
			}

			Vector3 pulley = body.TransformPoint(PulleyLocal);
			if (!TryFindGround(pulley, aircraft, out float groundY, out string reason) ||
			    !HoistPolicy.TryAcceptGround(pulley.y, groundY, aircraft.position.y, out _, out reason))
			{
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC hoist not lowered ({reason}); the ground zone is used. The pulley is " +
					$"{pulley.y - aircraft.position.y:0.0} m above the landing point.");
				Notify("TSC: The hoist cannot reach the ground here. Stand in the landing zone under the helicopter to extract.");
				return false;
			}

			HoistExtractionPoint point = landingPoint.AddComponent<HoistExtractionPoint>();
			if (!point.Begin(world, player, aircraft, body, groundY, extractTimeSeconds, cancellationToken,
				    landingPoint.GetComponent<Collider>()))
			{
				Destroy(point);
				Notify("TSC: The hoist is not available. Stand in the landing zone under the helicopter to extract.");
				return false;
			}

			return true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogError($"TSC hoist could not start; the ground zone is used. {ex}");
			return false;
		}
	}

	/// <summary>
	/// Decodes the hoist's props (the hoist unit, the hook block and the harness) now, when the hoist is on: their
	/// textures take a moment, which is hidden while the raid loads but would stall the hover.
	/// </summary>
	internal static void PreloadProps()
	{
		if (PluginSettings.HoistPickup?.Value ?? true)
		{
			HoistPropLibrary.Preload();
			if ((PluginSettings.HoistHarnessPose?.Value ?? true) && (PluginSettings.HoistVersion2?.Value ?? true))
			{
				HoistPropLibrary.Preload(v2: true);
			}
		}
	}

	/// <summary>At the raid's end: hands the player back without moving them and removes the hoist.</summary>
	internal static void ResetForRaidBoundary(string reason)
	{
		HoistExtractionPoint current = s_current;
		s_current = null;
		try
		{
			current?.EndForRaid(reason);
		}
		finally
		{
			HoistPlayerControl.Reset();
		}
	}

	/// <summary>Whether <paramref name="player"/> can clip on now: the hook waits and is in reach.</summary>
	internal bool CanClipOn(Player player)
	{
		if (_shutDown || _phase != HoistPhase.Ready || player == null || !ReferenceEquals(player, _player) ||
		    _carrier.IsAcquired || player.HealthController == null || !player.HealthController.IsAlive)
		{
			return false;
		}

		Vector3 hookBottom = HookTop(Pulley) + Vector3.down * HoistVisual.HookLength;
		Vector3 feet = player.Position;
		float across = new Vector2(hookBottom.x - feet.x, hookBottom.z - feet.z).magnitude;
		return HoistPolicy.IsWithinClipReach(across, hookBottom.y - (feet.y + HoistPolicy.WaistHeight));
	}

	/// <summary>The "CLIP ON TO HOIST" interaction.</summary>
	internal void TryClipOn(Player player)
	{
		try
		{
			if (!CanClipOn(player))
			{
				return;
			}

			if (!_carrier.TryAcquire(player, out string error))
			{
				FireSupportPlugin.LogSource?.LogInfo($"TSC hoist clip-on refused: {error}.");
				Notify($"TSC: You cannot clip on now: {error}.");
				return;
			}

			Vector3 pulley = Pulley;
			_clipRoot = player.Position;
			_takeUpFrom = HookTop(pulley);
			_forward = FlatForward(player, _forward);
			_nearHook = false;
			_takeUpTo = StartRide(player);
			_rideHookTop = _takeUpFrom;
			SetPhase(HoistPhase.TakingUp);
			BeginClipOn();
			if (!_clipping)
			{
				// No posed body (the pose is off or this skeleton is not EFT's): clipped on at once, as before.
				Clicked();
			}

			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC hoist: {(_clipping ? $"clip-on started ({_clipTimings.ClipEnd:0.00}s to the click, {_clipTimings.Total:0.00}s in all)" : "clipped on")} " +
				$"{Horizontal(_clipRoot - pulley):0.0} m from under the pulley, {pulley.y - _clipRoot.y:0.0} m below it.");
			player.SearchForInteractions();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogError($"TSC hoist clip-on failed: {ex}");
			SetDown("an error", giveGroundZoneBack: true);
		}
	}

	private bool Begin(
		GameWorld world,
		Player player,
		Transform aircraft,
		Transform body,
		float groundY,
		float extractTimeSeconds,
		CancellationToken cancellationToken,
		Collider groundZone)
	{
		_world = world;
		_player = player;
		_aircraft = aircraft;
		_body = body;
		_groundY = groundY;
		_extractSeconds = extractTimeSeconds;
		_cancellation = cancellationToken;
		_groundZone = groundZone;
		_random = new System.Random(Environment.TickCount);
		try
		{
			_visual = HoistVisual.Create(body, PulleyLocal);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogError($"TSC hoist could not be built; the ground zone is used. {ex}");
			return false;
		}

		if (_groundZone != null)
		{
			// Before the first physics step: the ground timer must not start under a working hoist.
			_groundZone.enabled = false;
		}

		HoistExtractionPoint previous = s_current;
		s_current = this;
		if (previous != null && previous != this)
		{
			previous.Shutdown("a newer hoist took over");
		}

		Vector3 pulley = Pulley;
		_lastPulley = pulley;
		_restDepth = RestDepth(pulley);
		_depth = StartDepth;
		SetPhase(HoistPhase.Lowering);
		_visual.SetMotor(true, 1f);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC hoist: lowering {_restDepth - StartDepth:0.0} m of cable in {HoistPolicy.LowerSeconds(_restDepth - StartDepth):0.0}s. " +
			$"The pulley is {pulley.y - aircraft.position.y:0.0} m above the landing point and " +
			$"{Horizontal(pulley - aircraft.position):0.0} m from it; the ground under it is " +
			$"{groundY - aircraft.position.y:+0.0;-0.0} m from the landing point's level.");
		return true;
	}

	private Vector3 Pulley => _body != null ? _body.TransformPoint(PulleyLocal) : _lastPulley;

	private void Update()
	{
		if (_shutDown || _phase == HoistPhase.Closed)
		{
			return;
		}

		try
		{
			float dt = Time.deltaTime;
			if (_player == null || _player.HealthController == null || !_player.HealthController.IsAlive)
			{
				PlayerDied();
				return;
			}

			if (_cancellation.IsCancellationRequested || _aircraft == null || !_aircraft.gameObject.activeInHierarchy ||
			    _body == null || _world == null || !_world.IsMainPlayerAlive())
			{
				Shutdown("the extraction was cancelled");
				return;
			}

			Vector3 pulley = Pulley;
			if (Vector3.Distance(pulley, _lastPulley) > Mathf.Max(1.5f, dt * HoistPolicy.MaxPulleySpeed))
			{
				_lastPulley = pulley;
				Shutdown("the helicopter moved away");
				return;
			}

			_lastPulley = pulley;
			_phaseTime += dt;
			if (HoistPolicy.HoldsDeparture(_phase, 0f, HoldingAtDoor))
			{
				_heldSeconds += dt;
			}

			switch (_phase)
			{
				case HoistPhase.Lowering:
					TickLowering(pulley, dt);
					break;
				case HoistPhase.Ready:
					TickReady(pulley, dt);
					break;
				case HoistPhase.TakingUp:
					TickTakeUp(pulley, dt);
					break;
				case HoistPhase.Lifting:
					TickLift(pulley, dt);
					break;
				case HoistPhase.Aboard:
					TickAboard(pulley, dt);
					break;
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogError($"TSC hoist failed: {ex}");
			SetDown("an error", giveGroundZoneBack: true);
		}
	}

	private void LateUpdate()
	{
		if (_shutDown || _visual == null || _phase == HoistPhase.Closed)
		{
			return;
		}

		try
		{
			Vector3 pulley = Pulley;
			Vector3? camera = CameraPosition();
			switch (_phase)
			{
				case HoistPhase.Lowering:
				case HoistPhase.Ready:
					_hookYaw += 12f * Time.deltaTime;
					_visual.Draw(pulley, HookTop(pulley), _hookYaw, camera, false);
					break;
				case HoistPhase.TakingUp:
					_visual.Draw(pulley, _rideHookTop, RiderYaw(), camera, true);
					break;
				case HoistPhase.Lifting:
				case HoistPhase.Aboard:
					if (_carrier.IsAcquired)
					{
						if (_rig == null)
						{
							// Standing on the hook, the body turns with the look and the ring with it.
							_forward = FlatForward(_player, _forward);
						}

						_visual.Draw(pulley, _rideHookTop, RiderYaw(), camera, true);
					}
					else
					{
						StopRig("the player is no longer carried");
						_visual.Draw(pulley, pulley + Vector3.down * HoistPolicy.TopGap, _hookYaw, camera, false);
					}

					break;
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist draw failed: {ex.Message}");
		}
	}

	private void TickLowering(Vector3 pulley, float dt)
	{
		_restDepth = RestDepth(pulley);
		float length = Mathf.Max(0f, _restDepth - StartDepth);
		_depth = StartDepth + HoistPolicy.LoweredLength(_phaseTime, length);
		TickSwing(dt, 0.08f);
		if (_phaseTime < HoistPolicy.LowerSeconds(length))
		{
			return;
		}

		_depth = _restDepth;
		SetPhase(HoistPhase.Ready);
		_visual?.SetMotor(false, 1f);
		HoistSounds.PlayOnce(_visual != null ? _visual.SoundHost : gameObject, HoistSounds.Stop, 0.5f, 2f, 40f);
		Notify("TSC: The hoist is down. Go to the hook and use your interact key to clip on.");
		FireSupportPlugin.LogSource?.LogInfo($"TSC hoist: the hook waits {_depth:0.0} m under the pulley.");
		UpdateReach();
	}

	private void TickReady(Vector3 pulley, float dt)
	{
		// The crew keeps the hook at waist height while the helicopter rises and sinks in its hover.
		_restDepth = RestDepth(pulley);
		_depth = Mathf.MoveTowards(_depth, _restDepth, 1.5f * dt);
		TickSwing(dt, 0.08f);
		UpdateReach();
	}

	private void TickTakeUp(Vector3 pulley, float dt)
	{
		_carrier.Carry(_clipRoot);
		if (_clipping)
		{
			// The clip-on: reach, grab, pull to the chest, clip in, then the cable takes the weight (HoistClipOn).
			if (TickClipOn(pulley, dt))
			{
				return;
			}
		}
		else
		{
			// The cable takes up the slack: the hook comes to the chest, and in the harness pose lifts the feet just off the ground.
			float u = Mathf.Clamp01(_phaseTime / HoistPolicy.TakeUpSeconds);
			_rideHookTop = Vector3.Lerp(_takeUpFrom, _takeUpTo, u * u * (3f - 2f * u));
			_rig?.SetRide(_rideHookTop, CableUp(pulley, _rideHookTop));
			if (_phaseTime < HoistPolicy.TakeUpSeconds)
			{
				return;
			}
		}

		// The cable has the weight: the lift starts from where the take-up left the hook.
		Vector3 hookTop = _takeUpTo;
		_liftStartDepth = Mathf.Max(HoistPolicy.TopGap, pulley.y - hookTop.y);
		_liftLength = Mathf.Max(0f, _liftStartDepth - HoistPolicy.TopGap);
		_liftSeconds = HoistPolicy.LiftSeconds(_liftLength, _extractSeconds);
		_clipOffset = Vector3.ProjectOnPlane(hookTop - pulley, Vector3.up);
		_swingX = _clipOffset.x * HoistPolicy.SwingFromOffset;
		_swingZ = _clipOffset.z * HoistPolicy.SwingFromOffset;
		_swingVelocityX = 0f;
		_swingVelocityZ = 0f;
		_depth = _liftStartDepth;
		SetPhase(HoistPhase.Lifting);
		_visual?.SetMotor(true, 0.92f);
		_carrier.Shake(0.35f);
		ShowCountdown(_liftSeconds);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC hoist: winching {_liftLength:0.0} m in {_liftSeconds:0.0}s " +
			$"({(_liftSeconds > 0f ? _liftLength / _liftSeconds : 0f):0.0} m/s; extraction time {_extractSeconds:0.0}s).");
	}

	/// <summary>Starts the timed clip-on when the body is posed (the rig runs); its beats come from the settings.</summary>
	private void BeginClipOn()
	{
		_clipping = false;
		_clicked = false;
		_pullFromSet = false;
		_settleFromSet = false;
		_letGo = false;
		if (_rig == null || !_rig.IsRunning)
		{
			return;
		}

		_clipTimings = new HoistClipOnTimings(
			PluginSettings.HoistClipOnReach?.Value ?? HoistClipOn.ReachSeconds,
			PluginSettings.HoistClipOnGrab?.Value ?? HoistClipOn.GrabSeconds,
			PluginSettings.HoistClipOnPull?.Value ?? HoistClipOn.PullSeconds,
			PluginSettings.HoistClipOnClip?.Value ?? HoistClipOn.ClipSeconds,
			PluginSettings.HoistClipOnSettle?.Value ?? HoistClipOn.SettleSeconds);
		// A hook hanging far off takes longer to swing in to the hand (HoistClipOn.HookSwingSpeed).
		Vector3 hanging = HookTop(Pulley);
		Vector3 reach = ToUnity(HoistClipOn.ReachSpot(ToNumerics(_clipRoot), ToNumerics(hanging), ToNumerics(_forward)));
		_clipTimings = _clipTimings.ForHookAt(Vector3.Distance(hanging, reach));
		_clipping = true;
		_rig.SetClipOn(HoistClipOn.At(0f, _clipTimings));
		HoistPlayerControl.ArmCancel(true);
	}

	/// <summary>
	/// One frame of the clip-on: where the hook is (hanging and swung in to the hand, pulled to the chest on a bow, pushed into
	/// the link, then lifted by the cable as the body settles) and how far the hands and body are (HoistClipOn). True while it
	/// runs; false once it is over and the winch can lift.
	/// </summary>
	private bool TickClipOn(Vector3 pulley, float dt)
	{
		if (_rig == null || !_rig.IsRunning)
		{
			// The pose stopped by itself: the take-up goes on without hands, from where the hook is.
			_clipping = false;
			_letGo = false;
			HoistPlayerControl.ArmCancel(false);
			StopRig("the pose stopped during the clip-on");
			if (!_clicked)
			{
				Clicked();
			}

			_takeUpFrom = _rideHookTop;
			SetPhase(HoistPhase.TakingUp);
			return true;
		}

		// Until the hand has it the hook hangs on its cable, swinging a little in the rotor wash.
		TickSwing(dt, 0.03f);
		Vector3 hanging = HookTop(pulley);
		HoistClipOnFrame f;
		if (_letGo)
		{
			// Let go: the hand opens and goes back to EFT's arm; the hook swings back under the cable.
			f = HoistClipOn.LetGo(_phaseTime - _letGoAt, _letGoFrom);
			float back = HoistClipOn.Smoother((_phaseTime - _letGoAt) / HoistClipOn.LetGoSeconds);
			_rideHookTop = Vector3.Lerp(_letGoHook, hanging, back);
			_rig.SetRide(_rideHookTop, CableUp(pulley, _rideHookTop));
			_rig.SetClipOn(f);
			if (f.Phase == HoistClipOnPhase.Done)
			{
				FinishLetGo();
			}

			return true;
		}

		f = HoistClipOn.At(_phaseTime, _clipTimings);
		if (!f.Clipped && HoistPlayerControl.TakeCancel())
		{
			BeginLetGo(f);
			return true;
		}

		Vector3 chest = _clipRoot + Vector3.up * 1.3f;
		Vector3 link = _rig.LiveRing ?? (chest + _forward * 0.3f);
		Vector3 up = (pulley - link).sqrMagnitude > 1e-4f ? (pulley - link).normalized : Vector3.up;
		Vector3 linkHookTop = link + up * HoistBodyPose.RingBelowHookTop;
		Vector3 hook;
		switch (f.Phase)
		{
			case HoistClipOnPhase.Reach:
			case HoistClipOnPhase.Grab:
				Vector3 reach = ToUnity(HoistClipOn.ReachSpot(ToNumerics(_clipRoot), ToNumerics(hanging), ToNumerics(_forward)));
				hook = Vector3.Lerp(hanging, reach, f.HookIn);
				break;
			case HoistClipOnPhase.Pull:
				if (!_pullFromSet)
				{
					_pullFrom = _rideHookTop;
					_pullFromSet = true;
				}

				hook = ToUnity(HoistClipOn.PullPath(ToNumerics(_pullFrom), ToNumerics(linkHookTop), f.Pull));
				break;
			case HoistClipOnPhase.Clip:
				hook = ToUnity(HoistClipOn.Pushed(ToNumerics(linkHookTop), ToNumerics(chest), f.Push));
				break;
			default:
				// Clipped: the cable takes the weight and lifts the hook (and the body with it) to the hang.
				if (!_settleFromSet)
				{
					_settleFrom = _rideHookTop;
					_settleFromSet = true;
				}

				hook = Vector3.Lerp(_settleFrom, _takeUpTo, f.Settle);
				break;
		}

		_rideHookTop = hook;
		_rig.SetRide(hook, CableUp(pulley, hook));
		if (f.Clipped && !_clicked)
		{
			HoistPlayerControl.ArmCancel(false);
			Clicked();
		}

		if (f.Phase != HoistClipOnPhase.Done)
		{
			_rig.SetClipOn(f);
			return true;
		}

		// Settled: the rig's own clock has the body fully in the pose from here; the winch lifts from the hang.
		_clipping = false;
		_rig.SetClipOn(null);
		return false;
	}

	/// <summary>The hook clicks into the harness's link.</summary>
	private void Clicked()
	{
		_clicked = true;
		HoistSounds.PlayOnce(_visual != null ? _visual.SoundHost : gameObject, HoistSounds.Click, 0.9f, 1.5f, 25f);
		Notify("TSC: Clipped on. Hold on, the crew is winching you up.");
		FireSupportPlugin.LogSource?.LogInfo("TSC hoist: the hook clicked into the harness; the cable takes the weight.");
	}

	/// <summary>The player let go before the click (a move key or jump): the hands go back over a moment, then the hook waits again.</summary>
	private void BeginLetGo(HoistClipOnFrame from)
	{
		_letGo = true;
		_letGoAt = _phaseTime;
		_letGoFrom = from;
		_letGoHook = _rideHookTop;
		HoistPlayerControl.ArmCancel(false);
		FireSupportPlugin.LogSource?.LogInfo($"TSC hoist: the player let go of the hook during the clip-on ({from.Phase}).");
	}

	private void FinishLetGo()
	{
		_letGo = false;
		_clipping = false;
		ReleaseRider(true, _clipRoot, "the player let go of the hook");
		SetPhase(HoistPhase.Ready);
		_nearHook = false;
		Notify("TSC: You let go of the hook. Use your interact key to clip on again.");
		UpdateReach();
	}

	private void TickLift(Vector3 pulley, float dt)
	{
		float lifted = HoistPolicy.LiftedLength(_phaseTime, _liftLength, _liftSeconds);
		_depth = _liftStartDepth - lifted;
		TickSwing(dt, 0.05f);
		float centring = HoistPolicy.CentringLeft(_phaseTime, _liftSeconds);
		Vector3 offset = _clipOffset * ((1f - HoistPolicy.SwingFromOffset) * centring) + new Vector3(_swingX, 0f, _swingZ);
		Vector3 hookTop = pulley + Vector3.down * _depth + offset;
		Ride(pulley, hookTop);
		KeepCountdown();
		if (_phaseTime >= _liftSeconds)
		{
			Arrive(pulley);
		}
	}

	private void Arrive(Vector3 pulley)
	{
		SetPhase(HoistPhase.Aboard);
		_pickedUp = true;
		_visual?.SetMotor(false, 1f);
		HoistSounds.PlayOnce(_visual != null ? _visual.SoundHost : gameObject, HoistSounds.Stop, 0.8f, 2f, 40f);
		ClosePanel();
		Player player = _player;
		bool viaFika = false;
		try
		{
			viaFika = FireSupportExtraction.TryOverrideExtract(player, HoistPolicy.ExitName);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist: the Fika extraction failed; the session stop is used. {ex.Message}");
		}

		if (viaFika)
		{
			// Fika's extract moves the player itself: never carry them after it.
			ReleaseRider(false, null, "extracted through Fika");
			_carryAtTop = false;
			FireSupportPlugin.LogSource?.LogInfo("TSC hoist: at the door; extracted through Fika.");
			return;
		}

		if (Singleton<AbstractGame>.Instance is ISessionStopper sessionStopper)
		{
			_carryAtTop = true;
			FireSupportPlugin.LogSource?.LogInfo("TSC hoist: at the door; stopping the session as Survived.");
			sessionStopper.StopSession(player.ProfileId, ExitStatus.Survived, HoistPolicy.ExitName);
			return;
		}

		FireSupportPlugin.LogSource?.LogWarning("TSC hoist: at the door, but this game mode has no extraction endpoint.");
		SetDown("the extraction could not be called");
	}

	private void TickAboard(Vector3 pulley, float dt)
	{
		if (!_carryAtTop || !_carrier.IsAcquired)
		{
			return;
		}

		// Held at the door until the raid ends, so the player cannot fall during EFT's end of raid.
		TickSwing(dt, 0f);
		Ride(pulley, pulley + Vector3.down * HoistPolicy.TopGap + new Vector3(_swingX, 0f, _swingZ));
		if (_phaseTime > HoistPolicy.AboardTimeoutSeconds)
		{
			FireSupportPlugin.LogSource?.LogWarning(
				$"TSC hoist: the raid still runs {HoistPolicy.AboardTimeoutSeconds:0}s after the extraction at the door; the player is set down.");
			SetDown("the raid did not end");
		}
	}

	private void TickSwing(float dt, float gust)
	{
		if (Time.time >= _nextGustAt)
		{
			// Rotor wash: small random pushes on the hook.
			_nextGustAt = Time.time + 0.6f + (float)_random.NextDouble() * 0.8f;
			_swingVelocityX += ((float)_random.NextDouble() * 2f - 1f) * gust;
			_swingVelocityZ += ((float)_random.NextDouble() * 2f - 1f) * gust;
		}

		HoistPolicy.StepSwing(ref _swingX, ref _swingZ, ref _swingVelocityX, ref _swingVelocityZ, _depth, dt);
	}

	private void UpdateReach()
	{
		bool near = CanClipOn(_player);
		if (near == _nearHook)
		{
			return;
		}

		_nearHook = near;
		try
		{
			_player?.SearchForInteractions();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist could not refresh the interaction prompt: {ex.Message}");
		}
	}

	private void PlayerDied()
	{
		FireSupportPlugin.LogSource?.LogInfo($"TSC hoist: the player died ({_phase}); the hook reels in.");
		ClosePanel();
		ReleaseRider(false, null, "the player died");
		Retract();
	}

	/// <summary>
	/// Ends the pickup early: a carried player is set down on the ground below and the hook reels in.
	/// With <paramref name="giveGroundZoneBack"/> (a fault while the helicopter stays) the ground zone
	/// under the helicopter works again.
	/// </summary>
	private void SetDown(string reason, bool giveGroundZoneBack = false)
	{
		ClosePanel();
		if (_carrier.IsAcquired)
		{
			Vector3 at = GroundBelow(_carrier.LastRoot);
			ReleaseRider(true, at, "set down");
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist: the pickup stopped ({reason}); the player was set down.");
			Notify($"TSC: The hoist pickup stopped ({reason}). You were set down.");
		}

		Retract(giveGroundZoneBack);
	}

	private void Shutdown(string reason)
	{
		if (_shutDown)
		{
			return;
		}

		if (_phase == HoistPhase.TakingUp || _phase == HoistPhase.Lifting ||
		    (_phase == HoistPhase.Aboard && _carrier.IsAcquired && !_carryAtTop))
		{
			SetDown(reason);
		}
		else if (_phase == HoistPhase.Aboard)
		{
			// After the extraction call the player is never moved again.
			ReleaseRider(false, null, reason);
			Retract();
		}
		else
		{
			ClosePanel();
			if (_phase != HoistPhase.Closed && _phase != HoistPhase.Retracting)
			{
				FireSupportPlugin.LogSource?.LogInfo($"TSC hoist: the hook reels in ({reason}).");
			}

			Retract();
		}

		_shutDown = true;
		if (s_current == this)
		{
			s_current = null;
		}

		if (_nearHook)
		{
			_nearHook = false;
			try
			{
				_player?.SearchForInteractions();
			}
			catch (Exception)
			{
				// The prompt refreshes itself on the next look change.
			}
		}
	}

	private void EndForRaid(string reason)
	{
		_shutDown = true;
		ClosePanel();
		ReleaseRider(false, null, reason);
		if (_visual != null)
		{
			_visual.Dispose();
			_visual = null;
		}

		_phase = HoistPhase.Closed;
		FireSupportPlugin.LogSource?.LogInfo($"TSC hoist removed ({reason}).");
	}

	private void Retract(bool giveGroundZoneBack = false)
	{
		if (_visual != null && _phase == HoistPhase.TakingUp)
		{
			// The hook was in the hand or at the chest: it reels in from there, not from where it hung before.
			Vector3 pulley = Pulley;
			_depth = Mathf.Max(0.3f, pulley.y - _rideHookTop.y);
			_swingX = _rideHookTop.x - pulley.x;
			_swingZ = _rideHookTop.z - pulley.z;
		}

		if (_visual != null)
		{
			Vector3 offset = new(_swingX, 0f, _swingZ);
			_visual.BeginRetract(_phase == HoistPhase.Aboard ? HoistPolicy.TopGap : _depth, offset);
			_visual = null;
		}

		if (giveGroundZoneBack && !_pickedUp && _groundZone != null && !_cancellation.IsCancellationRequested)
		{
			// The hoist ended without a pickup while the helicopter is still here: the ground zone
			// under it works again, as without the hoist.
			try
			{
				_groundZone.enabled = true;
			}
			catch (Exception)
			{
				// The landing point is going away with the helicopter.
			}
		}

		SetPhase(HoistPhase.Closed);
	}

	private void OnDisable()
	{
		Shutdown("the helicopter left");
	}

	private void OnDestroy()
	{
		Shutdown("the helicopter left");
		if (s_current == this)
		{
			s_current = null;
		}
	}

	private void SetPhase(HoistPhase phase)
	{
		_phase = phase;
		_phaseTime = 0f;
	}

	private float RestDepth(Vector3 pulley)
	{
		float depth = pulley.y - (_groundY + HoistPolicy.HookRestHeight + HoistVisual.HookLength);
		return Mathf.Clamp(depth, StartDepth, HoistPolicy.MaxCable);
	}

	private Vector3 HookTop(Vector3 pulley)
	{
		return pulley + Vector3.down * _depth + new Vector3(_swingX, 0f, _swingZ);
	}

	/// <summary>
	/// Starts the harness pose when the setting has it on and this body's skeleton fits (HoistBodyRig), and returns where
	/// the hook's top goes at the end of the take-up: in the pose, the ring just high enough for the feet to clear the
	/// ground over where the player stands; standing on the hook (as before), at the chest.
	/// </summary>
	private Vector3 StartRide(Player player)
	{
		StopRig("a new clip-on");
		_hang = default;
		if (PluginSettings.HoistHarnessPose?.Value ?? true)
		{
			float lean = PluginSettings.HoistLeanBack?.Value ?? HoistBodyPose.DefaultLean;
			HoistBalance? v2 = null;
			HoistGunProp gun = null;
			if (PluginSettings.HoistVersion2?.Value ?? true)
			{
				// v2 gun hold: the gun in the hands stays in the right hand and the left takes the hook (when the copy is made).
				if (PluginSettings.HoistGunHold?.Value ?? true)
				{
					gun = HoistGunProp.TryCreate(player);
				}

				// v2: the body balances under the hook (with the gun's weight in the right hand); the lean comes from the balance.
				HoistBalance balance = HoistBodyPoseV2.Balance(gun != null ? HoistHandHold.GunRight : HoistHandHold.CableRight);
				if (!balance.IsValid && gun != null)
				{
					FireSupportPlugin.LogSource?.LogWarning("TSC hoist gun hold: the balance with the gun could not be worked out; the gun stays put away.");
					gun.Dispose();
					gun = null;
					balance = HoistBodyPoseV2.Balance();
				}

				if (balance.IsValid)
				{
					v2 = balance;
				}
				else
				{
					FireSupportPlugin.LogSource?.LogWarning("TSC hoist body: the v2 balance could not be worked out; the original pose is used.");
				}
			}

			HoistHang hang = v2.HasValue ? HoistBodyPoseV2.Hang(v2.Value) : HoistBodyPose.Hang(lean);
			if (hang.IsValid)
			{
				_hang = hang;
				_rig = HoistBodyRig.Start(player, lean, Yaw(_forward), HoistPolicy.TakeUpSeconds, v2, v2.HasValue ? gun : null);
			}
			else
			{
				FireSupportPlugin.LogSource?.LogWarning("TSC hoist body: the harness pose could not be worked out; the rider hangs standing.");
			}

			if (gun != null && (_rig == null || !_rig.HoldsGun))
			{
				// No rig took the gun: it stays put away.
				gun.Dispose();
			}
		}

		if (_rig == null)
		{
			return RideHookTop(_clipRoot);
		}

		Vector3 ring = ToUnity(HoistBodyPose.RingOverFeet(ToNumerics(_clipRoot), _rig.BodyYaw, _hang));
		return ring + Vector3.up * HoistBodyPose.RingBelowHookTop;
	}

	/// <summary>Carries the rider for the hook's top at <paramref name="hookTop"/>, and poses the body on it.</summary>
	private void Ride(Vector3 pulley, Vector3 hookTop)
	{
		_rideHookTop = hookTop;
		if (_rig != null && !_rig.IsRunning)
		{
			// The pose stopped by itself (a failure): the rider hangs standing from here on.
			StopRig("the pose stopped");
		}

		if (_rig != null)
		{
			Vector3 up = CableUp(pulley, hookTop);
			_rig.SetRide(hookTop, up);
			Vector3 ring = hookTop - up * HoistBodyPose.RingBelowHookTop;
			_carrier.Carry(ToUnity(HoistBodyPose.FeetUnderRing(ToNumerics(ring), _rig.BodyYaw, _hang)));
			return;
		}

		Vector3 right = Vector3.Cross(Vector3.up, _forward);
		_carrier.Carry(hookTop -
		               Vector3.up * (HoistVisual.HookLength + HoistPolicy.ChestRingHeight) -
		               _forward * HoistPolicy.ChestRingForward -
		               right * HoistPolicy.ChestRingRight);
	}

	/// <summary>Which way the cable goes up from the hook's top (to where it leaves the pulley).</summary>
	private static Vector3 CableUp(Vector3 pulley, Vector3 hookTop)
	{
		Vector3 along = pulley + Vector3.down * HoistVisual.CableBelowPulley - hookTop;
		return along.sqrMagnitude > 1e-4f ? along.normalized : Vector3.up;
	}

	/// <summary>The way the rider faces: the posed body's, else the look's (the hook is turned with it).</summary>
	private float RiderYaw()
	{
		return _rig != null && _rig.IsRunning ? _rig.BodyYaw : Yaw(_forward);
	}

	/// <summary>Stops the harness pose (EFT's own pose, rendering and camera come back), if it runs.</summary>
	private void StopRig(string why)
	{
		HoistBodyRig rig = _rig;
		_rig = null;
		if (rig == null)
		{
			return;
		}

		try
		{
			rig.Stop(why);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body could not be stopped cleanly: {ex.Message}");
		}
	}

	/// <summary>Lets go of the rider: the pose first, then the carry (with the hands back, set down at <paramref name="setDownAt"/>).</summary>
	private void ReleaseRider(bool restoreHands, Vector3? setDownAt, string why)
	{
		_clipping = false;
		_letGo = false;
		StopRig(why);
		_carrier.Release(restoreHands, setDownAt);
	}

	private static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.x, v.y, v.z);

	private static Vector3 ToUnity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

	/// <summary>Where the hook's top is while it is clipped to the chest of a player standing at <paramref name="feet"/>.</summary>
	private Vector3 RideHookTop(Vector3 feet)
	{
		Vector3 right = Vector3.Cross(Vector3.up, _forward);
		return feet +
		       Vector3.up * (HoistPolicy.ChestRingHeight + HoistVisual.HookLength) +
		       _forward * HoistPolicy.ChestRingForward +
		       right * HoistPolicy.ChestRingRight;
	}

	private Vector3? CameraPosition()
	{
		try
		{
			Vector3? view = _rig?.ViewPosition;
			if (view.HasValue)
			{
				return view;
			}

			Transform camera = _player != null ? _player.CameraPosition : null;
			return camera != null ? camera.position : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static Vector3 FlatForward(Player player, Vector3 fallback)
	{
		try
		{
			Transform camera = player != null ? player.CameraPosition : null;
			if (camera != null)
			{
				Vector3 flat = Vector3.ProjectOnPlane(camera.forward, Vector3.up);
				if (flat.sqrMagnitude > 1e-4f)
				{
					return flat.normalized;
				}
			}
		}
		catch (Exception)
		{
			// Keep the last direction.
		}

		return fallback;
	}

	private static float Yaw(Vector3 forward)
	{
		return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
	}

	private static float Horizontal(Vector3 vector)
	{
		return new Vector2(vector.x, vector.z).magnitude;
	}

	private Vector3 GroundBelow(Vector3 point)
	{
		try
		{
			if (Physics.Raycast(point + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 80f,
				    LayersMaskController.TerrainLowPoly, QueryTriggerInteraction.Ignore))
			{
				return hit.point;
			}
		}
		catch (Exception)
		{
			// Fall back to the ground under the hoist.
		}

		return new Vector3(point.x, _groundY, point.z);
	}

	private static Transform FindBody(Transform aircraft)
	{
		foreach (Transform child in aircraft.GetComponentsInChildren<Transform>(true))
		{
			if (child.name == HoistPolicy.BodyBoneName)
			{
				return child;
			}
		}

		return null;
	}

	/// <summary>The nearest ground under the pulley, ignoring the helicopter itself.</summary>
	private static bool TryFindGround(Vector3 pulley, Transform aircraft, out float groundY, out string reason)
	{
		groundY = float.NaN;
		Vector3 start = pulley + Vector3.down * StartDepth;
		float reach = HoistPolicy.MaxCable + HoistPolicy.HookRestHeight + HoistPolicy.LevelTolerance + 2f;
		RaycastHit[] hits = Physics.SphereCastAll(start, 0.2f, Vector3.down, reach,
			LayersMaskController.TerrainLowPoly, QueryTriggerInteraction.Ignore);
		float nearest = float.PositiveInfinity;
		foreach (RaycastHit hit in hits)
		{
			if (hit.collider == null || hit.distance <= 0f || hit.collider.transform.IsChildOf(aircraft))
			{
				continue;
			}

			if (hit.distance < nearest)
			{
				nearest = hit.distance;
				groundY = hit.point.y;
			}
		}

		if (float.IsPositiveInfinity(nearest))
		{
			reason = "no ground under the hoist";
			return false;
		}

		reason = string.Empty;
		return true;
	}

	private void ShowCountdown(float seconds)
	{
		try
		{
			_panel = Singleton<GameUI>.Instantiated ? Singleton<GameUI>.Instance?.BattleUiPanelExitTrigger : null;
			_panelShownAgain = 0;
			_panelEndsAt = Time.time + seconds;
			if (_panel != null && seconds > 0f)
			{
				_panel.Show(seconds);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist countdown unavailable: {ex.Message}");
			_panel = null;
		}
	}

	/// <summary>EFT takes its countdown down when the player leaves one of its own exit zones: put it back.</summary>
	private void KeepCountdown()
	{
		try
		{
			float left = _panelEndsAt - Time.time;
			if (_panel == null || _panel.gameObject.activeSelf || _panelShownAgain >= 3 || left < 1f)
			{
				return;
			}

			_panelShownAgain++;
			_panel.Show(left);
		}
		catch (Exception)
		{
			_panelShownAgain = 3;
		}
	}

	private void ClosePanel()
	{
		BattleUIPanelExitTrigger panel = _panel;
		_panel = null;
		try
		{
			if (panel != null && Time.time < _panelEndsAt && Singleton<GameUI>.Instantiated)
			{
				panel.Close();
			}
		}
		catch (Exception)
		{
			// The countdown is a cue only.
		}
	}

	private static void Notify(string message)
	{
		try
		{
			NotificationManager.DisplayMessageNotification(
				message,
				ENotificationDurationType.Long,
				ENotificationIconType.Default,
				null);
		}
		catch (Exception)
		{
			// Notices are cosmetic.
		}
	}
}
