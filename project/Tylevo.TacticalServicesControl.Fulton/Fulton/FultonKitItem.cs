using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Interactive;
using EFT.InventoryLogic;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The carried Fulton kit, an item the Pilot sells. Dropped in a raid it shows the authored
/// kit model; looking at it offers "Deploy Fulton kit", which runs a pickup with the kit as the
/// payment: nothing is charged, a successful pickup is the real extraction, and if the pickup
/// fails before the catch the kit is put back on the ground.
/// </summary>
internal static class FultonKitItem
{
	public const string TemplateId = "66f51f3a0000000000000a10";
	public const string DeployActionName = "DEPLOY FULTON KIT";
	/// <summary>The kit's entry in its right-click menu in a raid (and the dynamic interaction's key).</summary>
	public const string DeployMenuName = "Deploy Fulton kit";
	public const string DeployMenuId = "TSC_FULTON_DEPLOY";
	/// <summary>A backpack's entry (inventory and ground) for the cargo Fulton.</summary>
	public const string CargoActionName = "FULTON TO STASH";
	public const string CargoMenuName = "Fulton to stash";
	public const string CargoMenuId = "TSC_FULTON_CARGO";
	/// <summary>Bag handle height the cargo flight is planned for.</summary>
	private const float CargoHarnessHeight = 0.5f;
	/// <summary>A thrown kit (or cargo) is deployed once it has come to rest, at most this long after the drop.</summary>
	private const float SettleTimeoutSeconds = 2.5f;
	/// <summary>The kit's own loot bundle, once built, has this in its path; the runtime model is then not needed.</summary>
	private const string OwnBundleMarker = "fulton_kit";
	/// <summary>How far the player may stand from the kit to deploy it.</summary>
	private const float MaxDeployDistance = 3f;

	public static bool IsKit(Item item) => item != null && item.TemplateId.ToString() == TemplateId;

	public static bool IsKit(LootItem loot) => loot != null && IsKit(loot.Item);

	/// <summary>Models currently dressed as the kit (pooled objects that must be undressed before reuse).</summary>
	private static readonly HashSet<int> s_dressed = new();

	/// <summary>True once the kit has its own loot bundle (then nothing is dressed or replaced).</summary>
	public static bool HasOwnBundle(Item item) => UsesOwnBundle(item);

	private static bool UsesOwnBundle(Item item)
	{
		string path = item?.Template?.Prefab?.path;
		return !string.IsNullOrEmpty(path) && path.IndexOf(OwnBundleMarker, StringComparison.OrdinalIgnoreCase) >= 0;
	}

	/// <summary>
	/// Until the kit has its own bundle the item borrows another item's prefab. On the ground
	/// it is shown as the authored kit instead: the borrowed meshes stop rendering and the kit
	/// sits where they were, on the same collider and physics.
	/// </summary>
	public static void DressLoot(LootItem loot, Item item)
	{
		try
		{
			if (loot == null || !IsKit(item) || UsesOwnBundle(item) || loot.transform.Find(LootVisualName) != null ||
			    FultonAvailability.IsFikaClient)
			{
				return;
			}

			FultonPropInstance kit = FultonPropLibrary.Instantiate("Kit", LootVisualName);
			if (kit == null)
			{
				return;
			}

			Transform root = loot.transform;
			Transform preview = root.Find(PreviewVisualName);
			if (preview != null)
			{
				// EFT builds world loot from the item's clean model, which the preview patch has already
				// dressed: that copy comes off before measuring, so one kit sits where the borrowed model was.
				preview.SetParent(null, false);
				Object.Destroy(preview.gameObject);
			}

			Bounds borrowed = LocalBounds(root, root.GetComponentsInChildren<Renderer>(includeInactive: true));
			foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(includeInactive: true))
			{
				// EFT's culling toggles Renderer.enabled; forceRenderingOff keeps them hidden regardless.
				renderer.forceRenderingOff = true;
			}

			Transform visual = kit.Root.transform;
			visual.SetParent(root, worldPositionStays: false);
			s_dressed.Add(root.gameObject.GetInstanceID());
			Bounds own = LocalBounds(root, visual.GetComponentsInChildren<Renderer>(includeInactive: true));
			if (borrowed.size.sqrMagnitude > 1e-6f && own.size.sqrMagnitude > 1e-6f)
			{
				// Same footprint centre and the same underside, so it rests where the item rests.
				Vector3 shift = borrowed.center - own.center;
				shift.y = borrowed.min.y - own.min.y;
				visual.localPosition += shift;
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton kit model could not be shown on the dropped kit: {ex.Message}");
		}
	}

