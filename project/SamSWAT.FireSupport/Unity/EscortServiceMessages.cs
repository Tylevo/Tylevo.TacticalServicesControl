#nullable enable
namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The state of the optional TSC HH-60 add-on (local.tsc.hh60visual) on this PC.
/// </summary>
public enum EscortAddonStatus
{
	Ready,
	NotInstalled,
	TooOld
}

/// <summary>
/// Reason codes and player text for the covered extraction (the Escort service
/// key). This file has no game references, so the regression tests compile it
/// directly.
/// </summary>
public static class EscortServiceMessages
{
	public const string NotInstalled = "EscortAddonNotInstalled";
	public const string TooOld = "EscortAddonTooOld";
	public const string HostOnly = "EscortHostOnly";
	public const string Refused = "EscortRefused";
	public const string Failed = "EscortFailed";
	public const string ServiceDisabled = "ServiceDisabled";

	/// <summary>The oldest TSC HH-60 add-on that can cover a pickup.</summary>
	public const string MinimumAddonVersionText = "0.12.0";

	public static string GetStatusReasonCode(EscortAddonStatus status)
	{
		return status switch
		{
			EscortAddonStatus.NotInstalled => NotInstalled,
			EscortAddonStatus.TooOld => TooOld,
			_ => string.Empty
		};
	}

	/// <summary>Full sentence for the phone detail panel and the Pilot store.</summary>
	public static string GetStatusRestriction(EscortAddonStatus status)
	{
		return status switch
		{
			EscortAddonStatus.NotInstalled => "Covered extraction needs the TSC HH-60 add-on (TscHh60Visual).",
			EscortAddonStatus.TooOld => $"Covered extraction needs TSC HH-60 add-on {MinimumAddonVersionText} or newer.",
			_ => string.Empty
		};
	}

	/// <summary>Short upper-case status for list rows.</summary>
	public static string GetStatusShort(EscortAddonStatus status)
	{
		return status switch
		{
			EscortAddonStatus.NotInstalled => "NEEDS HH-60 ADD-ON",
			EscortAddonStatus.TooOld => "HH-60 ADD-ON TOO OLD",
			_ => string.Empty
		};
	}

	/// <summary>
	/// Player text for a covered extraction that did not start. The detail is
	/// the add-on's own sentence, when it gave one.
	/// </summary>
	public static string DescribeFailure(string? reason, string? detail = null)
	{
		string text = reason switch
		{
			NotInstalled => "The TSC HH-60 add-on is not installed.",
			TooOld => "The TSC HH-60 add-on is too old for the covered extraction.",
			HostOnly => "The covered extraction works only in a raid that you host.",
			Refused => "The door gunners cannot cover a pickup here now.",
			ServiceDisabled => "The covered extraction service is off.",
			_ => "The covered extraction helicopter did not start."
		};
		return string.IsNullOrWhiteSpace(detail) ? text : $"{text} {detail.Trim()}";
	}
}
