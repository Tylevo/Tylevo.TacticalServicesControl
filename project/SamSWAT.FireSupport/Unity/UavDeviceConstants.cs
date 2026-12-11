using EFT.InventoryLogic;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

internal static class UavDeviceConstants
{
	public const string UavDeviceParentTpl = "66f51f3a0000000000000a00";
	public const string UavDeviceTpl = "66f51f3a0000000000000a01";

	/// <summary>The TSC Wrist Uplink: the Uplink in a strapped wrist case, in a special slot.</summary>
	public const string UavWristDeviceTpl = "66f51f3a0000000000000a06";
	public const string UavDeviceLootBundlePath = "raidops/uav_uplink_loot.bundle";
	public const string UavDeviceContainerBundlePath = "raidops/uav_uplink_container.bundle";

	public static bool IsUavDevice(Item item)
	{
		return item is UavDeviceItem;
	}

	/// <summary>Either Uplink: the hand-held TSC Uplink or the TSC Wrist Uplink.</summary>
	public static bool IsUavDeviceTemplate(Item item)
	{
		return IsTemplate(item, UavDeviceTpl) || IsTemplate(item, UavWristDeviceTpl);
	}

	public static bool IsWristUplink(Item item)
	{
		return IsTemplate(item, UavWristDeviceTpl);
	}

	private static bool IsTemplate(Item item, string templateId)
	{
		return item?.StringTemplateId == templateId ||
		       item?.TemplateId == templateId;
	}
}
