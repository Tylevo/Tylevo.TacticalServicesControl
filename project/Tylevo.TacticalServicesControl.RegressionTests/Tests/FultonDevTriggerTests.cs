using SamSWAT.FireSupport.ArysReloaded.Unity;
using UnityEngine;

/// <summary>
/// The development trigger in the real test run. Its key did nothing and left no trace: BepInEx's
/// KeyboardShortcut.IsDown ignores a press while any other key is held, and a key the game does not
/// report as the bound one never reaches the trigger, which only logged some of its refusals. Now the
/// Fulton hotkeys fire while other keys are held, F12 can start a run without a hotkey, every request
/// is logged with why a run did or did not start, and the log names the other hotkeys a press sets off.
/// </summary>
internal static class FultonDevTriggerTests
{
	private static readonly KeyCode[] None = Array.Empty<KeyCode>();

	private static bool Fires(KeyCode main, KeyCode[] modifiers, KeyCode[] down, KeyCode[] held) =>
		FultonHotkeyRules.Fires(main, modifiers, key => Array.IndexOf(down, key) >= 0, key => Array.IndexOf(held, key) >= 0);

	[RegressionTest]
	private static void AFultonHotkeyFiresWhileOtherKeysAreHeld()
	{
		AssertEx.True(Fires(KeyCode.Slash, None, new[] { KeyCode.Slash }, None), "the key alone");
		AssertEx.True(Fires(KeyCode.Slash, None, new[] { KeyCode.Slash }, new[] { KeyCode.W, KeyCode.LeftShift }),
			"while walking and sprinting: BepInEx's IsDown would ignore this press");
		AssertEx.True(Fires(KeyCode.F9, new[] { KeyCode.LeftControl }, new[] { KeyCode.F9 }, new[] { KeyCode.LeftControl, KeyCode.W }),
			"a chord with its modifier held, while moving");
		AssertEx.False(Fires(KeyCode.F9, new[] { KeyCode.LeftControl }, new[] { KeyCode.F9 }, new[] { KeyCode.W }),
			"but not without the modifier the binding names");
		AssertEx.False(Fires(KeyCode.Slash, None, None, new[] { KeyCode.Slash }), "only on the frame the key goes down, not while held");
		AssertEx.False(Fires(KeyCode.Slash, None, new[] { KeyCode.KeypadDivide }, None), "the numpad / is another key");
		AssertEx.False(Fires(KeyCode.None, None, new[] { KeyCode.None }, None), "an unset binding never fires");
	}

	[RegressionTest]
	private static void APressAlsoSetsOffTheOtherHotkeysOnItsKey()
	{
		AssertEx.True(FultonHotkeyRules.AlsoSetsOff(KeyCode.End, None, KeyCode.End, None),
			"TSC's cancel key and HandsAreNotBusy's reset key, both End");
		AssertEx.True(FultonHotkeyRules.AlsoSetsOff(KeyCode.F9, new[] { KeyCode.LeftControl }, KeyCode.F9, None),
			"a plain F9 may fire on Ctrl+F9 (if its plugin ignores the extra key)");
		AssertEx.False(FultonHotkeyRules.AlsoSetsOff(KeyCode.F9, None, KeyCode.F9, new[] { KeyCode.LeftControl }),
			"Ctrl+F9 needs a Ctrl that a plain F9 does not hold");
		AssertEx.False(FultonHotkeyRules.AlsoSetsOff(KeyCode.F9, new[] { KeyCode.LeftControl }, KeyCode.F10, new[] { KeyCode.LeftControl }),
			"another main key");
		AssertEx.False(FultonHotkeyRules.AlsoSetsOff(KeyCode.None, None, KeyCode.None, None), "unset bindings share nothing");
	}

	[RegressionTest]
	private static void NoFultonHotkeyIsReadWithBepInExsIsDown()
	{
		foreach (string file in Directory.GetFiles(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "Tylevo.TacticalServicesControl.Fulton", "Fulton"), "*.cs"))
		{
			string source = File.ReadAllText(file);
			AssertEx.False(source.Contains(".IsDown()") || source.Contains(".IsPressed()"), $"{Path.GetFileName(file)} reads a hotkey with IsDown/IsPressed");
		}

