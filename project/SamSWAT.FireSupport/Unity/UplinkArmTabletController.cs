using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The TSC Wrist Uplink: while it is in a special slot, the EXO-7 tablet with its straps stays on your
/// first-person left forearm. The straps are shaped to the arm of your outfit (UplinkArmFit) from the
/// arm mesh in its bind pose; the fit runs on a worker thread, once per outfit mesh, and is kept for the session.
/// The tablet follows the arm's own visibility. While the Uplink is in your hands for a normal Uplink session, your
/// wrist comes up (UplinkWristRaise) and the TSC screen moves from the hand-held tablet onto this tablet's glass; in
/// the other sessions the Uplink is in your hands as the tablet and this one hides.
/// </summary>
internal sealed class UplinkArmTabletController : MonoBehaviour
{
	internal const string ObjectName = "TSC Arm Tablet";
	private const string ForearmBone = "Base HumanLForearm1";
	private const string StrapPrefix = "uplink_straps_";
	private const float CheckSeconds = 0.5f;
	private static readonly string[] ArmBones =
	{
		"Base HumanLForearm1", "Base HumanLForearm2", "Base HumanLForearm3", "Base HumanLPalm"
	};

	// The look values of the old phone body's material (PhoneBody_m in the Uplink bundle). It uses the same shader as
	// the arms, and the tablet in the hands is a copy of it: with these values the tablet on the arm looks the same.
	private const string SkinnedKeyword = "SKINNEDMESHMATERIAL";
	private static readonly (string Property, float Value)[] PhoneFloats =
	{
		("_Specularness", 0.17f), ("_Glossness", 1.97f), ("_Glossiness", 0.4472136f), ("_SkinnedMeshMaterial", 0f)
	};
	private static readonly (string Property, Color Value)[] PhoneColors =
	{
		("_SpecColor", new Color(0.5f, 0.5f, 0.5f, 1f)),
		("_ReflectColor", new Color(0f, 0f, 0f, 0.5f)),
		("_DefVals", new Color(1f, 0.7f, 0f, 0f)),
		("_Temperature", new Color(0.1f, 0.2f, 0.28f, 0f))
	};

	private static UplinkStrapData s_straps;
	private static Mesh s_originalStraps;
	private static Texture2D[] s_strapTextures;
	private static bool s_strapsFailed;
	private static readonly Dictionary<int, Fitted> s_fits = new();
	private static readonly HashSet<int> s_failedMeshes = new();
	private static readonly HashSet<string> s_noted = new(StringComparer.Ordinal);

	private float _nextCheck;
	private Fitting _fitting;
	private Attached _attached;

	/// <summary>The arm's own rest turn of the twist bones and the palm (from the bind pose), for the raised wrist.</summary>
	internal struct RestPose
	{
		public bool Valid;
		public Quaternion Twist1;
		public Quaternion Twist2;
		public Quaternion Palm;

		/// <summary>The palm's turn against the forearm bone when the twist bones and the palm are at rest.</summary>
		public Quaternion Hand => Valid ? Twist1 * Twist2 * Palm : Quaternion.identity;
	}

	private sealed class Fitted
	{
		public UplinkArmPlacement Placement;
		public Mesh Straps;
		public RestPose Rest;
	}

	private sealed class Fitting
	{
		public int MeshId;
		public string MeshName;
		public RestPose Rest;
		public System.Threading.Tasks.Task<UplinkArmPlacement> Task;
	}

	private sealed class Attached
	{
		public GameObject Root;
		public SkinnedMeshRenderer Arm;
		public int MeshId;
		public Renderer[] Renderers;
		public Material[] Materials;
	}

	/// <summary>The tablet now on your arm (null when there is none): for the arm raise and the screen.</summary>
	internal static Transform Current { get; private set; }

	internal static UplinkArmPlacement CurrentPlacement { get; private set; }

	internal static RestPose CurrentRest { get; private set; }

