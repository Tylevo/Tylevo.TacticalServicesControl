using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// Round 6 playtest: "the plane could use some more details like maybe the lights from the untar
/// plane ... even the flares from the a-10 and also maybe the sound the a10 makes when flying", and
/// the clip-in beat. Lamp patterns, the effect schedule, the synthesised sounds (carabiner, helium
/// hiss, line snatch) and the jet loop.
/// </summary>
internal static class FultonAircraftEffectsTests
{
	private static readonly Vector3 Ahead = new(0f, 0f, 1f);
	private static readonly Vector3 Behind = new(0f, 0f, -1f);
	private static readonly Vector3 Left = new(-1f, 0f, 0f);
	private static readonly Vector3 Right = new(1f, 0f, 0f);

	/// <summary>A unit direction <paramref name="degrees"/> round from dead ahead toward the right (negative: the left).</summary>
	private static Vector3 Bearing(float degrees)
	{
		float r = degrees * MathF.PI / 180f;
		return new Vector3(MathF.Sin(r), 0f, MathF.Cos(r));
	}

	[RegressionTest]
	private static void NavigationLightsShowRedOnTheLeftGreenOnTheRightAndWhiteAstern()
	{
		AssertEx.Near(1f, FultonLampPattern.Navigation(Left, -1), 1e-3f, "red from the left");
		AssertEx.Near(0f, FultonLampPattern.Navigation(Right, -1), 1e-3f, "no red from the right");
		AssertEx.Near(1f, FultonLampPattern.Navigation(Right, 1), 1e-3f, "green from the right");
		AssertEx.Near(0f, FultonLampPattern.Navigation(Left, 1), 1e-3f, "no green from the left");
		// Each covers dead ahead round to 110 degrees on its own side.
		AssertEx.True(FultonLampPattern.Navigation(Ahead, -1) > 0.9f && FultonLampPattern.Navigation(Ahead, 1) > 0.9f,
			"both show from dead ahead (an aircraft coming straight at you shows red and green)");
		AssertEx.True(FultonLampPattern.Navigation(Bearing(3f), -1) > 0.5f && FultonLampPattern.Navigation(Bearing(-3f), 1) > 0.5f,
			"and a few degrees across the centre line");
		AssertEx.Near(0f, FultonLampPattern.Navigation(Bearing(10f), -1), 1e-3f, "but not red from well to the right");
		AssertEx.Near(1f, FultonLampPattern.Navigation(Bearing(-100f), -1), 1e-3f);
		AssertEx.Near(0f, FultonLampPattern.Navigation(Bearing(-125f), -1), 1e-3f, "red is not seen from astern");
		AssertEx.Near(0f, FultonLampPattern.Navigation(Bearing(125f), 1), 1e-3f, "green is not seen from astern");
		AssertEx.Near(1f, FultonLampPattern.Tail(Behind), 1e-3f);
		AssertEx.Near(1f, FultonLampPattern.Tail(Bearing(180f - 60f)), 1e-3f, "the tail light covers 70 degrees either side of astern");
		AssertEx.Near(0f, FultonLampPattern.Tail(Left), 1e-3f);
		AssertEx.Near(0f, FultonLampPattern.Tail(Ahead), 1e-3f);
	}

	[RegressionTest]
	private static void BeaconsAlternateAndStrobesDoubleFlash()
	{
		int topFlashes = 0;
		int bottomFlashes = 0;
		int strobeEdges = 0;
		float strobeOn = 0f;
		bool topWasOn = false, bottomWasOn = false, strobeWasOn = false;
		const float dt = 0.002f;
		float span = FultonLampPattern.BeaconPeriod * FultonLampPattern.StrobePeriod * 10f;  // whole periods of both
		for (float t = 0f; t < span; t += dt)
		{
			float top = FultonLampPattern.Beacon(t, 0f);
			float bottom = FultonLampPattern.Beacon(t, 0.5f);
			AssertEx.False(top > 0.2f && bottom > 0.2f, $"beacons flash alternately (t={t:0.000})");
			topFlashes += top > 0.5f && !topWasOn ? 1 : 0;
			bottomFlashes += bottom > 0.5f && !bottomWasOn ? 1 : 0;
			topWasOn = top > 0.5f;
			bottomWasOn = bottom > 0.5f;
			bool strobe = FultonLampPattern.Strobe(t, 0f) > 0.5f;
			strobeEdges += strobe && !strobeWasOn ? 1 : 0;
			strobeWasOn = strobe;
			strobeOn += strobe ? dt : 0f;
		}

		int beaconPeriods = (int)MathF.Round(span / FultonLampPattern.BeaconPeriod);
		int strobePeriods = (int)MathF.Round(span / FultonLampPattern.StrobePeriod);
		AssertEx.True(Math.Abs(topFlashes - beaconPeriods) <= 1 && Math.Abs(bottomFlashes - beaconPeriods) <= 1,
			$"one flash per beacon period ({topFlashes}, {bottomFlashes} in {beaconPeriods})");
		AssertEx.True(Math.Abs(strobeEdges - 2 * strobePeriods) <= 1, $"two strobe flashes a period ({strobeEdges} in {strobePeriods})");
		AssertEx.Near(0.1f * strobePeriods, strobeOn, 0.02f * strobePeriods, "each flash is about 50 ms");
		// The two wingtip strobes are a beat apart, not in unison.
		float beat = FultonLampPattern.StrobePeriod - 0.03f;
		AssertEx.Near(1f, FultonLampPattern.Strobe(beat, 0.04f), 1e-6f);
		AssertEx.Near(0f, FultonLampPattern.Strobe(beat, 0f), 1e-6f);
	}

