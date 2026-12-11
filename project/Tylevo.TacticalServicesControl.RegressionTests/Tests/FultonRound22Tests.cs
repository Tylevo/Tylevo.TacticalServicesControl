using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.Json;

namespace Tylevo.TacticalServicesControl.RegressionTests.Tests;

/// <summary>
/// Round 22 (2026-10-25, "a clip on each side like the video so u can stand around it and not in the same spot"): a
/// clip on each of the can's four sides, at its diagonals. You take the one on the side you brace at; the other three
/// come off one after another at the snatch, on round the can from yours. The lid is hinged at the back, so that open
/// it hangs between the two back clips, and the line leaves through a fairlead on the back of the rim.
/// </summary>
internal static class FultonRound22Tests
{
	private const string PayloadPath = "project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/fulton_props.json";
	private const float KitRadius = 0.21f;
	private const float KitRim = 0.62f;
	private const float Deg = MathF.PI / 180f;
	private static readonly float[] Angles = { 45f, 135f, 225f, 315f };

	/// <summary>
	/// Standing at any side you get that side's clip; at the brace points the plugin uses (the kit's three places
	/// beside the brace point, FultonSiteValidator, turned as FultonSequence turns it) and at the suit-up's spot that is
	/// always one of the two front clips; the other three come off once each, on round the can.
	/// </summary>
	[RegressionTest]
	private static void YouTakeTheClipOnYourSide()
	{
		Vector3?[] rests = Rests();
		for (int k = 0; k < 4; k++)
		{
			float a = Angles[k] * Deg;
			var standing = new Vector3(0.8f * MathF.Cos(a), 0f, 0.8f * MathF.Sin(a));
			AssertEx.Equal(k, FultonKitClips.Nearest(rests, standing), $"standing at the {Angles[k]:0} degree side");
			int[] spares = FultonKitClips.Spares(k);
			AssertEx.Equal(3, spares.Distinct().Count(), "three others");
			AssertEx.False(spares.Contains(k), "not yours");
			for (int i = 0; i < 3; i++)
			{
				AssertEx.Equal((k + i + 1) % 4, spares[i], "on round the can");
			}
		}

		// The kit's places beside the brace point, as the player stands at the brace (in the kit's frame), and the suit-up's spot.
		foreach ((string where, Vector3 player) in new[]
		         {
			         ("the first place", BraceInKit(new Vector3(0.75f, 0f, -0.3f))), ("the second", BraceInKit(new Vector3(-0.75f, 0f, -0.3f))),
			         ("the third", BraceInKit(new Vector3(0f, 0f, -0.85f))), ("the suit-up's spot", FultonDonning.SpotInKit)
		         })
		{
			int mine = FultonKitClips.Nearest(rests, player);
			Console.WriteLine($"     braced with the kit at {where}: you take clip {mine + 1}, the others come off in the order {string.Join(", ", FultonKitClips.Spares(mine).Select(k => k + 1))}");
			AssertEx.True(mine == 1 || mine == 2, $"a front clip, on the side you stand ({where}: clip {mine + 1})");
		}

		AssertEx.Equal(-1, FultonKitClips.Nearest(new Vector3?[4], Vector3.Zero), "the placeholder kit has none");
	}

