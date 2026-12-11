using System.Text.RegularExpressions;

/// <summary>
/// The hoist pickup's wiring in the game-side code, which builds only on the PC: the UH-60 puts
/// the hoist on its standard landing point and keeps the ground zone as the fallback, the hover
/// waits while the hoist works, the extraction at the door uses the same endpoint as the ground
/// zone (and never moves the player after Fika's extract), the player's input is held while
/// carried, the clip-on is a normal EFT interaction, the setting exists, and the raid's end hands
/// the player back first. The hoist is made from code: no rope asset or rope code from elsewhere.
/// </summary>
internal static class HoistSourceContractTests
{
	private const string Uh60 = "SamSWAT.FireSupport/Unity/Vehicles/UH60Behaviour.cs";
	private const string Point = "SamSWAT.FireSupport/Unity/Hoist/HoistExtractionPoint.cs";
	private const string Visual = "SamSWAT.FireSupport/Unity/Hoist/HoistVisual.cs";
	private const string Props = "SamSWAT.FireSupport/Unity/Hoist/HoistPropLibrary.cs";
	private const string Harness = "SamSWAT.FireSupport/Unity/Hoist/HoistHarnessProp.cs";
	private const string Carrier = "SamSWAT.FireSupport/Unity/Hoist/HoistPlayerCarrier.cs";
	private const string Control = "SamSWAT.FireSupport/Unity/Hoist/HoistPlayerControl.cs";
	private const string Sounds = "SamSWAT.FireSupport/Unity/Hoist/HoistSounds.cs";
	private const string InputPatches = "SamSWAT.FireSupport/Patches/HoistInputPatches.cs";
	private const string InteractionPatches = "SamSWAT.FireSupport/Patches/HoistInteractionPatches.cs";
	private const string Settings = "SamSWAT.FireSupport/PluginSettings.cs";
	private const string Dispose = "SamSWAT.FireSupport/Patches/GameWorldDisposePatch.cs";

	[RegressionTest]
	private static void Uh60PutsTheHoistOnTheStandardLandingPointWithTheGroundZoneAsFallback()
	{
		string create = Member(ReadSource(Uh60), "private GameObject CreateExtractionPoint(");
		AssertBefore(create, "AddComponent<HeliExfiltrationPoint>()", "HoistExtractionPoint.TryAttach(",
			"The ground zone is always made first, so it is there when the hoist cannot be used.");
		AssertEx.Contains("timingSnapshot.ExtractTimeSeconds,", create[create.IndexOf("HoistExtractionPoint.TryAttach(", StringComparison.Ordinal)..]);
		AssertEx.Contains("cancellationToken);", create[create.IndexOf("HoistExtractionPoint.TryAttach(", StringComparison.Ordinal)..]);
		string cargo = Member(ReadSource(Uh60), "private GameObject CreateCargoTransferPoint(");
		AssertEx.False(cargo.Contains("Hoist", StringComparison.Ordinal), "The cargo transfer never gets a hoist.");

		string point = ReadSource(Point);
		string begin = Member(point, "private bool Begin(");
		AssertEx.Contains("_groundZone.enabled = false;", begin);
		string attach = Member(point, "internal static bool TryAttach(");
		AssertEx.Contains("PluginSettings.HoistPickup", attach);
		AssertEx.Contains("HoistPolicy.TryAcceptGround(", attach);
		AssertEx.Contains("!player.IsYourPlayer", attach);
		AssertEx.Contains("Stand in the landing zone", attach);
		string retract = Member(point, "private void Retract(");
		AssertEx.Contains("_groundZone.enabled = true;", retract);
		AssertBefore(retract, "giveGroundZoneBack && !_pickedUp", "_groundZone.enabled = true;",
			"Only a fault without a pickup gives the ground zone back.");
	}

	[RegressionTest]
	private static void HoverWaitsWhileTheHoistWorksAndEndsAfterThePickup()
	{
		string source = ReadSource(Uh60);
		string arrival = Member(source, "private async UniTaskVoid OnHelicopterArrive(");
		AssertEx.Contains("requestLandingPoint.GetComponent<HoistExtractionPoint>()", arrival);
		AssertEx.Equal(2, Regex.Matches(arrival, @"requestHoist,\s*requestCancellationToken\)").Count,
			"Both wait phases know the hoist.");
		string wait = Member(source, "private async UniTask<bool> WaitForAvailableHelicopterWindow(");
		AssertBefore(wait, "hoist.HoldsDeparture", "elapsedSeconds += Time.deltaTime",
			"The window does not run while the hoist works.");
		AssertBefore(wait, "hoist.HoldsDeparture", "hoist.HasPickedUp",
			"A pickup that still holds the player at the door keeps the helicopter.");
		AssertEx.Contains("return true;", wait[wait.IndexOf("hoist.HasPickedUp", StringComparison.Ordinal)..]);
	}

