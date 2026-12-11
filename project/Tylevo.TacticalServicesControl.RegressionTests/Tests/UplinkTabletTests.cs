using System.IO.Compression;
using System.Text.RegularExpressions;
using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The EXO-7 tablet in place of the Uplink's old phone body: the shipped file, the fit on the old phone,
/// the picture's orientation, and the order of the calls in the controller.
/// The old phone's numbers come from uav_uplink_container.bundle (the "PowerButton" and "Screen" meshes).
/// </summary>
internal static class UplinkTabletTests
{
	private const string AssetRoot = "project/SamSWAT.FireSupport/EmbeddedAssets/UplinkTablet/";
	private const string CoreProjectPath = "project/SamSWAT.FireSupport/SamSWAT.FireSupport.Core.csproj";
	private const string ModelPath = "project/SamSWAT.FireSupport/Unity/UplinkTabletModel.cs";
	private const string ControllerPath = "project/SamSWAT.FireSupport/Unity/UavDeviceController.cs";
	private const string ResourcePrefix = "Tylevo.TacticalServicesControl.UplinkTablet.";
	private static readonly string[] Textures = { "albedo", "gloss", "normal", "spec" };

	// The old phone body and screen, in their shared space (metres).
	private static readonly float[] OldBodyMin = { -0.04518090933561325f, -0.16386088728904724f, -0.003793001640588045f };
	private static readonly float[] OldBodyMax = { 0.0440034344792366f, -0.007453978061676025f, 0.005367699544876814f };
	private const float OldScreenZ = 0.004607765004038811f;

	[RegressionTest]
	private static void ShippedTabletIsTheDeviceAloneAtRealSize()
	{
		UplinkTabletData tablet = ReadShippedTablet();
		AssertEx.Equal(8870, tablet.VertexCount, "The device has 8,870 vertices; more means the housing or the straps came in.");
		AssertEx.Equal(12548 * 3, tablet.Indices.Length, "The device has 12,548 triangles (as in the CGTrader model's 'Device').");
		AssertEx.Near(68.84f, tablet.PictureHalfWidth * 2000f, 0.05f, "picture width (mm)");
		AssertEx.Near(45.98f, tablet.PictureHalfHeight * 2000f, 0.05f, "picture height (mm)");
		AssertEx.Near(0.5f, tablet.PictureLift * 1000f, 0.01f, "picture lift over the glass (mm)");
		AssertEx.Near(104.01f, (tablet.BoundsMax[0] - tablet.BoundsMin[0]) * 1000f, 0.05f, "length (mm)");
		AssertEx.Near(61.07f, (tablet.BoundsMax[1] - tablet.BoundsMin[1]) * 1000f, 0.05f, "width (mm)");
		AssertEx.Near(11.95f, (tablet.BoundsMax[2] - tablet.BoundsMin[2]) * 1000f, 0.05f, "depth (mm)");
		AssertEx.True(tablet.BoundsMax[0] > -tablet.BoundsMin[0] + 0.01f, "The key pad end is the +X end.");
		AssertEx.True(tablet.BoundsMin[2] < 0f && tablet.BoundsMax[2] > 0.01f, "The glass faces -Z and the body lies behind it (+Z).");
	}

