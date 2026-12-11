using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;

/// <summary>
/// Round 19, your idea after round 18: wait to zoom in until the aircraft is well into the map, zoom in gradually, and see
/// the aircraft's underbelly as it comes in. Far out the feed is the wide lens again (the belly, the nacelles and the nose
/// across the top of the picture); from 500 m it zooms in on you as the aircraft comes in, at an even pace eased at its ends,
/// all the way in (round 17's close-up) by 150 m, and back out the same way as it goes. For the first part of the zoom the
/// lens itself zooms, the airframe going out of the top of the picture; then the picture is drawn from nearer and nearer you
/// along the lens's line to you, to the close-up's own.
/// </summary>
internal static class FultonRound19Tests
{
	private const float Deg = MathF.PI / 180f;
	/// <summary>The Neptune's authored points, local to the model (as FultonAircraftCameraTests has them).</summary>
	private static readonly Vector3 NeptuneLock = new(0f, -3.22f, 14.52f);
	private static readonly Vector3 Nacelle = new Vector3(-3.69f, -1.72f, 8.66f) - NeptuneLock;
	private static readonly Vector3 Nose = new Vector3(0f, -1.5f, 13f) - NeptuneLock;

	[RegressionTest]
	private static void TheFeedZoomsInGraduallyAsTheAircraftComesIn()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
		FultonAircraftCameraMounts mounts = FultonAircraftCameraTests.NeptuneMounts;
		float zoomFrom = FultonAircraftCameraPolicy.DefaultZoomFrom;
		float zoomTo = FultonAircraftCameraPolicy.DefaultZoomTo;
		var state = new FultonAircraftCameraState();
		const float dt = 1f / 60f;
		int wide = 0, bellyShown = 0, atLens = 0, sliding = 0, close = 0;
		float started = float.NaN, ended = float.NaN, lastHalf = float.PositiveInfinity, lastDistance = float.PositiveInfinity;
		float fastest = 0f;
		for (float tau = -45f; tau <= 0f; tau += dt)
		{
			FultonAircraftCameraTests.Frame(plan, FultonAirframe.Neptune, tau, out Vector3 lockPoint, out Quaternion rotation, out Vector3 target);
			Vector3 lens = FultonAircraftCameraPolicy.LensFor(state, lockPoint, rotation, target, mounts);
			FultonAircraftCameraView view = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt, true, float.PositiveInfinity, zoomFrom, zoomTo);
			float distance = view.Distance;
			float share = FultonAircraftCameraPolicy.ZoomShare(distance, zoomFrom, zoomTo);
			float drawn = Vector3.Distance(view.Position, target);
			float half = drawn * MathF.Tan(view.FieldOfView * 0.5f * Deg);
			Vector3 onLine = target + Vector3.Normalize(lens - target) * drawn;
			AssertEx.True(Vector3.Distance(onLine, view.Position) < 0.02f && drawn <= distance + 1e-3f, $"{tau:0.00}: drawn from on the lens's line to you, never past the lens");
			AssertEx.Near(Vector3.Distance(lens, target), distance, 1e-3f, "the range is the lens's");

