using EFT;
using System;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public static class FireSupportExtraction
{
	public delegate bool ExtractOverrideHandler(Player player, string exitName);

	// Installed by the Fika integration when a Fika session is possible.
	// Fika reroutes extraction so an extracting host keeps the session alive
	// for remaining players; stopping the session directly instead strands
	// everyone else in a dead lobby.
	public static ExtractOverrideHandler ExtractOverride;

	// Installed by the Fika integration: true on a Fika client, in a raid that
	// another PC (a friend or the headless) hosts.
	public static Func<bool> RaidHostedElsewhereCheck;

	public static bool TryOverrideExtract(Player player, string exitName)
	{
		return ExtractOverride?.Invoke(player, exitName) == true;
	}

	public static bool IsRaidHostedElsewhere
	{
		get
		{
			try
			{
				return RaidHostedElsewhereCheck?.Invoke() == true;
			}
			catch (Exception)
			{
				// Unknown: lock host-only services rather than risk them on a client.
				return true;
			}
		}
	}
}
