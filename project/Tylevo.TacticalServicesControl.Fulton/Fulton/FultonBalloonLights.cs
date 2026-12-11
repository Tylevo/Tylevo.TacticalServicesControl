using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Camera-facing glows for the pickup's lamps (the aircraft's and the balloon's): a unit quad, a soft
/// round glow texture with a hot core, and an additive (or alpha-blended) unlit shader. The colour
/// is HDR, so EFT's bloom turns a bright lamp into a glow.
/// </summary>
internal static class FultonGlow
{
	private static Mesh s_quad;
	private static Texture2D s_glowTexture;
	private static Shader s_shader;
	private static bool s_shaderLogged;

	private static readonly int TintColor = Shader.PropertyToID("_TintColor");
	private static readonly int ColorProperty = Shader.PropertyToID("_Color");

	public static string ShaderName => s_shader != null ? s_shader.name : "none";

	/// <summary>A glow quad on <paramref name="host"/> with its own material (destroy the material with it).</summary>
	public static MeshRenderer AddQuad(GameObject host, string materialName, out Material material)
	{
		host.AddComponent<MeshFilter>().sharedMesh = s_quad;
		MeshRenderer renderer = host.AddComponent<MeshRenderer>();
		renderer.shadowCastingMode = ShadowCastingMode.Off;
		renderer.receiveShadows = false;
		renderer.lightProbeUsage = LightProbeUsage.Off;
		renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
		material = new Material(s_shader) { name = materialName };
		if (material.HasProperty("_MainTex"))
		{
			material.mainTexture = s_glowTexture;
		}

		renderer.sharedMaterial = material;
		return renderer;
	}

	/// <summary>Sets a glow's colour: <paramref name="colour"/> at <paramref name="level"/> (0 to 1), HDR-boosted by <paramref name="gain"/>.</summary>
	public static void SetColour(Material material, Color colour, float gain, float level)
	{
		if (material == null)
		{
			return;
		}

		Color c = colour * (gain * level);
		c.a = Mathf.Clamp01(level);
		if (material.HasProperty(TintColor))
		{
			// The legacy additive particle shader doubles its tint.
			material.SetColor(TintColor, new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, c.a * 0.5f));
		}
		else if (material.HasProperty(ColorProperty))
		{
			material.SetColor(ColorProperty, c);
		}
	}

	/// <summary>A unit quad, a soft round glow texture and an additive (or alpha-blended) unlit shader.</summary>
	public static bool EnsureResources()
	{
		if (s_shader == null)
		{
			// Additive particle shaders are only in the build if something references them; the
			// sprite shader always is (TSC's A-10 tracers use it).
			foreach (string name in new[] { "Legacy Shaders/Particles/Additive", "Particles/Additive", "Sprites/Default" })
			{
				Shader candidate = Shader.Find(name);
				if (candidate != null && candidate.isSupported)
				{
					s_shader = candidate;
					break;
				}
			}

			if (s_shader == null)
			{
				if (!s_shaderLogged)
				{
					s_shaderLogged = true;
					FireSupportPlugin.LogSource?.LogWarning("TSC Fulton lights: no unlit shader found; the pickup flies without lamps.");
				}

				return false;
			}
		}

		if (s_quad == null)
		{
			s_quad = new Mesh { name = "TSC Fulton lamp quad", hideFlags = HideFlags.DontUnloadUnusedAsset };
			s_quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
			s_quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
			s_quad.colors32 = new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
				new Color32(255, 255, 255, 255) };
			s_quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
			s_quad.RecalculateNormals();
			s_quad.RecalculateBounds();
		}

		if (s_glowTexture == null)
		{
			const int size = 64;
			s_glowTexture = new Texture2D(size, size, TextureFormat.RGBA32, true)
			{
				name = "TSC Fulton lamp glow",
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.DontUnloadUnusedAsset
			};
			var pixels = new Color32[size * size];
			for (int y = 0; y < size; y++)
			{
				for (int x = 0; x < size; x++)
				{
					float dx = (x + 0.5f) / size * 2f - 1f;
					float dy = (y + 0.5f) / size * 2f - 1f;
					float r = Mathf.Sqrt(dx * dx + dy * dy);
					// A hot core inside a soft halo.
					float core = Mathf.Exp(-r * r / 0.012f);
					float halo = Mathf.Clamp01(1f - r) * Mathf.Clamp01(1f - r) * 0.45f;
					float v = Mathf.Clamp01(core + halo);
					byte b = (byte)Mathf.RoundToInt(v * 255f);
					pixels[y * size + x] = new Color32(b, b, b, b);
				}
			}

			s_glowTexture.SetPixels32(pixels);
			s_glowTexture.Apply(true, true);
		}

		return true;
	}
}

/// <summary>
/// Night lights of the Fulton kit: white strobes on top of the balloon and under its belly, flashing
/// together once a second (the top one for the pilot level with or above it, the belly one for
/// anyone below, from where the envelope hides the top), with a real light under the belly at
/// night that catches the envelope and the head of the line, and steady red lamps a few metres
/// apart down the upper line, so a pilot can judge the line in the dark. Brightest at night, faint
/// by day (the strobes), off by day (the line lamps). They follow the envelope while it fills and
/// stay on the balloon after it is cut free.
/// </summary>
internal sealed class FultonBalloonLights : IDisposable
{
	/// <summary>Smallest angular size of a lamp's glow (radians), so it stays visible far out.</summary>
	private const float MinAngularSize = 0.004f;
	/// <summary>Lamps on the line, metres below the balloon's ring.</summary>
	private static readonly float[] LineLampDepths = { 9f, 18f, 30f };
	private static readonly Color StrobeWhite = new(1f, 0.97f, 0.92f);
	private static readonly Color LampRed = new(1f, 0.1f, 0.04f);

