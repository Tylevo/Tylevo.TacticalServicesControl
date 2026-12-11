using EFT;
using EFT.Communications;
using EFT.Vehicle;
using System;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

internal readonly struct FultonSequenceOptions
{
	public FultonSequenceOptions(
		bool developerRun,
		bool lowerInsteadOfExtract,
		Func<Player, bool> extractionEndpoint,
		Vector3? kitPosition = null,
		float kitYawDegrees = 0f,
		FultonDropPlan drop = null,
		float? preCatchBudgetSeconds = null,
		FultonCargo cargo = null,
		Func<bool> paymentPresent = null)
	{
		DeveloperRun = developerRun;
		LowerInsteadOfExtract = lowerInsteadOfExtract;
		ExtractionEndpoint = extractionEndpoint;
		KitPosition = kitPosition;
		KitYawDegrees = kitYawDegrees;
		Drop = kitPosition.HasValue ? null : drop;
		PreCatchBudgetSeconds = preCatchBudgetSeconds;
		Cargo = cargo;
		PaymentPresent = paymentPresent;
	}

	/// <summary>Development trigger: no payment is attached.</summary>
	public bool DeveloperRun { get; }
	/// <summary>Development option: set the player back down instead of ending the raid.</summary>
	public bool LowerInsteadOfExtract { get; }
	/// <summary>Invokes the normal extraction endpoint. Returns false when it could not be invoked.</summary>
	public Func<Player, bool> ExtractionEndpoint { get; }
	/// <summary>Where a carried kit was set down (null: the kit is delivered beside the brace point).</summary>
	public Vector3? KitPosition { get; }
	public float KitYawDegrees { get; }
	public bool KitBroughtByPlayer => KitPosition.HasValue;
	/// <summary>The aircraft drops the kit on a first pass (phone pickups); null delivers it beside the brace point.</summary>
	public FultonDropPlan Drop { get; }
	public bool AirdropsKit => Drop != null;
	/// <summary>
	/// The longest launch-to-catch a go-around may stretch the pickup to: a paid pickup's reserved
	/// authorization must still be pending at the catch. Null: no limit (the kit is the payment).
	/// </summary>
	public float? PreCatchBudgetSeconds { get; }
	/// <summary>Cargo pickup: the line lifts this backpack, not the player, who stays free throughout.</summary>
	public FultonCargo Cargo { get; }
	public bool IsCargo => Cargo != null;
	/// <summary>
	/// A kit pickup: whether the kit paying for it is still lying where it was set down (hidden while
	/// in use). Checked at the brace and at the catch; null when the pickup is paid otherwise.
	/// </summary>
	public Func<bool> PaymentPresent { get; }
}

/// <summary>
/// One Fulton pickup in a raid: kit, balloon, inbound aircraft, brace, catch, snatch, tow and the
/// winch up to the aircraft's hatch, then the normal extraction endpoint behind a fade to black (or
/// a cargo bag stowed for delivery). Runs as a scene object driven by Update so that raid teardown
/// destroys it with the world; every exit path funnels through <see cref="FinishSequence"/> which
/// settles payment exactly once and releases every player lock it took.
/// </summary>
internal sealed class FultonSequence : MonoBehaviour
{
	private const float AttachSlideSeconds = 0.5f;
	internal const float BracePoseLevel = 0.45f;
	private const float StandUpLeadSeconds = 1.2f;
	private const float RecoveryDescentSpeed = 4f;
	private const float RecoveryHorizontalTau = 0.35f;
	private const float PostFinishLingerSeconds = 7f;
	/// <summary>
	/// How long the player rides at the hatch, behind the black screen, after the extraction call.
	/// The site validator cleared the hold for FultonSiteValidator.ExtractionHoldSeconds; a raid that
	/// has not ended by then sets the player down at the pickup point.
	/// </summary>
	private const float ExtractionHoldTimeoutSeconds = FultonSiteValidator.ExtractionHoldSeconds - 0.5f;
	/// <summary>After a set-down the screen stays black this long, then fades back in.</summary>
	private const float SetDownBlackSeconds = 0.5f;
	/// <summary>A pickup lowered after a fault hands the body back to EFT's animation over this long.</summary>
	private const float DangleFadeOutSeconds = 0.6f;
	private const float SetDownFadeInSeconds = 1.2f;
	/// <summary>Until the suit-up starts, whether it can is looked at this often (the window is long with a slow approach).</summary>
	private const float SuitUpCheckSeconds = 0.1f;
	/// <summary>
	/// Balloon centre above the catch point, along the line. The yoke lock is at chin level, so
	/// the envelope and bridle must clear the fuselage top (about 5.5 m above the
	/// lock on the IL-76) as the nose passes under the released balloon.
	/// </summary>
	private const float BalloonAboveCatch = 9f;
	private const float HarnessBackOffset = 0.14f;
	/// <summary>The slack in the player's lanyard from the can to the chest ring between the clip-in and the catch, m.</summary>
	private const float LanyardSlack = 0.12f;
	/// <summary>Line length at which the pre-catch drift bow reaches full size (a short line barely bows).</summary>
	private const float FullSwayLineMeters = 20f;
	private const float SquelchVolume = 0.3f;

	private readonly FultonLifecycle _lifecycle = new();
	private readonly FultonPlayerCarrier _carrier = new();

	private Player _player;
	private FultonSite _site;
	private FultonFlightPlan _plan;
	private FultonTuning _tuning;
	private FultonSequenceOptions _options;

	private FultonKitProp _kit;
	private IFultonChute _chute;
	private FultonBalloonProp _balloon;
	private FultonAircraft _aircraft;
	private FultonTether _tether;
	private FultonHarnessProp _harness;
	private FultonClipIn _clipIn;
	private FultonRideEffects _ride;
	private FultonBalloonLights _balloonLights;
	/// <summary>When the A-10 flyby recordings, flare bursts and landing lights belong (null when off or failed).</summary>
	private FultonEffectSchedule _effects;
	private int _nextPass;
	private int _nextFlare;

	private float _clock;
	private float _launchClock;
	private float _finishedAt = -1f;
	private float _extractionAt = -1f;
	private bool _standUpRequested;
	private bool _warnedOutOfRange;
	private bool _snatchPlayed;
	private float _nextShake;
	private Vector3 _braceStartRoot;
	private float _braceStartClock;
	private bool _recovering;
	private bool _holdAfterExtraction;
	private Vector3 _recoveryVelocity;
	private Vector3 _recoveryRoot;
	private float _recoveryGroundY;
	private Vector3 _lastAircraftCatchPoint;
	private bool _settledCallbackRaised;
	/// <summary>
	/// Round 23: when the kit launches (the pickup's clock): at its own time (Kit deploy seconds) unless the player pulls its
	/// launch handle first, then after the pull (FultonSuitUp.PullLaunchAt); settled once it has launched. Whether the pull has
	/// been looked at for the last time, and why it did not start.
	/// </summary>
	private float _launchAt = float.NaN;
	private bool _launchSettled;
	private bool _pullDecided;
	private float _nextPullCheck;
	private string _pullWhyNot;
	/// <summary>The launch (round 20): the charging hiss and the bang have played; the climb's length from the mouth to the ring's station.</summary>
	private bool _hissPlayed;
	private AudioSource _hiss;
	private bool _launched;
	private float _launchPathMeters = 100f;
	private FultonLaunchPuff _puff;
	/// <summary>The player's lead from where the line leaves the kit to the chest ring, between the clip-in and the catch.</summary>
	private FultonTether _lanyard;
	/// <summary>Round 21: the line's tail below the player from the snatch, paying out of the kit's tube with the teammates' clips.</summary>
	private FultonLineTailProp _tail;
	private bool _tailLogged;
	/// <summary>Sequence time of the catch: the tuned pre-catch time, plus any wait for an airdrop aircraft's turn or a go-around.</summary>
	private float _catchTime;
	private FultonDropPlan _drop;
	private bool _kitReleased;
	private bool _kitLanded;
	/// <summary>The aircraft's arrival onto its run (far out and high, A-10 style); null: it starts on the run.</summary>
	private FultonIngress _ingress;
	/// <summary>Sequence time at which the aircraft appears on its arrival leg.</summary>
	private float _ingressStart;
	/// <summary>The go-around this pickup can fly once if the player is not braced in time (null: none cleared).</summary>
	private FultonGoAroundPlan _goAround;
	/// <summary>Sequence time the aircraft broke off its approach for the go-around; negative before.</summary>
	private float _goAroundStart = -1f;
	private FultonWind _wind;
	private float _darkness;
	private float _nextDarknessCheck;
	private bool _lineCallDone;
	private float _lineCallAt = -1f;
	private bool _finalCallDone;
	private bool _winchCallDone;
	private bool _setDown;
	private float _setDownAt = -1f;
	/// <summary>The body on the line (null: cargo, the setting off, or unavailable).</summary>
	private FultonDangleRig _dangle;
	/// <summary>Where the carabiner last pointed up the line, to aim it again once the body is posed.</summary>
	private Vector3? _lastLineUpper;
	private bool _snatchViewStarted;
	private bool _snatchViewDone;
	private Vector2 _snatchViewFrom;
	private Vector2 _snatchView;
	/// <summary>The suit-up at the kit (round 11; null until it starts, and when it cannot), why it could not start yet, and for which brace that was logged.</summary>
	private FultonSuitUp _suitUp;
	private string _suitUpWhyNot;
	private float _suitUpLoggedFor = float.NaN;
	/// <summary>When the suit-up's start is looked at next, and whether it failed (it is not tried again; the harness goes on at the brace).</summary>
	private float _nextSuitUpCheck;
	private bool _suitUpFailed;
	/// <summary>The packed harness has been shown in the canister (once the balloon has been fired out of it).</summary>
	private bool _harnessShown;
	/// <summary>The harness packed in the kit for the suit-up has been fitted over the player's gear.</summary>
	private bool _harnessFitted;
	/// <summary>From the brace on: the line hangs from the harness (before, it runs from the kit, whatever the suit-up does).</summary>
	private bool _braced;

	public static FultonSequence Active { get; private set; }

	/// <summary>
	/// True while a pickup still owns the player or has not settled. A finished
	/// sequence whose props are only lingering does not block a new request.
	/// </summary>
	public static bool AnyInProgress => Active != null && Active.IsInProgress;

	public bool IsInProgress => !_lifecycle.IsTerminal || _carrier.IsAcquired || _recovering || _holdAfterExtraction;

	public FultonPhase Phase => _lifecycle.Phase;
	public FultonOutcome Outcome => _lifecycle.Outcome;
	public bool IsCommitted => _lifecycle.IsCommitted;
	public bool IsDeveloperRun => _options.DeveloperRun;
	public FultonSite Site => _site;
	public float SecondsToCatch => Mathf.Max(0f, _catchTime - _clock);

	/// <summary>
	/// For the aircraft camera (round 12): the aircraft's yoke lock and turn as placed this frame. False before the aircraft
	/// is made, while it is not drawn and once it is gone.
	/// </summary>
	internal bool TryGetAircraftPose(out Vector3 lockPoint, out Quaternion rotation)
	{
		lockPoint = default;
		rotation = Quaternion.identity;
		Transform root = _aircraft != null ? _aircraft.Transform : null;
		if (root == null || !root.gameObject.activeInHierarchy)
		{
			return false;
		}

		lockPoint = _aircraft.CatchPointWorld;
		rotation = root.rotation;
		return true;
	}

	/// <summary>For the aircraft camera: what it looks at, your chest (Spine3, as posed this frame), or the cargo where the line holds it.</summary>
	internal bool TryGetCameraTarget(out Vector3 target)
	{
		target = default;
		if (_options.IsCargo)
		{
			if (_options.Cargo == null)
			{
				return false;
			}

			target = _options.Cargo.LineAttach;
			return true;
		}

		if (_player == null)
		{
			return false;
		}

		Transform chest = _player.PlayerBones?.Spine3?.Original;
		target = chest != null ? chest.position : _player.Position + Vector3.up * FultonFlightPlanner.DefaultHarnessHeight;
		return true;
	}

	/// <summary>For the aircraft camera: where its lenses sit on this pickup's aircraft (from the model's own points, else the airframe's volumes).</summary>
	internal FultonAircraftCameraMounts CameraMounts => _aircraft != null ? _aircraft.CameraMounts(_site.Airframe) : FultonAircraftCameraMounts.ForAirframe(_site.Airframe);

	/// <summary>For the aircraft camera: the player it draws as from outside (none for cargo), the harness and the line.</summary>
	internal Player CameraPlayer => _options.IsCargo ? null : _player;

	internal FultonHarnessProp CameraHarness => _harness;

	internal FultonTether CameraTether => _tether;

	/// <summary>True while the TSC Uplink must stay closed (aircraft inbound or player owned).</summary>
	public static bool BlocksUplink
	{
		get
		{
			FultonSequence active = Active;
			return active != null && !active._options.IsCargo && (active._carrier.IsAcquired ||
			                                                      active._lifecycle.Phase is FultonPhase.Approaching or FultonPhase.Bracing);
		}
	}

