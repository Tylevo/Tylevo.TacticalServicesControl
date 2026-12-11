using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.Json;

internal static class FultonTimingPolicyTests
{
	[RegressionTest]
	private static void DefaultsAreValidAndFitTheAuthorizationWindow()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		AssertEx.True(FultonTimingPolicy.TryValidate(d, "fulton", out string error), error);
		AssertEx.True(d.PreCatchSeconds <= FultonTimingPolicy.MaxPreCatchSeconds);
		AssertEx.True(d.BraceLeadSeconds < d.AircraftApproachSeconds);
		// The server keeps a pending use alive for the longest pre-catch time plus the
		// same settlement margin the helicopter services rely on.
		AssertEx.True(ExtractionTimingPolicy.GetRequiredPendingUseTimeoutSeconds() >=
		              FultonTimingPolicy.MaxPreCatchSeconds + ExtractionTimingPolicy.MinimumAuthorizationSettlementMarginSeconds);
	}

	[RegressionTest]
	private static void ValidationNamesTheOffendingField()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		var badLine = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, d.AircraftApproachSeconds,
			d.BraceLeadSeconds, float.NaN, d.AircraftSpeedMetersPerSecond, d.ClimbRateMetersPerSecond,
			d.MaxLiftAcceleration, d.SlackRatio, d.TowSeconds, d.AttachRadiusMeters, d.ReelInMetersPerSecond);
		AssertEx.False(FultonTimingPolicy.TryValidate(badLine, "fulton", out string error));
		AssertEx.Contains("fulton.lineLengthMeters", error);

		var braceTooLong = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, 5f, 5f, d.LineLengthMeters,
			d.AircraftSpeedMetersPerSecond, d.ClimbRateMetersPerSecond, d.MaxLiftAcceleration, d.SlackRatio,
			d.TowSeconds, d.AttachRadiusMeters, d.ReelInMetersPerSecond);
		AssertEx.False(FultonTimingPolicy.TryValidate(braceTooLong, "fulton", out error));
		AssertEx.Contains("braceLeadSeconds", error);

		var tooSlow = new FultonTuning(10f, 30f, 60f, d.BraceLeadSeconds, d.LineLengthMeters,
			d.AircraftSpeedMetersPerSecond, d.ClimbRateMetersPerSecond, d.MaxLiftAcceleration, d.SlackRatio,
			d.TowSeconds, d.AttachRadiusMeters, d.ReelInMetersPerSecond);
		AssertEx.True(tooSlow.PreCatchSeconds <= FultonTimingPolicy.MaxPreCatchSeconds,
			"Field maxima alone must already fit the authorization window.");
	}

	[RegressionTest]
	private static void SanitizeAlwaysProducesAValidTuning()
	{
		float[] specials = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1000f, 0f, 1e9f };
		foreach (float value in specials)
		{
			var tuning = new FultonTuning(value, value, value, value, value, value, value, value, value, value, value, value);
			FultonTuning sanitized = FultonTimingPolicy.Sanitize(tuning);
			AssertEx.True(FultonTimingPolicy.TryValidate(sanitized, "fulton", out string error), $"{value}: {error}");
		}

		FultonTuning d = FultonTimingPolicy.Defaults;
		var braceAfterCatch = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, 4f, 6f, d.LineLengthMeters,
			d.AircraftSpeedMetersPerSecond, d.ClimbRateMetersPerSecond, d.MaxLiftAcceleration, d.SlackRatio,
			d.TowSeconds, d.AttachRadiusMeters, d.ReelInMetersPerSecond);
		FultonTuning repaired = FultonTimingPolicy.Sanitize(braceAfterCatch);
		AssertEx.True(repaired.BraceLeadSeconds < repaired.AircraftApproachSeconds);
		AssertEx.True(FultonTimingPolicy.TryValidate(repaired, "fulton", out string repairedError), repairedError);
	}
}

internal static class FultonFlightPlannerTests
{
	[RegressionTest]
	private static void DefaultPlanShowsSlackThenAReadableBoundedSnatch()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
		AssertEx.True(plan.TautTime >= 0.2f && plan.TautTime <= 1.5f, $"taut at {plan.TautTime}");
		AssertEx.True(plan.Samples[0].Slack > 1f, "The caught line starts slack.");
		AssertEx.True(plan.LiftOffTime > plan.TautTime, "Lift-off follows tension.");
		AssertEx.True(plan.LiftOffTime < plan.TautTime + 0.6f, $"lift-off at {plan.LiftOffTime}");
		AssertEx.True(plan.GroundTravel < 0.5f, $"The player is lifted, not dragged ({plan.GroundTravel} m).");
		AssertEx.True(plan.PeakLiftAcceleration <= tuning.MaxLiftAcceleration + 1e-3f);

