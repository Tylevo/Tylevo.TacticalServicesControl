using Comfort.Common;
using EFT;
using EFT.Ballistics;
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The rotor wash under a TSC helicopter (the UH-60 and the HH-60 add-on look): a ring of dust that
/// rolls out along the ground and fast grit (or water spray, snow, grass bits), stronger as the rotor
/// comes down. Local and visual only. The particles live on their own object in the scene, never
/// under the helicopter, so the helicopter's prefab and its copies (the HH-60 escort patrol) do not
/// change. The helicopter drives it from its update and stops it when it goes back to the pool.
/// </summary>
internal sealed class RotorWashEffect : IDisposable
{
	private const int PuffSize = 64;
	private const int MaxDustParticles = 700;
	private const int MaxGritParticles = 500;

	private static Texture2D s_puff;
	private static Material s_dustMaterial;
	private static Material s_gritMaterial;
	private static bool s_materialFailureLogged;
	private static bool s_firstUseLogged;

	private readonly Transform _aircraft;
	private readonly RaycastHit[] _hits = new RaycastHit[12];
	private GameObject _root;
	private ParticleSystem _dust;
	private ParticleSystem _grit;
	private Transform _body;
	private float _nextBodySearch;
	private float _nextProbe;
	private float _nextLight;
	private bool _hasGround;
	private Vector3 _ground;
	private Vector3 _groundNormal = Vector3.up;
	private float _hubHeight = float.PositiveInfinity;
	private RotorWashSurface _surface = RotorWashSurface.Dust;
	private float _light = 1f;
	private float _dustCarry;
	private float _gritCarry;
	private bool _disposed;

	internal RotorWashEffect(Transform aircraft)
	{
		_aircraft = aircraft;
	}

	/// <summary>Call once a frame while the helicopter flies.</summary>
	internal void Tick(float deltaSeconds)
	{
		if (_disposed || _aircraft == null)
		{
			return;
		}

		float strength = PluginSettings.RotorWashStrength?.Value ?? 1f;
		if (!(PluginSettings.RotorWash?.Value ?? true) || strength <= 0f || !FindBody() || !EnsureParticles())
		{
			Stop();
			return;
		}

		float now = Time.time;
		if (now >= _nextProbe)
		{
			_nextProbe = now + RotorWashMath.GroundProbeSeconds;
			ProbeGround();
		}

		if (!_hasGround || !NearCamera())
		{
			Stop();
			return;
		}

		float intensity = RotorWashMath.Intensity(_hubHeight);
		if (intensity <= 0f)
		{
			Stop();
			return;
		}

		if (now >= _nextLight)
		{
			_nextLight = now + 0.5f;
			_light = RotorWashMath.LightFactor(Luminance(RenderSettings.ambientLight));
			LogFirstUse();
		}

		float surfaceStrength = RotorWashMath.SurfaceStrength(_surface);
		int dustCount = RotorWashMath.Budget(
			RotorWashMath.MaxDustPerSecond * intensity * surfaceStrength * strength, deltaSeconds, ref _dustCarry);
		int gritCount = RotorWashMath.Budget(
			RotorWashMath.MaxGritPerSecond * intensity * intensity * surfaceStrength * strength, deltaSeconds,
			ref _gritCarry);
		EmitDust(dustCount, intensity);
		EmitGrit(gritCount, intensity);
	}

	/// <summary>No new particles; the ones in the air fade out by themselves.</summary>
	internal void Stop()
	{
		_dustCarry = 0f;
		_gritCarry = 0f;
	}

	/// <summary>The helicopter went back to the pool: forget the ground, so a new flight starts clean.</summary>
	internal void Reset()
	{
		Stop();
		_hasGround = false;
		_hubHeight = float.PositiveInfinity;
		_nextProbe = 0f;
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		_disposed = true;
		if (_root != null)
		{
			UnityEngine.Object.Destroy(_root);
		}

		_root = null;
		_dust = null;
		_grit = null;
	}

	private bool FindBody()
	{
		if (_body != null)
		{
			return true;
		}

		// The HH-60 add-on can change the helicopter's children after it wakes: look again now and then.
		if (Time.time < _nextBodySearch)
		{
			return false;
		}

		_nextBodySearch = Time.time + 1f;
		foreach (Transform child in _aircraft.GetComponentsInChildren<Transform>(true))
		{
			if (child.name == HoistPolicy.BodyBoneName)
			{
				_body = child;
				return true;
			}
		}

		return false;
	}

