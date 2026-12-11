using EFT.Weather;
using System;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The raid's wind as a pickup sees it (see <see cref="FultonWindMath"/>).</summary>
public readonly struct FultonWind
{
	public FultonWind(Vector2 vector)
	{
		Vector = float.IsNaN(vector.x) || float.IsNaN(vector.y) ? Vector2.zero : vector;
	}

	/// <summary>EFT's wind: world (x, z) the air moves toward, length 0 (calm) to about 1.</summary>
	public Vector2 Vector { get; }
	public float Strength => Vector.magnitude;
	public bool IsWindy => FultonWindMath.IsWindy(Strength);

	/// <summary>Horizontal unit direction the wind blows toward (zero in calm air).</summary>
	public Vector3 Downwind => IsWindy ? new Vector3(Vector.x, 0f, Vector.y).normalized : Vector3.zero;

	public float IntoWindYaw => FultonWindMath.IntoWindYaw(Vector.x, Vector.y);
	public float LeanDegrees => FultonWindMath.LeanDegrees(Strength);

	public override string ToString() =>
		IsWindy ? $"wind ({Vector.x:0.00}, {Vector.y:0.00}) strength {Strength:0.00} from yaw {IntoWindYaw:0} deg, lean {LeanDegrees:0.0} deg"
			: $"calm (wind {Strength:0.00})";
}

/// <summary>Reads the raid's wind and how dark it is. Never throws: calm and daylight when unknown.</summary>
public static class FultonWeather
{
	public static FultonWind CaptureWind()
	{
		try
		{
			IWeatherCurve curve = WeatherController.Instance != null ? WeatherController.Instance.WeatherCurve : null;
			if (curve != null)
			{
				return new FultonWind(curve.Wind);
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton could not read the wind: {ex.Message}");
		}

		return new FultonWind(Vector2.zero);
	}

	/// <summary>0 by day to 1 at night (FultonLampPattern.Darkness of the sun's height).</summary>
	public static float Darkness()
	{
		try
		{
			if (MonoBehaviourSingleton<TOD_Sky>.Instantiated)
			{
				TOD_Sky sky = MonoBehaviourSingleton<TOD_Sky>.Instance;
				if (sky != null)
				{
					Vector3 sun = sky.SunDirection;
					float altitude = Mathf.Asin(Mathf.Clamp(sun.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
					return FultonLampPattern.Darkness(altitude);
				}
			}
		}
		catch (Exception)
		{
			// Lights are cosmetic: fall back to daylight.
		}

		return 0f;
	}
}
