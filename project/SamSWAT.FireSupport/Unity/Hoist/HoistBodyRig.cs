using EFT;
using EFT.CameraControl;
using System;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The hoist rider's harnessed pose on EFT's own skeleton: each frame, after EFT has animated the
/// carried player, the Fulton body solver (FultonBodySolver) poses the body for HoistBodyPose (the
/// ring on the hook, the body lying back, the legs forward, the right hand on the cable and the left
/// on the left lifting strap) and writes it to the bones. In first person the player's own body is
/// drawn (FultonFirstPersonBody) and the view is at the posed eyes (FultonRideCamera, with EFT's own
/// collision step). The rider wears the hoist harness (HoistHarnessProp: a chest harness whose master
/// link the hook holds, a sit harness with leg loops, fitted over the gear); without its props two
/// line straps run from the chest to the ring. Taken from the Fulton ride rig (FultonDangleRig)
/// without its suit-up, motions and pose lab. Local player only: in Fika the others still see EFT's
/// own pose. Every way the ride ends hands the body, the rendering and the camera back to EFT
/// (<see cref="Stop"/>); a failure stops the pose and the hoist goes on without it.
/// v2 (the "Hoist harness and motion v2" setting): the same rig with the v2 pose next to the original
/// (<see cref="HoistBodyPoseV2"/>: the body balanced under the hook, <see cref="HoistBodyMotionV2"/>: its sway, turn
/// and slack limbs) and the v2 harness payload; the original path is unchanged when it is off.
/// The v2 gun hold (<see cref="HoistGunHold"/>, the "Hoist gun hold" setting): the gun in the hands at the clip-on stays in
/// the right hand (<see cref="HoistGunProp"/>, on the palm) and the left hand takes the hook, in the clip-on and the ride.
/// </summary>
internal sealed class HoistBodyRig
{
	/// <summary>The hands reach for the cable over this long from the clip-on.</summary>
	public const float ArmsInSeconds = 0.35f;

	/// <summary>The body is drawn in first person once the arms are this far into the pose (the view is then near the eyes).</summary>
	public const float DrawBodyFrom = 0.5f;

	private const float SkeletonTolerance = 0.10f;
	private const float NoteTolerance = 0.01f;
	private const float TurnTolerance = 0.01f;
	private const float StrapWidth = 0.035f;
	private static readonly Color StrapColor = new(0.11f, 0.11f, 0.09f);

	private readonly Player _player;
	private readonly Transform[] _bones;
	private readonly NQuaternion[] _animated = new NQuaternion[FultonSkeleton.Count];
	private readonly NVector3[] _livePlaces = new NVector3[FultonSkeleton.Count];
	private readonly NVector3[] _places = new NVector3[FultonSkeleton.Count];
	private readonly FultonBodyInput _input = new();
	private readonly FultonBodyOutput _output = new();
	private readonly FultonFirstPersonBody _body;
	private readonly Quaternion[] _written = new Quaternion[FultonSkeleton.Count];
	private readonly Vector3[] _writtenPlaces = new Vector3[FultonSkeleton.Count];
	private readonly float _lean;
	private readonly float _bodyInSeconds;
	private readonly float _startTime;
	private Vector3 _writtenPelvis;
	private Vector3 _writtenRibcageScale = Vector3.one;
	private NQuaternion _ribcageTurn = NQuaternion.Identity;
	private Quaternion _eftRibcage = Quaternion.identity;
	private bool _turnLogged;
	private bool _misfitLogged;
	private bool _cameraShiftLogged;
	private bool _poseLogged;
	private bool _running = true;
	private bool _failed;
	private int _appliedFrame = -1;
	private bool _hasRide;
	private Vector3 _hookTop;
	private Vector3 _cableUp = Vector3.up;
	private float _bodyYaw;
	private bool _hasEftCamera;
	private Vector3 _eftCameraPosition;
	private bool _hasView;
	private Vector3 _viewPosition;
	private Quaternion _viewRotation = Quaternion.identity;
	private bool _hasPlaced;
	private Vector3 _placedPosition;
	private GameObject _straps;
	private LineRenderer _strapLeft;
	private LineRenderer _strapRight;
	private HoistHarnessProp _harness;
	private readonly bool _v2;
	private HoistBodyMotionV2 _motion;
	private HoistClipOnFrame? _clipOn;
	private HoistGunProp _gun;
	private bool _hasLiveRing;
	private Vector3 _liveRing;

