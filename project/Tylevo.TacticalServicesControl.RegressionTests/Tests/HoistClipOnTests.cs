using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The hoist clip-on (HoistClipOn): reach, grab, pull to the chest, clip in, settle, with no step in any weight, the body out of
/// the harness pose until the click, a let-go that hands the arms back, and the hook's path joined end to end.
/// </summary>
internal static class HoistClipOnTests
{
	private const float Step = 1f / 120f;

	[RegressionTest]
	private static void TheBeatsComeInOrderAndTheBodyWaitsForTheClick()
	{
		HoistClipOnTimings t = HoistClipOnTimings.Default;
		AssertEx.Near(HoistClipOn.ReachSeconds + HoistClipOn.GrabSeconds + HoistClipOn.PullSeconds + HoistClipOn.ClipSeconds, t.ClipEnd, 1e-5f);
		AssertEx.Near(t.ClipEnd + HoistClipOn.SettleSeconds, t.Total, 1e-5f);
		var seen = new List<HoistClipOnPhase>();
		for (float time = 0f; time <= t.Total + 0.1f; time += Step)
		{
			HoistClipOnFrame f = HoistClipOn.At(time, t);
			if (seen.Count == 0 || seen[^1] != f.Phase)
			{
				seen.Add(f.Phase);
			}

			if (time < t.ClipEnd - 1e-4f)
			{
				AssertEx.Equal(0f, f.Settle, $"t {time:0.000}: the body stays as EFT has it until the click");
				AssertEx.False(f.Clipped, $"t {time:0.000}: not clipped before the clip beat ends");
			}
		}

		AssertEx.SequenceEqual(new[] { HoistClipOnPhase.Reach, HoistClipOnPhase.Grab, HoistClipOnPhase.Pull, HoistClipOnPhase.Clip,
			HoistClipOnPhase.Settle, HoistClipOnPhase.Done }, seen, "reach, grab, pull, clip, settle, done");
		HoistClipOnFrame end = HoistClipOn.At(t.Total, t);
		AssertEx.True(end.Clipped && end.Settle >= 1f && end.RightArm >= 1f && end.LeftArm >= 1f, "all the way in at the end");
		HoistClipOnFrame start = HoistClipOn.At(0f, t);
		AssertEx.True(start.RightArm == 0f && start.LeftArm == 0f && start.HookIn == 0f, "nothing moved at the interaction");
	}

	[RegressionTest]
	private static void NoWeightStepsFromOneFrameToTheNext()
	{
		foreach (HoistClipOnTimings t in new[] { HoistClipOnTimings.Default, new HoistClipOnTimings(0.3f, 0.1f, 0.3f, 0.2f, 0.4f) })
		{
			// The steepest a smootherstep gets is 1.875 times its average: a weight moves at most that much over the shortest beat.
			float shortest = MathF.Min(MathF.Min(t.Reach, t.Grab), MathF.Min(MathF.Min(t.Pull, t.Clip), t.Settle));
			float most = 1.9f * Step / (shortest * HoistClipOn.LeftArmFrom) + 1e-3f;
			HoistClipOnFrame last = HoistClipOn.At(0f, t);
			for (float time = Step; time <= t.Total + 0.1f; time += Step)
			{
				HoistClipOnFrame f = HoistClipOn.At(time, t);
				foreach ((string name, float a, float b) in new[]
				         {
					         ("right arm", last.RightArm, f.RightArm), ("left arm", last.LeftArm, f.LeftArm), ("curl", last.RightCurl, f.RightCurl),
					         ("hook in", last.HookIn, f.HookIn), ("pull", last.Pull, f.Pull), ("push", last.Push, f.Push), ("settle", last.Settle, f.Settle),
				         })
				{
					AssertEx.True(MathF.Abs(b - a) <= most, $"t {time:0.000}: {name} steps {a:0.000} -> {b:0.000} (at most {most:0.000})");
				}

				last = f;
			}
		}
	}

