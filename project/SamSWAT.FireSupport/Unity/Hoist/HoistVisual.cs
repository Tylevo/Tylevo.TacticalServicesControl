using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// What the player sees of the hoist: the rescue hoist over the right cabin door (its drum, motor and
/// gearbox on a boom out to the cable's exit, on the helicopter's body bone, so it moves with it),
/// the steel wire rope (a line, wider far away so it stays visible from the ground) and the hook
/// block (a rubber bumper, a painted weight, a swivel and a latched hook). The hoist unit and the
/// hook block are made in Blender (extras/hoist-assets, <see cref="HoistPropLibrary"/>); without
/// them simple shapes stand in. When the pickup ends without a rider it reels the hook in by itself
/// and then removes everything. Nothing here has a collider.
/// </summary>
internal sealed class HoistVisual : MonoBehaviour
{
	/// <summary>From the hook's top (where the cable ends) to the bottom of its bow (build_hoist_assets.py: 0.249 m).</summary>
	internal const float HookLength = 0.25f;

	/// <summary>The cable leaves the hoist this far under the pulley's point (the exit nozzle).</summary>
	internal const float CableBelowPulley = 0.08f;

	/// <summary>The wire rope's strand crowns along the cable, per metre (a crown about every 18 mm, as a 6-strand rope's).</summary>
	private const float RopeCrownsPerMetre = 55f;

	/// <summary>The rope texture's crowns along one repeat; how far a crown runs along the rope while it crosses the rope, in crowns.</summary>
	private const int RopeCrownsPerTexture = 4;
	private const float RopeSlant = 1.9f;

	private const float CableTrueWidth = 0.011f;
	private const float CableMaxWidth = 0.08f;
	/// <summary>Within arm's reach of the camera the cable is drawn thinner, as it passes the face.</summary>
	private const float CableNearEyeWidth = 0.006f;
	private const float CableEyeReach = 0.7f;

	private static readonly Color SteelColor = new(0.52f, 0.54f, 0.57f);
	private static readonly Color DarkColor = new(0.17f, 0.18f, 0.19f);
	private static readonly Color HookColor = new(0.95f, 0.42f, 0.06f);
	/// <summary>The rope's steel under its strand texture (which darkens it to about two thirds): as light as the plain cable was.</summary>
	private static readonly Color RopeColor = new(0.78f, 0.8f, 0.84f);
	private static readonly Dictionary<Color, Material> s_materials = new();
	private static Mesh s_hookMesh;
	private static Material s_ropeMaterial;
	private static Texture2D s_ropeTexture;

	private readonly List<GameObject> _bodyParts = new();
	private Transform _body;
	private Vector3 _pulleyLocal;
	private LineRenderer _cable;
	private Transform _cableExit;
	private Transform _hook;
	private AudioSource _motor;
	private bool _retracting;
	private float _retractDepth;
	private Vector3 _retractOffset;
	private float _spin;

	internal Vector3 Pulley => _body != null ? _body.TransformPoint(_pulleyLocal) : transform.position;

	internal GameObject SoundHost => _hook != null ? _hook.gameObject : gameObject;

	internal static HoistVisual Create(Transform body, Vector3 pulleyLocal)
	{
		var root = new GameObject("TSC Hoist");
		HoistVisual visual = root.AddComponent<HoistVisual>();
		try
		{
			visual.Build(body, pulleyLocal);
			return visual;
		}
		catch
		{
			visual.Dispose();
			throw;
		}
	}

