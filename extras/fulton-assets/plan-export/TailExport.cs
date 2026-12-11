using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

/// <summary>
/// --tail &lt;out.json&gt; --payload &lt;fulton_props.json&gt;: round 21's line tail (FultonLineTail) from the catch through the tow
/// for preview_tail.py, as the plugin runs it: the kit where FultonSiteValidator puts it beside the brace point (its
/// first offset, turned as FultonSequence turns it), the tail paying out of its tube from the chest ring as the body on
/// the line (FultonDangle) has it, draped round that body, and the teammates' clips placed as FultonLineTailProp places
/// them (mirrored here: the yank off the can, hung down the line from the splice, the flutter). Site frame, Unity axes.
/// </summary>
internal static class TailExport
{
	/// <summary>FultonSiteValidator's first kit offset from the brace point, and the kit's turn (FultonSequence: heading + 90).</summary>
	private static readonly Vector3 KitOffset = new(0.75f, 0f, -0.3f);
	private static readonly Quaternion KitTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
	private const float OverRim = 0.3f;  // FultonLineTailProp.OverRim

	public static void Write(string path, string payloadPath, FultonFlightPlan plan, FultonDanglePlan dangle, float seconds, float fps)
	{
		using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(payloadPath));
		JsonElement kit = payload.RootElement.GetProperty("assets").GetProperty("Kit");
		Vector3 guide = KitOffset + Vector3.Transform(Vec(kit.GetProperty("anchors").GetProperty("LineOrigin").GetProperty("position")), KitTurn);
		// Round 22: a clip on each side; the player takes the one nearest the brace point (the origin), the other three
		// come off in order on round the can (FultonKitProp.TryTakeClip, TakeSpares).
		var rests = new Vector3?[FultonKitClips.Count];
		for (int k = 0; k < FultonKitClips.Count; k++)
		{
			rests[k] = KitOffset + Vector3.Transform(Vec(kit.GetProperty("anchors").GetProperty($"ClipRest{k + 1}").GetProperty("position")), KitTurn);
		}

