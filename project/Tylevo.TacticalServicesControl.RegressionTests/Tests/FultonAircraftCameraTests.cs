using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Globalization;
using System.Numerics;

/// <summary>
/// The aircraft camera (round 12, for recording): a picture-in-picture feed from the pickup aircraft that looks at you,
/// under the nose as it comes in and from behind the bomb bay once it has passed over you. These run the same policy
/// the game does over the plan the game flies.
/// </summary>
internal static class FultonAircraftCameraTests
{
	private const float Deg = MathF.PI / 180f;
	private const float PersonHeight = 1.8f;

	/// <summary>The Neptune's authored points, local to the model (fulton_props.json): the lock, the bottom beacon on the belly, the tail.</summary>
	private static readonly Vector3 NeptuneLock = new(0f, -3.22f, 14.52f);
	private const float NeptuneBellyY = -2.74f;
	private const float NeptuneTailZ = -14.03f;

	/// <summary>The lenses as the game places them on the Neptune (FultonAircraft.SetCameraMounts).</summary>
	internal static FultonAircraftCameraMounts NeptuneMounts => FultonAircraftCameraMounts.FromPoints(NeptuneBellyY - NeptuneLock.Y, NeptuneTailZ - NeptuneLock.Z);

	[RegressionTest]
	private static void TheLensesHangUnderTheBellyAft()
	{
		FultonAircraftCameraMounts m = NeptuneMounts;
		float z = -28.55f * FultonAircraftCameraPolicy.LensAlongBelly;
		AssertNear(new Vector3(0f, 0.48f - 0.45f, z), m.Belly, "under the belly, two thirds of the way to the tail", 1e-3f);
		AssertNear(new Vector3(2.5f, 0.48f - 0.45f, z), m.Tail, "the tail lens beside it, right of the line", 1e-3f);
		AssertEx.Near(-z, m.TailBehindLock, 1e-3f);
		AssertEx.True(m.Tail.Z < -FultonAirframe.Neptune.ReleaseBehindCatch - 5f, "well aft of the bomb bay the winch reels you into");
		AssertEx.True(m.Belly.Y > FultonAirframe.Neptune.ReleaseAboveCatch - 1f, "just under the belly, well above the lock hanging under it");

		FultonAircraftCameraMounts il76 = FultonAircraftCameraMounts.ForAirframe(FultonAirframe.Il76);
		AssertEx.True(il76.Tail.Z < -5f && il76.Tail.Y > FultonAirframe.Il76.ReleaseAboveCatch - 1f, "the transport's lenses under its fuselage, well behind the lock");
		AssertEx.True(FultonAircraftCameraMounts.FromPoints(0f, 10f).TailBehindLock >= FultonAircraftCameraPolicy.TailLeastBehindLock, "never ahead of the lock");

		var wing = FultonAircraftCameraMount.Belly;
		var tail = FultonAircraftCameraMount.Tail;
		float behind = m.TailBehindLock;
		AssertEx.Equal(wing, FultonAircraftCameraPolicy.Choose(wing, 500f, behind), "ahead: the wing");
		AssertEx.Equal(wing, FultonAircraftCameraPolicy.Choose(wing, -1f, behind), "right under the aircraft: still the wing");
		AssertEx.Equal(wing, FultonAircraftCameraPolicy.Choose(wing, -behind + 0.1f, behind), "nearly under the tail lens: still the belly lens");
		AssertEx.Equal(tail, FultonAircraftCameraPolicy.Choose(wing, -behind - 0.1f, behind), "past the tail lens: the tail lens");
		AssertEx.Equal(tail, FultonAircraftCameraPolicy.Choose(tail, 1.9f, behind), "the tail holds until you are ahead of the lock by the margin");
		AssertEx.Equal(wing, FultonAircraftCameraPolicy.Choose(tail, 2.1f, behind), "and the wing takes over again");
		AssertEx.Equal(tail, FultonAircraftCameraPolicy.Choose(tail, float.NaN, behind), "a broken reading keeps the mount");
		AssertEx.Equal(wing, FultonAircraftCameraPolicy.First(0f, behind), "first frame over you: the wing");
		AssertEx.Equal(tail, FultonAircraftCameraPolicy.First(-behind - 0.1f, behind), "first frame behind: the tail");
		AssertEx.Equal(wing, FultonAircraftCameraPolicy.First(float.NaN, behind));
	}

