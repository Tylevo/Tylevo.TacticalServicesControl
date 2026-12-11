namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The state of the optional Mortar Strikes mod (com.harmonyzt.mortar) on this PC.
/// </summary>
public enum MortarModStatus
{
	Ready,
	NotInstalled,
	TooOld,
	FikaAddonMissing
}

/// <summary>
/// Reason codes and player text for the Mortar strike service. This file has no
/// game references, so the regression tests compile it directly.
/// </summary>
public static class MortarStrikeMessages
{
	public const string NotInstalled = "MortarNotInstalled";
	public const string TooOld = "MortarTooOld";
	public const string FikaAddonMissing = "MortarFikaAddonMissing";
	public const string NoArtillery = "MortarNoArtilleryOnMap";
	public const string Busy = "MortarBusy";
	public const string NotReady = "MortarNotReady";
	public const string Rejected = "MortarRejected";
	public const string Failed = "MortarError";
	public const string HostTooOld = "HostMortarServiceSemanticsUnsupported";
	public const string ServiceDisabled = "ServiceDisabled";

	public static string GetStatusReasonCode(MortarModStatus status)
	{
		return status switch
		{
			MortarModStatus.NotInstalled => NotInstalled,
			MortarModStatus.TooOld => TooOld,
			MortarModStatus.FikaAddonMissing => FikaAddonMissing,
			_ => string.Empty
		};
	}

	/// <summary>Full sentence for the phone detail panel and the Pilot store.</summary>
	public static string GetStatusRestriction(MortarModStatus status)
	{
		return status switch
		{
			MortarModStatus.NotInstalled => "Mortar strike needs the Mortar Strikes mod by harmonyzt.",
			MortarModStatus.TooOld => "Mortar strike needs Mortar Strikes 1.1.0 or newer.",
			MortarModStatus.FikaAddonMissing => "Mortar strike needs the Mortar Fika addon when Fika is installed.",
			_ => string.Empty
		};
	}

	/// <summary>Short upper-case status for list rows.</summary>
	public static string GetStatusShort(MortarModStatus status)
	{
		return status switch
		{
			MortarModStatus.NotInstalled => "NEEDS MORTAR MOD",
			MortarModStatus.TooOld => "MORTAR MOD TOO OLD",
			MortarModStatus.FikaAddonMissing => "NEEDS MORTAR FIKA",
			_ => string.Empty
		};
	}

	/// <summary>Player text for a strike that did not start. The authorization is returned.</summary>
	public static string DescribeFailure(string reason)
	{
		return reason switch
		{
			NotInstalled => "Mortar Strikes is not installed on the raid host.",
			TooOld => "The raid host needs Mortar Strikes 1.1.0 or newer.",
			FikaAddonMissing => "The raid host needs the Mortar Fika addon.",
			NoArtillery => "This map has no artillery controller.",
			Busy => "Too many mortar strikes are active. Try again soon.",
			NotReady => "The mortar is not ready. Wait for its cooldown.",
			Rejected => "Mortar Strikes did not accept a strike on this map.",
			HostTooOld => "The raid host has an older TSC version.",
			ServiceDisabled => "The mortar service is off on the raid host.",
			_ => "The mortar strike did not start."
		};
	}
}
