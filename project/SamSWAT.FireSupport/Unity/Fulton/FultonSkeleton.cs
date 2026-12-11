using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The bones of EFT's player skeleton the body on the line poses, in hierarchy order (a parent before its children).</summary>
public enum FultonBone
{
	None = -1,
	Pelvis,
	Spine1,
	Spine2,
	Spine3,
	Ribcage,
	Neck,
	Head,
	LCollarbone,
	LUpperarm,
	LForearm1,
	LForearm2,
	LForearm3,
	LPalm,
	LDigit11,
	LDigit12,
	LDigit13,
	LDigit21,
	LDigit22,
	LDigit23,
	LDigit31,
	LDigit32,
	LDigit33,
	LDigit41,
	LDigit42,
	LDigit43,
	LDigit51,
	LDigit52,
	LDigit53,
	RCollarbone,
	RUpperarm,
	RForearm1,
	RForearm2,
	RForearm3,
	RPalm,
	RDigit11,
	RDigit12,
	RDigit13,
	RDigit21,
	RDigit22,
	RDigit23,
	RDigit31,
	RDigit32,
	RDigit33,
	RDigit41,
	RDigit42,
	RDigit43,
	RDigit51,
	RDigit52,
	RDigit53,
	LThigh1,
	LThigh2,
	LCalf,
	LFoot,
	LToe,
	RThigh1,
	RThigh2,
	RCalf,
	RFoot,
	RToe,
	Count,
}

/// <summary>One bone of the table: its transform name, its parent and its bind-pose local transform.</summary>
public readonly struct FultonBoneData
{
	public FultonBoneData(string name, FultonBone parent, Vector3 localPosition, Quaternion localRotation)
	{
		Name = name;
		Parent = parent;
		LocalPosition = localPosition;
		LocalRotation = localRotation;
	}

	public string Name { get; }
	public FultonBone Parent { get; }
	public Vector3 LocalPosition { get; }
	public Quaternion LocalRotation { get; }
}

/// <summary>
/// EFT's player skeleton ("Base Human", from skeleton.bundle) as the body on the line uses it: the
/// bind pose of every bone it poses, measured read-only from the game (extras/fulton-assets/body,
/// gen_fulton_skeleton.py). Unity's frame and conventions (+Y up, the body facing +Z, the root at the
/// feet); a bone points down its local -X to its child. The live skeleton is checked against this
/// table before a ride (FultonDangleRig), the collarbones with EFT's ribcage turn taken out
/// (<see cref="FultonSkeleton.RibcageTurn"/>), and the body is not posed when they differ.
/// </summary>
public static class FultonSkeleton
{
	public const int Count = (int)FultonBone.Count;

