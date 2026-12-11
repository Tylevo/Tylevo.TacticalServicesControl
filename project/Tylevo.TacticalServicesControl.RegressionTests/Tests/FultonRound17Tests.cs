using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// Round 17, your idea after round 15: the aircraft camera comes close up on you. Far out you were a speck in its wide lens,
/// and the picture was mostly the world, which a camera that far away cannot draw as your own view draws it (shadows, grass
/// and the finest detail are only drawn near a camera). It now frames you as a long lens on the aircraft would and draws the
/// picture from near you along that lens's line to you, short of anything in the way; as you are reeled up to the bay it is the
/// lens itself again.
/// </summary>
internal static class FultonRound17Tests
{
	private const float Deg = MathF.PI / 180f;

	[RegressionTest]
	private static void TheFeedComesCloseUpOnYou()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
		FultonAircraftCameraMounts mounts = FultonAircraftCameraTests.NeptuneMounts;
		var state = new FultonAircraftCameraState();
		var wide = new FultonAircraftCameraState();
		const float dt = 1f / 60f;
		float worstSize = 0f;
		float worstStep = 0f;
		float stepAt = 0f;
		bool lensItself = false;
		Vector3 lastPosition = default;
		float lastFov = float.NaN;
		for (float tau = -30f; tau <= tuning.TowSeconds + FultonWinch.Seconds; tau += dt)
		{
			FultonAircraftCameraTests.Frame(plan, FultonAirframe.Neptune, tau, out Vector3 lockPoint, out Quaternion rotation, out Vector3 target);
			Vector3 lens = FultonAircraftCameraPolicy.LensFor(state, lockPoint, rotation, target, mounts);
			FultonAircraftCameraView view = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, float.PositiveInfinity);
			FultonAircraftCameraView old = FultonAircraftCameraPolicy.Step(ref wide, lockPoint, rotation, target, mounts, dt);
			float distance = Vector3.Distance(lens, target);
			AssertEx.Near(distance, view.Distance, 1e-3f, "the range is still the lens's");
			AssertEx.Equal(old.Mount, view.Mount, "the same lens as before");

			// Drawn from on the lens's line to you, no further than the close-up's distance from you.
			float from = Vector3.Distance(view.Position, target);
			AssertEx.True(from <= FultonAircraftCameraPolicy.CloseDistance + 1e-3f && from <= distance + 1e-3f, $"{tau:0.00}: drawn from {from:0.0} m");
			Vector3 onLine = target + Vector3.Normalize(lens - target) * from;
			AssertEx.True(Vector3.Distance(onLine, view.Position) < 1e-2f, $"{tau:0.00}: on the lens's line to you");
			lensItself |= distance < FultonAircraftCameraPolicy.CloseDistance && Vector3.Distance(view.Position, lens) < 1e-3f;

			// You the same size (the close-up's half height at you) and, far out, in the middle.
			float half = from * MathF.Tan(view.FieldOfView * 0.5f * Deg);
			if (from > 3f && view.FieldOfView < FultonAircraftCameraPolicy.MaxFieldOfView - 0.01f)
			{
				worstSize = MathF.Max(worstSize, MathF.Abs(half - FultonAircraftCameraPolicy.CloseHalfHeight));
			}

			if (distance > 2f * FultonAircraftCameraPolicy.CloseDistance)
			{
				Vector3 toYou = Vector3.Normalize(target - view.Position);
				AssertEx.True(Vector3.Dot(toYou, view.Look) > MathF.Cos(0.2f * Deg), $"{tau:0.00}: you in the middle far out");
			}

			// No jump in the picture between frames, but at a cut to the other lens.
			if (!view.Cut && float.IsFinite(lastFov))
			{
				float step = Vector3.Distance(view.Position, lastPosition);
				if (step > worstStep)
				{
					worstStep = step;
					stepAt = tau;
				}

				AssertEx.True(MathF.Abs(view.FieldOfView - lastFov) < 3f, $"{tau:0.00}: the zoom changes smoothly ({lastFov:0.0} to {view.FieldOfView:0.0})");
			}

