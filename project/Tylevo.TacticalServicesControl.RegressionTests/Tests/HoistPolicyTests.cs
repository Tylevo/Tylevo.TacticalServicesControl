using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The hoist pickup's numbers and rules (HoistPolicy): the lift time and winch speed, the
/// ramp-cruise-ramp motion of the cable, the clip-on reach, the ground check, the departure hold
/// and the swing of the hook. The game-side runtime builds only on the PC; its wiring is checked
/// in HoistSourceContractTests.
/// </summary>
internal static class HoistPolicyTests
{
	[RegressionTest]
	private static void LiftTakesTheExtractionTimeInsideTheWinchSpeedLimits()
	{
		AssertEx.Near(10f, HoistPolicy.LiftSeconds(15f, 10f), 1e-4f, "15 m at the default 10 s");
		AssertEx.Near(15f / HoistPolicy.MaxLiftSpeed + HoistPolicy.LiftRampSeconds, HoistPolicy.LiftSeconds(15f, 1f), 1e-4f,
			"a very short extraction time is held to the fastest winch speed");
		AssertEx.Near(15f / HoistPolicy.MinLiftSpeed + HoistPolicy.LiftRampSeconds, HoistPolicy.LiftSeconds(15f, 60f), 1e-4f,
			"a very long extraction time is held to the slowest winch speed");
		AssertEx.Equal(0f, HoistPolicy.LiftSeconds(0f, 10f));
		AssertEx.Equal(0f, HoistPolicy.LiftSeconds(float.NaN, 10f));
		AssertEx.Near(HoistPolicy.DefaultLiftSeconds, HoistPolicy.LiftSeconds(15f, float.NaN), 1e-4f,
			"an unusable extraction time falls back to the default");
		AssertEx.Near(HoistPolicy.DefaultLiftSeconds, HoistPolicy.LiftSeconds(15f, -3f), 1e-4f);

		foreach (float length in new[] { 0.5f, 1f, 2.4f, 5f, 12f, 20f, 33f, 44.4f })
		{
			foreach (float extract in new[] { 0.1f, 1f, 5f, 10f, 20f, 45f, 60f })
			{
				float seconds = HoistPolicy.LiftSeconds(length, extract);
				float cruise = CruiseSpeed(length, seconds);
				AssertEx.True(cruise <= HoistPolicy.MaxLiftSpeed + 1e-3f,
					$"{length} m in {seconds:0.00}s runs at {cruise:0.000} m/s, over the fastest winch speed");
				AssertEx.True(cruise >= HoistPolicy.MinLiftSpeed - 1e-3f,
					$"{length} m in {seconds:0.00}s runs at {cruise:0.000} m/s, under the slowest winch speed");
			}
		}
	}

	[RegressionTest]
	private static void CableMotionStartsAndEndsAtRestWithoutJumps()
	{
		foreach (float length in new[] { 2.7f, 6f, 14.2f, 30f, 44.7f })
		{
			float lowerSeconds = HoistPolicy.LowerSeconds(length);
			AssertEx.Near(length / HoistPolicy.LowerSpeed + HoistPolicy.LowerRampSeconds, lowerSeconds, 1e-4f);
			AssertEx.Equal(0f, HoistPolicy.LoweredLength(0f, length));
			AssertEx.Near(length, HoistPolicy.LoweredLength(lowerSeconds, length), 1e-4f);
			AssertEx.Near(length, HoistPolicy.LoweredLength(lowerSeconds + 3f, length), 1e-4f);
			CheckSmooth(t => HoistPolicy.LoweredLength(t, length), lowerSeconds, HoistPolicy.LowerSpeed, $"lowering {length} m");

			float liftSeconds = HoistPolicy.LiftSeconds(length, 10f);
			AssertEx.Equal(0f, HoistPolicy.LiftedLength(0f, length, liftSeconds));
			AssertEx.Near(length, HoistPolicy.LiftedLength(liftSeconds, length, liftSeconds), 1e-4f);
			CheckSmooth(t => HoistPolicy.LiftedLength(t, length, liftSeconds), liftSeconds, HoistPolicy.MaxLiftSpeed,
				$"lifting {length} m");
		}

		AssertEx.Equal(0f, HoistPolicy.TrapezoidPosition(1f, 0f, 2f, 0.5f), "no distance, no motion");
		AssertEx.Equal(5f, HoistPolicy.TrapezoidPosition(1f, 5f, 0f, 0.5f), "no time: at the end at once");
		AssertEx.Equal(5f, HoistPolicy.TrapezoidPosition(float.NaN, 5f, 2f, 0.5f));
		AssertEx.Near(2.5f, HoistPolicy.TrapezoidPosition(1f, 5f, 2f, 0f), 1e-4f, "no ramp: constant speed");
	}

