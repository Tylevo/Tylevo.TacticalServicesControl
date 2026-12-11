using System.IO.Compression;
using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The arm tablet (EXO-7 tablet step 2): the shipped strap file and the fit that puts the device on the
/// first-person forearm and closes each strap round the arm. The arms here are made in the test (elliptic cones):
/// the game's own arm models are not in this repository.
/// </summary>
internal static class UplinkArmFitTests
{
	private const string AssetRoot = "project/SamSWAT.FireSupport/EmbeddedAssets/UplinkTablet/";

	[RegressionTest]
	private static void ShippedStrapsAreTheOriginalStrapsUnderTheDevice()
	{
		UplinkStrapData straps = ReadStraps();
		UplinkTabletData device = ReadDevice();
		AssertEx.Equal(91565, straps.VertexCount, "strap vertices (the CGTrader model's 'Helper', one per corner kind)");
		AssertEx.Equal(78352 * 3, straps.Indices.Length, "strap triangles");
		AssertEx.True(straps.BoundsMin[0] > device.BoundsMin[0] - 0.01f && straps.BoundsMax[0] < device.BoundsMax[0] + 0.01f,
			"The straps lie along the device, not past its ends.");
		AssertEx.Near(89.75f, straps.BoundsMax[2] * 1000f, 0.1f, "The straps reach 89.75 mm under the glass (round the arm).");

		int agree = 0;
		for (int t = 0; t < straps.Indices.Length; t += 3)
		{
			int a = straps.Indices[t];
			int b = straps.Indices[t + 1];
			int c = straps.Indices[t + 2];
			Vec face = Cross(P(straps.Positions, b) - P(straps.Positions, a), P(straps.Positions, c) - P(straps.Positions, a));
			Vec normal = P(straps.Normals, a) + P(straps.Normals, b) + P(straps.Normals, c);
			if (Dot(face, normal) > 0f)
			{
				agree++;
			}
		}

		AssertEx.True(agree >= straps.Indices.Length / 3 * 99 / 100,
			"The strap triangles must face their normals (the original model is mirrored into the game's space).");
	}

	[RegressionTest]
	private static void StrapFilesAreBuiltInAndTheArmTabletStartsWithThePlugin()
	{
		string root = FindRepositoryRoot();
		string project = File.ReadAllText(Path.Combine(root, "project", "SamSWAT.FireSupport", "SamSWAT.FireSupport.Core.csproj"));
		string controller = File.ReadAllText(Path.Combine(root, "project", "SamSWAT.FireSupport", "Unity", "UplinkArmTabletController.cs"));
		string plugin = File.ReadAllText(Path.Combine(root, "project", "SamSWAT.FireSupport", "FireSupportPlugin.cs"));
		foreach (string file in new[] { "uplink_straps.bin", "uplink_straps_albedo.jpg", "uplink_straps_gloss.jpg", "uplink_straps_normal.jpg", "uplink_straps_spec.jpg" })
		{
			AssertEx.Contains(
				$"<EmbeddedResource Include=\"EmbeddedAssets\\UplinkTablet\\{file}\" LogicalName=\"Tylevo.TacticalServicesControl.UplinkTablet.{file}\" />",
				project);
			AssertEx.True(File.Exists(Path.Combine(root, (AssetRoot + file).Replace('/', Path.DirectorySeparatorChar))), $"{file} is missing.");
		}

		AssertEx.Contains("Resource(\"uplink_straps.bin\")", controller);
		AssertEx.Contains("StrapPrefix = \"uplink_straps_\"", controller);
		AssertEx.Contains("UplinkTabletModel.LoadMain(StrapPrefix)", controller);
		AssertEx.Contains("ForearmBone = \"Base HumanLForearm1\"", controller);
		AssertEx.Contains("bool wanted = player != null && UavDeviceInventory.FindWornWristUplink(player) != null;", controller);
		AssertEx.Contains("!UplinkInHands()", controller);
		AssertEx.Contains("gameObject.AddComponent<UplinkArmTabletController>();", plugin);

		// The tablet on the arm has the look of the tablet in the hands (values of PhoneBody_m), and it is not drawn
		// as a skinned mesh.
		AssertEx.Contains("(\"_Specularness\", 0.17f), (\"_Glossness\", 1.97f), (\"_Glossiness\", 0.4472136f), (\"_SkinnedMeshMaterial\", 0f)", controller);
		AssertEx.Contains("(\"_Temperature\", new Color(0.1f, 0.2f, 0.28f, 0f))", controller);
		AssertEx.Contains("material.DisableKeyword(SkinnedKeyword);", controller);
		AssertEx.Contains("renderer.shadowCastingMode = shadows;", controller);
		AssertEx.True(!controller.Contains("using System.Threading.Tasks;"), "Task types are written in full in the arm tablet code.");
	}

