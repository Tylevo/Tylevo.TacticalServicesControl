using EFT;
using System;
using System.Collections.Generic;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The hoist rider's harness, made in Blender (extras/hoist-assets, loaded by <see cref="HoistPropLibrary"/>): the
/// chest harness with its two lifting straps and the steel master link the hook holds (on Spine3), the sit harness's
/// waist belt and belay loop (on the pelvis), a padded loop round each thigh (on the thigh), and the three straps that
/// join them (from the belay loop down to each leg loop and up to the master link), aimed and stretched every frame
/// (<see cref="Update"/>). Each piece sits on its bone as the bind pose has it there (the assets are made on that pose),
/// and is fitted once over what the player wears (<see cref="HoistBandFit"/>). Cosmetic: any failure leaves the
/// harness as made, or not drawn (the body rig then draws its two line straps).
/// </summary>
internal sealed class HoistHarnessProp : IDisposable
{
	/// <summary>A part with any point this close to the first-person camera is hidden (it would fill the lens).</summary>
	public const float CameraClearance = 0.07f;

	/// <summary>A hidden part shows again once it is this much further away (no flicker at the edge).</summary>
	private const float ClearanceHysteresis = 0.01f;

	/// <summary>A strap is never drawn shorter than this (a span that closes up does not turn inside out).</summary>
	private const float MinSpan = 0.005f;

	/// <summary>The chest harness's parts moved whole by the fit: the D-rings ride on their straps.</summary>
	private static readonly HashSet<string> ChestRigid = new(StringComparer.Ordinal) { "Ring", "RingLeft" };

	/// <summary>The chest harness's parts out in front, which the fit does not reshape: the link, and the straps aimed at the rings.</summary>
	private static readonly HashSet<string> ChestFixed = new(StringComparer.Ordinal) { "Link", "RiserLeft", "RiserRight" };

	/// <summary>The torso's bones: only their skin is measured for the chest (not the arms, wherever they are).</summary>
	private static readonly HashSet<string> TorsoBones = new(StringComparer.Ordinal)
	{
		"Base HumanPelvis", "Base HumanSpine1", "Base HumanSpine2", "Base HumanSpine3", "Base HumanRibcage", "Base HumanNeck",
		"Base HumanLCollarbone", "Base HumanRCollarbone",
	};

	/// <summary>The waist's bones: the waist belt goes round their skin (the pants and the shirt; gear hangs over the belt).</summary>
	private static readonly HashSet<string> WaistBones = new(StringComparer.Ordinal)
	{
		"Base HumanPelvis", "Base HumanSpine1", "Base HumanSpine2",
	};

	private readonly HoistPropInstance _chest;
	private readonly HoistPropInstance _seat;
	private readonly Transform _loopFrameLeft;
	private readonly Transform _loopFrameRight;
	private readonly List<Part> _parts = new();
	private readonly List<Mesh> _ownedMeshes = new();
	private readonly List<Span> _spans = new();
	private bool _bare;

	private readonly bool _v2;
	private IReadOnlyList<NVector3> _measuredChest;

	private HoistHarnessProp(HoistPropInstance chest, HoistPropInstance seat, Transform loopFrameLeft, Transform loopFrameRight, bool v2 = false)
	{
		_v2 = v2;
		_chest = chest;
		_seat = seat;
		_loopFrameLeft = loopFrameLeft;
		_loopFrameRight = loopFrameRight;
		foreach (GameObject root in new[] { chest.Root, seat.Root })
		{
			foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(includeInactive: true))
			{
				_parts.Add(new Part(renderer));
			}
		}