		FultonFlightSample end = plan.Evaluate(tuning.TowSeconds);
		AssertEx.True(end.Harness.Y - plan.HarnessHeight > 30f, $"tow height {end.Harness.Y}");
		float speed = end.HarnessVelocity.Length();
		AssertEx.True(speed > tuning.AircraftSpeedMetersPerSecond * 0.75f &&
		              speed < tuning.AircraftSpeedMetersPerSecond * 1.3f,
			$"The player is towed near aircraft speed ({speed}).");
		AssertEx.True(end.Harness.Z < end.AircraftCatchPoint.Z && end.Harness.Y < end.AircraftCatchPoint.Y,
			"The player trails behind and below the aircraft.");
	}

	[RegressionTest]
	private static void AccelerationAndJerkStayBoundedAndTheBodyNeverSinksAcrossTheConfigurableRange()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		foreach (float line in new[] { FultonTimingPolicy.MinLineLengthMeters, d.LineLengthMeters, FultonTimingPolicy.MaxLineLengthMeters })
		foreach (float speed in new[] { FultonTimingPolicy.MinAircraftSpeed, d.AircraftSpeedMetersPerSecond, FultonTimingPolicy.MaxAircraftSpeed })
		foreach (float accel in new[] { FultonTimingPolicy.MinLiftAcceleration, d.MaxLiftAcceleration, FultonTimingPolicy.MaxLiftAccelerationLimit })
		foreach (float slack in new[] { FultonTimingPolicy.MinSlackRatio, d.SlackRatio, FultonTimingPolicy.MaxSlackRatio })
		foreach (float climb in new[] { FultonTimingPolicy.MinClimbRate, FultonTimingPolicy.MaxClimbRate })
		{
			var tuning = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, d.AircraftApproachSeconds,
				d.BraceLeadSeconds, line, speed, climb, accel, slack, d.TowSeconds, d.AttachRadiusMeters,
				d.ReelInMetersPerSecond);
			string label = $"line={line} speed={speed} accel={accel} slack={slack} climb={climb}";
			FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
			AssertEx.True(FultonFlightPlanner.IsAcceptable(plan, out string reason), $"{label}: {reason}");
			AssertEx.True(plan.PeakLiftAcceleration <= accel + 1e-3f, label);
			AssertEx.True(plan.LiftOffTime > 0f && plan.LiftOffTime < tuning.TowSeconds, $"{label} lift-off {plan.LiftOffTime}");
			float maxStep = FultonFlightPlanner.MaxLiftJerk * FultonFlightPlanner.SampleInterval + 1e-3f;
			for (int i = 1; i < plan.Samples.Length; i++)
			{
				FultonFlightSample a = plan.Samples[i - 1];
				FultonFlightSample b = plan.Samples[i];
				AssertEx.True(IsFinite(b.Harness) && IsFinite(b.HarnessVelocity), $"{label} finite at {b.Time}");
				AssertEx.True(b.LiftAcceleration - a.LiftAcceleration <= maxStep, $"{label} jerk at {b.Time}");
				AssertEx.True(b.Harness.Y >= plan.HarnessHeight - 1e-4f, $"{label} below ground at {b.Time}");
			}

			FultonFlightSample end = plan.Evaluate(tuning.TowSeconds);
			AssertEx.True(end.Harness.Y - plan.HarnessHeight > FultonFlightPlanner.MinTowEndHeight, $"{label} tow height {end.Harness.Y}");
		}
	}

	[RegressionTest]
	private static void SnatchPullsUpFirstSoThePlayerIsNeverDraggedOrSkimmed()
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		foreach (float tow in new[] { FultonTimingPolicy.MinTowSeconds, d.TowSeconds, FultonTimingPolicy.MaxTowSeconds })
		foreach (float reel in new[] { FultonTimingPolicy.MinReelIn, FultonTimingPolicy.MaxReelIn })
		{
			var tuning = new FultonTuning(d.KitDeploySeconds, d.BalloonRiseSeconds, d.AircraftApproachSeconds,
				d.BraceLeadSeconds, d.LineLengthMeters, d.AircraftSpeedMetersPerSecond, d.ClimbRateMetersPerSecond,
				d.MaxLiftAcceleration, d.SlackRatio, tow, d.AttachRadiusMeters, reel);
			FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
			AssertEx.True(FultonFlightPlanner.IsAcceptable(plan, out string reason), $"tow={tow} reel={reel}: {reason}");
			float risen = plan.Evaluate(plan.LiftOffTime + 1f).Harness.Y - plan.HarnessHeight;
			AssertEx.True(risen > 2f, $"one second after lift-off the player is {risen} m up");
		}
	}

	[RegressionTest]
	private static void PlansAreDeterministicAndEvaluationIsContinuous()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan a = FultonFlightPlanner.Plan(tuning);
		FultonFlightPlan b = FultonFlightPlanner.Plan(tuning);
		AssertEx.Equal(a.Samples.Length, b.Samples.Length);
		for (int i = 0; i < a.Samples.Length; i++)
		{
			AssertEx.Equal(a.Samples[i].Harness, b.Samples[i].Harness);
		}

		Vector3 previous = a.Evaluate(0f).Harness;
		for (float t = 0.005f; t < a.Duration + 2f; t += 0.005f)
		{
			Vector3 current = a.Evaluate(t).Harness;
			AssertEx.True(Vector3.Distance(previous, current) < 0.6f, $"jump at {t}");
			previous = current;
		}

		AssertEx.Equal(a.CatchPoint, a.GetApproachPoint(0f));
		AssertEx.True(a.GetApproachPoint(tuning.AircraftApproachSeconds).Z < -100f,
			"The aircraft starts its approach well short of the catch point.");
		AssertEx.Near(a.ApproachDistance, -a.GetApproachPoint(tuning.AircraftApproachSeconds).Z, 0.01f);
	}

	[RegressionTest]
	private static void CatchHeightKeepsTheCaughtLineSlack()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
		float catchDistance = plan.CatchHeight - plan.HarnessHeight;
		AssertEx.Near(tuning.LineLengthMeters / tuning.SlackRatio, catchDistance, 0.01f);
		AssertEx.True(catchDistance < tuning.LineLengthMeters);
	}

	private static bool IsFinite(Vector3 v) =>
		float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}

