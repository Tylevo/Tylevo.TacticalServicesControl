using SamSWAT.FireSupport.ArysReloaded;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// The carried Fulton kit: a Pilot-sold item that is the payment for one pickup. These tests
/// pin its registration, its offer, the server's price/enable tracking and the client's
/// deploy contract (no in-raid charge, used up only at the catch, put back before it).
/// </summary>
internal static class FultonKitItemTests
{
	private const string ServerRoot = "project/SamSWAT.FireSupport.Server/";
	/// <summary>The kit's client code is in the TSC Fulton add-on.</summary>
	private const string ClientRoot = "project/Tylevo.TacticalServicesControl.Fulton/";
	/// <summary>The kit item and the Pilot's offer: server files of the add-on, copied into TSC's server mod folder.</summary>
	private const string AddonServerRoot = ClientRoot + "Server/";
	private const string KitTemplateId = "66f51f3a0000000000000a10";
	private const string KitOfferId = "66f51f3a0000000000000a11";
	private const string PilotId = "66f51f3a0000000000000a60";
	private const string RoubleId = "5449016a4bdc2d6f028b456f";
	private const string OtherParentId = "590c745b86f7743cc433c5f2";

	[RegressionTest]
	private static void KitIsARegisteredSingleUseItemThatCannotBeTradedOnTheFlea()
	{
		using JsonDocument document = JsonDocument.Parse(Read(AddonServerRoot + "db/CustomItems/FultonKit.json"));
		JsonProperty[] templates = document.RootElement.EnumerateObject().ToArray();
		AssertEx.Equal(1, templates.Length);
		AssertEx.Equal(KitTemplateId, templates[0].Name);
		JsonElement kit = templates[0].Value;
		AssertEx.Equal(OtherParentId, kit.GetProperty("parentId").GetString());
		AssertEx.True(Regex.IsMatch(kit.GetProperty("itemTplToClone").GetString()!, "^[0-9a-f]{24}$"));
		JsonElement overrides = kit.GetProperty("overrideProperties");
		AssertEx.Equal(1, overrides.GetProperty("StackMaxSize").GetInt32(), "One kit is one pickup.");
		AssertEx.False(overrides.GetProperty("CanSellOnRagfair").GetBoolean(),
			"The kit is bought from the Pilot at the Fulton price; the flea must not undercut it.");
		AssertEx.True(overrides.GetProperty("Width").GetInt32() * overrides.GetProperty("Height").GetInt32() >= 4,
			"A bag holding a bottle, balloon and reel takes real space.");
		AssertEx.False(kit.GetProperty("addtoBots").GetBoolean());
		AssertEx.False(kit.GetProperty("addtoStaticLootContainers").GetBoolean());
		AssertEx.False(kit.GetProperty("addLooseLoot").GetBoolean());
		JsonElement english = kit.GetProperty("locales").GetProperty("en");
		AssertEx.False(string.IsNullOrWhiteSpace(english.GetProperty("name").GetString()));
		AssertEx.False(string.IsNullOrWhiteSpace(english.GetProperty("shortName").GetString()));
		AssertEx.Contains("multiplayer", english.GetProperty("description").GetString()!,
			"The description must say the kit does not work in multiplayer raids.");

		AssertEx.Contains($"TemplateId = \"{KitTemplateId}\"", Read(ClientRoot + "Fulton/FultonKitItem.cs"));
		string offer = Read(ServerRoot + "FultonKitOfferService.cs");
		AssertEx.Contains($"KitTemplateId = \"{KitTemplateId}\"", offer);
		AssertEx.Contains($"KitOfferId = \"{KitOfferId}\"", offer);

		// The kit item and its offer ship with the TSC Fulton add-on only, never in TSC's own package.
		using JsonDocument package = JsonDocument.Parse(Read("tools/package-layout.allowlist.json"));
		JsonElement serverMirror = package.RootElement.GetProperty("mirrors").EnumerateArray()
			.Single(mirror => mirror.GetProperty("source").GetString() == ServerRoot.TrimEnd('/') + "/CopyToOutput");
		string[] tscServerFiles = serverMirror.GetProperty("files").EnumerateArray().Select(file => file.GetString()!).ToArray();
		AssertEx.False(tscServerFiles.Any(file => file.Contains("fulton", StringComparison.OrdinalIgnoreCase)),
			"TSC's own server package carries no Fulton file.");
		using JsonDocument addon = JsonDocument.Parse(Read(ClientRoot + "package-files.json"));
		string[] addonServerFiles = addon.RootElement.GetProperty("serverMirror").GetProperty("files").EnumerateArray()
			.Select(file => file.GetString()!).ToArray();
		AssertEx.Contains("db/CustomItems/FultonKit.json", addonServerFiles);
		AssertEx.Contains("db/CustomAssortSchemes/pilot_fulton_kit.json", addonServerFiles);
		AssertEx.Equal("SPT_Runtime/user/mods/Tylevo.TacticalServicesControl",
			addon.RootElement.GetProperty("serverMirror").GetProperty("destination").GetString());
	}

