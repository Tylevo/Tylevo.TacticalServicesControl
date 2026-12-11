using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// The hoist harness's fit over what the player wears (HoistBandFit), on made-up bodies: the waist
/// belt goes round the waist and closes in over a slim one, the chest harness (the Fulton one, with
/// its rules) closes in over a shirt and widens over a plate carrier, each leg loop scales round its
/// thigh from the pants it was made round, and nothing is changed when too little is measured.
/// </summary>
internal static class HoistHarnessFitTests
{
	[RegressionTest]
	private static void TheWaistBeltGoesRoundTheWaistJustOutsideIt()
	{
		HoistBelt belt = HoistBandFit.Waist;
		foreach ((float halfWidth, float front, float back) in new[] { (0.181f, 0.133f, 0.14f), (0.15f, 0.11f, 0.12f), (0.2f, 0.19f, 0.16f) })
		{
			List<Vector3> waist = Ring(belt.CentreZ, halfWidth, front, back, belt.Low + 0.01f, belt.High - 0.01f);
			HoistBeltFit fit = HoistBandFit.MeasureBelt(waist, belt);
			string at = $"waist {halfWidth:0.000} wide, {front:0.000} in front, {back:0.000} behind";
			AssertEx.True(fit.Measured == waist.Count, $"{at}: every point in the band is measured ({fit})");
			AssertEx.True(fit.Side >= HoistBandFit.MinScale && fit.Side <= HoistBandFit.MaxWidthScale, $"{at}: side {fit}");
			foreach (Vector3 p in waist)
			{
				float clearance = Clearance(belt, fit, p);
				AssertEx.True(clearance > HoistBandFit.Margin * 0.5f, $"{at}: the belt goes round {p} ({clearance * 1000f:0} mm outside it)");
			}

			// Not much looser than it needs to be: the widest point is within the margin and a little of the belt.
			float widest = waist.Max(p => MathF.Abs(p.X));
			AssertEx.True(belt.HalfWidth * fit.Side < widest + HoistBandFit.Margin + 0.01f, $"{at}: the belt is snug at the sides ({fit})");
		}
	}

	[RegressionTest]
	private static void TheWaistBeltClosesInOverASlimWaistAndStopsAtItsLimits()
	{
		HoistBelt belt = HoistBandFit.Waist;
		HoistBeltFit slim = HoistBandFit.MeasureBelt(Ring(belt.CentreZ, 0.15f, 0.1f, 0.1f, 0.07f, 0.13f), belt);
		AssertEx.True(slim.Side < 1f && slim.Front < 1f && slim.Back < 1f, $"a slim waist closes the belt in ({slim})");
		HoistBeltFit tiny = HoistBandFit.MeasureBelt(Ring(belt.CentreZ, 0.05f, 0.04f, 0.04f, 0.07f, 0.13f), belt);
		AssertEx.Near(HoistBandFit.MinScale, tiny.Side, 1e-5f, "a belt closes in no further than its limit");
		AssertEx.Near(HoistBandFit.MinScale, tiny.Front, 1e-5f, "a belt closes in no further than its limit");
		HoistBeltFit huge = HoistBandFit.MeasureBelt(Ring(belt.CentreZ, 0.5f, 0.5f, 0.5f, 0.07f, 0.13f), belt);
		AssertEx.Near(HoistBandFit.MaxWidthScale, huge.Side, 1e-5f, "bulkier than this is not followed");
		AssertEx.Near(HoistBandFit.MaxDepthScale, huge.Front, 1e-5f, "bulkier than this is not followed");

		// Too little measured, or only points above and below the belt: the belt stays as made.
		AssertEx.Equal(0, HoistBandFit.MeasureBelt(Ring(belt.CentreZ, 0.15f, 0.1f, 0.1f, 0.07f, 0.13f).Take(HoistBandFit.MinPoints - 1).ToList(), belt).Measured);
		List<Vector3> outside = Ring(belt.CentreZ, 0.3f, 0.3f, 0.3f, belt.High + 0.02f, belt.High + 0.2f);
		outside.AddRange(Ring(belt.CentreZ, 0.3f, 0.3f, 0.3f, belt.Low - 0.2f, belt.Low - 0.02f));
		HoistBeltFit none = HoistBandFit.MeasureBelt(outside, belt);
		AssertEx.True(none.Measured == 0 && none.Side == 1f && none.Front == 1f && none.Back == 1f, $"nothing in the band changes nothing ({none})");
		AssertEx.True(HoistBeltFit.None.Apply(new Vector3(0.1f, 0.1f, 0.2f), belt) == new Vector3(0.1f, 0.1f, 0.2f), "no fit moves no point");
	}

