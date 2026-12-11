using SamSWAT.FireSupport.ArysReloaded.Unity;
using System;

namespace SamSWAT.FireSupport.ArysReloaded.Integration;

/// <summary>
/// What TSC asks of the TSC Fulton add-on. The add-on is built in the TSC solution, against this
/// TSC, and gives TSC one of these when it loads (<see cref="FultonBridge.Register"/>).
/// TSC calls it only through <see cref="FultonBridge"/>.
/// </summary>
internal interface IFultonAddon
{
	/// <summary>The add-on's own version, for the log.</summary>
	string Version { get; }

	/// <summary>A new Fulton service for a new raid's fire-support controller.</summary>
	FireSupportService CreateService();

	/// <summary>Why the Fulton cannot be bought or called here now (empty when it can).</summary>
	string RestrictionReason { get; }

	/// <summary>The short upper-case status for list rows and phone cards (empty when there is none).</summary>
	string RestrictionStatus { get; }

	/// <summary>The add-on's own F12 setting "Enabled" (TSC uses it when the server does not say).</summary>
	bool ConfiguredEnabled { get; }

	/// <summary>The add-on's own F12 price in roubles (TSC uses it when the server does not set a price).</summary>
	int ConfiguredCost { get; }

	/// <summary>
	/// True, with the log line and the player message, while a Fulton pickup (or its development
	/// pose lab) holds the player's hands, so the Uplink must stay closed.
	/// </summary>
	bool TryGetUplinkLock(out string logLine, out string message);

	/// <summary>Stops and cleans up everything the Fulton holds, as the raid ends.</summary>
	void ResetForRaidBoundary(string reason);
}

/// <summary>
/// Optional link to the TSC Fulton add-on (Tylevo.TacticalServicesControl.Fulton). TSC has the
/// Fulton Skyhook card, its price and its payment; the add-on has the pickup itself (the aircraft,
/// the balloon, the ride and the kit). The add-on depends on TSC and registers here when it loads.
/// Without the add-on, TSC loads and runs; only the Fulton card stays locked.
/// </summary>
public static class FultonBridge
{
	public const string AddonGuid = "com.tylevo.tacticalservicescontrol.fulton";

	/// <summary>The price in roubles when neither the server nor the add-on sets one (the server's default too).</summary>
	public const int DefaultCost = 175000;

	private static IFultonAddon s_addon;
	private static FultonAddonStatus s_status = FultonAddonStatus.NotInstalled;
	private static bool s_failureLogged;

	public static FultonAddonStatus Status => s_status;

	public static bool IsReady => s_status == FultonAddonStatus.Ready && s_addon != null;

	/// <summary>
	/// The add-on is there (ready, or a version that does not match). Without it TSC shows no Fulton card,
	/// store row, deploy entry or hotkey. A wrong version still shows the locked card, so the player sees why.
	/// </summary>
	public static bool IsInstalled => s_status != FultonAddonStatus.NotInstalled;

	/// <summary>
	/// The add-on calls this once, from its plugin's Awake. It gives the TSC version that it was
	/// built against. TSC refuses another version: the add-on runs TSC's own code, and a build for
	/// another TSC can fail in the raid.
	/// </summary>
	internal static bool Register(IFultonAddon addon, string builtForTscVersion)
	{
		if (addon == null)
		{
			return false;
		}

		if (!string.Equals(builtForTscVersion, ModMetadata.VERSION, StringComparison.Ordinal))
		{
			s_addon = null;
			s_status = FultonAddonStatus.WrongVersion;
			FireSupportPlugin.LogSource?.LogError(
				$"TSC Fulton add-on {SafeVersion(addon)} was built for TSC {builtForTscVersion}, but TSC {ModMetadata.VERSION} is installed. " +
				"The Fulton Skyhook stays locked. Install the Fulton add-on from the same TSC build.");
			return false;
		}

		s_addon = addon;
		s_status = FultonAddonStatus.Ready;
		s_failureLogged = false;
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton link ready: TSC Fulton add-on {SafeVersion(addon)}.");
		return true;
	}

	/// <summary>Why the Fulton cannot be bought or called here now (empty when it can).</summary>
	public static string RestrictionReason
	{
		get
		{
			if (!IsReady)
			{
				return FultonAddonMessages.GetStatusRestriction(s_status);
			}

			return Ask(() => s_addon.RestrictionReason, "the restriction", "The TSC Fulton add-on did not answer.") ?? string.Empty;
		}
	}

	/// <summary>The short upper-case status for list rows and phone cards (empty when there is none).</summary>
	public static string RestrictionStatus
	{
		get
		{
			if (!IsReady)
			{
				return FultonAddonMessages.GetStatusShort(s_status);
			}

			return Ask(() => s_addon.RestrictionStatus, "the status", "FULTON ADD-ON ERROR") ?? string.Empty;
		}
	}

	/// <summary>The add-on's F12 setting "Enabled". Without the add-on the card is locked by the restriction, not by this.</summary>
	public static bool ConfiguredEnabled => !IsReady || Ask(() => s_addon.ConfiguredEnabled, "the Enabled setting", true);

	/// <summary>The add-on's F12 price in roubles, or the default price without the add-on.</summary>
	public static int ConfiguredCost => IsReady ? Ask(() => s_addon.ConfiguredCost, "the price", DefaultCost) : DefaultCost;

	/// <summary>A new Fulton service for the raid's fire-support controller (false without the add-on).</summary>
	internal static bool TryCreateService(out FireSupportService service)
	{
		service = IsReady ? Ask(() => s_addon.CreateService(), "a new Fulton service", null) : null;
		return service != null;
	}

	/// <summary>True, with the log line and the player message, while the Fulton holds the hands.</summary>
	public static bool TryGetUplinkLock(out string logLine, out string message)
	{
		logLine = string.Empty;
		message = string.Empty;
		if (!IsReady)
		{
			return false;
		}

		try
		{
			if (s_addon.TryGetUplinkLock(out string log, out string text))
			{
				logLine = log ?? string.Empty;
				message = text ?? string.Empty;
				return true;
			}
		}
		catch (Exception ex)
		{
			LogFailure("the Uplink lock", ex);
		}

		return false;
	}

	/// <summary>The GameWorld.Dispose prefix calls this, so the Fulton gives back what it holds.</summary>
	public static void ResetForRaidBoundary(string reason)
	{
		if (!IsReady)
		{
			return;
		}

		try
		{
			s_addon.ResetForRaidBoundary(reason);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton add-on raid teardown failed: {ex.Message}");
		}
	}

	private static T Ask<T>(Func<T> question, string what, T fallback)
	{
		try
		{
			return question();
		}
		catch (Exception ex)
		{
			LogFailure(what, ex);
			return fallback;
		}
	}

	private static void LogFailure(string what, Exception ex)
	{
		if (s_failureLogged)
		{
			return;
		}

		s_failureLogged = true;
		FireSupportPlugin.LogSource?.LogWarning($"TSC could not get {what} from the TSC Fulton add-on: {ex.GetType().Name}: {ex.Message}");
	}

	private static string SafeVersion(IFultonAddon addon)
	{
		try
		{
			return addon.Version ?? "unknown";
		}
		catch (Exception)
		{
			return "unknown";
		}
	}
}
