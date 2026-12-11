using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>What the rotor wash blows up from the ground under the helicopter.</summary>
public enum RotorWashSurface
{
	/// <summary>Soil, sand, gravel, mud and unknown ground: brown dust.</summary>
	Dust,

	/// <summary>Grass: less dust, bits of grass.</summary>
	Grass,

	/// <summary>Concrete, asphalt, roofs, metal: a thin grey haze and grit.</summary>
	Hard,

	/// <summary>Snow and ice: a white snow cloud.</summary>
	Snow,

	/// <summary>Water: a white spray ring.</summary>
	Water
}

/// <summary>
/// Maths for the helicopter rotor wash, free of Unity so it can be tested. The main rotor's downwash
/// falls as a column, hits the ground in a ring under the rotor disc and runs out along the ground
/// as a fast sheet of air. Low over loose ground it lifts a ring of dust that rolls outward. The
/// effect grows as the rotor comes down: full within about one rotor diameter of the ground, gone
/// at about three.
/// </summary>
public static class RotorWashMath
{
	/// <summary>The UH-60's main rotor is 16.36 m across.</summary>
	public const float RotorRadius = 8.18f;

	/// <summary>The rotor hub is this far above the helicopter's body bone (b_vhc_main).</summary>
	public const float HubAboveBody = 2.0f;

	/// <summary>The wash is at full strength when the hub is this low (m above the ground).</summary>
	public const float FullHeight = 12f;

	/// <summary>The wash is gone when the hub is this high (m above the ground).</summary>
	public const float ReachHeight = 48f;

	/// <summary>Dust clouds made each second at full strength on loose ground.</summary>
	public const float MaxDustPerSecond = 70f;

	/// <summary>Grit or spray bits made each second at full strength on loose ground.</summary>
	public const float MaxGritPerSecond = 90f;

	/// <summary>No wash is made when the camera is further than this from the ground under the rotor.</summary>
	public const float CullDistance = 700f;

	/// <summary>The ground under the rotor is looked up this often (s).</summary>
	public const float GroundProbeSeconds = 0.1f;

	/// <summary>The ambient light that counts as full daylight for the unlit dust.</summary>
	public const float DaylightAmbientLuminance = 0.35f;

	/// <summary>The dust is never darker than this part of its day colour (the night is not pitch black).</summary>
	public const float MinLight = 0.12f;

	/// <summary>
	/// How strong the wash is, 0 to 1, from the rotor hub's height above the ground. 1 at or below
	/// the full height, 0 at or above the reach height, a smooth fall between them.
	/// </summary>
	public static float Intensity(float hubHeight, float fullHeight = FullHeight, float reachHeight = ReachHeight)
	{
		if (float.IsNaN(hubHeight) || float.IsInfinity(hubHeight) || float.IsNaN(fullHeight) || float.IsNaN(reachHeight))
		{
			return 0f;
		}

		// The reach height is the hard limit: no wash at or above it, also when the range is bad
		// (a reach at or below the full height is a step at the reach height).
		if (hubHeight >= reachHeight)
		{
			return 0f;
		}

		if (hubHeight <= fullHeight || reachHeight <= fullHeight)
		{
			return 1f;
		}

		float t = (reachHeight - hubHeight) / (reachHeight - fullHeight);
		return t * t * (3f - 2f * t);
	}

	/// <summary>
	/// The inner edge of the ring where the downwash meets the ground (m from under the hub). The
	/// column narrows a little under the disc's centre, where the air is slow.
	/// </summary>
	public static float RingInner(float hubHeight)
	{
		return Clamp(RotorRadius * 0.35f + 0.08f * SafeHeight(hubHeight), 2.5f, 7f);
	}

	/// <summary>The outer edge of that ring (m). A higher rotor spreads the column wider.</summary>
	public static float RingOuter(float hubHeight)
	{
		return Clamp(RotorRadius * 0.95f + 0.22f * SafeHeight(hubHeight), RingInner(hubHeight) + 1f, 18f);
	}