			if (share <= 0f)
			{
				// The wide lens, as round 12 drew it: at the lens, wide, you below the middle, the airframe across the top.
				wide++;
				AssertEx.True(Vector3.Distance(view.Position, lens) < 1e-3f, $"{tau:0.00}: far out, the lens itself");
				AssertEx.Near(FultonAircraftCameraPolicy.FieldOfView(distance), view.FieldOfView, 1e-3f, $"{tau:0.00}: the wide lens's field of view");
				Vector3 you = Picture(view, lockPoint, rotation, Vector3.Transform(target - lockPoint, Quaternion.Conjugate(rotation)));
				AssertEx.Near(-2f * FultonAircraftCameraPolicy.FrameBias, you.Y, 0.03f, $"{tau:0.00}: you below the middle, the airframe keeping the top");
				if (view.Mount == FultonAircraftCameraMount.Belly && Vector3.Normalize(target - view.Position).Y > -MathF.Sin(30f * Deg))
				{
					bellyShown++;
					foreach (Vector3 part in new[] { Nacelle, Nose })
					{
						Vector3 p = Picture(view, lockPoint, rotation, part);
						AssertEx.True(p.Z > 0f && MathF.Abs(p.X) < 1f && p.Y > you.Y + 0.05f && p.Y < 1f, $"{tau:0.00}: the underbelly in the picture as it comes in ({p})");
					}
				}
			}
			else if (share >= 1f)
			{
				close++;
				ended = float.IsNaN(ended) ? tau : ended;
				AssertEx.True(drawn <= FultonAircraftCameraPolicy.CloseDistance + 1e-3f, $"{tau:0.00}: all the way in, the close-up's");
				AssertEx.Near(FultonAircraftCameraPolicy.CloseFieldOfView(drawn), view.FieldOfView, 1e-3f, $"{tau:0.00}: the close-up's field of view");
			}
			else
			{
				started = float.IsNaN(started) ? tau : started;
				if (share <= FultonAircraftCameraPolicy.ZoomAtLens)
				{
					// The lens's own zoom first: drawn from the lens, narrowing.
					atLens++;
					AssertEx.True(Vector3.Distance(view.Position, lens) < 1e-3f, $"{tau:0.00}: the lens zooms first ({share:0.00} of the way)");
				}
				else if (Vector3.Distance(view.Position, lens) > 0.1f)
				{
					// Drawn from in front of the lens only once the airframe is out of the picture: never a piece of it across the picture.
					sliding++;
					foreach (Vector3 part in new[] { Nacelle, Nose })
					{
						Vector3 p = Picture(view, lockPoint, rotation, part);
						AssertEx.True(!(p.Z > 0f) || MathF.Abs(p.X) > 1f || MathF.Abs(p.Y) > 1f, $"{tau:0.00}: drawn from in front of the lens, the airframe out of the picture ({p})");
					}
				}
			}

			// As it comes in you only grow, at a gentle pace: the picture's half height at you never grows, and shrinks by no
			// more than its zoom's even pace allows (its whole ratio over the time it takes, a third faster in the middle).
			if (distance < lastDistance && float.IsFinite(lastHalf))
			{
				AssertEx.True(half <= lastHalf * 1.0005f, $"{tau:0.00}: you never shrink as it comes in ({lastHalf:0.000} to {half:0.000} m)");
				fastest = MathF.Max(fastest, MathF.Log(lastHalf / half) / dt);
			}

