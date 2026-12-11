using SamSWAT.FireSupport.ArysReloaded.Unity;

namespace SamSWAT.FireSupport.ArysReloaded.Fika;

/// <summary>
/// Versions service meanings that cannot be inferred safely from the stable
/// numeric support-type wire values alone.
/// </summary>
public static class FireSupportServiceSemantics
{
	/// <summary>
	/// Legacy peers interpret wire value 10 as Priority Exfil.
	/// </summary>
	public const int LegacyVersion = 0;

	/// <summary>
	/// Wire value 10 is the Cargo service.
	/// </summary>
	public const int CargoVersion = 1;

	/// <summary>Manual tasking requires a server-verified profile permission.</summary>
	public const int ProgressionVersion = 2;
	/// <summary>Service-specific currencies and stash-only GP/BTC payments.</summary>
	public const int ServiceCurrencyVersion = 3;
	/// <summary>Wire value 14 is the Mortar strike. The settings packet carries its price,
	/// currency and switch. All peers must use the same version, as before.</summary>
	public const int MortarVersion = 4;
	public const int CurrentVersion = MortarVersion;
	public static bool SupportsServiceCurrencies(int version) => version == CurrentVersion;

	public static bool SupportsProgression(int version) => version >= ProgressionVersion;

	public static bool SupportsCargo(int version)
	{
		return version >= CargoVersion;
	}

	public static bool SupportsMortar(int version)
	{
		return version >= MortarVersion;
	}

	public static bool IsCargoAvailable(bool advertised, int version)
	{
		return advertised && SupportsCargo(version);
	}

	public static bool CanExecute(ESupportType supportType, int version)
	{
		return supportType switch
		{
			ESupportType.PriorityExfil => SupportsCargo(version),
			ESupportType.Mortar => SupportsMortar(version),
			// The covered extraction is local to a raid that the player hosts.
			// No peer may ask another peer to run it.
			ESupportType.Escort => false,
			_ => true
		};
	}
}