	[RegressionTest]
	private static void LettingGoHandsTheArmsBackSmoothly()
	{
		HoistClipOnTimings t = HoistClipOnTimings.Default;
		HoistClipOnFrame at = HoistClipOn.At(t.Reach + t.Grab + t.Pull * 0.8f, t);
		HoistClipOnFrame first = HoistClipOn.LetGo(0f, at);
		AssertEx.Near(at.RightArm, first.RightArm, 1e-5f, "no jump when the hand lets go");
		AssertEx.Near(at.LeftArm, first.LeftArm, 1e-5f);
		AssertEx.Equal(HoistClipOnPhase.LetGo, first.Phase);
		HoistClipOnFrame done = HoistClipOn.LetGo(HoistClipOn.LetGoSeconds + 0.01f, at);
		AssertEx.Equal(HoistClipOnPhase.Done, done.Phase);
		AssertEx.True(done.RightArm == 0f && done.LeftArm == 0f && done.Settle == 0f && !done.Clipped, "EFT has the arms again, nothing attached");
		AssertEx.Equal(HoistClipOnPhase.Done, HoistClipOn.LetGo(float.NaN, at).Phase, "a bad clock ends the let-go");
	}

	[RegressionTest]
	private static void TheHooksPathIsJoinedEndToEnd()
	{
		var feet = new Vector3(2f, 0f, 3f);
		var hanging = new Vector3(3.2f, 1.25f, 3f);
		Vector3 reach = HoistClipOn.ReachSpot(feet, hanging, Vector3.UnitZ);
		AssertEx.Near(HoistClipOn.ReachOut, new Vector2(reach.X - feet.X, reach.Z - feet.Z).Length(), 1e-4f, "the hand takes it at arm's length");
		AssertEx.True(reach.X > feet.X, "toward where the hook hangs");
		AssertEx.Near(HoistClipOn.ReachHookTopHeight, reach.Y - feet.Y, 1e-4f);
		var link = new Vector3(2.05f, 1.6f, 3.25f);
		AssertEx.True(Vector3.Distance(HoistClipOn.PullPath(reach, link, 0f), reach) < 1e-5f, "the pull starts where the reach ended");
		AssertEx.True(Vector3.Distance(HoistClipOn.PullPath(reach, link, 1f), link) < 1e-5f, "and ends at the link");
		AssertEx.True(HoistClipOn.PullPath(reach, link, 0.5f).Y > (reach.Y + link.Y) * 0.5f, "lifted in on a bow");
		AssertEx.True(Vector3.Distance(HoistClipOn.Pushed(link, feet + Vector3.UnitY, 0f), link) < 1e-5f, "the push starts at the link");
		AssertEx.Near(HoistClipOn.PushDepth, Vector3.Distance(HoistClipOn.Pushed(link, feet + Vector3.UnitY, 1f), link), 1e-4f);
		Vector3 over = HoistClipOn.ReachSpot(feet, new Vector3(2f, 1.2f, 3f), new Vector3(0f, 0f, -1f));
		AssertEx.True(over.Z < feet.Z, "a hook right over the player is taken in front, along the facing");
	}

