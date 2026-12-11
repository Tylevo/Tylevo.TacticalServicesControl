using System;
using System.Collections.Generic;
using UnityEngine;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// When a Fulton hotkey fires, and which other hotkeys the same press can set off. Pure, so the
/// regression tests run it; <see cref="FultonHotkey"/> applies it to the game's input and the
/// loaded plugins' settings.
/// </summary>
internal static class FultonHotkeyRules
{
	/// <summary>
	/// A Fulton hotkey fires on the frame its main key goes down while every modifier of the binding
	/// is held. Other keys held at the time (W to walk, Shift to sprint) do not swallow the press, as
	/// they do for BepInEx's KeyboardShortcut.IsDown, which ignores a press while any other key is down.
	/// </summary>
	internal static bool Fires(KeyCode main, IEnumerable<KeyCode> modifiers, Func<KeyCode, bool> wentDown, Func<KeyCode, bool> held)
	{
		if (main == KeyCode.None || !wentDown(main))
		{
			return false;
		}

		foreach (KeyCode modifier in modifiers)
		{
			if (!held(modifier))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Whether pressing our binding can also set off another one: the same main key, and every
	/// modifier the other needs is one ours holds. A plain End is set off by our End and by our
	/// Ctrl+End; Ctrl+End is not set off by our plain End.
	/// </summary>
	internal static bool AlsoSetsOff(KeyCode ourMain, IEnumerable<KeyCode> ourModifiers, KeyCode otherMain, IEnumerable<KeyCode> otherModifiers)
	{
		if (ourMain == KeyCode.None || otherMain != ourMain)
		{
			return false;
		}

		var ours = new HashSet<KeyCode>(ourModifiers);
		foreach (KeyCode modifier in otherModifiers)
		{
			if (!ours.Contains(modifier))
			{
				return false;
			}
		}

		return true;
	}
}