	private HoistBodyRig(Player player, Transform[] bones, float lean, float bodyYaw, float bodyInSeconds, HoistBalance? v2Balance, HoistGunProp gun)
	{
		_player = player;
		_bones = bones;
		_lean = Mathf.Clamp(float.IsNaN(lean) ? HoistBodyPose.DefaultLean : lean, 0f, HoistBodyPose.MaxLean);
		_bodyYaw = bodyYaw;
		_bodyInSeconds = Mathf.Max(0.1f, bodyInSeconds);
		_startTime = Time.time;
		_body = new FultonFirstPersonBody(player);
		if (v2Balance is { IsValid: true } balance)
		{
			_v2 = true;
			_motion = new HoistBodyMotionV2(balance, bodyYaw);
			if (balance.Hold == HoistHandHold.GunRight && gun != null)
			{
				_gun = gun;
				_gun.Attach(bones[(int)FultonBone.RPalm]);
			}
		}
	}

	/// <summary>The rig posing a rider now (one at a time), if any.</summary>
	public static HoistBodyRig Current { get; private set; }

	public Player Player => _player;

	public bool IsRunning => _running && !_failed;

	/// <summary>How far the body lies back, degrees (v2: the balance's lean with the sway on it).</summary>
	public float Lean => _v2 ? _motion.Balance.Pitch + _motion.Pitch : _lean;

	/// <summary>Whether this ride poses the v2 pose and wears the v2 harness.</summary>
	public bool IsV2 => _v2;

	/// <summary>Whether the rider keeps the gun in the right hand (the left takes the hook).</summary>
	public bool HoldsGun => _gun != null;

	/// <summary>The way the body faces now (Unity's yaw, degrees): the hook is turned with it.</summary>
	public float BodyYaw => _bodyYaw;

	/// <summary>The camera's place the last frame the rig put it there, if it did.</summary>
	public Vector3? ViewPosition => IsRunning && _hasPlaced ? _placedPosition : null;

