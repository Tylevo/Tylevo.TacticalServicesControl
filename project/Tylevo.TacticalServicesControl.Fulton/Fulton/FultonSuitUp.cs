using EFT;
using EFT.Vehicle;
using System;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The suit-up at the kit in a pickup (round 11, <see cref="FultonDonning"/>): the player is taken (movement
/// locked, the weapon put away) and slid the last metre or two to the spot beside the kit, the body is
/// posed through the timeline by <see cref="FultonDangleRig"/> (the harness out of the kit, over the head, onto
/// the shoulders, buckled and cinched), the buckles and webbing heard as they go, and then the player stands at
/// the kit wearing the harness: still held when the brace is near, handed back otherwise
/// (<see cref="FultonSuitUpPolicy"/>). When it cannot start, the harness is put on at the brace as before. The
/// pickup (FultonSequence) owns the carrier, the rig and the harness; this only drives them, and every way the
/// pickup ends releases the player through the pickup's own path.
/// <para>
/// Round 23, from your request of 2026-10-26: it can begin with the launch pull (<see cref="StartPull"/>,
/// <see cref="FultonLaunchPull"/>): taken as the kit is set down, the player pulls the launch handle, the kit launches after
/// it (<see cref="PullLaunchAt"/>) and the suit-up comes in straight from the pull once the balloon is out
/// (<see cref="FultonMotionChain"/>) when it fits, the player handed back otherwise. And the suit-up can go straight on
/// into the clip-in at the kit (<see cref="FultonClipMotion"/>, <see cref="FultonClipInPolicy"/>): the player takes the
/// clip on their side off the can and clips it into the D-ring, so the brace finds them clipped in (<see cref="ClippedIn"/>).
/// </para>
/// </summary>
internal sealed class FultonSuitUp
{
	private enum Stage
	{
		/// <summary>Taken, sliding to the spot and putting the weapon away; the timeline not begun.</summary>
		Settling,
		/// <summary>Round 23: the launch pull is posing the body.</summary>
		Pulling,
		/// <summary>The timeline is posing the body.</summary>
		Running,
		/// <summary>Round 23: the clip-in at the kit is posing the body, after the suit-up.</summary>
		Clipping,
		/// <summary>Done, the harness on: held at the kit until the brace.</summary>
		Holding,
		/// <summary>Done, the harness on: handed back (the brace is far off).</summary>
		HandedBack,
		/// <summary>Over: the brace took over, or the pickup ended.</summary>
		Ended,
	}

	private static readonly Collider[] s_overlaps = new Collider[16];

	private readonly Player _player;
	private readonly FultonPlayerCarrier _carrier;
	private readonly FultonDangleRig _rig;
	private readonly FultonHarnessProp _harness;
	private readonly Vector3 _spot;
	private readonly Quaternion _facing;
	private readonly Vector3 _kitGround;
	private readonly Vector3 _from;
	private readonly float _slideSeconds;
	private readonly float _leadSeconds;
	private readonly float _takenAt;
	private float _timelineStart = -1f;
	private int _nextSound;
	private Stage _stage;
	/// <summary>Round 23: the kit and the brace point (the clip-in's clip is the one on the side nearest it), and whether this begins with the launch pull.</summary>
	private readonly FultonKitProp _kit;
	private readonly Vector3 _bracePoint;
	private readonly bool _pull;
	private readonly FultonLaunchPull _pullMotion = new();
	private readonly FultonClipMotion _clipMotion = new();
	private bool _yanked;
	private bool _onToSuitUp;
	private bool _clipLooked;
	private int _clip = -1;
	/// <summary>The clip-in to come while the player waits at the kit (the clip on the spot's side), or -1.</summary>
	private int _clipToCome = -1;
	private bool _clipTaken;
	private bool _clicked;
	private bool _clickToSay;

	private FultonSuitUp(Player player, FultonPlayerCarrier carrier, FultonDangleRig rig, FultonHarnessProp harness, FultonKitProp kit, Vector3 spot,
		Quaternion facing, Vector3 bracePoint, float clock, bool pull)
	{
		_player = player;
		_carrier = carrier;
		_rig = rig;
		_harness = harness;
		_kit = kit;
		_spot = spot;
		_facing = facing;
		_kitGround = kit.Position;
		Vector3 kitGround = _kitGround;
		_bracePoint = bracePoint;
		_pull = pull;
		_from = player.Position;
		// Timed by the way it goes, round the kit (as the start was checked).
		float length = SlideLength(_from, spot, kitGround);
		_slideSeconds = FultonSuitUpPolicy.SlideSeconds(length);
		_leadSeconds = FultonSuitUpPolicy.LeadSeconds(length);
		_takenAt = clock;
		_stage = Stage.Settling;
		PullLaunchAt = pull ? FultonLaunchPullPolicy.LaunchAfter(clock + _leadSeconds) : float.NaN;
	}

	/// <summary>
	/// Round 23: when the kit launches after the player's pull (the pickup's clock), while this has the pull to do or is doing
	/// it, and on after it once it was armed; NaN when this has no pull (or it could not be posed: the kit launches by itself).
	/// </summary>
	public float PullLaunchAt { get; private set; }

	/// <summary>Round 23: the carabiner is in the D-ring (the clip-in at the kit clicked): the brace finds the player clipped in.</summary>
	public bool ClippedIn => _clicked;

	/// <summary>Round 23: true once, the first time it is asked after the clip-in at the kit clicked (the pickup says so).</summary>
	public bool TakeClickedIn()
	{
		bool say = _clickToSay;
		_clickToSay = false;
		return say;
	}

	/// <summary>
	/// The spot beside <paramref name="kit"/> the suit-up is done from (on the ground, on the canister's arming-panel side)
	/// and the way it faces, or false and why it cannot be used: the authored kit only, the ground there near the
	/// kit's and not too steep, nothing solid between the canister and the spot, and room to stand, bend over it and
	/// lift the harness over the head.
	/// </summary>
	public static bool TryPlace(FultonKitProp kit, Player player, out Vector3 spot, out Quaternion facing, out string why)
	{
		spot = Vector3.zero;
		facing = Quaternion.identity;
		why = null;
		if (kit?.Root == null || !kit.IsAuthored)
		{
			why = "the kit is not the authored one";
			return false;
		}

		Transform t = kit.Root.transform;
		Vector3 kitGround = t.position;
		NVector3 local = FultonDonning.SpotInKit;
		Vector3 above = t.TransformPoint(new Vector3(local.X, local.Y, local.Z));
		Quaternion turned = t.rotation * ToU(FultonDonning.FacingInKit);
		facing = Quaternion.Euler(0f, turned.eulerAngles.y, 0f);
		if (!FultonSiteValidator.TryFindGround(above + Vector3.up * 0.3f, out Vector3 ground, out Vector3 normal))
		{
			why = "no ground beside the kit";
			return false;
		}

		if (Mathf.Abs(ground.y - kitGround.y) > FultonSuitUpPolicy.MaxSpotStep)
		{
			why = $"the ground beside the kit is {ground.y - kitGround.y:+0.00;-0.00} m from the kit's";
			return false;
		}

		if (Vector3.Angle(normal, Vector3.up) > FultonSuitUpPolicy.MaxSpotSlope)
		{
			why = $"the ground beside the kit slopes {Vector3.Angle(normal, Vector3.up):0} degrees";
			return false;
		}

		spot = ground;
		int mask = FultonSiteValidator.ObstacleMask;
		Vector3 mouth = kitGround + Vector3.up * 0.6f;
		if (Physics.Linecast(mouth, spot + Vector3.up * 0.6f, out RaycastHit wall, mask, QueryTriggerInteraction.Ignore) && !IsPlayers(wall.collider, player))
		{
			why = $"'{wall.collider.name}' between the kit and the spot beside it";
			return false;
		}

		Vector3 middle = spot + facing * Vector3.forward * FultonSuitUpPolicy.RoomForward;
		int count = Physics.OverlapCapsuleNonAlloc(middle + Vector3.up * FultonSuitUpPolicy.RoomBottom, middle + Vector3.up * FultonSuitUpPolicy.RoomTop,
			FultonSuitUpPolicy.RoomRadius, s_overlaps, mask, QueryTriggerInteraction.Ignore);
		for (int i = 0; i < count; i++)
		{
			Collider hit = s_overlaps[i];
			s_overlaps[i] = null;
			if (hit != null && !IsPlayers(hit, player))
			{
				why = $"no room beside the kit ('{hit.name}')";
				for (int j = i + 1; j < count; j++)
				{
					s_overlaps[j] = null;
				}

				return false;
			}
		}

		return true;
	}

	/// <summary>What the player is busy with that the suit-up must not take them from (null: nothing).</summary>
	public static string Busy(Player player)
	{
		try
		{
			if (UavPhoneHotkeyController.IsAnyPhonePresentationActive || UavDeviceActivationController.IsActive)
			{
				return "the uplink is in your hand";
			}

			if (player.IsInventoryOpened)
			{
				return "your inventory is open";
			}

			if (player.BtrState != EPlayerBtrState.Outside)
			{
				return "you are in a vehicle";
			}

			if (player.MovementContext != null && player.MovementContext.IsInPronePose)
			{
				return "you are prone";
			}

			// Nothing the hands are doing is taken from them: the suit-up waits (the weapon is put away when it starts).
			Player.AbstractHandsController hands = player.HandsController;
			switch (hands)
			{
				case Player.MedsController:
					return "you are using a medical item";
				case Player.BaseGrenadeHandsController:
					return "you have a grenade in hand";
				case Player.QuickUseItemController or Player.QuickKnifeKickController:
					return "your hands are busy";
				case Player.FirearmController firearm when firearm.IsTriggerPressed:
					return "you are firing";
			}

			if (hands != null && hands.IsAiming)
			{
				return "you are aiming";
			}

			if (hands != null && hands.IsInInteractionStrictCheck())
			{
				return "your hands are busy";
			}

			return null;
		}
		catch (Exception ex)
		{
			return $"your state cannot be read ({ex.Message})";
		}
	}

	/// <summary>
	/// Starts the suit-up now: the carrier takes the player and the slide to <paramref name="spot"/> begins (the
	/// timeline follows once they are there and the weapon is away). Null, and why, when the player cannot be taken.
	/// </summary>
	public static FultonSuitUp Start(Player player, FultonPlayerCarrier carrier, FultonDangleRig rig, FultonHarnessProp harness, FultonKitProp kit,
		Vector3 spot, Quaternion facing, Vector3 bracePoint, float clock, out string why)
	{
		why = null;
		if (!carrier.TryAcquire(player, out string error))
		{
			why = $"the player could not be taken ({error})";
			return null;
		}

		var suitUp = new FultonSuitUp(player, carrier, rig, harness, kit, spot, facing, bracePoint, clock, pull: false);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton suit-up starting at {clock:0.00}s: {Vector3.Distance(Flat(player.Position), Flat(spot)):0.00} m to the spot beside the kit " +
			$"({SlideLength(player.Position, spot, kit.Position):0.00} m round the kit, a {suitUp._slideSeconds:0.00} s slide), " +
			$"the timeline from {clock + suitUp._leadSeconds:0.00}s for {FultonDonning.Duration:0.0} s.");
		return suitUp;
	}

	/// <summary>
	/// Round 23: starts with the launch pull now (<see cref="FultonLaunchPullPolicy"/>): taken and slid to the spot as for the
	/// suit-up, the pull then posed, the kit launching after it (<see cref="PullLaunchAt"/>); the harness (null when the
	/// suit-up is off) waits in the kit. Null, and why, when the player cannot be taken.
	/// </summary>
	public static FultonSuitUp StartPull(Player player, FultonPlayerCarrier carrier, FultonDangleRig rig, FultonHarnessProp harness, FultonKitProp kit,
		Vector3 spot, Quaternion facing, Vector3 bracePoint, float clock, out string why)
	{
		why = null;
		if (!carrier.TryAcquire(player, out string error))
		{
			why = $"the player could not be taken ({error})";
			return null;
		}

		var pull = new FultonSuitUp(player, carrier, rig, harness, kit, spot, facing, bracePoint, clock, pull: true);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton launch pull starting at {clock:0.00}s: {Vector3.Distance(Flat(player.Position), Flat(spot)):0.00} m to the spot beside the kit " +
			$"(a {pull._slideSeconds:0.00} s slide), the pull from {clock + pull._leadSeconds:0.00}s, the launch at {pull.PullLaunchAt:0.00}s.");
		return pull;
	}

	/// <summary>Every frame of the pickup before the brace (<paramref name="braceTime"/> on the pickup's clock).</summary>
	public void Tick(float clock, float braceTime)
	{
		switch (_stage)
		{
			case Stage.Settling:
			{
				float t = clock - _takenAt;
				float k = _slideSeconds > 1e-4f ? Mathf.SmoothStep(0f, 1f, t / _slideSeconds) : 1f;
				_carrier.Carry(SlidePoint(k));
				if (t >= _leadSeconds)
				{
					_carrier.Carry(_spot);
					bool posed = _pull
						? _rig.BeginMotion(_pullMotion, _kit.MotionKit(_spot, _facing, -1), _harness, _spot, _facing)
						: _rig.BeginDonning(_harness, _spot, _facing, _kitGround);
					if (!posed)
					{
						FireSupportPlugin.LogSource?.LogWarning(_pull
							? "TSC Fulton launch pull: the body cannot be posed; the kit launches by itself."
							: "TSC Fulton suit-up: the body cannot be posed; the harness goes on at the brace.");
						PullLaunchAt = float.NaN;
						HandBack();
						_stage = Stage.Ended;
						return;
					}

					_timelineStart = clock;
					_nextSound = 0;
					_stage = _pull ? Stage.Pulling : Stage.Running;
				}

				break;
			}
			case Stage.Pulling:
				TickPull(clock, braceTime);
				break;
			case Stage.Running:
			{
				_carrier.Carry(_spot);
				float time = clock - _timelineStart;
				_rig.SetDonTime(time);
				while (FultonDonning.NextSound(time, ref _nextSound, out FultonDonSound sound))
				{
					Play(sound);
				}

				if (!_rig.IsDonning)
				{
					// The rig stopped it (it failed): the harness is on; the player waits as after a finished one.
					Finish(clock, braceTime, "the pose stopped early");
					return;
				}

				// Round 23: the clip-in follows, straight on from here when there is no time to wait for it.
				if (!_clipLooked && time >= FultonClipInPolicy.FromSuitUpAt)
				{
					_clipLooked = true;
					if (PlanClipIn(clock, braceTime, time))
					{
						return;
					}
				}

				if (time >= FultonDonning.Duration)
				{
					_rig.EndDonning("the suit-up is done");
					Finish(clock, braceTime, null);
				}

				break;
			}
			case Stage.Clipping:
				TickClipIn(clock, braceTime);
				break;
			case Stage.Holding:
				_carrier.Carry(_spot);
				if (!FultonSuitUpPolicy.HoldsForBrace(clock, braceTime))
				{
					// The brace moved off (a go-around): the player is theirs again until then, wearing the harness.
					FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton suit-up: the brace is {braceTime - clock:0.0} s off now; the player is handed back until then.");
					_clipToCome = -1;
					HandBack();
					_stage = Stage.HandedBack;
					break;
				}

				// Round 23: the clip-in at the kit, timed to be over just before the brace (it comes in from EFT's pose).
				if (_clipToCome >= 0 && clock >= FultonClipInPolicy.LatestStart(braceTime))
				{
					int clip = _clipToCome;
					_clipToCome = -1;
					if (_kit.ClipTaken || !_rig.BeginMotion(_clipMotion, _kit.MotionKit(_spot, _facing, clip), _harness, _spot, _facing))
					{
						FireSupportPlugin.LogSource?.LogInfo("TSC Fulton clip-in at the kit could not start; it clips in at the brace.");
						break;
					}

					BeginClipIn(clip, clock, braceTime);
				}

				break;
		}
	}

	/// <summary>
	/// Round 23: the launch pull: the handle out of its housing as the hand yanks it (a clack as it comes), and once the balloon
	/// is out the suit-up straight on from it when it fits, the player handed back otherwise.
	/// </summary>
	private void TickPull(float clock, float braceTime)
	{
		_carrier.Carry(_spot);
		float time = clock - _timelineStart;
		_rig.SetDonTime(time);
		_kit.SetHandlePulled(FultonLaunchPull.HandleOutAt(time));
		if (!_yanked && time >= FultonLaunchPull.YankFrom)
		{
			_yanked = true;
			AudioSource clack = FultonSounds.Play(_kit.Root, FultonSounds.BuckleClick, 0.9f, 0.8f, 20f);
			if (clack != null)
			{
				clack.pitch = 0.72f;
			}
		}

		if (!_rig.IsDonning)
		{
			// The rig stopped it (it failed): the charge is armed all the same, at its time.
			_kit.SetHandlePulled(FultonLaunchPull.PullOut);
			FireSupportPlugin.LogSource?.LogInfo("TSC Fulton launch pull stopped early; the player is handed back, the kit launches at its time.");
			HandBack();
			_stage = Stage.HandedBack;
			return;
		}

		float suitUpFrom = FultonLaunchPullPolicy.SuitUpFrom(_timelineStart) - _timelineStart;
		if (!_onToSuitUp && time >= suitUpFrom)
		{
			_onToSuitUp = true;
			string whyNot = !(FultonSettings.SuitUp?.Value ?? true) ? "the suit-up is off"
				: _harness == null ? "there is no harness in the kit"
				: !FultonSuitUpPolicy.Fits(clock, 0f, braceTime) ? $"too late for it, the brace {braceTime - clock:0.0} s off"
				: null;
			if (whyNot == null && _rig.ChainMotion(new FultonMotionChain(_pullMotion, time, FultonStandingMotion.SuitUp), _kit.MotionKit(_spot, _facing, -1)))
			{
				FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton suit-up straight on from the launch pull at {clock:0.00}s, for {FultonDonning.Duration:0.0} s.");
				_timelineStart = clock;
				_nextSound = 0;
				_stage = Stage.Running;
				return;
			}

			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton launch pull: the suit-up does not follow ({whyNot ?? "the pose would not go on"}).");
		}

		if (time >= FultonLaunchPull.Seconds)
		{
			_rig.EndDonning("the launch pull is done");
			HandBack();
			_stage = Stage.HandedBack;
		}
	}

	/// <summary>
	/// Round 23, at the suit-up's hand-over (<paramref name="time"/> into it): the clip-in at the kit when it is on, the clip on
	/// the spot's side is still on the can and there is time for it before the brace (<see cref="FultonClipInPolicy"/>):
	/// straight on from here when it must (true: the clip-in is posed now), else while the player waits at the kit for the
	/// brace. Logged why not otherwise (the carabiner clips in at the brace as before).
	/// </summary>
	private bool PlanClipIn(float clock, float braceTime, float time)
	{
		int clip = _kit != null ? _kit.SpotClip(_bracePoint) : -1;
		float over = clock + FultonDonning.OutSeconds;
		string whyNot = !(FultonSettings.ClipInAtKit?.Value ?? true) ? "the setting is off"
			: _harness == null || !_harness.HasClip ? "the harness has no carabiner"
			: _kit == null || !_kit.IsAuthored || clip < 0 ? "the kit has no clip for it"
			: _kit.ClipTaken ? "the clip is off the can already"
			: !FultonClipInPolicy.Fits(clock, braceTime)
				? $"no time: it takes {FultonClipMotion.Seconds:0.0} s and must be over {FultonClipInPolicy.BraceMargin:0.00} s before the brace, {braceTime - clock:0.0} s off"
			: !FultonClipInPolicy.StraightOn(clock, braceTime) && !FultonSuitUpPolicy.HoldsForBrace(over, braceTime)
				? $"the player is handed back after the suit-up, the brace {braceTime - over:0.0} s off"
				: null;
		if (whyNot != null)
		{
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton clip-in at the kit does not follow the suit-up ({whyNot}); it clips in at the brace.");
			return false;
		}

		if (!FultonClipInPolicy.StraightOn(clock, braceTime))
		{
			_clipToCome = clip;
			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton clip-in at the kit to come at {FultonClipInPolicy.LatestStart(braceTime):0.00}s, while the player waits for the brace at {braceTime:0.00}s.");
			return false;
		}

		if (!_rig.ChainMotion(new FultonMotionChain(FultonStandingMotion.SuitUp, time, _clipMotion), _kit.MotionKit(_spot, _facing, clip)))
		{
			FireSupportPlugin.LogSource?.LogInfo("TSC Fulton clip-in at the kit could not go on from the suit-up; it clips in at the brace.");
			return false;
		}

		BeginClipIn(clip, clock, braceTime);
		return true;
	}

	private void BeginClipIn(int clip, float clock, float braceTime)
	{
		_clip = clip;
		_timelineStart = clock;
		_stage = Stage.Clipping;
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton clip-in at the kit from {clock:0.00}s: the clip on side {clip + 1} of the kit (on the spot's side, nearest the brace point), " +
			$"clicked in at {clock + FultonClipMotion.ClickAt:0.00}s, over at {clock + FultonClipMotion.Seconds:0.00}s, the brace at {braceTime:0.00}s.");
	}

	/// <summary>
	/// Round 23: the clip-in at the kit: the clip off the can as the hand takes it (the kit's own hidden, the harness's shown in
	/// the hand: the rig places it), the click as it goes into the D-ring, then the player waits at the kit as after the suit-up.
	/// </summary>
	private void TickClipIn(float clock, float braceTime)
	{
		_carrier.Carry(_spot);
		float time = clock - _timelineStart;
		_rig.SetDonTime(time);
		if (!_clipTaken && FultonClipMotion.Taken(time))
		{
			_clipTaken = true;
			_kit.TryTakeClip(_clip, out _, out _);
			FultonSounds.Play(_harness.Root, FultonSounds.Rustle, 0.45f, 0.5f, 10f);
		}

		if (!_clicked && FultonClipMotion.Seated(time))
		{
			_clicked = true;
			_clickToSay = true;
			FultonSounds.Play(_harness.Root, FultonSounds.CarabinerClick, 0.9f, 0.6f, 25f, 0.7f);
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton clip-in at the kit: clicked into the D-ring at {clock:0.00}s.");
		}

		if (!_rig.IsDonning)
		{
			Finish(clock, braceTime, "the pose stopped early");
			return;
		}

		if (time >= FultonClipMotion.Seconds)
		{
			_rig.EndDonning("the clip-in is done");
			Finish(clock, braceTime, null);
		}
	}

	/// <summary>The brace takes over (the player stays taken when held; a suit-up still running is finished at once, the harness on).</summary>
	public void EndForBrace()
	{
		if ((_stage is Stage.Pulling or Stage.Running or Stage.Clipping) && _rig.IsDonning)
		{
			_rig.EndDonning("the brace came first");
		}

		if (_clicked)
		{
			// In the ring: let go there (the clip-in may have been cut short by the brace).
			_harness?.SeatClip();
		}

		_stage = Stage.Ended;
	}

	/// <summary>The pickup ended some other way: nothing more is driven (the pickup releases the player and the harness itself).</summary>
	public void Abandon()
	{
		_stage = Stage.Ended;
	}

	/// <summary>How long the slide from <paramref name="from"/> to <paramref name="spot"/> is, round the kit at <paramref name="kitGround"/>, m.</summary>
	public static float SlideLength(Vector3 from, Vector3 spot, Vector3 kitGround) => FultonSuitUpPolicy.SlideLength(ToN(from), ToN(spot), ToN(kitGround));

	/// <summary>Where the slide to the spot is <paramref name="k"/> of the way: round the kit rather than through it (<see cref="FultonSuitUpPolicy.SlidePoint"/>).</summary>
	private Vector3 SlidePoint(float k) => ToU(FultonSuitUpPolicy.SlidePoint(ToN(_from), ToN(_spot), ToN(_kitGround), k));

	/// <summary>
	/// Whether the player's body can be slid from <paramref name="from"/> to <paramref name="spot"/> the way the
	/// slide goes (round the kit at <paramref name="kitGround"/>), or what is in the way: the brace's own
	/// body cast (<see cref="FultonSiteValidator.IsAttachSlideClear(Vector3, Vector3, out string)"/>) along each stretch of it.
	/// </summary>
	public static bool IsSlideClear(Vector3 from, Vector3 spot, Vector3 kitGround, out string blocker)
	{
		const int stretches = 8;
		Vector3 last = from;
		for (int i = 1; i <= stretches; i++)
		{
			Vector3 next = ToU(FultonSuitUpPolicy.SlidePoint(ToN(from), ToN(spot), ToN(kitGround), i / (float)stretches));
			if (!FultonSiteValidator.IsAttachSlideClear(last, next, out blocker))
			{
				return false;
			}

			last = next;
		}

		blocker = null;
		return true;
	}

	private void Finish(float clock, float braceTime, string why)
	{
		bool hold = FultonSuitUpPolicy.HoldsForBrace(clock, braceTime);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton suit-up over at {clock:0.00}s{(why != null ? $" ({why})" : string.Empty)}, the harness on{(_clicked ? " and clipped in" : string.Empty)}; " +
			$"the brace in {braceTime - clock:0.0} s: {(hold ? "the player waits at the kit" : "the player is handed back until then")}.");
		if (hold)
		{
			_stage = Stage.Holding;
			return;
		}

		HandBack();
		_stage = Stage.HandedBack;
	}

	private void HandBack()
	{
		try
		{
			_carrier.Release(restoreHands: _player != null && _player.HealthController != null && _player.HealthController.IsAlive);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton suit-up hand-back was incomplete: {ex.Message}");
		}
	}

	private void Play(FultonDonSound sound)
	{
		GameObject host = _harness?.Root;
		if (host == null)
		{
			return;
		}

		switch (sound)
		{
			case FultonDonSound.Buckle:
				FultonSounds.Play(host, FultonSounds.BuckleClick, 0.8f, 0.6f, 14f);
				break;
			case FultonDonSound.Cinch:
				FultonSounds.Play(host, FultonSounds.Cinch, 0.65f, 0.6f, 12f);
				break;
			default:
				FultonSounds.Play(host, FultonSounds.Rustle, 0.5f, 0.5f, 10f);
				break;
		}
	}

	private static bool IsPlayers(Collider collider, Player player) =>
		collider != null && player != null && ReferenceEquals(collider.GetComponentInParent<Player>(), player);

	private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

	private static Quaternion ToU(NQuaternion q) => new(q.X, q.Y, q.Z, q.W);

	private static Vector3 ToU(NVector3 v) => new(v.X, v.Y, v.Z);

	private static NVector3 ToN(Vector3 v) => new(v.x, v.y, v.z);
}
