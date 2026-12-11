using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Loads the Blender-authored hoist props (extras/hoist-assets: the hook, the harness, the seat and
/// the hoist unit) from <c>assets/content/hoist/hoist_props.json</c> next to the plugin and builds
/// Unity meshes at runtime, so no asset bundle is required. Taken from the Fulton prop library
/// (FultonPropLibrary: the same payload format and the same checks). Every array length, index and
/// float is validated before a native mesh is created. Any problem disables the library for the
/// session and callers use primitive placeholders.
/// The v2 harness (extras/hoist-assets/build_hoist_assets_v2.py) is a second payload next to the first,
/// <c>hoist_props_v2.json</c> (its Harness and Seat only), loaded the same way on its own when asked for.
/// </summary>
internal static class HoistPropLibrary
{
	public const string PayloadRoot = "TSC_HOIST_PROPS";
	public const int PayloadSchema = 1;
	private const long MaxPayloadBytes = 16L * 1024 * 1024;
	private const int MaxVertices = 200_000;
	private const long MaxTextureBytes = 8L * 1024 * 1024;

	/// <summary>The v2 harness payload's file, next to hoist_props.json.</summary>
	public const string V2PayloadFile = "hoist_props_v2.json";

	private static readonly PayloadSet s_main = new(v2: false);
	private static readonly PayloadSet s_v2 = new(v2: true);

	public static bool IsAvailable
	{
		get
		{
			EnsureLoaded(s_main);
			return s_main.Available;
		}
	}

	/// <summary>
	/// Loads the payload now (meshes and texture sets) so the first deployment does
	/// not stall on decoding and compressing textures. Safe to call repeatedly.
	/// </summary>
	public static void Preload() => Preload(v2: false);

	/// <summary>Loads the original payload, or (<paramref name="v2"/>) the v2 harness payload, now.</summary>
	public static void Preload(bool v2)
	{
		try
		{
			EnsureLoaded(v2 ? s_v2 : s_main);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist props preload failed: {ex.Message}");
		}
	}

	public static bool HasAsset(string asset)
	{
		EnsureLoaded(s_main);
		return s_main.Available && s_main.Assets.ContainsKey(asset);
	}

	/// <summary>Creates an instance of <paramref name="asset"/> or returns null when the payload is unavailable.</summary>
	public static HoistPropInstance Instantiate(string asset, string name) => Instantiate(asset, name, v2: false);

	/// <summary>
	/// Creates an instance of <paramref name="asset"/> from the original payload, or (<paramref name="v2"/>) from the v2
	/// harness payload; null when that payload is unavailable or has no such asset.
	/// </summary>
	public static HoistPropInstance Instantiate(string asset, string name, bool v2)
	{
		PayloadSet set = v2 ? s_v2 : s_main;
		EnsureLoaded(set);
		if (!set.Available || !set.Assets.TryGetValue(asset, out BuiltAsset built))
		{
			return null;
		}

		var root = new GameObject(name);
		var parts = new Dictionary<string, Transform>(StringComparer.Ordinal);
		foreach (BuiltPart part in built.Parts)
		{
			var go = new GameObject(part.Name);
			Transform t = go.transform;
			t.SetParent(root.transform, false);
			t.localPosition = part.Position;
			t.localRotation = part.Rotation;
			go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
			MeshRenderer renderer = go.AddComponent<MeshRenderer>();
			renderer.sharedMaterials = part.Materials;
			renderer.shadowCastingMode = ShadowCastingMode.On;
			renderer.receiveShadows = true;
			parts[part.Name] = t;
		}

		var anchors = new Dictionary<string, Transform>(StringComparer.Ordinal);
		foreach (KeyValuePair<string, Pose> anchor in built.Anchors)
		{
			var go = new GameObject($"ANCHOR_{anchor.Key}");
			go.transform.SetParent(root.transform, false);
			go.transform.localPosition = anchor.Value.position;
			go.transform.localRotation = anchor.Value.rotation;
			anchors[anchor.Key] = go.transform;
		}

		return new HoistPropInstance(root, parts, anchors);
	}

	private static void EnsureLoaded(PayloadSet set)
	{
		if (set.LoadAttempted && set.Available && AnyBuiltObjectDestroyed(set))
		{
			// Something destroyed the cached meshes or materials (seen between runs of
			// the Unity editor check). Rebuild rather than hand out empty props.
			FireSupportPlugin.LogSource?.LogWarning("TSC hoist props were unloaded; rebuilding them from the payload.");
			ReleaseBuilt(set);
			set.Available = false;
			set.LoadAttempted = false;
		}

		if (set.LoadAttempted)
		{
			return;
		}

		set.LoadAttempted = true;
		try
		{
			string directory = Path.Combine(FireSupportPlugin.Directory ?? string.Empty, "assets", "content", "hoist");
			string path = set.V2 ? Path.Combine(directory, V2PayloadFile) : Path.Combine(directory, "hoist_props.json");
			var info = new FileInfo(path);
			if (!info.Exists || info.Length <= 0 || info.Length > MaxPayloadBytes)
			{
				FireSupportPlugin.LogSource?.LogWarning($"TSC hoist props payload missing or oversized at {path}; using placeholders.");
				return;
			}

			PayloadData payload = JsonConvert.DeserializeObject<PayloadData>(File.ReadAllText(path),
				new JsonSerializerSettings
				{
					TypeNameHandling = TypeNameHandling.None,
					MaxDepth = 32,
					MissingMemberHandling = MissingMemberHandling.Ignore
				});
			Require(payload != null && payload.schema == PayloadSchema && payload.root == PayloadRoot,
				"unsupported payload schema/root");
			Require(payload.materials != null && payload.assets != null && payload.assets.Count > 0, "empty payload");
			foreach (KeyValuePair<string, MaterialData> material in payload.materials)
			{
				set.Materials[material.Key] = BuildMaterial(directory, material.Key, material.Value);
			}

			foreach (KeyValuePair<string, AssetData> asset in payload.assets)
			{
				set.Assets[asset.Key] = BuildAsset(set, asset.Key, asset.Value);
			}

			set.Available = true;
			FireSupportPlugin.LogSource?.LogInfo(
				$"TSC hoist props loaded{(set.V2 ? " (v2 harness)" : string.Empty)}: {string.Join(", ", set.Assets.Keys)} ({payload.generator}).");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist props payload{(set.V2 ? " (v2 harness)" : string.Empty)} rejected; using placeholders. {ex.Message}");
			ReleaseBuilt(set);
			set.Available = false;
		}
	}

	private static BuiltAsset BuildAsset(PayloadSet set, string name, AssetData data)
	{
		Require(data.parts != null && data.parts.Length > 0 && data.parts.Length <= 16, $"{name}: parts");
		var built = new BuiltAsset();
		foreach (PartData part in data.parts)
		{
			Require(!string.IsNullOrWhiteSpace(part.name) && part.mesh != null, $"{name}: part");
			built.Parts.Add(new BuiltPart
			{
				Name = part.name,
				Position = ToVector3(part.position, $"{name}.{part.name}.position"),
				Rotation = ToQuaternion(part.rotation, $"{name}.{part.name}.rotation"),
				Mesh = BuildMesh(set, $"TSC hoist {name} {part.name}", part.mesh, out Material[] materials),
				Materials = materials
			});
		}

		if (data.anchors != null)
		{
			foreach (KeyValuePair<string, AnchorData> anchor in data.anchors)
			{
				built.Anchors[anchor.Key] = new Pose(
					ToVector3(anchor.Value.position, $"{name}.{anchor.Key}"),
					ToQuaternion(anchor.Value.rotation, $"{name}.{anchor.Key}"));
			}
		}

		return built;
	}

	private static Mesh BuildMesh(PayloadSet set, string name, MeshData data, out Material[] materials)
	{
		int n = data.vertexCount;
		Require(n > 0 && n <= MaxVertices, $"{name}: vertex count {n}");
		Require(data.positions?.Length == n * 3 && data.normals?.Length == n * 3 && data.uv?.Length == n * 2,
			$"{name}: attribute lengths");
		Require(data.indices != null && data.indices.Length > 0 && data.indices.Length % 3 == 0, $"{name}: indices");
		Require(data.submeshes != null && data.submeshes.Length > 0 && data.submeshes.Length <= 16, $"{name}: submeshes");
		var positions = new Vector3[n];
		var normals = new Vector3[n];
		var uvs = new Vector2[n];
		for (int i = 0; i < n; i++)
		{
			positions[i] = new Vector3(Finite(data.positions[i * 3]), Finite(data.positions[i * 3 + 1]), Finite(data.positions[i * 3 + 2]));
			normals[i] = new Vector3(Finite(data.normals[i * 3]), Finite(data.normals[i * 3 + 1]), Finite(data.normals[i * 3 + 2]));
			uvs[i] = new Vector2(Finite(data.uv[i * 2]), Finite(data.uv[i * 2 + 1]));
		}

		foreach (int index in data.indices)
		{
			Require(index >= 0 && index < n, $"{name}: index out of range");
		}

		var mesh = new Mesh
		{
			name = name,
			indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
			hideFlags = HideFlags.DontUnloadUnusedAsset
		};
		mesh.vertices = positions;
		mesh.normals = normals;
		mesh.uv = uvs;
		mesh.subMeshCount = data.submeshes.Length;
		materials = new Material[data.submeshes.Length];
		for (int s = 0; s < data.submeshes.Length; s++)
		{
			SubmeshData sub = data.submeshes[s];
			Require(sub.offset >= 0 && sub.count > 0 && sub.count % 3 == 0 && sub.offset + sub.count <= data.indices.Length,
				$"{name}: submesh range");
			var tris = new int[sub.count];
			Array.Copy(data.indices, sub.offset, tris, 0, sub.count);
			mesh.SetTriangles(tris, s, calculateBounds: false);
			Require(set.Materials.TryGetValue(sub.material ?? string.Empty, out materials[s]), $"{name}: material {sub.material}");
		}

		mesh.RecalculateBounds();
		mesh.RecalculateTangents();
		return mesh;
	}

	private static Material BuildMaterial(string directory, string name, MaterialData data)
	{
		Shader shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Unlit/Color");
		Require(shader != null, "no usable shader");
		var material = new Material(shader)
		{
			name = $"TSC hoist {name}",
			hideFlags = HideFlags.DontUnloadUnusedAsset
		};
		Color tint = data.tint != null && data.tint.Length >= 3
			? new Color(Clamp01(data.tint[0]), Clamp01(data.tint[1]), Clamp01(data.tint[2]),
				data.tint.Length > 3 ? Clamp01(data.tint[3]) : 1f)
			: Color.white;
		material.color = tint;
		if (material.HasProperty("_Glossiness"))
		{
			material.SetFloat("_Glossiness", Clamp01(data.smoothness));
		}

		if (material.HasProperty("_Metallic"))
		{
			material.SetFloat("_Metallic", Clamp01(data.metallic));
		}

		Texture2D albedo = LoadTexture(directory, data.texture, linear: false);
		if (albedo != null)
		{
			material.mainTexture = albedo;
		}

		// Baked texture sets: tangent-space normal map and Standard's metallic-gloss map
		// (R metallic, A smoothness). Where the shader variant is missing, Unity simply
		// ignores the keyword and the float smoothness and metallic above apply.
		Texture2D normal = LoadTexture(directory, data.normal, linear: true);
		if (normal != null && material.HasProperty("_BumpMap"))
		{
			material.SetTexture("_BumpMap", normal);
			material.SetFloat("_BumpScale", 1f);
			material.EnableKeyword("_NORMALMAP");
		}

		Texture2D metallicGloss = LoadTexture(directory, data.metallicGloss, linear: true);
		if (metallicGloss != null && material.HasProperty("_MetallicGlossMap"))
		{
			material.SetTexture("_MetallicGlossMap", metallicGloss);
			material.SetFloat("_GlossMapScale", 1f);
			material.EnableKeyword("_METALLICGLOSSMAP");
		}

		return material;
	}

	/// <summary>
	/// Decodes a PNG or JPEG next to the payload, compresses it on the CPU (DXT) and
	/// frees the readable copy. Returns null for a missing, oversized or broken file.
	/// </summary>
	private static Texture2D LoadTexture(string directory, string file, bool linear)
	{
		if (string.IsNullOrEmpty(file))
		{
			return null;
		}

		string name = Path.GetFileName(file);
		string path = Path.Combine(directory, name);
		if (!File.Exists(path) || new FileInfo(path).Length > MaxTextureBytes)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist texture missing or oversized: {name}");
			return null;
		}

		var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
		{
			name = $"TSC hoist {name}",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4,
			hideFlags = HideFlags.DontUnloadUnusedAsset
		};
		if (!texture.LoadImage(File.ReadAllBytes(path), markNonReadable: false))
		{
			Object.Destroy(texture);
			return null;
		}

		if (texture.width % 4 == 0 && texture.height % 4 == 0)
		{
			texture.Compress(highQuality: false);
		}

		texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return texture;
	}

	private static bool AnyBuiltObjectDestroyed(PayloadSet set)
	{
		foreach (BuiltAsset asset in set.Assets.Values)
		{
			foreach (BuiltPart part in asset.Parts)
			{
				if (part.Mesh == null)
				{
					return true;
				}

				foreach (Material material in part.Materials)
				{
					if (material == null)
					{
						return true;
					}
				}
			}
		}

		return false;
	}

	private static void ReleaseBuilt(PayloadSet set)
	{
		foreach (BuiltAsset asset in set.Assets.Values)
		{
			foreach (BuiltPart part in asset.Parts)
			{
				if (part.Mesh != null)
				{
					Object.Destroy(part.Mesh);
				}
			}
		}

		set.Assets.Clear();
		foreach (Material material in set.Materials.Values)
		{
			if (material != null)
			{
				foreach (string property in new[] { "_MainTex", "_BumpMap", "_MetallicGlossMap" })
				{
					Texture texture = material.HasProperty(property) ? material.GetTexture(property) : null;
					if (texture != null)
					{
						Object.Destroy(texture);
					}
				}

				Object.Destroy(material);
			}
		}

		set.Materials.Clear();
	}

	private static Vector3 ToVector3(float[] v, string what)
	{
		Require(v != null && v.Length == 3, what);
		return new Vector3(Finite(v[0]), Finite(v[1]), Finite(v[2]));
	}

	private static Quaternion ToQuaternion(float[] q, string what)
	{
		Require(q != null && q.Length == 4, what);
		var quaternion = new Quaternion(Finite(q[0]), Finite(q[1]), Finite(q[2]), Finite(q[3]));
		float length = Mathf.Sqrt(quaternion.x * quaternion.x + quaternion.y * quaternion.y + quaternion.z * quaternion.z +
		                          quaternion.w * quaternion.w);
		Require(length > 0.5f && length < 1.5f, what);
		return new Quaternion(quaternion.x / length, quaternion.y / length, quaternion.z / length, quaternion.w / length);
	}

	private static float Finite(float value)
	{
		Require(!float.IsNaN(value) && !float.IsInfinity(value) && Mathf.Abs(value) < 1e5f, "non-finite value");
		return value;
	}

	private static float Clamp01(float value) => float.IsNaN(value) ? 0f : Mathf.Clamp01(value);

	private static void Require(bool condition, string what)
	{
		if (!condition)
		{
			throw new InvalidDataException(what);
		}
	}

	/// <summary>One payload file's built meshes and materials, and whether it loaded.</summary>
	private sealed class PayloadSet
	{
		public readonly bool V2;
		public readonly Dictionary<string, BuiltAsset> Assets = new(StringComparer.Ordinal);
		public readonly Dictionary<string, Material> Materials = new(StringComparer.Ordinal);
		public bool LoadAttempted;
		public bool Available;

		public PayloadSet(bool v2)
		{
			V2 = v2;
		}
	}

	private sealed class BuiltAsset
	{
		public readonly List<BuiltPart> Parts = new();
		public readonly Dictionary<string, Pose> Anchors = new(StringComparer.Ordinal);
	}

	private sealed class BuiltPart
	{
		public string Name;
		public Vector3 Position;
		public Quaternion Rotation;
		public Mesh Mesh;
		public Material[] Materials;
	}

#pragma warning disable CS0649 // Populated by Newtonsoft.Json.
	private sealed class PayloadData
	{
		public int schema;
		public string root;
		public string generator;
		public Dictionary<string, MaterialData> materials;
		public Dictionary<string, AssetData> assets;
	}

	private sealed class MaterialData
	{
		public string texture;
		public string normal;
		public string metallicGloss;
		public float[] tint;
		public float smoothness;
		public float metallic;
	}

	private sealed class AssetData
	{
		public string name;
		public PartData[] parts;
		public Dictionary<string, AnchorData> anchors;
	}

	private sealed class PartData
	{
		public string name;
		public float[] position;
		public float[] rotation;
		public MeshData mesh;
	}

	private sealed class AnchorData
	{
		public float[] position;
		public float[] rotation;
	}

	private sealed class MeshData
	{
		public int vertexCount;
		public float[] positions;
		public float[] normals;
		public float[] uv;
		public int[] indices;
		public SubmeshData[] submeshes;
	}

	private sealed class SubmeshData
	{
		public string material;
		public int offset;
		public int count;
	}
#pragma warning restore CS0649
}

/// <summary>A spawned hoist prop with its parts and attachment anchors.</summary>
internal sealed class HoistPropInstance
{
	private readonly Dictionary<string, Transform> _parts;
	private readonly Dictionary<string, Transform> _anchors;

	public HoistPropInstance(GameObject root, Dictionary<string, Transform> parts, Dictionary<string, Transform> anchors)
	{
		Root = root;
		_parts = parts;
		_anchors = anchors;
	}

	public GameObject Root { get; }

	public Transform Part(string name) => _parts.TryGetValue(name, out Transform t) ? t : null;

	public Transform Anchor(string name) => _anchors.TryGetValue(name, out Transform t) ? t : null;
}
