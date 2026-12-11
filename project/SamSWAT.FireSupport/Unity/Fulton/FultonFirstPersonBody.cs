using EFT;
using EFT.InventoryLogic;
using EFT.Visual;
using HarmonyLib;
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Draws the carried player's own body in first person while it is posed for the pickup: EFT hides
/// the torso and its gear in first person and shows a separate pair of first-person arms
/// (PlayerBody.UpdatePlayerRenders: the Body skin shadows only, the Hands skin on, the watch on;
/// Dress.AdjustShadowMode: rigs, armour and packs shadows only). Lying back on the line that left
/// trousers and two floating arms (playtest 5). From the brace, when the arms take the harness's
/// handles over EFT's own crouch and camera, to the end of the ride, the Body skin and the body-slot
/// gear are drawn, the first-person arms and watch are off, and the head and head-slot gear stay as
/// EFT has them (the camera is inside the head). Every way the ride ends hands rendering back to
/// EFT's own rules for the current point of view (<see cref="Restore"/>), and EFT re-applies its
/// modes when gear changes, so this is applied again every frame while it lasts. Anything this
/// changed is handed back even when drawing fails part way, and each step of the hand-back is
/// guarded on its own (a destroyed gear piece cannot keep the rest drawn).
/// </summary>
internal sealed class FultonFirstPersonBody
{
	/// <summary>Gear worn on the torso: drawn with the body.</summary>
	private static readonly EquipmentSlot[] BodySlots =
	{
		EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest, EquipmentSlot.Backpack, EquipmentSlot.ArmBand, EquipmentSlot.Scabbard,
	};

	/// <summary>Gear worn on the head: left as EFT has it in first person, drawn for an outside view.</summary>
	private static readonly EquipmentSlot[] HeadSlots =
	{
		EquipmentSlot.Headwear, EquipmentSlot.Earpiece, EquipmentSlot.Eyewear, EquipmentSlot.FaceCover,
	};

	private static readonly FieldInfo WatchesField = AccessTools.Field(typeof(PlayerBody), "_watches");

	private readonly Player _player;
	private bool _active;
	private bool _outside;
	private int _gearRenderers;
	private bool _failed;

	public FultonFirstPersonBody(Player player)
	{
		_player = player;
	}

	public bool IsActive => _active;

