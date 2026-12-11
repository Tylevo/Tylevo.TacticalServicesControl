using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// Round 7 (after the third playtest): the balloon leaning in the wind with the approach flown into
/// it, the winch up to the hatch before the extraction, the go-around when the player is not braced
/// in time, the pilot's callouts, the night lights, the wind roar and the radio squelch, and the
/// cargo Fulton's settlement rules.
/// </summary>
internal static class FultonWindAndWinchTests
{
	[RegressionTest]
	private static void CalmPlansAreUnchangedAndALeaningLineIsCaughtWhereItIs()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		FultonFlightPlan calm = FultonFlightPlanner.Plan(d);
		FultonFlightPlan zero = FultonFlightPlanner.Plan(d, FultonFlightPlanner.DefaultHarnessHeight, 0f);
		AssertEx.Equal(0f, calm.CatchZ, "calm air: the catch is straight over the kit");
		AssertEx.Equal(calm.CatchHeight, zero.CatchHeight);
		AssertEx.Equal(calm.Samples.Length, zero.Samples.Length);
		AssertEx.Equal(calm.Samples[^1].Harness, zero.Samples[^1].Harness, "no lean flies the same plan as before");

		float catchDistance = d.LineLengthMeters / d.SlackRatio;
		foreach (float lean in new[] { 4f, 9f, FultonWindMath.MaxLeanDegrees })
		{
			FultonFlightPlan plan = FultonFlightPlanner.Plan(d, FultonFlightPlanner.DefaultHarnessHeight, lean);
			Vector3 harness = new(0f, plan.HarnessHeight, 0f);
			AssertEx.True(plan.CatchZ < 0f, "the line leans toward the incoming aircraft (downwind, the approach into the wind)");
			AssertEx.Near(catchDistance, Vector3.Distance(harness, plan.CatchPoint), 1e-3f, "as much line, as slack, as in calm air");
			float measured = MathF.Atan2(-plan.CatchZ, plan.CatchHeight - plan.HarnessHeight) * 180f / MathF.PI;
			AssertEx.Near(lean, measured, 1e-3f);
			AssertEx.True(plan.CatchHeight < calm.CatchHeight, "a leaning line is caught lower");
			AssertEx.Equal(plan.CatchPoint, plan.GetApproachPoint(0f));
			AssertEx.Near(plan.CatchZ - d.AircraftSpeedMetersPerSecond * d.AircraftApproachSeconds,
				plan.GetApproachPoint(d.AircraftApproachSeconds).Z, 1e-3f, "the approach runs into the leaning catch point");
			AssertEx.True(Vector3.Distance(plan.AircraftPointAt(0f), plan.CatchPoint) < 1e-4f, "the tow starts at the catch point");
			AssertEx.True(Vector3.Distance(plan.Samples[0].AircraftCatchPoint, plan.CatchPoint) < 1e-4f);
			// The balloon rides further up the same straight line.
			Vector3 balloon = plan.PointAboveCatch(9f);
			Vector3 a = Vector3.Normalize(plan.CatchPoint - harness);
			Vector3 b = Vector3.Normalize(balloon - harness);
			AssertEx.True(Vector3.Dot(a, b) > 0.99999f, "the harness, the catch point and the balloon are on one line");
			AssertEx.True(FultonFlightPlanner.IsAcceptable(plan, out string reason), $"lean {lean}: {reason}");
			AssertEx.True(plan.LiftOffTime > 0f && plan.PeakLiftAcceleration <= d.MaxLiftAcceleration + 1e-3f);
		}

