// The whole skeleton posed by the plugin's own FultonBodySolver, for preview_body.py: every bone's
// world transform, the eye, the harness and its handles, frame by frame (or for chosen shots).
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

internal static class BodyExport
{
	/// <summary>The harness as the plugin attaches it: on Spine3 as in the bind pose (FultonHarnessProp.Attach).</summary>
	internal sealed class Harness
	{
		/// <summary>The carabiner's seat in the chest ring (the Clip part's origin) and the handles, harness frame (Unity axes).</summary>
		public Vector3 Seat = new(0.15f, 0.152f, 0.228f);
		public FultonGrip GripLeft = new(new Vector3(-0.10f, 0.02f, 0.26f), Quaternion.Identity);
		public FultonGrip GripRight = new(new Vector3(0.10f, 0.02f, 0.26f), Quaternion.Identity);
		public Vector3 LineEyeInClip = new(0f, 0.139f, 0f);
		public string Source = "provisional";
		/// <summary>The fit over the outfit (FultonHarnessFit), applied to the seat and the handles.</summary>
		public FultonHarnessFit Fit = FultonHarnessFit.None;
		/// <summary>What is worn on the upper chest, harness frame (FultonHarnessProp.ChestPoints): the solver's chin stop.</summary>
		public Vector3[] Chest = Array.Empty<Vector3>();
		private FultonChestSurface? _surface;

		public FultonChestSurface? Surface => Chest.Length == 0 ? null : _surface ??= new FultonChestSurface(Chest);

		/// <summary>The authored surface the rigid parts are fastened to (belt, back pad, straps): harness frame, three indices a triangle.</summary>
		public readonly List<Vector3> Fabric = new();
		public readonly List<int> FabricTriangles = new();
		/// <summary>The rigid parts (the D-ring, the handles): origin and rotation, harness frame; fitted by <see cref="FitOver"/>.</summary>
		public readonly Dictionary<string, (Vector3 Position, Quaternion Rotation)> Rigid = new(StringComparer.Ordinal);
		/// <summary>The rigid parts as authored (the suit-up's export moves their points with the fit itself).</summary>
		public readonly Dictionary<string, (Vector3 Position, Quaternion Rotation)> RigidAuthored = new(StringComparer.Ordinal);

		/// <summary>Fits the harness over the torso <paramref name="points"/> (harness frame), as the plugin does at the brace (FultonHarnessProp.Apply).</summary>
		public void FitOver(IReadOnlyList<Vector3> points)
		{
			Fit = FultonHarnessFit.Measure(points);
			Console.WriteLine($"harness fit: {Fit}");
			if (Fabric.Count == 0)
			{
				// The provisional harness has no parts: its points move with the fit.
				Seat = Fit.Apply(Seat);
				GripLeft = new FultonGrip(Fit.Apply(GripLeft.Position), GripLeft.Rotation);
				GripRight = new FultonGrip(Fit.Apply(GripRight.Position), GripRight.Rotation);
				return;
			}

			// Each rigid part rides on the fitted surface where it is fastened, and what hangs on it with it:
			// the carabiner's seat on the ring, the hands' grips on the handles.
			var motions = new Dictionary<string, (Vector3 On, Vector3 To, Quaternion Turn)>(StringComparer.Ordinal);
			foreach (string name in Rigid.Keys.ToList())
			{
				(Vector3 position, Quaternion rotation) = Rigid[name];
				Fit.Rigid(Fabric, FabricTriangles, position, out Vector3 on, out Vector3 to, out Quaternion turn);
				motions[name] = (on, to, turn);
				Rigid[name] = (FultonHarnessFit.Carry(position, on, to, turn), Quaternion.Normalize(turn * rotation));
			}

			(Vector3 On, Vector3 To, Quaternion Turn) Of(string part, Vector3 at)
			{
				if (motions.TryGetValue(part, out var m))
				{
					return m;
				}

				Fit.Rigid(Fabric, FabricTriangles, at, out Vector3 on, out Vector3 to, out Quaternion turn);
				return (on, to, turn);
			}

			var ring = Of("Ring", Seat);
			Seat = FultonHarnessFit.Carry(Seat, ring.On, ring.To, ring.Turn);
			var left = Of("GripLeft", GripLeft.Position);
			GripLeft = new FultonGrip(FultonHarnessFit.Carry(GripLeft.Position, left.On, left.To, left.Turn), Quaternion.Normalize(left.Turn * GripLeft.Rotation));
			var right = Of("GripRight", GripRight.Position);
			GripRight = new FultonGrip(FultonHarnessFit.Carry(GripRight.Position, right.On, right.To, right.Turn), Quaternion.Normalize(right.Turn * GripRight.Rotation));
			Console.WriteLine($"harness parts on the fitted straps: ring turned {Degrees(ring.Turn):0} degrees, handles {Degrees(left.Turn):0}/{Degrees(right.Turn):0}.");

			static float Degrees(Quaternion q) => 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) * 180f / MathF.PI;
		}

