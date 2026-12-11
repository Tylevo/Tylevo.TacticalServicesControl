using EFT.InventoryLogic;
using SamSWAT.FireSupport.ArysReloaded.Fulton;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The Fulton kit's own inventory icon, rendered from the kit model in Blender
/// (extras/fulton-assets/render_kit_icon.py) and shipped next to the props, in place of the icon EFT
/// would render from the item whose prefab the kit borrows. Resampled to the exact pixel size EFT
/// asks for (its cells times 63, plus 1, times the scale), once per size. Without the file EFT's
/// own icon is used.
/// </summary>
internal static class FultonKitIcon
{
	public const string FileName = "fulton_kit_icon.png";

	private static readonly Dictionary<long, Sprite> s_sprites = new();
	private static Texture2D s_source;
	private static bool s_loadAttempted;

	/// <summary>The kit's icon <paramref name="width"/> by <paramref name="height"/> pixels, or null when the file is missing.</summary>
	public static Sprite Get(int width, int height)
	{
		if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
		{
			return null;
		}

		long key = ((long)width << 32) | (uint)height;
		if (s_sprites.TryGetValue(key, out Sprite cached) && cached != null)
		{
			return cached;
		}

		Texture2D source = LoadSource();
		if (source == null)
		{
			return null;
		}

		try
		{
			Texture2D sized = Resample(source, width, height);
			Sprite sprite = Sprite.Create(sized, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect);
			sprite.name = $"TSC Fulton kit icon {width}x{height}";
			s_sprites[key] = sprite;
			return sprite;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton kit icon could not be made: {ex.Message}");
			return null;
		}
	}

	/// <summary>EFT's pixel size for an item <paramref name="cells"/> big at <paramref name="scale"/> (ItemViewFactory.GetCellPixelSize).</summary>
	public static Vector2Int PixelSize(int cellsWide, int cellsHigh, int scale) =>
		new(Mathf.Max(1, scale) * (cellsWide * 63 + 1), Mathf.Max(1, scale) * (cellsHigh * 63 + 1));

	private static Texture2D LoadSource()
	{
		if (s_source != null || s_loadAttempted)
		{
			return s_source;
		}

		s_loadAttempted = true;
		try
		{
			string path = Path.Combine(FultonAddonPlugin.Directory ?? string.Empty, "assets", "content", "fulton", FileName);
			if (!File.Exists(path))
			{
				FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton kit icon not found at {path}; EFT's own icon is used.");
				return null;
			}

			var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false) { name = "TSC Fulton kit icon (source)" };
			if (!texture.LoadImage(File.ReadAllBytes(path), markNonReadable: false))
			{
				Object.Destroy(texture);
				return null;
			}

			texture.wrapMode = TextureWrapMode.Clamp;
			texture.filterMode = FilterMode.Bilinear;
			s_source = texture;
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton kit icon loaded ({texture.width}x{texture.height}).");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton kit icon could not be loaded: {ex.Message}");
			s_source = null;
		}

		return s_source;
	}

	/// <summary>Box-filters the source down (or bilinearly up) to exactly <paramref name="width"/> by <paramref name="height"/>.</summary>
	private static Texture2D Resample(Texture2D source, int width, int height)
	{
		Color32[] src = source.GetPixels32();
		int sw = source.width;
		int sh = source.height;
		var dst = new Color32[width * height];
		float fx = sw / (float)width;
		float fy = sh / (float)height;
		for (int y = 0; y < height; y++)
		{
			int y0 = Mathf.Clamp(Mathf.FloorToInt(y * fy), 0, sh - 1);
			int y1 = Mathf.Clamp(Mathf.CeilToInt((y + 1) * fy), y0 + 1, sh);
			for (int x = 0; x < width; x++)
			{
				int x0 = Mathf.Clamp(Mathf.FloorToInt(x * fx), 0, sw - 1);
				int x1 = Mathf.Clamp(Mathf.CeilToInt((x + 1) * fx), x0 + 1, sw);
				// Premultiplied average, so transparent edges do not darken the colour.
				float r = 0f, g = 0f, b = 0f, a = 0f;
				int n = 0;
				for (int yy = y0; yy < y1; yy++)
				{
					for (int xx = x0; xx < x1; xx++)
					{
						Color32 c = src[yy * sw + xx];
						float alpha = c.a / 255f;
						r += c.r * alpha;
						g += c.g * alpha;
						b += c.b * alpha;
						a += alpha;
						n++;
					}
				}

				dst[y * width + x] = a > 1e-4f
					? new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(r / a), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(g / a), 0, 255),
						(byte)Mathf.Clamp(Mathf.RoundToInt(b / a), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(a / n * 255f), 0, 255))
					: new Color32(0, 0, 0, 0);
			}
		}

		var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
		{
			name = $"TSC Fulton kit icon {width}x{height}",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		texture.SetPixels32(dst);
		texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return texture;
	}

	/// <summary>Whether <paramref name="item"/> gets the kit's own icon.</summary>
	public static bool Applies(Item item) => FultonKitItem.IsKit(item) && !FultonKitItem.HasOwnBundle(item);
}