		foreach (Transform frame in new[] { loopFrameLeft, loopFrameRight })
		{
			foreach (MeshRenderer renderer in frame.GetComponentsInChildren<MeshRenderer>(includeInactive: true))
			{
				_parts.Add(new Part(renderer));
			}
		}
	}

	/// <summary>The fits over what the player wears (as made until <see cref="Fit"/>).</summary>
	public FultonHarnessFit ChestFit { get; private set; } = FultonHarnessFit.None;

	public HoistBeltFit WaistFit { get; private set; } = HoistBeltFit.None;

	public float LoopScaleLeft { get; private set; } = 1f;

	public float LoopScaleRight { get; private set; } = 1f;

	/// <summary>Where the left lifting strap is sewn round its D-ring (harness frame), fitted: the left hand holds that strap.</summary>
	public NVector3 LeftRiserSeat { get; private set; } = HoistBodyPose.LeftRiserSeat;

	/// <summary>
	/// v2: how far the fit moved the screw link forward with the sternal D-rings (harness frame; zero as made, and for the
	/// original harness, whose link stands well out): the v2 pose hangs from the moved link (HoistBodyPoseV2.Balance).
	/// </summary>
	public NVector3 LinkShift { get; private set; } = NVector3.Zero;

	/// <summary>v2: how the chest harness was laid onto the body and gear after the Fulton fit (HoistHarnessConformV2).</summary>
	public HoistHarnessConformV2 Conform { get; private set; } = HoistHarnessConformV2.None;

	/// <summary>
	/// The harness on <paramref name="bones"/> (FultonSkeleton's order, as the body rig found them), each piece on its
	/// bone as the bind pose has it there; null when the props are not available (logged by the library) or a bone is missing.
	/// <paramref name="v2"/>: the v2 harness (hoist_props_v2.json; the same parts and anchors, a new design).
	/// </summary>
	public static HoistHarnessProp Wear(Transform[] bones, bool v2 = false)
	{
		Transform spine3 = Bone(bones, FultonBone.Spine3);
		Transform pelvis = Bone(bones, FultonBone.Pelvis);
		Transform leftThigh = Bone(bones, FultonBone.LThigh1);
		Transform rightThigh = Bone(bones, FultonBone.RThigh1);
		if (spine3 == null || pelvis == null || leftThigh == null || rightThigh == null)
		{
			return null;
		}

		HoistPropInstance chest = v2
			? HoistPropLibrary.Instantiate("Harness", "TSC hoist harness v2", v2: true)
			: HoistPropLibrary.Instantiate("Harness", "TSC hoist harness");
		HoistPropInstance seat = chest == null
			? null
			: v2
				? HoistPropLibrary.Instantiate("Seat", "TSC hoist sit harness v2", v2: true)
				: HoistPropLibrary.Instantiate("Seat", "TSC hoist sit harness");
		if (chest == null || seat == null)
		{
			if (chest != null)
			{
				Object.Destroy(chest.Root);
			}

			return null;
		}

		OnBone(chest.Root.transform, spine3, FultonBone.Spine3);
		OnBone(seat.Root.transform, pelvis, FultonBone.Pelvis);
		Transform left = LoopFrame(leftThigh, FultonBone.LThigh1, "TSC hoist leg loop left");
		Transform right = LoopFrame(rightThigh, FultonBone.RThigh1, "TSC hoist leg loop right");
		// Each leg loop, and where its strap meets it, rides on its thigh: the same place in the loop's frame as in the seat's.
		MoveTo(seat.Part("LoopLeft"), left);
		MoveTo(seat.Anchor("LegTieLeft"), left);
		MoveTo(seat.Part("LoopRight"), right);
		MoveTo(seat.Anchor("LegTieRight"), right);
		var harness = new HoistHarnessProp(chest, seat, left, right, v2);
		harness.AddSpan(seat.Part("SpanLegLeft"), seat.Anchor("LegTieLeft"));
		harness.AddSpan(seat.Part("SpanLegRight"), seat.Anchor("LegTieRight"));
		harness.AddSpan(seat.Part("SpanRiser"), chest.Anchor("LinkBottom"));
		return harness;
	}

	/// <summary>
	/// Fits the harness over what <paramref name="player"/> wears, from the skin and gear as they are now: the chest harness
	/// round the torso and its armour and rig (closer over a shirt, wider over a plate carrier), the waist belt round the pants
	/// and shirt (gear hangs over it), each leg loop round its thigh. Once per harness; a part that cannot be measured stays as made.
	/// </summary>
	public void Fit(Player player)
	{
		PlayerBody body = player != null ? player.PlayerBody : null;
		if (body == null)
		{
			return;
		}

		try
		{
			var chest = new List<NVector3>(8192);
			Transform chestRoot = _chest.Root.transform;
			if (TryGetSkin(body, EBodyModelPart.Body, out SkinnedMeshRenderer torso))
			{
				Measure(torso, chestRoot, TorsoBones, chest);
			}

			foreach (Renderer renderer in GearRenderers(body))
			{
				Measure(renderer, chestRoot, null, chest);
			}

			_measuredChest = chest;
			FitChest(HoistBandFit.MeasureChest(chest));
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist harness: the chest fit was skipped: {ex.Message}");
		}

		try
		{
			var waist = new List<NVector3>(4096);
			Transform seatRoot = _seat.Root.transform;
			foreach (EBodyModelPart part in new[] { EBodyModelPart.Body, EBodyModelPart.Feet })
			{
				if (TryGetSkin(body, part, out SkinnedMeshRenderer skin))
				{
					Measure(skin, seatRoot, WaistBones, waist);
				}
			}

			FitWaist(HoistBandFit.MeasureBelt(waist, HoistBandFit.Waist));
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist harness: the waist fit was skipped: {ex.Message}");
		}

		try
		{
			if (TryGetSkin(body, EBodyModelPart.Feet, out SkinnedMeshRenderer pants))
			{
				LoopScaleLeft = FitLoop(pants, true, _loopFrameLeft, "Base HumanLThigh");
				LoopScaleRight = FitLoop(pants, false, _loopFrameRight, "Base HumanRThigh");
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist harness: the leg loop fit was skipped: {ex.Message}");
		}

		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC hoist harness fitted: chest {ChestFit}; waist {WaistFit}; leg loops x{LoopScaleLeft:0.00} left, x{LoopScaleRight:0.00} right.");
	}

	/// <summary>
	/// Aims and stretches the straps that join the pieces (from the belay loop to each leg loop and to the master link), as the
	/// body is posed this frame. Call after the pose is written.
	/// </summary>
	public void Update()
	{
		foreach (Span span in _spans)
		{
			span.Aim();
		}
	}

	/// <summary>
	/// Hides any part with a point closer to the camera's lens than <see cref="CameraClearance"/>, and shows it again once
	/// clear (the distance to the part's own points, not to its box).
	/// </summary>
	public void KeepClearOf(Vector3 eye)
	{
		foreach (Part part in _parts)
		{
			part.KeepClearOf(eye);
		}
	}

	/// <summary>Shows every part the lens clearance hid (out of first person).</summary>
	public void ShowAll()
	{
		foreach (Part part in _parts)
		{
			part.Show();
		}
	}

	/// <summary>
	/// Drawn as EFT draws what you wear in first person, its shadow only (<paramref name="bare"/>), or in full: until the body
	/// is drawn in first person, the harness on it would hang in front of you on its own.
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
	}

	public void Dispose()
	{
		foreach (Object owned in new Object[] { _chest?.Root, _seat?.Root, _loopFrameLeft != null ? _loopFrameLeft.gameObject : null,
			         _loopFrameRight != null ? _loopFrameRight.gameObject : null })
		{
			if (owned != null)
			{
				Object.Destroy(owned);
			}
		}

		foreach (Mesh mesh in _ownedMeshes)
		{
			if (mesh != null)
			{
				Object.Destroy(mesh);
			}
		}

		_ownedMeshes.Clear();
		_spans.Clear();
		_parts.Clear();
	}

	private static Transform Bone(Transform[] bones, FultonBone bone) =>
		bones != null && (int)bone < bones.Length ? bones[(int)bone] : null;

	/// <summary>A prop frame on <paramref name="bone"/> as the plugin attaches the Fulton harness: at the bone, its axes the bind pose's world axes.</summary>
	private static void OnBone(Transform root, Transform bone, FultonBone which)
	{
		NQuaternion bind = NQuaternion.Conjugate(FultonSkeleton.BindRotation(which));
		root.SetParent(bone, worldPositionStays: false);
		root.localPosition = Vector3.zero;
		root.localRotation = ToU(bind);
		root.localScale = Vector3.one;
	}

	/// <summary>
	/// The seat's frame as it rides on a thigh: at bind it is the seat's (the pelvis's bind place, the world's axes), and it
	/// moves with the thigh from there (thigh now x bind(thigh)^-1 x the seat at bind).
	/// </summary>
	private static Transform LoopFrame(Transform thigh, FultonBone which, string name)
	{
		var frame = new GameObject(name).transform;
		NQuaternion toThigh = NQuaternion.Conjugate(FultonSkeleton.BindRotation(which));
		NVector3 seat = FultonSkeleton.BindPosition(FultonBone.Pelvis) - FultonSkeleton.BindPosition(which);
		frame.SetParent(thigh, worldPositionStays: false);
		frame.localPosition = ToU(NVector3.Transform(seat, toThigh));
		frame.localRotation = ToU(toThigh);
		frame.localScale = Vector3.one;
		return frame;
	}

	/// <summary>Moves a part or anchor of the seat into <paramref name="frame"/>, at the same local place and turn.</summary>
	private static void MoveTo(Transform t, Transform frame)
	{
		if (t == null)
		{
			return;
		}

		Vector3 position = t.localPosition;
		Quaternion rotation = t.localRotation;
		t.SetParent(frame, worldPositionStays: false);
		t.localPosition = position;
		t.localRotation = rotation;
	}

	private void AddSpan(Transform part, Transform target)
	{
		if (part == null || target == null)
		{
			return;
		}

		MeshFilter filter = part.GetComponent<MeshFilter>();
		float length = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.max.z : 0f;
		if (!(length > 0.01f))
		{
			return;
		}

		_spans.Add(new Span(part, target, length));
	}

	private static bool TryGetSkin(PlayerBody body, EBodyModelPart part, out SkinnedMeshRenderer renderer)
	{
		renderer = null;
		if (body.BodySkins != null && body.BodySkins.TryGetValue(part, out EFT.Visual.LoddedSkin skin) && skin != null &&
		    skin._lods != null && skin._lods.Length > 0 && skin._lods[0] != null)
		{
			renderer = skin._lods[0].SkinnedMeshRenderer;
		}

		return renderer != null;
	}

	/// <summary>The renderers of the armour and the rig the player wears.</summary>
	private static IEnumerable<Renderer> GearRenderers(PlayerBody body)
	{
		foreach (EFT.InventoryLogic.EquipmentSlot slot in new[] { EFT.InventoryLogic.EquipmentSlot.ArmorVest, EFT.InventoryLogic.EquipmentSlot.TacticalVest })
		{
			if (body.SlotViews == null || !body.SlotViews.ContainsKey(slot))
			{
				continue;
			}

			PlayerBody.SlotView view = body.SlotViews.GetByKey(slot);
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
					yield return renderer;
				}
			}
		}
	}

	/// <summary>
	/// The points of one renderer (skinned: as posed now; one LOD) in <paramref name="frame"/>: of a skinned mesh only those
	/// whose main bone is one of <paramref name="bones"/> (all when null), at most about 4000 of them.
	/// </summary>
	private static void Measure(Renderer renderer, Transform frame, HashSet<string> bones, List<NVector3> points, Func<string, bool> boneFilter = null)
	{
		if (renderer == null || !renderer.gameObject.activeInHierarchy)
		{
			return;
		}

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
				Transform[] skinBones = skinned.bones;
				Transform t = skinned.transform;
				bool filtered = bones != null || boneFilter != null;
				int step = Math.Max(1, vertices.Length / 4000);
				for (int i = 0; i < vertices.Length; i += step)
				{
					if (filtered)
					{
						if (weights.Length != vertices.Length || skinBones == null)
						{
							return;
						}

						int b = weights[i].boneIndex0;
						string name = b >= 0 && b < skinBones.Length && skinBones[b] != null ? skinBones[b].name : null;
						if (name == null || (bones != null && !bones.Contains(name)) || (boneFilter != null && !boneFilter(name)))
						{
							continue;
						}
					}

					Vector3 local = frame.InverseTransformPoint(t.position + t.rotation * vertices[i]);
					points.Add(new NVector3(local.x, local.y, local.z));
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
			Vector3 local = frame.InverseTransformPoint(renderer.transform.TransformPoint(rigid[i]));
			points.Add(new NVector3(local.x, local.y, local.z));
		}
	}

	/// <summary>Reshapes the chest harness for <paramref name="fit"/> (FultonHarnessFit's rules), moves the D-rings, and aims the lifting straps at them.</summary>
	private void FitChest(FultonHarnessFit fit)
	{
		ChestFit = fit;
		var surface = new List<NVector3>();
		var triangles = new List<int>();
		var shaped = new List<Transform>();
		foreach (Transform t in Children(_chest.Root.transform))
		{
			if (ChestRigid.Contains(t.name) || ChestFixed.Contains(t.name))
			{
				continue;
			}

			MeshFilter filter = t.GetComponent<MeshFilter>();
			if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
			{
				continue;
			}

			shaped.Add(t);
			int offset = surface.Count;
			foreach (Vector3 v in filter.sharedMesh.vertices)
			{
				surface.Add(ToN(t.localPosition + t.localRotation * v));
			}

			foreach (int i in filter.sharedMesh.triangles)
			{
				triangles.Add(offset + i);
			}
		}

		if (!fit.IsIdentity)
		{
			foreach (Transform t in shaped)
			{
				Reshape(t, p => fit.Apply(p));
			}
		}

		// Each D-ring rides on its strap where it is sewn on, and where the lifting strap is sewn round it goes with it.
		float ringsForward = 0f;
		int rings = 0;
		foreach ((string ring, string seat) in new[] { ("Ring", "RiserSeatRight"), ("RingLeft", "RiserSeatLeft") })
		{
			Transform part = _chest.Part(ring);
			Transform anchor = _chest.Anchor(seat);
			if (part == null)
			{
				continue;
			}

			if (anchor != null)
			{
				ringsForward -= anchor.localPosition.z;
			}

			fit.Rigid(surface, triangles, ToN(part.localPosition), out NVector3 on, out NVector3 to, out NQuaternion turn);
			if (anchor != null)
			{
				anchor.localPosition = ToU(FultonHarnessFit.Carry(ToN(anchor.localPosition), on, to, turn));
			}

			part.localPosition = ToU(FultonHarnessFit.Carry(ToN(part.localPosition), on, to, turn));
			part.localRotation = ToU(turn) * part.localRotation;
			if (anchor != null)
			{
				ringsForward += anchor.localPosition.z;
				rings++;
			}
		}

		if (_v2 && _measuredChest != null)
		{
			// v2: the straps are laid onto the body and gear (the Fulton fit only scales them, between limits).
			ringsForward += ConformV2(shaped, _measuredChest);
		}

		if (_v2 && rings > 0)
		{
			// The v2 link sits a hand's breadth in front of the sternum: over armour it goes forward as far as the D-rings did.
			NVector3 shift = HoistBodyPoseV2.ClampLinkShift(new NVector3(0f, 0f, ringsForward / rings));
			if (shift.Z > 1e-4f)
			{
				LinkShift = shift;
				foreach (Transform t in new[] { _chest.Part("Link"), _chest.Anchor("LinkSeat"), _chest.Anchor("LinkBottom") })
				{
					if (t != null)
					{
						t.localPosition += ToU(shift);
					}
				}

				foreach (string riser in new[] { "RiserLeft", "RiserRight" })
				{
					Transform t = _chest.Part(riser);
					if (t != null)
					{
						t.localPosition += ToU(shift);
					}
				}
			}
		}

		AimRiser("RiserLeft", "RiserSeatLeft");
		AimRiser("RiserRight", "RiserSeatRight");
		Transform left = _chest.Anchor("RiserSeatLeft");
		if (left != null)
		{
			LeftRiserSeat = ToN(left.localPosition);
		}
	}

	/// <summary>
	/// v2: lays the fitted chest harness onto what it was measured over (HoistHarnessConformV2): the straps and belts bend onto
	/// the body, the padded back panel moves whole, each sternal D-ring and its lift strap's seat go with the strap under them.
	/// Returns how far forward the seats went in all (for the link to follow). A failure leaves the Fulton fit as it is.
	/// </summary>
	private float ConformV2(List<Transform> shaped, IReadOnlyList<NVector3> measured)
	{
		try
		{
			var points = new List<NVector3>(4096);
			Transform pad = null;
			foreach (Transform t in shaped)
			{
				if (t.name == "BackPad")
				{
					pad = t;
					continue;
				}

				foreach (Vector3 v in t.GetComponent<MeshFilter>().sharedMesh.vertices)
				{
					points.Add(ToN(t.localPosition + t.localRotation * v));
				}
			}

			HoistHarnessConformV2 conform = HoistHarnessConformV2.Build(measured, points);
			Conform = conform;
			if (conform.IsIdentity)
			{
				return 0f;
			}

			foreach (Transform t in shaped)
			{
				if (!ReferenceEquals(t, pad))
				{
					Reshape(t, p => conform.Apply(p));
				}
			}

			if (pad != null)
			{
				var padPoints = new List<NVector3>();
				foreach (Vector3 v in pad.GetComponent<MeshFilter>().sharedMesh.vertices)
				{
					padPoints.Add(ToN(pad.localPosition + pad.localRotation * v));
				}

				pad.localPosition += ToU(conform.MeanMove(padPoints));
			}

			float forward = 0f;
			foreach ((string ring, string seat) in new[] { ("Ring", "RiserSeatRight"), ("RingLeft", "RiserSeatLeft") })
			{
				Transform part = _chest.Part(ring);
				Transform anchor = _chest.Anchor(seat);
				if (part == null || anchor == null)
				{
					continue;
				}

				NVector3 move = conform.Move(ToN(anchor.localPosition));
				part.localPosition += ToU(move);
				anchor.localPosition += ToU(move);
				forward += move.Z;
			}

			FireSupportPlugin.LogSource?.LogInfo($"TSC hoist harness v2: laid onto the body ({conform.Matched} places measured).");
			return forward;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist harness v2: the lay-on was skipped: {ex.Message}");
			return 0f;
		}
	}

	/// <summary>A lifting strap from the link (its pivot) to where it is sewn round its D-ring, stretched to reach it.</summary>
	private void AimRiser(string riser, string seat)
	{
		Transform part = _chest.Part(riser);
		Transform anchor = _chest.Anchor(seat);
		MeshFilter filter = part != null ? part.GetComponent<MeshFilter>() : null;
		if (anchor == null || filter == null || filter.sharedMesh == null)
		{
			return;
		}

		float authored = filter.sharedMesh.bounds.max.z;
		Vector3 d = anchor.localPosition - part.localPosition;
		if (!(authored > 0.01f) || d.sqrMagnitude < 1e-6f)
		{
			return;
		}

		part.localRotation = Aimed(d, part.localRotation * Vector3.up);
		part.localScale = new Vector3(1f, 1f, Mathf.Max(d.magnitude, MinSpan) / authored);
	}

	/// <summary>Reshapes the waist belt for <paramref name="fit"/>, and moves the belay loop and the straps on it with the belt's front.</summary>
	private void FitWaist(HoistBeltFit fit)
	{
		WaistFit = fit;
		if (fit.Measured == 0)
		{
			return;
		}

		HoistBelt belt = HoistBandFit.Waist;
		Transform beltPart = _seat.Part("Belt");
		if (beltPart != null)
		{
			Reshape(beltPart, p => fit.Apply(p, belt));
		}

		Transform riser = _seat.Part("SpanRiser");
		if (riser == null)
		{
			return;
		}

		Vector3 shift = ToU(fit.Apply(ToN(riser.localPosition), belt)) - riser.localPosition;
		Transform belay = _seat.Part("Body");
		if (belay != null)
		{
			belay.localPosition += shift;
		}

		// The straps' pivots are on the belay loop: they go with it (all three are the seat's).
		foreach (Span span in _spans)
		{
			span.Shift(shift);
		}
	}

	/// <summary>Scales one leg loop round its thigh: the pants' points of that thigh, carried back to the bind pose.</summary>
	private float FitLoop(SkinnedMeshRenderer pants, bool left, Transform frame, string thighPrefix)
	{
		var points = new List<NVector3>(2048);
		Measure(pants, frame, null, points, name => name.StartsWith(thighPrefix, StringComparison.Ordinal));
		HoistBandFit.LoopFrame(left, out NVector3 centre, out NVector3 axis);
		float scale = HoistBandFit.MeasureLoop(points, centre, axis);
		if (Mathf.Abs(scale - 1f) < 1e-4f)
		{
			return 1f;
		}

		Transform loop = _seat.Part(left ? "LoopLeft" : "LoopRight");
		if (loop != null)
		{
			Reshape(loop, p => HoistBandFit.ApplyLoop(p, centre, axis, scale));
		}

		Transform tie = _seat.Anchor(left ? "LegTieLeft" : "LegTieRight");
		if (tie != null)
		{
			tie.localPosition = ToU(HoistBandFit.ApplyLoop(ToN(tie.localPosition), centre, axis, scale));
		}

		return scale;
	}

	/// <summary>Gives <paramref name="t"/> its own copy of its mesh, each point moved by <paramref name="move"/> (in its parent's frame).</summary>
	private void Reshape(Transform t, Func<NVector3, NVector3> move)
	{
		MeshFilter filter = t.GetComponent<MeshFilter>();
		if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
		{
			return;
		}

		Mesh mesh = Object.Instantiate(filter.sharedMesh);
		mesh.name = filter.sharedMesh.name + " (fitted)";
		Vector3[] vertices = mesh.vertices;
		Quaternion back = Quaternion.Inverse(t.localRotation);
		for (int i = 0; i < vertices.Length; i++)
		{
			Vector3 framed = t.localPosition + t.localRotation * vertices[i];
			vertices[i] = back * (ToU(move(ToN(framed))) - t.localPosition);
		}

		// The made normals are kept (as the Fulton harness's fit keeps them): recalculated, the seams of the webbing would show.
		mesh.vertices = vertices;
		mesh.RecalculateBounds();
		filter.sharedMesh = mesh;
		_ownedMeshes.Add(mesh);
		foreach (Part part in _parts)
		{
			if (ReferenceEquals(part.Transform, t))
			{
				part.Resample();
			}
		}
	}

	private static IEnumerable<Transform> Children(Transform root)
	{
		for (int i = 0; i < root.childCount; i++)
		{
			yield return root.GetChild(i);
		}
	}

	/// <summary>A turn whose +Z is along <paramref name="along"/> and whose +Y is as near <paramref name="up"/> as that allows.</summary>
	private static Quaternion Aimed(Vector3 along, Vector3 up)
	{
		Vector3 forward = along.normalized;
		Vector3 face = Vector3.ProjectOnPlane(up, forward);
		return face.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(forward, face.normalized) : Quaternion.FromToRotation(Vector3.forward, forward);
	}

	private static NVector3 ToN(Vector3 v) => new(v.x, v.y, v.z);

	private static Vector3 ToU(NVector3 v) => new(v.X, v.Y, v.Z);

	private static Quaternion ToU(NQuaternion q) => new(q.X, q.Y, q.Z, q.W);

	/// <summary>A strap from a pivot on one piece to a point on another, aimed and stretched every frame.</summary>
	private sealed class Span
	{
		private readonly Transform _part;
		private readonly Transform _target;
		private readonly float _length;
		private readonly Quaternion _turn;
		private Vector3 _pivot;

		public Span(Transform part, Transform target, float length)
		{
			_part = part;
			_target = target;
			_length = length;
			_pivot = part.localPosition;
			_turn = part.localRotation;
		}

		/// <summary>Moves the strap's pivot on its piece by <paramref name="shift"/> (the fit moved the belay loop).</summary>
		public void Shift(Vector3 shift)
		{
			_pivot += shift;
			_part.localPosition = _pivot;
		}

		public void Aim()
		{
			if (_part == null || _target == null || _part.parent == null)
			{
				return;
			}

			Transform frame = _part.parent;
			Vector3 pivot = frame.TransformPoint(_pivot);
			Vector3 d = _target.position - pivot;
			if (d.sqrMagnitude < 1e-8f)
			{
				return;
			}

			// The strap's face keeps its turn on its piece (flat on the body); its length goes to the target.
			Vector3 up = frame.rotation * (_turn * Vector3.up);
			_part.SetPositionAndRotation(pivot, Aimed(d, up));
			_part.localScale = new Vector3(1f, 1f, Mathf.Max(d.magnitude, MinSpan) / _length);
		}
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

		public string Name { get; }

		public Transform Transform { get; }

		public bool Hidden { get; private set; }

		public void SetShadowsOnly(bool only)
		{
			if (_renderer != null)
			{
				_renderer.shadowCastingMode = only ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : _shadows;
			}
		}

		public void Resample()
		{
			MeshFilter filter = _renderer != null ? _renderer.GetComponent<MeshFilter>() : null;
			Mesh mesh = filter != null ? filter.sharedMesh : null;
			if (mesh == null || !mesh.isReadable)
			{
				_samples = Array.Empty<Vector3>();
				return;
			}

			Vector3[] vertices = mesh.vertices;
			int step = Math.Max(1, vertices.Length / MaxSamples);
			int count = (vertices.Length + step - 1) / step;
			_samples = new Vector3[count];
			for (int i = 0, k = 0; i < vertices.Length && k < count; i += step, k++)
			{
				_samples[k] = vertices[i];
			}
		}

		public void KeepClearOf(Vector3 eye)
		{
			if (_renderer == null || Transform == null || _samples.Length == 0)
			{
				return;
			}

			// In the world (the straps are stretched).
			Matrix4x4 toWorld = Transform.localToWorldMatrix;
			float best = float.MaxValue;
			foreach (Vector3 p in _samples)
			{
				best = Math.Min(best, (toWorld.MultiplyPoint3x4(p) - eye).sqrMagnitude);
			}

			float distance = Mathf.Sqrt(best);
			bool hide = Hidden ? distance < CameraClearance + ClearanceHysteresis : distance < CameraClearance;
			if (hide == Hidden)
			{
				return;
			}

			Hidden = hide;
			_renderer.enabled = !hide;
		}

		public void Show()
		{
			if (Hidden && _renderer != null)
			{
				Hidden = false;
				_renderer.enabled = true;
			}
		}
	}
}