	[RegressionTest]
	private static void PilotSellsTheKitForRoublesAtTheFultonPriceWithAPurchaseLimit()
	{
		// The kit offer has its own Pilot assort file (as the wrist Uplink has), so the Pilot's
		// main assort file does not change for it.
		using JsonDocument document = JsonDocument.Parse(Read(AddonServerRoot + "db/CustomAssortSchemes/pilot_fulton_kit.json"));
		JsonElement assort = document.RootElement.GetProperty(PilotId);
		JsonElement[] offers = assort.GetProperty("items").EnumerateArray()
			.Where(item => item.GetProperty("_tpl").GetString() == KitTemplateId)
			.ToArray();
		AssertEx.Equal(1, offers.Length, "One kit offer, in its own assort file.");
		AssertEx.False(Read(ServerRoot + "CopyToOutput/db/CustomAssortSchemes/jaeger_uav_uplink.json").Contains(KitOfferId, StringComparison.Ordinal),
			"not also in the Pilot's main assort file");
		JsonElement offer = offers[0];
		AssertEx.Equal(KitOfferId, offer.GetProperty("_id").GetString());
		AssertEx.Equal("hideout", offer.GetProperty("parentId").GetString());
		AssertEx.True(offer.GetProperty("upd").GetProperty("BuyRestrictionMax").GetInt32() > 0,
			"The kit is limited per restock like the Pilot's other stock.");
		JsonElement payment = assort.GetProperty("barter_scheme").GetProperty(KitOfferId)[0][0];
		AssertEx.Equal(RoubleId, payment.GetProperty("_tpl").GetString());

		// The file's price is the shipped default; the server keeps it at the configured price.
		string config = Read(ServerRoot + "FireSupportServerConfigService.cs");
		Match fultonDefault = Regex.Match(config, @"\[""Fulton""\]\s*=\s*(\d+)");
		AssertEx.True(fultonDefault.Success);
		AssertEx.Equal(int.Parse(fultonDefault.Groups[1].Value), payment.GetProperty("count").GetInt32(),
			"The shipped kit price must equal the shipped Fulton price.");
		AssertEx.Equal(1, assort.GetProperty("loyal_level_items").GetProperty(KitOfferId).GetInt32());
	}