	private static readonly FultonBoneData[] s_bones =
	{
		new("Base HumanPelvis", FultonBone.None, new Vector3(0.000000f, 0.928000f, -0.015220f), new Quaternion(0.4991270f, -0.5008715f, -0.4991269f, 0.5008715f)),
		new("Base HumanSpine1", FultonBone.Pelvis, new Vector3(-0.047185f, -0.003610f, -0.000000f), new Quaternion(-0.0003900f, -0.0000418f, 0.0880364f, 0.9961172f)),
		new("Base HumanSpine2", FultonBone.Spine1, new Vector3(-0.162408f, -0.000000f, 0.000000f), new Quaternion(0.0120451f, -0.0054584f, 0.0182134f, 0.9997467f)),
		new("Base HumanSpine3", FultonBone.Spine2, new Vector3(-0.186132f, -0.000000f, -0.000000f), new Quaternion(-0.0178892f, 0.0079391f, -0.1860854f, 0.9823387f)),
		new("Base HumanRibcage", FultonBone.Spine3, new Vector3(-0.209171f, 0.000000f, -0.000000f), new Quaternion(-0.3427873f, -0.0309057f, -0.1665855f, 0.9240081f)),
		new("Base HumanNeck", FultonBone.Spine3, new Vector3(-0.209412f, -0.003694f, -0.000048f), new Quaternion(0.0047986f, -0.0024417f, -0.0906413f, 0.9958691f)),
		new("Base HumanHead", FultonBone.Neck, new Vector3(-0.113601f, 0.000000f, 0.000000f), new Quaternion(0.0016549f, -0.0005364f, 0.1690118f, 0.9856125f)),
		new("Base HumanLCollarbone", FultonBone.Ribcage, new Vector3(0.003196f, 0.017336f, 0.080119f), new Quaternion(0.0963757f, 0.6941069f, 0.5823923f, 0.4120031f)),
		new("Base HumanLUpperarm", FultonBone.LCollarbone, new Vector3(-0.133374f, 0.000015f, 0.000001f), new Quaternion(-0.0413164f, 0.1362924f, -0.5503744f, 0.8226818f)),
		new("Base HumanLForearm1", FultonBone.LUpperarm, new Vector3(-0.296511f, -0.000000f, 0.000000f), new Quaternion(0.0215104f, 0.0224832f, -0.3200743f, 0.9468814f)),
		new("Base HumanLForearm2", FultonBone.LForearm1, new Vector3(-0.083651f, 0.000000f, 0.000000f), new Quaternion(-0.0326051f, 0.0000000f, -0.0000000f, 0.9994683f)),
		new("Base HumanLForearm3", FultonBone.LForearm2, new Vector3(-0.083651f, -0.000000f, -0.000000f), new Quaternion(-0.0604784f, 0.0000000f, 0.0000000f, 0.9981695f)),
		new("Base HumanLPalm", FultonBone.LForearm3, new Vector3(-0.083651f, -0.000000f, 0.000000f), new Quaternion(-0.7293949f, 0.0271705f, 0.0190317f, 0.6832882f)),
		new("Base HumanLDigit11", FultonBone.LPalm, new Vector3(-0.041277f, -0.020866f, 0.040041f), new Quaternion(0.5806051f, 0.3273393f, 0.0345061f, 0.7446852f)),
		new("Base HumanLDigit12", FultonBone.LDigit11, new Vector3(-0.039770f, -0.000000f, 0.000000f), new Quaternion(-0.0118562f, -0.0001384f, 0.0790660f, 0.9967989f)),
		new("Base HumanLDigit13", FultonBone.LDigit12, new Vector3(-0.037273f, -0.000000f, 0.000000f), new Quaternion(0.0132583f, -0.0172066f, 0.1573855f, 0.9872983f)),
		new("Base HumanLDigit21", FultonBone.LPalm, new Vector3(-0.105337f, 0.000316f, 0.036054f), new Quaternion(0.0215189f, -0.0207114f, 0.1855349f, 0.9821837f)),
		new("Base HumanLDigit22", FultonBone.LDigit21, new Vector3(-0.056215f, 0.000000f, -0.000000f), new Quaternion(-0.0038448f, 0.0021642f, 0.2459950f, 0.9692611f)),
		new("Base HumanLDigit23", FultonBone.LDigit22, new Vector3(-0.027150f, 0.000000f, -0.000000f), new Quaternion(0.0056221f, -0.0077596f, 0.1933971f, 0.9810738f)),
		new("Base HumanLDigit31", FultonBone.LPalm, new Vector3(-0.107502f, 0.011886f, 0.008879f), new Quaternion(-0.0074679f, -0.0415208f, 0.2305277f, 0.9721509f)),
		new("Base HumanLDigit32", FultonBone.LDigit31, new Vector3(-0.058767f, 0.000000f, -0.000000f), new Quaternion(0.0067800f, -0.0302636f, 0.2223171f, 0.9744810f)),
		new("Base HumanLDigit33", FultonBone.LDigit32, new Vector3(-0.033499f, -0.000000f, -0.000000f), new Quaternion(0.0073567f, 0.0000704f, 0.2506323f, 0.9680544f)),
		new("Base HumanLDigit41", FultonBone.LPalm, new Vector3(-0.105144f, 0.009927f, -0.016265f), new Quaternion(-0.0207550f, -0.1153192f, 0.2256350f, 0.9671399f)),
		new("Base HumanLDigit42", FultonBone.LDigit41, new Vector3(-0.050606f, 0.000000f, -0.000000f), new Quaternion(-0.0130672f, -0.0237077f, 0.3098172f, 0.9504107f)),
		new("Base HumanLDigit43", FultonBone.LDigit42, new Vector3(-0.030035f, 0.000000f, 0.000000f), new Quaternion(-0.0060024f, -0.0112999f, 0.1278866f, 0.9917063f)),
		new("Base HumanLDigit51", FultonBone.LPalm, new Vector3(-0.098697f, 0.002118f, -0.038634f), new Quaternion(-0.0790509f, -0.1732690f, 0.2609435f, 0.9463812f)),
		new("Base HumanLDigit52", FultonBone.LDigit51, new Vector3(-0.040163f, 0.000000f, -0.000000f), new Quaternion(0.0004024f, -0.0490361f, 0.3207143f, 0.9459057f)),
		new("Base HumanLDigit53", FultonBone.LDigit52, new Vector3(-0.019784f, 0.000000f, -0.000000f), new Quaternion(0.0074261f, 0.0105468f, 0.1157749f, 0.9931917f)),
		new("Base HumanRCollarbone", FultonBone.Ribcage, new Vector3(-0.013646f, 0.080755f, 0.004657f), new Quaternion(-0.4785931f, 0.7234192f, 0.0875803f, -0.4898399f)),
		new("Base HumanRUpperarm", FultonBone.RCollarbone, new Vector3(-0.118286f, -0.061516f, -0.003827f), new Quaternion(0.0727439f, -0.1409800f, -0.3365535f, 0.9282051f)),
		new("Base HumanRForearm1", FultonBone.RUpperarm, new Vector3(-0.296510f, -0.000000f, 0.000000f), new Quaternion(-0.0215080f, -0.0225643f, -0.3210902f, 0.9465355f)),
		new("Base HumanRForearm2", FultonBone.RForearm1, new Vector3(-0.083652f, -0.000000f, -0.000000f), new Quaternion(0.0329394f, 0.0000002f, -0.0000004f, 0.9994574f)),
		new("Base HumanRForearm3", FultonBone.RForearm2, new Vector3(-0.083652f, -0.000000f, -0.000000f), new Quaternion(0.0613064f, 0.0000005f, -0.0000010f, 0.9981190f)),
		new("Base HumanRPalm", FultonBone.RForearm3, new Vector3(-0.083652f, -0.000000f, 0.000000f), new Quaternion(0.7296978f, -0.0270772f, 0.0192092f, 0.6829635f)),
		new("Base HumanRDigit11", FultonBone.RPalm, new Vector3(-0.041277f, -0.020866f, -0.040041f), new Quaternion(-0.5806074f, -0.3273396f, 0.0345035f, 0.7446834f)),
		new("Base HumanRDigit12", FultonBone.RDigit11, new Vector3(-0.039770f, 0.000000f, -0.000000f), new Quaternion(0.0118590f, 0.0001389f, 0.0790632f, 0.9967991f)),
		new("Base HumanRDigit13", FultonBone.RDigit12, new Vector3(-0.037273f, 0.000000f, -0.000000f), new Quaternion(-0.0132581f, 0.0172068f, 0.1573836f, 0.9872986f)),
		new("Base HumanRDigit21", FultonBone.RPalm, new Vector3(-0.105337f, 0.000316f, -0.036054f), new Quaternion(-0.0215189f, 0.0207113f, 0.1855351f, 0.9821836f)),
		new("Base HumanRDigit22", FultonBone.RDigit21, new Vector3(-0.056215f, -0.000000f, 0.000000f), new Quaternion(0.0038448f, -0.0021644f, 0.2459953f, 0.9692610f)),
		new("Base HumanRDigit23", FultonBone.RDigit22, new Vector3(-0.027150f, -0.000000f, -0.000000f), new Quaternion(-0.0056221f, 0.0077594f, 0.1933969f, 0.9810738f)),
		new("Base HumanRDigit31", FultonBone.RPalm, new Vector3(-0.107502f, 0.011886f, -0.008879f), new Quaternion(0.0074679f, 0.0415207f, 0.2305277f, 0.9721509f)),
		new("Base HumanRDigit32", FultonBone.RDigit31, new Vector3(-0.058767f, 0.000000f, 0.000000f), new Quaternion(-0.0067800f, 0.0302635f, 0.2223169f, 0.9744810f)),
		new("Base HumanRDigit33", FultonBone.RDigit32, new Vector3(-0.033499f, -0.000000f, -0.000000f), new Quaternion(-0.0073567f, -0.0000706f, 0.2506322f, 0.9680545f)),
		new("Base HumanRDigit41", FultonBone.RPalm, new Vector3(-0.105145f, 0.009927f, 0.016265f), new Quaternion(0.0207549f, 0.1153190f, 0.2256352f, 0.9671399f)),
		new("Base HumanRDigit42", FultonBone.RDigit41, new Vector3(-0.050606f, -0.000000f, 0.000000f), new Quaternion(0.0130672f, 0.0237074f, 0.3098173f, 0.9504107f)),
		new("Base HumanRDigit43", FultonBone.RDigit42, new Vector3(-0.030035f, 0.000000f, -0.000000f), new Quaternion(0.0060023f, 0.0112997f, 0.1278867f, 0.9917063f)),
		new("Base HumanRDigit51", FultonBone.RPalm, new Vector3(-0.098697f, 0.002118f, 0.038634f), new Quaternion(0.0790510f, 0.1732688f, 0.2609434f, 0.9463812f)),
		new("Base HumanRDigit52", FultonBone.RDigit51, new Vector3(-0.040163f, -0.000000f, -0.000000f), new Quaternion(-0.0004025f, 0.0490358f, 0.3207144f, 0.9459057f)),
		new("Base HumanRDigit53", FultonBone.RDigit52, new Vector3(-0.019784f, 0.000000f, 0.000000f), new Quaternion(-0.0074263f, -0.0105470f, 0.1157750f, 0.9931917f)),
		new("Base HumanLThigh1", FultonBone.Pelvis, new Vector3(-0.007301f, 0.020806f, 0.090906f), new Quaternion(-0.1061407f, 0.9921497f, 0.0291985f, 0.0593354f)),
		new("Base HumanLThigh2", FultonBone.LThigh1, new Vector3(-0.228115f, -0.000000f, -0.000000f), new Quaternion(-0.0027069f, -0.0000000f, 0.0000000f, 0.9999964f)),
		new("Base HumanLCalf", FultonBone.LThigh2, new Vector3(-0.228115f, 0.000000f, 0.000000f), new Quaternion(-0.0026022f, -0.0168101f, 0.2764939f, 0.9608651f)),
		new("Base HumanLFoot", FultonBone.LCalf, new Vector3(-0.460251f, 0.000000f, -0.000000f), new Quaternion(-0.0546209f, 0.0521959f, -0.7215331f, 0.6882457f)),
		new("Base HumanLToe", FultonBone.LFoot, new Vector3(-0.154505f, -0.000000f, -0.000000f), new Quaternion(-0.0002995f, 0.0027827f, -0.1434476f, 0.9896539f)),
		new("Base HumanRThigh1", FultonBone.Pelvis, new Vector3(-0.007301f, 0.020806f, -0.090906f), new Quaternion(-0.1061390f, 0.9921499f, -0.0291985f, -0.0593354f)),
		new("Base HumanRThigh2", FultonBone.RThigh1, new Vector3(-0.228115f, -0.000000f, 0.000000f), new Quaternion(0.0027220f, 0.0000000f, 0.0000000f, 0.9999963f)),
		new("Base HumanRCalf", FultonBone.RThigh2, new Vector3(-0.228115f, 0.000000f, -0.000000f), new Quaternion(0.0026384f, 0.0165749f, 0.2765127f, 0.9608637f)),
		new("Base HumanRFoot", FultonBone.RCalf, new Vector3(-0.460251f, 0.000000f, 0.000000f), new Quaternion(0.0551234f, -0.0513798f, -0.7216080f, 0.6881885f)),
		new("Base HumanRToe", FultonBone.RFoot, new Vector3(-0.154505f, 0.000000f, 0.000000f), new Quaternion(0.0004310f, -0.0036877f, -0.1433084f, 0.9896711f)),
	};