	[RegressionTest]
	private static void ExtractionAtTheDoorUsesTheGroundZoneEndpoint()
	{
		string point = ReadSource(Point);
		string arrive = Member(point, "private void Arrive(");
		AssertBefore(arrive, "FireSupportExtraction.TryOverrideExtract(", "sessionStopper.StopSession(",
			"Fika's extract first, the session stop as the solo fallback, as in the ground zone.");
		AssertEx.Contains("ExitStatus.Survived, HoistPolicy.ExitName", arrive);
		string fika = arrive[arrive.IndexOf("if (viaFika)", StringComparison.Ordinal)..arrive.IndexOf("ISessionStopper", StringComparison.Ordinal)];
		AssertEx.Contains("ReleaseRider(false, null, \"extracted through Fika\");", fika);
		AssertEx.Contains("_carryAtTop = false;", fika);
		AssertEx.False(fika.Contains("Carry(", StringComparison.Ordinal), "Fika's extract moves the player: never carry after it.");
		string aboard = Member(point, "private void TickAboard(");
		AssertEx.Contains("if (!_carryAtTop || !_carrier.IsAcquired)", aboard);
		string shutdown = Member(point, "private void Shutdown(");
		AssertEx.Contains("After the extraction call the player is never moved again.", shutdown);
		string raidEnd = Member(point, "private void EndForRaid(");
		AssertEx.Contains("ReleaseRider(false, null, reason);", raidEnd);
		// Every let-go goes through one place, which hands the posed body back to EFT before the carry ends.
		AssertEx.Equal(1, Regex.Matches(point, @"_carrier\.Release\(").Count, "only ReleaseRider lets go of the player");
		string release = Member(point, "private void ReleaseRider(");
		AssertBefore(release, "StopRig(why);", "_carrier.Release(", "The pose stops before the player is let go.");
	}

	[RegressionTest]
	private static void CarriedPlayerKeepsMouseLookAndLosesMovementAndCommands()
	{
		string carrier = ReadSource(Carrier);
		AssertEx.Contains("_player.Teleport(root);", Member(carrier, "public void Carry("));
		AssertEx.Contains("SetMoveIgnored(player.CharacterController, true);", carrier);
		AssertEx.Contains("HoistPlayerControl.Begin(player);", carrier);
		AssertEx.Contains("HoistPlayerControl.End(player);", carrier);
		AssertEx.Contains("SetMoveIgnored(player.CharacterController, _previousMoveIgnored);", carrier);
		AssertEx.Contains("stand up first", carrier);

		string control = ReadSource(Control);
		foreach (string command in new[] { "ECommand.Jump", "ECommand.BeginInteracting", "ECommand.ToggleShooting", "ECommand.ToggleInventory", "ECommand.ThrowGrenade" })
		{
			AssertEx.Contains(command, control);
		}

		string filter = Member(control, "public static void FilterAxes(");
		AssertEx.Contains("axes[0] = 0f;", filter);
		AssertEx.Contains("axes[1] = 0f;", filter);
		AssertEx.Contains("axes[6] = 0f;", filter);
		AssertEx.False(Regex.IsMatch(filter, @"axes\[[2345]\]"), "The look and rotate axes stay live.");

		string patches = ReadSource(InputPatches);
		AssertEx.Contains("nameof(MoveInputTranslator.TranslateAxes)", patches);
		AssertEx.Contains("nameof(GamePlayerOwner.TranslateCommand)", patches);
		AssertEx.Contains("InputNode.ETranslateResult.Ignore", patches);
	}

	[RegressionTest]
	private static void ClipOnIsANormalEftInteractionBesideTheHook()
	{
		string patches = ReadSource(InteractionPatches);
		AssertEx.Contains("\"CLIP ON TO HOIST\"", patches);
		AssertEx.Contains("__args[1] is not HoistExtractionPoint hoist", patches);
		AssertEx.Contains("hoist.CanClipOn(owner.Player)", patches);
		AssertEx.Contains("hoist.TryClipOn(player)", patches);
		AssertEx.Contains("__instance?.AvailableInteractionState?.Value != null", patches,
			"Doors, loot and other interactions keep their priority.");
		AssertEx.False(patches.Contains("HeliCargoTransferPoint", StringComparison.Ordinal) ||
		               patches.Contains("HeliExfiltrationPoint", StringComparison.Ordinal),
			"The hoist interaction never touches the cargo or ground-zone components.");

		string point = ReadSource(Point);
		string canClip = Member(point, "internal bool CanClipOn(");
		AssertEx.Contains("_phase != HoistPhase.Ready", canClip);
		AssertEx.Contains("HoistPolicy.IsWithinClipReach(", canClip);
		string clip = Member(point, "internal void TryClipOn(");
		AssertBefore(clip, "_carrier.TryAcquire(player, out string error)", "SetPhase(HoistPhase.TakingUp);");
		AssertEx.Contains("player.SearchForInteractions();", clip);
	}

