using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.Json;

namespace Tylevo.TacticalServicesControl.RegressionTests.Tests;

/// <summary>
/// Round 23 (2026-10-26, "a full rigged animation for interacting with the pull handle and clipping"): two new motions at
/// the kit, posed by the suit-up's rig: the launch pull (the player squats at the arming panel and yanks the red T-handle
/// out; the kit launches half a second later, and waits for it) and the clip-in (after the suit-up the player takes the
/// clip on their side off the can with the right hand and clicks it into the D-ring). Each solved here as the plugin and
/// plan-export --motion solve it, on the shipped kit and harness.
/// </summary>
internal static class FultonRound23Tests
{
	private const string PayloadPath = "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/fulton_props.json";
	private const float MaxElbow = 150f;
	private const float KitRadius = 0.21f;
	private const float KitRim = 0.62f;
	private const float Step = 1f / 60f;

	/// <summary>One moment of a standing motion solved as FultonDangleRig.ApplyDonning solves it, in the motion's frame.</summary>
	private sealed class Moment
	{
		public readonly FultonDonFrame Frame = new();
		public readonly FultonBodyInput Input = new();
		public readonly FultonBodyOutput Output = new();
		public Vector3 At;
		public Quaternion Turn = Quaternion.Identity;
		public FultonMotionBody Body;
		public FultonGrip Left;
		public FultonGrip Right;
		public Vector3 Look;
	}

	/// <summary>
	/// The body without the arms (to place the harness as the motion has it), then twice with the hands on what they hold and
	/// the head turned to what it looks at, then once more: FultonDangleRig.ApplyDonning and MotionExport, on the bind pose.
	/// </summary>
	private static Moment Solve(FultonStandingMotion motion, FultonMotionKit kit, FultonDonHarness don, float time, Moment? into = null)
	{
		Moment m = into ?? new Moment();
		motion.Sample(time, kit, m.Frame);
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
		m.Body = FultonMotionBody.From(m.Output.WorldPosition);
		input.ArmWeight = f.Weight;
		input.HoldLeftWeight = 1f;
		input.HoldRightWeight = 1f;
		Hands(m);
		for (int pass = 0; pass < 2; pass++)
		{
			m.Look = motion.LookDirection(f, don, m.At, m.Turn, eye, Vector3.UnitZ, m.Body, kit);
			input.Look = m.Look;
			FultonBodySolver.Solve(input, m.Output);
			eye = m.Output.Eye;
			Place(m);
			Hands(m);
		}

		FultonBodySolver.Solve(input, m.Output);
		Place(m);
		return m;

		void Hands(Moment s)
		{
			s.Left = motion.HandAt(s.Frame, true, don, s.At, s.Turn, s.Body, kit);
			s.Right = motion.HandAt(s.Frame, false, don, s.At, s.Turn, s.Body, kit);
			s.Input.HoldLeft = s.Left;
			s.Input.HoldRight = s.Right;
		}

		void Place(Moment s)
		{
			Vector3 spine3 = s.Output.WorldPosition[(int)FultonBone.Spine3];
			Quaternion worn = Quaternion.Normalize(s.Output.WorldRotation[(int)FultonBone.Spine3] * Quaternion.Conjugate(FultonSkeleton.BindRotation(FultonBone.Spine3)));
			switch (motion.Harness)
			{
				case FultonMotionHarness.Worn:
					s.At = spine3;
					s.Turn = worn;
					return;
				case FultonMotionHarness.Packed:
					FultonDonning.PackedPlacement(don.Fit, out Vector3 inKit, out Quaternion turnInKit);
					s.At = kit.Point(inKit);
					s.Turn = kit.Rotation(turnInKit);
					return;
				default:
					FultonDonning.HeldPlacement(s.Frame, don.Fit, out Vector3 heldAt, out Quaternion heldTurn);
					s.At = Vector3.Lerp(heldAt, spine3, s.Frame.Worn);
					s.Turn = Quaternion.Normalize(Quaternion.Slerp(heldTurn, worn, s.Frame.Worn));
					return;
			}
		}
	}