	private static readonly Quaternion[] s_bindWorldRotation = new Quaternion[Count];
	private static readonly Vector3[] s_bindWorldPosition = new Vector3[Count];

	static FultonSkeleton()
	{
		for (int i = 0; i < Count; i++)
		{
			FultonBoneData bone = s_bones[i];
			if (bone.Parent == FultonBone.None)
			{
				s_bindWorldRotation[i] = bone.LocalRotation;
				s_bindWorldPosition[i] = bone.LocalPosition;
				continue;
			}

			int p = (int)bone.Parent;
			s_bindWorldRotation[i] = Quaternion.Normalize(s_bindWorldRotation[p] * bone.LocalRotation);
			s_bindWorldPosition[i] = s_bindWorldPosition[p] + Vector3.Transform(bone.LocalPosition, s_bindWorldRotation[p]);
		}
	}

	public static FultonBoneData Bone(FultonBone bone) => s_bones[(int)bone];

	public static string Name(FultonBone bone) => s_bones[(int)bone].Name;

	public static FultonBone Parent(FultonBone bone) => s_bones[(int)bone].Parent;

	public static Vector3 LocalPosition(FultonBone bone) => s_bones[(int)bone].LocalPosition;

	public static Quaternion LocalRotation(FultonBone bone) => s_bones[(int)bone].LocalRotation;

