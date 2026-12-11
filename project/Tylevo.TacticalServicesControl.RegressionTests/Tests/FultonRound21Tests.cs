using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.Json;

namespace Tylevo.TacticalServicesControl.RegressionTests.Tests;

/// <summary>
/// Round 21 (2026-10-25, "the hooks cant all grab everyone at the same time, it would need to deploy one and then the
/// others follow"): the clips are spliced into the line one after another. At the snatch the line takes the player
/// first and its tail pays out of the kit after them, each of the other clips coming off the can in turn as its splice
/// leaves it; then the tail hangs and streams below the player for the ride. (Round 22 puts a clip on each side of the
/// can: FultonRound22Tests.)
/// </summary>
internal static class FultonRound21Tests
{
	/// <summary>
	/// Where the line leaves the kit from the brace spot: the kit where FultonSiteValidator first puts it, (0.75, 0, -0.3)
	/// in the site frame, turned as FultonSequence turns it, its fairlead on the back of the rim (round 22).
	/// </summary>
	private static readonly Vector3 GuideFromSpot = new(0.75f, 0.626f, -0.489f);

	/// <summary>
	/// The default ride's snatch, the player lifted as the flight plan lifts them, the tube on either side of them and
	/// ahead or behind: the tail is out of the tube to the span at once, the clips come off in their order at their
	/// splices (top to bottom, never two in one frame), and the end follows the last.
	/// </summary>
	[RegressionTest]
	private static void TheTailPaysOutAfterThePlayerOneClipAtATime()
	{
		FultonFlightPlan plan = FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults);
		Vector3 start = plan.Evaluate(0f).Harness;
		AssertEx.Equal(3, FultonLineTail.ClipAt.Length);
		for (int k = 0; k < 3; k++)
		{
			AssertEx.Equal(3 * (k + 1), FultonLineTail.ClipIndex(k), "spliced every 1.5 m");
		}