	/// <summary>The speed of the air sheet that runs out along the ground (m/s).</summary>
	public static float OutwardSpeed(float intensity)
	{
		return 3f + 11f * Clamp01(intensity);
	}

	/// <summary>
	/// How many particles to make this frame at <paramref name="perSecond"/>. The part of a particle
	/// left over is kept in <paramref name="carry"/> for the next frame, so low rates still emit.
	/// </summary>
	public static int Budget(float perSecond, float deltaSeconds, ref float carry)
	{
		if (!(perSecond > 0f) || !(deltaSeconds > 0f) || float.IsInfinity(perSecond) || float.IsInfinity(deltaSeconds))
		{
			carry = 0f;
			return 0;
		}

		// A long frame (a hitch) does not dump a cloud at once.
		carry += perSecond * Math.Min(deltaSeconds, 0.1f);
		int count = (int)carry;
		carry -= count;
		return count;
	}

	/// <summary>The surface from the game's ballistic material name (for example "GrassHigh"). Unknown: dust.</summary>
	public static RotorWashSurface SurfaceFromMaterial(string? materialName)
	{
		if (string.IsNullOrWhiteSpace(materialName))
		{
			return RotorWashSurface.Dust;
		}

		string name = materialName!.ToLowerInvariant();
		if (name.Contains("water") || name.Contains("puddle") || name.Contains("swamp"))
		{
			return RotorWashSurface.Water;
		}

		if (name.Contains("snow") || name.Contains("ice"))
		{
			return RotorWashSurface.Snow;
		}

		if (name.Contains("grass") || name.Contains("foliage") || name.Contains("bush"))
		{
			return RotorWashSurface.Grass;
		}

		if (name.Contains("soil") || name.Contains("sand") || name.Contains("gravel") || name.Contains("mud") ||
		    name.Contains("dirt") || name.Contains("soft"))
		{
			return RotorWashSurface.Dust;
		}

		string[] hard =
		{
			"concrete", "asphalt", "tile", "stone", "brick", "metal", "iron", "steel", "wood", "glass", "plastic",
			"rubber", "cardboard", "tyre", "fabric", "linoleum", "plaster", "roof"
		};
		foreach (string word in hard)
		{
			if (name.Contains(word))
			{
				return RotorWashSurface.Hard;
			}
		}

		return RotorWashSurface.Dust;
	}

	/// <summary>How much the surface gives up to the wash (loose dust is 1).</summary>
	public static float SurfaceStrength(RotorWashSurface surface)
	{
		return surface switch
		{
			RotorWashSurface.Grass => 0.6f,
			RotorWashSurface.Hard => 0.4f,
			RotorWashSurface.Snow => 1.1f,
			RotorWashSurface.Water => 0.9f,
			_ => 1f
		};
	}

	/// <summary>The day colour of the dust clouds (r, g, b, a) for the surface.</summary>
	public static (float R, float G, float B, float A) DustColour(RotorWashSurface surface)
	{
		return surface switch
		{
			RotorWashSurface.Grass => (0.50f, 0.47f, 0.38f, 0.30f),
			RotorWashSurface.Hard => (0.58f, 0.57f, 0.54f, 0.22f),
			RotorWashSurface.Snow => (0.93f, 0.95f, 0.98f, 0.50f),
			RotorWashSurface.Water => (0.86f, 0.90f, 0.93f, 0.34f),
			_ => (0.55f, 0.47f, 0.36f, 0.42f)
		};
	}

	/// <summary>The day colour of the grit or spray bits (r, g, b, a) for the surface.</summary>
	public static (float R, float G, float B, float A) GritColour(RotorWashSurface surface)
	{
		return surface switch
		{
			RotorWashSurface.Grass => (0.30f, 0.36f, 0.16f, 0.90f),
			RotorWashSurface.Hard => (0.30f, 0.29f, 0.27f, 0.80f),
			RotorWashSurface.Snow => (0.96f, 0.97f, 1.00f, 0.85f),
			RotorWashSurface.Water => (0.90f, 0.94f, 0.97f, 0.55f),
			_ => (0.28f, 0.23f, 0.17f, 0.90f)
		};
	}