	/// <summary>Raised once when the aircraft catches a living, clipped-in player (or the cargo, stowed).</summary>
	public event Action<FultonSequence> Caught;

	/// <summary>Raised once with the terminal outcome and the settlement to perform.</summary>
	public event Action<FultonSequence, FultonOutcome, FultonSettlement> Settled;

	/// <summary>Raised when an extracted player was set down because the raid did not end.</summary>
	public event Action<FultonSequence> LandedAfterExtraction;

	public static FultonSequence Begin(
		Player player,
		FultonSite site,
		FultonFlightPlan plan,
		FultonSequenceOptions options)
	{
		if (Active != null)
		{
			if (Active.IsInProgress)
			{
				throw new InvalidOperationException("A Fulton pickup is already running.");
			}

			// The previous pickup is finished and only its props linger.
			Active.DisposeNow();
		}

		var go = new GameObject("TSC Fulton Pickup");
		FultonSequence sequence = go.AddComponent<FultonSequence>();
		sequence._player = player;
		sequence._site = site;
		sequence._plan = plan;
		sequence._tuning = plan.Tuning;
		sequence._options = options;
		sequence._drop = options.Drop;
		sequence._catchTime = plan.Tuning.PreCatchSeconds + (options.Drop?.HoldSeconds ?? 0f);
		Active = sequence;
		return sequence;
	}

	/// <summary>Creates props and starts the clock. Throws on initialization failure.</summary>
	public void Launch()
	{
		_wind = FultonSiteValidator.CaptureWind();
		_darkness = FultonWeather.Darkness();
		_ride = _options.IsCargo ? null : FultonRideEffects.Create(transform);
		PrepareBodyOnTheLine();
		if (_drop != null)
		{
			LaunchAirdrop();
			return;
		}

		if (!_lifecycle.TryAdvance(FultonPhase.Deploying))
		{
			throw new InvalidOperationException("Fulton sequence was already launched.");
		}

		Quaternion kitRotation = Quaternion.Euler(0f, _site.HeadingDegrees + 90f, 0f);
		// A carried kit opens where the player set it down; otherwise the kit sits beside the
		// brace point. Either way the player braces on the validated column itself.
		_kit = _options.KitBroughtByPlayer
			? new FultonKitProp(_options.KitPosition.Value, Quaternion.Euler(0f, _options.KitYawDegrees, 0f))
			: new FultonKitProp(FultonSiteValidator.FindKitPropPosition(_site), kitRotation);
		_tether = new FultonTether();
		PackHarness();
		// While the kit opens and the balloon rises, the aircraft flies in from far out and high
		// onto the approach line, arriving at its start as the line is fully up.
		float approachStartClock = _catchTime - _tuning.AircraftApproachSeconds;
		_ingress = PlanIngress(_plan.GetApproachPoint(_tuning.AircraftApproachSeconds), 0f, _tuning.AircraftSpeedMetersPerSecond,
			approachStartClock);
		_ingressStart = _ingress != null ? approachStartClock - _ingress.Seconds : approachStartClock;
		_launchClock = _clock;
		ScheduleAircraftEffects();
		PlanGoAround();
		FireSupportPlugin.LogSource.LogInfo(
			$"TSC Fulton launched: kit={_site.KitPosition}, heading={_site.HeadingDegrees:0}, catchHeight={_plan.CatchHeight:0.0}, " +
			$"preCatch={_tuning.PreCatchSeconds:0.0}s, taut={_plan.TautTime:0.00}s, liftOff={_plan.LiftOffTime:0.00}s, " +
			$"peakLift={_plan.PeakLiftAcceleration:0.0} m/s2, {DescribeArrival()}, {_wind}, lean={_plan.LeanDegrees:0.0}, " +
			$"darkness={_darkness:0.00}, cargo={_options.IsCargo}, dev={_options.DeveloperRun}.");
		if (_options.IsCargo)
		{
			Callout($"Inbound for your cargo, {FultonCallouts.TimeOut(SecondsToCatch)}. Keep clear of the line.");
		}
		else
		{
			Callout(_options.KitBroughtByPlayer
				? $"Inbound, {FultonCallouts.TimeOut(SecondsToCatch)}. Get the balloon up and stay within {_tuning.AttachRadiusMeters:0.#} m of where you are standing."
				: $"Inbound, {FultonCallouts.TimeOut(SecondsToCatch)}. Get the balloon up and stay within {_tuning.AttachRadiusMeters:0.#} m of the kit.");
		}
	}

	/// <summary>
	/// Phone pickup with an airdropped kit: the aircraft is in sight at once, flying the drop run;
	/// the kit (aboard until the release) and its chute are created hidden. The sequence clock
	/// starts negative and reaches zero when the landed kit starts to open.
	/// </summary>
	private void LaunchAirdrop()
	{
		if (!_lifecycle.TryAdvance(FultonPhase.Delivering))
		{
			throw new InvalidOperationException("Fulton sequence was already launched.");
		}

		// The aircraft first flies in from far out and high onto the drop run (the planner reserved
		// this leg in the payment window), then the drop plan takes over at its time zero.
		FultonDropAircraftPose runStart = _drop.SampleAircraft(0f);
		_ingress = PlanIngress(runStart.CatchPoint, runStart.HeadingDegrees, runStart.Speed, FultonIngress.MaxSeconds);
		_clock = -_drop.DeliverySeconds - (_ingress?.Seconds ?? 0f);
		_ingressStart = _clock;
		_launchClock = _clock;
		_kit = new FultonKitProp(_site.ToWorld(_drop.ReleasePoint), KitDropRotation(FultonDropPlanner.DropHeadingDegrees, 0f));
		_kit.SetVisible(false);
		_chute = CreateKitParachute(_kit);
		_tether = new FultonTether();
		PackHarness();
		ScheduleAircraftEffects();
		PlanGoAround();
		_aircraft = FultonAircraft.Create(_site.AirframeKind);
		_aircraft.SetEngineAudible(true);
		PlaceAircraft();
		FireSupportPlugin.LogSource.LogInfo(
			$"TSC Fulton launched with airdrop: brace={_site.KitPosition}, heading={_site.HeadingDegrees:0}, landing={_drop.LandingPoint}, " +
			$"turn={(_drop.TurnSide > 0 ? "right" : "left")}, release={_drop.ReleaseTime:0.0}s, land={_drop.LandTime:0.0}s, " +
			$"join={_drop.JoinTime:0.0}s, hold={_drop.HoldSeconds:0.0}s, catch in {SecondsToCatch:0.0}s, " +
			$"catchHeight={_plan.CatchHeight:0.0}, dropHeight={_drop.DropHeight:0.0}, {DescribeArrival()}, {_wind}, lean={_plan.LeanDegrees:0.0}, " +
			$"darkness={_darkness:0.00}, dev={_options.DeveloperRun}.");
		Callout($"Inbound with your kit, {FultonCallouts.TimeOut(SecondsToCatch)} to the pickup. " +
		        $"Stay within {_tuning.AttachRadiusMeters:0.#} m of this spot.");
	}

	/// <summary>
	/// The arrival leg onto a run starting at <paramref name="entry"/> (site frame), if there is time
	/// for one and it is clear; otherwise null and the aircraft starts on the run.
	/// </summary>
	private FultonIngress PlanIngress(System.Numerics.Vector3 entry, float headingDegrees, float speed, float availableSeconds)
	{
		FultonIngress ingress = FultonIngress.Plan(entry, headingDegrees, speed, availableSeconds);
		if (ingress == null)
		{
			return null;
		}

		try
		{
			if (FultonSiteValidator.IsIngressClear(_site, ingress, out string detail))
			{
				return ingress;
			}

			FireSupportPlugin.LogSource.LogInfo($"TSC Fulton arrival leg not clear ({detail}); the aircraft starts on its run.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton arrival leg check failed; the aircraft starts on its run. {ex.Message}");
		}

		return null;
	}

	/// <summary>
	/// Plans the one go-around this pickup may fly (a pull-up over the balloon and the racetrack
	/// back), clears it for either turn and, for a paid pickup, checks the second catch still falls
	/// inside the payment window. Without one, a player not braced in time misses the pickup.
	/// </summary>
	private void PlanGoAround()
	{
		_goAround = null;
		if (_options.IsCargo || !(FultonSettings.GoAround?.Value ?? true))
		{
			return;
		}

		try
		{
			float breakOff = Mathf.Max(_tuning.BraceLeadSeconds, FultonGoAroundPlanner.MinBreakOffSeconds);
			string detail = string.Empty;
			foreach (int side in new[] { 1, -1 })
			{
				if (!FultonGoAroundPlanner.TryPlan(_plan, breakOff, BalloonAboveCatch, side, out FultonGoAroundPlan candidate, out detail))
				{
					break;
				}

				float secondCatch = _catchTime - breakOff + candidate.SecondsToNewCatch;
				if (_options.PreCatchBudgetSeconds.HasValue && secondCatch - _launchClock > _options.PreCatchBudgetSeconds.Value)
				{
					detail = $"a second pass would catch {secondCatch - _launchClock:0}s after the order, outside the {_options.PreCatchBudgetSeconds.Value:0}s payment window";
					break;
				}

				if (FultonSiteValidator.IsGoAroundClear(_site, candidate, out detail))
				{
					_goAround = candidate;
					break;
				}

				detail = $"turn {(side > 0 ? "right" : "left")}: {detail}";
			}

			FireSupportPlugin.LogSource.LogInfo(_goAround != null
				? $"TSC Fulton go-around ready: turn {(_goAround.TurnSide > 0 ? "right" : "left")}, pass over the balloon at {_goAround.PassHeight:0} m, " +
				  $"second catch {_goAround.AddedSeconds:0} s later."
				: $"TSC Fulton go-around unavailable ({detail}); a player not braced in time misses the pickup.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton go-around planning failed: {ex.Message}");
			_goAround = null;
		}
	}

	/// <summary>
	/// Lines up the A-10 flyby recordings, flare bursts and landing lights with this pickup's passes
	/// (FultonEffectSchedule) and starts loading the A-10 bundle they come from.
	/// </summary>
	private void ScheduleAircraftEffects()
	{
		FultonA10Assets.Preload();
		_effects = FultonEffectSchedule.Build(_drop, _catchTime, _tuning.AircraftApproachSeconds, _plan.HarnessHeight);
		_nextPass = 0;
		_nextFlare = 0;
	}

	/// <summary>
	/// Starts each flyby recording so that its loudest moment lands on a pass, pops the flare bursts
	/// and switches the landing lights on for the runs toward the player. Cosmetic: never throws.
	/// </summary>
	private void TickAircraftEffects()
	{
		if (_aircraft == null || _effects == null)
		{
			return;
		}

		try
		{
			while (_nextPass < _effects.PassTimes.Count && _clock >= _effects.FlybyStart(_nextPass))
			{
				float offset = _clock - _effects.FlybyStart(_nextPass);
				if (!FultonA10Assets.IsLoaded && offset < 2f)
				{
					break;  // the A-10 bundle is still loading: start a little late rather than not at all
				}

				_aircraft.PlayFlyby(offset, _nextPass);
				_nextPass++;
			}

			while (_nextFlare < _effects.FlareTimes.Count && _clock >= _effects.FlareTimes[_nextFlare])
			{
				_aircraft.PopFlares();
				_nextFlare++;
			}

			_aircraft.SetLandingLights(_effects.LandingLightsOn(_clock));
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton aircraft effects stopped: {ex.Message}");
			_effects = null;
		}
	}

	private string DescribeArrival() => _ingress == null
		? "arrival=on its run"
		: $"arrival={_ingress.Seconds:0.0}s from {System.Numerics.Vector3.Distance(_ingress.Start, _ingress.Entry):0} m out, " +
		  $"{_ingress.Height:0} m above its run";

	/// <summary>EFT's own airdrop parachute (as set), else TSC's authored canopy.</summary>
	private static IFultonChute CreateKitParachute(FultonKitProp kit)
	{
		if ((FultonSettings.KitParachute?.Value ?? FultonKitParachute.Native) == FultonKitParachute.Native)
		{
			FultonNativeChute native = FultonNativeChute.TryCreate(kit.Footprint);
			if (native != null)
			{
				return native;
			}
		}

		return new FultonChuteProp();
	}

	private Quaternion KitDropRotation(float yawDegrees, float swingDegrees) =>
		_site.Rotation * Quaternion.Euler(swingDegrees, yawDegrees, 0f);

