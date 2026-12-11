using System;
using System.Collections.Generic;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The inspect window shows the EXO-7 tablet in place of the old phone: for the hand-held TSC Uplink when the setting
/// "Uplink model" is Tablet, and always with its straps for the TSC Wrist Uplink. The inspect model (uav_uplink_loot.bundle) is one object, "PowerButton", with
/// the phone body, its buttons and its screen. The tablet goes where the hand-held tablet goes on the same phone body
/// (UplinkTabletFit), and the old phone is not drawn. When the window lets the model go back to the game's pool, the
/// old phone comes back and the tablet goes away, so no other use of the pooled model sees the change.
/// </summary>
internal static class UplinkInspectTablet
{
	internal const string ObjectName = "TSC Uplink Tablet (inspect)";

	/// <summary>The plane of the old screen in the inspect model, if the model does not show it.</summary>
	private const float DefaultScreenZ = 0.004607765f;

	private static readonly HashSet<string> s_noted = new(StringComparer.Ordinal);
	private static readonly Dictionary<Material, Material> s_strapMaterials = new();

	internal static void Apply(GameObject item, bool strapped)
	{
		try
		{
			if (item == null || (!strapped && UplinkTabletModel.Style == UplinkModelStyle.Phone))
			{
				return;
			}

			Transform root = item.transform;
			if (UplinkTabletModel.DirectChild(root, ObjectName) != null)
			{
				return;
			}

			Transform body = UplinkTabletModel.DirectChild(root, UplinkTabletModel.BodyName);
			MeshFilter filter = body != null ? body.GetComponent<MeshFilter>() : null;
			MeshRenderer bodyRenderer = body != null ? body.GetComponent<MeshRenderer>() : null;
			if (filter == null || filter.sharedMesh == null || bodyRenderer == null)
			{
				NoteOnce($"the inspect model has no single '{UplinkTabletModel.BodyName}' with a mesh");
				return;
			}

			Material source = UplinkTabletModel.FindBodyMaterial(bodyRenderer);
			if (source == null)
			{
				NoteOnce("the inspect model has no 'PhoneBody' material to copy");
				return;
			}

			string problem;
			if (strapped ? !UplinkArmTabletController.EnsureArmAssets(out problem) : !UplinkTabletModel.EnsureAssets(out problem))
			{
				NoteOnce(problem);
				return;
			}

			Mesh mesh = filter.sharedMesh;
			Bounds bounds = mesh.bounds;
			if (!UplinkTabletFit.TryFit(
				    new[] { bounds.min.x, bounds.min.y, bounds.min.z },
				    new[] { bounds.max.x, bounds.max.y, bounds.max.z },
				    ScreenZ(mesh),
				    UplinkTabletModel.DeviceData,
				    out UplinkTabletPlacement placement,
				    out problem))
			{
				NoteOnce(problem);
				return;
			}

			var tablet = new GameObject(ObjectName) { layer = body.gameObject.layer };
			Transform t = tablet.transform;
			t.SetParent(root, false);
			t.localPosition = body.localPosition +
			                  body.localRotation * Vector3.Scale(body.localScale, new Vector3(placement.X, placement.Y, placement.Z));
			t.localRotation = body.localRotation *
			                  new Quaternion(UplinkTabletFit.TurnX, UplinkTabletFit.TurnY, UplinkTabletFit.TurnZ, UplinkTabletFit.TurnW);
			t.localScale = body.localScale * placement.Scale;
			tablet.AddComponent<MeshFilter>().sharedMesh = UplinkTabletModel.DeviceMesh;
			MeshRenderer renderer = tablet.AddComponent<MeshRenderer>();
			renderer.sharedMaterial = UplinkTabletModel.MaterialFor(source);
			UplinkTabletModel.CopyRendererLook(bodyRenderer, renderer);
			if (strapped)
			{
				// The straps in their own shape: in the tablet's space, as the device mesh.
				var straps = new GameObject("Straps") { layer = tablet.layer };
				straps.transform.SetParent(t, false);
				straps.AddComponent<MeshFilter>().sharedMesh = UplinkArmTabletController.OriginalStraps();
				MeshRenderer strapRenderer = straps.AddComponent<MeshRenderer>();
				strapRenderer.sharedMaterial = StrapMaterialFor(source);
				UplinkTabletModel.CopyRendererLook(bodyRenderer, strapRenderer);
			}

			bodyRenderer.enabled = false;
			tablet.AddComponent<UplinkInspectTabletCleanup>().Body = bodyRenderer;
			if (s_noted.Add("made"))
			{
				FireSupportPlugin.LogSource.LogInfo($"TSC Uplink inspect view shows the EXO-7 tablet ({placement.Scale:F2} times its real size).");
			}
		}
		catch (Exception ex)
		{
			NoteOnce($"the inspect tablet could not be made: {ex.Message}");
		}
	}

	/// <summary>A copy of the old phone body's material with the straps' textures.</summary>
	private static Material StrapMaterialFor(Material source)
	{
		if (s_strapMaterials.TryGetValue(source, out Material material) && material != null)
		{
			return material;
		}

		Texture2D[] textures = UplinkArmTabletController.StrapTextures;
		material = new Material(source) { name = "TSC Uplink Straps" };
		UplinkTabletModel.SetTextureIfPresent(material, "_MainTex", textures[0]);
		UplinkTabletModel.SetTextureIfPresent(material, "_BumpMap", textures[1]);
		UplinkTabletModel.SetTextureIfPresent(material, "_SpecMap", textures[2]);
		material.mainTextureScale = Vector2.one;
		material.mainTextureOffset = Vector2.zero;
		s_strapMaterials[source] = material;
		return material;
	}

	/// <summary>The old screen is the model's smallest part (one rectangle): its plane is where the tablet's glass goes.</summary>
	private static float ScreenZ(Mesh mesh)
	{
		int smallest = -1;
		int fewest = int.MaxValue;
		for (int i = 0; i < mesh.subMeshCount; i++)
		{
			int count = mesh.GetSubMesh(i).indexCount;
			if (count < fewest)
			{
				fewest = count;
				smallest = i;
			}
		}

		return mesh.subMeshCount > 1 && smallest >= 0 && fewest <= 6
			? mesh.GetSubMesh(smallest).bounds.center.z
			: DefaultScreenZ;
	}

	private static void NoteOnce(string problem)
	{
		if (!string.IsNullOrEmpty(problem) && s_noted.Add(problem))
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Uplink inspect view shows the original phone: {problem}.");
		}
	}
}

/// <summary>Puts the old phone back and removes the inspect tablet when the inspect model is put away.</summary>
internal sealed class UplinkInspectTabletCleanup : MonoBehaviour
{
	internal Renderer Body;

	private void OnDisable()
	{
		if (Body != null)
		{
			Body.enabled = true;
		}

		Body = null;
		Destroy(gameObject);
	}
}