	private const string LootVisualName = "TSC Fulton Kit (item)";

	private static Bounds LocalBounds(Transform root, IEnumerable<Renderer> renderers)
	{
		bool any = false;
		Bounds result = default;
		foreach (Renderer renderer in renderers)
		{
			MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
			Mesh mesh = filter != null ? filter.sharedMesh : null;
			if (mesh == null)
			{
				continue;
			}

			Bounds b = mesh.bounds;
			Matrix4x4 toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
			for (int i = 0; i < 8; i++)
			{
				Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
				Vector3 p = toRoot.MultiplyPoint3x4(corner);
				if (!any)
				{
					result = new Bounds(p, Vector3.zero);
					any = true;
				}
				else
				{
					result.Encapsulate(p);
				}
			}
		}

		return result;
	}

	private const string PreviewVisualName = "TSC Fulton Kit (preview)";

	/// <summary>
	/// The kit in the inspect window and wherever else EFT builds a clean model of it: shown as the
	/// authored kit, like the dropped kit (the borrowed model hidden, the kit in its place).
	/// </summary>
	public static void DressPreview(GameObject model, Item item)
	{
		try
		{
			if (model == null || !IsKit(item) || UsesOwnBundle(item) || model.transform.Find(PreviewVisualName) != null ||
			    FultonAvailability.IsFikaClient)
			{
				return;
			}

			FultonPropInstance kit = FultonPropLibrary.Instantiate("Kit", PreviewVisualName);
			if (kit == null)
			{
				return;
			}

			Transform root = model.transform;
			Bounds borrowed = LocalBounds(root, root.GetComponentsInChildren<Renderer>(includeInactive: true));
			foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(includeInactive: true))
			{
				renderer.forceRenderingOff = true;
			}

			Transform visual = kit.Root.transform;
			visual.SetParent(root, worldPositionStays: false);
			s_dressed.Add(root.gameObject.GetInstanceID());
			Bounds own = LocalBounds(root, visual.GetComponentsInChildren<Renderer>(includeInactive: true));
			if (borrowed.size.sqrMagnitude > 1e-6f && own.size.sqrMagnitude > 1e-6f)
			{
				// Centred where the borrowed model was, so the preview camera frames it the same way.
				visual.localPosition += borrowed.center - own.center;
			}

			foreach (Transform child in visual.GetComponentsInChildren<Transform>(includeInactive: true))
			{
				child.gameObject.layer = model.layer;
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton kit model could not be shown in the preview: {ex.Message}");
		}
	}

	/// <summary>Called for every object EFT returns to its pools: cheap unless it is one dressed as the kit.</summary>
	public static void UndressIfDressed(GameObject pooled)
	{
		if (pooled != null && s_dressed.Count > 0 && s_dressed.Remove(pooled.GetInstanceID()))
		{
			Undress(pooled);
		}
	}

