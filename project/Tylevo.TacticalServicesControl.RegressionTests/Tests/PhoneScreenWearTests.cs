using System.IO.Compression;
using System.Text.RegularExpressions;

/// <summary>
/// The dust, finger smudges and fine scratches on the Uplink's screen (harmony's idea): a picture of
/// light, mostly see-through marks (extras/screen-wear) drawn over the whole screen of the phone and
/// the wrist tablet in a canvas of its own, as strong as a setting says. The picture must leave the
/// screen readable, and the layer must never take a click or be lost when the screens are rebuilt.
/// </summary>
internal static class PhoneScreenWearTests
{
	private const string Renderer = "project/SamSWAT.FireSupport/Unity/UavPhoneScreenRenderer.cs";
	private const string Picture = "project/SamSWAT.FireSupport/CopyToOutput/assets/content/ui/phone/screen/screen_wear.png";

	[RegressionTest]
	private static void TheWearPictureIsLightMarksThatLeaveTheScreenReadable()
	{
		(int width, int height, byte[] rgba) = ReadRgbaPng(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, Picture));
		AssertEx.Equal(1024, width, "as wide as the screen's longest side (one texel to one pixel)");
		AssertEx.Equal(1024, height, "as tall as the screen's longest side");
		var alphas = new int[width * height];
		long light = 0;
		long marked = 0;
		for (int i = 0; i < alphas.Length; i++)
		{
			alphas[i] = rgba[4 * i + 3];
			if (alphas[i] > 8)
			{
				marked++;
				if (rgba[4 * i] > 150 && rgba[4 * i + 1] > 150 && rgba[4 * i + 2] > 150)
				{
					light++;
				}
			}
		}

