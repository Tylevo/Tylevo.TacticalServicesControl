using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.Json;

/// <summary>
/// Round 10: the body on the line on EFT's own skeleton. An authored pose for each stage (clip-in,
/// brace, snatch, tow, winch) with the procedural motion over it, the hands closed round the
/// harness's strap handles by inverse kinematics, the head turned within the neck's range, and the
/// whole body placed so the chest ring stays where the line has it. These tests run the solver the
/// plugin runs on the bind pose of EFT's player skeleton and the handles of the shipped harness.
/// They check geometry, not looks: the pose lab in game and the real-character previews are where
/// the pose is judged.
/// </summary>
internal static class FultonBodyTests
{
	private const string PayloadPath = "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/fulton_props.json";
	private const float Deg = MathF.PI / 180f;

	/// <summary>The shipped harness as the runtime reads it: the ring's seat and the handles, in Spine3's frame (FultonDangleRig.ReadHarness).</summary>
	private sealed class Harness
	{
		public Vector3 Ring;
		public FultonGrip Left;
		public FultonGrip Right;
		/// <summary>The same in the harness's own frame (the bind pose's axes at Spine3).</summary>
		public Vector3 RingInHarness;
		public Vector3 LeftInHarness;
		public Vector3 RightInHarness;
		public Quaternion LeftRotationInHarness;
		public Quaternion RightRotationInHarness;
	}

	/// <summary>One part of the shipped harness: its origin and rotation, and its mesh in the harness frame.</summary>
	private sealed class HarnessPart
	{
		public string Name = string.Empty;
		public Vector3 Position;
		public Quaternion Rotation;
		public Vector3[] Vertices = Array.Empty<Vector3>();
		public int[] Triangles = Array.Empty<int>();
	}

	/// <summary>The rigid parts (FultonHarnessProp.RigidParts): moved whole by the fit, the rest reshaped.</summary>
	private static readonly string[] RigidParts = { "Ring", "GripLeft", "GripRight", "Clip" };