	private sealed class Lamp
	{
		public Transform Glow;
		public Renderer Renderer;
		public Material Material;
		public float Size;
	}

	private readonly GameObject _root;
	private readonly Lamp _strobeTop;
	private readonly Lamp _strobeBelly;
	private readonly Light _strobeLight;
	private readonly List<Lamp> _lineLamps = new();
	private readonly FultonBalloonProp _balloon;
	private readonly Vector3 _topLocal;
	private readonly Vector3 _bellyLocal;

	private FultonBalloonLights(FultonBalloonProp balloon, Vector3 topLocal, Vector3 bellyLocal)
	{
		_balloon = balloon;
		_topLocal = topLocal;
		_bellyLocal = bellyLocal;
		_root = new GameObject("TSC Fulton Balloon Lights");
		_strobeTop = MakeLamp("Strobe top", 0.6f);
		_strobeBelly = MakeLamp("Strobe belly", 0.6f);
		var lightObject = new GameObject("Strobe light");
		lightObject.transform.SetParent(_root.transform, false);
		_strobeLight = lightObject.AddComponent<Light>();
		_strobeLight.type = LightType.Point;
		_strobeLight.color = StrobeWhite;
		_strobeLight.range = 9f;
		_strobeLight.shadows = LightShadows.None;
		_strobeLight.intensity = 0f;
		_strobeLight.enabled = false;
		foreach (float depth in LineLampDepths)
		{
			_lineLamps.Add(MakeLamp($"Line {depth:0}", 0.35f));
		}
	}

	/// <summary>
	/// Lights for <paramref name="balloon"/>: the strobes sit at <paramref name="topLocal"/> and
	/// <paramref name="bellyLocal"/> on the deployed envelope (its root frame).
	/// </summary>
	public static FultonBalloonLights Create(FultonBalloonProp balloon, Vector3 topLocal, Vector3 bellyLocal)
	{
		if (balloon?.Transform == null || (FultonSettings.NightLights != null && !FultonSettings.NightLights.Value) ||
		    !FultonGlow.EnsureResources())
		{
			return null;
		}

		try
		{
			return new FultonBalloonLights(balloon, topLocal, bellyLocal);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton balloon lights unavailable: {ex.Message}");
			return null;
		}
	}

	private Lamp MakeLamp(string name, float size)
	{
		var glow = new GameObject($"Lamp {name}");
		glow.transform.SetParent(_root.transform, false);
		Renderer renderer = FultonGlow.AddQuad(glow, $"TSC Fulton balloon lamp {name}", out Material material);
		renderer.enabled = false;
		return new Lamp { Glow = glow.transform, Renderer = renderer, Material = material, Size = size };
	}

	/// <summary>
	/// Flashes, places and billboards the lamps, once a frame after the balloon and line have moved.
	/// <paramref name="tether"/> places the line lamps (none when null or shorter).
	/// </summary>
	public void Tick(float time, float darkness, FultonTether tether, Camera camera)
	{
		if (_root == null || _balloon?.Transform == null)
		{
			return;
		}

		Vector3 top = _balloon.EnvelopePoint(_topLocal);
		Vector3 belly = _balloon.EnvelopePoint(_bellyLocal);
		Vector3 eye = camera != null ? camera.transform.position : belly;
		Quaternion facing = camera != null ? camera.transform.rotation : Quaternion.identity;
		float flash = FultonLampPattern.BalloonStrobe(time);
		float strobeLevel = flash * Mathf.Lerp(0.3f, 1f, darkness);
		Place(_strobeTop, top, strobeLevel, StrobeWhite, 7f, eye, facing);
		Place(_strobeBelly, belly, strobeLevel, StrobeWhite, 7f, eye, facing);
		// Under the belly the light catches the envelope's underside and the head of the line, the
		// parts seen from the ground.
		_strobeLight.transform.position = belly;
		float lightLevel = flash * darkness;
		_strobeLight.intensity = 3.5f * lightLevel;
		_strobeLight.enabled = lightLevel > 0.02f;

		float lineLevel = Mathf.InverseLerp(0.15f, 0.6f, darkness);
		for (int i = 0; i < _lineLamps.Count; i++)
		{
			Lamp lamp = _lineLamps[i];
			if (tether != null && lineLevel > 0f && tether.TryPointFromUpper(LineLampDepths[i], out Vector3 point, out _))
			{
				Place(lamp, point, lineLevel, LampRed, 4f, eye, facing);
			}
			else if (lamp.Renderer != null)
			{
				lamp.Renderer.enabled = false;
			}
		}
	}

	private static void Place(Lamp lamp, Vector3 position, float level, Color colour, float gain, Vector3 eye, Quaternion facing)
	{
		if (lamp.Glow == null)
		{
			return;
		}

		lamp.Glow.position = position;
		lamp.Glow.rotation = facing;
		float distance = Vector3.Distance(eye, position);
		lamp.Glow.localScale = Vector3.one * Mathf.Max(lamp.Size * Mathf.Lerp(0.6f, 1f, level), distance * MinAngularSize);
		lamp.Renderer.enabled = level > 0.02f;
		FultonGlow.SetColour(lamp.Material, colour, gain, level);
	}

	public void Dispose()
	{
		foreach (Lamp lamp in _lineLamps)
		{
			if (lamp.Material != null)
			{
				Object.Destroy(lamp.Material);
			}
		}

		foreach (Lamp strobe in new[] { _strobeTop, _strobeBelly })
		{
			if (strobe?.Material != null)
			{
				Object.Destroy(strobe.Material);
			}
		}

		_lineLamps.Clear();
		if (_root != null)
		{
			Object.Destroy(_root);
		}
	}
}
