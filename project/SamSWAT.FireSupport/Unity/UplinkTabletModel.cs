using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>Which model the hand-held TSC Uplink shows in your hands (the TSC Wrist Uplink is always the tablet).</summary>
internal enum UplinkModelStyle
{
	Tablet,
	Phone
}

/// <summary>
/// Shows the EXO-7 wrist tablet, without its straps, in place of the old phone body of the TSC Uplink in your
/// hands. The TSC screen goes on the tablet's glass: the old "Screen" object keeps its place and its renderer,
/// and only gets a new picture rectangle over the glass, so every TSC screen path works as before.
/// Call it before the phone screen starts and before the upright raise hides the phone's renderers.
/// If the model does not agree with what this code expects, the old phone stays and the log says why, once.
/// </summary>
internal static class UplinkTabletModel
{
	internal const string TabletObjectName = "TSC Uplink Tablet";
	internal const string ResourcePrefix = "Tylevo.TacticalServicesControl.UplinkTablet.";
	internal const string TabletPrefix = "uplink_tablet_";
	internal const string PhoneName = "Phone";
	internal const string BodyName = "PowerButton";
	internal const string ScreenName = "Screen";
	internal const string HomeScreenName = "HomeScreen";

	private static UplinkTabletData s_data;
	private static Mesh s_mesh;
	private static Texture2D[] s_textures;
	private static readonly Dictionary<Material, Material> s_materials = new();
	private static readonly HashSet<string> s_notedProblems = new(StringComparer.Ordinal);
	private static bool s_assetsFailed;
	private static bool s_madeNoted;

	internal static UplinkModelStyle Style => PluginSettings.UplinkModel?.Value ?? UplinkModelStyle.Tablet;

	/// <summary>
	/// The tablet in the hands: for the hand-held Uplink in Tablet mode, and always for the TSC Wrist Uplink (its
	/// wrist raise takes the screen from the tablet onto the arm).
	/// </summary>
	internal static bool WantTabletFor(EFT.InventoryLogic.Item item)
	{
		return UavDeviceConstants.IsWristUplink(item) || Style != UplinkModelStyle.Phone;
	}

	/// <summary>The tablet state of the Uplink under this root, if the tablet was put on it (null if not).</summary>
	internal static UplinkTabletState StateUnder(Transform searchRoot)
	{
		Transform phone = FindUnique(searchRoot, PhoneName);
		return phone == null ? null : phone.GetComponent<UplinkTabletState>();
	}

	/// <summary>Makes the Uplink under this root show the chosen model. Safe on every equip; never throws.</summary>
	internal static void Apply(Transform searchRoot, bool wantTablet)
	{
		UplinkTabletState state = null;
		try
		{
			Transform phone = FindUnique(searchRoot, PhoneName);
			if (phone == null)
			{
				NoteOnce("the Uplink model has no single 'Phone' object");
				return;
			}

			state = phone.GetComponent<UplinkTabletState>();
			if (!wantTablet)
			{
				state?.Restore();
				return;
			}

			if (state != null && state.Applied)
			{
				state.KeepOldPartsHidden();
				return;
			}

			if (!TryApply(phone, ref state, out string problem))
			{
				state?.Restore();
				NoteOnce(problem);
			}
		}
		catch (Exception ex)
		{
			try
			{
				state?.Restore();
			}
			catch (Exception)
			{
				// The first error is the one to report.
			}

			FireSupportPlugin.LogSource.LogWarning($"TSC Uplink tablet could not be shown; the original phone stays. {ex}");
		}
	}