	/// <summary>
	/// Pooled models go back to EFT's pool for reuse by the item the kit borrows its prefab from:
	/// take the kit off them and let the borrowed renderers draw again.
	/// </summary>
	public static void Undress(GameObject pooled)
	{
		try
		{
			if (pooled == null)
			{
				return;
			}

			bool dressed = false;
			foreach (string name in new[] { LootVisualName, PreviewVisualName })
			{
				Transform visual = pooled.transform.Find(name);
				if (visual != null)
				{
					dressed = true;
					visual.SetParent(null, false);
					Object.Destroy(visual.gameObject);
				}
			}

			if (dressed)
			{
				foreach (Renderer renderer in pooled.GetComponentsInChildren<Renderer>(includeInactive: true))
				{
					renderer.forceRenderingOff = false;
				}
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Fulton kit model could not be removed from a pooled model: {ex.Message}");
		}
	}

	// ---- Deploying from the inventory, and the cargo Fulton ----

	/// <summary>Items dropped on the way to a deployment, waiting for their loot to appear.</summary>
	private sealed class PendingDrop
	{
		public Player Player;
		public string KitId;
		/// <summary>The backpack dropped from the inventory with the kit (cargo from the inventory).</summary>
		public string CargoId;
		public LootItem KitLoot;
		/// <summary>The cargo's loot: dropped with the kit, or already on the ground (cargo from the ground).</summary>
		public LootItem CargoLoot;
		public float Since;
		public bool IsCargo => CargoId != null || CargoLoot != null;
		public bool IsComplete => KitLoot != null && (CargoId == null || CargoLoot != null);
	}

	private static PendingDrop s_pending;

	/// <summary>The kit, in the main player's own inventory, during a raid.</summary>
	public static bool CanOfferFromInventory(Player player, Item item) =>
		player != null && player.IsYourPlayer && IsKit(item) && IsInInventory(player, item);

	/// <summary>A backpack in the main player's own inventory, during a raid, with the cargo Fulton on.</summary>
	public static bool CanOfferCargoFromInventory(Player player, Item item) =>
		player != null && player.IsYourPlayer && CargoEnabled && FultonCargo.IsCargo(item) && IsInInventory(player, item);

	/// <summary>A backpack lying in the raid, with the cargo Fulton on and a kit in the inventory to send it with.</summary>
	public static bool CanOfferCargo(Player player, LootItem loot) =>
		player != null && player.IsYourPlayer && CargoEnabled && loot != null && FultonCargo.IsCargo(loot.Item) && FindKit(player) != null;

	private static bool CargoEnabled => FultonSettings.CargoFulton == null || FultonSettings.CargoFulton.Value;

	private static bool IsInInventory(Player player, Item item) =>
		item != null && player?.InventoryController != null && ReferenceEquals(item.Owner, player.InventoryController);

	/// <summary>
	/// Right-click "Deploy Fulton kit": the kit is dropped at the player's feet and deploys once it
	/// has come to rest, exactly as if they had dropped it and pressed Deploy. The site is checked
	/// first, so a refusal leaves the kit in the inventory.
	/// </summary>
	public static void TryDeployFromInventory(Player player, Item kit)
	{
		try
		{
			if (!CheckOffer(player) || !IsKit(kit))
			{
				return;
			}

			FultonSiteResult site = FultonSiteValidator.Evaluate(player, FultonSettings.CapturePlan());
			if (!site.Ok)
			{
				FireSupportPlugin.LogSource.LogInfo($"TSC Fulton kit site rejected before the drop: {site.Rejection} ({site.Detail}).");
				Warn(site.PlayerMessage);
				return;
			}

			Drop(player, kit, new PendingDrop { Player = player, KitId = kit.Id, Since = Time.time }, "Fulton kit");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton kit deploy from the inventory failed: {ex}");
		}
	}

	/// <summary>
	/// Right-click a backpack, "Fulton to stash": the backpack and a Fulton kit from the inventory are
	/// dropped at the player's feet, and the kit sends the backpack up once both have come to rest.
	/// </summary>
	public static void TrySendCargoFromInventory(Player player, Item backpack)
	{
		try
		{
			if (!CheckOffer(player) || !FultonCargo.IsCargo(backpack))
			{
				return;
			}

			if (!FultonCargo.CanSendItem(player, backpack, out string reason))
			{
				Warn(reason);
				return;
			}

			Item kit = FindKit(player, outside: backpack);
			if (kit == null)
			{
				Warn(FindKit(player) != null
					? "Take the Fulton kit out of the backpack first: it stays with you to send the bag."
					: "You need a Fulton kit in your inventory to send cargo home.");
				return;
			}

			var pending = new PendingDrop { Player = player, KitId = kit.Id, CargoId = backpack.Id, Since = Time.time };
			Drop(player, backpack, pending, "backpack", () => Drop(player, kit, pending, "Fulton kit"));
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton cargo from the inventory failed: {ex}");
		}
	}

	/// <summary>Looking at a backpack, "FULTON TO STASH": a kit from the inventory is dropped and sends the bag up.</summary>
	public static void TrySendCargo(Player player, LootItem backpack)
	{
		try
		{
			if (!CheckOffer(player))
			{
				return;
			}

			if (!FultonCargo.CanSend(player, backpack, out string reason))
			{
				Warn(reason);
				return;
			}

			Item kit = FindKit(player);
			if (kit == null)
			{
				Warn("You need a Fulton kit in your inventory to send cargo home.");
				return;
			}

			Vector3 offset = backpack.transform.position - player.Position;
			offset.y = 0f;
			if (offset.magnitude > MaxDeployDistance)
			{
				Warn("Stand next to the backpack to send it.");
				return;
			}

			Drop(player, kit, new PendingDrop { Player = player, KitId = kit.Id, CargoLoot = backpack, Since = Time.time }, "Fulton kit");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton cargo failed: {ex}");
		}
	}

	private static void Drop(Player player, Item item, PendingDrop pending, string what, Action then = null)
	{
		s_pending = pending;
		player.InventoryController.ThrowItem(item, downDirection: true, result =>
		{
			if (result != null && result.Failed)
			{
				if (ReferenceEquals(s_pending, pending))
				{
					s_pending = null;
				}

				FireSupportPlugin.LogSource.LogInfo($"TSC Fulton: the {what} could not be dropped: {result.Error}.");
				Warn($"The {what} could not be dropped.");
				return;
			}

			then?.Invoke();
		});
	}

	/// <summary>
	/// Every new loot item in the raid (LootItem.Init): the kit or backpack just dropped for a
	/// deployment is picked up here, and once everything is on the ground and at rest the kit deploys.
	/// </summary>
	public static void OnLootCreated(LootItem loot, Item item)
	{
		PendingDrop pending = s_pending;
		if (pending == null || loot == null || item == null)
		{
			return;
		}

		if (Time.time - pending.Since > 10f)
		{
			s_pending = null;
			return;
		}

		if (item.Id == pending.KitId)
		{
			pending.KitLoot = loot;
		}
		else if (pending.CargoId != null && item.Id == pending.CargoId)
		{
			pending.CargoLoot = loot;
		}
		else
		{
			return;
		}

		if (!pending.IsComplete)
		{
			return;
		}

		s_pending = null;
		// Both are watched while they settle (the bag too when it was already on the ground): either
		// taken meanwhile and nothing deploys.
		FultonDropSettler.Run(pending.KitLoot, pending.CargoLoot, SettleTimeoutSeconds, () =>
		{
			if (pending.IsCargo)
			{
				TryDeployCargo(pending.Player, pending.KitLoot, pending.CargoLoot);
			}
			else
			{
				TryDeploy(pending.Player, pending.KitLoot);
			}
		});
	}

	/// <summary>A Fulton kit in the player's inventory, not inside <paramref name="outside"/> (the bag being sent).</summary>
	private static Item FindKit(Player player, Item outside = null)
	{
		try
		{
			return player?.Inventory?.AllRealPlayerItems?.FirstOrDefault(item => IsKit(item) && (outside == null || !IsInside(item, outside)));
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static bool IsInside(Item item, Item container)
	{
		Item parent = item?.Parent?.Container?.ParentItem;
		for (int depth = 0; parent != null && depth < 32; depth++)
		{
			if (ReferenceEquals(parent, container))
			{
				return true;
			}

			parent = parent.Parent?.Container?.ParentItem;
		}

		return false;
	}

	/// <summary>The checks every deployment shares; warns why when it cannot go ahead.</summary>
	private static bool CheckOffer(Player player)
	{
		if (player == null || !player.IsYourPlayer || player.HealthController == null || !player.HealthController.IsAlive)
		{
			return false;
		}

		string reason = FultonAvailability.RestrictionReason;
		if (string.IsNullOrEmpty(reason) && !FireSupportServiceAvailability.IsServiceEnabled(ESupportType.Fulton))
		{
			reason = "Fulton pickups are disabled on this server.";
		}
		else if (string.IsNullOrEmpty(reason) && FultonSequence.AnyInProgress)
		{
			reason = "A Fulton pickup is already in progress.";
		}
		else if (string.IsNullOrEmpty(reason) && FultonPoseLab.IsActive)
		{
			reason = FultonPoseLab.BusyMessage;
		}

		if (!string.IsNullOrEmpty(reason))
		{
			Warn(reason);
			return false;
		}

		return true;
	}

	/// <summary>The cargo flight, from the bag's handle <paramref name="attachHeight"/> up (about half a metre).</summary>
	private static FultonFlightPlan CaptureCargoPlan(float attachHeight)
	{
		float height = float.IsNaN(attachHeight) ? CargoHarnessHeight : Mathf.Clamp(attachHeight, 0.2f, 1.2f);
		FultonFlightPlan plan = FultonFlightPlanner.Plan(FultonSettings.CaptureTuning(), height);
		return FultonFlightPlanner.IsAcceptable(plan, out _) ? plan : FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults, height);
	}

	/// <summary>
	/// Sends <paramref name="cargoLoot"/> (a backpack on the ground) home with the kit at
	/// <paramref name="kitLoot"/>: the kit is the payment, used up at the catch; the backpack is
	/// stowed for delivery at the catch; before the catch both are put back where they lie.
	/// </summary>
	public static void TryDeployCargo(Player player, LootItem kitLoot, LootItem cargoLoot)
	{
		try
		{
			if (!CheckOffer(player) || !IsKit(kitLoot) || cargoLoot == null)
			{
				return;
			}

			if (!FultonCargo.IsLooseLoot(kitLoot, kitLoot.Item))
			{
				FireSupportPlugin.LogSource.LogInfo("TSC Fulton cargo: the kit is no longer on the ground; nothing deployed.");
				return;
			}

			if (!FultonCargo.CanSend(player, cargoLoot, out string reason))
			{
				Warn(reason);
				return;
			}

			Vector3 kitPosition = kitLoot.transform.position;
			Vector3 between = kitPosition - cargoLoot.transform.position;
			between.y = 0f;
			if (between.magnitude > MaxDeployDistance)
			{
				Warn("Set the kit down beside the backpack.");
				return;
			}

			// The bag is hidden and its copy hung on the line first: the flight is planned for its handle.
			FultonCargo cargo = FultonCargo.Begin(player, cargoLoot);
			bool handedOver = false;
			try
			{
				handedOver = StartCargo(player, kitLoot, kitPosition, cargo);
			}
			finally
			{
				if (!handedOver)
				{
					// Refused or failed before a pickup took them on: both stay where they lie.
					cargo.Restore();
					if (kitLoot != null && !kitLoot.gameObject.activeSelf && FultonCargo.IsLooseLoot(kitLoot, kitLoot.Item))
					{
						kitLoot.gameObject.SetActive(true);
					}
				}
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton cargo deploy failed: {ex}");
		}
	}

	/// <summary>
	/// Plans and starts the cargo pickup. True once a pickup owns the bag and the kit (it settles them
	/// from then on); false when the site refuses it (warned, nothing changed).
	/// </summary>
	private static bool StartCargo(Player player, LootItem kitLoot, Vector3 kitPosition, FultonCargo cargo)
	{
		FultonFlightPlan plan = CaptureCargoPlan(cargo.AttachHeight);
		FultonSiteResult site = FultonSiteValidator.EvaluateAt(cargo.Ground, player.LookDirection, player.Rotation.x, plan,
			FultonSettings.ResolveAirframe(), FultonSiteValidator.CaptureWind());
		if (!site.Ok)
		{
			FireSupportPlugin.LogSource.LogInfo($"TSC Fulton cargo site rejected: {site.Rejection} ({site.Detail}).");
			Warn(site.PlayerMessage);
			return false;
		}

		plan = site.Plan ?? plan;
		Vector3 ground = FultonSiteValidator.TryFindGround(kitPosition + Vector3.up * 0.5f, out Vector3 hit, out _) ? hit : kitPosition;
		if (!FultonSiteValidator.IsCarriedKitSpotClear(ground, site.Site, plan, out string spotDetail))
		{
			FireSupportPlugin.LogSource.LogInfo($"TSC Fulton cargo kit spot rejected: {spotDetail}.");
			Warn("Set the kit down in the open, beside the backpack.");
			return false;
		}

		float yaw = kitLoot.transform.eulerAngles.y;
		var use = new KitUse(kitLoot);
		kitLoot.gameObject.SetActive(false);
		FultonSequence sequence = FultonSequence.Begin(player, site.Site, plan, new FultonSequenceOptions(
			developerRun: false,
			lowerInsteadOfExtract: false,
			extractionEndpoint: null,
			kitPosition: ground,
			kitYawDegrees: yaw,
			cargo: cargo,
			paymentPresent: () => use.IsPresent));
		sequence.Caught += _ => use.Consume();
		sequence.Settled += (_, outcome, settlement) =>
		{
			use.Settle(outcome, settlement);
			if (settlement == FultonSettlement.Refund)
			{
				if (outcome == FultonOutcome.RaidEnded)
				{
					cargo.Abandon();
				}
				else
				{
					cargo.Restore();
				}
			}
		};
		try
		{
			sequence.Launch();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton cargo could not start: {ex}");
			sequence.AbortInitialization(ex.Message);
		}

		return true;
	}

	/// <summary>Whether to offer the deploy action for this dropped kit, and why not when disabled.</summary>
	public static bool CanOffer(Player player, LootItem loot, out string reason)
	{
		reason = string.Empty;
		if (player == null || !player.IsYourPlayer || !IsKit(loot))
		{
			return false;
		}

		string restriction = FultonAvailability.RestrictionReason;
		if (!string.IsNullOrEmpty(restriction))
		{
			reason = restriction;
		}
		else if (!FireSupportServiceAvailability.IsServiceEnabled(ESupportType.Fulton))
		{
			reason = "Fulton pickups are disabled on this server.";
		}
		else if (FultonSequence.AnyInProgress)
		{
			reason = "A Fulton pickup is already in progress.";
		}
		else if (FultonPoseLab.IsActive)
		{
			reason = FultonPoseLab.BusyMessage;
		}

		return true;
	}

	/// <summary>Deploys the dropped kit at its own position. The kit is the payment.</summary>
	public static void TryDeploy(Player player, LootItem loot)
	{
		try
		{
			if (!CanOffer(player, loot, out string reason))
			{
				return;
			}

			if (!string.IsNullOrEmpty(reason))
			{
				Warn(reason);
				return;
			}

			if (player.HealthController == null || !player.HealthController.IsAlive)
			{
				return;
			}

			if (!FultonCargo.IsLooseLoot(loot, loot.Item))
			{
				FireSupportPlugin.LogSource.LogInfo("TSC Fulton: the kit is no longer on the ground; nothing deployed.");
				return;
			}

			Vector3 kitPosition = loot.transform.position;
			Vector3 offset = kitPosition - player.Position;
			offset.y = 0f;
			if (offset.magnitude > MaxDeployDistance)
			{
				Warn("Stand next to the kit to deploy it.");
				return;
			}

			FultonFlightPlan plan = FultonSettings.CapturePlan();
			FultonSiteResult site = FultonSiteValidator.Evaluate(player, plan);
			if (!site.Ok)
			{
				FireSupportPlugin.LogSource.LogInfo($"TSC Fulton kit site rejected: {site.Rejection} ({site.Detail}).");
				Warn(site.PlayerMessage);
				return;
			}

			// In wind the site was cleared for a leaning line: fly that plan.
			plan = site.Plan ?? plan;

			Vector3 ground = FultonSiteValidator.TryFindGround(kitPosition + Vector3.up * 0.5f, out Vector3 hit, out _)
				? hit
				: kitPosition;
			if (!FultonSiteValidator.IsCarriedKitSpotClear(ground, site.Site, plan, out string spotDetail))
			{
				FireSupportPlugin.LogSource.LogInfo($"TSC Fulton kit spot rejected: {spotDetail}.");
				Warn("Set the kit down in the open, on the ground beside you.");
				return;
			}

			float yaw = loot.transform.eulerAngles.y;
			GameObject lootObject = loot.gameObject;
			// The kit item leaves the world while its prop is in use; it is used up at the catch
			// and put back if the pickup ends before it.
			var use = new KitUse(loot);
			lootObject.SetActive(false);
			FultonSequence sequence;
			try
			{
				sequence = FultonSequence.Begin(player, site.Site, plan, new FultonSequenceOptions(
					developerRun: false,
					lowerInsteadOfExtract: false,
					extractionEndpoint: FultonExtraction.TryExtract,
					kitPosition: ground,
					kitYawDegrees: yaw,
					paymentPresent: () => use.IsPresent));
			}
			catch (Exception)
			{
				// No pickup took the kit on: it stays where it lies.
				lootObject.SetActive(true);
				throw;
			}

			sequence.Caught += _ => use.Consume();
			sequence.Settled += (_, outcome, settlement) => use.Settle(outcome, settlement);
			try
			{
				sequence.Launch();
			}
			catch (Exception ex)
			{
				FireSupportPlugin.LogSource.LogError($"TSC Fulton kit could not start: {ex}");
				sequence.AbortInitialization(ex.Message);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC Fulton kit deploy failed: {ex}");
		}
	}

	/// <summary>
	/// The one deployed kit item: used up once (at the catch, or when the pickup settles as
	/// committed) or put back once when the pickup ends before the catch.
	/// </summary>
	private sealed class KitUse
	{
		private readonly LootItem _loot;
		private readonly Item _item;
		private readonly GameObject _object;
		private bool _done;

		public KitUse(LootItem loot)
		{
			_loot = loot;
			_item = loot.Item;
			_object = loot.gameObject;
		}

		/// <summary>The kit is still lying where it was set down, as raid loot (hidden while in use).</summary>
		public bool IsPresent => FultonCargo.IsLooseLoot(_loot, _item);

		public void Settle(FultonOutcome outcome, FultonSettlement settlement)
		{
			if (settlement != FultonSettlement.Refund)
			{
				Consume();
			}
			else if (outcome == FultonOutcome.RaidEnded)
			{
				// The world is being torn down; leave the loot to it.
				_done = true;
			}
			else
			{
				Restore();
			}
		}

		public void Consume()
		{
			if (_done)
			{
				return;
			}

			_done = true;
			try
			{
				GameWorld world = Singleton<GameWorld>.Instance;
				// Never a loot object EFT has pooled and given to another item since.
				if (world != null && IsPresent)
				{
					world.DestroyLoot(_loot);
					FireSupportPlugin.LogSource.LogInfo("TSC Fulton kit used up at the catch.");
				}
				else
				{
					FireSupportPlugin.LogSource.LogWarning("TSC Fulton kit was no longer on the ground when it was to be used up.");
				}
			}
			catch (Exception ex)
			{
				FireSupportPlugin.LogSource.LogWarning($"TSC Fulton kit could not be removed: {ex.Message}");
			}
		}

		private void Restore()
		{
			if (_done)
			{
				return;
			}

			_done = true;
			if (_object != null && IsPresent)
			{
				_object.SetActive(true);
				FireSupportPlugin.LogSource.LogInfo("TSC Fulton kit returned to the ground: the pickup ended before the catch.");
			}
		}
	}

	private static void Warn(string message)
	{
		try
		{
			NotificationManager.DisplayWarningNotification(message, ENotificationDurationType.Default);
		}
		catch (Exception)
		{
		}
	}
}

/// <summary>
/// Waits for dropped loot to come to rest (its rigidbody asleep or gone, or nearly still), at most a
/// few seconds, then runs the deployment. A scene object of its own, so a pooled loot object never
/// carries it into another use; it gives up if the loot is picked up or removed meanwhile.
/// </summary>
internal sealed class FultonDropSettler : MonoBehaviour
{
	private const float StillSpeed = 0.15f;
	private const float StillSeconds = 0.25f;

	private LootItem _first;
	private LootItem _second;
	private string _firstId;
	private string _secondId;
	private Action _then;
	private float _timeout;
	private float _age;
	private float _still;

	public static void Run(LootItem first, LootItem second, float timeoutSeconds, Action then)
	{
		var go = new GameObject("TSC Fulton Drop Settler");
		FultonDropSettler settler = go.AddComponent<FultonDropSettler>();
		settler._first = first;
		settler._second = second;
		settler._firstId = first != null ? first.ItemId : null;
		settler._secondId = second != null ? second.ItemId : null;
		settler._then = then;
		settler._timeout = timeoutSeconds;
	}

	private void Update()
	{
		try
		{
			_age += Time.deltaTime;
			if (!IsPresent(_first, _firstId) || (_second != null && !IsPresent(_second, _secondId)))
			{
				FireSupportPlugin.LogSource?.LogInfo("TSC Fulton: the dropped kit or cargo was picked up before it came to rest; nothing deployed.");
				Destroy(gameObject);
				return;
			}

			bool still = IsStill(_first) && (_second == null || IsStill(_second));
			_still = still ? _still + Time.deltaTime : 0f;
			if (_still < StillSeconds && _age < _timeout)
			{
				return;
			}

			Action then = _then;
			_then = null;
			Destroy(gameObject);
			then?.Invoke();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogError($"TSC Fulton deploy after the drop failed: {ex}");
			Destroy(gameObject);
		}
	}

	private static bool IsPresent(LootItem loot, string id) =>
		loot != null && loot.gameObject.activeInHierarchy && loot.ItemId == id && FultonCargo.IsLooseLoot(loot, loot.Item);

	private static bool IsStill(LootItem loot)
	{
		Rigidbody body = loot.RigidBody;
		return body == null || body.IsSleeping() || body.velocity.sqrMagnitude < StillSpeed * StillSpeed;
	}
}
