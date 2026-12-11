// Builds the Fulton kit's loot bundle (raidops/fulton_kit_loot.bundle) in the Unity project you
// already use for TSC's item bundles (the one that built raidops/uav_uplink_loot.bundle). Do not
// upgrade that project for this: the script only uses APIs Unity 2022.3 has.
//
//   1. Copy this Editor folder anywhere under the project's Assets folder.
//   2. Put Fulton_Kit.fbx and fulton_kit_albedo.jpg, fulton_kit_normal.png and fulton_kit_mask.png
//      in Assets/TSC/FultonKit (see README.md in this folder for where they come from).
//   3. Menu TSC > Fulton > 1. Make kit loot prefab, check the prefab (see README.md), then
//      TSC > Fulton > 2. Build kit loot bundle.
#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class TscFultonKitBundle
{
	private const string Folder = "Assets/TSC/FultonKit";
	private const string Model = Folder + "/Fulton_Kit.fbx";
	private const string Albedo = Folder + "/fulton_kit_albedo.jpg";
	private const string Normal = Folder + "/fulton_kit_normal.png";
	private const string Mask = Folder + "/fulton_kit_mask.png";
	private const string MaterialPath = Folder + "/fulton_kit.mat";
	private const string PrefabPath = Folder + "/fulton_kit_loot.prefab";
	public const string BundleName = "raidops/fulton_kit_loot.bundle";
	private const string OutputFolder = "Build/TscFultonKit";

	[MenuItem("TSC/Fulton/1. Make kit loot prefab")]
	public static void MakePrefab()
	{
		foreach (string required in new[] { Model, Albedo, Normal, Mask })
		{
			if (!File.Exists(required))
			{
				EditorUtility.DisplayDialog("Fulton kit", $"Missing {required}. See README.md next to this script.", "OK");
				return;
			}
		}

		// Texture roles: the normal map as a normal map, the metallic (R) / smoothness (A) mask as linear data.
		var normalImporter = (TextureImporter)AssetImporter.GetAtPath(Normal);
		normalImporter.textureType = TextureImporterType.NormalMap;
		normalImporter.SaveAndReimport();
		var maskImporter = (TextureImporter)AssetImporter.GetAtPath(Mask);
		maskImporter.sRGBTexture = false;
		maskImporter.alphaSource = TextureImporterAlphaSource.FromInput;
		maskImporter.SaveAndReimport();

		var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
		if (material == null)
		{
			material = new Material(Shader.Find("Standard")) { name = "fulton_kit" };
			AssetDatabase.CreateAsset(material, MaterialPath);
		}

		material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Albedo);
		material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Normal));
		material.EnableKeyword("_NORMALMAP");
		material.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Mask));
		material.SetFloat("_GlossMapScale", 1f);
		material.EnableKeyword("_METALLICGLOSSMAP");
		EditorUtility.SetDirty(material);

		var model = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
		var root = new GameObject("fulton_kit_loot");
		var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
		instance.transform.SetParent(root.transform, false);
		PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
		Bounds bounds = default;
		bool any = false;
		foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
		{
			renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
			if (!any)
			{
				bounds = renderer.bounds;
				any = true;
			}
			else
			{
				bounds.Encapsulate(renderer.bounds);
			}
		}

		// The exported anchors (ANCHOR_*) are only for the plugin; the loot prefab needs the model.
		foreach (Transform child in root.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("ANCHOR_")).ToArray())
		{
			Object.DestroyImmediate(child.gameObject);
		}

		// One box around the closed kit, resting on the ground at the model's origin.
		var collider = root.AddComponent<BoxCollider>();
		collider.center = root.transform.InverseTransformPoint(bounds.center);
		collider.size = bounds.size;
		PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
		Object.DestroyImmediate(root);
		AssetImporter.GetAtPath(PrefabPath).SetAssetBundleNameAndVariant(BundleName, string.Empty);
		AssetDatabase.SaveAssets();
		Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
		Debug.Log($"TSC Fulton kit prefab written to {PrefabPath} (bundle {BundleName}). Compare it with your Uplink loot prefab before building.");
	}

	[MenuItem("TSC/Fulton/2. Build kit loot bundle")]
	public static void BuildBundle()
	{
		if (!File.Exists(PrefabPath))
		{
			EditorUtility.DisplayDialog("Fulton kit", "Make the prefab first (TSC > Fulton > 1).", "OK");
			return;
		}

		Directory.CreateDirectory(OutputFolder);
		var build = new AssetBundleBuild { assetBundleName = BundleName, assetNames = new[] { PrefabPath } };
		BuildPipeline.BuildAssetBundles(OutputFolder, new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression,
			BuildTarget.StandaloneWindows64);
		string bundle = Path.Combine(OutputFolder, BundleName);
		Debug.Log($"TSC Fulton kit bundle built: {Path.GetFullPath(bundle)}. Copy it to " +
		          "user/mods/Tylevo.TacticalServicesControl/bundles/raidops/fulton_kit_loot.bundle.");
		EditorUtility.RevealInFinder(bundle);
	}
}
#endif