		AssertEx.Throws<ArgumentOutOfRangeException>(() => FultonFlightPlanner.Plan(d, 1.35f, FultonFlightPlanner.MaxLeanDegrees + 1f));
		AssertEx.Throws<ArgumentOutOfRangeException>(() => FultonFlightPlanner.Plan(d, 1.35f, -1f));
	}

	[RegressionTest]
	private static void WindLeansTheLineAndPointsTheApproachIntoIt()
	{
		AssertEx.Equal(0f, FultonWindMath.LeanDegrees(0f));
		AssertEx.Equal(0f, FultonWindMath.LeanDegrees(FultonWindMath.CalmStrength), "calm air leaves the line upright");
		AssertEx.Equal(0f, FultonWindMath.LeanDegrees(float.NaN));
		float previous = 0f;
		for (float s = FultonWindMath.CalmStrength + 0.01f; s <= 1.5f; s += 0.05f)
		{
			float lean = FultonWindMath.LeanDegrees(s);
			AssertEx.True(lean >= previous - 1e-5f, "stronger wind never leans the line less");
			AssertEx.True(lean <= FultonWindMath.MaxLeanDegrees && lean <= FultonFlightPlanner.MaxLeanDegrees);
			previous = lean;
		}

		AssertEx.True(FultonWindMath.LeanDegrees(0.5f) > 5f, "a moderate wind visibly leans the line");
		// The wind blows toward +X: into it is toward -X (270 degrees), and the balloon streams to +X (90).
		AssertEx.Near(270f, FultonWindMath.IntoWindYaw(1f, 0f), 1e-3f);
		AssertEx.Near(90f, FultonWindMath.DownwindYaw(1f, 0f), 1e-3f);
		AssertEx.Near(180f, FultonWindMath.IntoWindYaw(0f, 0.4f), 1e-3f);
		AssertEx.Near(10f, FultonWindMath.LeanAlongApproach(10f, 0f), 1e-3f);
		AssertEx.Near(10f * MathF.Cos(MathF.PI / 8f), FultonWindMath.LeanAlongApproach(10f, -22.5f), 0.051f);
		AssertEx.Equal(0f, FultonWindMath.LeanAlongApproach(10f, 67.5f), "a heading far off the wind is flown as in calm air");
		AssertEx.Equal(0f, FultonWindMath.LeanAlongApproach(10f, 180f), "never a lean away from the aircraft");
	}

	[RegressionTest]
	private static void WinchReelsThePlayerToTheHatchAndTheViewFadesAsTheyArrive()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		foreach (float lean in new[] { 0f, 10f })
		{
			FultonFlightPlan plan = FultonFlightPlanner.Plan(d, FultonFlightPlanner.DefaultHarnessHeight, lean);
			foreach (FultonAirframe airframe in new[] { FultonAirframe.Neptune, FultonAirframe.Il76 })
			{
				float behind = airframe.ReleaseBehindCatch;
				float above = airframe.ReleaseAboveCatch;
				Vector3 start = FultonWinch.Harness(plan, behind, above, 0f);
				AssertEx.True(Vector3.Distance(start, plan.Evaluate(d.TowSeconds).Harness) < 1e-3f, "the winch starts where the tow ends");
				Vector3 end = FultonWinch.Harness(plan, behind, above, FultonWinch.Seconds);
				Vector3 hatch = FultonWinch.Hatch(plan, behind, above, d.TowSeconds + FultonWinch.Seconds);
				AssertEx.Near(FultonWinch.BelowHatch, Vector3.Distance(end, hatch), 1e-3f, "it ends just under the hatch");
				AssertEx.True(end.Y < hatch.Y, "under it, not in the airframe");

				float previousGap = float.MaxValue;
				Vector3 previousRelative = start - plan.AircraftPointAt(d.TowSeconds);
				for (float t = 0.1f; t <= FultonWinch.Seconds + 1e-3f; t += 0.1f)
				{
					Vector3 harness = FultonWinch.Harness(plan, behind, above, t);
					Vector3 relative = harness - plan.AircraftPointAt(d.TowSeconds + t);
					float gap = Vector3.Distance(harness, FultonWinch.Hatch(plan, behind, above, d.TowSeconds + t));
					AssertEx.True(gap <= previousGap + 0.05f, $"reeled steadily in at {t:0.0}s");
					AssertEx.True(Vector3.Distance(relative, previousRelative) / 0.1f < 60f, $"no faster than a fast winch at {t:0.0}s");
					AssertEx.True(harness.Y > plan.HarnessHeight + FultonFlightPlanner.MinTowEndHeight, "never back down near the ground");
					previousGap = gap;
					previousRelative = relative;
				}
			}
		}

		AssertEx.Equal(0f, FultonWinch.Fade(0f));
		AssertEx.Equal(0f, FultonWinch.Fade(FultonWinch.Seconds - FultonWinch.FadeSeconds - 0.01f), "the view stays clear until the hatch is close");
		AssertEx.Near(1f, FultonWinch.Fade(FultonWinch.Seconds), 1e-5f, "black as the hatch is reached");
		AssertEx.Near(1f, FultonWinch.Fade(FultonWinch.Seconds + 3f), 1e-5f, "and black while the raid ends");
		float last = 0f;
		for (float t = 0f; t <= FultonWinch.Seconds; t += 0.05f)
		{
			AssertEx.True(FultonWinch.Fade(t) >= last - 1e-6f);
			last = FultonWinch.Fade(t);
		}
	}

	[RegressionTest]
	private static void ExtractionWaitsForTheWinchAndTheValidatorClearsIt()
	{
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string tow = Between(sequence, "private void TickTow(float dt)", "private System.Numerics.Vector3 Hatch(float tau)");
		AssertEx.Contains("FultonSiteValidator.HarnessAt(_plan, _site.Airframe, tau)", tow, "the flown tow and winch are the validated ones");
		AssertEx.Contains("_ride.Fade = FultonWinch.Fade(winchTime);", tow);
		AssertEx.Contains("winchTime >= FultonWinch.Seconds", tow, "the extraction is called only once the winch has reached the hatch");
		string complete = Between(sequence, "private void CompleteTow()", "private void SetDown()");
		AssertBefore(complete, "_lifecycle.TryRequestExtraction(IsPlayerAlive())", "_options.ExtractionEndpoint(_player)");
		AssertEx.Contains("_lifecycle.MarkExtractionFailed();", complete, "a failed extraction is never reported as one");
		AssertEx.Contains("SetDown();", complete, "development runs and failed extractions set the player down at the pickup point");
		string setDown = Between(sequence, "private void SetDown()", "private void BeginRecovery(");
		AssertEx.Contains("_carrier.Carry(_site.KitPosition);", setDown, "set down on the ground the site was cleared on");
		AssertEx.Contains("ReleasePlayer(restoreHands: alive);", setDown);
		AssertEx.Contains("ExtractionHoldTimeoutSeconds = FultonSiteValidator.ExtractionHoldSeconds - 0.5f", sequence);

		string validator = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSiteValidator.cs");
		string heading = Between(validator, "private static bool IsHeadingClear(", "public static System.Numerics.Vector3 HarnessAt(");
		AssertEx.Contains("float winchEnd = towSeconds + FultonWinch.Seconds;", heading);
		AssertEx.Contains("float holdEnd = winchEnd + ExtractionHoldSeconds;", heading);
		AssertEx.Contains("for (float t = CorridorStep; t <= winchEnd + 0.001f; t += CorridorStep)", heading, "the body corridor runs to the hatch");
		AssertEx.Contains("for (float t = winchEnd; t <= holdEnd + 0.001f; t += 0.5f)", heading, "the hold at the hatch is kept out of boundary zones");
		AssertEx.Contains("FultonWinch.Hatch(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, t)", heading, "the winch line is checked too");
		AssertEx.Contains("plan.AircraftPointAt(t)", heading, "the climb-out follows the leaning plan's catch point");
	}

	[RegressionTest]
	private static void SitesInWindFlyTheLeaningPlanTheyWereClearedFor()
	{
		string validator = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSiteValidator.cs");
		string evaluate = Between(validator, "public static FultonSiteResult EvaluateAt(", "private static FultonFlightPlan PlanForHeading(");
		AssertEx.Contains("float preferred = wind.IsWindy ? wind.IntoWindYaw : viewYaw + 180f;", evaluate, "into the wind first, else toward the view");
		AssertEx.Contains("IsLineColumnClear(site, headingPlan, out lastDetail)", evaluate, "the leaning line and balloon must be clear");
		AssertEx.Contains("return FultonSiteResult.Valid(site, headingPlan);", evaluate);
		string forHeading = Between(validator, "private static FultonFlightPlan PlanForHeading(", "private static bool IsLineColumnClear(");
		AssertEx.Contains("FultonFlightPlanner.IsAcceptable(leaning, out string reason)", forHeading, "an unflyable lean falls back to calm");
		AssertEx.Contains("plan.CatchZ))", validator, "the airdrop joins the leaning approach");
		AssertEx.Contains("FultonSettings.IntoWind", validator, "the wind setting switches it off");

		foreach (string path in new[] { "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs", "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonKitItem.cs" })
		{
			AssertEx.Contains("Plan ?? plan;", Read(path), $"{path} flies the plan the site was cleared for");
		}

		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("private Vector3 BalloonStation() => _site.ToWorld(_plan.PointAboveCatch(BalloonAboveCatch));", sequence,
			"the balloon rides up the leaning line");
		AssertEx.Contains("Quaternion.Euler(0f, _wind.IntoWindYaw, 0f)", sequence, "nose into the wind");
	}

	[RegressionTest]
	private static void DropRunsJoinALeaningApproach()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(d, FultonFlightPlanner.DefaultHarnessHeight, 12f);
		AssertEx.True(FultonDropPlanner.TryPlan(d, plan.CatchHeight, new Vector3(1.8f, 0f, -0.6f), 1, out FultonDropPlan? drop, out string reason,
			catchOffsetZ: plan.CatchZ), reason);
		FultonDropAircraftPose join = drop!.SampleAircraft(drop.JoinTime);
		AssertEx.True(Vector3.Distance(join.CatchPoint, plan.GetApproachPoint(d.AircraftApproachSeconds)) < 0.5f,
			$"join {join.CatchPoint} vs leaning approach start {plan.GetApproachPoint(d.AircraftApproachSeconds)}");
	}

	internal static string Read(string relative) =>
		// Checkouts on Windows may have CRLF line endings; the checks are written with LF.
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");

	internal static string Between(string text, string start, string end)
	{
		int a = text.IndexOf(start, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {start}");
		int b = text.IndexOf(end, a + start.Length, StringComparison.Ordinal);
		AssertEx.True(b >= 0, $"Missing after {start}: {end}");
		return text.Substring(a, b - a);
	}

	internal static void AssertBefore(string text, string first, string second, string? message = null)
	{
		int a = text.IndexOf(first, StringComparison.Ordinal);
		int b = text.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {first}");
		AssertEx.True(b >= 0, $"Missing: {second}");
		AssertEx.True(a < b, message ?? $"'{first}' must come before '{second}'.");
	}
}

