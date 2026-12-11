using EFT.InventoryLogic;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Only one TSC device (the hand-held Uplink or the TSC Wrist Uplink) can be in the special slots at a time.
/// </summary>
internal static class UavSpecialSlotRule
{
	public const string Message = "Only one TSC device can be in your special slots.";

	/// <summary>
	/// The other TSC device that stops <paramref name="item"/> from going into <paramref name="slot"/>, or null. The
	/// slot that is the target is not counted (a swap), and the item itself is not counted (a move to another special
	/// slot).
	/// </summary>
	public static Item FindBlocker(Slot slot, Item item)
	{
		if (slot == null || item == null || !slot.IsSpecial || !UavDeviceConstants.IsUavDeviceTemplate(item) ||
		    slot.ParentItem is not CompoundItem parent || parent.Slots == null)
		{
			return null;
		}

		foreach (Slot other in parent.Slots)
		{
			if (other == null || ReferenceEquals(other, slot) || !other.IsSpecial)
			{
				continue;
			}

			Item contained = other.ContainedItem;
			if (contained != null && !ReferenceEquals(contained, item) && UavDeviceConstants.IsUavDeviceTemplate(contained))
			{
				return contained;
			}
		}

		return null;
	}
}

/// <summary>The message that the game shows when the rule stops a move.</summary>
internal sealed class OneTscDeviceInSpecialSlotsError : InventoryError
{
	public override string GetLocalizedDescription()
	{
		return UavSpecialSlotRule.Message;
	}

	public override string ToString()
	{
		return UavSpecialSlotRule.Message;
	}
}