		int mine = FultonKitClips.Nearest(rests, Vector3.Zero);
		int[] spares = FultonKitClips.Spares(mine);
		var parkedPosition = new Vector3[spares.Length];
		var parkedRotation = new Quaternion[spares.Length];
		for (int k = 0; k < spares.Length; k++)
		{
			JsonElement part = kit.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("name").GetString() == $"Clip{spares[k] + 1}");
			parkedPosition[k] = KitOffset + Vector3.Transform(Vec(part.GetProperty("position")), KitTurn);
			parkedRotation[k] = KitTurn * Quat(part.GetProperty("rotation"));
		}

		var tail = new FultonLineTail();
		var outAt = new float[] { -1f, -1f, -1f };
		float allOut = -1f;
		FultonBodyShape shape = FultonBodyShape.Eft;
		var sb = new StringBuilder();
		sb.Append(CultureInfo.InvariantCulture, $"{{\"fps\":{fps},\"kit\":[{KitOffset.X},{KitOffset.Y},{KitOffset.Z}],\"kitTurn\":[{KitTurn.X},{KitTurn.Y},{KitTurn.Z},{KitTurn.W}],");
		sb.Append(CultureInfo.InvariantCulture, $"\"guide\":[{guide.X},{guide.Y},{guide.Z}],\"tautTime\":{dangle.TautTime},\"mine\":\"Clip{mine + 1}\",");
		sb.Append($"\"spares\":[{string.Join(",", spares.Select(k => $"\"Clip{k + 1}\""))}],\"frames\":[");
		float dt = 1f / fps;
		int frames = (int)MathF.Round(seconds * fps);
		for (int f = 0; f <= frames; f++)
		{
			float tau = f * dt;
			FultonDanglePose pose = dangle.Sample(tau);
			Vector3 top = pose.Ring;
			Vector3 chest = top + Vector3.Transform(shape.Chest, pose.Body);
			Vector3 pelvis = top + Vector3.Transform(shape.Pelvis, pose.Body);
			Vector3 head = top + Vector3.Transform(shape.Head, pose.Body);
			Vector3 feet = (pose.Joints[(int)FultonDangleJoint.AnkleLeft] + pose.Joints[(int)FultonDangleJoint.AnkleRight]) * 0.5f;
			tail.SetBody(chest, pelvis, feet);
			tail.Step(top, guide, Vector3.Zero, f == 0 ? 0f : dt, 0f);
			if (tail.IsFree && allOut < 0f)
			{
				allOut = tau;
			}

			Vector3 upper = plan.Evaluate(tau).AircraftCatchPoint;
			sb.Append(f > 0 ? "," : "");
			sb.Append(CultureInfo.InvariantCulture, $"{{\"t\":{tau:0.####},\"free\":{(tail.IsFree ? 1 : 0)},\"paidOut\":{tail.PaidOut:0.###},");
			sb.Append($"\"top\":{V(top)},\"upper\":{V(upper)},\"chest\":{V(chest)},\"pelvis\":{V(pelvis)},\"head\":{V(head)},\"feet\":{V(feet)},\"points\":[");
			for (int i = 0; i < FultonLineTail.PointCount; i++)
			{
				sb.Append(i > 0 ? "," : "").Append(V(tail.Point(i)));
			}

			sb.Append("],\"clips\":[");
			for (int k = 0; k < spares.Length; k++)
			{
				int index = FultonLineTail.ClipIndex(k);
				Vector3 position = parkedPosition[k];
				Quaternion rotation = parkedRotation[k];
				if (tail.IsOut(index))
				{
					if (outAt[k] < 0f)
					{
						outAt[k] = tau;
					}

					// As FultonLineTailProp.PlaceClip.
					float yank = SmoothStep(Math.Clamp((tau - outAt[k]) / FultonLineTailPropMirror.YankSeconds, 0f, 1f));
					Vector3 splice = tail.Point(index);
					Vector3 along = tail.Along(index);
					float flutter = 25f * MathF.Sin(9f * tau + 2.1f * k) * yank;
					Quaternion onLine = Quaternion.CreateFromAxisAngle(along, flutter * MathF.PI / 180f) * FromTo(-Vector3.UnitY, along) * parkedRotation[k];
					Vector3 over = parkedPosition[k] + Vector3.UnitY * OverRim;
					float u = 1f - yank;
					position = u * u * parkedPosition[k] + 2f * u * yank * over + yank * yank * splice;
					rotation = Quaternion.Slerp(parkedRotation[k], onLine, yank);
				}

				sb.Append(k > 0 ? "," : "").Append(CultureInfo.InvariantCulture,
					$"[{position.X:0.####},{position.Y:0.####},{position.Z:0.####},{rotation.X:0.#####},{rotation.Y:0.#####},{rotation.Z:0.#####},{rotation.W:0.#####}]");
			}

			sb.Append("]}");
		}

		sb.Append(CultureInfo.InvariantCulture, $"],\"clipOutAt\":[{outAt[0]},{outAt[1]},{outAt[2]}],\"allOutAt\":{allOut}}}");
		File.WriteAllText(path, sb.ToString());
		Console.WriteLine($"tail: taut {dangle.TautTime:0.00}s, clips off at {outAt[0]:0.00}, {outAt[1]:0.00}, {outAt[2]:0.00}s, the end out at {allOut:0.00}s after the catch");
	}

	private static class FultonLineTailPropMirror
	{
		public const float YankSeconds = 0.08f;
	}

	private static float SmoothStep(float x) => x * x * (3f - 2f * x);

	/// <summary>Unity's Quaternion.FromToRotation: the shortest turn taking <paramref name="from"/> to <paramref name="to"/>.</summary>
	private static Quaternion FromTo(Vector3 from, Vector3 to)
	{
		from = Vector3.Normalize(from);
		to = Vector3.Normalize(to);
		float dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
		if (dot > 0.999999f)
		{
			return Quaternion.Identity;
		}

		Vector3 axis = Vector3.Cross(from, to);
		if (axis.LengthSquared() < 1e-12f)
		{
			axis = MathF.Abs(from.X) < 0.9f ? Vector3.Cross(from, Vector3.UnitX) : Vector3.Cross(from, Vector3.UnitY);
		}

		return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
	}

	private static string V(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"[{v.X:0.####},{v.Y:0.####},{v.Z:0.####}]");

	private static Vector3 Vec(JsonElement e)
	{
		float[] a = e.EnumerateArray().Select(x => x.GetSingle()).ToArray();
		return new Vector3(a[0], a[1], a[2]);
	}

	private static Quaternion Quat(JsonElement e)
	{
		float[] a = e.EnumerateArray().Select(x => x.GetSingle()).ToArray();
		return new Quaternion(a[0], a[1], a[2], a[3]);
	}
}
