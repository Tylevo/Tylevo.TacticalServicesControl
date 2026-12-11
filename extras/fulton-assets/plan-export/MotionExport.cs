// Round 23: a standing motion at the kit (FultonStandingMotion: the suit-up, the launch pull, the clip-in) as the plugin
// poses it, for preview_don.py and export_don_blend.py: the same layout as --don (DonExport), every bone per frame, the
// eye and the view, every point of the harness per frame (the .f32 beside it), plus what the motion moves of the kit and
// the carabiner: the launch handle's pull and the lid's angle per frame, the carabiner's pose and its lead, the clip the
// player takes left off the kit ("kitHide"), and the motion's events. The motion's own frame: the spot at the origin,
// facing +Z, the kit's canister ahead (FultonDonning.KitDistance), its arming panel toward the spot.
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

internal static class MotionExport
{
	public static void Write(string path, string payloadPath, BodyExport.Harness rigid, float fps, string which, float side)
	{
		FultonStandingMotion motion = which switch
		{
			"pull" => new FultonLaunchPull(),
			"clip" or "clipin" => new FultonClipMotion(),
			_ => FultonStandingMotion.SuitUp,
		};
		string scene = which switch { "pull" => "pull", "clip" or "clipin" => "clipin", _ => "suitup" };
		List<DonExport.Part> parts = DonExport.LoadParts(payloadPath, rigid);
		FultonMotionKit kit = Kit(payloadPath, side, out int clipNumber, out Vector3 lineOrigin, out Vector3 clipTop);
		var don = new FultonDonHarness
		{
			Fit = rigid.Fit,
			GripLeft = rigid.GripLeft,
			GripRight = rigid.GripRight,
			Ring = rigid.Rigid.TryGetValue("Ring", out var ring) ? ring.Position : new Vector3(0.15f, 0.17f, 0.228f),
			ClipSeat = rigid.Rigid.TryGetValue("Clip", out var clip) ? new FultonGrip(clip.Position, clip.Rotation) : new FultonGrip(rigid.Seat, Quaternion.Identity),
		};
		Quaternion[] rest = DonExport.Rest(new FultonDonContext(kit.Ground));
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var frame = new FultonDonFrame();
		var bend = new FultonHarnessBend();
		var sb = new StringBuilder();
		string binPath = Path.ChangeExtension(path, ".f32");
		using var bin = new BinaryWriter(File.Create(binPath));
		sb.Append("{\"bones\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => $"\"{FultonSkeleton.Name((FultonBone)i)}\"")));
		sb.Append("],\"parents\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => ((int)FultonSkeleton.Parent((FultonBone)i)).ToString(CultureInfo.InvariantCulture))));
		sb.Append("],\"bind\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => $"[{V(FultonSkeleton.LocalPosition((FultonBone)i))},{Q(FultonSkeleton.LocalRotation((FultonBone)i))}]")));
		sb.Append($"],\"scene\":\"{scene}\",\"fps\":{F(fps)},\"duration\":{F(motion.Duration)},\"fit\":[{F(rigid.Fit.Side)},{F(rigid.Fit.Front)},{F(rigid.Fit.Back)}],");
		sb.Append($"\"kit\":{V(kit.Ground)},\"parts\":[{string.Join(",", parts.Select(p => $"[\"{p.Name}\",{p.Fitted.Length}]"))}],");
		if (motion is FultonClipMotion)
		{
			sb.Append($"\"kitHide\":[\"Clip{clipNumber}\"],\"events\":[{{\"name\":\"take\",\"t\":{F(FultonClipMotion.TakeAt)}}},{{\"name\":\"click\",\"t\":{F(FultonClipMotion.ClickAt)}}}],");
		}
		else if (motion is FultonLaunchPull)
		{
			sb.Append($"\"events\":[{{\"name\":\"armed\",\"t\":{F(FultonLaunchPull.ArmedAt)}}},{{\"name\":\"launch\",\"t\":{F(FultonLaunchPull.ArmedAt + FultonLaunchPull.HissSeconds)}}}],");
		}

		sb.Append("\"frames\":[");
		int count = (int)MathF.Floor(motion.Duration * fps) + 1;
		float worstGrip = 0f, worstElbow = 0f;
		for (int k = 0; k < count; k++)
		{
			float time = k / fps;
			motion.Sample(time, kit, frame);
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
			Place(motion, frame, output, rigid.Fit, kit, out Vector3 harnessAt, out Quaternion harnessTurn);
			var body = FultonMotionBody.From(output.WorldPosition);
			input.ArmWeight = frame.Weight;
			input.HoldLeft = motion.HandAt(frame, true, don, harnessAt, harnessTurn, body, kit);
			input.HoldRight = motion.HandAt(frame, false, don, harnessAt, harnessTurn, body, kit);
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
				input.Look = motion.LookDirection(frame, don, harnessAt, harnessTurn, eye, Vector3.UnitZ, body, kit);
				FultonBodySolver.Solve(input, output);
				eye = output.Eye;
				Place(motion, frame, output, rigid.Fit, kit, out harnessAt, out harnessTurn);
				input.HoldLeft = motion.HandAt(frame, true, don, harnessAt, harnessTurn, body, kit);
				input.HoldRight = motion.HandAt(frame, false, don, harnessAt, harnessTurn, body, kit);
			}

			FultonBodySolver.Solve(input, output);
			Place(motion, frame, output, rigid.Fit, kit, out harnessAt, out harnessTurn);
			if (frame.Weight >= 0.999f && time >= motion.GripsCountFrom)
			{
				worstGrip = MathF.Max(worstGrip, MathF.Max(output.GripErrorLeft, output.GripErrorRight));
			}

			worstElbow = MathF.Max(worstElbow, MathF.Max(output.ElbowLeft, output.ElbowRight));

			FultonHarnessRig.Bend(frame.Pose, rigid.Fit, bend);
			foreach (DonExport.Part part in parts)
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
			sb.Append($"\"wrist\":[{F(output.WristLeft)},{F(output.WristRight)}],\"harness\":[{V(harnessAt)},{Q(harnessTurn)}],");
			if (motion is FultonLaunchPull)
			{
				float sinceLaunch = time - (FultonLaunchPull.ArmedAt + FultonLaunchPull.HissSeconds);
				sb.Append($"\"handle\":{F(frame.HandlePull)},\"lid\":{F(FultonBalloonLaunch.LidDegrees(sinceLaunch, 253f))},");
			}
			else if (motion is FultonClipMotion)
			{
				FultonClipMotion.CarabinerAt(time, don, harnessAt, harnessTurn, kit, out Vector3 at, out Quaternion turn);
				Vector3 lineEye = at + Vector3.Transform(rigid.LineEyeInClip, turn);
				sb.Append($"\"clip\":[{V(at)},{Q(turn)}],\"lineEye\":{V(lineEye)},\"lineUpper\":{V(FultonClipMotion.Taken(time) ? lineOrigin : clipTop)},");
			}

			sb.Append("\"bones\":[");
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
		Console.WriteLine($"{scene}: {count} frames over {motion.Duration:0.00}s (clip {clipNumber}), worst grip {worstGrip * 1000f:0} mm once held, elbows at most {worstElbow:0} degrees -> {binPath}");
	}

	/// <summary>The kit level ahead of the spot, its handle and the clip on <paramref name="side"/> from the payload's anchors (kit frame).</summary>
	internal static FultonMotionKit Kit(string payloadPath, float side, out int clipNumber, out Vector3 lineOrigin, out Vector3 clipTop)
	{
		FultonMotionKit kit = FultonMotionKit.Level(side);
		clipNumber = side >= 0f ? 3 : 2;
		using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(payloadPath));
		JsonElement asset = doc.RootElement.GetProperty("assets").GetProperty("Kit");
		JsonElement anchors = asset.GetProperty("anchors");
		if (anchors.TryGetProperty("LaunchGrip", out JsonElement grip))
		{
			kit.HandleGrip = Vec(grip.GetProperty("position"));
		}

		JsonElement rest = anchors.GetProperty($"ClipRest{clipNumber}");
		kit.ClipRest = Vec(rest.GetProperty("position"));
		kit.ClipRestTurn = Quat(rest.GetProperty("rotation"));
		lineOrigin = kit.Point(Vec(anchors.GetProperty("LineOrigin").GetProperty("position")));
		string clipName = $"Clip{clipNumber}";
		JsonElement part = asset.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("name").GetString() == clipName);
		clipTop = kit.Point(Vec(part.GetProperty("position")));
		return kit;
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

	/// <summary>The harness frame this frame, as the motion has it: in the hands on its way onto Spine3 (the suit-up), on Spine3, or packed in the kit.</summary>
	private static void Place(FultonStandingMotion motion, FultonDonFrame frame, FultonBodyOutput output, FultonHarnessFit fit, FultonMotionKit kit,
		out Vector3 position, out Quaternion rotation)
	{
		Vector3 spine3 = output.WorldPosition[(int)FultonBone.Spine3];
		Quaternion worn = Quaternion.Normalize(output.WorldRotation[(int)FultonBone.Spine3] * BodyExport.Harness.InSpine3);
		switch (motion.Harness)
		{
			case FultonMotionHarness.Worn:
				position = spine3;
				rotation = worn;
				return;
			case FultonMotionHarness.Packed:
				FultonDonning.PackedPlacement(fit, out Vector3 inKit, out Quaternion turnInKit);
				position = kit.Point(inKit);
				rotation = kit.Rotation(turnInKit);
				return;
			default:
				FultonDonning.HeldPlacement(frame, fit, out Vector3 heldAt, out Quaternion heldTurn);
				position = Vector3.Lerp(heldAt, spine3, frame.Worn);
				rotation = Quaternion.Normalize(Quaternion.Slerp(heldTurn, worn, frame.Worn));
				return;
		}
	}

	private static Vector3 Vec(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

	private static Quaternion Quat(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle(), e[3].GetSingle());

	private static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

	private static string V(Vector3 v) => $"[{F(v.X)},{F(v.Y)},{F(v.Z)}]";

	private static string Q(Quaternion q) => $"[{F(q.X)},{F(q.Y)},{F(q.Z)},{F(q.W)}]";
}
