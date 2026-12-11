using System;
using System.Collections.Generic;
using EFT;
using RootMotion.FinalIK;
using UnityEngine;
using WQ = SamSWAT.FireSupport.ArysReloaded.Unity.UplinkWristMath.Q;
using WV3 = SamSWAT.FireSupport.ArysReloaded.Unity.UplinkWristMath.V3;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The settings of the game's arm solvers that the wrist raise changes for one solve; they go back after it.</summary>
internal struct UplinkWristSolveState
{
	public bool LeftChanged;
	public IKSolverLimb.BendModifier LeftModifier;
	public Vector3 LeftBendNormal;
	public float LeftPositionWeight;
	public float LeftRotationWeight;
	public bool RightChanged;
	public float RightPositionWeight;
	public float RightRotationWeight;
}

/// <summary>
/// The TSC Wrist Uplink, step 2c. While it is in your hands for a normal Uplink session, your left wrist comes
/// up in front of your eyes with the arm tablet's glass toward you: the game's left arm solver gets a new target, and
/// after the solve the forearm turns about its length so that the glass faces you. Your right hand goes down out of
/// view. While the wrist is up, UplinkArmTabletController puts the TSC screen on the arm tablet's glass.
/// If anything fails, the raise stops for the session and the Uplink stays in your hands as the tablet.
/// </summary>
internal static class UplinkWristRaise
{
	private const string Twist1Name = "Base HumanLForearm2";
	private const string Twist2Name = "Base HumanLForearm3";
	private const string PalmName = "Base HumanLPalm";

	private static float s_raise;
	private static float s_weight;
	private static float s_sprint;
	private static float s_turnWeight;
	private static int s_raiseFrame = -1;
	private static int s_upFrame = -1;
	private static float s_share = 1f;
	private static bool s_holding;
	private static Quaternion s_wantForearm = Quaternion.identity;
	private static bool s_stopped;
	private static bool s_upNoted;
	private static readonly HashSet<string> s_noted = new(StringComparer.Ordinal);

	/// <summary>True while your wrist is up (in this frame or the frame before).</summary>
	internal static bool Up => s_weight > 0f && Time.frameCount - s_upFrame <= 2;

	/// <summary>0 when the wrist is down, 1 when it is fully up.</summary>
	internal static float Weight => Up ? s_weight : 0f;

	/// <summary>The TSC Wrist Uplink in your hands for a normal Uplink session, and the arm tablet on your arm.</summary>
	internal static bool Wanted(Player player)
	{
		return !s_stopped &&
		       player != null &&
		       player.IsYourPlayer &&
		       player.HandsController is UavDeviceController controller &&
		       UavDeviceConstants.IsWristUplink(controller.Item) &&
		       controller.LaunchMode == UavPhoneLaunchMode.ManualAuthorization &&
		       UplinkArmTabletController.Current != null &&
		       UplinkArmTabletController.CurrentPlacement != null;
	}