	/// <summary>
	/// Draws the body for this frame: in first person (<paramref name="outside"/> false) or for an
	/// outside view of the same pose (the pose lab's side view), when the head and its gear are drawn too.
	/// </summary>
	public void Apply(bool outside)
	{
		if (_failed)
		{
			return;
		}

		try
		{
			PlayerBody body = _player != null ? _player.PlayerBody : null;
			if (body == null)
			{
				return;
			}

			bool first = !_active;
			bool wasOutside = _outside;
			// From the first change on there is something to hand back, even if a later one fails.
			_active = true;
			if (!first && wasOutside && !outside)
			{
				// Back from an outside view: the head and its gear go back to EFT's first-person modes first.
				SetSkin(body, EBodyModelPart.Head, ShadowCastingMode.ShadowsOnly);
				foreach (EquipmentSlot slot in HeadSlots)
				{
					AdjustSlot(body, slot, EPointOfView.FirstPerson);
				}
			}

			_outside = outside;
			int gear = 0;
			SetSkin(body, EBodyModelPart.Body, ShadowCastingMode.On);
			if (outside)
			{
				SetSkin(body, EBodyModelPart.Head, ShadowCastingMode.On);
			}

			if (body.BodySkins.TryGetValue(EBodyModelPart.Hands, out LoddedSkin hands) && hands != null)
			{
				EnableSkin(hands, false);
			}

			if (WatchesField?.GetValue(body) is Component watches && watches != null && watches.gameObject.activeSelf)
			{
				watches.gameObject.SetActive(false);
			}

			foreach (EquipmentSlot slot in BodySlots)
			{
				gear += SetSlot(body, slot, ShadowCastingMode.On);
			}

			if (outside)
			{
				foreach (EquipmentSlot slot in HeadSlots)
				{
					gear += SetSlot(body, slot, ShadowCastingMode.On);
				}
			}

			if (first || outside != wasOutside || gear != _gearRenderers)
			{
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton first-person body: {(outside ? "outside view" : "first person")}: body drawn, first-person arms and watch off, " +
					$"{gear} gear renderers drawn, head {(outside ? "drawn" : "as EFT has it")}.");
			}

			_gearRenderers = gear;
		}
		catch (Exception ex)
		{
			_failed = true;
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton first-person body unavailable: {ex.Message}");
			// _active is already set: whatever was changed before the failure is handed back.
			Restore("failed");
		}
	}

	/// <summary>Hands rendering back to EFT's own rules for the point of view it is in now (no-op when not drawn).</summary>
	public void Restore(string why)
	{
		if (!_active)
		{
			return;
		}

		_active = false;
		_outside = false;
		PlayerBody body;
		try
		{
			body = _player != null ? _player.PlayerBody : null;
		}
		catch (Exception)
		{
			body = null;
		}

		if (body == null)
		{
			return;
		}

		EPointOfView pointOfView = EPointOfView.FirstPerson;
		string problems = null;
		try
		{
			pointOfView = body.PointOfView.Value;
			body.UpdatePlayerRenders(pointOfView, body.PlayerSide.Value);
		}
		catch (Exception ex)
		{
			// EFT's own pass stops at the first missing mesh: the same rules, mesh by mesh.
			problems = $"EFT's pass failed ({ex.Message}), its rules applied mesh by mesh";
			RestoreSkins(body, pointOfView);
		}

		int dresses = 0;
		int failed = 0;
		try
		{
			foreach (PlayerBody.SlotView view in body.SlotViews.GetValuesEnumerator())
			{
				if (view?.Dresses == null)
				{
					continue;
				}

				foreach (Dress dress in view.Dresses)
				{
					if (dress == null)
					{
						continue;
					}

					try
					{
						dress.AdjustShadowMode(pointOfView);
						dresses++;
					}
					catch (Exception)
					{
						// EFT's rule for the renderers that are still there.
						failed++;
						SetDress(dress, pointOfView != EPointOfView.FirstPerson ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly);
					}
				}
			}
		}
		catch (Exception ex)
		{
			problems = (problems != null ? problems + "; " : string.Empty) + $"gear: {ex.Message}";
		}

		if (failed > 0)
		{
			problems = (problems != null ? problems + "; " : string.Empty) + $"{failed} gear pieces set renderer by renderer";
		}

		if (problems == null)
		{
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton first-person body off ({why}): EFT's {pointOfView} rendering restored ({dresses} gear pieces).");
		}
		else
		{
			FireSupportPlugin.LogSource?.LogWarning(
				$"TSC Fulton first-person body off ({why}): EFT's {pointOfView} rendering restored ({dresses} gear pieces); {problems}.");
		}
	}

	/// <summary>PlayerBody.UpdatePlayerRenders's rules, skipping meshes that are gone: the first-person arms only in first person, the rest (not the legs) shadows only unless in third person, and the watch.</summary>
	private void RestoreSkins(PlayerBody body, EPointOfView pointOfView)
	{
		bool firstPerson = pointOfView == EPointOfView.FirstPerson;
		// Each part on its own: one that cannot be handed back (the same one that stopped EFT's pass) does not keep the rest.
		foreach (EBodyModelPart part in new[] { EBodyModelPart.Body, EBodyModelPart.Head, EBodyModelPart.Hands })
		{
			try
			{
				if (!body.BodySkins.TryGetValue(part, out LoddedSkin skin) || skin == null)
				{
					continue;
				}

				if (part == EBodyModelPart.Hands)
				{
					EnableSkin(skin, firstPerson);
				}
				else
				{
					SetSkin(body, part, pointOfView == EPointOfView.ThirdPerson ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly);
				}
			}
			catch (Exception ex)
			{
				FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton first-person body: {part} could not be handed back: {ex.Message}");
			}
		}

		try
		{
			if (WatchesField?.GetValue(body) is Component watches && watches != null)
			{
				watches.gameObject.SetActive(firstPerson);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton first-person body: the watch could not be handed back: {ex.Message}");
		}
	}

	/// <summary>Every renderer of a gear piece drawn as <paramref name="mode"/>, skipping any that are gone.</summary>
	private static void SetDress(Dress dress, ShadowCastingMode mode)
	{
		try
		{
			Renderer[] renderers = dress != null ? dress.Renderers : null;
			if (renderers == null)
			{
				return;
			}

			foreach (Renderer renderer in renderers)
			{
				if (renderer != null)
				{
					renderer.shadowCastingMode = mode;
				}
			}
		}
		catch (Exception)
		{
			// The piece went with the raid.
		}
	}

	private static void SetSkin(PlayerBody body, EBodyModelPart part, ShadowCastingMode mode)
	{
		if (!body.BodySkins.TryGetValue(part, out LoddedSkin skin) || skin == null || skin._lods == null)
		{
			return;
		}

		foreach (var lod in skin._lods)
		{
			SkinnedMeshRenderer renderer = lod != null ? lod.SkinnedMeshRenderer : null;
			if (renderer != null && renderer.shadowCastingMode != mode)
			{
				renderer.shadowCastingMode = mode;
			}
		}
	}

	private static void EnableSkin(LoddedSkin skin, bool on)
	{
		if (skin._lods == null)
		{
			return;
		}

		foreach (var lod in skin._lods)
		{
			SkinnedMeshRenderer renderer = lod != null ? lod.SkinnedMeshRenderer : null;
			if (renderer != null && renderer.enabled != on)
			{
				renderer.enabled = on;
			}
		}
	}

	/// <summary>Every renderer of the gear in <paramref name="slot"/> drawn as <paramref name="mode"/>; returns how many.</summary>
	private static int SetSlot(PlayerBody body, EquipmentSlot slot, ShadowCastingMode mode)
	{
		if (!body.SlotViews.ContainsKey(slot))
		{
			return 0;
		}

		PlayerBody.SlotView view = body.SlotViews.GetByKey(slot);
		if (view?.Dresses == null)
		{
			return 0;
		}

		int count = 0;
		foreach (Dress dress in view.Dresses)
		{
			Renderer[] renderers = dress != null ? dress.Renderers : null;
			if (renderers == null)
			{
				continue;
			}

			foreach (Renderer renderer in renderers)
			{
				if (renderer == null)
				{
					continue;
				}

				if (renderer.shadowCastingMode != mode)
				{
					renderer.shadowCastingMode = mode;
				}

				count++;
			}
		}

		return count;
	}

	private static void AdjustSlot(PlayerBody body, EquipmentSlot slot, EPointOfView pointOfView)
	{
		if (!body.SlotViews.ContainsKey(slot))
		{
			return;
		}

		PlayerBody.SlotView view = body.SlotViews.GetByKey(slot);
		if (view?.Dresses == null)
		{
			return;
		}

		foreach (Dress dress in view.Dresses)
		{
			// Unity's null: a destroyed piece is skipped (the ?. operator would not see it).
			if (dress == null)
			{
				continue;
			}

			try
			{
				dress.AdjustShadowMode(pointOfView);
			}
			catch (Exception)
			{
				SetDress(dress, pointOfView != EPointOfView.FirstPerson ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly);
			}
		}
	}
}
