using System.Numerics;
using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Round 15, with the animator's files: the two sides no longer move as one pose and its mirror image (the left a couple of
/// frames behind the right through the snatch, each hand re-gripping on its own rhythm on the tow, the shoulders, elbows and
/// feet held a little differently, the legs hanging their own ways), and while waiting for the catch the body stands braced
/// over its feet instead of in EFT's own half crouch, the ride's pose taking over from that stance as the line goes taut.
/// </summary>
internal static class FultonRound15Tests
{
	private const float Taut = 0.62f;
	private const float LiftOff = 0.7f;
	private const float Tow = 5f;

	[RegressionTest]
	private static void TheTwoSidesAreNotMirrorImages()
	{
		// Before the taut each side is the brace held its own way; nothing jumps at the taut.
		AssertKey(FultonBodyKeys.Sided(FultonBodyKeys.Brace, true), FultonBodyKeys.SideAt(Taut - 0.001f, Taut, LiftOff, Tow, true), "the left braced its own way");
		AssertKey(FultonBodyKeys.Sided(FultonBodyKeys.Brace, false), FultonBodyKeys.SideAt(Taut - 0.001f, Taut, LiftOff, Tow, false), "the right braced its own way");
		AssertKey(FultonBodyKeys.Sided(FultonBodyKeys.Brace, true), FultonBodyKeys.SideAt(Taut + 0.001f, Taut, LiftOff, Tow, true), "the left at the taut");

		// The right shoulder and hand take the jolt a couple of frames before the left.
		float half = Taut + FultonBodyKeys.SideLagSeconds * 0.5f;
		FultonBodyKey left = FultonBodyKeys.SideAt(half, Taut, LiftOff, Tow, true);
		FultonBodyKey right = FultonBodyKeys.SideAt(half, Taut, LiftOff, Tow, false);
		AssertEx.True(right.FingerCurl < FultonBodyKeys.Brace.FingerCurl - 1e-3f, $"the right grip has moved ({right.FingerCurl:0.000})");
		AssertEx.Near(FultonBodyKeys.Brace.FingerCurl, left.FingerCurl, 1e-5f, "the left not yet");
		AssertEx.True(FultonBodyKeys.SideLagSeconds >= 1.5f / 60f && FultonBodyKeys.SideLagSeconds <= 0.05f, "a couple of frames: felt, not a stutter");

		// On the tow the sides hang differently: the feet, the shoulders, the elbows.
		FultonBodyKey towLeft = FultonBodyKeys.SideAt(4f, Taut, LiftOff, Tow, true);
		FultonBodyKey towRight = FultonBodyKeys.SideAt(4f, Taut, LiftOff, Tow, false);
		AssertEx.True(towLeft.FootPoint - towRight.FootPoint > 6f, $"the left foot pointed more than the right ({towLeft.FootPoint:0.0} and {towRight.FootPoint:0.0})");
		AssertEx.True(towLeft.ToeCurl < towRight.ToeCurl, "its toes curled less");
		AssertEx.True(towLeft.ClavicleRaise > towRight.ClavicleRaise + 1f, "the left shoulder higher");
		AssertEx.True(towLeft.ElbowOut > towRight.ElbowOut + 0.05f, "the left elbow further out");
		AssertEx.True(MathF.Abs(FultonBodyKeys.LeftShoulderRaise) < 2f && MathF.Abs(FultonBodyKeys.RightShoulderRaise) < 2f, "a touch, not a shrug");

		// Each hand eases and re-tightens on its own: the dips do not come together, and both hands have them.
		int either = 0;
		int both = 0;
		float lowestLeft = 1f;
		float lowestRight = 1f;
		for (float t = Taut + 2f; t < Taut + 60f; t += 0.02f)
		{
			float a = FultonBodyKeys.Regrip(t - Taut, 1);
			float b = FultonBodyKeys.Regrip(t - Taut, 2);
			either += a > 0.25f || b > 0.25f ? 1 : 0;
			both += a > 0.25f && b > 0.25f ? 1 : 0;
			lowestLeft = MathF.Min(lowestLeft, FultonBodyKeys.SideAt(t, Taut, LiftOff, Tow, true).FingerCurl);
			lowestRight = MathF.Min(lowestRight, FultonBodyKeys.SideAt(t, Taut, LiftOff, Tow, false).FingerCurl);
			AssertEx.True(a >= 0f && a <= 1f && b >= 0f && b <= 1f, "never past the re-grip's depth");
		}

		AssertEx.True(both < either * 0.4f, $"the hands re-grip at their own moments ({both} of {either} samples together)");
		AssertEx.True(lowestLeft < 0.95f && lowestRight < 0.95f, $"both hands ease off now and then ({lowestLeft:0.00}, {lowestRight:0.00})");

		// As smooth as the ride's poses must be (3 degrees, a tenth of a grip a frame), each side.
		foreach (bool side in new[] { true, false })
		{
			FultonBodyKey previous = FultonBodyKeys.SideAt(0f, Taut, LiftOff, Tow, side);
			for (float t = 1f / 60f; t < Tow + 12f; t += 1f / 60f)
			{
				FultonBodyKey key = FultonBodyKeys.SideAt(t, Taut, LiftOff, Tow, side);
				float angles = new[]
				{
					key.ClavicleRaise - previous.ClavicleRaise, key.ClavicleForward - previous.ClavicleForward, key.FootPoint - previous.FootPoint,
					key.ToeCurl - previous.ToeCurl,
				}.Max(MathF.Abs);
				float shares = new[] { key.FingerCurl - previous.FingerCurl, key.ThumbWrap - previous.ThumbWrap, key.ElbowOut - previous.ElbowOut }.Max(MathF.Abs);
				AssertEx.True(angles < 3f && shares < 0.1f, $"{(side ? "left" : "right")} t={t:0.00}: smooth ({angles:0.00} degrees, {shares:0.000} a frame)");
				previous = key;
			}
		}

		// The solver poses each side's shoulder, arm, hand, leg and foot from its own key, the torso from the key.
		var input = new FultonBodyInput { Key = FultonBodyKeys.Tow };
		var mirrored = new FultonBodyOutput();
		FultonBodySolver.Solve(input, mirrored);
		input.KeyLeft = towLeft;
		input.KeyRight = towRight;
		var sided = new FultonBodyOutput();
		FultonBodySolver.Solve(input, sided);
		AssertEx.True(Degrees(mirrored.Local[(int)FultonBone.LFoot], sided.Local[(int)FultonBone.LFoot]) > 2f, "the left foot from its own key");
		AssertEx.True(Degrees(mirrored.Local[(int)FultonBone.RCollarbone], sided.Local[(int)FultonBone.RCollarbone]) > 0.5f, "the right shoulder from its own key");
		AssertEx.True(Degrees(mirrored.Local[(int)FultonBone.Spine2], sided.Local[(int)FultonBone.Spine2]) < 1e-3f, "the torso from the key");

		// The rig: each side its own on the ride and at the brace; the lab's poses and the suit-up as authored.
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		AssertEx.Contains("_input.KeyLeft = FultonBodyKeys.SideAt(_time, _plan.TautTime, _plan.LiftOffTime, _plan.TowSeconds, true);", rig);
		AssertEx.Contains("_input.KeyRight = FultonBodyKeys.SideAt(_time, _plan.TautTime, _plan.LiftOffTime, _plan.TowSeconds, false);", rig);
		AssertEx.Contains("_input.KeyLeft = FultonBodyKeys.Sided(key, true);", rig, "the brace and the clip-in held each side's way");
		string lab = FultonWindAndWinchTests.Between(rig, "if (_frozen != null)", "else if (_bodyRunning)");
		AssertEx.Contains("_input.KeyLeft = null;", lab, "the lab's authored poses mirrored");
		string donning = FultonWindAndWinchTests.Between(rig, "private void ApplyDonning()", "private Vector3 DonWorld(");
		AssertEx.Contains("_input.KeyLeft = null;", donning, "the suit-up's own hands");
		AssertEx.Contains("_input.KeyRight = null;", donning);
	}

