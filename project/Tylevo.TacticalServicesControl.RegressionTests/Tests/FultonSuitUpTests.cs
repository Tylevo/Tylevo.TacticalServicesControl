using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.Json;

/// <summary>
/// Round 11: the suit-up at the kit ("an animation of our character putting that actual rig on"). While the
/// balloon climbs, the player takes the shipped harness out of the kit and puts it on: the harness opens and
/// closes on its hinges (FultonHarnessRig), the body follows the authored timeline (FultonDonning) on EFT's own
/// skeleton through the same solver as the ride (FultonBodySolver's standing pose), and the pickup runs it only
/// when it can be over before the brace (FultonSuitUpPolicy). These tests solve the suit-up the way the plugin
/// does (FultonDangleRig.ApplyDonning, plan-export --don) on the shipped harness, fitted over a plate carrier and
/// over a shirt, and check geometry: the hands on what they hold, the feet planted, the harness over the head and
/// not through it, worn exactly as on the line at the end. How it looks is judged in the previews and in game.
/// </summary>
internal static class FultonSuitUpTests
{
	private const string PayloadPath = "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/fulton_props.json";
	/// <summary>How far an elbow bends from straight, at most (a human arm's active range).</summary>
	private const float MaxElbow = 150f;
	private const float Deg = MathF.PI / 180f;
	/// <summary>The rigid parts (FultonHarnessProp.RigidParts): carried whole by the fit; the rest is the fabric they ride on.</summary>
	private static readonly string[] RigidParts = { "Ring", "GripLeft", "GripRight", "Clip" };
	/// <summary>The fit the previews measured over the player's own outfit with an LV119 plate carrier (round 11).</summary>
	private static readonly FultonHarnessFit PlateCarrier = new(1.33f, 1.61f, 1.0f, 1);

	/// <summary>One part of the shipped harness: each point as authored and as fitted, what it rides on, its triangles (harness frame).</summary>
	internal sealed class Part
	{
		public string Name = string.Empty;
		public Vector3[] Authored = Array.Empty<Vector3>();
		public Vector3[] Fitted = Array.Empty<Vector3>();
		public FultonHarnessSkin[] Skins = Array.Empty<FultonHarnessSkin>();
		public int[] Triangles = Array.Empty<int>();
	}

	/// <summary>The shipped harness fitted as the plugin fits it (FultonHarnessProp.Apply), and what the suit-up needs of it (FultonHarnessProp.DonParts).</summary>
	internal sealed class Shipped
	{
		public List<Part> Parts = new();
		public FultonDonHarness Don = new();
		public FultonHarnessFit Fit = FultonHarnessFit.None;
	}

