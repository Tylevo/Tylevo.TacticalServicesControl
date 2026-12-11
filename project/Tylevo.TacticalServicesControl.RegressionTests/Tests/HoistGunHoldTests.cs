using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The v2 hoist gun hold (HoistGunHold): the right hand keeps the gun by its pistol grip, muzzle down at the side, and the
/// left hand holds the vest; the clip-on mirrored (the left hand takes the hook and clips it in, the right keeps the gun). Solved by the Fulton
/// body solver on EFT's player skeleton table as the plugin solves it. These check the geometry (the palm where the game's
/// hand marker wants it, the hands on what they hold, the gun clear of the body, the balance with the gun's weight), not the
/// looks: those are judged in game and in the preview renders.
/// </summary>
internal static class HoistGunHoldTests
{
	private const float Deg = MathF.PI / 180f;
	private const float Step = 1f / 120f;

	[RegressionTest]
	private static void AGripFromAPalmPutsThePalmThere()
	{
		HoistBalance balance = HoistBodyPoseV2.Balance(HoistHandHold.GunRight);
		foreach (float yaw in new[] { 0f, 120f })
		{
			FultonBodyOutput o = SolveStill(balance, yaw, out _);
			Quaternion spine3 = o.WorldRotation[(int)FultonBone.Spine3];
			Quaternion asked = Quaternion.Normalize(spine3 * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3)) * HoistGunHold.PalmInHarness());
			float off = Angle(asked, o.WorldRotation[(int)FultonBone.RPalm]);
			AssertEx.True(off < 1f, $"yaw {yaw}: the right palm turns as the gun's marker asks ({off:0.00} degrees off)");
		}

		// A world hold too: the inverse holds in any frame.
		Quaternion palm = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.4f, -0.9f, 0.3f));
		FultonGrip grip = FultonBodySolver.GripForPalm(new Vector3(0.1f, 1.2f, 0.3f), palm, false);
		FultonGrip again = FultonBodySolver.GripForPalm(grip.Position, palm, false);
		AssertEx.True(Angle(grip.Rotation, again.Rotation) < 1e-3f && grip.Valid, "the same palm gives the same grip");
	}

	[RegressionTest]
	private static void TheGunHoldBalancesWithTheGunsWeightUnderTheHook()
	{
		HoistBalance cable = HoistBodyPoseV2.Balance();
		HoistBalance gun = HoistBodyPoseV2.Balance(HoistHandHold.GunRight);
		AssertEx.True(gun.IsValid && gun.Hold == HoistHandHold.GunRight, "the balance with the gun is found and keeps the hold");
		AssertEx.Equal(HoistHandHold.CableRight, cable.Hold, "as made, the hands hold the cable");
		AssertEx.True(gun.Pitch > 15f && gun.Pitch < 45f && MathF.Abs(gun.Roll) < 12f,
			$"it lies back and rolls a natural amount ({gun.Pitch:0.0}, {gun.Roll:0.0} degrees)");
		AssertEx.Equal(HoistHandHold.GunRight, HoistBodyPoseV2.Balance(new Vector3(0f, 0f, 0.08f), HoistHandHold.GunRight).Hold,
			"the balance again over armour keeps the hold");
		foreach (float yaw in new[] { 0f, 90f, 217f })
		{
			FultonBodyOutput o = SolveStill(gun, yaw, out Vector3 ring);
			Vector3 com = HoistBodyPoseV2.CenterOfMass(o, HoistHandHold.GunRight) - ring;
			float off = MathF.Sqrt(com.X * com.X + com.Z * com.Z);
			AssertEx.True(off < 0.01f, $"yaw {yaw}: the centre of mass with the gun is under the ring ({off * 1000f:0} mm off)");
		}

		HoistHang hang = HoistBodyPoseV2.Hang(gun);
		AssertEx.True(hang.IsValid, "the take-up has a hang to lift to");
	}

	[RegressionTest]
	private static void TheLeftHandHoldsTheVestAndTheRightTheGun()
	{
		HoistBalance balance = HoistBodyPoseV2.Balance(HoistHandHold.GunRight);
		foreach (float yaw in new[] { 0f, 75f, 200f })
		{
			FultonBodyOutput o = SolveStill(balance, yaw, out _);
			AssertEx.True(o.GripErrorLeft < 0.01f, $"yaw {yaw}: the left hand is on the vest ({o.GripErrorLeft * 1000f:0} mm)");
			AssertEx.True(o.GripErrorRight < 0.01f, $"yaw {yaw}: the right hand is on the gun's grip ({o.GripErrorRight * 1000f:0} mm)");
			AssertEx.True(o.WristLeft < 45f && o.WristRight < 40f, $"yaw {yaw}: the wrists near straight ({o.WristLeft:0}/{o.WristRight:0} degrees)");
			AssertEx.True(o.ElbowLeft > 100f && o.ElbowLeft < 150f, $"yaw {yaw}: the left elbow bent to hold the chest ({o.ElbowLeft:0} degrees)");
			Vector3 eye = o.WorldPosition[(int)FultonBone.Head] + Vector3.Transform(FultonBodySolver.EyeInHeadBind, o.WorldRotation[(int)FultonBone.Head]);
			float handTop = MathF.Max(o.WorldPosition[(int)FultonBone.LPalm].Y, o.WorldPosition[(int)FultonBone.LForearm1].Y);
			AssertEx.True(eye.Y - handTop > 0.2f, $"yaw {yaw}: the left hand and forearm well below the eyes, the face clear ({(eye.Y - handTop) * 100f:0} cm)");
			AssertEx.True(o.WorldPosition[(int)FultonBone.LUpperarm].Y > o.WorldPosition[(int)FultonBone.LForearm1].Y + 0.1f,
				$"yaw {yaw}: the left elbow down at the side");
			AssertEx.True(o.ElbowRight > 30f && o.ElbowRight < 90f, $"yaw {yaw}: the right arm hangs, a little bent ({o.ElbowRight:0} degrees)");

			float r = yaw * Deg;
			var facing = new Vector3(MathF.Sin(r), 0f, MathF.Cos(r));
			var right = new Vector3(MathF.Cos(r), 0f, -MathF.Sin(r));
			HoistGunHold.Segment(o, out _, out Vector3 muzzle, out Vector3 butt);
			Vector3 barrel = Vector3.Normalize(muzzle - butt);
			float fromDown = MathF.Acos(Math.Clamp(-barrel.Y, -1f, 1f)) / Deg;
			AssertEx.True(fromDown > 25f && fromDown < 55f, $"yaw {yaw}: the muzzle down, a little forward ({fromDown:0} degrees from straight down)");
			AssertEx.True(Vector3.Dot(barrel, facing) > 0.2f && Vector3.Dot(barrel, right) > 0.1f, $"yaw {yaw}: forward and out to the right");
			Vector3 shoulder = o.WorldPosition[(int)FultonBone.RUpperarm];
			Vector3 fist = o.WorldPosition[(int)FultonBone.RPalm];
			AssertEx.True(shoulder.Y - fist.Y > 0.3f, $"yaw {yaw}: the gun hand well below the shoulder ({shoulder.Y - fist.Y:0.00} m)");
		}
	}

	[RegressionTest]
	private static void TheGunHangsClearOfTheBody()
	{
		HoistBalance balance = HoistBodyPoseV2.Balance(HoistHandHold.GunRight);
		FultonBodyOutput o = SolveStill(balance, 30f, out _);
		HoistGunHold.Segment(o, out _, out Vector3 muzzle, out Vector3 butt);
		Vector3 P(FultonBone b) => o.WorldPosition[(int)b];
		foreach ((string what, Vector3 a, Vector3 b, float clear) in new[]
		         {
			         ("the right thigh", P(FultonBone.RThigh1), P(FultonBone.RCalf), 0.12f),
			         ("the right shin", P(FultonBone.RCalf), P(FultonBone.RFoot), 0.15f),
			         ("the left thigh", P(FultonBone.LThigh1), P(FultonBone.LCalf), 0.2f),
			         ("the belly and chest", P(FultonBone.Pelvis), P(FultonBone.Spine3), 0.12f),
			         ("the right upper arm", P(FultonBone.RUpperarm), P(FultonBone.RForearm1), 0.08f),
			         ("the right forearm (the stock lies along its inside)", P(FultonBone.RForearm1), P(FultonBone.RPalm), 0.045f),
		         })
		{
			float d = SegmentToSegment(butt, muzzle, a, b);
			AssertEx.True(d > clear, $"the gun clears {what} ({d * 100f:0.0} cm between the lines, at least {clear * 100f:0} cm)");
		}
	}

	[RegressionTest]
	private static void TheClipOnIsMirroredWithTheGunHold()
	{
		var motion = new HoistBodyMotionV2(HoistBodyPoseV2.Balance(HoistHandHold.GunRight), 0f);
		Vector3 hookTop = new(0.1f, 1.5f, 0.4f);
		HoistClipOnTimings t = HoistClipOnTimings.Default;
		var input = new FultonBodyInput();
		HoistBodyPoseV2.Fill(input, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
		AssertEx.True(input.GripRight.Valid && input.HoldRightWeight == 0f, "the pose's right hand is on the gun's grip (a handle on the chest)");
		AssertEx.True(input.GripLeft.Valid && input.HoldLeftWeight == 0f, "the pose's left hand holds the vest (a handle on the chest)");
		FultonGrip vest = input.GripLeft;
		FultonGrip gunHandle = input.GripRight;
		FultonGrip hook = HoistGunHold.LeftHookGrip(hookTop, Vector3.UnitY, input.Body);

		HoistClipOn.ShapeGunHold(input, HoistClipOn.At(t.Reach * 0.5f, t), hook);
		AssertEx.True(input.TorsoWeight == 0f && input.LegWeight == 0f, "the body as EFT has it during the reach");
		AssertEx.True(input.ArmWeightLeft > 0f && input.ArmWeightLeft < 1f && input.ArmWeightRight == input.ArmWeightLeft,
			"the left arm reaches while the right lowers the gun");
		AssertEx.True(Vector3.Distance(input.HoldLeft.Position, hook.Position) < 1e-5f && input.HoldLeftWeight == 1f, "the left hand on the hook");
		AssertEx.True(Vector3.Distance(input.GripRight.Position, gunHandle.Position) < 1e-6f, "the right hand keeps the gun");
		AssertEx.True(Vector3.Distance(input.GripLeft.Position, vest.Position) < 1e-6f, "no hand goes to the link: the left pushes the hook in itself, then takes the vest");

		float last = 0f;
		for (float time = 0f; time <= t.Total + 0.1f; time += Step)
		{
			var frame = new FultonBodyInput();
			HoistBodyPoseV2.Fill(frame, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
			HoistClipOnFrame f = HoistClipOn.At(time, t);
			HoistClipOn.ShapeGunHold(frame, f, hook);
			AssertEx.True(MathF.Abs(frame.ArmWeightLeft - last) < 0.05f, $"t {time:0.000}: no step in the arms ({last:0.000} -> {frame.ArmWeightLeft:0.000})");
			last = frame.ArmWeightLeft;
			if (time < t.ClipEnd - 1e-4f)
			{
				AssertEx.Equal(0f, frame.TorsoWeight, $"t {time:0.000}: the body waits for the click");
			}
		}

		var settled = new FultonBodyInput();
		HoistBodyPoseV2.Fill(settled, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
		HoistClipOn.ShapeGunHold(settled, HoistClipOn.At(t.Total, t), hook);
		AssertEx.True(settled.TorsoWeight == 1f && settled.ArmWeightLeft == 1f && settled.ArmWeightRight == 1f, "in the pose once settled");
		AssertEx.True(settled.HoldLeftWeight == 0f && settled.GripLeft.Valid, "the left hand on the vest once settled");
		var clicking = new FultonBodyInput();
		HoistBodyPoseV2.Fill(clicking, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
		HoistClipOn.ShapeGunHold(clicking, HoistClipOn.At(t.ClipEnd - 0.01f, t), hook);
		AssertEx.True(clicking.HoldLeftWeight == 1f, "the left hand keeps the hook until it clicks in");

		// Standing (the body as EFT has it), the left hand reaches the hook where the crew swings it in.
		var reach = new FultonBodyInput();
		var output = new FultonBodyOutput();
		HoistBodyPoseV2.Fill(reach, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
		reach.Animated = null;
		Vector3 feet = Vector3.Zero;
		Vector3 spot = HoistClipOn.ReachSpot(feet, new Vector3(0.3f, 2.5f, 1.5f), Vector3.UnitZ);
		HoistClipOn.ShapeGunHold(reach, HoistClipOn.At(t.Reach + t.Grab, t), HoistGunHold.LeftHookGrip(spot, Vector3.UnitY, reach.Body));
		FultonBodySolver.Solve(reach, output);
		AssertEx.True(output.GripErrorRight < 0.02f, $"standing, the right hand holds the gun ({output.GripErrorRight * 1000f:0} mm)");
	}

	private static FultonBodyOutput SolveStill(HoistBalance balance, float yaw, out Vector3 ring)
	{
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var motion = new HoistBodyMotionV2(balance, yaw);
		Vector3 hookTop = new(0.3f, 2f, -0.4f);
		ring = HoistBodyPose.Ring(hookTop, Vector3.UnitY);
		float r = yaw * Deg;
		for (int pass = 0; pass < 2; pass++)
		{
			HoistBodyPoseV2.Fill(input, hookTop, Vector3.UnitY, motion, new Vector3(MathF.Sin(r), 0f, MathF.Cos(r)));
			input.TorsoWeight = input.LegWeight = input.ArmWeight = 1f;
			FultonBodySolver.Solve(input, output);
			motion.SettleHand(output.WorldPosition[(int)FultonBone.LUpperarm]);
		}

		return output;
	}

	private static float Angle(Quaternion a, Quaternion b) =>
		2f * MathF.Acos(Math.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))))) / Deg;

	private static float SegmentToSegment(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
	{
		float best = float.MaxValue;
		for (int i = 0; i <= 60; i++)
		{
			Vector3 p = Vector3.Lerp(a, b, i / 60f);
			Vector3 cd = d - c;
			float u = Math.Clamp(Vector3.Dot(p - c, cd) / MathF.Max(cd.LengthSquared(), 1e-9f), 0f, 1f);
			best = MathF.Min(best, Vector3.Distance(p, c + cd * u));
		}

		return best;
	}
}