	[RegressionTest]
	private static void SettingExistsAndTheRaidEndHandsThePlayerBackFirst()
	{
		string settings = ReadSource(Settings);
		AssertEx.Contains("internal static ConfigEntry<bool> HoistPickup { get; private set; }", settings);
		string bind = settings[settings.IndexOf("HoistPickup = config.Bind(", StringComparison.Ordinal)..];
		AssertEx.True(Regex.IsMatch(bind, @"^HoistPickup = config\.Bind\(\s*""Main Settings"",\s*""Hoist pickup"",\s*true,"),
			"The hoist is on by default, under Main Settings.");

		string dispose = Member(ReadSource(Dispose), "private static void PatchPrefix(");
		AssertBefore(dispose, "HoistExtractionPoint.ResetForRaidBoundary(", "SeasonalModifiersBridge.ResetForRaidBoundary(",
			"A player on the hoist is handed back before anything else is torn down.");
	}

	[RegressionTest]
	private static void HoistIsMadeFromOurOwnCodeAndPropsWithoutOutsideRopeCodeOrAssets()
	{
		foreach (string path in new[] { Point, Visual, Carrier, Control, Sounds, InputPatches, InteractionPatches, Props, Harness })
		{
			string source = ReadSource(path);
			AssertEx.False(Regex.IsMatch(source, @"climbing_rope|ClimbingRope|RopeEntity|com\.manimal|AssetBundle|LoadAsset", RegexOptions.IgnoreCase),
				$"{path} must not load rope assets or use the private rope code.");
		}

		string visual = ReadSource(Visual);
		AssertEx.Contains("GameObject.CreatePrimitive(type)", visual);
		AssertEx.Contains("collider.enabled = false;", visual);
		AssertEx.Contains("BuildHookMesh(", visual);

		// The hoist unit and the hook block are our own Blender props (extras/hoist-assets), loaded from the plugin's
		// own folder without bundles; simple shapes stand in without them.
		string build = Member(visual, "private void Build(");
		AssertBefore(build, "AddHoistUnit(pulleyLocal);", "if (unit == null)");
		AssertBefore(build, "if (AddHookBlock())", "AddHookPrimitive(");
		AssertEx.Contains("HoistPropLibrary.Instantiate(\"Boom\", \"TSC Hoist unit\")", Member(visual, "private GameObject AddHoistUnit("));
		AssertEx.Contains("HoistPropLibrary.Instantiate(\"Hook\", \"TSC Hoist hook block\")", Member(visual, "private bool AddHookBlock("));
		AssertEx.Contains("_cableExit != null ? _cableExit.position : pulley + Vector3.down * CableBelowPulley", Member(visual, "internal void Draw("));
		string props = ReadSource(Props);
		AssertEx.Contains("public const string PayloadRoot = \"TSC_HOIST_PROPS\";", props);
		AssertEx.Contains("Path.Combine(FireSupportPlugin.Directory ?? string.Empty, \"assets\", \"content\", \"hoist\")", props);
		AssertEx.Contains("Path.Combine(directory, \"hoist_props.json\")", props);
		AssertEx.Contains("TypeNameHandling = TypeNameHandling.None", props);
		AssertEx.Contains("HoistExtractionPoint.PreloadProps();", File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project",
			"SamSWAT.FireSupport/Unity/Vehicles/HeliExfiltrationService.cs")), "the props are decoded while the raid loads, not at the hover");
		AssertEx.Contains("HoistPropLibrary.Preload();", Member(ReadSource(Point), "internal static void PreloadProps("));
		foreach (string generated in Directory.GetFiles(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "extras", "hoist-assets"), "*.py"))
		{
			AssertEx.False(Regex.IsMatch(File.ReadAllText(generated), @"climbing_rope|ClimbingRope|com\.manimal", RegexOptions.IgnoreCase),
				$"{Path.GetFileName(generated)} makes the props from scratch");
		}
	}

	private static void AssertBefore(string source, string first, string second, string? message = null)
	{
		int a = source.IndexOf(first, StringComparison.Ordinal);
		int b = source.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing <{first}>");
		AssertEx.True(b >= 0, $"Missing <{second}>");
		AssertEx.True(a < b, message ?? $"<{first}> must come before <{second}>");
	}

	private static string ReadSource(string relative) =>
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", relative)).Replace("\r\n", "\n");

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
