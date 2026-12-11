using System;
using System.Reflection;
using Diz.LanguageExtensions;
using EFT.InventoryLogic;
using HarmonyLib;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// Adds TSC's rule to the game's own check of a slot: only one TSC device in the special slots. The game uses this
/// check for drag and drop, quick moves and the drop highlights. A check that ignores restrictions (for example when a
/// profile loads) is not changed, so items that are already in place stay there.
/// </summary>
internal sealed class UavSpecialSlotRulePatch : ModulePatch
{
	private static bool s_failed;

	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(Slot), nameof(Slot.CheckConditions), new[] { typeof(Item), typeof(bool), typeof(bool) });
	}

	[PatchPostfix]
	private static void Postfix(Slot __instance, Item item, bool ignoreRestrictions, ref Option<bool> __result)
	{
		if (ignoreRestrictions || s_failed || __result.Failed)
		{
			return;
		}

		try
		{
			if (UavSpecialSlotRule.FindBlocker(__instance, item) != null)
			{
				__result = new OneTscDeviceInSpecialSlotsError();
			}
		}
		catch (Exception ex)
		{
			s_failed = true;
			FireSupportPlugin.LogSource.LogError($"TSC special slot rule stopped for this session (the game's own checks stay on): {ex}");
		}
	}
}
