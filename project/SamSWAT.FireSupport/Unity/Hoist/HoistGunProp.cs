using Comfort.Common;
using EFT;
using EFT.AssetsManager;
using EFT.InventoryLogic;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The gun the hoist rider keeps in the right hand (<see cref="HoistHandHold.GunRight"/>): a copy of the gun in the
/// player's hands at the clip-on, made by the game's own item factory (ObjectsFactory.CreateItem, the gun with its
/// attachments, not animated), while EFT keeps the real gun put away (HoistPlayerCarrier: HideWeapon) until the ride
/// ends. It sits on the posed right palm by the gun's <c>weapon_R_hand_marker</c>, where the game itself puts the
/// palm (<see cref="HoistGunHold"/>). Only the gun in the hands is copied (a gun on the back is drawn there by EFT).
/// Cosmetic and local (in Fika the others see EFT's own pose): it has no colliders while held, it is drawn on the
/// body's layer, as a shadow only while the body is not drawn in first person, and any failure leaves the gun put
/// away as before. Every change to the copy is undone before it goes back to the game's pool.
/// </summary>
internal sealed class HoistGunProp : IDisposable
{
	private const string MarkerName = "weapon_R_hand_marker";
	private const string MarkerFallback = "weapon_R_IK_marker";

	private readonly GameObject _root;
	private readonly Vector3 _markerPosition;
	private readonly Quaternion _markerRotation;
	private readonly Vector3 _rootScale;
	private readonly List<(Renderer Renderer, ShadowCastingMode Shadows)> _renderers = new();
	private readonly List<(Collider Collider, bool Enabled)> _colliders = new();
	private readonly List<(Rigidbody Body, bool Kinematic)> _bodies = new();
	private readonly List<(GameObject Part, int Layer)> _layers = new();
	private Transform _palm;
	private bool _bare;
	private bool _disposed;

	private HoistGunProp(GameObject root, string name, int layer)
	{
		_root = root;
		Name = name;
		Transform t = root.transform;
		t.SetParent(null, false);
		t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
		if (!root.activeSelf)
		{
			root.SetActive(true);
		}

		Transform marker = FindDeep(t, MarkerName) ?? FindDeep(t, MarkerFallback);
		if (marker == null)
		{
			throw new InvalidOperationException("the gun's model has no right-hand marker");
		}

		_rootScale = t.localScale;
		_markerPosition = t.InverseTransformPoint(marker.position);
		_markerRotation = Quaternion.Inverse(t.rotation) * marker.rotation;
		foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
		{
			_colliders.Add((collider, collider.enabled));
			collider.enabled = false;
		}

		foreach (Rigidbody body in root.GetComponentsInChildren<Rigidbody>(true))
		{
			_bodies.Add((body, body.isKinematic));
			body.isKinematic = true;
		}

		if (layer >= 0)
		{
			foreach (Transform part in root.GetComponentsInChildren<Transform>(true))
			{
				_layers.Add((part.gameObject, part.gameObject.layer));
				part.gameObject.layer = layer;
			}
		}

		foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
		{
			_renderers.Add((renderer, renderer.shadowCastingMode));
		}
	}

	/// <summary>The gun's name, for the log.</summary>
	public string Name { get; }

	/// <summary>
	/// A copy of the gun in <paramref name="player"/>'s hands, or null (logged) when the hands hold no gun or the copy cannot
	/// be made: the gun then stays put away and the right hand takes the hook, as before.
	/// </summary>
	public static HoistGunProp TryCreate(Player player)
	{
		GameObject made = null;
		try
		{
			if (player?.HandsController?.Item is not Weapon weapon)
			{
				FireSupportPlugin.LogSource?.LogInfo("TSC hoist gun hold: no gun in the hands at the clip-on; it stays put away and the right hand takes the hook.");
				return null;
			}

			ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
			if (factory == null)
			{
				FireSupportPlugin.LogSource?.LogWarning("TSC hoist gun hold: the game's item factory is not there; the gun stays put away.");
				return null;
			}

			made = factory.CreateItem(weapon, false);
			if (made == null)
			{
				FireSupportPlugin.LogSource?.LogWarning("TSC hoist gun hold: the game made no model of the gun; it stays put away.");
				return null;
			}

			var prop = new HoistGunProp(made, $"the gun {weapon.TemplateId}", BodyLayer(player));
			FireSupportPlugin.LogSource?.LogInfo($"TSC hoist gun hold: {prop.Name} in the right hand ({prop._renderers.Count} renderers); the left hand takes the hook.");
			return prop;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist gun hold unavailable ({ex.Message}); the gun stays put away.");
			if (made != null)
			{
				Release(made);
			}

			return null;
		}
	}

