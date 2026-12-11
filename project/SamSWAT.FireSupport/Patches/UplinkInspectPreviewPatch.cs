using System.Reflection;
using EFT.InventoryLogic;
using EFT.UI.WeaponModding;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// The item's inspect window shows the EXO-7 tablet in place of the old phone: the hand-held TSC Uplink when the
/// setting "Uplink model" is Tablet, and the TSC Wrist Uplink with its straps.
/// </summary>
internal sealed class UplinkInspectPreviewPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return typeof(WeaponPreview).GetMethod(nameof(WeaponPreview.PositionGameObject), BindingFlags.Public | BindingFlags.Instance);
	}

	[PatchPrefix]
	private static void Prefix(GameObject itemGameObject, Item ____currentItem)
	{
		if (____currentItem is UavDeviceItem)
		{
			UplinkInspectTablet.Apply(itemGameObject, UavDeviceConstants.IsWristUplink(____currentItem));
		}
	}
}
