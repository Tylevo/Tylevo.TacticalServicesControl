using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Placeholder Fulton props built from Unity primitives at runtime: a worn
/// olive canister kit and a grey balloon. They carry
/// no colliders, so they can never block players, bullets or the validator.
/// Replaced by bundled art once the asset pipeline output is proven in game.
/// </summary>
internal static class FultonPropFactory
{
	public static readonly Color KitOlive = new(0.29f, 0.31f, 0.2f);
	public static readonly Color KitStrap = new(0.16f, 0.15f, 0.12f);
	public static readonly Color BalloonGrey = new(0.62f, 0.63f, 0.6f);
	public static readonly Color LineColor = new(0.86f, 0.82f, 0.62f);
	/// <summary>Round 23: the launch handle's steel cable.</summary>
	public static readonly Color CableColor = new(0.34f, 0.35f, 0.36f);

	private static readonly int s_color = Shader.PropertyToID("_Color");
	private static readonly int s_glossiness = Shader.PropertyToID("_Glossiness");
	private static readonly int s_metallic = Shader.PropertyToID("_Metallic");
	private static readonly Dictionary<Color, Material> s_materials = new();

	public static Material GetMaterial(Color color)
	{
		if (s_materials.TryGetValue(color, out Material cached) && cached != null)
		{
			return cached;
		}

		Shader shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Hidden/Internal-Colored");
		var material = new Material(shader) { color = color, name = "TSC Fulton placeholder" };
		if (material.HasProperty(s_color))
		{
			material.SetColor(s_color, color);
		}

		if (material.HasProperty(s_glossiness))
		{
			material.SetFloat(s_glossiness, 0.18f);
		}

		if (material.HasProperty(s_metallic))
		{
			material.SetFloat(s_metallic, 0f);
		}

		s_materials[color] = material;
		return material;
	}

	public static void ReleaseMaterials()
	{
		foreach (Material material in s_materials.Values)
		{
			if (material != null)
			{
				Object.Destroy(material);
			}
		}

		s_materials.Clear();
	}

	public static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPosition,
		Vector3 localEuler, Vector3 localScale, Color color)
	{
		GameObject go = GameObject.CreatePrimitive(type);
		go.name = name;
		Collider collider = go.GetComponent<Collider>();
		if (collider != null)
		{
			Object.DestroyImmediate(collider);
		}

		Transform t = go.transform;
		t.SetParent(parent, false);
		t.localPosition = localPosition;
		t.localRotation = Quaternion.Euler(localEuler);
		t.localScale = localScale;
		MeshRenderer renderer = go.GetComponent<MeshRenderer>();
		renderer.sharedMaterial = GetMaterial(color);
		renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
		renderer.receiveShadows = true;
		return go;
	}
}

/// <summary>
/// The kit at the pickup point (round 20): a steel launch canister. Its charge kicks the lid open (round 22: it swings
/// over its hinge at the back and hangs down there) and fires the balloon out of the mouth (<see cref="FultonBalloonLaunch"/>).
/// Round 22: a clip on each side, at the can's diagonals, each on a short lead over the rim into the can, where the leads
/// are spliced into the line's last metres; the line leaves through a fairlead on the back of the rim. The player takes
/// the clip on the side they brace at (<see cref="TryTakeClip"/>); the other three come off in turn at the snatch as the
/// line pays out after the player (<see cref="TakeSpares"/>, <see cref="FultonLineTailProp"/>). The suit-up is done from
/// its -X side (the arming panel's); the harness is packed inside. Round 23: the red T-handle on the arming panel pulls out
/// of its housing on a short steel cable (<see cref="SetHandlePulled"/>) as the player arms the charge (FultonLaunchPull).
/// </summary>
internal sealed class FultonKitProp : IDisposable
{
	/// <summary>The clips, one on each side (build_fulton_assets.py PART_Clip1..4, ANCHOR_ClipRest1..4).</summary>
	public static readonly string[] ClipParts = { "Clip1", "Clip2", "Clip3", "Clip4" };

	/// <summary>The authored lid swings over and hangs down the can's back (build_fulton_assets.py KIT_LID_OPEN_DEGREES).</summary>
	public const float LidOpenDegrees = 253f;

	/// <summary>The canister's mouth (the top of its rim) above the ground, and its wall's radius (KIT_RIM, KIT_R).</summary>
	public const float AuthoredMouthHeight = 0.62f;
	public const float AuthoredRadius = 0.21f;

	/// <summary>The closed lid's top, where an airdrop's risers meet the kit.</summary>
	private const float AuthoredTop = 0.7f;

	private readonly GameObject _root;
	private readonly Transform _lid;
	private readonly Transform _lineOrigin;
	/// <summary>Round 23: the launch handle (PART_LaunchHandle), where it rests, where the hand takes it and where its cable leaves the housing.</summary>
	private readonly Transform _handle;
	private readonly Vector3 _handleRest;
	private readonly Transform _launchGrip;
	private readonly Transform _launchCable;
	private LineRenderer _cable;
	private float _handlePulled;
	private readonly Transform[] _clips = new Transform[FultonKitClips.Count];
	private readonly Transform[] _clipRests = new Transform[FultonKitClips.Count];
	private readonly Quaternion _lidClosed;
	private readonly bool _authored;
	private int _mine = -1;
	private bool _sparesTaken;
	private bool _clipTaken;

	public FultonKitProp(Vector3 groundPosition, Quaternion rotation)
	{
		FultonPropInstance authored = FultonPropLibrary.Instantiate("Kit", "TSC Fulton Kit");
		if (authored != null)
		{
			_authored = true;
			_root = authored.Root;
			_root.transform.SetPositionAndRotation(groundPosition, rotation);
			_lid = authored.Part("Lid");
			_lidClosed = _lid != null ? _lid.localRotation : Quaternion.identity;
			for (int k = 0; k < FultonKitClips.Count; k++)
			{
				_clips[k] = authored.Part(ClipParts[k]);
				_clipRests[k] = authored.Anchor($"ClipRest{k + 1}");
			}

			_lineOrigin = authored.Anchor("LineOrigin");
			_handle = authored.Part("LaunchHandle");
			_handleRest = _handle != null ? _handle.localPosition : Vector3.zero;
			_launchGrip = authored.Anchor("LaunchGrip");
			_launchCable = authored.Anchor("LaunchCable");
			return;
		}

		_root = new GameObject("TSC Fulton Kit (placeholder)");
		_root.transform.SetPositionAndRotation(groundPosition, rotation);
		Transform t = _root.transform;
		// A 0.42 m canister, 0.62 m to its rim, with its lid.
		FultonPropFactory.Primitive(PrimitiveType.Cylinder, "Canister", t, new Vector3(0f, 0.31f, 0f), Vector3.zero,
			new Vector3(0.42f, 0.31f, 0.42f), FultonPropFactory.KitOlive);
		FultonPropFactory.Primitive(PrimitiveType.Cylinder, "CanisterBand", t, new Vector3(0f, 0.46f, 0f), Vector3.zero,
			new Vector3(0.43f, 0.012f, 0.43f), FultonPropFactory.KitStrap);
		_lid = FultonPropFactory.Primitive(PrimitiveType.Cylinder, "CanisterLid", t, new Vector3(0f, 0.632f, 0f),
			Vector3.zero, new Vector3(0.44f, 0.012f, 0.44f), FultonPropFactory.KitStrap).transform;
		_lidClosed = _lid.localRotation;
	}

	public bool IsAuthored => _authored;

	public GameObject Root => _root;

	public Vector3 Position => _root != null ? _root.transform.position : Vector3.zero;

	/// <summary>Where the balloon leaves the canister: the middle of its mouth.</summary>
	public Vector3 BalloonStow =>
		_root != null ? _root.transform.TransformPoint(new Vector3(0f, AuthoredMouthHeight, 0f)) : Vector3.zero;

	/// <summary>Where the line leaves the kit: the line tube's flared top (the placeholder's lid).</summary>
	public Vector3 LineOrigin
	{
		get
		{
			if (_lineOrigin != null)
			{
				return _lineOrigin.position;
			}

			return _root != null ? _root.transform.TransformPoint(new Vector3(AuthoredRadius, 0.6f, 0f)) : Vector3.zero;
		}
	}

	/// <summary>Where the parachute's risers meet the kit: the closed lid's top.</summary>
	public Vector3 LiftPoint => _root != null ? _root.transform.TransformPoint(new Vector3(0f, AuthoredTop, 0f)) : Vector3.zero;

	/// <summary>Widest horizontal extent of the closed kit (the canister with its handle and arming panel), for sizing a borrowed canopy.</summary>
	public float Footprint => 0.56f;

	/// <summary>Whether the player's carabiner has left the can (the clip-in took it).</summary>
	public bool ClipTaken => _clipTaken;