	/// <summary>
	/// The shipped canister: four clips 90 degrees apart at its diagonals, each hanging against the wall under the closed
	/// lid's skirt on a lead over the rim, and each where the clip-in takes the harness's carabiner from; the line's
	/// fairlead inside the back of the rim, clear of the packed balloon; the lid hinged at the back, and hung open it
	/// never touches a clip, nor does it on its way.
	/// </summary>
	[RegressionTest]
	private static void TheShippedKitHasAClipOnEachSide()
	{
		using JsonDocument payload = Payload();
		JsonElement assets = payload.RootElement.GetProperty("assets");
		JsonElement kit = assets.GetProperty("Kit");
		string[] parts = kit.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("name").GetString() ?? "").ToArray();
		AssertEx.True(!parts.Contains("ClipMine") && !parts.Contains("Clips"), "rounds 20 and 21's clips are gone");
		(Vector3 _, Quaternion _, Vector3[] harnessClip) = Part(assets.GetProperty("Harness"), "Clip");
		for (int k = 0; k < 4; k++)
		{
			string name = $"Clip{k + 1}";
			Vector3 rest = Anchor(kit, $"ClipRest{k + 1}", out Quaternion restTurn);
			float angle = MathF.Atan2(rest.Z, rest.X) / Deg;
			angle = angle < 0f ? angle + 360f : angle;
			AssertEx.Near(Angles[k], angle, 0.5f, $"{name} at its diagonal");
			AssertEx.True(Horizontal(rest) > KitRadius + 0.01f && rest.Y > 0.4f && rest.Y < KitRim - 0.1f, $"{name}'s rest outside the wall under the rim ({rest})");
			(Vector3 origin, Quaternion turn, Vector3[] points) = Part(kit, name);
			AssertEx.True(MathF.Abs(turn.W) > 0.99999f, $"{name} is not turned in its own frame");
			AssertEx.Near(KitRim + 0.0035f, origin.Y, 0.003f, $"{name} pivots where its lead goes over the rim");
			Vector3[] world = points.Select(p => origin + p).ToArray();
			// Under the closed lid's skirt (radius 0.2195 down to 0.60), and in the can only where the lead goes over the rim.
			int underLid = world.Count(p => Horizontal(p) > 0.2205f && p.Y > KitRim - 0.02f);
			int inCan = world.Count(p => Horizontal(p) < KitRadius && p.Y < KitRim - 0.02f);
			AssertEx.Equal(0, underLid, $"{name} clear of the closed lid's skirt");
			AssertEx.Equal(0, inCan, $"{name} only over the rim, not through the wall");
			AssertEx.True(world.Min(p => p.Y) < KitRim - 0.15f, $"{name} hangs down the wall");
			// The harness's carabiner placed at the rest is the one hanging there.
			float worst = 0f;
			foreach (Vector3 p in harnessClip)
			{
				Vector3 placed = rest + Vector3.Transform(p, restTurn);
				worst = MathF.Max(worst, world.Min(q => Vector3.Distance(q, placed)));
			}

			AssertEx.True(worst < 0.002f, $"the clip-in takes {name}'s carabiner from where it hangs ({worst * 1000f:0.0} mm)");
		}

		Vector3 exit = Anchor(kit, "LineOrigin", out _);
		AssertEx.True(exit.X > 0.15f && MathF.Abs(exit.Z) < 0.005f && exit.Y > KitRim - 0.01f && exit.Y < KitRim + 0.012f && Horizontal(exit) < KitRadius,
			$"the line leaves inside the back of the rim ({exit})");
		AssertEx.True(Horizontal(exit) > FultonBalloonLaunch.PackedScale * 1.38f + 0.01f, "clear of the packed balloon on its way out");

		// The lid, hinged at the back: as the plugin swings it, it never comes within 3 mm of a clip, and hangs clear of them.
		(Vector3 hinge, Quaternion closed, Vector3[] lid) = Part(kit, "Lid");
		AssertEx.True(hinge.X > KitRadius && MathF.Abs(hinge.Z) < 0.005f && hinge.Y > KitRim, $"hinged at the back ({hinge})");
		Vector3[] sampled = lid.Where((_, i) => i % 3 == 0).ToArray();
		var clips = new List<Vector3>();
		foreach (string name in new[] { "Clip1", "Clip4" })
		{
			(Vector3 origin, Quaternion _, Vector3[] points) = Part(kit, name);
			clips.AddRange(points.Where((_, i) => i % 2 == 0).Select(p => origin + p));
		}

