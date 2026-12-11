using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Round 7 follow-up: EFT's own extraction countdown runs from the hook-up through the tow and the
/// winch and runs out as the extraction is called, so the ride reads as the extraction it is. It is
/// put back if EFT takes its panel down mid-ride, taken down when the ride ends any other way, and
/// kept above the fade to black (which now really covers EFT's HUD) so it stays readable to the end.
/// </summary>
internal static class FultonExtractionCountdownTests
{
	private const string SequencePath = "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs";
	private const string CountdownPath = "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonExtractionCountdown.cs";
	private const string RidePath = "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonRideEffects.cs";

	[RegressionTest]
	private static void CountdownRunsFromTheHookUpToTheExtractionCall()
	{
		string sequence = FultonWindAndWinchTests.Read(SequencePath);
		string hookUp = FultonWindAndWinchTests.Between(sequence, "_lifecycle.TryAdvance(FultonPhase.Towing);", "private void TickTow(float dt)");
		AssertEx.Contains("if (!cargo)", hookUp, "only a player is extracted: no countdown for cargo");
		AssertEx.Contains("FultonExtractionCountdown.Show(SecondsToExtraction(_clock - _catchTime));", hookUp);
		FultonWindAndWinchTests.AssertBefore(hookUp, "FultonExtractionCountdown.Show(", "TickTow(0f);", "on screen from the hook-up");
		AssertEx.Equal(1, Count(sequence, "FultonExtractionCountdown.Show("), "shown once, at the hook-up");

		// It is the time until TickTow calls the extraction: the rest of the tow, then the whole winch.
		AssertEx.Contains("private float SecondsToExtraction(float tau) => _tuning.TowSeconds + FultonWinch.Seconds - Mathf.Max(0f, tau);", sequence);
		string tow = FultonWindAndWinchTests.Between(sequence, "private void TickTow(float dt)", "private System.Numerics.Vector3 Hatch(float tau)");
		AssertEx.Contains("float tau = _clock - _catchTime;", tow);
		AssertEx.Contains("float winchTime = tau - _tuning.TowSeconds;", tow);
		AssertEx.Contains("if (_lifecycle.Phase == FultonPhase.Towing && winchTime >= FultonWinch.Seconds)", tow);
		AssertEx.Contains("Callout(cargo ? \"Reeling it in.\" : \"Reeling you in.\");", tow, "the winch callout stays");

		// The view stays clear until the countdown's last FadeSeconds and is black as it reaches 0.
		foreach (float towSeconds in new[] { FultonTimingPolicy.MinTowSeconds, FultonTimingPolicy.Defaults.TowSeconds, FultonTimingPolicy.MaxTowSeconds })
		{
			float total = towSeconds + FultonWinch.Seconds;
			AssertEx.Equal(0f, FultonWinch.Fade(total - FultonWinch.FadeSeconds - towSeconds - 0.01f),
				$"tow {towSeconds}s: clear until {FultonWinch.FadeSeconds}s are left");
			AssertEx.Near(1f, FultonWinch.Fade(total - towSeconds), 1e-5f, $"tow {towSeconds}s: black as it runs out");
		}

		AssertEx.Equal(11f, FultonTimingPolicy.Defaults.TowSeconds + FultonWinch.Seconds, "the guide's 'Extraction in 11.0' with the defaults");
	}