	/// <summary>Moves the closed kit (an airdropped kit falling under its canopy).</summary>
	public void Place(Vector3 groundPosition, Quaternion rotation)
	{
		if (_root != null)
		{
			_root.transform.SetPositionAndRotation(groundPosition, rotation);
		}
	}

	public void SetVisible(bool visible)
	{
		if (_root != null && _root.activeSelf != visible)
		{
			_root.SetActive(visible);
		}
	}

	/// <summary>The launch <paramref name="sinceLaunch"/> seconds after the lid was kicked (negative: closed): the lid thrown open and down the side.</summary>
	public void ShowLaunch(float sinceLaunch)
	{
		if (_lid != null)
		{
			float degrees = FultonBalloonLaunch.LidDegrees(sinceLaunch, LidOpenDegrees);
			if (_authored)
			{
				// The authored lid pivots on its hinge pin, along its local X (Blender's -X turn, build_fulton_assets.py).
				_lid.localRotation = _lidClosed * Quaternion.Euler(degrees, 0f, 0f);
			}
			else
			{
				// The placeholder's lid flips off to the side.
				float pop = Mathf.Clamp01(degrees / LidOpenDegrees);
				_lid.localPosition = new Vector3(0f, 0.632f - 0.4f * pop * pop + 0.25f * Mathf.Sin(pop * Mathf.PI), 0.3f * pop);
				_lid.localRotation = Quaternion.Euler(160f * pop, 0f, 0f);
			}
		}
	}

	/// <summary>Whether the kit has the launch handle the pull takes (the authored one of round 23 on).</summary>
	public bool HasLaunchHandle => _handle != null && _launchGrip != null;

	/// <summary>How far the launch handle is out of its housing, m.</summary>
	public float HandlePulled => _handlePulled;

	/// <summary>
	/// Round 23: the launch handle <paramref name="metres"/> out of its housing (straight out of the arming panel, the kit's -X),
	/// on its cable, which shows between the housing and the handle once it is out.
	/// </summary>
	public void SetHandlePulled(float metres)
	{
		if (_handle == null)
		{
			return;
		}

		_handlePulled = Mathf.Max(0f, metres);
		_handle.localPosition = _handleRest + Vector3.left * _handlePulled;
		if (_handlePulled < 0.004f || _launchCable == null)
		{
			if (_cable != null)
			{
				_cable.enabled = false;
			}

			return;
		}

		if (_cable == null)
		{
			var go = new GameObject("TSC Fulton Kit Launch Cable");
			go.transform.SetParent(_root.transform, worldPositionStays: false);
			_cable = go.AddComponent<LineRenderer>();
			_cable.useWorldSpace = true;
			_cable.positionCount = 2;
			_cable.widthMultiplier = 0.0028f;
			_cable.numCapVertices = 0;
			_cable.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			_cable.receiveShadows = false;
			_cable.sharedMaterial = FultonPropFactory.GetMaterial(FultonPropFactory.CableColor);
			_cable.startColor = FultonPropFactory.CableColor;
			_cable.endColor = FultonPropFactory.CableColor;
		}

		// From the housing (where the cable anchor rests) to the handle's stem, which has come out with it.
		_cable.enabled = true;
		_cable.SetPosition(0, _launchCable.position);
		_cable.SetPosition(1, _handle.position);
	}

	/// <summary>
	/// Round 23: the kit for a standing motion done from <paramref name="spot"/> facing <paramref name="facing"/> (its frame):
	/// where it stands and is turned in that frame, and in its own frame the launch handle's grip and, for the clip-in, where
	/// clip <paramref name="clip"/> (0..3; -1 none) hangs.
	/// </summary>
	public FultonMotionKit MotionKit(Vector3 spot, Quaternion facing, int clip)
	{
		Transform t = _root.transform;
		Quaternion inverse = Quaternion.Inverse(facing);
		var kit = new FultonMotionKit
		{
			Ground = N(inverse * (t.position - spot)),
			Turn = NQ(inverse * t.rotation),
		};
		if (_launchGrip != null)
		{
			// The anchor stays where the handle rests (the handle part moves out from it).
			kit.HandleGrip = N(t.InverseTransformPoint(_launchGrip.position));
		}

		if (clip >= 0 && clip < FultonKitClips.Count && _clipRests[clip] != null)
		{
			kit.ClipRest = N(t.InverseTransformPoint(_clipRests[clip].position));
			kit.ClipRestTurn = NQ(Quaternion.Inverse(t.rotation) * _clipRests[clip].rotation);
		}

		return kit;

		static System.Numerics.Vector3 N(Vector3 v) => new(v.x, v.y, v.z);
		static System.Numerics.Quaternion NQ(Quaternion q) => new(q.x, q.y, q.z, q.w);
	}

	/// <summary>
	/// Round 23: the clip the clip-in at the kit takes (0..3; -1 for the placeholder kit): the one on the side nearest
	/// <paramref name="bracePoint"/>, brought round to the spot's side of the can (<see cref="FultonKitClips.AtTheSpot"/>).
	/// </summary>
	public int SpotClip(Vector3 bracePoint)
	{
		int nearest = NearestClip(bracePoint);
		return nearest < 0 ? -1 : FultonKitClips.AtTheSpot(nearest);
	}

	/// <summary>The side of the clip the player took, 1..4 (0: none yet, or the placeholder kit).</summary>
	public int PlayerClipSide => _mine + 1;

	/// <summary>The clip on the side nearest <paramref name="player"/> (-1 for the placeholder kit).</summary>
	public int NearestClip(Vector3 player)
	{
		var rests = new System.Numerics.Vector3?[FultonKitClips.Count];
		for (int k = 0; k < rests.Length; k++)
		{
			if (_clipRests[k] != null && _clips[k] != null)
			{
				Vector3 p = _clipRests[k].position;
				rests[k] = new System.Numerics.Vector3(p.x, p.y, p.z);
			}
		}

		return FultonKitClips.Nearest(rests, new System.Numerics.Vector3(player.x, player.y, player.z));
	}

	/// <summary>
	/// The player's carabiner: the one on the side they brace at (<paramref name="player"/>), hanging on its lead where the
	/// clip-in takes it from (its lower bow, as the harness's carabiner is pivoted, and the same turn), and off the can
	/// from now on. False for the placeholder kit.
	/// </summary>
	public bool TryTakeClip(Vector3 player, out Vector3 position, out Quaternion rotation) =>
		TryTakeClip(_mine >= 0 ? _mine : NearestClip(player), out position, out rotation);

	/// <summary>Round 23: the same for clip <paramref name="k"/> (0..3), the clip-in at the kit's (<see cref="SpotClip"/>).</summary>
	public bool TryTakeClip(int k, out Vector3 position, out Quaternion rotation)
	{
		position = LineOrigin;
		rotation = Quaternion.identity;
		_clipTaken = true;
		k = _mine >= 0 ? _mine : k;
		if (k < 0 || k >= FultonKitClips.Count || _clips[k] == null || _clipRests[k] == null)
		{
			return false;
		}

		_mine = k;
		SetActive(_clips[k], false);
		position = _clipRests[k].position;
		rotation = _clipRests[k].rotation;
		return true;
	}

	/// <summary>
	/// At the snatch: the other three clips in the order they come off (on round the can from the player's,
	/// <see cref="FultonKitClips.Spares"/>), handed to the line's tail, which takes them off the can as it pays out and owns
	/// them from now on. If the player took none, the one on their side stays on the can.
	/// </summary>
	public Transform[] TakeSpares(Vector3 player)
	{
		if (_sparesTaken)
		{
			return Array.Empty<Transform>();
		}

		_sparesTaken = true;
		int mine = _mine >= 0 ? _mine : NearestClip(player);
		if (mine < 0)
		{
			return Array.Empty<Transform>();
		}

		int[] order = FultonKitClips.Spares(mine);
		var spares = new Transform[order.Length];
		for (int i = 0; i < order.Length; i++)
		{
			spares[i] = _clips[order[i]];
			_clips[order[i]] = null;
		}

		return spares;
	}

	/// <summary>The sides (1..4) of the clips <see cref="TakeSpares"/> hands over, in their order (empty before it).</summary>
	public static int[] SpareSides(int playerSide) =>
		playerSide <= 0 ? Array.Empty<int>() : Array.ConvertAll(FultonKitClips.Spares(playerSide - 1), k => k + 1);

	private static void SetActive(Transform part, bool active)
	{
		if (part != null && part.gameObject.activeSelf != active)
		{
			part.gameObject.SetActive(active);
		}
	}

	public void Dispose()
	{
		if (_root != null)
		{
			Object.Destroy(_root);
		}
	}
}