	/// <summary>
	/// What the picture is for: the aircraft in it. From the belly lens, with you where the pickup has you, the nose and the
	/// engine nacelle fall inside the picture above you until the aircraft is nearly over you; from the tail lens, the line
	/// from the belly's fairlead down to you does.
	/// </summary>
	[RegressionTest]
	private static void TheAirframeIsInThePicture()
	{
		FultonAircraftCameraMounts m = NeptuneMounts;
		// The airframe's points from the lock: the left engine nacelle under the wing, the belly under the fuselage, the tail cone.
		Vector3 nacelle = new Vector3(-3.69f, -1.72f, 8.66f) - NeptuneLock;
		Vector3 nose = new Vector3(0f, -1.5f, 13f) - NeptuneLock;
		Vector3 fairlead = new Vector3(0f, NeptuneBellyY, -3.18f) - NeptuneLock;
		int bellyFramesNear = 0;
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
		FultonAirframe airframe = FultonAirframe.Neptune;
		var state = new FultonAircraftCameraState();
		int wingFrames = 0;
		int tailFrames = 0;
		for (float tau = -30f; tau <= tuning.TowSeconds + FultonWinch.Seconds; tau += 0.25f)
		{
			Frame(plan, airframe, tau, out Vector3 lockPoint, out Quaternion rotation, out Vector3 target);
			FultonAircraftCameraView view = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, m, 0.25f);
			Quaternion q = FultonAircraftCameraPolicy.LookRotation(view.Look, view.Up);
			Quaternion back = Quaternion.Conjugate(q);
			Vector3 Picture(Vector3 fromLock)
			{
				Vector3 world = lockPoint + Vector3.Transform(fromLock, rotation);
				Vector3 c = Vector3.Transform(world - view.Position, back);
				float h = c.Z * MathF.Tan(view.FieldOfView * 0.5f * Deg);
				// Picture coordinates: x right and y up as shares of the half height (1 = the top edge), z the depth.
				return new Vector3(c.X / (h * FultonAircraftCameraPolicy.Aspect), c.Y / h, c.Z);
			}

			Vector3 you = Picture(Vector3.Transform(target - lockPoint, Quaternion.Conjugate(rotation)));
			AssertEx.True(you.Z > 0f && MathF.Abs(you.X) < 0.05f, $"you in the middle across at {tau:0.00}: {you}");
			AssertEx.Near(-2f * FultonAircraftCameraPolicy.FrameBias, you.Y, 0.03f, $"you {FultonAircraftCameraPolicy.FrameBias:0.00} of the picture below its middle at {tau:0.00}");
			if (view.Mount == FultonAircraftCameraMount.Belly)
			{
				wingFrames++;
				if (Vector3.Normalize(target - view.Position).Y > -MathF.Sin(30f * Deg))
				{
					// Until you are more than 30 degrees below the lens (the last three seconds before it is over you; the nose goes out of the top then).
					bellyFramesNear++;
					Vector3 n = Picture(nacelle);
					Vector3 b = Picture(nose);
					float above = -2f * FultonAircraftCameraPolicy.FrameBias + 0.05f;
					AssertEx.True(n.Z > 0f && MathF.Abs(n.X) < 1f && n.Y > above && n.Y < 1f, $"the engine nacelle in the picture above you at {tau:0.00}: {n}");
					AssertEx.True(b.Z > 0f && MathF.Abs(b.X) < 1f && b.Y > above && b.Y < 1f, $"the nose in the picture above you at {tau:0.00}: {b}");
				}
			}
			else
			{
				tailFrames++;
				// The line from the belly's fairlead down to you crosses the picture above you (its top end is beside the lens, out of the top).
				Vector3 fromLock = Vector3.Transform(target - lockPoint, Quaternion.Conjugate(rotation));
				Vector3 t = Picture(Vector3.Lerp(fairlead, fromLock, 0.25f));
				if (view.Distance > 8f)
				{
					// Until the winch brings you up beside the lens, where the line is at the picture's edge.
					AssertEx.True(t.Z > 0f && MathF.Abs(t.X) < 1f && t.Y > -1f && t.Y < 1f, $"the line in the picture at {tau:0.00}: {t}");
				}
			}
		}