	/// <summary>Kit and chute on the drop plan, at sequence time <see cref="_clock"/>.</summary>
	private void AnimateDrop(bool announce)
	{
		if (_drop == null || _kit == null)
		{
			return;
		}

		float t = _clock + _drop.DeliverySeconds;
		FultonDropKitPose pose = _drop.SampleKit(t);
		if (!pose.Released)
		{
			return;
		}

		if (!_kitReleased)
		{
			_kitReleased = true;
			_kit.SetVisible(true);
			_chute?.SetVisible(true);
			if (announce)
			{
				Callout("Kit away. Watch for the chute.");
			}
		}

		// A gentle pendulum under the open canopy, damped out by touchdown.
		float swing = pose.Landed ? 0f : 7f * pose.ChuteOpen01 * Mathf.Sin((t - _drop.ReleaseTime) * 2.3f);
		_kit.Place(_site.ToWorld(pose.Position), KitDropRotation(pose.YawDegrees, swing));
		Vector3 away = _site.ToWorldDirection(new System.Numerics.Vector3(_drop.LandingPoint.X, 0f, _drop.LandingPoint.Z));
		float opening = t - _drop.ReleaseTime - FultonDropPlanner.FreefallSeconds;
		float landed = pose.Landed ? t - _drop.LandTime : -1f;
		_chute?.Pose(new FultonChutePose(_kit.LiftPoint, KitDropRotation(pose.YawDegrees, swing), _site.ToWorldDirection(pose.Velocity),
			away, pose.ChuteOpen01, pose.ChuteCollapse01, opening, landed));
		if (pose.Landed && !_kitLanded)
		{
			_kitLanded = true;
			if (announce)
			{
				Callout("Kit's down. It opens by itself: stay where you are.");
			}
		}
	}

	private void TickDelivery()
	{
		PlaceAircraft();
		AnimateDrop(announce: true);
		if (_clock >= 0f)
		{
			_lifecycle.TryAdvance(FultonPhase.Deploying);
			TickPreparation();
		}
	}

	/// <summary>Player or service cancellation. Only possible before the catch.</summary>
	public bool TryCancel(string reason)
	{
		if (_lifecycle.IsTerminal || !FultonLifecycle.IsPreCatch(_lifecycle.Phase))
		{
			return false;
		}

		FireSupportPlugin.LogSource.LogInfo($"TSC Fulton cancelled before the catch: {reason}.");
		ReleasePlayer(restoreHands: true);
		FinishSequence(FultonOutcome.Cancelled, "Fulton pickup cancelled.");
		return true;
	}

	/// <summary>Start-up failure after payment: refund through the settlement path and remove everything.</summary>
	public void AbortInitialization(string reason)
	{
		FireSupportPlugin.LogSource.LogWarning($"TSC Fulton initialization aborted: {reason}.");
		ReleasePlayer(restoreHands: IsPlayerAlive());
		FinishSequence(_lifecycle.ResolveInterruption(FultonOutcome.InitializationFailed), "Fulton pickup could not start.");
		Destroy(gameObject);
	}

	/// <summary>Raid teardown: settle, drop every lock without touching a disposing player, destroy props.</summary>
	public void AbortForTeardown(string reason)
	{
		if (!_lifecycle.IsTerminal)
		{
			FireSupportPlugin.LogSource.LogInfo($"TSC Fulton stopped by raid teardown: {reason}, phase={_lifecycle.Phase}.");
			ReleasePlayer(restoreHands: false);
			FinishSequence(_lifecycle.ResolveInterruption(FultonOutcome.RaidEnded), null);
		}
		else
		{
			ReleasePlayer(restoreHands: false);
		}

		// Runs from the GameWorld.Dispose prefix: return the borrowed aircraft to
		// its pool now, while the raid's pools still exist (OnDestroy is too late).
		DisposeNow();
	}

	/// <summary>Removes every prop now and destroys the sequence object.</summary>
	private void DisposeNow()
	{
		_recovering = false;
		_holdAfterExtraction = false;
		DisposeProps();
		if (ReferenceEquals(Active, this))
		{
			Active = null;
		}

		Destroy(gameObject);
	}

	private void Update()
	{
		float dt = Time.deltaTime;
		try
		{
			_clock += dt;
			if (_lifecycle.IsTerminal)
			{
				TickAfterFinish(dt);
				TickAircraftEffects();
				return;
			}

			// Once the cargo is aboard it no longer depends on the player.
			if (!IsPlayerAlive() && !(_options.IsCargo && _lifecycle.IsCommitted))
			{
				HandleDeath();
				return;
			}

			if (FultonLifecycle.IsPreCatch(_lifecycle.Phase) && IsCancelPressed() &&
			    TryCancel("cancel key"))
			{
				return;
			}

			switch (_lifecycle.Phase)
			{
				case FultonPhase.Delivering:
					TickDelivery();
					break;
				case FultonPhase.Deploying:
				case FultonPhase.Inflating:
				case FultonPhase.Approaching:
					TickPreparation();
					break;
				case FultonPhase.Bracing:
					TickBrace();
					break;
				case FultonPhase.Caught:
				case FultonPhase.Towing:
				case FultonPhase.Extracting:
					TickTow(dt);
					break;
				case FultonPhase.Recovering:
					TickRecovery(dt);
					break;
			}

			TickAircraftEffects();
		}
		catch (Exception ex)
		{
			Fault(ex);
		}
	}

	private void LateUpdate()
	{
		try
		{
			DrawLine(Time.deltaTime);
			_balloon?.Tick(Time.deltaTime);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton line draw failed: {ex.Message}");
		}

		try
		{
			TickLights();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton balloon lights failed: {ex.Message}");
		}

		try
		{
			// On its own: the fade to black and handing the camera blur back must not wait on the line.
			_ride?.Tick(Time.deltaTime);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton ride effects failed: {ex.Message}");
		}
	}

	private void OnDestroy()
	{
		FultonExtractionCountdown.Close();
		if (!_lifecycle.IsTerminal)
		{
			ReleasePlayer(restoreHands: false);
			FinishSequence(_lifecycle.ResolveInterruption(FultonOutcome.RaidEnded), null);
		}
		else
		{
			ReleasePlayer(restoreHands: false);
		}

		DisposeProps();
		if (ReferenceEquals(Active, this))
		{
			Active = null;
		}
	}

	private void TickPreparation()
	{
		float catchTime = _catchTime;
		float braceTime = catchTime - _tuning.BraceLeadSeconds;
		// The go-around is decided a little before the brace when the brace lead is short, so the pull-up stays gentle.
		float decideTime = catchTime - Mathf.Max(_tuning.BraceLeadSeconds, FultonGoAroundPlanner.MinBreakOffSeconds);

		// Round 23: the player may pull the launch handle (the kit waits for it): looked at before the launch is.
		TickPull(braceTime);
		float launch = LaunchTime();
		float kitEnd = launch;
		float riseEnd = FultonBalloonLaunch.RiseEndTime(launch, _tuning.BalloonRiseSeconds);
		TickLaunch(launch);

		if (_lifecycle.Phase == FultonPhase.Deploying && _clock >= kitEnd)
		{
			_lifecycle.TryAdvance(FultonPhase.Inflating);
		}

		if (_balloon != null && _kit != null)
		{
			PlaceRisingBalloon();
		}

		TickSuitUp(braceTime);

		// The aircraft appears far out on its arrival leg while the balloon is still rising.
		if (_aircraft == null && _ingress != null && _clock >= _ingressStart && !TryCreateAircraft())
		{
			return;
		}

		if (_lifecycle.Phase == FultonPhase.Inflating && _clock >= riseEnd)
		{
			_lifecycle.TryAdvance(FultonPhase.Approaching);
			// An airdrop's aircraft is already turning in, and an arriving one is already in sight.
			if (_aircraft == null && !TryCreateAircraft())
			{
				return;
			}

			LineUpCallout();
			FultonBotAttention.Alert(_site.KitPosition, BalloonStation(), "balloon up");
		}

		if (_aircraft != null)
		{
			PlaceAircraft();
		}

		if (_lifecycle.Phase != FultonPhase.Approaching)
		{
			return;
		}

		if (!_finalCallDone && _lineCallAt >= 0f && _clock - _lineCallAt > 3f && _clock >= catchTime - FultonCallouts.FinalCallSeconds)
		{
			_finalCallDone = true;
			Callout(_options.IsCargo ? "Ten seconds to hook-up." : "Ten seconds. Brace, brace!");
		}

		if (_options.IsCargo)
		{
			if (_clock >= braceTime)
			{
				BeginCargoBrace();
			}

			return;
		}

		if (!_warnedOutOfRange && _clock >= decideTime - 3f && !IsPlayerNearKit())
		{
			_warnedOutOfRange = true;
			Warn(_goAround != null && _goAroundStart < 0f
				? $"Get back to the Fulton kit (within {_tuning.AttachRadiusMeters:0.#} m) or the aircraft will have to go around."
				: $"Get back to the Fulton kit (within {_tuning.AttachRadiusMeters:0.#} m) or the pickup will miss you.");
		}

		if (!_standUpRequested && _clock >= decideTime - StandUpLeadSeconds)
		{
			_standUpRequested = true;
			FultonPlayerCarrier.RequestStandUp(_player);
		}

		if (_goAround != null && _goAroundStart < 0f && _clock >= decideTime && !IsReadyToBrace(out string notReady))
		{
			StartGoAround(notReady);
			return;
		}

		if (_clock >= braceTime)
		{
			BeginBrace();
		}
	}

	/// <summary>
	/// The suit-up (round 11): the harness packed in the kit shows once the balloon has been fired out of the canister; from
	/// lift-off, as soon as the player is at the kit with nothing in hand and there is time before the brace, the
	/// suit-up takes them and puts the harness on (<see cref="FultonSuitUp"/>); after it they wait at the kit. When
	/// it cannot start in time (logged once with why), the harness is put on at the brace as before.
	/// </summary>
	private void TickSuitUp(float braceTime)
	{
		// Round 23: the launch pull's driver runs with the suit-up off too (no harness in the kit then).
		if (_options.IsCargo || (_harness == null && _suitUp == null) || _braced || _player == null)
		{
			return;
		}

		try
		{
			// Shown once the balloon is out of the canister, whatever became of the suit-up.
			ShowHarness();
			if (!_suitUpFailed)
			{
				TickSuitUpNow(braceTime);
			}
		}
		catch (Exception ex)
		{
			FailSuitUp(ex);
		}
	}

	/// <summary>
	/// The packed harness shows once the balloon has been fired out of the canister, fitted over what the player wears just
	/// before it is first seen (or on the body, when the suit-up's pose stopped before then). Tried once.
	/// </summary>
	private void ShowHarness()
	{
		if (_harnessShown || _harness == null || _clock < FultonSuitUpPolicy.HarnessShowsAt(LaunchTime(), _tuning.BalloonRiseSeconds))
		{
			return;
		}

		_harnessShown = true;
		Transform spine = _player.PlayerBones?.Spine3?.Original;
		if (!(spine != null && _harness.IsOn(spine)))
		{
			FitHarness();
		}

		_harness.SetVisible(true);
	}

	private void TickSuitUpNow(float braceTime)
	{
		if (_suitUp != null)
		{
			_suitUp.Tick(_clock, braceTime);
			if (_suitUp.TakeClickedIn())
			{
				// Round 23: clipped in at the kit (the clip-in after the suit-up): said as the clip-in at the brace says it.
				_carrier.Shake(0.3f);
				Notify("Clipped in. Wait for the brace.");
			}

			return;
		}

		Transform spine = _player.PlayerBones?.Spine3?.Original;
		bool onBody = _harness != null && spine != null && _harness.IsOn(spine);
		if (_harness == null || onBody || !(FultonSettings.SuitUp?.Value ?? true) || _dangle == null || _kit == null || !IsPlayerAlive() || _clock < _nextSuitUpCheck)
		{
			return;
		}

		_nextSuitUpCheck = _clock + SuitUpCheckSeconds;
		float earliest = FultonSuitUpPolicy.EarliestStart(LaunchTime(), _tuning.BalloonRiseSeconds);
		if (_clock < earliest)
		{
			return;
		}

		if (_clock > FultonSuitUpPolicy.LatestStart(braceTime, 0f))
		{
			// Too late for this brace (a go-around opens it again).
			if (!(_suitUpLoggedFor == braceTime))
			{
				_suitUpLoggedFor = braceTime;
				FireSupportPlugin.LogSource.LogInfo(
					$"TSC Fulton suit-up did not start ({_suitUpWhyNot ?? "too late"}); the harness goes on at the brace.");
			}

			return;
		}

		string blocked = FultonSuitUp.TryPlace(_kit, _player, out Vector3 spot, out Quaternion facing, out string why) ? null : why;
		Vector3 offset = spot - _player.Position;
		float rise = offset.y;
		offset.y = 0f;
		Vector3 fromBrace = spot - _site.KitPosition;
		fromBrace.y = 0f;
		float slide = blocked == null ? FultonSuitUp.SlideLength(_player.Position, spot, _kit.Position) : 0f;
		var check = new FultonSuitUpCheck(_clock, earliest, braceTime, blocked == null ? offset.magnitude : 0f, slide, blocked == null ? rise : 0f,
			blocked == null ? fromBrace.magnitude : 0f, _tuning.AttachRadiusMeters, FultonSuitUp.Busy(_player), blocked);
		string whyNot = FultonSuitUpPolicy.WhyNot(check);
		if (whyNot == null && !FultonSuitUp.IsSlideClear(_player.Position, spot, _kit.Position, out string inTheWay))
		{
			// The slide to the spot goes round the canister: nothing solid on the way.
			whyNot = $"'{inTheWay}' between you and the spot beside the kit";
		}

		if (whyNot != null)
		{
			_suitUpWhyNot = whyNot;
			return;
		}

		// Over what the player wears as they are now, before it comes out of the canister.
		FitHarness();
		_suitUp = FultonSuitUp.Start(_player, _carrier, _dangle, _harness, _kit, spot, facing, _site.KitPosition, _clock, out string startWhy);
		if (_suitUp == null)
		{
			_suitUpWhyNot = startWhy;
			return;
		}

		// The pickup takes the player about ten seconds before the brace: said, as the brace is.
		Notify("Putting on the Fulton harness at the kit.");
	}

