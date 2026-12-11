using EFT.UI;
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// EFT's own extraction countdown ("Extraction in 10.4", the panel an extraction point shows while you
/// wait in it), run from the hook-up while the aircraft tows the player and the winch reels them up to
/// it, so the ride reads as the extraction it is. It runs out as the winch reaches the bay and the
/// extraction is called; while the view fades to black for that, it is kept above the black
/// (<see cref="KeepAboveFade"/>). A cue only: the extraction never depends on it, and nothing here
/// throws.
/// </summary>
internal static class FultonExtractionCountdown
{
	/// <summary>How often the countdown is put back after EFT took its panel down, at most, per ride.</summary>
	private const int MaxShowsAgain = 3;

	/// <summary>Not put back with less than this left: EFT's panel fades its label in over its first 1.5 s.</summary>
	private const float MinSecondsToShowAgain = 1f;

	private static BattleUIPanelExitTrigger s_panel;
	private static float s_endsAt;
	private static int s_shownAgain;
	/// <summary>The canvas added to the panel to lift it over the fade; removed again whenever the countdown ends.</summary>
	private static Canvas s_lift;
	/// <summary>The lift was found impossible for this countdown (logged once).</summary>
	private static bool s_liftRefused;

	/// <summary>The panel EFT shows at extraction points; null outside a raid's UI.</summary>
	private static BattleUIPanelExitTrigger Panel
	{
		get
		{
			if (!MonoBehaviourSingleton<GameUI>.Instantiated)
			{
				return null;
			}

			GameUI ui = MonoBehaviourSingleton<GameUI>.Instance;
			return ui != null && ui.BattleUiPanelExitTrigger != null ? ui.BattleUiPanelExitTrigger : null;
		}
	}

	/// <summary>Whether the countdown started here is still on screen and running.</summary>
	public static bool IsRunning
	{
		get
		{
			try
			{
				return s_panel != null && s_panel.gameObject.activeInHierarchy && Time.time < s_endsAt;
			}
			catch (Exception)
			{
				return false;
			}
		}
	}

	/// <summary>Counts down <paramref name="seconds"/> to the extraction call. True when it is on screen.</summary>
	public static bool Show(float seconds)
	{
		try
		{
			ReleaseLift();
			s_panel = null;
			s_liftRefused = false;
			s_shownAgain = 0;
			BattleUIPanelExitTrigger panel = Panel;
			if (panel == null || !(seconds > 0f))
			{
				FireSupportPlugin.LogSource?.LogInfo("TSC Fulton: no extraction countdown panel in this raid's UI; the ride runs without it.");
				return false;
			}

			Transform parent = panel.transform.parent;
			if (parent != null && !parent.gameObject.activeInHierarchy)
			{
				// Its countdown runs on the panel itself, which cannot run under a hidden HUD.
				FireSupportPlugin.LogSource?.LogInfo("TSC Fulton: EFT's HUD is hidden; the ride runs without the extraction countdown.");
				return false;
			}

			panel.Show(seconds);
			s_panel = panel;
			s_endsAt = Time.time + seconds;
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton extraction countdown shown: {seconds:0.0}s to the extraction.");
			return true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton extraction countdown unavailable: {ex.Message}");
			return false;
		}
	}

	/// <summary>
	/// Once a frame during the ride: puts the countdown back if EFT took its panel down meanwhile. EFT
	/// closes it whenever the player leaves an extraction zone (as the tow does when the pickup was
	/// braced in one) and when TSC's UH-60 zone goes. A few times at most per ride.
	/// </summary>
	public static void KeepShowing()
	{
		try
		{
			BattleUIPanelExitTrigger panel = s_panel;
			if (panel == null || panel.gameObject.activeSelf || s_shownAgain >= MaxShowsAgain)
			{
				return;
			}

			float left = s_endsAt - Time.time;
			Transform parent = panel.transform.parent;
			if (left < MinSecondsToShowAgain || (parent != null && !parent.gameObject.activeInHierarchy))
			{
				return;
			}

			s_shownAgain++;
			panel.Show(left);
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton extraction countdown shown again, {left:0.0}s left: EFT had taken its panel down.");
		}
		catch (Exception ex)
		{
			s_shownAgain = MaxShowsAgain;
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton extraction countdown could not be shown again: {ex.Message}");
		}
	}