		AssertEx.True(wingFrames > 100 && bellyFramesNear > 90 && tailFrames > 30, $"both lenses checked ({wingFrames}, {bellyFramesNear}, {tailFrames})");
	}

	[RegressionTest]
	private static void TheFeedZoomsToKeepYouAFairSize()
	{
		float last = float.MaxValue;
		for (float d = 0.5f; d < 12000f; d *= 1.05f)
		{
			float fov = FultonAircraftCameraPolicy.FieldOfView(d);
			AssertEx.True(fov >= FultonAircraftCameraPolicy.MinFieldOfView && fov <= FultonAircraftCameraPolicy.MaxFieldOfView, $"{d:0} m: {fov} within the lens's range");
			AssertEx.True(fov <= last + 1e-4f, $"never wider further out ({d:0} m)");
			last = fov;
		}

		AssertEx.True(Share(100f) > 0.015f && Share(100f) < 0.025f, $"at 100 m you are a fiftieth of the picture, the airframe over you ({Share(100f):0.000})");
		AssertEx.True(Share(20f) > 0.06f && Share(20f) < 0.12f, $"at 20 m, about a tenth ({Share(20f):0.00})");
		AssertEx.True(Share(5f) > 0.25f && Share(5f) < 0.4f, $"close up, about a third ({Share(5f):0.00})");
		AssertEx.Equal(FultonAircraftCameraPolicy.MaxFieldOfView, FultonAircraftCameraPolicy.FieldOfView(0f), "nothing to frame: wide");
		AssertEx.Equal(FultonAircraftCameraPolicy.MaxFieldOfView, FultonAircraftCameraPolicy.FieldOfView(float.NaN));
		AssertEx.Equal(FultonAircraftCameraPolicy.MinFieldOfView, FultonAircraftCameraPolicy.FieldOfView(float.PositiveInfinity));

		static float Share(float d) => PersonHeight / (2f * d * MathF.Tan(FultonAircraftCameraPolicy.FieldOfView(d) * 0.5f * Deg));
	}

	[RegressionTest]
	private static void TheHorizonStaysLevelAndTheTopOfThePictureNeverFlips()
	{
		foreach (float heading in new[] { 0f, 37f, 90f, 181f, 270f })
		{
			Vector3 forward = new(MathF.Sin(heading * Deg), 0f, MathF.Cos(heading * Deg));
			Vector3 pitchedUp = Vector3.Normalize(forward + new Vector3(0f, 0.2f, 0f));
			foreach (FultonAircraftCameraMount mount in new[] { FultonAircraftCameraMount.Belly, FultonAircraftCameraMount.Tail })
			{
				float sign = mount == FultonAircraftCameraMount.Belly ? 1f : -1f;
				for (float down = 0f; down <= 90f; down += 2.5f)
				{
					for (float azimuth = -180f; azimuth < 180f; azimuth += 15f)
					{
						// Ahead of the belly lens, behind the tail lens: what each looks at (and a little to either side over the top).
						float around = heading + azimuth;
						Vector3 level = new(MathF.Sin(around * Deg), 0f, MathF.Cos(around * Deg));
						Vector3 look = Vector3.Normalize(level * MathF.Cos(down * Deg) - Vector3.UnitY * MathF.Sin(down * Deg));
						bool onItsSide = Vector3.Dot(level, forward) * sign > 0.1f;
						foreach (Vector3 flying in new[] { forward, pitchedUp })
						{
							Vector3 hint = FultonAircraftCameraPolicy.UpHint(mount, flying, look);
							AssertEx.True(float.IsFinite(hint.X + hint.Y + hint.Z), "a hint");
							AssertEx.True(MathF.Abs(Vector3.Dot(hint, look)) < 0.985f, $"never along the look ({mount}, {down} down, {azimuth})");
							Quaternion q = FultonAircraftCameraPolicy.LookRotation(look, hint);
							Vector3 up = Vector3.Transform(Vector3.UnitY, q);
							Vector3 right = Vector3.Transform(Vector3.UnitX, q);
							if (down <= FultonAircraftCameraPolicy.LevelDown)
							{
								AssertEx.True(up.Y > 0.4f, $"the sky at the top ({mount}, {down} down, {azimuth}): {up}");
								AssertEx.True(MathF.Abs(right.Y) < 1e-3f, $"the horizon level ({mount}, {down} down, {azimuth})");
							}
							else if (onItsSide)
							{
								// Steeper, toward where the lens looks (ahead of the belly lens, behind the tail lens): the top is up or ahead, never the ground.
								Vector3 toward = Vector3.UnitY + forward * sign;
								AssertEx.True(Vector3.Dot(up, toward) > 0.2f, $"the top never flips ({mount}, {down} down, {azimuth}): {up}");
							}

							bool along = Vector3.Dot(level, forward) * sign > 0.999f;
							if (down >= 82.5f && down < 90f && along)
							{
								// The same few degrees the other way past straight down (the belly lens just after it passes over you, the tail lens
								// just after the cut): the top of the picture holds instead of spinning round.
								Vector3 back = Vector3.Normalize(-level * MathF.Cos(down * Deg) - Vector3.UnitY * MathF.Sin(down * Deg));
								Vector3 backUp = Vector3.Transform(Vector3.UnitY, FultonAircraftCameraPolicy.LookRotation(back, FultonAircraftCameraPolicy.UpHint(mount, flying, back)));
								AssertEx.True(Vector3.Dot(backUp, up) > 0.3f, $"no spin through straight down ({mount}, {down} down): {up} then {backUp}");
							}

							if (down > 89f)
							{
								// Straight down: the top of the picture is the way the nose flies, or the way the bay looks back.
								AssertEx.True(Vector3.Dot(up, forward) * sign > 0.9f, $"straight down, the top is along the heading ({mount})");
							}
						}
					}
				}
			}
		}
	}

	[RegressionTest]
	private static void TheLookRotationIsUnitys()
	{
		var rng = new Random(12);
		for (int i = 0; i < 400; i++)
		{
			Vector3 look = Vector3.Normalize(new Vector3(Next(), Next(), Next()));
			Vector3 hint = Vector3.Normalize(new Vector3(Next(), 1f + Next(), Next()));
			if (MathF.Abs(Vector3.Dot(look, hint)) > 0.99f)
			{
				continue;
			}

			Quaternion q = FultonAircraftCameraPolicy.LookRotation(look, hint);
			AssertNear(look, Vector3.Transform(Vector3.UnitZ, q), "+Z along the look", 1e-4f);
			Vector3 up = Vector3.Transform(Vector3.UnitY, q);
			AssertEx.Near(0f, Vector3.Dot(up, look), 1e-4f, "up square to the look");
			AssertEx.True(Vector3.Dot(up, hint) > 0f, "and on the hint's side");
			// Unity's frame: right = up x forward.
			AssertNear(Vector3.Normalize(Vector3.Cross(up, look)), Vector3.Transform(Vector3.UnitX, q), "+X right as Unity has it", 1e-4f);
		}

		AssertNear(Vector3.UnitZ, Vector3.Transform(Vector3.UnitZ, FultonAircraftCameraPolicy.LookRotation(Vector3.UnitZ, Vector3.UnitY)), "identity");
		Quaternion straightDown = FultonAircraftCameraPolicy.LookRotation(-Vector3.UnitY, -Vector3.UnitY);
		AssertNear(-Vector3.UnitY, Vector3.Transform(Vector3.UnitZ, straightDown), "a hint along the look still gives a rotation", 1e-4f);

		float Next() => (float)(rng.NextDouble() * 2.0 - 1.0);
	}

	[RegressionTest]
	private static void TheFeedFollowsYouThroughAPickup()
	{
		FultonTuning tuning = FultonTimingPolicy.Defaults;
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
		FultonAirframe airframe = FultonAirframe.Neptune;
		FultonAircraftCameraMounts mounts = NeptuneMounts;
		var state = new FultonAircraftCameraState();
		const float dt = 1f / 60f;
		float end = tuning.TowSeconds + FultonWinch.Seconds;
		int cuts = 0;
		float cutAt = float.NaN;
		float nearest = float.MaxValue;
		float smallest = float.MaxValue;
		float worstTurn = 0f;
		float worstTurnAt = 0f;
		Vector3 worstTurnLook = default;
		string worstTurnNote = "";
		float worstLevel = 0f;
		Vector3 lastUp = default;
		bool first = true;
		for (float tau = -30f; tau <= end; tau += dt)
		{
			Frame(plan, airframe, tau, out Vector3 lockPoint, out Quaternion rotation, out Vector3 target);
			FultonAircraftCameraView view = FultonAircraftCameraPolicy.Step(ref state, lockPoint, rotation, target, mounts, dt);
			AssertEx.True(float.IsFinite(view.Position.X + view.Look.X + view.Up.X + view.FieldOfView), $"finite at {tau:0.00}");
			if (first)
			{
				AssertEx.True(view.Cut, "the feed starts on its first frame");
				AssertEx.Equal(FultonAircraftCameraMount.Belly, view.Mount, "coming in: the belly");
			}
			else if (view.Cut)
			{
				cuts++;
				cutAt = tau;
			}

			Vector3 toTarget = target - view.Position;
			float distance = toTarget.Length();
			nearest = MathF.Min(nearest, distance);
			float off = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(toTarget), view.Look), -1f, 1f)) / Deg;
			float biasDegrees = MathF.Atan(2f * FultonAircraftCameraPolicy.FrameBias * MathF.Tan(view.FieldOfView * 0.5f * Deg)) / Deg;
			AssertEx.Near(biasDegrees, off, 0.35f, $"you are below the middle of the picture by the bias at {tau:0.00} ({off:0.00} deg off, {view.FieldOfView:0.0} deg)");
			if (distance < 150f)
			{
				smallest = MathF.Min(smallest, PersonHeight / (2f * distance * MathF.Tan(view.FieldOfView * 0.5f * Deg)));
			}

			Quaternion q = FultonAircraftCameraPolicy.LookRotation(view.Look, view.Up);
			Vector3 up = Vector3.Transform(Vector3.UnitY, q);
			Vector3 right = Vector3.Transform(Vector3.UnitX, q);
			if (!first && !view.Cut)
			{
				float turn = MathF.Acos(Math.Clamp(Vector3.Dot(up, lastUp), -1f, 1f)) / Deg;
				if (turn > worstTurn)
				{
					worstTurn = turn;
					worstTurnAt = tau;
					worstTurnLook = view.Look;
					worstTurnNote = $"lock {lockPoint} target {target} lens {view.Position} up {view.Up} lastUp {lastUp} fov {view.FieldOfView}";
				}
			}

			if (MathF.Abs(view.Look.Y) < MathF.Sin(FultonAircraftCameraPolicy.LevelDown * Deg))
			{
				worstLevel = MathF.Max(worstLevel, MathF.Abs(right.Y));
			}

			lastUp = up;
			first = false;
		}

		AssertEx.Equal(1, cuts, "one cut: from the belly lens to the tail lens as it passes over you");
		AssertEx.Equal(1, state.Cuts);
		AssertEx.Equal(FultonAircraftCameraMount.Tail, state.Mount, "the tow and the winch from the tail");
		AssertEx.True(cutAt > 0f && cutAt < 1.5f, $"the cut comes just after the catch ({cutAt:0.00} s)");
		AssertEx.True(nearest > 2f, $"the winch reels you up past the tail lens beside the line, not into it ({nearest:0.00} m)");
		AssertEx.True(smallest > 0.012f, $"within 150 m you are never less than an eightieth of the picture's height ({smallest:0.000})");
		AssertEx.True(worstTurn < 4f, $"the picture never rolls more than 4 degrees in a frame between cuts ({worstTurn:0.00} at {worstTurnAt:0.00}, look {worstTurnLook}; {worstTurnNote})");
		AssertEx.True(worstLevel < 1e-3f, $"the horizon level whenever the lens looks less than {FultonAircraftCameraPolicy.LevelDown} degrees down ({worstLevel})");
	}

	[RegressionTest]
	private static void ThePictureSitsInItsCornerOnAnyScreen()
	{
		foreach ((float w, float h) in new[] { (1280f, 720f), (1920f, 1080f), (2560f, 1440f), (2560f, 1080f), (3840f, 1080f), (1024f, 768f), (1080f, 1920f), (640f, 480f) })
		{
			for (float share = 0f; share <= 0.7f; share += 0.05f)
			{
				Vector2 size = FultonAircraftCameraPolicy.InsetSize(w, h, share);
				float margin = FultonAircraftCameraPolicy.Margin(h);
				AssertEx.Near(FultonAircraftCameraPolicy.Aspect, size.X / size.Y, 1e-3f, $"16:9 on {w}x{h}");
				AssertEx.True(size.X + 2f * margin <= w + 0.5f, $"fits across {w}x{h} at {share:0.00}");
				AssertEx.True(size.Y + 2f * margin <= h + 0.5f, $"fits up and down {w}x{h} at {share:0.00}");
				AssertEx.True(size.Y >= Math.Min(FultonAircraftCameraPolicy.MinSize * h, (w - 2f * margin) / FultonAircraftCameraPolicy.Aspect) - 0.5f, "never smaller than the setting allows");
				AssertEx.True(size.Y <= FultonAircraftCameraPolicy.MaxSize * h + 0.5f, "nor bigger");
				FultonAircraftCameraPolicy.TextureSize(size.Y, out int tw, out int th);
				AssertEx.True(tw % 2 == 0 && th % 2 == 0, "even texture sizes");
				AssertEx.True(th >= FultonAircraftCameraPolicy.MinTexturePixels && th <= FultonAircraftCameraPolicy.MaxTexturePixels, $"texture {tw}x{th}");
				AssertEx.Near(FultonAircraftCameraPolicy.Aspect, tw / (float)th, 0.02f, "texture 16:9");
			}
		}

		AssertEx.Near(1080f * 0.3f, FultonAircraftCameraPolicy.InsetSize(1920f, 1080f, FultonAircraftCameraPolicy.DefaultSize).Y, 1e-3f, "by default 30 % of the screen's height");
		AssertEx.Near(1080f * 0.3f, FultonAircraftCameraPolicy.InsetSize(1920f, 1080f, float.NaN).Y, 1e-3f, "a broken setting is the default");
		foreach (FultonInsetCorner corner in Enum.GetValues<FultonInsetCorner>())
		{
			FultonAircraftCameraPolicy.Place(corner, 1080f, out Vector2 anchor, out Vector2 offset);
			bool right = corner is FultonInsetCorner.TopRight or FultonInsetCorner.BottomRight;
			bool top = corner is FultonInsetCorner.TopLeft or FultonInsetCorner.TopRight;
			AssertNear2(new Vector2(right ? 1f : 0f, top ? 1f : 0f), anchor, $"{corner}: anchored to its corner");
			AssertEx.True(offset.X * (right ? -1f : 1f) > 0f && offset.Y * (top ? -1f : 1f) > 0f, $"{corner}: in from the edges");
		}
	}

	[RegressionTest]
	private static void TheLineInTheFeedIsAboutAPixelAndAHalfWide()
	{
		foreach (float fov in new[] { 50f, 60f, 70f })
		{
			foreach (int pixels in new[] { 180, 324, 720 })
			{
				float perMetre = FultonAircraftCameraPolicy.LineWidthPerMetre(fov, pixels);
				foreach (float d in new[] { 50f, 400f, 3000f })
				{
					float onScreen = perMetre * d / (2f * d * MathF.Tan(fov * 0.5f * Deg)) * pixels;
					AssertEx.Near(FultonAircraftCameraPolicy.LinePixels, onScreen, 1e-3f, $"{fov} deg, {pixels} px, {d} m");
				}
			}
		}

		AssertEx.True(float.IsFinite(FultonAircraftCameraPolicy.LineWidthPerMetre(float.NaN, 0)), "a broken field of view still gives a width");
	}

	[RegressionTest]
	private static void TheRangeReadsTheSameInAnyLanguage()
	{
		CultureInfo before = CultureInfo.CurrentCulture;
		try
		{
			foreach (string culture in new[] { "en-US", "ru-RU", "de-DE" })
			{
				CultureInfo.CurrentCulture = new CultureInfo(culture);
				AssertEx.Equal("412 m", FultonAircraftCameraPolicy.Range(412.4f), culture);
				AssertEx.Equal("999 m", FultonAircraftCameraPolicy.Range(999.4f), culture);
				AssertEx.Equal("1.0 km", FultonAircraftCameraPolicy.Range(999.6f), culture);
				AssertEx.Equal("1.2 km", FultonAircraftCameraPolicy.Range(1234f), culture);
				AssertEx.Equal("---", FultonAircraftCameraPolicy.Range(float.NaN), culture);
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = before;
		}
	}

	[RegressionTest]
	private static void TheEasingNeverOvershootsOrBreaks()
	{
		AssertEx.Near(10f, FultonAircraftCameraPolicy.Ease(10f, 20f, 0f, 0.3f), 1e-6f, "no time, no change");
		float eased = FultonAircraftCameraPolicy.Ease(10f, 20f, 0.016f, 0.3f);
		AssertEx.True(eased > 10f && eased < 20f, "part of the way");
		AssertEx.Near(20f, FultonAircraftCameraPolicy.Ease(10f, 20f, 0.016f, 0f), 1e-6f, "no easing: there at once");
		AssertEx.Near(20f, FultonAircraftCameraPolicy.Ease(float.NaN, 20f, 0.016f, 0.3f), 1e-6f, "a broken value takes the target");
		Vector3 d = FultonAircraftCameraPolicy.EaseDirection(Vector3.UnitZ, -Vector3.UnitZ, 0.016f, 0.08f);
		AssertEx.True(float.IsFinite(d.X + d.Y + d.Z) && MathF.Abs(d.Length() - 1f) < 1e-4f, "opposite directions still give a unit one");
		AssertNear(Vector3.UnitX, FultonAircraftCameraPolicy.EaseDirection(new Vector3(float.NaN, 0f, 0f), Vector3.UnitX, 0.016f, 0.08f), "broken: the target");
	}

	/// <summary>The aircraft and you as the game flies the pickup (FultonSequence): the approach, then the ride and the winch.</summary>
	internal static void Frame(FultonFlightPlan plan, FultonAirframe airframe, float tau, out Vector3 lockPoint, out Quaternion rotation, out Vector3 target)
	{
		FultonTuning t = plan.Tuning;
		if (tau < 0f)
		{
			lockPoint = plan.GetApproachPoint(-tau);
			rotation = Quaternion.Identity;
			target = new Vector3(0f, plan.HarnessHeight, 0f);
			return;
		}

		lockPoint = tau <= t.TowSeconds ? plan.Evaluate(tau).AircraftCatchPoint : plan.AircraftPointAt(tau);
		rotation = FultonAircraftCameraPolicy.LookRotation(FultonFlightPlanner.AircraftVelocity(t, tau), Vector3.UnitY);
		target = FultonRidePath.HarnessAt(plan, airframe, tau);
	}

	private static void AssertNear(Vector3 expected, Vector3 actual, string message, float tolerance = 1e-5f)
	{
		AssertEx.True(Vector3.Distance(expected, actual) <= tolerance, $"{message}: expected {expected}, was {actual}");
	}

	private static void AssertNear2(Vector2 expected, Vector2 actual, string message)
	{
		AssertEx.True(Vector2.Distance(expected, actual) <= 1e-5f, $"{message}: expected {expected}, was {actual}");
	}
}