	// The TSC screen, taken from the hand-held tablet onto this tablet's glass while the wrist is up.
	private Transform _screen;
	private Transform _screenHome;
	private Vector3 _screenPosition;
	private Quaternion _screenRotation;
	private Vector3 _screenScale;
	private Renderer[] _handheld = Array.Empty<Renderer>();
	private bool[] _handheldOff = Array.Empty<bool>();

	// Checks for the log: some time after the tablet goes on, and when the wrist is up.
	private float _reportAt = -1f;
	private float _wristReportAt = -1f;
	private bool _wristReported;

	private void Update()
	{
		try
		{
			FinishFitting();
			if (Time.unscaledTime < _nextCheck)
			{
				return;
			}

			_nextCheck = Time.unscaledTime + CheckSeconds;
			Check();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError($"TSC arm tablet stopped for this session after an error. {ex}");
			Detach();
			enabled = false;
		}
	}

	private void LateUpdate()
	{
		if (_attached == null)
		{
			return;
		}

		if (_attached.Root == null || _attached.Arm == null)
		{
			Detach();
			return;
		}

		// The tablet shows when the arm shows (and casts only a shadow when the arm does so). While the Uplink is in
		// the hands it shows only when the wrist is up.
		SkinnedMeshRenderer arm = _attached.Arm;
		bool visible = arm.enabled && arm.gameObject.activeInHierarchy && !arm.forceRenderingOff &&
		               (!UplinkInHands() || UplinkWristRaise.Up);
		ShadowCastingMode shadows = arm.shadowCastingMode;
		foreach (Renderer renderer in _attached.Renderers)
		{
			if (renderer == null)
			{
				continue;
			}

			if (renderer.forceRenderingOff == visible)
			{
				renderer.forceRenderingOff = !visible;
			}

			if (renderer.shadowCastingMode != shadows)
			{
				renderer.shadowCastingMode = shadows;
			}
		}

		UpdateWristScreen();
		ReportWhenDue();
	}

	private void OnDestroy()
	{
		Detach();
	}

	private static bool UplinkInHands()
	{
		return Singleton<GameWorld>.Instance?.MainPlayer?.HandsController is UavDeviceController;
	}

	private void Check()
	{
		Player player = Singleton<GameWorld>.Instance?.MainPlayer;
		bool wanted = player != null && UavDeviceInventory.FindWornWristUplink(player) != null;
		SkinnedMeshRenderer arm = wanted ? FindArm(player) : null;
		if (arm == null)
		{
			Detach();
			return;
		}

		int meshId = arm.sharedMesh.GetInstanceID();
		if (_attached != null && _attached.Arm == arm && _attached.MeshId == meshId && _attached.Root != null)
		{
			return;
		}

		Detach();
		if (s_fits.TryGetValue(meshId, out Fitted fitted))
		{
			Attach(arm, meshId, fitted);
			return;
		}

		if (_fitting != null || s_failedMeshes.Contains(meshId))
		{
			return;
		}

		StartFitting(arm, meshId);
	}

	/// <summary>The first-person arm renderer with the most detail that is skinned to the left forearm.</summary>
	private static SkinnedMeshRenderer FindArm(Player player)
	{
		if (player.PlayerBody?.BodySkins == null ||
		    !player.PlayerBody.BodySkins.TryGetValue(EBodyModelPart.Hands, out EFT.Visual.LoddedSkin handsSkin) ||
		    handsSkin == null)
		{
			return null;
		}

		SkinnedMeshRenderer best = null;
		foreach (Renderer renderer in handsSkin.GetRenderers())
		{
			if (renderer is not SkinnedMeshRenderer skinned || skinned == null || skinned.sharedMesh == null ||
			    FindBone(skinned, ForearmBone) == null)
			{
				continue;
			}

			if (best == null || skinned.sharedMesh.vertexCount > best.sharedMesh.vertexCount)
			{
				best = skinned;
			}
		}

		return best;
	}