	/// <summary>The bone in the bind pose, the root at the origin.</summary>
	public static Quaternion BindRotation(FultonBone bone) => s_bindWorldRotation[(int)bone];

	public static Vector3 BindPosition(FultonBone bone) => s_bindWorldPosition[(int)bone];

	/// <summary>The bone on the given side: <paramref name="left"/> picks the L bone of a pair.</summary>
	public static FultonBone Side(FultonBone leftBone, bool left)
	{
		if (left)
		{
			return leftBone;
		}

		return leftBone switch
		{
			>= FultonBone.LCollarbone and <= FultonBone.LDigit53 => leftBone + (FultonBone.RCollarbone - FultonBone.LCollarbone),
			>= FultonBone.LThigh1 and <= FultonBone.LToe => leftBone + (FultonBone.RThigh1 - FultonBone.LThigh1),
			_ => leftBone,
		};
	}

	/// <summary>A finger's bone: <paramref name="finger"/> 1 (thumb) to 5 (little finger), <paramref name="joint"/> 1 (base) to 3 (tip).</summary>
	public static FultonBone Digit(bool left, int finger, int joint)
	{
		if (finger < 1 || finger > 5 || joint < 1 || joint > 3)
		{
			throw new ArgumentOutOfRangeException(nameof(finger));
		}

		return Side(FultonBone.LDigit11 + (finger - 1) * 3 + (joint - 1), left);
	}