internal static class FultonGoAroundTests
{
	private const float BalloonAboveCatch = 9f;

	private static FultonGoAroundPlan PlanOrFail(FultonFlightPlan plan, int side, float? breakOff = null)
	{
		float b = breakOff ?? Math.Max(plan.Tuning.BraceLeadSeconds, FultonGoAroundPlanner.MinBreakOffSeconds);
		AssertEx.True(FultonGoAroundPlanner.TryPlan(plan, b, BalloonAboveCatch, side, out FultonGoAroundPlan? goAround, out string reason),
			$"side {side}: {reason}");
		return goAround!;
	}

	[RegressionTest]
	private static void GoAroundLeavesTheApproachSmoothlyAndComesBackOntoIt()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		foreach (float lean in new[] { 0f, 12f })
		{
			FultonFlightPlan plan = FultonFlightPlanner.Plan(d, FultonFlightPlanner.DefaultHarnessHeight, lean);
			foreach (int side in new[] { 1, -1 })
			{
				FultonGoAroundPlan goAround = PlanOrFail(plan, side);
				FultonDropAircraftPose first = goAround.Sample(0f);
				AssertEx.True(Vector3.Distance(first.CatchPoint, plan.GetApproachPoint(goAround.BreakOffSecondsBeforeCatch)) < 0.05f,
					"it breaks off from where it is on the approach");
				AssertEx.Near(0f, first.BankDegrees, 0.5f, "wings level as it breaks off");
				AssertEx.Near(d.AircraftSpeedMetersPerSecond, first.Speed, 0.01f);

				FultonDropAircraftPose join = goAround.Sample(goAround.JoinTime);
				AssertEx.True(Vector3.Distance(join.CatchPoint, plan.GetApproachPoint(d.AircraftApproachSeconds)) < 0.5f,
					$"back at the approach start: {join.CatchPoint}");
				AssertEx.Near(0f, join.BankDegrees, 1f, "wings level on the approach");
				AssertEx.Near(0f, join.PitchDegrees, 0.5f, "level on the approach");
				AssertEx.Near(d.AircraftSpeedMetersPerSecond, join.Speed, 0.05f);
				AssertEx.Near(goAround.JoinTime + d.AircraftApproachSeconds, goAround.SecondsToNewCatch, 1e-4f);
				AssertEx.True(goAround.AddedSeconds > 25f && goAround.AddedSeconds < 60f, $"one more pass takes {goAround.AddedSeconds:0} s");
				AssertEx.True(goAround.MaxBankDegrees <= FultonDropPlanner.MaxBankDegrees + 0.5f);
				AssertEx.True(side * goAround.Sample(goAround.JoinTime * 0.5f).CatchPoint.X > FultonDropPlanner.MinTurnRadius,
					"the racetrack goes out to its own side");

				float dt = 0.05f;
				FultonDropAircraftPose previous = first;
				for (float t = dt; t <= goAround.JoinTime + 1f; t += dt)
				{
					FultonDropAircraftPose pose = goAround.Sample(t);
					float moved = Vector3.Distance(pose.CatchPoint, previous.CatchPoint);
					AssertEx.True(moved <= FultonDropPlanner.ReturnLegSpeed * dt * 1.05f + 1e-3f, $"jumped {moved:0.00} m at {t:0.00}s");
					AssertEx.True(MathF.Abs(pose.BankDegrees - previous.BankDegrees) <= 30f * dt, $"bank snaps at {t:0.00}s");
					AssertEx.True(MathF.Abs(pose.PitchDegrees) <= FultonGoAroundPlanner.MaxPullUpDegrees + 1f, $"pitch {pose.PitchDegrees:0.0} at {t:0.00}s");
					AssertEx.True(pose.CatchPoint.Y >= plan.CatchHeight - 0.01f, "never below the catch height");
					previous = pose;
				}
			}
		}
	}

	[RegressionTest]
	private static void GoAroundPullsUpClearOverTheBalloonAndNeverNearTheLine()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		foreach (float lean in new[] { 0f, 12f })
		{
			FultonFlightPlan plan = FultonFlightPlanner.Plan(d, FultonFlightPlanner.DefaultHarnessHeight, lean);
			Vector3 harness = new(0f, plan.HarnessHeight, 0f);
			Vector3 balloon = plan.PointAboveCatch(BalloonAboveCatch);
			FultonGoAroundPlan goAround = PlanOrFail(plan, 1);
			AssertEx.True(goAround.PassHeight >= balloon.Y + FultonGoAroundPlanner.BalloonRadius + FultonGoAroundPlanner.ClearAboveBalloon - 1e-3f);
			FultonDropAircraftPose over = goAround.Sample(goAround.BalloonSeconds);
			AssertEx.Near(balloon.Z, over.CatchPoint.Z, 0.5f, "over the balloon at BalloonSeconds");
			AssertEx.Near(goAround.PassHeight, over.CatchPoint.Y, 0.05f, "at the pass height when it gets there");
			for (float t = 0f; t <= goAround.JoinTime; t += 0.1f)
			{
				Vector3 p = goAround.Sample(t).CatchPoint;
				// Nearest point of the line (harness to balloon) to the yoke lock.
				Vector3 along = balloon - harness;
				float u = Math.Clamp(Vector3.Dot(p - harness, along) / along.LengthSquared(), 0f, 1f);
				float clearance = Vector3.Distance(p, harness + along * u);
				AssertEx.True(clearance > FultonAirframe.Il76.HalfSpan * 0.5f + 8f || p.Y > balloon.Y + FultonGoAroundPlanner.BalloonRadius + 10f,
					$"lean {lean}: {clearance:0.0} m from the line at {p.Y:0} m up, t={t:0.0}s");
			}
		}

		// Too short a break-off would need too steep a pull-up: it is refused, and the sequence never asks for one.
		FultonFlightPlan calm = FultonFlightPlanner.Plan(d);
		AssertEx.False(FultonGoAroundPlanner.TryPlan(calm, 1f, BalloonAboveCatch, 1, out _, out string reason));
		AssertEx.Contains("pull-up", reason);
		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("Mathf.Max(_tuning.BraceLeadSeconds, FultonGoAroundPlanner.MinBreakOffSeconds)", sequence);
	}

	[RegressionTest]
	private static void GoAroundTurnsMirrorAndFitThePaymentWindow()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(d);
		FultonGoAroundPlan right = PlanOrFail(plan, 1);
		FultonGoAroundPlan left = PlanOrFail(plan, -1);
		for (float t = 0f; t <= right.JoinTime; t += 1.5f)
		{
			Vector3 a = right.Sample(t).CatchPoint;
			Vector3 b = left.Sample(t).CatchPoint;
			AssertEx.True(Vector3.Distance(a, new Vector3(-b.X, b.Y, b.Z)) < 0.05f, $"not mirrored at {t:0.0}s");
		}

		// A phone pickup that is set down beside the player: the second catch is well inside the window.
		float window = FultonTimingPolicy.MaxPreCatchSeconds - FultonDropPlanner.PreCatchMarginSeconds;
		float secondCatch = d.PreCatchSeconds - right.BreakOffSecondsBeforeCatch + right.SecondsToNewCatch;
		AssertEx.True(secondCatch < window, $"second catch {secondCatch:0} s after the order");

		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string plan2 = FultonWindAndWinchTests.Between(sequence, "private void PlanGoAround()", "private void ScheduleAircraftEffects()");
		AssertEx.Contains("_options.PreCatchBudgetSeconds.HasValue && secondCatch - _launchClock > _options.PreCatchBudgetSeconds.Value", plan2,
			"a paid pickup never goes around past its payment window");
		AssertEx.Contains("FultonSiteValidator.IsGoAroundClear(_site, candidate, out detail)", plan2, "the go-around is cleared like the drop run");
		AssertEx.Contains("FultonSettings.GoAround", plan2);
		AssertEx.Contains("_options.IsCargo", plan2, "the cargo needs no bracing, so no go-around");
		string service = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		AssertEx.Contains("preCatchBudgetSeconds: FultonTimingPolicy.MaxPreCatchSeconds - FultonDropPlanner.PreCatchMarginSeconds", service);
		string preparation = FultonWindAndWinchTests.Between(sequence, "private void TickPreparation()", "private void LineUpCallout()");
		FultonWindAndWinchTests.AssertBefore(preparation, "!IsReadyToBrace(out string notReady)", "BeginBrace();",
			"readiness is judged before the brace, so a player away from the kit gets the go-around instead of a miss");
		AssertEx.Contains("_goAroundStart < 0f", preparation, "only one go-around");
		string start = FultonWindAndWinchTests.Between(sequence, "private void StartGoAround(string reason)", "private void BeginBrace()");
		AssertEx.Contains("_goAroundStart = _catchTime - _goAround.BreakOffSecondsBeforeCatch;", start, "from the exact break-off point: no jump");
		AssertEx.Contains("FultonEffectSchedule.ForGoAround(", start);
	}

	[RegressionTest]
	private static void GoAroundEffectsPassOverheadThenComeBackLit()
	{
		var schedule = FultonEffectSchedule.ForGoAround(15f, 3f, 61f, 7f);
		AssertEx.SequenceEqual(new[] { 18f, 61f }, schedule.PassTimes.ToArray());
		AssertEx.SequenceEqual(new[] { 18f + FultonEffectSchedule.PullUpFlareDelay, 61f + FultonEffectSchedule.CatchFlareDelay },
			schedule.FlareTimes.ToArray());
		AssertEx.True(schedule.LandingLightsOn(16f), "on through the pull-up toward the player");
		AssertEx.False(schedule.LandingLightsOn(30f), "off on the racetrack");
		AssertEx.True(schedule.LandingLightsOn(61f - 7f - 1f), "on again for the approach");
		AssertEx.False(schedule.LandingLightsOn(70f));
	}
}

