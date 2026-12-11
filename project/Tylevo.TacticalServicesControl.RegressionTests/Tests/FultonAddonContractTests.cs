using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// The Fulton Skyhook is an optional add-on (project/Tylevo.TacticalServicesControl.Fulton). TSC has the
/// card, its price and its payment, and asks the add-on for the rest only through FultonBridge. Without
/// the add-on, or with one from another TSC build, TSC runs and the Fulton card stays locked.
/// </summary>
internal static class FultonAddonContractTests
{
	private const string CoreRoot = "project/SamSWAT.FireSupport";
	private const string AddonRoot = "project/Tylevo.TacticalServicesControl.Fulton";

	[RegressionTest]
	private static void TscHasNoFultonPickupCode()
	{
		var declaration = new Regex(@"^\s*(?:(?:public|internal|private|protected|static|sealed|abstract|readonly|partial)\s+)*(?:class|struct|enum|interface|record)\s+(Fulton\w*)",
			RegexOptions.Multiline);
		var addonTypes = new HashSet<string>(StringComparer.Ordinal);
		foreach (string file in SourceFiles(AddonRoot))
		{
			foreach (Match match in declaration.Matches(File.ReadAllText(file)))
			{
				addonTypes.Add(match.Groups[1].Value);
			}
		}

		var coreTypes = new HashSet<string>(StringComparer.Ordinal);
		List<string> coreFiles = SourceFiles(CoreRoot).ToList();
		foreach (string file in coreFiles)
		{
			foreach (Match match in declaration.Matches(File.ReadAllText(file)))
			{
				coreTypes.Add(match.Groups[1].Value);
			}
		}

		AssertEx.True(addonTypes.Contains("FultonService") && addonTypes.Contains("FultonSequence") && addonTypes.Contains("FultonSettings"),
			"the pickup, its sequence and its settings are in the add-on");
		foreach (string shared in addonTypes.Intersect(coreTypes))
		{
			AssertEx.True(false, $"{shared} is declared in both TSC and the add-on");
		}

		foreach (string file in coreFiles)
		{
			string code = string.Join("\n", File.ReadAllLines(file).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
			foreach (string type in addonTypes)
			{
				AssertEx.False(Regex.IsMatch(code, $@"\b{type}\b"), $"{Path.GetFileName(file)} uses the add-on's {type}");
			}
		}
	}

	[RegressionTest]
	private static void TscAsksTheAddonOnlyThroughTheBridge()
	{
		AssertEx.Contains("if (FultonBridge.TryCreateService(out FireSupportService fulton))", Read(CoreRoot + "/Unity/FireSupportController.cs"));
		string availability = Read(CoreRoot + "/Unity/FireSupportServiceAvailability.cs");
		AssertEx.Contains("return FultonBridge.RestrictionReason;", availability, "checked before any purchase or deployment can charge");
		AssertEx.Contains("return FultonBridge.RestrictionStatus;", availability);
		AssertEx.Contains("ESupportType.Fulton => _serverFultonEnabled ?? FultonBridge.ConfiguredEnabled,", availability);
		AssertEx.Contains("ESupportType.Fulton => FultonBridge.ConfiguredCost,", Read(CoreRoot + "/Unity/FireSupportPayment.cs"));
		AssertEx.Contains("GetEnabled(snapshot, key, FultonBridge.ConfiguredEnabled)", Read(CoreRoot + "/Unity/FireSupportServerConfigClient.cs"));
		AssertEx.Contains("FultonBridge.ResetForRaidBoundary(\"raid disposed\");", Read(CoreRoot + "/Patches/GameWorldDisposePatch.cs"));

		string bridge = Read(CoreRoot + "/Integration/FultonBridge.cs");
		AssertEx.Contains("if (!string.Equals(builtForTscVersion, ModMetadata.VERSION, StringComparison.Ordinal))", bridge,
			"an add-on from another TSC build is refused");
		AssertEx.Contains("return FultonAddonMessages.GetStatusRestriction(s_status);", bridge, "no add-on: the card is locked");
		AssertEx.Contains("\"The TSC Fulton add-on did not answer.\"", bridge, "an add-on that fails locks the card too");

		string plugin = Read(CoreRoot + "/FireSupportPlugin.cs");
		AssertEx.False(plugin.Contains("Fulton", StringComparison.Ordinal), "TSC starts nothing of the Fulton");
		string csproj = Read(CoreRoot + "/SamSWAT.FireSupport.Core.csproj");
		AssertEx.Contains("<InternalsVisibleTo Include=\"Tylevo.TacticalServicesControl.Fulton\" />", csproj);
		AssertEx.False(csproj.Contains("ProjectReference", StringComparison.Ordinal), "TSC does not build against the add-on");
	}

	[RegressionTest]
	private static void TheAddonRegistersFirstAndStopsWhenTscRefusesIt()
	{
		string plugin = Read(AddonRoot + "/FultonAddonPlugin.cs");
		AssertEx.Contains("[BepInPlugin(FultonBridge.AddonGuid, \"Tylevo-TacticalServicesControl-Fulton\", ModMetadata.VERSION)]", plugin);
		AssertEx.Contains("[BepInDependency(\"com.tylevo.tacticalservicescontrol\")]", plugin, "loads after TSC, and not without it");
		AssertBefore(plugin, "if (!FultonBridge.Register(new FultonAddonApi(), global::SamSWAT.FireSupport.ArysReloaded.ModMetadata.VERSION))",
			"FultonSettings.Initialize(Config);");
		AssertBefore(plugin, "FultonSettings.Initialize(Config);", "new PatchManager(this, true).EnablePatches();");
		string refused = Between(plugin, "if (!FultonBridge.Register(", "FultonSettings.Initialize(Config);");
		AssertEx.Contains("return;", refused, "a refused build starts no settings, patches or tools");

		string csproj = Read(AddonRoot + "/Tylevo.TacticalServicesControl.Fulton.csproj");
		AssertEx.Contains("<AssemblyName>Tylevo.TacticalServicesControl.Fulton</AssemblyName>", csproj);
		AssertEx.Contains("<ProjectReference Include=\"..\\SamSWAT.FireSupport\\SamSWAT.FireSupport.Core.csproj\">", csproj);
		AssertEx.Contains("Tylevo.TacticalServicesControl.Fulton.csproj", Read("SamSWAT.FireSupport.ArysReloaded.sln"),
			"the Workshop builds the add-on with the TSC solution");

		foreach (string file in new[] { "/Fulton/FultonPropLibrary.cs", "/Fulton/FultonKitIcon.cs" })
		{
			string source = Read(AddonRoot + file);
			AssertEx.Contains("FultonAddonPlugin.Directory ?? string.Empty", source, "the props come from the add-on's own folder");
			AssertEx.False(source.Contains("FireSupportPlugin.Directory", StringComparison.Ordinal), file);
		}
	}

	[RegressionTest]
	private static void TheCardIsLockedWithoutTheAddon()
	{
		AssertEx.Equal("Fulton Skyhook needs the TSC Fulton add-on.", FultonAddonMessages.GetStatusRestriction(FultonAddonStatus.NotInstalled));
		AssertEx.Contains("this TSC build", FultonAddonMessages.GetStatusRestriction(FultonAddonStatus.WrongVersion));
		AssertEx.Equal(string.Empty, FultonAddonMessages.GetStatusRestriction(FultonAddonStatus.Ready));
		foreach (FultonAddonStatus status in new[] { FultonAddonStatus.NotInstalled, FultonAddonStatus.WrongVersion })
		{
			string text = FultonAddonMessages.GetStatusShort(status);
			AssertEx.True(text.Length is > 0 and <= 20 && text == text.ToUpperInvariant(), $"short status '{text}' fits a store row");
		}

		AssertEx.Equal(string.Empty, FultonAddonMessages.GetStatusShort(FultonAddonStatus.Ready));
		AssertEx.Equal(18, (int)ESupportType.Fulton);
	}

	[RegressionTest]
	private static void TheAddonInstallsInItsOwnFolderAndTscsPackageHasNoneOfItsFiles()
	{
		string root = PilotPolicyTestFixture.RepositoryRoot;
		using JsonDocument list = JsonDocument.Parse(Read(AddonRoot + "/package-files.json"));
		JsonElement mirror = list.RootElement.GetProperty("mirror");
		AssertEx.Equal("BepInEx/plugins/Tylevo.TacticalServicesControl.Fulton", list.RootElement.GetProperty("installRoot").GetString());
		AssertEx.Equal(AddonRoot + "/CopyToOutput", mirror.GetProperty("source").GetString());
		string[] listed = mirror.GetProperty("files").EnumerateArray().Select(file => file.GetString() ?? string.Empty)
			.OrderBy(name => name, StringComparer.Ordinal).ToArray();
		string copy = Path.Combine(root, "project", "Tylevo.TacticalServicesControl.Fulton", "CopyToOutput");
		string[] present = Directory.GetFiles(copy, "*", SearchOption.AllDirectories)
			.Select(path => Path.GetRelativePath(copy, path).Replace('\\', '/'))
			.OrderBy(name => name, StringComparer.Ordinal).ToArray();
		AssertEx.SequenceEqual(present, listed, "every add-on file is listed, and every listed file exists");
		AssertEx.True(listed.Contains("assets/content/fulton/fulton_props.json"), "the props");
		AssertEx.Equal("BepInEx/plugins/Tylevo.TacticalServicesControl.Fulton/Tylevo.TacticalServicesControl.Fulton.dll",
			list.RootElement.GetProperty("buildArtifact").GetProperty("destination").GetString());

		string allowlist = Read("tools/package-layout.allowlist.json");
		AssertEx.False(allowlist.Contains("assets/content/fulton/", StringComparison.Ordinal), "TSC's own package has no add-on files");
		AssertEx.False(allowlist.Contains("Tylevo.TacticalServicesControl.Fulton", StringComparison.Ordinal), "nor the add-on's DLL");
		foreach (string card in new[]
		         {
			         "assets/content/ui/phone/icons/neutral_512/fulton.png", "assets/content/ui/phone/icons/amber_512/fulton.png",
			         "assets/content/ui/phone/icons/mask_512/fulton.png", "assets/content/ui/pilot-services/fulton-detail.png"
		         })
		{
			AssertEx.Contains($"\"{card}\"", allowlist, "the card's pictures are TSC's: the card shows without the add-on");
			AssertEx.True(File.Exists(Path.Combine(root, "project", "SamSWAT.FireSupport", "CopyToOutput", card.Replace('/', Path.DirectorySeparatorChar))), card);
		}

		AssertEx.False(Directory.Exists(Path.Combine(root, "project", "SamSWAT.FireSupport", "CopyToOutput", "assets", "content", "fulton")),
			"TSC's plugin folder gets no Fulton props");
	}

	[RegressionTest]
	private static void WithoutTheAddonNoFultonShows()
	{
		string bridge = Read(CoreRoot + "/Integration/FultonBridge.cs");
		AssertEx.Contains("public static bool IsInstalled => s_status != FultonAddonStatus.NotInstalled;", bridge);
		const string check = "Integration.FultonBridge.IsInstalled";
		string native = Read(CoreRoot + "/Unity/UavPhoneScreenRenderer.Native.cs");
		AssertEx.Contains("ESupportType.Extract => " + check, native, "the phone's fourth helicopter card");
		AssertEx.Contains(check + " ? \"Helicopter, cargo, cover\\nor Fulton balloon pickup\"", native, "the family card text");
		AssertEx.Contains("fourPressed && " + check, Read(CoreRoot + "/Unity/UavDeviceController.cs"), "the 4 key");
		AssertEx.Contains("type == ESupportType.Fulton && !" + check, Read(CoreRoot + "/Unity/FireSupportDeployMenu.cs"), "the deploy list");
		AssertEx.Contains("service.Type != ESupportType.Fulton || " + check, Read(CoreRoot + "/Unity/MainMenuPurchaseController.cs"),
			"the main menu store row");
		AssertEx.Contains("ServiceDescriptor[] services = VisibleServices();", Read(CoreRoot + "/Unity/MainMenuPurchaseController.View.cs"));

		// The dashboard shows Fulton fields only when the add-on's kit file is in TSC's server folder.
		string dashboard = Read("project/SamSWAT.FireSupport.Server/FireSupportServerConfigService.cs");
		AssertEx.Contains("FultonAddonInstalled = File.Exists(IOPath.Combine(pathToMod, \"db\", \"CustomItems\", \"FultonKit.json\"));", dashboard);
		AssertEx.Contains("if (s_hideFultonFields && IsFultonSetting(path))", dashboard);
		AssertEx.Contains("GetDashboardSchema() => BuildDashboardSchema(hideFultonFields: !FultonAddonInstalled);", dashboard,
			"one field list for the page, the built-in presets and both preset checks");
		AssertEx.Contains("FireSupportServerConfigService.IsFultonSetting(setting.Name)", Read("project/SamSWAT.FireSupport.Server/FireSupportPresetStore.cs"),
			"an old preset with Fulton values still loads; the values are left out");

		// A Workshop install of TSC does not install the add-on.
		string workshop = Read(".workshop/mod.json");
		AssertEx.False(workshop.Contains("Tylevo.TacticalServicesControl.Fulton", StringComparison.Ordinal), "TSC's install list has no Fulton add-on file");
		AssertEx.False(workshop.Contains("FultonKit.json", StringComparison.Ordinal) || workshop.Contains("pilot_fulton_kit.json", StringComparison.Ordinal),
			"TSC's install list has no Fulton kit file");
	}

	private static IEnumerable<string> SourceFiles(string relativeRoot)
	{
		string folder = Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relativeRoot.Replace('/', Path.DirectorySeparatorChar));
		return Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Where(path =>
		{
			string relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
			return !relative.StartsWith("bin/", StringComparison.Ordinal) && !relative.StartsWith("obj/", StringComparison.Ordinal) &&
			       !relative.StartsWith("Build/", StringComparison.Ordinal);
		});
	}

	private static void AssertBefore(string source, string first, string second)
	{
		int a = source.IndexOf(first, StringComparison.Ordinal);
		int b = source.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {first}");
		AssertEx.True(b >= 0, $"Missing: {second}");
		AssertEx.True(a < b, $"'{first}' must come before '{second}'");
	}

	private static string Between(string source, string start, string end)
	{
		int a = source.IndexOf(start, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {start}");
		int b = source.IndexOf(end, a, StringComparison.Ordinal);
		AssertEx.True(b > a, $"Missing after it: {end}");
		return source[a..b];
	}

	private static string Read(string relative) =>
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
}