/// <summary>
/// Cargo parachute of the airdropped kit. Its root sits on the kit's lift point with the canopy
/// up its local +Y. While the kit falls the canopy streams out on its lines and opens; after
/// landing the whole chute tips over away from the player and deflates onto the ground.
/// </summary>
internal sealed class FultonChuteProp : IFultonChute
{
	/// <summary>The canopy never leans further than this from vertical while it carries the kit.</summary>
	private const float MaxLeanDegrees = 32f;
	/// <summary>How far over it ends: just past level, so the canopy settles onto the ground beyond the kit.</summary>
	private const float LieDownDegrees = 91f;
	private const float PlaceholderCanopyRadius = 1.8f;
	private const float PlaceholderSkirtHeight = 3.9f;

	private readonly GameObject _root;
	private readonly Transform _canopy;
	private readonly Transform _lines;
	private readonly Vector3 _canopyRest;
	private readonly Vector3 _linesRest;

	public FultonChuteProp()
	{
		FultonPropInstance authored = FultonPropLibrary.Instantiate("Chute", "TSC Fulton Chute");
		if (authored != null)
		{
			_root = authored.Root;
			_canopy = authored.Part("Canopy");
			_lines = authored.Part("Lines");
		}
		else
		{
			_root = new GameObject("TSC Fulton Chute (placeholder)");
			_canopy = FultonPropFactory.Primitive(PrimitiveType.Sphere, "Canopy", _root.transform,
				new Vector3(0f, PlaceholderSkirtHeight, 0f), Vector3.zero,
				new Vector3(PlaceholderCanopyRadius * 2f, 1.4f, PlaceholderCanopyRadius * 2f), FultonPropFactory.KitOlive).transform;
		}

		_canopyRest = _canopy != null ? _canopy.localPosition : Vector3.zero;
		_linesRest = _lines != null ? _lines.localPosition : Vector3.zero;
		_root.SetActive(false);
	}

	public void SetVisible(bool visible)
	{
		if (_root != null && _root.activeSelf != visible)
		{
			_root.SetActive(visible);
		}
	}

	/// <summary>
	/// Poses the chute on <paramref name="liftPoint"/>. <paramref name="velocity"/> is the kit's
	/// (the canopy trails it); <paramref name="away"/> is the horizontal direction it falls over to.
	/// </summary>
	public void Pose(Vector3 liftPoint, Vector3 velocity, float open01, float collapse01, Vector3 away)
	{
		if (_root == null)
		{
			return;
		}

		away.y = 0f;
		away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.forward;
		// Hanging: the canopy trails the kit's motion through the air, leaning at most MaxLeanDegrees.
		Vector3 up = velocity.sqrMagnitude > 0.01f ? -velocity.normalized : Vector3.up;
		up = Vector3.RotateTowards(Vector3.up, up, MaxLeanDegrees * Mathf.Deg2Rad, 0f);
		Quaternion hanging = Quaternion.LookRotation(Vector3.ProjectOnPlane(away, up), up);
		// Landed: tips over about the lift point away from the player (local +Y toward local +Z).
		float c = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(collapse01));
		Quaternion lying = Quaternion.LookRotation(away, Vector3.up) * Quaternion.Euler(LieDownDegrees, 0f, 0f);
		_root.transform.SetPositionAndRotation(liftPoint, Quaternion.Slerp(hanging, lying, c));

		// Opening: a narrow streamer on lines still paying out, then the full canopy.
		float o = Mathf.Clamp01(open01);
		float spread = Mathf.Lerp(0.08f, 1f, Mathf.Pow(o, 0.7f));
		float reach = Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(o * 1.6f)));
		float dome = Mathf.Lerp(2.2f, 1f, o);
		// Deflating: the dome flattens against the ground (local Z is vertical once it lies down) and spreads a little.
		float flat = Mathf.Lerp(1f, 0.12f, c);
		if (_canopy != null)
		{
			_canopy.localPosition = _linesRest + (_canopyRest - _linesRest) * reach * Mathf.Lerp(1f, 0.92f, c);
			_canopy.localScale = new Vector3(spread * Mathf.Lerp(1f, 1.1f, c), dome * Mathf.Lerp(1f, 0.55f, c), spread * flat);
		}

		if (_lines != null)
		{
			_lines.localPosition = _linesRest;
			_lines.localScale = new Vector3(spread, reach * Mathf.Lerp(1f, 0.92f, c), spread * flat);
		}
	}

	void IFultonChute.Pose(in FultonChutePose pose) =>
		Pose(pose.LiftPoint, pose.Velocity, pose.Open01, pose.Collapse01, pose.Away);

	public void Dispose()
	{
		if (_root != null)
		{
			Object.Destroy(_root);
		}
	}
}

/// <summary>
/// Chest harness worn while clipped in: a padded belt, two shoulder straps (the right one carrying a
/// steel D-ring high on the chest, into which the line's locking carabiner, the Clip part, is
/// clipped) and a grab handle on each strap that the hands hold on the line. The carabiner is placed
/// by <see cref="FultonClipIn"/> while it travels up from the kit, then seated in the ring and aimed
/// along the line; the line hangs from its sewn eye.
/// <para>
/// Round 10: it sits on Spine3 exactly as in the bind pose, whatever EFT's pose is at the brace; it is
/// fitted over what the player wears (<see cref="Fit"/>); and it is separate parts, so only a part
/// really at the lens hides, each change logged.
/// </para>
/// </summary>
internal sealed class FultonHarnessProp : IDisposable
{
	/// <summary>A part with any point this close to the first-person camera is hidden (it would fill the lens).</summary>
	public const float CameraClearance = 0.07f;
	/// <summary>A hidden part shows again once it is this much further away (no flicker at the edge).</summary>
	private const float ClearanceHysteresis = 0.01f;
	/// <summary>How far the seated carabiner can swing off the vertical toward the line.</summary>
	private const float ClipSwingDegrees = 75f;
	/// <summary>Parts moved whole by the fit (the rest are reshaped).</summary>
	private static readonly HashSet<string> RigidParts = new(StringComparer.Ordinal) { "Ring", "GripLeft", "GripRight", "Clip" };
	/// <summary>The torso's bones: only their skin is measured for the fit (not the arms, wherever they are).</summary>
	private static readonly HashSet<string> TorsoBones = new(StringComparer.Ordinal)
	{
		"Base HumanPelvis", "Base HumanSpine1", "Base HumanSpine2", "Base HumanSpine3", "Base HumanRibcage", "Base HumanNeck",
		"Base HumanLCollarbone", "Base HumanRCollarbone",
	};

	private readonly GameObject _root;
	private readonly Transform _lineAttach;
	private readonly Transform _clip;
	private Vector3 _clipSeatLocal;
	private readonly Quaternion _clipSeatRotation;
	private readonly Vector3 _lineEyeInClip;
	private readonly List<Part> _parts = new();
	private readonly List<Mesh> _ownedMeshes = new();
	/// <summary>Each part as the payload has it, before the fit: its place and its mesh (the suit-up's hinges are worked out from them).</summary>
	private readonly Dictionary<Transform, (Vector3 Position, Quaternion Rotation, Mesh Mesh)> _authored = new();
	/// <summary>The parts as the suit-up moves them (built at its first pose off the body), and the pose they are in.</summary>
	private List<Hinged> _hinged;
	private FultonHarnessPose _pose = FultonHarnessPose.Worn;
	/// <summary>The hinges set for the pose (reused every frame of the suit-up).</summary>
	private readonly FultonHarnessBend _bend = new();
	/// <summary>The kit it is packed in (<see cref="Pack"/>), and whether it is drawn as EFT draws gear in first person (<see cref="SetFirstPersonBare"/>).</summary>
	private Transform _packedIn;
	private bool _bare;

