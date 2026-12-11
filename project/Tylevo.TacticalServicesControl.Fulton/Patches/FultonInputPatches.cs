using EFT;
using EFT.InputSystem;
using HarmonyLib;
using JetBrains.Annotations;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;
using System.Reflection;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// Drops movement and lean axes for the player a Fulton pickup is carrying.
/// Look/rotation axes pass through unchanged so the camera stays usable.
/// Inactive (no allocation, one null check) outside a pickup.
/// </summary>
[UsedImplicitly]
public class FultonMoveAxesPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(MoveInputTranslator), nameof(MoveInputTranslator.TranslateAxes));
	}

	[PatchPrefix]
	private static void PatchPrefix(MoveInputTranslator __instance, ref float[] axes)
	{
		if (FultonPlayerControl.IsActive && FultonPlayerControl.OwnsTranslator(__instance._controller))
		{
			FultonPlayerControl.FilterAxes(axes);
		}
	}
}

/// <summary>
/// Ignores stance, weapon, interaction and inventory commands for the carried
/// player without touching EFT's shared ignored-command set.
/// </summary>
[UsedImplicitly]
public class FultonCommandPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(GamePlayerOwner), nameof(GamePlayerOwner.TranslateCommand));
	}

	[PatchPrefix]
	private static bool PatchPrefix(GamePlayerOwner __instance, ECommand command, ref InputNode.ETranslateResult __result)
	{
		if (!FultonPlayerControl.BlocksCommand(command) ||
		    !ReferenceEquals(__instance.Player, FultonPlayerControl.Owner))
		{
			return true;
		}

		__result = InputNode.ETranslateResult.Ignore;
		return false;
	}
}
