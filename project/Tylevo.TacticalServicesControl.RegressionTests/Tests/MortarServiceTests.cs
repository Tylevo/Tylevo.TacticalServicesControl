using Fika.Core.Networking.LiteNetLib.Utils;
using SamSWAT.FireSupport.ArysReloaded;
using SamSWAT.FireSupport.ArysReloaded.Fika;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Text.Json;

/// <summary>
/// The Mortar strike service: an optional link to Mortar Strikes 1.1.0 by harmonyzt.
/// The game-side code builds only on the PC, so its wiring is checked in the source text.
/// </summary>
internal static class MortarServiceTests
{
	private static readonly JsonSerializerOptions s_json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

	[RegressionTest]
	private static void MortarHasItsOwnWireValueKeyAndFireSupportFamily()
	{
		AssertEx.Equal(14, (int)ESupportType.Mortar);
		AssertEx.Equal("Mortar", ServicePaymentPolicy.GetServiceKey(ESupportType.Mortar));
		AssertEx.True(FireSupportPurchaseHistory.IsKnownService("Mortar"));
		AssertEx.Equal(ESupportType.Strafe, FireSupportDeploymentSelection.GetServiceFamily(ESupportType.Mortar));
		AssertEx.Equal(ESupportType.Strafe, FireSupportDeploymentSelection.GetServiceFamily(ESupportType.DoubleStrafe));
		AssertEx.Equal(ESupportType.Uav, FireSupportDeploymentSelection.GetServiceFamily(ESupportType.FocusedSweep));
	}

	[RegressionTest]
	private static void FreshServerConfigPricesTheMortarAt200kAndTurnsItOn()
	{
		using var rig = new ServerConfigTestRig();
		foreach (RaidOpsFireSupportServerConfig config in new[] { rig.Service.GetConfigSnapshot(), rig.ReadDisk() })
		{
			AssertEx.Equal(200000, config.Prices["Mortar"]);
			AssertEx.True(config.Enabled["Mortar"]);
			AssertEx.Equal("Inherit", config.ServiceCurrencies["Mortar"]);
		}
	}

	[RegressionTest]
	private static void OlderConfigFilesGainTheMortarDefaultsAndKeepTheirOwnValues()
	{
		using var rig = new ServerConfigTestRig();
		RaidOpsFireSupportServerConfig existing = ReadSchemaThree();
		AssertEx.False(existing.Prices.ContainsKey("Mortar"));
		existing.Prices["A10"] = 123456;
		existing.Enabled["DoublePass"] = false;
		rig.WriteDisk(existing);
		rig.Service.Initialize(Directory.GetParent(Path.GetDirectoryName(rig.ConfigPath)!)!.FullName);
		AssertEx.True(rig.Service.TryReloadConfig(out RaidOpsFireSupportServerConfig loaded, out string error), error);
		foreach (RaidOpsFireSupportServerConfig config in new[] { loaded, rig.ReadDisk() })
		{
			AssertEx.Equal(200000, config.Prices["Mortar"]);
			AssertEx.True(config.Enabled["Mortar"]);
			AssertEx.Equal("Inherit", config.ServiceCurrencies["Mortar"]);
			AssertEx.Equal(123456, config.Prices["A10"]);
			AssertEx.False(config.Enabled["DoublePass"]);
		}
	}

	[RegressionTest]
	private static void EveryBuiltInPresetPricesTheMortar()
	{
		using var rig = new ServerConfigTestRig();
		var expected = new Dictionary<string, (int Price, string Currency)>
		{
			["balanced"] = (200000, "Inherit"),
			["casual"] = (100000, "Inherit"),
			["hardcore"] = (600000, "Inherit"),
			["barter"] = (2, "GP"),
			["classic"] = (200000, "Inherit")
		};
		foreach (FireSupportPreset preset in rig.Service.GetPresets().Presets)
		{
			(int price, string currency) = expected[preset.Id];
			AssertEx.Equal(JsonSerializer.Serialize(price, s_json), JsonSerializer.Serialize(preset.Settings["prices.Mortar"], s_json), preset.Id);
			AssertEx.Equal(currency, (string)preset.Settings["serviceCurrencies.Mortar"], preset.Id);
			AssertEx.True((bool)preset.Settings["enabled.Mortar"], preset.Id);
		}
	}