	[RegressionTest]
	private static void ShippedTabletTrianglesFaceTheirNormals()
	{
		UplinkTabletData tablet = ReadShippedTablet();
		int agree = 0;
		int glassFaces = 0;
		int glassFacingOut = 0;
		for (int t = 0; t < tablet.Indices.Length; t += 3)
		{
			int a = tablet.Indices[t];
			int b = tablet.Indices[t + 1];
			int c = tablet.Indices[t + 2];
			Vec face = Cross(P(tablet, b) - P(tablet, a), P(tablet, c) - P(tablet, a));
			Vec normal = N(tablet, a) + N(tablet, b) + N(tablet, c);
			if (Dot(face, normal) > 0f)
			{
				agree++;
			}

			Vec centre = (P(tablet, a) + P(tablet, b) + P(tablet, c)) * (1f / 3f);
			if (MathF.Abs(centre.X) < tablet.PictureHalfWidth && MathF.Abs(centre.Y) < tablet.PictureHalfHeight &&
			    MathF.Abs(centre.Z) < 0.0002f)
			{
				glassFaces++;
				if (face.Z < 0f)
				{
					glassFacingOut++;
				}
			}
		}

		int triangles = tablet.Indices.Length / 3;
		AssertEx.True(agree >= triangles * 99 / 100,
			$"Unity draws the side where the corners turn clockwise; {triangles - agree} of {triangles} triangles turn against their normals (a mirrored conversion).");
		AssertEx.True(glassFaces > 0, "The file has no faces on the glass under the picture.");
		AssertEx.Equal(glassFaces, glassFacingOut, "Every face of the glass under the picture must face out (-Z).");
	}

	[RegressionTest]
	private static void ShippedTexturesAreHalvedPicturesUnderTheNamesTheCodeReads()
	{
		string root = FindRepositoryRoot();
		string project = ReadProductionSource(CoreProjectPath);
		string model = ReadProductionSource(ModelPath);
		AssertEx.Contains($"ResourcePrefix = \"{ResourcePrefix}\"", model);
		AssertEx.Contains("Resource(\"uplink_tablet.bin\")", model);
		AssertEx.Contains("TabletPrefix = \"uplink_tablet_\"", model);
		AssertEx.Contains("LoadMain(TabletPrefix)", model);
		AssertEx.Contains("LoadNormal(TabletPrefix)", model);
		AssertEx.Contains("LoadPlain(TabletPrefix, \"spec.jpg\")", model);
		AssertEx.Contains("Resource(file)", model);
		AssertEx.Contains(
			"<EmbeddedResource Include=\"EmbeddedAssets\\UplinkTablet\\uplink_tablet.bin\" LogicalName=\"" + ResourcePrefix + "uplink_tablet.bin\" />",
			project);
		foreach (string texture in Textures)
		{
			string file = $"uplink_tablet_{texture}.jpg";
			AssertEx.Contains($"\"{texture}.jpg\"", model, $"UplinkTabletModel does not read {file}.");
			AssertEx.Contains(
				$"<EmbeddedResource Include=\"EmbeddedAssets\\UplinkTablet\\{file}\" LogicalName=\"{ResourcePrefix}{file}\" />",
				project);
			byte[] bytes = File.ReadAllBytes(Path.Combine(root, (AssetRoot + file).Replace('/', Path.DirectorySeparatorChar)));
			(int width, int height) = JpegSize(bytes);
			AssertEx.Equal(1024, width, $"{file} width");
			AssertEx.Equal(1024, height, $"{file} height");
		}
	}