	[RegressionTest]
	private static void LandingLightsOnlyShowToSomeoneAhead()
	{
		AssertEx.Near(1f, FultonLampPattern.Landing(Ahead), 1e-3f);
		AssertEx.Near(1f, FultonLampPattern.Landing(Bearing(8f)), 1e-3f, "full inside the beam");
		float edge = FultonLampPattern.Landing(Bearing(22f));
		AssertEx.True(edge > FultonLampPattern.LandingSideGlow && edge < 1f, $"fading at the beam's edge ({edge:0.00})");
		AssertEx.True(FultonLampPattern.Landing(Bearing(50f)) <= FultonLampPattern.LandingSideGlow + 1e-3f, "a glow from the side");
		AssertEx.Near(0f, FultonLampPattern.Landing(Right), 1e-3f, "dark from abeam");
		AssertEx.Near(0f, FultonLampPattern.Landing(Behind), 1e-3f, "dark from behind");
	}

	private static (FultonTuning Tuning, FultonFlightPlan Flight, FultonDropPlan Drop) DropPickup(Vector3 landing, int side)
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan flight = FultonFlightPlanner.Plan(tuning);
		AssertEx.True(FultonDropPlanner.TryPlan(tuning, flight.CatchHeight, landing, side, out FultonDropPlan? drop, out string reason), reason);
		return (tuning, flight, drop!);
	}

	[RegressionTest]
	private static void FlybyRecordingsPeakOnEachPassOverThePlayer()
	{
		foreach (Vector3 landing in new[] { new Vector3(1.8f, 0f, -0.6f), new Vector3(-1.8f, 0f, -0.6f), new Vector3(0f, 0f, -2f) })
		{
			foreach (int side in new[] { 1, -1 })
			{
				(FultonTuning tuning, FultonFlightPlan flight, FultonDropPlan drop) = DropPickup(landing, side);
				float catchTime = tuning.PreCatchSeconds + drop.HoldSeconds;
				FultonEffectSchedule schedule = FultonEffectSchedule.Build(drop, catchTime, tuning.AircraftApproachSeconds, flight.HarnessHeight);
				AssertEx.Equal(2, schedule.PassTimes.Count);
				AssertEx.Near(catchTime, schedule.PassTimes[1], 1e-4f, "the catch is the second pass");

				// The drop pass is the run's closest approach to the player (the run's own time is the clock plus delivery).
				var player = new Vector3(0f, flight.HarnessHeight, 0f);
				float passRunTime = schedule.PassTimes[0] + drop.DeliverySeconds;
				float atPass = Vector3.Distance(drop.SampleAircraft(passRunTime).CatchPoint, player);
				for (float t = 0f; t <= drop.ReleaseTime + 8f; t += 0.05f)
				{
					float d = Vector3.Distance(drop.SampleAircraft(t).CatchPoint, player);
					AssertEx.True(d >= atPass - 1f, $"closer at run time {t:0.00}s ({d:0.0} m) than at the pass ({atPass:0.0} m)");
				}

				AssertEx.True(Math.Abs(passRunTime - drop.ReleaseTime) < 3f, "the drop pass is over the drop zone");
				AssertEx.True(schedule.PassTimes[1] - schedule.PassTimes[0] > 15f, "the passes are well apart");
				AssertEx.Near(schedule.PassTimes[0] - FultonEffectSchedule.FlybyPeakSeconds, schedule.FlybyStart(0), 1e-4f);
			}
		}
	}

	[RegressionTest]
	private static void FlaresFollowTheDropAndTheCatchAndLandingLightsLightTheRunsIn()
	{
		(FultonTuning tuning, FultonFlightPlan flight, FultonDropPlan drop) = DropPickup(new Vector3(1.8f, 0f, -0.6f), 1);
		float catchTime = tuning.PreCatchSeconds + drop.HoldSeconds;
		FultonEffectSchedule schedule = FultonEffectSchedule.Build(drop, catchTime, tuning.AircraftApproachSeconds, flight.HarnessHeight);
		float release = drop.ReleaseTime - drop.DeliverySeconds;
		AssertEx.Equal(2, schedule.FlareTimes.Count);
		AssertEx.Near(release + FultonEffectSchedule.DropFlareDelay, schedule.FlareTimes[0], 1e-4f, "flares as the kit leaves the bay");
		AssertEx.True(schedule.FlareTimes[0] < drop.LandTime - drop.DeliverySeconds, "before the kit lands");
		AssertEx.Near(catchTime + FultonEffectSchedule.CatchFlareDelay, schedule.FlareTimes[1], 1e-4f, "flares climbing away with the player");

		float arrival = -drop.DeliverySeconds - FultonIngress.MaxSeconds;
		float approachStart = catchTime - tuning.AircraftApproachSeconds;
		AssertEx.True(schedule.LandingLightsOn(arrival), "on for the arrival and the drop run");
		AssertEx.True(schedule.LandingLightsOn(release), "on over the drop zone");
		float roundStart = release + FultonEffectSchedule.LightsAfterRelease + 0.1f;
		float roundEnd = approachStart - FultonEffectSchedule.ApproachLightsLead - 0.1f;
		AssertEx.True(roundEnd > roundStart, "the racetrack leaves a stretch with the lights off");
		AssertEx.False(schedule.LandingLightsOn(roundStart), "off as it turns away");
		AssertEx.False(schedule.LandingLightsOn((roundStart + roundEnd) * 0.5f), "off on the way round");
		AssertEx.True(schedule.LandingLightsOn(approachStart), "on for the approach");
		AssertEx.True(schedule.LandingLightsOn(catchTime), "on at the catch");
		AssertEx.False(schedule.LandingLightsOn(catchTime + FultonEffectSchedule.LightsAfterCatch + 0.1f), "off once climbing away");

		// Without an airdrop: the catch pass, its flares, the approach lights.
		FultonEffectSchedule plain = FultonEffectSchedule.Build(null, tuning.PreCatchSeconds, tuning.AircraftApproachSeconds, flight.HarnessHeight);
		AssertEx.Equal(1, plain.PassTimes.Count);
		AssertEx.Equal(1, plain.FlareTimes.Count);
		AssertEx.False(plain.LandingLightsOn(0f), "no run in before the approach");
		AssertEx.True(plain.LandingLightsOn(tuning.PreCatchSeconds - tuning.AircraftApproachSeconds));
	}

	[RegressionTest]
	private static void CarabinerClickIsAShortDeterministicDoubleClick()
	{
		float[] a = FultonAudioMath.CarabinerSamples();
		float[] b = FultonAudioMath.CarabinerSamples();
		int rate = FultonAudioMath.CarabinerSampleRate;
		AssertEx.Equal((int)(FultonAudioMath.CarabinerSeconds * rate), a.Length);
		AssertEx.True(a.AsSpan().SequenceEqual(b), "the same click every pickup");
		AssertEx.Near(FultonAudioMath.CarabinerPeak, a.Max(MathF.Abs), 1e-4f, "normalised");

		double Energy(float from, float to)
		{
			double e = 0;
			for (int i = (int)(from * rate); i < (int)(to * rate); i++)
			{
				e += a[i] * (double)a[i];
			}

			return e;
		}

		double total = Energy(0f, FultonAudioMath.CarabinerSeconds);
		AssertEx.True(Energy(0f, 0.02f) / total > 0.5, "most of it is the snap");
		float tick = FultonAudioMath.CarabinerSecondTickSeconds;
		AssertEx.True(Energy(tick, tick + 0.004f) > 2.0 * Energy(tick - 0.008f, tick - 0.004f), "the gate seats with a second tick");
		AssertEx.True(Energy(FultonAudioMath.CarabinerSeconds - 0.05f, FultonAudioMath.CarabinerSeconds) / total < 1e-3,
			"it has died away by the end");
	}

	private static double Rms(float[] x, float from, float to)
	{
		int a = (int)(from * FultonAudioMath.SampleRate), b = (int)(to * FultonAudioMath.SampleRate);
		double e = 0;
		for (int i = a; i < b; i++)
		{
			e += x[i] * (double)x[i];
		}

		return Math.Sqrt(e / Math.Max(1, b - a));
	}

	/// <summary>Share of the energy a one-pole low-pass at <paramref name="cutoff"/> Hz lets through.</summary>
	private static double LowShare(float[] x, float cutoff)
	{
		double k = 1 - Math.Exp(-2 * Math.PI * cutoff / FultonAudioMath.SampleRate), y = 0, low = 0, all = 0;
		foreach (float v in x)
		{
			y += (v - y) * k;
			low += y * y;
			all += v * (double)v;
		}

		return low / all;
	}

	/// <summary>Round 20: the canister's charge hisses for the last two seconds of the kit's opening, building to the launch, which cuts it off.</summary>
	[RegressionTest]
	private static void HeliumHissBuildsToTheLaunchAndIsCutOff()
	{
		float[] hiss = FultonAudioMath.HeliumHissSamples();
		AssertEx.Equal((int)(FultonAudioMath.HissSeconds * FultonAudioMath.SampleRate), hiss.Length);
		AssertEx.True(hiss.AsSpan().SequenceEqual(FultonAudioMath.HeliumHissSamples()), "deterministic");
		AssertEx.Near(FultonAudioMath.HissPeak, hiss.Max(MathF.Abs), 1e-4f);
		double early = Rms(hiss, 0.1f, 0.4f), late = Rms(hiss, 1.5f, 1.85f);
		double rise = 20 * Math.Log10(late / early);
		Console.WriteLine($"     the hiss builds {rise:0.0} dB to the launch");
		AssertEx.True(rise > 4 && rise < 12, $"it builds to the launch ({rise:0.0} dB)");
		AssertEx.True(Rms(hiss, 0.05f, 0.1f) > 0.3 * early, "the valve opens at once");
		AssertEx.True(Rms(hiss, FultonAudioMath.HissSeconds - 0.01f, FultonAudioMath.HissSeconds) < 0.3 * late, "and the bang cuts it off");
		AssertEx.True(LowShare(hiss, 500f) < 0.1, "a hiss: almost nothing below 500 Hz");
	}

	/// <summary>Round 20: the launch is a deep bang with a crack on top, then the lid's clang against the can as the gas rushes out.</summary>
	[RegressionTest]
	private static void LaunchIsABangThenTheLidsClang()
	{
		float[] bang = FultonAudioMath.LaunchSamples();
		AssertEx.Equal((int)(FultonAudioMath.LaunchSeconds * FultonAudioMath.SampleRate), bang.Length);
		AssertEx.True(bang.AsSpan().SequenceEqual(FultonAudioMath.LaunchSamples()), "deterministic");
		AssertEx.Near(FultonAudioMath.LaunchPeak, bang.Max(MathF.Abs), 1e-4f);
		AssertEx.True(Rms(bang, 0f, 0.12f) > 3 * Rms(bang, 0.8f, 1.4f), "the bang is up front and it dies away");
		float hit = FultonBalloonLaunch.LidSwingSeconds;
		// The clang is bright metal over the bang's dull boom: compare the sound's change sample to sample (its highs).
		double Bright(float from, float to)
		{
			double sum = 0;
			int a = (int)(from * FultonAudioMath.SampleRate), b = (int)(to * FultonAudioMath.SampleRate);
			for (int i = Math.Max(1, a); i < b; i++)
			{
				double d = bang[i] - bang[i - 1];
				sum += d * d;
			}

			return Math.Sqrt(sum / Math.Max(1, b - a));
		}

		AssertEx.True(Bright(hit + 0.002f, hit + 0.04f) > 1.5 * Bright(hit - 0.04f, hit - 0.002f), "the lid clangs as it hits the wall");
		AssertEx.True(LowShare(bang, 150f) > 0.2, "a deep bang, not a click");
	}

	[RegressionTest]
	private static void SnatchIsAFrontLoadedLowThump()
	{
		float[] snatch = FultonAudioMath.SnatchSamples();
		AssertEx.Equal((int)(FultonAudioMath.SnatchSeconds * FultonAudioMath.SampleRate), snatch.Length);
		AssertEx.True(snatch.AsSpan().SequenceEqual(FultonAudioMath.SnatchSamples()), "deterministic");
		AssertEx.Near(FultonAudioMath.SnatchPeak, snatch.Max(MathF.Abs), 1e-4f);
		AssertEx.True(Rms(snatch, 0f, 0.25f) > 4 * Rms(snatch, 0.4f, 0.9f), "the jolt is up front");
		AssertEx.True(LowShare(snatch, 150f) > 0.4, "it is mostly the low thump");
	}

	[RegressionTest]
	private static void JetLoopWrapsSeamlesslyAtEvenLoudness()
	{
		const int rate = 8000, channels = 2, loop = 4000, fade = 960;
		var random = new Random(7);
		var section = new float[(loop + fade) * channels];
		for (int i = 0; i < loop + fade; i++)
		{
			for (int c = 0; c < channels; c++)
			{
				// Broadband roar (noise) with a faint whine, like the recording's steady part.
				section[i * channels + c] = 0.06f * MathF.Sin(2f * MathF.PI * 55f * i / rate + c) + 0.4f * (float)(random.NextDouble() * 2 - 1);
			}
		}

		float[] looped = FultonAudioMath.CrossfadeLoop(section, loop, fade, channels);
		AssertEx.Equal(loop * channels, looped.Length);
		for (int c = 0; c < channels; c++)
		{
			// Going round, the last frame is followed by (nearly) the frame that followed it in the recording.
			float wrap = MathF.Abs(looped[c] - section[loop * channels + c]);
			AssertEx.True(wrap < 0.01f, $"channel {c} wraps onto the recording's next frame ({wrap:0.000})");
			AssertEx.Near(section[(loop - 1) * channels + c], looped[(loop - 1) * channels + c], 1e-6f, "the loop's end is untouched");
		}

		double Rms(int from, int to)
		{
			double e = 0;
			for (int i = from * channels; i < to * channels; i++)
			{
				e += looped[i] * (double)looped[i];
			}

			return Math.Sqrt(e / ((to - from) * channels));
		}

		double inFade = Rms(fade / 4, fade * 3 / 4);
		double outside = Rms(fade, loop);
		double db = 20 * Math.Log10(inFade / outside);
		AssertEx.True(Math.Abs(db) < 1.5, $"equal-power crossfade keeps the level ({db:0.00} dB)");
		AssertEx.Throws<ArgumentException>(() => FultonAudioMath.CrossfadeLoop(new float[10], 8, 4, 1));
	}

	[RegressionTest]
	private static void EffectsKeepTheirAuthoredTimingAndTheClipStartsOnTheKit()
	{
		string flares = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonCountermeasures.cs");
		// The A-10 effect's glow and trail fades are fractions of its particle lifetime: never shorten it.
		AssertEx.False(flares.Contains("startLifetime"), "the flare effect keeps its own lifetime");
		AssertEx.True(flares.Contains("Object.Destroy(burst.Effect, "), "trails outlive the aircraft and are then removed");

		string clipIn = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonClipIn.cs");
		// Round 20: where it hangs on the canister, as it hangs there.
		AssertEx.True(clipIn.Contains("harness?.PlaceClip(from, fromRotation);"), "the carabiner starts on the kit, not on the chest");
		// Third playtest: EFT bends the body forward as the view tips down, so the chest ring never
		// came into shot. The carabiner now clips in at a seat held in the camera's own frame.
		AssertEx.True(clipIn.Contains("camera.transform.TransformPoint(ViewSeat)"), "the clip-in seat is in the view, not on the body");
		AssertEx.True(clipIn.Contains("var down = new Vector2(_startRotation.x, Mathf.Max(_startRotation.y, LookDownPitch));"),
			"the look down is by pitch alone and keeps the player's yaw");
		AssertEx.True(clipIn.Contains("_harness.ClipSeatWorld, settle"), "the carabiner settles into the chest ring as the view comes up");
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.True(sequence.Contains("(_clipIn == null || _clipIn.IsDone)"),
			"the line does not aim the carabiner until the clip-in has finished placing it");
		AssertEx.True(sequence.Contains("_clipIn.Finish();"), "the catch seats the carabiner whatever the beat's progress");
		AssertEx.True(sequence.Contains("FultonSettings.ClipInCamera"), "the view is only moved with the setting on");
		AssertEx.True(sequence.Contains("FultonEffectSchedule.Build("), "effects come from the tested schedule");
		string aircraft = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraft.cs");
		foreach (string setting in new[] { "AircraftLights", "AircraftFlares", "AircraftJetSound" })
		{
			AssertEx.True(aircraft.Contains($"FultonSettings.{setting}"), $"{setting} switches its effect off");
		}
	}

	private static string Read(string relative) =>
		// Checkouts on Windows may have CRLF line endings; the checks are written with LF.
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
}