	private FultonHarnessProp(GameObject root, Transform lineAttach, Transform clip, Transform gripLeft, Transform gripRight, FultonPropInstance instance)
	{
		_root = root;
		_lineAttach = lineAttach;
		_clip = clip;
		GripLeft = gripLeft;
		GripRight = gripRight;
		if (clip != null)
		{
			_clipSeatLocal = clip.localPosition;
			_clipSeatRotation = clip.localRotation;
			_lineEyeInClip = lineAttach != null ? clip.InverseTransformPoint(lineAttach.position) : new Vector3(0f, 0.14f, 0f);
		}

		foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(includeInactive: true))
		{
			_parts.Add(new Part(renderer));
			MeshFilter filter = renderer.GetComponent<MeshFilter>();
			Transform t = renderer.transform;
			_authored[t] = (t.localPosition, t.localRotation, filter != null ? filter.sharedMesh : null);
		}
	}

	public GameObject Root => _root;

	public bool HasClip => _clip != null;

	/// <summary>The handles' bars (+Y along the bar, upward; +Z away from the chest); null on an older payload.</summary>
	public Transform GripLeft { get; }
	public Transform GripRight { get; }

	/// <summary>The fit over the player's gear (identity until <see cref="Fit"/>).</summary>
	public FultonHarnessFit Fitted { get; private set; } = FultonHarnessFit.None;

	/// <summary>
	/// What the player wears on the upper chest, measured with the fit: points of the shirt and the armour
	/// or rig above the belt and in front, harness frame (empty until <see cref="Fit"/>). Looking down on the
	/// line, the head stops where the face would meet them (FultonBodySolver's chin stop).
	/// </summary>
	public System.Numerics.Vector3[] ChestPoints { get; private set; } = Array.Empty<System.Numerics.Vector3>();

	/// <summary>The most chest points kept (the chin stop checks the eye against each of them every frame).</summary>
	private const int MaxChestPoints = 800;

	/// <summary>Where the line hangs: the carabiner's sewn eye (it follows the carabiner).</summary>
	public Vector3 LineAttach
	{
		get
		{
			if (_clip != null)
			{
				return _clip.TransformPoint(_lineEyeInClip);
			}

			return _lineAttach != null ? _lineAttach.position : Vector3.zero;
		}
	}

	/// <summary>The carabiner's seat in the chest ring, in the world.</summary>
	public Vector3 ClipSeatWorld => _clip != null && _clip.parent != null ? _clip.parent.TransformPoint(_clipSeatLocal) : LineAttach;

	/// <summary>The carabiner's upright rotation in the chest ring, in the world.</summary>
	public Quaternion ClipSeatRotationWorld => _clip != null && _clip.parent != null ? _clip.parent.rotation * _clipSeatRotation : Quaternion.identity;

	/// <summary>
	/// The carabiner, while it is in a hand: its body's middle and a grip frame on its spine (+Y along it,
	/// +Z toward <paramref name="backOfHand"/>, the side the back of the hand faces: the right hand holds
	/// it upright in front as it would a pole, its back to the player's right and front,
	/// FultonBodySolver.CarabinerBackOfHand).
	/// </summary>
	public bool TryGetClipGrip(Vector3 backOfHand, out Vector3 position, out Quaternion rotation)
	{
		position = Vector3.zero;
		rotation = Quaternion.identity;
		if (_clip == null)
		{
			return false;
		}

		Vector3 along = _clip.up;
		position = _clip.position + along * 0.05f;
		Vector3 outward = Vector3.ProjectOnPlane(backOfHand, along);
		if (outward.sqrMagnitude < 1e-6f)
		{
			outward = Vector3.ProjectOnPlane(_clip.forward, along);
		}

		rotation = Quaternion.LookRotation(outward.normalized, along);
		return true;
	}

	/// <summary>Moves the carabiner freely (on its way up from the kit).</summary>
	public void PlaceClip(Vector3 position, Quaternion rotation)
	{
		if (_clip != null)
		{
			_clip.SetPositionAndRotation(position, rotation);
		}
	}

	/// <summary>Puts the carabiner in the ring, upright.</summary>
	public void SeatClip()
	{
		if (_clip != null)
		{
			_clip.localPosition = _clipSeatLocal;
			_clip.localRotation = _clipSeatRotation;
		}
	}

	/// <summary>The seated carabiner swings in the ring to point along the line toward <paramref name="toward"/>.</summary>
	public void AimClip(Vector3 toward)
	{
		if (_clip == null || _clip.parent == null)
		{
			return;
		}

		Transform parent = _clip.parent;
		Vector3 seat = parent.TransformPoint(_clipSeatLocal);
		Vector3 direction = toward - seat;
		if (direction.sqrMagnitude < 1e-6f)
		{
			return;
		}

		Quaternion upright = parent.rotation * _clipSeatRotation;
		Vector3 uprightAxis = upright * Vector3.up;
		Vector3 axis = Vector3.RotateTowards(uprightAxis, direction.normalized, ClipSwingDegrees * Mathf.Deg2Rad, 0f);
		_clip.SetPositionAndRotation(seat, Quaternion.FromToRotation(uprightAxis, axis) * upright);
	}

	/// <summary>
	/// Hides any part with a point closer to the camera's lens than <see cref="CameraClearance"/>
	/// (the distance to the part's own points, not to its box: the belt no longer goes when a strap
	/// nears the eye), and shows it again once clear. Every change is logged.
	/// </summary>
	public void KeepClearOf(Vector3 eye)
	{
		foreach (Part part in _parts)
		{
			part.KeepClearOf(eye);
		}
	}

	/// <summary>Each part's distance from <paramref name="eye"/> and whether it is hidden (the pose lab's report).</summary>
	public string Describe(Vector3 eye)
	{
		var sb = new System.Text.StringBuilder();
		foreach (Part part in _parts)
		{
			if (sb.Length > 0)
			{
				sb.Append(", ");
			}

			sb.Append($"{part.Name} {part.Distance(eye):0.000} m{(part.Hidden ? " hidden" : string.Empty)}");
		}

		return sb.ToString();
	}

	/// <summary>
	/// Fits the harness over what <paramref name="player"/> wears (<see cref="FultonHarnessFit"/>):
	/// the torso's skin and its body-slot gear are measured once, as they are now, in the harness's
	/// frame, and the belt, pad and straps are reshaped, the ring, handles and carabiner's seat moved.
	/// Cosmetic: on any failure the harness stays as authored.
	/// </summary>
	public FultonHarnessFit Fit(EFT.Player player)
	{
		try
		{
			var points = new List<System.Numerics.Vector3>(8192);
			var chest = new List<System.Numerics.Vector3>(4096);
			EFT.PlayerBody body = player != null ? player.PlayerBody : null;
			if (body == null)
			{
				return Fitted;
			}

			if (body.BodySkins.TryGetValue(EFT.EBodyModelPart.Body, out EFT.Visual.LoddedSkin skin) && skin != null && skin._lods != null &&
			    skin._lods.Length > 0 && skin._lods[0] != null)
			{
				Measure(skin._lods[0].SkinnedMeshRenderer, points, chest);
			}

			foreach (EFT.InventoryLogic.EquipmentSlot slot in new[] { EFT.InventoryLogic.EquipmentSlot.ArmorVest, EFT.InventoryLogic.EquipmentSlot.TacticalVest })
			{
				if (!body.SlotViews.ContainsKey(slot))
				{
					continue;
				}

				EFT.PlayerBody.SlotView view = body.SlotViews.GetByKey(slot);
				if (view?.Dresses == null)
				{
					continue;
				}

				foreach (EFT.Visual.Dress dress in view.Dresses)
				{
					if (dress?.Renderers == null)
					{
						continue;
					}

					foreach (Renderer renderer in dress.Renderers)
					{
						Measure(renderer, points, chest);
					}
				}
			}

			FultonHarnessFit fit = FultonHarnessFit.Measure(points);
			Apply(fit);
			ChestPoints = Thin(chest, MaxChestPoints);
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton harness fitted over the gear: {fit}; {ChestPoints.Length} points of the upper chest for the chin stop.");
			return fit;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton harness fit skipped: {ex.Message}");
			return Fitted;
		}
	}

	/// <summary>At most <paramref name="max"/> of <paramref name="points"/>, evenly through them.</summary>
	private static System.Numerics.Vector3[] Thin(List<System.Numerics.Vector3> points, int max)
	{
		if (points.Count <= max)
		{
			return points.ToArray();
		}

		var thinned = new System.Numerics.Vector3[max];
		for (int i = 0; i < max; i++)
		{
			thinned[i] = points[(int)((long)i * points.Count / max)];
		}

		return thinned;
	}

	/// <summary>Whether a point of the torso (harness frame) is on the upper chest, where the face could meet it looking down.</summary>
	private static bool IsUpperChest(Vector3 p) => p.y > ChestPointsFrom && p.y < 0.35f && p.z > -0.02f;

	/// <summary>The upper chest starts this far above Spine3 (the belt and below are far from the face).</summary>
	private const float ChestPointsFrom = -0.05f;

	/// <summary>
	/// The torso's points of one renderer, in the harness frame (skinned: as posed now; one LOD), and of
	/// them the upper chest's (<paramref name="chest"/>; not the neck's, which turns with the head).
	/// </summary>
	private void Measure(Renderer renderer, List<System.Numerics.Vector3> points, List<System.Numerics.Vector3> chest)
	{
		if (renderer == null || !renderer.gameObject.activeInHierarchy)
		{
			return;
		}

		Transform root = _root.transform;
		if (renderer is SkinnedMeshRenderer skinned)
		{
			Mesh shared = skinned.sharedMesh;
			if (shared == null || !shared.isReadable)
			{
				return;
			}

			var baked = new Mesh();
			try
			{
				skinned.BakeMesh(baked);
				Vector3[] vertices = baked.vertices;
				BoneWeight[] weights = shared.boneWeights;
				Transform[] bones = skinned.bones;
				Transform t = skinned.transform;
				int step = Math.Max(1, vertices.Length / 4000);
				for (int i = 0; i < vertices.Length; i += step)
				{
					bool neck = false;
					if (weights.Length == vertices.Length && bones != null)
					{
						int b = weights[i].boneIndex0;
						if (b < 0 || b >= bones.Length || bones[b] == null || !TorsoBones.Contains(bones[b].name))
						{
							continue;
						}

						neck = bones[b].name == "Base HumanNeck";
					}

					Vector3 local = root.InverseTransformPoint(t.position + t.rotation * vertices[i]);
					points.Add(new System.Numerics.Vector3(local.x, local.y, local.z));
					if (!neck && IsUpperChest(local))
					{
						chest.Add(new System.Numerics.Vector3(local.x, local.y, local.z));
					}
				}
			}
			finally
			{
				Object.Destroy(baked);
			}

			return;
		}

		MeshFilter filter = renderer.GetComponent<MeshFilter>();
		Mesh mesh = filter != null ? filter.sharedMesh : null;
		if (mesh == null || !mesh.isReadable)
		{
			return;
		}

		Vector3[] rigid = mesh.vertices;
		int every = Math.Max(1, rigid.Length / 4000);
		for (int i = 0; i < rigid.Length; i += every)
		{
			Vector3 local = root.InverseTransformPoint(renderer.transform.TransformPoint(rigid[i]));
			points.Add(new System.Numerics.Vector3(local.x, local.y, local.z));
			if (IsUpperChest(local))
			{
				chest.Add(new System.Numerics.Vector3(local.x, local.y, local.z));
			}
		}
	}

	/// <summary>Reshapes and moves the parts for <paramref name="fit"/> (from the authored harness: once per harness).</summary>
	private void Apply(FultonHarnessFit fit)
	{
		if (!Fitted.IsIdentity)
		{
			// Fitted once, from the authored harness: a second measure does not reshape it again.
			return;
		}

		if (fit.IsIdentity)
		{
			Fitted = fit;
			return;
		}

		if (_hinged != null)
		{
			// Opened for the suit-up before the fit: buckled up again and the hinges let go, to be worked out
			// again from the fitted harness the next time it is opened (the parts that bend keep their own
			// meshes, reshaped below).
			SetDonPose(FultonHarnessPose.Worn);
			_hinged = null;
		}

		Fitted = fit;
		// The authored surface the rigid parts are fastened to (belt, back pad, straps), harness frame, before it is reshaped.
		var surface = new List<System.Numerics.Vector3>();
		var triangles = new List<int>();
		foreach (Part part in _parts)
		{
			MeshFilter filter = RigidParts.Contains(part.Name) ? null : part.Transform.GetComponent<MeshFilter>();
			if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
			{
				continue;
			}

			int offset = surface.Count;
			foreach (Vector3 v in filter.sharedMesh.vertices)
			{
				Vector3 h = part.Transform.localPosition + part.Transform.localRotation * v;
				surface.Add(new System.Numerics.Vector3(h.x, h.y, h.z));
			}

			foreach (int i in filter.sharedMesh.triangles)
			{
				triangles.Add(offset + i);
			}
		}

		// Each rigid part (the D-ring, the handles) rides on the surface where it is fastened: it moves and
		// turns as the fitted surface does there, and what hangs on it (the carabiner's seat, the hands'
		// grips) with it.
		var motions = new Dictionary<string, Motion>(StringComparer.Ordinal);
		foreach (Part part in _parts)
		{
			if (!RigidParts.Contains(part.Name) || ReferenceEquals(part.Transform, _clip))
			{
				continue;
			}

			Motion motion = Motion.Of(fit, surface, triangles, part.Transform.localPosition);
			motions[part.Name] = motion;
			part.Transform.localPosition = motion.Move(part.Transform.localPosition);
			part.Transform.localRotation = motion.Turn(part.Transform.localRotation);
		}

		foreach (Part part in _parts)
		{
			Transform t = part.Transform;
			if (RigidParts.Contains(part.Name))
			{
				continue;
			}

			MeshFilter filter = t.GetComponent<MeshFilter>();
			if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
			{
				continue;
			}

			Mesh mesh = Object.Instantiate(filter.sharedMesh);
			mesh.name = filter.sharedMesh.name + " (fitted)";
			Vector3[] vertices = mesh.vertices;
			for (int i = 0; i < vertices.Length; i++)
			{
				Vector3 harness = t.localPosition + t.localRotation * vertices[i];
				vertices[i] = Quaternion.Inverse(t.localRotation) * (Moved(fit, harness) - t.localPosition);
			}

			mesh.vertices = vertices;
			mesh.RecalculateBounds();
			filter.sharedMesh = mesh;
			_ownedMeshes.Add(mesh);
			part.Resample();
		}

		// The carabiner's seat is in the D-ring: it goes with the ring (the carabiner keeps hanging upright from it).
		Motion ring = motions.TryGetValue("Ring", out Motion r) ? r : Motion.Of(fit, surface, triangles, _clipSeatLocal);
		Vector3 seat = ring.Move(_clipSeatLocal);
		Vector3 shift = seat - _clipSeatLocal;
		_clipSeatLocal = seat;
		if (_lineAttach != null)
		{
			_lineAttach.localPosition += shift;
		}

		if (_clip != null)
		{
			_clip.localPosition += shift;
		}

		// The hands' grips are on the handles: each goes with its handle.
		foreach ((Transform grip, string handle) in new[] { (GripLeft, "GripLeft"), (GripRight, "GripRight") })
		{
			if (grip == null)
			{
				continue;
			}

			Motion motion = motions.TryGetValue(handle, out Motion m) ? m : Motion.Of(fit, surface, triangles, grip.localPosition);
			grip.localPosition = motion.Move(grip.localPosition);
			grip.localRotation = motion.Turn(grip.localRotation);
		}

		static Vector3 Moved(FultonHarnessFit f, Vector3 p)
		{
			System.Numerics.Vector3 q = f.Apply(new System.Numerics.Vector3(p.x, p.y, p.z));
			return new Vector3(q.X, q.Y, q.Z);
		}
	}

	/// <summary>How a rigid part moves with the fit: about the point it is fastened at, as the fitted surface moves and turns there.</summary>
	private readonly struct Motion
	{
		private readonly Vector3 _on;
		private readonly Vector3 _to;
		private readonly Quaternion _turn;

		private Motion(Vector3 on, Vector3 to, Quaternion turn)
		{
			_on = on;
			_to = to;
			_turn = turn;
		}

		/// <summary>The motion of a part whose origin is <paramref name="origin"/> (harness frame), fastened where the surface is nearest it.</summary>
		public static Motion Of(FultonHarnessFit fit, List<System.Numerics.Vector3> surface, List<int> triangles, Vector3 origin)
		{
			fit.Rigid(surface, triangles, new System.Numerics.Vector3(origin.x, origin.y, origin.z),
				out System.Numerics.Vector3 on, out System.Numerics.Vector3 to, out System.Numerics.Quaternion turn);
			return new Motion(new Vector3(on.X, on.Y, on.Z), new Vector3(to.X, to.Y, to.Z), new Quaternion(turn.X, turn.Y, turn.Z, turn.W));
		}

		public Vector3 Move(Vector3 p) => _to + _turn * (p - _on);

		public Quaternion Turn(Quaternion q) => _turn * q;
	}

	/// <summary>
	/// Attaches the authored harness to <paramref name="spine"/> as the bind pose has it there (the
	/// harness is authored on that pose): the same on every body and whatever EFT's pose is at the
	/// brace. Returns null when the authored props are unavailable (the line then uses the computed harness point).
	/// </summary>
	public static FultonHarnessProp Attach(Transform spine)
	{
		if (spine == null)
		{
			return null;
		}

		FultonHarnessProp harness = Create();
		harness?.Wear(spine);
		return harness;
	}

	/// <summary>The authored harness, on nothing yet (<see cref="Wear"/>, <see cref="Pack"/>); null when the authored props are unavailable.</summary>
	public static FultonHarnessProp Create()
	{
		FultonPropInstance authored = FultonPropLibrary.Instantiate("Harness", "TSC Fulton Harness");
		if (authored == null)
		{
			return null;
		}

		return new FultonHarnessProp(authored.Root, authored.Anchor("LineAttach"), authored.Part("Clip"), authored.Anchor("GripLeft"),
			authored.Anchor("GripRight"), authored);
	}

	/// <summary>
	/// Worn: on <paramref name="spine"/> (Spine3) as the bind pose has it there, buckled up (the pose of the line,
	/// <see cref="Attach"/>), and drawn. The carabiner shows with it unless <paramref name="showClip"/> is false
	/// (put on in the suit-up, the carabiner is still on the line at the kit until the clip-in).
	/// </summary>
	public void Wear(Transform spine, bool showClip = true)
	{
		if (_root == null || spine == null)
		{
			return;
		}

		OnBody(spine, FultonHarnessPose.Worn);
		ShowClip(showClip);
		SetVisible(true);
	}

	/// <summary>
	/// On <paramref name="spine"/> (Spine3) as worn, in <paramref name="pose"/>: the suit-up from the moment the
	/// harness is on the shoulders (the sides are buckled after it), so it goes with the body from then on.
	/// </summary>
	public void OnBody(Transform spine, in FultonHarnessPose pose)
	{
		if (_root == null || spine == null)
		{
			return;
		}

		System.Numerics.Quaternion bind = System.Numerics.Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		Transform root = _root.transform;
		if (root.parent != spine)
		{
			root.SetParent(spine, worldPositionStays: false);
		}

		root.localPosition = Vector3.zero;
		root.localRotation = new Quaternion(bind.X, bind.Y, bind.Z, bind.W);
		root.localScale = Vector3.one;
		SetDonPose(pose);
	}

	/// <summary>Whether the harness is on <paramref name="spine"/> as worn (not in the kit or in the hands).</summary>
	public bool IsOn(Transform spine) => _root != null && spine != null && _root.transform.parent == spine;

	/// <summary>Whether the harness is packed in the kit (<see cref="Pack"/>), not in the hands or on the body.</summary>
	public bool IsInKit => _root != null && _packedIn != null && _root.transform.parent == _packedIn;

	/// <summary>
	/// Drawn as EFT draws what you wear in first person, its shadow only (<paramref name="bare"/>), or in full:
	/// before the brace your body and gear are not drawn in first person, and the harness on them, or in hands
	/// that are not drawn, would hang in front of you on its own. Logged when it changes.
	/// </summary>
	public void SetFirstPersonBare(bool bare)
	{
		if (_bare == bare)
		{
			return;
		}

		_bare = bare;
		foreach (Part part in _parts)
		{
			part.SetShadowsOnly(bare);
		}

		FireSupportPlugin.LogSource?.LogInfo(bare
			? "TSC Fulton harness: drawn as EFT draws your gear in first person (its shadow only) until the brace."
			: "TSC Fulton harness: drawn in full.");
	}

	/// <summary>Whether the harness is drawn (packed in the kit, it is not until the balloon has been fired out of the canister).</summary>
	public void SetVisible(bool visible)
	{
		if (_root != null && _root.activeSelf != visible)
		{
			_root.SetActive(visible);
		}
	}

	public bool IsVisible => _root != null && _root.activeSelf;

	/// <summary>
	/// Every part's renderer, the carabiner's among them, while the harness is drawn: for a camera that draws it as from
	/// outside for its own render and puts each back (the aircraft camera, <see cref="FultonOutsideView"/>).
	/// </summary>
	public void ForEachRenderer(Action<Renderer> action)
	{
		if (action == null || _root == null || !_root.activeInHierarchy)
		{
			return;
		}

		foreach (Part part in _parts)
		{
			Renderer renderer = part.Renderer;
			if (renderer != null)
			{
				action(renderer);
			}
		}
	}

	/// <summary>The carabiner is on the line, not the harness, until the clip-in: hidden on the harness until then.</summary>
	public void ShowClip(bool shown)
	{
		if (_clip != null && _clip.gameObject.activeSelf != shown)
		{
			_clip.gameObject.SetActive(shown);
		}
	}

	/// <summary>Packed in the kit: on <paramref name="kit"/> at <paramref name="localPosition"/>, <paramref name="localRotation"/>, in <paramref name="pose"/>.</summary>
	public void Pack(Transform kit, Vector3 localPosition, Quaternion localRotation, in FultonHarnessPose pose)
	{
		if (_root == null || kit == null)
		{
			return;
		}

		Transform root = _root.transform;
		root.SetParent(kit, worldPositionStays: false);
		_packedIn = kit;
		root.localPosition = localPosition;
		root.localRotation = localRotation;
		// Folded up in the canister (FultonDonning.PackedSquash: PackedPlacement has it so).
		root.localScale = Squash(FultonDonning.PackedSquash);
		ShowClip(false);
		SetDonPose(pose);
	}

	/// <summary>The harness root's scale folded up to <paramref name="squash"/> across and front to back (FultonDonning.Squashed).</summary>
	private static Vector3 Squash(float squash) => new(squash, 1f, squash);

	/// <summary>In the hands during the suit-up: the harness frame at <paramref name="position"/>, <paramref name="rotation"/> (world), in <paramref name="pose"/>.</summary>
	public void PlaceDonning(Vector3 position, Quaternion rotation, in FultonHarnessPose pose, float squash = 1f)
	{
		if (_root == null)
		{
			return;
		}

		Transform root = _root.transform;
		if (root.parent != null)
		{
			root.SetParent(null, worldPositionStays: true);
		}

		root.SetPositionAndRotation(position, rotation);
		// Unfolding as it comes out of the canister (FultonDonFrame.Squash; HeldPlacement has it so).
		root.localScale = Squash(squash);
		SetDonPose(pose);
	}

	/// <summary>What the suit-up needs of the harness: its fit, its handles and its D-ring as fitted, harness frame (worn).</summary>
	public FultonDonHarness DonParts
	{
		get
		{
			var parts = new FultonDonHarness { Fit = Fitted };
			if (GripLeft != null && GripRight != null)
			{
				parts.GripLeft = new FultonGrip(Local(GripLeft.localPosition), LocalTurn(GripLeft.localRotation));
				parts.GripRight = new FultonGrip(Local(GripRight.localPosition), LocalTurn(GripRight.localRotation));
			}

			foreach (Part part in _parts)
			{
				if (part.Name == "Ring")
				{
					// Where the D-ring is worn (its hinged place while the harness is open or off the body).
					Hinged hinged = _hinged?.Find(h => ReferenceEquals(h.Transform, part.Transform));
					parts.Ring = Local(hinged != null ? hinged.RestPosition : part.Transform.localPosition);
				}
			}

			if (_clip != null)
			{
				// Round 23: the carabiner's seat in the ring as fitted (the clip-in at the kit pushes it in there).
				parts.ClipSeat = new FultonGrip(Local(_clipSeatLocal), LocalTurn(_clipSeatRotation));
			}

			return parts;

			static System.Numerics.Vector3 Local(Vector3 v) => new(v.x, v.y, v.z);
			static System.Numerics.Quaternion LocalTurn(Quaternion q) => new(q.x, q.y, q.z, q.w);
		}
	}

	/// <summary>
	/// Opens or closes the harness for the suit-up (<see cref="FultonHarnessRig"/>): the front piece and the
	/// handles, D-ring and chest buckle on it turn about the shoulder line, as does the back pad; the straps and
	/// the back belt bend point by point, the sides of the belt opening from their buckles. The fit stays as it is.
	/// </summary>
	public void SetDonPose(in FultonHarnessPose pose)
	{
		if (_hinged == null)
		{
			if (pose.IsWorn)
			{
				_pose = FultonHarnessPose.Worn;
				return;
			}

			// The parts are where they rest (as worn) when the hinges are worked out.
			BuildHinges();
			_pose = FultonHarnessPose.Worn;
		}

		if (pose.Front == _pose.Front && pose.Back == _pose.Back && pose.SideLeft == _pose.SideLeft && pose.SideRight == _pose.SideRight)
		{
			// Already in it (the timeline holds a pose for a while; nothing to move or upload again).
			return;
		}

		_pose = pose;
		bool worn = pose.IsWorn;
		FultonHarnessBend bend = FultonHarnessRig.Bend(pose, Fitted, _bend);
		System.Numerics.Vector3 shoulder = Fitted.Apply(FultonHarnessRig.ShoulderPoint);
		var s = new Vector3(shoulder.X, shoulder.Y, shoulder.Z);
		Quaternion front = ToU(FultonHarnessRig.ShoulderTurn(pose.Front));
		Quaternion back = ToU(FultonHarnessRig.ShoulderTurn(pose.Back));
		foreach (Hinged h in _hinged)
		{
			if (h.Transform == null)
			{
				continue;
			}

			if (!h.Bends)
			{
				Quaternion turn = worn ? Quaternion.identity : h.OnBack ? back : front;
				h.Transform.localPosition = s + turn * (h.RestPosition - s);
				h.Transform.localRotation = turn * h.RestRotation;
				continue;
			}

			bool normals = h.RestNormals.Length == h.RestVertices.Length;
			bool tangents = h.RestTangents.Length == h.RestVertices.Length;
			if (worn)
			{
				Array.Copy(h.RestVertices, h.Vertices, h.Vertices.Length);
				if (normals)
				{
					Array.Copy(h.RestNormals, h.Normals, h.Normals.Length);
				}

				if (tangents)
				{
					Array.Copy(h.RestTangents, h.Tangents, h.Tangents.Length);
				}
			}
			else
			{
				Quaternion inverse = Quaternion.Inverse(h.RestRotation);
				for (int i = 0; i < h.RestVertices.Length; i++)
				{
					Vector3 at = h.RestPosition + h.RestRotation * h.RestVertices[i];
					System.Numerics.Vector3 p = FultonHarnessRig.Deform(h.Skins[i], new System.Numerics.Vector3(at.x, at.y, at.z), bend,
						out System.Numerics.Quaternion turned);
					h.Vertices[i] = inverse * (new Vector3(p.X, p.Y, p.Z) - h.RestPosition);
					// The point's own turn, in the part's frame: its normal and tangent turn with it.
					Quaternion own = inverse * ToU(turned) * h.RestRotation;
					if (normals)
					{
						h.Normals[i] = own * h.RestNormals[i];
					}

					if (tangents)
					{
						Vector4 t = h.RestTangents[i];
						Vector3 d = own * new Vector3(t.x, t.y, t.z);
						h.Tangents[i] = new Vector4(d.x, d.y, d.z, t.w);
					}
				}
			}

			h.Mesh.vertices = h.Vertices;
			if (normals)
			{
				h.Mesh.normals = h.Normals;
			}

			if (tangents)
			{
				h.Mesh.tangents = h.Tangents;
			}

			h.Mesh.RecalculateBounds();
			h.Part?.Resample(h.Vertices);
		}

		static Quaternion ToU(System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
	}

	/// <summary>
	/// The suit-up's hinges, from the harness as it is now (fitted, worn): where each part rests, what each
	/// point rides on (from the payload's own points, before the fit), and a mesh of its own for the parts that bend.
	/// </summary>
	private void BuildHinges()
	{
		_hinged = new List<Hinged>();
		foreach (Part part in _parts)
		{
			Transform t = part.Transform;
			if (t == null || ReferenceEquals(t, _clip))
			{
				continue;
			}

			var h = new Hinged { Transform = t, Part = part, RestPosition = t.localPosition, RestRotation = t.localRotation };
			// The back pad is the back piece; the back belt is too (when it cannot bend, it turns with the back).
			h.OnBack = part.Name is "BackPad" or "BeltBack";
			h.Bends = part.Name is "StrapLeft" or "StrapRight" or "BeltBack";
			MeshFilter filter = t.GetComponent<MeshFilter>();
			if (h.Bends && filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable &&
			    _authored.TryGetValue(t, out (Vector3 Position, Quaternion Rotation, Mesh Mesh) authored) && authored.Mesh != null &&
			    authored.Mesh.isReadable && authored.Mesh.vertexCount == filter.sharedMesh.vertexCount)
			{
				if (!_ownedMeshes.Contains(filter.sharedMesh))
				{
					Mesh own = Object.Instantiate(filter.sharedMesh);
					own.name = filter.sharedMesh.name + " (suit-up)";
					filter.sharedMesh = own;
					_ownedMeshes.Add(own);
				}

				h.Mesh = filter.sharedMesh;
				h.Mesh.MarkDynamic();
				h.RestVertices = h.Mesh.vertices;
				h.RestNormals = h.Mesh.normals;
				h.RestTangents = h.Mesh.tangents;
				h.Vertices = new Vector3[h.RestVertices.Length];
				h.Normals = new Vector3[h.RestNormals.Length];
				h.Tangents = new Vector4[h.RestTangents.Length];
				Vector3[] points = authored.Mesh.vertices;
				h.Skins = new FultonHarnessSkin[h.RestVertices.Length];
				for (int i = 0; i < h.Skins.Length; i++)
				{
					// What a point rides on is decided where the payload has it (the fit only scales the harness).
					Vector3 at = authored.Position + authored.Rotation * points[i];
					h.Skins[i] = FultonHarnessRig.Skin(part.Name, new System.Numerics.Vector3(at.x, at.y, at.z));
				}
			}
			else
			{
				h.Bends = false;
			}

			_hinged.Add(h);
		}
	}

	/// <summary>A part as the suit-up moves it: where it rests (fitted, worn), and for one that bends its own mesh and what each point rides on.</summary>
	private sealed class Hinged
	{
		public Transform Transform;
		public Part Part;
		public Vector3 RestPosition;
		public Quaternion RestRotation;
		public bool OnBack;
		public bool Bends;
		public Mesh Mesh;
		public Vector3[] RestVertices = Array.Empty<Vector3>();
		public Vector3[] RestNormals = Array.Empty<Vector3>();
		public Vector4[] RestTangents = Array.Empty<Vector4>();
		public Vector3[] Vertices = Array.Empty<Vector3>();
		public Vector3[] Normals = Array.Empty<Vector3>();
		public Vector4[] Tangents = Array.Empty<Vector4>();
		public FultonHarnessSkin[] Skins = Array.Empty<FultonHarnessSkin>();
	}

	public void Dispose()
	{
		if (_root != null)
		{
			Object.Destroy(_root);
		}

		foreach (Mesh mesh in _ownedMeshes)
		{
			if (mesh != null)
			{
				Object.Destroy(mesh);
			}
		}

		_ownedMeshes.Clear();
	}

	/// <summary>One part: its renderer, a few of its points to measure the lens against, and whether it is hidden.</summary>
	private sealed class Part
	{
		private const int MaxSamples = 160;
		private readonly MeshRenderer _renderer;
		private readonly UnityEngine.Rendering.ShadowCastingMode _shadows;
		private Vector3[] _samples = Array.Empty<Vector3>();

		public Part(MeshRenderer renderer)
		{
			_renderer = renderer;
			_shadows = renderer.shadowCastingMode;
			Transform = renderer.transform;
			Name = renderer.gameObject.name;
			Resample();
		}

		/// <summary>Its shadow only, or drawn as it was made (whatever the lens clearance does with it).</summary>
		public void SetShadowsOnly(bool only)
		{
			if (_renderer != null)
			{
				_renderer.shadowCastingMode = only ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : _shadows;
			}
		}

		public string Name { get; }
		public Transform Transform { get; }
		public bool Hidden { get; private set; }
		public Renderer Renderer => _renderer;

		public void Resample()
		{
			MeshFilter filter = _renderer.GetComponent<MeshFilter>();
			Mesh mesh = filter != null ? filter.sharedMesh : null;
			if (mesh == null || !mesh.isReadable)
			{
				_samples = Array.Empty<Vector3>();
				return;
			}

			Resample(mesh.vertices);
		}

		/// <summary>From <paramref name="vertices"/>, the part's mesh as it is now (the suit-up bends it every frame: no copy of the mesh, no garbage).</summary>
		public void Resample(Vector3[] vertices)
		{
			int step = Math.Max(1, vertices.Length / MaxSamples);
			int count = (vertices.Length + step - 1) / step;
			if (_samples.Length != count)
			{
				_samples = new Vector3[count];
			}

			for (int i = 0, k = 0; i < vertices.Length && k < count; i += step, k++)
			{
				_samples[k] = vertices[i];
			}
		}

		public float Distance(Vector3 eye)
		{
			if (Transform == null || _samples.Length == 0)
			{
				return float.MaxValue;
			}

			// In the world (the payload's parts may be scaled).
			Matrix4x4 toWorld = Transform.localToWorldMatrix;
			float best = float.MaxValue;
			foreach (Vector3 p in _samples)
			{
				best = Math.Min(best, (toWorld.MultiplyPoint3x4(p) - eye).sqrMagnitude);
			}

			return Mathf.Sqrt(best);
		}

		public void KeepClearOf(Vector3 eye)
		{
			if (_renderer == null)
			{
				return;
			}

			float distance = Distance(eye);
			bool hide = Hidden ? distance < CameraClearance + ClearanceHysteresis : distance < CameraClearance;
			if (hide == Hidden)
			{
				return;
			}

			Hidden = hide;
			_renderer.enabled = !hide;
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton harness: {Name} {(hide ? "hidden" : "shown")}, {distance:0.000} m from the camera.");
		}
	}
}