	private static bool TryApply(Transform phone, ref UplinkTabletState state, out string problem)
	{
		Transform body = DirectChild(phone, BodyName);
		Transform screen = DirectChild(phone, ScreenName);
		Transform home = DirectChild(phone, HomeScreenName);
		if (body == null || screen == null)
		{
			problem = $"the Uplink's 'Phone' has no single '{BodyName}' and '{ScreenName}'";
			return false;
		}

		// The fit is made in the body's space and the new picture goes into the screen's space:
		// both must be plain children of the phone at the same place (as in uav_uplink_container.bundle).
		if (!IsPlain(body) || !IsPlain(screen) || (body.localPosition - screen.localPosition).sqrMagnitude > 1e-6f)
		{
			problem = $"the Uplink's '{BodyName}' and '{ScreenName}' are turned, scaled or apart";
			return false;
		}

		MeshFilter bodyFilter = body.GetComponent<MeshFilter>();
		MeshRenderer bodyRenderer = body.GetComponent<MeshRenderer>();
		MeshFilter screenFilter = screen.GetComponent<MeshFilter>();
		if (bodyFilter == null || bodyFilter.sharedMesh == null || bodyRenderer == null ||
		    screenFilter == null || screenFilter.sharedMesh == null || screen.GetComponent<Renderer>() == null)
		{
			problem = "the Uplink's old phone body or screen has no mesh";
			return false;
		}

		Material source = FindBodyMaterial(bodyRenderer);
		if (source == null)
		{
			problem = "the Uplink's old phone body has no 'PhoneBody' material to copy";
			return false;
		}

		if (!EnsureAssets(out problem))
		{
			return false;
		}

		Bounds bodyBounds = bodyFilter.sharedMesh.bounds;
		Bounds screenBounds = screenFilter.sharedMesh.bounds;
		if (!UplinkTabletFit.TryFit(
			    ToArray(bodyBounds.min),
			    ToArray(bodyBounds.max),
			    screenBounds.center.z,
			    s_data,
			    out UplinkTabletPlacement placement,
			    out problem))
		{
			return false;
		}

		Material material = MaterialFor(source);
		state ??= phone.gameObject.AddComponent<UplinkTabletState>();
		state.Begin(body.gameObject, home == null ? null : home.gameObject, screenFilter);

		GameObject tablet = new(TabletObjectName)
		{
			layer = body.gameObject.layer
		};
		// Tracked at once: if a later step fails, Restore removes it and the old phone shows alone.
		state.Track(tablet);
		Transform tabletTransform = tablet.transform;
		tabletTransform.SetParent(phone, false);
		tabletTransform.localPosition = body.localPosition + new Vector3(placement.X, placement.Y, placement.Z);
		tabletTransform.localRotation = new Quaternion(
			UplinkTabletFit.TurnX,
			UplinkTabletFit.TurnY,
			UplinkTabletFit.TurnZ,
			UplinkTabletFit.TurnW);
		tabletTransform.localScale = Vector3.one * placement.Scale;
		tablet.AddComponent<MeshFilter>().sharedMesh = s_mesh;
		MeshRenderer renderer = tablet.AddComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		CopyRendererLook(bodyRenderer, renderer);

		state.Finish(BuildPicture(placement), placement);
		if (!s_madeNoted)
		{
			s_madeNoted = true;
			FireSupportPlugin.LogSource.LogInfo(
				$"TSC Uplink shows the EXO-7 tablet: {s_mesh.vertexCount} vertices, {placement.Scale:F2} times its real size, " +
				$"picture {placement.PictureHalfY * 2000f:F1} x {placement.PictureHalfX * 2000f:F1} mm, material copied from '{source.name}' (shader '{source.shader?.name ?? "<none>"}').");
		}

		return true;
	}

	private static Mesh BuildPicture(in UplinkTabletPlacement placement)
	{
		float[] corners = new float[12];
		float[] uvs = new float[8];
		UplinkTabletFit.PictureCorners(placement, corners, uvs);
		var vertices = new Vector3[4];
		var uv = new Vector2[4];
		var normals = new Vector3[4];
		for (int i = 0; i < 4; i++)
		{
			vertices[i] = new Vector3(corners[i * 3], corners[i * 3 + 1], corners[i * 3 + 2]);
			uv[i] = new Vector2(uvs[i * 2], uvs[i * 2 + 1]);
			normals[i] = Vector3.forward;
		}

		// Kept readable: TSC reads the picture's uv and copies it for its LCD layers.
		var mesh = new Mesh
		{
			name = "TSC Uplink Tablet Picture",
			vertices = vertices,
			uv = uv,
			normals = normals,
			triangles = (int[])UplinkTabletFit.PictureTriangles.Clone()
		};
		mesh.RecalculateBounds();
		return mesh;
	}

