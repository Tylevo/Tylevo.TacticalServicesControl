// The suit-up (FultonDonning) as the plugin poses it, for preview_don.py: EFT's whole skeleton posed by
// FultonBodySolver's standing pose frame by frame, the eye and the view, and every point of the harness
// where FultonHarnessRig puts it (the fitted harness, packed in the kit, in the hands, going over the head
// and onto the body). The suit-up's own frame: the player's spot on the ground at the origin, facing +Z,
// the kit's bag straight ahead (FultonDonning.KitDistance).
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

internal static class DonExport
{
	/// <summary>One part of the harness as the payload has it and as the fit leaves it (harness frame).</summary>
	internal sealed class Part
	{
		public string Name = string.Empty;
		/// <summary>Each point as authored, and as fitted over the outfit (harness frame).</summary>
		public Vector3[] Authored = Array.Empty<Vector3>();
		public Vector3[] Fitted = Array.Empty<Vector3>();
		public FultonHarnessSkin[] Skin = Array.Empty<FultonHarnessSkin>();
	}

	/// <summary>EFT's pose with the weapon put away, as the preview stands it before and after: the arms down at the sides.</summary>
	internal static Quaternion[] Rest(FultonDonContext context)
	{
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var frame = new FultonDonFrame();
		FultonDonning.Sample(0f, context, frame);
		Fill(input, frame, 1f);
		input.ArmWeight = 1f;
		foreach (bool left in new[] { true, false })
		{
			float side = left ? -1f : 1f;
			FultonGrip hang = FultonBodySolver.HandGrip(new Vector3(0.24f * side, 0.86f, -0.01f), new Vector3(0.1f * side, -1f, 0.05f),
				new Vector3(-side, 0f, 0f), left);
			if (left)
			{
				input.HoldLeft = hang;
				input.HoldLeftWeight = 1f;
				input.FingerCurlLeft = 0.25f;
				input.ThumbWrapLeft = 0.2f;
				input.ElbowPoleLeft = new Vector3(-0.4f, -0.2f, -1f);
			}
			else
			{
				input.HoldRight = hang;
				input.HoldRightWeight = 1f;
				input.FingerCurlRight = 0.25f;
				input.ThumbWrapRight = 0.2f;
				input.ElbowPoleRight = new Vector3(0.4f, -0.2f, -1f);
			}
		}

		input.Look = Vector3.UnitZ;
		FultonBodySolver.Solve(input, output);
		var rest = new Quaternion[FultonSkeleton.Count];
		Array.Copy(output.Local, rest, rest.Length);
		return rest;
	}

	private static void Fill(FultonBodyInput input, FultonDonFrame frame, float weight)
	{
		input.Standing = true;
		input.Body = Quaternion.Identity;
		input.PelvisTarget = frame.Pelvis;
		input.PelvisTilt = frame.PelvisTilt;
		input.Key = frame.Key;
		input.FootLeft = frame.FootLeft;
		input.FootRight = frame.FootRight;
		input.KneePoleLeft = frame.KneeLeft;
		input.KneePoleRight = frame.KneeRight;
		input.TorsoWeight = weight;
		input.LegWeight = weight;
		input.GripLeft = default;
		input.GripRight = default;
		input.RingInSpine3 = Vector3.Zero;
	}

