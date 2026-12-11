using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The v2 hoist pose (HoistBodyPoseV2) and its motion (HoistBodyMotionV2), solved by the Fulton body solver on EFT's
/// player skeleton table as the plugin solves them: the body balanced with its centre of mass under the hook, the shins
/// and the slack left arm hanging toward the ground, a damped sway that settles, and a damped turn on the cable. These
/// check the physics and the geometry, not the looks: the pose is judged in game and in the preview renders.
/// </summary>
internal static class HoistBodyPoseV2Tests
{
	private const float Deg = MathF.PI / 180f;

	[RegressionTest]
	private static void TheV2BodyHangsWithItsCentreOfMassUnderTheHook()
	{
		HoistBalance balance = HoistBodyPoseV2.Balance();
		AssertEx.True(balance.IsValid, "the balance is found");
		AssertEx.True(balance.Pitch > 15f && balance.Pitch < 45f, $"it lies back a natural amount ({balance.Pitch:0.0} degrees)");
		AssertEx.True(MathF.Abs(balance.Roll) < 12f, $"it is hardly rolled ({balance.Roll:0.0} degrees)");
		foreach (float yaw in new[] { 0f, 90f, 217f })
		{
			(FultonBodyOutput output, Vector3 ring) = SolveStill(balance, yaw);
			Vector3 com = HoistBodyPoseV2.CenterOfMass(output) - ring;
			float off = MathF.Sqrt(com.X * com.X + com.Z * com.Z);
			AssertEx.True(off < 0.01f, $"yaw {yaw}: the centre of mass is under the ring ({off * 1000f:0} mm off)");
			AssertEx.True(com.Y < -0.2f, $"yaw {yaw}: and below it ({com.Y:0.000} m)");
		}
	}

	[RegressionTest]
	private static void TheV2BodyBalancesUnderTheLinkTheFitMovedOverArmour()
	{
		HoistBalance made = HoistBodyPoseV2.Balance();
		HoistBalance armour = HoistBodyPoseV2.Balance(new Vector3(0f, 0f, 0.09f));
		AssertEx.True(armour.IsValid, "the balance is found with the link moved");
		AssertEx.Near(0.09f, armour.LinkShift.Z, 1e-5f, "the balance keeps the link's shift");
		AssertEx.True(armour.Pitch > made.Pitch + 3f, $"a link further out lies the body further back ({made.Pitch:0.0} then {armour.Pitch:0.0})");
		(FultonBodyOutput output, Vector3 ring) = SolveStill(armour, 0f);
		Vector3 com = HoistBodyPoseV2.CenterOfMass(output) - ring;
		AssertEx.True(MathF.Sqrt(com.X * com.X + com.Z * com.Z) < 0.01f, "the centre of mass is under the moved ring");
		Vector3 ringOnSpine3 = output.WorldPosition[(int)FultonBone.Spine3] +
		                       Vector3.Transform(HoistBodyPoseV2.RingInSpine3For(armour), output.WorldRotation[(int)FultonBone.Spine3]);
		AssertEx.True(Vector3.Distance(ringOnSpine3, ring) < 0.002f, "the solver pins the moved ring on the hook");
		AssertEx.Equal(0f, HoistBodyPoseV2.ClampLinkShift(new Vector3(0.1f, 0.2f, -0.05f)).Z, "the link never goes back into the chest");
		AssertEx.Equal(HoistBodyPoseV2.MaxLinkShift, HoistBodyPoseV2.ClampLinkShift(new Vector3(0f, 0f, 1f)).Z, "and never further than its limit");
	}