	/// <summary>The device mesh (tablet space, real size) and its data, loaded once a session.</summary>
	internal static Mesh DeviceMesh => s_mesh;

	internal static UplinkTabletData DeviceData => s_data;

	/// <summary>The device's main (colour with gloss in alpha), normal and specular textures.</summary>
	internal static Texture2D[] DeviceTextures => s_textures;

	internal static bool EnsureAssets(out string problem)
	{
		if (s_mesh != null && s_textures != null)
		{
			problem = null;
			return true;
		}

		if (s_assetsFailed)
		{
			problem = "the tablet's files could not be read earlier in this session";
			return false;
		}

		try
		{
			UplinkTabletData data = UplinkTabletData.ReadPacked(Resource("uplink_tablet.bin"));
			var textures = new Texture2D[3];
			textures[0] = LoadMain(TabletPrefix);
			textures[1] = LoadNormal(TabletPrefix);
			textures[2] = LoadPlain(TabletPrefix, "spec.jpg");
			s_mesh = BuildMesh(data);
			s_data = data;
			s_textures = textures;
			problem = null;
			return true;
		}
		catch (Exception ex)
		{
			s_assetsFailed = true;
			problem = $"the tablet's files could not be read: {ex.Message}";
			FireSupportPlugin.LogSource.LogError($"TSC Uplink tablet files could not be read; the original phone stays this session. {ex}");
			return false;
		}
	}

	private static Mesh BuildMesh(UplinkTabletData data)
	{
		int count = data.VertexCount;
		var vertices = new Vector3[count];
		var normals = new Vector3[count];
		var uv = new Vector2[count];
		for (int i = 0; i < count; i++)
		{
			vertices[i] = new Vector3(data.Positions[i * 3], data.Positions[i * 3 + 1], data.Positions[i * 3 + 2]);
			normals[i] = new Vector3(data.Normals[i * 3], data.Normals[i * 3 + 1], data.Normals[i * 3 + 2]);
			uv[i] = new Vector2(data.Uvs[i * 2], data.Uvs[i * 2 + 1]);
		}

		var mesh = new Mesh
		{
			name = TabletObjectName,
			indexFormat = IndexFormat.UInt16
		};
		mesh.vertices = vertices;
		mesh.normals = normals;
		mesh.uv = uv;
		mesh.SetIndices(data.Indices, MeshTopology.Triangles, 0, calculateBounds: false);
		mesh.RecalculateBounds();
		mesh.RecalculateTangents();
		mesh.UploadMeshData(markNoLongerReadable: true);
		return mesh;
	}

	internal static Material MaterialFor(Material source)
	{
		if (s_materials.TryGetValue(source, out Material material) && material != null)
		{
			return material;
		}

		// A copy of the old phone body's own material, so that the tablet is lit as the phone was.
		material = new Material(source)
		{
			name = "TSC Uplink Tablet"
		};
		SetTextureIfPresent(material, "_MainTex", s_textures[0]);
		SetTextureIfPresent(material, "_BumpMap", s_textures[1]);
		SetTextureIfPresent(material, "_SpecMap", s_textures[2]);
		material.mainTextureScale = Vector2.one;
		material.mainTextureOffset = Vector2.zero;
		s_materials[source] = material;
		return material;
	}

	internal static void SetTextureIfPresent(Material material, string property, Texture texture)
	{
		if (material.HasProperty(property))
		{
			material.SetTexture(property, texture);
		}
	}