	/// <summary>
	/// Starts the pose for <paramref name="player"/>, or returns null (logged) when this body's skeleton is not the one the
	/// pose is made for (every bone of <see cref="FultonSkeleton"/>, each within <see cref="SkeletonTolerance"/> of its place
	/// on its parent, EFT's ribcage turn taken out, the upper arms, which EFT moves itself in first person, not checked).
	/// The body comes into the pose over <paramref name="bodyInSeconds"/> (the take-up), the hands sooner.
	/// <paramref name="v2Balance"/>: the v2 pose and harness, balanced as given (<see cref="HoistBodyPoseV2.Balance"/>);
	/// null: the original pose at <paramref name="lean"/>. <paramref name="gun"/>: the gun for the gun hold (the v2 balance's
	/// <see cref="HoistBalance.Hold"/> is <see cref="HoistHandHold.GunRight"/>); the rig owns it from a start that returns a
	/// rig (a null return leaves it with the caller).
	/// </summary>
	public static HoistBodyRig Start(Player player, float lean, float bodyYaw, float bodyInSeconds, HoistBalance? v2Balance = null,
		HoistGunProp gun = null)
	{
		try
		{
			Transform pelvis = player?.PlayerBones?.Pelvis?.Original;
			if (pelvis == null)
			{
				FireSupportPlugin.LogSource?.LogWarning("TSC hoist body: no pelvis on this body; it hangs as EFT animates it.");
				return null;
			}

			var bones = new Transform[FultonSkeleton.Count];
			var places = new NVector3[FultonSkeleton.Count];
			bones[(int)FultonBone.Pelvis] = pelvis;
			for (int i = 1; i < FultonSkeleton.Count; i++)
			{
				var bone = (FultonBone)i;
				Transform parent = bones[(int)FultonSkeleton.Parent(bone)];
				Transform found = parent != null ? parent.Find(FultonSkeleton.Name(bone)) : null;
				if (found == null)
				{
					FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body: no {FultonSkeleton.Name(bone)} on this body; it hangs as EFT animates it.");
					return null;
				}

				places[i] = ToN(found.localPosition);
				bones[i] = found;
			}

			float worst = FultonSkeleton.Misfit(places, out FultonBone furthest, out NQuaternion turn);
			string moved = Moved(places, turn, worst <= SkeletonTolerance ? NoteTolerance : SkeletonTolerance);
			if (!(worst <= SkeletonTolerance))
			{
				FireSupportPlugin.LogSource?.LogWarning(
					$"TSC hoist body: this skeleton's proportions differ from EFT's player skeleton: {(moved.Length > 0 ? moved : $"{worst:0.000} m")}; " +
					"it hangs as EFT animates it.");
				return null;
			}

			if (!float.IsFinite(bodyYaw))
			{
				Vector3 facing = player.Transform.forward;
				bodyYaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
			}

			Current?.Stop("a newer ride took over");
			var rig = new HoistBodyRig(player, bones, lean, bodyYaw, bodyInSeconds, v2Balance, gun);
			Current = rig;
			rig.PutOnHarness();
			rig.FollowLink();
			FireSupportPlugin.LogSource?.LogInfo(
				(rig._v2
					? $"TSC hoist body: v2 harness pose on{(rig.HoldsGun ? " with the gun in the right hand" : string.Empty)}, balanced under the hook (lying back {rig._motion.Balance.Pitch:0}, rolled {rig._motion.Balance.Roll:0} degrees, " +
					  $"sway period {rig._motion.SwayPeriod:0.0} s); EFT's skeleton matches the pose's "
					: $"TSC hoist body: harness pose on, lying back {rig._lean:0} degrees; EFT's skeleton matches the pose's ") +
				$"({(furthest != FultonBone.None ? FultonSkeleton.Name(furthest) : "every bone")} furthest, {worst * 1000f:0} mm" +
				$"{(moved.Length > 0 ? $"; EFT moved {moved}" : string.Empty)}).");
			return rig;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body unavailable: {ex.Message}");
			return null;
		}
	}

	/// <summary>Where the hook's top is this frame and which way the cable goes up from it (world).</summary>
	public void SetRide(Vector3 hookTop, Vector3 cableUp)
	{
		_hookTop = hookTop;
		_cableUp = cableUp.sqrMagnitude > 1e-6f ? cableUp.normalized : Vector3.up;
		_hasRide = true;
	}

	/// <summary>
	/// The clip-on's moment this frame (HoistClipOn): the hands and the body follow it instead of the rig's own take-up clock,
	/// so the body stays as EFT has it until the hook clicks in. Null: the rig's own clock (no clip-on sequence).
	/// </summary>
	public void SetClipOn(HoistClipOnFrame? frame)
	{
		_clipOn = frame;
	}

	/// <summary>Where the harness's ring (the link the hook clips into) was on the body last frame, as EFT posed it (world).</summary>
	public Vector3? LiveRing => IsRunning && _hasLiveRing ? _liveRing : null;

	/// <summary>Stops posing: EFT's animation has the body from the next frame, and its own rendering and camera.</summary>
	public void Stop(string why)
	{
		bool was = _running;
		_running = false;
		_hasView = false;
		_hasPlaced = false;
		try
		{
			_body.Restore(why);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body: the first-person body could not be handed back: {ex.Message}");
		}

		FultonRideCamera.Restore();
		DestroyStraps();
		TakeOffHarness();
		PutGunAway();
		if (ReferenceEquals(Current, this))
		{
			Current = null;
		}

		if (was)
		{
			FireSupportPlugin.LogSource?.LogInfo($"TSC hoist body: handed back to EFT ({why}).");
		}
	}

	/// <summary>Stops any pose at a raid boundary.</summary>
	public static void ResetForRaidBoundary(string reason)
	{
		Current?.Stop(reason);
		Current = null;
	}