	private static Transform FindBone(SkinnedMeshRenderer renderer, string name)
	{
		Transform[] bones = renderer.bones;
		if (bones == null)
		{
			return null;
		}

		foreach (Transform bone in bones)
		{
			if (bone != null && bone.name == name)
			{
				return bone;
			}
		}

		return null;
	}

	private void StartFitting(SkinnedMeshRenderer arm, int meshId)
	{
		if (!EnsureArmAssets(out string problem))
		{
			NoteOnce(problem);
			s_failedMeshes.Add(meshId);
			return;
		}

		float[] points = ArmPoints(arm, out string why);
		if (points == null)
		{
			// The tablet still goes on the arm; its straps keep the shape they were made with.
			NoteOnce($"the arm mesh {arm.sharedMesh.name} could not be measured ({why}); the straps keep their own shape");
			points = Array.Empty<float>();
		}

		UplinkTabletData device = UplinkTabletModel.DeviceData;
		UplinkStrapData straps = s_straps;
		_fitting = new Fitting
		{
			MeshId = meshId,
			MeshName = arm.sharedMesh.name,
			Rest = RestOf(arm),
			Task = System.Threading.Tasks.Task.Run(() => UplinkArmFit.Fit(device, straps, points))
		};
	}

	private void FinishFitting()
	{
		if (_fitting == null || !_fitting.Task.IsCompleted)
		{
			return;
		}

		Fitting done = _fitting;
		_fitting = null;
		if (done.Task.IsFaulted || done.Task.IsCanceled)
		{
			s_failedMeshes.Add(done.MeshId);
			FireSupportPlugin.LogSource.LogWarning(
				$"TSC arm tablet: the strap fit failed for the arm mesh {done.MeshName}; no arm tablet on this outfit. {done.Task.Exception?.GetBaseException()}");
			return;
		}

		UplinkArmPlacement placement = done.Task.Result;
		s_fits[done.MeshId] = new Fitted
		{
			Placement = placement,
			Straps = BuildStrapMesh(placement.StrapPositions, "TSC Arm Tablet Straps"),
			Rest = done.Rest
		};
		FireSupportPlugin.LogSource.LogInfo(
			$"TSC arm tablet fitted to the arm mesh {done.MeshName}: {placement.Scale:F2} times real size, tilt {placement.TiltDegrees:F1} degrees, " +
			$"lift {placement.LiftMetres * 1000f:F1} mm, {placement.StrapsShaped} of 2 straps shaped" +
			(string.IsNullOrEmpty(placement.Notes) ? "." : $" ({placement.Notes})."));
		_nextCheck = 0f;
	}

	/// <summary>The arm mesh's vertices on the left forearm and hand, in the forearm bone's space (bind pose).</summary>
	private static float[] ArmPoints(SkinnedMeshRenderer arm, out string why)
	{
		Mesh mesh = arm.sharedMesh;
		if (!mesh.isReadable)
		{
			why = "the mesh cannot be read";
			return null;
		}

		Transform[] bones = arm.bones;
		Matrix4x4[] bindposes = mesh.bindposes;
		BoneWeight[] weights = mesh.boneWeights;
		Vector3[] vertices = mesh.vertices;
		if (bones == null || bones.Length != bindposes.Length || weights.Length != vertices.Length)
		{
			why = $"{bindposes.Length} bind poses, {bones?.Length ?? 0} bones, {weights.Length} weights for {vertices.Length} vertices";
			return null;
		}

		var armBone = new bool[bones.Length];
		int forearm = -1;
		for (int i = 0; i < bones.Length; i++)
		{
			string name = bones[i] == null ? null : bones[i].name;
			armBone[i] = Array.IndexOf(ArmBones, name) >= 0;
			if (name == ForearmBone)
			{
				forearm = i;
			}
		}

		if (forearm < 0)
		{
			why = "no forearm bone";
			return null;
		}

		Matrix4x4 toForearm = bindposes[forearm];
		var points = new List<float>(vertices.Length / 2);
		for (int i = 0; i < vertices.Length; i++)
		{
			BoneWeight w = weights[i];
			float share = Share(armBone, w.boneIndex0, w.weight0) + Share(armBone, w.boneIndex1, w.weight1) +
			              Share(armBone, w.boneIndex2, w.weight2) + Share(armBone, w.boneIndex3, w.weight3);
			if (share <= 0.3f)
			{
				continue;
			}

			Vector3 p = toForearm.MultiplyPoint3x4(vertices[i]);
			points.Add(p.x);
			points.Add(p.y);
			points.Add(p.z);
		}

		why = null;
		return points.ToArray();
	}

