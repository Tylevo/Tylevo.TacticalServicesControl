using EFT;
using EFT.InputSystem;
using HarmonyLib;
using JetBrains.Annotations;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;
using System.Reflection;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// Drops the movement and lean axes for the player the hoist carries (taken from the Fulton input
/// patches). The look axes pass through, so the camera stays usable. Outside a hoist ride it costs
/// one null check.
/// </summary>
[UsedImplicitly]
public class HoistMoveAxesPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(MoveInputTranslator), nameof(MoveInputTranslator.TranslateAxes));
	}

	[PatchPrefix]
	private static void PatchPrefix(MoveInputTranslator __instance, ref float[] axes)
	{
		if (HoistPlayerControl.IsActive && HoistPlayerControl.OwnsTranslator(__instance._controller))
		{
			HoistPlayerControl.FilterAxes(axes);
		}
	}
}

/// <summary>
/// Ignores stance, weapon, interaction and inventory commands for the player the hoist carries,
/// without touching EFT's shared ignored-command set.
/// </summary>
[UsedImplicitly]
public class HoistCommandPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(GamePlayerOwner), nameof(GamePlayerOwner.TranslateCommand));
	}

	[PatchPrefix]
	private static bool PatchPrefix(GamePlayerOwner __instance, ECommand command, ref InputNode.ETranslateResult __result)
	{
		if (!HoistPlayerControl.BlocksCommand(command) ||
		    !ReferenceEquals(__instance.Player, HoistPlayerControl.Owner))
		{
			return true;
		}

		__result = InputNode.ETranslateResult.Ignore;
		return false;
	}
}