internal static class FultonLifecycleTests
{
	[RegressionTest]
	private static void SuccessfulPickupCommitsOnceAtTheCatchAndExtractsOnce()
	{
		var life = new FultonLifecycle();
		AdvanceToBrace(life);
		AssertEx.True(life.OwnsPlayer);
		AssertEx.Equal(FultonSettlement.Commit, life.Catch(playerAlive: true));
		AssertEx.Equal(FultonSettlement.None, life.Catch(playerAlive: true), "Never commits twice.");
		AssertEx.True(life.TryAdvance(FultonPhase.Towing));
		AssertEx.True(life.TryRequestExtraction(playerAlive: true));
		AssertEx.False(life.TryRequestExtraction(playerAlive: true), "Extraction is requested once.");
		AssertEx.Equal(FultonSettlement.None, life.Finish(FultonOutcome.Extracted), "A committed pickup is never refunded.");
		AssertEx.Equal(FultonOutcome.Extracted, life.Outcome);
		AssertEx.Equal(FultonSettlement.None, life.Finish(FultonOutcome.Cancelled), "Terminal state is final.");
		AssertEx.Equal(FultonOutcome.Extracted, life.Outcome);
	}

	[RegressionTest]
	private static void EveryPreCatchOutcomeRefundsExactlyOnce()
	{
		foreach (FultonOutcome outcome in new[]
		         {
			         FultonOutcome.Cancelled, FultonOutcome.MissedPickup, FultonOutcome.InitializationFailed,
			         FultonOutcome.PlayerDied, FultonOutcome.RaidEnded
		         })
		{
			foreach (FultonPhase stopAt in new[]
			         {
				         FultonPhase.Idle, FultonPhase.Deploying, FultonPhase.Inflating, FultonPhase.Approaching,
				         FultonPhase.Bracing
			         })
			{
				var life = new FultonLifecycle();
				AdvanceTo(life, stopAt);
				AssertEx.Equal(FultonSettlement.Refund, life.Finish(outcome), $"{outcome} at {stopAt}");
				AssertEx.True(life.IsRefunded);
				AssertEx.Equal(FultonSettlement.None, life.Finish(outcome), $"{outcome} at {stopAt} second finish");
				AssertEx.False(life.IsCommitted);
				AssertEx.False(life.TryRequestExtraction(playerAlive: true));
			}
		}
	}

	[RegressionTest]
	private static void ADeadPlayerIsNeverCaughtCommittedOrExtracted()
	{
		var life = new FultonLifecycle();
		AdvanceToBrace(life);
		AssertEx.Equal(FultonSettlement.None, life.Catch(playerAlive: false));
		AssertEx.False(life.IsCommitted);
		AssertEx.Equal(FultonSettlement.Refund, life.Finish(FultonOutcome.PlayerDied));

		var airborne = new FultonLifecycle();
		AdvanceToBrace(airborne);
		AssertEx.Equal(FultonSettlement.Commit, airborne.Catch(playerAlive: true));
		AssertEx.True(airborne.TryAdvance(FultonPhase.Towing));
		AssertEx.False(airborne.TryRequestExtraction(playerAlive: false));
		AssertEx.Equal(FultonOutcome.PlayerDied, airborne.ResolveInterruption(FultonOutcome.PlayerDied));
		AssertEx.Equal(FultonSettlement.None, airborne.Finish(FultonOutcome.PlayerDied), "Spent at the catch.");
		AssertEx.Throws<InvalidOperationException>(() => new FultonLifecycle().Finish(FultonOutcome.Extracted),
			"Extraction cannot be reported unless the endpoint was invoked.");
	}

	[RegressionTest]
	private static void AirborneFaultsRecoverAndNeverBecomeRefundedCancellationsOrFakeExtractions()
	{
		var life = new FultonLifecycle();
		AdvanceToBrace(life);
		life.Catch(playerAlive: true);
		life.TryAdvance(FultonPhase.Towing);
		AssertEx.Equal(FultonOutcome.Recovered, life.ResolveInterruption(FultonOutcome.InitializationFailed));
		AssertEx.Equal(FultonOutcome.Recovered, life.ResolveInterruption(FultonOutcome.Cancelled));
		AssertEx.Equal(FultonOutcome.RaidEnded, life.ResolveInterruption(FultonOutcome.RaidEnded));

		AssertEx.True(life.TryRequestExtraction(playerAlive: true));
		AssertEx.Equal(FultonOutcome.Extracted, life.ResolveInterruption(FultonOutcome.InitializationFailed));
		life.MarkExtractionFailed();
		AssertEx.Equal(FultonPhase.Recovering, life.Phase);
		AssertEx.False(life.ExtractionInvoked);
		AssertEx.Equal(FultonOutcome.Recovered, life.ResolveInterruption(FultonOutcome.InitializationFailed));
		AssertEx.Throws<InvalidOperationException>(() => life.Finish(FultonOutcome.Extracted));
		AssertEx.Equal(FultonSettlement.None, life.Finish(FultonOutcome.Recovered));
	}