	/// <summary>Grit bits are this big (m, smallest and largest). Water spray is made of bigger, softer drops.</summary>
	public static (float Min, float Max) GritSize(RotorWashSurface surface)
	{
		return surface == RotorWashSurface.Water ? (0.25f, 0.7f) : (0.03f, 0.11f);
	}

	/// <summary>
	/// The part of the day colour the unlit dust shows, from the ambient light's luminance and the
	/// brightness setting: dark at night, full by day.
	/// </summary>
	public static float LightFactor(float ambientLuminance, float brightness = 1f)
	{
		if (float.IsNaN(ambientLuminance) || float.IsNaN(brightness))
		{
			return 1f;
		}

		float light = Clamp(ambientLuminance / DaylightAmbientLuminance, MinLight, 1f);
		return Clamp(light * brightness, 0f, 1.5f);
	}

	/// <summary>
	/// A soft, cloudy puff for the dust sprite (alpha only, row by row, size × size). The edge is
	/// fully clear, the middle dense, with a deterministic billowy noise so it does not look like a disc.
	/// </summary>
	public static float[] PuffAlpha(int size, uint seed = 4242u)
	{
		if (size < 4)
		{
			throw new ArgumentOutOfRangeException(nameof(size));
		}

		var alpha = new float[size * size];
		float half = (size - 1) * 0.5f;
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				float dx = (x - half) / half;
				float dy = (y - half) / half;
				float r = MathF.Sqrt(dx * dx + dy * dy);
				// The edge wobbles with the angle, so the puff is not round.
				float angle = MathF.Atan2(dy, dx);
				float edge = 0.86f + 0.08f * MathF.Sin(3f * angle + 0.7f) + 0.05f * MathF.Sin(5f * angle + 2.1f);
				float falloff = 1f - Smooth(Clamp01(r / edge));
				float billow = 0.55f + 0.45f * Fbm(x * 4f / size, y * 4f / size, seed);
				alpha[y * size + x] = r >= 0.999f ? 0f : Clamp01(falloff * billow * 1.25f);
			}
		}

		return alpha;
	}

	private static float SafeHeight(float hubHeight)
	{
		return float.IsNaN(hubHeight) || float.IsInfinity(hubHeight) ? 0f : Math.Max(0f, hubHeight);
	}

	private static float Smooth(float t)
	{
		return t * t * (3f - 2f * t);
	}

	private static float Fbm(float x, float y, uint seed)
	{
		float sum = 0f, amplitude = 0.5f, total = 0f;
		for (int octave = 0; octave < 4; octave++)
		{
			sum += amplitude * ValueNoise(x, y, seed + (uint)octave * 101u);
			total += amplitude;
			x *= 2f;
			y *= 2f;
			amplitude *= 0.5f;
		}

		return sum / total;
	}

	private static float ValueNoise(float x, float y, uint seed)
	{
		int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
		float fx = Smooth(x - x0), fy = Smooth(y - y0);
		float a = Hash(x0, y0, seed), b = Hash(x0 + 1, y0, seed);
		float c = Hash(x0, y0 + 1, seed), d = Hash(x0 + 1, y0 + 1, seed);
		float top = a + (b - a) * fx;
		float bottom = c + (d - c) * fx;
		return top + (bottom - top) * fy;
	}

	private static float Hash(int x, int y, uint seed)
	{
		unchecked
		{
			uint h = (uint)x * 374761393u + (uint)y * 668265263u + seed * 2246822519u;
			h = (h ^ (h >> 13)) * 1274126177u;
			h ^= h >> 16;
			return (h & 0xFFFFFF) / 16777215f;
		}
	}

	private static float Clamp01(float value)
	{
		return Clamp(value, 0f, 1f);
	}

	private static float Clamp(float value, float min, float max)
	{
		return value < min ? min : value > max ? max : value;
	}
}