internal static class FultonCalloutAndLightTests
{
	[RegressionTest]
	private static void PilotCallsSayHowFarOutTheAircraftIs()
	{
		AssertEx.Equal("Skyhook 17: Line in sight.", FultonCallouts.Say("Line in sight."));
		AssertEx.Equal("two minutes out", FultonCallouts.TimeOut(118f));
		AssertEx.Equal("a minute and a half out", FultonCallouts.TimeOut(92f));
		AssertEx.Equal("one minute out", FultonCallouts.TimeOut(58f));
		AssertEx.Equal("45 seconds out", FultonCallouts.TimeOut(46f));
		AssertEx.Equal("20 seconds out", FultonCallouts.TimeOut(18f));
		AssertEx.Equal("seconds out", FultonCallouts.TimeOut(4f));
		AssertEx.Equal("seconds out", FultonCallouts.TimeOut(float.NaN));

		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		foreach (string call in new[] { "Line in sight.", "Hook-up! We have you.", "Reeling you in.", "Going around: one more pass", "Kit away." })
		{
			AssertEx.Contains(call, sequence);
		}

		AssertEx.Contains("Notify(FultonCallouts.Say(message));", sequence);
		AssertEx.Contains("FultonSounds.RadioSquelch", sequence, "each call comes in over the radio");
	}

