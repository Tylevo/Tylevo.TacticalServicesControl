using Comfort.Common;
using EFT;
using EFT.AssetsManager;
using EFT.CameraControl;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using JetBrains.Annotations;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// Shows the authored kit model on a dropped Fulton kit while it borrows another item's prefab, and
/// hands a kit or backpack just dropped for a deployment to the deployment waiting for it.
/// </summary>
[UsedImplicitly]
internal sealed class FultonKitLootInitPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(LootItem), nameof(LootItem.Init));
	}

	[PatchPostfix]
	private static void Postfix(LootItem __instance, Item item)
	{
		try
		{
			FultonKitItem.DressLoot(__instance, item);
			FultonKitItem.OnLootCreated(__instance, item);
		}
		catch (Exception ex)
		{
			// Every loot item in the raid passes here: never let the kit's extras break one.
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton loot hook skipped: {ex.Message}");
		}
	}
}

/// <summary>
/// Adds "Deploy Fulton kit" to the interaction menu of a dropped Fulton kit, first so it is
/// the default for the interact key; Take and the other actions stay available below it. A
/// backpack on the ground gets "Fulton to stash" (the cargo Fulton) at the end of its list.
/// </summary>
[UsedImplicitly]
internal sealed class FultonKitActionsPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(
			typeof(InteractionContextHelper),
			nameof(InteractionContextHelper.GetAvailableActions),
			new[] { typeof(GamePlayerOwner), typeof(LootItem) });
	}

	[PatchPostfix]
	private static void Postfix(GamePlayerOwner owner, LootItem lootItem, ref AvailableInteractionState __result)
	{
		try
		{
			AddActions(owner, lootItem, __result);
		}
		catch (Exception ex)
		{
			// The interaction menu is EFT's: a failure here only leaves out the Fulton actions.
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton interaction actions skipped: {ex.Message}");
		}
	}

	private static void AddActions(GamePlayerOwner owner, LootItem lootItem, AvailableInteractionState __result)
	{
		Player player = owner?.Player;
		if (__result != null && FultonKitItem.CanOfferCargo(player, lootItem) && !FultonAvailability.IsFikaClient)
		{
			// Not the default: the interact key still takes the backpack.
			__result.Actions ??= new List<InteractionAction>();
			__result.Actions.Add(new InteractionAction
			{
				Name = FultonKitItem.CargoActionName,
				Disabled = false,
				Action = () => FultonKitItem.TrySendCargo(player, lootItem)
			});
		}

		if (__result == null || !FultonKitItem.CanOffer(player, lootItem, out string reason))
		{
			return;
		}

		// Never greyed out: a greyed action cannot be pressed, so it could not say why. When the
		// kit cannot be deployed the action stays selectable and pressing it shows the reason,
		// but Take stays the default so the interact key does not land on a refusal.
		var deploy = new InteractionAction
		{
			Name = FultonKitItem.DeployActionName,
			Disabled = false,
			Action = () => FultonKitItem.TryDeploy(player, lootItem)
		};
		__result.Actions ??= new List<InteractionAction>();
		__result.Actions.Insert(0, deploy);
		if (string.IsNullOrEmpty(reason))
		{
			// The list may already have chosen Take as its default; the kit's default is Deploy.
			__result.SelectedAction = deploy;
		}
		else if (__result.SelectedAction == null || __result.SelectedAction == deploy)
		{
			__result.SelectedAction = __result.Actions.Count > 1 ? __result.Actions[1] : deploy;
		}
	}
}

