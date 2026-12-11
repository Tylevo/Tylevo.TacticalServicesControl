using EFT;
using EFT.CameraControl;
using HarmonyLib;
using JetBrains.Annotations;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;
using System;
using System.Reflection;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// The hoist rider's harnessed pose (HoistBodyRig) is posed right after EFT has animated and posed
/// the carried player for the frame (its late update: animation, IK, look). Taken from the Fulton
/// ride's pose patch.
/// </summary>
[UsedImplicitly]
internal sealed class HoistBodyPosePatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(Player), nameof(Player.LateUpdate));
	}

	[PatchPostfix]
	private static void Postfix(Player __instance)
	{
		if (HoistBodyRig.Current == null)
		{
			return;
		}

		try
		{
			HoistBodyRig.ApplyFor(__instance);
		}
		catch (Exception)
		{
			// Cosmetic: EFT's own pose stands.
		}
	}
}

/// <summary>
/// ... and the first-person camera. EFT's camera does not wait for the player's late update, so the
/// view is placed by whichever of the two runs last: when the body was posed first this frame, here,
/// after EFT has moved the camera; otherwise by the rig itself once it has posed the body. Either way
/// the view is the posed head's eye, reached from where the camera was placed the frame before by
/// EFT's own collision step (FultonRideCamera, which this patch hands the camera controller to).
/// </summary>
[UsedImplicitly]
internal sealed class HoistBodyCameraPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(PlayerCameraController), nameof(PlayerCameraController.LateUpdate));
	}

	[PatchPostfix]
	private static void Postfix(PlayerCameraController __instance)
	{
		HoistBodyRig rig = HoistBodyRig.Current;
		if (rig == null)
		{
			return;
		}

		try
		{
			Player player = __instance.Player;
			if (player == null || !ReferenceEquals(player, rig.Player))
			{
				return;
			}

			FultonRideCamera.Remember(__instance);
			if (player.PointOfView != EPointOfView.FirstPerson || !rig.TryGetView(out Vector3 position, out Quaternion rotation))
			{
				return;
			}

			Camera camera = __instance.Camera;
			if (camera != null)
			{
				FultonRideCamera.Place(camera, position, rotation);
			}
		}
		catch (Exception)
		{
			// Cosmetic: EFT's own camera stands.
		}
	}
}