/// <summary>
/// Round 20's lift balloon: a compact, tough teardrop (2.76 m across, 2.9 m tall, axis up) that the canister fires out
/// of its mouth packed small and that fills in about a second as it climbs (<see cref="FultonBalloonLaunch"/>): it is
/// scaled from the line's ring, so the ring stays on the line while the envelope swells above it.
/// </summary>
internal sealed class FultonBalloonProp : IDisposable
{
	/// <summary>Across its widest, and its crown and neck above and below its middle (build_fulton_assets.py BALLOON_*).</summary>
	public const float Diameter = 2.76f;
	public const float CrownAbove = 1.4f;
	public const float NeckBelow = 1.48f;

	/// <summary>The line's ring hangs this far under the envelope's middle at full size (BALLOON_RING).</summary>
	public const float AuthoredRingBelowCentre = 1.78f;

	/// <summary>Distance below the balloon ring of each marker flag on the line (metres).</summary>
	private static readonly float[] FlagDepths = { 2.5f, 4f, 5.5f };

	private readonly GameObject _root;
	private readonly Transform _body;
	private readonly Transform _lineAttach;
	private readonly Transform[] _flags = new Transform[FlagDepths.Length];
	private readonly Vector3[] _flagRestPositions = new Vector3[FlagDepths.Length];
	private readonly Quaternion[] _flagRestRotations = new Quaternion[FlagDepths.Length];
	/// <summary>Each flag's renderers, and whether it is hidden near the game's lens (<see cref="KeepFlagClear"/>).</summary>
	private readonly Renderer[][] _flagRenderers = new Renderer[FlagDepths.Length][];
	private readonly bool[] _flagNearLens = new bool[FlagDepths.Length];
	private readonly Vector3 _lineAttachLocal;
	private float _scale = 1f;
	private Vector3 _driftVelocity;
	private bool _released;