	[RegressionTest]
	private static void PhasesOnlyMoveForward()
	{
		var life = new FultonLifecycle();
		AssertEx.False(life.TryAdvance(FultonPhase.Approaching));
		AssertEx.False(life.TryAdvance(FultonPhase.Towing));
		AssertEx.Equal(FultonSettlement.None, life.Catch(playerAlive: true), "No catch before the brace.");
		AssertEx.True(life.TryAdvance(FultonPhase.Deploying));
		AssertEx.False(life.TryAdvance(FultonPhase.Deploying));
		AssertEx.False(life.TryAdvance(FultonPhase.Bracing));
		AssertEx.False(life.OwnsPlayer);
		AssertEx.True(FultonLifecycle.IsPreCatch(FultonPhase.Bracing));
		AssertEx.False(FultonLifecycle.IsPreCatch(FultonPhase.Caught));
	}

	private static void AdvanceToBrace(FultonLifecycle life) => AdvanceTo(life, FultonPhase.Bracing);

	private static void AdvanceTo(FultonLifecycle life, FultonPhase target)
	{
		foreach (FultonPhase phase in new[] { FultonPhase.Deploying, FultonPhase.Inflating, FultonPhase.Approaching, FultonPhase.Bracing })
		{
			if (life.Phase == target)
			{
				return;
			}

			AssertEx.True(life.TryAdvance(phase), $"advance to {phase}");
		}
	}
}

internal static class FultonSourceContractTests
{
	private const string ServicePath = "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs";
	private const string SequencePath = "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs";

	[RegressionTest]
	private static void SiteAndSinglePlayerGateAreCheckedBeforeAnyPayment()
	{
		string source = Read(ServicePath);
		int plan = source.IndexOf("public override async UniTaskVoid PlanRequest", StringComparison.Ordinal);
		int restriction = source.IndexOf("FultonAvailability.RestrictionReason", plan, StringComparison.Ordinal);
		int validate = source.IndexOf("FultonSiteValidator.Evaluate(player, plan)", plan, StringComparison.Ordinal);
		int pay = source.IndexOf("FireSupportPayment.TryPayForDeploymentAsync", plan, StringComparison.Ordinal);
		AssertEx.True(plan >= 0 && restriction > plan && validate > restriction && pay > validate,
			"Fika gate, then site validation, then payment.");
		AssertEx.Contains("sequence.Caught += _ => FireSupportPayment.CommitConsumedAuthorization(authorizationUse);", source);
		AssertEx.Contains("FireSupportPayment.RefundConsumedAuthorizationAsync(authorizationUse)", source);
	}

	[RegressionTest]
	private static void ExtractionEndpointRequiresALivingLocalPlayerAndUsesFikaExtractWhenHosting()
	{
		string source = Read(ServicePath);
		int start = source.IndexOf("public static bool TryExtract(Player player)", StringComparison.Ordinal);
		int alive = source.IndexOf("player.HealthController.IsAlive", start, StringComparison.Ordinal);
		int mainAlive = source.IndexOf("world.IsMainPlayerAlive()", start, StringComparison.Ordinal);
		int client = source.IndexOf("FultonAvailability.IsFikaClient", start, StringComparison.Ordinal);
		int fika = source.IndexOf("FireSupportExtraction.TryOverrideExtract(player, ExitName)", start, StringComparison.Ordinal);
		int stop = source.IndexOf("StopSession(player.ProfileId, ExitStatus.Survived, ExitName)", start, StringComparison.Ordinal);
		AssertEx.True(start >= 0 && alive > start && mainAlive > start && client > alive && fika > client && stop > fika,
			"living player, then the Fika client lock, then Fika's extract, then the session stop.");

		// Fika installed is not a lock: only a raid that another PC hosts is.
		AssertEx.False(source.Contains("Chainloader"), "the Fulton must not lock because the Fika mod is installed");
		AssertEx.Contains("public static bool IsFikaClient => FireSupportExtraction.IsRaidHostedElsewhere;", source);
		string fikaIntegration = Read("project/SamSWAT.FireSupport.Fika.Interop/FikaIntegration.cs");
		AssertEx.Contains("FireSupportExtraction.RaidHostedElsewhereCheck = IsFikaClient;", fikaIntegration);
		AssertEx.Contains("return FikaBackendUtils.IsClient;", fikaIntegration);
	}

	[RegressionTest]
	private static void SequenceRestoresControlOnEveryExitAndRaidTeardownStopsIt()
	{
		string sequence = Read(SequencePath);
		AssertEx.Contains("private void OnDestroy()", sequence);
		AssertEx.Contains("ReleasePlayer(restoreHands: false);", sequence);
		AssertEx.Contains("_carrier.Release(restoreHands);", sequence);
		AssertEx.Contains("FinishSequence(_lifecycle.ResolveInterruption(FultonOutcome.RaidEnded), null);", sequence);
		// TSC's raid teardown and availability go through FultonBridge to the TSC Fulton add-on.
		string dispose = Read("project/SamSWAT.FireSupport/Patches/GameWorldDisposePatch.cs");
		AssertEx.Contains("FultonBridge.ResetForRaidBoundary(\"raid disposed\");", dispose);
		string availability = Read("project/SamSWAT.FireSupport/Unity/FireSupportServiceAvailability.cs");
		AssertEx.Contains("return FultonBridge.RestrictionReason;", availability);
		string api = Read("project/Tylevo.TacticalServicesControl.Fulton/FultonAddonApi.cs");
		AssertEx.Contains("public void ResetForRaidBoundary(string reason) => FultonService.ResetForRaidBoundary(reason);", api);
		AssertEx.Contains("public string RestrictionReason => FultonAvailability.RestrictionReason;", api);
	}

