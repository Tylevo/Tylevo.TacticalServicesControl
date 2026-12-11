using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The hoist rider's harnessed pose (HoistBodyPose), solved by the Fulton body solver on EFT's
/// player skeleton table, as the plugin solves it each frame: the ring on the hook, the body lying
/// back, the legs forward with the knees bent, the right hand round the hook's neck and the left on
/// the left lifting strap, the head to the look, and the body turning on the cable only past the
/// head's range. These check geometry, not looks: the pose is judged in game.
/// </summary>
internal static class HoistBodyPoseTests
{
	private const float Deg = MathF.PI / 180f;
	private static readonly float[] Leans = { 0f, 10f, HoistBodyPose.DefaultLean, 30f, HoistBodyPose.MaxLean };
	private static readonly float[] Yaws = { 0f, 90f, 217f };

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

		foreach ((FultonBone left, FultonBone right) in new[]
		         {
			         (FultonBone.LUpperarm, FultonBone.RUpperarm), (FultonBone.LPalm, FultonBone.RPalm), (FultonBone.LCalf, FultonBone.RCalf),
			         (FultonBone.LToe, FultonBone.RToe),
		         })
		{
			Vector3 l = FultonSkeleton.BindPosition(left);
			Vector3 r = FultonSkeleton.BindPosition(right);
			AssertEx.True(MathF.Abs(l.X + r.X) < 0.01f && MathF.Abs(l.Y - r.Y) < 0.01f && MathF.Abs(l.Z - r.Z) < 0.01f,
				$"{FultonSkeleton.Name(left)} {l} mirrors {FultonSkeleton.Name(right)} {r}");
			AssertEx.True(l.X < 0f, $"{FultonSkeleton.Name(left)} is on the left");
		}

