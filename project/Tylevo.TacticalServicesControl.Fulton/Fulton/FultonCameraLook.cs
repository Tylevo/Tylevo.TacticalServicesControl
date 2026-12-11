using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The game camera's look on a camera of the mod's own (round 16, for the aircraft camera: its feed was dark, as through
/// sunglasses). EFT makes its picture with image effects on its own camera: PRISM's exposure, tone mapping and colour
/// look-up, Time of Day's atmospheric scattering (the haze that lightens everything with distance; on the lens it also stands
/// in where EFT's own MBOIT version does it for the game camera), and the brightness, contrast, gamma and sharpening of the
/// Colorful effects. <c>Camera.CopyFrom</c> carries a camera's settings, not its components, so a second camera draws the
/// scene without any of them (EFT's own optic camera has its own set, kept in step with the game camera's every frame). These
/// are copied onto the second camera in the game camera's order, the ones that are on there: their settings only (values,
/// shaders and texture assets), never a material, a render texture, a 3D colour look-up (PRISM destroys its own when it is
/// switched off, and makes one from the 2D look-up when it has none), a camera or anything else of the game camera's, so each
/// copy makes its own and the game's picture is never touched; and before a copy goes, what it was given is taken back from
/// it (<see cref="Release"/>). What belongs to your own view (night vision, the depth of field, the inventory's blur) is
/// turned off on the copies, and what their render leaves in the shaders' globals is put back as it was once it has drawn.
/// </summary>
internal static class FultonCameraLook
{
	/// <summary>The effects that make EFT's look, by type name; everything else on the game camera follows your player.</summary>
	internal static readonly string[] Effects = { "TOD_Scattering", "PrismEffects", "CC_BrightnessContrastGamma", "CC_Sharpen" };

	/// <summary>
	/// Copied whether it is on on the game camera or not: EFT switches Time of Day's scattering off where its own MBOIT version
	/// does the atmosphere, and that one works with the game camera's transparency renderer, which the lens has not got, so on
	/// the lens Time of Day's own stands in for it.
	/// </summary>
	internal static readonly string[] EvenWhenOff = { "TOD_Scattering" };

	/// <summary>
	/// Switches turned off on the copies: what belongs to your own view (night vision, the depth of field on what you look at,
	/// the inventory's blur), what writes into the shaders' globals for the game camera's next render (PRISM's parent depth and
	/// ambient occlusion for its dependents), and what follows something in the scene a copy is not given (the god rays' sun).
	/// </summary>
	internal static readonly string[] YourViewOnly =
	{
		"useNightVision", "useDof", "useNearDofBlur", "useFullScreenBlur", "useUIBlur", "useChromaticBlur", "useAmbientObscurance",
		"isParentPrism", "debugDofPass", "aoShowDebug", "useRays", "_mboit",
	};

	/// <summary>The shaders' globals the atmospheric scattering sets from the camera that draws it (TOD_Scattering).</summary>
	private static readonly int s_density = Shader.PropertyToID("_Density");
	private static readonly int s_scatteringTexture = Shader.PropertyToID("_ScatteringTex");

	private static bool s_captured;
	private static Vector4 s_densityBefore;
	private static Texture s_scatteringBefore;

	/// <summary>
	/// Copies the game camera's look onto <paramref name="to"/> (its object inactive, so each copy wakes with its settings in
	/// place), HDR as the game camera has it; returns what it copied, for the log.
	/// </summary>
	internal static string CopyOnto(Camera from, Camera to)
	{
		var copied = new List<string>();
		var skipped = new List<string>();
		foreach (Behaviour effect in from.GetComponents<Behaviour>())
		{
			if (effect == null || Array.IndexOf(Effects, effect.GetType().Name) < 0)
			{
				continue;
			}

			bool evenWhenOff = Array.IndexOf(EvenWhenOff, effect.GetType().Name) >= 0;
			if (!effect.enabled && !evenWhenOff)
			{
				skipped.Add(effect.GetType().Name + " (off on the game camera)");
				continue;
			}

			try
			{
				Component copy = to.gameObject.AddComponent(effect.GetType());
				CopySettings(effect, copy);
				foreach (string name in YourViewOnly)
				{
					SetBool(copy, name, false);
				}

				copied.Add(effect.enabled ? effect.GetType().Name : effect.GetType().Name + " (off on the game camera: on here)");
			}
			catch (Exception ex)
			{
				skipped.Add($"{effect.GetType().Name} ({ex.GetType().Name}: {ex.Message})");
			}
		}

		if (copied.Count > 0)
		{
			to.allowHDR = from.allowHDR;
			// Last in the chain: what the copies left in the shaders' globals goes back as it was.
			to.gameObject.AddComponent<FultonCameraLookEnd>();
		}

		string text = copied.Count > 0 ? string.Join(", ", copied) : "none";
		return skipped.Count > 0 ? $"{text}; not copied: {string.Join(", ", skipped)}" : text;
	}

	/// <summary>
	/// Once the lens is active: each copy that sets itself up in its Start (Time of Day's scattering makes its material there)
	/// does it now, so the copies can draw this frame (a component switched on in a frame's late update starts the next frame,
	/// after the frame has been drawn).
	/// </summary>
	internal static void Wake(GameObject lens)
	{
		foreach (Behaviour effect in lens.GetComponents<Behaviour>())
		{
			if (effect == null || Array.IndexOf(Effects, effect.GetType().Name) < 0)
			{
				continue;
			}

			MethodInfo init = effect.GetType().GetMethod("Init", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
			init?.Invoke(effect, null);
		}
	}

	/// <summary>
	/// A component's settings onto another of its type: the fields Unity keeps in a scene (public, or marked to be kept) holding
	/// values, shaders or textures. Not materials, render textures, components or collections: each copy makes its own.
	/// </summary>
	internal static void CopySettings(Component from, Component to)
	{
		for (Type type = from.GetType(); type != null && type != typeof(MonoBehaviour) && type != typeof(Behaviour); type = type.BaseType)
		{
			foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{
				if (field.IsInitOnly || field.IsLiteral || field.IsNotSerialized)
				{
					continue;
				}

				if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), false))
				{
					continue;
				}

				if (!IsSetting(field.FieldType))
				{
					continue;
				}

				object value = field.GetValue(from);
				if (value is RenderTexture || value is Texture3D)
				{
					continue;
				}

				field.SetValue(to, value);
			}
		}
	}

	/// <summary>
	/// Whether a field of this type is a setting to copy: a value (numbers, switches, colours, vectors), a shader or a texture
	/// asset. Not a render texture or a 3D look-up: an effect makes those itself, and destroys them.
	/// </summary>
	internal static bool IsSetting(Type type) =>
		type.IsValueType || type == typeof(string) || IsAsset(type);

	private static bool IsAsset(Type type) =>
		typeof(Shader).IsAssignableFrom(type) || typeof(ComputeShader).IsAssignableFrom(type) ||
		(typeof(Texture).IsAssignableFrom(type) && !typeof(RenderTexture).IsAssignableFrom(type) && !typeof(Texture3D).IsAssignableFrom(type));

	/// <summary>
	/// Before the lens goes: the shaders and textures each copy was given are taken back from it, so that nothing it does as it
	/// is switched off or destroyed can touch the game camera's (what it made itself it still destroys).
	/// </summary>
	internal static void Release(GameObject lens)
	{
		foreach (Behaviour effect in lens.GetComponents<Behaviour>())
		{
			if (effect == null || Array.IndexOf(Effects, effect.GetType().Name) < 0)
			{
				continue;
			}

			for (Type type = effect.GetType(); type != null && type != typeof(MonoBehaviour) && type != typeof(Behaviour); type = type.BaseType)
			{
				foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
				{
					if (field.IsInitOnly || field.IsLiteral || field.IsNotSerialized || !IsAsset(field.FieldType))
					{
						continue;
					}

					if (field.IsPublic || field.IsDefined(typeof(SerializeField), false))
					{
						field.SetValue(effect, null);
					}
				}
			}
		}
	}

	private static void SetBool(Component component, string name, bool value)
	{
		for (Type type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
		{
			FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
			if (field != null && field.FieldType == typeof(bool))
			{
				field.SetValue(component, value);
				return;
			}
		}
	}

	/// <summary>Just before the lens draws: the shaders' globals its copies will set, as the game left them.</summary>
	internal static void Capture()
	{
		s_densityBefore = Shader.GetGlobalVector(s_density);
		s_scatteringBefore = Shader.GetGlobalTexture(s_scatteringTexture);
		s_captured = true;
	}

	/// <summary>Once the lens has drawn, its effects and all: the globals back as the game left them.</summary>
	internal static void Restore()
	{
		if (!s_captured)
		{
			return;
		}

		s_captured = false;
		Shader.SetGlobalVector(s_density, s_densityBefore);
		Shader.SetGlobalTexture(s_scatteringTexture, s_scatteringBefore);
		s_scatteringBefore = null;
	}
}

/// <summary>The last image effect on a lens with the game camera's look: passes the picture on and puts the shaders' globals back.</summary>
internal sealed class FultonCameraLookEnd : MonoBehaviour
{
	private void OnRenderImage(RenderTexture source, RenderTexture destination)
	{
		Graphics.Blit(source, destination);
		FultonCameraLook.Restore();
	}
}