	[RegressionTest]
	private static void NightLightsFlashOnTheBalloonAndMarkTheLineInTheDark()
	{
		AssertEx.Equal(0f, FultonLampPattern.Darkness(30f), "broad day");
		AssertEx.Equal(1f, FultonLampPattern.Darkness(-12f), "night");
		AssertEx.Equal(0f, FultonLampPattern.Darkness(float.NaN));
		float dusk = FultonLampPattern.Darkness(0f);
		AssertEx.True(dusk > 0.3f && dusk < 0.7f, $"dusk {dusk:0.00}");
		int bright = 0;
		int samples = 0;
		for (float t = 0f; t < 10f; t += 0.001f)
		{
			samples++;
			if (FultonLampPattern.BalloonStrobe(t) > 0.5f)
			{
				bright++;
			}
		}

		float duty = bright / (float)samples;
		AssertEx.True(duty > 0.05f && duty < 0.1f, $"a short flash a second ({duty:0.000} of the time)");
		AssertEx.Equal(1f, FultonLampPattern.BalloonStrobe(0.02f));

		string lights = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonBalloonLights.cs");
		AssertEx.Contains("FultonSettings.NightLights", lights);
		// From the ground the envelope hides a strobe on its top: a second one under the belly flashes
		// with it, and both ride the envelope while it is still filling.
		AssertEx.Contains("_balloon.EnvelopePoint(_topLocal)", lights, "the top strobe rides the envelope");
		AssertEx.Contains("_balloon.EnvelopePoint(_bellyLocal)", lights, "a belly strobe for those below");
		AssertEx.Contains("_strobeLight.transform.position = belly", lights, "the real light is under the belly");
		AssertEx.Contains("tether.TryPointFromUpper(LineLampDepths[i]", lights, "the line lamps ride the drawn line");
		AssertEx.Contains("Mathf.InverseLerp(0.15f, 0.6f, darkness)", lights, "line lamps only from dusk on");
	}