	/// <summary>The bone named <paramref name="name"/>, or None.</summary>
	public static FultonBone Find(string name)
	{
		for (int i = 0; i < Count; i++)
		{
			if (string.Equals(s_bones[i].Name, name, StringComparison.Ordinal))
			{
				return (FultonBone)i;
			}
		}

		return FultonBone.None;
	}

	/// <summary>A bone of the arms' root on the ribcage (the bones whose place on it EFT's ribcage turn moves).</summary>
	public static bool IsOnRibcage(FultonBone bone) => bone is FultonBone.LCollarbone or FultonBone.RCollarbone;

	/// <summary>
	/// The upper arms. In first person EFT moves them every frame toward its first-person arms' upper arms
	/// (PlayerBones.SetShoulders, from the player's late update, by how much the arms' animation asks; 2–11 cm
	/// in game), so their places on the collarbones are EFT's of the moment, not the skeleton's: they are not
	/// checked, and they are put back where the skeleton has them as the arms take the pose
	/// (<see cref="PlacesToPose"/>).
	/// </summary>
	public static bool IsMovedByEft(FultonBone bone) => bone is FultonBone.LUpperarm or FultonBone.RUpperarm;

	/// <summary>How much of the pose a bone takes: the arms' weight for the arms and hands, the legs' for the legs and feet, the torso's for the rest.</summary>
	public static float WeightOf(FultonBone bone, float torso, float arms, float legs) => bone switch
	{
		>= FultonBone.LCollarbone and <= FultonBone.RDigit53 => arms,
		>= FultonBone.LThigh1 and <= FultonBone.RToe => legs,
		_ => torso,
	};