	[RegressionTest]
	private static void EachHandHasItsOwnWeight()
	{
		var input = new FultonBodyInput();
		var output = new FultonBodyOutput();
		var motion = new HoistBodyMotionV2(HoistBodyPoseV2.Balance(), 0f);
		Vector3 hookTop = new(0.2f, 1.6f, 0.5f);
		HoistBodyPoseV2.Fill(input, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
		input.Animated = null;
		input.TorsoWeight = input.LegWeight = 0f;
		input.ArmWeight = 1f;
		input.ArmWeightLeft = 0f;
		input.ArmWeightRight = 1f;
		FultonBodySolver.Solve(input, output);
		var bind = new FultonBodyOutput();
		var still = new FultonBodyInput { Body = input.Body, TorsoWeight = 0f, LegWeight = 0f, ArmWeight = 0f, RingTarget = input.RingTarget,
			RingInSpine3 = input.RingInSpine3, Key = input.Key };
		FultonBodySolver.Solve(still, bind);
		foreach (FultonBone bone in new[] { FultonBone.LUpperarm, FultonBone.LForearm1, FultonBone.LPalm })
		{
			float d = 1f - MathF.Abs(Quaternion.Dot(output.Local[(int)bone], bind.Local[(int)bone]));
			AssertEx.True(d < 1e-4f, $"{bone}: the left arm with weight 0 is left as it was");
		}

		AssertEx.True(output.GripErrorRight < 0.05f, $"while the right hand reaches the hook ({output.GripErrorRight * 1000f:0} mm)");
		Assert(float.IsNaN(new FultonBodyInput().ArmWeightLeft) && float.IsNaN(new FultonBodyInput().ArmWeightRight),
			"unset, each arm takes the one arm weight (the Fulton ride and the original take-up are unchanged)");
	}

	[RegressionTest]
	private static void ShapeHoldsTheBodyAndHandsOverToThePose()
	{
		var input = new FultonBodyInput();
		var motion = new HoistBodyMotionV2(HoistBodyPoseV2.Balance(), 0f);
		Vector3 hookTop = new(0.1f, 1.5f, 0.4f);
		HoistBodyPoseV2.Fill(input, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
		FultonGrip hook = HoistBodyPoseV2.HookGrip(hookTop, Vector3.UnitY, input.Body);
		FultonGrip link = HoistClipOn.LinkGrip(HoistBodyPoseV2.RingInHarness);
		HoistClipOnTimings t = HoistClipOnTimings.Default;
		HoistClipOn.Shape(input, HoistClipOn.At(t.Reach * 0.5f, t), hook, link);
		AssertEx.True(input.TorsoWeight == 0f && input.LegWeight == 0f, "the body as EFT has it during the reach");
		AssertEx.True(input.ArmWeightLeft == 0f && input.ArmWeightRight > 0f && input.ArmWeightRight < 1f, "only the right arm comes up");
		AssertEx.True(Vector3.Distance(input.HoldRight.Position, hook.Position) < 1e-5f, "on the hook");
		AssertEx.True(input.GripLeft.Valid, "the left hand's target is the link");

		var settled = new FultonBodyInput();
		HoistBodyPoseV2.Fill(settled, hookTop, Vector3.UnitY, motion, Vector3.UnitZ);
		FultonGrip poseRight = settled.HoldRight;
		HoistClipOn.Shape(settled, HoistClipOn.At(t.Total, t), hook, link);
		AssertEx.True(settled.TorsoWeight == 1f && settled.LegWeight == 1f, "in the pose once settled");
		AssertEx.True(Vector3.Distance(settled.HoldRight.Position, poseRight.Position) < 1e-5f, "the right hand where the pose holds it");
	}

	[RegressionTest]
	private static void TheTimingsAreInOnePlaceAndInTheSettings()
	{
		string settings = File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "SamSWAT.FireSupport", "PluginSettings.cs"));
		foreach (string beat in new[] { "ReachSeconds", "GrabSeconds", "PullSeconds", "ClipSeconds", "SettleSeconds" })
		{
			AssertEx.Contains($"HoistClipOn.{beat}", settings, $"the setting's default is HoistClipOn.{beat}");
		}

		AssertEx.Contains("\"Hoist clip-on timing\"", settings);
		var odd = new HoistClipOnTimings(float.NaN, -1f, 99f, 0f, float.PositiveInfinity);
		AssertEx.Near(HoistClipOn.ReachSeconds, odd.Reach, 1e-6f, "a bad value falls back to the default");
		AssertEx.Near(HoistClipOn.MinBeatSeconds, odd.Grab, 1e-6f);
		AssertEx.Near(HoistClipOn.MaxBeatSeconds, odd.Pull, 1e-6f);
		AssertEx.True(odd.Total <= HoistClipOn.MaxSeconds, "never longer than the hold allows for");

		string point = File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "SamSWAT.FireSupport", "Unity", "Hoist", "HoistExtractionPoint.cs"));
		AssertEx.Contains("PluginSettings.HoistClipOnReach?.Value ?? HoistClipOn.ReachSeconds", point);
		AssertEx.Contains("HoistPlayerControl.TakeCancel()", point, "a move key or jump lets go before the click");
		AssertEx.Contains("ReleaseRider(true, _clipRoot, \"the player let go of the hook\");", point);
		string control = File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "SamSWAT.FireSupport", "Unity", "Hoist", "HoistPlayerControl.cs"));
		AssertEx.Contains("s_moveReleased", control, "a key held from before the clip-on does not let go");
	}

	private static void Assert(bool condition, string message) => AssertEx.True(condition, message);
}
