using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The airdropped kit (phone pickups): drop run against the pickup heading, parachute descent
/// onto the landing point, and a racetrack that hands over to the normal approach. The drop run
/// comes along the approach line from the direction the player faces, at the pickup speed.
/// </summary>
internal static class FultonDropPlannerTests
{
	private static readonly Vector3[] Landings =
	{
		new(1.8f, 0f, -0.6f),
		new(-1.8f, 0f, -0.6f),
		new(0f, 0f, -2f),
		new(1.8f, 0.4f, -0.6f)
	};

	private static FultonDropPlan PlanOrFail(FultonTuning tuning, Vector3 landing, int side)
	{
		FultonFlightPlan flight = FultonFlightPlanner.Plan(tuning);
		AssertEx.True(FultonDropPlanner.TryPlan(tuning, flight.CatchHeight, landing, side, out FultonDropPlan? plan, out string reason),
			$"landing {landing}, side {side}: {reason}");
		return plan!;
	}

	[RegressionTest]
	private static void DropFitsThePaymentWindowAndHandsOverToTheApproachExactly()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan flight = FultonFlightPlanner.Plan(tuning);
		foreach (Vector3 landing in Landings)
		{
			foreach (int side in new[] { 1, -1 })
			{
				FultonDropPlan plan = PlanOrFail(tuning, landing, side);
				AssertEx.True(plan.TotalPreCatchSeconds + FultonIngress.MaxSeconds <= FultonTimingPolicy.MaxPreCatchSeconds - FultonDropPlanner.PreCatchMarginSeconds,
					$"pre-catch {plan.TotalPreCatchSeconds:0.0}s plus the arrival leg");
				AssertEx.Near(plan.LandTime + FultonDropPlanner.SettleSeconds, plan.DeliverySeconds, 1e-4f,
					"The kit opens once it has landed and dropped its chute.");
				AssertEx.True(plan.HoldSeconds >= 0f, "The aircraft never arrives before the line is up.");
				AssertEx.Near(plan.DeliverySeconds + tuning.KitDeploySeconds + tuning.BalloonRiseSeconds + plan.HoldSeconds,
					plan.JoinTime, 1e-3f);
				AssertEx.Near(plan.DeliverySeconds + tuning.PreCatchSeconds + plan.HoldSeconds, plan.TotalPreCatchSeconds, 1e-3f);

				// At the join the drop plan and the normal approach describe the same aircraft.
				FultonDropAircraftPose join = plan.SampleAircraft(plan.JoinTime);
				Vector3 approachStart = flight.GetApproachPoint(tuning.AircraftApproachSeconds);
				AssertEx.True(Vector3.Distance(join.CatchPoint, approachStart) < 0.5f,
					$"join {join.CatchPoint} vs approach start {approachStart}");
				AssertEx.Near(0f, FultonDropPlanDelta(join.HeadingDegrees, 0f), 0.5f, "heading at the join");
				AssertEx.Near(0f, join.BankDegrees, 1f, "wings level at the join");
				AssertEx.Near(0f, join.PitchDegrees, 0.5f, "level at the join");
				AssertEx.Near(tuning.AircraftSpeedMetersPerSecond, join.Speed, 0.05f);
				FultonDropAircraftPose lined = plan.SampleAircraft(plan.JoinTime - FultonDropPlanner.FinalMinSeconds + 0.5f);
				AssertEx.Near(0f, lined.CatchPoint.X, 0.5f, "lined up on the approach line before it starts");
			}
		}
	}

	[RegressionTest]
	private static void KitLeavesTheRampAndLandsOnItsSpotUnderACanopy()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		foreach (Vector3 landing in Landings)
		{
			FultonDropPlan plan = PlanOrFail(tuning, landing, 1);
			FultonDropAircraftPose atRelease = plan.SampleAircraft(plan.ReleaseTime);
			AssertEx.Near(FultonDropPlanner.DropHeadingDegrees, Normalize(atRelease.HeadingDegrees), 0.01f, "straight drop run");
			AssertEx.Near(0f, atRelease.BankDegrees, 0.5f, "wings level over the drop zone");
			// Heading +Z, so the ramp is behind the yoke lock at -Z.
			Vector3 ramp = atRelease.CatchPoint + new Vector3(0f, FultonDropPlanner.RampAboveCatchPoint, -FultonDropPlanner.RampBehindCatchPoint);
			AssertEx.True(Vector3.Distance(ramp, plan.ReleasePoint) < 0.05f, $"ramp {ramp} vs release {plan.ReleasePoint}");

			FultonDropKitPose aboard = plan.SampleKit(plan.ReleaseTime - 0.1f);
			AssertEx.False(aboard.Released);
			FultonDropKitPose leaving = plan.SampleKit(plan.ReleaseTime);
			AssertEx.True(Vector3.Distance(leaving.Position, plan.ReleasePoint) < 0.01f);
			AssertEx.Near(plan.DropSpeed, leaving.Velocity.Z, 0.05f, "the kit leaves with the aircraft's speed");
			AssertEx.Near(plan.DropSpeed, aboard.Velocity.Z, 0.05f, "aboard, it moves with the aircraft");
			AssertEx.Near(0f, leaving.ChuteOpen01, 1e-4f, "free fall first");

			FultonDropKitPose touchdown = plan.SampleKit(plan.LandTime - 0.02f);
			AssertEx.Near(-FultonDropPlanner.DescentRate, touchdown.Velocity.Y, 0.3f, "lands at the canopy's descent rate");
			AssertEx.True(MathF.Abs(touchdown.Velocity.Z) < 0.5f, $"drifts {touchdown.Velocity.Z:0.00} m/s at touchdown");
			AssertEx.Near(1f, touchdown.ChuteOpen01, 1e-3f);
			FultonDropKitPose landed = plan.SampleKit(plan.LandTime + 0.01f);
			AssertEx.True(landed.Landed);
			AssertEx.True(Vector3.Distance(landed.Position, landing) < 0.01f, $"{landed.Position} vs {landing}");
			AssertEx.Near(0f, FultonDropPlanDelta(plan.KitYawDegrees, landed.YawDegrees), 0.01f);
			AssertEx.Near(1f, plan.SampleKit(plan.LandTime + FultonDropPlanner.ChuteCollapseSeconds).ChuteCollapse01, 1e-4f);

			// The kit's reel end faces the brace point: its +Z points away from the player.
			Vector2 away = Vector2.Normalize(new Vector2(landing.X, landing.Z));
			float yaw = plan.KitYawDegrees * MathF.PI / 180f;
			AssertEx.True(Vector2.Dot(away, new Vector2(MathF.Sin(yaw), MathF.Cos(yaw))) > 0.999f);

			// Never below the ground or snapping: the fall is continuous.
			Vector3 previous = plan.SampleKit(plan.ReleaseTime).Position;
			for (float t = plan.ReleaseTime + 0.05f; t <= plan.LandTime + 0.5f; t += 0.05f)
			{
				Vector3 p = plan.SampleKit(t).Position;
				AssertEx.True(p.Y >= landing.Y - 1e-3f);
				AssertEx.True(Vector3.Distance(p, previous) <= 0.05f * (plan.DropSpeed + 12f), $"jump at {t:0.00}s");
				previous = p;
			}
		}
	}

	[RegressionTest]
	private static void DropPassComesFromAheadAtThePickupSpeed()
	{
		// The player faces the approach (-Z). The drop run comes from there, along the approach line,
		// no faster than the pickup itself, so it is in sight all the way in and never arrives from behind.
		foreach (float approachSpeed in new[] { FultonTimingPolicy.MinAircraftSpeed, 52f, FultonTimingPolicy.MaxAircraftSpeed })
		{
			FultonTuning d = FultonTimingPolicy.Defaults;
			var tuning = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, d.AircraftApproachSeconds, d.BraceLeadSeconds,
				d.LineLengthMeters, approachSpeed, d.ClimbRateMetersPerSecond, d.MaxLiftAcceleration, d.SlackRatio, d.TowSeconds,
				d.AttachRadiusMeters, d.ReelInMetersPerSecond);
			foreach (Vector3 landing in Landings)
			{
				foreach (int side in new[] { 1, -1 })
				{
					FultonDropPlan plan = PlanOrFail(tuning, landing, side);
					AssertEx.Near(approachSpeed, plan.DropSpeed, 1e-4f, "the drop pass is flown at the pickup speed");
					FultonDropAircraftPose first = plan.SampleAircraft(0f);
					AssertEx.Near(0f, FultonDropPlanDelta(first.HeadingDegrees, 0f), 0.01f, "flying the pickup heading");
					AssertEx.True(first.CatchPoint.Z < -approachSpeed * (FultonDropPlanner.InboundSeconds - 1f),
						$"starts {first.CatchPoint.Z:0} m along the approach line, in front of the player");
					AssertEx.Near(landing.X, first.CatchPoint.X, 0.01f, "lined up over the landing spot");
					for (float t = 0f; t < plan.ReleaseTime; t += 0.25f)
					{
						FultonDropAircraftPose pose = plan.SampleAircraft(t);
						AssertEx.True(pose.CatchPoint.Z < plan.ReleasePoint.Z + FultonDropPlanner.RampBehindCatchPoint + 0.01f,
							$"{approachSpeed} m/s, landing {landing}, side {side}: overhead before the release at {t:0.00}s");
						AssertEx.True(pose.Speed <= approachSpeed + 1e-3f);
					}

					// The racetrack's return leg passes off to the turning side, well clear of the player.
					FultonDropAircraftPose abeam = plan.SampleAircraft(plan.ReleaseTime + FultonDropPlanner.ClearOfLoadSeconds +
					                                                   MathF.PI * plan.FirstTurnRadius / FultonDropPlanner.MinTurnSpeed + 2f);
					AssertEx.True(side * abeam.CatchPoint.X > 1.5f * FultonDropPlanner.MinTurnRadius,
						$"return leg at x={abeam.CatchPoint.X:0} for side {side}");
				}
			}
		}
	}

	[RegressionTest]
	private static void TurnIsFlyableAndContinuous()
	{
		foreach (float approachSpeed in new[] { FultonTimingPolicy.MinAircraftSpeed, 52f, FultonTimingPolicy.MaxAircraftSpeed })
		{
			FultonTuning d = FultonTimingPolicy.Defaults;
			var tuning = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, d.AircraftApproachSeconds, d.BraceLeadSeconds,
				d.LineLengthMeters, approachSpeed, d.ClimbRateMetersPerSecond, d.MaxLiftAcceleration, d.SlackRatio, d.TowSeconds,
				d.AttachRadiusMeters, d.ReelInMetersPerSecond);
			FultonDropPlan plan = PlanOrFail(tuning, Landings[0], 1);
			AssertEx.True(plan.MaxBankDegrees <= FultonDropPlanner.MaxBankDegrees + 0.5f, $"bank {plan.MaxBankDegrees:0.0}");
			AssertEx.True(plan.MaxBankDegrees >= 25f, "a turn this tight is visibly banked");
			float dt = 0.05f;
			FultonDropAircraftPose previous = plan.SampleAircraft(0f);
			AssertEx.Near(plan.DropHeight, previous.CatchPoint.Y, 0.01f);
			for (float t = dt; t <= plan.JoinTime + 1f; t += dt)
			{
				FultonDropAircraftPose pose = plan.SampleAircraft(t);
				float moved = Vector3.Distance(pose.CatchPoint, previous.CatchPoint);
				float fastest = Math.Max(Math.Max(plan.DropSpeed, FultonDropPlanner.ReturnLegSpeed),
					Math.Max(FultonDropPlanner.MinTurnSpeed, approachSpeed));
				AssertEx.True(moved <= fastest * dt * 1.02f + 1e-3f, $"{approachSpeed} m/s: jumped {moved:0.00} m at {t:0.00}s");
				AssertEx.True(moved >= approachSpeed * dt * 0.95f - 1e-3f, $"stalled at {t:0.00}s");
				AssertEx.True(MathF.Abs(FultonDropPlanDelta(previous.HeadingDegrees, pose.HeadingDegrees)) <= 20f * dt,
					$"heading snaps at {t:0.00}s");
				AssertEx.True(MathF.Abs(pose.BankDegrees - previous.BankDegrees) <= 30f * dt, $"bank snaps at {t:0.00}s");
				AssertEx.True(pose.CatchPoint.Y >= plan.CatchHeight - 0.01f && pose.CatchPoint.Y <= plan.DropHeight + 0.01f);
				AssertEx.True(MathF.Abs(pose.PitchDegrees) <= 6f, $"pitch {pose.PitchDegrees:0.0}");
				previous = pose;
			}
		}
	}

	[RegressionTest]
	private static void TurnSidesMirrorAndSlowTuningsFallBack()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		var centre = new Vector3(0f, 0f, -2f);
		FultonDropPlan right = PlanOrFail(tuning, centre, 1);
		FultonDropPlan left = PlanOrFail(tuning, centre, -1);
		for (float t = 0f; t <= right.JoinTime; t += 1.5f)
		{
			Vector3 a = right.SampleAircraft(t).CatchPoint;
			Vector3 b = left.SampleAircraft(t).CatchPoint;
			AssertEx.True(Vector3.Distance(a, new Vector3(-b.X, b.Y, b.Z)) < 0.05f, $"not mirrored at {t:0.0}s");
			AssertEx.Near(right.SampleAircraft(t).BankDegrees, -left.SampleAircraft(t).BankDegrees, 0.05f);
		}

		// A server that slows everything down to the field maxima has no room for a drop.
		FultonTuning d = FultonTimingPolicy.Defaults;
		var slow = new FultonTuning(10f, 30f, 60f, d.BraceLeadSeconds, d.LineLengthMeters, d.AircraftSpeedMetersPerSecond,
			d.ClimbRateMetersPerSecond, d.MaxLiftAcceleration, d.SlackRatio, d.TowSeconds, d.AttachRadiusMeters,
			d.ReelInMetersPerSecond);
		AssertEx.False(FultonDropPlanner.TryPlan(slow, FultonFlightPlanner.Plan(slow).CatchHeight, centre, 1, out _, out string reason));
		AssertEx.Contains("window", reason);
	}

	[RegressionTest]
	private static void DeliveryIsAPreCatchPhaseThatRefundsOnce()
	{
		var lifecycle = new FultonLifecycle();
		AssertEx.True(FultonLifecycle.IsPreCatch(FultonPhase.Delivering));
		AssertEx.True(lifecycle.TryAdvance(FultonPhase.Delivering));
		AssertEx.False(lifecycle.TryAdvance(FultonPhase.Inflating), "the kit must open before the balloon rises");
		AssertEx.Equal(FultonSettlement.None, lifecycle.Catch(true), "nothing can be caught before the kit is down");
		AssertEx.Equal(FultonSettlement.Refund, lifecycle.Finish(FultonOutcome.Cancelled));
		AssertEx.Equal(FultonSettlement.None, lifecycle.Finish(FultonOutcome.PlayerDied));

		var delivered = new FultonLifecycle();
		AssertEx.True(delivered.TryAdvance(FultonPhase.Delivering));
		AssertEx.True(delivered.TryAdvance(FultonPhase.Deploying));
		AssertEx.True(delivered.TryAdvance(FultonPhase.Inflating));
		AssertEx.False(delivered.TryAdvance(FultonPhase.Delivering), "no going back to the drop");
	}

	[RegressionTest]
	private static void SequenceFliesTheDropAndCatchesAfterTheHold()
	{
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("Drop = kitPosition.HasValue ? null : drop;", sequence, "A carried kit is already on the ground: never airdrop it.");
		AssertEx.Contains("sequence._catchTime = plan.Tuning.PreCatchSeconds + (options.Drop?.HoldSeconds ?? 0f);", sequence);
		foreach (string line in sequence.Split('\n').Where(l => l.Contains("_tuning.PreCatchSeconds", StringComparison.Ordinal)))
		{
			AssertEx.True(line.Contains("Notify", StringComparison.Ordinal) || line.Contains("pickup in", StringComparison.Ordinal) ||
			              line.Contains("preCatch=", StringComparison.Ordinal),
				$"Catch timing must use _catchTime (it includes the airdrop hold): {line.Trim()}");
		}

		string launch = Between(sequence, "private void LaunchAirdrop()", "private Quaternion KitDropRotation(");
		AssertEx.Contains("_lifecycle.TryAdvance(FultonPhase.Delivering)", launch);
		AssertEx.Contains("_clock = -_drop.DeliverySeconds - (_ingress?.Seconds ?? 0f);", launch,
			"Clock zero stays the kit opening, as for every other pickup; the arrival leg flies before the drop run.");
		AssertEx.Contains("_ingressStart = _clock;", launch);
		AssertEx.Contains("_kit.SetVisible(false);", launch, "The kit is aboard until the release.");
		string tick = Between(sequence, "private void TickDelivery()", "public bool TryCancel(");
		AssertBefore(tick, "AnimateDrop(announce: true);", "_lifecycle.TryAdvance(FultonPhase.Deploying);");
		AssertEx.Contains("if (_clock >= 0f)", tick);
		string place = Between(sequence, "private void PlaceAircraft()", "private void PlaceAircraftForApproach(");
		AssertEx.Contains("if (t < _drop.JoinTime)", place);
		AssertEx.Contains("FultonSiteValidator.DropAttitude(pose)", place);
		AssertEx.Contains("PlaceAircraftForApproach(_catchTime - _clock);", place);
		AssertEx.Contains("_lifecycle.Phase == FultonPhase.Delivering)", Between(sequence, "private void DrawLine(", "switch (_lifecycle.Phase)"),
			"No pickup line while the kit is aboard or falling.");
		AssertEx.Contains("AnimateDrop(announce: false);", Between(sequence, "private void TickAfterFinish(", "private void DrawLine("),
			"A kit already falling when the pickup ends keeps falling instead of freezing in the air.");

		string service = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		AssertBefore(service, "FultonSiteResult confirmed = FultonSiteValidator.Evaluate(player, plan);", "drop: PlanAirdrop(confirmed.Site, plan)",
			"The drop is planned for the site confirmed after payment.");
		string planDrop = Between(service, "internal static FultonDropPlan PlanAirdrop(", "public static void ResetForRaidBoundary(");
		AssertEx.Contains("FultonSettings.AirdropKit?.Value ?? true", planDrop);
		AssertEx.Contains("return null;", planDrop, "Without a clear drop the kit is set down beside the player, as before.");

		string validator = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSiteValidator.cs");
		string tryPlan = Between(validator, "public static bool TryPlanDrop(", "private static bool IsDropClear(");
		AssertEx.Contains("IsCarriedKitSpotClear(ground, site, plan, out detail)", tryPlan);
		AssertEx.Contains("new[] { 1, -1 }", tryPlan, "Both turn directions are tried before giving up on the drop.");
		AssertEx.Contains("IsDropClear(site, candidate, out detail)", tryPlan);
		string clear = Between(validator, "private static bool IsDropClear(", "public static Quaternion DropAttitude(");
		AssertEx.Contains("IsAircraftSegmentClear(", clear);
		AssertEx.Contains("Physics.SphereCast(a, ChuteClearanceRadius", clear);
	}

	[RegressionTest]
	private static void FlownAircraftIsTheOneTheSiteWasClearedForAndThePreviewsMirrorTheChute()
	{
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Equal(2, sequence.Split("FultonAircraft.Create(_site.AirframeKind)").Length - 1,
			"Both the airdrop and the normal approach fly the aircraft the validator sized the corridor for.");
		AssertEx.False(sequence.Contains("UseGameAircraft", StringComparison.Ordinal));
		string validator = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSiteValidator.cs");
		AssertEx.Contains("FultonAirframeKind kind = airframe ?? FultonSettings.ResolveAirframe();", validator);
		AssertEx.Contains("airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch", validator,
			"The kit leaves the aircraft that flies: the Neptune's bomb bay or the IL-76's ramp.");
		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("FultonPropLibrary.HasAsset(FultonAircraft.NeptuneAsset)", settings,
			"Without its model the Neptune is not chosen, so the corridor is not cleared for a smaller aircraft than the one that flies.");

		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		string review = Read("extras/fulton-assets/review_context.py");
		foreach ((string csharp, string python) in new[]
		         {
			         ("MaxLeanDegrees = 32f;", "CHUTE_LEAN_MAX = 32.0"),
			         ("LieDownDegrees = 91f;", "CHUTE_LIE_DOWN = 91.0"),
			         ("Mathf.Lerp(0.08f, 1f, Mathf.Pow(o, 0.7f))", "lerp(0.08, 1.0, o ** 0.7)"),
			         ("Mathf.Lerp(1f, 0.12f, c)", "lerp(1.0, 0.12, c)"),
		         })
		{
			AssertEx.Contains(csharp, props);
			AssertEx.Contains(python, review);
		}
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

	private static float Normalize(float degrees) => ((degrees % 360f) + 360f) % 360f;

	private static float FultonDropPlanDelta(float from, float to)
	{
		float d = (to - from) % 360f;
		if (d > 180f)
		{
			d -= 360f;
		}
		else if (d < -180f)
		{
			d += 360f;
		}

		return d;
	}
}