	[RegressionTest]
	private static void KitOfferFollowsFultonEnabledPriceAndCurrency()
	{
		string service = Read(ServerRoot + "FultonKitOfferService.cs");
		string apply = Between(service, "public void Apply(", "\n\t}\n}");
		AssertEx.Contains("configService.RuntimeConfigChanged += Apply;", service,
			"Dashboard changes to the Fulton price, currency or enabled flag must reach the offer without a restart.");
		AssertEx.Contains("config.Enabled.TryGetValue(ServiceKey, out bool on) || on", apply);
		AssertEx.Contains("price > 0", apply);
		AssertEx.Contains("ServicePaymentPolicy.TryResolveCurrency(config, ESupportType.Fulton, out PaymentCurrency currency)", apply);
		AssertEx.Contains("PaymentCurrencyInfo.GetTemplateId(currency)", apply);
		AssertEx.Contains("bool offered = enabled && priced && currencyOk;", apply,
			"A disabled or unpriced Fulton must not leave a free or stale kit on the shelf.");
		AssertEx.Contains("pilot.Assort = assort with { Items = items, BarterScheme = barter, LoyalLevelItems = loyalty };", apply,
			"Swap whole collections so a trader screen never reads a half-edited assort.");
		AssertEx.False(Regex.IsMatch(apply, @"assort\.(Items|BarterScheme|LoyalLevelItems)\.(Add|Remove|Clear|Insert)\("),
			"The live assort collections must not be edited in place.");

		string startup = Read(ServerRoot + "ServerMod.cs");
		int import = startup.IndexOf("wttCommon.CustomAssortSchemeService.CreateCustomAssortSchemes(assembly)", StringComparison.Ordinal);
		int config = startup.IndexOf("fireSupportServerConfigService.Initialize(pathToMod)", StringComparison.Ordinal);
		int kit = startup.IndexOf("fultonKitOffer.Initialize(fireSupportServerConfigService)", StringComparison.Ordinal);
		AssertEx.True(import >= 0 && config >= 0 && kit >= 0);
		AssertEx.True(import < kit && config < kit,
			"The kit offer is adjusted after WTT imports it and after the Fulton settings are loaded.");
	}

	[RegressionTest]
	private static void RuntimeConfigChangesAreAnnouncedOnlyWhenTheyApply()
	{
		using var rig = new ServerConfigTestRig();
		var received = new List<RaidOpsFireSupportServerConfig>();
		rig.Service.RuntimeConfigChanged += received.Add;

		RaidOpsFireSupportServerConfig edited = rig.Service.GetConfigSnapshot();
		edited.Prices["Fulton"] = 222000;
		AssertEx.True(rig.Service.TryUpdateConfig(edited, out string error, edited.Revision), error);
		AssertEx.Equal(1, received.Count);
		AssertEx.Equal(222000, received[0].Prices["Fulton"]);
		received[0].Prices["Fulton"] = 1;
		AssertEx.Equal(222000, rig.Service.GetConfigSnapshot().Prices["Fulton"],
			"Listeners get a snapshot, not the live config.");

		RaidOpsFireSupportServerConfig stale = rig.Service.GetConfigSnapshot();
		stale.Prices["Fulton"] = 333000;
		AssertEx.False(rig.Service.TryUpdateConfig(stale, out _, stale.Revision - 1));
		AssertEx.Equal(1, received.Count, "A rejected edit changes nothing and announces nothing.");

		RaidOpsFireSupportServerConfig saved = rig.Service.GetConfigSnapshot();
		saved.Prices["Fulton"] = 444000;
		AssertEx.True(rig.Service.TrySaveConfig(saved, out error, saved.Revision), error);
		AssertEx.Equal(1, received.Count, "A disk-only save does not change the running server.");

		rig.Service.RuntimeConfigChanged += _ => throw new InvalidOperationException("listener failure");
		AssertEx.True(rig.Service.TryResetConfig(out RaidOpsFireSupportServerConfig reset, out error), error);
		AssertEx.Equal(2, received.Count, "A reset applies, so it is announced; a failing listener does not undo it.");
		AssertEx.Equal(reset.Prices["Fulton"], received[1].Prices["Fulton"]);
	}