	internal static Shipped Load(FultonHarnessFit fit)
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		JsonElement harness = payload.RootElement.GetProperty("assets").GetProperty("Harness");
		var raw = new List<(string Name, Vector3 Position, Quaternion Rotation, Vector3[] Points, int[] Triangles)>();
		foreach (JsonElement p in harness.GetProperty("parts").EnumerateArray())
		{
			Vector3 position = Vec(p.GetProperty("position"));
			Quaternion rotation = Rot(p.GetProperty("rotation"));
			JsonElement mesh = p.GetProperty("mesh");
			float[] xyz = mesh.GetProperty("positions").EnumerateArray().Select(e => e.GetSingle()).ToArray();
			Vector3[] points = Enumerable.Range(0, xyz.Length / 3)
				.Select(i => position + Vector3.Transform(new Vector3(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2]), rotation)).ToArray();
			raw.Add((p.GetProperty("name").GetString() ?? string.Empty, position, rotation, points, mesh.GetProperty("indices").EnumerateArray().Select(e => e.GetInt32()).ToArray()));
		}

		// The fabric the rigid parts are fastened to, as authored (FultonHarnessProp.Apply gathers it before reshaping).
		var fabric = new List<Vector3>();
		var fabricTriangles = new List<int>();
		foreach (var part in raw.Where(r => !RigidParts.Contains(r.Name)))
		{
			int offset = fabric.Count;
			fabric.AddRange(part.Points);
			fabricTriangles.AddRange(part.Triangles.Select(i => offset + i));
		}

		var shipped = new Shipped { Fit = fit };
		var motions = new Dictionary<string, (Vector3 On, Vector3 To, Quaternion Turn)>();
		foreach (var part in raw)
		{
			if (part.Name == "Clip")
			{
				// On the line at the kit until the clip-in.
				continue;
			}

			bool rigid = RigidParts.Contains(part.Name);
			(Vector3 On, Vector3 To, Quaternion Turn) motion = default;
			if (rigid)
			{
				fit.Rigid(fabric, fabricTriangles, part.Position, out Vector3 on, out Vector3 to, out Quaternion turn);
				motion = (on, to, turn);
				motions[part.Name] = motion;
			}

			shipped.Parts.Add(new Part
			{
				Name = part.Name,
				Authored = part.Points,
				Fitted = part.Points.Select(p => rigid ? FultonHarnessFit.Carry(p, motion.On, motion.To, motion.Turn) : fit.Apply(p)).ToArray(),
				Skins = part.Points.Select(p => FultonHarnessRig.Skin(part.Name, p)).ToArray(),
				Triangles = part.Triangles,
			});
		}

		JsonElement anchors = harness.GetProperty("anchors");
		FultonGrip Grip(string name)
		{
			Vector3 at = Vec(anchors.GetProperty(name).GetProperty("position"));
			Quaternion turn = Rot(anchors.GetProperty(name).GetProperty("rotation"));
			(Vector3 on, Vector3 to, Quaternion t) = motions[name];
			return new FultonGrip(FultonHarnessFit.Carry(at, on, to, t), Quaternion.Normalize(t * turn));
		}

		var ring = raw.Single(r => r.Name == "Ring");
		// Round 23: the carabiner's seat goes with the ring (FultonHarnessProp.Apply), upright as authored.
		var clip = raw.Single(r => r.Name == "Clip");
		shipped.Don = new FultonDonHarness
		{
			Fit = fit,
			GripLeft = Grip("GripLeft"),
			GripRight = Grip("GripRight"),
			Ring = FultonHarnessFit.Carry(ring.Position, motions["Ring"].On, motions["Ring"].To, motions["Ring"].Turn),
			ClipSeat = new FultonGrip(FultonHarnessFit.Carry(clip.Position, motions["Ring"].On, motions["Ring"].To, motions["Ring"].Turn), clip.Rotation),
		};
		return shipped;
	}

	/// <summary>One moment of the suit-up solved as the plugin solves it: the body, and the harness's frame where it is (suit-up frame).</summary>
	private sealed class Moment
	{
		public readonly FultonDonFrame Frame = new();
		public readonly FultonBodyInput Input = new();
		public readonly FultonBodyOutput Output = new();
		public Vector3 At;
		public Quaternion Turn = Quaternion.Identity;
	}

	/// <summary>
	/// FultonDangleRig.ApplyDonning on the bind pose, in the suit-up's own frame (the spot at the origin, facing
	/// +Z): the body without the arms to find Spine3 and place the harness, then twice with the hands on what they
	/// hold and the head turned to what it looks at, then once more. <paramref name="change"/> alters the timeline's
	/// moment before it is solved (the checks are shown to catch a wrong one).
	/// </summary>
	private static Moment Solve(Shipped h, float time, Moment? into = null, Action<FultonDonFrame>? change = null)
	{
		Moment m = into ?? new Moment();
		FultonDonContext context = FultonDonContext.Level;
		FultonDonning.Sample(time, context, m.Frame);
		change?.Invoke(m.Frame);
		FultonDonFrame f = m.Frame;
		FultonBodyInput input = m.Input;
		input.Standing = true;
		input.Body = Quaternion.Identity;
		input.PelvisTarget = f.Pelvis;
		input.PelvisTilt = f.PelvisTilt;
		input.Key = f.Key;
		input.FootLeft = f.FootLeft;
		input.FootRight = f.FootRight;
		input.KneePoleLeft = f.KneeLeft;
		input.KneePoleRight = f.KneeRight;
		input.TorsoWeight = f.Weight;
		input.LegWeight = f.Weight;
		input.Animated = null;
		input.FingerCurlLeft = f.CurlLeft;
		input.FingerCurlRight = f.CurlRight;
		input.ThumbWrapLeft = f.ThumbLeft;
		input.ThumbWrapRight = f.ThumbRight;
		input.ElbowPoleLeft = f.ElbowLeft;
		input.ElbowPoleRight = f.ElbowRight;
		input.ArmWeight = 0f;
		input.HoldLeft = default;
		input.HoldRight = default;
		input.HoldLeftWeight = 0f;
		input.HoldRightWeight = 0f;
		input.Look = Vector3.UnitZ;
		FultonBodySolver.Solve(input, m.Output);
		Vector3 eye = m.Output.Eye;
		Place(m);
		input.ArmWeight = f.Weight;
		input.HoldLeftWeight = 1f;
		input.HoldRightWeight = 1f;
		input.HoldLeft = Hand(m, true, h);
		input.HoldRight = Hand(m, false, h);
		Vector3 mouth = context.Kit + new Vector3(0f, FultonDonning.MouthHeight, 0f);
		for (int pass = 0; pass < 2; pass++)
		{
			input.Look = FultonDonning.LookDirection(f, h.Don, m.At, m.Turn, eye, Vector3.UnitZ, mouth);
			FultonBodySolver.Solve(input, m.Output);
			eye = m.Output.Eye;
			Place(m);
			input.HoldLeft = Hand(m, true, h);
			input.HoldRight = Hand(m, false, h);
		}

		FultonBodySolver.Solve(input, m.Output);
		Place(m);
		return m;

		void Place(Moment s)
		{
			FultonDonning.HeldPlacement(s.Frame, h.Fit, out Vector3 heldAt, out Quaternion heldTurn);
			Vector3 spine3 = s.Output.WorldPosition[(int)FultonBone.Spine3];
			Quaternion worn = Quaternion.Normalize(s.Output.WorldRotation[(int)FultonBone.Spine3] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3)));
			s.At = Vector3.Lerp(heldAt, spine3, s.Frame.Worn);
			s.Turn = Quaternion.Normalize(Quaternion.Slerp(heldTurn, worn, s.Frame.Worn));
		}
	}

	private static FultonGrip Hand(Moment m, bool left, Shipped h) =>
		FultonDonning.HandAt(m.Frame, left, h.Don, m.At, m.Turn, m.Output.WorldPosition[(int)(left ? FultonBone.LUpperarm : FultonBone.RUpperarm)]);

	/// <summary>Every point of the harness where the moment has it (suit-up frame).</summary>
	private static IEnumerable<(string Part, Vector3 Point)> Points(Shipped h, Moment m)
	{
		FultonHarnessBend bend = FultonHarnessRig.Bend(m.Frame.Pose, h.Fit);
		foreach (Part part in h.Parts)
		{
			for (int i = 0; i < part.Fitted.Length; i++)
			{
				yield return (part.Name, FultonDonning.PointOf(part.Skins[i], part.Fitted[i], bend, m.At, m.Turn, out _));
			}
		}
	}

	private static IEnumerable<float> Times(float step)
	{
		for (float t = 0f; t <= FultonDonning.Duration + 1e-4f; t += step)
		{
			yield return t;
		}
	}

	/// <summary>
	/// The hinges: buckled up, every point of every part is where the payload has it (the line's harness is the
	/// authored one); opened, the front piece, the back pad and every rigid part move whole, and the webbing that
	/// bends (the straps over the shoulders, the back belt at its corners) folds there by a bounded amount. The
	/// hinges the plugin sets once a frame for every point (FultonHarnessRig.Bend, shared) pose each point as the
	/// convenience path does: a check of the sharing and its reuse between poses, not of the bend's geometry, which
	/// TheSidesHingeAtTheBackCornersAndBuckleAtTheSides and TheOpenBeltIsOnePieceThroughItsFolds check on their own.
	/// </summary>
	[RegressionTest]
	private static void TheHarnessIsAsAuthoredWhenWornAndFoldsAtItsHingesWhenOpen()
	{
		foreach (FultonHarnessFit fit in new[] { FultonHarnessFit.None, PlateCarrier })
		{
			Shipped h = Load(fit);
			AssertEx.Equal("BackPad,BeltBack,BeltFront,Body,GripLeft,GripRight,Ring,StrapLeft,StrapRight", string.Join(",", h.Parts.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal)));
			foreach (Part part in h.Parts)
			{
				for (int i = 0; i < part.Fitted.Length; i++)
				{
					Vector3 p = FultonHarnessRig.Deform(part.Skins[i], part.Fitted[i], FultonHarnessPose.Worn, fit, out Quaternion turn);
					AssertEx.True(p == part.Fitted[i] && turn == Quaternion.Identity, $"{part.Name} point {i} stays where it is worn");
				}
			}

			var poses = new List<FultonHarnessPose>
			{
				FultonDonning.PackedPose,
				new(FultonDonning.FrontHanging, FultonDonning.BackFlicked, 1f, 1f),
				new(-20f, 80f, 0.5f, 1f),
				new(FultonDonning.FrontHanging, FultonDonning.BackHanging, 1f, 0f),
			};
			var frame = new FultonDonFrame();
			foreach (float t in Times(0.25f))
			{
				FultonDonning.Sample(t, FultonDonContext.Level, frame);
				poses.Add(frame.Pose);
			}

			float worstStretch = 0f;
			string worstAt = string.Empty;
			var worstOf = new Dictionary<string, float>();
			int bending = 0, pulled = 0;
			foreach (FultonHarnessPose pose in poses)
			{
				FultonHarnessBend bend = FultonHarnessRig.Bend(pose, fit);
				foreach (Part part in h.Parts)
				{
					Vector3[] posed = part.Fitted.Select((p, i) => FultonHarnessRig.Deform(part.Skins[i], p, bend, out _)).ToArray();
					for (int i = 0; i < posed.Length; i += 7)
					{
						// The hinges set once for every point (and reused from the last pose) pose it as the convenience path does.
						Vector3 alone = FultonHarnessRig.Deform(part.Skins[i], part.Fitted[i], pose, fit);
						AssertEx.True(Vector3.Distance(alone, posed[i]) < 1e-5f, $"{part.Name} point {i}: the same whichever way it is posed ({pose})");
					}
					bool whole = part.Name is not ("StrapLeft" or "StrapRight" or "BeltBack");
					for (int k = 0; k < part.Triangles.Length; k += 3)
					{
						for (int e = 0; e < 3; e++)
						{
							int a = part.Triangles[k + e];
							int b = part.Triangles[k + (e + 1) % 3];
							float rest = Vector3.Distance(part.Fitted[a], part.Fitted[b]);
							float now = Vector3.Distance(posed[a], posed[b]);
							if (whole)
							{
								AssertEx.True(MathF.Abs(now - rest) < 2e-5f, $"{part.Name} moves whole ({pose}): an edge {rest * 1000f:0.0} -> {now * 1000f:0.0} mm");
							}
							else if (rest > 0.002f)
							{
								bending++;
								if (now / rest > 1.3f)
								{
									pulled++;
								}

								float stretch = MathF.Abs(now / rest - 1f);
								worstOf[part.Name] = MathF.Max(worstOf.TryGetValue(part.Name, out float w) ? w : 0f, stretch);
								if (stretch > worstStretch)
								{
									worstStretch = stretch;
									worstAt = $"{part.Name} ({pose}) {rest * 1000f:0.0} -> {now * 1000f:0.0} mm";
								}
							}
						}
					}
				}
			}

			Console.WriteLine($"     suit-up hinges ({fit}): worst {worstStretch:P1} at {worstAt}; " +
			                  string.Join(", ", worstOf.Select(kv => $"{kv.Key} {kv.Value:P1}")) + $"; edges over 30 %: {pulled} of {bending}");
			// The straps bend over the shoulders; the back belt folds at its corners as a side swings open (its line keeps its
			// length, TheSidesHingeAtTheBackCornersAndBuckleAtTheSides; the padding is squeezed inside the fold and drawn out
			// a little outside it, the webbing's breadth twisting more gently than its line bends).
			AssertEx.True(worstOf["StrapLeft"] < 0.2f && worstOf["StrapRight"] < 0.2f, $"the straps bend over the shoulders ({fit}): {worstOf["StrapLeft"]:P1}");
			AssertEx.True(worstOf["BeltBack"] < 0.5f, $"the back belt folds at its corners ({fit}): worst {worstOf["BeltBack"]:P1} at {worstAt}");
			AssertEx.True(pulled < bending / 100, $"few edges drawn out by a third ({fit}): {pulled} of {bending}");
		}
	}

	/// <summary>
	/// The sides of the back piece swing open from the back pad's corners and wrap round to the side buckles on the
	/// front piece: the back and its corners do not move as they open, an open side hangs out and down beside the
	/// hip, and buckled the tongue on its end is in its buckle (the same point of the belt's line on both pieces).
	/// </summary>
	[RegressionTest]
	private static void TheSidesHingeAtTheBackCornersAndBuckleAtTheSides()
	{
		Shipped h = Load(PlateCarrier);
		Part back = h.Parts.Single(p => p.Name == "BeltBack");
		var open = new FultonHarnessPose(0f, 0f, 1f, 1f);
		int still = 0;
		for (int i = 0; i < back.Fitted.Length; i++)
		{
			float round = MathF.Abs(FultonHarnessRig.BeltDegrees(back.Authored[i]));
			Vector3 p = FultonHarnessRig.Deform(back.Skins[i], back.Fitted[i], open, h.Fit);
			if (round >= FultonHarnessRig.CornerDegrees)
			{
				AssertEx.True(Vector3.Distance(p, back.Fitted[i]) < 1e-5f, $"the back between the corners stays as the sides open ({round:0} degrees round)");
				still++;
			}
		}

		AssertEx.True(still > 20, $"the back belt has its middle between the corners ({still} points)");
		foreach (bool left in new[] { true, false })
		{
			Vector3 corner = h.Fit.Apply(FultonHarnessRig.Corner(left));
			Vector3 end = h.Fit.Apply(FultonHarnessRig.SideEnd(left));
			Vector3 hanging = FultonHarnessRig.Deform(FultonHarnessRig.SideEndSkin(left), end, open, h.Fit);
			Vector3 from = hanging - corner;
			string side = left ? "left" : "right";
			AssertEx.True(from.Y < -0.15f, $"the open {side} side hangs down from its corner ({from})");
			AssertEx.True((left ? -from.X : from.X) > 0.1f, $"... and out beside the hip ({from})");
			// The belt's line from the corner to the end keeps its length through the bend (webbing bends, it does not stretch).
			float rest = 0f, bent = 0f;
			FultonHarnessBend bend = FultonHarnessRig.Bend(open, h.Fit);
			Vector3 lastRest = h.Fit.Apply(FultonHarnessRig.Corner(left));
			Vector3 lastBent = lastRest;
			for (int k = 1; FultonHarnessRig.CornerDegrees - 0.5f * k >= FultonHarnessRig.SideBuckleDegrees; k++)
			{
				float round = FultonHarnessRig.CornerDegrees - 0.5f * k;
				float degrees = left ? -round : round;
				Vector3 line = h.Fit.Apply(FultonHarnessRig.BeltPoint(degrees));
				Vector3 posed = FultonHarnessRig.Deform(FultonHarnessRig.Skin("BeltBack", FultonHarnessRig.BeltPoint(degrees)), line, bend, out _);
				rest += Vector3.Distance(line, lastRest);
				bent += Vector3.Distance(posed, lastBent);
				lastRest = line;
				lastBent = posed;
			}

			AssertEx.Near(rest, bent, rest * 0.002f, $"the {side} side's belt is as long open ({bent * 1000f:0} mm) as buckled ({rest * 1000f:0} mm)");
			AssertEx.True(Vector3.Distance(lastBent, hanging) < 0.002f, $"... and ends where its tongue is ({Vector3.Distance(lastBent, hanging) * 1000f:0.0} mm)");
			// Buckled: the back piece's tongue and the front piece's buckle are the same point of the belt.
			Vector3 tongue = FultonHarnessRig.Deform(FultonHarnessRig.SideEndSkin(left), end, FultonHarnessPose.Worn, h.Fit);
			Vector3 buckle = FultonHarnessRig.Deform(FultonHarnessSkin.FrontPiece, end, FultonHarnessPose.Worn, h.Fit);
			AssertEx.True(Vector3.Distance(tongue, buckle) < 1e-6f, $"the {side} tongue is in its buckle when worn");
			float buckleAt = FultonHarnessRig.BeltDegrees(FultonHarnessRig.SideEnd(left));
			AssertEx.Near(left ? -FultonHarnessRig.SideBuckleDegrees : FultonHarnessRig.SideBuckleDegrees, buckleAt, 0.05f, $"the {side} buckle is {FultonHarnessRig.SideBuckleDegrees:0} degrees round");
		}

		// The front piece's buckles are on the belt round the chest, inside the arms' reach: the shipped belt has
		// its two pieces meeting there (BeltFront spans the front between them).
		Part front = h.Parts.Single(p => p.Name == "BeltFront");
		float widest = front.Authored.Max(p => MathF.Abs(FultonHarnessRig.BeltDegrees(p)));
		AssertEx.True(widest < FultonHarnessRig.SideBuckleDegrees + 12f, $"the front belt ends at the side buckles ({widest:0} degrees round)");
		float nearest = back.Authored.Min(p => MathF.Abs(FultonHarnessRig.BeltDegrees(p)));
		AssertEx.True(nearest > FultonHarnessRig.SideBuckleDegrees - 12f, $"the back belt's sides reach round to them ({nearest:0} degrees round)");
	}

	/// <summary>
	/// The open belt is one piece through its folds: stepped along a twentieth of a degree at a time, from the back
	/// past the corner to the side's buckle, along its line, its top and bottom edges and its faces, no posed step
	/// opens a gap or jumps (each at most three times its length as buckled, plus a tenth of a millimetre), in open
	/// poses of the suit-up and others, over a shirt and over a plate carrier. This looks only at the posed points,
	/// not at how the hinges are worked out: a bend zone's or twist window's edge, or an integration step that did
	/// not join up, would show as a jump here.
	/// </summary>
	[RegressionTest]
	private static void TheOpenBeltIsOnePieceThroughItsFolds()
	{
		var poses = new[]
		{
			new FultonHarnessPose(0f, 0f, 1f, 1f),
			new FultonHarnessPose(0f, 0f, 0.4f, 0.7f),
			new FultonHarnessPose(FultonDonning.FrontHanging, FultonDonning.BackHanging, 1f, 1f),
			new FultonHarnessPose(30f, 100f, 0.15f, 0.95f),
			FultonDonning.PackedPose,
		};
		foreach (FultonHarnessFit fit in new[] { FultonHarnessFit.None, PlateCarrier })
		{
			float worst = 0f;
			string worstAt = string.Empty;
			int steps = 0;
			foreach (FultonHarnessPose pose in poses)
			{
				FultonHarnessBend bend = FultonHarnessRig.Bend(pose, fit);
				foreach (bool left in new[] { true, false })
				{
					foreach ((float up, float outward) in new[] { (0f, 0f), (0.02f, 0f), (-0.02f, 0f), (0f, 0.006f), (0f, -0.006f), (0.02f, 0.006f) })
					{
						Vector3 lastRest = default, lastPosed = default;
						bool first = true;
						for (float round = 179.9f; round >= FultonHarnessRig.SideBuckleDegrees; round -= 0.05f)
						{
							Vector3 line = FultonHarnessRig.BeltPoint(left ? -round : round);
							Vector3 radial = Vector3.Normalize(new Vector3(line.X, 0f, line.Z - FultonHarnessFit.BeltCentre));
							Vector3 authored = line + new Vector3(0f, up, 0f) + radial * outward;
							Vector3 rest = fit.Apply(authored);
							Vector3 posed = FultonHarnessRig.Deform(FultonHarnessRig.Skin("BeltBack", authored), rest, bend, out _);
							AssertEx.True(float.IsFinite(posed.X + posed.Y + posed.Z), $"defined at {round:0.00} degrees ({pose})");
							if (!first)
							{
								float was = Vector3.Distance(rest, lastRest);
								float now = Vector3.Distance(posed, lastPosed);
								float ratio = now / MathF.Max(was, 1e-6f);
								if (ratio > worst)
								{
									worst = ratio;
									worstAt = $"{(left ? "left" : "right")} at {round:0.00} degrees, {up * 1000f:+0;-0;0}/{outward * 1000f:+0;-0;0} mm off the line ({pose}): " +
									          $"{was * 1000f:0.000} -> {now * 1000f:0.000} mm";
								}

								AssertEx.True(now <= 3f * was + 1e-4f, $"no gap or jump in the open belt ({fit}): {worstAt}");
								steps++;
							}

							first = false;
							lastRest = rest;
							lastPosed = posed;
						}
					}
				}
			}

			Console.WriteLine($"     open belt ({fit}): {steps} steps, the most a step is drawn out x{worst:0.00} ({worstAt})");
		}
	}

	/// <summary>
	/// The timeline: it starts and ends on EFT's own pose (no weight, no look), with the harness packed as the kit
	/// packs it at the start and worn exactly as on the line at the end, and nothing in it jumps between frames.
	/// </summary>
	[RegressionTest]
	private static void TheTimelineStartsAndEndsOnEftsPoseAndNothingJumps()
	{
		var frame = new FultonDonFrame();
		FultonDonning.Sample(0f, FultonDonContext.Level, frame);
		AssertEx.Equal(0f, frame.Weight, "nothing posed at the start");
		AssertEx.Equal(0f, frame.LookWeight, "the look is the player's at the start");
		AssertEx.True(frame.Packed, "the harness is in the kit at the start");
		FultonHarnessPose packed = FultonDonning.PackedPose;
		AssertEx.True(frame.Pose.Front == packed.Front && frame.Pose.Back == packed.Back && frame.Pose.SideLeft == packed.SideLeft &&
		              frame.Pose.SideRight == packed.SideRight, $"packed as the kit packs it ({frame.Pose})");
		FultonDonning.Sample(FultonDonning.Duration, FultonDonContext.Level, frame);
		AssertEx.Equal(0f, frame.Weight, "EFT has the body back at the end");
		AssertEx.Equal(0f, frame.LookWeight, "and the look");
		AssertEx.Equal(1f, frame.Worn, "the harness is on the body");
		AssertEx.True(frame.Pose.Front == 0f && frame.Pose.Back == 0f && frame.Pose.SideLeft == 0f && frame.Pose.SideRight == 0f,
			$"buckled up exactly as worn on the line ({frame.Pose})");
		FultonDonning.Sample(FultonDonning.Duration * 0.5f, FultonDonContext.Level, frame);
		AssertEx.Equal(1f, frame.Weight, "the whole body is posed in the middle");

		var previous = new FultonDonFrame();
		FultonDonning.Sample(0f, FultonDonContext.Level, previous);
		const float step = 1f / 240f;
		float worn = 0f;
		foreach (float t in Times(step).Skip(1))
		{
			FultonDonning.Sample(t, FultonDonContext.Level, frame);
			AssertEx.True(Vector3.Distance(frame.Pelvis, previous.Pelvis) < 0.008f, $"the pelvis does not jump at {t:0.000}s");
			AssertEx.True(MathF.Abs(frame.PelvisTilt - previous.PelvisTilt) < 0.8f, $"nor its tilt at {t:0.000}s");
			AssertEx.True(Vector3.Distance(frame.ShoulderLine, previous.ShoulderLine) < 0.02f, $"the harness in the hands does not jump at {t:0.000}s");
			AssertEx.True(MathF.Abs(frame.Pose.Front - previous.Pose.Front) < 1.5f && MathF.Abs(frame.Pose.Back - previous.Pose.Back) < 3.5f,
				$"the harness opens and closes smoothly at {t:0.000}s ({previous.Pose} -> {frame.Pose})");
			AssertEx.True(MathF.Abs(frame.Pose.SideLeft - previous.Pose.SideLeft) < 0.03f && MathF.Abs(frame.Pose.SideRight - previous.Pose.SideRight) < 0.03f,
				$"the sides swing smoothly at {t:0.000}s");
			AssertEx.True(frame.Worn >= worn - 1e-6f, $"once on its way onto the body it does not come off again ({t:0.000}s)");
			AssertEx.True(MathF.Abs(frame.Weight - previous.Weight) < 0.02f && MathF.Abs(frame.LookWeight - previous.LookWeight) < 0.02f,
				$"the pose and the look come and go smoothly ({t:0.000}s)");
			worn = frame.Worn;
			FultonDonning.Sample(t, FultonDonContext.Level, previous);
		}

		// The feet stay planted where the player stands.
		FultonDonning.Sample(3f, FultonDonContext.Level, frame);
		Vector3 left = frame.FootLeft;
		foreach (float t in Times(0.1f))
		{
			FultonDonning.Sample(t, FultonDonContext.Level, frame);
			AssertEx.True(frame.FootLeft == left && frame.FootRight == new Vector3(-left.X, left.Y, left.Z), "the feet do not move");
		}
	}

	/// <summary>
	/// The harness the kit packs is exactly where the suit-up takes it from (the spot off the lid's side, facing the
	/// bag), its straps' tops out of the bag's mouth over the bag, and it does not move until the hands take it.
	/// </summary>
	[RegressionTest]
	private static void ThePackedHarnessIsInTheBagWhereTheHandsTakeIt()
	{
		foreach (FultonHarnessFit fit in new[] { FultonHarnessFit.None, PlateCarrier })
		{
			FultonDonning.PackedPlacement(fit, out Vector3 inKit, out Quaternion turnInKit);
			// The kit's frame to the suit-up's: the spot at SpotInKit, turned FacingInKit.
			Quaternion back = Quaternion.Conjugate(FultonDonning.FacingInKit);
			Vector3 at = Vector3.Transform(inKit - FultonDonning.SpotInKit, back);
			Quaternion turn = Quaternion.Normalize(back * turnInKit);
			var context = new FultonDonContext(Vector3.Transform(-FultonDonning.SpotInKit, back));
			AssertEx.True(Vector3.Distance(context.Kit, FultonDonContext.Level.Kit) < 1e-5f, $"the kit is straight ahead of the spot ({context.Kit})");
			var frame = new FultonDonFrame();
			foreach (float t in new[] { 0f, 0.5f, FultonDonning.GrabAt })
			{
				FultonDonning.Sample(t, context, frame);
				FultonDonning.HeldPlacement(frame, fit, out Vector3 held, out Quaternion heldTurn);
				AssertEx.True(Vector3.Distance(held, at) < 1e-5f && MathF.Abs(Quaternion.Dot(heldTurn, turn)) > 0.999999f,
					$"packed where the suit-up has it at {t:0.00}s ({fit}): {held} vs {at}");
			}

			Shipped h = Load(fit);
			foreach (bool left in new[] { true, false })
			{
				Vector3 top = FultonDonning.PointOf(FultonHarnessSkin.FrontPiece, fit.Apply(FultonHarnessRig.StrapTop(left)), FultonDonning.PackedPose, fit, inKit,
					turnInKit, out _, FultonDonning.PackedSquash);
				AssertEx.True(top.Y > FultonDonning.MouthHeight + 0.1f && top.Y < FultonDonning.MouthHeight + 0.3f,
					$"the {(left ? "left" : "right")} strap's top stands out of the mouth ({top.Y:0.000} m up)");
				AssertEx.True(MathF.Abs(top.X) < 0.05f && MathF.Abs(top.Z) < 0.3f, $"over the bag ({top})");
			}

			var points = new List<Vector3>();
			var outside = new Dictionary<string, int>();
			var m = new Moment();
			FultonDonning.Sample(0f, FultonDonContext.Level, m.Frame);
			foreach (Part part in h.Parts)
			{
				for (int i = 0; i < part.Fitted.Length; i++)
				{
					// Round 20: folded up in the canister (it is wider than the can as made).
					Vector3 p = FultonDonning.PointOf(part.Skins[i], part.Fitted[i], FultonDonning.PackedPose, fit, inKit, turnInKit, out _, FultonDonning.PackedSquash);
					points.Add(p);
					if (p.Y < FultonDonning.MouthHeight && MathF.Sqrt(p.X * p.X + p.Z * p.Z) > 0.2f - 0.0095f)
					{
						outside[part.Name] = outside.GetValueOrDefault(part.Name) + 1;
					}
				}
			}

			if (outside.Count > 0)
			{
				Console.WriteLine($"     packed harness ({fit}) through the can's wall: {string.Join(", ", outside.Select(kv => $"{kv.Key} {kv.Value}"))}");
			}

			// Round 20's canister (build_fulton_assets.py KIT_R 0.21, KIT_RIM 0.62, KIT_FLOOR 0.06; its liner 9.5 mm inside the wall).
			const float inside = 0.21f - 0.0095f;
			float rim = FultonDonning.MouthHeight;
			float low = points.Min(p => p.Y);
			int walls = points.Count(p => p.Y < rim && MathF.Sqrt(p.X * p.X + p.Z * p.Z) > inside - 0.005f);
			float widest = points.Where(p => p.Y < rim).Max(p => MathF.Sqrt(p.X * p.X + p.Z * p.Z));
			Console.WriteLine($"     packed harness ({fit}) extents: x {points.Min(p => p.X):0.000}..{points.Max(p => p.X):0.000}, y {points.Min(p => p.Y):0.000}..{points.Max(p => p.Y):0.000}, z {points.Min(p => p.Z):0.000}..{points.Max(p => p.Z):0.000}");
			Console.WriteLine($"     packed harness ({fit}): lowest {low:0.000} m, widest {widest:0.000} m from the axis inside the can, {walls} points through its wall");
			AssertEx.True(low > 0.07f, $"nothing of the packed harness under the can's floor ({fit}: {low:0.000} m)");
			AssertEx.Equal(0, walls, $"nor through its wall ({fit})");
		}
	}

	/// <summary>
	/// Round 20: the harness packed folded up in the canister comes up out of its mouth and unfolds once it is clear: from the
	/// launch to well after it is out, over a shirt and over a plate carrier, no point of it is below the rim outside the
	/// can's liner (through its wall).
	/// </summary>
	[RegressionTest]
	private static void TheHarnessComesOutOfTheCanisterWithoutPassingThroughIt()
	{
		const float inside = 0.21f - 0.0095f;
		Vector3 axis = FultonDonContext.Level.Kit;
		foreach (FultonHarnessFit fit in new[] { FultonHarnessFit.None, PlateCarrier })
		{
			Shipped h = Load(fit);
			var m = new Moment();
			int through = 0;
			float worst = 0f;
			string at = string.Empty;
			for (float t = 0f; t <= FultonDonning.OutAt + 0.8f; t += 1f / 60f)
			{
				Solve(h, t, m);
				foreach (Part part in h.Parts)
				{
					for (int i = 0; i < part.Fitted.Length; i += 2)
					{
						Vector3 p = FultonDonning.PointOf(part.Skins[i], part.Fitted[i], m.Frame.Pose, fit, m.At, m.Turn, out _, m.Frame.Squash);
						if (p.Y >= FultonDonning.MouthHeight)
						{
							continue;
						}

						float r = MathF.Sqrt((p.X - axis.X) * (p.X - axis.X) + (p.Z - axis.Z) * (p.Z - axis.Z));
						if (r > inside)
						{
							through++;
							if (r - inside > worst)
							{
								worst = r - inside;
								at = $"{part.Name} at {t:0.00}s ({p.Y:0.000} m up, squash {m.Frame.Squash:0.00})";
							}
						}
					}
				}
			}

			Console.WriteLine($"     out of the canister ({fit}): {through} points through its wall{(through > 0 ? $", the worst {worst * 1000f:0} mm: {at}" : string.Empty)}");
			AssertEx.Equal(0, through, $"the harness comes out of the canister, not through it ({fit})");
		}
	}

	/// <summary>
	/// The suit-up solved frame by frame as the plugin solves it, over a plate carrier and over a shirt: nothing
	/// undefined, the hands on what they hold (the straps' tops, the handles, the belt's ends, the D-ring) whenever
	/// the whole body is posed, the feet planted, the elbows and wrists within their range, and the harness never
	/// jumping (not even as it comes onto Spine3).
	/// </summary>
	[RegressionTest]
	private static void TheHandsHoldWhatTheyHoldAndTheFeetStayPlanted()
	{
		foreach (FultonHarnessFit fit in new[] { PlateCarrier, FultonHarnessFit.None })
		{
			Shipped h = Load(fit);
			var m = new Moment();
			Vector3? lastAt = null;
			float worstGrip = 0f, worstFoot = 0f, worstElbow = 0f, worstWrist = 0f, worstJump = 0f;
			string gripAt = string.Empty, jumpAt = string.Empty, elbowAt = string.Empty;
			foreach (float t in Times(1f / 60f))
			{
				Solve(h, t, m);
				FultonBodyOutput o = m.Output;
				foreach (Vector3 p in o.WorldPosition)
				{
					AssertEx.True(float.IsFinite(p.X + p.Y + p.Z), $"every bone is somewhere at {t:0.00}s");
				}

				if (m.Frame.Weight >= 0.999f && t >= FultonDonning.GrabAt)
				{
					// From the grab on (before it the hands reach down for the straps' tops as the body crouches to them).
					float grip = MathF.Max(o.GripErrorLeft, o.GripErrorRight);
					if (grip > worstGrip)
					{
						worstGrip = grip;
						gripAt = $"{t:0.00}s ({m.Frame.HoldLeft}>{m.Frame.NextLeft} {m.Frame.MoveLeft:0.00} / {m.Frame.HoldRight}>{m.Frame.NextRight} {m.Frame.MoveRight:0.00}, " +
						         $"{o.GripErrorLeft * 1000f:0}/{o.GripErrorRight * 1000f:0} mm)";
					}

					worstFoot = MathF.Max(worstFoot, MathF.Max(Vector3.Distance(o.WorldPosition[(int)FultonBone.LFoot], m.Frame.FootLeft),
						Vector3.Distance(o.WorldPosition[(int)FultonBone.RFoot], m.Frame.FootRight)));
					float elbow = MathF.Max(o.ElbowLeft, o.ElbowRight);
					if (elbow > worstElbow)
					{
						worstElbow = elbow;
						elbowAt = $"{t:0.00}s ({m.Frame.HoldLeft}>{m.Frame.NextLeft} {m.Frame.MoveLeft:0.00})";
					}

					worstWrist = MathF.Max(worstWrist, MathF.Max(o.WristLeft, o.WristRight));
				}

				if (lastAt.HasValue)
				{
					float jump = Vector3.Distance(m.At, lastAt.Value);
					if (jump > worstJump)
					{
						worstJump = jump;
						jumpAt = $"{t:0.00}s";
					}
				}

				lastAt = m.At;
			}

			Console.WriteLine($"     suit-up solved ({fit}): grips within {worstGrip * 1000f:0} mm (worst {gripAt}), feet {worstFoot * 1000f:0.0} mm, " +
			                  $"elbows <= {worstElbow:0}, wrists <= {worstWrist:0} degrees, the harness moves <= {worstJump * 1000f:0} mm a frame (at {jumpAt})");
			AssertEx.True(worstGrip < 0.03f, $"the hands are on what they hold ({fit}): worst {worstGrip * 1000f:0} mm at {gripAt}");
			AssertEx.True(worstFoot < 0.005f, $"the feet stay planted ({fit}): {worstFoot * 1000f:0.0} mm");
			AssertEx.True(worstWrist <= FultonBodySolver.WristLimit + 1f, $"the wrists within their range ({worstWrist:0} degrees)");
			// An arm bends at the elbow to about 150 degrees from straight: coming off the straps' tops onto the handles
			// the hands swing out in front of the shoulders (FultonDonning.ReachForward), not past them.
			AssertEx.True(worstElbow <= MaxElbow, $"the elbows within what an arm does ({fit}): {worstElbow:0} degrees at {elbowAt}");
			AssertEx.True(worstJump < 0.06f, $"the harness never jumps ({fit}): {worstJump * 1000f:0} mm in a frame at {jumpAt}");
		}
	}

	/// <summary>The smallest distance from any point of the harness to the head (a sphere round the skull) while the harness goes on.</summary>
	private static float HeadClearance(Shipped h, Action<FultonDonFrame>? change, out string at)
	{
		var m = new Moment();
		float best = float.MaxValue;
		at = string.Empty;
		foreach (float t in Times(1f / 60f))
		{
			if (t < FultonDonning.OutAt || t > FultonDonning.OnShouldersAt)
			{
				continue;
			}

			Solve(h, t, m, change);
			Quaternion headTurn = m.Output.WorldRotation[(int)FultonBone.Head] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Head));
			// The skull's middle: above the head bone, toward the eyes (bind pose: the eyes 4.5 cm up and 10.5 cm forward of it).
			Vector3 skull = m.Output.WorldPosition[(int)FultonBone.Head] + Vector3.Transform(new Vector3(0f, 0.07f, 0.035f), headTurn);
			foreach ((string part, Vector3 p) in Points(h, m))
			{
				float d = Vector3.Distance(p, skull);
				if (d < best)
				{
					best = d;
					at = $"{part} at {t:0.00}s";
				}
			}
		}

		return best;
	}

	/// <summary>
	/// The harness goes up over the head and down onto the shoulders without passing through the head (the back
	/// piece flicked up over the hands, the shoulder line carried over the top and back), and the check sees it:
	/// with the flick left out, the back piece comes through the face.
	/// </summary>
	[RegressionTest]
	private static void TheHarnessGoesOverTheHeadNotThroughIt()
	{
		foreach (FultonHarnessFit fit in new[] { PlateCarrier, FultonHarnessFit.None })
		{
			Shipped h = Load(fit);
			float clear = HeadClearance(h, null, out string at);
			Console.WriteLine($"     over the head ({fit}): the harness comes within {clear * 1000f:0} mm of the skull's middle ({at})");
			AssertEx.True(clear > 0.11f, $"the harness passes over the head, not through it ({fit}): {clear * 1000f:0} mm from the skull's middle at {at}");
		}

		// A wrong timeline is caught: the back piece left hanging forward instead of flicked up over the hands.
		Shipped plate = Load(PlateCarrier);
		float wrong = HeadClearance(plate, f => f.Pose = new FultonHarnessPose(f.Pose.Front, MathF.Min(f.Pose.Back, FultonDonning.BackHanging), f.Pose.SideLeft, f.Pose.SideRight),
			out string wrongAt);
		Console.WriteLine($"     over the head without the flick: {wrong * 1000f:0} mm ({wrongAt})");
		AssertEx.True(wrong < 0.11f, $"the check sees a harness brought down through the head ({wrong * 1000f:0} mm at {wrongAt})");
	}

	/// <summary>The head looks at what the hands do: into the kit, at the buckles, the handles and the D-ring, and ahead at the end.</summary>
	[RegressionTest]
	private static void TheHeadLooksAtWhatTheHandsDo()
	{
		Shipped h = Load(PlateCarrier);
		var m = new Moment();
		Vector3 mouth = FultonDonContext.Level.Kit + new Vector3(0f, FultonDonning.MouthHeight, 0f);
		foreach ((float t, FultonDonLook look, float pitchBelow) in new[]
		         {
			         (0.9f, FultonDonLook.Kit, -35f),
			         (5.5f, FultonDonLook.Buckles, -25f),
			         (6.3f, FultonDonLook.Grips, -25f),
			         (6.8f, FultonDonLook.Ring, -20f),
		         })
		{
			Solve(h, t, m);
			AssertEx.Equal(look, m.Frame.Look, $"looking at {look} at {t:0.00}s");
			Vector3 view = Vector3.Normalize(m.Output.Look);
			Vector3 wanted = FultonDonning.LookDirection(m.Frame, h.Don, m.At, m.Turn, m.Output.Eye, Vector3.UnitZ, mouth);
			float off = MathF.Acos(Math.Clamp(Vector3.Dot(view, wanted), -1f, 1f)) / Deg;
			float pitch = MathF.Asin(Math.Clamp(view.Y, -1f, 1f)) / Deg;
			Console.WriteLine($"     looking at {look} at {t:0.00}s: {pitch:0} degrees, {off:0.0} off what it looks at{(m.Output.LookLimited ? " (as far as the neck goes)" : string.Empty)}, head {m.Output.HeadPitch:0}, eyes {m.Output.EyePitch:0}");
			AssertEx.True(pitch < pitchBelow, $"down at the {look} at {t:0.00}s ({pitch:0} degrees)");
			// Within what two passes of the solve leave (the plugin's and the preview's): the eye moves as the head turns, most
			// when it looks down at the D-ring a hand's breadth under the chin.
			AssertEx.True(off < 10f, $"at the {look} itself at {t:0.00}s ({off:0.0} degrees off)");
		}

		Solve(h, FultonDonning.Duration - 0.3f, m);
		Vector3 end = Vector3.Normalize(m.Output.Look);
		AssertEx.True(end.Z > 0.95f, $"ahead at the end, so the player's own look takes over where it is ({end})");
	}

	/// <summary>The suit-up is heard where it happens: two clicks as the side buckles shut, two pulls of the cinch, the harness rustling out of the bag and onto the shoulders; each once, whatever the frame rate.</summary>
	[RegressionTest]
	private static void TheBucklesClickAsTheSidesShut()
	{
		var times = FultonDonning.Sounds.Select(s => s.At).ToArray();
		AssertEx.True(times.Zip(times.Skip(1), (a, b) => a < b).All(x => x), "in time order");
		AssertEx.True(times[0] > 0f && times[^1] < FultonDonning.Duration, "inside the suit-up");
		var frame = new FultonDonFrame();
		foreach ((float at, FultonDonSound sound) in FultonDonning.Sounds.Where(s => s.Sound == FultonDonSound.Buckle))
		{
			bool left = MathF.Abs(at - FultonDonning.ClickLeftAt) < 1e-4f;
			AssertEx.True(left || MathF.Abs(at - FultonDonning.ClickRightAt) < 1e-4f, "a click is when a buckle shuts");
			FultonDonning.Sample(at, FultonDonContext.Level, frame);
			AssertEx.Equal(0f, left ? frame.Pose.SideLeft : frame.Pose.SideRight, "the side is buckled at its click");
			FultonDonning.Sample(at - 0.1f, FultonDonContext.Level, frame);
			AssertEx.True((left ? frame.Pose.SideLeft : frame.Pose.SideRight) > 0.05f, "and still coming round a moment before");
		}

		AssertEx.Equal(2, FultonDonning.Sounds.Count(s => s.Sound == FultonDonSound.Buckle), "two buckles");
		AssertEx.Equal(2, FultonDonning.Sounds.Count(s => s.Sound == FultonDonSound.Cinch), "two pulls of the cinch");
		// As the driver plays them (FultonSuitUp: every frame, as many as are due), at any frame rate.
		foreach (float fps in new[] { 24f, 60f, 144f, 300f, 7f })
		{
			var heard = new List<(float When, FultonDonSound Sound)>();
			int next = 0;
			for (float t = 0f; t <= FultonDonning.Duration + 1f / fps; t += 1f / fps)
			{
				while (FultonDonning.NextSound(t, ref next, out FultonDonSound sound))
				{
					heard.Add((t, sound));
				}
			}

			AssertEx.SequenceEqual(FultonDonning.Sounds.Select(s => s.Sound), heard.Select(h => h.Sound), $"each once, in order, at {fps:0} fps");
			for (int i = 0; i < heard.Count; i++)
			{
				float due = FultonDonning.Sounds[i].At;
				AssertEx.True(heard[i].When >= due - 1e-5f && heard[i].When < due + 1f / fps + 1e-4f,
					$"heard in the frame it is due at {fps:0} fps ({heard[i].When:0.000}s for {due:0.000}s)");
			}
		}

		int none = 0;
		AssertEx.False(FultonDonning.NextSound(FultonDonning.Sounds[0].At - 1e-3f, ref none, out _), "nothing before its time");
		int past = FultonDonning.Sounds.Length;
		AssertEx.False(FultonDonning.NextSound(FultonDonning.Duration, ref past, out _), "and nothing after the last");

		foreach ((string name, Func<float[]> make, float seconds, float peak) in new (string, Func<float[]>, float, float)[]
		         {
			         ("buckle", FultonAudioMath.BuckleSamples, FultonAudioMath.BuckleSeconds, FultonAudioMath.BucklePeak),
			         ("cinch", FultonAudioMath.CinchSamples, FultonAudioMath.CinchSeconds, FultonAudioMath.CinchPeak),
			         ("rustle", FultonAudioMath.RustleSamples, FultonAudioMath.RustleSeconds, FultonAudioMath.RustlePeak),
		         })
		{
			float[] a = make();
			float[] b = make();
			AssertEx.Equal((int)(seconds * FultonAudioMath.SampleRate), a.Length, $"the {name} is {seconds:0.00} s long");
			AssertEx.True(a.All(float.IsFinite), $"the {name} is defined everywhere");
			AssertEx.Near(peak, a.Max(MathF.Abs), 1e-4f, $"the {name} is normalised");
			AssertEx.True(a.SequenceEqual(b), $"the {name} is the same every time");
		}

		// The buckle's two prongs: a click, and the second a few milliseconds later.
		float[] buckle = FultonAudioMath.BuckleSamples();
		float Energy(float from, float to) =>
			Enumerable.Range((int)(from * FultonAudioMath.SampleRate), (int)((to - from) * FultonAudioMath.SampleRate)).Sum(i => buckle[i] * buckle[i]);
		float first = Energy(0f, 0.002f);
		float second = Energy(FultonAudioMath.BuckleSecondProngSeconds, FultonAudioMath.BuckleSecondProngSeconds + 0.002f);
		float tail = Energy(0.08f, 0.1f);
		AssertEx.True(first > 20f * tail && second > 20f * tail, $"two sharp clicks over a short ring ({first:0.000}, {second:0.000}, tail {tail:0.0000})");
	}

	/// <summary>
	/// When the pickup runs the suit-up: once the canister has fired the balloon out of its mouth (round 20), only if it is
	/// over with time to spare before the brace, the lead set by the way round the kit, with the player at the kit, free,
	/// and room at the spot inside the brace's reach; afterwards the player waits there only for a near brace. For every
	/// tuning the settings allow and every length of slide, the start's edges are where the latest start says (the reasons
	/// and the latest start are worked out apart), and the harness shows in the canister before the hands can reach for it.
	/// </summary>
	[RegressionTest]
	private static void TheSuitUpRunsOnlyWhenItCanBeOverBeforeTheBrace()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		float earliest = FultonSuitUpPolicy.EarliestStart(d.KitDeploySeconds, d.BalloonRiseSeconds);
		AssertEx.Near(2.16f, earliest, 0.01f, "from the launch by default");
		float shows = FultonSuitUpPolicy.HarnessShowsAt(d.KitDeploySeconds, d.BalloonRiseSeconds);
		AssertEx.Near(2.16f, shows, 0.01f, "the harness shows once the balloon has been fired out of the canister");
		float brace = d.PreCatchSeconds - d.BraceLeadSeconds;
		AssertEx.Near(13f, brace, 1e-4f, "the brace by default");
		AssertEx.Near(4.1f, FultonSuitUpPolicy.LatestStart(brace, 0f), 1e-4f, "the latest start from the spot by default");
		AssertEx.Near(FultonSuitUpPolicy.MinLeadSeconds, FultonSuitUpPolicy.LeadSeconds(0.2f), 1e-6f, "at least the time to put the weapon away");
		AssertEx.Near(FultonSuitUpPolicy.MaxSlideSeconds, FultonSuitUpPolicy.SlideSeconds(10f), 1e-6f, "a slide is at most two seconds");

		FultonSuitUpCheck Check(float now, float distance = 0.5f, float slide = 0.5f, float rise = 0f, float fromBrace = 0.8f, string? busy = null,
			string? blocked = null) =>
			new(now, earliest, brace, distance, slide, rise, fromBrace, d.AttachRadiusMeters, busy, blocked);
		AssertEx.Null(FultonSuitUpPolicy.WhyNot(Check(2.5f)), "at the kit just after the launch");
		AssertEx.Equal("the balloon is still in the canister", FultonSuitUpPolicy.WhyNot(Check(2.0f)));
		AssertEx.Contains("too late", FultonSuitUpPolicy.WhyNot(Check(4.2f)));
		AssertEx.Contains($"must be over {FultonSuitUpPolicy.BraceMargin:0.0} s before the brace", FultonSuitUpPolicy.WhyNot(Check(4.2f)), "the margin said, so the numbers add up");
		// Far from the kit the player is told where they are, not that it is too late (the slide from there could never fit).
		AssertEx.Contains("you are 6.0 m from the kit", FultonSuitUpPolicy.WhyNot(Check(3.5f, distance: 6f, slide: 9f)));
		AssertEx.Contains("you are 3.0 m from the kit", FultonSuitUpPolicy.WhyNot(Check(2.5f, distance: 3f, slide: 3f, busy: "your inventory is open")), "where they are first");
		AssertEx.Equal("your inventory is open", FultonSuitUpPolicy.WhyNot(Check(2.5f, busy: "your inventory is open")));
		AssertEx.Contains("you are 3.0 m from the kit", FultonSuitUpPolicy.WhyNot(Check(2.5f, distance: 3f, slide: 3f)));
		AssertEx.Contains("from the kit", FultonSuitUpPolicy.WhyNot(Check(2.5f, rise: 1.2f)), "nor a floor below or above it");
		AssertEx.Equal("no room beside the kit ('Wall')", FultonSuitUpPolicy.WhyNot(Check(2.5f, blocked: "no room beside the kit ('Wall')")));
		AssertEx.Contains("from the brace point", FultonSuitUpPolicy.WhyNot(Check(2.5f, fromBrace: 2.4f)), "the player waits for the brace inside its reach");
		// The lead is the way round the kit, not the straight line: from its far side a start that fits from beside it is too late.
		AssertEx.Null(FultonSuitUpPolicy.WhyNot(Check(3.5f, distance: 1.2f, slide: 1.2f)), "1.2 m straight to the spot");
		AssertEx.Contains("too late", FultonSuitUpPolicy.WhyNot(Check(3.5f, distance: 1.2f, slide: 3.4f)), "the same 1.2 m from the far side of the kit, 3.4 m round it");
		AssertEx.True(FultonSuitUpPolicy.HoldsForBrace(10f, brace), "waits at the kit for a near brace");
		AssertEx.False(FultonSuitUpPolicy.HoldsForBrace(10f, brace + 44f), "handed back for a go-around's");

		// Every tuning the settings allow, every length of slide: just before the latest start the suit-up may start, just
		// after it may not, nor before the launch; and the packed harness is showing before the hands reach into the canister.
		int edges = 0;
		for (float kit = FultonTimingPolicy.MinKitDeploySeconds; kit <= FultonTimingPolicy.MaxKitDeploySeconds; kit += 1.5f)
		{
			for (float rise = FultonTimingPolicy.MinBalloonRiseSeconds; rise <= FultonTimingPolicy.MaxBalloonRiseSeconds; rise += 2.5f)
			{
				float from = FultonSuitUpPolicy.EarliestStart(kit, rise);
				float show = FultonSuitUpPolicy.HarnessShowsAt(kit, rise);
				AssertEx.True(show >= from && show <= from + FultonSuitUpPolicy.MinLeadSeconds + FultonDonning.GrabAt,
					$"kit {kit}s, rise {rise}s: the harness shows at {show:0.00}s, after the launch at {from:0.00}s and before the hands reach in");
				for (float approach = FultonTimingPolicy.MinAircraftApproachSeconds; approach <= 40f; approach += 6f)
				{
					float braceAt = kit + rise + approach - FultonTimingPolicy.MinBraceLeadSeconds;
					foreach (float slide in new[] { 0f, 0.7f, 1.6f, 2.9f, 4.4f, 6f })
					{
						FultonSuitUpCheck At(float now) => new(now, from, braceAt, Math.Min(slide, 2.4f), slide, 0f, 0.8f, d.AttachRadiusMeters, null, null);
						float latest = FultonSuitUpPolicy.LatestStart(braceAt, slide);
						string tag = $"kit {kit}s, rise {rise}s, approach {approach}s, a {slide} m slide: latest start {latest:0.00}s";
						AssertEx.Equal("the balloon is still in the canister", FultonSuitUpPolicy.WhyNot(At(from - 0.01f)), $"{tag}: not before the launch");
						if (latest + 0.01f >= from)
						{
							AssertEx.Contains("too late", FultonSuitUpPolicy.WhyNot(At(latest + 0.01f)) ?? "it would start", $"{tag}: not after it");
						}

						if (latest - 0.01f > from)
						{
							AssertEx.Null(FultonSuitUpPolicy.WhyNot(At(latest - 0.01f)), $"{tag}: just before it");
							edges++;
						}
					}
				}
			}
		}

		AssertEx.True(edges > 100, $"the edges were tried in many tunings ({edges})");
	}

	/// <summary>
	/// The slide to the spot (FultonSuitUpPolicy.SlidePoint), as the driver moves the player and the pickup times
	/// and checks it: from where the player stands to the spot, round the kit's bag rather than through it, at a
	/// walk from anywhere the suit-up may start (its time follows its length round the bag, so no slide outruns
	/// SlideSpeed on average), and from the bag's far side the long way round.
	/// </summary>
	[RegressionTest]
	private static void TheSlideGoesRoundTheBagAtAWalk()
	{
		var kit = new Vector3(3f, 1.2f, -2f);
		Quaternion kitTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * Deg);
		Vector3 spot = kit + Vector3.Transform(FultonDonning.SpotInKit, kitTurn) + new Vector3(0f, 0.1f, 0f);
		float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
		float fastest = 0f, longest = 0f;
		int starts = 0;
		for (int a = 0; a < 72; a++)
		{
			for (float r = 0.25f; r <= FultonSuitUpPolicy.MaxStartDistance; r += 0.25f)
			{
				float angle = a * 5f * Deg;
				Vector3 from = spot + new Vector3(MathF.Sin(angle) * r, (a % 3 - 1) * 0.3f, MathF.Cos(angle) * r);
				if (Flat(from, kit) < 0.4f)
				{
					// Standing in the bag: not somewhere the player is.
					continue;
				}

				starts++;
				AssertEx.True(Vector3.Distance(FultonSuitUpPolicy.SlidePoint(from, spot, kit, 0f), from) < 1e-4f, "it starts where the player is");
				AssertEx.True(Vector3.Distance(FultonSuitUpPolicy.SlidePoint(from, spot, kit, 1f), spot) < 1e-4f, "and ends on the spot");
				float nearest = float.MaxValue;
				for (int k = 0; k <= 64; k++)
				{
					nearest = MathF.Min(nearest, Flat(FultonSuitUpPolicy.SlidePoint(from, spot, kit, k / 64f), kit));
				}

				AssertEx.True(nearest >= MathF.Min(Flat(from, kit), Flat(spot, kit)) - 1e-3f, $"round the bag, not through it (from {from}: {nearest:0.000} m from its middle)");
				float length = FultonSuitUpPolicy.SlideLength(from, spot, kit);
				AssertEx.True(length >= Vector3.Distance(from, spot) - 1e-4f, "no shorter than the straight line");
				longest = MathF.Max(longest, length);
				fastest = MathF.Max(fastest, length / MathF.Max(FultonSuitUpPolicy.SlideSeconds(length), 1e-3f));
			}
		}

		Console.WriteLine($"     slide to the spot: {starts} starts, the longest {longest:0.00} m, at most {fastest:0.00} m/s on average");
		AssertEx.True(fastest <= FultonSuitUpPolicy.SlideSpeed + 1e-3f, $"never faster than a walk on average ({fastest:0.00} m/s; the longest slide {longest:0.00} m)");

		// From the far side of the bag, close to it: the long way round, about twice the straight line, and timed for it.
		Vector3 far = kit + (kit - spot) * 1.4f;
		float straight = Flat(far, spot);
		float round = FultonSuitUpPolicy.SlideLength(far, spot, kit);
		AssertEx.True(round > 1.4f * straight, $"from the far side the way round ({round:0.00} m) is longer than across ({straight:0.00} m)");
		AssertEx.True(FultonSuitUpPolicy.LeadSeconds(round) > FultonSuitUpPolicy.LeadSeconds(straight), "and the timeline starts later for it");
	}

	/// <summary>The plugin's side: what the pickup, the rig, the harness and the driver do with the suit-up (source checks).</summary>
	[RegressionTest]
	private static void ThePickupRunsTheSuitUpAndEveryExitHandsThePlayerBack()
	{
		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		// Packed in the kit at both launches; ticked while the balloon rises and the aircraft comes in.
		AssertEx.Equal(2, sequence.Split("PackHarness();").Length - 1, "packed in the kit at the launch and at the airdrop's launch");
		string pack = FultonWindAndWinchTests.Between(sequence, "private void PackHarness()", "private void PackInKit()");
		AssertEx.Contains("if (_options.IsCargo || _kit == null || !_kit.IsAuthored || !(FultonSettings.SuitUp?.Value ?? true))", pack,
			"not for cargo, a placeholder kit or with the suit-up off");
		AssertEx.Contains("_harness.SetVisible(false);", pack, "hidden in the bag until the balloon is out");
		string prep = FultonWindAndWinchTests.Between(sequence, "private void TickPreparation()", "private void LineUpCallout()");
		FultonWindAndWinchTests.AssertBefore(prep, "TickSuitUp(braceTime);", "if (_aircraft == null && _ingress != null");
		string tick = FultonWindAndWinchTests.Between(sequence, "private void TickSuitUp(float braceTime)", "private void PackHarness()");
		AssertEx.Contains("if (!(spine != null && _harness.IsOn(spine)))\n\t\t{\n\t\t\tFitHarness();\n\t\t}\n\n\t\t_harness.SetVisible(true);", tick,
			"fitted over the gear before it is first seen; shown on the body too when the pose stopped before the balloon was out");
		AssertEx.Contains("ShowHarness();\n\t\t\tif (!_suitUpFailed)\n\t\t\t{\n\t\t\t\tTickSuitUpNow(braceTime);", tick,
			"shown whatever became of the suit-up, which is not tried again after a fault");
		FultonWindAndWinchTests.AssertBefore(tick, "_harness.SetVisible(true);", "_suitUp.Tick(_clock, braceTime);");
		AssertEx.Contains("FultonSuitUpPolicy.WhyNot(check)", tick);
		AssertEx.Contains("FultonSuitUp.Busy(_player)", tick, "not while the uplink or the inventory is open, or the hands are busy");
		FultonWindAndWinchTests.AssertBefore(tick, "// Over what the player wears as they are now, before it comes out of the canister.\n\t\tFitHarness();",
			"_suitUp = FultonSuitUp.Start(");
		// The start is looked at ten times a second, timed and checked along the way the slide goes, and said on screen.
		AssertEx.Contains("_clock < _nextSuitUpCheck", tick);
		AssertEx.Contains("_nextSuitUpCheck = _clock + SuitUpCheckSeconds;", tick);
		AssertEx.Contains("float slide = blocked == null ? FultonSuitUp.SlideLength(_player.Position, spot, _kit.Position) : 0f;", tick, "the lead from the way round the bag");
		AssertEx.Contains("FultonSuitUp.IsSlideClear(_player.Position, spot, _kit.Position, out string inTheWay)", tick, "nothing solid on the way to the spot");
		FultonWindAndWinchTests.AssertBefore(tick, "_suitUp = FultonSuitUp.Start(", "Notify(\"Putting on the Fulton harness at the kit.\");");
		// A fault anywhere in the suit-up ends only the suit-up: the pose let go with the harness on, a player it took handed back.
		AssertEx.Contains("catch (Exception ex)\n\t\t{\n\t\t\tFailSuitUp(ex);", tick);
		string fail = FultonWindAndWinchTests.Between(sequence, "private void FailSuitUp(Exception ex)", "private void PackHarness()");
		FultonWindAndWinchTests.AssertBefore(fail, "_suitUpFailed = true;", "_suitUp?.Abandon();");
		AssertEx.Contains("_dangle.EndDonning(\"the suit-up failed\");", fail);
		AssertEx.Contains("if (!_braced && _carrier.IsAcquired)", fail, "before the brace only the suit-up takes the player");
		AssertEx.Contains("_carrier.Release(restoreHands: IsPlayerAlive());", fail);
		AssertEx.False(fail.Contains("FinishSequence("), "the pickup goes on");
		// The line runs from the kit until the brace, whatever the suit-up does with the player (round 20: and from its
		// master link until the catch, the player's lanyard from there to the chest ring).
		AssertEx.Contains("else if (_braced && _carrier.IsAcquired && _player != null && !lanyard)", sequence);
		// Until the brace, in first person and with the body not drawn, the harness is drawn as EFT draws gear (its shadow
		// only), not hanging in front of the player; nothing of it is measured against the lens while it is in the kit.
		string draw = FultonWindAndWinchTests.Between(sequence, "private void DrawLine(float dt)", "if (_tether == null)");
		AssertEx.Contains("bool firstPerson = _player != null && _player.PointOfView == EPointOfView.FirstPerson;", draw);
		AssertEx.Contains("bool drawsBody = _dangle != null && _dangle.DrawsFirstPersonBody;", draw);
		// Round 12: from the brace the harness waits for the body (the view out of the neck) where the rig is to draw it, and
		// is drawn in full at once where it is not (the setting off, no rig, the rig failed): as before round 12 there.
		AssertEx.Contains("bool bodyComing = _dangle != null && _dangle.IsRunning && (FultonSettings.FirstPersonBody?.Value ?? true);", draw);
		AssertEx.Contains("_harness.SetFirstPersonBare(FultonSuitUpPolicy.HarnessShadowOnly(firstPerson, _harness.IsInKit, drawsBody, _braced, bodyComing));", draw);
		AssertEx.Contains("if (_harness.IsVisible && !_harness.IsInKit && (_dangle == null || !_dangle.PlacedCameraRecently))", draw);
		// An aircraft that cannot be made lets the player go before the pickup ends (the suit-up may hold them by then).
		string create = FultonWindAndWinchTests.Between(sequence, "private bool TryCreateAircraft()", "\n\t}\n");
		FultonWindAndWinchTests.AssertBefore(create, "ReleasePlayer(restoreHands: IsPlayerAlive());", "FinishSequence(FultonOutcome.InitializationFailed");
		// Every ending before the catch, wherever it is, releases the player in its method first: read off every call.
		int endings = 0;
		for (int at = sequence.IndexOf("FinishSequence(", StringComparison.Ordinal); at >= 0; at = sequence.IndexOf("FinishSequence(", at + 1, StringComparison.Ordinal))
		{
			string call = sequence.Substring(at, sequence.IndexOf(");", at, StringComparison.Ordinal) - at);
			if (call.StartsWith("FinishSequence(FultonOutcome outcome", StringComparison.Ordinal) || call.Contains("CargoDelivered") || call.Contains("Recovered") ||
			    call.Contains("Extracted") || call.Contains("cargo"))
			{
				// The definition; after the catch or for a backpack nobody is held before it.
				continue;
			}

			int method = new[] { "\n\tprivate ", "\n\tpublic ", "\n\tinternal " }.Max(header => sequence.LastIndexOf(header, at, StringComparison.Ordinal));
			string name = sequence.Substring(method + 2, sequence.IndexOf('\n', method + 2) - method - 2);
			string before = sequence.Substring(method, at - method);
			AssertEx.True(before.Contains("ReleasePlayer(") || before.Contains("ReleaseToGround("), $"{name}: lets the player go before it ends the pickup ({call})");
			endings++;
		}

		AssertEx.True(endings >= 8, $"every ending before the catch was read ({endings})");
		// A failed attach at the brace does not leave the harness packed in the kit or on the body.
		string attach = FultonWindAndWinchTests.Between(sequence, "private void AttachHarness()", "private void DetachHarness()");
		FultonWindAndWinchTests.AssertBefore(attach, "_harness?.Dispose();\n\t\t\t}\n\t\t\tcatch (Exception dispose)", "_harness = null;\n\t\t}\n\t}");
		AssertEx.Contains("if (_harness != null && _braced && _carrier.IsAcquired && (_clipIn == null || _clipIn.IsDone))", sequence);
		AssertEx.Contains("if (_harness != null && _braced && _lastLineUpper.HasValue && _carrier.IsAcquired", sequence);
		// The brace: a suit-up still running is finished, a player held since it is not taken again.
		string brace = FultonWindAndWinchTests.Between(sequence, "private void BeginBrace()", "/// <summary>The kit paying for this pickup");
		FultonWindAndWinchTests.AssertBefore(brace, "_suitUp?.EndForBrace();", "if (!_carrier.IsAcquired && !_carrier.TryAcquire(_player, out string error))");
		FultonWindAndWinchTests.AssertBefore(brace, "if (!_carrier.IsAcquired && !_carrier.TryAcquire(_player, out string error))", "_braced = true;");
		FultonWindAndWinchTests.AssertBefore(brace, "_braced = true;", "AttachHarness();");
		// Every exit releases the player through ReleasePlayer, which lets the suit-up go first.
		string release = FultonWindAndWinchTests.Between(sequence, "private void ReleasePlayer(bool restoreHands)", "private void AttachHarness()");
		FultonWindAndWinchTests.AssertBefore(release, "_suitUp?.Abandon();", "_carrier.Release(restoreHands);");
		FultonWindAndWinchTests.AssertBefore(release, "_dangle?.Stop(", "_carrier.Release(restoreHands);");

		string rig = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		AssertEx.Contains("public bool IsRunning => (_armsRunning || _bodyRunning || _donning) && !_failed;", rig);
		string stop = FultonWindAndWinchTests.Between(rig, "public void Stop(string why = \"the ride ended\")", "/// <summary>Called after EFT's own late update");
		AssertEx.Contains("_donning = false;", stop, "stopping hands the suit-up back too");
		string arms = FultonWindAndWinchTests.Between(rig, "public void BeginArms(FultonHarnessProp harness)", "public bool BeginDonning(");
		FultonWindAndWinchTests.AssertBefore(arms, "EndDonning(\"the brace came first\");", "_harness = harness;");
		string apply = FultonWindAndWinchTests.Between(rig, "private void Apply()", "private void MeasureEye(");
		FultonWindAndWinchTests.AssertBefore(apply, "Reapply();", "ApplyDonning();", "a second pass in a frame writes the same pose");
		FultonWindAndWinchTests.AssertBefore(apply, "ApplyDonning();", "_input.Standing = false;");
		FultonWindAndWinchTests.AssertBefore(apply, "_input.Standing = false;", "FultonBodySolver.Solve(_input, _output);", "the ride hangs from the ring, not standing");
		string don = FultonWindAndWinchTests.Between(rig, "private void ApplyDonning()", "private Vector3 DonWorld(");
		AssertEx.Equal(1, don.Split("_livePlaces[i] = ToN(_bones[i].localPosition);").Length - 1, "every bone's place read once");
		FultonWindAndWinchTests.AssertBefore(don, "ReadRibcageTurn();", "FultonSkeleton.TakeOutRibcageTurn(_animated, _ribcageTurn);");
		FultonWindAndWinchTests.AssertBefore(don, "FultonSkeleton.TakeOutRibcageTurn(_animated, _ribcageTurn);", "FultonBodySolver.Solve(_input, _output);");
		FultonWindAndWinchTests.AssertBefore(don, "FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, weight, weight, weight, _places);", "FultonBodySolver.Solve(_input, _output);");
		FultonWindAndWinchTests.AssertBefore(don, "_input.ArmWeight = 0f;", "_input.ArmWeight = weight;", "the body first without the arms, to place the harness on Spine3");
		// Once without the arms, twice in the loop with them, once more: as the preview solves it.
		AssertEx.Equal(3, don.Split("FultonBodySolver.Solve(_input, _output);").Length - 1, "the solves");
		AssertEx.Contains("for (int pass = 0; pass < 2; pass++)", don);
		string written = FultonWindAndWinchTests.Between(don, "Write(weight);", "_appliedFrame = Time.frameCount;");
		AssertEx.Contains("_harness.OnBody(spine3, frame.Pose);", written, "the harness placed on the pose as written");
		AssertEx.Contains("_harness.PlaceDonning(ToU(at), ToU(turn), frame.Pose, frame.Squash);", written);
		AssertEx.Contains("bool firstPerson = _player.PointOfView == EPointOfView.FirstPerson;", don, "the view is placed only in first person");
		AssertEx.Contains("EndDonning(\"it failed\");", don, "a failure ends the suit-up with the harness on");
		AssertEx.False(don.Contains("_failed = true;"), "and leaves the rig for the ride");
		string view = FultonWindAndWinchTests.Between(rig, "private void DonView(Quaternion look, float weight, float lookWeight)", "private NVector3 Direction(");
		AssertEx.Contains("FultonSettings.SuitUpCamera?.Value ?? true", view, "the view follows the head only with the setting on");
		string end = FultonWindAndWinchTests.Between(rig, "public void EndDonning(string why)", "/// <summary>From the hook-up: the whole body");
		FultonWindAndWinchTests.AssertBefore(end, "_harness?.OnBody(spine3, FultonHarnessPose.Worn);", "Stop(why);", "the harness is on, buckled up, when the body is handed back");
		// Round 23: from the motion's own grab (the suit-up's is FultonDonning.GrabAt), as the tests and plan-export --motion measure it.
		AssertEx.Contains("if (weight >= 0.999f && frame.Time >= _motion.GripsCountFrom)", don, "the worst grip logged from the grab on, as the tests measure it");
		AssertEx.Equal(FultonDonning.GrabAt, FultonStandingMotion.SuitUp.GripsCountFrom, "the suit-up's own grab");
		AssertEx.Contains("public bool DrawsFirstPersonBody => _body != null && _body.IsActive;", rig);

		string props = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		string packed = FultonWindAndWinchTests.Between(props, "public void Pack(Transform kit, Vector3 localPosition, Quaternion localRotation, in FultonHarnessPose pose)", "/// <summary>In the hands during the suit-up");
		AssertEx.Contains("ShowClip(false);", packed, "the carabiner is on the line at the kit, not in the packed harness");
		string wear = FultonWindAndWinchTests.Between(props, "public void Wear(Transform spine, bool showClip = true)", "/// <summary>\n\t/// On <paramref name=\"spine\"/>");
		AssertEx.Contains("OnBody(spine, FultonHarnessPose.Worn);", wear);
		AssertEx.Contains("ShowClip(showClip);", wear);
		string pose = FultonWindAndWinchTests.Between(props, "public void SetDonPose(in FultonHarnessPose pose)", "private void BuildHinges()");
		AssertEx.Contains("FultonHarnessRig.Deform(h.Skins[i]", pose, "the plugin bends the harness with the tested hinges");
		AssertEx.Contains("FultonHarnessRig.ShoulderTurn(pose.Front)", pose);
		AssertEx.Contains("h.Part?.Resample(h.Vertices);", pose, "the lens clearance follows the bent webbing");
		AssertEx.Contains("h.Mesh.normals = h.Normals;", pose);
		AssertEx.Contains("h.Mesh.tangents = h.Tangents;", pose, "the normal map lights it as it turns");
		string hinges = FultonWindAndWinchTests.Between(props, "private void BuildHinges()", "/// <summary>A part as the suit-up moves it");
		AssertEx.Contains("Mesh own = Object.Instantiate(filter.sharedMesh);", hinges, "the bent webbing is its own mesh, not the payload's shared one");
		AssertEx.Contains("FultonHarnessRig.Skin(part.Name, new System.Numerics.Vector3(at.x, at.y, at.z))", hinges, "what each point rides on, from the payload's own points");
		string fit = FultonWindAndWinchTests.Between(props, "private void Apply(FultonHarnessFit fit)", "/// <summary>How a rigid part moves with the fit");
		FultonWindAndWinchTests.AssertBefore(fit, "_hinged = null;", "Mesh mesh = Object.Instantiate(filter.sharedMesh);", "a fit after the harness was opened works the hinges out again");
		FultonWindAndWinchTests.AssertBefore(fit, "SetDonPose(FultonHarnessPose.Worn);", "_hinged = null;", "buckled up before the hinges go: the open pose is not fitted into the mesh");
		AssertEx.Contains("_ownedMeshes.Add(own);", hinges, "the hinges' own meshes are destroyed with the harness");
		AssertEx.Contains("if (pose.Front == _pose.Front && pose.Back == _pose.Back && pose.SideLeft == _pose.SideLeft && pose.SideRight == _pose.SideRight)\n\t\t{\n\t\t\t// Already in it", pose,
			"a pose held for a while is not uploaded again");
		string bare = FultonWindAndWinchTests.Between(props, "public void SetFirstPersonBare(bool bare)", "/// <summary>Whether the harness is drawn");
		AssertEx.Contains("part.SetShadowsOnly(bare);", bare);
		AssertEx.Contains("_renderer.shadowCastingMode = only ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : _shadows;", props, "and back as it was made");

		string suitUp = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSuitUp.cs");
		string place = FultonWindAndWinchTests.Between(suitUp, "public static bool TryPlace(", "public static string Busy(Player player)");
		AssertEx.Contains("FultonSuitUpPolicy.MaxSpotStep", place);
		AssertEx.Contains("FultonSuitUpPolicy.MaxSpotSlope", place);
		AssertEx.Contains("Physics.Linecast(mouth, spot + Vector3.up * 0.6f", place, "nothing solid between the bag and the spot");
		AssertEx.Contains("Physics.OverlapCapsuleNonAlloc(", place, "room to stand, crouch and lift the harness over the head");
		AssertEx.Contains("!IsPlayers(hit, player)", place, "the player's own colliders are not in the way");
		string start = FultonWindAndWinchTests.Between(suitUp, "public static FultonSuitUp Start(", "/// <summary>Every frame of the pickup before the brace");
		AssertEx.Contains("if (!carrier.TryAcquire(player, out string error))", start, "taken through the pickup's carrier (movement locked, the weapon away)");
		string handBack = FultonWindAndWinchTests.Between(suitUp, "private void HandBack()", "private void Play(FultonDonSound sound)");
		AssertEx.Contains("_carrier.Release(restoreHands: _player != null && _player.HealthController != null && _player.HealthController.IsAlive);", handBack);
		// The slide is timed by the way it goes, as the start was checked; the sounds played from an index (no garbage).
		AssertEx.Contains("float length = SlideLength(_from, spot, kitGround);", suitUp);
		AssertEx.Contains("_leadSeconds = FultonSuitUpPolicy.LeadSeconds(length);", suitUp);
		AssertEx.Contains("private Vector3 SlidePoint(float k) => ToU(FultonSuitUpPolicy.SlidePoint(ToN(_from), ToN(_spot), ToN(_kitGround), k));", suitUp,
			"the slide the tests check");
		AssertEx.Contains("FultonSiteValidator.IsAttachSlideClear(last, next, out blocker)", suitUp, "the brace's own body cast along the way");
		AssertEx.Contains("while (FultonDonning.NextSound(time, ref _nextSound, out FultonDonSound sound))", suitUp);
		// What the hands are doing is not taken from them.
		string busy = FultonWindAndWinchTests.Between(suitUp, "public static string Busy(Player player)", "public static FultonSuitUp Start(");
		foreach (string hands in new[] { "case Player.MedsController:", "case Player.BaseGrenadeHandsController:", "case Player.QuickUseItemController or Player.QuickKnifeKickController:",
			         "case Player.FirearmController firearm when firearm.IsTriggerPressed:", "if (hands != null && hands.IsAiming)", "if (hands != null && hands.IsInInteractionStrictCheck())" })
		{
			AssertEx.Contains(hands, busy);
		}

		string settings = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("SuitUp = config.Bind(Section, \"Suit up at the kit\", true,", settings);
		AssertEx.Contains("SuitUpCamera = config.Bind(Section, \"Suit-up camera\", true,", settings);
	}

	private static Vector3 Vec(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

	private static Quaternion Rot(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle(), e[3].GetSingle());
}