	[RegressionTest]
	private static void FitLaysTheDeviceOnTheSlopeOfTheArm()
	{
		var arm = new Cone(top0: 0.034f, slope: 0.1f, side: 0.040f);
		UplinkArmPlacement fit = UplinkArmFit.Fit(ReadDevice(), ReadStraps(), arm.Points());
		AssertEx.True(fit.ArmFound, fit.Notes);
		AssertEx.Near((float)(Math.Atan(0.1) * 180 / Math.PI), fit.TiltDegrees, 1.0f, "The device follows the arm's top line.");

		// Every corner of the device over the arm's top must lie at least about Pad over it, and the lowest about Pad.
		UplinkTabletData device = ReadDevice();
		float lowestGap = float.MaxValue;
		for (int i = 0; i < device.VertexCount; i++)
		{
			Vec world = Place(fit, P(device.Positions, i));
			if (Math.Abs(world.Z) > 0.034f)
			{
				continue;
			}

			lowestGap = Math.Min(lowestGap, world.Y - arm.TopAt(world.X, world.Z));
		}

		AssertEx.True(lowestGap > UplinkArmFit.Pad - 0.0015f && lowestGap < UplinkArmFit.Pad + 0.004f,
			$"The device's base must sit {UplinkArmFit.Pad * 1000:F0} mm over the arm; its lowest gap is {lowestGap * 1000:F1} mm.");
	}

	[RegressionTest]
	private static void StrapsCloseRoundAThinArmAndOpenRoundAThickArm()
	{
		foreach ((Cone arm, string what) in new[]
		         {
			         (new Cone(top0: 0.026f, slope: 0.06f, side: 0.028f), "a thin bare arm"),
			         (new Cone(top0: 0.050f, slope: 0.08f, side: 0.056f), "a thick parka arm")
		         })
		{
			UplinkArmPlacement fit = UplinkArmFit.Fit(ReadDevice(), ReadStraps(), arm.Points());
			AssertEx.Equal(2, fit.StrapsShaped, $"Both straps are shaped for {what}. {fit.Notes}");
			int free = 0;
			int inside = 0;
			int close = 0;
			float nearest = float.MaxValue;
			var tightest = new float[36];
			Array.Fill(tightest, float.MaxValue);
			for (int i = 0; i < fit.StrapPositions.Length / 3; i++)
			{
				Vec world = Place(fit, P(fit.StrapPositions, i));
				if (world.Y > arm.TopAt(world.X, 0f) - 0.01f)
				{
					continue;                      // the strap's top, by the device
				}

				free++;
				float gap = arm.Gap(world);
				nearest = Math.Min(nearest, gap);
				if (gap < 0f)
				{
					inside++;
				}

				if (gap < UplinkArmFit.Clearance + 0.006f)
				{
					close++;
				}

				int sector = (int)((Math.Atan2(world.Z, world.Y) + Math.PI) / (2 * Math.PI) * 36) % 36;
				tightest[sector] = Math.Min(tightest[sector], gap);
			}

			AssertEx.True(free > 10000, $"{what}: the straps must reach round the arm ({free} free strap vertices).");
			AssertEx.True(inside <= free / 200,
				$"{what}: {inside} of {free} strap vertices lie inside the arm (nearest {nearest * 1000:F1} mm).");
			int snug = tightest.Count(g => g < 0.012f);
			int used = tightest.Count(g => g < float.MaxValue);
			AssertEx.True(snug >= used * 3 / 4,
				$"{what}: the straps must close on the arm; only {snug} of {used} directions are within 12 mm of it.");
		}
	}

