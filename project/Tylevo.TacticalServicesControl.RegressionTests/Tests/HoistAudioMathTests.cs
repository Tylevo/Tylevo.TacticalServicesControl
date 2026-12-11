using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The hoist sounds made at runtime (HoistAudioMath): the winch motor loop has no click at its
/// seam, every sound is deterministic, finite and at its set peak, and the stop knock dies away.
/// </summary>
internal static class HoistAudioMathTests
{
	[RegressionTest]
	private static void MotorLoopIsOneSecondAtItsPeakWithoutASeam()
	{
		float[] loop = HoistAudioMath.MotorLoopSamples();
		AssertEx.Equal(HoistAudioMath.SampleRate, loop.Length, "one second at 48 kHz");
		CheckFinite(loop, "motor");
		AssertEx.Near(HoistAudioMath.MotorPeak, PeakOf(loop), 1e-4f);
		AssertEx.SequenceEqual(loop, HoistAudioMath.MotorLoopSamples(), "the same every pickup");

		// The jump from the last sample back to the first is no bigger than an ordinary step.
		var steps = new float[loop.Length - 1];
		for (int i = 1; i < loop.Length; i++)
		{
			steps[i - 1] = Math.Abs(loop[i] - loop[i - 1]);
		}

		Array.Sort(steps);
		float typical = steps[(int)(steps.Length * 0.99f)];
		float seam = Math.Abs(loop[0] - loop[^1]);
		AssertEx.True(seam <= typical, $"the loop's seam ({seam:0.0000}) must not click (99 % of steps are under {typical:0.0000})");
	}

	[RegressionTest]
	private static void ClickAndStopAreShortDeterministicAndDieAway()
	{
		float[] click = HoistAudioMath.ClickSamples();
		AssertEx.Equal((int)(HoistAudioMath.ClickSeconds * HoistAudioMath.SampleRate), click.Length);
		CheckFinite(click, "click");
		AssertEx.Near(HoistAudioMath.ClickPeak, PeakOf(click), 1e-4f);
		AssertEx.SequenceEqual(click, HoistAudioMath.ClickSamples());
		AssertEx.True(Rms(click, 0.9f, 1f) < 0.05f * Rms(click, 0f, 0.1f), "the click dies away");

		float[] stop = HoistAudioMath.StopSamples();
		AssertEx.Equal((int)(HoistAudioMath.StopSeconds * HoistAudioMath.SampleRate), stop.Length);
		CheckFinite(stop, "stop");
		AssertEx.Near(HoistAudioMath.StopPeak, PeakOf(stop), 1e-4f);
		AssertEx.SequenceEqual(stop, HoistAudioMath.StopSamples());
		AssertEx.True(Rms(stop, 0.9f, 1f) < 0.05f * Rms(stop, 0f, 0.1f), "the knock dies away");
	}

	private static void CheckFinite(float[] samples, string name)
	{
		for (int i = 0; i < samples.Length; i++)
		{
			AssertEx.True(float.IsFinite(samples[i]), $"{name} sample {i} is not a number");
		}
	}

	private static float PeakOf(float[] samples)
	{
		float peak = 0f;
		foreach (float sample in samples)
		{
			peak = Math.Max(peak, Math.Abs(sample));
		}

		return peak;
	}

	private static float Rms(float[] samples, float from, float to)
	{
		int start = (int)(samples.Length * from);
		int end = Math.Min(samples.Length, (int)(samples.Length * to));
		double sum = 0;
		for (int i = start; i < end; i++)
		{
			sum += samples[i] * samples[i];
		}

		return (float)Math.Sqrt(sum / Math.Max(1, end - start));
	}
}