	private static float Share(bool[] armBone, int index, float weight)
	{
		return index >= 0 && index < armBone.Length && armBone[index] ? weight : 0f;
	}

	/// <summary>The straps in their own shape (as made, round the EXO-7 arm), made once: for the inspect window.</summary>
	internal static Mesh OriginalStraps()
	{
		if (s_originalStraps == null && s_straps != null)
		{
			s_originalStraps = BuildStrapMesh(s_straps.Positions, "TSC Uplink Straps");
		}

		return s_originalStraps;
	}

	internal static Texture2D[] StrapTextures => s_strapTextures;

	private static Mesh BuildStrapMesh(float[] positions, string name)
	{
		UplinkStrapData straps = s_straps;
		int n = straps.VertexCount;
		var vertices = new Vector3[n];
		var normals = new Vector3[n];
		var uv = new Vector2[n];
		for (int i = 0; i < n; i++)
		{
			vertices[i] = new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
			normals[i] = new Vector3(straps.Normals[i * 3], straps.Normals[i * 3 + 1], straps.Normals[i * 3 + 2]);
			uv[i] = new Vector2(straps.Uvs[i * 2], straps.Uvs[i * 2 + 1]);
		}

		var mesh = new Mesh
		{
			name = name,
			indexFormat = IndexFormat.UInt32
		};
		mesh.vertices = vertices;
		mesh.normals = normals;
		mesh.uv = uv;
		mesh.SetIndices(straps.Indices, MeshTopology.Triangles, 0, calculateBounds: false);
		mesh.RecalculateBounds();
		mesh.RecalculateTangents();
		mesh.UploadMeshData(markNoLongerReadable: true);
		return mesh;
	}

	private void Attach(SkinnedMeshRenderer arm, int meshId, Fitted fitted)
	{
		Transform bone = FindBone(arm, ForearmBone);
		Material source = arm.sharedMaterial;
		if (bone == null || source == null || fitted.Straps == null || UplinkTabletModel.DeviceMesh == null)
		{
			NoteOnce("the arm has no forearm bone or material for the tablet");
			return;
		}

		Material device = CopyOf(source, "TSC Arm Tablet Device", UplinkTabletModel.DeviceTextures);
		Material straps = CopyOf(source, "TSC Arm Tablet Straps", s_strapTextures);
		var root = new GameObject(ObjectName) { layer = arm.gameObject.layer };
		Transform t = root.transform;
		t.SetParent(bone, false);
		UplinkArmPlacement p = fitted.Placement;
		t.localPosition = new Vector3(p.PositionX, p.PositionY, p.PositionZ);
		t.localRotation = new Quaternion(p.TurnX, p.TurnY, p.TurnZ, p.TurnW);
		t.localScale = Vector3.one * p.Scale;
		Renderer deviceRenderer = Part(root, "Device", UplinkTabletModel.DeviceMesh, device, arm);
		Renderer strapRenderer = Part(root, "Straps", fitted.Straps, straps, arm);
		_attached = new Attached
		{
			Root = root,
			Arm = arm,
			MeshId = meshId,
			Renderers = new[] { deviceRenderer, strapRenderer },
			Materials = new[] { device, straps }
		};
		Current = t;
		CurrentPlacement = p;
		CurrentRest = fitted.Rest;
		_reportAt = Time.unscaledTime + 3f;
		_wristReported = false;
		_wristReportAt = -1f;
		if (s_noted.Add("attached " + arm.sharedMesh.name))
		{
			FireSupportPlugin.LogSource.LogInfo($"TSC arm tablet is on your left forearm (arm mesh {arm.sharedMesh.name}).");
		}
	}

