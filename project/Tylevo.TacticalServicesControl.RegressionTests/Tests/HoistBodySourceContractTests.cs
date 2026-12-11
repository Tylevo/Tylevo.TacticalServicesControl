using System.Text.RegularExpressions;

/// <summary>
/// The hoist rider's harnessed pose in the game-side code, which builds only on the PC: it is posed
/// after EFT's own animation each frame with the view at the posed eyes, every way the ride ends
/// hands the body, its rendering and the camera back to EFT, the setting turns it off (the rider
/// then hangs standing, as before), the rider wears the hoist harness, fitted over the gear, its
/// joining straps following the pose, and only the body parts and the harness fit of the Fulton
/// work came over.
/// </summary>
internal static class HoistBodySourceContractTests
{
	private const string Rig = "SamSWAT.FireSupport/Unity/Hoist/HoistBodyRig.cs";
	private const string Point = "SamSWAT.FireSupport/Unity/Hoist/HoistExtractionPoint.cs";
	private const string Patches = "SamSWAT.FireSupport/Patches/HoistBodyPatches.cs";
	private const string Settings = "SamSWAT.FireSupport/PluginSettings.cs";
	private const string Dispose = "SamSWAT.FireSupport/Patches/GameWorldDisposePatch.cs";
	private const string FultonFolder = "SamSWAT.FireSupport/Unity/Fulton";
	private const string Harness = "SamSWAT.FireSupport/Unity/Hoist/HoistHarnessProp.cs";

	[RegressionTest]
	private static void ThePoseFollowsEftsAnimationAndTheViewIsAtThePosedEyes()
	{
		string patches = ReadSource(Patches);
		AssertEx.Contains("AccessTools.Method(typeof(Player), nameof(Player.LateUpdate))", patches);
		AssertEx.Contains("HoistBodyRig.ApplyFor(__instance);", patches);
		AssertEx.Contains("AccessTools.Method(typeof(PlayerCameraController), nameof(PlayerCameraController.LateUpdate))", patches);
		AssertBefore(patches, "FultonRideCamera.Remember(__instance);", "FultonRideCamera.Place(camera, position, rotation);");
		AssertEx.Equal(2, Regex.Matches(patches, @"\[PatchPostfix\]").Count, "both run after EFT's own pass");

		string apply = Member(ReadSource(Rig), "private void Apply(");
		AssertBefore(apply, "_animated[i] = ToN(_bones[i].localRotation);", "Write(arms);", "EFT's pose is read before the pose is written.");
		AssertBefore(apply, "FultonSkeleton.TakeOutRibcageTurn(", "FultonBodySolver.Solve(");
		AssertBefore(apply, "HoistBodyPose.Fill(", "FultonBodySolver.Solve(");
		AssertEx.Contains("Vector3.Lerp(liveRing,", apply);
		AssertEx.Contains("HoistBodyPose.FollowYaw(", apply);
		AssertEx.Contains("if (_appliedFrame == Time.frameCount)", apply);
		string view = Member(ReadSource(Rig), "private void View(");
		AssertEx.Contains("FultonRideCamera.Safe(from, rotation, eye)", view);
	}

