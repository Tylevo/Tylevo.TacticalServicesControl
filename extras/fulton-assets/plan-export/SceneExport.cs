// The brace with its clip-in, and the ride on the line, as the plugin poses them, for export_don_blend.py (round 13):
// DonExport's layout (bones, parents, bind, frames with every bone's world transform, the eye and the view) with, each
// frame, the carabiner, the line's two ends and (the ride) where the ground has gone; and the harness worn on Spine3, its
// points once at the first frame (from the brace on it rides on Spine3: FultonHarnessProp.Attach).
//
// brace: from the brace (BraceLeadSeconds before the catch) to the catch, in the suit-up's frame (the player's spot at the
//   origin facing +Z, the kit ahead), with the clip-in as FultonClipIn runs it in first person: the view tipping down, the
//   carabiner swinging up from the kit's reel into view, the right hand meeting it (HandWeightAt), the click, the carabiner
//   carried into the chest ring as the view comes back up; the hands taking the handles as FultonDangleRig.BeginArms does
//   (a reach over ArmsInSeconds). Under the arms the body stands braced (round 15, FultonBraceStance) over the feet EFT
//   plants (in game its brace crouch's, pose level 0.45; here the suit-up's standing pose's, DonExport.Rest), coming in from
//   that pose over FultonBraceStance.InSeconds; with --scene-stance off the standing pose itself, arms down until they reach
//   for the handles. At the catch the ride's pose takes over from the stance as the line goes taut.
// ride: from the catch to the end of the winch, in place: the chest ring held where it was at the catch while the ground
//   and the kit go away under it ("site" each frame), turned so the body faces +Z at the catch. The head looks along the
//   body (in game it looks where the player looks).
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

internal static class SceneExport
{
	// FultonClipIn's beat and FultonDangleRig's reach onto the handles (Unity classes this tool does not build).
	private const float ArmsInSeconds = 0.35f;
	private const float ClipDuration = 1.7f;
	private const float LookDownSeconds = 0.4f;
	private const float TravelFrom = 0.15f;
	private const float SnapAt = 0.85f;
	private const float LookUpFrom = 1.1f;
	private const float LookDownPitch = 38f;
	private const float ReachFrom = 0.45f;
	private const float LetGoSeconds = 0.35f;
	private static readonly Vector3 ViewSeat = new(0.09f, -0.13f, 0.42f);
	/// <summary>The kit as the suit-up's frame turns it (export_don_blend.py): a quarter turn.</summary>
	private static readonly Quaternion KitTurn = new(0f, MathF.Sin(-MathF.PI / 4f), 0f, MathF.Cos(-MathF.PI / 4f));