	[RegressionTest]
	private static void TheLegsHangTheirOwnWays()
	{
		AssertEx.True(FultonDangle.HoldKneeBend(true) - FultonDangle.HoldKneeBend(false) > 8f, "the left knee drawn up more than the right");
		AssertEx.True(FultonDangle.HoldThighForward(true) - FultonDangle.HoldThighForward(false) > 4f, "and its thigh further forward");
		AssertEx.Near(25f, 0.5f * (FultonDangle.HoldKneeBend(true) + FultonDangle.HoldKneeBend(false)), 1.5f, "about the old hold between them");
		AssertEx.Near(15f, 0.5f * (FultonDangle.HoldThighForward(true) + FultonDangle.HoldThighForward(false)), 1.5f);

		// On the ride the legs stream their own ways: once the snatch is over (the tow and the winch) the left knee is bent more than the right.
		FultonFlightPlan plan = FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults);
		FultonDanglePlan dangle = FultonDangle.Plan(plan, FultonAirframe.Neptune, Vector3.Zero, -Vector3.UnitZ);
		float sumLeft = 0f;
		float sumRight = 0f;
		int n = 0;
		for (float t = dangle.LiftOffTime + 1.5f; t < dangle.Duration - 0.5f; t += 0.1f)
		{
			FultonDanglePose pose = dangle.Sample(t);
			sumLeft += Bend(pose[FultonDangleJoint.HipLeft], pose[FultonDangleJoint.KneeLeft], pose[FultonDangleJoint.AnkleLeft]);
			sumRight += Bend(pose[FultonDangleJoint.HipRight], pose[FultonDangleJoint.KneeRight], pose[FultonDangleJoint.AnkleRight]);
			n++;
		}