	[RegressionTest]
	private static void ClipReachIsBesideTheHookAtWaistHeight()
	{
		AssertEx.True(HoistPolicy.IsWithinClipReach(0f, 0f));
		AssertEx.True(HoistPolicy.IsWithinClipReach(HoistPolicy.ClipReach, HoistPolicy.ClipHeightReach));
		AssertEx.True(HoistPolicy.IsWithinClipReach(1.2f, -1.4f));
		AssertEx.False(HoistPolicy.IsWithinClipReach(HoistPolicy.ClipReach + 0.01f, 0f), "too far across the ground");
		AssertEx.False(HoistPolicy.IsWithinClipReach(0.5f, HoistPolicy.ClipHeightReach + 0.01f), "the hook is too high");
		AssertEx.False(HoistPolicy.IsWithinClipReach(0.5f, -HoistPolicy.ClipHeightReach - 0.01f), "the hook is too low");
		AssertEx.False(HoistPolicy.IsWithinClipReach(float.NaN, 0f));
		AssertEx.False(HoistPolicy.IsWithinClipReach(0f, float.PositiveInfinity));
		AssertEx.False(HoistPolicy.IsWithinClipReach(-1f, 0f));
	}

	[RegressionTest]
	private static void GroundCheckNeedsTheLandingPointLevelAndAUsableCable()
	{
		AssertEx.True(HoistPolicy.TryAcceptGround(118f, 100f, 100f, out float cable, out string reason), reason);
		AssertEx.Near(17f, cable, 1e-4f, "pulley 18 m up, the hook waits 1 m over the ground");
		AssertEx.Equal(string.Empty, reason);

		AssertEx.True(HoistPolicy.TryAcceptGround(118f, 102.9f, 100f, out _, out _), "a low wall or step is fine");
		AssertEx.False(HoistPolicy.TryAcceptGround(118f, 104f, 100f, out cable, out reason), "a roof under the hoist");
		AssertEx.Contains("above the landing point", reason);
		AssertEx.Equal(0f, cable);
		AssertEx.False(HoistPolicy.TryAcceptGround(118f, 95f, 100f, out _, out reason), "a roof edge with the street below");
		AssertEx.Contains("below the landing point", reason);
		AssertEx.False(HoistPolicy.TryAcceptGround(103.5f, 100f, 100f, out _, out reason));
		AssertEx.Contains("too low", reason);
		AssertEx.False(HoistPolicy.TryAcceptGround(160f, 100f, 100f, out _, out reason));
		AssertEx.Contains("too high", reason);
		AssertEx.False(HoistPolicy.TryAcceptGround(float.NaN, 100f, 100f, out _, out reason));
		AssertEx.Contains("no ground", reason);
	}