		float nearest = float.MaxValue, hung = float.MaxValue;
		for (float degrees = 0f; degrees <= FultonKitPropLidOpenDegrees + 0.01f; degrees += 3f)
		{
			Quaternion swing = closed * Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * Deg);
			Vector3[] at = sampled.Select(p => hinge + Vector3.Transform(p, swing)).ToArray();
			float d = clips.Min(c => at.Min(p => Vector3.DistanceSquared(p, c)));
			nearest = MathF.Min(nearest, d);
			if (degrees + 3f > FultonKitPropLidOpenDegrees)
			{
				hung = d;
			}
		}

		Console.WriteLine($"     the lid swinging open at the back: at its closest {MathF.Sqrt(nearest) * 1000f:0} mm from the back clips, hung open {MathF.Sqrt(hung) * 1000f:0} mm");
		AssertEx.True(MathF.Sqrt(nearest) > 0.003f, "the lid never touches a clip");
	}

	/// <summary>The plugin takes the clip on your side at the brace and hands the other three to the tail, as the props have it.</summary>
	[RegressionTest]
	private static void TheSequenceTakesTheClipOnYourSide()
	{
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("if (_kit.TryTakeClip(_site.KitPosition, out Vector3 rest, out Quaternion restRotation))", sequence, "the one nearest the brace point");
		AssertEx.Contains("TSC Fulton clip-in: the clip on side {_kit.PlayerClipSide} of the kit", sequence);
		AssertEx.Contains("_tail = new FultonLineTailProp(_kit.TakeSpares(_site.KitPosition));", sequence);
		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("public static readonly string[] ClipParts = { \"Clip1\", \"Clip2\", \"Clip3\", \"Clip4\" };", props);
		AssertEx.Contains("_clipRests[k] = authored.Anchor($\"ClipRest{k + 1}\");", props);
		AssertEx.Contains("return FultonKitClips.Nearest(rests, new System.Numerics.Vector3(player.x, player.y, player.z));", props);
		AssertEx.Contains("int[] order = FultonKitClips.Spares(mine);", props);
		AssertEx.Contains($"public const float LidOpenDegrees = {FultonKitPropLidOpenDegrees:0}f;", props);
		AssertEx.Contains("_lid.localRotation = _lidClosed * Quaternion.Euler(degrees, 0f, 0f);", props, "the lid swings about its own pin, turned to the back in the payload");
		string builder = Read("extras/fulton-assets/build_fulton_assets.py");
		AssertEx.Contains("KIT_CLIP_ANGLES = (45.0, 135.0, 225.0, 315.0)", builder);
		AssertEx.Contains("KIT_LID_TURN = -90.0", builder);
		AssertEx.Contains("lid.rotation_euler = (-math.radians(KIT_LID_OPEN_DEGREES) if open_ else 0.0, 0.0, math.radians(KIT_LID_TURN))", builder, "baked open as the plugin swings it");
		string docs = Read("docs/fulton-skyhook.md");
		AssertEx.Contains("- **A clip on each side (round 22):**", docs);
	}

	private const float FultonKitPropLidOpenDegrees = 253f;

	/// <summary>Where the player braces, in the kit's frame, with the kit at <paramref name="offset"/> from the brace point (site frame) turned 90 degrees.</summary>
	private static Vector3 BraceInKit(Vector3 offset) => Vector3.Transform(-offset, Quaternion.Conjugate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f)));

	private static Vector3?[] Rests()
	{
		using JsonDocument payload = Payload();
		JsonElement k = payload.RootElement.GetProperty("assets").GetProperty("Kit");
		var rests = new Vector3?[4];
		for (int i = 0; i < 4; i++)
		{
			rests[i] = Anchor(k, $"ClipRest{i + 1}", out _);
		}

		return rests;
	}

	private static float Horizontal(Vector3 p) => MathF.Sqrt(p.X * p.X + p.Z * p.Z);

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

	private static string Read(string relative) =>
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
}
