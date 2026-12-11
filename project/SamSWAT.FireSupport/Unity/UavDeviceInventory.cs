using EFT;
using EFT.InventoryLogic;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

internal static class UavDeviceInventory
{
	/// <summary>
	/// The Uplink to use: the TSC device in a special slot first (hand-held or wrist), else a hand-held TSC Uplink that
	/// you carry. A wrist Uplink that is not in a special slot is not used.
	/// </summary>
	public static UavDeviceItem FindCarriedUplink(Player player)
	{
		UavDeviceItem equipped = FindUplinkInSpecialSlot(player);
		if (equipped != null)
		{
			return equipped;
		}

		if (player?.InventoryController != null)
		{
			foreach (Item item in player.InventoryController.GetReachableItemsOfType<Item>(IsValidHandheldUplink))
			{
				return (UavDeviceItem)item;
			}
		}

		if (player?.Profile?.Inventory?.AllRealPlayerItems == null)
		{
			return null;
		}

		foreach (Item item in player.Profile.Inventory.AllRealPlayerItems)
		{
			if (IsValidHandheldUplink(item))
			{
				return (UavDeviceItem)item;
			}
		}

		return null;
	}

	/// <summary>
	/// The TSC Wrist Uplink in a special slot of your pockets, or null. It reads only the pockets' own slots, so it can
	/// run every frame.
	/// </summary>
	public static UavDeviceItem FindWornWristUplink(Player player)
	{
		CompoundItem pockets = player?.Profile?.Inventory?.Equipment?.GetSlot(EquipmentSlot.Pockets)?.ContainedItem as CompoundItem;
		if (pockets?.Slots == null)
		{
			return null;
		}

		foreach (Slot slot in pockets.Slots)
		{
			if (slot != null && slot.IsSpecial && slot.ContainedItem is UavDeviceItem device &&
			    UavDeviceConstants.IsWristUplink(device))
			{
				return device;
			}
		}

		return null;
	}

	public static string DescribeLocation(Item item)
	{
		if (item == null)
		{
			return "<null>";
		}

		ItemAddress address = item.CurrentAddress ?? item.Parent;
		return address == null ? "<no address>" : $"{address.GetType().FullName}:{address}";
	}

	public static bool HasUplinkInSpecialSlot(Player player)
	{
		return FindUplinkInSpecialSlot(player) != null;
	}

	/// <summary>The TSC device in a special slot (the hand-held Uplink or the TSC Wrist Uplink), or null.</summary>
	public static UavDeviceItem FindUplinkInSpecialSlot(Player player)
	{
		if (player?.Profile?.Inventory?.AllRealPlayerItems == null)
		{
			return null;
		}

		foreach (Item item in player.Profile.Inventory.AllRealPlayerItems)
		{
			ItemAddress address = item?.CurrentAddress ?? item?.Parent;
			if (item is UavDeviceItem device && UavDeviceConstants.IsUavDeviceTemplate(item) &&
			    address?.IsSpecialSlotAddress() == true)
			{
				return device;
			}
		}

		return null;
	}

	private static bool IsValidHandheldUplink(Item item)
	{
		return item is UavDeviceItem && UavDeviceConstants.IsUavDeviceTemplate(item) && !UavDeviceConstants.IsWristUplink(item);
	}
}