	[RegressionTest]
	private static void FitPutsTheTabletWhereTheOldPhoneWas()
	{
		UplinkTabletData tablet = ReadShippedTablet();
		AssertEx.True(UplinkTabletFit.TryFit(OldBodyMin, OldBodyMax, OldScreenZ, tablet, out UplinkTabletPlacement fit, out string? problem),
			problem);
		AssertEx.Near(1.4604f, fit.Scale, 0.0005f, "As wide as the old phone: 89.2 mm over the tablet's 61.07 mm.");
		AssertEx.Near(OldScreenZ, fit.Z, 1e-7f, "The glass lies where the old screen was.");

		Outline(tablet, fit, out Vec min, out Vec max);
		AssertEx.Near(OldBodyMin[0], min.X, 0.0001f, "left edge");
		AssertEx.Near(OldBodyMax[0], max.X, 0.0001f, "right edge");
		AssertEx.Near(OldBodyMin[1] + 0.00225f, min.Y, 0.0002f, "bottom end, 2.25 mm inside the old phone's");
		AssertEx.Near(OldBodyMax[1] - 0.00225f, max.Y, 0.0002f, "top end, 2.25 mm inside the old phone's");
		AssertEx.Near(OldBodyMax[2], max.Z, 0.0003f, "The front is level with the old phone's front (within 0.3 mm).");
		AssertEx.True(min.Z < OldBodyMin[2], "The thicker tablet goes back into the palm, not toward the eye.");

		// The key pad end goes down, where the old phone has its wider lower edge.
		UplinkTabletFit.ToBody(fit, tablet.BoundsMax[0], 0f, 0f, out _, out float keyPadY, out _);
		AssertEx.True(keyPadY < fit.Y, "The key pad end must be the lower end.");

		AssertEx.Near(100.53f, fit.PictureHalfY * 2000f, 0.05f, "picture length along the phone (mm)");
		AssertEx.Near(67.15f, fit.PictureHalfX * 2000f, 0.05f, "picture width across the phone (mm)");
		AssertEx.Near(fit.Z + fit.Scale * tablet.PictureLift, fit.PictureZ, 1e-7f, "picture plane");
		AssertEx.True(fit.PictureZ - fit.Z > 0.0005f,
			"TSC puts its black backplate 0.2 mm under the picture: that must stay over the glass.");
	}

	[RegressionTest]
	private static void TurnConstantsMatchTheFitsAxes()
	{
		float x = UplinkTabletFit.TurnX;
		float y = UplinkTabletFit.TurnY;
		float z = UplinkTabletFit.TurnZ;
		float w = UplinkTabletFit.TurnW;
		AssertEx.Near(1f, x * x + y * y + z * z + w * w, 1e-6f, "The turn must be a unit quaternion.");
		AssertVec(new Vec(0f, -1f, 0f), Rotate(new Vec(1f, 0f, 0f)), "tablet +X goes to -y");
		AssertVec(new Vec(-1f, 0f, 0f), Rotate(new Vec(0f, 1f, 0f)), "tablet +Y goes to -x");
		AssertVec(new Vec(0f, 0f, -1f), Rotate(new Vec(0f, 0f, 1f)), "tablet +Z goes to -z (the glass to the front)");

		var placement = new UplinkTabletPlacement(1.46f, 0.001f, -0.07f, 0.0046f, 0.0053f, 0.03f, 0.05f);
		Vec[] points = { new(0.06f, -0.03f, 0.011f), new(-0.043f, 0.03f, -0.0006f), new(0.01f, 0.02f, 0.005f) };
		foreach (Vec point in points)
		{
			UplinkTabletFit.ToBody(placement, point.X, point.Y, point.Z, out float bx, out float by, out float bz);
			Vec expected = Rotate(point * placement.Scale) + new Vec(placement.X, placement.Y, placement.Z);
			AssertVec(expected, new Vec(bx, by, bz), "ToBody must place a point as the Unity transform does");
		}
	}