	[RegressionTest]
	private static void TheChestHarnessClosesInOverAShirtAndWidensOverAPlateCarrier()
	{
		HoistBelt chest = HoistBandFit.Chest;
		AssertEx.Near(FultonHarnessFit.BeltHalfWidth, chest.HalfWidth, 1e-6f, "the Fulton belt");
		FultonHarnessFit shirt = HoistBandFit.MeasureChest(Ring(chest.CentreZ, 0.16f, 0.1f, 0.12f, -0.04f, 0.12f));
		AssertEx.True(shirt.Side < 1f && shirt.Front < 1f && shirt.Back < 1f && !shirt.IsIdentity, $"over a shirt the harness closes in ({shirt})");
		FultonHarnessFit carrier = HoistBandFit.MeasureChest(Ring(chest.CentreZ, 0.24f, 0.25f, 0.2f, -0.04f, 0.12f));
		AssertEx.True(carrier.Side > 1f && carrier.Front > 1f, $"over a plate carrier it widens ({carrier})");
		AssertEx.True(HoistBandFit.MeasureChest(new List<Vector3>()).IsIdentity, "nothing measured: the harness as made");

		// The Fulton rules then reshape it: the shoulders keep their place, the belt goes where the fit says.
		Vector3 belt = new(0.2f, 0.02f, chest.CentreZ);
		AssertEx.Near(0.2f * shirt.Side, shirt.Apply(belt).X, 1e-5f, "the belt's side comes in");
		Vector3 shoulder = new(0.12f, FultonHarnessFit.ShoulderTo + 0.02f, 0.05f);
		AssertEx.True(Vector3.Distance(shoulder, shirt.Apply(shoulder)) < 1e-5f, "the straps over the shoulders stay where they lie");
	}