		const float dt = 1f / 60f;
		foreach (float yaw in new[] { 0f, 90f, 180f, 270f })
		{
			Quaternion turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180f);
			Vector3 ground = new(start.X, 0f, start.Z);
			Vector3 guide = ground + Vector3.Transform(GuideFromSpot, turn);
			var tail = new FultonLineTail();
			var outAt = new float[] { -1f, -1f, -1f };
			float freeAt = -1f;
			float spanAtCatch = Vector3.Distance(start, guide);
			for (float t = 0f; t < 6f; t += dt)
			{
				Vector3 top = plan.Evaluate(t).Harness;
				float span = Vector3.Distance(top, guide);
				tail.Step(top, guide, Vector3.Zero, dt, 0f);
				if (t == 0f)
				{
					AssertEx.True(tail.IsOut(0) && tail.IsOut(1) && !tail.IsOut(3), $"out of the tube to the span at once ({spanAtCatch:0.00} m), the clips still on the can");
				}

				for (int k = 0; k < 3; k++)
				{
					bool isOut = tail.IsOut(FultonLineTail.ClipIndex(k));
					if (isOut && outAt[k] < 0f)
					{
						outAt[k] = t;
						AssertEx.True(span >= FultonLineTail.ClipAt[k] - 1e-3f, $"clip {k + 2} leaves the tube when its splice does ({span:0.00} m out)");
					}
				}

				if (tail.IsFree && freeAt < 0f)
				{
					freeAt = t;
				}

				for (int i = 0; i < FultonLineTail.PointCount; i++)
				{
					Vector3 p = tail.Point(i);
					AssertEx.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z), "no NaN");
				}
			}

			AssertEx.True(outAt[0] > 0f && outAt[1] > outAt[0] + dt * 0.5f && outAt[2] > outAt[1] + dt * 0.5f && freeAt >= outAt[2],
				$"the clips come off top to bottom, one at a time, then the end ({outAt[0]:0.000}, {outAt[1]:0.000}, {outAt[2]:0.000}, end {freeAt:0.000} s)");
			float taut = plan.TautTime;
			Console.WriteLine($"     the kit {yaw:0} degrees round: the line taut at {taut:0.00} s after the catch; clips off at " +
			                  $"{outAt[0]:0.00}, {outAt[1]:0.00}, {outAt[2]:0.00} s, the end out at {freeAt:0.00} s");
			AssertEx.True(outAt[0] >= taut - 1e-3f, "nothing comes off before the line lifts the player");
			AssertEx.True(freeAt - taut < 1.5f, "all out within the snatch");
		}
	}

	/// <summary>
	/// Once out the tail is 5 m of line in 0.5 m segments: it hangs straight under a still player, rests on the ground
	/// rather than through it, and streams back and a little down at the tow's speed, in wind or not.
	/// </summary>
	[RegressionTest]
	private static void TheTailHangsAndStreamsBelowThePlayer()
	{
		const float dt = 1f / 60f;
		// Hanging: paid out by a lift to 10 m, then held there.
		FultonLineTail hang = PaidOut(new Vector3(0f, 10f, 0f), out Vector3 guide);
		for (float t = 0f; t < 6f; t += dt)
		{
			hang.Step(new Vector3(0f, 10f, 0f), guide, Vector3.Zero, dt, 0f);
		}

		AssertSegments(hang, "hanging");
		Vector3 end = hang.Point(FultonLineTail.Segments);
		AssertEx.True(10f - end.Y > 4.9f && Horizontal(end) < 0.15f, $"straight down under the player ({end})");

		// On the ground: held 3 m up, the rest of it lies on the ground.
		FultonLineTail low = PaidOut(new Vector3(0f, 6f, 0f), out guide);
		for (float t = 0f; t < 8f; t += dt)
		{
			low.Step(new Vector3(0f, MathF.Max(3f, 6f - t), 0f), guide, Vector3.Zero, dt, 0f);
			for (int i = 0; i < FultonLineTail.PointCount; i++)
			{
				AssertEx.True(low.Point(i).Y >= -1e-4f, $"never through the ground ({low.Point(i)})");
			}
		}

		AssertEx.True(low.Point(FultonLineTail.Segments).Y < 0.05f, "its end lies on the ground");

		// Towed: at 52 m/s level, it streams back and a little below.
		foreach (Vector3 wind in new[] { Vector3.Zero, new Vector3(6f, 0f, -3f) })
		{
			FultonLineTail tow = PaidOut(new Vector3(0f, 100f, 0f), out guide);
			Vector3 top = new(0f, 100f, 0f);
			var velocity = new Vector3(0f, 0f, 52f);
			for (float t = 0f; t < 5f; t += dt)
			{
				top += velocity * dt;
				tow.Step(top, guide, wind, dt, 0f);
			}

			AssertSegments(tow, $"towed (wind {wind})");
			Vector3 back = tow.Point(FultonLineTail.Segments) - top;
			float below = MathF.Atan2(-back.Y, -back.Z) * 180f / MathF.PI;
			Console.WriteLine($"     towed at 52 m/s, wind {wind}: its end {-back.Z:0.00} m behind, {below:0.0} degrees down, {back.X:0.00} m aside");
			AssertEx.True(-back.Z > 4.6f, $"streaming back ({back})");
			AssertEx.True(below > 2f && below < 25f, $"a little below level ({below:0.0} degrees)");
		}
	}

	/// <summary>Towed with the body streaming back from the ring, the tail goes round the torso and the legs, not through them.</summary>
	[RegressionTest]
	private static void TheTailDrapesRoundTheBody()
	{
		const float dt = 1f / 60f;
		FultonLineTail tail = PaidOut(new Vector3(0f, 100f, 0f), out Vector3 guide);
		Vector3 top = new(0f, 100f, 0f);
		var velocity = new Vector3(0f, 0f, 52f);
		// The ring on the chest's front, the body hanging back and down from it: Spine3 0.25 m behind the ring.
		Vector3 chest = new(0f, -0.05f, -0.25f), pelvis = new(0f, -0.45f, -0.75f), feet = new(0f, -1.1f, -1.5f);
		AssertEx.True(Distance(Vector3.Zero, chest, pelvis) > FultonLineTail.TorsoRadius, "the ring is outside the torso");
		float worst = float.MaxValue;
		for (float t = 0f; t < 4f; t += dt)
		{
			top += velocity * dt;
			tail.SetBody(top + chest, top + pelvis, top + feet);
			tail.Step(top, guide, Vector3.Zero, dt, 0f);
			if (t > 0.5f)
			{
				for (int i = 1; i < FultonLineTail.PointCount; i++)
				{
					Vector3 p = tail.Point(i);
					float inTorso = Distance(p, top + chest, top + pelvis) - FultonLineTail.TorsoRadius;
					float inLegs = Distance(p, top + pelvis, top + feet) - FultonLineTail.LegsRadius;
					worst = MathF.Min(worst, MathF.Min(inTorso, inLegs));
				}
			}
		}

		Console.WriteLine($"     draped round the body: at worst {worst * 1000f:0} mm off its surface");
		AssertEx.True(worst > -0.01f, $"never through the body ({worst * 1000f:0} mm)");
		AssertEx.True(-(tail.Point(FultonLineTail.Segments) - top).Z > 4f, "and still streaming back");
	}

	/// <summary>The plugin pays the tail out at the snatch and tears it down with the ride, as the props have it.</summary>
	[RegressionTest]
	private static void TheSequencePaysTheTailOutAtTheSnatch()
	{
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("if (!cargo && _kit != null && _tail == null)", sequence, "a cargo line runs from the bag: the can keeps its clips");
		AssertEx.Contains("_tail = new FultonLineTailProp(_kit.TakeSpares(_site.KitPosition));", sequence, "the clips on the other three sides");
		AssertEx.False(sequence.Contains("ReleaseLine"), "round 20's master link is gone");
		string draw = Between(sequence, "private void DrawLine(float dt)", "private void TickLights()");
		AssertEx.Contains("TickTail(lower.Value, dt);", draw);
		AssertEx.Contains("if (!FultonLifecycle.IsPreCatch(_lifecycle.Phase))", draw, "only from the snatch");
		AssertEx.Equal(2, draw.Split("_tail?.Hide();").Length - 1, "hidden with the line");
		string tick = Between(sequence, "private void TickTail(Vector3 top, float dt)", "private void TickLaunch(float launch)");
		AssertEx.Contains("_tail.Tick(top, _kit.LineOrigin, wind, _kit.Position.y, dt);", tick);
		AssertEx.Contains("_tail.SetBody(chest.position, pelvis.position, feet);", tick);
		AssertEx.Contains("TSC Fulton line tail out of the kit", tick);
		AssertEx.Contains("_tail?.Dispose();", Between(sequence, "private void DisposeProps()", "}\n"));

		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("public Transform[] TakeSpares(Vector3 player)", props);
		AssertEx.False(props.Contains("StowForItem") || props.Contains("ClipsDegrees") || props.Contains("_clipsHanging"), "no clip swing, nothing hidden for the item");
		AssertEx.False(Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonBalloonDeployment.cs").Contains("Clips"), "the launch leaves the clips alone");
		string prop = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonLineTailProp.cs");
		AssertEx.Contains("clip.SetParent(_root.transform, worldPositionStays: true);", prop, "taken off the can where they hang");
		AssertEx.Contains("Vector3 path = u * u * _parkedPosition[k] + 2f * u * yank * over + yank * yank * splice;", prop, "up over the rim, then in to the line");
		AssertEx.Contains("Quaternion.FromToRotation(Vector3.down, along) * _parkedRotation[k]", prop, "each hangs down the line from its splice");
		AssertEx.Contains("_line.DrawPolyline(_drawn, count);", prop);

		string docs = Read("docs/fulton-skyhook.md");
		AssertEx.Contains("- **A clip on each side (round 22):**", docs);
	}

	private static FultonLineTail PaidOut(Vector3 to, out Vector3 guide)
	{
		guide = new Vector3(0.3f, 0.667f, 0f);
		var tail = new FultonLineTail();
		const float dt = 1f / 60f;
		for (float t = 0f; t <= 1f; t += dt)
		{
			tail.Step(Vector3.Lerp(guide + new Vector3(-0.3f, 0.7f, 0f), to, t), guide, Vector3.Zero, dt, 0f);
		}

		AssertEx.True(tail.IsFree, "paid out");
		return tail;
	}

	private static void AssertSegments(FultonLineTail tail, string what)
	{
		for (int i = 1; i < FultonLineTail.PointCount; i++)
		{
			float length = Vector3.Distance(tail.Point(i - 1), tail.Point(i));
			AssertEx.Near(FultonLineTail.SegmentLength, length, 0.01f, $"{what}: segment {i} keeps its length");
		}
	}

	private static float Horizontal(Vector3 p) => MathF.Sqrt(p.X * p.X + p.Z * p.Z);

	private static float Distance(Vector3 p, Vector3 a, Vector3 b)
	{
		Vector3 axis = b - a;
		float t = Math.Clamp(Vector3.Dot(p - a, axis) / axis.LengthSquared(), 0f, 1f);
		return Vector3.Distance(p, a + axis * t);
	}

	private static Vector3 Anchor(JsonElement asset, string name)
	{
		float[] pos = asset.GetProperty("anchors").GetProperty(name).GetProperty("position").EnumerateArray().Select(e => e.GetSingle()).ToArray();
		return new Vector3(pos[0], pos[1], pos[2]);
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
