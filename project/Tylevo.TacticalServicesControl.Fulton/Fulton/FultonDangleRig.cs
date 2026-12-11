using EFT;
using EFT.CameraControl;
using System;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Puts the body on the line on the carried player's own skeleton, every bone of it, after EFT has
/// animated and posed the body for the frame (Player.LateUpdate). The pose is
/// <see cref="FultonBodySolver"/>'s: an authored pose for the stage of the pickup with the body on the
/// line's motion over it (the pendulum's body frame and the legs from <see cref="FultonDangle"/>), the
/// hands closed round the harness's strap handles (or the carabiner at the clip-in), the head turned
/// to the player's look (stopping where the chin meets what is worn on the chest; the chest and the
/// eyes turn the rest of the way), and the body moved so the chest ring stays where EFT's own pose has
/// it on the carried path (the carrier does the travelling). From the brace only the arms and hands are posed
/// (EFT keeps the crouch); from the catch the whole body, blended in as the line goes taut.
/// <para>
/// While it poses the arms or the body in first person it draws the body (<see cref="FultonFirstPersonBody"/>)
/// and places the camera between the posed head's eyes, with EFT's own collision step
/// (<see cref="FultonRideCamera"/>): EFT's own camera spot hangs on Spine3 and sits in the neck, inside the
/// drawn shirt, so from the brace the view moves from there to the eyes as the arms take the pose. EFT's first-person field-of-view compensation (FirstPersonStrategy.ApplyFovAdjustments,
/// at any field of view over 50) turns the ribcage to the look with the arms kept where they were, then
/// squashes it, and with it the arms, along the look for the frame (to 0.65 at a field of view of 75); before
/// that, its first-person shoulders (PlayerBones.SetShoulders) move the upper arms toward its first-person
/// arms'. The pose is solved with the turn taken out (<see cref="FultonSkeleton.RibcageTurn"/>) and written
/// with the ribcage left where EFT has it, the collarbones put on it and the upper arms back at their places
/// (<see cref="FultonSkeleton.WriteTurn"/>, <see cref="FultonSkeleton.PlacesToPose"/>), so the world pose
/// is the solver's; and the posed arms are unsquashed as they take the pose, so the fists close on the
/// handles at any field of view. Cosmetic: nothing here throws, and a failure leaves EFT's own pose and rendering.
/// </para>
/// </summary>
internal sealed class FultonDangleRig
{
	/// <summary>The arms take the handles over this long at the brace.</summary>
	public const float ArmsInSeconds = 0.35f;
	/// <summary>
	/// In first person the body is drawn only once the view is this far of the way from EFT's own camera spot to the eyes
	/// (the arms' weight at the brace, the suit-up's as it takes the body and hands it back): EFT's spot is in the neck,
	/// inside the drawn collar and vest, and drawn from the first frame the lens was inside them for the first and last few
	/// frames of each hand-over (an olive arc across the bottom of the view; playtest 6 at the suit-up's start and end and
	/// at the brace). Until then EFT draws first person as it always does.
	/// </summary>
	public const float DrawBodyFrom = 0.5f;
	/// <summary>The eye EFT keeps on the head is followed this fast (it moves with EFT's camera animation).</summary>
	private const float EyeFollow = 0.25f;
	/// <summary>The lab's outside view: this far to the side of the chest.</summary>
	private const float OutsideDistance = 2.4f;
	/// <summary>
	/// A bone further than this from the table's place on its parent, m, is another skeleton's (the body is left to
	/// EFT). EFT itself moves places by centimetres (its animation the spine, 3.5 cm seen; its first-person shoulders
	/// the upper arms, not checked), and the pose puts them back where it takes the bones.
	/// </summary>
	private const float SkeletonTolerance = 0.10f;
	/// <summary>Places EFT has moved by more than this, m, are logged.</summary>
	private const float NoteTolerance = 0.01f;
	/// <summary>The collarbones fit EFT's ribcage turn within this, m, or it is logged.</summary>
	private const float TurnTolerance = 0.01f;

	private readonly Player _player;
	private readonly FultonDanglePlan _plan;
	private readonly FultonSite _site;
	private readonly Action _afterApply;
	private readonly Transform[] _bones;
	private readonly NQuaternion[] _animated = new NQuaternion[FultonSkeleton.Count];
	/// <summary>The braced stance's pose this frame, which the ride's blends from as the line goes taut (round 15).</summary>
	private readonly NQuaternion[] _stanceLocal = new NQuaternion[FultonSkeleton.Count];
	/// <summary>Where the stance has the chest ring this frame, and whether the ride's pose is taking over from it.</summary>
	private Vector3 _stanceRing;
	private bool _fromStance;
	/// <summary>Whether this brace's stance has been logged (once it has the body).</summary>
	private bool _stanceLogged;
	private readonly FultonBodyInput _input = new();
	private readonly FultonBodyOutput _output = new();
	private readonly FultonFirstPersonBody _body;
	private readonly Quaternion[] _written = new Quaternion[FultonSkeleton.Count];
	private Vector3 _writtenPelvis;
	private Vector3 _writtenRibcageScale = Vector3.one;
	/// <summary>Every bone's place on its parent as EFT has it this frame, the places the pose is solved with, and those written (again on a second pass in the frame).</summary>
	private readonly NVector3[] _livePlaces = new NVector3[FultonSkeleton.Count];
	private readonly NVector3[] _places = new NVector3[FultonSkeleton.Count];
	private readonly Vector3[] _writtenPlaces = new Vector3[FultonSkeleton.Count];
	/// <summary>EFT's ribcage turn this frame as read (<see cref="FultonSkeleton.RibcageTurn"/>): taken out to solve.</summary>
	private NQuaternion _ribcageTurn = NQuaternion.Identity;
	/// <summary>EFT's ribcage this frame, world, before the pose: it stays there (<see cref="FultonSkeleton.WriteTurn"/>).</summary>
	private Quaternion _eftRibcage = Quaternion.identity;
	private bool _turnLogged;
	private bool _misfitLogged;
	/// <summary>The plan's joints between two samples, reused every frame (the pose's, and the snatch camera's).</summary>
	private NVector3[] _joints;
	private NVector3[] _feetJoints;
	private bool _ringPinned;
	private float _pinnedYaw;
	private Vector3 _ringFromPelvis;
	private bool _cameraAnchorLogged;
	private bool _cameraShiftLogged;
	private FultonHarnessProp _harness;
	private NVector3 _ringInSpine3;
	private FultonChestSurface _chest;
	private FultonGrip _gripLeft;
	private FultonGrip _gripRight;
	private bool _hasGrips;
	private bool _armsRunning;
	private float _armsStart;
	private bool _bodyRunning;
	private bool _failed;
	private float _time;
	private float _fadeStart = -1f;
	private float _fadeSeconds;
	private int _appliedFrame = -1;
	private bool _hasHold;
	private Vector3 _holdPosition;
	private Quaternion _holdRotation;
	private float _holdWeight;
	private FultonBodyPhase? _frozen;
	private bool _outside;
	private NVector3 _eyeInHead;
	private bool _eyeCaptured;
	private bool _hasView;
	/// <summary>EFT's own first-person camera spot this frame, before the pose (it hangs on Spine3, in the neck from the head).</summary>
	private Vector3 _eftCameraPosition;
	private bool _hasEftCamera;
	private Vector3 _viewPosition;
	private Quaternion _viewRotation;
	private bool _hasPlaced;
	private int _placedFrame = -10;
	private Vector3 _placedPosition;
	private FultonBodyPhase? _phaseLogged;
	// The suit-up (round 11): standing at the kit, the harness taken out and put on (FultonDonning).
	private bool _donning;
	private float _donTime;
	private Vector3 _donSpot;
	private Quaternion _donFacing = Quaternion.identity;
	/// <summary>Round 23: the standing motion posed (the suit-up, the launch pull, the clip-in, or one into the next) and the kit as it has it.</summary>
	private FultonStandingMotion _motion = FultonStandingMotion.SuitUp;
	private FultonMotionKit _motionKit = new();
	private FultonDonHarness _donParts;
	private readonly FultonDonFrame _donFrame = new();
	private string _donStageLogged;
	private float _donWorstGrip;