	[RegressionTest]
	private static void EveryWayTheRideEndsHandsTheBodyBackToEft()
	{
		string rig = ReadSource(Rig);
		string stop = Member(rig, "public void Stop(");
		AssertEx.Contains("_body.Restore(why);", stop);
		AssertEx.Contains("FultonRideCamera.Restore();", stop);
		AssertEx.Contains("DestroyStraps();", stop);
		AssertEx.Contains("TakeOffHarness();", stop);
		AssertEx.Contains("Current = null;", stop);
		string apply = Member(rig, "private void Apply(");
		AssertEx.Contains("Stop(\"the player died\");", apply);
		AssertEx.Contains("Stop(\"failed\");", apply);
		AssertEx.Contains("Current?.Stop(\"a newer ride took over\");", Member(rig, "public static HoistBodyRig Start("));

		string point = ReadSource(Point);
		AssertEx.Equal(1, Regex.Matches(point, @"HoistBodyRig\.Start\(").Count, "the hoist starts the pose in one place");
		AssertBefore(Member(point, "private Vector3 StartRide("), "StopRig(\"a new clip-on\");", "HoistBodyRig.Start(");
		AssertBefore(Member(point, "private void ReleaseRider("), "StopRig(why);", "_carrier.Release(");
		foreach (string member in new[] { "private void PlayerDied(", "private void SetDown(", "private void EndForRaid(" })
		{
			AssertEx.Contains("ReleaseRider(", Member(point, member), $"{member} lets go through ReleaseRider");
		}

		AssertEx.Contains("StopRig(\"the player is no longer carried\");", Member(point, "private void LateUpdate("));
		AssertEx.Contains("StopRig(\"the pose stopped\");", Member(point, "private void Ride("));
		string dispose = ReadSource(Dispose);
		AssertBefore(dispose, "HoistExtractionPoint.ResetForRaidBoundary(", "HoistBodyRig.ResetForRaidBoundary(",
			"The hoist hands the player back, then any pose left is stopped, before anything else goes.");
		AssertBefore(dispose, "HoistBodyRig.ResetForRaidBoundary(", "SeasonalModifiersBridge.ResetForRaidBoundary(");
	}

	[RegressionTest]
	private static void TheSettingTurnsThePoseOffAndTheRiderThenHangsStanding()
	{
		string settings = ReadSource(Settings);
		AssertEx.Contains("\"Hoist harness pose\",", settings);
		AssertEx.Contains("\"Hoist lean back (degrees)\",", settings);
		AssertEx.Contains("new AcceptableValueRange<float>(0f, HoistBodyPose.MaxLean)", settings);

		string point = ReadSource(Point);
		string start = Member(point, "private Vector3 StartRide(");
		AssertEx.Contains("PluginSettings.HoistHarnessPose?.Value ?? true", start);
		AssertEx.Contains("if (hang.IsValid)", start);
		AssertBefore(start, "if (_rig == null)", "return RideHookTop(_clipRoot);", "Without the pose the hook comes to the chest, as before.");
		string ride = Member(point, "private void Ride(");
		AssertEx.Contains("HoistPolicy.ChestRingHeight", ride);
		AssertEx.Contains("HoistBodyPose.FeetUnderRing(", ride);
		AssertEx.Contains("_rig.SetRide(hookTop, up);", ride);
		AssertEx.Contains("Ride(pulley, hookTop);", Member(point, "private void TickLift("));
		AssertEx.Contains("Ride(pulley, pulley + Vector3.down * HoistPolicy.TopGap", Member(point, "private void TickAboard("));
	}

	[RegressionTest]
	private static void OnlyTheBodyPartsOfTheFultonWorkCameOver()
	{
		string folder = Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", FultonFolder);
		string[] files = Directory.GetFiles(folder, "*.cs").Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray()!;
		// The rest of the Fulton work is the TSC Fulton add-on (project/Tylevo.TacticalServicesControl.Fulton).
		// Two assemblies cannot both have a FultonDangle or a FultonSettings, so TSC's two small helpers
		// have their own names.
		AssertEx.SequenceEqual(
			new[]
			{
				"FultonBodyMath.cs", "FultonBodyPose.cs", "FultonFirstPersonBody.cs", "FultonHarnessFit.cs", "FultonRideCamera.cs",
				"FultonRideSettings.cs", "FultonSkeleton.cs",
			},
			files!, "the solver, the skeleton table, the first-person body, the ride camera, the harness fit and two small helpers");
		string math = ReadSource(FultonFolder + "/FultonBodyMath.cs");
		AssertEx.Equal(3, Regex.Matches(math, @"public static (Quaternion|Vector3) ").Count, "the frame helpers only: Basis, FromTo, HingeAxis");
		string settings = ReadSource(FultonFolder + "/FultonRideSettings.cs");
		AssertEx.False(settings.Contains(".Bind(", StringComparison.Ordinal), "the ride camera's development setting is not bound in TSC");
		AssertEx.Contains("FultonRideSettings.RideNearClip = RideNearClip;",
			ReadSource("Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs"), "the add-on binds it and gives it to TSC");
		foreach (string file in Directory.GetFiles(folder, "*.cs"))
		{
			string text = File.ReadAllText(file);
			foreach (string service in new[] { "FultonService", "FultonPickup", "FultonHarnessProp", "AssetBundle" })
			{
				AssertEx.False(text.Contains(service, StringComparison.Ordinal), $"{Path.GetFileName(file)} brings no Fulton service code or assets ({service})");
			}
		}
	}

