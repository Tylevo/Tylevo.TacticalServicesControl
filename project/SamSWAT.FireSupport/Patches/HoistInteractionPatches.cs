using EFT;
using EFT.UI;
using HarmonyLib;
using JetBrains.Annotations;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;
using System.Collections.Generic;
using System.Reflection;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// Gives the waiting hoist hook a normal EFT interaction ("CLIP ON TO HOIST") for the local player
/// beside it. It uses the player's own interact binding and clips on only after that interaction.
/// </summary>
[UsedImplicitly]
internal sealed class HoistActionsPatch : ModulePatch
{
	internal const string ClipOnActionName = "CLIP ON TO HOIST";

	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(
			typeof(InteractionContextHelper),
			nameof(InteractionContextHelper.GetAvailableActions),
			new[]
			{
				typeof(GamePlayerOwner),
				typeof(IInteractive)
			});
	}

	[PatchPrefix]
	private static bool Prefix(
		object[] __args,
		ref AvailableInteractionState __result)
	{
		if (__args == null ||
		    __args.Length < 2 ||
		    __args[1] is not HoistExtractionPoint hoist)
		{
			return true;
		}

		if (__args[0] is not GamePlayerOwner owner ||
		    !hoist.CanClipOn(owner.Player))
		{
			__result = null;
			return false;
		}

		Player player = owner.Player;
		__result = new AvailableInteractionState
		{
			Actions = new List<InteractionAction>
			{
				new()
				{
					Name = ClipOnActionName,
					Action = () => hoist.TryClipOn(player)
				}
			}
		};
		return false;
	}
}

/// <summary>
/// Lets the waiting hook take part in EFT's ordinary interaction choice when nothing else is
/// offered, so doors, loot and other nearby interactions keep their priority.
/// </summary>
[UsedImplicitly]
internal sealed class HoistInteractionStatePatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(
			typeof(GamePlayerOwner),
			nameof(GamePlayerOwner.InteractionsChangedHandler));
	}

	[PatchPostfix]
	private static void Postfix(GamePlayerOwner __instance)
	{
		if (__instance?.AvailableInteractionState?.Value != null)
		{
			return;
		}

		Player player = __instance?.Player;
		HoistExtractionPoint hoist = HoistExtractionPoint.WaitingFor(player);
		if (player == null || hoist == null)
		{
			return;
		}

		AvailableInteractionState actions =
			InteractionContextHelper.GetAvailableActions(__instance, hoist);
		actions?.InitSelected();
		__instance.AvailableInteractionState.Value = actions;
	}
}