	private static Renderer Part(GameObject root, string name, Mesh mesh, Material material, Renderer arm)
	{
		var part = new GameObject(name) { layer = root.layer };
		part.transform.SetParent(root.transform, false);
		part.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer renderer = part.AddComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		UplinkTabletModel.CopyRendererLook(arm, renderer);
		return renderer;
	}

	/// <summary>
	/// A copy of the arm's own material: the shader and the stencil value of the arm, so that the tablet is drawn as a
	/// part of the arm. It gets the tablet's textures and the look values of the old phone body, so that it looks as the
	/// tablet in the hands does. The arm is a skinned mesh and the tablet is not, so the skinned-mesh setting goes off.
	/// </summary>
	private static Material CopyOf(Material source, string name, Texture2D[] textures)
	{
		var material = new Material(source) { name = name };
		UplinkTabletModel.SetTextureIfPresent(material, "_MainTex", textures[0]);
		UplinkTabletModel.SetTextureIfPresent(material, "_BumpMap", textures[1]);
		UplinkTabletModel.SetTextureIfPresent(material, "_SpecMap", textures[2]);
		material.mainTextureScale = Vector2.one;
		material.mainTextureOffset = Vector2.zero;
		foreach ((string property, float value) in PhoneFloats)
		{
			if (material.HasProperty(property))
			{
				material.SetFloat(property, value);
			}
		}

		foreach ((string property, Color value) in PhoneColors)
		{
			if (material.HasProperty(property))
			{
				material.SetColor(property, value);
			}
		}

		material.DisableKeyword(SkinnedKeyword);
		return material;
	}

	private void Detach()
	{
		ReturnScreen();
		if (_attached == null)
		{
			return;
		}

		if (_attached.Root != null)
		{
			Object.Destroy(_attached.Root);
		}

		foreach (Material material in _attached.Materials)
		{
			if (material != null)
			{
				Object.Destroy(material);
			}
		}

		_attached = null;
		Current = null;
		CurrentPlacement = null;
		CurrentRest = default;
		_reportAt = -1f;
		_wristReportAt = -1f;
	}

	/// <summary>
	/// While the wrist is up, the old "Screen" of the Uplink in your hands (with TSC's screen layers on it) moves onto
	/// this tablet's glass, upright, and the hand-held tablet hides. When the wrist goes down it goes back. If its phone
	/// is gone by then, the screen goes with it.
	/// </summary>
	private void UpdateWristScreen()
	{
		if (_attached == null || _attached.Root == null || !UplinkWristRaise.Up)
		{
			ReturnScreen();
			return;
		}

		if (_screen != null)
		{
			if (_screenHome == null)
			{
				Object.Destroy(_screen.gameObject);
				ReturnScreen();
			}

			return;
		}

		if (Singleton<GameWorld>.Instance?.MainPlayer?.HandsController is not UavDeviceController controller ||
		    controller.PhoneAnimator == null)
		{
			return;
		}

		UplinkTabletState state = UplinkTabletModel.StateUnder(controller.PhoneAnimator.transform);
		Transform screen = state != null && state.Applied ? state.ScreenTransform : null;
		if (screen == null)
		{
			NoteOnce("the Uplink in your hands has no tablet screen to put on the arm");
			return;
		}

		UplinkTabletPlacement placement = state.Placement;
		_screenHome = screen.parent;
		_screenPosition = screen.localPosition;
		_screenRotation = screen.localRotation;
		_screenScale = screen.localScale;
		screen.SetParent(_attached.Root.transform, false);
		screen.localPosition = UplinkWristRaise.ToU(UplinkWristMath.ScreenPosition(placement.X, placement.Y, placement.Z, placement.Scale));
		screen.localRotation = UplinkWristRaise.ToU(UplinkWristMath.ScreenTurn);
		screen.localScale = Vector3.one * UplinkWristMath.ScreenScale(placement.Scale);
		_screen = screen;

		GameObject handheld = state.TabletObject;
		_handheld = handheld != null ? handheld.GetComponentsInChildren<Renderer>(true) : Array.Empty<Renderer>();
		_handheldOff = new bool[_handheld.Length];
		for (int i = 0; i < _handheld.Length; i++)
		{
			_handheldOff[i] = _handheld[i].forceRenderingOff;
			_handheld[i].forceRenderingOff = true;
		}

		if (s_noted.Add("screen on the arm"))
		{
			FireSupportPlugin.LogSource.LogInfo("TSC wrist: the TSC screen is on the arm tablet; the hand-held tablet hides while the wrist is up.");
		}
	}

