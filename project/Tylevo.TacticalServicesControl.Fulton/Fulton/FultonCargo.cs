using Comfort.Common;
using Cysharp.Threading.Tasks;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The cargo Fulton's load: a backpack on the ground that a Fulton kit sends home. Until the catch
/// the backpack stays where it lies as raid loot, only hidden (so if the pickup ends before the
/// catch, or the raid ends, it is exactly where it was: lost, insured or picked up again by the
/// normal rules), and a copy of its model hangs on the line. At the catch it is moved into EFT's own
/// raid-delivery hold (the Transit or BTR delivery grid the UH-60 cargo also uses), which EFT sends
/// at the end of the raid, and its items are marked so the Pilot delivers them by message. Items in
/// that hold are not raid loot, so they are never also returned by insurance.
/// </summary>
internal sealed class FultonCargo : IDisposable
{
	/// <summary>Most a cargo pickup carries, as the UH-60 marker store accepts.</summary>
	private const int MaxItems = 4096;
	private static readonly Color PlaceholderOlive = new(0.3f, 0.32f, 0.22f);

	private readonly Player _player;
	private readonly LootItem _loot;
	private readonly Item _item;
	private readonly GameObject _lootObject;
	private readonly Vector3 _ground;
	private readonly Quaternion _restRotation;
	private GameObject _visual;
	private Vector3 _attachLocal;
	private bool _stowed;
	private bool _settled;

	private FultonCargo(Player player, LootItem loot, Vector3 ground)
	{
		_player = player;
		_loot = loot;
		_item = loot.Item;
		_lootObject = loot.gameObject;
		_ground = ground;
		_restRotation = loot.transform.rotation;
	}

	/// <summary>Where the bag lies.</summary>
	public Vector3 Ground => _ground;
	public bool IsStowed => _stowed;
	public string Name => _item?.ShortName?.Localized() ?? "cargo";

	/// <summary>The bag's carrying handle, where the line is clipped.</summary>
	public Vector3 LineAttach => _visual != null ? _visual.transform.TransformPoint(_attachLocal) : _ground + Vector3.up * 0.5f;

	/// <summary>Height of the handle above the ground, as the bag lies.</summary>
	public float AttachHeight { get; private set; } = 0.5f;

	/// <summary>The bag is still where it was left, as raid loot holding the same item.</summary>
	public bool IsIntact => !_stowed && _lootObject != null && IsLooseLoot(_loot, _item);

	/// <summary>Whether <paramref name="item"/> is something the cargo Fulton lifts (a backpack).</summary>
	public static bool IsCargo(Item item) => item is Backpack;

	/// <summary>
	/// <paramref name="loot"/> is still raid loot in the world holding <paramref name="item"/>: in the
	/// world's loot list, with the item still the root of the loot's own owner. EFT leaves a loot
	/// object's Item and ItemOwner set after the item is picked up (and pools the object), so those
	/// alone prove nothing: once taken, the item is addressed in someone's inventory instead.
	/// </summary>
	public static bool IsLooseLoot(LootItem loot, Item item)
	{
		try
		{
			if (loot == null || item == null || !ReferenceEquals(loot.Item, item) ||
			    !(item.CurrentAddress is OwnerItself own) || !ReferenceEquals(own._owner, loot.ItemOwner))
			{
				return false;
			}

			GameWorld world = Singleton<GameWorld>.Instance;
			return world != null && world.LootList.Contains(loot);
		}
		catch (Exception)
		{
			return false;
		}
	}

	/// <summary>
	/// Checks <paramref name="loot"/> can be sent: a backpack lying in the world, no quest items in
	/// it, and room in the raid's delivery hold that the move into it would succeed (simulated,
	/// nothing changes).
	/// </summary>
	public static bool CanSend(Player player, LootItem loot, out string reason)
	{
		Item item = loot != null ? loot.Item : null;
		if (!IsLooseLoot(loot, item))
		{
			reason = "The backpack is no longer there.";
			return false;
		}

		if (!CanSendItem(player, item, out reason) ||
		    !TryGetHold(player, out TransferItemsController controller, out Grid grid, out reason))
		{
			return false;
		}

		return TryMove(controller, grid, item, simulate: true, out reason);
	}