	[RegressionTest]
	private static void PreviewFindingsStayFixed()
	{
		// Found in the Blender sequence preview (extras/fulton-assets/preview_sequence.py).
		string sequence = Read(SequencePath);
		AssertEx.Contains("new FultonKitProp(FultonSiteValidator.FindKitPropPosition(_site), kitRotation)", sequence);
		AssertEx.Contains("private const float BalloonAboveCatch = 9f;", sequence);
		AssertEx.Contains("_aircraft.TryGetBellyRoute(lower.Value, out Vector3 fairlead)", sequence);
		AssertEx.Contains("_tether.Draw(lower.Value, upper, slack, sway, dt, via);", sequence);

		string aircraft = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraft.cs");
		AssertEx.Contains("Vector3 lockPoint = nose + new Vector3(0f, -ChinDrop, NoseClearance);", aircraft);
		AssertEx.Contains("renderer is not (MeshRenderer or SkinnedMeshRenderer)", aircraft);
		AssertEx.Contains("t.position = catchPoint - t.TransformVector(_localCatchPoint);", aircraft);

		string tether = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonTether.cs");
		AssertEx.Contains("Mathf.Sin(u * 40f) * Mathf.Sin(u * Mathf.PI)", tether);
		AssertEx.Contains("private const float NearWidth = 0.009f;", tether);

		string validator = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSiteValidator.cs");
		// The airframe volumes hang off the chin-level lock, tilted with the aircraft in a bank.
		AssertEx.Contains("Vector3 body = from + up * airframe.BodyAboveCatch;", validator);
		AssertEx.Contains("from + up * airframe.FinAboveCatch", validator);
	}

	[RegressionTest]
	private static void CodeReviewFindingsStayFixed()
	{
		string sequence = Read(SequencePath);
		// Teardown returns the borrowed aircraft while the raid's pools still exist.
		int teardown = sequence.IndexOf("public void AbortForTeardown(string reason)", StringComparison.Ordinal);
		int disposeNow = sequence.IndexOf("DisposeNow();", teardown, StringComparison.Ordinal);
		int update = sequence.IndexOf("private void Update()", teardown, StringComparison.Ordinal);
		AssertEx.True(teardown >= 0 && disposeNow > teardown && disposeNow < update, "teardown disposes synchronously");
		// Recovery follows the surface below the drifting player and never releases mid-air.
		AssertEx.Contains("if (TryFindGroundBelow(_recoveryRoot, out float ground))", sequence);
		AssertEx.Contains("float ground = TryFindGroundBelow(root, out float hit) ? hit : _site.KitPosition.y;", sequence);
		AssertEx.Contains("ReleaseToGround();", sequence);
		AssertEx.Contains("public static bool AnyInProgress => Active != null && Active.IsInProgress;", sequence);

		string service = Read(ServicePath);
		AssertEx.Contains("if (FultonSequence.AnyInProgress)", service);
		AssertEx.Contains("sequence.LandedAfterExtraction += _ => StartCompletedCooldown(cancellationToken);", service);

		string aircraft = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraft.cs");
		AssertEx.Contains("if (plane.view == null || !plane.gameObject.activeSelf)", aircraft);
		AssertEx.Contains("renderer.enabled = true;", aircraft);
		AssertEx.Contains("ReturnPooled(plane);", aircraft);

		string carrier = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPlayerCarrier.cs");
		AssertEx.Contains("_previousPoseLevel = context.PoseLevel;", carrier);
		AssertEx.Contains("player.MovementContext.SetPoseLevel(_previousPoseLevel, force: true);", carrier);
	}

	[RegressionTest]
	private static void UnityCheckFindingsStayFixed()
	{
		// Found in the Unity editor check: cached meshes destroyed outside the library were
		// handed out as empty props. The library now rebuilds them before instantiating.
		string library = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPropLibrary.cs");
		int ensure = library.IndexOf("private static void EnsureLoaded()", StringComparison.Ordinal);
		int heal = library.IndexOf("if (s_loadAttempted && s_available && AnyBuiltObjectDestroyed())", ensure, StringComparison.Ordinal);
		int guard = library.IndexOf("if (s_loadAttempted)", ensure, StringComparison.Ordinal);
		AssertEx.True(ensure >= 0 && heal > ensure && (guard < 0 || heal < guard), "the rebuild check runs before the cached result is returned");
		AssertEx.Contains("if (part.Mesh == null", library);
	}

