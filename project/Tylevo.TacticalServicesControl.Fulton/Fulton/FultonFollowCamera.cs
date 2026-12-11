using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.Communications;
using System;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Development only: a third-person camera that follows your player in a raid (with the development
/// trigger enabled; Ctrl+F5 turns it on and off). On, your player is drawn as EFT draws everyone else:
/// EFT's own third-person point of view, set the way EFT's developer toggle and free-camera mods set it
/// (Player.PointOfView), so the whole body, the head, all the gear and the weapon in the body's hands are
/// drawn and the first-person arms are not. The camera sits behind your chest along your look and a little
/// above, looking at it (<see cref="FultonFollowView"/>): move the mouse to go round. It is placed every
/// frame after EFT's own camera (which keeps following the head underneath), from where the player is
/// that frame, so it keeps up at any speed: onto the line, through the snatch, the tow and the winch. The
/// body on the line is posed as in first person; the ride's first-person camera work (the eye, the clip-in
/// and snatch views, the first-person body) stands aside, as it does for any third-person view. The camera
/// stops short of walls and the ground. Pressing the key again, dying, turning the development trigger off
/// or the Uplink coming out hands the view back: EFT's first person, exactly as EFT sets it. Another camera
/// taking the view (a free-camera mod) or the raid ending just lets go.
/// </summary>
[DefaultExecutionOrder(32000)]
internal sealed class FultonFollowCamera : MonoBehaviour
{
	private static Player s_player;
	private static float s_hold = float.NaN;
	private static int s_computedFrame = -1;
	private static bool s_hasView;
	private static Vector3 s_position;
	private static Quaternion s_rotation;

	/// <summary>Whether the follow camera has the view now.</summary>
	public static bool IsOn => s_player != null;

	private void Update()
	{
		try
		{
			if (!FultonSettings.IsInitialized)
			{
				return;
			}

			bool enabled = FultonSettings.DeveloperTriggerEnabled.Value;
			if (s_player != null)
			{
				string reason = WhyStop(enabled, out bool handBack);
				if (reason != null)
				{
					TurnOff(reason, handBack);
					return;
				}
			}

			if (!enabled || !FultonHotkey.Pressed(FultonSettings.FollowCameraKey))
			{
				return;
			}

			if (s_player != null)
			{
				TurnOff("key pressed", handBack: true);
			}
			else
			{
				TurnOn();
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogError($"TSC Fulton follow camera failed: {ex}");
		}
	}

	/// <summary>Last of the frame's late updates (the execution order): the view, over anything that moved the camera since.</summary>
	private void LateUpdate() => Place(null);

	/// <summary>
	/// Right after EFT's camera has followed the head for the frame (the camera patch): the follow camera's
	/// view, if it has this player's. Placed here too, so nothing that runs between the two sees the camera at the head.
	/// </summary>
	public static void AfterEftCamera(PlayerCameraController controller)
	{
		if (s_player == null || controller == null || !ReferenceEquals(controller.Player, s_player))
		{
			return;
		}

		Place(controller.Camera);
	}

	/// <summary>Raid teardown: lets go without touching a player the raid is taking away.</summary>
	public static void StopForTeardown(string reason)
	{
		if (ReferenceEquals(s_player, null))
		{
			return;
		}

		s_player = null;
		s_hasView = false;
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton follow camera off ({reason}).");
	}

	/// <summary>Why the follow camera has to stop now, or null; <paramref name="handBack"/>: whether first person is set back.</summary>
	private static string WhyStop(bool enabled, out bool handBack)
	{
		handBack = true;
		Player player = s_player;
		if (player == null)
		{
			handBack = false;
			return "the player is gone";
		}

		GameWorld world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
		if (world == null || !ReferenceEquals(world.MainPlayer, player))
		{
			handBack = false;
			return "the raid ended";
		}

		if (player.PointOfView != EPointOfView.ThirdPerson)
		{
			// Someone else set the view (a free-camera mod): theirs to hand back.
			handBack = false;
			return $"another camera took the view ({player.PointOfView})";
		}

		if (!enabled)
		{
			return "development trigger turned off";
		}

		if (player.HealthController == null || !player.HealthController.IsAlive)
		{
			// EFT's own first-person death view, not the camera inside a drawn head.
			return "the player died";
		}

		if (UavPhoneHotkeyController.IsAnyPhonePresentationActive || UavDeviceActivationController.IsActive)
		{
			// The Uplink is used in first person.
			return "the Uplink came out";
		}

		return null;
	}

	private static void TurnOn()
	{
		string restriction = FultonAvailability.RestrictionReason;
		if (!string.IsNullOrEmpty(restriction))
		{
			Refuse(restriction);
			return;
		}

		GameWorld world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
		Player player = world != null ? world.MainPlayer : null;
		// As the pose lab: wherever the game world has a living player of your own, the hideout (and a test range built on it) included.
		if (player == null || !player.IsYourPlayer || player.HealthController == null || !player.HealthController.IsAlive)
		{
			Refuse("No living player of yours here.");
			return;
		}

		if (UavPhoneHotkeyController.IsAnyPhonePresentationActive || UavDeviceActivationController.IsActive)
		{
			Refuse("Put the Uplink away first.");
			return;
		}

		if (player.PointOfView != EPointOfView.FirstPerson)
		{
			Refuse($"Another camera has the view ({player.PointOfView}): turn it off first.");
			return;
		}

		try
		{
			player.PointOfView = EPointOfView.ThirdPerson;
		}
		catch (Exception ex)
		{
			// Never left half switched: first person set again in full.
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton follow camera: EFT's third-person view could not be set ({ex.Message}).");
			try
			{
				player.PointOfView = EPointOfView.FirstPerson;
			}
			catch (Exception)
			{
			}

			Refuse("EFT's third-person view could not be set (see the log).");
			return;
		}

		s_player = player;
		s_hold = float.NaN;
		s_computedFrame = -1;
		s_hasView = false;
		string key = FultonSettings.FollowCameraKey.Value.ToString();
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton follow camera on: {FultonSettings.FollowCameraDistance.Value:0.0} m behind your chest and " +
			$"{FultonSettings.FollowCameraHeight.Value:0.0} m up, turning with your look; EFT's third-person view of your player. {key} again for first person.");
		Notify($"[DEV] Follow camera on: move the mouse to go round. {key} again for first person.");
	}

	private static void TurnOff(string reason, bool handBack)
	{
		Player player = s_player;
		s_player = null;
		s_hasView = false;
		string back = string.Empty;
		if (handBack && player != null)
		{
			try
			{
				if (player.PointOfView == EPointOfView.ThirdPerson)
				{
					player.PointOfView = EPointOfView.FirstPerson;
					back = ": first person back";
				}
			}
			catch (Exception ex)
			{
				back = $": first person could not be set back ({ex.Message})";
			}
		}

		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton follow camera off ({reason}){back}.");
	}

	/// <summary>Puts <paramref name="camera"/> (the main camera when null) at this frame's view, worked out once a frame.</summary>
	private static void Place(Camera camera)
	{
		if (s_player == null)
		{
			return;
		}

		try
		{
			if (camera == null)
			{
				camera = CameraManager.Instance != null ? CameraManager.Instance.Camera : null;
			}

			if (camera == null)
			{
				return;
			}

			if (s_computedFrame != Time.frameCount)
			{
				s_computedFrame = Time.frameCount;
				Compute();
			}

			if (s_hasView)
			{
				camera.transform.SetPositionAndRotation(s_position, s_rotation);
			}
		}
		catch (Exception ex)
		{
			// Cosmetic: the view goes back to the player rather than staying stuck.
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton follow camera stopped: {ex.Message}");
			TurnOff("failed", handBack: true);
		}
	}

	/// <summary>Behind the chest along the look, as far out as is clear (a sphere cast out from the chest), looking at the chest.</summary>
	private static void Compute()
	{
		Vector3 pivot = s_player.Position + Vector3.up * FultonFollowView.PivotHeight;
		Vector2 look = s_player.Rotation;
		NVector3 direction = FultonFollowView.Direction(look.x, look.y);
		NVector3 wanted = FultonFollowView.Wanted(ToN(pivot), direction, FultonSettings.FollowCameraDistance.Value, FultonSettings.FollowCameraHeight.Value);
		Vector3 way = ToU(wanted) - pivot;
		float full = way.magnitude;
		if (!(full > 1e-3f))
		{
			s_hasView = false;
			return;
		}

		Vector3 unit = way / full;
		float clear = full;
		if (Physics.SphereCast(pivot, FultonFollowView.Clearance, unit, out RaycastHit hit, full, FultonSiteValidator.ObstacleMask,
			    QueryTriggerInteraction.Ignore))
		{
			clear = hit.distance;
		}

		s_hold = FultonFollowView.Hold(s_hold, clear, full, Time.deltaTime);
		s_position = pivot + unit * s_hold;
		Vector3 at = pivot - s_position;
		s_rotation = at.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(at, Vector3.up) : Quaternion.LookRotation(ToU(direction), Vector3.up);
		s_hasView = true;
	}

	private static void Refuse(string reason)
	{
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton follow camera not turned on: {reason}");
		try
		{
			NotificationManager.DisplayWarningNotification($"[DEV] Follow camera: {reason}", ENotificationDurationType.Default);
		}
		catch (Exception)
		{
		}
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

	private static NVector3 ToN(Vector3 v) => new(v.x, v.y, v.z);

	private static Vector3 ToU(NVector3 v) => new(v.X, v.Y, v.Z);
}
