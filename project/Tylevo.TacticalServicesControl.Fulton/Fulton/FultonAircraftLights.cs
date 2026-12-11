using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Exterior lights on the pickup aircraft, in the manner of EFT's airdrop transport: red and green
/// navigation lights on the wingtips and a white tail light (steady, each lit only over its own
/// sector), red anti-collision beacons above and below the fuselage flashing alternately, white
/// double-flash strobes on the wingtips, and landing lights plus the right tip tank's searchlight,
/// which only show to someone the aircraft is flying toward and are switched on for the runs in.
/// Each lamp is a camera-facing glow that keeps a minimum on-screen size, so it still reads as a
/// point of light kilometres out; the beacons and landing lights also cast real light at night.
/// </summary>
internal sealed class FultonAircraftLights : IDisposable
{
	private enum LampKind
	{
		NavLeft,
		NavRight,
		Tail,
		Beacon,
		Strobe,
		Landing
	}

	private sealed class Lamp
	{
		public Transform Glow;
		public Renderer Renderer;
		public Material Material;
		public Light Light;
		public LampKind Kind;
		public Color Colour;
		public float Size;
		public float Phase;
		public float LightIntensity;
	}

	/// <summary>Smallest angular size of a lamp's glow (radians), so it stays visible far out.</summary>
	private const float MinAngularSize = 0.0045f;

	private static readonly Color NavRed = new(1f, 0.08f, 0.04f);
	private static readonly Color NavGreen = new(0.15f, 1f, 0.35f);
	private static readonly Color White = new(1f, 0.95f, 0.86f);
	private static readonly Color BeaconRed = new(1f, 0.12f, 0.05f);

	private readonly GameObject _root;
	private readonly Transform _aircraft;
	private readonly List<Lamp> _lamps = new();
	private bool _landingLights;
	private float _landingLevel;

	private FultonAircraftLights(Transform aircraft)
	{
		_aircraft = aircraft;
		_root = new GameObject("TSC Fulton Aircraft Lights");
		_root.transform.SetParent(aircraft, false);
	}

	/// <summary>
	/// Lamps at the given points of the aircraft's root frame (+Z forward). Missing points are
	/// skipped; returns null when there is nothing to light or no usable shader.
	/// </summary>
	public static FultonAircraftLights Create(Transform aircraft, IReadOnlyDictionary<string, Vector3> points)
	{
		if (aircraft == null || points == null || points.Count == 0 || !FultonGlow.EnsureResources())
		{
			return null;
		}

		var lights = new FultonAircraftLights(aircraft);
		Vector3 scale = aircraft.lossyScale;
		float unscale = Mathf.Abs(scale.x) > 1e-4f ? 1f / Mathf.Abs(scale.x) : 1f;
		void Add(string name, LampKind kind, Color colour, float size, float phase = 0f, float lightIntensity = 0f,
			LightType lightType = LightType.Point)
		{
			if (!points.TryGetValue(name, out Vector3 local))
			{
				return;
			}

			lights._lamps.Add(lights.MakeLamp(name, local, kind, colour, size, phase, lightIntensity, lightType, unscale));
		}

		Add("NavLeft", LampKind.NavLeft, NavRed, 0.55f);
		Add("NavRight", LampKind.NavRight, NavGreen, 0.55f);
		Add("TailLight", LampKind.Tail, White, 0.5f);
		Add("BeaconTop", LampKind.Beacon, BeaconRed, 0.9f, 0f, 2.6f);
		Add("BeaconBottom", LampKind.Beacon, BeaconRed, 0.9f, 0.5f, 2.6f);
		Add("StrobeLeft", LampKind.Strobe, White, 1.3f, 0f);
		Add("StrobeRight", LampKind.Strobe, White, 1.3f, 0.04f);
		Add("LandingLeft", LampKind.Landing, White, 1.6f, 0f, 3.2f, LightType.Spot);
		Add("LandingRight", LampKind.Landing, White, 1.6f, 0f, 3.2f, LightType.Spot);
		Add("Searchlight", LampKind.Landing, White, 1.9f, 0f, 4f, LightType.Spot);
		if (lights._lamps.Count == 0)
		{
			lights.Dispose();
			return null;
		}

		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton aircraft lights: {lights._lamps.Count} lamps, shader {FultonGlow.ShaderName}.");
		return lights;
	}