	[RegressionTest]
	private static void PlaytestFindingsStayFixed()
	{
		// First SPT playtest: the harness strap filled the first-person view during the tow.
		string sequence = Read(SequencePath);
		int draw = sequence.IndexOf("private void DrawLine(float dt)", StringComparison.Ordinal);
		int keepClear = sequence.IndexOf("_harness.KeepClearOf(camera.transform.position);", draw, StringComparison.Ordinal);
		int tether = sequence.IndexOf("if (_tether == null)", draw, StringComparison.Ordinal);
		AssertEx.True(draw >= 0 && keepClear > draw && keepClear < tether, "the harness is kept clear of the camera every frame");
		// Round 10: while the body on the line places the camera, the rig does it right after the pose, against the final camera.
		// Round 11: not while the harness is packed in the kit or not shown yet (nothing of it is near the lens there).
		AssertEx.Contains("if (_harness.IsVisible && !_harness.IsInKit && (_dangle == null || !_dangle.PlacedCameraRecently))", sequence);
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		FultonWindAndWinchTests.AssertBefore(rig, "FultonRideCamera.Place(camera, _viewPosition, _viewRotation);", "_harness?.KeepClearOf(_viewPosition);");
		AssertEx.Contains("_balloon.PlaceFlags(_tether,", sequence);

		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		// Round 10: part by part, by the distance to the part's own points, with a margin before it shows again.
		AssertEx.Contains("bool hide = Hidden ? distance < CameraClearance + ClearanceHysteresis : distance < CameraClearance;", props);
		AssertEx.Contains("_renderer.enabled = !hide;", props);
		// The runtime lid angle must match the angle the kit was authored and baked for (round 20: the canister's lid).
		string builder = Read("extras/fulton-assets/build_fulton_assets.py");
		AssertEx.Contains("public const float LidOpenDegrees = 253f;", props);
		AssertEx.Contains("KIT_LID_OPEN_DEGREES = 253.0", builder);
		AssertEx.Contains("public const float AuthoredMouthHeight = 0.62f;", props);
		AssertEx.Contains("public const float AuthoredRadius = 0.21f;", props);
		AssertEx.Contains("public const float MouthHeight = 0.62f;", Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDonning.cs"));
		AssertEx.Contains("KIT_R, KIT_RIM, KIT_FLOOR = 0.21, 0.62, 0.06", builder);

		string library = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonPropLibrary.cs");
		AssertEx.Contains("material.EnableKeyword(\"_NORMALMAP\");", library);
		AssertEx.Contains("material.EnableKeyword(\"_METALLICGLOSSMAP\");", library);
		AssertEx.Contains("texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);", library);
		string service = Read(ServicePath);
		AssertEx.Contains("FultonPropLibrary.Preload();", service);

		string aircraft = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraft.cs");
		// Deflector cables hang off the borrowed airframe, so they must never go back to the pool with it.
		int dispose = aircraft.IndexOf("public void Dispose()", StringComparison.Ordinal);
		int cables = aircraft.IndexOf("Object.Destroy(_cables);", dispose, StringComparison.Ordinal);
		int pool = aircraft.IndexOf("ReturnPooled(_pooled);", dispose, StringComparison.Ordinal);
		AssertEx.True(dispose >= 0 && cables > dispose && cables < pool, "cables are destroyed before the plane returns to its pool");
		AssertEx.Contains("\"TSC Fulton Deflector Cables\"", aircraft);
	}

	[RegressionTest]
	private static void ExistingServiceIdentitiesAreUnchanged()
	{
		AssertEx.Equal(2, (int)ESupportType.Strafe);
		AssertEx.Equal(4, (int)ESupportType.Extract);
		AssertEx.Equal(6, (int)ESupportType.Uav);
		AssertEx.Equal(8, (int)ESupportType.DoubleStrafe);
		AssertEx.Equal(10, (int)ESupportType.PriorityExfil);
		AssertEx.Equal(12, (int)ESupportType.FocusedSweep);
		// TSC gave 14 to the mortar strike and 16 to the covered extraction while the Fulton work was
		// on its own branch, so the Fulton took the next free number when it came in.
		AssertEx.Equal(14, (int)ESupportType.Mortar);
		AssertEx.Equal(16, (int)ESupportType.Escort);
		AssertEx.Equal(18, (int)ESupportType.Fulton);
		AssertEx.Equal("PriorityExfil", ServicePaymentPolicy.GetServiceKey(ESupportType.PriorityExfil));
		AssertEx.Equal("Fulton", ServicePaymentPolicy.GetServiceKey(ESupportType.Fulton));
	}

	private static string Read(string relative) =>
		// Checkouts on Windows may have CRLF line endings; the checks are written with LF.
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
}

internal static class FultonPayloadTests
{
	private const string PayloadPath = "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/fulton_props.json";

	/// <summary>
	/// Unity's front face is Cross(b - a, c - a) in its own coordinates. Every
	/// shipped triangle must face the way its normals do, or the prop renders
	/// inside out (the first payload did: the Blender-to-Unity axis swap mirrors
	/// triangles and the exporter did not reverse them).
	/// </summary>
	[RegressionTest]
	private static void ShippedPropMeshesFaceOutwardInUnityWinding()
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		AssertEx.Equal("TSC_FULTON_PROPS", payload.RootElement.GetProperty("root").GetString());
		foreach (JsonProperty asset in payload.RootElement.GetProperty("assets").EnumerateObject())
		{
			foreach (JsonElement part in asset.Value.GetProperty("parts").EnumerateArray())
			{
				JsonElement mesh = part.GetProperty("mesh");
				float[] p = mesh.GetProperty("positions").EnumerateArray().Select(e => e.GetSingle()).ToArray();
				float[] n = mesh.GetProperty("normals").EnumerateArray().Select(e => e.GetSingle()).ToArray();
				int[] index = mesh.GetProperty("indices").EnumerateArray().Select(e => e.GetInt32()).ToArray();
				int facing = 0;
				int reversed = 0;
				for (int k = 0; k < index.Length; k += 3)
				{
					Vector3 a = At(p, index[k]);
					Vector3 cross = Vector3.Cross(At(p, index[k + 1]) - a, At(p, index[k + 2]) - a);
					Vector3 normal = At(n, index[k]) + At(n, index[k + 1]) + At(n, index[k + 2]);
					float dot = Vector3.Dot(cross, normal);
					if (dot > 0f)
					{
						facing++;
					}
					else if (dot < 0f)
					{
						reversed++;
					}
				}

				string label = $"{asset.Name}/{part.GetProperty("name").GetString()}";
				AssertEx.True(facing > 0 && reversed <= facing / 100, $"{label}: {facing} facing, {reversed} reversed");
			}
		}
	}

