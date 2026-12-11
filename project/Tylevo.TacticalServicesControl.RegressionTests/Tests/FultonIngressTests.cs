using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The higher pickup (a 100 m line) and the aircraft's arrival, borrowed from the A-10 strike:
/// it appears far out and above its run and descends onto it, never popping in close and low.
/// </summary>
internal static class FultonIngressTests
{
	[RegressionTest]
	private static void DefaultLineCatchesHigherAndStillLiftsCleanly()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		AssertEx.Near(100f, d.LineLengthMeters, 1e-3f);
		// Round 20: the canister fires the balloon, on its station 4 s later; the approach is 10 s.
		AssertEx.Near(4f, d.BalloonRiseSeconds, 1e-3f);
		AssertEx.Near(10f, d.AircraftApproachSeconds, 1e-3f);
		FultonFlightPlan plan = FultonFlightPlanner.Plan(d);
		AssertEx.True(plan.CatchHeight > 90f && plan.CatchHeight < 100f, $"catch at {plan.CatchHeight:0.0} m");
		AssertEx.True(FultonFlightPlanner.IsAcceptable(plan, out string reason), reason);
		// Fired up the line, it climbs fast, but on average no faster than 30 m/s.
		AssertEx.True(d.LineLengthMeters / d.BalloonRiseSeconds <= 30f, "balloon climb rate");
		AssertEx.True(d.PreCatchSeconds <= FultonTimingPolicy.MaxPreCatchSeconds);
	}

	[RegressionTest]
	private static void OldDefaultsAreMigratedOnceAndCustomValuesKept()
	{
		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		string migrate = Between(settings, "private static void MigrateDefaults()", "internal static FultonTuning CaptureTuning()");
		AssertEx.Contains("DefaultsRevision.Value >= CurrentDefaultsRevision", migrate, "Runs once per config.");
		AssertEx.Contains("Mathf.Approximately(LineLengthMeters.Value, FultonTimingPolicy.PreviousDefaultLineLengthMeters)", migrate,
			"Only a line still at the old default moves.");
		AssertEx.Contains("MoveRiseFromOldDefault(FultonTimingPolicy.PreviousDefaultBalloonRiseSeconds, d.BalloonRiseSeconds);", migrate);
		AssertEx.Contains("MoveRiseFromOldDefault(FultonTimingPolicy.Revision1DefaultBalloonRiseSeconds, d.BalloonRiseSeconds);", migrate,
			"Round 6: a rise still at the 7 s default moves to 9 s.");
		AssertEx.Contains("Mathf.Approximately(BalloonRiseSeconds.Value, oldDefault)", migrate, "Only a value still at an old default moves.");
		AssertEx.Contains("if (DefaultsRevision.Value < 2)", migrate);
		// Round 20: a rise and an approach still at the dirigible's 9 s and 7 s move to the canister's 4 s and 10 s.
		AssertEx.Contains("if (DefaultsRevision.Value < 3)", migrate);
		AssertEx.Contains("MoveRiseFromOldDefault(FultonTimingPolicy.Revision2DefaultBalloonRiseSeconds, d.BalloonRiseSeconds);", migrate);
		AssertEx.Contains("Mathf.Approximately(AircraftApproachSeconds.Value, FultonTimingPolicy.Revision2DefaultAircraftApproachSeconds)", migrate,
			"Only an approach still at the old default moves.");
		AssertEx.Contains("private const int CurrentDefaultsRevision = 3;", settings);
		AssertEx.Contains("DefaultsRevision.Value = CurrentDefaultsRevision;", migrate);
		string initialize = Between(settings, "internal static void Initialize(ConfigFile config)", "ConfigEntry<float> BindFloat(");
		int lineBound = initialize.IndexOf("LineLengthMeters = BindFloat(", StringComparison.Ordinal);
		int migrated = initialize.IndexOf("MigrateDefaults();", StringComparison.Ordinal);
		AssertEx.True(lineBound >= 0 && migrated > lineBound, "The migration runs after the entries are bound.");
		AssertEx.Contains("Browsable = false", initialize, "The revision marker is not shown in F12.");
	}

	[RegressionTest]
	private static void ArrivalEndsExactlyOnTheRunLevelAndAtItsSpeed()
	{
		foreach ((float heading, float speed) in new[] { (0f, 52f), (180f, 62f), (90f, 35f), (0f, 70f) })
		{
			var entry = new Vector3(3f, 95.7f, -364f);
			FultonIngress? ingress = FultonIngress.Plan(entry, heading, speed, 30f);
			AssertEx.True(ingress != null);
			FultonIngress leg = ingress!;
			AssertEx.Near(FultonIngress.MaxSeconds, leg.Seconds, 1e-4f, "capped at the longest leg");
			Vector3 end = leg.Sample(leg.Seconds, out Vector3 v);
			AssertEx.True(Vector3.Distance(entry, end) < 1e-2f, $"heading {heading}: ends at {end}");
			AssertEx.Near(speed, v.Length(), 1e-3f, "at the run's speed");
			AssertEx.Near(0f, v.Y, 1e-3f, "level as the run begins");
			float h = heading * MathF.PI / 180f;
			AssertEx.Near(MathF.Sin(h), v.X / v.Length(), 1e-3f, "on the run's heading");
			AssertEx.Near(MathF.Cos(h), v.Z / v.Length(), 1e-3f, "on the run's heading");

			Vector3 start = leg.Start;
			// Full height unless the leg is too short to descend it within the slope limit.
			float slopeCap = leg.Distance * MathF.Tan(FultonIngress.MaxDescentDegrees * MathF.PI / 180f) / 1.5f;
			AssertEx.Near(Math.Min(FultonIngress.HeightAboveRun, slopeCap), start.Y - entry.Y, 1e-3f, "appears above its run");
			if (speed >= 52f)
			{
				AssertEx.Near(FultonIngress.HeightAboveRun, start.Y - entry.Y, 1e-3f, "default speeds: the full height");
			}
			float ground = new Vector2(entry.X - start.X, entry.Z - start.Z).Length();
			AssertEx.Near(leg.Distance, ground, 0.05f);
			AssertEx.Near(leg.Seconds * 0.5f * (Math.Max(FultonIngress.StartSpeed, speed) + speed), leg.Distance, 1e-2f);
			// Straight in along the run line, like the A-10's pass.
			Vector3 back = entry - new Vector3(MathF.Sin(h), 0f, MathF.Cos(h)) * leg.Distance;
			AssertEx.Near(back.X, start.X, 0.05f);
			AssertEx.Near(back.Z, start.Z, 0.05f);
		}
	}

	[RegressionTest]
	private static void ArrivalDescendsSmoothlyAndNeverDivesOrClimbs()
	{
		foreach (float available in new[] { 2f, 3f, 5f, 9f, 60f })
		{
			FultonIngress leg = FultonIngress.Plan(new Vector3(0f, 80f, -300f), 0f, 52f, available)!;
			AssertEx.True(leg.Height <= FultonIngress.HeightAboveRun + 1e-4f);
			float maxDescent = 0f;
			Vector3 previous = leg.Sample(0f, out _);
			for (float t = 0.05f; t <= leg.Seconds + 1e-4f; t += 0.05f)
			{
				Vector3 p = leg.Sample(t, out Vector3 v);
				AssertEx.True(p.Y <= previous.Y + 1e-4f, $"available {available}: climbs at {t:0.00}s");
				AssertEx.True(p.Z > previous.Z, $"available {available}: no forward progress at {t:0.00}s");
				// The reported velocity matches the motion.
				Vector3 numeric = (p - previous) / 0.05f;
				AssertEx.True(Vector3.Distance(numeric, v) < 2.5f, $"available {available}: velocity {v} vs {numeric} at {t:0.00}s");
				maxDescent = Math.Max(maxDescent, leg.DescentDegrees(t));
				previous = p;
			}

			AssertEx.True(maxDescent <= FultonIngress.MaxDescentDegrees + 0.05f, $"available {available}: dives at {maxDescent:0.0} deg");
			AssertEx.Near(0f, leg.DescentDegrees(0f), 1e-3f, "level when it appears");
		}

		AssertEx.True(FultonIngress.Plan(Vector3.Zero, 0f, 52f, FultonIngress.MinSeconds - 0.1f) == null,
			"Too little time: the aircraft starts on its run as before.");
		AssertEx.True(FultonIngress.Plan(Vector3.Zero, 0f, 52f, float.NaN) == null);
	}

	[RegressionTest]
	private static void CarriedKitArrivalFitsInsideTheBalloonRise()
	{
		// The aircraft flies its whole arrival while the kit opens and the balloon rises, so the
		// default pickup is no longer than before the arrival leg was added.
		FultonTuning d = FultonTimingPolicy.Defaults;
		AssertEx.True(d.KitDeploySeconds + d.BalloonRiseSeconds >= FultonIngress.MinSeconds);
		FultonFlightPlan plan = FultonFlightPlanner.Plan(d);
		FultonIngress leg = FultonIngress.Plan(plan.GetApproachPoint(d.AircraftApproachSeconds), 0f, d.AircraftSpeedMetersPerSecond,
			d.KitDeploySeconds + d.BalloonRiseSeconds)!;
		AssertEx.Near(Math.Min(FultonIngress.MaxSeconds, d.KitDeploySeconds + d.BalloonRiseSeconds), leg.Seconds, 1e-3f, "the arrival fills the kit's opening and the rise");
		float appearsOut = -leg.Start.Z;
		// Round 20: a shorter arrival before a longer approach; it still appears about as far out as round 19's (894 m).
		AssertEx.True(appearsOut > 820f, $"appears {appearsOut:0} m out (the approach alone is {d.AircraftSpeedMetersPerSecond * d.AircraftApproachSeconds:0} m)");
		// Up to 60 m over the run, as steep a descent as it may make (round 20's shorter arrival comes in a little lower).
		AssertEx.True(leg.Start.Y > plan.CatchHeight + 30f && leg.Start.Y <= plan.CatchHeight + FultonIngress.HeightAboveRun + 1e-3f,
			$"appears {leg.Start.Y:0} m up");

		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string launch = Between(sequence, "public void Launch()", "private void LaunchAirdrop()");
		AssertEx.Contains("float approachStartClock = _catchTime - _tuning.AircraftApproachSeconds;", launch);
		AssertEx.Contains("_ingressStart = _ingress != null ? approachStartClock - _ingress.Seconds : approachStartClock;", launch,
			"The arrival ends where the approach starts.");
		string place = Between(sequence, "private void PlaceAircraft()", "private void PlaceAircraftForApproach(");
		AssertBefore(place, "if (_ingress != null && _clock < _ingressStart + _ingress.Seconds)", "if (_drop != null)",
			"The arrival leg comes before the drop run and the approach.");
		string prep = Between(sequence, "private void TickPreparation()", "private void BeginBrace()");
		AssertEx.Contains("_aircraft == null && _ingress != null && _clock >= _ingressStart && !TryCreateAircraft()", prep,
			"The arriving aircraft is in sight while the balloon rises.");
		string planIngress = Between(sequence, "private FultonIngress PlanIngress(", "private string DescribeArrival()");
		AssertEx.Contains("FultonSiteValidator.IsIngressClear(_site, ingress, out string detail)", planIngress,
			"An arrival that would fly through terrain is dropped; the aircraft starts on its cleared run.");

		string validator = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSiteValidator.cs");
		string clear = Between(validator, "public static bool IsIngressClear(", "private static bool IsDropClear(");
		AssertEx.Contains("IsAircraftSegmentClear(from, to, Quaternion.LookRotation(direction, Vector3.up), site.Airframe, out detail)", clear,
			"The arrival is swept with the same airframe volumes as the run.");
	}

	[RegressionTest]
	private static void AirdropArrivalIsReservedInThePaymentWindow()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		FultonFlightPlan flight = FultonFlightPlanner.Plan(d);
		AssertEx.True(FultonDropPlanner.TryPlan(d, flight.CatchHeight, new Vector3(1.8f, 0f, -0.6f), 1, out FultonDropPlan? drop, out string reason),
			reason);
		AssertEx.True(drop!.TotalPreCatchSeconds + FultonIngress.MaxSeconds <=
		              FultonTimingPolicy.MaxPreCatchSeconds - FultonDropPlanner.PreCatchMarginSeconds);
		AssertEx.Near(flight.CatchHeight + FultonDropPlanner.DropHeightAboveCatch, drop.DropHeight, 1e-3f, "the drop run rose with the line");

		FultonDropAircraftPose runStart = drop.SampleAircraft(0f);
		FultonIngress leg = FultonIngress.Plan(runStart.CatchPoint, runStart.HeadingDegrees, runStart.Speed, FultonIngress.MaxSeconds)!;
		Vector3 end = leg.Sample(leg.Seconds, out Vector3 v);
		AssertEx.True(Vector3.Distance(end, runStart.CatchPoint) < 1e-2f, "hands over to the drop run exactly");
		AssertEx.Near(runStart.Speed, v.Length(), 1e-3f);
		AssertEx.True(leg.Start.Z < runStart.CatchPoint.Z - 450f, "arrives from far out along the approach line, in front of the player");

		string planner = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDropPlanner.cs");
		AssertEx.Contains("plan.TotalPreCatchSeconds + FultonIngress.MaxSeconds > FultonTimingPolicy.MaxPreCatchSeconds - PreCatchMarginSeconds",
			planner);
	}

	private static string Read(string relative) =>
		// Checkouts on Windows may have CRLF line endings; the checks are written with LF.
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");

	private static string Between(string text, string start, string end)
	{
		int a = text.IndexOf(start, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {start}");
		int b = text.IndexOf(end, a + start.Length, StringComparison.Ordinal);
		AssertEx.True(b >= 0, $"Missing after {start}: {end}");
		return text.Substring(a, b - a);
	}

	private static void AssertBefore(string text, string first, string second, string? message = null)
	{
		int a = text.IndexOf(first, StringComparison.Ordinal);
		int b = text.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0 && b >= 0 && a < b, message ?? $"'{first}' must come before '{second}'.");
	}
}