	private void ProbeGround()
	{
		Vector3 hub = _body.position + Vector3.up * RotorWashMath.HubAboveBody;
		float reach = RotorWashMath.ReachHeight + 6f;
		int count;
		try
		{
			count = Physics.RaycastNonAlloc(hub, Vector3.down, _hits, reach, LayersMaskController.TerrainLowPoly,
				QueryTriggerInteraction.Ignore);
		}
		catch (Exception)
		{
			count = 0;
		}

		float nearest = float.PositiveInfinity;
		int best = -1;
		for (int i = 0; i < count; i++)
		{
			Collider collider = _hits[i].collider;
			if (collider == null || collider.transform.IsChildOf(_aircraft) || _hits[i].distance >= nearest)
			{
				continue;
			}

			nearest = _hits[i].distance;
			best = i;
		}

		if (best < 0)
		{
			_hasGround = false;
			_hubHeight = float.PositiveInfinity;
			return;
		}

		RaycastHit hit = _hits[best];
		_hasGround = true;
		_ground = hit.point;
		_groundNormal = hit.normal.y > 0.2f ? hit.normal : Vector3.up;
		_hubHeight = hub.y - hit.point.y;
		_surface = SurfaceOf(hit.collider);
	}

	private static RotorWashSurface SurfaceOf(Collider collider)
	{
		try
		{
			BallisticCollider ballistic = collider.GetComponent<BallisticCollider>();
			if (ballistic == null)
			{
				ballistic = collider.GetComponentInParent<BallisticCollider>();
			}

			return ballistic != null
				? RotorWashMath.SurfaceFromMaterial(ballistic.TypeOfMaterial.ToString())
				: RotorWashSurface.Dust;
		}
		catch (Exception)
		{
			return RotorWashSurface.Dust;
		}
	}

	private bool NearCamera()
	{
		// No camera (the Fika headless): nobody sees the dust, so none is made.
		Camera camera = Camera.main;
		if (camera == null)
		{
			return false;
		}

		float distance = RotorWashMath.CullDistance;
		return (camera.transform.position - _ground).sqrMagnitude <= distance * distance;
	}

	private void EmitDust(int count, float intensity)
	{
		if (count <= 0)
		{
			return;
		}

		(float r, float g, float b, float a) = RotorWashMath.DustColour(_surface);
		float inner = RotorWashMath.RingInner(_hubHeight);
		float outer = RotorWashMath.RingOuter(_hubHeight);
		float speed = RotorWashMath.OutwardSpeed(intensity);
		var emit = new ParticleSystem.EmitParams { applyShapeToPosition = false };
		for (int i = 0; i < count; i++)
		{
			Vector3 outward = Outward(out float angle);
			float radius = Mathf.Lerp(inner, outer, Mathf.Sqrt(Random.value));
			emit.position = _ground + outward * radius + _groundNormal * Random.Range(0.3f, 1.0f);
			emit.velocity = outward * speed * Random.Range(0.55f, 1.1f) + Vector3.up * Random.Range(0.2f, 1.6f);
			emit.startSize = Random.Range(1.6f, 3.6f) * (0.6f + 0.4f * intensity);
			emit.startLifetime = Random.Range(2.4f, 4.4f);
			emit.rotation = angle * Mathf.Rad2Deg + Random.Range(0f, 360f);
			emit.angularVelocity = Random.Range(-25f, 25f);
			float shade = Random.Range(0.85f, 1.1f) * _light;
			emit.startColor = new Color(r * shade, g * shade, b * shade, a * Random.Range(0.7f, 1f) * Mathf.Lerp(0.6f, 1f, intensity));
			_dust.Emit(emit, 1);
		}
	}