	/// <summary>
	/// How far EFT has turned the ribcage away from the arms this frame. EFT's first-person field-of-view
	/// compensation (FirstPersonStrategy.ApplyFovAdjustments, at any field of view over 50, every frame in
	/// first person) turns the ribcage to the hands' rotation (the look), puts its special children (the
	/// collarbones, and the arms with them) back where they were, and then squashes it along the look.
	/// The ribcage carries no skin, so nothing shows, but the collarbones then hang from it at other places
	/// than this table's, up to 16 cm away (2 x 8 cm, turned half round). Returns the turn taking the
	/// table's collarbone places to <paramref name="left"/> and <paramref name="right"/> (their local
	/// positions on the ribcage now): identity when nothing turned it. <paramref name="misfit"/> is how far
	/// the turned places are from those, m (a skeleton of other proportions shows there; infinity when the
	/// places cannot be read).
	/// </summary>
	public static Quaternion RibcageTurn(Vector3 left, Vector3 right, out float misfit)
	{
		Vector3 bindLeft = LocalPosition(FultonBone.LCollarbone);
		Vector3 bindRight = LocalPosition(FultonBone.RCollarbone);
		if (!TryFrame(bindLeft, bindRight, out Quaternion bind) || !TryFrame(left, right, out Quaternion live))
		{
			misfit = float.PositiveInfinity;
			return Quaternion.Identity;
		}

		Quaternion turn = Quaternion.Normalize(live * Quaternion.Conjugate(bind));
		misfit = MathF.Max(
			Vector3.Distance(Vector3.Transform(bindLeft, turn), left),
			Vector3.Distance(Vector3.Transform(bindRight, turn), right));
		return turn;
	}

	/// <summary>The angle of a turn, degrees (0 to 180).</summary>
	public static float Degrees(Quaternion turn)
	{
		float w = MathF.Min(1f, MathF.Abs(Quaternion.Normalize(turn).W));
		return 2f * MathF.Acos(w) * (180f / MathF.PI);
	}

	/// <summary>
	/// EFT's local rotations (as read off its skeleton) with the ribcage's turn (<see cref="RibcageTurn"/>)
	/// taken out: the table's frame, the one the pose is solved in. The world pose is the same.
	/// </summary>
	public static void TakeOutRibcageTurn(Quaternion[] local, Quaternion turn)
	{
		local[(int)FultonBone.Ribcage] = Quaternion.Normalize(local[(int)FultonBone.Ribcage] * turn);
		Quaternion back = Quaternion.Conjugate(turn);
		local[(int)FultonBone.LCollarbone] = Quaternion.Normalize(back * local[(int)FultonBone.LCollarbone]);
		local[(int)FultonBone.RCollarbone] = Quaternion.Normalize(back * local[(int)FultonBone.RCollarbone]);
	}

	/// <summary>
	/// The turn the pose is written with (<see cref="WithRibcageTurn"/>): the ribcage keeps the world rotation
	/// EFT gave it this frame (<paramref name="eftRibcage"/>, read before the pose is written), so its squash
	/// stays along the look and whatever EFT hangs on it keeps EFT's turn (and, where only the arms are posed,
	/// its place), and the collarbones are put on it so that the world pose is the solver's
	/// (<paramref name="posedRibcage"/>, the solver's world rotation of the ribcage). Where only the arms are
	/// posed it is EFT's turn as read (<see cref="RibcageTurn"/>).
	/// </summary>
	public static Quaternion WriteTurn(Quaternion eftRibcage, Quaternion posedRibcage) =>
		Quaternion.Normalize(Quaternion.Conjugate(eftRibcage) * posedRibcage);

	/// <summary>
	/// A solved bone's local rotation as written to EFT's skeleton with a ribcage turn put back (the write
	/// turn, <see cref="WriteTurn"/>): the same world pose, the ribcage turned as EFT has it.
	/// </summary>
	public static Quaternion WithRibcageTurn(FultonBone bone, Quaternion local, Quaternion turn)
	{
		if (bone == FultonBone.Ribcage)
		{
			return Quaternion.Normalize(local * Quaternion.Conjugate(turn));
		}

		return IsOnRibcage(bone) ? Quaternion.Normalize(turn * local) : local;
	}

	/// <summary>A bone's place on its parent with the ribcage's turn put back (the collarbones' turned; the rest are the table's).</summary>
	public static Vector3 LocalPositionWithRibcageTurn(FultonBone bone, Quaternion turn) =>
		IsOnRibcage(bone) ? Vector3.Transform(LocalPosition(bone), turn) : LocalPosition(bone);