	/// <summary>The kit level ahead of the spot as the suit-up has it, its launch handle and the clip on <paramref name="side"/> from the shipped anchors.</summary>
	private static FultonMotionKit Kit(float side)
	{
		FultonMotionKit kit = FultonMotionKit.Level(side);
		using JsonDocument doc = Payload();
		JsonElement anchors = doc.RootElement.GetProperty("assets").GetProperty("Kit").GetProperty("anchors");
		kit.HandleGrip = Vec(anchors.GetProperty("LaunchGrip").GetProperty("position"));
		JsonElement rest = anchors.GetProperty($"ClipRest{(side >= 0f ? 3 : 2)}");
		kit.ClipRest = Vec(rest.GetProperty("position"));
		kit.ClipRestTurn = Rot(rest.GetProperty("rotation"));
		return kit;
	}

	private static FultonDonHarness Harness() => FultonSuitUpTests.Load(FultonHarnessFit.None).Don;

	private static IEnumerable<float> Times(float duration)
	{
		int n = (int)MathF.Floor(duration / Step);
		for (int k = 0; k <= n; k++)
		{
			yield return k * Step;
		}
	}

	private static float Flat(Vector3 p, Vector3 axis) => MathF.Sqrt((p.X - axis.X) * (p.X - axis.X) + (p.Z - axis.Z) * (p.Z - axis.Z));

	/// <summary>
	/// The pull: the right fist on the T-bar from the grab to the let-go (the bar coming out with it), the left on its thigh;
	/// no elbow past an arm's range; the knees and the feet clear of the can as the body squats to the panel; the handle out
	/// its full way at the arming and staying out; the eyes on the handle, then the mouth, then up after the balloon.
	/// </summary>
	[RegressionTest]
	private static void ThePullTakesTheHandleAndYanksItOut()
	{
		var pull = new FultonLaunchPull();
		FultonMotionKit kit = Kit(1f);
		FultonDonHarness don = Harness();
		AssertEx.Near(-0.271f, kit.HandleGrip.X, 0.003f, "the shipped T-bar where the hand takes it");
		var m = new Moment();
		float worst = 0f, worstAt = 0f, elbow = 0f, knee = float.MaxValue, foot = float.MaxValue, lastOut = 0f;
		float lookUp = -1f;
		foreach (float t in Times(FultonLaunchPull.Seconds))
		{
			Solve(pull, kit, don, t, m);
			float held = MathF.Max(m.Output.GripErrorLeft, m.Output.GripErrorRight);
			if (m.Frame.Weight >= 0.999f && t >= pull.GripsCountFrom && held > worst)
			{
				worst = held;
				worstAt = t;
			}

			elbow = MathF.Max(elbow, MathF.Max(m.Output.ElbowLeft, m.Output.ElbowRight));
			foreach (FultonBone b in new[] { FultonBone.LCalf, FultonBone.RCalf })
			{
				knee = MathF.Min(knee, Flat(m.Output.WorldPosition[(int)b], kit.Ground));
			}

			foreach (FultonBone b in new[] { FultonBone.LFoot, FultonBone.RFoot, FultonBone.LToe, FultonBone.RToe })
			{
				foot = MathF.Min(foot, Flat(m.Output.WorldPosition[(int)b], kit.Ground));
			}

			float handle = FultonLaunchPull.HandleOutAt(t);
			AssertEx.True(handle >= lastOut - 1e-6f, $"the handle only comes out ({handle:0.000} m at {t:0.00} s)");
			lastOut = handle;
			if (t >= FultonLaunchPull.LaunchAfter + 0.4f && lookUp < 0f)
			{
				lookUp = m.Look.Y;
			}

			if (t >= FultonLaunchPull.GrabAt && t < FultonLaunchPull.LetGoAt)
			{
				AssertEx.Equal(FultonDonHold.LaunchHandle, m.Frame.HoldRight, $"the right hand on the handle at {t:0.00} s");
				Vector3 bar = FultonLaunchPull.HandleAt(kit, m.Frame.HandlePull);
				AssertEx.True(Vector3.Distance(m.Right.Position, bar) < 1e-4f, "the grip on the bar where it is, out with it");
			}
		}

		Console.WriteLine($"     the pull: the hands within {worst * 1000f:0} mm of what they hold once held (at {worstAt:0.00} s), elbows at most {elbow:0} degrees, " +
		                  $"the knees {knee - KitRadius:0.00} m and the feet {foot - KitRadius:0.00} m off the can's wall, looking up {MathF.Asin(lookUp) * 180f / MathF.PI:0} degrees after the bang");
		AssertEx.True(worst <= 0.005f, $"the hands on the handle and the thigh ({worst * 1000f:0} mm at {worstAt:0.00} s)");
		AssertEx.True(elbow <= MaxElbow, $"no elbow past {MaxElbow:0} degrees ({elbow:0})");
		AssertEx.True(knee > KitRadius + 0.05f, $"the knees clear of the can ({knee - KitRadius:0.000} m)");
		AssertEx.True(foot > KitRadius + 0.05f, $"the feet clear of the can ({foot - KitRadius:0.000} m)");
		AssertEx.Near(FultonLaunchPull.PullOut, FultonLaunchPull.HandleOutAt(FultonLaunchPull.ArmedAt), 1e-5f, "out its full way at the arming");
		AssertEx.Near(FultonLaunchPull.PullOut, FultonLaunchPull.HandleOutAt(FultonLaunchPull.Seconds + 5f), 1e-5f, "and left out on its cable");
		AssertEx.Equal(0f, FultonLaunchPull.HandleOutAt(FultonLaunchPull.YankFrom - 0.01f), "not before the yank");
		AssertEx.Near(FultonLaunchPull.ArmedAt + FultonLaunchPull.HissSeconds, FultonLaunchPull.LaunchAfter, 1e-6f, "the bang a hiss after the arming");
		AssertEx.True(FultonLaunchPull.HissSeconds <= FultonAudioMath.HissSeconds, "the hiss is the end of the kit's own");
		AssertEx.True(lookUp > 0.3f, $"the eyes go up after the balloon ({lookUp:0.00})");
		AssertEx.Equal(FultonMotionHarness.Packed, pull.Harness, "the harness still in the kit");
		AssertEx.Near(FultonLaunchPullPolicy.SuitUpFrom(0f), pull.Duration - FultonLaunchPull.OutSeconds, 0.02f,
			"at full weight until the suit-up can follow it straight on, and handing back from then");
	}