	/// <summary>The rope endpoints must sit where the line visibly attaches (the first payload exported them at 0,0,0).</summary>
	[RegressionTest]
	private static void ShippedRopeAnchorsSitOnTheirAttachmentHardware()
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		JsonElement assets = payload.RootElement.GetProperty("assets");
		Vector3 balloonRing = Anchor(assets, "Balloon", "LineAttach");
		Vector3 riserRing = Anchor(assets, "Harness", "LineAttach");
		Vector3 kitReel = Anchor(assets, "Kit", "LineOrigin");
		Vector3 yokeLock = Anchor(assets, "Yoke", "CatchPoint");
		// Round 20's teardrop: the ring under its neck (1.48 m under its middle).
		AssertEx.True(balloonRing.Y < -1.5f, $"balloon ring hangs under the envelope ({balloonRing})");
		// Round 6: the line hangs from the carabiner clipped into the chest ring, high on the right chest.
		AssertEx.True(riserRing.X > 0.1f && riserRing.Y > 0.15f && riserRing.Z > 0.15f,
			$"the line's eye is on the carabiner on the right chest ({riserRing})");
		// Round 22: the line leaves through the fairlead inside the back of the canister's rim (+X).
		AssertEx.True(kitReel.Y > 0.61f && kitReel.Y < 0.64f && kitReel.X > 0.15f && kitReel.X < 0.21f, $"the line leaves the can at the back of its rim ({kitReel})");
		AssertEx.True(yokeLock.Length() < 1e-3f, $"the yoke lock is the yoke origin ({yokeLock})");
		JsonElement lid = assets.GetProperty("Kit").GetProperty("parts").EnumerateArray()
			.Single(part => part.GetProperty("name").GetString() == "Lid");
		Vector3 hinge = At(lid.GetProperty("position").EnumerateArray().Select(e => e.GetSingle()).ToArray(), 0);
		AssertEx.True(hinge.X > 0.21f && hinge.Y > 0.62f, $"the lid pivots on its hinge pin at the can's back ({hinge})");
		// Round 22: a clip on each side, each part pivoted where its lead goes over the rim and not turned in its own frame
		// (the line's tail turns it), its carabiner's rest outside the wall under the rim.
		for (int k = 1; k <= 4; k++)
		{
			JsonElement part = assets.GetProperty("Kit").GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("name").GetString() == $"Clip{k}");
			Vector3 pivot = At(part.GetProperty("position").EnumerateArray().Select(e => e.GetSingle()).ToArray(), 0);
			JsonElement r = part.GetProperty("rotation");
			AssertEx.True(pivot.Y > 0.62f && pivot.Y < 0.63f, $"Clip{k} pivots on the rim ({pivot})");
			AssertEx.True(MathF.Abs(r[3].GetSingle()) > 0.99999f, $"Clip{k} is not turned in its own frame");
			Vector3 rest = Anchor(assets, "Kit", $"ClipRest{k}");
			AssertEx.True(rest.Y > 0.35f && rest.Y < 0.62f && MathF.Sqrt(rest.X * rest.X + rest.Z * rest.Z) > 0.22f,
				$"clip {k}'s carabiner hangs outside the can's wall ({rest})");
		}
	}

	/// <summary>
	/// EFT's first-person eye sits about 0.384 m above and 0.157 m in front of Spine3
	/// (skeleton bundle, bind pose). The first harness ran straps over the shoulders to
	/// eye height, about 0.2 m from the camera, and filled the screen in the playtest. The
	/// clip-in harness keeps everything in front of the eye at least 0.17 m away and nothing
	/// inside the straight-ahead view (35 degrees down, 50 either side) nearer than 0.35 m; its
	/// ring and carabiner show only when looking down, and the line leaves them well to the right
	/// of the face.
	/// </summary>
	[RegressionTest]
	private static void ShippedHarnessKeepsClearOfTheFirstPersonEye()
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		JsonElement harness = payload.RootElement.GetProperty("assets").GetProperty("Harness");
		var eye = new Vector3(0f, 0.384f, 0.157f);
		float nearestInFront = float.MaxValue;
		float nearestInView = float.MaxValue;
		foreach (JsonElement part in harness.GetProperty("parts").EnumerateArray())
		{
			Vector3 offset = At(part.GetProperty("position").EnumerateArray().Select(e => e.GetSingle()).ToArray(), 0);
			// Round 10: the parts are separate (the ring is stood up in its own frame), so each is placed as the runtime places it.
			JsonElement r = part.GetProperty("rotation");
			var rotation = new Quaternion(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle(), r[3].GetSingle());
			float[] p = part.GetProperty("mesh").GetProperty("positions").EnumerateArray().Select(e => e.GetSingle()).ToArray();
			for (int i = 0; i < p.Length / 3; i++)
			{
				Vector3 d = offset + Vector3.Transform(At(p, i), rotation) - eye;
				if (d.Z <= -0.02f)
				{
					continue;  // behind the eye: never on screen
				}

				nearestInFront = Math.Min(nearestInFront, d.Length());
				float down = MathF.Atan2(-d.Y, Math.Max(d.Z, 1e-6f)) * 180f / MathF.PI;
				float side = MathF.Atan2(Math.Abs(d.X), Math.Max(d.Z, 1e-6f)) * 180f / MathF.PI;
				if (down < 35f && side < 50f)
				{
					nearestInView = Math.Min(nearestInView, d.Length());
				}
			}
		}

		AssertEx.True(nearestInFront >= 0.17f, $"harness comes within {nearestInFront:0.000} m in front of the first-person eye");
		AssertEx.True(nearestInView >= 0.35f, $"harness is {nearestInView:0.000} m away in the straight-ahead view");
		Vector3 eyeToLine = Anchor(payload.RootElement.GetProperty("assets"), "Harness", "LineAttach") - eye;
		AssertEx.True(eyeToLine.X >= 0.12f, $"the line leaves the chest {eyeToLine.X:0.00} m right of the eye");
	}

	/// <summary>Every texture a shipped material names exists and is in the TSC Fulton add-on's install list.</summary>
	[RegressionTest]
	private static void ShippedTextureSetsExistAndAreAllowlisted()
	{
		string root = PilotPolicyTestFixture.RepositoryRoot;
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,
			PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		string allowlist = File.ReadAllText(Path.Combine(root, "project", "Tylevo.TacticalServicesControl.Fulton", "package-files.json"));
		int textures = 0;
		foreach (JsonProperty material in payload.RootElement.GetProperty("materials").EnumerateObject())
		{
			foreach (string key in new[] { "texture", "normal", "metallicGloss" })
			{
				if (!material.Value.TryGetProperty(key, out JsonElement file) || string.IsNullOrEmpty(file.GetString()))
				{
					continue;
				}

				string name = file.GetString() ?? string.Empty;
				AssertEx.True(File.Exists(Path.Combine(root, "project", "Tylevo.TacticalServicesControl.Fulton", "CopyToOutput", "assets", "content",
					"fulton", name)), $"{material.Name}.{key}: {name} is missing");
				AssertEx.Contains($"\"assets/content/fulton/{name}\"", allowlist);
				textures++;
			}
		}

		AssertEx.True(textures >= 12, $"each prop ships an albedo, normal and metallic-gloss map ({textures})");
	}

	/// <summary>The runtime finds the marker flags, the deflector-cable root and the lid hinge it animates.</summary>
	[RegressionTest]
	private static void ShippedPropsCarryTheirRuntimeParts()
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(
			PilotPolicyTestFixture.RepositoryRoot, PayloadPath.Replace('/', Path.DirectorySeparatorChar))));
		JsonElement assets = payload.RootElement.GetProperty("assets");
		string[] balloonParts = assets.GetProperty("Balloon").GetProperty("parts").EnumerateArray()
			.Select(part => part.GetProperty("name").GetString() ?? string.Empty).ToArray();
		foreach (string flag in new[] { "Flag0", "Flag1", "Flag2" })
		{
			AssertEx.True(balloonParts.Contains(flag), $"balloon has {flag}");
		}

		AssertEx.True(assets.GetProperty("Yoke").GetProperty("anchors").TryGetProperty("FendRoot", out _), "yoke has FendRoot");
		string[] harnessParts = assets.GetProperty("Harness").GetProperty("parts").EnumerateArray()
			.Select(part => part.GetProperty("name").GetString() ?? string.Empty).ToArray();
		AssertEx.True(harnessParts.Contains("Clip"), "the line's carabiner is a separate part (it moves in the clip-in)");
		string[] kitParts = assets.GetProperty("Kit").GetProperty("parts").EnumerateArray()
			.Select(part => part.GetProperty("name").GetString() ?? string.Empty).ToArray();
		foreach (string part in new[] { "Lid", "Clip1", "Clip2", "Clip3", "Clip4" })
		{
			AssertEx.True(kitParts.Contains(part), $"the canister has its {part} (rounds 20 and 22)");
		}

		AssertEx.False(kitParts.Contains("Clips") || kitParts.Contains("ClipMine"), "rounds 20 and 21's clips are gone");

		for (int k = 1; k <= 4; k++)
		{
			AssertEx.True(assets.GetProperty("Kit").GetProperty("anchors").TryGetProperty($"ClipRest{k}", out _), $"the canister has clip {k}'s rest");
		}
		JsonElement neptune = assets.GetProperty("Neptune").GetProperty("anchors");
		foreach (string lamp in new[] { "NavLeft", "NavRight", "TailLight", "BeaconTop", "BeaconBottom", "StrobeLeft", "StrobeRight",
			         "LandingLeft", "LandingRight", "Searchlight" })
		{
			AssertEx.True(neptune.TryGetProperty(lamp, out _), $"the Neptune has its {lamp} light anchor");
		}

		Vector3 navLeft = Anchor(assets, "Neptune", "NavLeft");
		Vector3 navRight = Anchor(assets, "Neptune", "NavRight");
		AssertEx.True(navLeft.X < -14f && navRight.X > 14f, "the navigation lights are on the wingtips (red left, green right)");
	}

	private static Vector3 Anchor(JsonElement assets, string asset, string anchor) =>
		At(assets.GetProperty(asset).GetProperty("anchors").GetProperty(anchor).GetProperty("position")
			.EnumerateArray().Select(e => e.GetSingle()).ToArray(), 0);

	private static Vector3 At(float[] values, int vertex) =>
		new(values[vertex * 3], values[vertex * 3 + 1], values[vertex * 3 + 2]);
}