	private void Build(Transform body, Vector3 pulleyLocal)
	{
		_body = body;
		_pulleyLocal = pulleyLocal;

		// The hoist unit over the right cabin door, its cable exit under the pulley's point, on the body bone.
		GameObject unit = AddHoistUnit(pulleyLocal);
		if (unit == null)
		{
			// Without the props: the boom, the motor on the cabin roof and the pulley housing as simple shapes.
			Vector3 boomRoot = new(HoistPolicy.BoomRootRight, pulleyLocal.y + 0.05f, pulleyLocal.z);
			Vector3 boomEnd = new(pulleyLocal.x, pulleyLocal.y + 0.05f, pulleyLocal.z);
			AddBodyCylinder("TSC Hoist boom", boomRoot, boomEnd, 0.07f, DarkColor);
			AddBodyBox("TSC Hoist motor", boomRoot + new Vector3(0.05f, 0.06f, 0f), new Vector3(0.30f, 0.22f, 0.42f), DarkColor);
			unit = AddBodyBox("TSC Hoist pulley", pulleyLocal + new Vector3(0f, 0.02f, 0f), new Vector3(0.20f, 0.18f, 0.26f), DarkColor);
		}

		_motor = HoistSounds.CreateMotor(unit);

		var cable = new GameObject("TSC Hoist cable");
		cable.transform.SetParent(transform, false);
		_cable = cable.AddComponent<LineRenderer>();
		_cable.useWorldSpace = true;
		_cable.positionCount = 2;
		_cable.alignment = LineAlignment.View;
		_cable.numCapVertices = 0;
		_cable.numCornerVertices = 0;
		_cable.textureMode = LineTextureMode.Stretch;
		_cable.shadowCastingMode = ShadowCastingMode.Off;
		_cable.receiveShadows = false;
		Material rope = GetRopeMaterial();
		if (rope != null)
		{
			// The wire rope's strands, repeated along the cable by its length.
			_cable.textureMode = LineTextureMode.Tile;
			_cable.sharedMaterial = rope;
		}
		else
		{
			_cable.sharedMaterial = GetMaterial(SteelColor, 0.7f, 0.55f);
		}

		_cable.startColor = SteelColor;
		_cable.endColor = SteelColor;
		_cable.startWidth = CableTrueWidth;
		_cable.endWidth = CableTrueWidth;

		// The hook block, hanging from its top (where the cable ends).
		var hook = new GameObject("TSC Hoist hook");
		hook.transform.SetParent(transform, false);
		_hook = hook.transform;
		if (AddHookBlock())
		{
			return;
		}

		// Without the props: a steel weight, a swivel and the orange hook.
		AddHookPrimitive(PrimitiveType.Sphere, "weight", new Vector3(0f, -0.05f, 0f), new Vector3(0.09f, 0.1f, 0.09f), SteelColor, 0.8f, 0.5f);
		AddHookPrimitive(PrimitiveType.Cylinder, "swivel", new Vector3(0f, -0.115f, 0f), new Vector3(0.026f, 0.02f, 0.026f), DarkColor, 0.6f, 0.4f);
		var ring = new GameObject("hook");
		ring.transform.SetParent(_hook, false);
		ring.transform.localPosition = new Vector3(0f, -HookLength + 0.05f, 0f);
		if (s_hookMesh == null)
		{
			// Unity's null: EFT unloads unused assets between raids, which destroys a mesh kept only here.
			s_hookMesh = BuildHookMesh(0.05f, 0.011f);
		}

		ring.AddComponent<MeshFilter>().sharedMesh = s_hookMesh;
		var ringRenderer = ring.AddComponent<MeshRenderer>();
		ringRenderer.sharedMaterial = GetMaterial(HookColor, 0.25f, 0.55f);
	}

	/// <summary>The winch motor runs (true) or stops; <paramref name="pitch"/> drops a little under load.</summary>
	internal void SetMotor(bool running, float pitch)
	{
		try
		{
			if (_motor == null)
			{
				return;
			}

			_motor.pitch = pitch;
			if (running && !_motor.isPlaying)
			{
				_motor.Play();
			}
			else if (!running && _motor.isPlaying)
			{
				_motor.Stop();
			}
		}
		catch (Exception)
		{
			// Sound is cosmetic.
		}
	}

	/// <summary>
	/// Draws the cable from the pulley to the hook's top, with the hook turned to <paramref name="hookYaw"/>.
	/// <paramref name="camera"/> sizes the cable; <paramref name="riding"/> thins it where it passes the face.
	/// </summary>
	internal void Draw(Vector3 pulley, Vector3 hookTop, float hookYaw, Vector3? camera, bool riding)
	{
		if (_cable == null || _hook == null)
		{
			return;
		}

		Vector3 cableTop = _cableExit != null ? _cableExit.position : pulley + Vector3.down * CableBelowPulley;
		_cable.SetPosition(0, cableTop);
		_cable.SetPosition(1, hookTop);
		float topWidth = CableTrueWidth;
		float bottomWidth = CableTrueWidth;
		if (camera.HasValue)
		{
			topWidth = HoistPolicy.CableWidth(Vector3.Distance(camera.Value, cableTop), CableTrueWidth, CableMaxWidth);
			float bottomDistance = Vector3.Distance(camera.Value, hookTop);
			bottomWidth = riding && bottomDistance < CableEyeReach
				? CableNearEyeWidth
				: HoistPolicy.CableWidth(bottomDistance, CableTrueWidth, CableMaxWidth);
		}

		_cable.startWidth = topWidth;
		_cable.endWidth = bottomWidth;

		Vector3 along = cableTop - hookTop;
		Quaternion tilt = along.sqrMagnitude > 1e-4f
			? Quaternion.FromToRotation(Vector3.up, along.normalized)
			: Quaternion.identity;
		_hook.SetPositionAndRotation(hookTop, tilt * Quaternion.Euler(0f, hookYaw, 0f));
	}