		string hotkey = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonHotkey.cs");
		AssertEx.Contains("return FultonHotkeyRules.Fires(shortcut.MainKey, shortcut.Modifiers,\n\t\t\tkey => UnityInput.Current.GetKeyDown(key), key => UnityInput.Current.GetKey(key));", hotkey);
		string service = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		AssertEx.Contains("FultonHotkey.Pressed(FultonSettings.DeveloperTriggerKey)", service);
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("return FultonSettings.IsInitialized && FultonHotkey.Pressed(FultonSettings.CancelKey);", sequence,
			"the cancel key works while running away from the line");
		string lab = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPoseLab.cs");
		foreach (string key in new[] { "PoseLabKey", "PoseLabNextKey", "PoseLabViewKey", "PoseLabReportKey" })
		{
			AssertEx.Contains($"FultonHotkey.Pressed(FultonSettings.{key})", lab);
		}
	}

	[RegressionTest]
	private static void EveryDevelopmentRequestIsLoggedWithWhyARunDidOrDidNotStart()
	{
		string service = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		string devTrigger = service.Substring(service.IndexOf("internal sealed class FultonDevTrigger : MonoBehaviour", StringComparison.Ordinal));
		string update = FultonWindAndWinchTests.Between(devTrigger, "private void Update()", "/// <summary>Once per raid:");
		FultonWindAndWinchTests.AssertBefore(update, "ReportKeysOnRaidStart();", "bool fromMenu = FultonSettings.TakeStartRequest();");
		FultonWindAndWinchTests.AssertBefore(update, "bool fromMenu = FultonSettings.TakeStartRequest();", "if (!FultonSettings.DeveloperTriggerEnabled.Value)",
			"a tick in F12 is taken even when the trigger is off, so it does not start a run later");
		AssertEx.Contains("Refuse(\"F12\", $\"Turn on \\\"Enable development trigger\\\" in {MenuPath} first.\");", update);
		AssertEx.Contains("pressed without {missing} \" +", update, "a chord pressed without its modifier is named");
		FultonWindAndWinchTests.AssertBefore(update, "FireSupportPlugin.LogSource.LogInfo($\"TSC Fulton development run requested ({how}).\");", "Trigger(how);");

		string trigger = FultonWindAndWinchTests.Between(devTrigger, "private static void Trigger(string how)", "/// <summary>Every refusal is logged");
		foreach (string refusal in new[]
		         {
			         "Refuse(how, restriction);", "Refuse(how, \"A Fulton pickup is already in progress.\");", "Refuse(how, FultonPoseLab.BusyMessage);",
			         "Refuse(how, \"No living player in a raid.\");"
		         })
		{
			AssertEx.Contains(refusal, trigger);
		}

		FultonWindAndWinchTests.AssertBefore(trigger, "LogInfo($\"TSC Fulton development site rejected:", "Notify($\"[DEV] {site.PlayerMessage}\");");
		AssertEx.Contains("active.TryCancel(\"development trigger pressed again\")", trigger, "a second press cancels the run (TryCancel logs it)");
		AssertEx.Contains("sequence.Launch();", trigger, "which logs \"TSC Fulton launched\"");
		AssertEx.False(trigger.Contains("NotificationManager."), "no notification without its log line");

		string refuse = FultonWindAndWinchTests.Between(devTrigger, "private static void Refuse(string how, string reason)", "private static void Notify(string message)");
		FultonWindAndWinchTests.AssertBefore(refuse, "LogInfo($\"TSC Fulton development run not started ({how}): {reason}\");", "Notify(");
		AssertEx.Equal(1, Count(devTrigger, "NotificationManager.DisplayWarningNotification("), "every notification goes through Notify");

		string report = FultonWindAndWinchTests.Between(devTrigger, "private void ReportKeysOnRaidStart()", "private static void Trigger(string how)");
		AssertEx.Contains("if (player == null || ReferenceEquals(player, _keysReportedFor))", report, "once per raid");
		AssertEx.Contains("FultonHotkey.AlsoOnTheKey(FultonSettings.DeveloperTriggerKey)", report);
		AssertEx.Contains("FultonHotkey.AlsoOnTheKey(FultonSettings.CancelKey)", report, "End is also HandsAreNotBusy's reset key");
		string hotkey = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonHotkey.cs");
		AssertEx.Contains("if (ReferenceEquals(pair.Value, entry) || !(pair.Value?.BoxedValue is KeyboardShortcut other))", hotkey, "every plugin's hotkeys, TSC's own included");
		AssertEx.Contains("FultonHotkeyRules.AlsoSetsOff(ours.MainKey, ours.Modifiers, other.MainKey, other.Modifiers)", hotkey);
	}

	[RegressionTest]
	private static void TickingTheF12BoxStartsOneRunAndUnticksIt()
	{
		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		string bind = FultonWindAndWinchTests.Between(settings, "DeveloperStartNow = config.Bind(DeveloperSection, \"Start a development run now\", false,", "PoseLabKey = config.Bind(");
		FultonWindAndWinchTests.AssertBefore(bind, "DeveloperStartNow.Value = false;", "DeveloperStartNow.SettingChanged +=", "a box left ticked when the game closed is not a request");
		string handler = FultonWindAndWinchTests.Between(bind, "DeveloperStartNow.SettingChanged +=", "};");
		FultonWindAndWinchTests.AssertBefore(handler, "s_startRequested = true;", "DeveloperStartNow.Value = false;");
		string take = FultonWindAndWinchTests.Between(settings, "internal static bool TakeStartRequest()", "internal static FultonAirframeKind ResolveAirframe()");
		FultonWindAndWinchTests.AssertBefore(take, "bool requested = s_startRequested;", "s_startRequested = false;", "one tick, one run");
		AssertEx.Contains("click it and press the key", settings, "the binding's description says how to record a key as the game sees it");
	}

	private static int Count(string text, string part)
	{
		int count = 0;
		for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
		{
			count++;
		}

		return count;
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);
}
