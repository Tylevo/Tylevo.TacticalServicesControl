using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The helicopter rotor wash maths (RotorWashMath): full strength low down, none high up, a smooth
/// fall between; a dust ring under the rotor disc; steady particle budgets at any frame rate; the
/// ground kind from the game's material names; a soft puff sprite with a clear edge.
/// </summary>
internal static class RotorWashMathTests
{
	[RegressionTest]
	private static void IntensityIsFullLowNoneHighAndFallsSmoothly()
	{
		AssertEx.Equal(1f, RotorWashMath.Intensity(0f), "on the ground");
		AssertEx.Equal(1f, RotorWashMath.Intensity(RotorWashMath.FullHeight), "at the full height");
		AssertEx.Equal(0f, RotorWashMath.Intensity(RotorWashMath.ReachHeight), "at the reach height");
		AssertEx.Equal(0f, RotorWashMath.Intensity(200f), "high up");
		AssertEx.Equal(0f, RotorWashMath.Intensity(float.NaN), "no height");
		AssertEx.Equal(0f, RotorWashMath.Intensity(float.PositiveInfinity), "no ground found");
		AssertEx.Equal(0f, RotorWashMath.Intensity(20f, 30f, 10f), "a reach below the full height gives none above it");

		float previous = 1f;
		for (float h = RotorWashMath.FullHeight; h <= RotorWashMath.ReachHeight; h += 0.5f)
		{
			float value = RotorWashMath.Intensity(h);
			AssertEx.True(value <= previous + 1e-6f, $"the wash must not grow with height ({h} m)");
			AssertEx.True(value >= 0f && value <= 1f, $"0 to 1 at {h} m");
			AssertEx.True(previous - value < 0.05f, $"no jump at {h} m");
			previous = value;
		}

		float middle = RotorWashMath.Intensity((RotorWashMath.FullHeight + RotorWashMath.ReachHeight) / 2f);
		AssertEx.Near(0.5f, middle, 1e-4f, "half way, half strength");
	}

	[RegressionTest]
	private static void DustRingSitsUnderTheDiscAndWidensWithHeight()
	{
		float lastOuter = 0f;
		for (float h = 0f; h <= 60f; h += 2f)
		{
			float inner = RotorWashMath.RingInner(h);
			float outer = RotorWashMath.RingOuter(h);
			AssertEx.True(inner >= 2.5f, $"no dust from the slow air right under the hub ({h} m)");
			AssertEx.True(outer >= inner + 1f, $"the ring has width ({h} m)");
			AssertEx.True(outer <= 18f, $"the ring stays near the helicopter ({h} m)");
			AssertEx.True(outer >= lastOuter, $"a higher rotor spreads the ring wider ({h} m)");
			lastOuter = outer;
		}

		AssertEx.True(RotorWashMath.RingOuter(0f) >= RotorWashMath.RotorRadius * 0.9f,
			"low down the ring reaches the rotor tips");
		AssertEx.True(RotorWashMath.RingInner(float.NaN) > 0f && RotorWashMath.RingOuter(float.NaN) > 0f, "no height: a safe ring");
		AssertEx.True(RotorWashMath.OutwardSpeed(1f) > RotorWashMath.OutwardSpeed(0.2f), "stronger wash, faster dust");
		AssertEx.Near(14f, RotorWashMath.OutwardSpeed(5f), 1e-4f, "the speed is capped");
	}

	[RegressionTest]
	private static void BudgetKeepsTheRateAtAnyFrameRate()
	{
		foreach (float fps in new[] { 20f, 60f, 144f, 300f })
		{
			float carry = 0f;
			int total = 0;
			int frames = (int)(fps * 2f);
			for (int i = 0; i < frames; i++)
			{
				total += RotorWashMath.Budget(70f, 1f / fps, ref carry);
			}

			AssertEx.True(Math.Abs(total - 140) <= 1, $"70 a second for 2 s at {fps} fps gave {total}");
		}

		float hitch = 0f;
		AssertEx.True(RotorWashMath.Budget(70f, 2f, ref hitch) <= 7, "a long frame does not dump a cloud");

		float stopped = 0.9f;
		AssertEx.Equal(0, RotorWashMath.Budget(0f, 0.016f, ref stopped));
		AssertEx.Equal(0f, stopped, "a stop clears the left-over part");
		float bad = 0.5f;
		AssertEx.Equal(0, RotorWashMath.Budget(float.NaN, 0.016f, ref bad));
		AssertEx.Equal(0, RotorWashMath.Budget(50f, -1f, ref bad));
	}