	private FultonDangleRig(Player player, FultonDanglePlan plan, FultonSite site, Action afterApply, Transform[] bones)
	{
		_player = player;
		_plan = plan;
		_site = site;
		_afterApply = afterApply;
		_bones = bones;
		_body = new FultonFirstPersonBody(player);
	}

	/// <summary>The rig posing a body now (one at a time), if any.</summary>
	public static FultonDangleRig Current { get; private set; }

	public Player Player => _player;

	/// <summary>Whether the body is being posed (the suit-up, or from the brace or the catch to the end, fading out included).</summary>
	public bool IsRunning => (_armsRunning || _bodyRunning || _donning) && !_failed;

	/// <summary>Whether the suit-up is posing the body (<see cref="BeginDonning"/>).</summary>
	public bool IsDonning => _donning && !_failed;

	/// <summary>Whether the rig draws the player's own body in first person now (in place of EFT's first-person rules).</summary>
	public bool DrawsFirstPersonBody => _body != null && _body.IsActive;

	/// <summary>The last frame's pose (for the pose lab's report).</summary>
	public FultonBodyOutput Output => _output;

	/// <summary>One of the body's bones as the rig found it (round 21: the line's tail drapes round the body).</summary>
	public Transform Bone(FultonBone bone) =>
		_bones != null && bone > FultonBone.None && (int)bone < _bones.Length ? _bones[(int)bone] : null;

	/// <summary>Where EFT's own camera anchor is from the head, in the head's frame, as last measured (zero until then): logged, not used.</summary>
	public NVector3 EftAnchorOnHead => _eyeInHead;

	/// <summary>The first-person eye the view goes to, in the head's frame: between the eyes.</summary>
	public static NVector3 EyeOnHead => FultonBodySolver.EyeInHeadBind;

	/// <summary>How far EFT's collision step kept the camera from the posed eye the last frame it was placed, m.</summary>
	public float CameraFromEye { get; private set; } = float.NaN;

	/// <summary>
	/// Each fist's centre from what it holds, m, measured on EFT's skeleton as posed this frame (not the
	/// solver's own): what the review's acceptance shot is about. NaN while the hand is not fully on it.
	/// </summary>
	public float MeasuredGripLeft { get; private set; } = float.NaN;
	public float MeasuredGripRight { get; private set; } = float.NaN;

	/// <summary>Where EFT's first-person camera anchor hangs, from it up to the player (logged once).</summary>
	public string CameraAnchorChain { get; private set; } = "not seen yet";

	/// <summary>EFT's ribcage turn from the arms the last posed frame, degrees, and how well the collarbones fit it, m.</summary>
	public float RibcageTurnDegrees { get; private set; }
	public float RibcageTurnMisfit { get; private set; }

	/// <summary>How far EFT had moved each upper arm from its place on the collarbone the last posed frame, m (its first-person shoulders).</summary>
	public float UpperArmMovedLeft { get; private set; } = float.NaN;
	public float UpperArmMovedRight { get; private set; } = float.NaN;

	/// <summary>
	/// The rig for <paramref name="player"/>, or null (logged, with every bone that is off) when the skeleton
	/// is not the one the pose is made for (every bone of <see cref="FultonSkeleton"/>, each within
	/// <see cref="SkeletonTolerance"/> of its place on its parent, the collarbones with EFT's ribcage turn taken
	/// out, the upper arms, which EFT moves itself in first person, not checked). Places EFT has moved by more
	/// than a centimetre are logged; the pose puts them back where it takes the bones.
	/// <paramref name="afterApply"/> runs once the body is posed (the carabiner is aimed again).
	/// </summary>
	public static FultonDangleRig Create(Player player, FultonDanglePlan plan, FultonSite site, Action afterApply)
	{
		try
		{
			Transform pelvis = player?.PlayerBones?.Pelvis?.Original;
			if (pelvis == null)
			{
				FireSupportPlugin.LogSource?.LogWarning("TSC Fulton body on the line: no pelvis on this body; it stays as EFT animates it.");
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
					FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton body on the line: no {FultonSkeleton.Name(bone)} on this body; it stays as EFT animates it.");
					return null;
				}

				places[i] = ToN(found.localPosition);
				bones[i] = found;
			}

			// Every bone near the table's place on its parent, the collarbones with EFT's ribcage turn taken out (its
			// first-person field-of-view compensation turns the ribcage away from the arms every frame), the upper arms
			// not at all (EFT moves them to its first-person arms' every frame in first person).
			float worst = FultonSkeleton.Misfit(places, out FultonBone furthest, out NQuaternion turn);
			string moved = Moved(places, turn, worst <= SkeletonTolerance ? NoteTolerance : SkeletonTolerance);
			if (!(worst <= SkeletonTolerance))
			{
				FireSupportPlugin.LogSource?.LogWarning(
					$"TSC Fulton body on the line: this skeleton's proportions differ from EFT's player skeleton: {(moved.Length > 0 ? moved : $"{worst:0.000} m")} " +
					$"(EFT's ribcage turned {FultonSkeleton.Degrees(turn):0} degrees); it stays as EFT animates it.");
				return null;
			}

			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton body on the line: EFT's skeleton matches the pose's ({(furthest != FultonBone.None ? FultonSkeleton.Name(furthest) : "every bone")} furthest, {worst * 1000f:0} mm; " +
				$"the ribcage turned {FultonSkeleton.Degrees(turn):0} degrees from the arms by EFT's field-of-view compensation; " +
				$"EFT has the upper arms {FultonSkeleton.PlaceOff(FultonBone.LUpperarm, places[(int)FultonBone.LUpperarm], turn) * 1000f:0}/" +
				$"{FultonSkeleton.PlaceOff(FultonBone.RUpperarm, places[(int)FultonBone.RUpperarm], turn) * 1000f:0} mm from their places" +
				$"{(moved.Length > 0 ? $", and moved {moved}" : string.Empty)}; put back where the pose takes them).");
			return new FultonDangleRig(player, plan, site, afterApply, bones);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton body on the line unavailable: {ex.Message}");
			return null;
		}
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

			NVector3 at = FultonSkeleton.IsOnRibcage(bone) ? NVector3.Transform(places[i], NQuaternion.Conjugate(turn)) : places[i];
			NVector3 table = FultonSkeleton.LocalPosition(bone);
			text.Append(text.Length > 0 ? "; " : string.Empty)
				.Append($"{FultonSkeleton.Name(bone)} {distance * 1000f:0} mm (at ({at.X:0.000}, {at.Y:0.000}, {at.Z:0.000}), ")
				.Append($"the table's ({table.X:0.000}, {table.Y:0.000}, {table.Z:0.000}){(FultonSkeleton.IsOnRibcage(bone) ? ", EFT's ribcage turn taken out" : string.Empty)})");
		}

