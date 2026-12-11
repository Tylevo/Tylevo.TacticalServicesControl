using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The Fulton hotkeys on the game's input and the loaded plugins' settings (rules in <see cref="FultonHotkeyRules"/>).</summary>
internal static class FultonHotkey
{
	/// <summary>
	/// True on the frame the binding's main key goes down with all its modifiers held. Other keys
	/// held at the time do not block it (BepInEx's IsDown ignores the press then), so a hotkey works
	/// while walking or sprinting.
	/// </summary>
	internal static bool Pressed(ConfigEntry<KeyboardShortcut> entry)
	{
		if (entry == null)
		{
			return false;
		}

		KeyboardShortcut shortcut = entry.Value;
		return FultonHotkeyRules.Fires(shortcut.MainKey, shortcut.Modifiers,
			key => UnityInput.Current.GetKeyDown(key), key => UnityInput.Current.GetKey(key));
	}

	/// <summary>The binding's main key went down this frame but not all its modifiers were held; <paramref name="missing"/> names them.</summary>
	internal static bool MainKeyWithoutModifiers(ConfigEntry<KeyboardShortcut> entry, out string missing)
	{
		missing = string.Empty;
		if (entry == null)
		{
			return false;
		}

		KeyboardShortcut shortcut = entry.Value;
		if (shortcut.MainKey == KeyCode.None || !UnityInput.Current.GetKeyDown(shortcut.MainKey))
		{
			return false;
		}

		string[] notHeld = shortcut.Modifiers.Where(modifier => !UnityInput.Current.GetKey(modifier))
			.Select(modifier => modifier.ToString()).ToArray();
		missing = string.Join(" + ", notHeld);
		return notHeld.Length > 0;
	}

	/// <summary>
	/// The other hotkeys in any loaded plugin's settings (TSC's own included) that a press of this
	/// binding can also set off, as "Plugin: Section > Name (keys)". EFT's own key bindings are not
	/// in these settings and are not listed.
	/// </summary>
	internal static List<string> AlsoOnTheKey(ConfigEntry<KeyboardShortcut> entry)
	{
		var found = new List<string>();
		if (entry == null)
		{
			return found;
		}

		KeyboardShortcut ours = entry.Value;
		if (ours.MainKey == KeyCode.None)
		{
			return found;
		}

		foreach (PluginInfo info in Chainloader.PluginInfos.Values)
		{
			ConfigFile config = info?.Instance != null ? info.Instance.Config : null;
			if (config == null)
			{
				continue;
			}

			foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> pair in config)
			{
				if (ReferenceEquals(pair.Value, entry) || !(pair.Value?.BoxedValue is KeyboardShortcut other))
				{
					continue;
				}

				if (FultonHotkeyRules.AlsoSetsOff(ours.MainKey, ours.Modifiers, other.MainKey, other.Modifiers))
				{
					found.Add($"{info.Metadata.Name}: {pair.Key.Section} > {pair.Key.Key} ({other})");
				}
			}
		}

		return found;
	}
}