	/// <summary>Reels the hook in from <paramref name="depth"/> below the pulley, then removes the hoist.</summary>
	internal void BeginRetract(float depth, Vector3 offset)
	{
		if (_retracting)
		{
			return;
		}

		_retracting = true;
		_retractDepth = Mathf.Max(0.3f, depth);
		_retractOffset = offset;
		SetMotor(true, 1.08f);
	}

	private void LateUpdate()
	{
		if (!_retracting)
		{
			return;
		}

		try
		{
			if (_body == null || !_body.gameObject.activeInHierarchy)
			{
				Dispose();
				return;
			}

			float dt = Time.deltaTime;
			_retractDepth -= HoistPolicy.RetractSpeed * dt;
			_retractOffset = Vector3.MoveTowards(_retractOffset, Vector3.zero, 0.5f * dt);
			_spin += 40f * dt;
			Vector3 pulley = Pulley;
			if (_retractDepth <= 0.3f)
			{
				Dispose();
				return;
			}

			Draw(pulley, pulley + Vector3.down * _retractDepth + _retractOffset, _spin, null, false);
		}
		catch (Exception)
		{
			Dispose();
		}
	}

	/// <summary>Removes the hoist: the boom parts on the helicopter and the cable and hook.</summary>
	internal void Dispose()
	{
		_retracting = false;
		foreach (GameObject part in _bodyParts)
		{
			if (part != null)
			{
				Object.Destroy(part);
			}
		}

		_bodyParts.Clear();
		_motor = null;
		if (this != null && gameObject != null)
		{
			Object.Destroy(gameObject);
		}
	}

	private void OnDestroy()
	{
		foreach (GameObject part in _bodyParts)
		{
			if (part != null)
			{
				Object.Destroy(part);
			}
		}

		_bodyParts.Clear();
	}

	/// <summary>
	/// The Blender-made hoist unit on the body bone, its cable exit <see cref="CableBelowPulley"/> under the pulley's point and
	/// its boom inboard along the body's -X (it is made for the right cabin door); null without the props.
	/// </summary>
	private GameObject AddHoistUnit(Vector3 pulleyLocal)
	{
		HoistPropInstance unit = HoistPropLibrary.Instantiate("Boom", "TSC Hoist unit");
		if (unit == null)
		{
			return null;
		}

		Transform root = unit.Root.transform;
		Transform exit = unit.Anchor("CableExit");
		root.SetParent(_body, false);
		root.localRotation = Quaternion.identity;
		root.localScale = Vector3.one;
		root.localPosition = pulleyLocal + Vector3.down * CableBelowPulley - (exit != null ? exit.localPosition : Vector3.zero);
		_cableExit = exit;
		_bodyParts.Add(unit.Root);
		return unit.Root;
	}

	/// <summary>The Blender-made hook block under the hook's top (its cable end there); false without the props.</summary>
	private bool AddHookBlock()
	{
		HoistPropInstance block = HoistPropLibrary.Instantiate("Hook", "TSC Hoist hook block");
		if (block == null)
		{
			return false;
		}

		Transform root = block.Root.transform;
		Transform end = block.Anchor("CableEnd");
		root.SetParent(_hook, false);
		root.localRotation = Quaternion.identity;
		root.localScale = Vector3.one;
		root.localPosition = -(end != null ? end.localPosition : Vector3.zero);
		return true;
	}