	[RegressionTest]
	private static void SettingsPacketCarriesTheMortarPriceCurrencyAndSwitch()
	{
		var expected = new FireSupportSettingsPacket
		{
			PaymentCurrency = PaymentCurrency.EUR,
			MortarCostRoubles = 200000,
			EnableMortar = true,
			ServiceCurrencies = new() { ["Mortar"] = "GP", ["A10"] = "USD" }
		};
		var writer = new NetDataWriter();
		expected.Serialize(writer);
		var actual = new FireSupportSettingsPacket();
		var reader = new NetDataReader(writer.ToArray());
		actual.Deserialize(reader);
		AssertEx.Equal(0, reader.AvailableBytes);
		AssertEx.Equal(200000, actual.MortarCostRoubles);
		AssertEx.True(actual.EnableMortar);
		AssertEx.Equal("GP", actual.ServiceCurrencies["Mortar"]);
		AssertEx.Equal("USD", actual.ServiceCurrencies["A10"]);
		AssertEx.Equal("EUR", actual.ServiceCurrencies["Uav"]);
		AssertEx.Equal(FireSupportServiceSemantics.CurrentVersion, actual.ServiceSemanticsVersion);
		AssertEx.True(FireSupportServiceSemantics.SupportsServiceCurrencies(actual.ServiceSemanticsVersion));
		AssertEx.True(FireSupportServiceSemantics.SupportsMortar(actual.ServiceSemanticsVersion));

		var disabled = new FireSupportSettingsPacket { MortarCostRoubles = 5, EnableMortar = false };
		writer = new NetDataWriter();
		disabled.Serialize(writer);
		actual = new FireSupportSettingsPacket();
		actual.Deserialize(new NetDataReader(writer.ToArray()));
		AssertEx.False(actual.EnableMortar);
		AssertEx.Equal(5, actual.MortarCostRoubles);
	}

	[RegressionTest]
	private static void VersionThreeHostSettingsReadAsLockedWithoutMortar()
	{
		var olderHost = new FireSupportSettingsPacket
		{
			ServiceSemanticsVersion = FireSupportServiceSemantics.ServiceCurrencyVersion,
			MortarCostRoubles = 999,
			EnableMortar = true
		};
		var writer = new NetDataWriter();
		olderHost.Serialize(writer);
		var withMortarTail = new FireSupportSettingsPacket();
		writer = new NetDataWriter();
		withMortarTail.Serialize(writer);
		int currentLength = writer.Length;
		writer = new NetDataWriter();
		olderHost.Serialize(writer);
		AssertEx.Equal(currentLength - FireSupportSettingsPacket.MortarTailBytes, writer.Length,
			"A version 3 writer must not write the Mortar tail.");

		var actual = new FireSupportSettingsPacket();
		var reader = new NetDataReader(writer.ToArray());
		actual.Deserialize(reader);
		AssertEx.Equal(0, reader.AvailableBytes);
		AssertEx.False(actual.EnableMortar);
		AssertEx.Equal(0, actual.MortarCostRoubles);
		AssertEx.Equal(FireSupportServiceSemantics.LegacyVersion, actual.ServiceSemanticsVersion,
			"Peers with different TSC versions stay locked, as before.");
	}

	[RegressionTest]
	private static void MortarNeedsAVersionFourPeerAndOtherServicesKeepTheirRules()
	{
		AssertEx.Equal(4, FireSupportServiceSemantics.CurrentVersion);
		AssertEx.False(FireSupportServiceSemantics.CanExecute(ESupportType.Mortar, FireSupportServiceSemantics.ServiceCurrencyVersion));
		AssertEx.False(FireSupportServiceSemantics.CanExecute(ESupportType.Mortar, FireSupportServiceSemantics.LegacyVersion));
		AssertEx.True(FireSupportServiceSemantics.CanExecute(ESupportType.Mortar, FireSupportServiceSemantics.MortarVersion));
		AssertEx.True(FireSupportServiceSemantics.CanExecute(ESupportType.Strafe, FireSupportServiceSemantics.LegacyVersion));
		AssertEx.False(FireSupportServiceSemantics.SupportsServiceCurrencies(FireSupportServiceSemantics.ServiceCurrencyVersion));
		AssertEx.True(FireSupportServiceSemantics.SupportsServiceCurrencies(FireSupportServiceSemantics.CurrentVersion));
	}