		/// <summary>The harness root in Spine3's frame: the bind pose's body frame at Spine3.</summary>
		public static Quaternion InSpine3 => Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3));

		public FultonGrip ToSpine3(FultonGrip grip) =>
			new(Vector3.Transform(grip.Position, InSpine3), Quaternion.Normalize(InSpine3 * grip.Rotation));

		public static Harness Load(string payloadPath)
		{
			var h = new Harness();
			if (string.IsNullOrEmpty(payloadPath) || !File.Exists(payloadPath))
			{
				return h;
			}

			using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(payloadPath));
			JsonElement asset = doc.RootElement.GetProperty("assets").GetProperty("Harness");
			foreach (JsonElement part in asset.GetProperty("parts").EnumerateArray())
			{
				string name = part.GetProperty("name").GetString() ?? string.Empty;
				Vector3 position = Vec(part.GetProperty("position"));
				Quaternion rotation = Quat(part.GetProperty("rotation"));
				if (name == "Clip")
				{
					h.Seat = position;
				}
				else if (name is "Ring" or "GripLeft" or "GripRight")
				{
					h.Rigid[name] = (position, rotation);
					h.RigidAuthored[name] = (position, rotation);
				}
				else if (part.TryGetProperty("mesh", out JsonElement mesh) && mesh.TryGetProperty("positions", out JsonElement positions) &&
				         mesh.TryGetProperty("indices", out JsonElement indices))
				{
					// The fabric the rigid parts are fastened to, in the harness frame.
					int offset = h.Fabric.Count;
					float[] p = positions.EnumerateArray().Select(e => e.GetSingle()).ToArray();
					for (int i = 0; i + 2 < p.Length; i += 3)
					{
						h.Fabric.Add(position + Vector3.Transform(new Vector3(p[i], p[i + 1], p[i + 2]), rotation));
					}

					foreach (JsonElement index in indices.EnumerateArray())
					{
						h.FabricTriangles.Add(offset + index.GetInt32());
					}
				}
			}

			JsonElement anchors = asset.GetProperty("anchors");
			if (anchors.TryGetProperty("GripLeft", out JsonElement gl) && anchors.TryGetProperty("GripRight", out JsonElement gr))
			{
				h.GripLeft = new FultonGrip(Vec(gl.GetProperty("position")), Quat(gl.GetProperty("rotation")));
				h.GripRight = new FultonGrip(Vec(gr.GetProperty("position")), Quat(gr.GetProperty("rotation")));
				h.Source = payloadPath;
			}

			if (anchors.TryGetProperty("LineAttach", out JsonElement la))
			{
				h.LineEyeInClip = Vec(la.GetProperty("position")) - h.Seat;
			}

			return h;
		}

		private static Vector3 Vec(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

		private static Quaternion Quat(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle(), e[3].GetSingle());
	}

	/// <summary>One frame to pose: seconds after the catch, where the head looks, and optionally a pose held instead of the ride's.</summary>
	internal sealed record Shot(string Name, float Tau, string Look, string Pose = "");

	/// <summary>FultonClipIn.ViewSeat: where the clip-in shows the carabiner, in the view's frame tipped down LookDownPitch.</summary>
	private static readonly Vector3 ClipViewSeat = new(0.09f, -0.13f, 0.42f);
	private const float ClipLookDownDegrees = 38f;

	/// <summary>
	/// Writes the posed body for every frame from <paramref name="from"/> to <paramref name="to"/>
	/// seconds after the catch at <paramref name="fps"/> (or only <paramref name="shots"/>), with the
	/// head turned to <paramref name="look"/>: "feet", "hands", "ahead" (the aircraft) or "level".
	/// </summary>
	public static void Write(string path, FultonFlightPlan plan, FultonAirframe airframe, FultonDanglePlan dangle, Harness harness,
		IReadOnlyList<Shot> shots, string poseOverride)
	{
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var sb = new StringBuilder();
		sb.Append("{\"bones\":[");
		sb.Append(string.Join(",", Enumerable.Range(0, FultonSkeleton.Count).Select(i => $"\"{FultonSkeleton.Name((FultonBone)i)}\"")));
		sb.Append($"],\"harness\":\"{harness.Source.Replace("\\", "/")}\",\"fit\":[{F(harness.Fit.Side)},{F(harness.Fit.Front)},{F(harness.Fit.Back)}],");
		// The rigid parts as fitted (FultonHarnessProp.Apply): preview_body.py places them from these.
		sb.Append("\"rigid\":{");
		sb.Append(string.Join(",", harness.Rigid.Select(r => $"\"{r.Key}\":[{V(r.Value.Position)},{Q(r.Value.Rotation)}]")));
		sb.Append("},");
		sb.Append($"\"tautTime\":{dangle.TautTime},\"liftOffTime\":{dangle.LiftOffTime},");
		sb.Append($"\"tow\":{plan.Tuning.TowSeconds},\"winchSeconds\":{FultonWinch.Seconds},\"shots\":[");
		bool first = true;
		foreach (Shot shot in shots)
		{
			FultonDanglePose pose = dangle.Sample(shot.Tau);
			FultonBodyKey key = FultonBodyKeys.At(shot.Tau, dangle.TautTime, dangle.LiftOffTime, plan.Tuning.TowSeconds, out FultonBodyPhase phase);
			// Each side its own (round 15, as FultonDangleRig has them); an authored pose held as authored, mirrored.
			FultonBodyKey? keyLeft = FultonBodyKeys.SideAt(shot.Tau, dangle.TautTime, dangle.LiftOffTime, plan.Tuning.TowSeconds, true);
			FultonBodyKey? keyRight = FultonBodyKeys.SideAt(shot.Tau, dangle.TautTime, dangle.LiftOffTime, plan.Tuning.TowSeconds, false);
			string held = !string.IsNullOrEmpty(shot.Pose) ? shot.Pose : poseOverride;
			if (!string.IsNullOrEmpty(held) && Enum.TryParse(held, true, out FultonBodyPhase forced))
			{
				phase = forced;
				key = FultonBodyKeys.Of(forced);
				keyLeft = null;
				keyRight = null;
			}

			// On the ground (the brace and the clip-in) the line rises to the balloon; after the catch it runs to the aircraft.
			bool ground = (phase is FultonBodyPhase.Brace or FultonBodyPhase.ClipIn) && shot.Tau <= dangle.TautTime;
			Vector3 upper = shot.Tau <= plan.Tuning.TowSeconds
				? plan.AircraftPointAt(shot.Tau)
				: FultonWinch.Hatch(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, shot.Tau);
			Fill(input, pose, harness, key);
			input.KeyLeft = keyLeft;
			input.KeyRight = keyRight;
			// The pose before the line is taut is EFT's own in game (standing, crouched): the bind pose here,
			// the hands already on the handles.
			input.TorsoWeight = pose.Weight;
			input.LegWeight = pose.Weight;
			input.ArmWeight = 1f;
			input.Look = Vector3.Transform(Vector3.UnitZ, pose.Body);
			FultonBodySolver.Solve(input, output);
			// The clip-in (FultonClipIn, and the pose lab's clip-in pose): the right hand holds the carabiner
			// where the clip-in shows it, upright on the line, just after the click.
			bool clipIn = phase == FultonBodyPhase.ClipIn;
			Vector3 heldSeat = Vector3.Zero;
			Quaternion heldRotation = Quaternion.Identity;
			if (clipIn)
			{
				Vector3 facing = Vector3.Transform(Vector3.UnitZ, pose.Body);
				facing.Y = 0f;
				facing = facing.LengthSquared() > 1e-6f ? Vector3.Normalize(facing) : -Vector3.UnitZ;
				Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(facing.X, facing.Z));
				Quaternion view = yaw * Quaternion.CreateFromAxisAngle(Vector3.UnitX, ClipLookDownDegrees * MathF.PI / 180f);
				heldSeat = output.Eye + Vector3.Transform(ClipViewSeat, view);
				heldRotation = yaw;
				// FultonHarnessProp.TryGetClipGrip: the carabiner's middle, +Y along its spine, +Z where the back of the
				// right hand faces (held upright in front as a pole is: FultonBodySolver.CarabinerBackOfHand).
				Vector3 backOfHand = FultonBodySolver.CarabinerBackOfHand(Vector3.Cross(Vector3.UnitY, facing), facing);
				input.HoldRight = new FultonGrip(heldSeat + Vector3.UnitY * 0.05f,
					FultonDangle.Basis(Vector3.Cross(Vector3.UnitY, backOfHand), Vector3.UnitY, backOfHand));
				input.HoldRightWeight = 1f;
			}
			else
			{
				input.HoldRight = default;
				input.HoldRightWeight = 0f;
			}

			if (ground)
			{
				upper = (clipIn ? heldSeat : output.WorldPosition[(int)FultonBone.Spine3]) + Vector3.UnitY * 60f;
			}

			Vector3 target = shot.Look == "clip" && clipIn ? heldSeat : LookTarget(shot.Look, output, upper, pose);
			input.Look = Vector3.Normalize(target - output.Eye);
			FultonBodySolver.Solve(input, output);
			target = shot.Look == "clip" && clipIn ? heldSeat : LookTarget(shot.Look, output, upper, pose);
			input.Look = Vector3.Normalize(target - output.Eye);
			FultonBodySolver.Solve(input, output);

			Quaternion spine3 = output.WorldRotation[(int)FultonBone.Spine3];
			Vector3 spine3Position = output.WorldPosition[(int)FultonBone.Spine3];
			Quaternion harnessRotation = Quaternion.Normalize(spine3 * Harness.InSpine3);
			Vector3 seat = spine3Position + Vector3.Transform(harness.Seat, harnessRotation);
			Quaternion clipRotation;
			if (clipIn)
			{
				// In the hand, not yet seated.
				seat = heldSeat;
				clipRotation = heldRotation;
			}
			else
			{
				// The carabiner swings in the ring toward the line (FultonHarnessProp.AimClip, up to 75 degrees).
				Vector3 uprightAxis = Vector3.Transform(Vector3.UnitY, harnessRotation);
				Vector3 toLine = Vector3.Normalize(upper - seat);
				Vector3 clipAxis = RotateTowards(uprightAxis, toLine, 75f * MathF.PI / 180f);
				clipRotation = Quaternion.Normalize(FultonDangle.FromTo(uprightAxis, clipAxis) * harnessRotation);
			}

			Vector3 lineEye = seat + Vector3.Transform(harness.LineEyeInClip, clipRotation);

			if (!first)
			{
				sb.Append(',');
			}

			first = false;
			sb.Append($"{{\"name\":\"{shot.Name}\",\"tau\":{F(shot.Tau)},\"phase\":\"{phase}\",\"weight\":{F(pose.Weight)},\"look\":\"{shot.Look}\",");
			sb.Append($"\"eye\":{V(output.Eye)},\"view\":{V(output.Look)},\"wanted\":{V(input.Look)},\"limited\":{(output.LookLimited ? "true" : "false")},\"ring\":{V(pose.Ring)},\"body\":{Q(pose.Body)},");
			sb.Append($"\"harness\":[{V(spine3Position)},{Q(harnessRotation)}],\"clip\":[{V(seat)},{Q(clipRotation)}],\"lineEye\":{V(lineEye)},\"lineUpper\":{V(upper)},");
			sb.Append($"\"gripError\":[{F(output.GripErrorLeft)},{F(output.GripErrorRight)}],\"elbow\":[{F(output.ElbowLeft)},{F(output.ElbowRight)}],");
			sb.Append($"\"wrist\":[{F(output.WristLeft)},{F(output.WristRight)}],\"head\":[{F(output.HeadYaw)},{F(output.HeadPitch)}],");
			sb.Append($"\"eyes\":[{F(output.EyeYaw)},{F(output.EyePitch)}],\"chinStopped\":{(output.ChinStopped ? "true" : "false")},");
			sb.Append($"\"chinToChest\":{F(float.IsFinite(output.ChinToChest) ? output.ChinToChest : -1f)},\"pose\":[");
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
		Console.WriteLine($"body: {shots.Count} shots, harness {harness.Source}");
	}

	/// <summary>The solver's input from the body on the line at one sample.</summary>
	public static void Fill(FultonBodyInput input, FultonDanglePose pose, Harness harness, FultonBodyKey key)
	{
		input.Body = pose.Body;
		input.RingTarget = pose.Ring;
		input.RingInSpine3 = Vector3.Transform(harness.Seat, Harness.InSpine3);
		input.GripLeft = harness.ToSpine3(harness.GripLeft);
		input.GripRight = harness.ToSpine3(harness.GripRight);
		input.ThighLeft = pose[FultonDangleJoint.KneeLeft] - pose[FultonDangleJoint.HipLeft];
		input.ShinLeft = pose[FultonDangleJoint.AnkleLeft] - pose[FultonDangleJoint.KneeLeft];
		input.ThighRight = pose[FultonDangleJoint.KneeRight] - pose[FultonDangleJoint.HipRight];
		input.ShinRight = pose[FultonDangleJoint.AnkleRight] - pose[FultonDangleJoint.KneeRight];
		input.Key = key;
		input.Animated = null;
		input.Chest = harness.Surface;
	}

	private static Vector3 LookTarget(string look, FultonBodyOutput output, Vector3 upper, FultonDanglePose pose)
	{
		switch (look)
		{
			case "feet":
				return (output.WorldPosition[(int)FultonBone.LFoot] + output.WorldPosition[(int)FultonBone.RFoot]) * 0.5f;
			case "hands":
				return (output.WorldPosition[(int)FultonBone.LPalm] + output.WorldPosition[(int)FultonBone.RPalm]) * 0.5f;
			case "ahead":
				return upper;
			case "ring":
				// The chest ring and the carabiner in it, where the line is attached.
				return pose.Ring;
			default:
				Vector3 forward = Vector3.Transform(Vector3.UnitZ, pose.Body);
				forward.Y = 0f;
				return output.Eye + (forward.LengthSquared() > 1e-6f ? Vector3.Normalize(forward) : Vector3.UnitZ);
		}
	}

	private static Vector3 RotateTowards(Vector3 from, Vector3 to, float maxRadians)
	{
		float angle = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1f, 1f));
		if (angle <= maxRadians || angle < 1e-6f)
		{
			return to;
		}

		return Vector3.Transform(from, Quaternion.Slerp(Quaternion.Identity, FultonDangle.FromTo(from, to), maxRadians / angle));
	}

	private static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

	private static string V(Vector3 v) => $"[{F(v.X)},{F(v.Y)},{F(v.Z)}]";

	private static string Q(Quaternion q) => $"[{F(q.X)},{F(q.Y)},{F(q.Z)},{F(q.W)}]";
}