	private void ReturnScreen()
	{
		if (_screen != null && _screenHome != null)
		{
			_screen.SetParent(_screenHome, false);
			_screen.localPosition = _screenPosition;
			_screen.localRotation = _screenRotation;
			_screen.localScale = _screenScale;
		}

		for (int i = 0; i < _handheld.Length; i++)
		{
			if (_handheld[i] != null)
			{
				_handheld[i].forceRenderingOff = _handheldOff[i];
			}
		}

		_screen = null;
		_screenHome = null;
		_handheld = Array.Empty<Renderer>();
		_handheldOff = Array.Empty<bool>();
	}

	private void ReportWhenDue()
	{
		if (_attached == null)
		{
			return;
		}

		if (!_wristReported && _wristReportAt < 0f && UplinkWristRaise.Weight >= 0.999f)
		{
			_wristReportAt = Time.unscaledTime + 0.5f;
		}

		if (_reportAt > 0f && Time.unscaledTime >= _reportAt)
		{
			_reportAt = -1f;
			Report("3 s after it went on");
		}

		if (_wristReportAt > 0f && Time.unscaledTime >= _wristReportAt)
		{
			_wristReportAt = -1f;
			_wristReported = true;
			Report(UplinkWristRaise.Up ? "wrist up" : "after the wrist went down");
		}
	}

	/// <summary>One line in the log: is the tablet drawn, where is it from the camera, and does its glass face it.</summary>
	private void Report(string when)
	{
		try
		{
			Transform root = _attached.Root.transform;
			Camera camera = CameraManager.Instance?.Camera;
			if (camera == null)
			{
				camera = Camera.main;
			}

			string hands = Singleton<GameWorld>.Instance?.MainPlayer?.HandsController?.GetType().Name ?? "nothing";
			string place = "no camera";
			if (camera != null)
			{
				Vector3 toCamera = camera.transform.position - root.position;
				float angle = Vector3.Angle(root.rotation * Vector3.back, toCamera);
				Vector3 viewport = camera.WorldToViewportPoint(root.position);
				bool inView = viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
				place = $"{toCamera.magnitude:F2} m from the camera, in view {inView} ({viewport.x:F2}, {viewport.y:F2}), " +
				        $"glass {(angle < 90f ? "toward" : "away from")} the camera ({angle:F0} degrees), " +
				        $"camera draws its layer {(camera.cullingMask & (1 << root.gameObject.layer)) != 0}";
			}

			Renderer device = _attached.Renderers[0];
			Renderer straps = _attached.Renderers[1];
			SkinnedMeshRenderer arm = _attached.Arm;
			FireSupportPlugin.LogSource.LogInfo(
				$"TSC arm tablet check ({when}): hands hold {hands}; tablet active {root.gameObject.activeInHierarchy}, {place}; " +
				$"device drawn {device.isVisible} (off {device.forceRenderingOff}), straps drawn {straps.isVisible}; " +
				$"arm drawn {arm.isVisible} (on {arm.enabled}, off {arm.forceRenderingOff}); size {root.lossyScale.x:F2}; " +
				$"TSC screen on the arm {_screen != null}.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC arm tablet check failed: {ex.Message}");
		}
	}