	public FultonBalloonProp(Vector3 position, Quaternion rotation)
	{
		_root = new GameObject("TSC Fulton Balloon");
		_root.transform.SetPositionAndRotation(position, rotation);
		FultonPropInstance authored = FultonPropLibrary.Instantiate("Balloon", "Body");
		if (authored != null)
		{
			_body = authored.Root.transform;
			_body.SetParent(_root.transform, false);
			_lineAttach = authored.Anchor("LineAttach");
			_lineAttachLocal = _lineAttach != null ? _body.InverseTransformPoint(_lineAttach.position) : new Vector3(0f, -AuthoredRingBelowCentre, 0f);
			for (int i = 0; i < _flags.Length; i++)
			{
				// Flags hang on the line, not on the envelope: they do not swell with it.
				Transform flag = authored.Part($"Flag{i}");
				if (flag == null)
				{
					continue;
				}

				flag.SetParent(_root.transform, false);
				_flags[i] = flag;
				_flagRestPositions[i] = flag.localPosition;
				_flagRestRotations[i] = flag.localRotation;
				_flagRenderers[i] = flag.GetComponentsInChildren<Renderer>(includeInactive: true);
				// Shown by PlaceFlags once enough line has paid out to reach them.
				flag.gameObject.SetActive(false);
			}

			SetScale(FultonBalloonLaunch.PackedScale);
			return;
		}

		_body = new GameObject("Body").transform;
		_body.SetParent(_root.transform, false);
		FultonPropFactory.Primitive(PrimitiveType.Sphere, "Envelope", _body, Vector3.zero, Vector3.zero,
			new Vector3(Diameter, CrownAbove + NeckBelow, Diameter), FultonPropFactory.BalloonGrey);
		// The line's ring under the neck.
		FultonPropFactory.Primitive(PrimitiveType.Cylinder, "Bridle", _body, new Vector3(0f, -NeckBelow - 0.12f, 0f),
			Vector3.zero, new Vector3(0.1f, 0.12f, 0.1f), FultonPropFactory.KitStrap);
		_lineAttachLocal = new Vector3(0f, -AuthoredRingBelowCentre, 0f);
		SetScale(FultonBalloonLaunch.PackedScale);
	}