	/// <summary>
	/// The clip-in on either side: the right hand takes the carabiner off the wall (reaching across for the one on the left),
	/// within a few millimetres once held; it leaves the can where it hangs, comes up outside the wall until it is over the
	/// rim, is pushed into its seat in the D-ring at the click, tugged twice down its length and left there.
	/// </summary>
	[RegressionTest]
	private static void TheClipInTakesTheClipOnYourSideToTheRing()
	{
		FultonDonHarness don = Harness();
		AssertEx.True(don.ClipSeat.Position.LengthSquared() > 0.01f, "the shipped harness's carabiner seat");
		foreach (float side in new[] { 1f, -1f })
		{
			var clip = new FultonClipMotion();
			FultonMotionKit kit = Kit(side);
			AssertEx.Equal(side, kit.ClipSide, "the clip on that side of the body");
			var m = new Moment();
			float worst = 0f, worstAt = 0f, elbow = 0f, deepest = 0f;
			foreach (float t in Times(FultonClipMotion.Seconds))
			{
				Solve(clip, kit, don, t, m);
				float held = MathF.Max(m.Output.GripErrorLeft, m.Output.GripErrorRight);
				if (m.Frame.Weight >= 0.999f && t >= clip.GripsCountFrom && held > worst)
				{
					worst = held;
					worstAt = t;
				}

				elbow = MathF.Max(elbow, MathF.Max(m.Output.ElbowLeft, m.Output.ElbowRight));
				FultonClipPlace place = clip.ClipAt(t, don, m.At, m.Turn, kit, out Vector3 at, out Quaternion turn);
				Vector3 seat = m.At + Vector3.Transform(don.ClipSeat.Position, m.Turn);
				if (t <= FultonClipMotion.TakeAt)
				{
					AssertEx.Equal(FultonClipPlace.OnKit, place, "on the can until it is taken");
					AssertEx.True(Vector3.Distance(at, kit.Point(kit.ClipRest)) < 1e-5f, "where it hangs");
					continue;
				}

				AssertEx.Equal(t < FultonClipMotion.HandleAt ? FultonDonHold.Carabiner : FultonDonHold.Grip, m.Frame.HoldRight,
					$"the right hand on the carabiner, then back on its handle, at {t:0.00} s");
				if (t < FultonClipMotion.BeforeRingAt)
				{
					// Up outside the wall: never inside the can's wall below its rim.
					Vector3 top = at + Vector3.Transform(new Vector3(0f, 0.12f, 0f), turn);
					foreach (Vector3 p in new[] { at, top })
					{
						AssertEx.True(Flat(p, kit.Ground) >= KitRadius - 0.003f || p.Y >= KitRim + 0.01f,
							$"outside the can at {t:0.00} s ({Flat(p, kit.Ground):0.000} m out, {p.Y:0.00} m up)");
					}
				}

				if (t >= FultonClipMotion.ClickAt)
				{
					AssertEx.True(place is FultonClipPlace.Carried or FultonClipPlace.Seated, "in the ring from the click");
					deepest = MathF.Max(deepest, Vector3.Distance(at, seat));
					if (t >= FultonClipMotion.LetGoAt)
					{
						AssertEx.Equal(FultonClipPlace.Seated, place, "let go in the ring");
						AssertEx.True(Vector3.Distance(at, seat) < 1e-4f, "seated");
					}
				}
			}

			Console.WriteLine($"     the clip-in on the {(side > 0f ? "right" : "left")} (clip {(side > 0f ? 3 : 2)}): the hands within {worst * 1000f:0} mm once held (at {worstAt:0.00} s), " +
			                  $"elbows at most {elbow:0} degrees, tugged {deepest * 1000f:0} mm down its length");
			AssertEx.True(worst <= 0.008f, $"the hands on the carabiner and the handle ({worst * 1000f:0} mm at {worstAt:0.00} s)");
			AssertEx.True(elbow <= MaxElbow, $"no elbow past {MaxElbow:0} degrees ({elbow:0})");
			AssertEx.Near(FultonClipMotion.TugDepth * 1.2f, deepest, 0.002f, "the second tug the deeper");
			FultonClipMotion.CarabinerAt(FultonClipMotion.ClickAt, don, Vector3.Zero, Quaternion.Identity, kit, out Vector3 clicked, out _);
			AssertEx.True(Vector3.Distance(clicked, don.ClipSeat.Position) < 1e-4f, "in its seat at the click");
		}
	}