	[RegressionTest]
	private static void EveryMortarReasonHasPlayerText()
	{
		string fallback = MortarStrikeMessages.DescribeFailure("SomethingElse");
		foreach (string reason in new[]
		         {
			         MortarStrikeMessages.NotInstalled, MortarStrikeMessages.TooOld, MortarStrikeMessages.FikaAddonMissing,
			         MortarStrikeMessages.NoArtillery, MortarStrikeMessages.Busy, MortarStrikeMessages.NotReady,
			         MortarStrikeMessages.Rejected, MortarStrikeMessages.HostTooOld, MortarStrikeMessages.ServiceDisabled
		         })
		{
			AssertEx.False(MortarStrikeMessages.DescribeFailure(reason) == fallback, reason);
		}

		foreach (MortarModStatus status in Enum.GetValues<MortarModStatus>())
		{
			bool ready = status == MortarModStatus.Ready;
			AssertEx.Equal(ready, MortarStrikeMessages.GetStatusReasonCode(status).Length == 0, status.ToString());
			AssertEx.Equal(ready, MortarStrikeMessages.GetStatusRestriction(status).Length == 0, status.ToString());
			AssertEx.Equal(ready, MortarStrikeMessages.GetStatusShort(status).Length == 0, status.ToString());
		}
	}

	[RegressionTest]
	private static void MortarIsAnOptionalDependencyFoundAtRunTime()
	{
		AssertEx.Contains(
			"[BepInDependency(Integration.MortarBridge.MortarGuid, BepInDependency.DependencyFlags.SoftDependency)]",
			ReadSource("SamSWAT.FireSupport/FireSupportPlugin.cs"));
		AssertEx.False(ReadSource("SamSWAT.FireSupport/SamSWAT.FireSupport.Core.csproj").Contains("Mortar", StringComparison.OrdinalIgnoreCase),
			"TSC must not reference the Mortar assembly at build time.");
		string bridge = ReadSource("SamSWAT.FireSupport/Integration/MortarBridge.cs");
		AssertEx.Contains("public const string MortarGuid = \"com.harmonyzt.mortar\";", bridge);
		AssertEx.Contains("public const string MortarFikaGuid = \"com.harmonyzt.Mortar.Fika\";", bridge);
		AssertEx.Contains("assembly.GetType(\"Mortar.StrikeService\", throwOnError: false)", bridge);
		AssertEx.Contains("Chainloader.PluginInfos", bridge);
		AssertEx.False(bridge.Contains("using Mortar", StringComparison.Ordinal));
	}

	[RegressionTest]
	private static void OnlyTheRaidAuthorityCallsMortar()
	{
		string fika = ReadSource("SamSWAT.FireSupport.Fika.Interop/FikaIntegration.cs");
		AssertEx.Contains("supportType == ESupportType.Mortar;", Member(fika, "private static bool IsSupportedNetworkType("));
		string execute = Member(fika, "private static async UniTask<AuthorityOutcome> ExecuteAuthorityRequestAsync(");
		int check = execute.IndexOf("MortarBridge.TryCheckStrikeReady(out string mortarReason)", StringComparison.Ordinal);
		int serviceSwitch = execute.IndexOf("IsServiceEnabledForAuthority(request.SupportType)", StringComparison.Ordinal);
		int run = execute.IndexOf("ExecuteSupportCore(", StringComparison.Ordinal);
		AssertEx.True(check >= 0 && serviceSwitch > check && run > serviceSwitch,
			"The host must check Mortar before the service switch and before it starts the strike.");
		AssertEx.Contains("EnableMortar = FireSupportServiceAvailability.IsServiceEnabledForAuthority(ESupportType.Mortar)",
			Member(fika, "private static FireSupportSettingsPacket BuildHostSettingsPacket("));
		AssertEx.Contains("FireSupportServiceSemantics.SupportsMortar(packet.ServiceSemanticsVersion)",
			Member(fika, "private static void ApplyHostAuthority("));

		string runtime = Member(ReadSource("SamSWAT.FireSupport/Unity/FireSupportRuntime.cs"), "public static async UniTask<bool> TryProcessRequest(");
		AssertEx.Contains("return visualOnly || Integration.MortarBridge.TryCallStrike(position, out _);", runtime);

		string service = ReadSource("SamSWAT.FireSupport/Unity/Vehicles/MortarStrikeService.cs");
		int clientGuard = service.IndexOf("FireSupportServerConfigClient.IsFikaClientHostAuthorityActive", StringComparison.Ordinal);
		int readyCheck = service.IndexOf("MortarBridge.TryCheckStrikeReady(", StringComparison.Ordinal);
		int pay = service.IndexOf("FireSupportPayment.TryPayForDeploymentAsync(", StringComparison.Ordinal);
		AssertEx.True(clientGuard >= 0 && readyCheck > clientGuard && pay > readyCheck,
			"A solo player or host checks Mortar before marking and paying. A Fika client does not.");
		string dispatch = Member(service, "private static async UniTask<FireSupportNetworkRequestResult> DispatchStrike(");
		int network = dispatch.IndexOf("FireSupportNetworking.TryHandleSupportRequestAsync(", StringComparison.Ordinal);
		int local = dispatch.IndexOf("MortarBridge.TryCallStrike(", StringComparison.Ordinal);
		AssertEx.True(network >= 0 && local > network, "Fika raids must send the strike to the host first.");
		string confirm = Member(service, "private async UniTaskVoid ConfirmRequest(");
		int failed = confirm.IndexOf("await RestoreFailedDispatch(authorizationUse, consumedBaseRequest, result);", StringComparison.Ordinal);
		int commit = confirm.IndexOf("FireSupportPayment.CommitConsumedAuthorization(authorizationUse);", StringComparison.Ordinal);
		AssertEx.True(failed >= 0 && commit > failed, "A strike that does not start returns the authorization.");
		AssertEx.Contains("RefundConsumedAuthorizationAsync(authorizationUse)", service);
	}

