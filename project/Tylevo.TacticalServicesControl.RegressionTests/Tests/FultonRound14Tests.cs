using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Round 14, found with the animator's files: at the clip-in the shoulders jumped 2.8 degrees in one frame as the right
/// hand started and stopped holding the carabiner (the brace and clip-in keys switched); the hand now also tugs the
/// carabiner to check it after the click; and the snatch whips through the body (the back straightened by the jolt,
/// the spine following the hands and shoulders) instead of the whole body moving at once.
/// </summary>
internal static class FultonRound14Tests
{
	[RegressionTest]
	private static void TheClipInPoseComesInWithTheHoldInsteadOfJumping()
	{
		AssertKey(FultonBodyKeys.Brace, FultonBodyKeys.Braced(0f), "no hold: the brace");
		AssertKey(FultonBodyKeys.ClipIn, FultonBodyKeys.Braced(1f), "a full hold: the clip-in");
		// The hold comes in smoothly (FultonClipIn.HandWeightAt), so the key does too: a small step of the hold is a small step of the pose.
		float worst = 0f;
		for (float h = 0f; h < 1f; h += 0.01f)
		{
			FultonBodyKey a = FultonBodyKeys.Braced(h);
			FultonBodyKey b = FultonBodyKeys.Braced(h + 0.01f);
			worst = MathF.Max(worst, MathF.Max(MathF.Abs(b.ClavicleRaise - a.ClavicleRaise), MathF.Abs(b.ClavicleForward - a.ClavicleForward)));
		}

		AssertEx.True(worst < 0.05f, $"the shoulders move at most {worst:0.000} degrees for a hundredth of the hold");
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		AssertEx.Contains("key = FultonBodyKeys.Braced(clipIn);", rig, "the rig blends the two keys by the hold");
		AssertEx.Contains("float clipIn = _hasHold ? Mathf.Clamp01(_holdWeight) : 0f;", rig);
		AssertEx.False(rig.Contains("phase = _hasHold ? FultonBodyPhase.ClipIn : FultonBodyPhase.Brace;"), "no switch on the hold's first and last frame");
	}

	[RegressionTest]
	private static void TheHandTugsTheCarabinerToCheckItAfterTheClick()
	{
		const float click = 0.85f; // FultonClipIn.SnapAt
		const float carried = 1.1f; // FultonClipIn.LookUpFrom: from here it is carried into the chest ring
		AssertEx.Near(0f, FultonClipInBeat.TugAt(click), 1e-6f, "nothing at the click");
		AssertEx.True(FultonClipInBeat.TugFrom > click, "the tug comes after the click");
		float peak = 0f;
		float peakAt = 0f;
		for (float t = 0f; t <= 1.7f; t += 0.001f)
		{
			float tug = FultonClipInBeat.TugAt(t);
			AssertEx.True(tug >= 0f && tug <= FultonClipInBeat.TugDepth + 1e-6f, $"down the line only, at most its depth ({tug:0.0000} m at {t:0.000} s)");
			if (tug > peak)
			{
				peak = tug;
				peakAt = t;
			}
		}

		AssertEx.Near(FultonClipInBeat.TugDepth, peak, 1e-4f, "pulled its full depth");
		AssertEx.Near(FultonClipInBeat.TugFrom + FultonClipInBeat.TugDownSeconds, peakAt, 0.002f, "quickly down");
		AssertEx.True(FultonClipInBeat.TugFrom + FultonClipInBeat.TugDownSeconds + FultonClipInBeat.TugBackSeconds <= carried,
			"and back before it is carried into the ring");
		AssertEx.Near(0f, FultonClipInBeat.TugAt(carried), 1e-6f);
		string clip = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonClipIn.cs");
		string held = FultonWindAndWinchTests.Between(clip, "if (_snapped && inView)", "else if (_snapped)");
		FultonWindAndWinchTests.AssertBefore(held, "float tug = FultonClipInBeat.TugAt(elapsed);", "_harness.PlaceClip(Vector3.Lerp(held, _harness.ClipSeatWorld, settle),",
			"the held carabiner is tugged where the hand holds it");
		AssertEx.Contains("held -= upLine.normalized * tug;", held, "down the line, away from the balloon");
	}

	[RegressionTest]
	private static void TheSnatchWhipsThroughTheBody()
	{
		const float taut = 0.62f;
		const float liftOff = 0.7f;
		const float tow = 5f;
		AssertEx.True(FultonBodyKeys.Shock.SpineFlex <= 0f, "the jolt straightens the back (the chest yanked up and open) before the clench");
		// The hands and shoulders take the jolt first; the spine follows a beat later.
		FultonBodyKey early = FultonBodyKeys.Staged(taut + FultonBodyKeys.SpineLagSeconds * 0.5f, taut, liftOff, tow, out _);
		AssertEx.True(early.FingerCurl < FultonBodyKeys.Brace.FingerCurl, "the grip has moved");
		AssertEx.Near(FultonBodyKeys.Brace.SpineFlex, early.SpineFlex, 1e-4f, "the spine has not yet");
		float lowest = float.MaxValue;
		float lowestAt = 0f;
		for (float t = taut; t < taut + 0.4f; t += 0.002f)
		{
			FultonBodyKey k = FultonBodyKeys.Staged(t, taut, liftOff, tow, out _);
			if (k.SpineFlex < lowest)
			{
				lowest = k.SpineFlex;
				lowestAt = t;
			}
		}

		AssertEx.True(lowest <= 0.01f, $"straight for the beat ({lowest:0.0} degrees)");
		AssertEx.Near(taut + FultonBodyKeys.SpineLagSeconds + FultonBodyKeys.ShockSeconds, lowestAt, 0.005f, "at the end of the shock, a beat after the taut");
		FultonBodyKey clench = FultonBodyKeys.Staged(taut + FultonBodyKeys.SpineLagSeconds + FultonBodyKeys.ShockSeconds + FultonBodyKeys.SnatchInSeconds, taut, liftOff, tow, out _);
		AssertEx.True(clench.SpineFlex > FultonBodyKeys.Snatch.SpineFlex, $"then curled past the snatch pose ({clench.SpineFlex:0.0})");
		AssertEx.Near(FultonBodyKeys.Brace.SpineFlex, FultonBodyKeys.Staged(taut - 0.01f, taut, liftOff, tow, out _).SpineFlex, 1e-6f, "before the taut, the brace");
	}

	private static void AssertKey(FultonBodyKey expected, FultonBodyKey actual, string what)
	{
		AssertEx.Near(expected.SpineFlex, actual.SpineFlex, 1e-5f, what);
		AssertEx.Near(expected.ClavicleRaise, actual.ClavicleRaise, 1e-5f, what);
		AssertEx.Near(expected.ClavicleForward, actual.ClavicleForward, 1e-5f, what);
		AssertEx.Near(expected.FingerCurl, actual.FingerCurl, 1e-5f, what);
		AssertEx.Near(expected.ThumbWrap, actual.ThumbWrap, 1e-5f, what);
		AssertEx.Near(expected.ElbowOut, actual.ElbowOut, 1e-5f, what);
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);
}
