#nullable enable
namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The state of the optional TSC Fulton add-on (Tylevo.TacticalServicesControl.Fulton) on this PC.
/// </summary>
public enum FultonAddonStatus
{
	Ready,
	NotInstalled,
	WrongVersion
}

/// <summary>
/// Player text for the Fulton Skyhook card when the TSC Fulton add-on is missing or was built for
/// another TSC version. This file has no game references, so the regression tests compile it directly.
/// </summary>
public static class FultonAddonMessages
{
	/// <summary>The add-on's plugin folder (and assembly) name.</summary>
	public const string AddonName = "Tylevo.TacticalServicesControl.Fulton";

	/// <summary>Full sentence for the phone detail panel and the Pilot store.</summary>
	public static string GetStatusRestriction(FultonAddonStatus status)
	{
		return status switch
		{
			FultonAddonStatus.NotInstalled => "Fulton Skyhook needs the TSC Fulton add-on.",
			FultonAddonStatus.WrongVersion => "Fulton Skyhook needs the TSC Fulton add-on from this TSC build.",
			_ => string.Empty
		};
	}

	/// <summary>Short upper-case status for list rows and phone cards.</summary>
	public static string GetStatusShort(FultonAddonStatus status)
	{
		return status switch
		{
			FultonAddonStatus.NotInstalled => "NEEDS FULTON ADD-ON",
			FultonAddonStatus.WrongVersion => "WRONG FULTON ADD-ON",
			_ => string.Empty
		};
	}
}