	public Transform Transform => _root != null ? _root.transform : null;

	/// <summary>The line ring in the root frame on the full-size balloon.</summary>
	public Vector3 DeployedRingLocal => _lineAttachLocal;

	/// <summary>Point under the envelope where the pickup line hangs (the line's ring).</summary>
	public Vector3 LineAttach => _body != null ? _body.TransformPoint(_lineAttachLocal) : Vector3.zero;

	/// <summary>A point given on the full-size balloon (its root frame), in the world, as the envelope is now.</summary>
	public Vector3 EnvelopePoint(Vector3 deployedLocal)
	{
		if (_body == null)
		{
			return _root != null ? _root.transform.TransformPoint(deployedLocal) : Vector3.zero;
		}

		return _body.TransformPoint(deployedLocal);
	}

	/// <summary>
	/// The envelope's size (1: full): it swells from the line's ring, which stays where it was (the root is moved under it).
	/// </summary>
	public void SetScale(float scale)
	{
		if (_body == null)
		{
			return;
		}

		float s = Mathf.Clamp(scale, FultonBalloonLaunch.PackedScale, 1f);
		if (Mathf.Approximately(s, _scale))
		{
			return;
		}

		// The body pivots on the ring: shift it so the ring stays put as it scales.
		_scale = s;
		_body.localScale = new Vector3(s, s, s);
		_body.localPosition = _lineAttachLocal * (1f - s);
	}

