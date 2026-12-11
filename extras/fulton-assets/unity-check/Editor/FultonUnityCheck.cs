// Disposable Fulton check, run inside the Unity editor (menu TSC > Run Fulton Unity check;
// it also runs once automatically after the first import). For each prop it measures the
// FBX export (as Unity imports it) and the runtime JSON payload (built by the plugin's own
// FultonPropLibrary), writes Evidence/unity_check_report.json and renders four views of
// each to Evidence/views/*.png with Unity's renderer (back faces culled).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SamSWAT.FireSupport.ArysReloaded;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class FultonUnityCheck
{
	private static readonly string[] Assets = { "Kit", "Balloon", "Harness", "Yoke" };

	private static readonly Dictionary<string, string> AnchorNames = new()
	{
		["Kit"] = "LineOrigin",
		["Balloon"] = "LineAttach",
		["Harness"] = "LineAttach",
		["Yoke"] = "CatchPoint"
	};

	static FultonUnityCheck()
	{
		EditorApplication.delayCall += () =>
		{
			if (!File.Exists(Path.Combine(ProjectRoot, "Evidence", "unity_check_report.json")))
			{
				Run();
			}
		};
	}

	private static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

	[MenuItem("TSC/Run Fulton Unity check")]
	public static void Run()
	{
		string evidence = Path.Combine(ProjectRoot, "Evidence");
		string views = Path.Combine(evidence, "views");
		Directory.CreateDirectory(views);
		var log = new List<string>();
		var json = new StringBuilder();
		json.Append("{\n");
		Field(json, "unityVersion", Application.unityVersion);
		Field(json, "renderPipeline", UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null ? "Built-in" : UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.name);
		Field(json, "time", DateTime.UtcNow.ToString("o"));
		try
		{
			var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
			Camera main = Camera.main;
			if (main != null)
			{
				main.gameObject.SetActive(false);
			}

			var reference = GameObject.CreatePrimitive(PrimitiveType.Cube);
			reference.name = "Reference 1 m cube";
			reference.transform.position = new Vector3(-3f, 0.5f, 0f);

			SamSWAT.FireSupport.ArysReloaded.Fulton.FultonAddonPlugin.Directory = Path.Combine(ProjectRoot, "FultonPayload");
			var objects = new List<(string Source, string Asset, GameObject Go)>();
			json.Append("  \"fbx\": {\n");
			for (int i = 0; i < Assets.Length; i++)
			{
				string asset = Assets[i];
				var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/FultonFbx/Fulton_{asset}.fbx");
				string entry;
				if (prefab == null)
				{
					entry = "{\"error\": \"FBX not imported\"}";
				}
				else
				{
					var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
					go.name = "FBX " + asset;
					go.transform.position = new Vector3(i * 10f, 0f, 0f);
					objects.Add(("fbx", asset, go));
					entry = Describe(go, AnchorFbx(go, AnchorNames[asset]));
				}

				json.Append($"    \"{asset}\": {entry}{(i < Assets.Length - 1 ? "," : "")}\n");
			}

			json.Append("  },\n  \"payload\": {\n");
			for (int i = 0; i < Assets.Length; i++)
			{
				string asset = Assets[i];
				FultonPropInstance instance = FultonPropLibrary.Instantiate(asset, "PAYLOAD " + asset);
				string entry;
				if (instance == null)
				{
					entry = "{\"error\": \"FultonPropLibrary returned null (see Console)\"}";
				}
				else
				{
					instance.Root.transform.position = new Vector3(i * 10f, 0f, 20f);
					objects.Add(("payload", asset, instance.Root));
					entry = Describe(instance.Root, instance.Anchor(AnchorNames[asset]));
				}

				json.Append($"    \"{asset}\": {entry}{(i < Assets.Length - 1 ? "," : "")}\n");
			}

			json.Append("  },\n");
			reference.SetActive(false);
			RenderViews(objects, views, log);
			reference.SetActive(true);
			EditorSceneManager.SaveScene(scene, "Assets/FultonCheck.unity");
			Field(json, "scene", "Assets/FultonCheck.unity");
		}
		catch (Exception ex)
		{
			Field(json, "exception", ex.ToString());
			Debug.LogException(ex);
		}

		json.Append($"  \"log\": [{string.Join(", ", log.Select(Quote))}]\n}}\n");
		File.WriteAllText(Path.Combine(evidence, "unity_check_report.json"), json.ToString());
		Debug.Log("FULTON_UNITY_CHECK_DONE " + Path.Combine(evidence, "unity_check_report.json"));
	}

	private static Transform AnchorFbx(GameObject root, string anchor)
	{
		return root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "ANCHOR_" + anchor);
	}

	private static string Describe(GameObject root, Transform anchor)
	{
		Transform t = root.transform;
		var renderers = root.GetComponentsInChildren<Renderer>(true);
		Bounds local = default;
		bool first = true;
		int facing = 0;
		int reversed = 0;
		int triangles = 0;
		foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
		{
			Mesh mesh = filter.sharedMesh;
			if (mesh == null)
			{
				continue;
			}

			Matrix4x4 toRoot = t.worldToLocalMatrix * filter.transform.localToWorldMatrix;
			Vector3[] vertices = mesh.isReadable ? mesh.vertices : Array.Empty<Vector3>();
			foreach (Vector3 v in vertices)
			{
				Vector3 p = toRoot.MultiplyPoint3x4(v);
				if (first)
				{
					local = new Bounds(p, Vector3.zero);
					first = false;
				}
				else
				{
					local.Encapsulate(p);
				}
			}

			if (!mesh.isReadable)
			{
				continue;
			}

			Vector3[] normals = mesh.normals;
			for (int s = 0; s < mesh.subMeshCount; s++)
			{
				int[] tris = mesh.GetTriangles(s);
				for (int k = 0; k + 2 < tris.Length; k += 3)
				{
					Vector3 a = vertices[tris[k]];
					Vector3 b = vertices[tris[k + 1]];
					Vector3 c = vertices[tris[k + 2]];
					// Unity's front face is Cross(b - a, c - a); compare it with the stored normals.
					Vector3 cross = Vector3.Cross(b - a, c - a);
					Vector3 n = normals.Length == vertices.Length
						? normals[tris[k]] + normals[tris[k + 1]] + normals[tris[k + 2]]
						: cross;
					float dot = Vector3.Dot(cross, n);
					if (dot > 0f)
					{
						facing++;
					}
					else if (dot < 0f)
					{
						reversed++;
					}

					triangles++;
				}
			}
		}

		string anchorText = anchor == null ? "null" : Vec(t.InverseTransformPoint(anchor.position));
		var materialText = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct()
			.Select(m => $"{Quote(m.name)}: {{\"albedo\": {Quote(m.mainTexture != null ? m.mainTexture.name : "none")}, " +
			             $"\"normal\": {Quote(m.HasProperty("_BumpMap") && m.GetTexture("_BumpMap") != null ? m.GetTexture("_BumpMap").name : "none")}, " +
			             $"\"metallicGloss\": {Quote(m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") != null ? m.GetTexture("_MetallicGlossMap").name : "none")}, " +
			             $"\"keywords\": {Quote(string.Join(" ", m.shaderKeywords))}}}");
		var childRotations = root.GetComponentsInChildren<Transform>(true)
			.Where(c => c != t && c.GetComponent<MeshFilter>() != null)
			.Select(c => $"{Quote(c.name)}: {Vec(c.localEulerAngles)}")
			.Take(12);
		return "{" +
		       $"\"renderers\": {renderers.Length}, \"triangles\": {triangles}, " +
		       $"\"frontFacing\": {facing}, \"reversed\": {reversed}, " +
		       $"\"boundsMin\": {Vec(local.min)}, \"boundsMax\": {Vec(local.max)}, \"size\": {Vec(local.size)}, " +
		       $"\"anchor\": {anchorText}, \"rootEuler\": {Vec(t.localEulerAngles)}, \"rootScale\": {Vec(t.localScale)}, " +
		       $"\"meshChildEuler\": {{{string.Join(", ", childRotations)}}}, " +
		       $"\"materials\": {{{string.Join(", ", materialText)}}}" +
		       "}";
	}

	private static void RenderViews(List<(string Source, string Asset, GameObject Go)> objects, string folder, List<string> log)
	{
		var cameraObject = new GameObject("Fulton check camera");
		Camera camera = cameraObject.AddComponent<Camera>();
		camera.orthographic = true;
		camera.clearFlags = CameraClearFlags.SolidColor;
		camera.backgroundColor = new Color(0.2f, 0.21f, 0.22f);
		camera.nearClipPlane = 0.01f;
		camera.farClipPlane = 500f;
		const int size = 384;
		var target = new RenderTexture(size, size, 24) { antiAliasing = 4 };
		camera.targetTexture = target;
		var views = new (string Name, Vector3 Direction)[]
		{
			("front_from_plusZ", Vector3.forward),
			("side_from_plusX", Vector3.right),
			("three_quarter", new Vector3(1f, 0.6f, 1f).normalized),
			("top", Vector3.up)
		};
		foreach (var item in objects)
		{
			foreach (var other in objects)
			{
				other.Go.SetActive(ReferenceEquals(other.Go, item.Go));
			}

			Bounds bounds = WorldBounds(item.Go);
			float extent = Mathf.Max(bounds.size.magnitude, 0.1f);
			camera.orthographicSize = extent * 0.55f;
			for (int v = 0; v < views.Length; v++)
			{
				Vector3 direction = views[v].Direction;
				camera.transform.position = bounds.center + direction * extent * 3f;
				camera.transform.LookAt(bounds.center, direction == Vector3.up ? Vector3.forward : Vector3.up);
				camera.Render();
				RenderTexture.active = target;
				var image = new Texture2D(size, size, TextureFormat.RGB24, false);
				image.ReadPixels(new Rect(0, 0, size, size), 0, 0);
				image.Apply();
				RenderTexture.active = null;
				string file = Path.Combine(folder, $"{item.Source}_{item.Asset}_{v}_{views[v].Name}.png");
				File.WriteAllBytes(file, image.EncodeToPNG());
				UnityEngine.Object.DestroyImmediate(image);
				log.Add(Path.GetFileName(file));
			}
		}

		foreach (var other in objects)
		{
			other.Go.SetActive(true);
		}

		camera.targetTexture = null;
		UnityEngine.Object.DestroyImmediate(target);
		UnityEngine.Object.DestroyImmediate(cameraObject);
	}

	private static Bounds WorldBounds(GameObject go)
	{
		var renderers = go.GetComponentsInChildren<Renderer>(true);
		if (renderers.Length == 0)
		{
			return new Bounds(go.transform.position, Vector3.one);
		}

		Bounds bounds = renderers[0].bounds;
		foreach (Renderer renderer in renderers)
		{
			bounds.Encapsulate(renderer.bounds);
		}

		return bounds;
	}

	private static string Vec(Vector3 v) =>
		string.Format(CultureInfo.InvariantCulture, "[{0:0.###}, {1:0.###}, {2:0.###}]", v.x, v.y, v.z);

	private static string Quote(string s) =>
		"\"" + (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";

	private static void Field(StringBuilder json, string key, string value) =>
		json.Append($"  {Quote(key)}: {Quote(value)},\n");
}
