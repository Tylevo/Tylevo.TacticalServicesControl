using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.Json;

namespace Tylevo.TacticalServicesControl.RegressionTests.Tests;

/// <summary>
/// Round 20 (2026-10-25): the kit is a launch canister with four clips (the player's and three for teammates), and the
/// balloon is a compact teardrop that the canister fires out of its mouth and that fills in about a second.
/// </summary>
internal static class FultonRound20Tests
{
	private const string PayloadPath = "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/fulton_props.json";
	private const float KitRadius = 0.21f;
	private const float KitRim = 0.62f;
	private const float Deg = MathF.PI / 180f;

	/// <summary>
	/// The launch: the lid is thrown open and down the side, hits the wall, bounces and rests; the balloon is fired out of
	/// the mouth once the lid is past standing, at the mouth's speed, fills in about a second and stops on its station at
	/// the end of the rise (round 21: the clips stay on the can's line tube, FultonRound21Tests).
	/// </summary>
	[RegressionTest]
	private static void TheCanisterKicksItsLidOpenAndFiresTheBalloon()
	{
		const float open = 253f;
		AssertEx.Near(0f, FultonBalloonLaunch.LidDegrees(0f, open), 1e-6f, "closed until the launch");
		AssertEx.Near(0f, FultonBalloonLaunch.LidDegrees(-1f, open), 1e-6f);
		float hit = FultonBalloonLaunch.LidSwingSeconds;
		AssertEx.Near(open, FultonBalloonLaunch.LidDegrees(hit, open), 0.5f, "it reaches the wall");
		float max = 0f, bounce = open;
		for (float t = 0f; t < 2f; t += 0.001f)
		{
			float a = FultonBalloonLaunch.LidDegrees(t, open);
			max = MathF.Max(max, a);
			if (t > hit && t < 2f * hit + 0.05f)
			{
				bounce = MathF.Min(bounce, a);
			}
		}

		AssertEx.True(max <= open + 1e-3f, $"never through the wall ({max:0.00} degrees)");
		AssertEx.True(open - bounce > 10f, $"it bounces off the wall ({open - bounce:0} degrees)");
		AssertEx.True(open - FultonBalloonLaunch.LidDegrees(0.8f, open) < 1f, "and rests on it");
		AssertEx.True(FultonBalloonLaunch.LidDegrees(FultonBalloonLaunch.FireDelay, open) > 100f, "past standing when the balloon is fired");

		// The balloon: not before it is fired, then packed small, full in FillSeconds, and on its station at the rise's end.
		FultonTuning d = FultonTimingPolicy.Defaults;
		float kit = d.KitDeploySeconds, rise = d.BalloonRiseSeconds;
		const float path = 104f;
		float fire = FultonBalloonLaunch.FireTime(kit);
		AssertEx.False(FultonBalloonLaunch.Evaluate(fire - 0.01f, kit, rise, path).Visible, "in the can until it is fired");
		FultonBalloonPhase first = FultonBalloonLaunch.Evaluate(fire, kit, rise, path);
		AssertEx.True(first.Visible && MathF.Abs(first.Scale - FultonBalloonLaunch.PackedScale) < 1e-4f && first.Climb < 1e-4f, "fired packed small from the mouth");
		AssertEx.True(FultonBalloonLaunch.Evaluate(fire + FultonBalloonLaunch.FillSeconds, kit, rise, path).Scale > 0.999f, "full in about a second");
		AssertEx.True(FultonBalloonLaunch.Evaluate(fire + 0.3f, kit, rise, path).Scale > 0.6f, "most of the way there in a third of a second");
		FultonBalloonPhase end = FultonBalloonLaunch.Evaluate(FultonBalloonLaunch.RiseEndTime(kit, rise), kit, rise, path);
		AssertEx.Near(1f, end.Climb, 1e-5f, "on its station at the end of the rise");
		AssertEx.True(end.Wobble.Length() < 0.5f, "and steady");
		// It leaves the mouth at the mouth's speed, climbs smoothly and never goes back down.
		const float dt = 1f / 240f;
		float speed0 = (FultonBalloonLaunch.Evaluate(fire + dt, kit, rise, path).Climb - first.Climb) * path / dt;
		AssertEx.Near(FultonBalloonLaunch.MuzzleSpeed, speed0, 0.6f, $"out of the mouth at {speed0:0.0} m/s");
		float last = 0f, fastest = 0f;
		for (float t = fire; t <= FultonBalloonLaunch.RiseEndTime(kit, rise) + 0.5f; t += dt)
		{
			float c = FultonBalloonLaunch.Evaluate(t, kit, rise, path).Climb;
			AssertEx.True(c >= last - 1e-6f, $"never back down ({t:0.000}s)");
			fastest = MathF.Max(fastest, (c - last) * path / dt);
			last = c;
		}

		Console.WriteLine($"     the balloon: out of the mouth at {speed0:0.0} m/s, at most {fastest:0} m/s, on station {rise - FultonBalloonLaunch.FireDelay:0.00} s after it is fired");
		AssertEx.True(fastest < 40f, $"no faster than 40 m/s ({fastest:0})");
		foreach (float slope in new[] { 0.2f, 0.56f, 1f, 2f, 2.5f })
		{
			for (float u = 0f; u < 1f; u += 0.01f)
			{
				AssertEx.True(FultonBalloonLaunch.Climb(u + 0.01f, slope) >= FultonBalloonLaunch.Climb(u, slope) - 1e-6f, $"monotonic for a start slope of {slope}");
			}
		}

		// The suit-up still fits between the launch and the brace with the defaults.
		float brace = d.PreCatchSeconds - d.BraceLeadSeconds;
		float earliest = FultonSuitUpPolicy.EarliestStart(kit, rise);
		AssertEx.True(earliest > fire && earliest < fire + 0.5f, $"the suit-up may start just after the launch ({earliest:0.00}s)");
		AssertEx.True(FultonSuitUpPolicy.Fits(earliest, FultonSuitUpPolicy.MinLeadSeconds, brace) &&
		              FultonSuitUpPolicy.LatestStart(brace, 0f) - earliest > 1.5f, $"with time to spare (latest start {FultonSuitUpPolicy.LatestStart(brace, 0f):0.00}s)");
	}