	/// <summary>The checks that need no loot yet: a backpack, no quest items, not too many items, and a delivery hold in this raid.</summary>
	public static bool CanSendItem(Player player, Item item, out string reason)
	{
		reason = string.Empty;
		if (player == null || item == null || !IsCargo(item))
		{
			reason = "Only a backpack can be sent by cargo Fulton.";
			return false;
		}

		List<Item> all = item.GetAllItems().ToList();
		if (all.Any(i => i.QuestItem))
		{
			reason = "Quest items cannot be sent by cargo Fulton. Take them out first.";
			return false;
		}

		if (all.Count > MaxItems)
		{
			reason = "Too many items for one cargo Fulton.";
			return false;
		}

		return TryGetHold(player, out _, out _, out reason);
	}

	/// <summary>Hides the bag where it lies and hangs a copy of it on the line. Null when that fails (nothing is changed).</summary>
	public static FultonCargo Begin(Player player, LootItem loot)
	{
		Vector3 ground = FultonSiteValidator.TryFindGround(loot.transform.position + Vector3.up * 0.4f, out Vector3 hit, out _)
			? hit
			: loot.transform.position;
		var cargo = new FultonCargo(player, loot, ground);
		try
		{
			cargo.BuildVisual();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton cargo visual: {ex.Message}; using a stand-in bag.");
			cargo.BuildPlaceholder();
		}

		cargo._lootObject.SetActive(false);
		cargo._visual.SetActive(true);
		cargo.Place(cargo.LineAttach, cargo._restRotation);
		return cargo;
	}

	/// <summary>Hangs the bag by its handle at <paramref name="attach"/>.</summary>
	public void Place(Vector3 attach, Quaternion rotation)
	{
		if (_visual == null)
		{
			return;
		}

		Transform t = _visual.transform;
		t.rotation = rotation;
		t.position = attach - t.TransformVector(_attachLocal);
	}

	/// <summary>On the ground as it was left (before the line lifts it).</summary>
	public void Rest()
	{
		if (_visual != null)
		{
			_visual.transform.SetPositionAndRotation(_lootObject != null ? _lootObject.transform.position : _ground, _restRotation);
		}
	}

	/// <summary>
	/// Whether the backpack can be stowed now: still lying where it was left and the move into the
	/// raid's delivery hold would succeed (simulated, nothing changes). Checked before the catch
	/// commits the kit, so a refused stow puts everything back.
	/// </summary>
	public bool CanStow(out string reason)
	{
		reason = string.Empty;
		if (_stowed)
		{
			return true;
		}

		if (!IsIntact)
		{
			reason = "The cargo is no longer where it was left.";
			return false;
		}

		return TryGetHold(_player, out TransferItemsController controller, out Grid grid, out reason) &&
		       TryMove(controller, grid, _item, simulate: true, out reason);
	}

	/// <summary>
	/// The aircraft has the line: moves the backpack into the raid's delivery hold, removes it from the
	/// raid's loot and marks it for the Pilot. False (and nothing changed) when it cannot.
	/// </summary>
	public bool TryStow(out string reason)
	{
		reason = string.Empty;
		if (_stowed)
		{
			return true;
		}

		if (!IsIntact)
		{
			reason = "The cargo is no longer where it was left.";
			return false;
		}

		if (!TryGetHold(_player, out TransferItemsController controller, out Grid grid, out reason) ||
		    !TryMove(controller, grid, _item, simulate: false, out reason))
		{
			return false;
		}

		// Moved: from here the bag is EFT's to deliver, whatever else happens.
		_stowed = true;
		_settled = true;
		if (!grid.Items.Contains(_item))
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton cargo move succeeded but {_item.Id} is not listed in the delivery grid yet.");
		}
		try
		{
			// No longer raid loot: never counted as lost (and insured) at the end of the raid.
			GameWorld world = Singleton<GameWorld>.Instance;
			if (world != null && world.LootList.Contains(_loot))
			{
				world.DestroyLoot(_loot);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton cargo loot cleanup: {ex.Message}");
		}

		string[] ids = _item.GetAllItems().Select(i => i.Id.ToString()).Distinct().Take(MaxItems).ToArray();
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton cargo stowed: {_item.ShortName?.Localized()} with {ids.Length - 1} item(s) inside, in the raid delivery hold.");
		MarkForPilotAsync(_player.ProfileId, ids).Forget();
		return true;
	}

