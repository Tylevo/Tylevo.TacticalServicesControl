using Comfort.Common;
using EFT;
using EFT.AssetsManager;
using EFT.SynchronizableObjects;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Pickup aircraft visual: by default the Lockheed P2V Neptune from the props payload (the
/// aircraft of the first Fulton pickup of a person, 1958; model by helijah, CC BY 4.0), with spinning
/// propellers. Alternatively EFT's preloaded airdrop transport (IL-76MD-90) from the raid
/// object pool with no airdrop logic attached, so it is only a moving model with its own
/// engine loop, or a primitive placeholder. The catch point (yoke lock) sits just ahead of
/// and below the nose: from the Neptune's anchors, or measured on the other models.
/// </summary>
internal sealed class FultonAircraft : IDisposable
{
	public const string NeptuneAsset = "Neptune";
	/// <summary>Propeller speed (the P2V's R-3350s turned its 4.7 m propellers at about 1,200 rpm in cruise).</summary>
	private const float PropellerDegreesPerSecond = 1200f / 60f * 360f;
	/// <summary>The borrowed jet loop pitched down toward a radial engine's drone.</summary>
	private const float NeptuneEnginePitch = 0.72f;
	private const float PlaceholderLength = 30f;
	private const float PlaceholderRadius = 2f;
	private const float CableWidth = 0.03f;
	private static readonly Color CableColor = new(0.17f, 0.17f, 0.16f);

	/// <summary>Light anchors authored on the Neptune (build_neptune.py light_points).</summary>
	private static readonly string[] LightAnchors =
	{
		"NavLeft", "NavRight", "TailLight", "BeaconTop", "BeaconBottom", "StrobeLeft", "StrobeRight", "LandingLeft",
		"LandingRight", "Searchlight"
	};

	/// <summary>The A-10's flyby recordings play at full level within this distance, as in its strike.</summary>
	private const float FlybyMinDistance = 450f;
	private const float FlybyMaxDistance = 5000f;

	private readonly GameObject _root;
	private readonly AirplaneSynchronizableObject _pooled;
	private readonly AudioSource _engine;
	private AudioSource _jet;
	/// <summary>Two, so the next pass's recording can start while the last one's tail is still dying away.</summary>
	private readonly AudioSource[] _flybys = new AudioSource[2];
	private bool _engineAudible;
	private FultonAircraftLights _lights;
	private FultonCountermeasures _countermeasures;
	private readonly Vector3 _localCatchPoint;
	private readonly Vector3 _localFairlead;
	private GameObject _yoke;
	private Transform _yokeCatchPoint;
	private Transform _yokeFendRoot;
	private GameObject _cables;
	private Transform[] _propellers = Array.Empty<Transform>();
	private bool _disposed;
	/// <summary>The aircraft camera's lenses from the lock: from the model's points when it has them (<see cref="SetCameraMounts"/>), else the airframe's.</summary>
	private FultonAircraftCameraMounts? _cameraMounts;

	/// <summary>For the aircraft camera (round 12): where its lenses sit on this aircraft, from the yoke lock.</summary>
	public FultonAircraftCameraMounts CameraMounts(FultonAirframe airframe) => _cameraMounts ?? FultonAircraftCameraMounts.ForAirframe(airframe);

	/// <summary>The lenses from the model's own points (local): the belly's lowest point and the tail, taken from the lock.</summary>
	private void SetCameraMounts(float bellyY, float tailZ)
	{
		Vector3 l = _localCatchPoint;
		_cameraMounts = FultonAircraftCameraMounts.FromPoints(bellyY - l.y, tailZ - l.z);
	}

	private FultonAircraft(GameObject root, AirplaneSynchronizableObject pooled, Vector3 localCatchPoint, float localTailZ,
		AudioSource engine, Vector3? localWingLeft = null, Vector3? localWingRight = null)
	{
		_root = root;
		_pooled = pooled;
		_localCatchPoint = localCatchPoint;
		// The towed line bears on the belly back to about the ramp before it can leave the airframe.
		_localFairlead = new Vector3(localCatchPoint.x, localCatchPoint.y,
			localCatchPoint.z - FairleadFraction * Mathf.Max(0f, localCatchPoint.z - localTailZ));
		_engine = engine;
		AttachYoke();
		AttachDeflectorCables(localWingLeft, localWingRight);
		_countermeasures = new FultonCountermeasures(Mathf.Max(0f, localCatchPoint.z - localTailZ) * 0.9f);
	}

	/// <summary>Lights at measured points of a model without authored light anchors (the transport, the placeholder).</summary>
	private void AttachMeasuredLights(Vector3 wingLeft, Vector3 wingRight, float tailZ, float topY, float bellyY)
	{
		float centreZ = (wingLeft.z + wingRight.z) * 0.5f;
		var points = new Dictionary<string, Vector3>
		{
			["NavLeft"] = wingLeft + new Vector3(-0.05f, 0f, 0.2f),
			["NavRight"] = wingRight + new Vector3(0.05f, 0f, 0.2f),
			["StrobeLeft"] = wingLeft + new Vector3(0f, 0f, -0.4f),
			["StrobeRight"] = wingRight + new Vector3(0f, 0f, -0.4f),
			["TailLight"] = new Vector3(0f, (topY + bellyY) * 0.5f, tailZ - 0.05f),
			["BeaconTop"] = new Vector3(0f, topY + 0.06f, centreZ - 2f),
			["BeaconBottom"] = new Vector3(0f, bellyY - 0.06f, centreZ),
			["LandingLeft"] = Vector3.Lerp(new Vector3(0f, wingLeft.y, centreZ + 1.5f), wingLeft, 0.35f),
			["LandingRight"] = Vector3.Lerp(new Vector3(0f, wingRight.y, centreZ + 1.5f), wingRight, 0.35f)
		};
		AttachLights(points);
	}

	private void AttachLights(IReadOnlyDictionary<string, Vector3> points)
	{
		if (FultonSettings.AircraftLights != null && !FultonSettings.AircraftLights.Value)
		{
			return;
		}

		try
		{
			_lights = FultonAircraftLights.Create(_root.transform, points);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft lights unavailable: {ex.Message}");
			_lights = null;
		}
	}

	/// <summary>
	/// The Fulton aircraft ran deflector ("fending") cables from the nose to the
	/// wingtips to keep a missed line out of the propellers. Drawn only when the
	/// wingtips could be measured from the model's meshes.
	/// </summary>
	private void AttachDeflectorCables(Vector3? left, Vector3? right)
	{
		if (_root == null || _yokeFendRoot == null || !left.HasValue || !right.HasValue)
		{
			return;
		}

		_cables = new GameObject("TSC Fulton Deflector Cables");
		_cables.transform.SetParent(_root.transform, false);
		Vector3 start = _root.transform.InverseTransformPoint(_yokeFendRoot.position);
		foreach (Vector3 tip in new[] { left.Value, right.Value })
		{
			var cable = new GameObject("Cable");
			cable.transform.SetParent(_cables.transform, false);
			LineRenderer line = cable.AddComponent<LineRenderer>();
			line.useWorldSpace = false;
			line.positionCount = 2;
			line.SetPosition(0, start);
			line.SetPosition(1, tip);
			line.widthMultiplier = CableWidth;
			line.numCapVertices = 0;
			line.alignment = LineAlignment.View;
			line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			line.receiveShadows = false;
			line.sharedMaterial = FultonPropFactory.GetMaterial(CableColor);
			line.startColor = CableColor;
			line.endColor = CableColor;
		}
	}

	/// <summary>Mounts the authored Skyhook nose yoke; its lock becomes the catch point.</summary>
	private void AttachYoke()
	{
		FultonPropInstance yoke = FultonPropLibrary.Instantiate("Yoke", "TSC Fulton Skyhook Yoke");
		if (yoke == null || _root == null)
		{
			return;
		}

		_yoke = yoke.Root;
		_yoke.transform.SetParent(_root.transform, false);
		_yoke.transform.localPosition = _localCatchPoint;
		_yoke.transform.localRotation = Quaternion.identity;
		Vector3 parentScale = _root.transform.lossyScale;
		if (Mathf.Abs(parentScale.x) > 1e-4f && Mathf.Abs(parentScale.y) > 1e-4f && Mathf.Abs(parentScale.z) > 1e-4f)
		{
			// Keep the authored yoke at true size under a scaled model root.
			_yoke.transform.localScale = new Vector3(1f / parentScale.x, 1f / parentScale.y, 1f / parentScale.z);
		}
		_yokeCatchPoint = yoke.Anchor("CatchPoint");
		_yokeFendRoot = yoke.Anchor("FendRoot");
		if (_pooled == null)
		{
			// The authored yoke replaces the placeholder's primitive whiskers.
			foreach (string part in new[] { "YokeLeft", "YokeRight" })
			{
				Transform primitive = _root.transform.Find(part);
				if (primitive != null)
				{
					primitive.gameObject.SetActive(false);
				}
			}
		}
	}

	public bool UsesGameModel => _pooled != null;
	public Transform Transform => _root != null ? _root.transform : null;
	public Vector3 CatchPointWorld
	{
		get
		{
			if (_yokeCatchPoint != null)
			{
				return _yokeCatchPoint.position;
			}

			return _root != null ? _root.transform.TransformPoint(_localCatchPoint) : Vector3.zero;
		}
	}

	/// <summary>
	/// When the straight line from the yoke lock to <paramref name="harness"/>
	/// would rise into the airframe (the player trails level with or above the
	/// belly line), returns the belly fairlead the line bears on instead.
	/// </summary>
	public bool TryGetBellyRoute(Vector3 harness, out Vector3 fairlead)
	{
		fairlead = default;
		if (_root == null)
		{
			return false;
		}

		Transform t = _root.transform;
		Vector3 h = t.InverseTransformPoint(harness);
		Vector3 lockPoint = _localCatchPoint;
		if (h.z >= _localFairlead.z || lockPoint.z - h.z < 1e-3f)
		{
			return false;
		}

		// Height of the straight lock-to-harness line at the fairlead station.
		float u = (lockPoint.z - _localFairlead.z) / (lockPoint.z - h.z);
		float lineY = lockPoint.y + (h.y - lockPoint.y) * u;
		if (lineY <= _localFairlead.y)
		{
			return false;
		}

		fairlead = t.TransformPoint(_localFairlead);
		return true;
	}

	public static FultonAircraft Create(FultonAirframeKind kind)
	{
		if (kind == FultonAirframeKind.Neptune)
		{
			FultonAircraft neptune = TryCreateNeptune();
			if (neptune != null)
			{
				return neptune;
			}

			FireSupportPlugin.LogSource?.LogWarning("TSC Fulton Neptune model unavailable; using the transport aircraft.");
		}

		if (kind != FultonAirframeKind.Placeholder)
		{
			try
			{
				FultonAircraft pooled = TryCreatePooled();
				if (pooled != null)
				{
					return pooled;
				}
			}
			catch (Exception ex)
			{
				FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton could not use the airdrop transport model, using placeholder. {ex.Message}");
			}
		}

		return CreatePlaceholder();
	}

	/// <summary>The Neptune from the props payload, anchored by its authored yoke lock, wingtips and tail.</summary>
	private static FultonAircraft TryCreateNeptune()
	{
		FultonPropInstance model = FultonPropLibrary.Instantiate(NeptuneAsset, "TSC Fulton Neptune");
		if (model == null)
		{
			return null;
		}

		try
		{
			Transform root = model.Root.transform;
			Transform catchPoint = model.Anchor("CatchPoint");
			Transform tail = model.Anchor("Tail");
			if (catchPoint == null || tail == null)
			{
				throw new InvalidOperationException("Neptune anchors missing");
			}

			Vector3? Local(string name)
			{
				Transform anchor = model.Anchor(name);
				return anchor != null ? root.InverseTransformPoint(anchor.position) : null;
			}

			AudioSource engine = null;
			AudioClip clip = BorrowTransportEngineClip();
			if (clip != null)
			{
				engine = CreateEngineSource(model.Root, clip);
				engine.pitch = NeptuneEnginePitch;
			}

			var aircraft = new FultonAircraft(model.Root, null, root.InverseTransformPoint(catchPoint.position),
				root.InverseTransformPoint(tail.position).z, engine, Local("WingLeft"), Local("WingRight"));
			aircraft._propellers = new[] { model.Part("PropLeft"), model.Part("PropRight") }
				.Where(p => p != null).ToArray();
			// The belly's lowest point: the bottom beacon's anchor sits on it; without one, the hatch.
			if ((Local("BeaconBottom") ?? Local("DropHatch")) is Vector3 belly)
			{
				aircraft.SetCameraMounts(belly.y, root.InverseTransformPoint(tail.position).z);
			}
			var lights = new Dictionary<string, Vector3>();
			foreach (string name in LightAnchors)
			{
				if (Local(name) is Vector3 point)
				{
					lights[name] = point;
				}
			}

			aircraft.AttachLights(lights);
			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton using the Neptune; yoke lock local={aircraft._localCatchPoint}, propellers={aircraft._propellers.Length}, engine audio={(engine != null)}.");
			return aircraft;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton Neptune could not be set up: {ex.Message}");
			Object.Destroy(model.Root);
			return null;
		}
	}

	/// <summary>
	/// The airdrop transport's engine loop, for the Neptune (no piston-engine recording ships with
	/// the mod). The pooled airframe is only switched on long enough to reach its sound clip.
	/// </summary>
	private static AudioClip BorrowTransportEngineClip()
	{
		try
		{
			ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
			if (factory == null ||
			    !InGameBundles.SynchronizableObjectPath.TryGetValue(SynchronizableObjectType.AirPlane, out ResourceKey key))
			{
				return null;
			}

			AirplaneSynchronizableObject plane = factory.CreateFromPool<AirplaneSynchronizableObject>(key);
			if (plane == null)
			{
				return null;
			}

			try
			{
				plane.SetActive(true);
				return plane.view != null ? plane.view.soundClip?.Clip : null;
			}
			finally
			{
				ReturnPooled(plane);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton could not borrow the transport's engine sound: {ex.Message}");
			return null;
		}
	}

	/// <summary>Places the aircraft so its catch point is at <paramref name="catchPoint"/>.</summary>
	public void PlaceByCatchPoint(Vector3 catchPoint, Quaternion rotation)
	{
		if (_root == null)
		{
			return;
		}

		Transform t = _root.transform;
		t.rotation = rotation;
		// TransformVector includes any scale on the borrowed model's root.
		t.position = catchPoint - t.TransformVector(_localCatchPoint);
		SpinPropellers(Time.deltaTime);
		TickEffects();
	}

	/// <summary>Lights, flare bursts and the jet audio, once a frame after the aircraft has moved.</summary>
	private void TickEffects()
	{
		try
		{
			_lights?.Tick(Time.time, Time.deltaTime, Camera.main);
			_countermeasures?.Tick(_root.transform, CatchPointWorld);
			EnsureJetAudio();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft effects: {ex.Message}");
			_lights?.Dispose();
			_lights = null;
		}
	}

	public void SetLandingLights(bool on) => _lights?.SetLandingLights(on);

	/// <summary>Pops a flare burst from the tail (the A-10's countermeasure effect). False when it is not available.</summary>
	public bool PopFlares()
	{
		if (_root == null || (FultonSettings.AircraftFlares != null && !FultonSettings.AircraftFlares.Value))
		{
			return false;
		}

		try
		{
			bool popped = _countermeasures != null && _countermeasures.Pop(_root.transform, CatchPointWorld);
			FireSupportPlugin.LogSource?.LogInfo(popped
				? "TSC Fulton flares popped (the A-10's effect)."
				: "TSC Fulton flares skipped: the A-10 effect is not loaded.");
			return popped;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton flares failed: {ex.Message}");
			return false;
		}
	}

	/// <summary>
	/// Plays one of the A-10's flyby recordings from <paramref name="offsetSeconds"/> in, so that its
	/// loudest moment lands on a pass over the player. False when the recordings are not available.
	/// </summary>
	public bool PlayFlyby(float offsetSeconds, int seed)
	{
		if (_root == null || (FultonSettings.AircraftJetSound != null && !FultonSettings.AircraftJetSound.Value))
		{
			return false;
		}

		AudioClip clip = FultonA10Assets.PickFlyby(seed);
		if (clip == null || offsetSeconds >= clip.length - 0.1f)
		{
			return false;
		}

		int slot = Math.Abs(seed) % _flybys.Length;
		AudioSource flyby = _flybys[slot] ??= CreateSource(_root, FlybyMinDistance, FlybyMaxDistance, 1f, 0f);
		flyby.Stop();
		flyby.clip = clip;
		flyby.loop = false;
		flyby.time = Mathf.Clamp(offsetSeconds, 0f, clip.length - 0.1f);
		flyby.Play();
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton flyby audio {clip.name} from {flyby.time:0.0}s.");
		return true;
	}

	/// <summary>The A-10's steady roar as the engine loop once its bundle is loaded (the transport's drone stays under it).</summary>
	private void EnsureJetAudio()
	{
		if (_jet != null || !_engineAudible || !FultonA10Assets.IsLoaded ||
		    (FultonSettings.AircraftJetSound != null && !FultonSettings.AircraftJetSound.Value))
		{
			return;
		}

		AudioClip loop = FultonA10Assets.EngineLoop();
		if (loop == null)
		{
			return;
		}

		_jet = CreateSource(_root, 140f, 3500f, 0.8f, 1f);
		_jet.clip = loop;
		_jet.loop = true;
		_jet.time = UnityEngine.Random.Range(0f, loop.length * 0.9f);
		_jet.Play();
		if (_engine != null)
		{
			// The radial drone stays underneath the jet roar.
			_engine.volume = 0.45f;
		}
	}

	private void SpinPropellers(float dt)
	{
		foreach (Transform propeller in _propellers)
		{
			if (propeller != null)
			{
				// Each propeller part pivots on its hub; local +Z is the flight direction.
				propeller.localRotation *= Quaternion.Euler(0f, 0f, PropellerDegreesPerSecond * dt);
			}
		}
	}

	public void SetEngineAudible(bool audible)
	{
		_engineAudible = audible;
		foreach (AudioSource source in new[] { _engine, _jet })
		{
			if (source == null)
			{
				continue;
			}

			if (audible && !source.isPlaying)
			{
				source.Play();
			}
			else if (!audible && source.isPlaying)
			{
				source.Stop();
			}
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
			if (_yoke != null)
			{
				// Never hand the yoke back to the airdrop pool with the borrowed model.
				_yoke.transform.SetParent(null, false);
				Object.Destroy(_yoke);
				_yoke = null;
			}

			if (_cables != null)
			{
				_cables.transform.SetParent(null, false);
				Object.Destroy(_cables);
				_cables = null;
			}

			_lights?.Dispose();
			_lights = null;
			_countermeasures?.Dispose();
			_countermeasures = null;
			foreach (AudioSource source in new[] { _engine, _jet, _flybys[0], _flybys[1] })
			{
				if (source != null)
				{
					source.Stop();
					Object.Destroy(source);
				}
			}

			if (_pooled != null)
			{
				ReturnPooled(_pooled);
			}
			else if (_root != null)
			{
				Object.Destroy(_root);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft cleanup: {ex.Message}");
			if (_root != null)
			{
				Object.Destroy(_root);
			}
		}
	}

	private static FultonAircraft TryCreatePooled()
	{
		ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
		if (factory == null ||
		    !InGameBundles.SynchronizableObjectPath.TryGetValue(SynchronizableObjectType.AirPlane, out ResourceKey key))
		{
			return null;
		}

		AirplaneSynchronizableObject plane = factory.CreateFromPool<AirplaneSynchronizableObject>(key);
		if (plane == null)
		{
			return null;
		}

		AudioSource engine = null;
		try
		{
			// No SetLogic: this instance is not registered with the airdrop processor
			// and never receives its ManualUpdate, sound or flare logic.
			plane.SetActive(true);
			if (plane.view == null || !plane.gameObject.activeSelf)
			{
				// SetActive returns early when the map has no view for its airplane id.
				ReturnPooled(plane);
				return null;
			}

			plane.IsActive = false;
			// An earlier airdrop's ReturnToPool disables the view's renderers;
			// the game's own TakeFromPool turns them back on, so do the same.
			foreach (MeshRenderer renderer in plane.view.GetComponentsInChildren<MeshRenderer>())
			{
				renderer.enabled = true;
			}

			Transform t = plane.transform;
			t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
			Vector3 localCatch = MeasureNose(plane.gameObject, out float localTailZ, out Vector3? wingLeft, out Vector3? wingRight);
			AudioClip clip = plane.view.soundClip?.Clip;
			if (clip != null)
			{
				engine = CreateEngineSource(plane.gameObject, clip);
			}

			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC Fulton using airdrop transport model; catch point local={localCatch}, engine audio={(engine != null)}.");
			var transport = new FultonAircraft(plane.gameObject, plane, localCatch, localTailZ, engine, wingLeft, wingRight);
			if (wingLeft.HasValue && wingRight.HasValue)
			{
				transport.AttachMeasuredLights(wingLeft.Value, wingRight.Value, localTailZ, localCatch.y + 5.6f, localCatch.y + 0.3f);
			}

			return transport;
		}
		catch
		{
			// Never leave a borrowed airframe active at the world origin.
			if (engine != null)
			{
				Object.Destroy(engine);
			}

			foreach (string child in new[] { "TSC Fulton Skyhook Yoke", "TSC Fulton Deflector Cables" })
			{
				Transform added = plane.transform.Find(child);
				if (added != null)
				{
					added.SetParent(null, false);
					Object.Destroy(added.gameObject);
				}
			}

			ReturnPooled(plane);
			throw;
		}
	}

	private static void ReturnPooled(AirplaneSynchronizableObject plane)
	{
		try
		{
			plane.SetActive(false);
			AssetPoolObject.ReturnToPool(plane.gameObject);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton could not return the airdrop transport to its pool: {ex.Message}");
			Object.Destroy(plane.gameObject);
		}
	}

	/// <summary>
	/// Finds the yoke lock point in root space (the root sits at the origin
	/// with identity rotation while this runs): just ahead of the nose and just
	/// below the forward belly. A chin-level lock lets the towed line trail back
	/// under the fuselage instead of through it, as the real system guided the
	/// line below the airframe. Whole-model bounds are not used for the height:
	/// a tall T-tail would lift their centre above the cockpit.
	/// </summary>
	private static Vector3 MeasureNose(GameObject root, out float tailZ, out Vector3? wingLeft, out Vector3? wingRight)
	{
		Vector3 nose;
		string method;
		wingLeft = null;
		wingRight = null;
		if (TryMeasureNoseFromMeshes(root, out nose, out tailZ, out Vector3 left, out Vector3 right))
		{
			method = "mesh";
			wingLeft = left;
			wingRight = right;
		}
		else if (TryMeasureNoseFromBounds(root, out nose, out tailZ))
		{
			method = "bounds";
		}
		else
		{
			nose = new Vector3(0f, -PlaceholderRadius, PlaceholderLength * 0.5f);
			tailZ = -PlaceholderLength * 0.5f;
			method = "default";
		}

		Vector3 lockPoint = nose + new Vector3(0f, -ChinDrop, NoseClearance);
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton aircraft measured by {method}: nose/belly {nose}, tail z {tailZ:0.0}; yoke lock {lockPoint}; " +
			$"wingtips {(wingLeft.HasValue ? $"{wingLeft.Value} / {wingRight.Value}" : "not measured")}.");
		return lockPoint;
	}

	private const float NoseClearance = 0.6f;
	private const float ChinDrop = 0.4f;
	private const float NoseSlabDepth = 2.5f;
	private const float BellySlabDepth = 10f;
	private const float MaxFuselageHeight = 7f;
	private const float FairleadFraction = 0.62f;

	/// <summary>Nose tip (centred across the front <see cref="NoseSlabDepth"/> m) and forward belly height from readable static meshes.</summary>
	private static bool TryMeasureNoseFromMeshes(GameObject root, out Vector3 nose, out float tailZ, out Vector3 wingLeft,
		out Vector3 wingRight)
	{
		nose = default;
		tailZ = 0f;
		wingLeft = default;
		wingRight = default;
		Matrix4x4 toRoot = root.transform.worldToLocalMatrix;
		var meshes = new System.Collections.Generic.List<(Mesh Mesh, Matrix4x4 Matrix)>();
		foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(includeInactive: false))
		{
			Mesh mesh = filter.sharedMesh;
			MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
			if (mesh == null || !mesh.isReadable || renderer == null || !renderer.enabled)
			{
				continue;
			}

			meshes.Add((mesh, toRoot * filter.transform.localToWorldMatrix));
		}

		if (meshes.Count == 0)
		{
			return false;
		}

		float maxZ = float.MinValue;
		float minZ = float.MaxValue;
		foreach ((Mesh mesh, Matrix4x4 matrix) in meshes)
		{
			foreach (Vector3 vertex in mesh.vertices)
			{
				float z = matrix.MultiplyPoint3x4(vertex).z;
				maxZ = Mathf.Max(maxZ, z);
				minZ = Mathf.Min(minZ, z);
			}
		}

		float minX = float.MaxValue;
		float maxX = float.MinValue;
		float bellyY = float.MaxValue;
		int count = 0;
		wingLeft = new Vector3(float.MaxValue, 0f, 0f);
		wingRight = new Vector3(float.MinValue, 0f, 0f);
		foreach ((Mesh mesh, Matrix4x4 matrix) in meshes)
		{
			foreach (Vector3 vertex in mesh.vertices)
			{
				Vector3 p = matrix.MultiplyPoint3x4(vertex);
				// The widest points of the airframe are the wingtips.
				if (p.x < wingLeft.x)
				{
					wingLeft = p;
				}

				if (p.x > wingRight.x)
				{
					wingRight = p;
				}

				if (p.z >= maxZ - NoseSlabDepth)
				{
					minX = Mathf.Min(minX, p.x);
					maxX = Mathf.Max(maxX, p.x);
					count++;
				}

				if (p.z >= maxZ - BellySlabDepth)
				{
					bellyY = Mathf.Min(bellyY, p.y);
				}
			}
		}

		if (count < 3)
		{
			return false;
		}

		// Nose tip, centred across the nose, at the forward belly line.
		nose = new Vector3((minX + maxX) * 0.5f, bellyY, maxZ);
		tailZ = minZ;
		return true;
	}

	/// <summary>Fallback for non-readable meshes: the front-most mesh renderer's bounds.</summary>
	private static bool TryMeasureNoseFromBounds(GameObject root, out Vector3 nose, out float tailZ)
	{
		nose = default;
		tailZ = 0f;
		Renderer front = null;
		float minZ = float.MaxValue;
		foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(includeInactive: false))
		{
			// Particles (flares) and trails have no fixed shape.
			if (renderer is not (MeshRenderer or SkinnedMeshRenderer) || !renderer.enabled)
			{
				continue;
			}

			minZ = Mathf.Min(minZ, renderer.bounds.min.z);
			if (front == null || renderer.bounds.max.z > front.bounds.max.z)
			{
				front = renderer;
			}
		}

		if (front == null)
		{
			return false;
		}

		// The bounds bottom is the belly whether this renderer is the nose
		// section or the whole airframe (in flight the gear is up).
		Bounds bounds = front.bounds;
		if (bounds.size.y > MaxFuselageHeight * 3f)
		{
			return false;
		}

		nose = root.transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.max.z));
		tailZ = root.transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, minZ)).z;
		return true;
	}

	private static FultonAircraft CreatePlaceholder()
	{
		var root = new GameObject("TSC Fulton Aircraft (placeholder)");
		Transform t = root.transform;
		Color body = new(0.36f, 0.38f, 0.34f);
		Color dark = new(0.2f, 0.21f, 0.19f);
		FultonPropFactory.Primitive(PrimitiveType.Capsule, "Fuselage", t, Vector3.zero, new Vector3(90f, 0f, 0f),
			new Vector3(4f, PlaceholderLength * 0.5f, 4f), body);
		FultonPropFactory.Primitive(PrimitiveType.Cube, "Wing", t, new Vector3(0f, 1.4f, 1.5f), Vector3.zero,
			new Vector3(40f, 0.5f, 4.5f), body);
		FultonPropFactory.Primitive(PrimitiveType.Cube, "Stabiliser", t, new Vector3(0f, 1.6f, -13f), Vector3.zero,
			new Vector3(14f, 0.35f, 3f), body);
		FultonPropFactory.Primitive(PrimitiveType.Cube, "Fin", t, new Vector3(0f, 4.6f, -12.5f), Vector3.zero,
			new Vector3(0.4f, 6f, 4f), body);
		for (int i = 0; i < 4; i++)
		{
			float x = (i < 2 ? -1f : 1f) * (i % 2 == 0 ? 6f : 11.5f);
			FultonPropFactory.Primitive(PrimitiveType.Cylinder, $"Engine{i}", t, new Vector3(x, 0.8f, 3.4f),
				new Vector3(90f, 0f, 0f), new Vector3(1.4f, 1.6f, 1.4f), dark);
		}

		// Skyhook yoke: two forward-swept arms meeting ahead of the chin.
		Vector3 lockPoint = new(0f, -PlaceholderRadius - ChinDrop, PlaceholderLength * 0.5f + NoseClearance);
		FultonPropFactory.Primitive(PrimitiveType.Cube, "YokeLeft", t, lockPoint + new Vector3(-1.2f, 0f, 1.7f),
			new Vector3(0f, -35f, 0f), new Vector3(0.18f, 0.18f, 4.2f), dark);
		FultonPropFactory.Primitive(PrimitiveType.Cube, "YokeRight", t, lockPoint + new Vector3(1.2f, 0f, 1.7f),
			new Vector3(0f, 35f, 0f), new Vector3(0.18f, 0.18f, 4.2f), dark);
		var placeholder = new FultonAircraft(root, null, lockPoint, -PlaceholderLength * 0.5f, null,
			new Vector3(-20f, 1.4f, 1.5f), new Vector3(20f, 1.4f, 1.5f));
		placeholder.AttachMeasuredLights(new Vector3(-20f, 1.4f, 1.5f), new Vector3(20f, 1.4f, 1.5f), -PlaceholderLength * 0.5f,
			PlaceholderRadius, -PlaceholderRadius);
		return placeholder;
	}

	private static AudioSource CreateSource(GameObject host, float minDistance, float maxDistance, float volume, float doppler)
	{
		AudioSource source = host.AddComponent<AudioSource>();
		source.playOnAwake = false;
		source.spatialBlend = 1f;
		source.dopplerLevel = doppler;
		source.rolloffMode = AudioRolloffMode.Logarithmic;
		source.minDistance = minDistance;
		source.maxDistance = maxDistance;
		source.volume = volume;
		source.spread = 90f;
		BetterAudio betterAudio = Singleton<BetterAudio>.Instance;
		if (betterAudio != null)
		{
			source.outputAudioMixerGroup = betterAudio.EnvTechnicalSoundsGroup;
		}

		return source;
	}

	private static AudioSource CreateEngineSource(GameObject host, AudioClip clip)
	{
		AudioSource source = host.AddComponent<AudioSource>();
		source.clip = clip;
		source.loop = true;
		source.playOnAwake = false;
		source.spatialBlend = 1f;
		source.dopplerLevel = 1.2f;
		source.rolloffMode = AudioRolloffMode.Logarithmic;
		source.minDistance = 60f;
		source.maxDistance = 2500f;
		source.volume = 0.9f;
		source.spread = 120f;
		BetterAudio betterAudio = Singleton<BetterAudio>.Instance;
		if (betterAudio != null)
		{
			source.outputAudioMixerGroup = betterAudio.EnvTechnicalSoundsGroup;
		}

		return source;
	}
}