	[RegressionTest]
	private static void PhoneAndStoreShowTheMortarAsAFireSupportService()
	{
		AssertEx.Contains("new MortarStrikeService(", ReadSource("SamSWAT.FireSupport/Unity/FireSupportController.cs"));
		string native = ReadSource("SamSWAT.FireSupport/Unity/UavPhoneScreenRenderer.Native.cs");
		AssertEx.Contains("new[] { ESupportType.Strafe, ESupportType.DoubleStrafe, ESupportType.Mortar }", native);
		AssertEx.Contains("ESupportType.Mortar => \"mortar_strike\"", native);
		string device = ReadSource("SamSWAT.FireSupport/Unity/UavDeviceController.cs");
		AssertEx.Contains("ESupportType.Strafe when threePressed => ESupportType.Mortar,", device);
		AssertEx.Contains("SelectSupportType(extraSupportType);", device);
		AssertEx.Contains("ESupportType.Mortar,", Member(ReadSource("SamSWAT.FireSupport/Unity/FireSupportDeployMenu.cs"),
			"private static readonly ESupportType[] s_displayOrder ="));
		AssertEx.Contains("ESupportType.Mortar => \"mortar_strike\"", ReadSource("SamSWAT.FireSupport/Unity/MainMenuPurchaseController.View.cs"));
		foreach (string variant in new[] { "neutral_512", "amber_512", "mask_512" })
		{
			byte[] png = File.ReadAllBytes(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "SamSWAT.FireSupport",
				"CopyToOutput", "assets", "content", "ui", "phone", "icons", variant, "mortar_strike.png"));
			AssertEx.True(png.Length > 24 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G', variant);
			int width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
			int height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
			AssertEx.Equal(512, width, variant);
			AssertEx.Equal(512, height, variant);
		}

		AssertEx.Contains("[\"Mortar\", \"fire\"]", ReadSource("SamSWAT.FireSupport.Server/CopyToOutput/web/presets.mjs"));
		AssertEx.Contains("pattern: /mortar/i", ReadSource("SamSWAT.FireSupport.Server/CopyToOutput/web/app.mjs"));
	}

	private static RaidOpsFireSupportServerConfig ReadSchemaThree()
	{
		string path = Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "SamSWAT.FireSupport.Server", "ConfigSources", "tsc-config.schema3.json");
		RaidOpsFireSupportServerConfig config = JsonSerializer.Deserialize<RaidOpsFireSupportServerConfig>(File.ReadAllText(path), s_json)!;
		foreach (string service in config.Prices.Keys) config.ServiceCurrencies.TryAdd(service, "Inherit");
		return config;
	}

	private static string ReadSource(string relative) =>
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", relative));

	private static string Member(string source, string marker)
	{
		int start = source.IndexOf(marker, StringComparison.Ordinal);
		AssertEx.True(start >= 0, $"Missing member {marker}");
		int brace = source.IndexOf('{', start);
		int depth = 1;
		for (int index = brace + 1; index < source.Length; index++)
		{
			if (source[index] == '{') depth++;
			if (source[index] == '}' && --depth == 0) return source[start..(index + 1)];
		}

		throw new RegressionAssertionException($"Unterminated member {marker}");
	}
}