		AssertEx.True(n > 10, $"a tow to look at (lift-off {dangle.LiftOffTime:0.00} s, the tow to {plan.Tuning.TowSeconds:0.00} s, the ride {dangle.Duration:0.00} s)");
		AssertEx.True(sumLeft / n - sumRight / n > 5f, $"the left knee bent more on the line ({sumLeft / n:0.0} and {sumRight / n:0.0} degrees on average)");
	}

	[RegressionTest]
	private static void TheBraceStandsBracedOverItsFeet()
	{
		Quaternion facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f);
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, facing);
		Vector3 right = Vector3.Transform(Vector3.UnitX, facing);
		// The feet where the bind pose has them, turned to the facing, on ground anywhere.
		Vector3 Place(Vector3 p) => Vector3.Transform(p, facing) + new Vector3(3f, 0.2f, -1f);
		Vector3 footLeft = Place(FultonSkeleton.BindPosition(FultonBone.LFoot));
		Vector3 footRight = Place(FultonSkeleton.BindPosition(FultonBone.RFoot));
		Vector3 standing = Place(FultonSkeleton.BindPosition(FultonBone.Pelvis));
		var input = new FultonBodyInput
		{
			Key = FultonBodyKeys.Brace,
			KeyLeft = FultonBodyKeys.Sided(FultonBodyKeys.Brace, true),
			KeyRight = FultonBodyKeys.Sided(FultonBodyKeys.Brace, false),
			Look = Vector3.Normalize(forward + 0.4f * Vector3.UnitY),
			RingInSpine3 = new Vector3(0f, 0.04f, 0.16f),
		};
		FultonBraceStance.Fill(input, facing, footLeft, footRight, standing, 1f);
		var output = new FultonBodyOutput();
		FultonBodySolver.Solve(input, output);

		// The feet stay where they are, the soles flat.
		AssertEx.True(Vector3.Distance(output.WorldPosition[(int)FultonBone.LFoot], footLeft) < 0.005f, "the left foot planted");
		AssertEx.True(Vector3.Distance(output.WorldPosition[(int)FultonBone.RFoot], footRight) < 0.005f, "the right foot planted");
		Quaternion flat = facing * FultonSkeleton.BindRotation(FultonBone.LFoot);
		AssertEx.True(Degrees(flat, output.WorldRotation[(int)FultonBone.LFoot]) < 0.5f, "the sole flat");

		// The knees bent, forward of the legs' line and a little out.
		foreach (bool left in new[] { true, false })
		{
			Vector3 hip = output.WorldPosition[(int)(left ? FultonBone.LThigh1 : FultonBone.RThigh1)];
			Vector3 knee = output.WorldPosition[(int)(left ? FultonBone.LCalf : FultonBone.RCalf)];
			Vector3 ankle = output.WorldPosition[(int)(left ? FultonBone.LFoot : FultonBone.RFoot)];
			float bend = Bend(hip, knee, ankle);
			AssertEx.True(bend > 30f && bend < 65f, $"{(left ? "left" : "right")} knee bent {bend:0} degrees");
			Vector3 offLine = knee - (hip + ankle) * 0.5f;
			AssertEx.True(Vector3.Dot(offLine, forward) > 0.04f, "the knee forward of the leg's line");
			AssertEx.True(Vector3.Dot(offLine, right) * (left ? -1f : 1f) > 0.005f, "and a little out");
		}

		// The hips sat back and down: the drop below the straight stand, behind the feet's middle; the back rounded over them.
		Vector3 pelvis = output.WorldPosition[(int)FultonBone.Pelvis];
		Vector3 middle = (footLeft + footRight) * 0.5f;
		AssertEx.Near(FultonBraceStance.HipDrop, standing.Y - pelvis.Y, 1e-3f, "down");
		AssertEx.Near(-FultonBraceStance.HipBack, Vector3.Dot(pelvis - middle, forward), 1e-3f, "back");
		float lean = Vector3.Dot(output.WorldPosition[(int)FultonBone.Spine3] - pelvis, forward);
		float leanBind = Vector3.Dot(FultonSkeleton.BindPosition(FultonBone.Spine3) - FultonSkeleton.BindPosition(FultonBone.Pelvis), Vector3.UnitZ);
		AssertEx.True(lean - leanBind > 0.06f, $"the chest forward over the hips ({lean * 100f:0.0} cm, standing straight {leanBind * 100f:0.0})");
		AssertEx.True(FultonBraceStance.StandingHipHeight > 0.8f && FultonBraceStance.StandingHipHeight < 1.1f, $"a person's hips ({FultonBraceStance.StandingHipHeight:0.00} m)");

		// It comes in over a moment from the brace, smoothly.
		AssertEx.Near(0f, FultonBraceStance.WeightAt(0f), 1e-6f);
		AssertEx.Near(1f, FultonBraceStance.WeightAt(FultonBraceStance.InSeconds), 1e-6f);
		AssertEx.Near(0f, FultonBraceStance.WeightAt(float.NaN), 1e-6f, "a broken time poses nothing");
		float worst = 0f;
		for (float t = 0f; t < FultonBraceStance.InSeconds; t += 1f / 60f)
		{
			worst = MathF.Max(worst, FultonBraceStance.WeightAt(t + 1f / 60f) - FultonBraceStance.WeightAt(t));
		}

		AssertEx.True(worst < 0.05f, $"no more than {worst:0.000} of it a frame");

		// The handover: the ride's pose blended from the stance, at no weight yet, is the stance (bone for bone).
		var stance = new Quaternion[FultonSkeleton.Count];
		Array.Copy(output.Local, stance, FultonSkeleton.Count);
		int s3 = (int)FultonBone.Spine3;
		Vector3 ring = output.WorldPosition[s3] + Vector3.Transform(input.RingInSpine3, output.WorldRotation[s3]);
		var ride = new FultonBodyInput
		{
			Body = facing,
			Key = FultonBodyKeys.Snatch,
			RingTarget = ring,
			RingInSpine3 = input.RingInSpine3,
			Look = input.Look,
			Animated = stance,
			TorsoWeight = 0f,
			LegWeight = 0f,
			ArmWeight = 0f,
		};
		var handed = new FultonBodyOutput();
		FultonBodySolver.Solve(ride, handed);
		float drift = 0f;
		for (int i = 0; i < FultonSkeleton.Count; i++)
		{
			drift = MathF.Max(drift, Vector3.Distance(handed.WorldPosition[i], output.WorldPosition[i]));
		}

		AssertEx.True(drift < 1e-3f, $"no jump as the ride's pose takes over ({drift * 1000f:0.00} mm)");

		// The rig: the stance from the brace until the ride's pose has the body, with its setting; the ride's pose from it.
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		string apply = FultonWindAndWinchTests.Between(rig, "private void Apply()", "private void MeasureEye(");
		AssertEx.Contains("bool beforeRide = !_bodyRunning || _time <= _plan.TautTime + FultonDangle.BlendInSeconds;", apply, "never at the end of the ride");
		AssertEx.Contains("float stand = _armsRunning && beforeRide && (FultonSettings.BraceStance?.Value ?? true)", apply);
		AssertEx.Contains("? FultonBraceStance.WeightAt(Time.time - _armsStart) * fade", apply, "in from the brace, out with the arms on a miss");
		AssertEx.Contains("FultonBraceStance.Fill(_input, facing, ToN(_bones[(int)FultonBone.LFoot].position), ToN(_bones[(int)FultonBone.RFoot].position),", apply,
			"over EFT's own feet");
		FultonWindAndWinchTests.AssertBefore(apply, "FultonBraceStance.Fill(", "_input.Animated = _stanceLocal;");
		FultonWindAndWinchTests.AssertBefore(apply, "_input.Animated = _stanceLocal;", "_input.RingTarget = ToN(RingTarget(spine3, pelvis, body));",
			"the ride's pose blends from the stance");
		string ringTarget = FultonWindAndWinchTests.Between(rig, "private Vector3 RingTarget(Transform spine3, Transform pelvis, float body)", "private void Write(float arms)");
		AssertEx.Contains("live = _stanceRing;", ringTarget, "the chest ring from where the stance has it");
		AssertEx.Contains("FultonSkeleton.PlacesToPose(_livePlaces, _ribcageTurn, body, arms, body, _places);", apply, "without the stance, as before");
		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("BraceStance = config.Bind(Section, \"Braced stance\", true,", settings, "on, and can be turned off");
	}

	private static float Bend(Vector3 root, Vector3 middle, Vector3 end) =>
		MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(middle - root), Vector3.Normalize(end - middle)), -1f, 1f)) * (180f / MathF.PI);

	private static float Degrees(Quaternion a, Quaternion b) =>
		2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))), 0f, 1f)) * (180f / MathF.PI);

	private static void AssertKey(FultonBodyKey expected, FultonBodyKey actual, string what)
	{
		AssertEx.Near(expected.ClavicleRaise, actual.ClavicleRaise, 1e-4f, what);
		AssertEx.Near(expected.ClavicleForward, actual.ClavicleForward, 1e-4f, what);
		AssertEx.Near(expected.FingerCurl, actual.FingerCurl, 1e-4f, what);
		AssertEx.Near(expected.ThumbWrap, actual.ThumbWrap, 1e-4f, what);
		AssertEx.Near(expected.ElbowOut, actual.ElbowOut, 1e-4f, what);
		AssertEx.Near(expected.FootPoint, actual.FootPoint, 1e-4f, what);
		AssertEx.Near(expected.ToeCurl, actual.ToeCurl, 1e-4f, what);
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);
}