	[RegressionTest]
	private static void EachLegLoopScalesRoundItsThighFromThePantsItWasMadeRound()
	{
		foreach (bool left in new[] { true, false })
		{
			HoistBandFit.LoopFrame(left, out Vector3 centre, out Vector3 axis);
			string side = left ? "left" : "right";
			AssertEx.True(left ? centre.X < -0.05f : centre.X > 0.05f, $"the {side} loop is round the {side} thigh ({centre})");
			AssertEx.Near(1f, axis.Length(), 1e-5f, "a unit line");
			AssertEx.True(axis.Y < -0.9f, $"the {side} thigh goes down from the hip ({axis})");

			foreach ((float radius, float expected) in new[]
			         {
				         (HoistBandFit.LoopReferenceRadius, 1f), (0.15f, 0.15f / HoistBandFit.LoopReferenceRadius),
				         (0.3f, HoistBandFit.MaxLoopScale), (0.03f, HoistBandFit.MinScale),
			         })
			{
				float scale = HoistBandFit.MeasureLoop(Thigh(centre, axis, radius, 0.08f), centre, axis);
				AssertEx.Near(expected, scale, 0.01f, $"{side} thigh {radius:0.000} m round: loop x{scale:0.00}");
			}

			// Points beyond the loop's band along the thigh, and too few points, change nothing.
			List<Vector3> far = Thigh(centre + axis * 0.2f, axis, 0.2f, 0.04f);
			AssertEx.Near(1f, HoistBandFit.MeasureLoop(far, centre, axis), 1e-6f, "the knee is not measured");
			AssertEx.Near(1f, HoistBandFit.MeasureLoop(Thigh(centre, axis, 0.2f, 0.04f).Take(HoistBandFit.MinPoints - 1).ToList(), centre, axis), 1e-6f,
				"too few points");

			// A loop point moves out from the thigh's line, not along it.
			Vector3 across = Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitZ));
			Vector3 p = centre + axis * 0.01f + across * 0.124f;
			Vector3 q = HoistBandFit.ApplyLoop(p, centre, axis, 1.2f);
			AssertEx.Near(0.01f, Vector3.Dot(q - centre, axis), 1e-5f, "the same place along the thigh");
			AssertEx.Near(0.124f * 1.2f, Vector3.Distance(q, centre + axis * 0.01f), 1e-5f, "further round it");
		}

		HoistBandFit.LoopFrame(true, out Vector3 l, out Vector3 la);
		HoistBandFit.LoopFrame(false, out Vector3 r, out Vector3 ra);
		AssertEx.True(MathF.Abs(l.X + r.X) < 0.002f && MathF.Abs(l.Y - r.Y) < 0.002f && MathF.Abs(l.Z - r.Z) < 0.002f, "the loops mirror each other");
		AssertEx.True(MathF.Abs(la.X + ra.X) < 0.002f && MathF.Abs(la.Y - ra.Y) < 0.002f, "so do the thighs");
	}

	/// <summary>Points round a waist or chest (+X right, +Z forward): a squared ellipse, deeper in front or behind, over a band of heights.</summary>
	private static List<Vector3> Ring(float centreZ, float halfWidth, float front, float back, float low, float high)
	{
		var points = new List<Vector3>();
		for (int h = 0; h <= 4; h++)
		{
			float y = low + (high - low) * h / 4f;
			for (int k = 0; k < 48; k++)
			{
				float a = 2f * MathF.PI * k / 48f;
				float s = MathF.Sin(a);
				float c = MathF.Cos(a);
				points.Add(new Vector3(halfWidth * MathF.Sign(s) * MathF.Pow(MathF.Abs(s), 0.9f), y,
					centreZ + (c >= 0f ? front : back) * MathF.Sign(c) * MathF.Pow(MathF.Abs(c), 0.9f)));
			}
		}

		return points;
	}

	/// <summary>Points on a round thigh of <paramref name="radius"/> about <paramref name="axis"/>, <paramref name="half"/> either side of <paramref name="centre"/>.</summary>
	private static List<Vector3> Thigh(Vector3 centre, Vector3 axis, float radius, float half)
	{
		Vector3 u = Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitZ));
		Vector3 v = Vector3.Cross(axis, u);
		var points = new List<Vector3>();
		for (int h = 0; h <= 6; h++)
		{
			float along = -half + 2f * half * h / 6f;
			for (int k = 0; k < 24; k++)
			{
				float a = 2f * MathF.PI * k / 24f;
				points.Add(centre + axis * along + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius);
			}
		}

		return points;
	}

	/// <summary>How far outside <paramref name="p"/> the fitted belt runs, where it passes it (negative: through it).</summary>
	private static float Clearance(HoistBelt belt, HoistBeltFit fit, Vector3 p)
	{
		float halfWidth = belt.HalfWidth * fit.Side;
		float across = MathF.Abs(p.X) / halfWidth;
		if (across >= 1f)
		{
			return halfWidth - MathF.Abs(p.X);
		}

		float reach = belt.HalfDepth * (p.Z >= belt.CentreZ ? fit.Front : fit.Back) * belt.Depth(across);
		float depth = reach - MathF.Abs(p.Z - belt.CentreZ);
		// Beside the body the side decides; in front and behind, the depth.
		return across > 0.75f ? Math.Max(depth, halfWidth - MathF.Abs(p.X)) : depth;
	}
}