	private static List<HarnessPart> LoadHarnessParts()
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		var parts = new List<HarnessPart>();
		foreach (JsonElement p in payload.RootElement.GetProperty("assets").GetProperty("Harness").GetProperty("parts").EnumerateArray())
		{
			var part = new HarnessPart
			{
				Name = p.GetProperty("name").GetString() ?? string.Empty,
				Position = Vec(p.GetProperty("position")),
				Rotation = Rot(p.GetProperty("rotation")),
			};
			JsonElement mesh = p.GetProperty("mesh");
			float[] xyz = mesh.GetProperty("positions").EnumerateArray().Select(e => e.GetSingle()).ToArray();
			part.Vertices = Enumerable.Range(0, xyz.Length / 3)
				.Select(i => part.Position + Vector3.Transform(new Vector3(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2]), part.Rotation)).ToArray();
			part.Triangles = mesh.GetProperty("indices").EnumerateArray().Select(e => e.GetInt32()).ToArray();
			parts.Add(part);
		}

		return parts;
	}

	/// <summary>The authored surface the rigid parts are fastened to (every part but the rigid ones), as FultonHarnessProp.Apply gathers it.</summary>
	private static (List<Vector3> Vertices, List<int> Triangles) Fabric(IEnumerable<HarnessPart> parts, FultonHarnessFit? fit = null)
	{
		var vertices = new List<Vector3>();
		var triangles = new List<int>();
		foreach (HarnessPart part in parts.Where(p => !RigidParts.Contains(p.Name)))
		{
			int offset = vertices.Count;
			vertices.AddRange(fit.HasValue ? part.Vertices.Select(fit.Value.Apply) : part.Vertices);
			triangles.AddRange(part.Triangles.Select(i => offset + i));
		}

		return (vertices, triangles);
	}

	private static Harness LoadHarness(FultonHarnessFit? fit = null)
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		JsonElement harness = payload.RootElement.GetProperty("assets").GetProperty("Harness");
		JsonElement anchors = harness.GetProperty("anchors");
		JsonElement clip = harness.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Clip");
		var h = new Harness
		{
			RingInHarness = Vec(clip.GetProperty("position")),
			LeftInHarness = Vec(anchors.GetProperty("GripLeft").GetProperty("position")),
			RightInHarness = Vec(anchors.GetProperty("GripRight").GetProperty("position")),
			LeftRotationInHarness = Rot(anchors.GetProperty("GripLeft").GetProperty("rotation")),
			RightRotationInHarness = Rot(anchors.GetProperty("GripRight").GetProperty("rotation")),
		};
		if (fit.HasValue)
		{
			// FultonHarnessProp.Apply: the seat goes with the D-ring and each grip with its handle, each rigid
			// part riding on the fitted strap where it is fastened.
			List<HarnessPart> parts = LoadHarnessParts();
			(List<Vector3> fabric, List<int> triangles) = Fabric(parts);
			(Vector3 Point, Quaternion Rotation) Carried(string part, Vector3 point, Quaternion rotation)
			{
				fit.Value.Rigid(fabric, triangles, parts.Single(p => p.Name == part).Position, out Vector3 on, out Vector3 to, out Quaternion turn);
				return (FultonHarnessFit.Carry(point, on, to, turn), Quaternion.Normalize(turn * rotation));
			}

			h.RingInHarness = Carried("Ring", h.RingInHarness, Quaternion.Identity).Point;
			(h.LeftInHarness, h.LeftRotationInHarness) = Carried("GripLeft", h.LeftInHarness, h.LeftRotationInHarness);
			(h.RightInHarness, h.RightRotationInHarness) = Carried("GripRight", h.RightInHarness, h.RightRotationInHarness);
		}

		// FultonHarnessProp.Attach: the harness root sits on Spine3 turned back to the bind pose's axes.
		Quaternion toSpine3 = Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		h.Ring = Vector3.Transform(h.RingInHarness, toSpine3);
		h.Left = new FultonGrip(Vector3.Transform(h.LeftInHarness, toSpine3), Quaternion.Normalize(toSpine3 * h.LeftRotationInHarness));
		h.Right = new FultonGrip(Vector3.Transform(h.RightInHarness, toSpine3), Quaternion.Normalize(toSpine3 * h.RightRotationInHarness));
		return h;
	}

	private static Vector3 Vec(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

	private static Quaternion Rot(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle(), e[3].GetSingle());

	private static FultonDanglePlan Dangle(out FultonFlightPlan plan)
	{
		plan = FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults);
		return FultonDangle.Plan(plan, FultonAirframe.Neptune, Vector3.Zero, -Vector3.UnitZ);
	}

	/// <summary>The moments the pose lab holds, with the body frame and legs the ride has then (site frame: the player faces -Z).</summary>
	private static IEnumerable<(string Name, FultonBodyPhase Phase, FultonDanglePose? Pose)> Moments()
	{
		FultonDanglePlan dangle = Dangle(out FultonFlightPlan plan);
		yield return ("brace", FultonBodyPhase.Brace, null);
		yield return ("clip-in", FultonBodyPhase.ClipIn, null);
		// The pose lab's moments (FultonPoseLab.SnatchMoment, TowMoment, WinchMoment).
		yield return ("snatch", FultonBodyPhase.Snatch, dangle.Sample(dangle.LiftOffTime + 0.15f));
		yield return ("tow", FultonBodyPhase.Tow, dangle.Sample(MathF.Max(dangle.LiftOffTime + 2.5f, plan.Tuning.TowSeconds - 0.5f)));
		yield return ("early tow", FultonBodyPhase.Tow, dangle.Sample(dangle.LiftOffTime + 2f));
		yield return ("winch", FultonBodyPhase.Winch, dangle.Sample(plan.Tuning.TowSeconds + FultonWinch.Seconds - 0.5f));
	}

	private static FultonBodyInput Input(Harness h, FultonBodyPhase phase, FultonDanglePose? pose, Vector3? look = null)
	{
		// Facing the incoming aircraft (-Z) on the ground, as the site frame has the player.
		Quaternion standing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
		Quaternion body = pose.HasValue ? pose.Value.Body : standing;
		var input = new FultonBodyInput
		{
			Body = body,
			RingTarget = pose.HasValue ? pose.Value.Ring : new Vector3(0f, 1.5f, 0f),
			RingInSpine3 = h.Ring,
			GripLeft = h.Left,
			GripRight = h.Right,
			Key = FultonBodyKeys.Of(phase),
			TorsoWeight = pose.HasValue ? 1f : 0f,
			LegWeight = pose.HasValue ? 1f : 0f,
			ArmWeight = 1f,
			Look = look ?? Vector3.Transform(Vector3.UnitZ, body),
		};
		if (pose.HasValue)
		{
			FultonDanglePose p = pose.Value;
			input.ThighLeft = p[FultonDangleJoint.KneeLeft] - p[FultonDangleJoint.HipLeft];
			input.ShinLeft = p[FultonDangleJoint.AnkleLeft] - p[FultonDangleJoint.KneeLeft];
			input.ThighRight = p[FultonDangleJoint.KneeRight] - p[FultonDangleJoint.HipRight];
			input.ShinRight = p[FultonDangleJoint.AnkleRight] - p[FultonDangleJoint.KneeRight];
		}

		return input;
	}

	private static Vector3 RingOf(FultonBodyOutput o, Vector3 ringInSpine3) =>
		o.WorldPosition[(int)FultonBone.Spine3] + Vector3.Transform(ringInSpine3, o.WorldRotation[(int)FultonBone.Spine3]);

	[RegressionTest]
	private static void TheSkeletonTableIsEftsPlayerSkeleton()
	{
		AssertEx.Equal(59, FultonSkeleton.Count);
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			var bone = (FultonBone)i;
			string name = FultonSkeleton.Name(bone);
			AssertEx.True(name.StartsWith("Base Human", StringComparison.Ordinal), name);
			AssertEx.Equal(bone, FultonSkeleton.Find(name));
			FultonBone parent = FultonSkeleton.Parent(bone);
			AssertEx.True(i == 0 ? parent == FultonBone.None : (int)parent < i, $"{name}: its parent comes first");
			AssertEx.Near(1f, FultonSkeleton.LocalRotation(bone).Length(), 1e-4f, $"{name}: a rotation");
			if (i > 0)
			{
				Vector3 expected = FultonSkeleton.BindPosition(parent) + Vector3.Transform(FultonSkeleton.LocalPosition(bone), FultonSkeleton.BindRotation(parent));
				AssertEx.True(Vector3.Distance(expected, FultonSkeleton.BindPosition(bone)) < 1e-5f, $"{name}: bind pose from its parent");
			}
		}

		AssertEx.Equal(FultonBone.None, FultonSkeleton.Find("Base HumanTail"));
		AssertEx.Equal(FultonBone.RPalm, FultonSkeleton.Side(FultonBone.LPalm, false));
		AssertEx.Equal(FultonBone.RToe, FultonSkeleton.Side(FultonBone.LToe, false));
		AssertEx.Equal(FultonBone.Spine3, FultonSkeleton.Side(FultonBone.Spine3, false));
		AssertEx.Equal("Base HumanRDigit23", FultonSkeleton.Name(FultonSkeleton.Digit(false, 2, 3)));
		AssertEx.Equal("Base HumanLDigit11", FultonSkeleton.Name(FultonSkeleton.Digit(true, 1, 1)));

		// The two sides mirror each other across the body's middle (the bind pose faces +Z, up +Y).
		foreach ((FultonBone left, FultonBone right) in new[]
		         {
			         (FultonBone.LUpperarm, FultonBone.RUpperarm), (FultonBone.LPalm, FultonBone.RPalm), (FultonBone.LDigit33, FultonBone.RDigit33),
			         (FultonBone.LCalf, FultonBone.RCalf), (FultonBone.LToe, FultonBone.RToe),
		         })
		{
			Vector3 l = FultonSkeleton.BindPosition(left);
			Vector3 r = FultonSkeleton.BindPosition(right);
			AssertEx.True(MathF.Abs(l.X + r.X) < 0.01f && MathF.Abs(l.Y - r.Y) < 0.01f && MathF.Abs(l.Z - r.Z) < 0.01f,
				$"{FultonSkeleton.Name(left)} {l} mirrors {FultonSkeleton.Name(right)} {r}");
			AssertEx.True(l.X < 0f, $"{FultonSkeleton.Name(left)} is on the left");
		}

		// The body on the line (FultonDangle) is sized from the same skeleton.
		FultonBodyShape shape = FultonBodyShape.Eft;
		float upperArm = FultonSkeleton.LocalPosition(FultonBone.LForearm1).Length();
		float forearm = Vector3.Distance(FultonSkeleton.BindPosition(FultonBone.LForearm1), FultonSkeleton.BindPosition(FultonBone.LPalm));
		float thigh = Vector3.Distance(FultonSkeleton.BindPosition(FultonBone.LThigh1), FultonSkeleton.BindPosition(FultonBone.LCalf));
		float shin = Vector3.Distance(FultonSkeleton.BindPosition(FultonBone.LCalf), FultonSkeleton.BindPosition(FultonBone.LFoot));
		AssertEx.Near(shape.UpperArm, upperArm, 0.01f, "upper arm");
		AssertEx.Near(shape.Forearm, forearm, 0.01f, "forearm");
		AssertEx.Near(shape.Thigh, thigh, 0.01f, "thigh");
		AssertEx.Near(shape.Shin, shin, 0.01f, "shin");
	}

	[RegressionTest]
	private static void TheHandsCloseOnTheHarnessHandlesInEveryPose()
	{
		Harness h = LoadHarness();
		var output = new FultonBodyOutput();
		foreach ((string name, FultonBodyPhase phase, FultonDanglePose? pose) in Moments())
		{
			FultonBodyInput input = Input(h, phase, pose);
			FultonBodySolver.Solve(input, output);
			AssertEx.True(output.GripErrorLeft < 0.01f && output.GripErrorRight < 0.01f,
				$"{name}: the fists are on the handles ({output.GripErrorLeft * 1000f:0} / {output.GripErrorRight * 1000f:0} mm)");
			AssertEx.True(output.WristLeft <= FultonBodySolver.WristLimit + 0.5f && output.WristRight <= FultonBodySolver.WristLimit + 0.5f,
				$"{name}: wrists {output.WristLeft:0} / {output.WristRight:0} degrees");
			AssertEx.True(output.WristLeft <= 45f && output.WristRight <= 45f,
				$"{name}: the handles are turned so the wrists stay near straight ({output.WristLeft:0} / {output.WristRight:0} degrees)");
			foreach (float elbow in new[] { output.ElbowLeft, output.ElbowRight })
			{
				AssertEx.True(elbow > 20f && elbow < 150f, $"{name}: elbow bent {elbow:0} degrees (holding on, not locked straight or folded shut)");
			}

			// The elbows hang down and out at the sides, not up or across the chest.
			Vector3 up = Vector3.Transform(Vector3.UnitY, input.Body);
			Vector3 rightAxis = Vector3.Transform(Vector3.UnitX, input.Body);
			for (int side = 0; side < 2; side++)
			{
				bool left = side == 0;
				Vector3 shoulder = output.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LUpperarm, left)];
				Vector3 elbow = output.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LForearm1, left)];
				Vector3 d = elbow - shoulder;
				AssertEx.True(Vector3.Dot(d, up) < -0.1f, $"{name}: the {(left ? "left" : "right")} elbow is below its shoulder");
				AssertEx.True(Vector3.Dot(d, rightAxis) * (left ? -1f : 1f) > -0.05f, $"{name}: the {(left ? "left" : "right")} elbow does not cross the chest");
			}

			if (pose.HasValue)
			{
				AssertEx.True(Vector3.Distance(RingOf(output, h.Ring), input.RingTarget) < 0.001f, $"{name}: the chest ring stays on the line");
			}

			// Sanity checks of the solver's own forward kinematics (true by construction while it uses fixed local
			// positions; they guard against it ever placing a bone or the eye another way). They say nothing about
			// how EFT's skeleton is drawn in game: EFT's field-of-view squash of the ribcage, for one, is undone by
			// the rig (FultonDangleRig.Write), not here.
			AssertEx.Near(FultonBodySolver.EyeFromHeadBind.Length(), Vector3.Distance(output.Eye, output.WorldPosition[(int)FultonBone.Head]), 0.002f,
				$"{name}: the eye rides on the head");
			for (int i = 0; i < FultonSkeleton.Count; i++)
			{
				var bone = (FultonBone)i;
				AssertEx.True(float.IsFinite(output.WorldPosition[i].X) && float.IsFinite(output.Local[i].W), $"{name}: {FultonSkeleton.Name(bone)} is finite");
				if (i > 0)
				{
					// Bones only turn: every bone keeps its length (nothing is stretched or moved but the pelvis).
					float length = Vector3.Distance(output.WorldPosition[i], output.WorldPosition[(int)FultonSkeleton.Parent(bone)]);
					AssertEx.Near(FultonSkeleton.LocalPosition(bone).Length(), length, 1e-4f, $"{name}: {FultonSkeleton.Name(bone)} keeps its length");
				}
			}
		}
	}

	[RegressionTest]
	private static void TheFingersCloseRoundTheHandleBar()
	{
		Harness h = LoadHarness();
		var output = new FultonBodyOutput();
		FultonBodyInput input = Input(h, FultonBodyPhase.Tow, Moments().Single(m => m.Name == "tow").Pose);
		FultonBodySolver.Solve(input, output);
		Quaternion spine3 = output.WorldRotation[(int)FultonBone.Spine3];
		Vector3 spine3At = output.WorldPosition[(int)FultonBone.Spine3];
		for (int side = 0; side < 2; side++)
		{
			bool left = side == 0;
			FultonGrip grip = left ? h.Left : h.Right;
			Vector3 centre = spine3At + Vector3.Transform(grip.Position, spine3);
			Vector3 along = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, spine3 * grip.Rotation));
			for (int finger = 2; finger <= 5; finger++)
			{
				// Each finger's middle and tip joints wrap the bar: within a few centimetres of its axis.
				foreach (int joint in new[] { 2, 3 })
				{
					Vector3 p = output.WorldPosition[(int)FultonSkeleton.Digit(left, finger, joint)] - centre;
					float fromAxis = (p - along * Vector3.Dot(p, along)).Length();
					AssertEx.True(fromAxis < 0.06f, $"{(left ? "left" : "right")} finger {finger} joint {joint} is {fromAxis * 100f:0.0} cm from the bar");
				}
			}

			// Closed, not EFT's relaxed hand: the fingertips are nearer the bar than with the fingers open.
			FultonBodyInput open = Input(h, FultonBodyPhase.Tow, Moments().Single(m => m.Name == "tow").Pose);
			open.Key = new FultonBodyKey(FultonBodyKeys.Tow.SpineFlex, FultonBodyKeys.Tow.ClavicleRaise, FultonBodyKeys.Tow.ClavicleForward, 0f, 0f,
				FultonBodyKeys.Tow.ElbowOut, FultonBodyKeys.Tow.FootPoint, FultonBodyKeys.Tow.ToeCurl);
			var relaxed = new FultonBodyOutput();
			FultonBodySolver.Solve(open, relaxed);
			float closed = 0f;
			float loose = 0f;
			for (int finger = 2; finger <= 5; finger++)
			{
				FultonBone tip = FultonSkeleton.Digit(left, finger, 3);
				closed += Vector3.Distance(output.WorldPosition[(int)tip], centre);
				loose += Vector3.Distance(relaxed.WorldPosition[(int)tip], centre);
			}

			AssertEx.True(closed < loose - 0.02f, $"{(left ? "left" : "right")}: fingertips {closed / 4f * 100f:0.0} cm from the bar closed, {loose / 4f * 100f:0.0} cm open");
		}
	}

	/// <summary>The right hand takes the carabiner where the clip-in shows it (FultonClipIn.ViewSeat with the view tipped down).</summary>
	[RegressionTest]
	private static void TheRightHandTakesTheCarabinerAtTheClipIn()
	{
		Harness h = LoadHarness();
		var output = new FultonBodyOutput();
		FultonBodyInput input = Input(h, FultonBodyPhase.ClipIn, null);
		FultonBodySolver.Solve(input, output);
		Vector3 eye = output.Eye;
		// The player faces -Z; the clip-in tips the view 38 degrees down and holds the carabiner 0.42 m ahead,
		// 0.13 m below and 0.09 m right of the eye, in the view's own frame.
		Quaternion facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
		Quaternion view = facing * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 38f * Deg);
		Vector3 seat = eye + Vector3.Transform(new Vector3(0.09f, -0.13f, 0.42f), view);
		// FultonHarnessProp.TryGetClipGrip: held upright in front as a pole is, thumb up, the back of the hand to the right and front.
		Vector3 backOfHand = FultonBodySolver.CarabinerBackOfHand(Vector3.Transform(Vector3.UnitX, facing), Vector3.Transform(Vector3.UnitZ, facing));
		input.HoldRight = new FultonGrip(seat + 0.05f * Vector3.UnitY,
			FultonDangle.Basis(Vector3.Cross(Vector3.UnitY, backOfHand), Vector3.UnitY, backOfHand));
		input.HoldRightWeight = 1f;
		FultonBodySolver.Solve(input, output);
		AssertEx.True(output.GripErrorRight < 0.01f, $"the right fist is on the carabiner ({output.GripErrorRight * 1000f:0} mm)");
		AssertEx.True(output.GripErrorLeft < 0.01f, $"the left stays on its handle ({output.GripErrorLeft * 1000f:0} mm)");
		AssertEx.True(output.WristRight <= 30f, $"right wrist {output.WristRight:0} degrees (a pole's grip, the wrist near straight)");
		// The elbow comes out to the side for it, not down across the ribs.
		Vector3 right = Vector3.Transform(Vector3.UnitX, facing);
		Vector3 elbowOut = output.WorldPosition[(int)FultonBone.RForearm1] - output.WorldPosition[(int)FultonBone.RUpperarm];
		AssertEx.True(Vector3.Dot(elbowOut, right) > 0.12f, $"the right elbow is out to the side ({Vector3.Dot(elbowOut, right):0.00} m)");
		Vector3 fist = output.WorldPosition[(int)FultonBone.RPalm];
		AssertEx.True(Vector3.Distance(fist, eye) > 0.2f, "the hand stays out of the lens");

		// Half way, the hand is between its handle and the carabiner.
		input.HoldRightWeight = 0.5f;
		FultonBodySolver.Solve(input, output);
		AssertEx.True(output.GripErrorRight < 0.01f, "a blended hold is still reached");
	}

	[RegressionTest]
	private static void TheHeadTurnsToTheLookWithinTheNecksRange()
	{
		Harness h = LoadHarness();
		var output = new FultonBodyOutput();
		FultonDanglePose tow = Moments().Single(m => m.Name == "tow").Pose!.Value;
		FultonBodyInput input = Input(h, FultonBodyPhase.Tow, tow);
		FultonBodySolver.Solve(input, output);
		Quaternion chest = output.WorldRotation[(int)FultonBone.Spine3] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		Vector3 chestForward = Vector3.Transform(Vector3.UnitZ, chest);
		Vector3 chestUp = Vector3.Transform(Vector3.UnitY, chest);
		Vector3 chestRight = Vector3.Transform(Vector3.UnitX, chest);

		// In range: the head faces the look exactly.
		Vector3 inRange = Vector3.Normalize(chestForward + 0.5f * chestRight - 0.3f * chestUp);
		input.Look = inRange;
		FultonBodySolver.Solve(input, output);
		AssertEx.False(output.LookLimited, "a look the neck reaches");
		AssertEx.True(Vector3.Dot(output.Look, inRange) > 0.9999f, "the view keeps the player's look");
		Vector3 headForward = Vector3.Transform(Vector3.UnitZ,
			output.WorldRotation[(int)FultonBone.Head] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Head)));
		AssertEx.True(Vector3.Dot(headForward, inRange) > 0.999f, "and the head faces it");

		// Behind the shoulder, straight up or down: held at the edge of the range (neck, chest, then the eyes), never past it.
		float eyeRange = MathF.Sqrt(FultonBodySolver.EyeLookDown * FultonBodySolver.EyeLookDown + FultonBodySolver.EyeLookTurn * FultonBodySolver.EyeLookTurn);
		foreach (Vector3 wanted in new[] { -chestForward + 0.2f * chestRight, chestRight, -chestUp - 0.05f * chestForward, chestUp })
		{
			input.Look = Vector3.Normalize(wanted);
			FultonBodySolver.Solve(input, output);
			AssertEx.True(MathF.Abs(output.HeadYaw) <= FultonBodySolver.HeadYawLimit + 0.01f, $"head yaw {output.HeadYaw:0}");
			AssertEx.True(output.HeadPitch <= FultonBodySolver.HeadPitchUpLimit + 0.01f && output.HeadPitch >= -FultonBodySolver.HeadPitchDownLimit - 0.01f,
				$"head pitch {output.HeadPitch:0}");
			AssertEx.True(MathF.Abs(output.EyeYaw) <= FultonBodySolver.EyeLookTurn + 0.01f && output.EyePitch >= -FultonBodySolver.EyeLookDown - 0.01f &&
			              output.EyePitch <= FultonBodySolver.EyeLookUp + 0.01f, $"eyes {output.EyeYaw:0}/{output.EyePitch:0}");
			headForward = Vector3.Transform(Vector3.UnitZ,
				output.WorldRotation[(int)FultonBone.Head] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Head)));
			float offHead = MathF.Acos(Math.Clamp(Vector3.Dot(headForward, output.Look), -1f, 1f)) / Deg;
			AssertEx.True(offHead <= eyeRange + 0.5f,
				$"looking {wanted}: the view is within the eyes' turn of where the head faces ({offHead:0} degrees), never out of the back of the helmet");
			AssertEx.True(Vector3.Distance(RingOf(output, h.Ring), input.RingTarget) < 0.001f, "the chest's help does not move the ring");
		}

		input.Look = Vector3.Normalize(-chestForward + 0.2f * chestRight);
		FultonBodySolver.Solve(input, output);
		AssertEx.True(output.LookLimited, "a look behind the shoulder is held at the range");
	}

	[RegressionTest]
	private static void NothingIsPosedAtNoWeightAndTheSolveIsDeterministic()
	{
		Harness h = LoadHarness();
		var animated = new Quaternion[FultonSkeleton.Count];
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			animated[i] = FultonSkeleton.LocalRotation((FultonBone)i);
		}

		// A standing EFT pose turned to face -Z, its ring where EFT has it.
		animated[0] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) * FultonSkeleton.BindRotation(FultonBone.Pelvis);
		FultonBodyInput input = Input(h, FultonBodyPhase.Tow, Moments().Single(m => m.Name == "tow").Pose);
		input.Animated = animated;
		input.TorsoWeight = 0f;
		input.ArmWeight = 0f;
		input.LegWeight = 0f;
		var output = new FultonBodyOutput();
		FultonBodySolver.Solve(input, output);
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			AssertEx.True(output.Local[i] == animated[i], $"{FultonSkeleton.Name((FultonBone)i)}: EFT's own rotation at no weight");
		}

		input.TorsoWeight = 1f;
		input.ArmWeight = 1f;
		input.LegWeight = 1f;
		var a = new FultonBodyOutput();
		var b = new FultonBodyOutput();
		FultonBodySolver.Solve(input, a);
		FultonBodySolver.Solve(input, b);
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			AssertEx.True(a.Local[i] == b.Local[i] && a.WorldPosition[i] == b.WorldPosition[i], "the same input gives the same pose");
		}
	}

	[RegressionTest]
	private static void TheAuthoredPosesFollowTheRideWithoutJumps()
	{
		FultonDanglePlan dangle = Dangle(out FultonFlightPlan plan);
		float tow = plan.Tuning.TowSeconds;
		AssertEx.Equal(FultonBodyPhase.Brace, Phase(0f));
		AssertEx.Equal(FultonBodyPhase.Snatch, Phase(dangle.TautTime + 0.05f));
		AssertEx.Equal(FultonBodyPhase.Snatch, Phase(dangle.LiftOffTime + 0.15f));
		AssertEx.Equal(FultonBodyPhase.Tow, Phase(tow * 0.5f));
		AssertEx.Equal(FultonBodyPhase.Winch, Phase(tow + 3f));
		FultonBodyKey settled = FultonBodyKeys.At(tow - 0.01f, dangle.TautTime, dangle.LiftOffTime, tow, out _);
		AssertEx.Near(FultonBodyKeys.Tow.FootPoint, settled.FootPoint, 0.01f, "the tow pose has settled by the winch");

		FultonBodyKey previous = FultonBodyKeys.At(0f, dangle.TautTime, dangle.LiftOffTime, tow, out _);
		const float step = 1f / 60f;
		for (float t = step; t < tow + FultonWinch.Seconds + 1f; t += step)
		{
			FultonBodyKey key = FultonBodyKeys.At(t, dangle.TautTime, dangle.LiftOffTime, tow, out _);
			float angles = new[]
			{
				key.SpineFlex - previous.SpineFlex, key.ClavicleRaise - previous.ClavicleRaise, key.ClavicleForward - previous.ClavicleForward,
				key.FootPoint - previous.FootPoint, key.ToeCurl - previous.ToeCurl,
			}.Max(MathF.Abs);
			float shares = new[] { key.FingerCurl - previous.FingerCurl, key.ThumbWrap - previous.ThumbWrap, key.ElbowOut - previous.ElbowOut }.Max(MathF.Abs);
			AssertEx.True(angles < 3f && shares < 0.1f, $"t={t:0.00}: the pose changes smoothly ({angles:0.00} degrees, {shares:0.000} in a frame)");
			previous = key;
		}

		// Holding on throughout: the fists never open on the line.
		foreach (FultonBodyPhase phase in new[] { FultonBodyPhase.Brace, FultonBodyPhase.Snatch, FultonBodyPhase.Tow, FultonBodyPhase.Winch })
		{
			AssertEx.True(FultonBodyKeys.Of(phase).FingerCurl >= 0.99f && FultonBodyKeys.Of(phase).ThumbWrap >= 0.99f, $"{phase}: a full grip");
		}

		FultonBodyPhase Phase(float tau)
		{
			FultonBodyKeys.At(tau, dangle.TautTime, dangle.LiftOffTime, tow, out FultonBodyPhase phase);
			return phase;
		}
	}

	[RegressionTest]
	private static void TheHarnessIsFittedOverTheGearAndTheHandsStillReachIt()
	{
		AssertEx.True(FultonHarnessFit.Measure(Array.Empty<Vector3>()).IsIdentity, "nothing measured, nothing changed");
		// A shirt: the authored harness already goes round it.
		var shirt = new List<Vector3>();
		for (int i = 0; i < 64; i++)
		{
			float a = 2f * MathF.PI * i / 64f;
			for (float y = -0.05f; y <= 0.2f; y += 0.05f)
			{
				shirt.Add(new Vector3(0.16f * MathF.Sin(a), y, 0.0f + 0.13f * MathF.Cos(a)));
			}
		}

		AssertEx.True(FultonHarnessFit.Measure(shirt).IsIdentity, $"a shirt needs no fit ({FultonHarnessFit.Measure(shirt)})");

		// A plate carrier: 7 cm proud of the shirt at the front, 4 cm at the back and the sides.
		var vest = new List<Vector3>(shirt);
		for (int i = 0; i < 64; i++)
		{
			float a = 2f * MathF.PI * i / 64f;
			for (float y = -0.05f; y <= 0.2f; y += 0.05f)
			{
				float front = MathF.Cos(a) > 0f ? 0.27f : 0.24f;
				vest.Add(new Vector3(0.2f * MathF.Sin(a), y, 0.02f + front * MathF.Cos(a)));
			}
		}

		FultonHarnessFit fit = FultonHarnessFit.Measure(vest);
		AssertEx.True(fit.Front > 1.3f && fit.Back > 1.15f && fit.Side >= 1f, $"the harness goes round the vest ({fit})");
		foreach (Vector3 p in vest.Where(p => MathF.Abs(p.X) < 0.05f && p.Y >= FultonHarnessFit.BandLow && p.Y <= FultonHarnessFit.BandHigh))
		{
			// The belt's front and back, fitted, are outside every point of the vest in front of or behind them.
			float reach = FultonHarnessFit.BeltHalfDepth * (p.Z >= FultonHarnessFit.BeltCentre ? fit.Front : fit.Back);
			AssertEx.True(MathF.Abs(p.Z - FultonHarnessFit.BeltCentre) + FultonHarnessFit.Margin <= reach + 1e-4f,
				$"the belt clears the vest at {p}");
		}

		// Over the shoulders nothing is moved (the straps lie on the gear there).
		var shoulder = new Vector3(0.12f, FultonHarnessFit.ShoulderTo + 0.01f, 0.05f);
		AssertEx.True(Vector3.Distance(shoulder, fit.Apply(shoulder)) < 1e-5f, "the straps over the shoulders stay put");
		// Bulkier than any gear: held at the limits.
		FultonHarnessFit huge = FultonHarnessFit.Measure(new[] { new Vector3(0f, 0.05f, 1f), new Vector3(0f, 0.05f, -1f), new Vector3(1f, 0.05f, 0.02f) });
		AssertEx.True(huge.Front <= FultonHarnessFit.MaxDepthScale && huge.Back <= FultonHarnessFit.MaxDepthScale && huge.Side <= FultonHarnessFit.MaxWidthScale,
			$"held at its limits ({huge})");

		// Fitted over the vest, the handles move out with the belt and the hands still close on them.
		Harness fitted = LoadHarness(fit);
		Harness authored = LoadHarness();
		AssertEx.True(fitted.LeftInHarness.Z > authored.LeftInHarness.Z + 0.02f, $"the handles stand out from the vest ({authored.LeftInHarness} -> {fitted.LeftInHarness})");
		var output = new FultonBodyOutput();
		foreach ((string name, FultonBodyPhase phase, FultonDanglePose? pose) in Moments())
		{
			FultonBodySolver.Solve(Input(fitted, phase, pose), output);
			AssertEx.True(output.GripErrorLeft < 0.01f && output.GripErrorRight < 0.01f,
				$"{name} over a vest: the fists are on the handles ({output.GripErrorLeft * 1000f:0} / {output.GripErrorRight * 1000f:0} mm)");
			AssertEx.True(output.WristLeft <= FultonBodySolver.WristLimit + 0.5f && output.WristRight <= FultonBodySolver.WristLimit + 0.5f,
				$"{name} over a vest: wrists {output.WristLeft:0} / {output.WristRight:0} degrees");
		}
	}

	/// <summary>
	/// Looking down along the body there is no turn about it to flip: the look is a swing from the chest's
	/// forward, so sweeping it from ahead through straight down to below and behind (the hands under the
	/// chin, seen from the eye) moves the view smoothly, with no sudden roll of the head.
	/// </summary>
	[RegressionTest]
	private static void LookingDownPastTheChestNeverFlipsTheHead()
	{
		Harness h = LoadHarness();
		FultonDanglePose tow = Moments().Single(m => m.Name == "tow").Pose!.Value;
		FultonBodyInput input = Input(h, FultonBodyPhase.Tow, tow);
		var output = new FultonBodyOutput();
		FultonBodySolver.Solve(input, output);
		Quaternion chest = output.WorldRotation[(int)FultonBone.Spine3] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		Vector3 previous = Vector3.Zero;
		for (int degrees = 0; degrees <= 150; degrees++)
		{
			// From ahead, down through straight down at 90 degrees, to behind and below; a little to the right.
			float a = degrees * Deg;
			Vector3 inChest = Vector3.Normalize(new Vector3(0.03f, -MathF.Sin(a), MathF.Cos(a)));
			input.Look = Vector3.Transform(inChest, chest);
			FultonBodySolver.Solve(input, output);
			// A look 3 cm to the right of the middle turns the head a few degrees right, never round (180 degrees).
			AssertEx.True(MathF.Abs(output.HeadYaw) < 10f && MathF.Abs(output.EyeYaw) < 10f,
				$"{degrees} degrees down: no turn round the body (head {output.HeadYaw:0}, eyes {output.EyeYaw:0})");
			if (degrees > 0)
			{
				float step = MathF.Acos(Math.Clamp(Vector3.Dot(previous, output.Look), -1f, 1f)) / Deg;
				AssertEx.True(step < 1.5f, $"{degrees} degrees down: the view moves {step:0.0} degrees for a degree of look");
			}

			previous = output.Look;
		}
	}

	/// <summary>
	/// The chin stop: looking down, the head stops where the chin would meet what is worn on the chest (EFT's
	/// character has a short neck: a plate carrier's top or a shirt's collar is a few centimetres under the
	/// chin), and the chest and the eyes turn for the rest, so the camera at the eye never sinks into the gear.
	/// </summary>
	[RegressionTest]
	private static void TheChinStopsOnWhatIsWornAndTheEyesLookTheRestOfTheWayDown()
	{
		Harness h = LoadHarness();
		FultonDanglePose tow = Moments().Single(m => m.Name == "tow").Pose!.Value;
		var output = new FultonBodyOutput();
		FultonBodyInput input = Input(h, FultonBodyPhase.Tow, tow);
		FultonBodySolver.Solve(input, output);
		Quaternion chest = output.WorldRotation[(int)FultonBone.Spine3] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		Vector3 down = Vector3.Transform(Vector3.Normalize(new Vector3(0f, -1f, 0.15f)), chest);

		// Nothing worn on the chest: the neck's own range.
		input.Look = down;
		FultonBodySolver.Solve(input, output);
		AssertEx.False(output.ChinStopped, "nothing worn, no chin stop");
		AssertEx.Near(-FultonBodySolver.HeadPitchDownLimit, output.HeadPitch, 0.01f, "the neck's own range");

		// A plate carrier: its front 0.27 m before Spine3 up to 0.21 m above it (harness frame).
		var plates = new List<Vector3>();
		for (float x = -0.15f; x <= 0.15f; x += 0.01f)
		{
			for (float y = -0.05f; y <= 0.21f; y += 0.01f)
			{
				plates.Add(new Vector3(x, y, 0.27f - 0.4f * MathF.Max(0f, y - 0.15f)));
			}
		}

		var carrier = new FultonChestSurface(plates);
		input.Chest = carrier;
		FultonBodySolver.Solve(input, output);
		AssertEx.True(output.ChinStopped, "the chin meets the plate carrier");
		AssertEx.True(output.HeadPitch > -FultonBodySolver.HeadPitchDownLimit + 5f, $"the head stops at {output.HeadPitch:0} degrees");
		AssertEx.True(output.ChinToChest >= FultonBodySolver.ChinClearance - 0.002f, $"the chin is {output.ChinToChest * 100f:0.0} cm in front of it");
		AssertEx.True(output.EyePitch < -20f, $"the eyes look down the rest ({output.EyePitch:0} degrees)");
		// The eye (the camera) is never behind the front of what is worn.
		Vector3 eyeInHarness = Vector3.Transform(output.Eye - output.WorldPosition[(int)FultonBone.Spine3],
			Quaternion.Conjugate(output.WorldRotation[(int)FultonBone.Spine3]) * FultonSkeleton.BindRotation(FultonBone.Spine3));
		AssertEx.True(carrier.InFront(eyeInHarness) > 0.05f, $"the eye is {carrier.InFront(eyeInHarness) * 100f:0} cm in front of the carrier");

		// A shirt sits lower and further back: the head goes further down than over the carrier.
		float overCarrier = output.HeadPitch;
		var shirt = new List<Vector3>();
		for (float x = -0.15f; x <= 0.15f; x += 0.01f)
		{
			for (float y = -0.05f; y <= 0.2f; y += 0.01f)
			{
				shirt.Add(new Vector3(x, y, 0.14f - 0.5f * MathF.Max(0f, y - 0.12f)));
			}
		}

		input.Chest = new FultonChestSurface(shirt);
		FultonBodySolver.Solve(input, output);
		AssertEx.True(output.HeadPitch < overCarrier - 2f, $"over a shirt the head goes further down ({output.HeadPitch:0} against {overCarrier:0} degrees)");

		// Looking up or ahead nothing changes.
		input.Look = Vector3.Transform(Vector3.Normalize(new Vector3(0.2f, 0.3f, 1f)), chest);
		input.Chest = carrier;
		FultonBodySolver.Solve(input, output);
		AssertEx.False(output.ChinStopped || output.LookLimited, "looking ahead and up, nothing is stopped");
	}

	/// <summary>
	/// The chin stop on things shaped like what is worn rather than planes, checked against the points
	/// themselves, not the height field the solver builds from them. A shirt, rounded across and falling back
	/// over the top, with a collar band: the chin comes down in front of it and stops its clearance off it. A
	/// rig, deep and rounded, whose top edge is further forward than the chin: the chin comes down onto the
	/// edge and stops above it. Either way, however the head looks down and to the side, the chin is never
	/// inside what is worn and the head still bows.
	/// </summary>
	[RegressionTest]
	private static void TheChinStopsOnARoundedShirtAndOnARigsEdge()
	{
		Harness h = LoadHarness();
		FultonDanglePose tow = Moments().Single(m => m.Name == "tow").Pose!.Value;
		var output = new FultonBodyOutput();
		FultonBodyInput input = Input(h, FultonBodyPhase.Tow, tow);
		FultonBodySolver.Solve(input, output);
		Quaternion chest = output.WorldRotation[(int)FultonBone.Spine3] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));
		// Shaped like the shirt and the LV-119 rig measured in the previews (harness frame).
		List<Vector3> shirt = Worn(0.21f, (x, y) => 0.22f - 1.1f * x * x - 3f * Sq(MathF.Max(0f, y - 0.02f)) +
		                                            (MathF.Abs(x) < 0.07f ? 0.012f * MathF.Exp(-Sq((y - 0.18f) / 0.012f)) : 0f));
		List<Vector3> rig = Worn(0.19f, (x, y) => 0.24f - 1.1f * x * x - 3f * Sq(MathF.Max(0f, y - 0.1f)) +
		                                          (MathF.Abs(x) < 0.09f ? 0.02f * MathF.Exp(-Sq((y - 0.175f) / 0.015f)) : 0f));
		foreach ((string name, List<Vector3> worn, bool overTheFront) in new[] { ("shirt", shirt, true), ("rig", rig, false) })
		{
			input.Chest = new FultonChestSurface(worn);
			int stopped = 0;
			int overWorn = 0;
			for (int i = 0; i <= 12; i++)
			{
				// From the hands below the chest to down and well to either side.
				float side = -0.6f + 0.1f * i;
				input.Look = Vector3.Transform(Vector3.Normalize(new Vector3(side, -1f, 0.15f)), chest);
				FultonBodySolver.Solve(input, output);
				AssertEx.True(output.HeadPitch < -5f, $"{name}, looking down and {side:0.0} to the side: the head still bows ({output.HeadPitch:0} degrees)");
				if (!output.ChinStopped)
				{
					continue;
				}

				stopped++;
				Vector3 chin = output.ChinInHarness;
				float nearest = float.PositiveInfinity;
				float top = float.NegativeInfinity;
				foreach (Vector3 p in worn)
				{
					if (MathF.Abs(p.X - chin.X) <= 0.01f)
					{
						top = MathF.Max(top, p.Y);
						if (MathF.Abs(p.Y - chin.Y) <= 0.01f)
						{
							nearest = MathF.Min(nearest, chin.Z - p.Z);
						}
					}
				}

				AssertEx.True(nearest >= FultonBodySolver.ChinClearance - 0.003f,
					$"{name}, looking down and {side:0.0} to the side: the chin is {nearest * 100f:0.0} cm in front of what is worn under it");
				if (float.IsFinite(nearest))
				{
					overWorn++;
				}
				else
				{
					AssertEx.True(chin.Y > top, $"{name}, looking down and {side:0.0} to the side: the chin is above the edge ({chin.Y:0.000} against {top:0.000} m)");
				}
			}

			AssertEx.True(stopped >= 10, $"{name}: the chin stops looking down ({stopped} of 13 looks)");
			if (overTheFront)
			{
				AssertEx.True(overWorn >= 6, $"{name}: the chin comes down in front of it and stops there ({overWorn} of 13 looks; turned well to the side it stops on the edge)");
			}
		}

		static float Sq(float v) => v * v;

		static List<Vector3> Worn(float top, Func<float, float, float> front)
		{
			var points = new List<Vector3>();
			for (float x = -0.18f; x <= 0.18f; x += 0.007f)
			{
				for (float y = -0.04f; y <= top; y += 0.007f)
				{
					points.Add(new Vector3(x, y, front(x, y)));
				}
			}

			return points;
		}
	}

	/// <summary>
	/// EFT turns the carried body toward the look: the root once the look is past its hands-to-body angle
	/// (MovementContext.Rotation), the pelvis on the spot before that (its turn-in-place animation). Either
	/// swings EFT's chest ring round; the ring is held where it was from the pelvis at the facing the pose
	/// began with (FultonBodySolver.RingHeld), so the hanging body, the line's end and the eye stay put
	/// while the player looks round, and still rise with EFT's body as it stands up from the brace.
	/// </summary>
	[RegressionTest]
	private static void TheRingStaysPutWhenEftTurnsTheBodyToTheLook()
	{
		var root = new Vector3(3f, 100f, -2f);
		Vector3 pelvisAtStart = root + new Vector3(0.02f, 0.93f, -0.015f);
		Vector3 ringAtStart = root + new Vector3(0.15f, 1.35f, 0.22f);
		Vector3 ringFromPelvis = ringAtStart - pelvisAtStart;
		AssertEx.True(Vector3.Distance(FultonBodySolver.RingHeld(pelvisAtStart, root, 0f, 0f, ringFromPelvis), ringAtStart) < 1e-5f, "where it was when pinned");
		float worstUnpinned = 0f;
		for (int yaw = -180; yaw <= 180; yaw += 15)
		{
			// EFT turned the whole body about the root this far (Unity's yaw: (sin, 0, cos) faces it).
			Quaternion turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * Deg);
			Vector3 pelvis = root + Vector3.Transform(pelvisAtStart - root, turn);
			Vector3 ring = root + Vector3.Transform(ringAtStart - root, turn);
			worstUnpinned = MathF.Max(worstUnpinned, Vector3.Distance(ring, ringAtStart));
			AssertEx.True(Vector3.Distance(FultonBodySolver.RingPin(ring, root, yaw, 0f), ringAtStart) < 1e-4f, $"turned {yaw} degrees: the ring pinned back");
			AssertEx.True(Vector3.Distance(FultonBodySolver.RingHeld(pelvis, root, yaw, 0f, ringFromPelvis), ringAtStart) < 1e-4f,
				$"turned {yaw} degrees about the root: the ring held where it was");
			// The pelvis turned on the spot instead (the root not yet): its position, and so the ring, stays.
			AssertEx.True(Vector3.Distance(FultonBodySolver.RingHeld(pelvisAtStart, root, 0f, 0f, ringFromPelvis), ringAtStart) < 1e-5f,
				$"turned {yaw} degrees on the spot: the ring held where it was");
		}

		AssertEx.True(worstUnpinned > 0.5f, $"without the pin the ring would swing round the root ({worstUnpinned:0.00} m at most)");
		// EFT stands the body up from the brace's crouch: the ring rises with it.
		Vector3 risen = FultonBodySolver.RingHeld(pelvisAtStart + new Vector3(0f, 0.25f, 0f), root, 0f, 0f, ringFromPelvis);
		AssertEx.True(Vector3.Distance(risen, ringAtStart + new Vector3(0f, 0.25f, 0f)) < 1e-5f, "it rises with EFT's body");
		AssertEx.Near(Vector3.Distance(Vector3.Transform(new Vector3(0f, 0f, 1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 90f * Deg)), Vector3.UnitX), 0f, 1e-5f,
			"a yaw of 90 degrees faces +X, as Unity's");

		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		string target = FultonWindAndWinchTests.Between(rig, "private Vector3 RingTarget(Transform spine3, Transform pelvis, float body)", "private void Write(float arms)");
		AssertEx.Contains("float yaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;", target, "the facing as the pin turns it");
		AssertEx.Contains("_ringFromPelvis = live - pelvis.position;", target, "pinned from EFT's ring when the pose takes the body");
		AssertEx.Contains("FultonBodySolver.RingHeld(ToN(pelvis.position), ToN(_player.Position), yaw, _pinnedYaw, ToN(_ringFromPelvis))", target);
		AssertEx.Contains("return Vector3.Lerp(live, ToU(held), body);", target, "EFT's own ring while the pose blends in or out");
		AssertEx.Contains("_input.RingTarget = ToN(RingTarget(spine3, pelvis, body));", rig);
	}

	/// <summary>
	/// The fit over gear reshapes the belt and straps, but the D-ring and the handles are rigid: each rides on
	/// its strap where it is fastened, moved and turned as the fitted strap is there (FultonHarnessFit.Rigid),
	/// and the carabiner's seat goes with the ring. Moved by their own origins instead, the handles, which
	/// stand out from their straps, came off them, and the seat left the ring (the round 10 review).
	/// </summary>
	[RegressionTest]
	private static void TheFitKeepsTheRingAndHandlesOnTheirStrapsAndTheCarabinerInTheRing()
	{
		// The geometry first: the nearest point of a triangle.
		Vector3 a = Vector3.Zero;
		Vector3 b = Vector3.UnitX;
		Vector3 c = Vector3.UnitY;
		AssertEx.True(Vector3.Distance(FultonHarnessFit.ClosestOnTriangle(new Vector3(0.2f, 0.2f, 1f), a, b, c), new Vector3(0.2f, 0.2f, 0f)) < 1e-6f, "over the face: onto it");
		AssertEx.True(Vector3.Distance(FultonHarnessFit.ClosestOnTriangle(new Vector3(2f, -1f, 0f), a, b, c), b) < 1e-6f, "past a corner: the corner");
		AssertEx.True(Vector3.Distance(FultonHarnessFit.ClosestOnTriangle(new Vector3(1f, 1f, 0f), a, b, c), new Vector3(0.5f, 0.5f, 0f)) < 1e-6f, "beside an edge: onto it");
		FultonHarnessFit.None.Follow(new Vector3(0.15f, 0.17f, 0.22f), out Vector3 same, out Quaternion still);
		AssertEx.True(Vector3.Distance(same, new Vector3(0.15f, 0.17f, 0.22f)) < 1e-6f && MathF.Abs(still.W) > 0.99999f, "no fit, no motion");

		List<HarnessPart> parts = LoadHarnessParts();
		(List<Vector3> fabric, List<int> triangles) = Fabric(parts);
		// A plate carrier, and the LV-119 rig as measured in the round 10 previews.
		foreach (FultonHarnessFit fit in new[] { new FultonHarnessFit(1.2f, 1.5f, 1f, 1), new FultonHarnessFit(1.33f, 1.61f, 1f, 1) })
		{
			(List<Vector3> fitted, _) = Fabric(parts, fit);
			foreach (string name in new[] { "Ring", "GripLeft", "GripRight" })
			{
				HarnessPart part = parts.Single(p => p.Name == name);
				fit.Rigid(fabric, triangles, part.Position, out Vector3 on, out Vector3 to, out Quaternion turn);
				Vector3 byOrigin = fit.Apply(part.Position) - part.Position;
				float worst = 0f;
				float worstByOrigin = 0f;
				int lying = 0;
				foreach (Vector3 v in part.Vertices)
				{
					float before = SurfaceDistance(fabric, triangles, v);
					if (before > 0.012f)
					{
						continue;
					}

					// Where the part lies on its strap: it lies there as near after the fit as before.
					lying++;
					worst = MathF.Max(worst, MathF.Abs(SurfaceDistance(fitted, triangles, FultonHarnessFit.Carry(v, on, to, turn)) - before));
					worstByOrigin = MathF.Max(worstByOrigin, MathF.Abs(SurfaceDistance(fitted, triangles, v + byOrigin) - before));
				}

				AssertEx.True(lying >= 10, $"{name} lies on its strap ({lying} points)");
				AssertEx.True(worst < 0.01f, $"{fit}: the {name} stays on its strap ({worst * 1000f:0} mm from where it lay)");
				if (name != "Ring")
				{
					AssertEx.True(worstByOrigin > 0.012f, $"{fit}: moved by its own origin the {name} would come off its strap ({worstByOrigin * 1000f:0} mm)");
				}
			}

			// The carabiner's seat goes with the D-ring.
			HarnessPart ring = parts.Single(p => p.Name == "Ring");
			Vector3 seat = parts.Single(p => p.Name == "Clip").Position;
			float authored = ring.Vertices.Min(v => Vector3.Distance(v, seat));
			fit.Rigid(fabric, triangles, ring.Position, out Vector3 ringOn, out Vector3 ringTo, out Quaternion ringTurn);
			Vector3 seated = FultonHarnessFit.Carry(seat, ringOn, ringTo, ringTurn);
			float after = ring.Vertices.Min(v => Vector3.Distance(FultonHarnessFit.Carry(v, ringOn, ringTo, ringTurn), seated));
			AssertEx.Near(authored, after, 0.001f, $"{fit}: the carabiner's seat stays in the D-ring");
			Vector3 ringByOrigin = fit.Apply(ring.Position) - ring.Position;
			float apart = ring.Vertices.Min(v => Vector3.Distance(v + ringByOrigin, fit.Apply(seat)));
			AssertEx.True(apart > authored + 0.01f, $"{fit}: each moved by its own point, the seat would leave the ring ({apart * 100f:0.0} cm)");
		}
	}

	private static float SurfaceDistance(List<Vector3> vertices, List<int> triangles, Vector3 p) =>
		FultonHarnessFit.NearestOnSurface(vertices, triangles, p, out Vector3 q) ? Vector3.Distance(p, q) : float.PositiveInfinity;

	/// <summary>The shipped harness is in separate parts with a handle on each strap, so only a part really at the lens is hidden.</summary>
	[RegressionTest]
	private static void TheShippedHarnessIsInPartsWithHandles()
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		JsonElement harness = payload.RootElement.GetProperty("assets").GetProperty("Harness");
		var parts = harness.GetProperty("parts").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString() ?? string.Empty, p => p);
		// Round 11: the belt is two pieces, the front's round the chest between the side buckles and the back's round the back.
		foreach (string part in new[] { "Body", "BeltFront", "BeltBack", "BackPad", "StrapLeft", "StrapRight", "Ring", "GripLeft", "GripRight", "Clip" })
		{
			AssertEx.True(parts.ContainsKey(part), $"the harness has its {part}");
			AssertEx.True(parts[part].GetProperty("mesh").GetProperty("indices").GetArrayLength() >= 3, $"{part} has triangles");
		}

		AssertEx.True(parts.Count <= 16, "within the prop library's part limit");
		JsonElement anchors = harness.GetProperty("anchors");
		Vector3 left = Vec(anchors.GetProperty("GripLeft").GetProperty("position"));
		Vector3 right = Vec(anchors.GetProperty("GripRight").GetProperty("position"));
		AssertEx.True(Vector3.Distance(left, new Vector3(-right.X, right.Y, right.Z)) < 1e-4f, "the handles mirror each other");
		AssertEx.True(right.X > 0.08f && right.Z > 0.2f && right.Y > 0f && right.Y < 0.15f, $"the right handle is on the right chest, in front ({right})");
		Vector3 ring = Vec(anchors.GetProperty("LineAttach").GetProperty("position"));
		AssertEx.True(ring.Y > right.Y + 0.1f, "the handles are a hand's breadth below the ring");
		foreach (string grip in new[] { "GripLeft", "GripRight" })
		{
			Quaternion q = Rot(anchors.GetProperty(grip).GetProperty("rotation"));
			Vector3 along = Vector3.Transform(Vector3.UnitY, q);
			Vector3 outward = Vector3.Transform(Vector3.UnitZ, q);
			AssertEx.True(along.Y > 0.7f, $"{grip}: the bar runs up the strap ({along})");
			AssertEx.True(outward.Z > 0.5f, $"{grip}: the handle stands out from the chest ({outward})");
		}

		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("private static readonly HashSet<string> RigidParts = new(StringComparer.Ordinal) { \"Ring\", \"GripLeft\", \"GripRight\", \"Clip\" };", props);
		AssertEx.Contains("FireSupportPlugin.LogSource?.LogInfo($\"TSC Fulton harness: {Name} {(hide ? \"hidden\" : \"shown\")}, {distance:0.000} m from the camera.\");", props,
			"every hide and show is logged, with the distance");
		string attach = FultonWindAndWinchTests.Between(props, "public static FultonHarnessProp Attach(Transform spine)", "public void Dispose()");
		AssertEx.Contains("FultonSkeleton.BindRotation(FultonBone.Spine3)", attach, "on Spine3 as the bind pose has it, whatever EFT's pose at the brace");
		string fit = FultonWindAndWinchTests.Between(props, "public FultonHarnessFit Fit(EFT.Player player)", "private void Measure(Renderer renderer");
		AssertEx.Contains("EFT.InventoryLogic.EquipmentSlot.ArmorVest, EFT.InventoryLogic.EquipmentSlot.TacticalVest", fit, "measured over the armour and the rig");
		AssertEx.Contains("catch (Exception ex)", fit, "a failed fit leaves the authored harness");
	}

	/// <summary>
	/// Round 10 follow-up: the pose lab refused the player in game ("this skeleton's proportions differ from
	/// EFT's player skeleton by 0.149 m"). EFT's first-person field-of-view compensation turns the ribcage to
	/// the look and puts the collarbones back where they were, so they hang from it at other places than the
	/// table's. The turn is read off the collarbones, exactly, for any turn.
	/// </summary>
	[RegressionTest]
	private static void EftsRibcageTurnIsReadOffTheCollarbones()
	{
		Vector3 left = FultonSkeleton.LocalPosition(FultonBone.LCollarbone);
		Vector3 right = FultonSkeleton.LocalPosition(FultonBone.RCollarbone);
		Quaternion none = FultonSkeleton.RibcageTurn(left, right, out float misfit);
		AssertEx.True(FultonSkeleton.Degrees(none) < 0.01f && misfit < 1e-6f, $"no turn on the table's places ({FultonSkeleton.Degrees(none):0.000} degrees, {misfit * 1000f:0.000} mm)");
		AssertEx.Near(120f, FultonSkeleton.Degrees(Quaternion.CreateFromAxisAngle(Vector3.UnitY, 120f * Deg)), 0.01f, "a turn's angle");
		AssertEx.Near(180f, FultonSkeleton.Degrees(Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI)), 0.01f, "half round");

		var turns = new List<Quaternion>();
		for (int i = 0; i < 24; i++)
		{
			// Turns all over the sphere, up to half round (EFT's is 100-150 degrees, from the look and the stance).
			Vector3 axis = Vector3.Normalize(new Vector3(MathF.Sin(i * 1.7f), MathF.Cos(i * 2.3f), MathF.Sin(i * 0.9f + 0.4f)));
			turns.Add(Quaternion.CreateFromAxisAngle(axis, (7.5f * i + 1f) * Deg));
		}

		turns.Add(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 179.9f * Deg));
		foreach (Quaternion turn in turns)
		{
			Quaternion read = FultonSkeleton.RibcageTurn(Vector3.Transform(left, turn), Vector3.Transform(right, turn), out float off);
			float error = FultonSkeleton.Degrees(Quaternion.Conjugate(turn) * read);
			AssertEx.True(error < 0.05f && off < 1e-5f, $"a turn of {FultonSkeleton.Degrees(turn):0.0} degrees read back within {error:0.000} degrees ({off * 1000f:0.000} mm)");
		}

		// Nothing to read: no turn, and the misfit says so.
		Quaternion unread = FultonSkeleton.RibcageTurn(Vector3.Zero, right, out float unreadable);
		AssertEx.True(FultonSkeleton.Degrees(unread) < 0.01f && float.IsPositiveInfinity(unreadable), "unreadable places: no turn");
		FultonSkeleton.RibcageTurn(left, left * 2f, out float parallel);
		AssertEx.True(float.IsPositiveInfinity(parallel), "two collarbones in a line give no frame");
		FultonSkeleton.RibcageTurn(new Vector3(float.NaN, 0f, 0f), right, out float nan);
		AssertEx.True(float.IsPositiveInfinity(nan), "nor do NaNs");
	}

	/// <summary>
	/// The check before a ride with EFT's turn taken out: EFT's skeleton passes at any turn (the round 10 check
	/// refused it for the collarbones' places alone), another skeleton is still refused, and the bone that is
	/// off is named.
	/// </summary>
	[RegressionTest]
	private static void TheSkeletonCheckTakesOutEftsRibcageTurnAndNamesTheBoneOff()
	{
		var places = new Vector3[FultonSkeleton.Count];
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			places[i] = FultonSkeleton.LocalPosition((FultonBone)i);
		}

		float bind = FultonSkeleton.Misfit(places, out _, out Quaternion noTurn);
		AssertEx.True(bind < 1e-5f && FultonSkeleton.Degrees(noTurn) < 0.01f, $"the table passes its own check ({bind * 1000f:0.0000} mm, {FultonSkeleton.Degrees(noTurn):0.000} degrees)");

		// EFT's turn at the look and stance the player had (the brace: 100-150 degrees): what the round 10 check saw.
		float largestBefore = 0f;
		foreach (Quaternion look in new[] { Look(0f, 0f), Look(-30f, 20f), Look(45f, -60f), Look(-60f, 170f) })
		{
			Quaternion turn = Quaternion.Normalize(Quaternion.Conjugate(look) * RibcageBind());
			var live = (Vector3[])places.Clone();
			live[(int)FultonBone.LCollarbone] = Vector3.Transform(places[(int)FultonBone.LCollarbone], turn);
			live[(int)FultonBone.RCollarbone] = Vector3.Transform(places[(int)FultonBone.RCollarbone], turn);
			float before = MathF.Max(
				Vector3.Distance(live[(int)FultonBone.LCollarbone], places[(int)FultonBone.LCollarbone]),
				Vector3.Distance(live[(int)FultonBone.RCollarbone], places[(int)FultonBone.RCollarbone]));
			largestBefore = MathF.Max(largestBefore, before);
			float now = FultonSkeleton.Misfit(live, out FultonBone worst, out Quaternion read);
			AssertEx.True(now < 1e-4f, $"EFT's skeleton with a {FultonSkeleton.Degrees(turn):0} degree turn passes ({now * 1000f:0.00} mm, {FultonSkeleton.Name(worst == FultonBone.None ? FultonBone.Pelvis : worst)})");
			AssertEx.True(FultonSkeleton.Degrees(Quaternion.Conjugate(turn) * read) < 0.05f, "and the turn comes back with it");
		}

		AssertEx.True(largestBefore > 0.1f, $"the round 10 check refused it for the collarbones alone ({largestBefore:0.000} m; 0.149 m in game)");

		// Another skeleton: a longer upper arm (3 cm) and EFT's turn on top.
		var other = (Vector3[])places.Clone();
		other[(int)FultonBone.LForearm1] *= (other[(int)FultonBone.LForearm1].Length() + 0.03f) / other[(int)FultonBone.LForearm1].Length();
		float off = FultonSkeleton.Misfit(other, out FultonBone named, out _);
		AssertEx.Equal(FultonBone.LForearm1, named);
		AssertEx.Near(0.03f, off, 1e-4f, "how far it is off");

		// Collarbones of other proportions do not fit a turn: still refused.
		var wide = (Vector3[])places.Clone();
		wide[(int)FultonBone.LCollarbone] *= 1.4f;
		AssertEx.True(FultonSkeleton.Misfit(wide, out FultonBone collar, out _) > 0.01f && FultonSkeleton.IsOnRibcage(collar), "wider collarbones are refused");

		// EFT's first-person shoulders: the upper arms moved on the collarbones (PlayerBones.SetShoulders, 2-11 cm in game) are EFT's to move: not checked, measured.
		var shoulders = (Vector3[])places.Clone();
		var moved = new Vector3(0.04f, -0.03f, 0.02f);
		shoulders[(int)FultonBone.LUpperarm] += moved;
		shoulders[(int)FultonBone.RUpperarm] += new Vector3(-0.05f, 0.01f, 0.03f);
		AssertEx.True(FultonSkeleton.Misfit(shoulders, out _, out _) < 1e-5f, "EFT's first-person shoulders pass the check");
		AssertEx.Near(moved.Length(), FultonSkeleton.PlaceOff(FultonBone.LUpperarm, shoulders[(int)FultonBone.LUpperarm], Quaternion.Identity), 1e-5f, "and how far EFT moved them is measured");
		AssertEx.True(FultonSkeleton.IsMovedByEft(FultonBone.LUpperarm) && FultonSkeleton.IsMovedByEft(FultonBone.RUpperarm) && !FultonSkeleton.IsMovedByEft(FultonBone.LForearm1)
		              && !FultonSkeleton.IsMovedByEft(FultonBone.LCollarbone), "only the upper arms");

		// EFT's animation moving the spine, as seen in game (Spine3 35 mm off its place on Spine2): measured and named; the rig
		// refuses only beyond its skeleton tolerance (FultonRound10SourceContractTests), and the pose puts the place back.
		var spine = (Vector3[])places.Clone();
		spine[(int)FultonBone.Spine3] = new Vector3(-0.216f, 0.018f, 0.004f);
		float spineOff = FultonSkeleton.Misfit(spine, out FultonBone spineNamed, out _);
		AssertEx.Equal(FultonBone.Spine3, spineNamed);
		AssertEx.True(spineOff > 0.03f && spineOff < 0.04f, $"Spine3 {spineOff * 1000f:0} mm off, as in game");

		// A place that cannot be read is refused, named.
		var broken = (Vector3[])places.Clone();
		broken[(int)FultonBone.RCalf] = new Vector3(float.NaN, 0f, 0f);
		AssertEx.True(float.IsPositiveInfinity(FultonSkeleton.Misfit(broken, out FultonBone unreadable, out _)) && unreadable == FultonBone.RCalf, "a NaN place is named");
	}

	/// <summary>
	/// The places the pose is solved and written with: each bone's from EFT's toward the skeleton's own by how much of
	/// the pose it takes. With the table's places the solve is the one before; where the pose does not take the torso,
	/// EFT's spine moved by its animation leaves EFT's pelvis where it is (with the table's places the whole body would
	/// have been moved by about that much at the brace).
	/// </summary>
	[RegressionTest]
	private static void TheBonesArePosedWithThePlacesTheyAreDrawnWith()
	{
		for (int i = 1; i < FultonSkeleton.Count; i++)
		{
			var bone = (FultonBone)i;
			float expected = bone >= FultonBone.LCollarbone && bone <= FultonBone.RDigit53 ? 0.2f : bone >= FultonBone.LThigh1 ? 0.3f : 0.1f;
			AssertEx.Near(expected, FultonSkeleton.WeightOf(bone, 0.1f, 0.2f, 0.3f), 1e-6f, $"{FultonSkeleton.Name(bone)} takes its part's weight");
		}

		var live = new Vector3[FultonSkeleton.Count];
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			live[i] = FultonSkeleton.LocalPosition((FultonBone)i) + new Vector3(0.01f * (i % 3), -0.005f * (i % 2), 0.007f);
		}

		Quaternion turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(0.3f, 1f, -0.2f)), 2.1f);
		live[(int)FultonBone.LCollarbone] = Vector3.Transform(FultonSkeleton.LocalPosition(FultonBone.LCollarbone), turn);
		live[(int)FultonBone.RUpperarm] = new Vector3(float.NaN, 1f, 0f);
		var places = new Vector3[FultonSkeleton.Count];
		foreach (float w in new[] { 0f, 0.5f, 1f })
		{
			FultonSkeleton.PlacesToPose(live, turn, w, w, w, places);
			for (int i = 1; i < FultonSkeleton.Count; i++)
			{
				var bone = (FultonBone)i;
				Vector3 own = FultonSkeleton.LocalPosition(bone);
				Vector3 eft = FultonSkeleton.IsOnRibcage(bone) ? Vector3.Transform(live[i], Quaternion.Conjugate(turn)) : live[i];
				Vector3 expected = bone == FultonBone.RUpperarm ? own : Vector3.Lerp(eft, own, w);
				AssertEx.True(Vector3.Distance(places[i], expected) < 1e-5f, $"{FultonSkeleton.Name(bone)} at weight {w}: from EFT's place to the table's (an unreadable one is the table's)");
			}
		}

		// Written, a collarbone's place goes on the ribcage as EFT turned it; every other place as it is.
		FultonSkeleton.PlacesToPose(live, turn, 0f, 0f, 0f, places);
		AssertEx.True(Vector3.Distance(FultonSkeleton.PlaceToWrite(FultonBone.LCollarbone, places[(int)FultonBone.LCollarbone], turn), live[(int)FultonBone.LCollarbone]) < 1e-5f,
			"untaken, EFT's own collarbone place");
		AssertEx.True(FultonSkeleton.PlaceToWrite(FultonBone.LPalm, places[(int)FultonBone.LPalm], turn) == places[(int)FultonBone.LPalm], "other places as they are");

		// The table's places solve exactly as no places.
		Harness h = LoadHarness();
		FultonDanglePlan dangle = Dangle(out _);
		FultonBodyInput input = Input(h, FultonBodyPhase.Tow, dangle.Sample(dangle.LiftOffTime + 2f));
		var plain = new FultonBodyOutput();
		FultonBodySolver.Solve(input, plain);
		var table = new Vector3[FultonSkeleton.Count];
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			table[i] = FultonSkeleton.LocalPosition((FultonBone)i);
		}

		input.Places = table;
		var withTable = new FultonBodyOutput();
		FultonBodySolver.Solve(input, withTable);
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			AssertEx.True(Vector3.Distance(plain.WorldPosition[i], withTable.WorldPosition[i]) < 1e-6f, $"{FultonSkeleton.Name((FultonBone)i)}: the same pose");
		}
	}

	/// <summary>
	/// End to end on a skeleton as EFT leaves it in first person: the ribcage turned to the look with the
	/// collarbones kept where they were, in some of the cases the upper arms moved on the collarbones toward
	/// EFT's first-person arms' (PlayerBones.SetShoulders) and Spine3 moved by EFT's animation (as seen in game).
	/// The pose is solved with the turn taken out and the places each bone will have (EFT's where the pose does
	/// not take it), and written with the ribcage where EFT has it and those places: EFT's skeleton as written
	/// carries every bone where the solver put it, the fists on the handles, and where only the arms are posed
	/// nothing EFT animates moves. Written as round 10 wrote it, with EFT's shoulders left in place, or solved
	/// with the table's places where EFT moved the spine, it goes wrong.
	/// </summary>
	[RegressionTest]
	private static void ThePoseIsSolvedWithoutEftsRibcageTurnAndWrittenBackWithIt()
	{
		Harness h = LoadHarness();
		var spineMoved = new Vector3(-0.216f, 0.018f, 0.004f);
		foreach ((string name, float torso, Quaternion look, Vector3 shoulderLeft, Vector3 shoulderRight, bool spine) in new[]
		         {
			         ("brace (arms only)", 0f, Look(-20f, 200f), Vector3.Zero, Vector3.Zero, false),
			         ("tow (whole body)", 1f, Look(35f, 150f), Vector3.Zero, Vector3.Zero, false),
			         ("looking up", 0f, Look(-60f, 180f), Vector3.Zero, Vector3.Zero, false),
			         ("brace, EFT's shoulders moved", 0f, Look(-10f, 175f), new Vector3(0.012f, -0.02f, 0.025f), new Vector3(-0.03f, 0.015f, -0.01f), false),
			         ("tow, EFT's shoulders moved", 1f, Look(20f, 190f), new Vector3(-0.02f, 0.01f, 0.015f), new Vector3(0.025f, -0.01f, 0.02f), false),
			         ("brace, EFT's spine and shoulders moved", 0f, Look(5f, 185f), new Vector3(0.05f, -0.02f, 0.03f), new Vector3(-0.02f, 0.01f, 0.01f), true),
			         ("tow, EFT's spine moved", 1f, Look(10f, 170f), Vector3.Zero, Vector3.Zero, true),
		         })
		{
			// EFT's animated pose this frame: the bind pose facing the aircraft (-Z), a little crouched and turned, the arms down.
			var animated = new Quaternion[FultonSkeleton.Count];
			for (int i = 0; i < FultonSkeleton.Count; i++)
			{
				animated[i] = FultonSkeleton.LocalRotation((FultonBone)i);
			}

			animated[(int)FultonBone.Pelvis] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) * FultonSkeleton.BindRotation(FultonBone.Pelvis);
			animated[(int)FultonBone.Spine2] = Quaternion.Normalize(animated[(int)FultonBone.Spine2] * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 12f * Deg));
			animated[(int)FultonBone.Spine3] = Quaternion.Normalize(animated[(int)FultonBone.Spine3] * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 8f * Deg));
			animated[(int)FultonBone.LCollarbone] = Quaternion.Normalize(animated[(int)FultonBone.LCollarbone] * Quaternion.CreateFromAxisAngle(Vector3.UnitY, 10f * Deg));
			animated[(int)FultonBone.RUpperarm] = Quaternion.Normalize(animated[(int)FultonBone.RUpperarm] * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -25f * Deg));
			var pelvis = new Vector3(0.4f, 0.9f, -1.2f);

			// EFT's places this frame: its animation (Spine3, in two cases) and its first-person shoulders (the upper arms).
			Vector3[] livePlace = Places(Quaternion.Identity);
			if (spine)
			{
				livePlace[(int)FultonBone.Spine3] = spineMoved;
			}

			livePlace[(int)FultonBone.LUpperarm] += shoulderLeft;
			livePlace[(int)FultonBone.RUpperarm] += shoulderRight;
			Fk(animated, livePlace, pelvis, out Vector3[] eftPosition, out Quaternion[] eftRotation);

			// Then its field-of-view compensation: the ribcage turned to the look (HandsRotation), its special children put back where they were.
			var live = (Quaternion[])animated.Clone();
			live[(int)FultonBone.Ribcage] = Quaternion.Normalize(Quaternion.Conjugate(eftRotation[(int)FultonBone.Spine3]) * look);
			foreach (FultonBone collar in new[] { FultonBone.LCollarbone, FultonBone.RCollarbone })
			{
				live[(int)collar] = Quaternion.Normalize(Quaternion.Conjugate(look) * eftRotation[(int)collar]);
				livePlace[(int)collar] = Vector3.Transform(eftPosition[(int)collar] - eftPosition[(int)FultonBone.Ribcage], Quaternion.Conjugate(look));
			}

			Fk(live, livePlace, pelvis, out Vector3[] turnedPosition, out _);
			AssertEx.True(Vector3.Distance(turnedPosition[(int)FultonBone.LPalm], eftPosition[(int)FultonBone.LPalm]) < 1e-4f, $"{name}: EFT's turn moves nothing that shows");
			float before = MathF.Max(Vector3.Distance(livePlace[(int)FultonBone.LCollarbone], FultonSkeleton.LocalPosition(FultonBone.LCollarbone)),
				Vector3.Distance(livePlace[(int)FultonBone.RCollarbone], FultonSkeleton.LocalPosition(FultonBone.RCollarbone)));
			AssertEx.True(before > 0.05f, $"{name}: the collarbones are {before * 100f:0} cm from the table's places on the ribcage");

			// The rig: the check passes, the turn is read off the collarbones and taken out of what EFT animated, and the
			// places to pose with are EFT's blended toward the table's by each bone's weight.
			AssertEx.True(FultonSkeleton.Misfit(livePlace, out _, out _) < (spine ? 0.04f : 1e-4f), $"{name}: EFT's skeleton passes the check");
			Quaternion turn = FultonSkeleton.RibcageTurn(livePlace[(int)FultonBone.LCollarbone], livePlace[(int)FultonBone.RCollarbone], out float misfit);
			AssertEx.True(misfit < 1e-4f, $"{name}: the collarbones fit the turn ({misfit * 1000f:0.000} mm)");
			var read = (Quaternion[])live.Clone();
			FultonSkeleton.TakeOutRibcageTurn(read, turn);
			for (int i = 0; i < FultonSkeleton.Count; i++)
			{
				AssertEx.True(FultonSkeleton.Degrees(Quaternion.Conjugate(read[i]) * animated[i]) < 0.05f, $"{name}: {FultonSkeleton.Name((FultonBone)i)} as EFT animated it");
			}

			var places = new Vector3[FultonSkeleton.Count];
			FultonSkeleton.PlacesToPose(livePlace, turn, torso, 1f, torso, places);
			FultonBodyInput input = Input(h, FultonBodyPhase.Brace, null);
			input.Animated = read;
			input.Places = places;
			input.Body = Quaternion.Normalize(animated[(int)FultonBone.Pelvis] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Pelvis)));
			input.RingTarget = eftPosition[(int)FultonBone.Spine3] + Vector3.Transform(h.Ring, eftRotation[(int)FultonBone.Spine3]);
			input.TorsoWeight = torso;
			input.LegWeight = torso;
			input.ArmWeight = 1f;
			input.Key = FultonBodyKeys.Of(torso > 0f ? FultonBodyPhase.Tow : FultonBodyPhase.Brace);
			var output = new FultonBodyOutput();
			FultonBodySolver.Solve(input, output);
			AssertEx.True(output.GripErrorLeft < 0.01f && output.GripErrorRight < 0.01f, $"{name}: solved onto the handles ({output.GripErrorLeft * 1000f:0}/{output.GripErrorRight * 1000f:0} mm)");

			// Written back (FultonDangleRig.Write): the ribcage where EFT has it, every bone's rotation and place.
			Quaternion writeTurn = FultonSkeleton.WriteTurn(look, output.WorldRotation[(int)FultonBone.Ribcage]);
			if (torso <= 0f)
			{
				AssertEx.True(FultonSkeleton.Degrees(Quaternion.Conjugate(writeTurn) * turn) < 0.05f, $"{name}: with only the arms posed it is EFT's turn as read");
			}

			var written = new Quaternion[FultonSkeleton.Count];
			var writtenPlace = new Vector3[FultonSkeleton.Count];
			for (int i = 0; i < FultonSkeleton.Count; i++)
			{
				written[i] = FultonSkeleton.WithRibcageTurn((FultonBone)i, output.Local[i], writeTurn);
				writtenPlace[i] = FultonSkeleton.PlaceToWrite((FultonBone)i, output.Places[i], writeTurn);
			}

			Fk(written, writtenPlace, output.PelvisPosition, out Vector3[] drawn, out Quaternion[] drawnRotation);
			for (int i = 0; i < FultonSkeleton.Count; i++)
			{
				// The ribcage itself keeps EFT's turn (it carries no skin); every bone is where the solver put it.
				bool turned = (FultonBone)i == FultonBone.Ribcage;
				AssertEx.True(Vector3.Distance(drawn[i], output.WorldPosition[i]) < 5e-4f &&
				              (turned || FultonSkeleton.Degrees(Quaternion.Conjugate(drawnRotation[i]) * output.WorldRotation[i]) < 0.1f),
					$"{name}: {FultonSkeleton.Name((FultonBone)i)} drawn where the solver put it ({Vector3.Distance(drawn[i], output.WorldPosition[i]) * 1000f:0.00} mm)");
			}

			AssertEx.True(FultonSkeleton.Degrees(Quaternion.Conjugate(drawnRotation[(int)FultonBone.Ribcage]) * look) < 0.05f,
				$"{name}: the ribcage keeps EFT's turn, so its squash is along the look");
			foreach (bool left in new[] { true, false })
			{
				FultonBone palm = left ? FultonBone.LPalm : FultonBone.RPalm;
				FultonGrip grip = left ? h.Left : h.Right;
				Vector3 fist = drawn[(int)palm] + Vector3.Transform(FultonBodySolver.GripCentreInPalm(left), drawnRotation[(int)palm]);
				Vector3 handle = drawn[(int)FultonBone.Spine3] + Vector3.Transform(grip.Position, drawnRotation[(int)FultonBone.Spine3]);
				AssertEx.True(Vector3.Distance(fist, handle) < 0.01f, $"{name}: the {(left ? "left" : "right")} fist on its handle on EFT's skeleton ({Vector3.Distance(fist, handle) * 1000f:0} mm)");
			}

			if (torso <= 0f)
			{
				// Only the arms posed: nothing EFT animates moves (its pelvis, its spine as its animation has it, the collarbones on its ribcage).
				AssertEx.True(Vector3.Distance(output.PelvisPosition, pelvis) < 1e-4f, $"{name}: EFT's pelvis where EFT has it ({Vector3.Distance(output.PelvisPosition, pelvis) * 1000f:0.0} mm)");
				AssertEx.True(Vector3.Distance(drawn[(int)FultonBone.Spine3], eftPosition[(int)FultonBone.Spine3]) < 1e-4f, $"{name}: Spine3 where EFT has it");
				AssertEx.True(Vector3.Distance(writtenPlace[(int)FultonBone.LCollarbone], livePlace[(int)FultonBone.LCollarbone]) < 1e-4f, $"{name}: the collarbones where EFT had them on it");
				if (spine)
				{
					// Round 10's solver posed the table's places: EFT's moved spine would have moved the whole body.
					input.Places = null;
					var tablePlaces = new FultonBodyOutput();
					FultonBodySolver.Solve(input, tablePlaces);
					AssertEx.True(Vector3.Distance(tablePlaces.PelvisPosition, pelvis) > 0.02f,
						$"{name}: with the table's places EFT's pelvis would have been moved {Vector3.Distance(tablePlaces.PelvisPosition, pelvis) * 100f:0.0} cm");
					input.Places = places;
				}
			}
			else
			{
				AssertEx.True(Vector3.Distance(writtenPlace[(int)FultonBone.Spine3], FultonSkeleton.LocalPosition(FultonBone.Spine3)) < 1e-5f, $"{name}: the posed spine has the skeleton's own places");
			}

			// The upper arms go from EFT's places to the table's as the arms take the pose (no jump as they start), and
			// a collarbone place EFT has a little off its turn (6 mm, within the check) fades the same way.
			var partial = new Vector3[FultonSkeleton.Count];
			var collarLive = (Vector3[])livePlace.Clone();
			var residue = new Vector3(0.004f, -0.003f, 0.0035f);
			collarLive[(int)FultonBone.LCollarbone] += residue;
			foreach (float w in new[] { 0f, 0.5f, 1f })
			{
				FultonSkeleton.PlacesToPose(collarLive, turn, torso, w, torso, partial);
				Vector3 upper = livePlace[(int)FultonBone.LUpperarm];
				AssertEx.True(Vector3.Distance(partial[(int)FultonBone.LUpperarm], Vector3.Lerp(upper, FultonSkeleton.LocalPosition(FultonBone.LUpperarm), w)) < 1e-5f, $"{name}: the upper arm at arms {w}");
				Vector3 collar = FultonSkeleton.PlaceToWrite(FultonBone.LCollarbone, partial[(int)FultonBone.LCollarbone], turn);
				Vector3 posedCollar = FultonSkeleton.LocalPositionWithRibcageTurn(FultonBone.LCollarbone, turn);
				AssertEx.True(Vector3.Distance(collar, posedCollar) <= (1f - w) * residue.Length() + 1e-5f, $"{name}: at arms {w} the collarbone's residue is faded by as much");
				if (w == 0f)
				{
					AssertEx.True(Vector3.Distance(collar, collarLive[(int)FultonBone.LCollarbone]) < 1e-5f, $"{name}: before the arms take the pose, EFT's place exactly");
				}
			}

			if (shoulderLeft != Vector3.Zero || shoulderRight != Vector3.Zero)
			{
				// Left where EFT moved them, the fists miss by about EFT's move.
				var kept = (Vector3[])writtenPlace.Clone();
				kept[(int)FultonBone.LUpperarm] = livePlace[(int)FultonBone.LUpperarm];
				kept[(int)FultonBone.RUpperarm] = livePlace[(int)FultonBone.RUpperarm];
				Fk(written, kept, output.PelvisPosition, out Vector3[] off, out Quaternion[] offRotation);
				float worstOff = 0f;
				foreach (bool left in new[] { true, false })
				{
					FultonBone palm = left ? FultonBone.LPalm : FultonBone.RPalm;
					Vector3 fist = off[(int)palm] + Vector3.Transform(FultonBodySolver.GripCentreInPalm(left), offRotation[(int)palm]);
					Vector3 handle = off[(int)FultonBone.Spine3] + Vector3.Transform((left ? h.Left : h.Right).Position, offRotation[(int)FultonBone.Spine3]);
					worstOff = MathF.Max(worstOff, Vector3.Distance(fist, handle));
				}

				AssertEx.True(worstOff > 0.02f, $"{name}: with EFT's shoulders left in place a fist would miss by {worstOff * 100f:0.0} cm");
			}

			// Round 10, had its check let EFT's skeleton through: solved from EFT's turned rotations as read with the table's
			// places, written as solved, every place left as EFT had it. The fists miss by where the collarbones hang.
			input.Animated = live;
			input.Places = null;
			var round10 = new FultonBodyOutput();
			FultonBodySolver.Solve(input, round10);
			Fk(round10.Local, livePlace, round10.PelvisPosition, out Vector3[] then, out Quaternion[] thenRotation);
			float miss = 0f;
			foreach (bool left in new[] { true, false })
			{
				FultonBone palm = left ? FultonBone.LPalm : FultonBone.RPalm;
				Vector3 fist = then[(int)palm] + Vector3.Transform(FultonBodySolver.GripCentreInPalm(left), thenRotation[(int)palm]);
				Vector3 handle = then[(int)FultonBone.Spine3] + Vector3.Transform((left ? h.Left : h.Right).Position, thenRotation[(int)FultonBone.Spine3]);
				miss = MathF.Max(miss, Vector3.Distance(fist, handle));
			}

			AssertEx.True(miss > 0.05f, $"{name}: round 10's write would have missed a handle by {miss * 100f:0} cm");
		}
	}

	/// <summary>
	/// The first-person eye: round 10 put the view where EFT's camera anchor is from the head, measured in game at
	/// (0.058, -0.018, -0.004) m on the head. On EFT's skeleton that is in the neck, 6 cm below the head bone and behind
	/// the face, inside the drawn shirt (the playtest's first-person view). The view goes between the eyes instead,
	/// in front of the face and above the anchor.
	/// </summary>
	[RegressionTest]
	private static void TheViewIsBetweenTheEyesNotWhereEftsCameraAnchorIs()
	{
		Quaternion head = FultonSkeleton.BindRotation(FultonBone.Head);
		Vector3 headAt = FultonSkeleton.BindPosition(FultonBone.Head);
		Vector3 neckAt = FultonSkeleton.BindPosition(FultonBone.Neck);
		Vector3 eye = headAt + Vector3.Transform(FultonBodySolver.EyeInHeadBind, head);
		Vector3 anchor = headAt + Vector3.Transform(new Vector3(0.058f, -0.018f, -0.004f), head);
		AssertEx.True(eye.Z - headAt.Z > 0.08f && eye.Y > headAt.Y + 0.03f, $"the eye is in front of the face and above the head bone ({eye - headAt})");
		AssertEx.True(anchor.Y < headAt.Y - 0.04f && anchor.Y > neckAt.Y && anchor.Z < headAt.Z, $"EFT's anchor is in the neck, below the head bone and behind it ({anchor - headAt})");
		AssertEx.True(Vector3.Distance(eye, anchor) > 0.15f, $"{Vector3.Distance(eye, anchor) * 100f:0} cm apart");
		Vector3 between = Vector3.Transform(FultonBodySolver.EyeFromHeadBind, Quaternion.Conjugate(head));
		AssertEx.True(Vector3.Distance(between, FultonBodySolver.EyeInHeadBind) < 1e-6f, "the solver's eye on the head is the one between the eyes");
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		string apply = FultonWindAndWinchTests.Between(rig, "private void Apply()", "private void MeasureEye(");
		AssertEx.Contains("_input.EyeInHead = default;", apply, "the solver's eye between the eyes");
		AssertEx.False(apply.Contains("_input.EyeInHead = _eyeCaptured"), "not EFT's anchor");
		AssertEx.Contains("MeasureEye(cam, head);", apply, "EFT's anchor still measured, for the log and the lab's report");
		// From the brace too: with the body drawn, EFT's own camera spot (in the neck) shows the inside of the shirt there as well
		// (the previews of the brace and the clip-in from it). The view goes there to the eyes as the arms take the pose.
		string place = FultonWindAndWinchTests.Between(apply, "bool firstPerson = _player.PointOfView == EPointOfView.FirstPerson;", "_afterApply?.Invoke();");
		AssertEx.Contains("if (firstPerson)\n\t\t\t{", place, "placed whenever the rig poses in first person, the brace and the clip-in included");
		AssertEx.Contains("View(look, body, arms);", place);
		AssertEx.False(place.Contains("body > 0f || _outside"), "not only once the whole body is posed (round 10)");
		FultonWindAndWinchTests.AssertBefore(apply, "_eftCameraPosition = _hasEftCamera ? cam.position : head.position;", "Write(arms);", "EFT's own camera spot, before the pose moves anything");
		string view = FultonWindAndWinchTests.Between(rig, "private void View(Quaternion look, float body, float arms)", "private void PlaceCamera()");
		AssertEx.Contains("if (!_outside && _hasEftCamera && arms < 1f)", view);
		AssertEx.Contains("eye = Vector3.Lerp(_eftCameraPosition, eye, Mathf.Clamp01(arms));", view, "no jump as the arms take the pose or hand it back");
		FultonWindAndWinchTests.AssertBefore(view, "eye = Vector3.Lerp(_eftCameraPosition, eye, Mathf.Clamp01(arms));", "_viewPosition = FultonRideCamera.Safe(from, rotation, eye);");
	}

	/// <summary>EFT's HandsRotation for a look: Quaternion.Euler(pitch, yaw, 0) (Unity: +Y up, yaw about it, then pitch about the right; pitch down is positive).</summary>
	private static Quaternion Look(float pitch, float yaw) =>
		Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * Deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * Deg));

	/// <summary>The ribcage in the bind pose, facing -Z as the player at a pickup does (what EFT's turn is measured from).</summary>
	private static Quaternion RibcageBind() =>
		Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) * FultonSkeleton.BindRotation(FultonBone.Ribcage));

	/// <summary>The table's places of every bone on its parent, the collarbones' turned by <paramref name="turn"/>.</summary>
	private static Vector3[] Places(Quaternion turn)
	{
		var places = new Vector3[FultonSkeleton.Count];
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			places[i] = FultonSkeleton.LocalPositionWithRibcageTurn((FultonBone)i, turn);
		}

		return places;
	}

	/// <summary>Forward kinematics as Unity does it: the pelvis's rotation is its world rotation, every other bone's is local to its parent.</summary>
	private static void Fk(Quaternion[] local, Vector3[] places, Vector3 pelvis, out Vector3[] position, out Quaternion[] rotation)
	{
		position = new Vector3[FultonSkeleton.Count];
		rotation = new Quaternion[FultonSkeleton.Count];
		position[0] = pelvis;
		rotation[0] = Quaternion.Normalize(local[0]);
		for (int i = 1; i < FultonSkeleton.Count; i++)
		{
			int p = (int)FultonSkeleton.Parent((FultonBone)i);
			rotation[i] = Quaternion.Normalize(rotation[p] * local[i]);
			position[i] = position[p] + Vector3.Transform(places[i], rotation[p]);
		}
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);
}