			lastPosition = view.Position;
			lastFov = view.FieldOfView;
		}

		AssertEx.True(worstSize < 0.01f, $"you are framed the same size throughout ({worstSize:0.000} m off)");
		AssertEx.True(lensItself, "reeled up to the bay, the lens itself draws the picture again");
		// The picture travels with the aircraft and you: the worst frame-to-frame move is the aircraft's own speed, about 1 m a frame.
		AssertEx.True(worstStep < 2.5f, $"no jump between frames ({worstStep:0.00} m at {stepAt:0.00} s)");
		AssertEx.True(FultonAircraftCameraPolicy.CloseFieldOfView(FultonAircraftCameraPolicy.CloseDistance) < 15f, "far out, a long lens");
	}

	[RegressionTest]
	private static void TheCloseUpStaysShortOfWhatIsInTheWay()
	{
		FultonAircraftCameraMounts mounts = FultonAircraftCameraTests.NeptuneMounts;
		var state = new FultonAircraftCameraState();
		Vector3 lockPoint = new(0f, 96f, -600f);
		Quaternion rotation = Quaternion.Identity;
		Vector3 target = new(0f, 1.35f, 0f);
		const float dt = 1f / 60f;
		FultonAircraftCameraView clear = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, float.PositiveInfinity);
		AssertEx.Near(FultonAircraftCameraPolicy.CloseDistance, Vector3.Distance(clear.Position, target), 1e-3f, "clear: the full close-up distance");

		// A tree 10 m from you toward the lens: in at once, short of it.
		FultonAircraftCameraView blocked = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, 10f);
		AssertEx.Near(10f - FultonAircraftCameraPolicy.CloseMargin, Vector3.Distance(blocked.Position, target), 1e-3f, "in front of it, at once");
		AssertEx.Near(FultonAircraftCameraPolicy.CloseHalfHeight, (10f - FultonAircraftCameraPolicy.CloseMargin) * MathF.Tan(blocked.FieldOfView * 0.5f * Deg), 1e-3f,
			"and you the same size");
		AssertEx.Near(FultonAircraftCameraPolicy.CloseNearest, Vector3.Distance(FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, 0.5f).Position, target),
			1e-3f, "never nearer you than its nearest");

		// Clear again: back out, eased, not at once.
		FultonAircraftCameraView out1 = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, float.PositiveInfinity);
		float back = Vector3.Distance(out1.Position, target);
		AssertEx.True(back > FultonAircraftCameraPolicy.CloseNearest && back < FultonAircraftCameraPolicy.CloseNearest + 2f, $"back out eased ({back:0.00} m)");
		for (int i = 0; i < 300; i++)
		{
			out1 = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, float.PositiveInfinity);
		}

		AssertEx.Near(FultonAircraftCameraPolicy.CloseDistance, Vector3.Distance(out1.Position, target), 0.01f, "all the way out in the end");
		AssertEx.True(float.IsFinite(FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, float.NaN).FieldOfView), "a broken clearance changes nothing");

		// The wide lens is round 12's, unchanged, with the setting off.
		var a = new FultonAircraftCameraState();
		var b = new FultonAircraftCameraState();
		FultonAircraftCameraView wide = FultonAircraftCameraPolicy.Step(ref a, lockPoint, rotation, target, mounts, dt);
		FultonAircraftCameraView off = FultonAircraftCameraPolicy.Step(ref b, lockPoint, rotation, target, mounts, dt, false, 3f);
		AssertEx.True(Vector3.Distance(wide.Position, off.Position) < 1e-5f && MathF.Abs(wide.FieldOfView - off.FieldOfView) < 1e-5f, "off: the wide lens as before");
		AssertEx.True(wide.FieldOfView >= FultonAircraftCameraPolicy.MinFieldOfView, "wide as it was");

		// The line is still about a pixel and a half wide through the long lens.
		foreach (float fov in new[] { 5f, 11f, 30f })
		{
			float perMetre = FultonAircraftCameraPolicy.LineWidthPerMetre(fov, 426);
			float onScreen = perMetre * 25f / (2f * 25f * MathF.Tan(fov * 0.5f * Deg)) * 426;
			AssertEx.Near(FultonAircraftCameraPolicy.LinePixels, onScreen, 1e-3f, $"{fov} degrees");
		}

		string camera = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraftCamera.cs");
		string before = FultonWindAndWinchTests.Between(camera, "internal void BeforeRender()", "internal void AfterRender()");
		AssertEx.Contains("bool closeUp = FultonSettings.AircraftCameraCloseUp?.Value ?? true;", before, "on unless the setting is off");
		FultonWindAndWinchTests.AssertBefore(before, "float clearance = closeUp ? Clearance(", "FultonAircraftCameraPolicy.Step(ref _state,", "what is in the way, before the step");
		AssertEx.Contains("_camera.transform.SetPositionAndRotation(eye,", before, "drawn from where the step says");
		string test = FultonWindAndWinchTests.Between(camera, "private static float Clearance(Vector3 target, Vector3 lens)", "internal void AfterRender()");
		AssertEx.Contains("FultonSiteValidator.ObstacleMask", test, "the follow camera's own obstacle test");
		string settings = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("AircraftCameraCloseUp = config.Bind(DeveloperSection, \"Aircraft camera close-up\", true,", settings);
	}
}
