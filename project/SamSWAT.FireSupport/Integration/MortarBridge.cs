using BepInEx;
using BepInEx.Bootstrap;
using CommonAssets.Scripts.ArtilleryShelling;
using EFT;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System;
using System.Reflection;
using UnityEngine;
using Version = System.Version;

namespace SamSWAT.FireSupport.ArysReloaded.Integration;

/// <summary>
/// Optional link to Mortar Strikes (com.harmonyzt.mortar) by harmonyzt.
/// TSC has no build reference to Mortar. It finds the public strike API of
/// Mortar 1.1.0 at run time, so TSC loads and runs when Mortar is not
/// installed. Only the Mortar service stays locked then.
/// </summary>
public static class MortarBridge
{
	public const string MortarGuid = "com.harmonyzt.mortar";
	public const string MortarFikaGuid = "com.harmonyzt.Mortar.Fika";
	public const string FikaGuid = "com.fika.core";

	/// <summary>The reason text that Mortar writes to its log for strikes from TSC.</summary>
	public const string StrikeReason = "tsc";

	public static readonly Version MinimumVersion = new(1, 1, 0);

	private static Assembly s_resolvedAssembly;
	private static MethodInfo s_tryCallStrike;
	private static MethodInfo s_canStrikeNow;
	private static MethodInfo s_isBusy;
	private static MortarModStatus? s_loggedStatus;

	/// <summary>The Mortar state on this PC. The Fika addon is necessary when Fika is installed,
	/// because Fika raids do not run the solo map setup of the base Mortar mod.</summary>
	public static MortarModStatus Status
	{
		get
		{
			MortarModStatus status = ResolveStatus(out string version);
			if (s_loggedStatus != status)
			{
				s_loggedStatus = status;
				FireSupportPlugin.LogSource?.LogInfo(status == MortarModStatus.Ready
					? $"TSC Mortar link ready: Mortar Strikes {version}."
					: $"TSC Mortar link unavailable: {status}. {MortarStrikeMessages.GetStatusRestriction(status)}");
			}

			return status;
		}
	}

	public static bool IsReady => Status == MortarModStatus.Ready;

	/// <summary>
	/// Checks on the raid authority (solo raid or Fika host) that Mortar can start
	/// a strike now. This does not start a strike.
	/// </summary>
	public static bool TryCheckStrikeReady(out string reason)
	{
		MortarModStatus status = Status;
		if (status != MortarModStatus.Ready)
		{
			reason = MortarStrikeMessages.GetStatusReasonCode(status);
			return false;
		}

		ArtilleryShellingControllerServer controller = ArtilleryShellingControllerServer.Instance;
		if (controller == null)
		{
			reason = MortarStrikeMessages.NoArtillery;
			return false;
		}

		try
		{
			if ((bool)s_canStrikeNow.Invoke(null, new object[] { controller }))
			{
				reason = string.Empty;
				return true;
			}

			reason = (bool)s_isBusy.Invoke(null, new object[] { controller })
				? MortarStrikeMessages.Busy
				: MortarStrikeMessages.NotReady;
			return false;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning(
				$"TSC Mortar ready check failed. {Unwrap(ex).Message}");
			reason = MortarStrikeMessages.Failed;
			return false;
		}
	}

	/// <summary>
	/// Starts one Mortar strike at the position. Call this only on the raid
	/// authority. A Fika client sends its request to the host through TSC.
	/// </summary>
	public static bool TryCallStrike(Vector3 position, out string reason)
	{
		if (!TryCheckStrikeReady(out reason))
		{
			return false;
		}

		try
		{
			bool started = (bool)s_tryCallStrike.Invoke(null, new object[] { position, StrikeReason, null });
			reason = started ? string.Empty : MortarStrikeMessages.Rejected;
			if (started)
			{
				FireSupportPlugin.LogSource?.LogInfo($"TSC Mortar strike started at {position}.");
			}
			else
			{
				FireSupportPlugin.LogSource?.LogWarning(
					$"TSC Mortar strike at {position} was not accepted by Mortar Strikes. See the Mortar log for the map reason.");
			}

			return started;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning(
				$"TSC Mortar strike failed. {Unwrap(ex).Message}");
			reason = MortarStrikeMessages.Failed;
			return false;
		}
	}

	private static MortarModStatus ResolveStatus(out string version)
	{
		version = string.Empty;
		if (!Chainloader.PluginInfos.TryGetValue(MortarGuid, out PluginInfo mortar) ||
		    mortar == null ||
		    mortar.Instance == null)
		{
			return MortarModStatus.NotInstalled;
		}

		Version installed = mortar.Metadata?.Version;
		version = installed?.ToString() ?? "unknown";
		if (installed == null ||
		    installed < MinimumVersion ||
		    !TryResolveApi(mortar.Instance.GetType().Assembly))
		{
			return MortarModStatus.TooOld;
		}

		if (Chainloader.PluginInfos.ContainsKey(FikaGuid) &&
		    !Chainloader.PluginInfos.ContainsKey(MortarFikaGuid))
		{
			return MortarModStatus.FikaAddonMissing;
		}

		return MortarModStatus.Ready;
	}

	private static bool TryResolveApi(Assembly assembly)
	{
		if (assembly == null)
		{
			return false;
		}

		if (ReferenceEquals(assembly, s_resolvedAssembly))
		{
			return s_tryCallStrike != null;
		}

		s_resolvedAssembly = assembly;
		s_tryCallStrike = null;
		s_canStrikeNow = null;
		s_isBusy = null;
		try
		{
			Type strikeService = assembly.GetType("Mortar.StrikeService", throwOnError: false);
			if (strikeService == null)
			{
				return false;
			}

			const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
			MethodInfo tryCallStrike = strikeService.GetMethod(
				"TryCallStrike", flags, null, new[] { typeof(Vector3), typeof(string), typeof(IPlayer) }, null);
			MethodInfo canStrikeNow = strikeService.GetMethod(
				"CanStrikeNow", flags, null, new[] { typeof(ArtilleryShellingControllerServer) }, null);
			MethodInfo isBusy = strikeService.GetMethod(
				"IsBusy", flags, null, new[] { typeof(ArtilleryShellingControllerServer) }, null);
			if (tryCallStrike?.ReturnType != typeof(bool) ||
			    canStrikeNow?.ReturnType != typeof(bool) ||
			    isBusy?.ReturnType != typeof(bool))
			{
				return false;
			}

			s_tryCallStrike = tryCallStrike;
			s_canStrikeNow = canStrikeNow;
			s_isBusy = isBusy;
			return true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning(
				$"TSC could not read the Mortar Strikes API. {Unwrap(ex).Message}");
			return false;
		}
	}

	private static Exception Unwrap(Exception ex)
	{
		return ex is TargetInvocationException { InnerException: not null } invocation
			? invocation.InnerException
			: ex;
	}
}