	/// <summary>
	/// While the fade to black is up (call every frame it is): keeps the running countdown above it, by
	/// giving its panel a canvas of its own one order over the fade. Once the countdown has ended the
	/// panel gets its own sorting back. Where EFT's HUD is not drawn as an overlay, the black covers the
	/// countdown for its last moment instead (logged once).
	/// </summary>
	public static void KeepAboveFade()
	{
		try
		{
			if (!IsRunning)
			{
				ReleaseLift();
				return;
			}

			if (s_lift != null)
			{
				if (!s_lift.overrideSorting || s_lift.sortingOrder != FultonHudFade.CountdownOrder)
				{
					// Unity can drop an override set on a canvas that was not yet nested: set it again.
					s_lift.overrideSorting = true;
					s_lift.sortingLayerID = 0;
					s_lift.sortingOrder = FultonHudFade.CountdownOrder;
				}

				return;
			}

			if (s_liftRefused)
			{
				return;
			}

			Canvas nearest = s_panel.GetComponentInParent<Canvas>(true);
			Canvas root = nearest != null ? nearest.rootCanvas : null;
			FultonHudDrawing drawing = root == null ? FultonHudDrawing.Other : root.renderMode switch
			{
				RenderMode.ScreenSpaceOverlay => FultonHudDrawing.Overlay,
				RenderMode.ScreenSpaceCamera when root.worldCamera == null => FultonHudDrawing.Overlay,
				RenderMode.ScreenSpaceCamera => FultonHudDrawing.Camera,
				_ => FultonHudDrawing.Other,
			};
			bool ownCanvas = s_panel.GetComponent<Canvas>() != null;
			if (!FultonHudFade.CanLift(drawing, ownCanvas))
			{
				s_liftRefused = true;
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton: the extraction countdown stays under the fade to black (EFT's HUD is drawn {drawing}{(ownCanvas ? ", its panel has a canvas of its own" : "")}).");
				return;
			}

			Canvas lift = s_panel.gameObject.AddComponent<Canvas>();
			lift.overrideSorting = true;
			lift.sortingLayerID = 0;
			lift.sortingOrder = FultonHudFade.CountdownOrder;
			// The label is TextMeshPro, which needs the root's extra vertex channels on its canvas.
			lift.additionalShaderChannels = root.additionalShaderChannels;
			s_lift = lift;
			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton extraction countdown kept above the fade to black (EFT's HUD '{root.name}' at order {root.sortingOrder}, the countdown at {FultonHudFade.CountdownOrder}, the fade at {FultonHudFade.TopOrder}).");
		}
		catch (Exception ex)
		{
			s_liftRefused = true;
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton extraction countdown could not be kept above the fade: {ex.Message}");
			ReleaseLift();
		}
	}

	/// <summary>
	/// Takes the countdown down early: the pickup ended some other way (set down, recovered, died,
	/// stopped). Once it has run out EFT has taken it down itself, and a countdown EFT shows later
	/// (at a real extraction point) is never touched. The panel always gets its own sorting back.
	/// </summary>
	public static void Close()
	{
		ReleaseLift();
		bool running = IsRunning;
		BattleUIPanelExitTrigger panel = s_panel;
		s_panel = null;
		if (!running)
		{
			return;
		}

		try
		{
			panel.Close();
			FireSupportPlugin.LogSource?.LogInfo("TSC Fulton extraction countdown taken down: the pickup did not end in the extraction.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton extraction countdown could not be closed: {ex.Message}");
		}
	}

	/// <summary>Removes the canvas that lifted the panel over the fade, so EFT's own countdowns sort as EFT made them.</summary>
	private static void ReleaseLift()
	{
		Canvas lift = s_lift;
		s_lift = null;
		if (lift == null)
		{
			return;
		}

		try
		{
			Object.Destroy(lift);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton extraction countdown's lift could not be removed: {ex.Message}");
		}
	}
}