	[RegressionTest]
	private static void WindRoarLoopsSeamlesslyAndTheSquelchIsShort()
	{
		float[] wind = FultonAudioMath.WindRoarLoopSamples();
		AssertEx.Equal((int)(FultonAudioMath.WindLoopSeconds * FultonAudioMath.SampleRate), wind.Length);
		AssertEx.True(wind.AsSpan().SequenceEqual(FultonAudioMath.WindRoarLoopSamples()), "deterministic");
		AssertEx.Near(FultonAudioMath.WindPeak, wind.Max(MathF.Abs), 1e-4f);
		double step = 0;
		for (int i = 1; i < wind.Length; i++)
		{
			step += Math.Abs(wind[i] - wind[i - 1]);
		}

		step /= wind.Length - 1;
		float seam = MathF.Abs(wind[0] - wind[^1]);
		AssertEx.True(seam < step * 6, $"the loop's seam ({seam:0.0000}) is no bigger than its ordinary sample steps ({step:0.0000})");
		// A rumble and a roar, not a hiss: most of the energy is low.
		double low = 0;
		double all = 0;
		float smooth = 0f;
		foreach (float s in wind)
		{
			smooth += (s - smooth) * 0.12f;   // one-pole low-pass at about 1 kHz
			low += smooth * smooth;
			all += s * s;
		}

		AssertEx.True(low / all > 0.6, $"low share {low / all:0.00}");

		float[] squelch = FultonAudioMath.RadioSquelchSamples();
		AssertEx.Equal((int)(FultonAudioMath.SquelchSeconds * FultonAudioMath.SampleRate), squelch.Length);
		AssertEx.True(squelch.AsSpan().SequenceEqual(FultonAudioMath.RadioSquelchSamples()), "deterministic");
		AssertEx.Near(FultonAudioMath.SquelchPeak, squelch.Max(MathF.Abs), 1e-4f);
		AssertEx.True(MathF.Abs(squelch[^1]) < 0.01f, "it ends in silence");
	}

	[RegressionTest]
	private static void SnatchAndTowEffectsBorrowEftsBlurAndHandItBack()
	{
		string ride = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonRideEffects.cs");
		AssertEx.Contains("camera.GetComponent<CC_RadialBlur>()", ride, "EFT's own camera effect, not a second one");
		AssertEx.Contains("radial.cc_RadialBlur_0 == blur", ride, "EFT's own driver of the blur (pain, dehydration) is found");
		string release = FultonWindAndWinchTests.Between(ride, "private void ReleaseBlur()", "private void BuildOverlay(");
		AssertEx.Contains("bool on = EftWantsBlur;", release, "handed back as EFT wants it now");
		AssertEx.Contains("_blur.enabled = on;", release);
		AssertEx.False(release.Contains("_blur.enabled = _blurWasEnabled;"),
			"never as it was when borrowed: a pain effect that started or ended during the snatch would be lost or stuck on");
		AssertEx.Contains("FultonSettings.RideEffects", ride);
		AssertEx.Contains("canvas.sortingOrder = sortingOrder;", ride);
		AssertEx.Contains("_overlay.transform.SetParent(parent, false);", ride, "the overlay goes with the pickup at raid teardown");
		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("_ride?.Snatch(_player);", sequence);
		AssertEx.Contains("_ride?.Dispose();", sequence);
		string late = FultonWindAndWinchTests.Between(sequence, "private void LateUpdate()", "private void OnDestroy()");
		AssertEx.Equal(3, late.Split("try\n").Length - 1, "the line, the balloon lights and the ride effects each in their own try");
		string rideTry = late[late.LastIndexOf("try\n", StringComparison.Ordinal)..];
		AssertEx.Contains("_ride?.Tick(Time.deltaTime);", rideTry, "the fade to black never waits on the line drawing");
	}

	[RegressionTest]
	private static void BalloonDrawsNearbyBotsToCheckItOut()
	{
		string attention = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonBotAttention.cs");
		AssertEx.Contains("group.AddPointToSearch(ground, SearchPower, bot)", attention, "EFT's own place-to-check, as for heard shots");
		AssertEx.Contains("public const float SearchPower = 60f;", attention, "above EFT's danger power (38): they come with caution");
		AssertEx.Contains("FultonSettings.BalloonAttention", attention);
		AssertEx.Contains("groups.Contains(group)", attention, "one point per bot group");
		AssertEx.Contains("player.IsYourPlayer || !player.IsAI", attention);
		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("FultonBotAttention.Alert(_site.KitPosition, BalloonStation(), \"balloon up\");", sequence);
	}
}

internal static class FultonCargoTests
{
	[RegressionTest]
	private static void CargoIsDeliveredOnlyOnceCaughtAndOtherwisePutBack()
	{
		var early = new FultonLifecycle();
		AssertEx.True(early.TryAdvance(FultonPhase.Deploying));
		AssertEx.Throws<InvalidOperationException>(() => early.Finish(FultonOutcome.CargoDelivered),
			"cargo is never reported delivered before the aircraft has it");

		var caught = new FultonLifecycle();
		AssertEx.True(caught.TryAdvance(FultonPhase.Deploying));
		AssertEx.True(caught.TryAdvance(FultonPhase.Inflating));
		AssertEx.True(caught.TryAdvance(FultonPhase.Approaching));
		AssertEx.True(caught.TryAdvance(FultonPhase.Bracing));
		AssertEx.Equal(FultonSettlement.Commit, caught.Catch(true));
		AssertEx.True(caught.TryAdvance(FultonPhase.Towing));
		AssertEx.Equal(FultonSettlement.None, caught.Finish(FultonOutcome.CargoDelivered), "the kit was used up at the catch");
		AssertEx.False(caught.ExtractionRequested, "a cargo pickup never extracts the player");

		var missed = new FultonLifecycle();
		AssertEx.True(missed.TryAdvance(FultonPhase.Deploying));
		AssertEx.Equal(FultonSettlement.Refund, missed.Finish(FultonOutcome.MissedPickup), "not caught: kit and bag go back");
	}