	/// <summary>Called after EFT's own late update of <paramref name="player"/>: poses the rider for this frame.</summary>
	public static void ApplyFor(Player player)
	{
		HoistBodyRig rig = Current;
		if (rig != null && ReferenceEquals(rig._player, player))
		{
			rig.Apply();
		}
	}

	/// <summary>Where the camera goes this frame, once the body is posed (the camera's late update came after the player's).</summary>
	public bool TryGetView(out Vector3 position, out Quaternion rotation)
	{
		position = _viewPosition;
		rotation = _viewRotation;
		return IsRunning && _hasView && _appliedFrame == Time.frameCount;
	}

	private void Apply()
	{
		if (!IsRunning)
		{
			return;
		}

		try
		{
			if (_player == null || _player.HealthController == null || !_player.HealthController.IsAlive)
			{
				// A death hands the body to EFT's ragdoll.
				Stop("the player died");
				return;
			}

			if (_appliedFrame == Time.frameCount)
			{
				Reapply();
				return;
			}

			if (!_hasRide)
			{
				return;
			}

			float since = Time.time - _startTime;
			float body = Mathf.SmoothStep(0f, 1f, since / _bodyInSeconds);
			float arms = Mathf.Max(body, Mathf.SmoothStep(0f, 1f, since / ArmsInSeconds));
			if (_clipOn is { } clipOn)
			{
				// The clip-on's beats: the hands first, the body only once the hook has clicked in.
				body = clipOn.Settle;
				arms = Mathf.Max(body, Mathf.Max(clipOn.RightArm, clipOn.LeftArm));
			}

			Transform cam = _player.CameraPosition;
			Transform head = _bones[(int)FultonBone.Head];
			Transform spine3 = _bones[(int)FultonBone.Spine3];
			Transform pelvis = _bones[(int)FultonBone.Pelvis];
			Quaternion look = cam != null ? cam.rotation : head.rotation;
			_hasEftCamera = cam != null;
			_eftCameraPosition = _hasEftCamera ? cam.position : head.position;

			for (int i = 1; i < FultonSkeleton.Count; i++)
			{
				_animated[i] = ToN(_bones[i].localRotation);
			}

			_animated[(int)FultonBone.Pelvis] = ToN(pelvis.rotation);
			// EFT's field-of-view compensation has turned the ribcage away from the arms this frame (the collarbones
			// kept in place on it): the pose is solved without the turn and written back with the ribcage where EFT has it.
			ReadRibcageTurn();
			FultonSkeleton.TakeOutRibcageTurn(_animated, _ribcageTurn);
			_eftRibcage = _bones[(int)FultonBone.Ribcage].rotation;
			for (int i = 1; i < FultonSkeleton.Count; i++)
			{
				_livePlaces[i] = ToN(_bones[i].localPosition);
			}

			FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, body, arms, body, _places);

			// The body turns on the cable only when the look goes past what the head and chest turn.
			Vector3 lookForward = look * Vector3.forward;
			Vector3 flat = Vector3.ProjectOnPlane(lookForward, Vector3.up);
			if (_v2)
			{
				// v2: the body's facing turns on a damped spring and sways about the ring with the hook's motion.
				float lookYaw = flat.sqrMagnitude > 1e-6f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : _bodyYaw;
				_motion.Step(ToN(_hookTop), lookYaw, Time.deltaTime);
				if (_clipOn is { Settle: <= 0f })
				{
					// The hand moves the hook, not the cable: no sway until the cable takes the weight.
					_motion.Calm();
				}

				_bodyYaw = _motion.Yaw;
				HoistBodyPoseV2.Fill(_input, ToN(_hookTop), ToN(_cableUp), _motion, ToN(lookForward));
			}
			else
			{
				if (flat.sqrMagnitude > 1e-6f)
				{
					_bodyYaw = HoistBodyPose.FollowYaw(_bodyYaw, Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg, Time.deltaTime);
				}

				HoistBodyPose.Fill(_input, ToN(_hookTop), ToN(_cableUp), _bodyYaw, _lean, ToN(lookForward), _harness?.LeftRiserSeat);
			}
			// The ring comes from where EFT has it to the hook as the body takes the pose (no jump at the clip-on).
			Vector3 liveRing = spine3.TransformPoint(ToU(_v2 ? HoistBodyPoseV2.RingInSpine3For(_motion.Balance) : HoistBodyPose.RingInSpine3));
			_liveRing = liveRing;
			_hasLiveRing = true;
			_input.RingTarget = ToN(Vector3.Lerp(liveRing, ToU(_input.RingTarget), body));
			_input.TorsoWeight = body;
			_input.LegWeight = body;
			_input.ArmWeight = arms;
			_input.Places = _places;
			_input.Animated = _animated;
			_input.ArmWeightLeft = float.NaN;
			_input.ArmWeightRight = float.NaN;
			if (_clipOn is { } beat)
			{
				if (_gun != null)
				{
					// The gun hold: the left hand takes the hook where the clip-on has it; the right lowers the gun and keeps it.
					HoistClipOn.ShapeGunHold(_input, beat, HoistGunHold.LeftHookGrip(ToN(_hookTop), ToN(_cableUp), _input.Body));
				}
				else
				{
					// The right hand holds the hook where the clip-on has it; the left comes to the harness's link.
					System.Numerics.Vector3 ring = _v2 ? HoistBodyPoseV2.RingInHarness + _motion.Balance.LinkShift : HoistBodyPose.RingInHarness;
					HoistClipOn.Shape(_input, beat, HoistBodyPoseV2.HookGrip(ToN(_hookTop), ToN(_cableUp), _input.Body), HoistClipOn.LinkGrip(ring));
				}
			}

			FultonBodySolver.Solve(_input, _output);
			if (_v2)
			{
				// The slack left hand hangs from where the shoulder is now, from the next frame.
				_motion.SeeShoulder(_output.WorldPosition[(int)FultonBone.LUpperarm]);
			}

			Write(arms);
			_appliedFrame = Time.frameCount;
			if (!_poseLogged && body >= 0.999f)
			{
				_poseLogged = true;
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC hoist body: hanging in the harness; grips {_output.GripErrorLeft * 1000f:0}/{_output.GripErrorRight * 1000f:0} mm from the cable, " +
					$"elbows {_output.ElbowLeft:0}/{_output.ElbowRight:0}, wrists {_output.WristLeft:0}/{_output.WristRight:0} degrees; " +
					$"EFT's ribcage turned {FultonSkeleton.Degrees(_ribcageTurn):0} degrees.");
			}