	[RegressionTest]
	private static void DeployingAKitChargesNothingAndUsesTheKitUpOnlyAtTheCatch()
	{
		string item = Read(ClientRoot + "Fulton/FultonKitItem.cs");
		string deploy = Between(item, "public static void TryDeploy(", "private sealed class KitUse");
		AssertEx.False(Regex.IsMatch(deploy, @"FireSupportPayment|Authorization|PlanRequest|Reserve"),
			"The kit is the payment: deploying it must not call the server payment path.");
		AssertEx.Contains("FultonSiteValidator.Evaluate(player, plan)", deploy);
		AssertEx.Contains("FultonSiteValidator.IsCarriedKitSpotClear(ground, site.Site, plan, out string spotDetail)", deploy);
		AssertBefore(deploy, "FultonSiteValidator.Evaluate(player, plan)", "lootObject.SetActive(false)",
			"A rejected site must leave the kit on the ground.");
		AssertBefore(deploy, "IsCarriedKitSpotClear", "lootObject.SetActive(false)");
		AssertEx.Contains("extractionEndpoint: FultonExtraction.TryExtract", deploy,
			"A successful kit pickup is the same normal extraction as a phone pickup.");
		AssertEx.Contains("developerRun: false", deploy);
		AssertEx.Contains("lowerInsteadOfExtract: false", deploy);
		AssertEx.Contains("sequence.Caught += _ => use.Consume();", deploy);
		AssertEx.Contains("sequence.Settled += (_, outcome, settlement) => use.Settle(outcome, settlement);", deploy);
		AssertEx.Contains("sequence.AbortInitialization(ex.Message);", deploy,
			"A start failure settles as a refund, which puts the kit back.");

		string use = Between(item, "private sealed class KitUse", "private static void Warn(");
		AssertEx.Contains("if (settlement != FultonSettlement.Refund)", use);
		AssertEx.Contains("else if (outcome == FultonOutcome.RaidEnded)", use,
			"Raid teardown must not reactivate loot inside a disposing world.");
		AssertEx.Equal(2, Regex.Matches(use, @"if \(_done\)").Count,
			"Consume and Restore each run at most once, whichever event arrives first.");
		AssertEx.Contains("world.DestroyLoot(_loot);", use);
		AssertEx.Contains("_object.SetActive(true);", use);

		string offer = Between(item, "public static bool CanOffer(", "public static void TryDeploy(");
		AssertEx.Contains("player.IsYourPlayer", offer);
		AssertEx.Contains("FultonAvailability.RestrictionReason", offer,
			"Fika and other unsupported modes are refused before anything happens.");
		AssertEx.Contains("FireSupportServiceAvailability.IsServiceEnabled(ESupportType.Fulton)", offer);
		AssertEx.Contains("FultonSequence.AnyInProgress", offer);
	}

	[RegressionTest]
	private static void KitInteractionIsAddedFirstAndExplainsRefusals()
	{
		string patches = Read(ClientRoot + "Patches/FultonKitPatches.cs");
		AssertEx.Contains("nameof(InteractionContextHelper.GetAvailableActions)", patches);
		AssertEx.Contains("new[] { typeof(GamePlayerOwner), typeof(LootItem) }", patches);
		AssertEx.Contains("Postfix(GamePlayerOwner owner, LootItem lootItem, ref AvailableInteractionState __result)", patches,
			"Harmony binds postfix arguments by the original parameter names (owner, lootItem).");
		AssertEx.Contains("__result.Actions.Insert(0, deploy);", patches);
		AssertEx.Contains("Disabled = false,", patches,
			"A greyed-out action cannot be pressed, so it could never say why the kit cannot deploy.");
		AssertEx.Contains("Action = () => FultonKitItem.TryDeploy(player, lootItem)", patches);
		AssertEx.Contains("Postfix(LootItem __instance, Item item)", patches);
		AssertEx.Contains("FultonKitItem.DressLoot(__instance, item);", patches);

		string item = Read(ClientRoot + "Fulton/FultonKitItem.cs");
		string dress = Between(item, "public static void DressLoot(", "private const string LootVisualName");
		AssertEx.Contains("renderer.forceRenderingOff = true;", dress,
			"EFT's culling toggles Renderer.enabled, so the borrowed model is hidden with forceRenderingOff.");
		AssertEx.Contains("UsesOwnBundle(item)", dress, "Once the kit has its own bundle the runtime model is not added.");
		AssertEx.Contains("FultonAvailability.IsFikaClient", dress);
	}

	private static void AssertBefore(string text, string first, string second, string? message = null)
	{
		int a = text.IndexOf(first, StringComparison.Ordinal);
		int b = text.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {first}");
		AssertEx.True(b >= 0, $"Missing: {second}");
		AssertEx.True(a < b, message ?? $"'{first}' must come before '{second}'.");
	}

	private static string Between(string text, string start, string end)
	{
		int a = text.IndexOf(start, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {start}");
		int b = text.IndexOf(end, a + start.Length, StringComparison.Ordinal);
		AssertEx.True(b >= 0, $"Missing after {start}: {end}");
		return text.Substring(a, b - a);
	}

	private static string Read(string relative) =>
		// Checkouts on Windows may have CRLF line endings; the checks are written with LF.
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
}