	[RegressionTest]
	private static void CargoUsesTheRaidsOwnDeliveryHoldAndLeavesTheLootRules()
	{
		string cargo = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonCargo.cs");
		AssertEx.Contains("world?.TransitController?.TransferItemsController", cargo, "the same canonical delivery the UH-60 cargo uses");
		AssertEx.Contains("world?.BtrController?.TransferItemsController", cargo);
		AssertEx.Contains("controller.InitPlayerStash(player);", cargo);
		AssertEx.Contains("i.QuestItem", cargo, "quest items are refused");
		AssertEx.Contains("item is Backpack", cargo);
		string stow = FultonWindAndWinchTests.Between(cargo, "public bool TryStow(out string reason)", "public void Restore()");
		FultonWindAndWinchTests.AssertBefore(stow, "TryMove(controller, grid, _item, simulate: false, out reason)", "world.DestroyLoot(_loot);",
			"moved into the hold first, then removed from the raid's loot (never lost-and-insured too)");
		FultonWindAndWinchTests.AssertBefore(stow, "TryMove(controller, grid, _item, simulate: false, out reason)", "_stowed = true;",
			"once moved it is EFT's to deliver, whatever the later checks say");
		AssertEx.Contains("grid.Items.Contains(_item)", stow, "the move is checked");
		AssertEx.Contains("FireSupportServerConfigClient.TryMarkUh60TransferAsync", cargo, "the Pilot delivers it, as the UH-60's cargo");
		string move = FultonWindAndWinchTests.Between(cargo, "private static bool TryMove(", "private void BuildVisual()");
		AssertEx.Contains("simulate: true", move, "always checked before anything moves");
		AssertEx.Contains("controller?._transferController", move, "moved by the hold's own controller, as EFT moves cargo into it");
		AssertEx.Contains("item.CurrentAddress is OwnerItself", move, "only a bag lying loose, never one in someone's inventory");
		AssertEx.False(move.Contains("InventoryController"), "never moved with the player's inventory controller");
		string loose = FultonWindAndWinchTests.Between(cargo, "public static bool IsLooseLoot(", "public static bool CanSend(");
		AssertEx.Contains("ReferenceEquals(own._owner, loot.ItemOwner)", loose,
			"EFT leaves a picked-up loot object's Item and ItemOwner set: the item's own address decides");
		AssertEx.Contains("world.LootList.Contains(loot)", loose);
		AssertEx.Contains("public bool IsIntact => !_stowed && _lootObject != null && IsLooseLoot(_loot, _item);", cargo);
		string restore = FultonWindAndWinchTests.Between(cargo, "public void Restore()", "public void Abandon()");
		AssertEx.Contains("IsLooseLoot(_loot, _item)", restore, "never wakes a loot object EFT has pooled for reuse");
		string begin = FultonWindAndWinchTests.Between(cargo, "public static FultonCargo Begin(", "public void Place(");
		AssertEx.Contains("cargo._lootObject.SetActive(false);", begin, "until the catch the bag stays raid loot, only hidden");

		string sequence = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string brace = FultonWindAndWinchTests.Between(sequence, "private void TickBrace()", "private void TickTow(float dt)");
		FultonWindAndWinchTests.AssertBefore(brace, "_options.Cargo.CanStow(out string stowError)", "_lifecycle.Catch(",
			"checked before the catch commits the kit (nothing moves); a refused check is a miss, so both go back");
		FultonWindAndWinchTests.AssertBefore(brace, "_lifecycle.Catch(", "_options.Cargo.TryStow(out string lateError)",
			"the kit is committed before the bag moves: a stowed bag is never followed by a refund");
		string fault = FultonWindAndWinchTests.Between(sequence, "private void Fault(Exception ex)", "private void FinishSequence(");
		AssertEx.Contains("else if (_options.Cargo.IsStowed)", fault, "a fault after the catch reports delivery only for a stowed bag");

		var lateMiss = new FultonLifecycle();
		AssertEx.True(lateMiss.TryAdvance(FultonPhase.Deploying));
		AssertEx.True(lateMiss.TryAdvance(FultonPhase.Inflating));
		AssertEx.True(lateMiss.TryAdvance(FultonPhase.Approaching));
		AssertEx.True(lateMiss.TryAdvance(FultonPhase.Bracing));
		AssertEx.Equal(FultonSettlement.Commit, lateMiss.Catch(true));
		AssertEx.Equal(FultonSettlement.None, lateMiss.Finish(FultonOutcome.MissedPickup), "after the commit a miss never refunds");

		string item = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonKitItem.cs");
		string deploy = FultonWindAndWinchTests.Between(item, "public static void TryDeployCargo(", "/// <summary>Whether to offer the deploy action");
		AssertEx.Contains("cargo.Restore();", deploy, "refunded pickups put the bag back where it lies");
		AssertEx.Contains("cargo.Abandon();", deploy, "a raid ending leaves the loot to the world");
		AssertEx.Contains("sequence.Caught += _ => use.Consume();", deploy);
		AssertEx.False(deploy.Contains("FireSupportPayment"), "the kit is the payment");
		AssertEx.Contains("FultonSettings.CargoFulton", item);
		AssertEx.Contains("FultonDropSettler.Run(pending.KitLoot, pending.CargoLoot,", item,
			"a bag already on the ground is watched while the kit settles too");
		string start = FultonWindAndWinchTests.Between(item, "public static void TryDeployCargo(", "private static bool StartCargo(");
		AssertEx.Contains("if (!handedOver)", start, "a refused or failed start leaves neither the bag nor the kit hidden");
		AssertEx.Contains("FultonCargo.IsLooseLoot(kitLoot, kitLoot.Item)", start, "only a kit still lying on the ground deploys");

		// The kit is the payment: a kit taken while in use calls the pickup off, and only a kit still
		// lying there is used up or put back (never a pooled loot object given to another item).
		AssertEx.Equal(2, item.Split("paymentPresent: () => use.IsPresent").Length - 1, "the kit and cargo pickups both check their kit");
		string consume = FultonWindAndWinchTests.Between(item, "public void Consume()", "private void Restore()");
		AssertEx.Contains("world != null && IsPresent", consume);
		string putBack = FultonWindAndWinchTests.Between(item, "private void Restore()", "private static void Warn(");
		AssertEx.Contains("_object != null && IsPresent", putBack);
		FultonWindAndWinchTests.AssertBefore(brace, "if (!IsPaymentPresent())", "_lifecycle.Catch(", "no catch on a payment that is gone");
		string cargoBrace = FultonWindAndWinchTests.Between(sequence, "private void BeginCargoBrace()", "private void TickBrace()");
		AssertEx.Contains("if (!IsPaymentPresent())", cargoBrace);
		string playerBrace = FultonWindAndWinchTests.Between(sequence, "private void BeginBrace()", "private bool IsPaymentPresent()");
		AssertEx.Contains("if (!IsPaymentPresent())", playerBrace);
	}
}