	[RegressionTest]
	private static void CountdownIsPutBackOrTakenDownButNeverLeftToEft()
	{
		string sequence = FultonWindAndWinchTests.Read(SequencePath);
		foreach ((string start, string end) in new[]
		         {
			         ("private void SetDown()", "_holdAfterExtraction = false;"),
			         ("private void BeginRecovery(", "_recovering = true;"),
			         ("private void HandleDeath()", "ReleasePlayer(restoreHands: false);"),
			         ("private void OnDestroy()", "if (!_lifecycle.IsTerminal)"),
		         })
		{
			AssertEx.Contains("FultonExtractionCountdown.Close();", FultonWindAndWinchTests.Between(sequence, start, end), $"{start} takes it down");
		}

		string finish = FultonWindAndWinchTests.Between(sequence, "private void FinishSequence(FultonOutcome outcome, string message)", "FireSupportPlugin.LogSource.LogInfo(");
		AssertEx.Contains("\t\tif (outcome != FultonOutcome.Extracted)\n\t\t{\n\t\t\t// Extracted, the countdown runs out by itself as the raid ends.\n\t\t\tFultonExtractionCountdown.Close();\n\t\t}\n", finish,
			"every other ending (cancel, miss, fault, teardown) takes it down; an extraction lets it run out");

		// EFT closes the panel when the player leaves an extraction zone: the ride puts it back.
		string tow = FultonWindAndWinchTests.Between(sequence, "private void TickTow(float dt)", "private System.Numerics.Vector3 Hatch(float tau)");
		AssertEx.Contains("\t\t\t_carrier.Carry(root);\n", tow);
		FultonWindAndWinchTests.AssertBefore(tow, "_carrier.Carry(root);", "FultonExtractionCountdown.KeepShowing();", "every frame of the player's ride");

		string countdown = FultonWindAndWinchTests.Read(CountdownPath);
		AssertEx.Contains("ui.BattleUiPanelExitTrigger", countdown, "EFT's own extraction point panel and text");
		string show = FultonWindAndWinchTests.Between(countdown, "public static bool Show(float seconds)", "public static void KeepShowing()");
		FultonWindAndWinchTests.AssertBefore(show, "try", "panel.Show(seconds);");
		FultonWindAndWinchTests.AssertBefore(show, "s_panel = null;", "panel.Show(seconds);", "nothing of an earlier ride is kept");
		AssertEx.Contains("s_endsAt = Time.time + seconds;", show);
		AssertEx.Contains("catch (Exception ex)", show, "it is shown at the catch: it must never fault the ride");
		AssertEx.Contains("return s_panel != null && s_panel.gameObject.activeInHierarchy && Time.time < s_endsAt;", countdown);

		string again = FultonWindAndWinchTests.Between(countdown, "public static void KeepShowing()", "public static void KeepAboveFade()");
		AssertEx.Contains("if (panel == null || panel.gameObject.activeSelf || s_shownAgain >= MaxShowsAgain)", again, "only ours, only when taken down, a few times");
		AssertEx.Contains("if (left < MinSecondsToShowAgain || (parent != null && !parent.gameObject.activeInHierarchy))", again,
			"not once it has run out, nor under a hidden HUD");
		AssertEx.Contains("panel.Show(left);", again, "the same end time");
		AssertEx.False(again.Contains("s_endsAt ="), "putting it back never moves the extraction time");
		AssertEx.Contains("catch (Exception ex)", again);

		string close = FultonWindAndWinchTests.Between(countdown, "public static void Close()", "private static void ReleaseLift()");
		FultonWindAndWinchTests.AssertBefore(close, "bool running = IsRunning;", "panel.Close();");
		AssertEx.Contains("if (!running)\n\t\t{\n\t\t\treturn;\n\t\t}", close,
			"one that ran out, or one EFT shows later at a real extraction point, is never touched");
		FultonWindAndWinchTests.AssertBefore(close, "try", "panel.Close();");
	}