	public void Place(Vector3 position, Quaternion rotation)
	{
		if (_root != null && !_released)
		{
			_root.transform.SetPositionAndRotation(position, rotation);
		}
	}

	/// <summary>
	/// A flag nearer the game's lens than this is hidden, m, until it is this plus <see cref="FlagLensHysteresis"/> away: as the
	/// balloon climbs off the kit the flags rise up the line past your face at the kit, and one filled a quarter of the view
	/// for a few frames (playtest 6, 11.7 s).
	/// </summary>
	public const float FlagLensClearance = 0.5f;
	public const float FlagLensHysteresis = 0.1f;

	/// <summary>
	/// The marker flags on the line under the balloon, streaming with <paramref name="wind"/>; with <paramref name="lens"/>
	/// (the game's camera), any too near it hidden (<see cref="FlagLensClearance"/>).
	/// </summary>
	public void PlaceFlags(FultonTether tether, Vector3 wind, float time, Vector3? lens = null)
	{
		for (int i = 0; i < _flags.Length; i++)
		{
			Transform flag = _flags[i];
			if (flag == null)
			{
				continue;
			}

			if (_released || tether == null || !tether.TryPointFromUpper(FlagDepths[i], out Vector3 point, out Vector3 up))
			{
				flag.gameObject.SetActive(_released);
				continue;
			}

			Vector3 fly = Vector3.ProjectOnPlane(wind.sqrMagnitude > 1e-4f ? wind : Vector3.right, up);
			if (fly.sqrMagnitude < 1e-4f)
			{
				fly = Vector3.ProjectOnPlane(Vector3.forward, up);
			}

			fly = Quaternion.AngleAxis(12f * Mathf.Sin(time * 3.1f + i * 1.7f), up) * fly.normalized;
			flag.gameObject.SetActive(true);
			// Authored flag: hoist along local +Y (pivot at its top), cloth toward local +X.
			flag.SetPositionAndRotation(point, Quaternion.LookRotation(Vector3.Cross(fly, up), up));
			KeepFlagClear(i, lens);
		}
	}

	/// <summary>Flag <paramref name="i"/> hidden while it is within <see cref="FlagLensClearance"/> of the lens (by its drawn bounds), shown again past the hysteresis.</summary>
	private void KeepFlagClear(int i, Vector3? lens)
	{
		Renderer[] renderers = _flagRenderers[i];
		if (renderers == null)
		{
			return;
		}

		bool near = false;
		if (lens.HasValue)
		{
			float limit = FlagLensClearance + (_flagNearLens[i] ? FlagLensHysteresis : 0f);
			float limitSquared = limit * limit;
			foreach (Renderer renderer in renderers)
			{
				if (renderer != null && renderer.bounds.SqrDistance(lens.Value) < limitSquared)
				{
					near = true;
					break;
				}
			}
		}

		if (near == _flagNearLens[i])
		{
			return;
		}

		_flagNearLens[i] = near;
		foreach (Renderer renderer in renderers)
		{
			if (renderer != null)
			{
				renderer.enabled = !near;
			}
		}
	}

	/// <summary>Cut free at the catch: the envelope drifts up and away with its flags.</summary>
	public void Release(Vector3 initialVelocity)
	{
		_released = true;
		_driftVelocity = initialVelocity;
		for (int i = 0; i < _flags.Length; i++)
		{
			if (_flags[i] != null)
			{
				KeepFlagClear(i, null);
				_flags[i].gameObject.SetActive(true);
				_flags[i].localPosition = _flagRestPositions[i];
				_flags[i].localRotation = _flagRestRotations[i];
			}
		}
	}

	public void Tick(float deltaTime)
	{
		if (!_released || _root == null)
		{
			return;
		}

		_driftVelocity = Vector3.Lerp(_driftVelocity, new Vector3(0f, 6f, 0f), deltaTime * 0.8f);
		Transform t = _root.transform;
		t.position += _driftVelocity * deltaTime;
		t.rotation *= Quaternion.Euler(0f, 25f * deltaTime, 40f * deltaTime);
	}

	public void Dispose()
	{
		if (_root != null)
		{
			Object.Destroy(_root);
		}
	}
}
