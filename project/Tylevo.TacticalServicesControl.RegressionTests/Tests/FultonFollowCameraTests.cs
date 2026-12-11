using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The development follow camera: a third-person camera that follows the player anywhere in a raid,
/// onto the line and through the tow, to watch the body on the line from outside. It uses EFT's own
/// third-person view of the player (the whole body and gear drawn, no first-person arms), sits behind
/// the chest along the look, stops short of walls, and hands first person back on every way it ends.
/// </summary>
internal static class FultonFollowCameraTests
{
	private const float Deg = MathF.PI / 180f;

	[RegressionTest]
	private static void TheFollowCameraSitsBehindTheChestAlongTheLook()
	{
		AssertNear(Vector3.UnitZ, FultonFollowView.Direction(0f, 0f), "yaw 0: +Z, as EFT's look");
		AssertNear(Vector3.UnitX, FultonFollowView.Direction(90f, 0f), "yaw 90: +X");
		AssertEx.Near(-0.5f, FultonFollowView.Direction(0f, 30f).Y, 1e-5f, "pitch positive looks down");

		// The same angles the body on the line writes back for a look (yaw atan2(x, z), pitch -asin(y)).
		foreach (Vector3 look in new[] { new Vector3(0.3f, -0.4f, 0.8f), new Vector3(-0.9f, 0.2f, -0.3f), new Vector3(0.1f, -0.9f, 0.2f) })
		{
			Vector3 d = Vector3.Normalize(look);
			float yaw = MathF.Atan2(d.X, d.Z) / Deg;
			float pitch = -MathF.Asin(d.Y) / Deg;
			if (pitch < FultonFollowView.MinPitch || pitch > FultonFollowView.MaxPitch)
			{
				continue;
			}

			AssertNear(d, FultonFollowView.Direction(yaw, pitch), $"round trip of {look}");
		}

		AssertEx.Near(-MathF.Sin(FultonFollowView.MaxPitch * Deg), FultonFollowView.Direction(10f, 89f).Y, 1e-5f, "not straight down on the head");
		AssertEx.Near(MathF.Sin(-FultonFollowView.MinPitch * Deg), FultonFollowView.Direction(10f, -89f).Y, 1e-5f, "nor from under the ground");
		Vector3 broken = FultonFollowView.Direction(float.NaN, float.PositiveInfinity);
		AssertEx.True(float.IsFinite(broken.X) && float.IsFinite(broken.Y) && float.IsFinite(broken.Z), "a broken look gives a direction");

		var pivot = new Vector3(10f, FultonFollowView.PivotHeight, -4f);
		Vector3 ahead = FultonFollowView.Direction(35f, 10f);
		Vector3 camera = FultonFollowView.Wanted(pivot, ahead, 3.5f, 0.5f);
		Vector3 out_ = camera - pivot;
		AssertEx.True(Vector3.Dot(out_, ahead) < -3f, "behind the chest along the look");
		AssertEx.Near(pivot.Y - ahead.Y * 3.5f + 0.5f, camera.Y, 1e-4f, "and the height above that");
		Vector3 level = new Vector3(out_.X, 0f, out_.Z);
		Vector3 levelAhead = Vector3.Normalize(new Vector3(ahead.X, 0f, ahead.Z));
		AssertEx.Near(0f, Vector3.Cross(level, levelAhead).Y, 1e-4f, "straight behind, not off to a side");
	}

	[RegressionTest]
	private static void TheFollowCameraStopsShortOfWallsAndEasesBackOut()
	{
		AssertEx.Near(1.2f, FultonFollowView.Hold(float.NaN, 1.2f, 3.5f, 0.016f), 1e-6f, "the first frame starts where it may");
		AssertEx.Near(1.0f, FultonFollowView.Hold(3.5f, 1.0f, 3.5f, 0.016f), 1e-6f, "a wall pulls it in at once");
		AssertEx.Near(1.0f + FultonFollowView.EaseOutSpeed * 0.1f, FultonFollowView.Hold(1.0f, 3.5f, 3.5f, 0.1f), 1e-5f, "and it comes back out at its pace");
		AssertEx.Near(3.5f, FultonFollowView.Hold(3.4f, 3.5f, 3.5f, 0.1f), 1e-6f, "never past where it wants to be");
		AssertEx.Near(2.0f, FultonFollowView.Hold(3.5f, 20f, 2.0f, 0.016f), 1e-6f, "a shorter distance set takes at once");
		AssertEx.Near(0f, FultonFollowView.Hold(float.NaN, -1f, 3.5f, 0.016f), 1e-6f, "never behind the chest's other side");
		AssertEx.Near(3.5f, FultonFollowView.Hold(float.NaN, float.NaN, 3.5f, 0.016f), 1e-6f, "an unread clearance is not a wall");
		AssertEx.Near(1.0f, FultonFollowView.Hold(1.0f, 3.5f, 3.5f, -1f), 1e-6f, "time never runs back");
	}