	[RegressionTest]
	private static void CountdownStaysReadableOnTheFadeAndEftsPanelGetsItsSortingBack()
	{
		AssertEx.True(FultonHudFade.CountdownOrder > FultonHudFade.TopOrder, "the countdown over the black");
		AssertEx.True(FultonHudFade.CountdownOrder <= FultonHudFade.HighestOrder, "a valid canvas order");
		// Over EFT's own canvases: its raid HUD at 1, the common UI at 0, the preloader's black screen at 102, its console at 999.
		AssertEx.True(FultonHudFade.TopOrder > 1000);
		AssertEx.True(FultonHudFade.CanLift(FultonHudDrawing.Overlay, panelHasOwnCanvas: false), "EFT's raid HUD is an overlay");
		AssertEx.False(FultonHudFade.CanLift(FultonHudDrawing.Overlay, panelHasOwnCanvas: true), "a canvas EFT put there is left alone");
		AssertEx.False(FultonHudFade.CanLift(FultonHudDrawing.Camera, panelHasOwnCanvas: false), "a camera's canvas draws under every overlay");
		AssertEx.False(FultonHudFade.CanLift(FultonHudDrawing.Other, panelHasOwnCanvas: false));

		// The fade is a root canvas: nested in the vignette's canvas it would sort with it, at -100, under EFT's HUD.
		string ride = FultonWindAndWinchTests.Read(RidePath);
		string build = FultonWindAndWinchTests.Between(ride, "private void BuildOverlay(Transform parent)", "private static Image AddLayer(");
		AssertEx.Contains("_vignette = AddLayer(_overlay, \"Vignette\", -100, VignetteSprite());", build);
		AssertEx.Contains("_fadeRoot.transform.SetParent(parent, false);", build, "a sibling of the vignette's canvas, not its child");
		AssertEx.Contains("_black = AddLayer(_fadeRoot, \"Black\", FultonHudFade.TopOrder, null);", build);
		AssertEx.False(build.Contains("SetParent(_overlay.transform"), "nothing is nested in the vignette's canvas");
		string addLayer = FultonWindAndWinchTests.Between(ride, "private static Image AddLayer(", "private Sprite VignetteSprite()");
		AssertEx.Contains("canvas.renderMode = RenderMode.ScreenSpaceOverlay;", addLayer);
		AssertEx.Contains("canvas.sortingOrder = sortingOrder;", addLayer);
		string dispose = FultonWindAndWinchTests.Between(ride, "public void Dispose()", "\n}\n");
		AssertEx.Contains("Object.Destroy(_fadeRoot);", dispose, "removed with the rest");

		// Over everything means over EFT's death screen too: a death takes the black off at once.
		string sequence = FultonWindAndWinchTests.Read(SequencePath);
		AssertEx.Contains("_ride.Fade = 0f;", FultonWindAndWinchTests.Between(sequence, "private void ClearFade()", "private void HandleDeath()"));
		AssertEx.Contains("FultonExtractionCountdown.Close();\n\t\tClearFade();",
			FultonWindAndWinchTests.Between(sequence, "private void HandleDeath()", "ReleasePlayer(restoreHands: false);"), "killed on the winch");
		AssertEx.Contains("ClearFade();", FultonWindAndWinchTests.Between(sequence, "if (_holdAfterExtraction && _carrier.IsAcquired)", "TickTow(dt);"),
			"killed in the hold at the bay");

		string tick = FultonWindAndWinchTests.Between(ride, "public void Tick(float dt)", "private void TickWind(float dt)");
		FultonWindAndWinchTests.AssertBefore(tick, "_black.enabled = _fade > 0.001f;", "FultonExtractionCountdown.KeepAboveFade();",
			"every frame the black is up");
		AssertEx.Contains("if (_black.enabled)", tick);

		string countdown = FultonWindAndWinchTests.Read(CountdownPath);
		string keep = FultonWindAndWinchTests.Between(countdown, "public static void KeepAboveFade()", "public static void Close()");
		FultonWindAndWinchTests.AssertBefore(keep, "try", "if (!IsRunning)");
		FultonWindAndWinchTests.AssertBefore(keep, "if (!IsRunning)", "ReleaseLift();", "lifted only while it runs");
		AssertEx.Contains("FultonHudFade.CanLift(drawing, ownCanvas)", keep);
		AssertEx.Contains("RenderMode.ScreenSpaceCamera when root.worldCamera == null => FultonHudDrawing.Overlay", keep);
		AssertEx.Contains("Canvas lift = s_panel.gameObject.AddComponent<Canvas>();", keep);
		AssertEx.Contains("lift.overrideSorting = true;", keep);
		AssertEx.Contains("lift.sortingLayerID = 0;", keep, "the fade's sorting layer");
		AssertEx.Contains("lift.sortingOrder = FultonHudFade.CountdownOrder;", keep);
		AssertEx.Contains("lift.additionalShaderChannels = root.additionalShaderChannels;", keep, "TextMeshPro's label keeps its vertex channels");
		AssertEx.Contains("s_lift.overrideSorting = true;", keep, "an override Unity dropped is set again");
		AssertEx.Contains("catch (Exception ex)", keep);
		string close = FultonWindAndWinchTests.Between(countdown, "public static void Close()", "private static void ReleaseLift()");
		FultonWindAndWinchTests.AssertBefore(close, "ReleaseLift();", "if (!running)", "the panel always gets its own sorting back, even after it ran out");
		string show = FultonWindAndWinchTests.Between(countdown, "public static bool Show(float seconds)", "public static void KeepShowing()");
		FultonWindAndWinchTests.AssertBefore(show, "ReleaseLift();", "panel.Show(seconds);");
		string release = FultonWindAndWinchTests.Between(countdown, "private static void ReleaseLift()", "\n}\n");
		FultonWindAndWinchTests.AssertBefore(release, "s_lift = null;", "Object.Destroy(lift);");
	}

	private static int Count(string text, string needle)
	{
		int count = 0;
		for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
		{
			count++;
		}

		return count;
	}
}