		return text.ToString();
	}

	/// <summary>
	/// From the brace: the hands take the harness's handles (the left one, and the right one when the
	/// carabiner is not in it), the rest of the body as EFT animates it.
	/// </summary>
	public void BeginArms(FultonHarnessProp harness)
	{
		if (_failed)
		{
			return;
		}

		if (_donning)
		{
			// The pickup's driver finishes the suit-up before the brace; if it is still on, it ends here.
			EndDonning("the brace came first");
		}

		_harness = harness;
		ReadHarness();
		if (!_hasGrips)
		{
			FireSupportPlugin.LogSource?.LogInfo("TSC Fulton body on the line: the harness has no handles; the hands stay as EFT animates them until the catch.");
		}

		_armsRunning = _hasGrips;
		_armsStart = Time.time;
		_stanceLogged = false;
		Current = this;
	}

	/// <summary>The braced stance once it has the body (round 15): how far the knees bend, the hips from EFT's, the feet from EFT's.</summary>
	private void LogStance(Vector3 eftPelvis)
	{
		float Knee(bool left)
		{
			NVector3 hip = _output.WorldPosition[(int)(left ? FultonBone.LThigh1 : FultonBone.RThigh1)];
			NVector3 knee = _output.WorldPosition[(int)(left ? FultonBone.LCalf : FultonBone.RCalf)];
			NVector3 ankle = _output.WorldPosition[(int)(left ? FultonBone.LFoot : FultonBone.RFoot)];
			NVector3 a = NVector3.Normalize(knee - hip);
			NVector3 b = NVector3.Normalize(ankle - knee);
			return Mathf.Acos(Mathf.Clamp(NVector3.Dot(a, b), -1f, 1f)) * Mathf.Rad2Deg;
		}

		NVector3 p = _output.WorldPosition[(int)FultonBone.Pelvis];
		float footLeft = NVector3.Distance(_output.WorldPosition[(int)FultonBone.LFoot], _input.FootLeft);
		float footRight = NVector3.Distance(_output.WorldPosition[(int)FultonBone.RFoot], _input.FootRight);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton body on the line: braced stance over EFT's feet: knees {Knee(true):0}/{Knee(false):0} degrees, the pelvis " +
			$"{(p.Y - eftPelvis.y) * 100f:+0.0;-0.0} cm up from EFT's crouch, feet {footLeft * 1000f:0}/{footRight * 1000f:0} mm from where EFT has them.");
	}

	/// <summary>
	/// The suit-up (<see cref="FultonDonning"/>): from now the whole body stands on <paramref name="spot"/> (on the
	/// ground) facing <paramref name="facing"/> (its +Z toward the kit), takes <paramref name="harness"/> out of the
	/// kit standing on <paramref name="kitGround"/> and puts it on, posed every frame at the time last set
	/// (<see cref="SetDonTime"/>), the harness placed where the hands have it and then on Spine3. The pose comes
	/// in and goes back to EFT's by itself at the start and end of the timeline (<see cref="FultonDonning.Duration"/>);
	/// <see cref="EndDonning"/> leaves the harness on, buckled up. Returns false (nothing posed) when the rig
	/// cannot pose this body or there is no harness.
	/// </summary>
	public bool BeginDonning(FultonHarnessProp harness, Vector3 spot, Quaternion facing, Vector3 kitGround) =>
		BeginMotion(FultonStandingMotion.SuitUp, new FultonMotionKit { Ground = ToN(Quaternion.Inverse(facing) * (kitGround - spot)) }, harness, spot, facing);

	/// <summary>
	/// Round 23: a standing motion at the kit (<see cref="FultonStandingMotion"/>: the launch pull, the suit-up, the clip-in,
	/// or one straight into the next, <see cref="FultonMotionChain"/>), as the suit-up is posed (<see cref="BeginDonning"/>):
	/// the whole body on <paramref name="spot"/> facing <paramref name="facing"/> (the motion's frame, +Z toward the kit, which
	/// stands where <paramref name="kit"/> has it), at the time last set (<see cref="SetDonTime"/>), the harness where the
	/// motion has it (in the kit, in the hands, on the body) and at the clip-in the carabiner. False (nothing posed) when the rig
	/// cannot pose this body, or there is no harness for a motion that handles it (the launch pull needs none: with the suit-up
	/// off nothing is packed in the kit).
	/// </summary>
	public bool BeginMotion(FultonStandingMotion motion, FultonMotionKit kit, FultonHarnessProp harness, Vector3 spot, Quaternion facing)
	{
		if (_failed || motion == null || kit == null || _armsRunning || _bodyRunning || (harness == null && motion.Harness != FultonMotionHarness.Packed))
		{
			return false;
		}

		_motion = motion;
		_motionKit = kit;
		_harness = harness;
		_donParts = harness != null ? harness.DonParts : new FultonDonHarness();
		_chest = harness != null && harness.ChestPoints.Length > 0 ? new FultonChestSurface(harness.ChestPoints) : null;
		_donSpot = spot;
		_donFacing = facing;
		_donTime = 0f;
		_donStageLogged = null;
		_donWorstGrip = 0f;
		_donning = true;
		_hasPlaced = false;
		Current = this;
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton {motion.Name}: the body is posed from the spot ({spot.x:0.00}, {spot.y:0.00}, {spot.z:0.00}), the kit {kit.Ground.Z:0.00} m ahead " +
			$"and {kit.Ground.Y:+0.00;-0.00} m up; harness fitted {_donParts.Fit}, chin stop {(_chest != null ? $"over {_chest.Points} points" : "off")}.");
		return true;
	}

	/// <summary>
	/// Round 23: straight on into <paramref name="motion"/> from its start (a <see cref="FultonMotionChain"/> from the one posed
	/// now), on the same spot, the body staying taken; the kit as <paramref name="kit"/> has it (the clip-in's clip). False
	/// when nothing is posed now.
	/// </summary>
	public bool ChainMotion(FultonStandingMotion motion, FultonMotionKit kit)
	{
		if (!IsDonning || motion == null || kit == null)
		{
			return false;
		}

		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton {_motion.Name} handed on at {_donTime:0.00}s (the hands came within {_donWorstGrip * 1000f:0} mm of what they held at worst): " +
			$"straight on into the {motion.Name}.");
		_motion = motion;
		_motionKit = kit;
		_donParts = _harness != null ? _harness.DonParts : _donParts;
		_donTime = 0f;
		_donStageLogged = null;
		_donWorstGrip = 0f;
		return true;
	}

	/// <summary>Round 23: the motion posed now (the suit-up's when none is).</summary>
	public FultonStandingMotion Motion => _motion;

	/// <summary>Seconds since the suit-up began (set every frame by the pickup).</summary>
	public void SetDonTime(float seconds)
	{
		_donTime = Mathf.Max(0f, seconds);
	}

	/// <summary>
	/// The suit-up is over (or cut short): the harness stays on the body as worn on the line, buckled up, and the
	/// body is EFT's again (its own rendering and camera) unless the arms or the whole body are posed for the ride.
	/// </summary>
	public void EndDonning(string why)
	{
		if (!_donning)
		{
			return;
		}

		_donning = false;
		Transform spine3 = _bones[(int)FultonBone.Spine3];
		bool cut = _donTime < _motion.Duration - 1e-3f;
		// Round 23: after the launch pull alone the harness is still packed in the kit (the suit-up did not follow).
		bool packed = _motion.Harness == FultonMotionHarness.Packed;
		try
		{
			if (!packed)
			{
				_harness?.OnBody(spine3, FultonHarnessPose.Worn);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton {_motion.Name}: the harness could not be put on: {ex.Message}");
		}

		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton {_motion.Name} {(cut ? $"cut short at {_donTime:0.00}s" : "done")} ({why}): " +
			$"{(packed ? "the harness is still in the kit" : "the harness is on, buckled up")}; the hands came within {_donWorstGrip * 1000f:0} mm of what they held at worst.");
		if (!_armsRunning && !_bodyRunning)
		{
			Stop(why);
		}
	}

	/// <summary>From the hook-up: the whole body (it takes over as the line goes taut).</summary>
	public void Begin(FultonHarnessProp harness)
	{
		if (_failed)
		{
			return;
		}

		if (!ReferenceEquals(harness, _harness) || !_hasGrips)
		{
			_harness = harness;
			ReadHarness();
		}

		if (!_armsRunning)
		{
			// The arms were not on the handles from the brace (no handles then, or the setting turned on
			// since): they take them now over the usual moment, not in one frame.
			_armsStart = Time.time;
		}

		_bodyRunning = true;
		_armsRunning = _hasGrips;
		_ringPinned = false;
		Current = this;
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton body on the line: the whole body from {_plan.TautTime:0.00}s after the catch, hands {(_hasGrips ? "on the harness handles" : "as EFT has them")}.");
	}

	/// <summary>
	/// The pose lab: holds <paramref name="phase"/>'s authored pose at <paramref name="tau"/> seconds
	/// after the catch of the rig's plan, with no motion over it (no swing, no buffeting).
	/// </summary>
	public void Freeze(FultonHarnessProp harness, FultonBodyPhase phase, float tau)
	{
		_harness = harness;
		ReadHarness();
		_frozen = phase;
		_time = tau;
		// The lab moves the player between poses: the camera's step starts again from where EFT puts it,
		// and the ring is pinned again at the facing the new pose starts with.
		_hasPlaced = false;
		_ringPinned = false;
		_bodyRunning = phase is not (FultonBodyPhase.ClipIn or FultonBodyPhase.Brace);
		_armsRunning = _hasGrips;
		_armsStart = Time.time - ArmsInSeconds;
		Current = this;
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton pose lab: {phase} held, {(_bodyRunning ? "the whole body" : "the arms only, EFT's stance")}.");
	}

	/// <summary>The pose lab's outside view of the same pose (the head and its gear drawn), or the eye's.</summary>
	public void SetOutsideView(bool outside)
	{
		if (outside != _outside)
		{
			// The eye's collision step starts again from the eye, not from the outside view's place.
			_hasPlaced = false;
		}

		_outside = outside;
	}

	public bool IsOutsideView => _outside;

	/// <summary>Seconds since the catch (set every frame by the pickup).</summary>
	public void SetTime(float secondsSinceCatch)
	{
		if (_fadeStart < 0f && _frozen == null)
		{
			_time = secondsSinceCatch;
		}
	}

	/// <summary>
	/// What the right hand holds this frame instead of its handle (the carabiner at the clip-in): a
	/// grip in the world (+Y along it, +Z away from the body) and how much; null lets it go.
	/// </summary>
	public void SetHold(Vector3? position, Quaternion rotation, float weight)
	{
		_hasHold = position.HasValue && weight > 0f;
		_holdPosition = position ?? Vector3.zero;
		_holdRotation = rotation;
		_holdWeight = Mathf.Clamp01(weight);
	}

	/// <summary>Hands the body back to EFT's animation over <paramref name="seconds"/> (the pose held as it was).</summary>
	public void FadeOut(float seconds)
	{
		if (!IsRunning || _fadeStart >= 0f)
		{
			return;
		}

		_fadeStart = Time.time;
		_fadeSeconds = Mathf.Max(0.05f, seconds);
	}

	/// <summary>Stops posing: EFT's animation has the body from the next frame, and its own rendering and camera.</summary>
	public void Stop(string why = "the ride ended")
	{
		bool was = IsRunning || _body.IsActive;
		_armsRunning = false;
		_bodyRunning = false;
		_donning = false;
		_hasView = false;
		_ringPinned = false;
		_body.Restore(why);
		FultonRideCamera.Restore();
		if (ReferenceEquals(Current, this))
		{
			Current = null;
		}

		if (was)
		{
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton body on the line: handed back to EFT ({why}).");
		}
	}

	/// <summary>Called after EFT's own late update of <paramref name="player"/>: poses the body for this frame.</summary>
	public static void ApplyFor(Player player)
	{
		FultonDangleRig rig = Current;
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

	/// <summary>The handles and the ring, from the harness as attached (and fitted), in Spine3's frame.</summary>
	private void ReadHarness()
	{
		_hasGrips = false;
		_chest = null;
		Transform spine3 = _bones[(int)FultonBone.Spine3];
		if (_harness == null || spine3 == null)
		{
			_ringInSpine3 = Bind(new Vector3(0.15f, 0.152f, 0.228f));
			return;
		}

		_ringInSpine3 = ToN(spine3.InverseTransformPoint(_harness.ClipSeatWorld));
		// The front of what is worn on the upper chest (measured with the harness's fit): the chin stop.
		_chest = _harness.ChestPoints.Length > 0 ? new FultonChestSurface(_harness.ChestPoints) : null;

		Transform left = _harness.GripLeft;
		Transform right = _harness.GripRight;
		if (left != null && right != null)
		{
			_gripLeft = new FultonGrip(ToN(spine3.InverseTransformPoint(left.position)), ToN(Quaternion.Inverse(spine3.rotation) * left.rotation));
			_gripRight = new FultonGrip(ToN(spine3.InverseTransformPoint(right.position)), ToN(Quaternion.Inverse(spine3.rotation) * right.rotation));
			_hasGrips = true;
		}

		static NVector3 Bind(Vector3 harness) =>
			NVector3.Transform(new NVector3(harness.x, harness.y, harness.z), NQuaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3)));
	}

	private float Fade()
	{
		if (_fadeStart < 0f)
		{
			return 1f;
		}

		float k = (Time.time - _fadeStart) / _fadeSeconds;
		return k >= 1f ? 0f : 1f - Mathf.SmoothStep(0f, 1f, k);
	}

	private void Apply()
	{
		if (!IsRunning)
		{
			// Nothing posed (the lab's brace or clip-in on a harness without handles): EFT's own rendering,
			// near plane and camera, not what the last posed frame left.
			if (_body.IsActive)
			{
				_body.Restore("not posed");
			}

			FultonRideCamera.Restore();
			_hasView = false;
			_hasPlaced = false;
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

			if (_donning)
			{
				ApplyDonning();
				return;
			}

			// The ride's pose hangs from the ring (the suit-up's standing and held things are off).
			_input.Standing = false;
			_input.HoldLeft = default;
			_input.HoldLeftWeight = 0f;
			_input.FingerCurlLeft = float.NaN;
			_input.FingerCurlRight = float.NaN;
			_input.ThumbWrapLeft = float.NaN;
			_input.ThumbWrapRight = float.NaN;
			_input.ElbowPoleLeft = default;
			_input.ElbowPoleRight = default;
			float fade = Fade();
			if (fade <= 0f)
			{
				Stop("faded out");
				return;
			}

			float body = _bodyRunning ? (_frozen != null ? 1f : _plan.WeightAt(_time)) * fade : 0f;
			// The arms take the handles as a reach (quick off the mark, slow onto the handles), not a slide.
			float arms = _armsRunning ? Mathf.Max(0f, FultonDonning.Reach((Time.time - _armsStart) / ArmsInSeconds)) * fade : 0f;
			arms = Mathf.Max(arms, body);
			// Round 15: the braced stance under the arms from the brace (FultonBraceStance) until the ride's pose has the body, which
			// blends from it as the line goes taut; never at the end of the ride (it is handed back to EFT then).
			bool beforeRide = !_bodyRunning || _time <= _plan.TautTime + FultonDangle.BlendInSeconds;
			float stand = _armsRunning && beforeRide && (FultonSettings.BraceStance?.Value ?? true)
				? FultonBraceStance.WeightAt(Time.time - _armsStart) * fade
				: 0f;
			bool stance = stand > 0f && body < 1f && arms > 0f;
			float posed = stance ? Mathf.Max(body, stand) : body;
			_hasView = false;
			if (!(body > 0f) && !(arms > 0f))
			{
				_body.Restore("not posed");
				FultonRideCamera.Restore();
				_hasPlaced = false;
				return;
			}

			Transform cam = _player.CameraPosition;
			Transform head = _bones[(int)FultonBone.Head];
			Transform spine3 = _bones[(int)FultonBone.Spine3];
			Transform pelvis = _bones[(int)FultonBone.Pelvis];
			if (!_cameraAnchorLogged && cam != null)
			{
				_cameraAnchorLogged = true;
				LogCameraAnchor(cam);
			}
			Quaternion look = cam != null ? cam.rotation : head.rotation;
			_hasEftCamera = cam != null;
			_eftCameraPosition = _hasEftCamera ? cam.position : head.position;
			MeasureEye(cam, head);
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
			// The places EFT has the bones at this frame (its turn on the collarbones, its first-person shoulders on the upper
			// arms, its animation on the spine): the pose is solved with them blended toward the skeleton's own by how much of
			// the pose each bone takes, and written with them, so the skeleton solved is the one drawn.
			for (int i = 1; i < FultonSkeleton.Count; i++)
			{
				_livePlaces[i] = ToN(_bones[i].localPosition);
			}

			UpperArmMovedLeft = FultonSkeleton.PlaceOff(FultonBone.LUpperarm, _livePlaces[(int)FultonBone.LUpperarm], _ribcageTurn);
			UpperArmMovedRight = FultonSkeleton.PlaceOff(FultonBone.RUpperarm, _livePlaces[(int)FultonBone.RUpperarm], _ribcageTurn);
			if (stance)
			{
				// The braced stance poses the torso and legs from the brace on, not only once the line is taut.
				FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, posed, arms, posed, _places);
			}
			else
			{
				FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, body, arms, body, _places);
			}

			FultonBodyPhase phase;
			FultonBodyKey key;
			if (_frozen != null)
			{
				// The lab's authored poses as authored (the two sides mirrored).
				phase = _frozen.Value;
				key = FultonBodyKeys.Of(phase);
				_input.KeyLeft = null;
				_input.KeyRight = null;
			}
			else if (_bodyRunning)
			{
				key = FultonBodyKeys.At(_time, _plan.TautTime, _plan.LiftOffTime, _plan.TowSeconds, out phase);
				// Round 15: each side its own (the left a beat behind the right from the taut, each hand re-gripping on its own).
				_input.KeyLeft = FultonBodyKeys.SideAt(_time, _plan.TautTime, _plan.LiftOffTime, _plan.TowSeconds, true);
				_input.KeyRight = FultonBodyKeys.SideAt(_time, _plan.TautTime, _plan.LiftOffTime, _plan.TowSeconds, false);
			}
			else
			{
				// The clip-in's pose comes in with the right hand's hold on the carabiner and goes with it (no jump between keys).
				float clipIn = _hasHold ? Mathf.Clamp01(_holdWeight) : 0f;
				phase = clipIn > 0f ? FultonBodyPhase.ClipIn : FultonBodyPhase.Brace;
				key = FultonBodyKeys.Braced(clipIn);
				_input.KeyLeft = FultonBodyKeys.Sided(key, true);
				_input.KeyRight = FultonBodyKeys.Sided(key, false);
			}

			_joints ??= new NVector3[_plan.Samples[0].Joints.Length];
			FultonDanglePose pose = _plan.Sample(_time, _joints);
			NQuaternion rideBody = _bodyRunning
				? ToN(_site.Rotation) * pose.Body
				: _animated[(int)FultonBone.Pelvis] * NQuaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Pelvis));
			_fromStance = false;
			_input.Body = rideBody;
			_input.RingInSpine3 = _ringInSpine3;
			_input.GripLeft = _hasGrips ? _gripLeft : default;
			_input.GripRight = _hasGrips ? _gripRight : default;
			_input.HoldRight = _hasHold ? new FultonGrip(ToN(_holdPosition), ToN(_holdRotation)) : default;
			_input.HoldRightWeight = _hasHold ? _holdWeight : 0f;
			_input.Look = ToN(look * Vector3.forward);
			// Between the eyes: EFT's own camera anchor hangs on Spine3 and sits in the neck (measured, logged), inside the drawn shirt.
			_input.EyeInHead = default;
			_input.Chest = _chest;
			_input.Key = key;
			_input.ArmWeight = arms;
			_input.Places = _places;
			_input.Animated = _animated;
			if (stance)
			{
				// Standing braced over EFT's own feet, the body facing the way the player does, the arms on the handles.
				Vector3 forward = _player.Transform.forward;
				NQuaternion facing = NQuaternion.CreateFromAxisAngle(NVector3.UnitY, Mathf.Atan2(forward.x, forward.z));
				FultonBraceStance.Fill(_input, facing, ToN(_bones[(int)FultonBone.LFoot].position), ToN(_bones[(int)FultonBone.RFoot].position),
					ToN(pelvis.position), stand);
				FultonBodySolver.Solve(_input, _output);
				if (!_stanceLogged && stand >= 0.999f)
				{
					_stanceLogged = true;
					LogStance(pelvis.position);
				}

				if (body > 0f)
				{
					// The line going taut: the ride's pose blends from the stance as it did from EFT's pose, and the chest ring from where
					// the stance has it.
					Array.Copy(_output.Local, _stanceLocal, FultonSkeleton.Count);
					int s3 = (int)FultonBone.Spine3;
					_stanceRing = ToU(_output.WorldPosition[s3] + NVector3.Transform(_ringInSpine3, _output.WorldRotation[s3]));
					_fromStance = true;
					_input.Animated = _stanceLocal;
				}
			}

			if (!stance || body > 0f)
			{
				_input.Standing = false;
				_input.Body = rideBody;
				_input.RingTarget = ToN(RingTarget(spine3, pelvis, body));
				_input.ThighLeft = Direction(pose, FultonDangleJoint.HipLeft, FultonDangleJoint.KneeLeft);
				_input.ShinLeft = Direction(pose, FultonDangleJoint.KneeLeft, FultonDangleJoint.AnkleLeft);
				_input.ThighRight = Direction(pose, FultonDangleJoint.HipRight, FultonDangleJoint.KneeRight);
				_input.ShinRight = Direction(pose, FultonDangleJoint.KneeRight, FultonDangleJoint.AnkleRight);
				_input.TorsoWeight = body;
				_input.LegWeight = body;
				FultonBodySolver.Solve(_input, _output);
			}

			Write(arms);
			MeasureGrips(arms);
			if (_phaseLogged != phase)
			{
				_phaseLogged = phase;
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton body on the line: {phase} pose (body {body:0.00}, arms {arms:0.00}); grips {_output.GripErrorLeft * 1000f:0}/{_output.GripErrorRight * 1000f:0} mm " +
					$"(on EFT's skeleton {Millimetres(MeasuredGripLeft)}/{Millimetres(MeasuredGripRight)} mm), " +
					$"elbows {_output.ElbowLeft:0}/{_output.ElbowRight:0}, wrists {_output.WristLeft:0}/{_output.WristRight:0} degrees; " +
					$"chin stop {(_chest != null ? $"over {_chest.Points} points" : "off (nothing measured)")}.");
			}

			_appliedFrame = Time.frameCount;
			bool firstPerson = _player.PointOfView == EPointOfView.FirstPerson;
			bool drawn = _outside || (FultonSettings.FirstPersonBody?.Value ?? true);
			if (firstPerson && drawn && (_outside || !_hasEftCamera || arms >= DrawBodyFrom))
			{
				_body.Apply(_outside);
			}
			else
			{
				_body.Restore(!firstPerson ? "not first person" : !drawn ? "setting off" : "the view is still near EFT's camera spot");
			}

			if (firstPerson)
			{
				// From the brace on (the arms posed, the body drawn) the view is at the eyes: EFT's own camera spot is in
				// the neck, which with the body drawn is inside the shirt (the pose lab's brace showed it in the previews).
				View(look, body, arms);
				PlaceCamera();
			}
			else
			{
				// EFT's camera has the view (with its own near plane): the next placing starts from where EFT puts it.
				_hasPlaced = false;
				FultonRideCamera.Restore();
			}

			_afterApply?.Invoke();
		}
		catch (Exception ex)
		{
			_failed = true;
			_hasView = false;
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton body on the line stopped: {ex.Message}");
			Stop("failed");
		}
	}

	/// <summary>
	/// Where EFT's own camera anchor is from the head this frame, before the pose (for the log and the lab's report).
	/// Round 10 put the view there on the posed head; in game it is in the neck (the anchor hangs on Spine3), inside
	/// the drawn shirt, so the view goes between the eyes instead (<see cref="EyeOnHead"/>).
	/// </summary>
	private void MeasureEye(Transform cam, Transform head)
	{
		if (cam == null || head == null)
		{
			return;
		}

		NVector3 eye = ToN(Quaternion.Inverse(head.rotation) * (cam.position - head.position));
		if (eye.Length() > 0.25f || !float.IsFinite(eye.X))
		{
			return;
		}

		if (!_eyeCaptured)
		{
			_eyeInHead = eye;
			_eyeCaptured = true;
			NVector3 used = EyeOnHead;
			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton body on the line: EFT's camera anchor from the head at ({eye.X:0.000}, {eye.Y:0.000}, {eye.Z:0.000}) m (not used); " +
				$"the view goes between the eyes, ({used.X:0.000}, {used.Y:0.000}, {used.Z:0.000}) m on the head.");
			return;
		}

		_eyeInHead = NVector3.Lerp(_eyeInHead, eye, EyeFollow);
	}

	/// <summary>
	/// Where the chest ring is pinned this frame: EFT's own ring (or the braced stance's as the ride's pose takes over from it,
	/// round 15); once the whole body is posed, held where it
	/// was from EFT's pelvis at the facing the player had when the pose took the body, as far as the pose has
	/// it (<see cref="FultonBodySolver.RingHeld"/>): EFT turns the body and the chest toward the look, the
	/// root past its hands-to-body angle and the pelvis on the spot before that, and the posed body, which
	/// faces the way the plan has it, would otherwise slide round with the mouse.
	/// </summary>
	private Vector3 RingTarget(Transform spine3, Transform pelvis, float body)
	{
		Vector3 live = spine3.TransformPoint(new Vector3(_ringInSpine3.X, _ringInSpine3.Y, _ringInSpine3.Z));
		if (_fromStance)
		{
			live = _stanceRing;
		}

		if (!(body > 0f))
		{
			return live;
		}

		Vector3 facing = _player.Transform.forward;
		float yaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
		if (!_ringPinned)
		{
			_ringPinned = true;
			_pinnedYaw = yaw;
			_ringFromPelvis = live - pelvis.position;
		}

		NVector3 held = FultonBodySolver.RingHeld(ToN(pelvis.position), ToN(_player.Position), yaw, _pinnedYaw, ToN(_ringFromPelvis));
		return Vector3.Lerp(live, ToU(held), body);
	}

	/// <summary>
	/// EFT's ribcage turn this frame, from where the collarbones hang on the ribcage
	/// (<see cref="FultonSkeleton.RibcageTurn"/>); logged the first time and whenever the collarbones do not
	/// fit a turn (another skeleton or something else moving them: the pose then misses by about that much).
	/// </summary>
	private void ReadRibcageTurn()
	{
		NQuaternion turn = FultonSkeleton.RibcageTurn(
			ToN(_bones[(int)FultonBone.LCollarbone].localPosition),
			ToN(_bones[(int)FultonBone.RCollarbone].localPosition),
			out float misfit);
		_ribcageTurn = float.IsFinite(misfit) ? turn : NQuaternion.Identity;
		RibcageTurnDegrees = FultonSkeleton.Degrees(_ribcageTurn);
		RibcageTurnMisfit = misfit;
		if (!_turnLogged)
		{
			_turnLogged = true;
			FireSupportPlugin.LogSource?.LogInfo(float.IsFinite(misfit)
				? $"TSC Fulton body on the line: EFT's ribcage turned {RibcageTurnDegrees:0} degrees from the arms (its field-of-view compensation); the collarbones fit the turn within {misfit * 1000f:0} mm."
				: "TSC Fulton body on the line: EFT's ribcage turn cannot be read off the collarbones; the pose is written without it.");
		}
		else if (!(misfit <= TurnTolerance) && !_misfitLogged)
		{
			_misfitLogged = true;
			FireSupportPlugin.LogSource?.LogWarning(float.IsFinite(misfit)
				? $"TSC Fulton body on the line: the collarbones no longer fit EFT's ribcage turn ({misfit * 1000f:0} mm off); the shoulders are posed up to that far from where EFT has them (the fists stay on the handles)."
				: "TSC Fulton body on the line: EFT's ribcage turn can no longer be read off the collarbones; the pose is written without it.");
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
		// Every bone's rotation, and its place on its parent as the pose was solved with it (the collarbones' on EFT's turned ribcage).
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
		// If EFT's camera anchor hangs on the ribcage, unsquashing moves it too (EFT's camera has the view at the
		// brace and the clip-in): measured, and logged once, for the pose lab and the next playtest.
		Transform anchor = _cameraShiftLogged ? null : _player.CameraPosition;
		bool measure = anchor != null && anchor.IsChildOf(ribcage);
		Vector3 before = measure ? anchor.position : Vector3.zero;
		_writtenRibcageScale = Vector3.Lerp(squashed, Vector3.one, Mathf.Clamp01(arms));
		ribcage.localScale = _writtenRibcageScale;
		if (measure)
		{
			float shift = Vector3.Distance(before, anchor.position);
			if (shift > 0.002f)
			{
				_cameraShiftLogged = true;
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton body on the line: EFT's camera anchor hangs on the ribcage; unsquashing the arms moved it {shift * 100f:0.0} cm " +
					$"(ribcage scale {squashed.z:0.00} -> {_writtenRibcageScale.z:0.00}).");
			}
		}
	}

	/// <summary>Each fist's centre from what it holds, on EFT's skeleton as just posed (the solver's own error is in <see cref="Output"/>).</summary>
	private void MeasureGrips(float arms)
	{
		MeasuredGripLeft = float.NaN;
		MeasuredGripRight = float.NaN;
		if (!_hasGrips || _harness == null || arms < 0.999f)
		{
			return;
		}

		Vector3 fistLeft = _bones[(int)FultonBone.LPalm].TransformPoint(ToU(FultonBodySolver.GripCentreInPalm(true)));
		Vector3 fistRight = _bones[(int)FultonBone.RPalm].TransformPoint(ToU(FultonBodySolver.GripCentreInPalm(false)));
		if (_harness.GripLeft != null)
		{
			MeasuredGripLeft = Vector3.Distance(fistLeft, _harness.GripLeft.position);
		}

		if (_hasHold)
		{
			if (_holdWeight >= 0.999f)
			{
				MeasuredGripRight = Vector3.Distance(fistRight, _holdPosition);
			}
		}
		else if (_harness.GripRight != null)
		{
			MeasuredGripRight = Vector3.Distance(fistRight, _harness.GripRight.position);
		}
	}

	internal static string Millimetres(float metres) => float.IsFinite(metres) ? (metres * 1000f).ToString("0") : "-";

	/// <summary>Logs where EFT's first-person camera anchor hangs, up to the player (once a ride).</summary>
	private void LogCameraAnchor(Transform cam)
	{
		try
		{
			var chain = new System.Text.StringBuilder(cam.name);
			Transform t = cam.parent;
			for (int i = 0; i < 12 && t != null; i++, t = t.parent)
			{
				chain.Append(" <- ").Append(t.name);
				if (t == _bones[(int)FultonBone.Pelvis])
				{
					break;
				}
			}

			bool onRibcage = cam.IsChildOf(_bones[(int)FultonBone.Ribcage]);
			CameraAnchorChain = $"{chain}{(onRibcage ? " (on the ribcage)" : string.Empty)}";
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton body on the line: EFT's camera anchor: {CameraAnchorChain}.");
		}
		catch (Exception ex)
		{
			CameraAnchorChain = $"unknown ({ex.Message})";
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
		_afterApply?.Invoke();
	}

	/// <summary>
	/// The camera for this frame: at the posed head's eyes (from EFT's own camera spot as the arms take the pose),
	/// turned from EFT's view onto the look the head and eyes can reach (EFT's shake and sway kept), the player's
	/// look held inside that range; or the lab's outside view.
	/// </summary>
	private void View(Quaternion look, float body, float arms)
	{
		Vector3 eye = ToU(_output.Eye);
		if (!_outside && _hasEftCamera && arms < 1f)
		{
			// As the arms take the pose at the brace, and hand it back as it fades, the view goes between EFT's own camera
			// spot and the eyes: no jump.
			eye = Vector3.Lerp(_eftCameraPosition, eye, Mathf.Clamp01(arms));
		}

		Quaternion rotation = look;
		if (_outside)
		{
			Vector3 chest = ToU(_output.WorldPosition[(int)FultonBone.Spine3]);
			Quaternion frame = ToU(_input.Body);
			Vector3 target = chest - frame * Vector3.up * 0.25f;
			eye = target + frame * Vector3.right * OutsideDistance + frame * Vector3.forward * 0.3f + Vector3.up * 0.2f;
			rotation = Quaternion.LookRotation(target - eye, Vector3.up);
			_viewPosition = eye;
			_viewRotation = rotation;
			_hasView = true;
			CameraFromEye = float.NaN;
			return;
		}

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

		eye += rotation * Vector3.forward * (FultonSettings.RideEyeForward?.Value ?? 0f);
		// From where the camera was put last frame; the first time, from where EFT has it (a place its own step found clear).
		Camera current = CameraManager.Instance != null ? CameraManager.Instance.Camera : null;
		Vector3 from = _hasPlaced ? _placedPosition : current != null ? current.transform.position : eye;
		_viewPosition = FultonRideCamera.Safe(from, rotation, eye);
		CameraFromEye = Vector3.Distance(_viewPosition, eye);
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
		_placedFrame = Time.frameCount;
		// The harness's parts against the final pose and camera of this frame (the pickup leaves it to the rig meanwhile).
		_harness?.KeepClearOf(_viewPosition);
	}

	/// <summary>Whether the rig put the camera in place this frame or the last (and so keeps the harness clear of it).</summary>
	public bool PlacedCameraRecently => IsRunning && _hasPlaced && Time.frameCount - _placedFrame <= 1;

	/// <summary>
	/// The suit-up's pose this frame (<see cref="FultonDonning"/>): EFT's skeleton read as for the ride, the standing
	/// body solved for the timeline's moment with each hand on what it holds of the harness where the hands have it
	/// (first the body without the arms, to put the harness on its Spine3 as it comes on, then twice with them and
	/// the head turned to what it looks at, as plan-export --don does), written, the harness placed, and in first
	/// person the body drawn and the view at the posed eyes, following the head with the suit-up camera on. A
	/// failure ends the suit-up with the harness on (the ride's pose is not affected).
	/// </summary>
	private void ApplyDonning()
	{
		try
		{
			FultonDonFrame frame = _donFrame;
			_motion.Sample(_donTime, _motionKit, frame);
			float weight = Mathf.Clamp01(frame.Weight);
			Transform spine3 = _bones[(int)FultonBone.Spine3];
			if (!(weight > 0f))
			{
				// Before the pose takes the body and once it has handed it back: EFT's own pose, rendering and camera
				// (the harness waits in the kit, or is on the body).
				if (_body.IsActive)
				{
					_body.Restore("not posed");
				}

				FultonRideCamera.Restore();
				_hasView = false;
				_hasPlaced = false;
				if (_harness != null && !frame.Packed && frame.Worn >= 1f)
				{
					_harness.OnBody(spine3, frame.Pose);
				}

				PlaceClip(frame, NVector3.Zero, NQuaternion.Identity);
				return;
			}

			_hasView = false;
			Transform cam = _player.CameraPosition;
			Transform head = _bones[(int)FultonBone.Head];
			Transform pelvis = _bones[(int)FultonBone.Pelvis];
			if (!_cameraAnchorLogged && cam != null)
			{
				_cameraAnchorLogged = true;
				LogCameraAnchor(cam);
			}

			Quaternion look = cam != null ? cam.rotation : head.rotation;
			_hasEftCamera = cam != null;
			_eftCameraPosition = _hasEftCamera ? cam.position : head.position;
			MeasureEye(cam, head);
			for (int i = 1; i < FultonSkeleton.Count; i++)
			{
				_animated[i] = ToN(_bones[i].localRotation);
			}

			_animated[(int)FultonBone.Pelvis] = ToN(pelvis.rotation);
			ReadRibcageTurn();
			FultonSkeleton.TakeOutRibcageTurn(_animated, _ribcageTurn);
			_eftRibcage = _bones[(int)FultonBone.Ribcage].rotation;
			for (int i = 1; i < FultonSkeleton.Count; i++)
			{
				_livePlaces[i] = ToN(_bones[i].localPosition);
			}

			UpperArmMovedLeft = FultonSkeleton.PlaceOff(FultonBone.LUpperarm, _livePlaces[(int)FultonBone.LUpperarm], _ribcageTurn);
			UpperArmMovedRight = FultonSkeleton.PlaceOff(FultonBone.RUpperarm, _livePlaces[(int)FultonBone.RUpperarm], _ribcageTurn);
			FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, weight, weight, weight, _places);

			// Standing on the spot in the suit-up's frame (facing the kit), the feet planted, the pelvis where the
			// timeline has it (from where EFT has it as the pose comes in and goes).
			_input.Standing = true;
			_input.PlantFeet = false;
			_input.Body = ToN(_donFacing);
			_input.PelvisTarget = ToN(Vector3.Lerp(pelvis.position, DonWorld(frame.Pelvis), weight));
			_input.PelvisTilt = frame.PelvisTilt;
			_input.FootLeft = ToN(DonWorld(frame.FootLeft));
			_input.FootRight = ToN(DonWorld(frame.FootRight));
			_input.KneePoleLeft = ToN(_donFacing * ToU(frame.KneeLeft));
			_input.KneePoleRight = ToN(_donFacing * ToU(frame.KneeRight));
			_input.Key = frame.Key;
			_input.KeyLeft = null;
			_input.KeyRight = null;
			_input.TorsoWeight = weight;
			_input.LegWeight = weight;
			_input.RingTarget = default;
			_input.RingInSpine3 = default;
			_input.GripLeft = default;
			_input.GripRight = default;
			_input.ThighLeft = default;
			_input.ShinLeft = default;
			_input.ThighRight = default;
			_input.ShinRight = default;
			_input.EyeInHead = default;
			_input.Chest = _chest;
			_input.Animated = _animated;
			_input.Places = _places;
			_input.FingerCurlLeft = frame.CurlLeft;
			_input.FingerCurlRight = frame.CurlRight;
			_input.ThumbWrapLeft = frame.ThumbLeft;
			_input.ThumbWrapRight = frame.ThumbRight;
			_input.ElbowPoleLeft = frame.ElbowLeft;
			_input.ElbowPoleRight = frame.ElbowRight;

			// First the body without the arms: where Spine3 is, so the harness can come onto it.
			NVector3 ahead = ToN(_donFacing * Vector3.forward);
			NVector3 mouse = ToN(look * Vector3.forward);
			_input.ArmWeight = 0f;
			_input.HoldLeft = default;
			_input.HoldRight = default;
			_input.HoldLeftWeight = 0f;
			_input.HoldRightWeight = 0f;
			_input.Look = ahead;
			FultonBodySolver.Solve(_input, _output);
			NVector3 eye = _output.Eye;
			DonHarnessAt(frame, out NVector3 at, out NQuaternion turn);
			// Round 23: what the hands' and eyes' targets need of the body, from this solve (as plan-export --motion has it).
			FultonMotionBody body = BodyInMotion();
			_input.ArmWeight = weight;
			_input.HoldLeftWeight = 1f;
			_input.HoldRightWeight = 1f;
			_input.HoldLeft = DonHand(frame, true, at, turn, body);
			_input.HoldRight = DonHand(frame, false, at, turn, body);
			for (int pass = 0; pass < 2; pass++)
			{
				_input.Look = DonLook(frame, at, turn, eye, ahead, mouse, body);
				FultonBodySolver.Solve(_input, _output);
				eye = _output.Eye;
				DonHarnessAt(frame, out at, out turn);
				_input.HoldLeft = DonHand(frame, true, at, turn, body);
				_input.HoldRight = DonHand(frame, false, at, turn, body);
			}

			FultonBodySolver.Solve(_input, _output);
			DonHarnessAt(frame, out at, out turn);
			Write(weight);
			if (_harness != null && !frame.Packed)
			{
				if (frame.Worn >= 1f)
				{
					_harness.OnBody(spine3, frame.Pose);
				}
				else
				{
					_harness.PlaceDonning(ToU(at), ToU(turn), frame.Pose, frame.Squash);
				}
			}

			PlaceClip(frame, at, turn);
			if (weight >= 0.999f && frame.Time >= _motion.GripsCountFrom)
			{
				// From the grab on (before it the hands reach for what they take as the body bends to it).
				_donWorstGrip = Mathf.Max(_donWorstGrip, Mathf.Max(_output.GripErrorLeft, _output.GripErrorRight));
			}

			string stage = _motion.Stage(frame.Time);
			if (!string.Equals(stage, _donStageLogged, StringComparison.Ordinal))
			{
				_donStageLogged = stage;
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton {_motion.Name}: {stage} at {frame.Time:0.00}s (body {weight:0.00}); the harness {frame.Pose}, {(frame.Worn >= 1f ? "on the body" : frame.Packed ? "in the kit" : $"in the hands ({frame.Worn:0.00} on)")}; " +
					$"hands {frame.HoldLeft}/{frame.HoldRight}, {_output.GripErrorLeft * 1000f:0}/{_output.GripErrorRight * 1000f:0} mm from them, " +
					$"elbows {_output.ElbowLeft:0}/{_output.ElbowRight:0}, wrists {_output.WristLeft:0}/{_output.WristRight:0} degrees; looking at {frame.Look}" +
					$"{(_output.LookLimited ? " (as far as the neck goes)" : string.Empty)}.");
			}

			_appliedFrame = Time.frameCount;
			bool firstPerson = _player.PointOfView == EPointOfView.FirstPerson;
			bool drawn = FultonSettings.FirstPersonBody?.Value ?? true;
			if (firstPerson && drawn && (!_hasEftCamera || weight >= DrawBodyFrom))
			{
				_body.Apply(false);
			}
			else
			{
				_body.Restore(!firstPerson ? "not first person" : !drawn ? "setting off" : "the view is still near EFT's camera spot");
			}

			if (firstPerson)
			{
				DonView(look, weight, frame.LookWeight);
				PlaceCamera();
			}
			else
			{
				_hasPlaced = false;
				FultonRideCamera.Restore();
			}

			_afterApply?.Invoke();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton {_motion.Name} stopped: {ex.Message}");
			EndDonning("it failed");
		}
	}

	/// <summary>A point of the suit-up's frame (the spot, facing the kit) in the world.</summary>
	private Vector3 DonWorld(NVector3 local) => _donSpot + _donFacing * ToU(local);

	/// <summary>
	/// The harness's frame this frame (world), as the motion has it: where the hands have it, on its way onto Spine3 as it is
	/// worn (FultonHarnessProp.Attach); on Spine3 all along (the clip-in); or packed in the kit (the launch pull).
	/// </summary>
	private void DonHarnessAt(FultonDonFrame frame, out NVector3 position, out NQuaternion rotation)
	{
		NVector3 spine = _output.WorldPosition[(int)FultonBone.Spine3];
		NQuaternion worn = NQuaternion.Normalize(_output.WorldRotation[(int)FultonBone.Spine3] *
		                                         NQuaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3)));
		switch (_motion.Harness)
		{
			case FultonMotionHarness.Worn:
				position = spine;
				rotation = worn;
				return;
			case FultonMotionHarness.Packed:
				FultonDonning.PackedPlacement(_donParts.Fit, out NVector3 inKit, out NQuaternion turnInKit);
				position = ToN(DonWorld(_motionKit.Point(inKit)));
				rotation = NQuaternion.Normalize(ToN(_donFacing) * _motionKit.Rotation(turnInKit));
				return;
		}

		FultonDonning.HeldPlacement(frame, _donParts.Fit, out NVector3 heldAt, out NQuaternion heldTurn);
		NVector3 held = ToN(DonWorld(heldAt));
		NQuaternion heldWorld = NQuaternion.Normalize(ToN(_donFacing) * heldTurn);
		float on = Mathf.Clamp01(frame.Worn);
		position = NVector3.Lerp(held, spine, on);
		rotation = NQuaternion.Normalize(NQuaternion.Slerp(heldWorld, worn, on));
	}

	/// <summary>A point and a turn of the world in the motion's frame (the spot, facing the kit).</summary>
	private NVector3 InMotion(NVector3 world) => ToN(Quaternion.Inverse(_donFacing) * (ToU(world) - _donSpot));

	private NQuaternion InMotion(NQuaternion world) => NQuaternion.Normalize(ToN(Quaternion.Inverse(_donFacing)) * world);

	/// <summary>The shoulders, hips and knees as solved, in the motion's frame (FultonMotionBody).</summary>
	private FultonMotionBody BodyInMotion()
	{
		NVector3[] w = _output.WorldPosition;
		return new FultonMotionBody(InMotion(w[(int)FultonBone.LUpperarm]), InMotion(w[(int)FultonBone.RUpperarm]), InMotion(w[(int)FultonBone.LThigh1]),
			InMotion(w[(int)FultonBone.RThigh1]), InMotion(w[(int)FultonBone.LCalf]), InMotion(w[(int)FultonBone.RCalf]));
	}

	/// <summary>Where a hand is this frame on what it holds (or on its way to it), with the harness at <paramref name="at"/> (world).</summary>
	private FultonGrip DonHand(FultonDonFrame frame, bool left, NVector3 at, NQuaternion turn, in FultonMotionBody body)
	{
		FultonGrip grip = _motion.HandAt(frame, left, _donParts, InMotion(at), InMotion(turn), body, _motionKit);
		return new FultonGrip(ToN(DonWorld(grip.Position)), NQuaternion.Normalize(ToN(_donFacing) * grip.Rotation));
	}

	/// <summary>What the head looks at this frame (world), from the player's own look as the motion's comes in and goes.</summary>
	private NVector3 DonLook(FultonDonFrame frame, NVector3 at, NQuaternion turn, NVector3 eye, NVector3 ahead, NVector3 mouse, in FultonMotionBody body)
	{
		NVector3 local = _motion.LookDirection(frame, _donParts, InMotion(at), InMotion(turn), InMotion(eye), NVector3.UnitZ, body, _motionKit);
		NVector3 target = ToN(_donFacing * ToU(local));
		NVector3 blended = NVector3.Lerp(mouse, target, Mathf.Clamp01(frame.LookWeight));
		return blended.LengthSquared() > 1e-8f ? NVector3.Normalize(blended) : target.LengthSquared() > 1e-8f ? target : ahead;
	}

	/// <summary>
	/// Round 23: the harness's carabiner where the motion has it (the clip-in): hidden on the harness while it is still on the
	/// can, in the hand on its way to the ring and tugged in it, then let go in the ring; left alone otherwise.
	/// </summary>
	private void PlaceClip(FultonDonFrame frame, NVector3 at, NQuaternion turn)
	{
		if (_harness == null || !_harness.HasClip)
		{
			return;
		}

		switch (_motion.ClipAt(frame.Time, _donParts, InMotion(at), InMotion(turn), _motionKit, out NVector3 position, out NQuaternion rotation))
		{
			case FultonClipPlace.OnKit:
				_harness.ShowClip(false);
				break;
			case FultonClipPlace.Carried when frame.Weight > 0f:
				_harness.ShowClip(true);
				_harness.PlaceClip(DonWorld(position), _donFacing * ToU(rotation));
				break;
			case FultonClipPlace.Carried:
			case FultonClipPlace.Seated:
				_harness.ShowClip(true);
				_harness.SeatClip();
				break;
		}
	}

	/// <summary>
	/// The camera for a suit-up frame: at the posed eyes (from EFT's own camera spot as the pose comes in and
	/// goes); with the suit-up camera on, turned with the head to what it looks at (the mouse picks up from
	/// there), else the player's own look.
	/// </summary>
	private void DonView(Quaternion look, float weight, float lookWeight)
	{
		Vector3 eye = ToU(_output.Eye);
		if (_hasEftCamera && weight < 1f)
		{
			eye = Vector3.Lerp(_eftCameraPosition, eye, weight);
		}

		Quaternion rotation = look;
		Vector3 reachable = ToU(_output.Look);
		if ((FultonSettings.SuitUpCamera?.Value ?? true) && lookWeight > 0f && reachable.sqrMagnitude > 1e-6f)
		{
			rotation = Quaternion.FromToRotation(look * Vector3.forward, reachable) * look;
			Vector3 d = reachable.normalized;
			_player.Rotation = new Vector2(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg);
		}

		eye += rotation * Vector3.forward * (FultonSettings.RideEyeForward?.Value ?? 0f);
		Camera current = CameraManager.Instance != null ? CameraManager.Instance.Camera : null;
		Vector3 from = _hasPlaced ? _placedPosition : current != null ? current.transform.position : eye;
		_viewPosition = FultonRideCamera.Safe(from, rotation, eye);
		CameraFromEye = Vector3.Distance(_viewPosition, eye);
		_viewRotation = rotation;
		_hasView = true;
	}

	private NVector3 Direction(FultonDanglePose pose, FultonDangleJoint from, FultonDangleJoint to)
	{
		if (!_bodyRunning)
		{
			return default;
		}

		Vector3 d = _site.ToWorldDirection(pose[to] - pose[from]);
		return new NVector3(d.x, d.y, d.z);
	}

	/// <summary>
	/// From the eye to the feet as the plan has the body at the time last set (for the snatch camera):
	/// the plan's own geometry, so it does not matter what EFT's animation or this frame's carry have
	/// done to the skeleton yet when it is asked (in the pickup's update, before the pose).
	/// </summary>
	public bool TryGetFeetFromEye(out Vector3 direction)
	{
		direction = Vector3.zero;
		if (!_bodyRunning || _failed)
		{
			return false;
		}

		_feetJoints ??= new NVector3[_plan.Samples[0].Joints.Length];
		FultonDanglePose pose = _plan.Sample(_time, _feetJoints);
		NVector3 feet = (pose[FultonDangleJoint.AnkleLeft] + pose[FultonDangleJoint.AnkleRight]) * 0.5f;
		direction = _site.ToWorldDirection(feet - pose[FultonDangleJoint.Eye]);
		return direction.sqrMagnitude > 1e-6f;
	}

	private static NVector3 ToN(Vector3 v) => new(v.x, v.y, v.z);

	private static NQuaternion ToN(Quaternion q) => new(q.x, q.y, q.z, q.w);

	private static Vector3 ToU(NVector3 v) => new(v.X, v.Y, v.Z);

	private static Quaternion ToU(NQuaternion q) => new(q.X, q.Y, q.Z, q.W);
}