	[RegressionTest]
	private static void TheRiderWearsTheHoistHarnessFittedOverTheGearAndItsStrapsFollowThePose()
	{
		string rig = ReadSource(Rig);
		AssertBefore(Member(rig, "public static HoistBodyRig Start("), "Current = rig;", "rig.PutOnHarness();");
		string putOn = Member(rig, "private void PutOnHarness(");
		AssertBefore(putOn, "_harness = HoistHarnessProp.Wear(_bones);", "_harness.Fit(_player);", "The harness is put on, then fitted once over the gear.");
		AssertEx.Contains("TakeOffHarness();", putOn, "a failure takes it off: the line straps are drawn instead");

		string apply = Member(rig, "private void Apply(");
		AssertEx.Contains("HoistBodyPose.Fill(_input, ToN(_hookTop), ToN(_cableUp), _bodyYaw, _lean, ToN(lookForward), _harness?.LeftRiserSeat);", apply,
			"the left hand holds its strap where the fit moved the D-ring");
		AssertBefore(apply, "Write(arms);", "UpdateHarness(firstPerson, bodyDrawn);", "The straps are aimed at the pose written this frame.");
		AssertBefore(apply, "if (_harness != null)", "DrawStraps(body);", "Without the harness the line straps are drawn, as before.");
		string update = Member(rig, "private void UpdateHarness(");
		AssertEx.Contains("_harness.Update();", update);
		AssertEx.Contains("_harness.SetFirstPersonBare(firstPerson && !bodyDrawn);", update, "until the body is drawn in first person");
		AssertEx.Contains("_harness.KeepClearOf(_placedPosition);", update, "clear of the lens");

		string harness = ReadSource(Harness);
		string wear = Member(harness, "public static HoistHarnessProp Wear(");
		AssertEx.Contains("HoistPropLibrary.Instantiate(\"Harness\", \"TSC hoist harness\")", wear);
		AssertEx.Contains("HoistPropLibrary.Instantiate(\"Seat\", \"TSC hoist sit harness\")", wear);
		AssertEx.Contains("OnBone(chest.Root.transform, spine3, FultonBone.Spine3);", wear);
		AssertEx.Contains("OnBone(seat.Root.transform, pelvis, FultonBone.Pelvis);", wear);
		AssertEx.Contains("LoopFrame(leftThigh, FultonBone.LThigh1,", wear);
		AssertEx.Contains("LoopFrame(rightThigh, FultonBone.RThigh1,", wear);
		AssertEx.Contains("harness.AddSpan(seat.Part(\"SpanRiser\"), chest.Anchor(\"LinkBottom\"));", wear);
		string fit = Member(harness, "public void Fit(");
		AssertEx.Contains("FitChest(HoistBandFit.MeasureChest(chest));", fit);
		AssertEx.Contains("FitWaist(HoistBandFit.MeasureBelt(waist, HoistBandFit.Waist));", fit);
		AssertEx.Contains("FitLoop(pants, true, _loopFrameLeft, \"Base HumanLThigh\")", fit);
		AssertEx.Equal(3, Regex.Matches(fit, @"catch \(Exception ex\)").Count, "each piece's fit fails on its own");
		AssertEx.Contains("fit.Rigid(surface, triangles,", Member(harness, "private void FitChest("), "the D-rings ride on their straps (the Fulton rule)");
		AssertEx.Contains("LeftRiserSeat = ToN(left.localPosition);", Member(harness, "private void FitChest("));
		AssertEx.Contains("Object.Destroy(owned);", Member(harness, "public void Dispose("));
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