	[RegressionTest]
	private static void TheFollowCameraUsesEftsThirdPersonViewAndHandsFirstPersonBack()
	{
		string source = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonFollowCamera.cs");
		AssertEx.Contains("[DefaultExecutionOrder(32000)]", source, "last of the frame's late updates");
		AssertEx.Contains("private void LateUpdate() => Place(null);", source);

		string update = FultonWindAndWinchTests.Between(source, "private void Update()", "/// <summary>Last of the frame's late updates");
		FultonWindAndWinchTests.AssertBefore(update, "string reason = WhyStop(enabled, out bool handBack);", "FultonHotkey.Pressed(FultonSettings.FollowCameraKey)",
			"a camera that has to stop stops before any key is read");
		AssertEx.Contains("if (!enabled || !FultonHotkey.Pressed(FultonSettings.FollowCameraKey))", update, "with the development trigger enabled only");

		string turnOn = FultonWindAndWinchTests.Between(source, "private static void TurnOn()", "private static void TurnOff(string reason, bool handBack)");
		foreach (string check in new[]
		         {
			         "string restriction = FultonAvailability.RestrictionReason;", "Refuse(\"No living player of yours here.\");",
			         "Refuse(\"Put the Uplink away first.\");", "if (player.PointOfView != EPointOfView.FirstPerson)",
		         })
		{
			FultonWindAndWinchTests.AssertBefore(turnOn, check, "player.PointOfView = EPointOfView.ThirdPerson;", "checked before the view is switched");
		}

		FultonWindAndWinchTests.AssertBefore(turnOn, "player.PointOfView = EPointOfView.ThirdPerson;", "s_player = player;", "on only once EFT's view is switched");
		string failed = FultonWindAndWinchTests.Between(turnOn, "catch (Exception ex)", "s_player = player;");
		AssertEx.Contains("player.PointOfView = EPointOfView.FirstPerson;", failed, "never left half switched");

		string turnOff = FultonWindAndWinchTests.Between(source, "private static void TurnOff(string reason, bool handBack)", "/// <summary>Puts <paramref name=\"camera\"/>");
		FultonWindAndWinchTests.AssertBefore(turnOff, "s_player = null;", "player.PointOfView = EPointOfView.FirstPerson;", "the camera lets go first");
		AssertEx.Contains("if (handBack && player != null)", turnOff);
		AssertEx.Contains("if (player.PointOfView == EPointOfView.ThirdPerson)", turnOff, "only the view it set, not another camera's");

		string whyStop = FultonWindAndWinchTests.Between(source, "private static string WhyStop(bool enabled, out bool handBack)", "private static void TurnOn()");
		foreach ((string reason, bool handBack) in new[]
		         {
			         ("\"the player is gone\"", false), ("\"the raid ended\"", false), ("$\"another camera took the view ({player.PointOfView})\"", false),
			         ("\"development trigger turned off\"", true), ("\"the player died\"", true), ("\"the Uplink came out\"", true),
		         })
		{
			string before = whyStop.Substring(0, whyStop.IndexOf("return " + reason + ";", StringComparison.Ordinal));
			string since = before.Substring(Math.Max(before.LastIndexOf("return ", StringComparison.Ordinal), 0));
			AssertEx.Equal(!handBack, since.Contains("handBack = false;"), $"{reason}: first person {(handBack ? "set back" : "left to whoever has the view")}");
		}

		string teardown = FultonWindAndWinchTests.Between(source, "public static void StopForTeardown(string reason)", "/// <summary>Why the follow camera has to stop now");
		AssertEx.False(teardown.Contains("PointOfView"), "a player the raid is taking away is not touched");
		string service = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		AssertEx.Contains("TeardownStep(\"the follow camera\", () => FultonFollowCamera.StopForTeardown(reason));", service);
		string plugin = Read("project/Tylevo.TacticalServicesControl.Fulton/FultonAddonPlugin.cs");
		AssertEx.Contains("gameObject.AddComponent<FultonFollowCamera>();", plugin);

		string compute = FultonWindAndWinchTests.Between(source, "private static void Compute()", "private static void Refuse(string reason)");
		AssertEx.Contains("Vector3 pivot = s_player.Position + Vector3.up * FultonFollowView.PivotHeight;", compute, "from where the player is this frame");
		AssertEx.Contains("FultonFollowView.Direction(look.x, look.y)", compute, "turning with the look");
		AssertEx.Contains("Physics.SphereCast(pivot, FultonFollowView.Clearance, unit, out RaycastHit hit, full, FultonSiteValidator.ObstacleMask,", compute);
		AssertEx.Contains("s_hold = FultonFollowView.Hold(s_hold, clear, full, Time.deltaTime);", compute);
		AssertEx.Contains("Quaternion.LookRotation(at, Vector3.up)", compute, "looking at the chest");
		string place = FultonWindAndWinchTests.Between(source, "private static void Place(Camera camera)", "/// <summary>Behind the chest along the look");
		AssertEx.Contains("if (s_computedFrame != Time.frameCount)", place, "worked out once a frame, however often it is placed");

		string patches = Read("project/Tylevo.TacticalServicesControl.Fulton/Patches/FultonDanglePatches.cs");
		string cameraPatch = FultonWindAndWinchTests.Between(patches, "private static void Postfix(PlayerCameraController __instance)", "FultonRideCamera.Remember(__instance);");
		FultonWindAndWinchTests.AssertBefore(cameraPatch, "FultonFollowCamera.AfterEftCamera(__instance);", "FultonDangleRig rig = FultonDangleRig.Current;",
			"right after EFT's camera, before the ride's first-person placing");

		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("FollowCameraKey = config.Bind(DeveloperSection, \"Follow camera\",\n\t\t\tnew KeyboardShortcut(KeyCode.F5, KeyCode.LeftControl),", settings);
		AssertEx.Contains("FollowCameraDistance = config.Bind(DeveloperSection, \"Follow camera distance (m)\", 3f,", settings);
		AssertEx.Contains("new AcceptableValueRange<float>(1f, 20f)", settings);
		AssertEx.Contains("FollowCameraHeight = config.Bind(DeveloperSection, \"Follow camera height (m)\", 0.5f,", settings);
	}