	[RegressionTest]
	private static void SurfaceComesFromTheGameMaterialName()
	{
		AssertEx.Equal(RotorWashSurface.Water, RotorWashMath.SurfaceFromMaterial("Water"));
		AssertEx.Equal(RotorWashSurface.Water, RotorWashMath.SurfaceFromMaterial("WaterPuddle"));
		AssertEx.Equal(RotorWashSurface.Grass, RotorWashMath.SurfaceFromMaterial("GrassHigh"));
		AssertEx.Equal(RotorWashSurface.Grass, RotorWashMath.SurfaceFromMaterial("GrassLow"));
		AssertEx.Equal(RotorWashSurface.Snow, RotorWashMath.SurfaceFromMaterial("Snow"));
		AssertEx.Equal(RotorWashSurface.Hard, RotorWashMath.SurfaceFromMaterial("Concrete"));
		AssertEx.Equal(RotorWashSurface.Hard, RotorWashMath.SurfaceFromMaterial("Asphalt"));
		AssertEx.Equal(RotorWashSurface.Hard, RotorWashMath.SurfaceFromMaterial("MetalThin"));
		AssertEx.Equal(RotorWashSurface.Dust, RotorWashMath.SurfaceFromMaterial("Soil"));
		AssertEx.Equal(RotorWashSurface.Dust, RotorWashMath.SurfaceFromMaterial("Sand"));
		AssertEx.Equal(RotorWashSurface.Dust, RotorWashMath.SurfaceFromMaterial("Gravel"));
		AssertEx.Equal(RotorWashSurface.Dust, RotorWashMath.SurfaceFromMaterial("GenericSoft"));
		AssertEx.Equal(RotorWashSurface.Dust, RotorWashMath.SurfaceFromMaterial(null), "terrain without a material");
		AssertEx.Equal(RotorWashSurface.Dust, RotorWashMath.SurfaceFromMaterial("SomethingNew"), "unknown: dust");

		foreach (RotorWashSurface surface in Enum.GetValues<RotorWashSurface>())
		{
			(float r, float g, float b, float a) = RotorWashMath.DustColour(surface);
			AssertEx.True(r is >= 0f and <= 1f && g is >= 0f and <= 1f && b is >= 0f and <= 1f, $"{surface} dust colour");
			AssertEx.True(a is > 0f and <= 0.6f, $"{surface} dust is see-through");
			(float min, float max) = RotorWashMath.GritSize(surface);
			AssertEx.True(min > 0f && max > min, $"{surface} grit size");
			AssertEx.True(RotorWashMath.SurfaceStrength(surface) > 0f, $"{surface} gives some wash");
		}

		AssertEx.True(RotorWashMath.SurfaceStrength(RotorWashSurface.Hard) < RotorWashMath.SurfaceStrength(RotorWashSurface.Dust),
			"concrete gives less dust than loose ground");
	}

	[RegressionTest]
	private static void LightFactorIsDarkAtNightAndFullByDay()
	{
		AssertEx.Near(RotorWashMath.MinLight, RotorWashMath.LightFactor(0f), 1e-5f, "night");
		AssertEx.Near(1f, RotorWashMath.LightFactor(RotorWashMath.DaylightAmbientLuminance), 1e-5f, "day");
		AssertEx.Near(1f, RotorWashMath.LightFactor(5f), 1e-5f, "bright day is capped");
		AssertEx.Near(1f, RotorWashMath.LightFactor(float.NaN), 1e-5f, "no light value: day colour");
		AssertEx.True(RotorWashMath.LightFactor(0.1f) < RotorWashMath.LightFactor(0.3f), "more light, brighter dust");
	}

	[RegressionTest]
	private static void PuffHasAClearEdgeAndADenseMiddle()
	{
		const int size = 64;
		float[] alpha = RotorWashMath.PuffAlpha(size);
		AssertEx.Equal(size * size, alpha.Length);
		AssertEx.SequenceEqual(alpha, RotorWashMath.PuffAlpha(size), "the same every time");
		foreach (float a in alpha)
		{
			AssertEx.True(a >= 0f && a <= 1f && !float.IsNaN(a), "alpha 0 to 1");
		}

		AssertEx.Equal(0f, alpha[0], "corner");
		AssertEx.Equal(0f, alpha[size - 1], "corner");
		AssertEx.Equal(0f, alpha[(size - 1) * size], "corner");
		for (int i = 0; i < size; i++)
		{
			AssertEx.True(alpha[i] < 0.02f, "the top edge is clear");
			AssertEx.True(alpha[i * size] < 0.02f, "the left edge is clear");
		}

		float centre = alpha[(size / 2) * size + size / 2];
		AssertEx.True(centre > 0.5f, $"the middle is dense ({centre:0.00})");
	}
}
