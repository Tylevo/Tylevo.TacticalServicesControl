using System.Collections.Generic;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Shared source of truth for the TSC Uplink deploy selector: which purchased
/// authorizations are currently deployable and in what display order.
/// </summary>
public static class FireSupportDeployMenu
{
	private static readonly ESupportType[] s_displayOrder =
	{
		ESupportType.Strafe,
		ESupportType.DoubleStrafe,
		ESupportType.Mortar,
		ESupportType.Extract,
		ESupportType.PriorityExfil,
		ESupportType.Escort,
		ESupportType.Fulton,
		ESupportType.Uav,
		ESupportType.FocusedSweep
	};

	public static List<ESupportType> GetOwnedEntries()
	{
		var entries = new List<ESupportType>(s_displayOrder.Length);
		foreach (ESupportType type in s_displayOrder)
		{
			// Without the TSC Fulton add-on nothing about the Fulton shows.
			if (type == ESupportType.Fulton && !Integration.FultonBridge.IsInstalled)
			{
				continue;
			}

			// Held fire support stays listed as LOCKED, so the player sees why it cannot deploy.
			bool lockedA10Authorization =
				type is ESupportType.Strafe or ESupportType.DoubleStrafe or ESupportType.Mortar or ESupportType.Escort &&
				!FireSupportServiceAvailability.IsServiceEnabled(type) &&
				FireSupportAuthorizations.Get(type) > 0;
			if (FireSupportAuthorizations.GetDeployableCount(type) > 0 ||
			    lockedA10Authorization)
			{
				entries.Add(type);
			}
		}

		return entries;
	}
}