	[RegressionTest]
	private static void FitWithoutAnArmKeepsTheStrapsAsMadeAndDoesNotTilt()
	{
		UplinkStrapData straps = ReadStraps();
		foreach (float[]? none in new[] { null, Array.Empty<float>(), new float[] { 0.5f, 0.5f, 0.5f } })
		{
			UplinkArmPlacement fit = UplinkArmFit.Fit(ReadDevice(), straps, none);
			AssertEx.False(fit.ArmFound);
			AssertEx.Equal(0, fit.StrapsShaped);
			AssertEx.Near(0f, fit.TiltDegrees, 1e-6f);
			AssertEx.Contains("arm points under the device", fit.Notes);
			float worst = 0f;
			for (int i = 0; i < straps.Positions.Length; i++)
			{
				worst = Math.Max(worst, Math.Abs(fit.StrapPositions[i] - straps.Positions[i]));
			}

			AssertEx.True(worst < 1e-5f, $"Without an arm the straps keep their shape (largest change {worst * 1000:F4} mm).");
		}
	}

	[RegressionTest]
	private static void TabletAxesGoOntoTheForearmAsOnTheEXO7()
	{
		// EXO-7's glass frame on "Base HumanLForearm1": right (-1, 0, 0), up (0, 0, -1), normal (0, 1, 0).
		UplinkArmPlacement fit = UplinkArmFit.Fit(ReadDevice(), ReadStraps(), null);
		Vec q = new(fit.TurnX, fit.TurnY, fit.TurnZ);
		AssertVec(new Vec(-1f, 0f, 0f), Rotate(q, fit.TurnW, new Vec(1f, 0f, 0f)), "tablet +X (the key pad end) goes toward the hand");
		AssertVec(new Vec(0f, 0f, -1f), Rotate(q, fit.TurnW, new Vec(0f, 1f, 0f)), "tablet +Y goes to -z");
		AssertVec(new Vec(0f, -1f, 0f), Rotate(q, fit.TurnW, new Vec(0f, 0f, 1f)), "tablet +Z (into the device) goes down to the arm");
		UplinkTabletData device = ReadDevice();
		float handEnd = Place(fit, new Vec(device.BoundsMax[0], 0f, 0f)).X;
		AssertEx.Near(UplinkArmFit.DefaultHandEndX, handEnd, 0.0005f, "The device's hand end sits where it is set.");
	}

	[RegressionTest]
	private static void StrapReaderRefusesBrokenFiles()
	{
		byte[] good = Inflate(Path.Combine(FindRepositoryRoot(), (AssetRoot + "uplink_straps.bin").Replace('/', Path.DirectorySeparatorChar)));
		AssertEx.Equal(91565, UplinkStrapData.Read(good).VertexCount);
		byte[] magic = (byte[])good.Clone();
		magic[3] = (byte)'X';
		AssertEx.Throws<InvalidDataException>(() => UplinkStrapData.Read(magic), "wrong name");
		AssertEx.Throws<InvalidDataException>(() => UplinkStrapData.Read(good.AsSpan(0, good.Length - 8).ToArray()), "cut short");
		int vertices = BitConverter.ToInt32(good, 8);
		byte[] index = (byte[])good.Clone();
		BitConverter.GetBytes((uint)vertices).CopyTo(index, 16 + vertices * 32);
		AssertEx.Throws<InvalidDataException>(() => UplinkStrapData.Read(index), "an index past the vertices");
		byte[] nan = (byte[])good.Clone();
		BitConverter.GetBytes(float.NaN).CopyTo(nan, 20);
		AssertEx.Throws<InvalidDataException>(() => UplinkStrapData.Read(nan), "a number that is not finite");
		AssertEx.Throws<InvalidDataException>(() => UplinkStrapData.ReadPacked(Array.Empty<byte>()), "an empty file");
	}

	[RegressionTest]
	private static void HullOfASquareWithInnerPointsIsItsFourCorners()
	{
		var points = new List<(float Y, float Z)>
		{
			(0f, 0f), (1f, 0f), (1f, 1f), (0f, 1f), (0.5f, 0.5f), (0.2f, 0.7f), (0.5f, 0f), (1f, 0.5f)
		};
		List<(float Y, float Z)> hull = UplinkArmFit.Hull(points);
		AssertEx.Equal(4, hull.Count, "Only the four corners are on the hull (points on its edges are not corners).");
		foreach ((float Y, float Z) corner in new[] { (0f, 0f), (1f, 0f), (1f, 1f), (0f, 1f) })
		{
			AssertEx.True(hull.Contains(corner), $"Corner {corner} is missing.");
		}
	}