	internal static Material FindBodyMaterial(Renderer renderer)
	{
		foreach (Material material in renderer.sharedMaterials)
		{
			if (material != null && material.name.IndexOf("PhoneBody", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return material;
			}
		}

		return null;
	}

	internal static void CopyRendererLook(Renderer from, Renderer to)
	{
		to.shadowCastingMode = from.shadowCastingMode;
		to.receiveShadows = from.receiveShadows;
		to.lightProbeUsage = from.lightProbeUsage;
		to.reflectionProbeUsage = from.reflectionProbeUsage;
		to.probeAnchor = from.probeAnchor;
		to.motionVectorGenerationMode = from.motionVectorGenerationMode;
		to.allowOcclusionWhenDynamic = from.allowOcclusionWhenDynamic;
		to.sortingLayerID = from.sortingLayerID;
		to.sortingOrder = from.sortingOrder;
	}

	/// <summary>Colour with the gloss in its alpha, from "{prefix}albedo.jpg" and "{prefix}gloss.jpg".</summary>
	internal static Texture2D LoadMain(string prefix)
	{
		Texture2D albedo = Decode(prefix + "albedo.jpg", linear: false);
		Texture2D gloss = Decode(prefix + "gloss.jpg", linear: true);
		try
		{
			if (albedo.width != gloss.width || albedo.height != gloss.height)
			{
				throw new InvalidDataException("the tablet's albedo and gloss pictures are not the same size");
			}

			// The game's specular shader reads the gloss from the main texture's alpha.
			Color32[] pixels = albedo.GetPixels32();
			Color32[] glossPixels = gloss.GetPixels32();
			for (int i = 0; i < pixels.Length; i++)
			{
				pixels[i].a = glossPixels[i].r;
			}

			var main = new Texture2D(albedo.width, albedo.height, TextureFormat.RGBA32, mipChain: true, linear: false)
			{
				name = "TSC Uplink " + prefix + "main",
				wrapMode = TextureWrapMode.Repeat,
				anisoLevel = 4
			};
			main.SetPixels32(pixels);
			main.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			return main;
		}
		finally
		{
			Object.Destroy(albedo);
			Object.Destroy(gloss);
		}
	}

	internal static Texture2D LoadNormal(string prefix)
	{
		Texture2D source = Decode(prefix + "normal.jpg", linear: true);
		try
		{
			// The game packs its normal maps with x in alpha and y in green (as EXO-7 does).
			Color32[] pixels = source.GetPixels32();
			for (int i = 0; i < pixels.Length; i++)
			{
				byte x = pixels[i].r;
				pixels[i] = new Color32(255, pixels[i].g, pixels[i].g, x);
			}

			var normal = new Texture2D(source.width, source.height, TextureFormat.RGBA32, mipChain: true, linear: true)
			{
				name = "TSC Uplink " + prefix + "normal",
				wrapMode = TextureWrapMode.Repeat,
				anisoLevel = 4
			};
			normal.SetPixels32(pixels);
			normal.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			return normal;
		}
		finally
		{
			Object.Destroy(source);
		}
	}

	internal static Texture2D LoadPlain(string prefix, string file)
	{
		Texture2D texture = Decode(prefix + file, linear: false);
		texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		return texture;
	}

	internal static Texture2D Decode(string file, bool linear)
	{
		var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear)
		{
			name = "TSC Uplink " + file,
			wrapMode = TextureWrapMode.Repeat,
			anisoLevel = 4
		};
		if (!texture.LoadImage(Resource(file), markNonReadable: false))
		{
			Object.Destroy(texture);
			throw new InvalidDataException("not a picture: " + file);
		}

		return texture;
	}

	internal static byte[] Resource(string file)
	{
		string name = ResourcePrefix + file;
		using Stream stream = typeof(UplinkTabletModel).Assembly.GetManifestResourceStream(name);
		if (stream == null)
		{
			throw new InvalidDataException("missing from the plugin: " + name);
		}

		using var memory = new MemoryStream();
		stream.CopyTo(memory);
		return memory.ToArray();
	}

	internal static Transform FindUnique(Transform root, string name)
	{
		if (root == null)
		{
			return null;
		}

		Transform found = null;
		foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
		{
			if (child.name != name)
			{
				continue;
			}

			if (found != null)
			{
				return null;
			}

			found = child;
		}

		return found;
	}