			bool firstPerson = _player.PointOfView == EPointOfView.FirstPerson;
			bool bodyDrawn = firstPerson && (!_hasEftCamera || arms >= DrawBodyFrom);
			if (bodyDrawn)
			{
				_body.Apply(false);
			}
			else
			{
				_body.Restore(!firstPerson ? "not first person" : "the view is still near EFT's camera spot");
			}

			if (firstPerson)
			{
				View(look, body, arms);
				PlaceCamera();
			}
			else
			{
				_hasPlaced = false;
				FultonRideCamera.Restore();
			}

			if (_harness != null)
			{
				UpdateHarness(firstPerson, bodyDrawn);
			}
			else
			{
				DrawStraps(body);
			}

			UpdateGun(firstPerson && !bodyDrawn);
		}
		catch (Exception ex)
		{
			_failed = true;
			_hasView = false;
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body stopped: {ex.Message}");
			Stop("failed");
		}
	}

	/// <summary>
	/// EFT's ribcage turn this frame, from where the collarbones hang on the ribcage
	/// (<see cref="FultonSkeleton.RibcageTurn"/>); logged the first time and whenever the collarbones do not fit a turn.
	/// </summary>
	private void ReadRibcageTurn()
	{
		NQuaternion turn = FultonSkeleton.RibcageTurn(
			ToN(_bones[(int)FultonBone.LCollarbone].localPosition),
			ToN(_bones[(int)FultonBone.RCollarbone].localPosition),
			out float misfit);
		_ribcageTurn = float.IsFinite(misfit) ? turn : NQuaternion.Identity;
		if (!_turnLogged)
		{
			_turnLogged = true;
			FireSupportPlugin.LogSource?.LogInfo(float.IsFinite(misfit)
				? $"TSC hoist body: EFT's ribcage turned {FultonSkeleton.Degrees(_ribcageTurn):0} degrees from the arms (its field-of-view compensation); the collarbones fit the turn within {misfit * 1000f:0} mm."
				: "TSC hoist body: EFT's ribcage turn cannot be read off the collarbones; the pose is written without it.");
		}
		else if (!(misfit <= TurnTolerance) && !_misfitLogged)
		{
			_misfitLogged = true;
			FireSupportPlugin.LogSource?.LogWarning(float.IsFinite(misfit)
				? $"TSC hoist body: the collarbones no longer fit EFT's ribcage turn ({misfit * 1000f:0} mm off); the shoulders are posed up to that far from where EFT has them."
				: "TSC hoist body: EFT's ribcage turn can no longer be read off the collarbones; the pose is written without it.");
		}
	}

	/// <summary>Writes the solved pose to the skeleton (and keeps it for a second pass in the same frame).</summary>
	private void Write(float arms)
	{
		Transform pelvis = _bones[(int)FultonBone.Pelvis];
		_written[(int)FultonBone.Pelvis] = ToU(_output.Local[(int)FultonBone.Pelvis]);
		_writtenPelvis = new Vector3(_output.PelvisPosition.X, _output.PelvisPosition.Y, _output.PelvisPosition.Z);
		pelvis.SetPositionAndRotation(_writtenPelvis, _written[(int)FultonBone.Pelvis]);
		// The ribcage keeps the turn EFT gave it this frame (to the look, so its squash stays along the look, and whatever
		// EFT hangs on it keeps that turn); the collarbones are put on it so the world pose is the solver's.
		NQuaternion writeTurn = FultonSkeleton.WriteTurn(ToN(_eftRibcage), _output.WorldRotation[(int)FultonBone.Ribcage]);
		for (int i = 1; i < FultonSkeleton.Count; i++)
		{
			var bone = (FultonBone)i;
			_written[i] = ToU(FultonSkeleton.WithRibcageTurn(bone, _output.Local[i], writeTurn));
			_writtenPlaces[i] = ToU(FultonSkeleton.PlaceToWrite(bone, _output.Places[i], writeTurn));
			_bones[i].localRotation = _written[i];
			_bones[i].localPosition = _writtenPlaces[i];
		}

		// EFT's field-of-view compensation squashed the ribcage (and the arms on it) for this frame; the solver
		// poses an unsquashed skeleton, so the arms are unsquashed as they take the pose (EFT sets it again next frame).
		Transform ribcage = _bones[(int)FultonBone.Ribcage];
		Vector3 squashed = ribcage.localScale;
		Transform anchor = _cameraShiftLogged ? null : _player.CameraPosition;
		bool measure = anchor != null && anchor.IsChildOf(ribcage);
		Vector3 before = measure ? anchor.position : Vector3.zero;
		_writtenRibcageScale = Vector3.Lerp(squashed, Vector3.one, Mathf.Clamp01(arms));
		ribcage.localScale = _writtenRibcageScale;
		if (measure && Vector3.Distance(before, anchor.position) > 0.002f)
		{
			_cameraShiftLogged = true;
			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC hoist body: EFT's camera anchor hangs on the ribcage; unsquashing the arms moved it {Vector3.Distance(before, anchor.position) * 100f:0.0} cm.");
		}
	}

	/// <summary>EFT posed the body again in the same frame: the same pose once more (the solver is not run twice a frame).</summary>
	private void Reapply()
	{
		_bones[(int)FultonBone.Pelvis].SetPositionAndRotation(_writtenPelvis, _written[(int)FultonBone.Pelvis]);
		for (int i = 1; i < FultonSkeleton.Count; i++)
		{
			_bones[i].localRotation = _written[i];
			_bones[i].localPosition = _writtenPlaces[i];
		}

		_bones[(int)FultonBone.Ribcage].localScale = _writtenRibcageScale;
	}

	/// <summary>
	/// The camera for this frame: at the posed head's eyes (from EFT's own camera spot as the arms take the pose), turned
	/// from EFT's view onto the look the head and eyes can reach, the player's look held inside that range.
	/// </summary>
	private void View(Quaternion look, float body, float arms)
	{
		Vector3 eye = ToU(_output.Eye);
		if (_hasEftCamera && arms < 1f)
		{
			// As the arms take the pose at the clip-on the view goes from EFT's own camera spot to the eyes: no jump.
			eye = Vector3.Lerp(_eftCameraPosition, eye, Mathf.Clamp01(arms));
		}

		Quaternion rotation = look;
		Vector3 wanted = look * Vector3.forward;
		Vector3 reachable = ToU(_output.Look);
		if (reachable.sqrMagnitude > 1e-6f)
		{
			rotation = Quaternion.FromToRotation(wanted, reachable) * look;
			if (_output.LookLimited && body >= 0.99f)
			{
				// Held at the edge of the neck's and chest's range: the mouse picks up from here.
				Vector3 d = reachable.normalized;
				_player.Rotation = new Vector2(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg);
			}
		}

		// From where the camera was put last frame; the first time, from where EFT has it (a place its own step found clear).
		Camera current = CameraManager.Instance != null ? CameraManager.Instance.Camera : null;
		Vector3 from = _hasPlaced ? _placedPosition : current != null ? current.transform.position : eye;
		_viewPosition = FultonRideCamera.Safe(from, rotation, eye);
		_viewRotation = rotation;
		_hasView = true;
	}

	/// <summary>Puts the camera at the view (when the camera's late update came first this frame nothing moves it again before the frame is drawn).</summary>
	private void PlaceCamera()
	{
		if (!_hasView)
		{
			return;
		}

		Camera camera = CameraManager.Instance != null ? CameraManager.Instance.Camera : null;
		if (camera == null)
		{
			return;
		}

		FultonRideCamera.Place(camera, _viewPosition, _viewRotation);
		_placedPosition = _viewPosition;
		_hasPlaced = true;
	}

	/// <summary>
	/// Puts the hoist harness on the rider (on the bones the pose drives) and fits it over what the player wears; without
	/// the props (or on any failure) the two line straps are drawn instead.
	/// </summary>
	private void PutOnHarness()
	{
		try
		{
			if (_v2)
			{
				_harness = HoistHarnessProp.Wear(_bones, v2: true);
			}
			else
			{
				_harness = HoistHarnessProp.Wear(_bones);
			}

			if (_harness == null)
			{
				FireSupportPlugin.LogSource?.LogWarning("TSC hoist body: the harness props are not available; two line straps are drawn instead.");
				return;
			}

			_harness.Fit(_player);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body: the harness could not be put on ({ex.Message}); two line straps are drawn instead.");
			TakeOffHarness();
		}
	}

	/// <summary>
	/// v2: when the fit over the gear moved the harness's link forward (armour under the chest straps), the body balances
	/// under the moved link from the first frame. Before the pose is drawn; a failure keeps the balance as made.
	/// </summary>
	private void FollowLink()
	{
		if (!_v2 || _harness == null)
		{
			return;
		}

		NVector3 shift = _harness.LinkShift;
		if (!(shift.Z > 1e-4f))
		{
			return;
		}

		HoistBalance balance = HoistBodyPoseV2.Balance(shift, _motion.Balance.Hold);
		if (!balance.IsValid)
		{
			FireSupportPlugin.LogSource?.LogWarning("TSC hoist body: the v2 balance for the fitted link could not be worked out; it hangs as made.");
			return;
		}

		_motion = new HoistBodyMotionV2(balance, _bodyYaw);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC hoist body: the fit moved the v2 link {shift.Z * 100f:0.0} cm forward; balanced again (lying back {balance.Pitch:0}, rolled {balance.Roll:0} degrees).");
	}

	/// <summary>The harness's joining straps for this frame's pose, and what of it the first-person camera may show.</summary>
	private void UpdateHarness(bool firstPerson, bool bodyDrawn)
	{
		try
		{
			_harness.Update();
			// Until the body is drawn in first person, the harness on it would hang in front of the camera on its own.
			_harness.SetFirstPersonBare(firstPerson && !bodyDrawn);
			if (firstPerson && _hasPlaced)
			{
				_harness.KeepClearOf(_placedPosition);
			}
			else
			{
				_harness.ShowAll();
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body: the harness was taken off ({ex.Message}).");
			TakeOffHarness();
		}
	}

	/// <summary>The gun on the posed palm this frame; a shadow only until the body is drawn in first person.</summary>
	private void UpdateGun(bool bare)
	{
		if (_gun == null)
		{
			return;
		}

		try
		{
			_gun.Follow();
			_gun.SetFirstPersonBare(bare);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist gun hold: the gun's copy was put away ({ex.Message}).");
			PutGunAway();
		}
	}

	/// <summary>Gives the gun's copy back (EFT shows the real gun again when the ride ends).</summary>
	private void PutGunAway()
	{
		HoistGunProp gun = _gun;
		_gun = null;
		try
		{
			gun?.Dispose();
		}
		catch (Exception)
		{
			// Went with the raid.
		}
	}

	private void TakeOffHarness()
	{
		HoistHarnessProp harness = _harness;
		_harness = null;
		try
		{
			harness?.Dispose();
		}
		catch (Exception)
		{
			// Went with the raid.
		}
	}

	/// <summary>The two lifting straps, from the posed chest to the ring (drawn once the body is half in the pose).</summary>
	private void DrawStraps(float body)
	{
		if (body < 0.5f)
		{
			if (_straps != null && _straps.activeSelf)
			{
				_straps.SetActive(false);
			}

			return;
		}

		if (_straps == null && !CreateStraps())
		{
			return;
		}

		if (!_straps.activeSelf)
		{
			_straps.SetActive(true);
		}

		Transform spine3 = _bones[(int)FultonBone.Spine3];
		Vector3 ring = ToU(_input.RingTarget);
		_strapLeft.SetPosition(0, spine3.TransformPoint(ToU(HoistBodyPose.InSpine3(HoistBodyPose.StrapInHarness(true)))));
		_strapLeft.SetPosition(1, ring);
		_strapRight.SetPosition(0, spine3.TransformPoint(ToU(HoistBodyPose.InSpine3(HoistBodyPose.StrapInHarness(false)))));
		_strapRight.SetPosition(1, ring);
	}

	private bool CreateStraps()
	{
		try
		{
			_straps = new GameObject("TSC hoist harness straps");
			_strapLeft = HoistVisual.CreateStrap(_straps.transform, "strap left", StrapColor, StrapWidth);
			_strapRight = HoistVisual.CreateStrap(_straps.transform, "strap right", StrapColor, StrapWidth);
			return true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist body: the harness straps could not be drawn: {ex.Message}");
			DestroyStraps();
			_straps = null;
			return false;
		}
	}

	private void DestroyStraps()
	{
		try
		{
			if (_straps != null)
			{
				UnityEngine.Object.Destroy(_straps);
			}
		}
		catch (Exception)
		{
			// Went with the raid.
		}

		_straps = null;
		_strapLeft = null;
		_strapRight = null;
	}

	/// <summary>The bones (but the upper arms) further than <paramref name="over"/> from their places, as a log phrase (empty when none).</summary>
	private static string Moved(NVector3[] places, NQuaternion turn, float over)
	{
		var text = new System.Text.StringBuilder();
		for (int i = 1; i < FultonSkeleton.Count; i++)
		{
			var bone = (FultonBone)i;
			float distance = FultonSkeleton.PlaceOff(bone, places[i], turn);
			if (FultonSkeleton.IsMovedByEft(bone) || distance <= over)
			{
				continue;
			}

			text.Append(text.Length > 0 ? "; " : string.Empty).Append($"{FultonSkeleton.Name(bone)} {distance * 1000f:0} mm");
		}

		return text.ToString();
	}

	private static NVector3 ToN(Vector3 v) => new(v.x, v.y, v.z);

	private static NQuaternion ToN(Quaternion q) => new(q.x, q.y, q.z, q.w);

	private static Vector3 ToU(NVector3 v) => new(v.X, v.Y, v.Z);

	private static Quaternion ToU(NQuaternion q) => new(q.X, q.Y, q.Z, q.W);
}