	internal static void BeforeSolve(Player player, LimbIK[] limbs, ref UplinkWristSolveState state)
	{
		s_holding = false;
		if (player == null || !player.IsYourPlayer || limbs == null || limbs.Length < 2)
		{
			return;
		}

		try
		{
			if (!Wanted(player))
			{
				s_raise = 0f;
				s_weight = 0f;
				s_sprint = 0f;
				s_share = 1f;
				return;
			}

			if (s_raiseFrame != Time.frameCount)
			{
				s_raiseFrame = Time.frameCount;
				s_raise = Mathf.Min(1f, s_raise + Time.deltaTime / UplinkWristMath.RaiseSeconds);
				// While you sprint, the wrist goes down by your side; it comes back up when you stop.
				bool sprinting = player.MovementContext != null && player.IsSprintEnabled;
				s_sprint = Mathf.MoveTowards(s_sprint, sprinting ? 1f : 0f, Time.deltaTime / UplinkWristMath.SprintLowerSeconds);
			}

			float weight = UplinkWristMath.Weight(s_raise);
			IKSolverLimb left = limbs[0] != null ? limbs[0].solver : null;
			IKSolverLimb right = limbs[1] != null ? limbs[1].solver : null;
			Transform view = player.CameraPosition;
			Transform upper = left?.bone1?.transform;
			Transform fore = left?.bone2?.transform;
			Transform palm = left?.bone3?.transform;
			if (weight <= 0f || view == null || upper == null || fore == null || palm == null)
			{
				if (weight > 0f)
				{
					NoteOnce("the left arm's solver or your view has no bones; the Uplink stays in your hands");
				}

				return;
			}

			Transform tablet = UplinkArmTabletController.Current;
			if (tablet.parent != fore)
			{
				NoteOnce($"the left arm's solver moves the bone '{fore.name}', not the arm tablet's bone '{tablet.parent?.name}'; the Uplink stays in your hands");
				return;
			}

			UplinkArmPlacement placement = UplinkArmTabletController.CurrentPlacement;
			Vector3 eye = view.position;
			Quaternion look = view.rotation;
			Quaternion toView = Quaternion.Inverse(look);
			Vector3 shoulder = toView * (upper.position - eye);
			float upperArm = Vector3.Distance(upper.position, fore.position);
			float forearm = Vector3.Distance(fore.position, palm.position);
			var glassLocal = new Vector3(placement.PositionX, placement.PositionY, placement.PositionZ);
			Vector3 glassInForearm = Quaternion.Inverse(fore.rotation) * (fore.TransformPoint(glassLocal) - fore.position);
			var turn = new WQ(placement.TurnX, placement.TurnY, placement.TurnZ, placement.TurnW);
			WV3 wanted = UplinkWristMath.GlassInView;

			// The glass slides a little along its eye ray where the arm reaches it best; the slide is smoothed.
			float best = UplinkWristMath.BestShare(ToW(shoulder), upperArm, forearm, ToW(glassInForearm), turn, wanted);
			s_share = Time.frameCount - s_upFrame <= 2
				? Mathf.Lerp(s_share, best, 1f - Mathf.Exp(-12f * Time.deltaTime))
				: best;
			UplinkWristMath.Hold hold = UplinkWristMath.Solve(
				ToW(shoulder), upperArm, forearm, ToW(glassInForearm), UplinkWristMath.ForearmInView(wanted, turn), wanted * s_share);

			Vector3 elbow = eye + look * ToU(hold.Elbow);
			Vector3 hand = eye + look * ToU(hold.Hand);
			Quaternion forearmTurn = look * ToU(hold.Forearm);
			Quaternion palmTurn = forearmTurn * UplinkArmTabletController.CurrentRest.Hand;

			// From where the game's own solve would put the hand, toward the raised wrist.
			Vector3 nowPosition = Vector3.Lerp(palm.position, left.IKPosition, Mathf.Clamp01(left.IKPositionWeight));
			Quaternion nowRotation = Quaternion.Slerp(palm.rotation, left.IKRotation, Mathf.Clamp01(left.IKRotationWeight));
			Vector3 nowBend = SafeNormalized(left.GetModifiedBendNormal(), left.bendNormal);
			nowBend = Vector3.Slerp(
				SafeNormalized(Vector3.Cross(fore.position - upper.position, palm.position - upper.position), nowBend),
				nowBend,
				Mathf.Clamp01(left.IKPositionWeight));
			Vector3 wantBend = SafeNormalized(Vector3.Cross(elbow - upper.position, hand - upper.position), nowBend);

			// Sprinting: the hand goes toward your side, with the game's own turn and bend.
			float down = UplinkWristMath.Weight(s_sprint);
			if (down > 0f)
			{
				hand = Vector3.Lerp(hand, eye + look * ToU(UplinkWristMath.LeftHandAway), down);
				palmTurn = Quaternion.Slerp(palmTurn, nowRotation, down);
				wantBend = Vector3.Slerp(wantBend, nowBend, down);
			}

			if (!state.LeftChanged)
			{
				state.LeftChanged = true;
				state.LeftModifier = left.bendModifier;
				state.LeftBendNormal = left.bendNormal;
				state.LeftPositionWeight = left.IKPositionWeight;
				state.LeftRotationWeight = left.IKRotationWeight;
			}

			left.IKPositionWeight = 1f;
			left.IKRotationWeight = 1f;
			left.SetIKPosition(Vector3.Lerp(nowPosition, hand, weight));
			left.SetIKRotation(Quaternion.Slerp(nowRotation, palmTurn, weight));
			left.bendModifier = IKSolverLimb.BendModifier.Custom;
			left.bendNormal = Vector3.Slerp(nowBend, wantBend, weight);

			Transform rightPalm = right?.bone3?.transform;
			if (rightPalm != null)
			{
				if (!state.RightChanged)
				{
					state.RightChanged = true;
					state.RightPositionWeight = right.IKPositionWeight;
					state.RightRotationWeight = right.IKRotationWeight;
				}

				Vector3 rightNow = Vector3.Lerp(rightPalm.position, right.IKPosition, Mathf.Clamp01(right.IKPositionWeight));
				right.IKPositionWeight = 1f;
				right.SetIKPosition(Vector3.Lerp(rightNow, eye + look * ToU(UplinkWristMath.RightHandAway), weight));
				right.IKRotationWeight = Mathf.Clamp01(state.RightRotationWeight) * (1f - weight);
			}

			s_weight = weight;
			s_turnWeight = weight * (1f - down);
			s_wantForearm = forearmTurn;
			s_holding = true;
			s_upFrame = Time.frameCount;
			if (!s_upNoted && weight >= 0.999f)
			{
				s_upNoted = true;
				FireSupportPlugin.LogSource.LogInfo(
					$"TSC wrist up: left shoulder ({shoulder.x:F3}, {shoulder.y:F3}, {shoulder.z:F3}) m from the eye (right, up, ahead), " +
					$"upper arm {upperArm:F3} m, forearm {forearm:F3} m, glass {hold.Glass.Length * 100f:F0} cm from the eye, " +
					$"forearm swung {hold.SwingDegrees:F1} degrees, {(hold.Reached ? "in reach" : "NOT in reach: the glass moved")}.");
			}
		}
		catch (Exception ex)
		{
			Stop(ex);
		}
	}