	internal static Transform DirectChild(Transform parent, string name)
	{
		Transform found = null;
		for (int i = 0; i < parent.childCount; i++)
		{
			Transform child = parent.GetChild(i);
			if (child.name != name)
			{
				continue;
			}

			if (found != null)
			{
				return null;
			}

			found = child;
		}

		return found;
	}

	private static bool IsPlain(Transform transform)
	{
		return Quaternion.Angle(transform.localRotation, Quaternion.identity) < 0.5f &&
		       (transform.localScale - Vector3.one).sqrMagnitude < 1e-6f;
	}

	private static float[] ToArray(Vector3 value) => new[] { value.x, value.y, value.z };

	private static void NoteOnce(string problem)
	{
		if (string.IsNullOrEmpty(problem) || !s_notedProblems.Add(problem))
		{
			return;
		}

		FireSupportPlugin.LogSource.LogWarning($"TSC Uplink shows the original phone: {problem}.");
	}
}

/// <summary>
/// Kept on the Uplink's "Phone" object: what the tablet changed, so that the change can be undone
/// (the setting "Uplink model" set back to Phone) and so that a pooled prefab is not changed twice.
/// </summary>
internal sealed class UplinkTabletState : MonoBehaviour
{
	private GameObject _body;
	private bool _bodyWasActive;
	private GameObject _home;
	private bool _homeWasActive;
	private MeshFilter _screenFilter;
	private Mesh _originalScreenMesh;
	private GameObject _tablet;
	private Mesh _picture;

	internal bool Applied { get; private set; }

	/// <summary>Where the tablet went on the old phone body (for the screen on the arm tablet, Uplink model "Wrist").</summary>
	internal UplinkTabletPlacement Placement { get; private set; }

	/// <summary>The hand-held tablet's object (null when the tablet is not on).</summary>
	internal GameObject TabletObject => _tablet;

	/// <summary>The old "Screen", which shows the TSC screen on the tablet's glass (null when the tablet is not on).</summary>
	internal Transform ScreenTransform => _screenFilter != null ? _screenFilter.transform : null;

	internal void Begin(GameObject body, GameObject home, MeshFilter screenFilter)
	{
		_body = body;
		_bodyWasActive = body.activeSelf;
		_home = home;
		_homeWasActive = home != null && home.activeSelf;
		_screenFilter = screenFilter;
		_originalScreenMesh = screenFilter.sharedMesh;
	}

	internal void Track(GameObject tablet)
	{
		_tablet = tablet;
	}

	internal void Finish(Mesh picture, UplinkTabletPlacement placement)
	{
		_picture = picture;
		Placement = placement;
		Applied = true;
		KeepOldPartsHidden();
	}

	/// <summary>The old body and its home picture stay off; the tablet and its picture stay on.</summary>
	internal void KeepOldPartsHidden()
	{
		if (_body != null && _body.activeSelf)
		{
			_body.SetActive(false);
		}

		if (_home != null && _home.activeSelf)
		{
			_home.SetActive(false);
		}

		if (_tablet != null && !_tablet.activeSelf)
		{
			_tablet.SetActive(true);
		}

		if (_screenFilter != null && _picture != null && _screenFilter.sharedMesh != _picture)
		{
			_screenFilter.sharedMesh = _picture;
		}
	}

	internal void Restore()
	{
		if (_screenFilter != null && _originalScreenMesh != null &&
		    (_screenFilter.sharedMesh == _picture || _screenFilter.sharedMesh == null))
		{
			_screenFilter.sharedMesh = _originalScreenMesh;
		}

		if (_body != null)
		{
			_body.SetActive(_bodyWasActive);
		}

		if (_home != null)
		{
			_home.SetActive(_homeWasActive);
		}

		if (_tablet != null)
		{
			_tablet.SetActive(false);
			Destroy(_tablet);
		}

		if (_picture != null)
		{
			Destroy(_picture);
		}

		_body = null;
		_home = null;
		_screenFilter = null;
		_originalScreenMesh = null;
		_tablet = null;
		_picture = null;
		Applied = false;
	}

	private void OnDestroy()
	{
		if (_picture != null)
		{
			Destroy(_picture);
			_picture = null;
		}
	}
}
