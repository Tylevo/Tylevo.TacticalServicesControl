using Comfort.Common;
using EFT;
using EFT.AssetsManager;
using EFT.SynchronizableObjects;
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>Which canopy brings the airdropped kit down (F12 "Kit parachute").</summary>
internal enum FultonKitParachute
{
	/// <summary>The parachute from EFT's own airdrops, borrowed from the raid like the transport aircraft.</summary>
	Native = 0,
	/// <summary>TSC's authored canopy.</summary>
	Authored = 1
}

/// <summary>Where the kit's parachute is this frame, in world space.</summary>
internal readonly struct FultonChutePose
{
	public FultonChutePose(Vector3 liftPoint, Quaternion kitRotation, Vector3 velocity, Vector3 away, float open01, float collapse01,
		float secondsOpening, float secondsLanded)
	{
		LiftPoint = liftPoint;
		KitRotation = kitRotation;
		Velocity = velocity;
		Away = away;
		Open01 = open01;
		Collapse01 = collapse01;
		SecondsOpening = secondsOpening;
		SecondsLanded = secondsLanded;
	}

	/// <summary>The kit's lifting point, the canister's closed lid: the canopy's lines or straps meet the load here.</summary>
	public Vector3 LiftPoint { get; }
	public Quaternion KitRotation { get; }
	/// <summary>The kit's velocity; the canopy trails it.</summary>
	public Vector3 Velocity { get; }
	/// <summary>Horizontal direction away from the player (the authored canopy falls over to it).</summary>
	public Vector3 Away { get; }
	public float Open01 { get; }
	public float Collapse01 { get; }
	/// <summary>Seconds since the canopy started to open; negative before.</summary>
	public float SecondsOpening { get; }
	/// <summary>Seconds since touchdown; negative before.</summary>
	public float SecondsLanded { get; }
}

internal interface IFultonChute : IDisposable
{
	void SetVisible(bool visible);
	void Pose(in FultonChutePose pose);
}

/// <summary>
/// The kit's parachute borrowed from EFT's airdrop: an airdrop crate is taken from the raid's object
/// pool the way <see cref="FultonAircraft"/> takes the transport aircraft, without any airdrop logic
/// attached. The crate itself is hidden and taken out of the world (colliders and physics off, flare
/// and dust off) and only its canopy is shown, scaled to the kit and hung over it. The canopy is
/// driven the way <c>EFT.Airdrop.ClientAirDrop</c> drives it: switched on with the animator's
/// <c>collision</c> bool false (its opening animation) while <c>_Crossfade</c> fades it in over 1 s;
/// at touchdown <c>collision</c> goes true (its collapse), and a second later it fades out over 1 s
/// and is switched off. Everything changed is put back before the crate returns to the pool.
/// </summary>
internal sealed class FultonNativeChute : IFultonChute
{
	/// <summary>ClientAirDrop.COLLISION_ANIMATOR_PARAMETER.</summary>
	internal const string CollisionParameter = "collision";
	/// <summary>ClientAirDrop._crossfade.</summary>
	internal const string CrossfadeProperty = "_Crossfade";
	/// <summary>ClientAirDrop.ParachuteDisplayingCoroutine: 0 to 1 over a second as the canopy opens.</summary>
	internal const float FadeInSeconds = 1f;
	/// <summary>ClientAirDrop.ParachuteFadeCoroutine: a second after touchdown, 1 to 0 over a second.</summary>
	internal const float FadeOutDelaySeconds = 1f;
	internal const float FadeOutSeconds = 1f;
	/// <summary>The canopy never leans further than this from vertical while it carries the kit.</summary>
	private const float MaxLeanDegrees = 25f;
	/// <summary>The crate is shrunk so its footprint matches the kit's, within these limits.</summary>
	private const float MinScale = 0.25f;
	private const float MaxScale = 1f;
	/// <summary>Used when the crate has no collision box to measure (EFT's crate is about this size).</summary>
	private static readonly Bounds FallbackCrateBox = new(new Vector3(0f, 0.6f, 0f), new Vector3(1.4f, 1.2f, 1.4f));

	private static readonly int Crossfade = Shader.PropertyToID(CrossfadeProperty);

	private readonly AirdropSynchronizableObject _crate;
	private readonly Transform _root;
	private readonly GameObject _parachute;
	private readonly Animator _animator;
	private readonly Material _material;
	private readonly Renderer[] _canopyRenderers;
	private readonly Material[] _canopyMaterials;
	private readonly bool[] _canopyEnabled;
	private readonly List<(Renderer Renderer, bool Enabled)> _hiddenRenderers = new();
	private readonly List<(Collider Collider, bool Enabled)> _colliders = new();
	private readonly List<(GameObject Effect, bool Active)> _effects = new();
	private readonly Rigidbody _body;
	private readonly bool _bodyKinematic;
	private readonly bool _bodyDetectsCollisions;
	private readonly Vector3 _originalScale;
	private readonly bool _parachuteWasActive;
	private readonly bool _crateWasActive;
	private readonly Vector3 _localTop;
	private readonly float _scale;