	internal static void AfterSolve(Player player, LimbIK[] limbs, UplinkWristSolveState state)
	{
		if (player == null || !player.IsYourPlayer || limbs == null || limbs.Length < 2)
		{
			return;
		}

		try
		{
			if (s_holding && limbs[0] != null)
			{
				RollAndStraighten(limbs[0].solver.bone2.transform);
			}
		}
		catch (Exception ex)
		{
			Stop(ex);
		}
		finally
		{
			s_holding = false;
			PutBack(limbs, state);
		}
	}

	/// <summary>
	/// The forearm turns about its length until the glass faces you; the twist bones and the palm go back to the arm's
	/// own rest turn, so that the skin under the straps is as the straps were fitted and the hand is straight.
	/// </summary>
	private static void RollAndStraighten(Transform fore)
	{
		if (fore == null)
		{
			return;
		}

		float roll = UplinkWristMath.RollDegrees(ToW(fore.rotation), ToW(s_wantForearm)) * s_turnWeight;
		if (Mathf.Abs(roll) >= 0.01f)
		{
			fore.rotation = Quaternion.AngleAxis(roll, fore.TransformDirection(Vector3.left)) * fore.rotation;
		}

		UplinkArmTabletController.RestPose rest = UplinkArmTabletController.CurrentRest;
		Transform twist1 = fore.Find(Twist1Name);
		Transform twist2 = twist1 != null ? twist1.Find(Twist2Name) : null;
		Transform palm = twist2 != null ? twist2.Find(PalmName) : null;
		if (!rest.Valid || palm == null)
		{
			return;
		}

		twist1.localRotation = Quaternion.Slerp(twist1.localRotation, rest.Twist1, s_turnWeight);
		twist2.localRotation = Quaternion.Slerp(twist2.localRotation, rest.Twist2, s_turnWeight);
		palm.localRotation = Quaternion.Slerp(palm.localRotation, rest.Palm, s_turnWeight);
	}

	private static void PutBack(LimbIK[] limbs, UplinkWristSolveState state)
	{
		if (state.LeftChanged && limbs[0] != null)
		{
			IKSolverLimb left = limbs[0].solver;
			left.bendModifier = state.LeftModifier;
			left.bendNormal = state.LeftBendNormal;
			left.IKPositionWeight = state.LeftPositionWeight;
			left.IKRotationWeight = state.LeftRotationWeight;
		}

		if (state.RightChanged && limbs[1] != null)
		{
			IKSolverLimb right = limbs[1].solver;
			right.IKPositionWeight = state.RightPositionWeight;
			right.IKRotationWeight = state.RightRotationWeight;
		}
	}

	private static Vector3 SafeNormalized(Vector3 value, Vector3 fallback)
	{
		float length = value.magnitude;
		return length > 1e-6f ? value / length : fallback;
	}

	private static WV3 ToW(Vector3 v) => new(v.x, v.y, v.z);

	private static WQ ToW(Quaternion q) => new(q.x, q.y, q.z, q.w);

	internal static Vector3 ToU(WV3 v) => new(v.X, v.Y, v.Z);

	internal static Quaternion ToU(WQ q) => new(q.X, q.Y, q.Z, q.W);

	private static void NoteOnce(string text)
	{
		if (s_noted.Add(text))
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC wrist raise: {text}.");
		}
	}

	private static void Stop(Exception ex)
	{
		if (s_stopped)
		{
			return;
		}

		s_stopped = true;
		s_weight = 0f;
		s_holding = false;
		FireSupportPlugin.LogSource.LogError($"TSC wrist raise stopped for this session after an error; the Uplink stays in your hands as the tablet. {ex}");
	}
}