	[RegressionTest]
	private static void PictureKeepsTheOldScreensOrientationAndFacesTheFront()
	{
		UplinkTabletData tablet = ReadShippedTablet();
		AssertEx.True(UplinkTabletFit.TryFit(OldBodyMin, OldBodyMax, OldScreenZ, tablet, out UplinkTabletPlacement fit, out string? problem),
			problem);
		float[] corners = new float[12];
		float[] uvs = new float[8];
		UplinkTabletFit.PictureCorners(fit, corners, uvs);

		// The old screen's corners in the same order: (+x, top) uv (0.414, 0.629), (-x, top) (0.722, 0.629),
		// (-x, bottom) (0.722, 0.087), (+x, bottom) (0.414, 0.087). So: +x is the low u, the top is the high v.
		AssertEx.True(corners[0] > corners[3 * 1] && uvs[0] < uvs[2], "Corner 0 is the +x side with the low u.");
		AssertEx.True(corners[1] > corners[3 * 2 + 1] && uvs[1] > uvs[5], "Corner 0 is the top with the high v.");
		AssertEx.True(uvs.All(value => value is 0f or 1f), "The picture uses the whole render texture (uv 0 to 1).");
		AssertEx.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }, UplinkTabletFit.PictureTriangles);

		for (int t = 0; t < 6; t += 3)
		{
			Vec a = Corner(corners, UplinkTabletFit.PictureTriangles[t]);
			Vec b = Corner(corners, UplinkTabletFit.PictureTriangles[t + 1]);
			Vec c = Corner(corners, UplinkTabletFit.PictureTriangles[t + 2]);
			AssertEx.True(Cross(b - a, c - a).Z > 0f, "The picture's triangles must face the phone's front (+z), as the old screen's do.");
		}

		float aspect = fit.PictureHalfY / fit.PictureHalfX;
		AssertEx.Near(512f / 342f, aspect, 0.002f, "The picture keeps the EXO-7 console's shape (512 x 342).");
	}

	[RegressionTest]
	private static void FitRefusesAPhoneItDoesNotKnow()
	{
		UplinkTabletData tablet = ReadShippedTablet();
		AssertFitRefused(tablet, new[] { float.NaN, -0.16f, -0.004f }, OldBodyMax, OldScreenZ, "a size that is not a number");
		AssertFitRefused(tablet, new[] { -0.005f, -0.16f, -0.004f }, new[] { 0.005f, -0.007f, 0.005f }, OldScreenZ, "a body only 1 cm wide");
		AssertFitRefused(tablet, OldBodyMin, OldBodyMax, -0.01f, "a screen behind the body");
		AssertFitRefused(tablet, new[] { -0.09f, -0.29f, -0.004f }, new[] { 0.09f, -0.007f, 0.005f }, OldScreenZ, "a body that needs the tablet at 2.9 times its size");
		AssertEx.False(UplinkTabletFit.TryFit(OldBodyMin, OldBodyMax, OldScreenZ, null!, out _, out _), "no tablet");
	}

	[RegressionTest]
	private static void ReaderRefusesBrokenFiles()
	{
		byte[] good = ReadShippedRaw();
		AssertEx.Equal(8870, UplinkTabletData.Read(good).VertexCount);

		byte[] magic = (byte[])good.Clone();
		magic[0] = (byte)'X';
		AssertEx.Throws<InvalidDataException>(() => UplinkTabletData.Read(magic), "wrong name");

		AssertEx.Throws<InvalidDataException>(() => UplinkTabletData.Read(good.AsSpan(0, good.Length - 4).ToArray()), "cut short");
		AssertEx.Throws<InvalidDataException>(() => UplinkTabletData.Read(good.Concat(new byte[4]).ToArray()), "too long");

		int vertexCount = BitConverter.ToInt32(good, 8);
		int indexStart = 16 + vertexCount * 32;
		byte[] index = (byte[])good.Clone();
		BitConverter.GetBytes((ushort)vertexCount).CopyTo(index, indexStart);
		AssertEx.Throws<InvalidDataException>(() => UplinkTabletData.Read(index), "an index past the vertices");

		byte[] notANumber = (byte[])good.Clone();
		BitConverter.GetBytes(float.NaN).CopyTo(notANumber, 16);
		AssertEx.Throws<InvalidDataException>(() => UplinkTabletData.Read(notANumber), "a position that is not a number");

		byte[] outside = (byte[])good.Clone();
		BitConverter.GetBytes(0.4f).CopyTo(outside, 16);
		AssertEx.Throws<InvalidDataException>(() => UplinkTabletData.Read(outside), "a vertex outside the bounds");

		AssertEx.Throws<InvalidDataException>(() => UplinkTabletData.ReadPacked(Array.Empty<byte>()), "an empty file");
	}

	[RegressionTest]
	private static void ControllerShowsTheTabletBeforeTheScreenAndTheUprightRaise()
	{
		string controller = ReadProductionSource(ControllerPath);
		int start = controller.IndexOf("public override void InitializeController(", StringComparison.Ordinal);
		AssertEx.True(start >= 0, "InitializeController was not found.");
		int end = controller.IndexOf("public void PlayTap(", start, StringComparison.Ordinal);
		AssertEx.True(end > start, "The end of InitializeController was not found.");
		string body = controller.Substring(start, end - start);

		int apply = body.IndexOf("UplinkTabletModel.Apply(", StringComparison.Ordinal);
		AssertEx.True(apply >= 0, "InitializeController must call UplinkTabletModel.Apply.");
		AssertEx.True(body.IndexOf("UplinkTabletModel.Apply(", apply + 1, StringComparison.Ordinal) < 0, "Only one call.");
		AssertEx.True(body.IndexOf("BindTapAudio(weaponPrefab);", StringComparison.Ordinal) < apply,
			"The tablet comes after the animator and the tap audio are bound.");
		foreach (string later in new[]
		         {
			         "LaunchMode == UavPhoneLaunchMode.InternalUavActivation",
			         "StartPhoneScreen(",
			         "SuppressUprightPresentationUntilVertical(weaponPrefab);"
		         })
		{
			int at = body.IndexOf(later, StringComparison.Ordinal);
			AssertEx.True(at > apply, $"The tablet must be in place before '{later}'.");
		}
	}

	[RegressionTest]
	private static void TabletNamesStayOutOfTheScreenSearch()
	{
		// UavPhoneScreenRenderer picks the LCD by name and material words and hides "glass" in its debug mode.
		string model = ReadProductionSource(ModelPath);
		string[] names =
		{
			Match(model, "TabletObjectName = \"([^\"]+)\""),
			Match(model, "name = \"(TSC Uplink Tablet)\""),
		};
		string[] words = { "screen", "lcd", "display", "monitor", "panel", "glass", "cover", "lens", "reflection", "transparent", "fade" };
		foreach (string name in names)
		{
			foreach (string word in words)
			{
				AssertEx.False(name.ToLowerInvariant().Contains(word, StringComparison.Ordinal),
					$"'{name}' holds '{word}': the screen search could pick or hide the tablet.");
			}
		}

		AssertEx.Contains("PhoneName = \"Phone\"", model);
		AssertEx.Contains("ScreenName = \"Screen\"", model);
		AssertEx.Contains("BodyName = \"PowerButton\"", model);
	}

	private static void AssertFitRefused(UplinkTabletData tablet, float[] min, float[] max, float screenZ, string what)
	{
		bool fitted = UplinkTabletFit.TryFit(min, max, screenZ, tablet, out _, out string? problem);
		AssertEx.False(fitted, $"The fit must refuse {what}.");
		AssertEx.False(string.IsNullOrEmpty(problem), $"The fit must say why it refuses {what}.");
	}

	private static void Outline(UplinkTabletData tablet, in UplinkTabletPlacement fit, out Vec min, out Vec max)
	{
		min = new Vec(float.MaxValue, float.MaxValue, float.MaxValue);
		max = new Vec(float.MinValue, float.MinValue, float.MinValue);
		for (int i = 0; i < tablet.VertexCount; i++)
		{
			UplinkTabletFit.ToBody(fit, tablet.Positions[i * 3], tablet.Positions[i * 3 + 1], tablet.Positions[i * 3 + 2],
				out float x, out float y, out float z);
			min = new Vec(MathF.Min(min.X, x), MathF.Min(min.Y, y), MathF.Min(min.Z, z));
			max = new Vec(MathF.Max(max.X, x), MathF.Max(max.Y, y), MathF.Max(max.Z, z));
		}
	}

	private static Vec Rotate(Vec v)
	{
		// q v q*, written out for a unit quaternion (x, y, z, w).
		var u = new Vec(UplinkTabletFit.TurnX, UplinkTabletFit.TurnY, UplinkTabletFit.TurnZ);
		float w = UplinkTabletFit.TurnW;
		return u * (2f * Dot(u, v)) + v * (w * w - Dot(u, u)) + Cross(u, v) * (2f * w);
	}

	private static void AssertVec(Vec expected, Vec actual, string message)
	{
		AssertEx.Near(expected.X, actual.X, 1e-5f, message + " (x)");
		AssertEx.Near(expected.Y, actual.Y, 1e-5f, message + " (y)");
		AssertEx.Near(expected.Z, actual.Z, 1e-5f, message + " (z)");
	}

	private static string Match(string text, string pattern)
	{
		System.Text.RegularExpressions.Match match = Regex.Match(text, pattern);
		AssertEx.True(match.Success, $"'{pattern}' was not found in UplinkTabletModel.cs.");
		return match.Groups[1].Value;
	}

	private static (int Width, int Height) JpegSize(byte[] bytes)
	{
		AssertEx.True(bytes.Length > 4 && bytes[0] == 0xFF && bytes[1] == 0xD8, "not a JPEG file");
		int at = 2;
		while (at + 9 < bytes.Length)
		{
			if (bytes[at] != 0xFF)
			{
				at++;
				continue;
			}

			byte marker = bytes[at + 1];
			int length = (bytes[at + 2] << 8) | bytes[at + 3];
			if (marker is >= 0xC0 and <= 0xCF && marker is not 0xC4 and not 0xC8 and not 0xCC)
			{
				int height = (bytes[at + 5] << 8) | bytes[at + 6];
				int width = (bytes[at + 7] << 8) | bytes[at + 8];
				return (width, height);
			}

			at += 2 + length;
		}

		throw new RegressionAssertionException("The JPEG file has no frame header.");
	}

	private static UplinkTabletData ReadShippedTablet() => UplinkTabletData.Read(ReadShippedRaw());

	private static byte[] ReadShippedRaw()
	{
		string path = Path.Combine(FindRepositoryRoot(), (AssetRoot + "uplink_tablet.bin").Replace('/', Path.DirectorySeparatorChar));
		AssertEx.True(File.Exists(path), $"The shipped tablet file was not found: {path}");
		using var input = new MemoryStream(File.ReadAllBytes(path));
		using var inflate = new DeflateStream(input, CompressionMode.Decompress);
		using var output = new MemoryStream();
		inflate.CopyTo(output);
		byte[] raw = output.ToArray();

		// The plugin reads the packed file; both ways must give the same tablet.
		AssertEx.Equal(UplinkTabletData.Read(raw).VertexCount,
			UplinkTabletData.ReadPacked(File.ReadAllBytes(path)).VertexCount);
		return raw;
	}

	private static Vec P(UplinkTabletData d, int i) => new(d.Positions[i * 3], d.Positions[i * 3 + 1], d.Positions[i * 3 + 2]);
	private static Vec N(UplinkTabletData d, int i) => new(d.Normals[i * 3], d.Normals[i * 3 + 1], d.Normals[i * 3 + 2]);
	private static Vec Corner(float[] corners, int i) => new(corners[i * 3], corners[i * 3 + 1], corners[i * 3 + 2]);
	private static float Dot(Vec a, Vec b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	private static Vec Cross(Vec a, Vec b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

	private readonly record struct Vec(float X, float Y, float Z)
	{
		public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
		public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
		public static Vec operator *(Vec a, float s) => new(a.X * s, a.Y * s, a.Z * s);
	}

	private static string ReadProductionSource(string relativePath)
	{
		string fullPath = Path.Combine(FindRepositoryRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
		if (!File.Exists(fullPath))
		{
			throw new RegressionAssertionException($"Required production source was not found: {fullPath}");
		}

		return File.ReadAllText(fullPath);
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