	private bool _visible;
	private bool _opened;
	private bool _closed;
	private bool _hiddenAfterLanding;
	private bool _sizeLogged;
	private bool _disposed;

	private FultonNativeChute(AirdropSynchronizableObject crate, float kitFootprint)
	{
		_crate = crate;
		_root = crate.transform;
		_parachute = crate.Parachute;
		_crateWasActive = crate.gameObject.activeSelf;
		_parachuteWasActive = _parachute.activeSelf;
		_animator = _parachute.GetComponent<Animator>();
		_originalScale = _root.localScale;

		// Out of the world: no physics, nothing to walk into, shoot or loot.
		_body = crate.GetComponent<Rigidbody>();
		if (_body != null)
		{
			_bodyKinematic = _body.isKinematic;
			_bodyDetectsCollisions = _body.detectCollisions;
			_body.isKinematic = true;
			_body.detectCollisions = false;
		}

		foreach (Collider collider in crate.GetComponentsInChildren<Collider>(true))
		{
			_colliders.Add((collider, collider.enabled));
			collider.enabled = false;
		}

		foreach (GameObject effect in new[] { crate.AirdropFlare, crate.AirdropDust })
		{
			if (effect != null)
			{
				_effects.Add((effect, effect.activeSelf));
				effect.SetActive(false);
			}
		}

		// Only the canopy shows. EFT's ReturnToPool disables every renderer, so the canopy's are switched on.
		Transform canopy = _parachute.transform;
		_canopyRenderers = _parachute.GetComponentsInChildren<Renderer>(true);
		_canopyMaterials = new Material[_canopyRenderers.Length];
		_canopyEnabled = new bool[_canopyRenderers.Length];
		foreach (Renderer renderer in crate.GetComponentsInChildren<Renderer>(true))
		{
			if (!renderer.transform.IsChildOf(canopy))
			{
				_hiddenRenderers.Add((renderer, renderer.enabled));
				renderer.enabled = false;
			}
		}

		// One material for the whole canopy, as ClientAirDrop.SetSyncObject does, so one fade covers it.
		Material source = _canopyRenderers.Length > 0 ? _canopyRenderers[0].sharedMaterial : null;
		_material = source != null ? new Material(source) { name = source.name + " (TSC Fulton)" } : null;
		for (int i = 0; i < _canopyRenderers.Length; i++)
		{
			Renderer renderer = _canopyRenderers[i];
			_canopyMaterials[i] = renderer.sharedMaterial;
			_canopyEnabled[i] = renderer.enabled;
			if (_material != null)
			{
				renderer.sharedMaterial = _material;
			}

			renderer.enabled = true;
		}

		SetFade(0f);

		// The crate's top centre is where its straps end; it is scaled so its footprint matches the kit's.
		Bounds box = MeasureCrate(crate);
		_localTop = new Vector3(box.center.x, box.max.y, box.center.z);
		float footprint = Mathf.Max(0.1f, Mathf.Max(box.size.x * Mathf.Abs(_originalScale.x), box.size.z * Mathf.Abs(_originalScale.z)));
		_scale = Mathf.Clamp(kitFootprint / footprint, MinScale, MaxScale);
		_root.localScale = _originalScale * _scale;

		_parachute.SetActive(false);
		crate.gameObject.SetActive(false);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton kit parachute: EFT airdrop canopy, crate box {box.size} scaled x{_scale:0.00} to the kit's {kitFootprint:0.00} m, " +
			$"animator={(_animator != null)}, fade={(_material != null && _material.HasProperty(Crossfade))}.");
	}

	/// <summary>The borrowed canopy, or null when this raid has no airdrop crate to borrow (the caller uses the authored one).</summary>
	public static FultonNativeChute TryCreate(float kitFootprint)
	{
		ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
		if (factory == null ||
		    !InGameBundles.SynchronizableObjectPath.TryGetValue(SynchronizableObjectType.AirDrop, out ResourceKey key))
		{
			return null;
		}

		AirdropSynchronizableObject crate = null;
		try
		{
			crate = factory.CreateFromPool<AirdropSynchronizableObject>(key);
			if (crate == null || crate.Parachute == null)
			{
				FireSupportPlugin.LogSource?.LogInfo("TSC Fulton: no EFT airdrop parachute in this raid; using the authored canopy.");
				if (crate != null)
				{
					Release(crate.gameObject);
				}

				return null;
			}

			return new FultonNativeChute(crate, kitFootprint);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton could not borrow EFT's airdrop parachute; using the authored canopy. {ex.Message}");
			if (crate != null)
			{
				Release(crate.gameObject);
			}

			return null;
		}
	}

	public void SetVisible(bool visible)
	{
		if (_disposed || _visible == visible)
		{
			return;
		}

		_visible = visible;
		_crate.gameObject.SetActive(visible);
	}

	public void Pose(in FultonChutePose pose)
	{
		if (_disposed || !_visible)
		{
			return;
		}

		if (!_opened && pose.SecondsOpening >= 0f)
		{
			// ClientAirDrop on ParachuteStartOpen.
			_opened = true;
			_parachute.SetActive(true);
			_animator?.SetBool(CollisionParameter, false);
		}

		if (!_closed && pose.SecondsLanded >= 0f)
		{
			// ClientAirDrop.CloseParachute.
			_closed = true;
			_animator?.SetBool(CollisionParameter, true);
		}

		float fade = _opened ? Mathf.Clamp01(pose.SecondsOpening / FadeInSeconds) : 0f;
		if (_closed)
		{
			fade = Mathf.Min(fade, 1f - Mathf.Clamp01((pose.SecondsLanded - FadeOutDelaySeconds) / FadeOutSeconds));
			if (!_hiddenAfterLanding && pose.SecondsLanded >= FadeOutDelaySeconds + FadeOutSeconds)
			{
				_hiddenAfterLanding = true;
				_parachute.SetActive(false);
			}
		}

		SetFade(fade);

		// Hung over the kit like the crate it came with: the crate's top centre on the kit's top centre,
		// its straps square with the kit, leaning back along the kit's motion while it falls.
		Vector3 up = pose.SecondsLanded < 0f && pose.Velocity.sqrMagnitude > 0.01f ? -pose.Velocity.normalized : Vector3.up;
		up = Vector3.RotateTowards(Vector3.up, up, MaxLeanDegrees * Mathf.Deg2Rad, 0f);
		Vector3 forward = Vector3.ProjectOnPlane(pose.KitRotation * Vector3.forward, up);
		Quaternion rotation = Quaternion.LookRotation(forward.sqrMagnitude > 1e-6f ? forward : Vector3.forward, up);
		_root.SetPositionAndRotation(pose.LiftPoint - rotation * Vector3.Scale(_root.localScale, _localTop), rotation);

		if (!_sizeLogged && _opened && pose.SecondsOpening > FadeInSeconds + 0.5f)
		{
			_sizeLogged = true;
			Bounds canopy = default;
			bool any = false;
			foreach (Renderer renderer in _canopyRenderers)
			{
				if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
				{
					if (!any)
					{
						canopy = renderer.bounds;
						any = true;
					}
					else
					{
						canopy.Encapsulate(renderer.bounds);
					}
				}
			}

			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton kit parachute open: canopy spans {canopy.size} above the kit.");
		}
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		_disposed = true;
		try
		{
			_animator?.SetBool(CollisionParameter, false);
			_parachute.SetActive(_parachuteWasActive);
			for (int i = 0; i < _canopyRenderers.Length; i++)
			{
				if (_canopyRenderers[i] != null)
				{
					_canopyRenderers[i].sharedMaterial = _canopyMaterials[i];
					_canopyRenderers[i].enabled = _canopyEnabled[i];
				}
			}

			foreach ((Renderer renderer, bool enabled) in _hiddenRenderers)
			{
				if (renderer != null)
				{
					renderer.enabled = enabled;
				}
			}

			foreach ((Collider collider, bool enabled) in _colliders)
			{
				if (collider != null)
				{
					collider.enabled = enabled;
				}
			}

			foreach ((GameObject effect, bool active) in _effects)
			{
				if (effect != null)
				{
					effect.SetActive(active);
				}
			}

			if (_body != null)
			{
				_body.isKinematic = _bodyKinematic;
				_body.detectCollisions = _bodyDetectsCollisions;
			}

			_root.localScale = _originalScale;
			_crate.gameObject.SetActive(_crateWasActive);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton kit parachute cleanup: {ex.Message}");
		}
		finally
		{
			if (_material != null)
			{
				Object.Destroy(_material);
			}

			Release(_crate.gameObject);
		}
	}

	private void SetFade(float value)
	{
		if (_material != null && _material.HasProperty(Crossfade))
		{
			_material.SetFloat(Crossfade, value);
		}
	}

	/// <summary>The crate's collision box in its root's local space.</summary>
	private static Bounds MeasureCrate(AirdropSynchronizableObject crate)
	{
		BoxCollider box = crate.CollisionCollider;
		if (box == null)
		{
			return FallbackCrateBox;
		}

		Transform root = crate.transform;
		Vector3 half = box.size * 0.5f;
		Bounds bounds = default;
		for (int i = 0; i < 8; i++)
		{
			Vector3 corner = box.center + new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y,
				(i & 4) == 0 ? -half.z : half.z);
			Vector3 local = root.InverseTransformPoint(box.transform.TransformPoint(corner));
			if (i == 0)
			{
				bounds = new Bounds(local, Vector3.zero);
			}
			else
			{
				bounds.Encapsulate(local);
			}
		}

		return bounds.size.sqrMagnitude > 1e-4f ? bounds : FallbackCrateBox;
	}

	private static void Release(GameObject crate)
	{
		try
		{
			crate.SetActive(false);
			AssetPoolObject.ReturnToPool(crate);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton could not return the airdrop crate to its pool: {ex.Message}");
			Object.Destroy(crate);
		}
	}
}