	public static void Write(string path, string scene, FultonFlightPlan plan, FultonAirframe airframe, FultonDanglePlan dangle,
		BodyExport.Harness harness, string payloadPath, float fps, bool stanceOn = true)
	{
		bool brace = scene == "brace";
		if (!brace && scene != "ride")
		{
			throw new ArgumentException($"--scene brace or ride, not {scene}");
		}

		float lead = plan.Tuning.BraceLeadSeconds;
		float from = brace ? -lead : 0f;
		float to = brace ? 0f : dangle.Duration;
		int count = (int)MathF.Round((to - from) * fps) + 1;
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();

		// The scene's frame: the first frame's body facing +Z, its spot on the ground at the origin.
		FultonDanglePose first = dangle.Sample(from);
		Vector3 facing0 = Flat(Vector3.Transform(Vector3.UnitZ, first.Body));
		Quaternion toScene = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -MathF.Atan2(facing0.X, facing0.Z));
		Quaternion fromScene = Quaternion.Conjugate(toScene);
		// What is not posed (the arms before they take the handles, the torso and legs until the line is taut) stands as the
		// suit-up stands it before and after (DonExport.Rest: EFT's standing pose, the arms down at the sides), turned to the facing.
		Quaternion[] rest = DonExport.Rest(FultonDonContext.Level);
		rest[(int)FultonBone.Pelvis] = Quaternion.Normalize(fromScene * rest[(int)FultonBone.Pelvis]);
		Pose(input, output, first, harness, FultonBodyKeys.Brace, 1f, 0f, default, rest);
		Vector3 pelvis0 = output.WorldPosition[(int)FultonBone.Pelvis];
		// The feet the braced stance stands over (in game where EFT's crouch plants them): the standing pose's.
		Vector3 footLeft0 = output.WorldPosition[(int)FultonBone.LFoot];
		Vector3 footRight0 = output.WorldPosition[(int)FultonBone.RFoot];
		var stanceLocal = new Quaternion[FultonSkeleton.Count];
		// The aircraft camera (round 17): its close-up and round 12's wide lens, each frame, on the chest (FultonSequence.TryGetCameraTarget).
		FultonAircraftCameraMounts mounts = ReferenceEquals(airframe, FultonAirframe.Neptune)
			? FultonAircraftCameraMounts.FromPoints(-2.74f - -3.22f, -14.03f - 14.52f)
			: FultonAircraftCameraMounts.ForAirframe(airframe);
		var closeState = new FultonAircraftCameraState();
		var wideState = new FultonAircraftCameraState();
		// The stance faces the way the player stands (in game the player's own facing, not the line's): the first frame's.
		Quaternion stanceFacing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(facing0.X, facing0.Z));
		var spot = new Vector3(pelvis0.X, 0f, pelvis0.Z);
		Vector3 ring0 = first.Ring;
		Vector3 ToScene(Vector3 p, Vector3 offset) => Vector3.Transform(p + offset - spot, toScene);

		// The kit in the scene (the suit-up's place for it) and its reel, where the line and the carabiner start.
		var kit = new Vector3(0f, 0f, FultonDonning.KitDistance);
		Vector3 reelScene = kit + Vector3.Transform(KitLineOrigin(payloadPath), KitTurn);
		Vector3 reel = Vector3.Transform(reelScene, fromScene) + spot;
		Vector3 balloon = reel + Vector3.UnitY * plan.CatchHeight;

		List<DonExport.Part> parts = DonExport.LoadParts(payloadPath, harness);
		var worn = new FultonDonFrame();
		FultonDonning.Sample(FultonDonning.Duration, FultonDonContext.Level, worn);
		var bend = new FultonHarnessBend();
		FultonHarnessRig.Bend(worn.Pose, harness.Fit, bend);

		var sb = new StringBuilder();
		sb.Append("{\"bones\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => $"\"{FultonSkeleton.Name((FultonBone)i)}\"")));
		sb.Append("],\"parents\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => ((int)FultonSkeleton.Parent((FultonBone)i)).ToString(CultureInfo.InvariantCulture))));
		sb.Append("],\"bind\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => $"[{V(FultonSkeleton.LocalPosition((FultonBone)i))},{Q(FultonSkeleton.LocalRotation((FultonBone)i))}]")));
		sb.Append($"],\"scene\":\"{scene}\",\"fps\":{F(fps)},\"duration\":{F(to - from)},\"fit\":[{F(harness.Fit.Side)},{F(harness.Fit.Front)},{F(harness.Fit.Back)}],");
		sb.Append($"\"kit\":{V(kit)},\"reel\":{V(reelScene)},\"parts\":[{string.Join(",", parts.Select(p => $"[\"{p.Name}\",{p.Fitted.Length}]"))}],\"harnessFrames\":1,");
		sb.Append(brace
			? $"\"events\":{{\"handsOn\":{F(ArmsInSeconds)},\"reach\":{F(ReachFrom)},\"click\":{F(SnapAt)},\"letGo\":{F(ClipDuration - LetGoSeconds)},\"clipIn\":{F(ClipDuration)},\"catch\":{F(lead)}}},"
			: $"\"events\":{{\"taut\":{F(dangle.TautTime)},\"liftOff\":{F(dangle.LiftOffTime)},\"winch\":{F(plan.Tuning.TowSeconds)},\"end\":{F(dangle.Duration)}}},");
		sb.Append("\"frames\":[");

		string binPath = Path.ChangeExtension(path, ".f32");
		using var bin = new BinaryWriter(File.Create(binPath));
		for (int k = 0; k < count; k++)
		{
			float tau = from + k / fps;
			float elapsed = tau - from;
			FultonDanglePose pose = dangle.Sample(tau);
			Vector3 offset = brace ? Vector3.Zero : ring0 - pose.Ring;
			FultonBodyPhase phase;
			FultonBodyKey key;
			FultonBodyKey? keyLeft;
			FultonBodyKey? keyRight;
			float hold = brace && elapsed < ClipDuration ? HandWeight(elapsed) : 0f;
			if (brace)
			{
				phase = hold > 0f ? FultonBodyPhase.ClipIn : FultonBodyPhase.Brace;
				key = FultonBodyKeys.Braced(hold);
				keyLeft = FultonBodyKeys.Sided(key, true);
				keyRight = FultonBodyKeys.Sided(key, false);
			}
			else
			{
				key = FultonBodyKeys.At(tau, dangle.TautTime, dangle.LiftOffTime, plan.Tuning.TowSeconds, out phase);
				keyLeft = FultonBodyKeys.SideAt(tau, dangle.TautTime, dangle.LiftOffTime, plan.Tuning.TowSeconds, true);
				keyRight = FultonBodyKeys.SideAt(tau, dangle.TautTime, dangle.LiftOffTime, plan.Tuning.TowSeconds, false);
			}

			// The braced stance from the brace (the arms' start) until the ride's pose has the body, as FultonDangleRig has it.
			float stand = stanceOn && tau <= dangle.TautTime + FultonDangle.BlendInSeconds ? FultonBraceStance.WeightAt(tau + lead) : 0f;

			float arms = brace ? MathF.Max(MathF.Max(0f, FultonDonning.Reach(elapsed / ArmsInSeconds)), pose.Weight) : 1f;
			Vector3 facing = Flat(Vector3.Transform(Vector3.UnitZ, pose.Body));
			Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(facing.X, facing.Z));
			Quaternion view = brace
				? yaw * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Pitch(elapsed) * MathF.PI / 180f)
				: Quaternion.Normalize(pose.Body);
			Vector3 look = Vector3.Transform(Vector3.UnitZ, view);
			input.KeyLeft = keyLeft;
			input.KeyRight = keyRight;
			input.ArmWeight = arms;
			input.HoldRight = default;
			input.HoldRightWeight = 0f;
			input.Look = look;
			SolveFrame(pose, key, stand);

			Vector3 upper = brace ? balloon : tau <= plan.Tuning.TowSeconds
				? plan.AircraftPointAt(tau)
				: FultonWinch.Hatch(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, tau);
			Vector3 clip = default;
			Quaternion clipTurn = Quaternion.Identity;
			for (int pass = 0; pass < 3; pass++)
			{
				Quaternion harnessTurn = Quaternion.Normalize(output.WorldRotation[(int)FultonBone.Spine3] * BodyExport.Harness.InSpine3);
				Vector3 ring = output.WorldPosition[(int)FultonBone.Spine3] + Vector3.Transform(harness.Seat, harnessTurn);
				Vector3 seat = output.Eye + Vector3.Transform(ViewSeat, view);
				Carabiner(brace, elapsed, reel, seat, ring, harnessTurn, upper, out clip, out clipTurn);
				FultonGrip grip = default;
				if (hold > 0f)
				{
					Vector3 backOfHand = FultonBodySolver.CarabinerBackOfHand(Vector3.Cross(Vector3.UnitY, facing), facing);
					grip = ClipGrip(clip, clipTurn, backOfHand);
				}

				input.HoldRight = grip;
				input.HoldRightWeight = hold;
				SolveFrame(pose, key, stand);
			}

			Vector3 lineEye = clip + Vector3.Transform(harness.LineEyeInClip, clipTurn);
			if (k == 0)
			{
				// The harness worn on Spine3 (the suit-up's last frame on this body), once: it rides on Spine3 from here.
				Vector3 at = ToScene(output.WorldPosition[(int)FultonBone.Spine3], offset);
				Quaternion turn = Quaternion.Normalize(toScene * output.WorldRotation[(int)FultonBone.Spine3] * BodyExport.Harness.InSpine3);
				foreach (DonExport.Part part in parts)
				{
					for (int i = 0; i < part.Fitted.Length; i++)
					{
						Vector3 p = FultonDonning.PointOf(part.Skin[i], part.Fitted[i], bend, at, turn, out _);
						bin.Write(p.X);
						bin.Write(p.Y);
						bin.Write(p.Z);
					}
				}
			}

			if (k > 0)
			{
				sb.Append(',');
			}

			sb.Append($"{{\"t\":{F(elapsed)},\"tau\":{F(tau)},\"phase\":\"{phase}\",\"weight\":{F(pose.Weight)},\"arms\":{F(arms)},\"hold\":{F(hold)},");
			sb.Append($"\"eye\":{V(ToScene(output.Eye, offset))},\"view\":{V(Vector3.Transform(output.Look, toScene))},");
			sb.Append($"\"clip\":[{V(ToScene(clip, offset))},{Q(Quaternion.Normalize(toScene * clipTurn))}],\"lineEye\":{V(ToScene(lineEye, offset))},");
			sb.Append($"\"lineUpper\":{V(ToScene(upper, offset))},\"site\":{V(Vector3.Transform(offset, toScene))},");
			Vector3 chest = output.WorldPosition[(int)FultonBone.Spine3];
			Vector3 acLock;
			Quaternion acTurn;
			if (tau < 0f)
			{
				// On its approach, flying along the site's +Z toward you (as the regression tests fly it).
				acLock = plan.GetApproachPoint(-tau);
				acTurn = Quaternion.Identity;
			}
			else
			{
				acLock = tau <= plan.Tuning.TowSeconds ? plan.Evaluate(tau).AircraftCatchPoint : plan.AircraftPointAt(tau);
				acTurn = FultonAircraftCameraPolicy.LookRotation(FultonFlightPlanner.AircraftVelocity(plan.Tuning, tau), Vector3.UnitY);
			}

			// As the game draws it by default: round 19's zoom from the wide lens to the close-up.
			FultonAircraftCameraView close = FultonAircraftCameraPolicy.Step(ref closeState, acLock, acTurn, chest, mounts, 1f / fps, true, float.PositiveInfinity,
				FultonAircraftCameraPolicy.DefaultZoomFrom, FultonAircraftCameraPolicy.DefaultZoomTo);
			FultonAircraftCameraView wide = FultonAircraftCameraPolicy.Step(ref wideState, acLock, acTurn, chest, mounts, 1f / fps);
			sb.Append($"\"acam\":[{V(ToScene(close.Position, offset))},{V(Vector3.Transform(close.Look, toScene))},{V(Vector3.Transform(close.Up, toScene))},{F(close.FieldOfView)},{F(close.Distance)}],");
			sb.Append($"\"acamWide\":[{V(ToScene(wide.Position, offset))},{V(Vector3.Transform(wide.Look, toScene))},{V(Vector3.Transform(wide.Up, toScene))},{F(wide.FieldOfView)},{F(wide.Distance)}],");
			sb.Append($"\"gripError\":[{F(output.GripErrorLeft)},{F(output.GripErrorRight)}],\"bones\":[");
			for (int i = 0; i < FultonSkeleton.Count; i++)
			{
				if (i > 0)
				{
					sb.Append(',');
				}

				Vector3 p = ToScene(output.WorldPosition[i], offset);
				Quaternion q = Quaternion.Normalize(toScene * output.WorldRotation[i]);
				sb.Append($"[{F(p.X)},{F(p.Y)},{F(p.Z)},{F(q.X)},{F(q.Y)},{F(q.Z)},{F(q.W)}]");
			}

			sb.Append("]}");
		}

		sb.Append("]}");
		File.WriteAllText(path, sb.ToString());

		// One frame's pose with the arms, holds and look already in the input: standing braced (the stance), the ride's pose taking
		// over from it as the line goes taut (blended from it, the chest ring from where it has it), or the ride's alone.
		void SolveFrame(FultonDanglePose pose, FultonBodyKey key, float stand)
		{
			BodyExport.Fill(input, pose, harness, key);
			input.Standing = false;
			input.TorsoWeight = pose.Weight;
			input.LegWeight = pose.Weight;
			input.Animated = rest;
			if (stand > 0f && pose.Weight < 1f)
			{
				FultonBraceStance.Fill(input, stanceFacing, footLeft0, footRight0, pelvis0, stand);
				FultonBodySolver.Solve(input, output);
				if (!(pose.Weight > 0f))
				{
					return;
				}

				Array.Copy(output.Local, stanceLocal, FultonSkeleton.Count);
				int s3 = (int)FultonBone.Spine3;
				Vector3 stanceRing = output.WorldPosition[s3] + Vector3.Transform(input.RingInSpine3, output.WorldRotation[s3]);
				BodyExport.Fill(input, pose, harness, key);
				input.Standing = false;
				input.TorsoWeight = pose.Weight;
				input.LegWeight = pose.Weight;
				input.RingTarget = Vector3.Lerp(stanceRing, pose.Ring, pose.Weight);
				input.Animated = stanceLocal;
			}

			FultonBodySolver.Solve(input, output);
		}
		Console.WriteLine($"scene {scene}: {count} frames over {to - from:0.00}s at {fps} fps, {parts.Sum(p => p.Fitted.Length)} harness points -> {binPath}");
	}

	/// <summary>The solver's input for one frame on the line (BodyExport's, the torso and legs EFT's until the line is taut).</summary>
	private static void Pose(FultonBodyInput input, FultonBodyOutput output, FultonDanglePose pose, BodyExport.Harness harness, FultonBodyKey key,
		float arms, float hold, FultonGrip grip, Quaternion[] rest)
	{
		BodyExport.Fill(input, pose, harness, key);
		input.Animated = rest;
		input.TorsoWeight = pose.Weight;
		input.LegWeight = pose.Weight;
		input.ArmWeight = arms;
		input.HoldRight = grip;
		input.HoldRightWeight = hold;
		input.Look = Vector3.Transform(Vector3.UnitZ, pose.Body);
		FultonBodySolver.Solve(input, output);
	}

	/// <summary>FultonClipIn.HandWeightAt in first person: up to the carabiner over the second half of its way, held, let go as it seats.</summary>
	private static float HandWeight(float elapsed)
	{
		if (elapsed < SnapAt)
		{
			return Smooth(InverseLerp(ReachFrom, SnapAt, elapsed));
		}

		float letGoFrom = ClipDuration - LetGoSeconds;
		return 1f - Smooth(InverseLerp(letGoFrom, letGoFrom + LetGoSeconds, elapsed));
	}

	/// <summary>FultonClipIn.DriveCamera from a level view, the aircraft not where the player looked: down, then back up.</summary>
	private static float Pitch(float elapsed)
	{
		if (elapsed < LookUpFrom)
		{
			return LookDownPitch * Smooth(elapsed / LookDownSeconds);
		}

		return elapsed > ClipDuration ? 0f : LookDownPitch * (1f - Smooth((elapsed - LookUpFrom) / (ClipDuration - LookUpFrom)));
	}

	/// <summary>The carabiner: up from the reel into the view's seat, the click, carried into the chest ring (FultonClipIn.Tick); then in the ring, aimed up the line.</summary>
	private static void Carabiner(bool brace, float elapsed, Vector3 reel, Vector3 seat, Vector3 ring, Quaternion harnessTurn, Vector3 upper,
		out Vector3 position, out Quaternion rotation)
	{
		if (brace && elapsed < SnapAt)
		{
			float travel = Smooth(InverseLerp(TravelFrom, SnapAt, elapsed));
			Vector3 control = Vector3.Lerp(reel, seat, 0.55f) + Vector3.UnitY * 0.45f;
			position = Vector3.Lerp(Vector3.Lerp(reel, control, travel), Vector3.Lerp(control, seat, travel), travel);
			rotation = AlongLine(position, upper, 40f * (1f - travel));
			return;
		}

		if (brace && elapsed < ClipDuration)
		{
			// Held in view, tugged down the line to check it (FultonClipInBeat), then carried into the ring.
			float settle = Smooth(InverseLerp(LookUpFrom, ClipDuration, elapsed));
			Vector3 held = seat - Vector3.Normalize(upper - seat) * FultonClipInBeat.TugAt(elapsed);
			position = Vector3.Lerp(held, ring, settle);
			rotation = Quaternion.Normalize(Quaternion.Slerp(AlongLine(seat, upper, 0f), harnessTurn, settle));
			return;
		}

		// In the ring, swung toward the line (FultonHarnessProp.AimClip, up to 75 degrees).
		position = ring;
		Vector3 upright = Vector3.Transform(Vector3.UnitY, harnessTurn);
		Vector3 toLine = Vector3.Normalize(upper - ring);
		float angle = MathF.Acos(Math.Clamp(Vector3.Dot(upright, toLine), -1f, 1f));
		float max = 75f * MathF.PI / 180f;
		Quaternion swing = FultonDangle.FromTo(upright, toLine);
		if (angle > max)
		{
			swing = Quaternion.Slerp(Quaternion.Identity, swing, max / angle);
		}

		rotation = Quaternion.Normalize(swing * harnessTurn);
	}

	/// <summary>FultonHarnessProp.TryGetClipGrip: the carabiner's middle, +Y along its spine, +Z where the back of the right hand faces.</summary>
	private static FultonGrip ClipGrip(Vector3 clip, Quaternion turn, Vector3 backOfHand)
	{
		Vector3 along = Vector3.Transform(Vector3.UnitY, turn);
		Vector3 outward = backOfHand - along * Vector3.Dot(backOfHand, along);
		if (outward.LengthSquared() < 1e-6f)
		{
			outward = Vector3.Transform(Vector3.UnitZ, turn);
		}

		outward = Vector3.Normalize(outward);
		return new FultonGrip(clip + along * 0.05f, FultonDangle.Basis(Vector3.Cross(along, outward), along, outward));
	}

	/// <summary>The carabiner hanging on the line: its long axis toward the line's upper end, twisted <paramref name="twist"/> degrees.</summary>
	private static Quaternion AlongLine(Vector3 position, Vector3 upper, float twist)
	{
		Vector3 along = upper - position;
		return along.LengthSquared() > 1e-6f
			? Quaternion.Normalize(FultonDangle.FromTo(Vector3.UnitY, Vector3.Normalize(along)) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, twist * MathF.PI / 180f))
			: Quaternion.Identity;
	}

	private static Vector3 KitLineOrigin(string payloadPath)
	{
		using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(payloadPath));
		JsonElement p = doc.RootElement.GetProperty("assets").GetProperty("Kit").GetProperty("anchors").GetProperty("LineOrigin").GetProperty("position");
		return new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
	}

	private static Vector3 Flat(Vector3 v)
	{
		v.Y = 0f;
		return v.LengthSquared() > 1e-8f ? Vector3.Normalize(v) : Vector3.UnitZ;
	}

	private static float InverseLerp(float a, float b, float x) => Math.Clamp((x - a) / (b - a), 0f, 1f);

	private static float Smooth(float x)
	{
		x = Math.Clamp(x, 0f, 1f);
		return x * x * (3f - 2f * x);
	}

	private static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

	private static string V(Vector3 v) => $"[{F(v.X)},{F(v.Y)},{F(v.Z)}]";

	private static string Q(Quaternion q) => $"[{F(q.X)},{F(q.Y)},{F(q.Z)},{F(q.W)}]";
}