	[RegressionTest]
	private static void HelicopterWaitsOnlyWhileTheHoistWorks()
	{
		AssertEx.True(HoistPolicy.HoldsDeparture(HoistPhase.Lowering, 0f, false));
		AssertEx.False(HoistPolicy.HoldsDeparture(HoistPhase.Ready, 0f, false), "a waiting hook uses the normal window");
		AssertEx.True(HoistPolicy.HoldsDeparture(HoistPhase.TakingUp, 10f, false));
		AssertEx.True(HoistPolicy.HoldsDeparture(HoistPhase.Lifting, 50f, false));
		AssertEx.True(HoistPolicy.HoldsDeparture(HoistPhase.Aboard, 60f, true), "held at the door until the raid ends");
		AssertEx.False(HoistPolicy.HoldsDeparture(HoistPhase.Aboard, 60f, false), "after Fika's extract the helicopter leaves");
		AssertEx.False(HoistPolicy.HoldsDeparture(HoistPhase.Retracting, 0f, true));
		AssertEx.False(HoistPolicy.HoldsDeparture(HoistPhase.Closed, 0f, true));
		AssertEx.False(HoistPolicy.HoldsDeparture(HoistPhase.Lifting, HoistPolicy.MaxDepartureHoldSeconds, false),
			"the hold has an end");
		AssertEx.False(HoistPolicy.HoldsDeparture(HoistPhase.Lifting, float.NaN, false));

		float worst = HoistPolicy.LowerSeconds(HoistPolicy.MaxCable) + HoistPolicy.TakeUpSeconds + HoistClipOn.MaxSeconds +
		              HoistPolicy.LiftSeconds(HoistPolicy.MaxCable, 1000f) + HoistPolicy.AboardTimeoutSeconds;
		AssertEx.True(worst < HoistPolicy.MaxDepartureHoldSeconds,
			$"the longest pickup ({worst:0.0}s) must fit in the hold ({HoistPolicy.MaxDepartureHoldSeconds:0}s)");
	}

	[RegressionTest]
	private static void PlayerCentresUnderThePulleyEarlyInTheLift()
	{
		AssertEx.Equal(1f, HoistPolicy.CentringLeft(0f, 10f));
		AssertEx.Equal(1f, HoistPolicy.CentringLeft(-1f, 10f));
		AssertEx.Equal(0f, HoistPolicy.CentringLeft(HoistPolicy.MaxCentringSeconds, 10f));
		AssertEx.Equal(0f, HoistPolicy.CentringLeft(9f, 10f));
		AssertEx.Equal(0f, HoistPolicy.CentringLeft(1f, 2f), "a short lift centres in 40 % of its time");
		float previous = 1f;
		for (float t = 0f; t <= 3f; t += 0.01f)
		{
			float left = HoistPolicy.CentringLeft(t, 10f);
			AssertEx.True(left <= previous + 1e-6f && left >= 0f && left <= 1f, $"at {t:0.00}s");
			AssertEx.True(previous - left < 0.02f, $"no jump at {t:0.00}s");
			previous = left;
		}

		AssertEx.Near(1f, (1f - HoistPolicy.SwingFromOffset) + HoistPolicy.SwingFromOffset, 1e-6f,
			"the centring part and the free swing together start at the whole offset");
	}

	[RegressionTest]
	private static void SwingStaysSmallStableAndDiesAway()
	{
		foreach (float length in new[] { 0.6f, 2f, 8f, 15f, 45f })
		{
			foreach (float dt in new[] { 1f / 240f, 1f / 60f, 1f / 20f, 0.3f })
			{
				float x = 0.5f, z = -0.3f, vx = 0.4f, vz = 0f;
				float peak = 0f;
				for (int i = 0; i < (int)(30f / Math.Min(dt, 0.25f)); i++)
				{
					HoistPolicy.StepSwing(ref x, ref z, ref vx, ref vz, length, dt);
					float size = MathF.Sqrt(x * x + z * z);
					AssertEx.True(float.IsFinite(size), $"finite on {length} m at {dt}s steps");
					peak = Math.Max(peak, size);
				}

				AssertEx.True(peak <= HoistPolicy.MaxSwingOffset + 1e-4f, $"{length} m: swing {peak:0.000} m");
				AssertEx.True(MathF.Sqrt(x * x + z * z) < 0.02f, $"{length} m at {dt}s steps: the swing dies away in 30 s");
			}
		}

		// Half-life: from 0.3 m on a 15 m cable, the swing is about half after 2.5 s.
		float sx = 0.3f, sz = 0f, svx = 0f, svz = 0f;
		float before = Peak(ref sx, ref sz, ref svx, ref svz, 15f, 8f);
		float after = Peak(ref sx, ref sz, ref svx, ref svz, 15f, 8f);
		AssertEx.True(after / before > 0.05f && after / before < 0.25f,
			$"8 s is about three half-lives: {after / before:0.000}");

		float nx = float.NaN, nz = 0f, nvx = 1f, nvz = 1f;
		HoistPolicy.StepSwing(ref nx, ref nz, ref nvx, ref nvz, 10f, 0.02f);
		AssertEx.True(nx == 0f && nz == 0f && nvx == 0f && nvz == 0f, "a broken swing resets");
		float kx = 0.2f, kz = 0.1f, kvx = 0.3f, kvz = 0f;
		HoistPolicy.StepSwing(ref kx, ref kz, ref kvx, ref kvz, 10f, 0f);
		AssertEx.True(kx == 0.2f && kz == 0.1f, "no time, no motion");
	}