	/// <summary>
	/// The places the pose is solved and written with this frame (<see cref="FultonBodyInput.Places"/>; the
	/// collarbones' in the table's frame, EFT's ribcage turn <paramref name="readTurn"/> taken out): each bone's
	/// place on its parent from where EFT has it (<paramref name="live"/>) toward the table's by how much of
	/// the pose the bone takes (<see cref="WeightOf"/>). EFT moves some places itself: the collarbones with its
	/// ribcage turn (<see cref="RibcageTurn"/>), the upper arms with its first-person shoulders
	/// (<see cref="IsMovedByEft"/>) and, in some of its animations, the spine (3.5 cm seen in game). A bone the
	/// pose takes has the skeleton's own place; a bone it does not take keeps EFT's, and the solver poses the
	/// skeleton as it is, so nothing EFT still animates moves. A place that cannot be read is the table's.
	/// </summary>
	public static void PlacesToPose(Vector3[] live, Quaternion readTurn, float torso, float arms, float legs, Vector3[] places)
	{
		Quaternion back = Quaternion.Conjugate(readTurn);
		places[0] = LocalPosition(FultonBone.Pelvis);
		for (int i = 1; i < Count; i++)
		{
			var bone = (FultonBone)i;
			Vector3 at = IsOnRibcage(bone) ? Vector3.Transform(live[i], back) : live[i];
			if (!float.IsFinite(at.X + at.Y + at.Z))
			{
				at = LocalPosition(bone);
			}

			places[i] = Vector3.Lerp(at, LocalPosition(bone), Math.Clamp(WeightOf(bone, torso, arms, legs), 0f, 1f));
		}
	}

	/// <summary>
	/// A place the pose was solved with (<see cref="PlacesToPose"/>) as written to EFT's skeleton: a
	/// collarbone's on the ribcage as EFT turned it (the write turn, <see cref="WriteTurn"/>), the rest as they are.
	/// </summary>
	public static Vector3 PlaceToWrite(FultonBone bone, Vector3 place, Quaternion writeTurn) =>
		IsOnRibcage(bone) ? Vector3.Transform(place, writeTurn) : place;

	/// <summary>How far one bone's place on its parent (<paramref name="local"/>) is from the table's, m: a collarbone's with the ribcage's turn taken out; infinity when it cannot be read.</summary>
	public static float PlaceOff(FultonBone bone, Vector3 local, Quaternion turn)
	{
		Vector3 place = IsOnRibcage(bone) ? Vector3.Transform(local, Quaternion.Conjugate(turn)) : local;
		float off = Vector3.Distance(place, LocalPosition(bone));
		return float.IsFinite(off) ? off : float.PositiveInfinity;
	}

	/// <summary>
	/// How far a skeleton's bones are from this table's places, m, and the furthest one
	/// (<paramref name="worst"/>, None when all are in place): <paramref name="local"/> holds every bone's
	/// local position (the pelvis's is not compared), the collarbones' compared with the ribcage's turn
	/// (<paramref name="turn"/>, <see cref="RibcageTurn"/>) taken out (<see cref="PlaceOff"/>), the upper
	/// arms' not at all (<see cref="IsMovedByEft"/>). A place that cannot be read counts as infinitely far.
	/// </summary>
	public static float Misfit(Vector3[] local, out FultonBone worst, out Quaternion turn)
	{
		turn = RibcageTurn(local[(int)FultonBone.LCollarbone], local[(int)FultonBone.RCollarbone], out _);
		float most = 0f;
		worst = FultonBone.None;
		for (int i = 1; i < Count; i++)
		{
			var bone = (FultonBone)i;
			if (IsMovedByEft(bone))
			{
				continue;
			}

			float off = PlaceOff(bone, local[i], turn);
			if (off > most)
			{
				most = off;
				worst = bone;
			}
		}

		return most;
	}

	/// <summary>The rotation taking +X to <paramref name="a"/> and +Y into the plane of <paramref name="a"/> and <paramref name="b"/> (toward <paramref name="b"/>).</summary>
	private static bool TryFrame(Vector3 a, Vector3 b, out Quaternion frame)
	{
		Vector3 normal = Vector3.Cross(a, b);
		if (!(a.LengthSquared() > 1e-8f) || !(normal.LengthSquared() > 1e-12f) || !float.IsFinite(normal.X + normal.Y + normal.Z))
		{
			frame = Quaternion.Identity;
			return false;
		}

		Vector3 x = Vector3.Normalize(a);
		Vector3 z = Vector3.Normalize(normal);
		Vector3 y = Vector3.Cross(z, x);
		var rows = new Matrix4x4(
			x.X, x.Y, x.Z, 0f,
			y.X, y.Y, y.Z, 0f,
			z.X, z.Y, z.Z, 0f,
			0f, 0f, 0f, 1f);
		frame = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rows));
		return true;
	}
}