	private Lamp MakeLamp(string name, Vector3 local, LampKind kind, Color colour, float size, float phase, float lightIntensity,
		LightType lightType, float unscale)
	{
		var glow = new GameObject($"Lamp {name}");
		glow.transform.SetParent(_root.transform, false);
		glow.transform.localPosition = local;
		MeshRenderer renderer = FultonGlow.AddQuad(glow, $"TSC Fulton lamp {name}", out Material material);
		var lamp = new Lamp
		{
			Glow = glow.transform,
			Renderer = renderer,
			Material = material,
			Kind = kind,
			Colour = colour,
			Size = size * unscale,
			Phase = phase,
			LightIntensity = lightIntensity
		};
		if (lightIntensity > 0f)
		{
			var lightObject = new GameObject($"Light {name}");
			lightObject.transform.SetParent(_root.transform, false);
			lightObject.transform.localPosition = local;
			Light light = lightObject.AddComponent<Light>();
			light.type = lightType;
			light.color = colour;
			light.shadows = LightShadows.None;
			light.renderMode = LightRenderMode.ForceVertex;
			if (lightType == LightType.Spot)
			{
				// Landing lights look ahead and a little down the approach.
				lightObject.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);
				light.spotAngle = 28f;
				light.range = 170f;
				light.renderMode = LightRenderMode.Auto;
			}
			else
			{
				light.range = 14f;
			}

			light.intensity = 0f;
			light.enabled = false;
			lamp.Light = light;
		}

		SetGlow(lamp, 0f);
		return lamp;
	}

	public void SetLandingLights(bool on) => _landingLights = on;

	/// <summary>Flashes, sectors and billboarding; call once a frame after the aircraft has moved.</summary>
	public void Tick(float time, float deltaTime, Camera camera)
	{
		if (_root == null || _aircraft == null)
		{
			return;
		}

		_landingLevel = Mathf.MoveTowards(_landingLevel, _landingLights ? 1f : 0f, deltaTime / 0.6f);
		Vector3 eye = camera != null ? camera.transform.position : _aircraft.position - _aircraft.forward * 100f;
		Quaternion facing = camera != null ? camera.transform.rotation : Quaternion.identity;
		// Sectors are judged from the aircraft, not from each lamp: a wingtip lamp seen from dead ahead
		// would otherwise count as seen from the far side of the aircraft.
		Vector3 fromCentre = eye - _aircraft.position;
		Vector3 sector = fromCentre.sqrMagnitude > 1e-6f ? _aircraft.InverseTransformDirection(fromCentre.normalized) : Vector3.back;
		var sectorLocal = new System.Numerics.Vector3(sector.x, sector.y, sector.z);
		foreach (Lamp lamp in _lamps)
		{
			if (lamp.Glow == null)
			{
				continue;
			}

			float distance = Vector3.Distance(eye, lamp.Glow.position);
			float level = Level(lamp, time, sectorLocal);
			SetGlow(lamp, level);
			float size = Mathf.Max(lamp.Size * Mathf.Lerp(0.6f, 1f, level), distance * MinAngularSize);
			lamp.Glow.localScale = Vector3.one * size;
			// Face the camera (the glow is round, so only its facing matters).
			lamp.Glow.rotation = facing;
			if (lamp.Light != null)
			{
				float intensity = lamp.LightIntensity * (lamp.Kind == LampKind.Landing ? _landingLevel : level);
				lamp.Light.intensity = intensity;
				lamp.Light.enabled = intensity > 0.01f;
			}
		}
	}

	private float Level(Lamp lamp, float time, System.Numerics.Vector3 toEyeLocal) => lamp.Kind switch
	{
		LampKind.NavLeft => FultonLampPattern.Navigation(toEyeLocal, -1),
		LampKind.NavRight => FultonLampPattern.Navigation(toEyeLocal, 1),
		LampKind.Tail => FultonLampPattern.Tail(toEyeLocal),
		LampKind.Beacon => FultonLampPattern.Beacon(time, lamp.Phase),
		LampKind.Strobe => FultonLampPattern.Strobe(time, lamp.Phase),
		LampKind.Landing => _landingLevel * FultonLampPattern.Landing(toEyeLocal),
		_ => 0f
	};

	private static void SetGlow(Lamp lamp, float level)
	{
		if (lamp.Renderer == null || lamp.Material == null)
		{
			return;
		}

		lamp.Renderer.enabled = level > 0.02f;
		// HDR colour: the bloom in EFT's post-processing turns it into a glow.
		float gain = lamp.Kind switch
		{
			LampKind.Strobe => 8f,
			LampKind.Landing => 6f,
			LampKind.Beacon => 5f,
			_ => 3f
		};
		FultonGlow.SetColour(lamp.Material, lamp.Colour, gain, level);
	}

	public void Dispose()
	{
		foreach (Lamp lamp in _lamps)
		{
			if (lamp.Material != null)
			{
				Object.Destroy(lamp.Material);
			}
		}

		_lamps.Clear();
		if (_root != null)
		{
			_root.transform.SetParent(null, false);
			Object.Destroy(_root);
		}
	}
}