	[RegressionTest]
	private static void CableStaysVisibleFarAwayAndThinUpClose()
	{
		AssertEx.Equal(0.011f, HoistPolicy.CableWidth(1f, 0.011f, 0.08f));
		AssertEx.Near(0.032f, HoistPolicy.CableWidth(20f, 0.011f, 0.08f), 1e-6f);
		AssertEx.Equal(0.08f, HoistPolicy.CableWidth(1000f, 0.011f, 0.08f));
		AssertEx.Equal(0.011f, HoistPolicy.CableWidth(float.NaN, 0.011f, 0.08f));
	}

	[RegressionTest]
	private static void HoistSitsOverTheRightCabinDoor()
	{
		AssertEx.Equal("b_vhc_main", HoistPolicy.BodyBoneName);
		AssertEx.True(HoistPolicy.PulleyRight > 1.5f, "outside the fuselage on the right");
		AssertEx.True(HoistPolicy.BoomRootRight < HoistPolicy.PulleyRight);
		AssertEx.True(HoistPolicy.TopGap + HoistPolicy.ChestRingHeight > HoistPolicy.PulleyUp - 0.5f,
			"at the top the player's feet are near the cabin floor, not over the rotor");
		AssertEx.Equal("UH-60 Black Hawk", HoistPolicy.ExitName, "the same exit name as the ground zone");
	}

	private static float CruiseSpeed(float length, float seconds)
	{
		float ramp = Math.Min(HoistPolicy.LiftRampSeconds, seconds / 3f);
		return length / (seconds - ramp);
	}

	private static void CheckSmooth(Func<float, float> position, float duration, float maxSpeed, string what)
	{
		const float step = 1f / 240f;
		float previous = position(0f);
		float startSpeed = position(step) / step;
		AssertEx.True(startSpeed < maxSpeed * 0.1f, $"{what}: starts at rest ({startSpeed:0.000} m/s)");
		float endSpeed = (position(duration) - position(duration - step)) / step;
		AssertEx.True(endSpeed < maxSpeed * 0.1f, $"{what}: ends at rest ({endSpeed:0.000} m/s)");
		for (float t = step; t <= duration + step; t += step)
		{
			float current = position(t);
			AssertEx.True(current >= previous - 1e-5f, $"{what}: never goes back at {t:0.000}s");
			AssertEx.True((current - previous) / step <= maxSpeed + 0.01f,
				$"{what}: {(current - previous) / step:0.000} m/s at {t:0.000}s is over {maxSpeed} m/s");
			previous = current;
		}
	}

	/// <summary>Runs the swing for <paramref name="seconds"/> and returns its largest size in that time.</summary>
	private static float Peak(ref float x, ref float z, ref float vx, ref float vz, float length, float seconds)
	{
		float peak = MathF.Sqrt(x * x + z * z);
		for (float t = 0f; t < seconds; t += 1f / 120f)
		{
			HoistPolicy.StepSwing(ref x, ref z, ref vx, ref vz, length, 1f / 120f);
			peak = Math.Max(peak, MathF.Sqrt(x * x + z * z));
		}

		return peak;
	}
}