internal static class FultonKitMenuAndIconTests
{
	[RegressionTest]
	private static void KitDeploysFromItsRightClickMenuAfterTheSiteIsChecked()
	{
		string patches = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Patches/FultonKitPatches.cs");
		AssertEx.Contains("nameof(ItemUiContext.GetItemContextInteractions)", patches);
		AssertEx.Contains("__result.method_2(FultonKitItem.DeployMenuId, FultonKitItem.DeployMenuName,", patches,
			"EFT's own dynamic interaction: a plain button in the right-click menu");
		AssertEx.Contains("!__result._dynamicInteractions.ContainsKey(FultonKitItem.DeployMenuName)", patches, "never added twice");
		AssertEx.Contains("FultonKitItem.OnLootCreated(__instance, item);", patches);

		string item = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonKitItem.cs");
		string fromInventory = FultonWindAndWinchTests.Between(item, "public static void TryDeployFromInventory(", "/// <summary>\n\t/// Right-click a backpack");
		FultonWindAndWinchTests.AssertBefore(fromInventory, "FultonSiteValidator.Evaluate(player, FultonSettings.CapturePlan())", "Drop(player, kit,",
			"a refused site leaves the kit in the inventory");
		AssertEx.Contains("downDirection: true", item, "dropped at the feet, not thrown");
		AssertEx.Contains("ReferenceEquals(item.Owner, player.InventoryController)", item, "only the player's own kit");
		string settle = FultonWindAndWinchTests.Between(item, "internal sealed class FultonDropSettler", "private static bool IsStill(");
		AssertEx.Contains("new GameObject(\"TSC Fulton Drop Settler\")", settle, "never a component on a pooled loot object");
		AssertEx.Contains("loot.ItemId == id", settle, "gives up if the loot changed hands");
		AssertEx.Contains("FultonCargo.IsLooseLoot(loot, loot.Item)", settle, "a picked-up (pooled) loot object is not present");
	}

	[RegressionTest]
	private static void KitHasItsOwnIconAndInspectModelAndPooledModelsAreCleaned()
	{
		string icon = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonKitIcon.cs");
		AssertEx.Contains("cellsWide * 63 + 1", icon, "EFT's own pixel size per cell");
		string file = Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "Tylevo.TacticalServicesControl.Fulton", "CopyToOutput", "assets", "content", "fulton",
			FultonKitIconFile);
		AssertEx.True(File.Exists(file), "the icon ships with the props");
		byte[] png = File.ReadAllBytes(file);
		AssertEx.True(png.Length > 1000 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G');
		int width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
		int height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
		AssertEx.Near(253f / 127f, width / (float)height, 0.02f, "drawn for the kit's 4 x 2 cells");
		AssertEx.True(png[25] == 6, "RGBA: the item's background colour shows through");
		AssertEx.Contains("assets/content/fulton/" + FultonKitIconFile,
			FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/package-files.json").Replace('\\', '/'),
			"packaged with the TSC Fulton add-on");

		string patches = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Patches/FultonKitPatches.cs");
		AssertEx.Contains("nameof(ItemViewFactory.LoadItemIcon)", patches);
		AssertEx.Contains("nameof(ItemViewFactory.GetItemSpriteAsync)", patches);
		AssertEx.Contains("nameof(ObjectsFactory.CreateCleanLootPrefab)", patches);
		AssertEx.Contains("nameof(AssetPoolObject.ReturnToPool)", patches);
		AssertEx.Contains("FultonKitItem.UndressIfDressed(gameObject);", patches);
		string item = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonKitItem.cs");
		AssertEx.Equal(2, item.Split("s_dressed.Add(root.gameObject.GetInstanceID());").Length - 1,
			"both the dropped kit and the preview are undressed before their pooled model is reused");
		string undress = FultonWindAndWinchTests.Between(item, "public static void Undress(GameObject pooled)", "// ---- Deploying from the inventory");
		AssertEx.Contains("renderer.forceRenderingOff = false;", undress);
	}

	private const string FultonKitIconFile = "fulton_kit_icon.png";

	[RegressionTest]
	private static void RoundSevenSettingsAreOffered()
	{
		string settings = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		foreach (string key in new[] { "\"Go-around\"", "\"Approach into the wind\"", "\"Balloon night lights\"", "\"Balloon draws attention\"",
			         "\"Snatch and tow effects\"", "\"Cargo Fulton\"" })
		{
			AssertEx.Contains(key, settings);
		}
	}
}
