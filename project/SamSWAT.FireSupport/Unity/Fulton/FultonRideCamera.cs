using EFT.CameraControl;
using HarmonyLib;
using System;
using System.Reflection;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The first-person camera on the line. EFT moves its camera from where it was toward the head's
/// camera anchor and stops it short of anything solid (FirstPersonCameraState.CalculateSafePosition,
/// with the anchor's ColliderExtrusion). The body on the line puts the camera at the posed head's eye
/// after that, so the same step is taken again toward that eye, from where the camera was placed
/// the frame before: the camera cannot pass into a wall or the ground on the way (as EFT's own, it is
/// not checked when it moves more than a metre in a frame). Two development settings try out a
/// larger near-clip plane and an eye moved forward; neither is on by default, and the near plane is
/// put back when the ride ends.
/// </summary>
internal static class FultonRideCamera
{
	private static readonly FieldInfo StateField = AccessTools.Field(typeof(PlayerCameraController), "_currentCameraState");
	private static PlayerCameraController s_controller;
	private static Camera s_nearCamera;
	private static float s_savedNear;
	private static bool s_warned;

	/// <summary>The controller of the camera on the carried player (seen by the camera patch).</summary>
	public static void Remember(PlayerCameraController controller) => s_controller = controller;

	/// <summary>Where the camera can go from <paramref name="from"/> toward <paramref name="to"/>, by EFT's own first-person collision step.</summary>
	public static Vector3 Safe(Vector3 from, Quaternion rotation, Vector3 to)
	{
		try
		{
			if (s_controller != null && StateField?.GetValue(s_controller) is FirstPersonCameraState state)
			{
				return state.CalculateSafePosition(from, rotation, to);
			}
		}
		catch (Exception ex)
		{
			if (!s_warned)
			{
				s_warned = true;
				FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton camera: EFT's collision step unavailable, the eye is placed as it is ({ex.Message}).");
			}
		}

		return to;
	}

	/// <summary>Puts <paramref name="camera"/> at the view, with the near plane the development setting asks for.</summary>
	public static void Place(Camera camera, Vector3 position, Quaternion rotation)
	{
		camera.transform.SetPositionAndRotation(position, rotation);
		float near = FultonRideSettings.RideNearClip?.Value ?? 0f;
		if (near > 0f)
		{
			if (s_nearCamera == null)
			{
				s_nearCamera = camera;
				s_savedNear = camera.nearClipPlane;
				FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton camera: near clip {s_savedNear:0.000} m -> {near:0.000} m for the ride (development setting).");
			}

			camera.nearClipPlane = near;
		}
		else if (s_nearCamera != null)
		{
			Restore();
		}
	}

	/// <summary>The near plane EFT had, back (the ride ended or the setting was turned off).</summary>
	public static void Restore()
	{
		if (s_nearCamera == null)
		{
			return;
		}

		try
		{
			s_nearCamera.nearClipPlane = s_savedNear;
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton camera: near clip back to {s_savedNear:0.000} m.");
		}
		catch (Exception)
		{
			// The camera went with the raid.
		}

		s_nearCamera = null;
	}

	/// <summary>The camera's near plane and field of view now (the pose lab reports them).</summary>
	public static string Describe(Camera camera) =>
		camera == null ? "no camera" : $"near clip {camera.nearClipPlane:0.000} m, field of view {camera.fieldOfView:0.0} degrees";
}
