using BepInEx;
using BepInEx.Bootstrap;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System;
using System.Reflection;
using Version = System.Version;

namespace SamSWAT.FireSupport.ArysReloaded.Integration;

/// <summary>
/// Optional link to the TSC HH-60 add-on (local.tsc.hh60visual). TSC has no build
/// reference to the add-on, and the add-on depends on TSC, so TSC finds the
/// add-on's public API at run time. The covered extraction (the Escort service
/// key) is a normal UH-60 extraction with the request type Escort; the add-on
/// sees that type on the helicopter and its door gunners cover the pickup.
/// TSC only asks the add-on if it can cover a pickup in this raid now.
/// Without the add-on, TSC loads and runs; only the covered extraction stays locked.
/// </summary>
public static class EscortBridge
{
	public const string AddonGuid = "local.tsc.hh60visual";
	public const string ApiTypeName = "TscHh60Visual.TscEscortApi";

	/// <summary>API version 2 adds CanCoverExtraction (add-on 0.12.0).</summary>
	public const int MinimumApiVersion = 2;

	public static readonly Version MinimumVersion = new(0, 12, 0);

	private static Assembly s_resolvedAssembly;
	private static MethodInfo s_canCoverExtraction;
	private static EscortAddonStatus? s_loggedStatus;

	public static EscortAddonStatus Status
	{
		get
		{
			EscortAddonStatus status = ResolveStatus(out string version);
			if (s_loggedStatus != status)
			{
				s_loggedStatus = status;
				FireSupportPlugin.LogSource?.LogInfo(status == EscortAddonStatus.Ready
					? $"TSC covered extraction link ready: TSC HH-60 add-on {version}."
					: $"TSC covered extraction link unavailable: {status}. {EscortServiceMessages.GetStatusRestriction(status)}");
			}

			return status;
		}
	}

	public static bool IsReady => Status == EscortAddonStatus.Ready;

	/// <summary>
	/// Asks the add-on if its door gunners can cover a pickup in this raid now.
	/// The detail is the add-on's own sentence (for example: the raid is not
	/// yours to host, or the door gun cover is off in its settings).
	/// </summary>
	public static bool TryCheckReady(out string reason, out string detail)
	{
		detail = string.Empty;
		EscortAddonStatus status = Status;
		if (status != EscortAddonStatus.Ready)
		{
			reason = EscortServiceMessages.GetStatusReasonCode(status);
			return false;
		}

		try
		{
			object[] arguments = { null };
			if ((bool)s_canCoverExtraction.Invoke(null, arguments))
			{
				reason = string.Empty;
				return true;
			}

			detail = arguments[0] as string ?? string.Empty;
			reason = EscortServiceMessages.Refused;
			return false;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC covered extraction check failed. {Unwrap(ex).Message}");
			reason = EscortServiceMessages.Failed;
			return false;
		}
	}

	private static EscortAddonStatus ResolveStatus(out string version)
	{
		version = string.Empty;
		if (!Chainloader.PluginInfos.TryGetValue(AddonGuid, out PluginInfo addon) ||
		    addon == null ||
		    addon.Instance == null)
		{
			return EscortAddonStatus.NotInstalled;
		}

		Version installed = addon.Metadata?.Version;
		version = installed?.ToString() ?? "unknown";
		return installed == null ||
		       installed < MinimumVersion ||
		       !TryResolveApi(addon.Instance.GetType().Assembly)
			? EscortAddonStatus.TooOld
			: EscortAddonStatus.Ready;
	}

	private static bool TryResolveApi(Assembly assembly)
	{
		if (assembly == null)
		{
			return false;
		}

		if (ReferenceEquals(assembly, s_resolvedAssembly))
		{
			return s_canCoverExtraction != null;
		}

		s_resolvedAssembly = assembly;
		s_canCoverExtraction = null;
		try
		{
			Type api = assembly.GetType(ApiTypeName, throwOnError: false);
			if (api == null)
			{
				return false;
			}

			const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
			FieldInfo version = api.GetField("Version", flags);
			if (version == null || !version.IsLiteral || version.FieldType != typeof(int) ||
			    (int)version.GetRawConstantValue() < MinimumApiVersion)
			{
				return false;
			}

			Type outString = typeof(string).MakeByRefType();
			MethodInfo canCoverExtraction = api.GetMethod(
				"CanCoverExtraction", flags, null, new[] { outString }, null);
			if (canCoverExtraction?.ReturnType != typeof(bool))
			{
				return false;
			}

			s_canCoverExtraction = canCoverExtraction;
			return true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC could not read the HH-60 add-on API. {Unwrap(ex).Message}");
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