	/// <summary>
	/// One motion straight into the next (the pull into the suit-up, the suit-up into the clip-in): at the switch the body,
	/// the hands and the eyes are where the one before left them, at full weight, and they go on to the next without a jump.
	/// </summary>
	[RegressionTest]
	private static void TheMotionsChainWithoutAJump()
	{
		FultonDonHarness don = Harness();
		FultonMotionKit kit = Kit(1f);
		var cases = new (string Name, FultonStandingMotion From, float At, FultonStandingMotion Next)[]
		{
			("the pull into the suit-up", new FultonLaunchPull(), FultonLaunchPullPolicy.SuitUpFrom(0f), FultonStandingMotion.SuitUp),
			("the suit-up into the clip-in", FultonStandingMotion.SuitUp, FultonClipInPolicy.FromSuitUpAt, new FultonClipMotion()),
		};
		foreach ((string name, FultonStandingMotion from, float at, FultonStandingMotion next) in cases)
		{
			Moment before = Solve(from, kit, don, at);
			var chain = new FultonMotionChain(from, at, next);
			Moment start = Solve(chain, kit, don, 0f);
			AssertEx.Equal(1f, start.Frame.Weight, $"{name}: the body stays posed");
			AssertEx.True(Vector3.Distance(before.Frame.Pelvis, start.Frame.Pelvis) < 1e-4f, $"{name}: the pelvis where it was");
			AssertEx.True(Vector3.Distance(before.Left.Position, start.Left.Position) < 1e-4f && Vector3.Distance(before.Right.Position, start.Right.Position) < 1e-4f,
				$"{name}: the hands where they were");
			float pelvisStep = 0f, handStep = 0f;
			var last = Solve(chain, kit, don, 0f);
			var now = new Moment();
			foreach (float t in Times(FultonDonning.InSeconds + 0.1f).Skip(1))
			{
				Solve(chain, kit, don, t, now);
				AssertEx.Equal(1f, MathF.Min(1f, now.Frame.Weight + 1e-6f), $"{name}: at full weight at {t:0.00} s");
				pelvisStep = MathF.Max(pelvisStep, Vector3.Distance(now.Output.PelvisPosition, last.Output.PelvisPosition));
				foreach (FultonBone palm in new[] { FultonBone.LPalm, FultonBone.RPalm })
				{
					handStep = MathF.Max(handStep, Vector3.Distance(now.Output.WorldPosition[(int)palm], last.Output.WorldPosition[(int)palm]));
				}
				(last, now) = (now, last);
			}

			Console.WriteLine($"     {name}: from {at:0.00} s, at most {pelvisStep * 1000f:0} mm of the pelvis and {handStep * 1000f:0} mm of a hand a frame over the hand-over");
			AssertEx.True(pelvisStep < 0.01f, $"{name}: the pelvis goes on smoothly ({pelvisStep * 1000f:0} mm a frame)");
			// A reach (as quick as the suit-up's own from EFT's pose), not a jump: under 3 m/s at 60 frames a second.
			AssertEx.True(handStep < 0.05f, $"{name}: the hands go on smoothly ({handStep * 1000f:0} mm a frame)");
		}
	}