/// <summary>
/// Round 10's runtime: the first-person body on the line, handed back on every exit, the pose lab,
/// and nothing about a pickup's payment changed by either.
/// </summary>
internal static class FultonRound10SourceContractTests
{
	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);

	[RegressionTest]
	private static void TheFirstPersonBodyIsDrawnOnlyOnTheLineAndHandedBackOnEveryExit()
	{
		string body = Read("project/SamSWAT.FireSupport/Unity/Fulton/FultonFirstPersonBody.cs");
		string apply = FultonWindAndWinchTests.Between(body, "public void Apply(bool outside)", "public void Restore(string why)");
		AssertEx.Contains("SetSkin(body, EBodyModelPart.Body, ShadowCastingMode.On);", apply, "the body is drawn");
		AssertEx.Contains("EnableSkin(hands, false);", apply, "the first-person arms are off");
		AssertEx.Contains("watches.gameObject.SetActive(false);", apply, "and the watch");
		AssertEx.Contains("gear += SetSlot(body, slot, ShadowCastingMode.On);", apply, "the gear on the torso is drawn");
		string head = FultonWindAndWinchTests.Between(apply, "int gear = 0;", "foreach (EquipmentSlot slot in BodySlots)");
		AssertEx.Contains("if (outside)", head, "the head is drawn only for an outside view");
		AssertEx.Contains("EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest, EquipmentSlot.Backpack", body);
		AssertEx.Contains("EquipmentSlot.Headwear, EquipmentSlot.Earpiece, EquipmentSlot.Eyewear, EquipmentSlot.FaceCover", body);
		string restore = FultonWindAndWinchTests.Between(body, "public void Restore(string why)", "private void RestoreSkins(");
		AssertEx.Contains("body.UpdatePlayerRenders(pointOfView, body.PlayerSide.Value);", restore, "EFT's own rules for the point of view it is in");
		AssertEx.Contains("dress.AdjustShadowMode(pointOfView);", restore, "for every piece of gear");
		AssertEx.Contains("Restore(\"failed\");", apply, "a failure hands rendering back");
		// The review's first finding: a failure on the first frame left the body drawn, as Restore saw nothing to hand back.
		FultonWindAndWinchTests.AssertBefore(apply, "_active = true;", "SetSkin(body, EBodyModelPart.Body, ShadowCastingMode.On);");
		FultonWindAndWinchTests.AssertBefore(apply, "_active = true;", "SetSkin(body, EBodyModelPart.Head, ShadowCastingMode.ShadowsOnly);");
		// Each step of the hand-back on its own: EFT's pass stops at the first missing mesh.
		string eftPass = FultonWindAndWinchTests.Between(restore, "body.UpdatePlayerRenders(pointOfView, body.PlayerSide.Value);", "int dresses = 0;");
		AssertEx.Contains("RestoreSkins(body, pointOfView);", eftPass, "EFT's rules mesh by mesh when its own pass fails");
		AssertEx.Contains("SetDress(dress, pointOfView != EPointOfView.FirstPerson ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly);", restore,
			"and gear piece by piece");
		AssertEx.False(body.Contains("dress?."), "a destroyed gear piece is Unity's null, which ?. does not see");
		string skins = FultonWindAndWinchTests.Between(body, "private void RestoreSkins(PlayerBody body, EPointOfView pointOfView)", "private static void SetDress(");
		FultonWindAndWinchTests.AssertBefore(skins, "foreach (EBodyModelPart part in", "try", "each skin handed back on its own");

		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		string apply2 = FultonWindAndWinchTests.Between(rig, "private void Apply()", "private void MeasureEye(");
		AssertEx.Contains("bool drawn = _outside || (FultonSettings.FirstPersonBody?.Value ?? true);", apply2);
		// Round 12: not until the view is out of the neck (the arms' weight), where EFT's camera spot is inside the drawn collar.
		AssertEx.Contains("if (firstPerson && drawn && (_outside || !_hasEftCamera || arms >= DrawBodyFrom))", apply2);
		AssertEx.Contains("_body.Restore(!firstPerson ? \"not first person\" : !drawn ? \"setting off\" : \"the view is still near EFT's camera spot\");", apply2,
			"third person, the setting off and the view still in the neck are EFT's");
		AssertEx.Contains("_body.Restore(\"not posed\");", apply2, "only while the body is posed");
		// Not posing at all (the lab's brace on a harness without handles) hands back what the last posed frame drew.
		string notRunning = FultonWindAndWinchTests.Between(apply2, "if (!IsRunning)", "try");
		AssertEx.Contains("_body.Restore(\"not posed\");", notRunning);
		AssertEx.Contains("FultonRideCamera.Restore();", notRunning, "and EFT's near plane");

		string service = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		string reset = FultonWindAndWinchTests.Between(service, "public static void ResetForRaidBoundary(string reason)", "\n\t}\n");
		FultonWindAndWinchTests.AssertBefore(reset, "active.AbortForTeardown(reason);", "FultonPoseLab.StopForTeardown(reason)");
		AssertEx.Contains("TeardownStep(\"the body on the line\", () => FultonDangleRig.Current?.Stop(reason));", reset,
			"nothing keeps posing or drawing a body the raid is taking away");
		// Each teardown step on its own: one that throws cannot keep the next (or TSC's other teardown) from running.
		// The development follow camera lets go of the player too (without touching it).
		AssertEx.Contains("TeardownStep(\"the follow camera\", () => FultonFollowCamera.StopForTeardown(reason));", reset);
		// Round 12: the aircraft camera's feed goes with the raid too.
		AssertEx.Contains("TeardownStep(\"the aircraft camera\", () => FultonAircraftCamera.StopForTeardown(reason));", reset);
		AssertEx.Equal(8, reset.Split("TeardownStep(").Length - 1);
		string step = FultonWindAndWinchTests.Between(service, "private static void TeardownStep(string what, Action step)", "\n\t}\n");
		FultonWindAndWinchTests.AssertBefore(step, "try", "step();");
		AssertEx.Contains("catch (Exception ex)", step);
	}

	/// <summary>
	/// EFT's first-person field-of-view compensation squashes the ribcage, and the arms on it, along its
	/// forward axis for the frame (to 0.65 at a field of view of 75); the solver poses an unsquashed
	/// skeleton, so the arms are unsquashed as they take the pose, or the fists miss the handles by up to
	/// 9 cm (the round 10 review).
	/// </summary>
	[RegressionTest]
	private static void TheArmsAreUnsquashedAsTheyTakeThePose()
	{
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		string write = FultonWindAndWinchTests.Between(rig, "private void Write(float arms)", "private void Reapply()");
		AssertEx.Contains("Transform ribcage = _bones[(int)FultonBone.Ribcage];", write);
		AssertEx.Contains("_writtenRibcageScale = Vector3.Lerp(squashed, Vector3.one, Mathf.Clamp01(arms));", write, "as the arms take the pose");
		AssertEx.Contains("ribcage.localScale = _writtenRibcageScale;", write);
		string reapply = FultonWindAndWinchTests.Between(rig, "private void Reapply()", "/// <summary>");
		AssertEx.Contains("_bones[(int)FultonBone.Ribcage].localScale = _writtenRibcageScale;", reapply, "and again when EFT poses the body twice a frame");
		AssertEx.Contains("Write(arms);", rig);
		// Measured on EFT's skeleton as drawn (the pose lab's report and the stage log), not the solver's: the squash was invisible to those.
		FultonWindAndWinchTests.AssertBefore(rig, "Write(arms);", "MeasureGrips(arms);");
		string measure = FultonWindAndWinchTests.Between(rig, "private void MeasureGrips(float arms)", "internal static string Millimetres(");
		AssertEx.Contains("_bones[(int)FultonBone.LPalm].TransformPoint(ToU(FultonBodySolver.GripCentreInPalm(true)))", measure);
		AssertEx.Contains("MeasuredGripLeft = Vector3.Distance(fistLeft, _harness.GripLeft.position);", measure);
		// If EFT's camera anchor hangs on the ribcage (its camera has the view at the brace), the shift is measured and logged.
		AssertEx.Contains("bool measure = anchor != null && anchor.IsChildOf(ribcage);", write);
		AssertEx.Contains("LogCameraAnchor(cam);", rig);
		// The collarbones (and the arms) hang from the ribcage; the neck, and so the head and the eye, do not.
		AssertEx.Equal(FultonBone.Ribcage, FultonSkeleton.Parent(FultonBone.LCollarbone));
		AssertEx.Equal(FultonBone.Ribcage, FultonSkeleton.Parent(FultonBone.RCollarbone));
		AssertEx.Equal(FultonBone.Spine3, FultonSkeleton.Parent(FultonBone.Neck));

		// Taking the arms when the body takes over (the setting turned on after the brace): over the usual moment, not in one frame.
		string begin = FultonWindAndWinchTests.Between(rig, "public void Begin(FultonHarnessProp harness)", "/// <summary>");
		FultonWindAndWinchTests.AssertBefore(begin, "if (!_armsRunning)", "_armsRunning = _hasGrips;");
		AssertEx.Contains("_armsStart = Time.time;", begin);
	}

	/// <summary>
	/// Round 10 follow-up: every frame the rig reads EFT's ribcage turn and every bone's place, solves without the
	/// turn and with the places each bone will have, and writes every rotation and place with the ribcage left where
	/// EFT has it (the arithmetic is FultonBodyTests.ThePoseIsSolvedWithoutEftsRibcageTurnAndWrittenBackWithIt).
	/// </summary>
	[RegressionTest]
	private static void TheRigTakesOutEftsRibcageTurnAndPutsItBack()
	{
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		string apply = FultonWindAndWinchTests.Between(rig, "private void Apply()", "private void MeasureEye(");
		// Read after EFT's rotations are, taken out before the solve.
		FultonWindAndWinchTests.AssertBefore(apply, "_animated[i] = ToN(_bones[i].localRotation);", "ReadRibcageTurn();");
		FultonWindAndWinchTests.AssertBefore(apply, "ReadRibcageTurn();", "FultonSkeleton.TakeOutRibcageTurn(_animated, _ribcageTurn);");
		FultonWindAndWinchTests.AssertBefore(apply, "FultonSkeleton.TakeOutRibcageTurn(_animated, _ribcageTurn);", "FultonBodySolver.Solve(_input, _output);");
		// EFT's ribcage as EFT has it this frame, read before anything is written.
		AssertEx.Contains("_eftRibcage = _bones[(int)FultonBone.Ribcage].rotation;", apply);
		FultonWindAndWinchTests.AssertBefore(apply, "_eftRibcage = _bones[(int)FultonBone.Ribcage].rotation;", "Write(arms);");
		// EFT's places, every bone's, read before the solve and blended by each bone's weight into the places it is solved with.
		// The third review: the read must cover every bone and come before the places are worked out (and so before the write).
		const string readEvery = "for (int i = 1; i < FultonSkeleton.Count; i++)\n\t\t\t{\n\t\t\t\t_livePlaces[i] = ToN(_bones[i].localPosition);\n\t\t\t}";
		AssertEx.Contains(readEvery, apply, "every bone's place read");
		AssertEx.Equal(1, apply.Split("_livePlaces[i] = ToN(_bones[i].localPosition);").Length - 1);
		FultonWindAndWinchTests.AssertBefore(apply, readEvery, "FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, body, arms, body, _places);");
		FultonWindAndWinchTests.AssertBefore(apply, "FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, body, arms, body, _places);", "Write(arms);");
		AssertEx.Contains("FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, body, arms, body, _places);", apply);
		FultonWindAndWinchTests.AssertBefore(apply, "FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, body, arms, body, _places);", "_input.Places = _places;");
		FultonWindAndWinchTests.AssertBefore(apply, "_input.Places = _places;", "FultonBodySolver.Solve(_input, _output);");
		// EFT's eye and look are read before anything is written.
		FultonWindAndWinchTests.AssertBefore(apply, "MeasureEye(cam, head);", "ReadRibcageTurn();");
		string read = FultonWindAndWinchTests.Between(rig, "private void ReadRibcageTurn()", "/// <summary>Writes the solved pose");
		AssertEx.Contains("FultonSkeleton.RibcageTurn(", read);
		AssertEx.Contains("ToN(_bones[(int)FultonBone.LCollarbone].localPosition)", read, "from where the collarbones hang on the ribcage now");
		AssertEx.Contains("_ribcageTurn = float.IsFinite(misfit) ? turn : NQuaternion.Identity;", read, "no turn when it cannot be read");
		AssertEx.Contains("if (!_turnLogged)", read, "logged once a ride");
		AssertEx.Contains("else if (!(misfit <= TurnTolerance) && !_misfitLogged)", read, "and once if the collarbones stop fitting it");
		AssertEx.Contains("the shoulders are posed up to that far from where EFT has them", read, "which moves the shoulders, not the fists (the review)");
		// Written with the ribcage where EFT has it: every bone's rotation and place, in one loop over every bone.
		string write = FultonWindAndWinchTests.Between(rig, "private void Write(float arms)", "/// <summary>Each fist's centre");
		AssertEx.Contains("NQuaternion writeTurn = FultonSkeleton.WriteTurn(ToN(_eftRibcage), _output.WorldRotation[(int)FultonBone.Ribcage]);", write);
		const string everyBone = "for (int i = 1; i < FultonSkeleton.Count; i++)";
		string writeLoop = FultonWindAndWinchTests.Between(write, everyBone, "// EFT's field-of-view compensation squashed the ribcage");
		AssertEx.Contains("_written[i] = ToU(FultonSkeleton.WithRibcageTurn(bone, _output.Local[i], writeTurn));", writeLoop);
		AssertEx.Contains("_writtenPlaces[i] = ToU(FultonSkeleton.PlaceToWrite(bone, _output.Places[i], writeTurn));", writeLoop);
		AssertEx.Contains("_bones[i].localRotation = _written[i];", writeLoop);
		AssertEx.Contains("_bones[i].localPosition = _writtenPlaces[i];", writeLoop);
		AssertEx.Equal(1, write.Split(everyBone).Length - 1);
		string reapply = FultonWindAndWinchTests.Between(rig, "private void Reapply()", "/// <summary>");
		string reapplyLoop = FultonWindAndWinchTests.Between(reapply, everyBone, "_bones[(int)FultonBone.Ribcage].localScale = _writtenRibcageScale;");
		AssertEx.Contains("_bones[i].localRotation = _written[i];", reapplyLoop, "and again when EFT poses the body twice a frame");
		AssertEx.Contains("_bones[i].localPosition = _writtenPlaces[i];", reapplyLoop);
		// The check: EFT's turn taken out, the upper arms not checked, refused only for another skeleton's places, every bone off named.
		string create = FultonWindAndWinchTests.Between(rig, "public static FultonDangleRig Create(", "public void BeginArms(");
		AssertEx.Contains("private const float SkeletonTolerance = 0.10f;", rig, "EFT moves places by centimetres itself (3.5 cm seen on Spine3)");
		AssertEx.Contains("if (!(worst <= SkeletonTolerance))", create);
		AssertEx.Contains("string moved = Moved(places, turn, worst <= SkeletonTolerance ? NoteTolerance : SkeletonTolerance);", create, "every bone moved is named, in one go");
		string moved = FultonWindAndWinchTests.Between(rig, "private static string Moved(", "public void BeginArms(");
		AssertEx.Contains("if (FultonSkeleton.IsMovedByEft(bone) || distance <= over)", moved);
		AssertEx.Contains("FultonSkeleton.PlaceOff(FultonBone.LUpperarm, places[(int)FultonBone.LUpperarm], turn)", create, "how far EFT has the upper arms is logged");
		// The camera's distance from the posed eye after EFT's collision step, for the report.
		string view = FultonWindAndWinchTests.Between(rig, "private void View(Quaternion look, float body, float arms)", "private void PlaceCamera()");
		FultonWindAndWinchTests.AssertBefore(view, "_viewPosition = FultonRideCamera.Safe(from, rotation, eye);", "CameraFromEye = Vector3.Distance(_viewPosition, eye);");
		// The lab's report says what EFT's turn and shoulders were, where the eye is and how far the camera is from it.
		string lab = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPoseLab.cs");
		string report = FultonWindAndWinchTests.Between(lab, "private void Report()", "private static string DescribeRenders(");
		AssertEx.Contains("_rig.RibcageTurnDegrees", report);
		AssertEx.Contains("FultonDangleRig.Millimetres(_rig.RibcageTurnMisfit)", report);
		AssertEx.Contains("FultonDangleRig.Millimetres(_rig.UpperArmMovedLeft)", report);
		AssertEx.Contains("FultonDangleRig.Millimetres(_rig.CameraFromEye)", report);
		AssertEx.Contains("System.Numerics.Vector3 eye = FultonDangleRig.EyeOnHead;", report);
		AssertEx.Contains("internal static string Millimetres(float metres) => float.IsFinite(metres) ?", rig, "an unreadable misfit prints as unknown");
	}

	[RegressionTest]
	private static void ThePoseLabIsADevelopmentToolThatChargesNothingAndExcludesAPickup()
	{
		string lab = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPoseLab.cs");
		AssertEx.Contains("FultonSettings.DeveloperTriggerEnabled?.Value ?? false", lab, "only with the development trigger enabled");
		string begin = FultonWindAndWinchTests.Between(lab, "private void Begin()", "/// <summary>Takes the current pose");
		AssertEx.Contains("FultonAvailability.RestrictionReason", begin, "not on a Fika client");
		AssertEx.Contains("if (UavPhoneHotkeyController.IsAnyPhonePresentationActive || UavDeviceActivationController.IsActive)", begin,
			"not with the Uplink out: the carrier puts the weapon away, which must not cut into the phone's hand swap");
		FultonWindAndWinchTests.AssertBefore(begin, "UavDeviceActivationController.IsActive", "_carrier.TryAcquire(player, out string error)");
		AssertEx.Contains("if (FultonSequence.AnyInProgress)", begin, "never during a pickup");
		AssertEx.Contains("_carrier.TryAcquire(player, out string error)", begin);
		AssertEx.Contains("_harness?.Fit(player);", begin, "the harness over the gear, as at a pickup");
		AssertEx.False(lab.Contains("FireSupportPayment") || lab.Contains("TryExtract") || lab.Contains("StopSession"), "no money and no extraction");
		AssertEx.Contains("_rig?.Freeze(_harness, phase.Pose, phase.Tau);", lab, "one pose held still");
		AssertEx.False(lab.Contains("SetTime("), "no motion: the ride's clock never runs");
		string stop = FultonWindAndWinchTests.Between(lab, "private void Stop(string why, bool alive)", "/// <summary>\n\t/// Everything the review asked to see");
		AssertEx.Contains("_rig?.Stop($\"pose lab {why}\");", stop, "EFT's pose, rendering and camera back");
		AssertEx.Contains("_carrier.Release(restoreHands: living);", stop, "movement, stance and hands back");
		AssertEx.Contains("_harness?.Dispose();", stop);
		string update = FultonWindAndWinchTests.Between(lab, "private void Update()", "private void LateUpdate()");
		AssertEx.Contains("Stop(\"the player died\", alive: false);", update);
		AssertEx.Contains("Stop(\"development trigger turned off\", alive: true);", update);
		string report = FultonWindAndWinchTests.Between(lab, "private void Report()", "private static string DescribeRenders(");
		foreach (string item in new[] { "FultonRideCamera.Describe(camera)", "_rig.EftAnchorOnHead", "o.GripErrorLeft", "_rig.MeasuredGripLeft", "_rig.CameraAnchorChain", "_rig.RibcageTurnDegrees", "o.WristLeft",
			         "_harness.Describe(lens)", "DescribeRenders(body)", "NearLens(" })
		{
			AssertEx.Contains(item, report, "the report");
		}

		// The pose lab is a tool of the TSC Fulton add-on, started by the add-on's plugin.
		string plugin = Read("project/Tylevo.TacticalServicesControl.Fulton/FultonAddonPlugin.cs");
		AssertEx.Contains("gameObject.AddComponent<FultonPoseLab>();", plugin);
		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("PoseLabKey = config.Bind(DeveloperSection, \"Pose lab\",\n\t\t\tnew KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl),", settings);
		AssertEx.Contains("new KeyboardShortcut(KeyCode.F11, KeyCode.LeftControl)", settings);
		AssertEx.Contains("new KeyboardShortcut(KeyCode.F8, KeyCode.LeftControl)", settings);
		AssertEx.Contains("new KeyboardShortcut(KeyCode.F7, KeyCode.LeftControl)", settings);

		// A paid pickup never starts while the lab runs: refused before payment, refunded if it started during the payment.
		string service = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		string request = FultonWindAndWinchTests.Between(service, "public override async UniTaskVoid PlanRequest(", "private async UniTaskVoid OnSettled(");
		FultonWindAndWinchTests.AssertBefore(request, "if (FultonPoseLab.IsActive)", "await FireSupportPayment.TryPayForDeploymentAsync(");
		string afterPayment = FultonWindAndWinchTests.Between(request, "await FireSupportPayment.TryPayForDeploymentAsync(", "sequence.Launch();");
		FultonWindAndWinchTests.AssertBefore(afterPayment, "await RestoreFailedRequest(authorizationUse, consumedBaseRequest, \"PoseLabRunning\");",
			"controller.CanCallSupport(false);");
		// Nor can the phone take the hands the lab holds (the weapon put away by the carrier).
		// TSC's phone asks the add-on (FultonBridge), and the add-on says the pickup or the lab holds the hands.
		string phone = Read("project/SamSWAT.FireSupport/Unity/UavPhoneHotkeyController.cs");
		AssertEx.Contains("if (FultonBridge.TryGetUplinkLock(out string fultonLog, out string fultonMessage))", phone);
		AssertEx.Contains("TscDiagnostics.LogPhone(fultonLog);", phone);
		string api = Read("project/Tylevo.TacticalServicesControl.Fulton/FultonAddonApi.cs");
		FultonWindAndWinchTests.AssertBefore(api, "if (FultonSequence.BlocksUplink)", "if (FultonPoseLab.IsActive)");
		AssertEx.Contains("PoseLabLog = \"TSC Uplink ignored: Fulton pose lab running.\";", api);
		string trigger = FultonWindAndWinchTests.Between(service, "private static void Trigger(string how)", "/// <summary>Every refusal is logged");
		AssertEx.Contains("if (FultonPoseLab.IsActive)", trigger, "nor a development run");
		string kit = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonKitItem.cs");
		AssertEx.Contains("reason = FultonPoseLab.BusyMessage;", kit, "nor a kit from the inventory or the ground");
	}

	[RegressionTest]
	private static void TheRightHandCatchesTheCarabinerAtTheClipIn()
	{
		string clip = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonClipIn.cs");
		string weight = FultonWindAndWinchTests.Between(clip, "public static float HandWeightAt(float elapsed, bool inView)", "/// <summary>\n\t/// Advances the beat");
		AssertEx.Contains("Mathf.InverseLerp(ReachFrom, SnapAt, elapsed)", weight, "the hand rises to meet it before the click");
		AssertEx.Contains("float letGoFrom = inView ? Duration - LetGoSeconds : SnapAt;", weight, "and lets go as it seats");
		AssertEx.Contains("HandWeight = HandWeightAt(elapsed, inView);", clip);
		string finish = FultonWindAndWinchTests.Between(clip, "public void Finish()", "private void Snap(bool inView)");
		AssertEx.Contains("HandWeight = 0f;", finish, "cut short, the hand goes back to its handle");
	}
}