	/// <summary>Puts the gun in the hand whose palm bone is <paramref name="palm"/> (the game's marker on it).</summary>
	public void Attach(Transform palm)
	{
		if (_disposed || palm == null)
		{
			return;
		}

		_palm = palm;
		_root.transform.SetParent(palm, false);
		Follow();
	}

	/// <summary>
	/// Keeps the marker on the palm as the gun's own size, whatever scale EFT has on the arm's bones this frame (the copy is
	/// a child of the palm: it moves with every write of the pose).
	/// </summary>
	public void Follow()
	{
		if (_disposed || _palm == null)
		{
			return;
		}

		Vector3 lossy = _palm.lossyScale;
		float k = (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z)) / 3f;
		k = k > 1e-4f && float.IsFinite(k) ? k : 1f;
		Transform t = _root.transform;
		Quaternion turn = Quaternion.Inverse(_markerRotation);
		t.localRotation = turn;
		t.localScale = _rootScale / k;
		t.localPosition = -(turn * Vector3.Scale(_markerPosition, _rootScale)) / k;
	}

	/// <summary>A shadow only (<paramref name="bare"/>) or drawn in full: until the body is drawn in first person, the gun would hang in front of the camera on its own.</summary>
	public void SetFirstPersonBare(bool bare)
	{
		if (_disposed || _bare == bare)
		{
			return;
		}

		_bare = bare;
		foreach ((Renderer renderer, ShadowCastingMode shadows) in _renderers)
		{
			if (renderer != null)
			{
				renderer.shadowCastingMode = bare ? ShadowCastingMode.ShadowsOnly : shadows;
			}
		}
	}

	/// <summary>Undoes every change to the copy and gives it back to the game's pool.</summary>
	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		_disposed = true;
		_palm = null;
		try
		{
			foreach ((Renderer renderer, ShadowCastingMode shadows) in _renderers)
			{
				if (renderer != null)
				{
					renderer.shadowCastingMode = shadows;
				}
			}

			foreach ((GameObject part, int layer) in _layers)
			{
				if (part != null)
				{
					part.layer = layer;
				}
			}

			foreach ((Collider collider, bool enabled) in _colliders)
			{
				if (collider != null)
				{
					collider.enabled = enabled;
				}
			}

			foreach ((Rigidbody body, bool kinematic) in _bodies)
			{
				if (body != null)
				{
					body.isKinematic = kinematic;
				}
			}

			if (_root != null)
			{
				_root.transform.SetParent(null, false);
				_root.transform.localScale = _rootScale;
			}
		}
		catch (Exception)
		{
			// Went with the raid.
		}

		if (_root != null)
		{
			Release(_root);
		}
	}

	/// <summary>Back to the game's pool (where CreateItem took it from); destroyed if the pool will not take it.</summary>
	private static void Release(GameObject made)
	{
		try
		{
			AssetPoolObject.ReturnToPool(made, true);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist gun hold: the gun's copy could not go back to the game's pool ({ex.Message}); it is destroyed.");
			try
			{
				Object.Destroy(made);
			}
			catch (Exception)
			{
				// Went with the raid.
			}
		}
	}

	/// <summary>The layer EFT draws the player's body on (the copy is drawn as the body is), or -1.</summary>
	private static int BodyLayer(Player player)
	{
		try
		{
			SkinnedMeshRenderer skin = player.PlayerBody != null ? player.PlayerBody.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
			return skin != null ? skin.gameObject.layer : -1;
		}
		catch (Exception)
		{
			return -1;
		}
	}

	private static Transform FindDeep(Transform parent, string name)
	{
		if (parent.name == name)
		{
			return parent;
		}

		for (int i = 0; i < parent.childCount; i++)
		{
			Transform found = FindDeep(parent.GetChild(i), name);
			if (found != null)
			{
				return found;
			}
		}

		return null;
	}
}