	/// <summary>The pickup ended before the catch: the bag lies where it was, as loot again.</summary>
	public void Restore()
	{
		if (_settled)
		{
			return;
		}

		_settled = true;
		DestroyVisual();
		// Only a bag still lying there comes back: never a loot object EFT has pooled for reuse.
		if (_lootObject != null && !_stowed && IsLooseLoot(_loot, _item))
		{
			_lootObject.SetActive(true);
			FireSupportPlugin.LogSource?.LogInfo("TSC Fulton cargo returned to the ground: the pickup ended before the catch.");
		}
	}

	/// <summary>The raid is ending: leave the loot to it, remove only the copy.</summary>
	public void Abandon()
	{
		_settled = true;
		DestroyVisual();
	}

	public void HideVisual() => DestroyVisual();

	public void Dispose()
	{
		DestroyVisual();
	}

	private void DestroyVisual()
	{
		if (_visual != null)
		{
			Object.Destroy(_visual);
			_visual = null;
		}
	}

	private static async UniTaskVoid MarkForPilotAsync(string profileId, string[] ids)
	{
		try
		{
			bool marked = await FireSupportServerConfigClient.TryMarkUh60TransferAsync(profileId, ids);
			FireSupportPlugin.LogSource?.LogInfo(marked
				? $"TSC Fulton cargo marked for the Pilot ({ids.Length} item IDs)."
				: "TSC Fulton cargo could not be marked for the Pilot; it is delivered by the raid's own delivery service instead.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton cargo marker failed; native delivery remains: {ex.Message}");
		}
	}

	/// <summary>The raid's delivery hold (Transit first, then BTR) and the player's grid in it, as the UH-60 cargo uses.</summary>
	private static bool TryGetHold(Player player, out TransferItemsController controller, out Grid grid, out string reason)
	{
		grid = null;
		reason = string.Empty;
		GameWorld world = Singleton<GameWorld>.Instance;
		controller = world?.TransitController?.TransferItemsController;
		if (!IsUsable(controller))
		{
			controller = world?.BtrController?.TransferItemsController;
		}

		if (!IsUsable(controller))
		{
			controller = null;
			reason = "This raid has no item delivery (transit or BTR), so the Pilot cannot take cargo here.";
			return false;
		}

		string profileId = player.ProfileId;
		grid = FindGrid(controller, profileId);
		if (grid == null)
		{
			try
			{
				// EFT creates the player's grid when they first use a delivery service; never twice
				// (InitPlayerStash clears an existing one).
				controller.InitPlayerStash(player);
			}
			catch (Exception ex)
			{
				reason = "The raid's delivery hold could not be opened.";
				FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton cargo: InitPlayerStash failed: {ex.Message}");
				return false;
			}

			grid = FindGrid(controller, profileId);
		}

		if (grid == null)
		{
			reason = "The raid's delivery hold could not be opened.";
			return false;
		}

		return true;
	}

	private static bool IsUsable(TransferItemsController controller) =>
		controller?.Stash != null &&
		(controller.ServiceType == ETraderServiceType.TransitItemsDelivery || controller.ServiceType == ETraderServiceType.BtrItemsDelivery);

	private static Grid FindGrid(TransferItemsController controller, string profileId) =>
		controller?.Stash?.Grids?.FirstOrDefault(g => g != null && string.Equals(g.ID, profileId, StringComparison.Ordinal));