	/// <summary>
	/// Round 23, from your request of 2026-10-26: the launch pull. From when the kit is on the ground until it would launch by
	/// itself (Kit deploy seconds), a player at the kit with nothing in hand, room beside it and time before the brace is taken
	/// to the spot beside it (as for the suit-up) and pulls its launch handle (FultonLaunchPull); the kit launches after the
	/// pull (<see cref="LaunchTime"/>) and the suit-up follows it straight on. Otherwise (the setting off, nobody there in time)
	/// the kit launches by itself at its time, as before; why is logged once.
	/// </summary>
	private void TickPull(float braceTime)
	{
		if (_pullDecided)
		{
			return;
		}

		try
		{
			if (_options.IsCargo || !(FultonSettings.LaunchPull?.Value ?? true) || _kit == null || !_kit.IsAuthored || !_kit.HasLaunchHandle || _dangle == null ||
			    _player == null || _suitUp != null || _suitUpFailed || _braced)
			{
				_pullDecided = true;
				return;
			}

			if (_clock >= _tuning.KitDeploySeconds)
			{
				_pullDecided = true;
				FireSupportPlugin.LogSource.LogInfo($"TSC Fulton launch pull did not start ({_pullWhyNot ?? "nobody at the kit"}); the kit launches by itself.");
				return;
			}

			if (!IsPlayerAlive() || _clock < _nextPullCheck)
			{
				return;
			}

			_nextPullCheck = _clock + SuitUpCheckSeconds;
			string blocked = FultonSuitUp.TryPlace(_kit, _player, out Vector3 spot, out Quaternion facing, out string why) ? null : why;
			Vector3 offset = spot - _player.Position;
			float rise = offset.y;
			offset.y = 0f;
			Vector3 fromBrace = spot - _site.KitPosition;
			fromBrace.y = 0f;
			float slide = blocked == null ? FultonSuitUp.SlideLength(_player.Position, spot, _kit.Position) : 0f;
			var check = new FultonSuitUpCheck(_clock, 0f, braceTime, blocked == null ? offset.magnitude : 0f, slide, blocked == null ? rise : 0f,
				blocked == null ? fromBrace.magnitude : 0f, _tuning.AttachRadiusMeters, FultonSuitUp.Busy(_player), blocked);
			string whyNot = FultonLaunchPullPolicy.WhyNot(check, _tuning.KitDeploySeconds, _tuning.BalloonRiseSeconds);
			if (whyNot == null && !FultonSuitUp.IsSlideClear(_player.Position, spot, _kit.Position, out string inTheWay))
			{
				whyNot = $"'{inTheWay}' between you and the spot beside the kit";
			}

			if (whyNot != null)
			{
				_pullWhyNot = whyNot;
				return;
			}

			// Over what the player wears as they are now, before it comes out of the canister (the suit-up follows the pull).
			FitHarness();
			_suitUp = FultonSuitUp.StartPull(_player, _carrier, _dangle, _harness, _kit, spot, facing, _site.KitPosition, _clock, out string startWhy);
			_pullDecided = true;
			if (_suitUp == null)
			{
				FireSupportPlugin.LogSource.LogInfo($"TSC Fulton launch pull did not start ({startWhy}); the kit launches by itself.");
				return;
			}

			// The kit's own hiss gives way to the charge the pull arms (TickLaunch).
			if (_hiss != null && !_launched)
			{
				_hiss.Stop();
				_hiss = null;
			}

			_hissPlayed = false;
			Notify("Pulling the Fulton kit's launch handle.");
		}
		catch (Exception ex)
		{
			_pullDecided = true;
			FailSuitUp(ex);
		}
	}

	/// <summary>
	/// Round 23: when the kit launches: after the player's pull while it is to come or under way (the kit waits for it), else
	/// at its own time (Kit deploy seconds, as before round 23); settled once it has.
	/// </summary>
	private float LaunchTime()
	{
		if (_launchSettled)
		{
			return _launchAt;
		}

		float pulled = _suitUp != null ? _suitUp.PullLaunchAt : float.NaN;
		float at = float.IsNaN(pulled) ? FultonBalloonLaunch.LaunchTime(_tuning.KitDeploySeconds) : pulled;
		if (float.IsNaN(pulled) && !float.IsNaN(_launchAt) && _launchAt > at)
		{
			// A pull whose pose could not begin: the kit launches by itself now (its own time has gone by).
			at = Mathf.Max(at, _clock);
		}

		_launchAt = at;
		_launchSettled = _clock >= at;
		return at;
	}

	/// <summary>Whether the launch comes after the player's pull (its hiss is the end of the kit's: the charge the pull armed).</summary>
	private bool LaunchIsPulled => _suitUp != null && !float.IsNaN(_suitUp.PullLaunchAt);

	/// <summary>
	/// A fault in the suit-up ends only the suit-up, as a fault in its pose does: the pose is let go with the
	/// harness on, the player handed back when the suit-up has them (before the brace nothing else does), and the
	/// harness goes on at the brace as before. It is not tried again in this pickup.
	/// </summary>
	private void FailSuitUp(Exception ex)
	{
		if (_suitUpFailed)
		{
			// Showing the harness failed after the suit-up had (logged once).
			return;
		}

		_suitUpFailed = true;
		FireSupportPlugin.LogSource.LogWarning($"TSC Fulton suit-up failed; the harness goes on at the brace: {ex}");
		_suitUp?.Abandon();
		_suitUp = null;
		try
		{
			if (_dangle != null && _dangle.IsDonning)
			{
				_dangle.EndDonning("the suit-up failed");
			}
		}
		catch (Exception stop)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton suit-up's pose could not be let go: {stop.Message}");
		}