		Array.Sort(alphas);
		double mean = alphas.Average() / 255.0;
		double p99 = alphas[(int)(0.99 * (alphas.Length - 1))] / 255.0;
		AssertEx.True(mean > 0.01 && mean < 0.06, $"on average the marks are faint ({mean:0.000})");
		AssertEx.True(p99 < 0.35, $"even the strongest marks let the screen show through ({p99:0.000})");
		AssertEx.True(alphas[^1] / 255.0 < 0.75, "nothing on the glass hides the screen");
		AssertEx.True(light > 0.98 * marked, "dust and smudges are light: they show over the dark UI, not over bright text");
	}

	[RegressionTest]
	private static void TheLayerIsOnEveryUplinkScreenOverTheUiAndTakesNoClicks()
	{
		string source = File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, Renderer)).Replace("\r\n", "\n");
		string initialize = Member(source, "public void Initialize(");
		AssertBefore(initialize, "BuildScreenWear();", "BindRenderTexture(uvRect);", "The layer is drawn into the screen's picture before it goes on the glass.");
		AssertEx.False(Member(source, "internal void InitializeRadarHud(").Contains("BuildScreenWear", StringComparison.Ordinal),
			"the scanner HUD on the game's screen has no glass");
		AssertEx.False(Member(source, "public void Rebuild(").Contains("_wearCanvas", StringComparison.Ordinal), "a rebuild of the screens leaves the layer");
		string build = Member(source, "private void BuildScreenWear(");
		AssertEx.Contains("LoadOverlaySprite(ScreenWearRelativePath);", build);
		AssertEx.Contains("_wearCanvas.worldCamera = _camera;", build, "drawn by the screen's own camera");
		AssertEx.Contains("wearObject.layer = RenderLayer;", build);
		AssertEx.Contains("_wearCanvas.sortingOrder = ScreenWearSortingOrder;", build);
		AssertEx.Contains("_wearImage.raycastTarget = false;", build, "the marks take no clicks");
		AssertEx.Contains("(float)_texWidth / sprite.texture.width", build, "cropped to the screen, never stretched");
		AssertEx.True(Regex.IsMatch(source, @"private const int ScreenWearSortingOrder = -50;"), "over the screen's canvas (-100)");
		AssertEx.True(Regex.IsMatch(source, @"_canvas\.sortingOrder = -100;"), "the screen's canvas");
		AssertEx.Contains("PluginSettings.PhoneScreenWear.SettingChanged -= OnScreenWearChanged;", Member(source, "public void Shutdown("));
		AssertEx.Contains("Destroy(_wearCanvas.gameObject);", Member(source, "public void Shutdown("));

		string settings = File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, "project/SamSWAT.FireSupport/PluginSettings.cs"));
		AssertEx.Contains("\"Screen dust and smudges\",", settings);
		AssertEx.Contains("UavPhoneScreenRenderer.DefaultScreenWear,", settings);
		AssertEx.Contains("new AcceptableValueRange<float>(0f, 1f)));", settings);
	}

	/// <summary>An 8-bit RGBA, non-interlaced PNG's pixels (top row first).</summary>
	private static (int Width, int Height, byte[] Rgba) ReadRgbaPng(string path)
	{
		byte[] file = File.ReadAllBytes(path);
		AssertEx.True(file.Length > 8 && file[1] == (byte)'P' && file[2] == (byte)'N' && file[3] == (byte)'G', "a PNG");
		int width = 0;
		int height = 0;
		using var idat = new MemoryStream();
		for (int at = 8; at + 8 <= file.Length;)
		{
			int length = (file[at] << 24) | (file[at + 1] << 16) | (file[at + 2] << 8) | file[at + 3];
			string type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
			if (type == "IHDR")
			{
				width = (file[at + 8] << 24) | (file[at + 9] << 16) | (file[at + 10] << 8) | file[at + 11];
				height = (file[at + 12] << 24) | (file[at + 13] << 16) | (file[at + 14] << 8) | file[at + 15];
				AssertEx.Equal(8, (int)file[at + 16], "8 bits a channel");
				AssertEx.Equal(6, (int)file[at + 17], "RGBA");
				AssertEx.Equal(0, (int)file[at + 20], "not interlaced");
			}
			else if (type == "IDAT")
			{
				idat.Write(file, at + 8, length);
			}

			at += 12 + length;
		}

		idat.Position = 0;
		using var inflate = new ZLibStream(idat, CompressionMode.Decompress);
		using var raw = new MemoryStream();
		inflate.CopyTo(raw);
		byte[] data = raw.ToArray();
		int stride = 4 * width;
		var pixels = new byte[stride * height];
		var previous = new byte[stride];
		for (int y = 0; y < height; y++)
		{
			int filter = data[y * (stride + 1)];
			var row = new byte[stride];
			Array.Copy(data, y * (stride + 1) + 1, row, 0, stride);
			for (int x = 0; x < stride; x++)
			{
				int left = x >= 4 ? row[x - 4] : 0;
				int up = previous[x];
				int corner = x >= 4 ? previous[x - 4] : 0;
				row[x] = filter switch
				{
					0 => row[x],
					1 => (byte)(row[x] + left),
					2 => (byte)(row[x] + up),
					3 => (byte)(row[x] + ((left + up) >> 1)),
					4 => (byte)(row[x] + Paeth(left, up, corner)),
					_ => throw new RegressionAssertionException($"PNG filter {filter}"),
				};
			}

			Array.Copy(row, 0, pixels, y * stride, stride);
			previous = row;
		}

		return (width, height, pixels);
	}

	private static int Paeth(int a, int b, int c)
	{
		int p = a + b - c;
		int pa = Math.Abs(p - a);
		int pb = Math.Abs(p - b);
		int pc = Math.Abs(p - c);
		return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
	}

	private static void AssertBefore(string source, string first, string second, string message)
	{
		int a = source.IndexOf(first, StringComparison.Ordinal);
		int b = source.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0 && b >= 0 && a < b, message);
	}

	private static string Member(string source, string marker)
	{
		int start = source.IndexOf(marker, StringComparison.Ordinal);
		AssertEx.True(start >= 0, $"Missing member {marker}");
		int brace = source.IndexOf('{', start);
		int depth = 1;
		for (int index = brace + 1; index < source.Length; index++)
		{
			if (source[index] == '{') depth++;
			if (source[index] == '}' && --depth == 0) return source[start..(index + 1)];
		}

		throw new RegressionAssertionException($"Unterminated member {marker}");
	}
}
