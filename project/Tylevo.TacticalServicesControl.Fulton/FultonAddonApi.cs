using SamSWAT.FireSupport.ArysReloaded.Integration;
using SamSWAT.FireSupport.ArysReloaded.Unity;

namespace SamSWAT.FireSupport.ArysReloaded.Fulton;

/// <summary>
/// What this add-on gives TSC (TSC's <see cref="IFultonAddon"/>): the Fulton service for each raid,
/// the reasons the card is locked, the F12 settings that TSC shows, the Uplink lock while a pickup
/// holds the hands, and the clean-up as the raid ends.
/// </summary>
internal sealed class FultonAddonApi : IFultonAddon
{
	private const string PickupLog = "TSC Uplink ignored: Fulton pickup in progress.";
	private const string PickupMessage = "Uplink locked: Fulton pickup aircraft inbound.";
	private const string PoseLabLog = "TSC Uplink ignored: Fulton pose lab running.";
	private const string PoseLabMessage = "Uplink locked: [DEV] Fulton pose lab running (Ctrl+F10 stops it).";

	public string Version => ModMetadata.VERSION;

	public FireSupportService CreateService() => new FultonService(FultonSettings.GetRequestsPerRaid());

	public string RestrictionReason => FultonAvailability.RestrictionReason;

	public string RestrictionStatus =>
		FultonAvailability.IsFikaClient ? FultonAvailability.RestrictionStatus : string.Empty;

	public bool ConfiguredEnabled => FultonSettings.GetConfiguredEnabled();

	public int ConfiguredCost => FultonSettings.GetConfiguredCost();

	public bool TryGetUplinkLock(out string logLine, out string message)
	{
		// A Fulton pickup owns the hands from the aircraft's approach until release.
		if (FultonSequence.BlocksUplink)
		{
			logLine = PickupLog;
			message = PickupMessage;
			return true;
		}

		// So does the Fulton pose lab (development): it holds the player with the weapon put away.
		if (FultonPoseLab.IsActive)
		{
			logLine = PoseLabLog;
			message = PoseLabMessage;
			return true;
		}

		logLine = string.Empty;
		message = string.Empty;
		return false;
	}

	public void ResetForRaidBoundary(string reason) => FultonService.ResetForRaidBoundary(reason);
}