	/// <summary>An arm made in the test: an elliptic cone along x, its centre on the bone's axis.</summary>
	private sealed class Cone
	{
		private readonly float _top0;
		private readonly float _slope;
		private readonly float _side;

		public Cone(float top0, float slope, float side)
		{
			_top0 = top0;
			_slope = slope;
			_side = side;
		}

		/// <summary>Half heights at x: the top (y) rises toward the elbow (+x); the sides (z) widen with it.</summary>
		private float RY(float x) => _top0 + _slope * (x + 0.26f);
		private float RZ(float x) => _side + _slope * 1.1f * (x + 0.26f);

		public float TopAt(float x, float z)
		{
			float ry = RY(x);
			float rz = RZ(x);
			float u = Math.Min(1f, Math.Abs(z) / rz);
			return ry * (float)Math.Sqrt(1 - u * u);
		}

		/// <summary>Distance outside the arm, along the ray from the axis (negative: inside).</summary>
		public float Gap(Vec p)
		{
			float ry = RY(p.X);
			float rz = RZ(p.X);
			float r = (float)Math.Sqrt(p.Y * p.Y + p.Z * p.Z);
			if (r < 1e-6f)
			{
				return -1f;
			}

			float cy = p.Y / r;
			float cz = p.Z / r;
			float surface = 1f / (float)Math.Sqrt(cy * cy / (ry * ry) + cz * cz / (rz * rz));
			return r - surface;
		}

		public float[] Points()
		{
			var points = new List<float>();
			for (float x = -0.26f; x <= -0.04f; x += 0.004f)
			{
				for (int k = 0; k < 72; k++)
				{
					double a = k * Math.PI * 2 / 72;
					points.Add(x);
					points.Add(RY(x) * (float)Math.Cos(a));
					points.Add(RZ(x) * (float)Math.Sin(a));
				}
			}

			return points.ToArray();
		}
	}

	private static Vec Place(UplinkArmPlacement fit, Vec local) =>
		new Vec(fit.PositionX, fit.PositionY, fit.PositionZ) + Rotate(new Vec(fit.TurnX, fit.TurnY, fit.TurnZ), fit.TurnW, local * fit.Scale);

	private static Vec Rotate(Vec u, float w, Vec v) => u * (2f * Dot(u, v)) + v * (w * w - Dot(u, u)) + Cross(u, v) * (2f * w);

	private static void AssertVec(Vec expected, Vec actual, string message)
	{
		AssertEx.Near(expected.X, actual.X, 1e-4f, message + " (x)");
		AssertEx.Near(expected.Y, actual.Y, 1e-4f, message + " (y)");
		AssertEx.Near(expected.Z, actual.Z, 1e-4f, message + " (z)");
	}

	private static UplinkTabletData ReadDevice() =>
		UplinkTabletData.ReadPacked(File.ReadAllBytes(Path.Combine(FindRepositoryRoot(), (AssetRoot + "uplink_tablet.bin").Replace('/', Path.DirectorySeparatorChar))));

	private static UplinkStrapData ReadStraps() =>
		UplinkStrapData.ReadPacked(File.ReadAllBytes(Path.Combine(FindRepositoryRoot(), (AssetRoot + "uplink_straps.bin").Replace('/', Path.DirectorySeparatorChar))));

	private static byte[] Inflate(string path)
	{
		using var input = new MemoryStream(File.ReadAllBytes(path));
		using var inflate = new DeflateStream(input, CompressionMode.Decompress);
		using var output = new MemoryStream();
		inflate.CopyTo(output);
		return output.ToArray();
	}

	private static Vec P(float[] values, int i) => new(values[i * 3], values[i * 3 + 1], values[i * 3 + 2]);
	private static float Dot(Vec a, Vec b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	private static Vec Cross(Vec a, Vec b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

	private readonly record struct Vec(float X, float Y, float Z)
	{
		public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
		public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
		public static Vec operator *(Vec a, float s) => new(a.X * s, a.Y * s, a.Z * s);
	}

	private static string FindRepositoryRoot()
	{
		foreach (string seed in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
		{
			DirectoryInfo? directory = new(seed);
			while (directory != null)
			{
				if (File.Exists(Path.Combine(directory.FullName, "SamSWAT.FireSupport.ArysReloaded.sln")))
				{
					return directory.FullName;
				}

				directory = directory.Parent;
			}
		}

		throw new RegressionAssertionException("Could not locate the TacticalServicesControl source root.");
	}
}