			lastHalf = half;
			lastDistance = distance;
		}

		AssertEx.True(wide > 60 && bellyShown > 60 && atLens > 10 && sliding > 10 && close > 10, $"every part of it seen ({wide}, {bellyShown}, {atLens}, {sliding}, {close})");
		float seconds = ended - started;
		AssertEx.True(seconds >= 4f, $"gradual: {seconds:0.0} s from the wide lens to the close-up on the planned approach");
		// The whole zoom, from the wide lens's half height at 500 m to the close-up's, at no more than twice its average pace.
		float whole = MathF.Log(zoomFrom * MathF.Tan(FultonAircraftCameraPolicy.FieldOfView(zoomFrom) * 0.5f * Deg) / FultonAircraftCameraPolicy.CloseHalfHeight);
		AssertEx.True(fastest <= 2f * whole / seconds, $"an even pace: at most {fastest:0.00} a second against {whole / seconds:0.00} on average");
	}

	[RegressionTest]
	private static void TheZoomEasesAtItsEndsAndGoesBackOutTheSameWay()
	{
		float zoomFrom = FultonAircraftCameraPolicy.DefaultZoomFrom;
		float zoomTo = FultonAircraftCameraPolicy.DefaultZoomTo;
		AssertEx.Near(0f, FultonAircraftCameraPolicy.ZoomShare(zoomFrom + 1f, zoomFrom, zoomTo), 1e-6f, "wide further out");
		AssertEx.Near(1f, FultonAircraftCameraPolicy.ZoomShare(zoomTo - 1f, zoomFrom, zoomTo), 1e-6f, "all the way in nearer");
		AssertEx.Near(1f, FultonAircraftCameraPolicy.ZoomShare(300f, zoomFrom, float.PositiveInfinity), 1e-6f, "an infinite zoom-to: the close-up always (round 17)");
		AssertEx.Near(1f, FultonAircraftCameraPolicy.ZoomShare(float.NaN, zoomFrom, zoomTo), 1e-6f, "a range not a number: the close-up");
		AssertEx.Near(0f, FultonAircraftCameraPolicy.ZoomShare(400f, 300f, 300f), 1e-6f, "zoom-from at zoom-to: a cut, wide before");
		AssertEx.Near(1f, FultonAircraftCameraPolicy.ZoomShare(299f, 300f, 300f), 1e-6f, "and close after");

		// The ramp: 0 to 1, never back, its pace even through the middle and changing smoothly at the joins.
		float r = FultonAircraftCameraPolicy.ZoomRamp;
		float last = -1f;
		for (float t = -0.1f; t <= 1.1f; t += 0.001f)
		{
			float v = FultonAircraftCameraPolicy.Ramp(t, r);
			AssertEx.True(v >= last - 1e-6f && v >= 0f && v <= 1f, $"the ramp at {t:0.000}: {v}");
			last = v;
		}

		float pace = (FultonAircraftCameraPolicy.Ramp(0.6f, r) - FultonAircraftCameraPolicy.Ramp(0.4f, r)) / 0.2f;
		AssertEx.Near(1f / (1f - r), pace, 1e-4f, "an even pace in the middle");
		foreach (float join in new[] { r, 1f - r })
		{
			float before = (FultonAircraftCameraPolicy.Ramp(join, r) - FultonAircraftCameraPolicy.Ramp(join - 1e-3f, r)) / 1e-3f;
			float after = (FultonAircraftCameraPolicy.Ramp(join + 1e-3f, r) - FultonAircraftCameraPolicy.Ramp(join, r)) / 1e-3f;
			AssertEx.Near(before, after, 0.01f, $"no jolt in the pace at {join}");
		}

		// Going away it is the same picture at the same range: the zoom follows the range, not the time.
		FultonAircraftCameraMounts mounts = FultonAircraftCameraTests.NeptuneMounts;
		Vector3 target = new(0f, 1.35f, 0f);
		var coming = new FultonAircraftCameraState();
		var going = new FultonAircraftCameraState();
		foreach (float ahead in new[] { 700f, 450f, 330f, 250f, 160f })
		{
			// The belly lens that far short of you, flying at you; then the tail lens that far past you, flying away.
			Vector3 inbound = new(0f, 96f, -ahead - mounts.Belly.Z);
			FultonAircraftCameraView a = FultonAircraftCameraPolicy.Step(ref coming, inbound, Quaternion.Identity, target, mounts, 1f / 60f, true, float.PositiveInfinity, zoomFrom, zoomTo);
			Vector3 outbound = new(0f, 96f, ahead - mounts.Tail.Z);
			FultonAircraftCameraView b = FultonAircraftCameraPolicy.Step(ref going, outbound, Quaternion.Identity, target, mounts, 1f / 60f, true, float.PositiveInfinity, zoomFrom, zoomTo);
			AssertEx.True(a.Mount == FultonAircraftCameraMount.Belly && b.Mount == FultonAircraftCameraMount.Tail, "coming on the belly lens, going on the tail lens");
			float drawnA = Vector3.Distance(a.Position, target);
			float drawnB = Vector3.Distance(b.Position, target);
			float halfA = drawnA * MathF.Tan(a.FieldOfView * 0.5f * Deg);
			float halfB = drawnB * MathF.Tan(b.FieldOfView * 0.5f * Deg);
			AssertEx.Near(halfA, halfB, MathF.Max(0.02f, halfA * 0.02f), $"{ahead} m: you the same size coming and going");
		}

		// Part way: drawn from between the lens and the close-up's place, framed between the two.
		const float distance = 320f;
		float closeFov = FultonAircraftCameraPolicy.CloseFieldOfView(FultonAircraftCameraPolicy.CloseDistance);
		float wideHalf = distance * MathF.Tan(FultonAircraftCameraPolicy.FieldOfView(distance) * 0.5f * Deg);
		float lastFrom = distance;
		float lastHalf = wideHalf;
		for (float s = 0f; s <= 1.0001f; s += 0.05f)
		{
			FultonAircraftCameraPolicy.Zoomed(distance, FultonAircraftCameraPolicy.CloseDistance, closeFov, s, out float from, out float fov);
			float half = from * MathF.Tan(fov * 0.5f * Deg);
			AssertEx.True(from <= lastFrom + 1e-3f && from >= FultonAircraftCameraPolicy.CloseDistance - 1e-3f, $"{s:0.00}: nearer and nearer you ({from:0.0} m)");
			AssertEx.True(half <= lastHalf + 1e-3f && half >= FultonAircraftCameraPolicy.CloseHalfHeight - 1e-3f, $"{s:0.00}: you larger and larger ({half:0.00} m)");
			AssertEx.True(s > FultonAircraftCameraPolicy.ZoomAtLens || MathF.Abs(from - distance) < 1e-2f, $"{s:0.00}: the lens itself for its own part of the zoom");
			lastFrom = from;
			lastHalf = half;
		}

		// Something in the way on the line once it has left the lens (a hill, a building): in front of it at once, back out eased
		// and always catching the zoom up; while the lens zooms it is the lens, seeing what is in the way as a lens would.
		var blocked = new FultonAircraftCameraState();
		Vector3 at = new(0f, 96f, -260f - mounts.Belly.Z);
		float d = Vector3.Distance(at + mounts.Belly, target);
		float shareThere = FultonAircraftCameraPolicy.ZoomShare(d, zoomFrom, zoomTo);
		AssertEx.True(shareThere > FultonAircraftCameraPolicy.ZoomAtLens && shareThere < 1f, $"part way, past the lens's own zoom ({shareThere:0.00})");
		float free = Vector3.Distance(FultonAircraftCameraPolicy.Step(ref blocked, at, Quaternion.Identity, target, mounts, 1f / 60f, true, float.PositiveInfinity, zoomFrom, zoomTo).Position, target);
		AssertEx.True(free > 50f, $"drawn from {free:0.0} m with nothing in the way");
		FultonAircraftCameraView inFront = FultonAircraftCameraPolicy.Step(ref blocked, at, Quaternion.Identity, target, mounts, 1f / 60f, true, 50f, zoomFrom, zoomTo);
		AssertEx.Near(50f - FultonAircraftCameraPolicy.CloseMargin, Vector3.Distance(inFront.Position, target), 1e-2f, "in front of it, at once");
		float back = Vector3.Distance(FultonAircraftCameraPolicy.Step(ref blocked, at, Quaternion.Identity, target, mounts, 1f / 60f, true, float.PositiveInfinity, zoomFrom, zoomTo).Position, target);
		AssertEx.True(back > 50f - FultonAircraftCameraPolicy.CloseMargin + 0.1f && back < free - 0.1f, $"back out eased ({back:0.0} m)");
		int frames = 1;
		while (Vector3.Distance(FultonAircraftCameraPolicy.Step(ref blocked, at, Quaternion.Identity, target, mounts, 1f / 60f, true, float.PositiveInfinity, zoomFrom, zoomTo).Position, target) < free - 1e-3f && frames < 600)
		{
			frames++;
		}

		AssertEx.True(frames < 60 && float.IsPositiveInfinity(blocked.ZoomLimit), $"all the way back to the zoom's own in {frames} frames, then no limit");
		// Going out while it eases back (the aircraft going away): never slower than its least pace, so it catches the zoom up.
		float eased = FultonAircraftCameraPolicy.ZoomLimitFor(390f, float.PositiveInfinity, 1000f, false, 0.01f);
		AssertEx.True(eased >= 390f + FultonAircraftCameraPolicy.ZoomOutLeast * 0.01f - 1e-3f && eased < 1000f, $"never slower than its least pace ({eased:0.0} m)");
		AssertEx.True(float.IsPositiveInfinity(FultonAircraftCameraPolicy.ZoomLimitFor(40f, float.PositiveInfinity, 41f, false, 0.1f)), "caught up: no limit");
		AssertEx.Near(30f, FultonAircraftCameraPolicy.ZoomLimitFor(float.PositiveInfinity, 30f, 80f, false, 0.1f), 1e-6f, "something new in the way: at once");
		var lensZoom = new FultonAircraftCameraState();
		Vector3 far = new(0f, 96f, -420f - mounts.Belly.Z);
		float farDistance = Vector3.Distance(far + mounts.Belly, target);
		AssertEx.True(FultonAircraftCameraPolicy.ZoomShare(farDistance, zoomFrom, zoomTo) is > 0f and <= FultonAircraftCameraPolicy.ZoomAtLens, "the lens's own zoom");
		AssertEx.Near(farDistance, Vector3.Distance(FultonAircraftCameraPolicy.Step(ref lensZoom, far, Quaternion.Identity, target, mounts, 1f / 60f, true, 30f, zoomFrom, zoomTo).Position, target), 1e-2f,
			"the lens itself, whatever is in the way");

		FultonAircraftCameraPolicy.Zoomed(distance, FultonAircraftCameraPolicy.CloseDistance, closeFov, 0f, out float wideFrom, out float wideFov);
		AssertEx.Near(distance, wideFrom, 1e-2f, "none of the way: the lens");
		AssertEx.Near(FultonAircraftCameraPolicy.FieldOfView(distance), wideFov, 1e-3f, "with the wide lens's field of view");
	}

	[RegressionTest]
	private static void TheZoomIsTheGamesWithItsSettings()
	{
		string camera = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraftCamera.cs");
		string before = FultonWindAndWinchTests.Between(camera, "internal void BeforeRender()", "internal void AfterRender()");
		AssertEx.Contains("float zoomFrom = FultonSettings.AircraftCameraZoomFrom?.Value ?? FultonAircraftCameraPolicy.DefaultZoomFrom;", before);
		AssertEx.Contains("float zoomTo = FultonSettings.AircraftCameraZoomTo?.Value ?? FultonAircraftCameraPolicy.DefaultZoomTo;", before);
		AssertEx.Contains("FultonAircraftCameraPolicy.Step(ref _state, ToN(lockPoint), ToN(rotation), ToN(target), mounts, dt, closeUp, clearance, zoomFrom, zoomTo);", before,
			"the game's feed zooms with them");
		AssertEx.Contains("LogZoom(closeUp, share, view.Distance, zoomFrom, zoomTo);", before, "and the log says where it starts and ends");
		string stop = FultonWindAndWinchTests.Between(camera, "private void Stop(string reason)", "private static string Components(Camera camera)");
		AssertEx.Contains("_zoomPhase = -1;", stop, "each feed's log of it starts afresh");

		string settings = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("AircraftCameraZoomFrom = config.Bind(DeveloperSection, \"Aircraft camera zoom from (m)\", FultonAircraftCameraPolicy.DefaultZoomFrom,", settings);
		AssertEx.Contains("AircraftCameraZoomTo = config.Bind(DeveloperSection, \"Aircraft camera zoom to (m)\", FultonAircraftCameraPolicy.DefaultZoomTo,", settings);
		AssertEx.Near(500f, FultonAircraftCameraPolicy.DefaultZoomFrom, 1e-3f, "wide until 500 m out");
		AssertEx.Near(150f, FultonAircraftCameraPolicy.DefaultZoomTo, 1e-3f, "all the way in by 150 m (the catch is under 100 m)");

		string export = FultonWindAndWinchTests.Read("extras/fulton-assets/plan-export/SceneExport.cs");
		AssertEx.Contains("FultonAircraftCameraPolicy.DefaultZoomFrom, FultonAircraftCameraPolicy.DefaultZoomTo);", export, "the previews draw it as the game does");
		string docs = FultonWindAndWinchTests.Read("docs/fulton-skyhook.md");
		AssertEx.Contains("| Aircraft camera zoom from (m) | 500 |", docs);
		AssertEx.Contains("| Aircraft camera zoom to (m) | 150 |", docs);
		AssertEx.Contains("- **Zoom (round 19, with the close-up):**", docs);
	}

	/// <summary>A point of the airframe (from the lock, in its frame) in the picture: x and y as shares of the half width and height, z the depth.</summary>
	private static Vector3 Picture(FultonAircraftCameraView view, Vector3 lockPoint, Quaternion rotation, Vector3 fromLock)
	{
		Quaternion back = Quaternion.Conjugate(FultonAircraftCameraPolicy.LookRotation(view.Look, view.Up));
		Vector3 world = lockPoint + Vector3.Transform(fromLock, rotation);
		Vector3 c = Vector3.Transform(world - view.Position, back);
		float h = c.Z * MathF.Tan(view.FieldOfView * 0.5f * Deg);
		return MathF.Abs(h) > 1e-6f ? new Vector3(c.X / (h * FultonAircraftCameraPolicy.Aspect), c.Y / h, c.Z) : new Vector3(float.PositiveInfinity, float.PositiveInfinity, c.Z);
	}
}