	[RegressionTest]
	private static void TheV2LegsAndFreeArmHangWithWeight()
	{
		HoistBalance balance = HoistBodyPoseV2.Balance();
		(FultonBodyOutput o, _) = SolveStill(balance, 0f);
		foreach (bool left in new[] { true, false })
		{
			Vector3 hip = o.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LThigh1, left)];
			Vector3 knee = o.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LCalf, left)];
			Vector3 foot = o.WorldPosition[(int)FultonSkeleton.Side(FultonBone.LFoot, left)];
			float shin = MathF.Acos(Math.Clamp(-Vector3.Normalize(foot - knee).Y, -1f, 1f)) / Deg;
			float thigh = MathF.Acos(Math.Clamp(-Vector3.Normalize(knee - hip).Y, -1f, 1f)) / Deg;
			float bend = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(knee - hip), Vector3.Normalize(foot - knee)), -1f, 1f)) / Deg;
			AssertEx.True(shin < 15f, $"{(left ? "left" : "right")} shin hangs nearly straight down ({shin:0} degrees)");
			AssertEx.True(thigh > 35f && thigh < 75f, $"{(left ? "left" : "right")} thigh sits forward in its leg loop ({thigh:0} degrees)");
			AssertEx.True(bend >= HoistBodyPoseV2.KneeBendMin - 1f && bend <= HoistBodyPoseV2.KneeBendMax + 1f, $"knee bend {bend:0} degrees");
		}

		Vector3 shoulder = o.WorldPosition[(int)FultonBone.LUpperarm];
		Vector3 hand = o.WorldPosition[(int)FultonBone.LPalm];
		AssertEx.True(shoulder.Y - hand.Y > 0.4f, $"the left hand hangs below its shoulder ({shoulder.Y - hand.Y:0.00} m)");
		AssertEx.True(o.GripErrorRight < 0.03f, $"the right hand holds the hook ({o.GripErrorRight * 1000f:0} mm)");
		HoistHang hang = HoistBodyPoseV2.Hang(balance);
		AssertEx.True(hang.IsValid, "the take-up has a hang to lift to");
	}

	[RegressionTest]
	private static void TheV2SwayFollowsTheHookAndSettles()
	{
		HoistBalance balance = HoistBodyPoseV2.Balance();
		var motion = new HoistBodyMotionV2(balance, 0f);
		AssertEx.True(motion.SwayPeriod > 1.2f && motion.SwayPeriod < 3f, $"a body's own swing period ({motion.SwayPeriod:0.00} s)");
		float x = 0.3f, z = -0.18f, vx = 0f, vz = 0f;
		var top = new Vector3(0f, 6f, 0f);
		float early = 0f, late = 0f;
		const float dt = 1f / 60f;
		for (int f = 0; f < 60 * 20; f++)
		{
			HoistPolicy.StepSwing(ref x, ref z, ref vx, ref vz, 6f, dt);
			motion.Step(top + new Vector3(x, 0f, z), 0f, dt);
			float sway = MathF.Max(MathF.Abs(motion.Pitch), MathF.Abs(motion.Roll));
			AssertEx.True(float.IsFinite(sway) && sway < HoistBodyMotionV2.MaxSway, $"t {f * dt:0.00}: the sway stays inside its limit ({sway:0.0})");
			if (f < 60 * 4)
			{
				early = MathF.Max(early, sway);
			}
			else if (f > 60 * 16)
			{
				late = MathF.Max(late, sway);
			}
		}

		AssertEx.True(early > 1.5f, $"the swinging hook swings the body ({early:0.0} degrees)");
		AssertEx.True(late < early * 0.75f, $"and it settles ({early:0.0} then {late:0.0} degrees)");
		AssertEx.True(late < 4f, $"to a light idle sway ({late:0.0} degrees)");
	}

	[RegressionTest]
	private static void TheV2TurnFollowsTheLookOnADampedSpring()
	{
		HoistBalance balance = HoistBodyPoseV2.Balance();
		var motion = new HoistBodyMotionV2(balance, 0f);
		var hook = new Vector3(0f, 2f, 0f);
		const float dt = 1f / 60f;
		float most = 0f;
		for (int f = 0; f < 60 * 8; f++)
		{
			motion.Step(hook, 100f, dt);
			most = MathF.Max(most, HoistBodyPose.DeltaDegrees(0f, motion.Yaw));
		}

		float target = 100f - HoistBodyPose.FreeTurnDegrees;
		float now = HoistBodyPose.DeltaDegrees(0f, motion.Yaw);
		AssertEx.True(MathF.Abs(now - target) < HoistBodyMotionV2.IdleTurn + 1.5f, $"it turns to the look's edge ({now:0.0}, wanted {target:0.0})");
		AssertEx.True(most > target + 1f && most < target + 15f, $"overshooting a little on the way ({most:0.0})");
	}

	[RegressionTest]
	private static void TheV2MotionIgnoresBadFramesAndJumps()
	{
		var motion = new HoistBodyMotionV2(HoistBodyPoseV2.Balance(), 30f);
		motion.Step(new Vector3(0f, 2f, 0f), 30f, 1f / 60f);
		motion.Step(new Vector3(float.NaN, 2f, 0f), 30f, 1f / 60f);
		motion.Step(new Vector3(0f, 2f, 0f), float.NaN, 1f / 60f);
		motion.Step(new Vector3(0f, 2f, 0f), 30f, float.NaN);
		motion.Step(new Vector3(0f, 2f, 0f), 30f, -1f);
		motion.Step(new Vector3(40f, 2f, 0f), 30f, 1f / 60f); // moved, not swung
		motion.Step(new Vector3(40f, 2f, 0f), 30f, 1f / 60f);
		motion.SeeShoulder(new Vector3(float.NaN, 0f, 0f));
		AssertEx.True(float.IsFinite(motion.Yaw) && float.IsFinite(motion.Pitch) && float.IsFinite(motion.Roll), "no NaN gets in");
		AssertEx.True(MathF.Abs(motion.Pitch) < 1f && MathF.Abs(motion.Roll) < 1f, $"a jump is not a swing ({motion.Pitch:0.0}/{motion.Roll:0.0})");
	}

	private static (FultonBodyOutput, Vector3) SolveStill(HoistBalance balance, float yaw)
	{
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var motion = new HoistBodyMotionV2(balance, yaw);
		Vector3 hookTop = new(0.3f, 2f, -0.4f);
		Vector3 ring = HoistBodyPose.Ring(hookTop, Vector3.UnitY);
		float r = yaw * Deg;
		for (int pass = 0; pass < 2; pass++)
		{
			HoistBodyPoseV2.Fill(input, hookTop, Vector3.UnitY, motion, new Vector3(MathF.Sin(r), 0f, MathF.Cos(r)));
			input.TorsoWeight = input.LegWeight = input.ArmWeight = 1f;
			FultonBodySolver.Solve(input, output);
			motion.SettleHand(output.WorldPosition[(int)FultonBone.LUpperarm]);
		}

		return (output, ring);
	}
}
