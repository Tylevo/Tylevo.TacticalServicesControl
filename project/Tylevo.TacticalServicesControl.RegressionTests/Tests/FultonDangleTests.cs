using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// Round 8: the body on the line. The player's own body hangs from the harness's chest ring and
/// swings on the line (FultonDangle, computed once per ride from the flight plan), the rig turns
/// the live skeleton the same way after EFT has posed it, and the snatch camera looks at the feet
/// as the line takes them off the ground. Round 9: the body holds on instead of flailing, the
/// first-person view rides at the turned body's eye, and the hand-over to the winch is smooth.
/// </summary>
internal static class FultonDangleTests
{
	private const float Deg = MathF.PI / 180f;

	private static FultonTuning Tuning(float towSeconds)
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		return new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, d.AircraftApproachSeconds, d.BraceLeadSeconds,
			d.LineLengthMeters, d.AircraftSpeedMetersPerSecond, d.ClimbRateMetersPerSecond, d.MaxLiftAcceleration, d.SlackRatio,
			towSeconds, d.AttachRadiusMeters, d.ReelInMetersPerSecond);
	}

	/// <summary>A valid tuning away from the defaults (FultonTimingPolicy's ranges), with its flight plan.</summary>
	private static FultonFlightPlan Hard(float speed, float line, float tow, float reel, float lift, float slack, float climb, float lean)
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		var tuning = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, d.AircraftApproachSeconds, d.BraceLeadSeconds,
			line, speed, climb, lift, slack, tow, d.AttachRadiusMeters, reel);
		AssertEx.True(FultonTimingPolicy.TryValidate(tuning, "fulton", out string error), error);
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning, FultonFlightPlanner.DefaultHarnessHeight, lean);
		AssertEx.True(FultonFlightPlanner.IsAcceptable(plan, out string reason), $"a plan the plugin flies: {reason}");
		return plan;
	}

	private static IEnumerable<(string Name, FultonFlightPlan Plan, FultonAirframe Airframe, Vector3 Wind)> Rides()
	{
		foreach (float tow in new[] { FultonTimingPolicy.MinTowSeconds, FultonTimingPolicy.Defaults.TowSeconds, FultonTimingPolicy.MaxTowSeconds })
		{
			foreach (float lean in new[] { 0f, 10f })
			{
				FultonFlightPlan plan = FultonFlightPlanner.Plan(Tuning(tow), FultonFlightPlanner.DefaultHarnessHeight, lean);
				yield return ($"tow {tow} lean {lean} Neptune calm", plan, FultonAirframe.Neptune, Vector3.Zero);
				yield return ($"tow {tow} lean {lean} IL-76 crosswind", plan, FultonAirframe.Il76, new Vector3(6f, 0f, -3f));
			}
		}
	}

	private static FultonDanglePlan Default(out FultonFlightPlan plan)
	{
		plan = FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults);
		return FultonDangle.Plan(plan, FultonAirframe.Neptune, Vector3.Zero, -Vector3.UnitZ);
	}

	[RegressionTest]
	private static void TheBodyStandsUntilTheLineIsTautThenHangsFromTheRing()
	{
		FultonDanglePlan dangle = Default(out FultonFlightPlan plan);
		FultonBodyShape body = FultonBodyShape.Eft;
		AssertEx.Equal(plan.TautTime, dangle.TautTime);
		AssertEx.True(dangle.Duration >= plan.Tuning.TowSeconds + FultonWinch.Seconds + FultonDangle.HoldSeconds - 0.05f, "the whole ride and the hold");
		Vector3 ringAbove = new(0f, body.RingStandingHeight - plan.HarnessHeight, 0f);
		foreach (FultonDanglePose pose in dangle.Samples)
		{
			AssertEx.True(Vector3.Distance(pose.Ring, FultonRidePath.SmoothHarnessAt(plan, FultonAirframe.Neptune, pose.Time) + ringAbove) < 1e-3f,
				$"t={pose.Time:0.00}: the ring is the planned harness point");
			if (pose.Time < plan.TautTime - 1e-3f)
			{
				AssertEx.Equal(0f, pose.Weight, "EFT animates the player until the line is taut");
				AssertEx.True(Vector3.Distance(pose.Up, Vector3.UnitY) < 1e-4f && Vector3.Distance(pose.Forward, -Vector3.UnitZ) < 1e-4f,
					"standing, facing the incoming aircraft");
				AssertEx.Near(0.063f, pose[FultonDangleJoint.AnkleLeft].Y, 0.01f, "feet on the ground");
			}

			if (pose.Time > plan.TautTime + FultonDangle.BlendInSeconds + 1e-3f)
			{
				AssertEx.Near(1f, pose.Weight, 1e-4f, "the pose has the body from just after the line is taut");
			}
		}

		// The feet leave the ground soon after lift-off.
		FultonDanglePose after = dangle.Sample(plan.LiftOffTime + 0.4f);
		AssertEx.True(Math.Min(after[FultonDangleJoint.AnkleLeft].Y, after[FultonDangleJoint.AnkleRight].Y) > 0.3f, "swept off the ground");
	}

	[RegressionTest]
	private static void EveryRideKeepsTheBodyWholeAboveTheGroundAndInsideItsJoints()
	{
		FultonBodyShape body = FultonBodyShape.Eft;
		foreach ((string name, FultonFlightPlan plan, FultonAirframe airframe, Vector3 wind) in Rides())
		{
			FultonDanglePlan dangle = FultonDangle.Plan(plan, airframe, wind, -Vector3.UnitZ);
			foreach (FultonDanglePose pose in dangle.Samples)
			{
				string at = $"{name} t={pose.Time:0.00}";
				AssertEx.Near(1f, pose.Body.Length(), 1e-3f, at);
				foreach (Vector3 joint in pose.Joints)
				{
					AssertEx.True(float.IsFinite(joint.X) && float.IsFinite(joint.Y) && float.IsFinite(joint.Z), $"{at}: finite");
					AssertEx.True(joint.Y > -1e-3f, $"{at}: above the ground");
				}

				bool grounded = pose.Joints.Min(j => j.Y) < 0.2f;
				Limb(pose, FultonDangleJoint.HipLeft, body.Thigh, body.Shin, true, true, grounded, at);
				Limb(pose, FultonDangleJoint.HipRight, body.Thigh, body.Shin, true, false, grounded, at);
				Limb(pose, FultonDangleJoint.ShoulderLeft, body.UpperArm, body.Forearm, false, true, grounded, at);
				Limb(pose, FultonDangleJoint.ShoulderRight, body.UpperArm, body.Forearm, false, false, grounded, at);
				// The torso is rigid with the ring.
				AssertEx.True(Vector3.Distance(pose[FultonDangleJoint.Pelvis], pose.BodyPoint(body.Pelvis)) < 1e-4f, at);
				AssertEx.True(Vector3.Distance(pose[FultonDangleJoint.Eye], pose.BodyPoint(body.Eye)) < 1e-4f, at);
			}
		}
	}

	private static void Limb(FultonDanglePose pose, FultonDangleJoint root, float upper, float lower, bool leg, bool left, bool grounded, string at)
	{
		Vector3 a = pose[root];
		Vector3 b = pose[root + 1];
		Vector3 c = pose[root + 2];
		float tolerance = grounded ? 0.01f : 0.002f;
		AssertEx.Near(upper, Vector3.Distance(a, b), tolerance, $"{at}: {root} upper segment");
		AssertEx.Near(lower, Vector3.Distance(b, c), tolerance, $"{at}: {root} lower segment");
		Vector3 u = Vector3.Normalize(b - a);
		Vector3 l = Vector3.Normalize(c - b);
		// The knee or elbow is a hinge about the body's right across the upper segment (what the rig
		// turns both bones about): the lower segment stays square to it off the ground, and bends one
		// way about it, knees back and elbows forward, however the limb points (a thigh drawn up past
		// level still folds the shin under it).
		Vector3 hinge = FultonDangle.HingeAxis(u, pose.Right);
		AssertEx.True(MathF.Abs(Vector3.Dot(hinge, u)) < 1e-4f, $"{at}: {root} hinge across the upper segment");
		if (!grounded)
		{
			AssertEx.True(MathF.Abs(Vector3.Dot(l, hinge)) < 2e-3f, $"{at}: {root} square to its hinge ({Vector3.Dot(l, hinge):0.0000})");
		}

		float across = Vector3.Dot(l, Vector3.Cross(u, hinge));
		AssertEx.True(leg ? across < 0.02f : across > -0.02f, $"{at}: {root} bends the right way ({across:0.000})");
		float bend = MathF.Acos(Math.Clamp(Vector3.Dot(u, l), -1f, 1f)) / Deg;
		AssertEx.True(bend <= (leg ? FultonDangle.KneeBendMax : FultonDangle.ElbowBendMax) + 1f, $"{at}: {root} bend {bend:0}");
		Vector3 local = Vector3.Transform(u, Quaternion.Conjugate(pose.Body));
		float outward = left ? -local.X : local.X;
		if (leg)
		{
			float flex = MathF.Atan2(local.Z, -local.Y) / Deg;
			float side = MathF.Atan2(outward, MathF.Sqrt(local.Y * local.Y + local.Z * local.Z)) / Deg;
			AssertEx.True(flex <= FultonDangle.HipFlexMax + 1f && flex >= -FultonDangle.HipExtendMax - 1f, $"{at}: hip flex {flex:0}");
			AssertEx.True(side <= FultonDangle.HipOutMax + 1f && side >= -FultonDangle.HipInMax - 1f, $"{at}: hip side {side:0}");
		}
		else
		{
			// Never near straight out to the side, where the body's right would run along the arm.
			AssertEx.True(outward <= MathF.Cos((90f - FultonDangle.ShoulderOutMax) * Deg) + 1e-4f, $"{at}: shoulder out {outward:0.0000}");
			AssertEx.True(local.Z >= -MathF.Sin(FultonDangle.ShoulderBackMax * Deg) - 1e-4f, $"{at}: shoulder back {local.Z:0.000}");
		}
	}

	[RegressionTest]
	private static void TheBodyHoldsOnAwakeInsteadOfFlailing()
	{
		// Your playtest of round 8: the limbs flailed like a dead body's. A player being tugged holds on:
		// legs together, knees a little bent, hands gripping the harness belt. From half a second after
		// the line goes taut (the grab) to the bay: each segment stays near its hold in the body frame and
		// turns slowly, the elbows stay bent, the ankles stay together and the hands stay on the belt.
		// Tightly in the test rides; in hard ones (the hardest hand-overs to the winch, and a 70 m/s ride
		// reeling in a 150 m line, where the air and the winch pull the arms off the belt) within looser
		// bounds that still rule out the flailing (round 8 turned segments 3-5 degrees a sample on average).
		FultonBodyShape body = FultonBodyShape.Eft;
		Vector3[] hold =
		{
			FultonDangle.HoldThigh(true), FultonDangle.HoldShin(true), FultonDangle.HoldThigh(false), FultonDangle.HoldShin(false),
			FultonDangle.HoldUpperArm(true), FultonDangle.HoldForearm(true), FultonDangle.HoldUpperArm(false), FultonDangle.HoldForearm(false),
		};
		Vector3 Wrist(bool left) => (left ? body.ShoulderLeft : body.ShoulderRight) + FultonDangle.HoldUpperArm(left) * body.UpperArm +
		                            FultonDangle.HoldForearm(left) * body.Forearm;

		var rides = Rides().Select(r => (r.Name, r.Plan, r.Airframe, r.Wind, Hard: false)).ToList();
		rides.Add(("short line, sharp lift, slow climb", Hard(52f, 50f, 4f, 0f, 45f, 1.15f, 4f, 10f), FultonAirframe.Neptune, Vector3.Zero, true));
		rides.Add(("fast, sharp lift, slow climb", Hard(70f, 100f, 4f, 2f, 45f, 1.15f, 4f, 10f), FultonAirframe.Il76, new Vector3(6f, 0f, -3f), true));
		rides.Add(("fast, long line, steep climb", Hard(70f, 150f, 12f, 0f, 20f, 1.15f, 25f, 0f), FultonAirframe.Neptune, Vector3.Zero, true));
		rides.Add(("fast, long line, steep climb, crosswind", Hard(70f, 150f, 12f, 0f, 20f, 1.15f, 25f, 10f), FultonAirframe.Il76, new Vector3(6f, 0f, -3f), true));
		foreach ((string name, FultonFlightPlan plan, FultonAirframe airframe, Vector3 wind, bool hard) in rides)
		{
			float legs = hard ? 40f : 25f;
			float arms = hard ? 55f : 15f;
			float step = hard ? 6f : 1.5f;
			float elbowMin = hard ? 55f : 86f;
			float elbowMax = 136f;
			float ankles = hard ? 0.4f : 0.25f;
			float wrists = hard ? 0.25f : 0.08f;
			FultonDanglePlan dangle = FultonDangle.Plan(plan, airframe, wind, -Vector3.UnitZ);
			Vector3[]? previous = null;
			foreach (FultonDanglePose pose in dangle.Samples)
			{
				if (pose.Time < plan.TautTime + 0.5f || pose.Time > plan.Tuning.TowSeconds + FultonWinch.Seconds)
				{
					continue;
				}

				string at = $"{name} t={pose.Time:0.00}";
				Quaternion inverse = Quaternion.Conjugate(pose.Body);
				var directions = new Vector3[8];
				for (int limb = 0; limb < 4; limb++)
				{
					var root = (FultonDangleJoint)(limb * 3);
					directions[limb * 2] = Vector3.Normalize(Vector3.Transform(pose[root + 1] - pose[root], inverse));
					directions[limb * 2 + 1] = Vector3.Normalize(Vector3.Transform(pose[root + 2] - pose[root + 1], inverse));
				}

				for (int k = 0; k < 8; k++)
				{
					float fromHold = MathF.Acos(Math.Clamp(Vector3.Dot(directions[k], hold[k]), -1f, 1f)) / Deg;
					AssertEx.True(fromHold < (k < 4 ? legs : arms), $"{at}: segment {k} {fromHold:0} deg from its hold");
					if (previous != null)
					{
						float turn = MathF.Acos(Math.Clamp(Vector3.Dot(directions[k], previous[k]), -1f, 1f)) / Deg;
						AssertEx.True(turn < step, $"{at}: segment {k} turned {turn:0.0} deg in a sample");
					}
				}

				foreach (int arm in new[] { 4, 6 })
				{
					float elbow = MathF.Acos(Math.Clamp(Vector3.Dot(directions[arm], directions[arm + 1]), -1f, 1f)) / Deg;
					AssertEx.True(elbow > elbowMin && elbow < elbowMax, $"{at}: elbow bent {elbow:0} deg");
				}

				previous = directions;
				AssertEx.True(Vector3.Distance(pose[FultonDangleJoint.AnkleLeft], pose[FultonDangleJoint.AnkleRight]) < ankles, $"{at}: legs together");
				AssertEx.True(Vector3.Distance(Vector3.Transform(pose[FultonDangleJoint.WristLeft] - pose.Ring, inverse), Wrist(true)) < wrists, $"{at}: left hand on the belt");
				AssertEx.True(Vector3.Distance(Vector3.Transform(pose[FultonDangleJoint.WristRight] - pose.Ring, inverse), Wrist(false)) < wrists, $"{at}: right hand on the belt");
			}
		}

		// The hold itself: knees bent 25 degrees back, elbows 111 forward, each exactly in its hinge (so the
		// solver's hinge keeps it and the rig turns the bones about the same axis), the hands at the belt.
		foreach (bool left in new[] { true, false })
		{
			Vector3 thigh = FultonDangle.HoldThigh(left);
			Vector3 shin = FultonDangle.HoldShin(left);
			AssertEx.True(MathF.Abs(Vector3.Dot(shin, FultonDangle.HingeAxis(thigh, Vector3.UnitX))) < 1e-5f, "knee in its hinge");
			AssertEx.True(Vector3.Dot(shin, Vector3.Cross(thigh, FultonDangle.HingeAxis(thigh, Vector3.UnitX))) < 0f, "knee bent back");
			// Round 15: the legs no longer hang as one and its mirror image (FultonDangle.HoldKneeBend), about the 25 degrees both had.
			AssertEx.Near(FultonDangle.HoldKneeBend(left), MathF.Acos(Math.Clamp(Vector3.Dot(thigh, shin), -1f, 1f)) / Deg, 0.01f, "knee bend");
			AssertEx.True(MathF.Abs(FultonDangle.HoldKneeBend(left) - 25f) < 10f, "about the old hold's");
			Vector3 upper = FultonDangle.HoldUpperArm(left);
			Vector3 forearm = FultonDangle.HoldForearm(left);
			AssertEx.True(MathF.Abs(Vector3.Dot(forearm, FultonDangle.HingeAxis(upper, Vector3.UnitX))) < 1e-5f, "elbow in its hinge");
			AssertEx.True(Vector3.Dot(forearm, Vector3.Cross(upper, FultonDangle.HingeAxis(upper, Vector3.UnitX))) > 0.9f, "elbow bent forward");
			AssertEx.Near(111f, MathF.Acos(Math.Clamp(Vector3.Dot(upper, forearm), -1f, 1f)) / Deg, 0.01f, "elbow bend");
			AssertEx.True(Wrist(left).Y < -0.25f && Wrist(left).Z > -0.08f, $"hand on the belt in front ({Wrist(left)})");
		}

		AssertEx.True(Vector3.Distance(Wrist(true), Wrist(false)) < 0.45f, "both hands on the belt, not out to the sides");
	}

	[RegressionTest]
	private static void TheBodyAndItsLimbsTurnSmoothlyThroughEveryRide()
	{
		// No flips: the body's frame, and each knee's and elbow's hinge (what the rig turns the bones by),
		// turn smoothly from one 60 Hz sample to the next. Also in hard rides: fast, with sharp lifts, where
		// the body streams level with the ring (it used to roll over there, its facing running along the
		// hang), across the hardest hand-overs to the winch, and reeling a long line in at 70 m/s.
		var rides = Rides().Select(r => (r.Name, Dangle: FultonDangle.Plan(r.Plan, r.Airframe, r.Wind, -Vector3.UnitZ), BodyStep: 4f, HingeStep: 5f)).ToList();
		rides.Add(("fast calm long tow", FultonDangle.Plan(Hard(70f, 100f, 12f, 2f, 20f, 1.06f, 10f, 10f), FultonAirframe.Neptune, Vector3.Zero, -Vector3.UnitZ), 8f, 10f));
		rides.Add(("fast sharp headwind", FultonDangle.Plan(Hard(70f, 100f, 8f, 2f, 45f, 1.06f, 10f, 10f), FultonAirframe.Neptune, new Vector3(0f, 0f, -8f), -Vector3.UnitZ), 8f, 10f));
		rides.Add(("short line, sharp lift, slow climb", FultonDangle.Plan(Hard(52f, 50f, 4f, 0f, 45f, 1.15f, 4f, 10f), FultonAirframe.Neptune, Vector3.Zero, -Vector3.UnitZ), 8f, 10f));
		rides.Add(("fast, sharp lift, slow climb", FultonDangle.Plan(Hard(70f, 100f, 4f, 2f, 45f, 1.15f, 4f, 10f), FultonAirframe.Neptune, Vector3.Zero, -Vector3.UnitZ), 8f, 10f));
		rides.Add(("fast, long line, steep climb", FultonDangle.Plan(Hard(70f, 150f, 12f, 0f, 20f, 1.15f, 25f, 0f), FultonAirframe.Neptune, Vector3.Zero, -Vector3.UnitZ), 8f, 10f));
		foreach ((string name, FultonDanglePlan dangle, float bodyStep, float hingeStep) in rides)
		{
			var hinges = new Vector3[4];
			for (int i = 0; i < dangle.Samples.Length; i++)
			{
				FultonDanglePose pose = dangle.Samples[i];
				for (int limb = 0; limb < 4; limb++)
				{
					var root = (FultonDangleJoint)(limb * 3);
					Vector3 hinge = FultonDangle.HingeAxis(Vector3.Normalize(pose[root + 1] - pose[root]), pose.Right);
					if (i > 0 && pose.Weight >= 1f)
					{
						float turn = MathF.Acos(Math.Clamp(Vector3.Dot(hinge, hinges[limb]), -1f, 1f)) / Deg;
						AssertEx.True(turn < hingeStep, $"{name} t={pose.Time:0.00}: {root} hinge turned {turn:0} deg in a sample");
					}

					hinges[limb] = hinge;
				}

				if (i > 0 && pose.Weight >= 1f)
				{
					float turn = 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(pose.Body, dangle.Samples[i - 1].Body)), 0f, 1f)) / Deg;
					AssertEx.True(turn < bodyStep, $"{name} t={pose.Time:0.00}: the body turned {turn:0} deg in a sample");
				}
			}
		}
	}

	[RegressionTest]
	private static void TheSameRideGivesTheSamePoseAnywhere()
	{
		FultonFlightPlan plan = FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults, FultonFlightPlanner.DefaultHarnessHeight, 10f);
		FultonDanglePlan a = FultonDangle.Plan(plan, FultonAirframe.Neptune, new Vector3(3f, 0f, 1f), -Vector3.UnitZ);
		FultonDanglePlan b = FultonDangle.Plan(plan, FultonAirframe.Neptune, new Vector3(3f, 0f, 1f), -Vector3.UnitZ);
		AssertEx.Equal(a.Samples.Length, b.Samples.Length);
		for (int i = 0; i < a.Samples.Length; i++)
		{
			AssertEx.Equal(a.Samples[i].Body, b.Samples[i].Body);
			AssertEx.SequenceEqual(a.Samples[i].Joints, b.Samples[i].Joints, $"sample {i}");
		}

		// Sampling between stored samples is smooth and never leaves the stored ones' span.
		FultonDanglePose mid = a.Sample(3.0f + FultonDangle.SampleInterval * 0.5f);
		FultonDanglePose lo = a.Sample(3.0f);
		FultonDanglePose hi = a.Sample(3.0f + FultonDangle.SampleInterval);
		AssertEx.True(Vector3.Distance(mid[FultonDangleJoint.AnkleLeft], (lo[FultonDangleJoint.AnkleLeft] + hi[FultonDangleJoint.AnkleLeft]) * 0.5f) < 0.01f);
		AssertEx.Equal(a.Samples[0].Time, a.Sample(-1f).Time, "held before the catch");
		AssertEx.Equal(a.Samples[^1].Time, a.Sample(a.Duration + 5f).Time, "held after the end");
	}

	[RegressionTest]
	private static void OnTheTowTheBodyStreamsBackFromTheRingFeetFirstAwayFromTheAircraft()
	{
		FultonDanglePlan dangle = Default(out FultonFlightPlan plan);
		FultonBodyShape body = FultonBodyShape.Eft;
		int trailing = 0;
		int count = 0;
		for (float t = 2f; t <= plan.Tuning.TowSeconds; t += 0.1f)
		{
			FultonDanglePose pose = dangle.Sample(t);
			Vector3 feet = (pose[FultonDangleJoint.AnkleLeft] + pose[FultonDangleJoint.AnkleRight]) * 0.5f;
			count++;
			if (feet.Z < pose.Ring.Z - 0.3f && feet.Y < pose.Ring.Y)
			{
				trailing++;
			}
		}

		AssertEx.True(trailing >= count * 0.9f, $"the feet trail away from the aircraft, below the ring ({trailing}/{count})");

		// In the hold at the hatch the aircraft flies steadily: the swing settles, the body streaming
		// along the air and gravity (the centre of mass along their sum, from the ring).
		float speed = FultonFlightPlanner.AircraftVelocity(plan.Tuning, 30f).Length();
		float drag = FultonDangle.AirDensity * body.DragArea / (2f * body.Mass) * speed * speed;
		float expected = MathF.Atan2(drag, FultonDangle.Gravity) / Deg;
		var tilts = new List<float>();
		for (float t = dangle.Duration - 2f; t <= dangle.Duration; t += 0.1f)
		{
			FultonDanglePose pose = dangle.Sample(t);
			Vector3 centre = Vector3.Transform(body.CentreOfMassDirection, pose.Body);
			tilts.Add(MathF.Acos(Math.Clamp(-centre.Y, -1f, 1f)) / Deg);
		}

		AssertEx.True(tilts.Max() - tilts.Min() < 8f, $"settled ({tilts.Min():0}-{tilts.Max():0} deg)");
		AssertEx.Near(expected, tilts.Average(), 8f, "streaming at the angle the air and gravity give");
	}

	[RegressionTest]
	private static void TheWinchStartsWithTheTowsSpeedSoTheBodyIsNotJerked()
	{
		foreach ((string name, FultonFlightPlan plan, FultonAirframe airframe, Vector3 _) in Rides())
		{
			float tow = plan.Tuning.TowSeconds;
			AssertEx.True(HandOverJump(plan, airframe) < 0.5f, $"{name}: the winch starts at the speed the tow left the harness with");
			AssertSmoothHandOver(name, plan, airframe);
			// It still ends just under the hatch, and the hold follows the aircraft.
			Vector3 end = FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, FultonWinch.Seconds);
			Vector3 hatch = FultonWinch.Hatch(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, tow + FultonWinch.Seconds);
			AssertEx.Near(FultonWinch.BelowHatch, Vector3.Distance(end, hatch), 1e-3f, name);
		}

		foreach ((string name, FultonFlightPlan plan, FultonAirframe airframe, Vector3 _) in Rides())
		{
			AssertEx.Equal(FultonRidePath.HandOverBlendSeconds, FultonRidePath.HandOver(plan, airframe), $"{name}: the shortest crossing");
		}

		// Hard tunings: a sharp lift with a slow climb swings the harness up past the end of the reel, and
		// the winch has to start slower than the tow left it (15 to 37 m/s here, the hardest valid ride
		// found). The ride crosses over on a cubic (FultonRidePath.HandOver), so the player, the camera and
		// the body on the line take the change up over the crossing instead of in one frame (it snapped
		// the limbs), longer where the change is larger.
		foreach ((string name, FultonFlightPlan plan, FultonAirframe airframe) in new[]
		         {
			         ("short line, sharp lift, slow climb", Hard(52f, 50f, 4f, 0f, 45f, 1.15f, 4f, 10f), FultonAirframe.Neptune),
			         ("fast, short line, sharp lift", Hard(70f, 50f, 4f, 0f, 45f, 1.15f, 4f, 10f), FultonAirframe.Il76),
			         ("fast, sharp lift, slow climb", Hard(70f, 100f, 4f, 2f, 45f, 1.15f, 4f, 10f), FultonAirframe.Neptune),
		         })
		{
			AssertEx.True(HandOverJump(plan, airframe) > 10f, $"{name}: a hard hand-over ({HandOverJump(plan, airframe):0.0} m/s)");
			AssertSmoothHandOver(name, plan, airframe);
		}

		// The tow between plan samples has a continuous velocity (what hangs from it is not shaken at 50 Hz).
		FultonFlightPlan p = FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults);
		for (int i = 10; i < p.Samples.Length - 2 && p.Samples[i + 1].Time < p.Tuning.TowSeconds - FultonRidePath.HandOverBlendSeconds; i += 7)
		{
			float t = p.Samples[i].Time;
			const float e = 1e-3f;
			Vector3 v1 = (FultonRidePath.SmoothHarnessAt(p, FultonAirframe.Neptune, t) - FultonRidePath.SmoothHarnessAt(p, FultonAirframe.Neptune, t - e)) / e;
			Vector3 v2 = (FultonRidePath.SmoothHarnessAt(p, FultonAirframe.Neptune, t + e) - FultonRidePath.SmoothHarnessAt(p, FultonAirframe.Neptune, t)) / e;
			AssertEx.True(Vector3.Distance(v1, v2) < 0.3f, $"t={t:0.00}");
			AssertEx.True(Vector3.Distance(FultonRidePath.SmoothHarnessAt(p, FultonAirframe.Neptune, t), p.Samples[i].Harness) < 1e-3f, "through the plan's own samples");
		}
	}

	/// <summary>How much faster or slower the winch starts than the tow left the harness (what the hand-over takes up).</summary>
	private static float HandOverJump(FultonFlightPlan plan, FultonAirframe airframe)
	{
		const float e = 1e-4f;
		Vector3 winch = (FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, e) -
		                 FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, 0f)) / e;
		return Vector3.Distance(plan.Evaluate(plan.Tuning.TowSeconds).HarnessVelocity, winch);
	}

	private static void AssertSmoothHandOver(string name, FultonFlightPlan plan, FultonAirframe airframe)
	{
		float tow = plan.Tuning.TowSeconds;
		float blend = FultonRidePath.HandOver(plan, airframe);
		float jump = HandOverJump(plan, airframe);
		AssertEx.True(blend >= FultonRidePath.HandOverBlendSeconds && blend <= FultonRidePath.MaxHandOverBlendSeconds, $"{name}: crossing {blend:0.000} s");
		AssertEx.True(jump / (2f * blend) <= FultonRidePath.HandOverMostAcceleration * 1.01f, $"{name}: {jump:0.0} m/s taken up over {2f * blend:0.00} s");
		const float h = 1f / 240f;
		for (float t = tow - blend; t <= tow + blend; t += h)
		{
			// No step in the speed (the ride's own tow is straight between the plan's 50 Hz samples, which
			// kink by up to a metre a second in the hardest lifts; what hangs from it rides their cubic).
			foreach ((bool smooth, float most) in new[] { (false, 1f), (true, 0.5f) })
			{
				Vector3 At(float time) => smooth ? FultonRidePath.SmoothHarnessAt(plan, airframe, time) : FultonRidePath.HarnessAt(plan, airframe, time);
				Vector3 before = (At(t) - At(t - h)) / h;
				Vector3 after = (At(t + h) - At(t)) / h;
				AssertEx.True(Vector3.Distance(before, after) < most, $"{name} {(smooth ? "hanging" : "ride")} {t - tow:0.000} s: {before} then {after}");
			}

			// Close to the tow and the winch it joins, and nowhere near the aircraft.
			Vector3 harness = FultonRidePath.HarnessAt(plan, airframe, t);
			Vector3 piece = t <= tow
				? plan.Evaluate(t).Harness
				: FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, t - tow);
			// A cubic across a change in speed of `jump` comes a quarter of blend x jump inside the corner.
			AssertEx.True(Vector3.Distance(harness, piece) < 0.3f * blend * jump + 0.05f, $"{name} {t - tow:0.000} s: {Vector3.Distance(harness, piece):0.00} m off the planned ride");
			AssertEx.True(Vector3.Distance(harness, plan.AircraftPointAt(t)) > 20f, $"{name} {t - tow:0.000} s: clear of the aircraft");
		}

		// Outside it, the ride is the tow and the winch as planned.
		float before0 = tow - blend - 0.01f;
		float after0 = blend + 0.01f;
		AssertEx.True(Vector3.Distance(FultonRidePath.HarnessAt(plan, airframe, before0), plan.Evaluate(before0).Harness) < 1e-4f, $"{name}: the tow");
		AssertEx.True(Vector3.Distance(FultonRidePath.HarnessAt(plan, airframe, tow + after0),
			FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, after0)) < 1e-4f, $"{name}: the winch");
	}

	[RegressionTest]
	private static void BodyFrameHangsTheCentreOfMassAndKeepsTheFacing()
	{
		Vector3 r = Vector3.Normalize(new Vector3(1f, 0f, 1f));
		Vector3 u = Vector3.UnitY;
		Vector3 f = Vector3.Cross(r, u);
		Quaternion q = FultonDangle.Basis(r, u, f);
		AssertEx.True(Vector3.Distance(Vector3.Transform(Vector3.UnitX, q), r) < 1e-5f);
		AssertEx.True(Vector3.Distance(Vector3.Transform(Vector3.UnitY, q), u) < 1e-5f);
		AssertEx.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, q), f) < 1e-5f);
		foreach (Vector3 from in new[] { Vector3.UnitY, -Vector3.UnitY, Vector3.Normalize(new Vector3(1f, 2f, 3f)) })
		{
			foreach (Vector3 to in new[] { Vector3.UnitY, -Vector3.UnitY, Vector3.Normalize(new Vector3(-2f, 1f, 0.5f)) })
			{
				AssertEx.True(Vector3.Distance(Vector3.Transform(from, FultonDangle.FromTo(from, to)), to) < 1e-4f, $"{from} -> {to}");
			}
		}

		Vector3 com = FultonBodyShape.Eft.CentreOfMassDirection;
		Vector3 facing = -Vector3.UnitZ;
		Vector3 standingRight = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, facing));
		foreach (Vector3 hang in new[] { -Vector3.UnitY, Vector3.Normalize(new Vector3(0f, -1f, -1f)), Vector3.Normalize(new Vector3(0.3f, -0.4f, -1f)),
			         Vector3.Normalize(new Vector3(0f, 0.05f, -1f)) })
		{
			Quaternion body = FultonDangle.BodyFrame(hang, facing, com);
			AssertEx.True(Vector3.Distance(Vector3.Transform(com, body), hang) < 1e-4f, "the centre of mass hangs where the pendulum is");
			Vector3 right = Vector3.Transform(Vector3.UnitX, body);
			Vector3 wanted = Vector3.Normalize(standingRight - hang * Vector3.Dot(standingRight, hang));
			Vector3 projected = Vector3.Normalize(right - hang * Vector3.Dot(right, hang));
			AssertEx.True(Vector3.Dot(projected, wanted) > 0.999f, "its right as near the standing right as the hang allows");
		}

		// Hanging as it stands it faces the incoming aircraft, as the player did.
		Quaternion upright = FultonDangle.Basis(standingRight, Vector3.UnitY, facing);
		Quaternion standing = FultonDangle.BodyFrame(Vector3.Transform(com, upright), facing, com);
		AssertEx.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, standing), facing) < 1e-4f, "facing the incoming aircraft");
		// Streaming back level with the ring it lies back, face up, and passing level does not turn it over.
		Quaternion below = FultonDangle.BodyFrame(Vector3.Normalize(new Vector3(0f, -0.02f, -1f)), facing, com);
		Quaternion above = FultonDangle.BodyFrame(Vector3.Normalize(new Vector3(0f, 0.02f, -1f)), facing, com);
		AssertEx.True(Vector3.Transform(Vector3.UnitZ, below).Y > 0.8f, "face up");
		float turn = 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(below, above)), 0f, 1f)) / Deg;
		AssertEx.True(turn < 5f, $"turned {turn:0} deg passing level");
	}

	[RegressionTest]
	private static void TheWinchNeverTakesTheHarnessIntoTheAircraft()
	{
		// The reel-in carries on the speed the tow left the harness with, but never takes it higher or
		// further forward (in the aircraft's frame) than both where the tow left it and where the winch
		// ends, under the hatch: also in valid tunings where the tow ends with the harness rising fast
		// toward the aircraft, or already above the end point and still rising (the speed carried on
		// unlimited took those up to 25 m into the airframe).
		var rides = Rides().Select(r => (r.Name, r.Plan, r.Airframe)).ToList();
		foreach (FultonAirframe airframe in new[] { FultonAirframe.Neptune, FultonAirframe.Il76 })
		{
			rides.Add(("rising fast, short tow", Hard(52f, 100f, 4f, 0f, 26f, 1.06f, 4f, 0f), airframe));
			rides.Add(("rising fast, sharp lift", Hard(60f, 100f, 4f, 8f, 45f, 1.15f, 4f, 0f), airframe));
			rides.Add(("above the end and rising", Hard(52f, 50f, 4f, 0f, 26f, 1.06f, 4f, 10f), airframe));
		}

		foreach ((string name, FultonFlightPlan plan, FultonAirframe airframe) in rides)
		{
			float tow = plan.Tuning.TowSeconds;
			Vector3 forward = Vector3.Normalize(FultonFlightPlanner.AircraftVelocity(plan.Tuning, tow));
			Vector3 up = new(0f, forward.Z, -forward.Y);
			Vector3 start = plan.Evaluate(tow).Harness - plan.AircraftPointAt(tow);
			Vector3 end = FultonWinch.Hatch(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, tow) - up * FultonWinch.BelowHatch -
			              plan.AircraftPointAt(tow);
			for (float w = 0f; w <= FultonWinch.Seconds + 1e-4f; w += 0.05f)
			{
				Vector3 harness = FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, w) - plan.AircraftPointAt(tow + w);
				AssertEx.True(Vector3.Dot(harness, up) <= MathF.Max(Vector3.Dot(start, up), Vector3.Dot(end, up)) + 1e-3f, $"{name}: {w:0.00}s in, too high");
				AssertEx.True(Vector3.Dot(harness, forward) <= MathF.Max(Vector3.Dot(start, forward), Vector3.Dot(end, forward)) + 1e-3f,
					$"{name}: {w:0.00}s in, too far forward");
			}

			Vector3 last = FultonWinch.Harness(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, FultonWinch.Seconds) - plan.AircraftPointAt(tow + FultonWinch.Seconds);
			AssertEx.True(Vector3.Distance(last, end) < 1e-3f, $"{name}: ends just under the hatch");
		}
	}

	[RegressionTest]
	private static void SnatchCameraLooksAtTheFeetWithoutSpinningAndLetsGo()
	{
		Vector3 facing = -Vector3.UnitZ;
		Vector2 ahead = FultonSnatchView.Angles(new Vector3(0f, -1f, -1f), facing);
		AssertEx.Near(180f, MathF.Abs(ahead.X), 1e-3f, "yaw toward -Z");
		AssertEx.Near(45f, ahead.Y, 1e-3f, "pitch positive looking down");
		Vector2 below = FultonSnatchView.Angles(new Vector3(0.02f, -1f, 0.01f), facing);
		AssertEx.Near(180f, MathF.Abs(below.X), 1e-3f, "straight down the yaw is the facing's, not wherever the feet wobble");
		AssertEx.Near(90f, below.Y, 1.5f);
		Vector2 sideways = FultonSnatchView.Angles(new Vector3(1f, -0.2f, 0f), facing);
		AssertEx.Near(90f, sideways.X, 1e-3f);
		AssertEx.True(FultonSnatchView.IsHeld(0f, 0.7f) && FultonSnatchView.IsHeld(0.7f + FultonSnatchView.HoldAfterLiftOffSeconds, 0.7f));
		AssertEx.False(FultonSnatchView.IsHeld(0.7f + FultonSnatchView.HoldAfterLiftOffSeconds + 0.01f, 0.7f), "handed back");
		AssertEx.False(FultonSnatchView.IsHeld(-0.1f, 0.7f));
		AssertEx.True(FultonSnatchView.SwingSeconds < FultonTimingPolicy.Defaults.TowSeconds);
		AssertEx.True(FultonSnatchView.MaxPitch < 85f && FultonSnatchView.MinPitch > 0f);

		// Aimed from the plan's own eye at its feet (FultonDangleRig.TryGetFeetFromEye), through the hold:
		// down in front of the player, never behind them, and steady from frame to frame.
		FultonDanglePlan dangle = Default(out FultonFlightPlan plan);
		Vector2? previous = null;
		for (float tau = 0f; FultonSnatchView.IsHeld(tau, plan.LiftOffTime); tau += 1f / 60f)
		{
			FultonDanglePose pose = dangle.Sample(tau);
			Vector3 feet = (pose[FultonDangleJoint.AnkleLeft] + pose[FultonDangleJoint.AnkleRight]) * 0.5f;
			Vector2 angles = FultonSnatchView.Angles(feet - pose[FultonDangleJoint.Eye], facing);
			AssertEx.True(MathF.Abs(MathF.Abs(angles.X) - 180f) < 60f, $"tau={tau:0.00}: yaw {angles.X:0} with the feet in front");
			AssertEx.True(angles.Y > FultonSnatchView.MinPitch, $"tau={tau:0.00}: looking down at them ({angles.Y:0})");
			var target = new Vector2(angles.X, Math.Clamp(angles.Y, FultonSnatchView.MinPitch, FultonSnatchView.MaxPitch));
			if (previous.HasValue)
			{
				float yaw = MathF.Abs(((target.X - previous.Value.X) % 360f + 540f) % 360f - 180f);
				AssertEx.True(yaw < 4f && MathF.Abs(target.Y - previous.Value.Y) < 4f, $"tau={tau:0.00}: steady ({target} after {previous})");
			}

			previous = target;
		}
	}

	[RegressionTest]
	private static void TheRigPosesEftsSkeletonAfterEftAndPlacesTheCameraAtThePosedEye()
	{
		string rig = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		// Round 10: every bone of EFT's player skeleton, found by name and checked against the bind pose it is solved for.
		string create = FultonWindAndWinchTests.Between(rig, "public static FultonDangleRig Create(", "public void BeginArms(");
		AssertEx.Contains("parent.Find(FultonSkeleton.Name(bone))", create);
		// Round 10 follow-up: checked with EFT's ribcage turn taken out (it refused EFT's own skeleton in game), the bone off named.
		AssertEx.Contains("float worst = FultonSkeleton.Misfit(places, out FultonBone furthest, out NQuaternion turn);", create);
		AssertEx.Contains("if (!(worst <= SkeletonTolerance))", create, "another skeleton is left to EFT's animation");
		AssertEx.Contains("string moved = Moved(places, turn,", create, "and the log names the bones that are off");
		AssertEx.Contains("private const float SkeletonTolerance = 0.10f;", rig);
		string apply = FultonWindAndWinchTests.Between(rig, "private void Apply()", "private void MeasureEye(");
		FultonWindAndWinchTests.AssertBefore(apply, "if (!IsRunning)", "FultonBodySolver.Solve(_input, _output);");
		AssertEx.Contains("!_player.HealthController.IsAlive", apply, "a dead body is EFT's ragdoll's");
		AssertEx.Contains("Stop(\"the player died\");", apply);
		AssertEx.Contains("if (_appliedFrame == Time.frameCount)", apply, "posed once a frame, the same pose again if EFT posed it twice");
		// Where EFT's camera anchor is from the head (logged) and EFT's view are read before the body is posed.
		FultonWindAndWinchTests.AssertBefore(apply, "MeasureEye(cam, head);", "FultonBodySolver.Solve(_input, _output);");
		FultonWindAndWinchTests.AssertBefore(apply, "Quaternion look = cam != null ? cam.rotation : head.rotation;", "Write(arms);");
		// The ring stays on EFT's ring (held at the facing the pose began with): the carrier does the travelling,
		// the pose never moves the player.
		AssertEx.Contains("_input.RingTarget = ToN(RingTarget(spine3, pelvis, body));", apply);
		string ringTarget = FultonWindAndWinchTests.Between(rig, "private Vector3 RingTarget(Transform spine3, Transform pelvis, float body)", "private void Write(float arms)");
		AssertEx.Contains("Vector3 live = spine3.TransformPoint(", ringTarget, "EFT's own ring this frame");
		AssertEx.False(rig.Contains("_player.Transform.position =") || rig.Contains("Teleport("), "no root motion: the carrier moves the player");
		FultonWindAndWinchTests.AssertBefore(apply, "Write(arms);", "_appliedFrame = Time.frameCount;");
		FultonWindAndWinchTests.AssertBefore(apply, "_appliedFrame = Time.frameCount;", "PlaceCamera();", "the camera is placed once the pose is done");
		AssertEx.Contains("_body.Apply(_outside);", apply, "the first-person body is drawn every frame it is posed");
		AssertEx.Contains("_failed = true;", apply, "a failure leaves EFT's own pose");
		AssertEx.Contains("Stop(\"failed\");", apply, "and its own rendering and camera");
		// The camera: at the posed head's eye, reached from where it was put the frame before by EFT's own collision step.
		string view = FultonWindAndWinchTests.Between(rig, "private void View(Quaternion look, float body, float arms)", "private void PlaceCamera()");
		AssertEx.Contains("Vector3 eye = ToU(_output.Eye);", view);
		AssertEx.Contains("Vector3 from = _hasPlaced ? _placedPosition : current != null ? current.transform.position : eye;", view, "from last frame's place, the first time from EFT's own");
		AssertEx.Contains("_viewPosition = FultonRideCamera.Safe(from, rotation, eye);", view);
		AssertEx.Contains("rotation = Quaternion.FromToRotation(wanted, reachable) * look;", view, "the view faces where the head can look");
		AssertEx.Contains("if (_output.LookLimited && body >= 0.99f)", view, "the look is held at the neck's range only once the body is fully posed");
		AssertEx.Contains("return IsRunning && _hasView && _appliedFrame == Time.frameCount;", rig, "the camera patch uses only this frame's pose");
		string stop = FultonWindAndWinchTests.Between(rig, "public void Stop(string why = \"the ride ended\")", "public static void ApplyFor(");
		AssertEx.Contains("_body.Restore(why);", stop, "EFT's rendering back on every stop");
		AssertEx.Contains("FultonRideCamera.Restore();", stop, "and its near plane");
		string feet = FultonWindAndWinchTests.Between(rig, "public bool TryGetFeetFromEye(out Vector3 direction)", "\n\t}\n");
		AssertEx.Contains("direction = _site.ToWorldDirection(feet - pose[FultonDangleJoint.Eye]);", feet, "the snatch camera aims along the plan's own eye-to-feet");

		string camera = FultonWindAndWinchTests.Read("project/SamSWAT.FireSupport/Unity/Fulton/FultonRideCamera.cs");
		AssertEx.Contains("return state.CalculateSafePosition(from, rotation, to);", camera, "EFT's own first-person collision step");
		AssertEx.Contains("AccessTools.Field(typeof(PlayerCameraController), \"_currentCameraState\")", camera);
		AssertEx.Contains("s_nearCamera.nearClipPlane = s_savedNear;", camera, "the near plane goes back");
		string settings = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("RideNearClip = config.Bind(DeveloperSection, \"Ride near clip (m)\", 0f,", settings, "an experiment, off by default");
		AssertEx.Contains("RideEyeForward = config.Bind(DeveloperSection, \"Ride eye forward (m)\", 0f,", settings, "an experiment, off by default");

		string patches = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Patches/FultonDanglePatches.cs");
		AssertEx.Contains("AccessTools.Method(typeof(Player), nameof(Player.LateUpdate))", patches);
		AssertEx.Contains("AccessTools.Method(typeof(PlayerCameraController), nameof(PlayerCameraController.LateUpdate))", patches);
		AssertEx.Contains("[PatchPostfix]\n\tprivate static void Postfix(Player __instance)", patches, "after EFT's own late update");
		AssertEx.False(patches.Contains("[PatchPrefix]"), "the body is never posed ahead of EFT's own pass over it");
		AssertEx.Contains("player.PointOfView != EPointOfView.FirstPerson", patches, "first person only");
		AssertEx.Contains("!ReferenceEquals(player, rig.Player)", patches, "only the carried player");
		AssertEx.Contains("FultonRideCamera.Remember(__instance);", patches);
		AssertEx.Contains("FultonRideCamera.Place(camera, position, rotation);", patches);
		foreach (string postfix in new[] { "private static void Postfix(Player __instance)", "private static void Postfix(PlayerCameraController __instance)" })
		{
			AssertEx.Contains("catch (Exception)", FultonWindAndWinchTests.Between(patches, postfix, "\n\t}\n"), $"{postfix}: cosmetic, never into EFT's update");
		}
	}

	[RegressionTest]
	private static void ThePickupStartsAndEndsTheBodyOnTheLineAndTheSnatchCamera()
	{
		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string prepare = FultonWindAndWinchTests.Between(sequence, "private void PrepareBodyOnTheLine()", "private void HoldClipInHand()");
		// Round 11: the same rig poses the suit-up at the kit, so it is made when either setting is on.
		AssertEx.Contains("if (_options.IsCargo || !((FultonSettings.BodyOnTheLine?.Value ?? true) || (FultonSettings.SuitUp?.Value ?? true)))", prepare);
		AssertEx.Contains("FultonDangle.Plan(_plan, _site.Airframe,", prepare, "the flown plan and airframe");
		AssertEx.Contains("-System.Numerics.Vector3.UnitZ", prepare, "facing the incoming aircraft");
		AssertEx.Contains("_dangle = FultonDangleRig.Create(_player, plan, _site, AimClipAfterPose);", prepare);
		// Round 10: from the brace the hands take the harness's handles; the right one catches the carabiner.
		string brace = FultonWindAndWinchTests.Between(sequence, "private void BeginBrace()", "/// <summary>The kit paying for this pickup");
		FultonWindAndWinchTests.AssertBefore(brace, "AttachHarness();", "_dangle?.BeginArms(_harness);");
		string attach = FultonWindAndWinchTests.Between(sequence, "private void AttachHarness()", "private void DetachHarness()");
		FultonWindAndWinchTests.AssertBefore(attach, "_harness = FultonHarnessProp.Attach(spine);", "_harness?.Fit(_player);",
			"fitted over what the player wears, at the brace");
		// Round 11: a harness put on in the suit-up (or still packed in the kit) is kept, and fitted only if it was not yet.
		FultonWindAndWinchTests.AssertBefore(attach, "if (_harness != null && spine != null)", "_harness = FultonHarnessProp.Attach(spine);");
		AssertEx.Contains("bool worn = _harness.IsOn(spine);", attach);
		AssertEx.Contains("_harness.Wear(spine);", attach, "on the body, the carabiner shown for the clip-in");
		FultonWindAndWinchTests.AssertBefore(attach, "if (!_harnessFitted)", "_harness.Fit(_player);");
		string tickBrace = FultonWindAndWinchTests.Between(sequence, "private void TickBrace()", "/// <summary>\n\t/// The body on the line (FultonDangle)");
		FultonWindAndWinchTests.AssertBefore(tickBrace, "_clipIn.Tick(_clock - _braceStartClock, upper, aircraft)", "HoldClipInHand();");
		FultonWindAndWinchTests.AssertBefore(tickBrace, "_clipIn.Finish();", "_dangle?.SetHold(null, Quaternion.identity, 0f);", "the carabiner is let go at the catch");
		string hold = FultonWindAndWinchTests.Between(sequence, "private void HoldClipInHand()", "private void AimClipAfterPose()");
		AssertEx.Contains("_clipIn.HandWeight", hold);
		AssertEx.Contains("FultonBodySolver.CarabinerBackOfHandTurn", hold);
		AssertEx.Contains("_harness.TryGetClipGrip(backOfHand, out Vector3 grip, out Quaternion rotation)", hold);
		string hookUp = FultonWindAndWinchTests.Between(sequence, "_lifecycle.TryAdvance(FultonPhase.Towing);", "TickTow(0f);");
		AssertEx.Contains("_dangle?.Begin(_harness);", hookUp);
		string tow = FultonWindAndWinchTests.Between(sequence, "private void TickTow(float dt)", "private System.Numerics.Vector3 Hatch(float tau)");
		FultonWindAndWinchTests.AssertBefore(tow, "_dangle?.SetTime(tau);", "DriveSnatchCamera(tau);");
		// Turned off mid-ride, the body goes back to EFT's animation there and then.
		FultonWindAndWinchTests.AssertBefore(tow, "if (_dangle != null && !(FultonSettings.BodyOnTheLine?.Value ?? true))", "_dangle.FadeOut(DangleFadeOutSeconds);");
		// Every way the ride ends hands the body, EFT's rendering and the camera back.
		foreach ((string start, string end, string call) in new[]
		         {
			         ("private void SetDown()", "_holdAfterExtraction = false;", "_dangle?.Stop(\"set down at the pickup point\");"),
			         ("private void BeginRecovery(", "_recovering = true;", "_dangle?.FadeOut(DangleFadeOutSeconds);"),
			         ("private void HandleDeath()", "_holdAfterExtraction = false;", "_dangle?.Stop(\"the player died\");"),
			         ("private void ReleasePlayer(bool restoreHands)", "_carrier.Release(restoreHands);", "_dangle?.Stop("),
			         ("private void DisposeProps()", "DetachHarness();", "_dangle?.Stop("),
		         })
		{
			AssertEx.Contains(call, FultonWindAndWinchTests.Between(sequence, start, end), start);
		}

		foreach (string exit in new[] { "public bool TryCancel(string reason)", "public void AbortInitialization(string reason)", "public void AbortForTeardown(string reason)",
			         "private void MissPickup(string message, string detail)", "private bool TryCreateAircraft()" })
		{
			AssertEx.Contains("ReleasePlayer(", FultonWindAndWinchTests.Between(sequence, exit, "\n\t}\n"), $"{exit}: releases the player (and the body)");
		}

		string camera = FultonWindAndWinchTests.Between(sequence, "private void DriveSnatchCamera(float tau)", "/// <summary>From <paramref name=\"tau\"/> seconds after the catch");
		// First person only (in third person the look turns the body), and once left it stays the player's.
		AssertEx.Contains("if (!(FultonSettings.SnatchCamera?.Value ?? true) || _player.PointOfView != EPointOfView.FirstPerson)", camera);
		AssertEx.Contains("_snatchViewDone = _snatchViewStarted;", camera);
		AssertEx.Contains("FultonSnatchView.IsHeld(tau, _plan.LiftOffTime)", camera);
		AssertEx.Contains("Mathf.Clamp(angles.Y, FultonSnatchView.MinPitch, FultonSnatchView.MaxPitch)", camera);
		AssertEx.Contains("_dangle.TryGetFeetFromEye(out Vector3 feet)", camera, "on the feet where the body on the line has them");
		AssertEx.Contains("_player.Rotation = _snatchView;", camera);
		AssertEx.Contains("catch (Exception ex)", camera);
		// Round 20: before the catch it points along the player's lanyard to the can's master link.
		AssertEx.Contains("_lastLineUpper = lanyard ? _kit.LineOrigin : via ?? upper;", sequence, "the carabiner is aimed up the line again once the body is posed");

		string settings = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("BodyOnTheLine = config.Bind(Section, \"Body on the line\", true,", settings);
		AssertEx.Contains("FirstPersonBody = config.Bind(Section, \"First-person body on the line\", true,", settings);
		AssertEx.Contains("SnatchCamera = config.Bind(Section, \"Snatch camera\", true,", settings);

		// The Blender preview flies the same dangle (plan-export --dangle) and mirrors the snatch camera.
		string export = FultonWindAndWinchTests.Read("extras/fulton-assets/plan-export/Program.cs");
		AssertEx.Contains("FultonDangle.Plan(plan, airframe, windSite, -System.Numerics.Vector3.UnitZ)", export);
		string preview = FultonWindAndWinchTests.Read("extras/fulton-assets/preview_sequence.py");
		AssertEx.Contains($"SNATCH_SWING, SNATCH_HOLD, SNATCH_MIN_PITCH, SNATCH_MAX_PITCH = {FultonSnatchView.SwingSeconds:0.0}, " +
		                  $"{FultonSnatchView.HoldAfterLiftOffSeconds:0.0}, {FultonSnatchView.MinPitch:0.0}, {FultonSnatchView.MaxPitch:0.0}", preview);
		AssertEx.Contains("FP_HIDDEN = (\"FigHead\", \"FigHelmet\")", preview,
			"the preview's first person draws what the game's does on the line: the body and its gear, not the head or (from inside) the helmet");
	}
}