	/// <summary>
	/// Moves the bag from the raid's loot into the hold with the hold's own controller, as EFT itself
	/// moves staged cargo into it. Only ever a bag lying loose: never one in anyone's inventory.
	/// </summary>
	private static bool TryMove(TransferItemsController controller, Grid grid, Item item, bool simulate, out string reason)
	{
		reason = string.Empty;
		ItemController mover = controller?._transferController;
		if (mover == null || !(item.CurrentAddress is OwnerItself))
		{
			reason = "The Pilot cannot take this backpack.";
			return false;
		}

		GridItemAddress to = grid.FindLocationForItem(item);
		if (to == null)
		{
			reason = "There is no room for this backpack in the raid's delivery hold.";
			return false;
		}

		string error;
		try
		{
			var check = ItemManipulator.Move(item, to, mover, simulate: true);
			if (check.Failed)
			{
				error = check.Error?.ToString();
			}
			else if (simulate)
			{
				return true;
			}
			else
			{
				var done = ItemManipulator.Move(item, to, mover, simulate: false);
				if (done.Succeeded)
				{
					return true;
				}

				error = done.Error?.ToString();
			}
		}
		catch (Exception ex)
		{
			error = ex.Message;
		}

		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton cargo cannot be moved to the delivery hold: {error}.");
		reason = "The Pilot cannot take this backpack.";
		return false;
	}

	private void BuildVisual()
	{
		// A copy of the bag's model only: no loot, physics or colliders, so it can never be taken or
		// block anything. Copied from the inactive original, so nothing on the copy wakes up.
		bool wasActive = _lootObject.activeSelf;
		_lootObject.SetActive(false);
		try
		{
			_visual = Object.Instantiate(_lootObject, _lootObject.transform.position, _lootObject.transform.rotation);
		}
		finally
		{
			_lootObject.SetActive(wasActive);
		}

		_visual.name = "TSC Fulton Cargo";
		Strip(_visual);
		MeasureAttach();
	}

	private void BuildPlaceholder()
	{
		if (_visual != null)
		{
			Object.Destroy(_visual);
		}

		_visual = new GameObject("TSC Fulton Cargo (stand-in)");
		_visual.transform.SetPositionAndRotation(_ground, _restRotation);
		FultonPropFactory.Primitive(PrimitiveType.Cube, "Bag", _visual.transform, new Vector3(0f, 0.28f, 0f), Vector3.zero,
			new Vector3(0.45f, 0.55f, 0.28f), PlaceholderOlive);
		_visual.SetActive(false);
		MeasureAttach();
	}

	/// <summary>The handle: the top centre of the bag's model, in its own frame.</summary>
	private void MeasureAttach()
	{
		Renderer[] renderers = _visual.GetComponentsInChildren<Renderer>(includeInactive: true);
		Bounds? bounds = null;
		foreach (Renderer renderer in renderers)
		{
			MeshFilter filter = renderer.GetComponent<MeshFilter>();
			Mesh mesh = filter != null ? filter.sharedMesh : (renderer as SkinnedMeshRenderer)?.sharedMesh;
			if (mesh == null)
			{
				continue;
			}

			Matrix4x4 toRoot = _visual.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
			Bounds b = mesh.bounds;
			for (int i = 0; i < 8; i++)
			{
				Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
				Vector3 p = toRoot.MultiplyPoint3x4(corner);
				if (bounds.HasValue)
				{
					Bounds grown = bounds.Value;
					grown.Encapsulate(p);
					bounds = grown;
				}
				else
				{
					bounds = new Bounds(p, Vector3.zero);
				}
			}
		}

		Bounds local = bounds ?? new Bounds(new Vector3(0f, 0.28f, 0f), new Vector3(0.45f, 0.55f, 0.28f));
		_attachLocal = new Vector3(local.center.x, local.max.y, local.center.z);
		AttachHeight = Mathf.Max(0.2f, _visual.transform.TransformPoint(_attachLocal).y - _ground.y);
	}

	/// <summary>Leaves only the model: removes behaviours, physics, colliders and sounds from the copy.</summary>
	private static void Strip(GameObject copy)
	{
		for (int pass = 0; pass < 3; pass++)
		{
			foreach (Component component in copy.GetComponentsInChildren<Component>(includeInactive: true))
			{
				if (component == null || component is Transform || component is MeshFilter || component is Renderer || component is LODGroup)
				{
					continue;
				}

				try
				{
					Object.DestroyImmediate(component);
				}
				catch (Exception)
				{
					// Another component still requires it: the next pass gets it.
				}
			}
		}

		foreach (Renderer renderer in copy.GetComponentsInChildren<Renderer>(includeInactive: true))
		{
			// The original may have been dressed or culled: the copy always draws.
			renderer.forceRenderingOff = false;
			renderer.enabled = true;
		}
	}
}