		// The soles under the foot and toe bones, from the bind pose standing on the ground.
		AssertEx.Near(FultonSkeleton.BindPosition(FultonBone.LFoot).Y, HoistBodyPose.FootToSole, 0.025f, "foot bone above the sole");
		AssertEx.Near(FultonSkeleton.BindPosition(FultonBone.LToe).Y, HoistBodyPose.ToeToSole, 0.015f, "toe bone above the sole");
	}

	[RegressionTest]
	private static void TheRingHangsOnTheHookTheRightHandHoldsTheHookAndTheLeftItsStrap()
	{
		foreach (float lean in Leans)
		{
			foreach (float yaw in Yaws)
			{
				Vector3 hookTop = new(3f, 40f, -7f);
				Vector3 up = Vector3.Normalize(new Vector3(0.05f, 1f, -0.03f));
				FultonBodyOutput output = Solve(hookTop, up, yaw, lean, Forward(yaw, -10f), out FultonBodyInput input);
				string at = $"lean {lean}, yaw {yaw}";
				AssertEx.True(Vector3.Distance(Ring(output), HoistBodyPose.Ring(hookTop, up)) < 0.001f, $"{at}: the harness ring is on the hook");
				AssertEx.True(output.GripErrorLeft < 0.01f && output.GripErrorRight < 0.01f,
					$"{at}: the fists close on the strap and the hook ({output.GripErrorLeft * 1000f:0}/{output.GripErrorRight * 1000f:0} mm off)");
				AssertEx.True(output.ElbowLeft > 20f && output.ElbowLeft < 140f && output.ElbowRight > 20f && output.ElbowRight < 140f,
					$"{at}: the elbows are bent, never locked or folded flat ({output.ElbowLeft:0}/{output.ElbowRight:0})");

				// The right hand round the hook's neck, the cable's line through the fist, thumb and index finger on top.
				Vector3 right = Fist(output, false);
				float off = Vector3.Distance(right, ClosestOnCable(hookTop, up, right));
				AssertEx.True(off < 0.012f, $"{at}: the right fist is on the cable's line ({off * 1000f:0} mm)");
				float above = Vector3.Dot(right - hookTop, up);
				AssertEx.True(above > -0.07f && above < 0f, $"{at}: the right hand holds the hook just under its top ({above:0.000} m)");
				float index = Vector3.Dot(output.WorldPosition[(int)FultonSkeleton.Digit(false, 2, 1)], up);
				float little = Vector3.Dot(output.WorldPosition[(int)FultonSkeleton.Digit(false, 5, 1)], up);
				AssertEx.True(index > little + 0.03f, $"{at}: the right hand's index finger is on top");

				// The left hand on the left lifting strap, from its D-ring toward the link.
				AssertLeftHandOnStrap(output, HoistBodyPose.LeftRiserSeat, at);
				AssertEx.Equal(input.HoldLeftWeight, 0f);
				AssertEx.Equal(input.HoldRightWeight, 1f);
			}
		}
	}

	[RegressionTest]
	private static void TheLeftHandFollowsItsStrapWhereTheFitMovesItsRing()
	{
		foreach (Vector3 moved in new[] { new Vector3(-0.025f, 0.01f, 0.04f), new Vector3(0.02f, -0.01f, -0.025f) })
		{
			Vector3 seat = HoistBodyPose.LeftRiserSeat + moved;
			var input = new FultonBodyInput();
			HoistBodyPose.Fill(input, new Vector3(0f, 10f, 0f), Vector3.UnitY, 0f, HoistBodyPose.DefaultLean, Forward(0f, -10f), seat);
			var output = new FultonBodyOutput();
			FultonBodySolver.Solve(input, output);
			AssertEx.True(output.GripErrorLeft < 0.01f, $"ring moved {moved}: the left fist closes on its strap ({output.GripErrorLeft * 1000f:0} mm off)");
			AssertLeftHandOnStrap(output, seat, $"ring moved {moved}");
		}
	}

	[RegressionTest]
	private static void TheBodyLiesBackAndTheLegsHangForwardWithTheKneesBent()
	{
		foreach (float lean in Leans)
		{
			foreach (float yaw in Yaws)
			{
				Vector3 facing = Forward(yaw, 0f);
				FultonBodyOutput output = Solve(new Vector3(0f, 10f, 0f), Vector3.UnitY, yaw, lean, Forward(yaw, -10f), out _);
				string at = $"lean {lean}, yaw {yaw}";
				// The trunk from the pelvis to the neck: back from upright by about the lean (the spine's own curl adds a little).
				Vector3 trunk = Vector3.Normalize(output.WorldPosition[(int)FultonBone.Neck] - output.PelvisPosition);
				float back = MathF.Atan2(-Vector3.Dot(trunk, facing), trunk.Y) / Deg;
				AssertEx.True(back > lean - 4f && back < lean + 14f, $"{at}: the trunk lies back {back:0.0} degrees");
				foreach (bool left in new[] { true, false })
				{
					Vector3 hip = output.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LThigh1, left)];
					Vector3 knee = output.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LCalf, left)];
					Vector3 ankle = output.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LFoot, left)];
					AssertEx.True(Vector3.Dot(knee - hip, facing) > 0.12f && knee.Y < hip.Y - 0.15f, $"{at}: the {(left ? "left" : "right")} knee is forward and below the hip");
					AssertEx.True(ankle.Y < knee.Y - 0.3f, $"{at}: the {(left ? "left" : "right")} shin hangs down from the knee");
					float bend = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(knee - hip), Vector3.Normalize(ankle - knee)), -1f, 1f)) / Deg;
					float asked = left ? HoistBodyPose.KneeBendLeft : HoistBodyPose.KneeBendRight;
					AssertEx.True(MathF.Abs(bend - asked) < 6f, $"{at}: the {(left ? "left" : "right")} knee is bent {bend:0} degrees (asked {asked:0})");
				}

				AssertEx.True(output.Eye.Y > Ring(output).Y + 0.05f, $"{at}: the eyes are above the ring");
			}
		}
	}

	[RegressionTest]
	private static void TheEyesStayClearOfTheCableAndTheHands()
	{
		foreach (float lean in Leans)
		{
			foreach (float pitch in new[] { 30f, 0f, -30f, -60f })
			{
				Vector3 hookTop = new(0f, 10f, 0f);
				FultonBodyOutput output = Solve(hookTop, Vector3.UnitY, 0f, lean, Forward(0f, pitch), out _);
				string at = $"lean {lean}, look {pitch}";
				Vector3 onCable = ClosestOnCable(hookTop, Vector3.UnitY, output.Eye);
				AssertEx.True(Vector3.Distance(onCable, output.Eye) > 0.2f, $"{at}: the cable passes {Vector3.Distance(onCable, output.Eye):0.00} m from the eye");
				AssertEx.True(Vector3.Distance(Fist(output, true), output.Eye) > 0.15f && Vector3.Distance(Fist(output, false), output.Eye) > 0.15f,
					$"{at}: the fists stay clear of the eyes");
				AssertEx.True(Vector3.Dot(onCable - output.Eye, Forward(0f, 0f)) > 0.15f, $"{at}: the cable is in front of the face");
			}
		}
	}

	[RegressionTest]
	private static void TheHeadTurnsToTheLookAndLookingStraightDownIsReached()
	{
		Vector3 hookTop = new(0f, 10f, 0f);
		foreach (float lean in Leans)
		{
			// Within the neck's range the view keeps the player's look.
			foreach (Vector3 look in new[] { Forward(0f, 0f), Forward(40f, -20f), Forward(-60f, 10f), Forward(0f, -89f) })
			{
				FultonBodyOutput output = Solve(hookTop, Vector3.UnitY, 0f, lean, look, out _);
				AssertEx.False(output.LookLimited, $"lean {lean}: a look of {look} is reached");
				AssertEx.True(Vector3.Dot(output.Look, Vector3.Normalize(look)) > 0.9999f, $"lean {lean}: the view keeps the look");
				AssertEx.True(output.HeadPitch >= -FultonBodySolver.HeadPitchDownLimit - 0.01f && output.HeadPitch <= FultonBodySolver.HeadPitchUpLimit + 0.01f,
					$"lean {lean}: head pitch {output.HeadPitch:0}");
			}

			// Straight behind is past the range (the body turns on the cable first: FollowYaw).
			FultonBodyOutput behind = Solve(hookTop, Vector3.UnitY, 0f, lean, Forward(180f, 0f), out _);
			AssertEx.True(behind.LookLimited, $"lean {lean}: a look straight behind is held at the range");
		}
	}

	[RegressionTest]
	private static void TheBodyTurnsOnTheCableOnlyPastTheHeadsRange()
	{
		AssertEx.Near(10f, HoistBodyPose.FollowYaw(10f, 10f + HoistBodyPose.FreeTurnDegrees - 1f, 0.1f), 1e-4f, "within the free range the body stays");
		AssertEx.Near(10f, HoistBodyPose.FollowYaw(10f, 10f - HoistBodyPose.FreeTurnDegrees + 1f, 0.1f), 1e-4f, "either side");
		float turned = HoistBodyPose.FollowYaw(0f, 120f, 0.1f);
		AssertEx.True(turned > 0f && turned < 120f - HoistBodyPose.FreeTurnDegrees, $"past it the body turns toward the look, never past the range's edge ({turned:0.0})");
		AssertEx.True(turned <= HoistBodyPose.MaxTurnSpeed * 0.1f + 1e-3f, "never faster than the top speed");
		float wrapped = HoistBodyPose.FollowYaw(350f, 80f, 0.1f);
		AssertEx.True(wrapped > 350f || wrapped < 80f - HoistBodyPose.FreeTurnDegrees, $"the short way round across north ({wrapped:0.0})");
		AssertEx.True(HoistBodyPose.FollowYaw(350f, 80f, 0.1f) is >= 0f and < 360f, "kept in 0..360");
		AssertEx.Near(-10f, HoistBodyPose.DeltaDegrees(5f, 355f), 1e-4f);
		AssertEx.Near(180f, HoistBodyPose.DeltaDegrees(0f, 180f), 1e-4f);

		// The same whatever the frame rate (no top-speed limit reached).
		float yaw60 = 0f;
		for (int i = 0; i < 60; i++)
		{
			yaw60 = HoistBodyPose.FollowYaw(yaw60, 90f, 1f / 60f);
		}

		float yaw30 = 0f;
		for (int i = 0; i < 30; i++)
		{
			yaw30 = HoistBodyPose.FollowYaw(yaw30, 90f, 1f / 30f);
		}

		AssertEx.Near(yaw60, yaw30, 0.5f, "one second at 60 or 30 frames a second");
		AssertEx.True(yaw60 > 90f - HoistBodyPose.FreeTurnDegrees - 3f, $"a second later the look is about back in range ({yaw60:0.0})");
		AssertEx.Near(42f, HoistBodyPose.FollowYaw(float.NaN, 42f, 0.1f), 1e-4f, "no facing yet: the look's");
		AssertEx.Near(42f, HoistBodyPose.FollowYaw(42f, float.NaN, 0.1f), 1e-4f, "no look: it stays");
	}

	[RegressionTest]
	private static void TheTakeUpLiftsTheFeetJustOffTheGroundUnderThePelvis()
	{
		foreach (float lean in Leans)
		{
			HoistHang hang = HoistBodyPose.Hang(lean);
			AssertEx.True(hang.IsValid && hang.RingAboveSoles > 1.0f && hang.RingAboveSoles < 1.6f, $"lean {lean}: the ring hangs {hang.RingAboveSoles:0.00} m above the soles");
			foreach (float yaw in Yaws)
			{
				Vector3 feet = new(12f, 3f, -4f);
				Vector3 ring = HoistBodyPose.RingOverFeet(feet, yaw, hang);
				AssertEx.True(Vector3.Distance(HoistBodyPose.FeetUnderRing(ring, yaw, hang), feet) < 1e-4f, "the feet under the ring are where they were");
				Vector3 hookTop = ring + Vector3.UnitY * HoistBodyPose.RingBelowHookTop;
				FultonBodyOutput output = Solve(hookTop, Vector3.UnitY, yaw, lean, Forward(yaw, -20f), out _);
				float sole = float.PositiveInfinity;
				foreach (bool left in new[] { true, false })
				{
					sole = MathF.Min(sole, output.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LFoot, left)].Y - HoistBodyPose.FootToSole);
					sole = MathF.Min(sole, output.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LToe, left)].Y - HoistBodyPose.ToeToSole);
				}

				AssertEx.Near(feet.Y + HoistBodyPose.SoleClearance, sole, 0.002f, $"lean {lean}, yaw {yaw}: the soles just clear the ground");
				Vector3 pelvis = output.PelvisPosition;
				AssertEx.True(new Vector2(pelvis.X - feet.X, pelvis.Z - feet.Z).Length() < 0.02f, $"lean {lean}, yaw {yaw}: the pelvis is over the feet");
			}
		}
	}

	[RegressionTest]
	private static void NothingIsPosedAtNoWeightAndTheSolveIsDeterministic()
	{
		var animated = new Quaternion[FultonSkeleton.Count];
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			animated[i] = FultonSkeleton.LocalRotation((FultonBone)i);
		}

		animated[0] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f) * FultonSkeleton.BindRotation(FultonBone.Pelvis);
		var input = new FultonBodyInput();
		HoistBodyPose.Fill(input, new Vector3(1f, 2f, 3f), Vector3.UnitY, 40f, HoistBodyPose.DefaultLean, Forward(40f, 0f));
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
			AssertEx.True(float.IsFinite(a.WorldPosition[i].X + a.WorldPosition[i].Y + a.WorldPosition[i].Z), "every bone has a place");
		}

		// A bad yaw or lean from the settings never gives a broken body.
		HoistBodyPose.Fill(input, new Vector3(1f, 2f, 3f), Vector3.Zero, float.NaN, float.PositiveInfinity, Vector3.Zero);
		FultonBodySolver.Solve(input, a);
		AssertEx.True(float.IsFinite(a.Eye.X + a.Eye.Y + a.Eye.Z), "the pose stands with a bad yaw, lean and cable");
	}

	private static FultonBodyOutput Solve(Vector3 hookTop, Vector3 up, float yaw, float lean, Vector3 look, out FultonBodyInput input)
	{
		input = new FultonBodyInput();
		HoistBodyPose.Fill(input, hookTop, up, yaw, lean, look);
		var output = new FultonBodyOutput();
		FultonBodySolver.Solve(input, output);
		return output;
	}

	private static Vector3 Ring(FultonBodyOutput output) =>
		output.WorldPosition[(int)FultonBone.Spine3] + Vector3.Transform(HoistBodyPose.RingInSpine3, output.WorldRotation[(int)FultonBone.Spine3]);

	private static Vector3 Fist(FultonBodyOutput output, bool left)
	{
		FultonBone palm = FultonSkeleton.Side(FultonBone.LPalm, left);
		return output.WorldPosition[(int)palm] + Vector3.Transform(FultonBodySolver.GripCentreInPalm(left), output.WorldRotation[(int)palm]);
	}

	/// <summary>The left fist on the left lifting strap from <paramref name="seat"/> to the link (harness frame, carried on the posed chest).</summary>
	private static void AssertLeftHandOnStrap(FultonBodyOutput output, Vector3 seat, string at)
	{
		Vector3 spine3 = output.WorldPosition[(int)FultonBone.Spine3];
		Quaternion turn = output.WorldRotation[(int)FultonBone.Spine3];
		Vector3 a = spine3 + Vector3.Transform(HoistBodyPose.InSpine3(seat), turn);
		Vector3 b = spine3 + Vector3.Transform(HoistBodyPose.InSpine3(HoistBodyPose.LeftRiserEnd), turn);
		Vector3 fist = Fist(output, true);
		float along = Vector3.Dot(fist - a, b - a) / (b - a).LengthSquared();
		float off = Vector3.Distance(fist, a + (b - a) * Math.Clamp(along, 0f, 1f));
		AssertEx.True(off < 0.012f, $"{at}: the left fist is on its strap ({off * 1000f:0} mm)");
		AssertEx.True(along > 0.25f && along < 0.55f, $"{at}: the left hand holds the strap {along:0.00} of the way from its D-ring");
	}

	private static Vector3 ClosestOnCable(Vector3 hookTop, Vector3 up, Vector3 point)
	{
		Vector3 u = Vector3.Normalize(up);
		return hookTop + u * Vector3.Dot(point - hookTop, u);
	}

	/// <summary>A unit look along Unity's yaw (degrees, 0 along +Z, 90 along +X), pitched up by <paramref name="pitch"/> degrees.</summary>
	private static Vector3 Forward(float yaw, float pitch) =>
		new(MathF.Sin(yaw * Deg) * MathF.Cos(pitch * Deg), MathF.Sin(pitch * Deg), MathF.Cos(yaw * Deg) * MathF.Cos(pitch * Deg));
}