	private void EmitGrit(int count, float intensity)
	{
		if (count <= 0)
		{
			return;
		}

		(float r, float g, float b, float a) = RotorWashMath.GritColour(_surface);
		(float minSize, float maxSize) = RotorWashMath.GritSize(_surface);
		bool spray = _surface == RotorWashSurface.Water;
		float inner = RotorWashMath.RingInner(_hubHeight);
		float outer = RotorWashMath.RingOuter(_hubHeight);
		float speed = RotorWashMath.OutwardSpeed(intensity);
		var emit = new ParticleSystem.EmitParams { applyShapeToPosition = false };
		for (int i = 0; i < count; i++)
		{
			Vector3 outward = Outward(out _);
			float radius = Mathf.Lerp(inner, outer, Random.value);
			emit.position = _ground + outward * radius + _groundNormal * Random.Range(0.05f, 0.3f);
			emit.velocity = outward * speed * Random.Range(0.8f, 1.4f) +
			                Vector3.up * (spray ? Random.Range(1.5f, 4.5f) : Random.Range(1.0f, 3.5f));
			emit.startSize = Random.Range(minSize, maxSize);
			emit.startLifetime = spray ? Random.Range(0.8f, 1.5f) : Random.Range(0.5f, 1.2f);
			emit.rotation = Random.Range(0f, 360f);
			emit.angularVelocity = Random.Range(-400f, 400f);
			float shade = _light * Random.Range(0.8f, 1.1f);
			emit.startColor = new Color(r * shade, g * shade, b * shade, a);
			_grit.Emit(emit, 1);
		}
	}

	/// <summary>A random outward direction along the ground (follows a slope).</summary>
	private Vector3 Outward(out float angle)
	{
		angle = Random.Range(0f, Mathf.PI * 2f);
		Vector3 flat = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
		Vector3 along = Vector3.ProjectOnPlane(flat, _groundNormal);
		return along.sqrMagnitude > 0.0001f ? along.normalized : flat;
	}

	private bool EnsureParticles()
	{
		if (_dust != null && _grit != null)
		{
			return true;
		}

		if (_root != null)
		{
			// The scene took the object away (a raid end): do not make another.
			return false;
		}

		if (!EnsureMaterials())
		{
			return false;
		}

		_root = new GameObject("TSC rotor wash");
		_dust = MakeSystem("dust", s_dustMaterial, MaxDustParticles, gravity: -0.015f, drag: 0.9f,
			ParticleSystemRenderMode.Billboard, DustSize(), DustFade(), maxScreenSize: 0.9f);
		_grit = MakeSystem("grit", s_gritMaterial, MaxGritParticles, gravity: 0.9f, drag: 0.6f,
			ParticleSystemRenderMode.Stretch, GritSize(), GritFade(), maxScreenSize: 0.2f);
		return true;
	}

	private ParticleSystem MakeSystem(string name, Material material, int maxParticles, float gravity, float drag,
		ParticleSystemRenderMode renderMode, ParticleSystem.MinMaxCurve size, Gradient fade, float maxScreenSize)
	{
		var child = new GameObject(name);
		child.transform.SetParent(_root.transform, false);
		ParticleSystem system = child.AddComponent<ParticleSystem>();
		system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

		ParticleSystem.MainModule main = system.main;
		main.loop = true;
		main.playOnAwake = false;
		main.duration = 5f;
		main.maxParticles = maxParticles;
		main.simulationSpace = ParticleSystemSimulationSpace.World;
		main.scalingMode = ParticleSystemScalingMode.Hierarchy;
		main.gravityModifier = gravity;
		main.startSpeed = 0f;

		ParticleSystem.EmissionModule emission = system.emission;
		emission.enabled = false;
		ParticleSystem.ShapeModule shape = system.shape;
		shape.enabled = false;

		// The air sheet loses speed as it runs out: the particles slow down.
		ParticleSystem.LimitVelocityOverLifetimeModule limit = system.limitVelocityOverLifetime;
		limit.enabled = true;
		limit.limit = 100f;
		limit.drag = drag;
		limit.multiplyDragByParticleSize = false;
		limit.multiplyDragByParticleVelocity = false;

		ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = system.sizeOverLifetime;
		sizeOverLifetime.enabled = true;
		sizeOverLifetime.size = size;

		ParticleSystem.ColorOverLifetimeModule colour = system.colorOverLifetime;
		colour.enabled = true;
		colour.color = new ParticleSystem.MinMaxGradient(fade);

		ParticleSystemRenderer renderer = child.GetComponent<ParticleSystemRenderer>();
		renderer.renderMode = renderMode;
		if (renderMode == ParticleSystemRenderMode.Stretch)
		{
			renderer.velocityScale = 0.03f;
			renderer.lengthScale = 1.5f;
		}

		renderer.sharedMaterial = material;
		renderer.shadowCastingMode = ShadowCastingMode.Off;
		renderer.receiveShadows = false;
		renderer.sortMode = ParticleSystemSortMode.None;
		renderer.maxParticleSize = maxScreenSize;
		system.Play(true);
		return system;
	}