	/// <summary>
	/// The shipped canister: its lid thrown open (as the plugin turns it) hangs clear of the wall (round 22: at the back,
	/// the lid's part turned there in the payload; the clips: FultonRound22Tests).
	/// </summary>
	[RegressionTest]
	private static void TheShippedCanisterOpensClearOfItsWall()
	{
		using JsonDocument payload = Payload();
		JsonElement assets = payload.RootElement.GetProperty("assets");
		JsonElement kit = assets.GetProperty("Kit");
		// The lid, closed and open: its skirt clear of the rim's lip (radius 0.216), then hung open clear of the wall.
		(Vector3 hinge, Quaternion closed, Vector3[] lid) = Part(kit, "Lid");
		float skirt = lid.Select(p => hinge + Vector3.Transform(p, closed)).Where(p => p.Y < KitRim - 0.003f).Min(p => Horizontal(p));
		AssertEx.True(skirt > 0.217f, $"the closed lid's skirt clears the rim ({skirt:0.0000} m)");
		Quaternion opened = closed * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 253f * Deg);
		float clear = lid.Select(p => hinge + Vector3.Transform(p, opened)).Where(p => p.Y < KitRim - 0.005f).Min(p => Horizontal(p) - KitRadius - Hoop(p.Y));
		float lowest = lid.Select(p => hinge + Vector3.Transform(p, opened)).Min(p => p.Y);
		Console.WriteLine($"     the lid hung open: {clear * 1000f:0} mm off the wall at its closest, down to {lowest:0.00} m");
		AssertEx.True(clear > 0.004f && clear < 0.05f, $"hung against the wall, not through it ({clear * 1000f:0} mm)");
		AssertEx.True(lowest > 0.12f && lowest < 0.3f, $"down the side ({lowest:0.00} m)");
		float back = lid.Select(p => hinge + Vector3.Transform(p, opened)).Where(p => p.Y < KitRim - 0.005f).Average(p => p.X);
		AssertEx.True(back > KitRadius, $"down the back (round 22: {back:0.00} m out on +X)");
	}

	/// <summary>The shipped balloon is the size the plugin places, lights and clears it for.</summary>
	[RegressionTest]
	private static void TheShippedBalloonIsTheCompactTeardrop()
	{
		using JsonDocument payload = Payload();
		JsonElement balloon = payload.RootElement.GetProperty("assets").GetProperty("Balloon");
		(Vector3 _, Quaternion _, Vector3[] body) = Part(balloon, "Body");
		float top = body.Max(p => p.Y);
		float across = body.Max(p => MathF.Abs(p.X)) * 2f;
		Console.WriteLine($"     the balloon: {across:0.00} m across, its valve's top {top:0.00} m above its middle");
		AssertEx.Near(2.76f, across, 0.05f, "2.76 m across");
		AssertEx.True(top > 1.4f && top < 1.48f, $"its crown 1.4 m over its middle, the valve on it ({top:0.00} m)");
		AssertEx.Near(-1.78f, Anchor(balloon, "LineAttach", out _).Y, 1e-3f, "the line's ring 1.78 m under its middle");
		AssertEx.Near(1.4f, FultonGoAroundPlanner.BalloonRadius, 1e-6f, "the go-around clears its crown");

		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("public const float Diameter = 2.76f;", props);
		AssertEx.Contains("public const float CrownAbove = 1.4f;", props);
		AssertEx.Contains("public const float AuthoredRingBelowCentre = 1.78f;", props);
		string builder = Read("extras/fulton-assets/build_fulton_assets.py");
		AssertEx.Contains("BALLOON_RING = (0.0, 0.0, -1.78)", builder);
		AssertEx.Contains("BALLOON_CROWN_Z = 1.4", builder);
		// It swells from its ring: the ring stays on the line while the envelope fills above it.
		AssertEx.Contains("_body.localPosition = _lineAttachLocal * (1f - s);", props);
		AssertEx.False(props.Contains("FultonEnvelopeMesh"), "the dirigible's reshaping is gone");
	}

	/// <summary>The plugin runs the launch, the clip-in and the lanyard as the policy and the props have them.</summary>
	[RegressionTest]
	private static void TheSequenceLaunchesTheCanisterAndClipsInFromIt()
	{
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string launch = Between(sequence, "private void TickLaunch(float launch)", "private void PlaceRisingBalloon()");
		AssertEx.Contains("_kit.ShowLaunch(_clock - launch);", launch);
		AssertEx.Contains("FultonSounds.Play(_kit.Root, FultonSounds.Launch, 1f, 2.5f, 140f);", launch);
		// Round 23: over the kit's opening, or from the arming after the player's pull (the end of the same hiss).
		AssertEx.Contains("float hissSeconds = pulled ? FultonLaunchPull.HissSeconds : FultonAudioMath.HissSeconds;", launch);
		AssertEx.Contains("_clock >= launch - hissSeconds", launch, "the charge hisses up to the launch");
		AssertEx.Contains("FultonLaunchPuff.Create(_kit.BalloonStow,", launch);
		AssertEx.Contains("_clock >= FultonBalloonLaunch.FireTime(launch)", launch, "fired from the launch as it is (round 23: after the pull)");
		string rising = Between(sequence, "private void PlaceRisingBalloon()", "private void EnsureBalloonLights()");
		AssertEx.Contains("FultonBalloonLaunch.Evaluate(_clock, LaunchTime(), _tuning.BalloonRiseSeconds, _launchPathMeters);", rising);
		AssertEx.Contains("_balloon.SetScale(phase.Scale);", rising);
		AssertEx.Contains("_balloon.Place(ring - rotation * _balloon.DeployedRingLocal, rotation);", rising);
		string brace = Between(sequence, "private void BeginBrace()", "private bool IsPaymentPresent()");
		AssertBefore(brace, "_kit.TryTakeClip(_site.KitPosition, out Vector3 rest, out Quaternion restRotation)",
			"_clipIn = new FultonClipIn(_player, _harness, rest, restRotation, FultonSettings.ClipInCamera?.Value ?? true);");
		AssertBefore(sequence, "_tail = new FultonLineTailProp(_kit.TakeSpares(_site.KitPosition));", "Callout(cargo ? \"Hook-up! Cargo's on the line.\" : \"Hook-up! We have you.\");");
		string draw = Between(sequence, "private void DrawLine(float dt)", "private void TickLights()");
		AssertEx.Contains("FultonLifecycle.IsPreCatch(_lifecycle.Phase);", draw, "the lanyard until the catch");
		AssertEx.Contains("DrawLanyard(lanyard, dt);", draw);
		AssertEx.Contains("_lanyard.Draw(_harness.LineAttach, _kit.LineOrigin, LanyardSlack, Vector3.zero, dt);", sequence);
		AssertEx.Contains("_lanyard?.Dispose();", Between(sequence, "private void DisposeProps()", "}\n"));

		string item = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonKitItem.cs");
		AssertEx.False(item.Contains("StowForItem"), "round 21: the kit as an item shows its clips on the tube, as the opened kit has them");
		string clipIn = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonClipIn.cs");
		AssertEx.Contains("Quaternion.Slerp(_fromRotation, along, Mathf.SmoothStep(0f, 1f, travel / TurnOntoLineBy))", clipIn, "it turns onto its lanyard as it rises");
		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("_lid.localRotation = _lidClosed * Quaternion.Euler(degrees, 0f, 0f);", props);
		AssertEx.Contains("root.localScale = Squash(FultonDonning.PackedSquash);", props, "the harness folded up in the canister");

		string docs = Read("docs/fulton-skyhook.md");
		AssertEx.Contains("- **The launch (round 20):**", docs);
		AssertEx.Contains("| Balloon rise seconds | 4 |", docs);
		AssertEx.Contains("| Aircraft approach seconds | 10 |", docs);
	}

	private static float Horizontal(Vector3 p) => MathF.Sqrt(p.X * p.X + p.Z * p.Z);

	/// <summary>The rolling hoops stand 8 mm proud of the wall at their heights (KIT_HOOPS).</summary>
	private static float Hoop(float y) => MathF.Abs(y - 0.16f) < 0.012f || MathF.Abs(y - 0.46f) < 0.012f ? 0.008f : 0f;

	private static JsonDocument Payload() => JsonDocument.Parse(File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot,
		PayloadPath.Replace('/', Path.DirectorySeparatorChar))));

	private static (Vector3 Position, Quaternion Rotation, Vector3[] Points) Part(JsonElement asset, string name)
	{
		JsonElement part = asset.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);
		float[] pos = part.GetProperty("position").EnumerateArray().Select(e => e.GetSingle()).ToArray();
		float[] rot = part.GetProperty("rotation").EnumerateArray().Select(e => e.GetSingle()).ToArray();
		float[] p = part.GetProperty("mesh").GetProperty("positions").EnumerateArray().Select(e => e.GetSingle()).ToArray();
		var points = new Vector3[p.Length / 3];
		for (int i = 0; i < points.Length; i++)
		{
			points[i] = new Vector3(p[3 * i], p[3 * i + 1], p[3 * i + 2]);
		}

		return (new Vector3(pos[0], pos[1], pos[2]), new Quaternion(rot[0], rot[1], rot[2], rot[3]), points);
	}

	private static Vector3 Anchor(JsonElement asset, string name, out Quaternion rotation)
	{
		JsonElement a = asset.GetProperty("anchors").GetProperty(name);
		float[] pos = a.GetProperty("position").EnumerateArray().Select(e => e.GetSingle()).ToArray();
		float[] rot = a.GetProperty("rotation").EnumerateArray().Select(e => e.GetSingle()).ToArray();
		rotation = new Quaternion(rot[0], rot[1], rot[2], rot[3]);
		return new Vector3(pos[0], pos[1], pos[2]);
	}

	private static void AssertBefore(string text, string first, string second)
	{
		int a = text.IndexOf(first, StringComparison.Ordinal);
		int b = text.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0 && b > a, $"'{first}' comes before '{second}'");
	}

	private static string Between(string text, string from, string to)
	{
		int a = text.IndexOf(from, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {from}");
		int b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
		return b > a ? text.Substring(a, b - a) : text.Substring(a);
	}

	private static string Read(string relative) =>
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
}