	private GameObject AddBodyCylinder(string name, Vector3 from, Vector3 to, float diameter, Color color)
	{
		GameObject part = Primitive(PrimitiveType.Cylinder, name, GetMaterial(color, 0.6f, 0.35f));
		part.transform.SetParent(_body, false);
		part.transform.localPosition = (from + to) * 0.5f;
		part.transform.localRotation = Quaternion.FromToRotation(Vector3.up, to - from);
		part.transform.localScale = new Vector3(diameter, Vector3.Distance(from, to) * 0.5f, diameter);
		_bodyParts.Add(part);
		return part;
	}

	private GameObject AddBodyBox(string name, Vector3 centre, Vector3 size, Color color)
	{
		GameObject part = Primitive(PrimitiveType.Cube, name, GetMaterial(color, 0.6f, 0.35f));
		part.transform.SetParent(_body, false);
		part.transform.localPosition = centre;
		part.transform.localRotation = Quaternion.identity;
		part.transform.localScale = size;
		_bodyParts.Add(part);
		return part;
	}

	private void AddHookPrimitive(PrimitiveType type, string name, Vector3 position, Vector3 scale, Color color, float metallic, float smoothness)
	{
		GameObject part = Primitive(type, name, GetMaterial(color, metallic, smoothness));
		part.transform.SetParent(_hook, false);
		part.transform.localPosition = position;
		part.transform.localRotation = Quaternion.identity;
		part.transform.localScale = scale;
	}

	/// <summary>A strap of webbing drawn as a line between two points (the hoist rider's harness straps).</summary>
	internal static LineRenderer CreateStrap(Transform parent, string name, Color color, float width)
	{
		var strap = new GameObject(name);
		strap.transform.SetParent(parent, false);
		LineRenderer line = strap.AddComponent<LineRenderer>();
		line.useWorldSpace = true;
		line.positionCount = 2;
		line.alignment = LineAlignment.View;
		line.numCapVertices = 0;
		line.numCornerVertices = 0;
		line.textureMode = LineTextureMode.Stretch;
		line.shadowCastingMode = ShadowCastingMode.Off;
		line.receiveShadows = false;
		line.sharedMaterial = GetMaterial(color, 0.05f, 0.15f);
		line.startColor = color;
		line.endColor = color;
		line.startWidth = width;
		line.endWidth = width;
		return line;
	}

	private static GameObject Primitive(PrimitiveType type, string name, Material material)
	{
		GameObject part = GameObject.CreatePrimitive(type);
		part.name = name;
		Collider collider = part.GetComponent<Collider>();
		if (collider != null)
		{
			// No collision: the hoist must never push the player, bots or bullets.
			collider.enabled = false;
			Object.Destroy(collider);
		}

		Renderer renderer = part.GetComponent<Renderer>();
		if (renderer != null)
		{
			renderer.sharedMaterial = material;
			renderer.shadowCastingMode = ShadowCastingMode.On;
		}

		return part;
	}

	private static Material GetMaterial(Color color, float metallic, float smoothness)
	{
		if (s_materials.TryGetValue(color, out Material cached) && cached != null)
		{
			return cached;
		}

		Shader shader = FindShader();
		if (shader == null)
		{
			throw new InvalidOperationException("no shader for the hoist parts");
		}

		var material = new Material(shader) { color = color, name = "TSC hoist" };
		if (material.HasProperty("_Metallic"))
		{
			material.SetFloat("_Metallic", metallic);
		}

		if (material.HasProperty("_Glossiness"))
		{
			material.SetFloat("_Glossiness", smoothness);
		}

		s_materials[color] = material;
		return material;
	}

	/// <summary>
	/// The wire rope: the steel colour over strand crowns that run across the rope at a slant (a 6-strand rope's lay),
	/// tiled along the cable by its length; null when no shader is there (the plain steel colour is used).
	/// </summary>
	private static Material GetRopeMaterial()
	{
		if (s_ropeMaterial != null && s_ropeTexture != null && s_ropeMaterial.mainTexture == s_ropeTexture)
		{
			return s_ropeMaterial;
		}

		try
		{
			Shader shader = FindShader();
			if (shader == null)
			{
				return null;
			}

			var material = new Material(shader) { color = RopeColor, name = "TSC hoist wire rope" };
			if (material.HasProperty("_Metallic"))
			{
				material.SetFloat("_Metallic", 0.75f);
			}

			if (material.HasProperty("_Glossiness"))
			{
				material.SetFloat("_Glossiness", 0.5f);
			}

			material.mainTexture = RopeTexture();
			material.mainTextureScale = new Vector2(RopeCrownsPerMetre / RopeCrownsPerTexture, 1f);
			s_ropeMaterial = material;
			return material;
		}
		catch (Exception)
		{
			// The plain steel colour stands in.
			return null;
		}
	}

