using SamSWAT.FireSupport.ArysReloaded.Integration;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public static class FireSupportServiceAvailability
{
	private static bool? _syncedPriorityExfilEnabled;
	private static bool? _syncedDoublePassEnabled;
	private static bool? _syncedFocusedSweepEnabled;
	private static bool? _syncedMortarEnabled;
	private static bool? _serverPriorityExfilEnabled;
	private static bool? _serverDoublePassEnabled;
	private static bool? _serverFocusedSweepEnabled;
	private static bool? _serverMortarEnabled;
	// The covered extraction is solo only, so no Fika host value is synced for it.
	private static bool? _serverEscortEnabled;
	private static bool? _serverFultonEnabled;

	public static bool HasSyncedAvailability =>
		_syncedPriorityExfilEnabled.HasValue ||
		_syncedDoublePassEnabled.HasValue ||
		_syncedFocusedSweepEnabled.HasValue ||
		_syncedMortarEnabled.HasValue;

	public static bool HasServerConfigAvailability =>
		_serverPriorityExfilEnabled.HasValue ||
		_serverDoublePassEnabled.HasValue ||
		_serverFocusedSweepEnabled.HasValue ||
		_serverMortarEnabled.HasValue ||
		_serverEscortEnabled.HasValue;

	public static void SetSyncedAvailability(
		bool priorityExfilEnabled,
		bool doublePassEnabled,
		bool focusedSweepEnabled,
		bool mortarEnabled)
	{
		_syncedPriorityExfilEnabled = priorityExfilEnabled;
		_syncedDoublePassEnabled = doublePassEnabled;
		_syncedFocusedSweepEnabled = focusedSweepEnabled;
		_syncedMortarEnabled = mortarEnabled;
		TscDiagnostics.LogFika(
			$"Using host TSC availability: UH-60 cargo transfer={priorityExfilEnabled}, A-10 double pass={doublePassEnabled}, Focused sweep={focusedSweepEnabled}, Mortar={mortarEnabled}");
	}

	public static void ClearSyncedAvailability()
	{
		bool hadSyncedAvailability = HasSyncedAvailability;
		_syncedPriorityExfilEnabled = null;
		_syncedDoublePassEnabled = null;
		_syncedFocusedSweepEnabled = null;
		_syncedMortarEnabled = null;
		if (hadSyncedAvailability)
		{
			TscDiagnostics.LogFika("Cleared host TSC availability.");
		}
	}

	public static void SetServerConfigAvailability(
		bool priorityExfilEnabled,
		bool doublePassEnabled,
		bool focusedSweepEnabled,
		bool mortarEnabled,
		int revision)
	{
		_serverPriorityExfilEnabled = priorityExfilEnabled;
		_serverDoublePassEnabled = doublePassEnabled;
		_serverFocusedSweepEnabled = focusedSweepEnabled;
		_serverMortarEnabled = mortarEnabled;
		TscDiagnostics.LogDashboard(
			$"Using server URL TSC availability revision={revision}: UH-60 cargo transfer={priorityExfilEnabled}, A-10 double pass={doublePassEnabled}, Focused sweep={focusedSweepEnabled}, Mortar={mortarEnabled}");
	}

	/// <summary>Server URL switch for the covered extraction. Null when the server has no Escort key.</summary>
	public static void SetServerEscortAvailability(bool? escortEnabled)
	{
		_serverEscortEnabled = escortEnabled;
		if (escortEnabled.HasValue)
		{
			TscDiagnostics.LogDashboard($"Using server URL TSC availability: Covered extraction={escortEnabled.Value}");
		}
	}

	public static void ClearServerConfigAvailability()
	{
		bool hadServerAvailability = HasServerConfigAvailability;
		_serverPriorityExfilEnabled = null;
		_serverDoublePassEnabled = null;
		_serverFocusedSweepEnabled = null;
		_serverMortarEnabled = null;
		_serverEscortEnabled = null;
		_serverFultonEnabled = null;
		if (hadServerAvailability)
		{
			TscDiagnostics.LogDashboard("Cleared server URL TSC availability.");
		}
	}

	public static bool IsServiceEnabled(ESupportType supportType)
	{
		return IsLocalUseAllowed(supportType) && IsServiceEnabledForAuthority(supportType);
	}

	/// <summary>Raid-wide settings, independent of the host player's quest state.</summary>
	public static bool IsServiceEnabledForAuthority(ESupportType supportType)
	{
		if (!string.IsNullOrEmpty(GetOperationalRestrictionReason(supportType)))
		{
			return false;
		}

		return supportType switch
		{
			ESupportType.PriorityExfil =>
				_syncedPriorityExfilEnabled ??
				 _serverPriorityExfilEnabled ??
				 GetConfiguredPriorityExfilEnabled(),
			ESupportType.DoubleStrafe => _syncedDoublePassEnabled ?? _serverDoublePassEnabled ?? GetConfiguredDoublePassEnabled(),
			ESupportType.FocusedSweep => _syncedFocusedSweepEnabled ?? _serverFocusedSweepEnabled ?? GetConfiguredFocusedSweepEnabled(),
			// On a Fika client the host value already includes the host's own Mortar check.
			ESupportType.Mortar => _syncedMortarEnabled ?? _serverMortarEnabled ?? GetConfiguredMortarEnabled(),
			ESupportType.Escort => _serverEscortEnabled ?? GetConfiguredEscortEnabled(),
			ESupportType.Fulton => _serverFultonEnabled ?? FultonBridge.ConfiguredEnabled,
			_ => true
		};
	}

	public static bool IsLocalUseAllowed(ESupportType supportType)
	{
		return string.IsNullOrEmpty(GetLocalRestrictionReason(supportType));
	}

	public static string GetLocalRestrictionReason(ESupportType supportType)
	{
		string progressionRestriction = FireSupportProgression.RestrictionReason;
		return !string.IsNullOrEmpty(progressionRestriction)
			? progressionRestriction : GetOperationalRestrictionReason(supportType);
	}

	private static string GetOperationalRestrictionReason(ESupportType supportType)
	{
		if (IsA10Type(supportType) && SeasonalModifiersBridge.IsDangerCloseActive)
		{
			return "A-10 tasking is unavailable while Danger Close autonomous air operations are active.";
		}

		if (supportType == ESupportType.Mortar)
		{
			// Every player needs Mortar: the shells and their damage come from the
			// artillery that Mortar and its Fika addon set up on each PC.
			MortarModStatus mortarStatus = MortarBridge.Status;
			return mortarStatus == MortarModStatus.Ready
				? string.Empty
				: MortarStrikeMessages.GetStatusRestriction(mortarStatus);
		}

		if (supportType == ESupportType.Escort)
		{
			// The covered extraction flies only on this PC, in a raid that this PC hosts.
			EscortAddonStatus escortStatus = EscortBridge.Status;
			if (escortStatus != EscortAddonStatus.Ready)
			{
				return EscortServiceMessages.GetStatusRestriction(escortStatus);
			}

			return FireSupportServerConfigClient.IsFikaClientHostAuthorityActive
				? "Covered extraction works only in a raid that you host. Fika clients cannot deploy it."
				: string.Empty;
		}

		if (supportType == ESupportType.Fulton)
		{
			// Checked before any purchase or deployment can charge. Without the TSC Fulton add-on
			// (or with one built for another TSC) the card stays locked.
			return FultonBridge.RestrictionReason;
		}

		if (supportType != ESupportType.PriorityExfil)
		{
			return string.Empty;
		}

		if (FireSupportServerConfigClient.IsFikaClientHostAuthorityActive)
		{
			return "UH-60 cargo transfer is host-only in Fika. Non-host clients cannot purchase or deploy it.";
		}

		if (!(PluginSettings.EnableHelicopterItemTransfer?.Value ?? true))
		{
			return "UH-60 cargo transfer is disabled because Enable mid-raid item transfer is off in F12.";
		}

		return string.Empty;
	}

	public static string GetLocalRestrictionStatus(ESupportType supportType)
	{
		if (!string.IsNullOrEmpty(FireSupportProgression.RestrictionReason))
		{
			return FireSupportProgression.RestrictionReason;
		}
		if (IsA10Type(supportType) && SeasonalModifiersBridge.IsDangerCloseActive)
		{
			return "AUTONOMOUS OPS";
		}

		if (supportType == ESupportType.Mortar)
		{
			return MortarStrikeMessages.GetStatusShort(MortarBridge.Status);
		}

		if (supportType == ESupportType.Escort)
		{
			EscortAddonStatus escortStatus = EscortBridge.Status;
			if (escortStatus != EscortAddonStatus.Ready)
			{
				return EscortServiceMessages.GetStatusShort(escortStatus);
			}

			return FireSupportServerConfigClient.IsFikaClientHostAuthorityActive ? "RAID HOST ONLY" : string.Empty;
		}

		if (supportType == ESupportType.Fulton)
		{
			return FultonBridge.RestrictionStatus;
		}

		if (supportType != ESupportType.PriorityExfil)
		{
			return string.Empty;
		}

		if (FireSupportServerConfigClient.IsFikaClientHostAuthorityActive)
		{
			return "FIKA HOST ONLY";
		}

		return PluginSettings.EnableHelicopterItemTransfer?.Value == false
			? "CARGO DISABLED"
			: string.Empty;
	}

	public static bool GetConfiguredPriorityExfilEnabled()
	{
		return PluginSettings.EnablePriorityExfil?.Value ?? true;
	}

	public static bool GetConfiguredDoublePassEnabled()
	{
		return PluginSettings.EnableDoublePass?.Value ?? true;
	}
	/// <summary>Server-config Fulton toggle; null falls back to the local F12 setting.</summary>
	public static void SetServerConfigFultonAvailability(bool? enabled)
	{
		_serverFultonEnabled = enabled;
	}

	public static bool GetConfiguredFocusedSweepEnabled()
	{
		return PluginSettings.EnableFocusedSweep?.Value ?? true;
	}

	public static bool GetConfiguredMortarEnabled()
	{
		return PluginSettings.EnableMortar?.Value ?? true;
	}

	public static bool GetConfiguredEscortEnabled()
	{
		return PluginSettings.EnableEscort?.Value ?? true;
	}

	private static bool IsA10Type(ESupportType supportType)
	{
		return supportType == ESupportType.Strafe ||
		       supportType == ESupportType.DoubleStrafe;
	}
}