/// <summary>
/// The right-click menu in a raid: "Deploy Fulton kit" on the kit in the player's own inventory
/// (it is dropped at their feet and deploys once it lands), and "Fulton to stash" on their
/// backpacks (the backpack and a kit are dropped, and the kit sends the backpack home). EFT shows
/// dynamic interactions as plain buttons below its own.
/// </summary>
[UsedImplicitly]
internal sealed class FultonKitInventoryMenuPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(ItemUiContext), nameof(ItemUiContext.GetItemContextInteractions),
			new[] { typeof(ItemContext), typeof(Action) });
	}

	[PatchPostfix]
	private static void Postfix(ItemContext itemContext, ContextInteractions<EItemInfoButton> __result)
	{
		try
		{
			Item item = itemContext?.Item;
			if (__result == null || item == null || FultonAvailability.IsFikaClient)
			{
				return;
			}

			Player player = Singleton<GameWorld>.Instance?.MainPlayer;
			if (player == null || player.HealthController == null || !player.HealthController.IsAlive)
			{
				return;
			}

			if (FultonKitItem.CanOfferFromInventory(player, item) &&
			    !__result._dynamicInteractions.ContainsKey(FultonKitItem.DeployMenuName))
			{
				__result.method_2(FultonKitItem.DeployMenuId, FultonKitItem.DeployMenuName,
					() => FultonKitItem.TryDeployFromInventory(player, item));
			}
			else if (FultonKitItem.CanOfferCargoFromInventory(player, item) &&
			         !__result._dynamicInteractions.ContainsKey(FultonKitItem.CargoMenuName))
			{
				__result.method_2(FultonKitItem.CargoMenuId, FultonKitItem.CargoMenuName,
					() => FultonKitItem.TrySendCargoFromInventory(player, item));
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton menu entry skipped: {ex.Message}");
		}
	}
}

/// <summary>The kit's own inventory icon (FultonKitIcon) instead of one rendered from the borrowed prefab.</summary>
[UsedImplicitly]
internal sealed class FultonKitIconPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(ItemViewFactory), nameof(ItemViewFactory.LoadItemIcon),
			new[] { typeof(Item), typeof(int), typeof(bool) });
	}

	[PatchPrefix]
	private static bool Prefix(Item item, int scaleFactor, ref ItemIcon __result)
	{
		try
		{
			if (!FultonKitIcon.Applies(item))
			{
				return true;
			}

			Sprite sprite = KitSprite(item, scaleFactor);
			if (sprite == null)
			{
				return true;
			}

			__result = new ItemIcon(sprite.GetInstanceID()) { Sprite = sprite };
			return false;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton kit icon skipped: {ex.Message}");
			return true;
		}
	}

	internal static Sprite KitSprite(Item item, int scaleFactor)
	{
		var cells = item.CalculateCellSize();
		Vector2Int pixels = FultonKitIcon.PixelSize(cells.X, cells.Y, scaleFactor);
		return FultonKitIcon.Get(pixels.x, pixels.y);
	}
}

/// <summary>The same icon where EFT asks for the item's sprite directly (trader and handbook pages).</summary>
[UsedImplicitly]
internal sealed class FultonKitSpritePatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(ItemViewFactory), nameof(ItemViewFactory.GetItemSpriteAsync),
			new[] { typeof(Item), typeof(int) });
	}

	[PatchPrefix]
	private static bool Prefix(Item item, int scaleFactor, ref Task<Sprite> __result)
	{
		try
		{
			if (!FultonKitIcon.Applies(item))
			{
				return true;
			}

			Sprite sprite = FultonKitIconPatch.KitSprite(item, scaleFactor);
			if (sprite == null)
			{
				return true;
			}

			__result = Task.FromResult(sprite);
			return false;
		}
		catch (Exception)
		{
			return true;
		}
	}
}

/// <summary>The kit's own model in the inspect window (EFT builds a clean model of the item there).</summary>
[UsedImplicitly]
internal sealed class FultonKitPreviewPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(ObjectsFactory), nameof(ObjectsFactory.CreateCleanLootPrefab),
			new[] { typeof(Item), typeof(ECameraType), typeof(IPlayer) });
	}

	[PatchPostfix]
	private static void Postfix(Item item, GameObject __result)
	{
		FultonKitItem.DressPreview(__result, item);
	}
}

/// <summary>
/// A model dressed as the kit goes back to EFT's pool, to be reused for the item the kit borrows
/// its prefab from: take the kit off it first.
/// </summary>
[UsedImplicitly]
internal sealed class FultonKitPoolReturnPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(AssetPoolObject), nameof(AssetPoolObject.ReturnToPool),
			new[] { typeof(GameObject), typeof(bool) });
	}

	[PatchPrefix]
	private static void Prefix(GameObject gameObject)
	{
		FultonKitItem.UndressIfDressed(gameObject);
	}
}