	/// <summary>
	/// The kit waits for the pull: the player is taken for it no earlier than lets the launch come at the kit's own time
	/// (never before it, whatever Kit deploy seconds is), until the kit would launch by itself; it launches the pull's
	/// LaunchAfter after the pull starts, never so late the balloon is not up two seconds before the brace; and the suit-up
	/// follows it, straight on, in the default timing.
	/// </summary>
	[RegressionTest]
	private static void TheLaunchWaitsForThePull()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		float brace = d.KitDeploySeconds + d.BalloonRiseSeconds + d.AircraftApproachSeconds - d.BraceLeadSeconds;
		for (float kit = FultonTimingPolicy.MinKitDeploySeconds; kit <= FultonTimingPolicy.MaxKitDeploySeconds; kit += 0.5f)
		{
			float earliest = FultonLaunchPullPolicy.EarliestTake(kit);
			for (float taken = earliest; taken < kit; taken += 0.25f)
			{
				for (float lead = FultonSuitUpPolicy.MinLeadSeconds; lead <= FultonSuitUpPolicy.MaxSlideSeconds; lead += 0.35f)
				{
					AssertEx.True(FultonLaunchPullPolicy.LaunchAfter(taken + lead) >= kit - 1e-4f, $"never before the kit's own time (kit {kit:0.0} s, taken at {taken:0.00} s)");
				}
			}
		}

		float prompt = 0.1f + FultonSuitUpPolicy.MinLeadSeconds;
		float launch = FultonLaunchPullPolicy.LaunchAfter(prompt);
		Console.WriteLine($"     the default timing: taken at 0.10 s, the pull from {prompt:0.00} s, the launch at {launch:0.00} s (by itself at {d.KitDeploySeconds:0.00} s), " +
		                  $"the suit-up from {FultonLaunchPullPolicy.SuitUpFrom(prompt):0.00} s, the latest launch {FultonLaunchPullPolicy.LatestLaunch(brace, d.BalloonRiseSeconds):0.00} s");
		AssertEx.Near(prompt + FultonLaunchPull.ArmedAt + FultonLaunchPull.HissSeconds, launch, 1e-5f, "after the pull");
		AssertEx.True(FultonLaunchPullPolicy.Fits(0.1f, FultonSuitUpPolicy.MinLeadSeconds, brace, d.BalloonRiseSeconds), "a prompt pull fits");
		AssertEx.True(FultonSuitUpPolicy.Fits(FultonLaunchPullPolicy.SuitUpFrom(prompt), 0f, brace), "and the suit-up straight on from it");
		AssertEx.Near(FultonBalloonLaunch.ClearOfKitTime(launch), FultonLaunchPullPolicy.SuitUpFrom(prompt), 1e-5f, "once the balloon is clear of the mouth");
		AssertEx.False(FultonLaunchPullPolicy.Fits(brace - d.BalloonRiseSeconds - 1.9f - FultonLaunchPull.LaunchAfter, 0.6f, brace, d.BalloonRiseSeconds),
			"too late when the balloon would not be up two seconds before the brace");