/// <summary>
/// The pickup aircraft: the shipped Neptune model (helijah, CC BY 4.0) against the clearance
/// volumes the site validator sweeps for it, and its anchors against the airdrop geometry.
/// </summary>
internal static class FultonNeptuneTests
{
	private const string PayloadPath = "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/fulton_props.json";

	private static System.Text.Json.JsonElement Neptune(System.Text.Json.JsonDocument payload) =>
		payload.RootElement.GetProperty("assets").GetProperty("Neptune");

	private static Vector3 Vec(System.Text.Json.JsonElement array) =>
		new(array[0].GetSingle(), array[1].GetSingle(), array[2].GetSingle());

	private static System.Text.Json.JsonDocument Load() => System.Text.Json.JsonDocument.Parse(File.ReadAllText(
		Path.Combine(PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));

	[RegressionTest]
	private static void NeptuneShipsWithSpinningPropellersAndTheAnchorsTheYokeAndDropUse()
	{
		using System.Text.Json.JsonDocument payload = Load();
		System.Text.Json.JsonElement neptune = Neptune(payload);
		string[] parts = neptune.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToArray();
		AssertEx.SequenceEqual(new[] { "Body", "PropLeft", "PropRight" }, parts);
		System.Text.Json.JsonElement anchors = neptune.GetProperty("anchors");
		foreach (string name in new[] { "CatchPoint", "WingLeft", "WingRight", "Tail", "DropHatch", "PropLeft", "PropRight" })
		{
			AssertEx.True(anchors.TryGetProperty(name, out _), $"Neptune anchor {name}");
		}

		Vector3 lockPoint = Vec(anchors.GetProperty("CatchPoint").GetProperty("position"));
		Vector3 hatch = Vec(anchors.GetProperty("DropHatch").GetProperty("position"));
		FultonAirframe airframe = FultonAirframe.Neptune;
		AssertEx.Near(airframe.ReleaseBehindCatch, lockPoint.Z - hatch.Z, 0.05f, "bomb bay behind the yoke lock");
		AssertEx.Near(airframe.ReleaseAboveCatch, hatch.Y - lockPoint.Y, 0.05f, "bomb bay above the yoke lock");
		AssertEx.True(Vec(anchors.GetProperty("WingLeft").GetProperty("position")).X < -15f &&
		              Vec(anchors.GetProperty("WingRight").GetProperty("position")).X > 15f, "31.6 m span, left is -X");

		// Propeller parts pivot on their hubs (they spin about local Z) and sit at the hub anchors.
		foreach (System.Text.Json.JsonElement part in neptune.GetProperty("parts").EnumerateArray().Skip(1))
		{
			string name = part.GetProperty("name").GetString()!;
			Vector3 pivot = Vec(part.GetProperty("position"));
			AssertEx.True(Vector3.Distance(pivot, Vec(anchors.GetProperty(name).GetProperty("position"))) < 1e-3f, name);
			AssertEx.True(name == "PropLeft" ? pivot.X < -3f : pivot.X > 3f, $"{name} on its own side");
			System.Text.Json.JsonElement rotation = part.GetProperty("rotation");
			AssertEx.Near(1f, rotation[3].GetSingle(), 1e-5f, $"{name} unrotated, so local Z is the flight direction");
			float[] positions = part.GetProperty("mesh").GetProperty("positions").EnumerateArray().Select(v => v.GetSingle()).ToArray();
			float maxAlong = 0f;
			for (int i = 0; i < positions.Length; i += 3)
			{
				maxAlong = MathF.Max(maxAlong, MathF.Abs(positions[i + 2]));
				AssertEx.True(MathF.Sqrt(positions[i] * positions[i] + positions[i + 1] * positions[i + 1]) < 2.4f,
					$"{name}: blade tip within the 4.7 m disc");
			}

			AssertEx.True(maxAlong < 0.45f, $"{name} is a thin disc about its hub ({maxAlong:0.00} m deep)");
		}

		System.Text.Json.JsonElement materials = payload.RootElement.GetProperty("materials");
		AssertEx.Equal("fulton_neptune_albedo.jpg", materials.GetProperty("NeptuneSkin").GetProperty("texture").GetString());
		// The Neptune ships with the TSC Fulton add-on, so the credit ships in the add-on's folder.
		string notices = File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project", "Tylevo.TacticalServicesControl.Fulton",
			"CopyToOutput", "THIRD_PARTY_NOTICES.txt"));
		AssertEx.Contains("helijah", notices, "CC BY 4.0 requires credit to the model's author in the package.");
		AssertEx.Contains("CC BY 4.0", notices);
	}

	/// <summary>
	/// The validator sweeps spheres along the flight path; seen along the path that is a set of
	/// circles in the airframe's cross-section. Every vertex of the shipped Neptune must be inside
	/// them, or a site could be cleared that the aircraft would actually hit.
	/// </summary>
	[RegressionTest]
	private static void ClearanceVolumesCoverTheWholeNeptune()
	{
		using System.Text.Json.JsonDocument payload = Load();
		System.Text.Json.JsonElement neptune = Neptune(payload);
		Vector3 lockPoint = Vec(neptune.GetProperty("anchors").GetProperty("CatchPoint").GetProperty("position"));
		FultonAirframe a = FultonAirframe.Neptune;
		int checkedVertices = 0;
		foreach (System.Text.Json.JsonElement part in neptune.GetProperty("parts").EnumerateArray())
		{
			Vector3 pivot = Vec(part.GetProperty("position"));
			float[] p = part.GetProperty("mesh").GetProperty("positions").EnumerateArray().Select(v => v.GetSingle()).ToArray();
			for (int i = 0; i < p.Length; i += 3)
			{
				float x = pivot.X + p[i] - lockPoint.X;
				float y = pivot.Y + p[i + 1] - lockPoint.Y;
				// A spinning propeller sweeps its whole disc: test the blade at every angle.
				bool prop = part.GetProperty("name").GetString() != "Body";
				float radius = prop ? MathF.Sqrt(p[i] * p[i] + p[i + 1] * p[i + 1]) : 0f;
				for (int k = 0; k < (prop ? 16 : 1); k++)
				{
					float vx = prop ? pivot.X - lockPoint.X + radius * MathF.Cos(k * MathF.PI / 8f) : x;
					float vy = prop ? pivot.Y - lockPoint.Y + radius * MathF.Sin(k * MathF.PI / 8f) : y;
					bool inside = Inside(vx, vy, 0f, a.BodyAboveCatch, a.FuselageRadius) ||
					              Inside(vx, vy, a.WingOffset, a.BodyAboveCatch, a.WingRadius) ||
					              Inside(vx, vy, -a.WingOffset, a.BodyAboveCatch, a.WingRadius) ||
					              Inside(vx, vy, 0f, a.FinAboveCatch, a.FinRadius);
					AssertEx.True(inside, $"Neptune vertex ({vx:0.00}, {vy:0.00}) from the lock is outside the swept clearance volumes");
				}

				checkedVertices++;
			}
		}

		AssertEx.True(checkedVertices > 30000);
		AssertEx.True(a.HalfSpan < FultonAirframe.Il76.HalfSpan, "The Neptune is cleared for its own, smaller span.");
	}

	private static bool Inside(float x, float y, float cx, float cy, float r) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r;
}
