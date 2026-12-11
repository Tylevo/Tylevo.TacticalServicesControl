using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The puff of gas out of the canister's mouth as it fires the balloon (round 20): a dozen soft grey-white billboards
/// thrown up and out of the mouth, swelling, slowing, drifting downwind and fading out within about a second and a half.
/// Unlit, so it is darkened by hand at night. No colliders; destroyed with the pickup's props.
/// </summary>
internal sealed class FultonLaunchPuff : IDisposable
{
	private const int Count = 12;
	private const float Lifetime = 1.6f;
	private static Texture2D s_texture;
	private static Shader s_shader;
	private static Mesh s_quad;
	private static bool s_warned;
	private static readonly int TintColor = Shader.PropertyToID("_TintColor");

	private readonly GameObject _root;
	private readonly Transform[] _quads = new Transform[Count];
	private readonly Material[] _materials = new Material[Count];
	private readonly Vector3[] _velocity = new Vector3[Count];
	private readonly float[] _life = new float[Count];
	private readonly float[] _size = new float[Count];
	private readonly float[] _spin = new float[Count];
	private readonly Vector3 _drift;
	private readonly Color _colour;
	private float _age;

	private FultonLaunchPuff(Vector3 mouth, Vector3 drift, float brightness)
	{
		_drift = drift;
		_colour = new Color(0.86f, 0.86f, 0.84f) * Mathf.Clamp01(brightness);
		_root = new GameObject("TSC Fulton launch puff");
		_root.transform.position = mouth;
		var random = new System.Random(20261025);
		for (int i = 0; i < Count; i++)
		{
			var quad = new GameObject($"Puff {i}");
			quad.transform.SetParent(_root.transform, false);
			quad.AddComponent<MeshFilter>().sharedMesh = s_quad;
			MeshRenderer renderer = quad.AddComponent<MeshRenderer>();
			renderer.shadowCastingMode = ShadowCastingMode.Off;
			renderer.receiveShadows = false;
			renderer.lightProbeUsage = LightProbeUsage.Off;
			renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
			var material = new Material(s_shader) { name = "TSC Fulton launch puff", mainTexture = s_texture };
			renderer.sharedMaterial = material;
			_materials[i] = material;
			_quads[i] = quad.transform;
			float angle = (float)(random.NextDouble() * Math.PI * 2.0);
			float spread = 0.5f + (float)random.NextDouble() * 1.1f;
			_velocity[i] = new Vector3(Mathf.Cos(angle) * spread, 2.2f + (float)random.NextDouble() * 2.4f, Mathf.Sin(angle) * spread);
			_life[i] = 1.05f + (float)random.NextDouble() * 0.55f;
			_size[i] = 0.22f + (float)random.NextDouble() * 0.12f;
			_spin[i] = ((float)random.NextDouble() - 0.5f) * 120f;
			quad.transform.localScale = Vector3.zero;
		}
	}

	/// <summary>The puff at <paramref name="mouth"/>, blown by <paramref name="drift"/> (m/s); null when it cannot be drawn.</summary>
	public static FultonLaunchPuff Create(Vector3 mouth, Vector3 drift, float brightness = 1f)
	{
		try
		{
			return EnsureResources() ? new FultonLaunchPuff(mouth, drift, brightness) : null;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton launch puff unavailable: {ex.Message}");
			return null;
		}
	}

	public void Tick(float deltaTime)
	{
		if (_root == null || !_root.activeSelf)
		{
			return;
		}

		_age += Mathf.Max(0f, deltaTime);
		if (_age > Lifetime)
		{
			_root.SetActive(false);
			return;
		}

		Camera camera = Camera.main;
		float drag = Mathf.Exp(-3.2f * deltaTime);
		for (int i = 0; i < Count; i++)
		{
			Transform quad = _quads[i];
			float k = Mathf.Clamp01(_age / _life[i]);
			_velocity[i] = _velocity[i] * drag + (_drift + Vector3.up * 0.4f) * (1f - drag);
			quad.position += _velocity[i] * deltaTime;
			float size = Mathf.Lerp(_size[i], _size[i] * 5f, 1f - (1f - k) * (1f - k));
			quad.localScale = new Vector3(size, size, size);
			if (camera != null)
			{
				Vector3 toQuad = quad.position - camera.transform.position;
				if (toQuad.sqrMagnitude > 1e-6f)
				{
					quad.rotation = Quaternion.LookRotation(toQuad, camera.transform.up) * Quaternion.Euler(0f, 0f, _spin[i] * _age);
				}
			}

			// In fast, then thinning out as it spreads.
			float alpha = 0.55f * Mathf.Clamp01(k / 0.08f) * (1f - k) * (1f - k);
			Color c = _colour;
			c.a = alpha;
			if (_materials[i].HasProperty(TintColor))
			{
				// The legacy particle shader doubles its tint.
				_materials[i].SetColor(TintColor, new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, c.a * 0.5f));
			}
			else
			{
				_materials[i].color = c;
			}
		}
	}

	private static bool EnsureResources()
	{
		if (s_shader == null)
		{
			foreach (string name in new[] { "Legacy Shaders/Particles/Alpha Blended", "Particles/Alpha Blended", "Sprites/Default" })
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
				if (!s_warned)
				{
					s_warned = true;
					FireSupportPlugin.LogSource?.LogWarning("TSC Fulton launch puff: no alpha-blended shader found; the launch has no puff.");
				}

				return false;
			}
		}

		if (s_quad == null)
		{
			s_quad = new Mesh { name = "TSC Fulton puff quad", hideFlags = HideFlags.DontUnloadUnusedAsset };
			s_quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
			s_quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
			s_quad.colors32 = new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
				new Color32(255, 255, 255, 255) };
			s_quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
			s_quad.RecalculateNormals();
			s_quad.RecalculateBounds();
		}

		if (s_texture == null)
		{
			const int size = 64;
			s_texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
			{
				name = "TSC Fulton puff",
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
					// A soft, lumpy ball of vapour.
					float lumps = 0.75f + 0.25f * Mathf.PerlinNoise(x * 0.17f + 3.1f, y * 0.17f + 7.7f);
					float a = Mathf.Clamp01(1f - r) * Mathf.Clamp01(1f - r) * lumps;
					byte shade = (byte)Mathf.RoundToInt(Mathf.Lerp(200f, 255f, lumps));
					pixels[y * size + x] = new Color32(shade, shade, shade, (byte)Mathf.RoundToInt(a * 255f));
				}
			}

			s_texture.SetPixels32(pixels);
			s_texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		}

		return true;
	}

	public void Dispose()
	{
		foreach (Material material in _materials)
		{
			if (material != null)
			{
				Object.Destroy(material);
			}
		}

		if (_root != null)
		{
			Object.Destroy(_root);
		}
	}
}