	[RegressionTest]
	private static void TheRidesFirstPersonCameraWorkStandsAsideForTheFollowCamera()
	{
		string clip = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonClipIn.cs");
		string tick = FultonWindAndWinchTests.Between(clip, "public bool Tick(float elapsed, Vector3 lineUpper, Vector3? lookAt)", "public void Finish()");
		AssertEx.Contains("bool firstPerson = _player != null && _player.PointOfView == EPointOfView.FirstPerson;", tick);
		AssertEx.Contains("Camera camera = _moveCamera && firstPerson ? Camera.main : null;", tick, "the carabiner is not held in front of an outside camera");
		AssertEx.Contains("if (_moveCamera && firstPerson)\n\t\t{\n\t\t\tDriveCamera(elapsed, lookAt);", tick, "nor the look turned under it");
		string outOfView = FultonWindAndWinchTests.Between(tick, "else if (_snapped)", "if (_moveCamera && firstPerson)");
		AssertEx.Contains("_harness.SeatClip();", outOfView, "a carabiner shown in view goes into the ring when the view changes");

		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string snatch = FultonWindAndWinchTests.Between(sequence, "private void DriveSnatchCamera(float tau)", "/// <summary>From <paramref name=\"tau\"/> seconds after the catch");
		AssertEx.Contains("_player.PointOfView != EPointOfView.FirstPerson", snatch, "the snatch view is first person's");
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		AssertEx.Contains("bool firstPerson = _player.PointOfView == EPointOfView.FirstPerson;", rig);
		AssertEx.Contains("if (firstPerson)\n\t\t\t{", rig, "the eye is placed in first person only");
		AssertEx.Contains("_body.Restore(!firstPerson ? \"not first person\" : !drawn ? \"setting off\" : \"the view is still near EFT's camera spot\");", rig,
			"and EFT draws the body for any other view");
		string lab = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPoseLab.cs");
		string viewKey = FultonWindAndWinchTests.Between(lab, "if (FultonHotkey.Pressed(FultonSettings.PoseLabViewKey) && _rig != null)", "if (FultonHotkey.Pressed(FultonSettings.PoseLabReportKey))");
		FultonWindAndWinchTests.AssertBefore(viewKey, "if (FultonFollowCamera.IsOn)", "_rig.SetOutsideView(!_rig.IsOutsideView);",
			"the lab's side view is first person's: with the follow camera on, the key says so instead of switching nothing");
	}

	private static void AssertNear(Vector3 expected, Vector3 actual, string message)
	{
		AssertEx.True(Vector3.Distance(expected, actual) < 1e-4f, $"{message}: expected {expected}, got {actual}");
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);
}
