using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The v2 harness's lay-on (HoistHarnessConformV2): after the Fulton fit, the chest straps are moved in or out until their
/// inside lies just off the outermost measured layer (the body, or the gear over it), keeping their thickness.
/// </summary>
internal static class HoistHarnessConformV2Tests
{
	[RegressionTest]
	private static void TheStrapsAreLaidOntoTheBodyAndKeepTheirThickness()
	{
		// A body 0.15 m round the axis, a band of strap 0.22 m (inside) to 0.226 m (outside) round it.
		List<Vector3> body = Ring(0.15f, -0.1f, 0.15f);
		List<Vector3> strap = Ring(0.22f, -0.05f, 0.1f);
		strap.AddRange(Ring(0.226f, -0.05f, 0.1f));
		HoistHarnessConformV2 conform = HoistHarnessConformV2.Build(body, strap);
		AssertEx.False(conform.IsIdentity, "it is measured");
		Vector3 inside = conform.Apply(new Vector3(0f, 0.02f, -0.22f));
		Vector3 outside = conform.Apply(new Vector3(0f, 0.02f, -0.226f));
		AssertEx.Near(0.15f + HoistHarnessConformV2.Margin, inside.Length() - 0.0f, 0.004f, "the inside lies just off the body (behind)");
		AssertEx.Near(0.006f, outside.Length() - inside.Length(), 0.001f, "the strap keeps its thickness");
		Vector3 front = conform.Apply(new Vector3(0.22f, 0.0f, 0f));
		AssertEx.Near(0.15f + HoistHarnessConformV2.Margin, new Vector2(front.X, front.Z).Length(), 0.004f, "and at the side");
	}

	[RegressionTest]
	private static void GearKeepsTheStrapsOutside()
	{
		// The body 0.15 m round, a plate carrier 0.25 m round over it: the straps go over the carrier, not into it.
		List<Vector3> worn = Ring(0.15f, -0.1f, 0.15f);
		worn.AddRange(Ring(0.25f, -0.1f, 0.15f));
		List<Vector3> strap = Ring(0.22f, -0.05f, 0.1f);
		HoistHarnessConformV2 conform = HoistHarnessConformV2.Build(worn, strap);
		Vector3 moved = conform.Apply(new Vector3(0f, 0.02f, 0.22f));
		AssertEx.True(moved.Length() > 0.25f, $"over the carrier ({moved.Length():0.000} m)");
		AssertEx.True(moved.Length() - 0.22f <= HoistHarnessConformV2.MaxMove + 1e-4f, "never further than its limit");
	}

	[RegressionTest]
	private static void TooLittleMeasuredLeavesTheHarnessAsFitted()
	{
		HoistHarnessConformV2 conform = HoistHarnessConformV2.Build(new List<Vector3>(), Ring(0.22f, 0f, 0.1f));
		AssertEx.True(conform.IsIdentity, "nothing measured: no move");
		AssertEx.Equal(Vector3.Zero, conform.Move(new Vector3(0.1f, 0.05f, 0.2f)));
		AssertEx.Equal(Vector3.Zero, HoistHarnessConformV2.None.Move(new Vector3(float.NaN, 0f, 0f)));
	}

	/// <summary>Points round the vertical axis at <paramref name="radius"/>, from <paramref name="low"/> to <paramref name="high"/> (chest frame).</summary>
	private static List<Vector3> Ring(float radius, float low, float high)
	{
		var points = new List<Vector3>();
		for (float y = low; y <= high + 1e-4f; y += 0.01f)
		{
			for (int k = 0; k < 72; k++)
			{
				float a = 2f * MathF.PI * k / 72f;
				points.Add(new Vector3(MathF.Sin(a) * radius, y, MathF.Cos(a) * radius));
			}
		}

		return points;
	}
}