	public static void Write(string path, string payloadPath, BodyExport.Harness rigid, float fps, string only)
	{
		List<Part> parts = LoadParts(payloadPath, rigid);
		var context = FultonDonContext.Level;
		var don = new FultonDonHarness
		{
			Fit = rigid.Fit,
			GripLeft = rigid.GripLeft,
			GripRight = rigid.GripRight,
			Ring = rigid.Rigid.TryGetValue("Ring", out var ring) ? ring.Position : new Vector3(0.15f, 0.17f, 0.228f),
		};
		Quaternion[] rest = Rest(context);
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var frame = new FultonDonFrame();
		var bend = new FultonHarnessBend();
		var sb = new StringBuilder();
		string binPath = Path.ChangeExtension(path, ".f32");
		using var bin = new BinaryWriter(File.Create(binPath));
		sb.Append("{\"bones\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => $"\"{FultonSkeleton.Name((FultonBone)i)}\"")));
		// Each bone's parent (-1 for the pelvis) and its place and turn on it in EFT's bind pose: the animator's armature is built from these.
		sb.Append("],\"parents\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => ((int)FultonSkeleton.Parent((FultonBone)i)).ToString(CultureInfo.InvariantCulture))));
		sb.Append("],\"bind\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => $"[{V(FultonSkeleton.LocalPosition((FultonBone)i))},{Q(FultonSkeleton.LocalRotation((FultonBone)i))}]")));
		sb.Append($"],\"fps\":{F(fps)},\"duration\":{F(FultonDonning.Duration)},\"fit\":[{F(rigid.Fit.Side)},{F(rigid.Fit.Front)},{F(rigid.Fit.Back)}],");
		sb.Append($"\"kit\":{V(context.Kit)},\"parts\":[{string.Join(",", parts.Select(p => $"[\"{p.Name}\",{p.Fitted.Length}]"))}],\"frames\":[");
		int count = (int)MathF.Floor(FultonDonning.Duration * fps) + 1;
		var times = new List<float>();
		if (only.Length > 0)
		{
			times.AddRange(only.Split(',').Select(float.Parse));
		}
		else
		{
			for (int k = 0; k < count; k++)
			{
				times.Add(k / fps);
			}
		}

		for (int k = 0; k < times.Count; k++)
		{
			float time = times[k];
			FultonDonning.Sample(time, context, frame);
			// First the body without the arms: where Spine3 is, so the harness can be put on it.
			Fill(input, frame, frame.Weight);
			input.Animated = rest;
			input.ArmWeight = 0f;
			input.HoldLeft = default;
			input.HoldRight = default;
			input.HoldLeftWeight = 0f;
			input.HoldRightWeight = 0f;
			input.Look = Vector3.UnitZ;
			FultonBodySolver.Solve(input, output);
			Vector3 eye = output.Eye;
			Place(frame, output, rigid.Fit, out Vector3 harnessAt, out Quaternion harnessTurn);

			FultonGrip left = HandAt(frame, true, don, harnessAt, harnessTurn, output);
			FultonGrip right = HandAt(frame, false, don, harnessAt, harnessTurn, output);
			input.ArmWeight = frame.Weight;
			input.HoldLeft = left;
			input.HoldRight = right;
			input.HoldLeftWeight = 1f;
			input.HoldRightWeight = 1f;
			input.FingerCurlLeft = frame.CurlLeft;
			input.FingerCurlRight = frame.CurlRight;
			input.ThumbWrapLeft = frame.ThumbLeft;
			input.ThumbWrapRight = frame.ThumbRight;
			input.ElbowPoleLeft = frame.ElbowLeft;
			input.ElbowPoleRight = frame.ElbowRight;
			for (int pass = 0; pass < 2; pass++)
			{
				input.Look = LookDirection(frame, don, harnessAt, harnessTurn, output, eye, context);
				FultonBodySolver.Solve(input, output);
				eye = output.Eye;
				Place(frame, output, rigid.Fit, out harnessAt, out harnessTurn);
				input.HoldLeft = HandAt(frame, true, don, harnessAt, harnessTurn, output);
				input.HoldRight = HandAt(frame, false, don, harnessAt, harnessTurn, output);
			}

			FultonBodySolver.Solve(input, output);
			Place(frame, output, rigid.Fit, out harnessAt, out harnessTurn);

			// The harness, every point of every part where it is this frame (world), its hinges set once for the frame's pose.
			FultonHarnessRig.Bend(frame.Pose, rigid.Fit, bend);
			foreach (Part part in parts)
			{
				for (int i = 0; i < part.Fitted.Length; i++)
				{
					Vector3 p = FultonDonning.PointOf(part.Skin[i], part.Fitted[i], bend, harnessAt, harnessTurn, out _, frame.Squash);
					bin.Write(p.X);
					bin.Write(p.Y);
					bin.Write(p.Z);
				}
			}

			if (k > 0)
			{
				sb.Append(',');
			}

			sb.Append($"{{\"t\":{F(time)},\"weight\":{F(frame.Weight)},\"worn\":{F(frame.Worn)},\"packed\":{(frame.Packed ? "true" : "false")},");
			sb.Append($"\"pose\":[{F(frame.Pose.Front)},{F(frame.Pose.Back)},{F(frame.Pose.SideLeft)},{F(frame.Pose.SideRight)}],");
			sb.Append($"\"holds\":[\"{frame.HoldLeft}>{frame.NextLeft}:{F(frame.MoveLeft)}\",\"{frame.HoldRight}>{frame.NextRight}:{F(frame.MoveRight)}\"],");
			sb.Append($"\"look\":\"{frame.Look}>{frame.NextLook}\",\"eye\":{V(output.Eye)},\"view\":{V(output.Look)},\"limited\":{(output.LookLimited ? "true" : "false")},");
			sb.Append($"\"gripError\":[{F(output.GripErrorLeft)},{F(output.GripErrorRight)}],\"elbow\":[{F(output.ElbowLeft)},{F(output.ElbowRight)}],");
			sb.Append($"\"wrist\":[{F(output.WristLeft)},{F(output.WristRight)}],\"harness\":[{V(harnessAt)},{Q(harnessTurn)}],\"bones\":[");
			for (int i = 0; i < FultonSkeleton.Count; i++)
			{
				if (i > 0)
				{
					sb.Append(',');
				}

				Vector3 p = output.WorldPosition[i];
				Quaternion q = output.WorldRotation[i];
				sb.Append($"[{F(p.X)},{F(p.Y)},{F(p.Z)},{F(q.X)},{F(q.Y)},{F(q.Z)},{F(q.W)}]");
			}

			sb.Append("]}");
		}

		sb.Append("]}");
		File.WriteAllText(path, sb.ToString());
		Console.WriteLine($"don: {times.Count} frames over {FultonDonning.Duration:0.0}s, {parts.Sum(p => p.Fitted.Length)} harness points a frame -> {binPath}");
	}

	/// <summary>The harness frame this frame: in the hands, or on Spine3 as attached (FultonHarnessProp.Attach), blended by how worn it is.</summary>
	private static void Place(FultonDonFrame frame, FultonBodyOutput output, FultonHarnessFit fit, out Vector3 position, out Quaternion rotation)
	{
		FultonDonning.HeldPlacement(frame, fit, out Vector3 heldAt, out Quaternion heldTurn);
		Vector3 spine3 = output.WorldPosition[(int)FultonBone.Spine3];
		Quaternion worn = Quaternion.Normalize(output.WorldRotation[(int)FultonBone.Spine3] * BodyExport.Harness.InSpine3);
		position = Vector3.Lerp(heldAt, spine3, frame.Worn);
		rotation = Quaternion.Normalize(Quaternion.Slerp(heldTurn, worn, frame.Worn));
	}

	private static FultonGrip HandAt(FultonDonFrame frame, bool left, FultonDonHarness don, Vector3 at, Quaternion turn, FultonBodyOutput output) =>
		FultonDonning.HandAt(frame, left, don, at, turn, output.WorldPosition[(int)(left ? FultonBone.LUpperarm : FultonBone.RUpperarm)]);

	private static Vector3 LookDirection(FultonDonFrame frame, FultonDonHarness don, Vector3 at, Quaternion turn, FultonBodyOutput output, Vector3 eye,
		FultonDonContext context) =>
		FultonDonning.LookDirection(frame, don, at, turn, eye, Vector3.UnitZ, context.Kit + new Vector3(0f, FultonDonning.MouthHeight, 0f));

	/// <summary>The harness's parts from the payload, each point fitted as the plugin fits it (FultonHarnessProp.Apply).</summary>
	internal static List<Part> LoadParts(string payloadPath, BodyExport.Harness rigid)
	{
		var list = new List<Part>();
		using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(payloadPath));
		JsonElement asset = doc.RootElement.GetProperty("assets").GetProperty("Harness");
		foreach (JsonElement part in asset.GetProperty("parts").EnumerateArray())
		{
			string name = part.GetProperty("name").GetString() ?? string.Empty;
			if (name == "Clip")
			{
				// On the line, at the kit, until the clip-in.
				continue;
			}

			Vector3 position = Vec(part.GetProperty("position"));
			Quaternion rotation = Quat(part.GetProperty("rotation"));
			float[] p = part.GetProperty("mesh").GetProperty("positions").EnumerateArray().Select(e => e.GetSingle()).ToArray();
			var item = new Part { Name = name, Authored = new Vector3[p.Length / 3], Fitted = new Vector3[p.Length / 3], Skin = new FultonHarnessSkin[p.Length / 3] };
			bool isRigid = rigid.Rigid.ContainsKey(name);
			(Vector3 On, Vector3 To, Quaternion Turn) motion = default;
			if (isRigid)
			{
				(Vector3 rp, Quaternion _) = rigid.RigidAuthored[name];
				rigid.Fit.Rigid(rigid.Fabric, rigid.FabricTriangles, rp, out Vector3 on, out Vector3 to, out Quaternion turn);
				motion = (on, to, turn);
			}

			for (int i = 0; i < item.Authored.Length; i++)
			{
				Vector3 h = position + Vector3.Transform(new Vector3(p[3 * i], p[3 * i + 1], p[3 * i + 2]), rotation);
				item.Authored[i] = h;
				item.Fitted[i] = isRigid ? FultonHarnessFit.Carry(h, motion.On, motion.To, motion.Turn) : rigid.Fit.Apply(h);
				item.Skin[i] = FultonHarnessRig.Skin(name, h);
			}

			list.Add(item);
		}

		return list;
	}

	private static Vector3 Vec(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

	private static Quaternion Quat(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle(), e[3].GetSingle());

	private static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

	private static string V(Vector3 v) => $"[{F(v.X)},{F(v.Y)},{F(v.Z)}]";

	private static string Q(Quaternion q) => $"[{F(q.X)},{F(q.Y)},{F(q.Z)},{F(q.W)}]";
}