		var ready = new FultonSuitUpCheck(0.2f, 0f, brace, 0.8f, 1.0f, 0f, 0.8f, d.AttachRadiusMeters, null, null);
		AssertEx.Equal<string?>(null, FultonLaunchPullPolicy.WhyNot(ready, d.KitDeploySeconds, d.BalloonRiseSeconds), "at the kit, nothing in hand: the pull");
		var late = new FultonSuitUpCheck(d.KitDeploySeconds, 0f, brace, 0.8f, 1.0f, 0f, 0.8f, d.AttachRadiusMeters, null, null);
		AssertEx.Equal("the kit launched by itself", FultonLaunchPullPolicy.WhyNot(late, d.KitDeploySeconds, d.BalloonRiseSeconds), "the window closes at the kit's own time");
		var far = new FultonSuitUpCheck(0.2f, 0f, brace, 4f, 4f, 0f, 0.8f, d.AttachRadiusMeters, null, null);
		AssertEx.Equal("you are 4.0 m from the kit", FultonLaunchPullPolicy.WhyNot(far, d.KitDeploySeconds, d.BalloonRiseSeconds), "the suit-up's checks of where you are");
		var busy = new FultonSuitUpCheck(0.2f, 0f, brace, 0.8f, 1.0f, 0f, 0.8f, d.AttachRadiusMeters, "you are aiming", null);
		AssertEx.Equal("you are aiming", FultonLaunchPullPolicy.WhyNot(busy, d.KitDeploySeconds, d.BalloonRiseSeconds), "and of your hands");
		var early = new FultonSuitUpCheck(0.2f, 0f, brace + 20f, 0.8f, 1.0f, 0f, 0.8f, d.AttachRadiusMeters, null, null);
		AssertEx.Equal("the kit is not ready for the pull yet", FultonLaunchPullPolicy.WhyNot(early, 6f, d.BalloonRiseSeconds),
			"with a slow kit the pull waits so its launch comes at the kit's own time");
	}

	/// <summary>
	/// The clip-in at the kit is timed to the brace: straight on from the suit-up in the default timing (no time to hand the
	/// body back first), else while the player waits at the kit, starting so it is over just before the brace; not when it
	/// cannot be over by then. And it takes the clip on the spot's side of the can (2 or 3), from the side nearest the brace.
	/// </summary>
	[RegressionTest]
	private static void TheClipInAtTheKitIsTimedToTheBrace()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		float brace = d.KitDeploySeconds + d.BalloonRiseSeconds + d.AircraftApproachSeconds - d.BraceLeadSeconds;
		float handOver = FultonLaunchPullPolicy.SuitUpFrom(0.1f + FultonSuitUpPolicy.MinLeadSeconds) + FultonClipInPolicy.FromSuitUpAt;
		Console.WriteLine($"     the default timing after a prompt pull: the suit-up hands over at {handOver:0.00} s, the clip-in over at {handOver + FultonClipMotion.Seconds:0.00} s, " +
		                  $"the brace at {brace:0.00} s");
		AssertEx.True(FultonClipInPolicy.Fits(handOver, brace), "the clip-in fits after a prompt pull and the suit-up");
		AssertEx.True(FultonClipInPolicy.StraightOn(handOver, brace), "straight on from the suit-up there");
		AssertEx.False(FultonClipInPolicy.StraightOn(handOver, brace + 2f), "with time to spare it waits");
		AssertEx.Near(brace + 2f - FultonClipMotion.Seconds - FultonClipInPolicy.BraceMargin, FultonClipInPolicy.LatestStart(brace + 2f), 1e-5f,
			"and comes in to be over just before the brace");
		AssertEx.False(FultonClipInPolicy.Fits(brace - FultonClipMotion.Seconds, brace), "not when it cannot be over before the brace");
		AssertEx.True(FultonClipInPolicy.LatestStart(brace) + FultonClipMotion.Seconds <= brace - FultonClipInPolicy.BraceMargin + 1e-5f, "over before the brace");
		AssertEx.Equal(FultonDonning.Duration - FultonDonning.OutSeconds, FultonClipInPolicy.FromSuitUpAt, "from the suit-up's last moment at full weight");

		int[] expected = { 1, 1, 2, 2 };
		for (int k = 0; k < 4; k++)
		{
			AssertEx.Equal(expected[k], FultonKitClips.AtTheSpot(k), $"clip {k + 1} is taken as clip {expected[k] + 1}, on the spot's side");
		}

		using JsonDocument doc = Payload();
		JsonElement anchors = doc.RootElement.GetProperty("assets").GetProperty("Kit").GetProperty("anchors");
		foreach (int n in new[] { 2, 3 })
		{
			Vector3 rest = Vec(anchors.GetProperty($"ClipRest{n}").GetProperty("position"));
			AssertEx.True(rest.X < 0f, $"clip {n} hangs on the spot's side (-X, the arming panel's)");
		}

		foreach (int n in new[] { 1, 4 })
		{
			Vector3 rest = Vec(anchors.GetProperty($"ClipRest{n}").GetProperty("position"));
			AssertEx.True(rest.X > 0f, $"clip {n} on the far side");
			Vector3 near = Vec(anchors.GetProperty($"ClipRest{FultonKitClips.AtTheSpot(n - 1) + 1}").GetProperty("position"));
			AssertEx.True(MathF.Sign(near.Z) == MathF.Sign(rest.Z), $"clip {n} is brought round on its own side of the can");
		}
	}

	/// <summary>The shipped kit: the launch handle a part that pulls out of the arming panel, the hand's grip and its cable's end on it.</summary>
	[RegressionTest]
	private static void TheShippedKitHasAPullingHandle()
	{
		using JsonDocument doc = Payload();
		JsonElement kit = doc.RootElement.GetProperty("assets").GetProperty("Kit");
		JsonElement handle = kit.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "LaunchHandle");
		Vector3 stem = Vec(handle.GetProperty("position"));
		JsonElement anchors = kit.GetProperty("anchors");
		Vector3 grip = Vec(anchors.GetProperty("LaunchGrip").GetProperty("position"));
		Vector3 cable = Vec(anchors.GetProperty("LaunchCable").GetProperty("position"));
		Console.WriteLine($"     the launch handle: its stem at ({stem.X:0.000}, {stem.Y:0.000}, {stem.Z:0.000}), the grip {Vector3.Distance(grip, stem) * 1000f:0} mm out from it, " +
		                  $"the cable's end {Vector3.Distance(cable, stem) * 1000f:0} mm in");
		AssertEx.True(stem.X < -KitRadius, "out on the arming panel, past the wall");
		AssertEx.True(grip.X < stem.X, "the T-bar out from the stem, toward the spot");
		AssertEx.True(cable.X > stem.X, "the cable leaves from inside the housing");
		AssertEx.True(Vector3.Distance(grip, new FultonMotionKit().HandleGrip) < 0.002f, "where the motion's kit has it by default");
		AssertEx.Near(-1f, new FultonMotionKit().HandleOut.X, 1e-6f, "it pulls straight out of the panel");
	}

	/// <summary>The plugin's side (source checks): the rig poses any motion as the preview does, the driver chains them, the pickup waits for the pull.</summary>
	[RegressionTest]
	private static void ThePluginRunsThePullAndTheClipIn()
	{
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		string don = FultonWindAndWinchTests.Between(rig, "private void ApplyDonning()", "private Vector3 DonWorld(");
		AssertEx.Contains("_motion.Sample(_donTime, _motionKit, frame);", don);
		AssertEx.Contains("FultonMotionBody body = BodyInMotion();", don, "the hands' targets from the body solved without the arms");
		FultonWindAndWinchTests.AssertBefore(don, "_harness.PlaceDonning(ToU(at), ToU(turn), frame.Pose, frame.Squash);", "PlaceClip(frame, at, turn);", "the carabiner where the motion has it, after the harness");
		AssertEx.Contains("FultonGrip grip = _motion.HandAt(frame, left, _donParts, InMotion(at), InMotion(turn), body, _motionKit);", rig, "in the motion's own frame");
		string end = FultonWindAndWinchTests.Between(rig, "public void EndDonning(string why)", "/// <summary>From the hook-up: the whole body");
		AssertEx.Contains("bool packed = _motion.Harness == FultonMotionHarness.Packed;", end, "after the pull alone the harness stays in the kit");
		AssertEx.Contains("public bool ChainMotion(FultonStandingMotion motion, FultonMotionKit kit)", rig);

		string suitUp = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSuitUp.cs");
		AssertEx.Contains("_kit.SetHandlePulled(FultonLaunchPull.HandleOutAt(time));", suitUp, "the handle comes out with the hand");
		AssertEx.Contains("_rig.ChainMotion(new FultonMotionChain(_pullMotion, time, FultonStandingMotion.SuitUp), _kit.MotionKit(_spot, _facing, -1))", suitUp);
		AssertEx.Contains("_rig.ChainMotion(new FultonMotionChain(FultonStandingMotion.SuitUp, time, _clipMotion), _kit.MotionKit(_spot, _facing, clip))", suitUp);
		AssertEx.Contains("_kit.TryTakeClip(_clip, out _, out _);", suitUp, "the clip off the can as the hand takes it");
		AssertEx.Contains("FultonSounds.Play(_harness.Root, FultonSounds.CarabinerClick, 0.9f, 0.6f, 25f, 0.7f);", suitUp, "the click as the clip-in at the brace has it");
		AssertEx.Contains("PullLaunchAt = pull ? FultonLaunchPullPolicy.LaunchAfter(clock + _leadSeconds) : float.NaN;", suitUp);

		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string prep = FultonWindAndWinchTests.Between(sequence, "private void TickPreparation()", "private void LineUpCallout()");
		FultonWindAndWinchTests.AssertBefore(prep, "TickPull(braceTime);", "TickLaunch(launch);", "the pull is looked at before the launch");
		FultonWindAndWinchTests.AssertBefore(prep, "float launch = LaunchTime();", "TickLaunch(launch);");
		string pull = FultonWindAndWinchTests.Between(sequence, "private void TickPull(float braceTime)", "private float LaunchTime()");
		AssertEx.Contains("FultonLaunchPullPolicy.WhyNot(check, _tuning.KitDeploySeconds, _tuning.BalloonRiseSeconds)", pull);
		AssertEx.Contains("FultonSuitUp.Busy(_player)", pull, "not while the hands are busy");
		AssertEx.Contains("FultonSettings.LaunchPull?.Value ?? true", pull);
		AssertEx.Contains("_hiss.Stop();", pull, "the kit's own hiss gives way to the pull's");
		string brace = FultonWindAndWinchTests.Between(sequence, "private void BeginBrace()", "private bool IsPaymentPresent()");
		FultonWindAndWinchTests.AssertBefore(brace, "_suitUp != null && _suitUp.ClippedIn", "_clipIn = new FultonClipIn(", "clipped in at the kit, no clip-in at the brace");
		string kit = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("_handle.localPosition = _handleRest + Vector3.left * _handlePulled;", kit, "out of the panel along the kit's -X");
		AssertEx.Contains("parts.ClipSeat = new FultonGrip(Local(_clipSeatLocal), LocalTurn(_clipSeatRotation));", kit, "the carabiner's seat as fitted");
		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("LaunchPull = config.Bind(Section, \"Pull the launch handle\", true,", settings);
		AssertEx.Contains("ClipInAtKit = config.Bind(Section, \"Clip in at the kit\", true,", settings);
	}

	private static JsonDocument Payload() => JsonDocument.Parse(File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));

	private static string Read(string path) => FultonWindAndWinchTests.Read(path);

	private static Vector3 Vec(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

	private static Quaternion Rot(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle(), e[3].GetSingle());
}