	/// <summary>The rope's strands: <see cref="RopeCrownsPerTexture"/> slanted crowns along, rounded off toward the rope's edges.</summary>
	private static Texture2D RopeTexture()
	{
		if (s_ropeTexture != null)
		{
			return s_ropeTexture;
		}

		const int width = 64;
		const int height = 16;
		var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
		{
			name = "TSC hoist wire rope",
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Bilinear,
			anisoLevel = 2,
		};
		var pixels = new Color32[width * height];
		for (int y = 0; y < height; y++)
		{
			float v = (y + 0.5f) / height;
			// The rope is round: darker toward its edges.
			float across = 2f * v - 1f;
			float round = 1f - 0.4f * across * across;
			for (int x = 0; x < width; x++)
			{
				float u = (x + 0.5f) / width;
				float phase = u * RopeCrownsPerTexture + v * RopeSlant;
				float crown = 0.5f + 0.5f * Mathf.Cos(2f * Mathf.PI * phase);
				// A thin dark groove between the strands, and a fine wire lay on each strand.
				float groove = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(crown * 4f));
				float wires = 0.92f + 0.08f * Mathf.Cos(2f * Mathf.PI * (u * RopeCrownsPerTexture * 5f - v * 1.3f));
				byte level = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * round * (0.45f + 0.55f * crown) * groove * wires + 18f), 0, 255);
				pixels[y * width + x] = new Color32(level, level, level, 255);
			}
		}

		texture.SetPixels32(pixels);
		texture.Apply(true, true);
		s_ropeTexture = texture;
		return texture;
	}

	/// <summary>
	/// EFT's own Standard shader (its shader finder loads it with the game's shaders), else a
	/// built-in Unity shader. Null when none is there.
	/// </summary>
	private static Shader FindShader()
	{
		Shader shader = null;
		try
		{
			shader = ShadersFinder.Find("Standard");
		}
		catch (Exception)
		{
			// Fall back to Unity's own search below.
		}

		if (shader != null && shader.isSupported)
		{
			return shader;
		}

		foreach (string name in new[] { "Standard", "Legacy Shaders/Diffuse", "Unlit/Color", "Hidden/Internal-Colored" })
		{
			shader = Shader.Find(name);
			if (shader != null && shader.isSupported)
			{
				return shader;
			}
		}

		return null;
	}

	/// <summary>
	/// The hook: an open ring of <paramref name="radius"/> and tube <paramref name="tube"/> in the
	/// x-y plane, centred on the origin, with its gap on the upper right (where the latch would be)
	/// and its top (where the swivel holds it) closed.
	/// </summary>
	private static Mesh BuildHookMesh(float radius, float tube)
	{
		const int segments = 22;
		const int sides = 8;
		const float gapCentre = 35f;
		const float gapWidth = 50f;
		float start = (gapCentre + gapWidth * 0.5f) * Mathf.Deg2Rad;
		float sweep = (360f - gapWidth) * Mathf.Deg2Rad;
		var vertices = new Vector3[(segments + 1) * (sides + 1)];
		var normals = new Vector3[vertices.Length];
		var triangles = new int[segments * sides * 6];
		int v = 0;
		for (int i = 0; i <= segments; i++)
		{
			float a = start + sweep * i / segments;
			var centre = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f);
			var outward = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
			for (int j = 0; j <= sides; j++)
			{
				float b = 2f * Mathf.PI * j / sides;
				Vector3 normal = outward * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
				vertices[v] = centre + normal * tube;
				normals[v] = normal;
				v++;
			}
		}

		int t = 0;
		for (int i = 0; i < segments; i++)
		{
			for (int j = 0; j < sides; j++)
			{
				int a = i * (sides + 1) + j;
				int b = a + sides + 1;
				triangles[t++] = a;
				triangles[t++] = b;
				triangles[t++] = a + 1;
				triangles[t++] = a + 1;
				triangles[t++] = b;
				triangles[t++] = b + 1;
			}
		}

		var mesh = new Mesh { name = "TSC hoist hook" };
		mesh.vertices = vertices;
		mesh.normals = normals;
		mesh.triangles = triangles;
		mesh.RecalculateBounds();
		return mesh;
	}
}