	/// <summary>The rest turn of the forearm's twist bones and the palm, each against its parent, from the bind pose.</summary>
	private static RestPose RestOf(SkinnedMeshRenderer arm)
	{
		Transform[] bones = arm.bones;
		Matrix4x4[] bindposes = arm.sharedMesh.bindposes;
		int forearm = IndexOf(bones, ArmBones[0]);
		int twist1 = IndexOf(bones, ArmBones[1]);
		int twist2 = IndexOf(bones, ArmBones[2]);
		int palm = IndexOf(bones, ArmBones[3]);
		if (forearm < 0 || twist1 < 0 || twist2 < 0 || palm < 0 || bones.Length != bindposes.Length ||
		    bones[twist1].parent != bones[forearm] || bones[twist2].parent != bones[twist1] || bones[palm].parent != bones[twist2])
		{
			NoteOnce($"the arm mesh {arm.sharedMesh.name} has no forearm, twist and palm chain; the raised hand keeps the game's turn");
			return default;
		}

		var rest = new RestPose
		{
			Valid = true,
			Twist1 = (bindposes[forearm] * bindposes[twist1].inverse).rotation,
			Twist2 = (bindposes[twist1] * bindposes[twist2].inverse).rotation,
			Palm = (bindposes[twist2] * bindposes[palm].inverse).rotation
		};
		if (s_noted.Add("rest " + arm.sharedMesh.name))
		{
			FireSupportPlugin.LogSource.LogInfo(
				$"TSC arm tablet: rest turn of {arm.sharedMesh.name}: twist 1 {rest.Twist1.ToString("F4")}, twist 2 {rest.Twist2.ToString("F4")}, palm {rest.Palm.ToString("F4")}.");
		}

		return rest;
	}

	private static int IndexOf(Transform[] bones, string name)
	{
		if (bones == null)
		{
			return -1;
		}

		for (int i = 0; i < bones.Length; i++)
		{
			if (bones[i] != null && bones[i].name == name)
			{
				return i;
			}
		}

		return -1;
	}

	/// <summary>The tablet's and the straps' files, loaded once a session.</summary>
	internal static bool EnsureArmAssets(out string problem)
	{
		if (!UplinkTabletModel.EnsureAssets(out problem))
		{
			return false;
		}

		if (s_straps != null && s_strapTextures != null)
		{
			return true;
		}

		if (s_strapsFailed)
		{
			problem = "the strap files could not be read earlier in this session";
			return false;
		}

		try
		{
			UplinkStrapData straps = UplinkStrapData.ReadPacked(UplinkTabletModel.Resource("uplink_straps.bin"));
			s_strapTextures = new[]
			{
				UplinkTabletModel.LoadMain(StrapPrefix),
				UplinkTabletModel.LoadNormal(StrapPrefix),
				UplinkTabletModel.LoadPlain(StrapPrefix, "spec.jpg")
			};
			s_straps = straps;
			return true;
		}
		catch (Exception ex)
		{
			s_strapsFailed = true;
			problem = $"the strap files could not be read: {ex.Message}";
			FireSupportPlugin.LogSource.LogError($"TSC arm tablet: the strap files could not be read; no arm tablet this session. {ex}");
			return false;
		}
	}

	private static void NoteOnce(string problem)
	{
		if (!string.IsNullOrEmpty(problem) && s_noted.Add(problem))
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC arm tablet: {problem}.");
		}
	}
}