	private static ParticleSystem.MinMaxCurve DustSize()
	{
		var curve = new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.35f, 1f), new Keyframe(1f, 1.6f));
		return new ParticleSystem.MinMaxCurve(1f, curve);
	}

	private static ParticleSystem.MinMaxCurve GritSize()
	{
		var curve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.7f));
		return new ParticleSystem.MinMaxCurve(1f, curve);
	}

	private static Gradient DustFade()
	{
		var gradient = new Gradient();
		gradient.SetKeys(
			new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
			new[]
			{
				new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.65f, 0.55f),
				new GradientAlphaKey(0f, 1f)
			});
		return gradient;
	}

	private static Gradient GritFade()
	{
		var gradient = new Gradient();
		gradient.SetKeys(
			new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
			new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.7f), new GradientAlphaKey(0f, 1f) });
		return gradient;
	}

	private static bool EnsureMaterials()
	{
		if (s_dustMaterial != null && s_gritMaterial != null)
		{
			return true;
		}

		Shader shader = FindSupportedShader(
			"Legacy Shaders/Particles/Alpha Blended",
			"Particles/Standard Unlit",
			"Mobile/Particles/Alpha Blended",
			"Sprites/Default",
			"Unlit/Transparent");
		if (shader == null)
		{
			if (!s_materialFailureLogged)
			{
				s_materialFailureLogged = true;
				FireSupportPlugin.LogSource?.LogWarning(
					"TSC rotor wash is off: no particle shader was found in the game.");
			}

			return false;
		}

		if (s_puff == null)
		{
			s_puff = MakePuffTexture();
		}

		s_dustMaterial = MakeMaterial(shader, "TSC rotor wash dust");
		s_gritMaterial = MakeMaterial(shader, "TSC rotor wash grit");
		return true;
	}

	private static Material MakeMaterial(Shader shader, string name)
	{
		var material = new Material(shader) { name = name, mainTexture = s_puff };
		SetFloat(material, "_SrcBlend", (float)BlendMode.SrcAlpha);
		SetFloat(material, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
		SetFloat(material, "_ZWrite", 0f);
		SetFloat(material, "_Cull", (float)CullMode.Off);
		SetFloat(material, "_InvFade", 0.6f);
		// The particle colour carries the tint; the shader colour stays neutral.
		if (material.HasProperty("_TintColor"))
		{
			material.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
		}

		if (material.HasProperty("_Color"))
		{
			material.SetColor("_Color", Color.white);
		}

		material.renderQueue = 3000;
		return material;
	}

	private static Texture2D MakePuffTexture()
	{
		float[] alpha = RotorWashMath.PuffAlpha(PuffSize);
		var texture = new Texture2D(PuffSize, PuffSize, TextureFormat.RGBA32, true)
		{
			name = "TSC rotor wash puff",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		var pixels = new Color32[alpha.Length];
		for (int i = 0; i < alpha.Length; i++)
		{
			pixels[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha[i]) * 255f));
		}

		texture.SetPixels32(pixels);
		texture.Apply(true, true);
		return texture;
	}

	private static Shader FindSupportedShader(params string[] names)
	{
		foreach (string name in names)
		{
			Shader shader = Shader.Find(name);
			if (shader != null && shader.isSupported)
			{
				return shader;
			}
		}

		return null;
	}

	private static void SetFloat(Material material, string property, float value)
	{
		if (material.HasProperty(property))
		{
			material.SetFloat(property, value);
		}
	}

	private static float Luminance(Color colour)
	{
		return 0.2126f * colour.r + 0.7152f * colour.g + 0.0722f * colour.b;
	}

	private void LogFirstUse()
	{
		if (s_firstUseLogged)
		{
			return;
		}

		s_firstUseLogged = true;
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC rotor wash on: shader {s_dustMaterial?.shader?.name}, surface {_surface}, rotor {_hubHeight:0.0} m " +
			$"above the ground, ambient luminance {Luminance(RenderSettings.ambientLight):0.000}, light {_light:0.00}.");
	}
}