		if (!_braced && _carrier.IsAcquired)
		{
			try
			{
				_carrier.Release(restoreHands: IsPlayerAlive());
			}
			catch (Exception release)
			{
				FireSupportPlugin.LogSource.LogWarning($"TSC Fulton suit-up hand-back was incomplete: {release.Message}");
			}
		}
	}

	/// <summary>
	/// The harness for the suit-up, packed in the kit from the launch (hidden until the balloon is out of the canister).
	/// Not for cargo, a placeholder kit or with the suit-up off: the harness is then made at the brace as before.
	/// </summary>
	private void PackHarness()
	{
		if (_options.IsCargo || _kit == null || !_kit.IsAuthored || !(FultonSettings.SuitUp?.Value ?? true))
		{
			return;
		}

		try
		{
			_harness = FultonHarnessProp.Create();
			if (_harness == null)
			{
				return;
			}

			PackInKit();
			_harness.SetVisible(false);
			FireSupportPlugin.LogSource.LogInfo("TSC Fulton harness packed in the kit for the suit-up.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton harness could not be packed in the kit: {ex.Message}");
			_harness?.Dispose();
			_harness = null;
		}
	}

	/// <summary>The packed harness in the kit's bag, as the suit-up takes it (<see cref="FultonDonning.PackedPlacement"/>).</summary>
	private void PackInKit()
	{
		if (_harness == null || _kit?.Root == null)
		{
			return;
		}

		FultonDonning.PackedPlacement(_harness.Fitted, out System.Numerics.Vector3 position, out System.Numerics.Quaternion rotation);
		_harness.Pack(_kit.Root.transform, new Vector3(position.X, position.Y, position.Z), new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W),
			FultonDonning.PackedPose);
	}

	/// <summary>
	/// Fits the packed harness over what the player wears now (once): measured on the body, as at the brace before
	/// the suit-up (FultonHarnessProp.Fit), all in this frame, and packed again.
	/// </summary>
	private void FitHarness()
	{
		if (_harnessFitted || _harness == null || _player == null)
		{
			return;
		}

		_harnessFitted = true;
		Transform spine = _player.PlayerBones?.Spine3?.Original;
		if (spine == null)
		{
			return;
		}

		bool visible = _harness.IsVisible;
		try
		{
			_harness.Wear(spine, showClip: false);
			_harness.Fit(_player);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton harness fit skipped: {ex.Message}");
		}
		finally
		{
			PackInKit();
			_harness.SetVisible(visible);
		}
	}

	private void LineUpCallout()
	{
		if (_lineCallDone)
		{
			return;
		}

		_lineCallDone = true;
		_lineCallAt = _clock;
		Callout(_options.IsCargo
			? "Line in sight. Coming in for the cargo."
			: "Line in sight. Coming in for the pickup: get to the kit and brace.");
	}

	/// <summary>
	/// Whether the player can be clipped in now. Not ready (and why) when the uplink or inventory is
	/// open, they are away from the kit, prone, indoors or in a vehicle: the aircraft then goes
	/// around rather than calling the pickup off.
	/// </summary>
	private bool IsReadyToBrace(out string reason)
	{
		reason = string.Empty;
		try
		{
			if (UavPhoneHotkeyController.IsAnyPhonePresentationActive || UavDeviceActivationController.IsActive)
			{
				reason = "the uplink is in your hand";
			}
			else if (_player.IsInventoryOpened)
			{
				reason = "your inventory is open";
			}
			else if (_player.Environment == EnvironmentType.Indoor)
			{
				reason = "you are indoors";
			}
			else if (_player.BtrState != EPlayerBtrState.Outside)
			{
				reason = "you are in a vehicle";
			}
			else if (_player.MovementContext != null && _player.MovementContext.IsInPronePose)
			{
				reason = "you are still prone";
			}
			else
			{
				Vector3 offset = _player.Position - _site.KitPosition;
				float vertical = Mathf.Abs(offset.y);
				offset.y = 0f;
				if (offset.magnitude > _tuning.AttachRadiusMeters || vertical > 1.6f)
				{
					reason = "you are not at the kit";
				}
			}
		}
		catch (Exception)
		{
			// Unknown state: let the brace's own checks decide.
			return true;
		}

		return string.IsNullOrEmpty(reason);
	}

	/// <summary>
	/// The player was not ready: the aircraft breaks off, pulls up over the balloon and flies the
	/// racetrack back for one more pass. The flight was cleared and timed against the payment window
	/// at launch (<see cref="PlanGoAround"/>); the second catch replaces the first.
	/// </summary>
	private void StartGoAround(string reason)
	{
		// From the exact break-off point on the approach, so the aircraft does not jump.
		_goAroundStart = _catchTime - _goAround.BreakOffSecondsBeforeCatch;
		_catchTime = _goAroundStart + _goAround.SecondsToNewCatch;
		_warnedOutOfRange = false;
		_standUpRequested = false;
		_finalCallDone = false;
		_lineCallAt = _clock;
		_effects = FultonEffectSchedule.ForGoAround(_goAroundStart, _goAround.BalloonSeconds, _catchTime, _tuning.AircraftApproachSeconds);
		// The pass over the balloon is the one whose flyby recording is already playing: let it play on.
		_nextPass = 0;
		while (_nextPass < _effects.PassTimes.Count && _effects.FlybyStart(_nextPass) <= _clock)
		{
			_nextPass++;
		}

		_nextFlare = 0;
		FireSupportPlugin.LogSource.LogInfo(
			$"TSC Fulton go-around: {reason}; turning {(_goAround.TurnSide > 0 ? "right" : "left")}, new catch in {SecondsToCatch:0.0}s.");
		Callout($"No hook-up, {reason}. Going around: one more pass, {FultonCallouts.TimeOut(SecondsToCatch)}.");
		FultonBotAttention.Alert(_site.KitPosition, BalloonStation(), "go-around");
	}

	private void BeginBrace()
	{
		if (!IsPaymentPresent())
		{
			MissPickup("The Fulton kit is gone. Pickup called off.", "kit no longer on the ground at the brace");
			return;
		}

		if (UavPhoneHotkeyController.IsAnyPhonePresentationActive || UavDeviceActivationController.IsActive)
		{
			MissPickup("Uplink still in hand at the brace. Fulton pickup missed.", "phone presentation active at brace");
			return;
		}

		FultonSiteResult recheck = FultonSiteValidator.Recheck(_player, _site, _plan, _tuning.AttachRadiusMeters);
		if (!recheck.Ok)
		{
			MissPickup($"Fulton pickup missed: {recheck.PlayerMessage}", recheck.Detail);
			return;
		}

		// A suit-up still running is finished now (the harness on); a player waiting at the kit after it is still held.
		_suitUp?.EndForBrace();
		if (!_carrier.IsAcquired && !_carrier.TryAcquire(_player, out string error))
		{
			MissPickup("Could not clip in. Fulton pickup missed.", error);
			return;
		}

		_braced = true;
		_lifecycle.TryAdvance(FultonPhase.Bracing);
		AttachHarness();
		// The hands take the harness's handles (the right one catches the carabiner on its way up).
		if (FultonSettings.BodyOnTheLine?.Value ?? true)
		{
			_dangle?.BeginArms(_harness);
		}
		_braceStartRoot = _player.Position;
		_braceStartClock = _clock;
		try
		{
			_player.MovementContext.SetPoseLevel(BracePoseLevel, force: true);
		}
		catch (Exception)
		{
			// Brace posture is cosmetic.
		}

		if (_harness != null && _harness.HasClip && _kit != null && _suitUp != null && _suitUp.ClippedIn)
		{
			// Round 23: clipped in at the kit after the suit-up: the carabiner is in the ring already (its lead from the can).
			_harness.SeatClip();
			FireSupportPlugin.LogSource.LogInfo($"TSC Fulton clip-in: done at the kit (the clip on side {_kit.PlayerClipSide}); the brace finds the player clipped in.");
			Notify("Clipped in. Brace for the snatch!");
		}
		else if (_harness != null && _harness.HasClip && _kit != null)
		{
			// The player's carabiner comes up off the can on its lead into view and clips in; the notice comes with the click.
			// Round 22: the one on the side of the can the player braces at.
			if (_kit.TryTakeClip(_site.KitPosition, out Vector3 rest, out Quaternion restRotation))
			{
				FireSupportPlugin.LogSource.LogInfo($"TSC Fulton clip-in: the clip on side {_kit.PlayerClipSide} of the kit, the one nearest the brace point.");
			}

			_clipIn = new FultonClipIn(_player, _harness, rest, restRotation, FultonSettings.ClipInCamera?.Value ?? true);
		}
		else
		{
			Notify("Clipped in. Brace for the snatch!");
		}
	}

	/// <summary>The kit paying for this pickup is still where it was set down (always true when none is).</summary>
	private bool IsPaymentPresent()
	{
		try
		{
			return _options.PaymentPresent == null || _options.PaymentPresent();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton kit check failed: {ex.Message}");
			return false;
		}
	}

	/// <summary>Cargo: nobody to clip in; the bag must still lie where it was and the sky be clear.</summary>
	private void BeginCargoBrace()
	{
		if (!IsPaymentPresent())
		{
			MissPickup("The Fulton kit is gone. Pickup called off.", "kit no longer on the ground at the brace");
			return;
		}

		if (!_options.Cargo.IsIntact)
		{
			MissPickup("The cargo was moved. Fulton pickup called off.", "cargo no longer where it was left");
			return;
		}

		FultonSiteResult recheck = FultonSiteValidator.RecheckSite(_site, _plan);
		if (!recheck.Ok)
		{
			MissPickup($"Fulton cargo pickup called off: {recheck.PlayerMessage}", recheck.Detail);
			return;
		}

		_lifecycle.TryAdvance(FultonPhase.Bracing);
		_braceStartClock = _clock;
	}

	private void TickBrace()
	{
		float catchTime = _catchTime;
		bool cargo = _options.IsCargo;
		if (!cargo)
		{
			float slide = Mathf.Clamp01((_clock - _braceStartClock) / AttachSlideSeconds);
			Vector3 root = Vector3.Lerp(_braceStartRoot, _site.KitPosition, Mathf.SmoothStep(0f, 1f, slide));
			_carrier.Carry(root);
		}

		if (_balloon != null)
		{
			_balloon.SetScale(1f);
			_balloon.Place(BalloonStation() + BalloonSway(1f), BalloonRotation());
		}

		PlaceAircraft();
		if (_clipIn != null && !_clipIn.IsDone)
		{
			// The carabiner hangs on the player's lanyard from the can's master link (the balloon's line runs on up from the link).
			Vector3 upper = _kit != null ? _kit.LineOrigin : _balloon != null ? _balloon.LineAttach : _site.ToWorld(_plan.CatchPoint);
			Vector3? aircraft = _aircraft?.Transform != null ? _aircraft.CatchPointWorld : (Vector3?)null;
			if (_clipIn.Tick(_clock - _braceStartClock, upper, aircraft))
			{
				_carrier.Shake(0.3f);
				Notify("Clipped in. Brace for the snatch!");
			}
		}

		HoldClipInHand();

		if (_clock < catchTime)
		{
			return;
		}

		if (_clipIn != null && !_clipIn.IsSnapped)
		{
			_clipIn.Finish();
		}

		_dangle?.SetHold(null, Quaternion.identity, 0f);
		if (!IsPaymentPresent())
		{
			// The kit was taken while in use: no catch on a payment that is gone (refunded: nothing is put back).
			MissPickup("The Fulton kit is gone. Pickup called off.", "kit no longer on the ground at the catch");
			return;
		}

		if (cargo && !_options.Cargo.CanStow(out string stowError))
		{
			// Nothing was taken: the bag and the kit are put back.
			MissPickup($"{FultonCallouts.Say("Couldn't take the cargo.")} {stowError}", $"cargo not stowed: {stowError}");
			return;
		}

		FultonSettlement settlement = _lifecycle.Catch(cargo || IsPlayerAlive());
		if (settlement != FultonSettlement.Commit)
		{
			// Catch is refused only for a dead or already-settled player.
			HandleDeath();
			return;
		}

		// The kit is committed before the bag moves, so a stowed bag is never followed by a refund.
		if (cargo && !_options.Cargo.TryStow(out string lateError))
		{
			// It could be stowed a moment ago: should never happen. The kit is spent; the bag stays where it lies.
			FireSupportPlugin.LogSource.LogError($"TSC Fulton cargo passed its check but could not be stowed at the catch: {lateError}");
			_options.Cargo.Restore();
			MissPickup($"{FultonCallouts.Say("Lost the cargo off the line.")} The backpack is back where it was.", $"cargo not stowed after the catch: {lateError}");
			return;
		}

		FireSupportPlugin.LogSource.LogInfo(cargo
			? "TSC Fulton cargo line caught; the bag is stowed for delivery and the kit is used up."
			: "TSC Fulton line caught; authorization commits now.");
		if (!cargo)
		{
			try
			{
				_player.MovementContext.SetPoseLevel(1f, force: true);
			}
			catch (Exception)
			{
			}
		}

		if (_balloon != null)
		{
			_balloon.Release(_site.Rotation * new Vector3(0f, 10f, 12f) + _wind.Downwind * (8f * Mathf.Min(1f, _wind.Strength)));
		}

		// Round 21: the line takes the player first; its tail pays out of the kit after them, the clips on the other three
		// sides coming off the can in turn (FultonLineTail; round 22). A cargo line runs from the bag, so the can keeps its clips.
		if (!cargo && _kit != null && _tail == null)
		{
			_tail = new FultonLineTailProp(_kit.TakeSpares(_site.KitPosition));
		}

		Callout(cargo ? "Hook-up! Cargo's on the line." : "Hook-up! We have you.");
		RaiseCaught();
		_lifecycle.TryAdvance(FultonPhase.Towing);
		if (!cargo)
		{
			// EFT's own extraction countdown from the hook-up on, through the tow and the winch: it runs
			// out as the winch reaches the bay and the extraction is called (a development run is set
			// down then instead). Taken down early if the ride ends any other way.
			FultonExtractionCountdown.Show(SecondsToExtraction(_clock - _catchTime));
			// From the snatch the body hangs from the ring and swings on the line, the hands on the handles.
			if (FultonSettings.BodyOnTheLine?.Value ?? true)
			{
				_dangle?.Begin(_harness);
			}
		}

		TickTow(0f);
	}

	/// <summary>
	/// The body on the line (FultonDangle) for this ride, planned with the flight (the same plan,
	/// airframe, wind and facing give the same pose anywhere). Null for cargo, with the setting off, or
	/// when the body is not the skeleton it is made for.
	/// </summary>
	private void PrepareBodyOnTheLine()
	{
		// The same rig poses the suit-up at the kit and the body on the line (each with its own setting).
		if (_options.IsCargo || !((FultonSettings.BodyOnTheLine?.Value ?? true) || (FultonSettings.SuitUp?.Value ?? true)))
		{
			return;
		}

		try
		{
			Vector3 windSite = Quaternion.Inverse(_site.Rotation) *
			                   (new Vector3(_wind.Vector.x, 0f, _wind.Vector.y) * FultonDangle.WindSpeedPerStrength);
			FultonDanglePlan plan = FultonDangle.Plan(_plan, _site.Airframe, new System.Numerics.Vector3(windSite.x, windSite.y, windSite.z),
				-System.Numerics.Vector3.UnitZ);
			_dangle = FultonDangleRig.Create(_player, plan, _site, AimClipAfterPose);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton body on the line unavailable: {ex.Message}");
			_dangle = null;
		}
	}

	/// <summary>
	/// The right hand on the carabiner while the clip-in has it there (<see cref="FultonClipIn.HandWeight"/>),
	/// else on its handle.
	/// </summary>
	private void HoldClipInHand()
	{
		if (_dangle == null)
		{
			return;
		}

		float weight = _clipIn != null && !_clipIn.IsDone ? _clipIn.HandWeight : 0f;
		// Held upright in front as a pole is, thumb up, the back of the hand to the right and front (FultonBodySolver.CarabinerBackOfHand).
		float turn = FultonBodySolver.CarabinerBackOfHandTurn * Mathf.Deg2Rad;
		Vector3 backOfHand = _player.Transform.right * Mathf.Cos(turn) + _player.Transform.forward * Mathf.Sin(turn);
		if (weight > 0f && _harness != null && _harness.TryGetClipGrip(backOfHand, out Vector3 grip, out Quaternion rotation))
		{
			_dangle.SetHold(grip, rotation, weight);
		}
		else
		{
			_dangle.SetHold(null, Quaternion.identity, 0f);
		}
	}

	/// <summary>Once the body is posed for the frame, the carabiner (riding on the chest) points up the line again.</summary>
	private void AimClipAfterPose()
	{
		if (_harness != null && _braced && _lastLineUpper.HasValue && _carrier.IsAcquired && (_clipIn == null || _clipIn.IsDone))
		{
			_harness.AimClip(_lastLineUpper.Value);
		}
	}

	/// <summary>
	/// The snatch camera: from the hook-up the view swings down to the player's feet, in front of
	/// them, and follows them as the line sweeps them off the ground (where the body on the line has
	/// them, else just ahead of and below the eye); about two seconds after lift-off it is the
	/// player's again. First person only (in third person the look turns the body, not a view), and
	/// once turned off or left mid-swing it stays the player's for the rest of the ride.
	/// </summary>
	private void DriveSnatchCamera(float tau)
	{
		if (_snatchViewDone || _player == null)
		{
			return;
		}

		if (!FultonSnatchView.IsHeld(tau, _plan.LiftOffTime))
		{
			_snatchViewDone = true;
			return;
		}

		if (!(FultonSettings.SnatchCamera?.Value ?? true) || _player.PointOfView != EPointOfView.FirstPerson)
		{
			_snatchViewDone = _snatchViewStarted;
			return;
		}

		try
		{
			if (!_snatchViewStarted)
			{
				_snatchViewStarted = true;
				_snatchViewFrom = _player.Rotation;
				_snatchView = _player.Rotation;
			}

			Vector3 facing = _site.ToWorldDirection(-System.Numerics.Vector3.UnitZ);
			// Where the plan has the feet from the eye; standing as EFT animates the body (the setting off),
			// just ahead of and below the eye.
			Vector3 toward = _dangle != null && _dangle.TryGetFeetFromEye(out Vector3 feet) ? feet : facing * 1.2f - Vector3.up * 1.6f;
			System.Numerics.Vector2 angles = FultonSnatchView.Angles(new System.Numerics.Vector3(toward.x, toward.y, toward.z),
				new System.Numerics.Vector3(facing.x, facing.y, facing.z));
			var wanted = new Vector2(angles.X, Mathf.Clamp(angles.Y, FultonSnatchView.MinPitch, FultonSnatchView.MaxPitch));
			if (tau < FultonSnatchView.SwingSeconds)
			{
				float k = Mathf.SmoothStep(0f, 1f, tau / FultonSnatchView.SwingSeconds);
				_snatchView = new Vector2(Mathf.LerpAngle(_snatchViewFrom.x, wanted.x, k), Mathf.Lerp(_snatchViewFrom.y, wanted.y, k));
			}
			else
			{
				float follow = 1f - Mathf.Exp(-Time.deltaTime / FultonSnatchView.FollowSeconds);
				_snatchView = new Vector2(Mathf.LerpAngle(_snatchView.x, wanted.x, follow), Mathf.Lerp(_snatchView.y, wanted.y, follow));
			}

			_player.Rotation = _snatchView;
		}
		catch (Exception ex)
		{
			// The view is cosmetic: leave it to the player.
			_snatchViewDone = true;
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton snatch camera stopped: {ex.Message}");
		}
	}

	/// <summary>From <paramref name="tau"/> seconds after the catch to the extraction call: the rest of the tow and the winch.</summary>
	private float SecondsToExtraction(float tau) => _tuning.TowSeconds + FultonWinch.Seconds - Mathf.Max(0f, tau);

	/// <summary>
	/// After the catch: the planned tow, then the winch up to the hatch (the view fading to black
	/// as it is reached), then the hold at the hatch until the raid ends (FultonSiteValidator.HarnessAt).
	/// </summary>
	private void TickTow(float dt)
	{
		float tau = _clock - _catchTime;
		float winchTime = tau - _tuning.TowSeconds;
		bool cargo = _options.IsCargo;
		Vector3 harness = _site.ToWorld(FultonSiteValidator.HarnessAt(_plan, _site.Airframe, tau));
		Vector3 root = harness - Vector3.up * _plan.HarnessHeight;
		Vector3 catchPoint = _site.ToWorld(_plan.AircraftPointAt(tau));
		_lastAircraftCatchPoint = catchPoint;
		Vector3 aircraftVelocity = _site.ToWorldDirection(FultonFlightPlanner.AircraftVelocity(_tuning, tau));
		_aircraft?.PlaceByCatchPoint(catchPoint, Quaternion.LookRotation(aircraftVelocity, Vector3.up));
		if (cargo)
		{
			// Hanging by its handle under the line.
			Vector3 toAircraft = winchTime < 0f ? catchPoint - harness : _site.ToWorld(Hatch(tau)) - harness;
			_options.Cargo.Place(harness, Quaternion.FromToRotation(Vector3.up, toAircraft.sqrMagnitude > 1e-4f ? toAircraft.normalized : Vector3.up) *
			                              Quaternion.Euler(0f, _site.HeadingDegrees, 0f));
		}
		else
		{
			_carrier.Carry(root);
			// EFT takes its countdown panel down when the player leaves an extraction zone, as the tow
			// does when the pickup was braced in one: it is put back.
			FultonExtractionCountdown.KeepShowing();
			_dangle?.SetTime(tau);
			if (_dangle != null && !(FultonSettings.BodyOnTheLine?.Value ?? true))
			{
				// Turned off mid-ride: the body goes back to EFT's animation (FadeOut does nothing once it has).
				_dangle.FadeOut(DangleFadeOutSeconds);
			}

			DriveSnatchCamera(tau);
		}

		if (winchTime < 0f)
		{
			FultonFlightSample sample = _plan.Evaluate(tau);
			if (!_snatchPlayed && sample.LineTaut)
			{
				_snatchPlayed = true;
				_tether?.Snatch(1f);
				if (cargo)
				{
					FultonSounds.Play(_kit != null ? _kit.Root : gameObject, FultonSounds.Snatch, 1f, 4f, 90f, 1f);
				}
				else
				{
					_carrier.Shake(0.9f);
					_ride?.Snatch(_player);
					FultonSounds.Play(_harness != null ? _harness.Root : _player?.gameObject, FultonSounds.Snatch, 1f, 2f, 60f, 0.5f);
				}

				_nextShake = _clock + 0.12f;
			}
			else if (!cargo && _snatchPlayed && _clock >= _nextShake && sample.LiftAcceleration > 4f)
			{
				// Buffeting proportional to line load while accelerating.
				_carrier.Shake(Mathf.Clamp01(sample.LiftAcceleration / _tuning.MaxLiftAcceleration) * 0.35f);
				_nextShake = _clock + 0.18f;
			}

			if (_ride != null)
			{
				_ride.SetLoad(sample.LiftAcceleration / _tuning.MaxLiftAcceleration);
				_ride.SetAirSpeed(new Vector3(sample.HarnessVelocity.X, sample.HarnessVelocity.Y, sample.HarnessVelocity.Z).magnitude);
			}
		}
		else
		{
			if (!_winchCallDone && !_holdAfterExtraction)
			{
				_winchCallDone = true;
				Callout(cargo ? "Reeling it in." : "Reeling you in.");
			}

			if (_ride != null)
			{
				_ride.SetLoad(0.15f);
				_ride.SetAirSpeed(aircraftVelocity.magnitude);
				_ride.Fade = FultonWinch.Fade(winchTime);
			}
		}

		if (_holdAfterExtraction)
		{
			// Only after a session stop: a Fika extraction hands the player to Fika at once (CompleteTow).
			float holdLimit = ExtractionHoldTimeoutSeconds;
			if (_clock - _extractionAt > holdLimit)
			{
				FireSupportPlugin.LogSource.LogWarning(
					$"TSC Fulton: raid still running {holdLimit:0.0}s after the extraction call; setting the player down at the pickup point.");
				SetDown();
				Warn("The raid did not end after the Fulton extraction. You were set down at the pickup point.");
				RaiseLandedAfterExtraction();
			}

			return;
		}

		if (_lifecycle.Phase == FultonPhase.Towing && winchTime >= FultonWinch.Seconds)
		{
			CompleteTow();
		}
	}

	/// <summary>The aircraft's hatch, <paramref name="tau"/> seconds after the catch (site frame).</summary>
	private System.Numerics.Vector3 Hatch(float tau) =>
		FultonWinch.Hatch(_plan, _site.Airframe.ReleaseBehindCatch, _site.Airframe.ReleaseAboveCatch, tau);

	/// <summary>The winch has reached the hatch and the view is black: extract, set down, or stow the cargo.</summary>
	private void CompleteTow()
	{
		if (_options.IsCargo)
		{
			// Aboard: the bag was stowed for delivery at the catch.
			_options.Cargo.HideVisual();
			Callout("Cargo's aboard. It'll be waiting for you after the raid.");
			FinishSequence(FultonOutcome.CargoDelivered, null);
			return;
		}

		if (_options.LowerInsteadOfExtract)
		{
			SetDown();
			FinishSequence(FultonOutcome.Recovered, "Development Fulton run complete: winched aboard, then set down at the pickup point.");
			return;
		}

		if (!_lifecycle.TryRequestExtraction(IsPlayerAlive()))
		{
			HandleDeath();
			return;
		}

		bool invoked;
		try
		{
			invoked = _options.ExtractionEndpoint != null && _options.ExtractionEndpoint(_player);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton extraction endpoint failed: {ex}");
			invoked = false;
		}

		if (!invoked)
		{
			// The extraction itself did not happen, so the player is set down
			// rather than reported extracted.
			_lifecycle.MarkExtractionFailed();
			SetDown();
			FinishSequence(FultonOutcome.Recovered, null);
			Warn("Extraction could not be completed. You were set down at the pickup point.");
			return;
		}

		_extractionAt = _clock;
		if (FultonExtraction.LastViaFika)
		{
			// Fika's extract moves the player itself, as at the hoist: never carry them after it, and never set them down.
			ClearFade();
			ReleasePlayer(restoreHands: false);
			FireSupportPlugin.LogSource.LogInfo("TSC Fulton: extracted through Fika; the player is handed to Fika.");
			FinishSequence(FultonOutcome.Extracted, null);
			return;
		}

		_holdAfterExtraction = true;
		FinishSequence(FultonOutcome.Extracted, null);
	}

	/// <summary>
	/// Behind the black screen: puts the player down on the brace point (ground the site was cleared
	/// on) and hands them back; the view then fades in.
	/// </summary>
	private void SetDown()
	{
		FultonExtractionCountdown.Close();
		// Behind the black screen: back to EFT's own animation and rendering before the player is put down.
		_dangle?.Stop("set down at the pickup point");
		_holdAfterExtraction = false;
		_recovering = false;
		_setDown = true;
		_setDownAt = _clock;
		if (_ride != null)
		{
			_ride.Fade = 1f;
			_ride.SetAirSpeed(0f);
			_ride.SetLoad(0f);
		}

		if (_tether != null)
		{
			_tether.Visible = false;
		}

		bool alive = IsPlayerAlive();
		if (alive)
		{
			_carrier.Carry(_site.KitPosition);
		}

		ReleasePlayer(restoreHands: alive);
	}

	private void BeginRecovery(Vector3 root, System.Numerics.Vector3 planVelocity)
	{
		FultonExtractionCountdown.Close();
		// Lowered off the planned path: the body is handed back to EFT's animation.
		_dangle?.FadeOut(DangleFadeOutSeconds);
		_recovering = true;
		_holdAfterExtraction = false;
		if (!_lifecycle.IsTerminal)
		{
			_lifecycle.TryAdvance(FultonPhase.Recovering);
		}

		_recoveryRoot = root;
		_recoveryVelocity = _site.ToWorldDirection(planVelocity);
		_recoveryGroundY = TryFindGroundBelow(root, out float ground) ? ground : _site.KitPosition.y;
		if (_tether != null)
		{
			_tether.Visible = false;
		}

		if (_ride != null)
		{
			_ride.Fade = 0f;
		}
	}

	private void TickRecovery(float dt)
	{
		// Horizontal motion bleeds off along the validated path, then a steady
		// vertical descent to the surface found directly below.
		Vector3 horizontal = new(_recoveryVelocity.x, 0f, _recoveryVelocity.z);
		horizontal *= Mathf.Exp(-dt / RecoveryHorizontalTau);
		_recoveryVelocity = new Vector3(horizontal.x, 0f, horizontal.z);
		_recoveryRoot += horizontal * dt;
		// The drift leaves the point measured at the start; follow the surface
		// actually below (roof, slope). Without a hit keep the last known ground.
		if (TryFindGroundBelow(_recoveryRoot, out float ground))
		{
			_recoveryGroundY = ground;
		}

		if (horizontal.magnitude < 1f)
		{
			_recoveryRoot.y = Mathf.Max(_recoveryGroundY, _recoveryRoot.y - RecoveryDescentSpeed * dt);
		}

		_carrier.Carry(_recoveryRoot);
		if (_recoveryRoot.y - _recoveryGroundY <= 0.02f && horizontal.magnitude < 1f)
		{
			_recovering = false;
			ReleasePlayer(restoreHands: true);
			if (!_lifecycle.IsTerminal)
			{
				FinishSequence(FultonOutcome.Recovered, "You were lowered safely. The Fulton extraction did not complete.");
			}
			else if (_lifecycle.Outcome == FultonOutcome.Extracted)
			{
				// The extraction call succeeded but the raid kept running.
				Warn("The raid did not end after the Fulton extraction. You were lowered safely.");
				RaiseLandedAfterExtraction();
			}
		}
	}

	private void TickAfterFinish(float dt)
	{
		if (_recovering)
		{
			TickRecovery(dt);
			return;
		}

		if (_holdAfterExtraction && _carrier.IsAcquired)
		{
			if (!IsPlayerAlive())
			{
				ClearFade();
				ReleasePlayer(restoreHands: false);
				_holdAfterExtraction = false;
			}
			else
			{
				TickTow(dt);
			}

			return;
		}

		if (_setDown && _ride != null)
		{
			// Back on the ground: the black screen lifts.
			_ride.Fade = 1f - Mathf.SmoothStep(0f, 1f, (_clock - _setDownAt - SetDownBlackSeconds) / SetDownFadeInSeconds);
		}

		// Aircraft departs along its plan (or its go-around); props linger briefly, then everything goes.
		AnimateDrop(announce: false);
		if (_aircraft != null)
		{
			float tau = _clock - _catchTime;
			if (tau < 0f)
			{
				PlaceAircraft();
			}
			else
			{
				Vector3 catchPoint = _site.ToWorld(_plan.AircraftPointAt(tau));
				Vector3 velocity = _site.ToWorldDirection(FultonFlightPlanner.AircraftVelocity(_tuning, tau));
				_aircraft.PlaceByCatchPoint(catchPoint, Quaternion.LookRotation(velocity, Vector3.up));
			}
		}

		if (_finishedAt >= 0f && _clock - _finishedAt > PostFinishLingerSeconds)
		{
			Destroy(gameObject);
		}
	}

	private void DrawLine(float dt)
	{
		if (_harness != null)
		{
			// Before the brace EFT draws you in first person without your body or what you wear (their shadows only):
			// the harness put on in the suit-up, or in hands that are not drawn, is drawn so too rather than hanging in
			// front of you. From the brace the rig draws your body again, and the harness is drawn with it: not before the
			// view has left EFT's camera spot in the neck (FultonDangleRig.DrawBodyFrom; drawn from the brace's first frame
			// the belt crossed the lens, playtest 6), and in full at once where the rig is not to draw the body (its
			// setting off, or no rig).
			bool firstPerson = _player != null && _player.PointOfView == EPointOfView.FirstPerson;
			bool drawsBody = _dangle != null && _dangle.DrawsFirstPersonBody;
			bool bodyComing = _dangle != null && _dangle.IsRunning && (FultonSettings.FirstPersonBody?.Value ?? true);
			_harness.SetFirstPersonBare(FultonSuitUpPolicy.HarnessShadowOnly(firstPerson, _harness.IsInKit, drawsBody, _braced, bodyComing));

			// While the body on the line places the camera, the rig keeps the harness clear of it, after the pose. Packed
			// in the kit, or not shown yet, nothing of it comes near the lens.
			if (_harness.IsVisible && !_harness.IsInKit && (_dangle == null || !_dangle.PlacedCameraRecently))
			{
				Camera camera = Camera.main;
				if (camera != null)
				{
					_harness.KeepClearOf(camera.transform.position);
				}
			}
		}

		if (_tether == null)
		{
			return;
		}

		// No line until the kit is down and open; an airdrop's kit is still aboard or falling.
		if (_recovering || _setDown || (_lifecycle.IsTerminal && !_holdAfterExtraction) || _lifecycle.Phase == FultonPhase.Delivering)
		{
			_tether.Visible = false;
			_tail?.Hide();
			return;
		}

		Vector3? lower = null;
		Vector3 upper;
		float slack;
		Vector3 sway = Vector3.zero;
		Vector3? via = null;
		// Round 20: clipped in before the catch, the balloon's line still runs from the can (round 22: the fairlead on the
		// back of its rim), and the player's lead from there to the carabiner in the chest ring.
		bool lanyard = !_options.IsCargo && _kit != null && _kit.ClipTaken && _harness != null && _harness.HasClip &&
		               FultonLifecycle.IsPreCatch(_lifecycle.Phase);
		if (_options.IsCargo)
		{
			lower = _options.Cargo.LineAttach;
		}
		else if (_braced && _carrier.IsAcquired && _player != null && !lanyard)
		{
			lower = _harness != null ? _harness.LineAttach : HarnessPoint(_player);
		}
		else if (_kit != null)
		{
			lower = _kit.LineOrigin;
		}

		switch (_lifecycle.Phase)
		{
			case FultonPhase.Deploying:
			case FultonPhase.Inflating:
			case FultonPhase.Approaching:
			case FultonPhase.Bracing:
				if (_balloon == null || lower == null)
				{
					_tether.Visible = false;
					return;
				}

				upper = _balloon.LineAttach;
				// Balloon lift keeps the line nearly straight; a little drift and slack bow it. A short
				// line (the balloon still filling over the kit) is pulled taut by the balloon.
				float paidOut = Mathf.Clamp01(Vector3.Distance(lower.Value, upper) / FullSwayLineMeters);
				slack = 0.4f * paidOut;
				sway = _site.Rotation * new Vector3(0.6f * Mathf.Sin(_clock * 0.7f), 0f, 0.4f) * (paidOut * WindSwayScale);
				break;
			default:
				if (lower == null)
				{
					_tether.Visible = false;
					_tail?.Hide();
					return;
				}

				float tau = _clock - _catchTime;
				if (tau > _tuning.TowSeconds)
				{
					// The winch line runs straight up into the hatch.
					upper = _site.ToWorld(Hatch(tau));
					slack = 0f;
					break;
				}

				FultonFlightSample sample = _plan.Evaluate(tau);
				upper = _aircraft != null ? _aircraft.CatchPointWorld : _lastAircraftCatchPoint;
				slack = sample.Slack;
				if (_aircraft != null && _aircraft.TryGetBellyRoute(lower.Value, out Vector3 fairlead))
				{
					// The player rides level with the belly line: the line bears on the belly.
					via = fairlead;
				}

				break;
		}

		// The clip-in places the carabiner itself (in view, then into the ring) until its beat is over.
		if (_harness != null && _braced && _carrier.IsAcquired && (_clipIn == null || _clipIn.IsDone))
		{
			_lastLineUpper = lanyard ? _kit.LineOrigin : via ?? upper;
			_harness.AimClip(_lastLineUpper.Value);
			if (!lanyard)
			{
				lower = _harness.LineAttach;
			}
		}

		_tether.Draw(lower.Value, upper, slack, sway, dt, via);
		DrawLanyard(lanyard, dt);
		if (!FultonLifecycle.IsPreCatch(_lifecycle.Phase))
		{
			TickTail(lower.Value, dt);
		}
		if (_balloon != null && FultonLifecycle.IsPreCatch(_lifecycle.Phase))
		{
			// The red marker flags ride the line a few metres under the balloon, streaming downwind.
			Vector3 flagWind = _wind.IsWindy ? _wind.Downwind : sway.sqrMagnitude > 1e-4f ? sway : _site.Rotation * Vector3.right;
			Camera lens = Camera.main;
			_balloon.PlaceFlags(_tether, flagWind, _clock, lens != null ? lens.transform.position : (Vector3?)null);
		}
	}

	/// <summary>The balloon's strobe and the line's lamps, brightest at night.</summary>
	private void TickLights()
	{
		if (_balloonLights == null)
		{
			return;
		}

		if (_clock >= _nextDarknessCheck)
		{
			_darkness = FultonWeather.Darkness();
			_nextDarknessCheck = _clock + 5f;
		}

		bool onLine = FultonLifecycle.IsPreCatch(_lifecycle.Phase) && _tether != null && _tether.Visible;
		_balloonLights.Tick(Time.time, _darkness, onLine ? _tether : null, Camera.main);
	}

	private bool TryCreateAircraft()
	{
		try
		{
			_aircraft = FultonAircraft.Create(_site.AirframeKind);
			_aircraft.SetEngineAudible(true);
			PlaceAircraft();
			return true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton aircraft could not be created: {ex}");
			// The suit-up may hold the player by now: let go of everything, as every other way the pickup ends does.
			ReleasePlayer(restoreHands: IsPlayerAlive());
			FinishSequence(FultonOutcome.InitializationFailed, "Fulton aircraft unavailable. Pickup aborted.");
			return false;
		}
	}

	/// <summary>
	/// Before the catch: on its arrival leg, then on the airdrop run and turn until it joins the
	/// approach, on a go-around's pull-up and racetrack, then on the approach.
	/// </summary>
	private void PlaceAircraft()
	{
		if (_aircraft == null)
		{
			return;
		}

		if (_ingress != null && _clock < _ingressStart + _ingress.Seconds)
		{
			System.Numerics.Vector3 point = _ingress.Sample(_clock - _ingressStart, out System.Numerics.Vector3 velocity);
			_aircraft.PlaceByCatchPoint(_site.ToWorld(point), Quaternion.LookRotation(_site.ToWorldDirection(velocity), Vector3.up));
			return;
		}

		if (_drop != null)
		{
			float t = _clock + _drop.DeliverySeconds;
			if (t < _drop.JoinTime)
			{
				FultonDropAircraftPose pose = _drop.SampleAircraft(t);
				_aircraft.PlaceByCatchPoint(_site.ToWorld(pose.CatchPoint), _site.Rotation * FultonSiteValidator.DropAttitude(pose));
				return;
			}
		}

		if (_goAround != null && _goAroundStart >= 0f && _clock < _goAroundStart + _goAround.JoinTime)
		{
			FultonDropAircraftPose pose = _goAround.Sample(_clock - _goAroundStart);
			_aircraft.PlaceByCatchPoint(_site.ToWorld(pose.CatchPoint), _site.Rotation * FultonSiteValidator.DropAttitude(pose));
			return;
		}

		PlaceAircraftForApproach(_catchTime - _clock);
	}

	private void PlaceAircraftForApproach(float secondsBeforeCatch)
	{
		if (_aircraft == null)
		{
			return;
		}

		Vector3 catchPoint = _site.ToWorld(_plan.GetApproachPoint(secondsBeforeCatch));
		_aircraft.PlaceByCatchPoint(catchPoint, _site.Rotation);
	}

	private void MissPickup(string message, string detail)
	{
		FireSupportPlugin.LogSource.LogInfo($"TSC Fulton missed pickup: {detail}.");
		ReleasePlayer(restoreHands: true);
		if (_balloon != null)
		{
			_balloon.Release(_site.Rotation * new Vector3(0f, 4f, 2f));
		}

		if (_goAroundStart >= 0f && !_options.IsCargo)
		{
			message = $"{FultonCallouts.Say("Still no hook-up. Calling it off.")} {message}";
		}

		FinishSequence(FultonOutcome.MissedPickup, message);
	}

	/// <summary>A death takes the black off at once: EFT's own death screen is drawn under it.</summary>
	private void ClearFade()
	{
		if (_ride != null)
		{
			_ride.Fade = 0f;
		}
	}

	private void HandleDeath()
	{
		FireSupportPlugin.LogSource.LogInfo($"TSC Fulton: player died during phase {_lifecycle.Phase}.");
		FultonExtractionCountdown.Close();
		ClearFade();
		// EFT's own ragdoll takes the body.
		_dangle?.Stop("the player died");
		ReleasePlayer(restoreHands: false);
		_holdAfterExtraction = false;
		_recovering = false;
		if (_balloon != null && FultonLifecycle.IsPreCatch(_lifecycle.Phase))
		{
			_balloon.Release(Vector3.up * 3f);
		}

		if (!_lifecycle.IsTerminal)
		{
			FinishSequence(FultonOutcome.PlayerDied, null);
		}
	}

	private void Fault(Exception ex)
	{
		FireSupportPlugin.LogSource.LogError($"TSC Fulton sequence fault in phase {_lifecycle.Phase}: {ex}");
		if (_options.IsCargo)
		{
			// Nobody on the line: a stowed bag is delivered whatever happens to the visuals.
			_options.Cargo.HideVisual();
			if (!_lifecycle.IsCommitted)
			{
				// Refunded: the bag and the kit are put back.
				FinishSequence(_lifecycle.ResolveInterruption(FultonOutcome.InitializationFailed), "Fulton cargo pickup aborted.");
			}
			else if (_options.Cargo.IsStowed)
			{
				FinishSequence(FultonOutcome.CargoDelivered, null);
			}
			else
			{
				// Caught but not stowed: the kit is spent, the bag stays where it lies.
				_options.Cargo.Restore();
				FinishSequence(FultonOutcome.MissedPickup, "Fulton cargo pickup aborted. The backpack is back where it was.");
			}

			return;
		}

		if (_lifecycle.IsTerminal)
		{
			ReleaseToGround();
			_recovering = false;
			_holdAfterExtraction = false;
			return;
		}

		if (_lifecycle.IsCommitted && IsPlayerAlive() && !_recovering)
		{
			// Airborne fault after the catch: never strand or drop the player.
			try
			{
				BeginRecovery(_carrier.IsAcquired ? _carrier.LastRoot : _player.Position, System.Numerics.Vector3.Zero);
				return;
			}
			catch (Exception recoveryError)
			{
				FireSupportPlugin.LogSource.LogError($"TSC Fulton recovery failed: {recoveryError}");
			}
		}

		ReleaseToGround();
		_recovering = false;
		FinishSequence(
			_lifecycle.ResolveInterruption(FultonOutcome.InitializationFailed),
			"Fulton pickup aborted.");
	}

	private void FinishSequence(FultonOutcome outcome, string message)
	{
		if (_lifecycle.IsTerminal)
		{
			return;
		}

		FultonSettlement settlement = _lifecycle.Finish(outcome);
		_finishedAt = _clock;
		if (outcome != FultonOutcome.Extracted)
		{
			// Extracted, the countdown runs out by itself as the raid ends.
			FultonExtractionCountdown.Close();
		}

		FireSupportPlugin.LogSource.LogInfo(
			$"TSC Fulton finished: outcome={outcome}, settlement={settlement}, committed={_lifecycle.IsCommitted}, dev={_options.DeveloperRun}.");
		if (!string.IsNullOrEmpty(message))
		{
			if (outcome is FultonOutcome.Cancelled or FultonOutcome.Recovered or FultonOutcome.CargoDelivered)
			{
				Notify(message);
			}
			else
			{
				Warn(message);
			}
		}

		if (_settledCallbackRaised)
		{
			return;
		}

		_settledCallbackRaised = true;
		try
		{
			Settled?.Invoke(this, outcome, settlement);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton settlement callback failed: {ex}");
		}
	}

	private void RaiseLandedAfterExtraction()
	{
		try
		{
			LandedAfterExtraction?.Invoke(this);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton landing callback failed: {ex}");
		}
	}

	private void RaiseCaught()
	{
		try
		{
			Caught?.Invoke(this);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton catch callback failed: {ex}");
		}
	}

	private static bool IsCancelPressed()
	{
		return FultonSettings.IsInitialized && FultonHotkey.Pressed(FultonSettings.CancelKey);
	}

	private bool IsPlayerAlive()
	{
		return _player != null && _player.HealthController != null && _player.HealthController.IsAlive;
	}

	private bool IsPlayerNearKit()
	{
		if (_player == null)
		{
			return false;
		}

		Vector3 offset = _player.Position - _site.KitPosition;
		offset.y = 0f;
		return offset.magnitude <= _tuning.AttachRadiusMeters;
	}

	/// <summary>Where the balloon rides: up the line from the catch point (leaning downwind in wind).</summary>
	private Vector3 BalloonStation() => _site.ToWorld(_plan.PointAboveCatch(BalloonAboveCatch));

	private Quaternion BalloonRotation()
	{
		// A kite balloon weathervanes: nose into the wind. In calm air, nose into the aircraft's approach.
		return _wind.IsWindy
			? Quaternion.Euler(0f, _wind.IntoWindYaw, 0f)
			: Quaternion.Euler(0f, _site.HeadingDegrees + 180f, 0f);
	}

	/// <summary>The line and balloon drift more in wind.</summary>
	private float WindSwayScale => 1f + 1.2f * Mathf.Min(1f, _wind.Strength);

	/// <summary>The player's lead from where the line leaves the kit to the carabiner (in the hand, then in the chest ring), until the catch.</summary>
	private void DrawLanyard(bool shown, float dt)
	{
		if (!shown || _kit == null || _harness == null)
		{
			if (_lanyard != null)
			{
				_lanyard.Visible = false;
			}

			return;
		}

		_lanyard ??= new FultonTether();
		_lanyard.Draw(_harness.LineAttach, _kit.LineOrigin, LanyardSlack, Vector3.zero, dt);
	}

	/// <summary>
	/// The line's tail below the player from the snatch (round 21, FultonLineTailProp): drawn out of the kit after the
	/// chest ring (round 22: through the fairlead on the back of its rim), the clips on the other three sides coming off
	/// the can in turn, then hanging and streaming in the ride's air, draped round the body rather than through it.
	/// </summary>
	private void TickTail(Vector3 top, float dt)
	{
		if (_tail == null || _kit == null)
		{
			return;
		}

		Transform chest = _dangle?.Bone(FultonBone.Spine3) ?? _player?.PlayerBones?.Spine3?.Original;
		Transform pelvis = _dangle?.Bone(FultonBone.Pelvis) ?? _player?.PlayerBones?.Pelvis?.Original;
		if (chest != null && pelvis != null)
		{
			Transform left = _dangle?.Bone(FultonBone.LFoot);
			Transform right = _dangle?.Bone(FultonBone.RFoot);
			Vector3 feet = left != null && right != null ? (left.position + right.position) * 0.5f : pelvis.position + Vector3.down * 0.9f;
			_tail.SetBody(chest.position, pelvis.position, feet);
		}
		else
		{
			_tail.ClearBody();
		}

		Vector3 wind = new Vector3(_wind.Vector.x, 0f, _wind.Vector.y) * FultonDangle.WindSpeedPerStrength;
		_tail.Tick(top, _kit.LineOrigin, wind, _kit.Position.y, dt);
		if (!_tailLogged && _tail.IsFullyOut)
		{
			_tailLogged = true;
			FireSupportPlugin.LogSource.LogInfo(
				$"TSC Fulton line tail out of the kit {_tail.AllOutAt:0.00}s after the catch: the clips on sides {Sides()} came off at " +
				$"{_tail.ClipOutAt(0):0.00}s, {_tail.ClipOutAt(1):0.00}s and {_tail.ClipOutAt(2):0.00}s.");
		}
	}

	/// <summary>The sides of the clips on the tail, in the order they came off ("?" before the clip-in took the player's).</summary>
	private string Sides()
	{
		int[] sides = FultonKitProp.SpareSides(_kit != null ? _kit.PlayerClipSide : 0);
		return sides.Length == 3 ? $"{sides[0]}, {sides[1]} and {sides[2]}" : "?";
	}

	/// <summary>
	/// The launch (round 20, FultonBalloonLaunch): the charge's hiss builds as the kit opens, then the bang kicks the lid
	/// open and down the side, a puff of gas comes out of the mouth and the packed balloon is fired out of it.
	/// </summary>
	private void TickLaunch(float launch)
	{
		if (_kit == null)
		{
			return;
		}

		// Round 23: after a pull the charge hisses from the arming to the bang (the end of the kit's hiss), else over the kit's opening.
		bool pulled = LaunchIsPulled;
		float hissSeconds = pulled ? FultonLaunchPull.HissSeconds : FultonAudioMath.HissSeconds;
		if (!_hissPlayed && _clock >= launch - hissSeconds)
		{
			_hissPlayed = true;
			_hiss = FultonSounds.Play(_kit.Root, FultonSounds.HeliumHiss, 0.5f, 1.5f, 35f);
			if (pulled && _hiss != null && _hiss.clip != null)
			{
				_hiss.time = Mathf.Clamp(FultonAudioMath.HissSeconds - hissSeconds, 0f, _hiss.clip.length - 0.01f);
			}
		}

		_kit.ShowLaunch(_clock - launch);
		if (!_launched && _clock >= launch)
		{
			_launched = true;
			// The bang cuts the charge's hiss off (it runs on past the launch when the kit opens in under its 2 s).
			if (_hiss != null)
			{
				_hiss.Stop();
			}

			FultonSounds.Play(_kit.Root, FultonSounds.Launch, 1f, 2.5f, 140f);
			_puff = FultonLaunchPuff.Create(_kit.BalloonStow, _wind.IsWindy ? _wind.Downwind * (3f * Mathf.Min(1f, _wind.Strength)) : Vector3.zero,
				1f - 0.75f * _darkness);
			FireSupportPlugin.LogSource.LogInfo($"TSC Fulton launch at {_clock:0.00}s{(pulled ? ", after the player's pull" : string.Empty)}: the lid is kicked open and the balloon fired out of the canister.");
		}

		_puff?.Tick(Time.deltaTime);
		if (_balloon == null && _clock >= FultonBalloonLaunch.FireTime(launch))
		{
			Quaternion heading = BalloonRotation();
			// Packed small in the mouth, its ring on the mouth (PlaceRisingBalloon places it from now on).
			_balloon = new FultonBalloonProp(_kit.BalloonStow, heading);
			Vector3 ringAtStation = BalloonStation() + BalloonSway(1f) + heading * _balloon.DeployedRingLocal;
			_launchPathMeters = Vector3.Distance(_kit.BalloonStow, ringAtStation);
		}
	}

	/// <summary>
	/// Fired out of the canister's mouth packed small, the balloon fills to full size in about a second as it climbs, rocking
	/// as it swells, and stops on its station at the end of the rise (FultonBalloonLaunch), nose into the wind (or the
	/// approach). It swells from its ring, which rides the climb; the line pays out from the can the whole time (DrawLine).
	/// </summary>
	private void PlaceRisingBalloon()
	{
		FultonBalloonPhase phase = FultonBalloonLaunch.Evaluate(_clock, LaunchTime(), _tuning.BalloonRiseSeconds, _launchPathMeters);
		Quaternion heading = BalloonRotation();
		Quaternion rotation = heading * Quaternion.Euler(phase.Wobble.X, 0f, phase.Wobble.Y);
		_balloon.SetScale(phase.Scale);
		Vector3 ringAtStation = BalloonStation() + BalloonSway(1f) + heading * _balloon.DeployedRingLocal;
		Vector3 ring = Vector3.Lerp(_kit.BalloonStow, ringAtStation, phase.Climb);
		// Ends exactly where TickBrace holds it: the station + BalloonSway(1), level.
		_balloon.Place(ring - rotation * _balloon.DeployedRingLocal, rotation);
		if (phase.Scale >= 0.5f)
		{
			EnsureBalloonLights();
		}
	}

	/// <summary>The night lights come on once the balloon has swelled out of the canister.</summary>
	private void EnsureBalloonLights()
	{
		if (_balloonLights != null || _balloon?.Transform == null)
		{
			return;
		}

		// On short masts on the crown and under the neck, clear of the envelope so their glows show whole.
		_balloonLights = FultonBalloonLights.Create(_balloon, new Vector3(0f, FultonBalloonProp.CrownAbove + 0.12f, 0f),
			new Vector3(0f, -FultonBalloonProp.NeckBelow - 0.08f, 0f));
		if (_balloonLights != null)
		{
			FireSupportPlugin.LogSource.LogInfo($"TSC Fulton balloon lights on (darkness {_darkness:0.00}).");
		}
	}

	private Vector3 BalloonSway(float rise01)
	{
		float amount = Mathf.Lerp(0.2f, 1.6f, rise01) * WindSwayScale;
		return _site.Rotation * new Vector3(Mathf.Sin(_clock * 0.5f) * amount, Mathf.Sin(_clock * 0.9f) * 0.3f,
			Mathf.Cos(_clock * 0.35f) * amount);
	}

	private static Vector3 HarnessPoint(Player player)
	{
		Transform spine = player.PlayerBones?.Spine3?.Original;
		BifacialTransform body = player.Transform;
		if (spine == null)
		{
			return player.Position + Vector3.up * FultonFlightPlanner.DefaultHarnessHeight;
		}

		return spine.position - body.forward * HarnessBackOffset + Vector3.up * 0.06f;
	}

	private static bool TryFindGroundBelow(Vector3 root, out float groundY)
	{
		Vector3 origin = root + Vector3.up * 1f;
		if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 1000f, FultonSiteValidator.ObstacleMask,
			    QueryTriggerInteraction.Ignore))
		{
			groundY = hit.point.y;
			return true;
		}

		groundY = root.y;
		return false;
	}

	/// <summary>
	/// Last-resort release for a fault while the player is still carried: put
	/// a living player on the surface below first, never release them in the air.
	/// </summary>
	private void ReleaseToGround()
	{
		if (_carrier.IsAcquired && IsPlayerAlive())
		{
			try
			{
				Vector3 root = _carrier.LastRoot;
				float ground = TryFindGroundBelow(root, out float hit) ? hit : _site.KitPosition.y;
				if (root.y - ground > 0.05f)
				{
					_carrier.Carry(new Vector3(root.x, ground, root.z));
				}
			}
			catch (Exception ex)
			{
				FireSupportPlugin.LogSource.LogError($"TSC Fulton emergency grounding failed: {ex}");
			}
		}

		ReleasePlayer(restoreHands: IsPlayerAlive());
		if (_ride != null)
		{
			_ride.Fade = 0f;
		}
	}

	/// <summary>Releases every player lock and removes the worn riser.</summary>
	private void ReleasePlayer(bool restoreHands)
	{
		_suitUp?.Abandon();
		_dangle?.Stop(restoreHands ? "the player was released" : "the player was released (dead, or the raid is ending)");
		_carrier.Release(restoreHands);
		DetachHarness();
	}

	private void AttachHarness()
	{
		try
		{
			Transform spine = _player.PlayerBones?.Spine3?.Original;
			if (_harness != null && spine != null)
			{
				// Put on in the suit-up, or still packed in the kit (it did not happen): on now, as before the suit-up.
				bool worn = _harness.IsOn(spine);
				_harness.Wear(spine);
				if (!_harnessFitted)
				{
					_harnessFitted = true;
					_harness.Fit(_player);
				}

				FireSupportPlugin.LogSource.LogInfo(worn && _suitUp != null
					? "TSC Fulton harness: worn since the suit-up; the line's carabiner clips in."
					: worn
						? "TSC Fulton harness: on the body since the suit-up failed; the line's carabiner clips in."
						: "TSC Fulton harness: taken from the kit and put on at the brace.");
				return;
			}

			_harness?.Dispose();
			_harness = FultonHarnessProp.Attach(spine);
			// Over the rig, armour or pack the player wears, measured as they stand at the brace.
			_harness?.Fit(_player);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton harness visual unavailable: {ex.Message}");
			// Packed in the kit or put on in the suit-up before the brace: not left on the body or in the kit.
			try
			{
				_harness?.Dispose();
			}
			catch (Exception dispose)
			{
				FireSupportPlugin.LogSource.LogWarning($"TSC Fulton harness could not be removed: {dispose.Message}");
			}

			_harness = null;
		}
	}

	private void DetachHarness()
	{
		_clipIn?.Dispose();
		_clipIn = null;
		_harness?.Dispose();
		_harness = null;
	}

	private void DisposeProps()
	{
		_dangle?.Stop("the pickup's props were removed");
		_dangle = null;
		DetachHarness();
		_tether?.Dispose();
		_tether = null;
		_lanyard?.Dispose();
		_lanyard = null;
		_tail?.Dispose();
		_tail = null;
		_puff?.Dispose();
		_puff = null;
		_aircraft?.Dispose();
		_aircraft = null;
		_balloonLights?.Dispose();
		_balloonLights = null;
		_balloon?.Dispose();
		_balloon = null;
		_kit?.Dispose();
		_kit = null;
		_chute?.Dispose();
		_chute = null;
		_ride?.Dispose();
		_ride = null;
		_options.Cargo?.HideVisual();
	}

	/// <summary>A radio call from the pickup pilot, with the squelch of the radio.</summary>
	private void Callout(string message)
	{
		Notify(FultonCallouts.Say(message));
		FultonSounds.Play(gameObject, FultonSounds.RadioSquelch, SquelchVolume, 1f, 10f, 0f);
	}

	private static void Notify(string message)
	{
		try
		{
			NotificationManager.DisplayMessageNotification(message, ENotificationDurationType.Default,
				ENotificationIconType.Default, null);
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
}
