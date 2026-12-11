using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The wind's part in a pickup, free of Unity so it can be tested. EFT gives the raid's wind as a
/// horizontal vector whose length runs from 0 (calm) to about 1 (the strongest it draws trees
/// bending), pointing the way the air moves (world X and Z). The balloon streams downwind, its line
/// leaning further the stronger the wind, and the pickup aircraft flies its approach into the wind,
/// as the real crews did, so it meets the leaning line head on.
/// </summary>
public static class FultonWindMath
{
	/// <summary>Below this the air counts as calm: the line stands straight up and the approach is chosen by the view.</summary>
	public const float CalmStrength = 0.12f;
	/// <summary>Steepest lean drawn (the planner accepts up to FultonFlightPlanner.MaxLeanDegrees).</summary>
	public const float MaxLeanDegrees = 16f;
	/// <summary>An approach this far off into-wind still meets the leaning line along its axis (the rest is ignored).</summary>
	public const float MaxApproachOffWindDegrees = 45f;

	/// <summary>The balloon line's lean from vertical in wind of <paramref name="strength"/>.</summary>
	public static float LeanDegrees(float strength)
	{
		if (float.IsNaN(strength) || strength <= CalmStrength)
		{
			return 0f;
		}

		// Drag on the envelope and line grows faster than linearly with the wind.
		return Math.Min(MaxLeanDegrees, 28f * MathF.Pow(Math.Min(strength, 1.5f), 1.5f));
	}

	public static bool IsWindy(float strength) => !float.IsNaN(strength) && strength > CalmStrength;

	/// <summary>Yaw (degrees from +Z toward +X) of a heading into a wind blowing toward (<paramref name="x"/>, <paramref name="z"/>).</summary>
	public static float IntoWindYaw(float x, float z) => Repeat(MathF.Atan2(-x, -z) * (180f / MathF.PI), 360f);

	/// <summary>Yaw (degrees from +Z toward +X) the wind blows toward.</summary>
	public static float DownwindYaw(float x, float z) => Repeat(MathF.Atan2(x, z) * (180f / MathF.PI), 360f);

	/// <summary>
	/// How much of a <paramref name="leanDegrees"/> lean lies along an approach whose heading is
	/// <paramref name="offWindDegrees"/> off into-wind; none beyond <see cref="MaxApproachOffWindDegrees"/>,
	/// where the pickup is flown as in calm air.
	/// </summary>
	public static float LeanAlongApproach(float leanDegrees, float offWindDegrees)
	{
		float off = MathF.Abs(DeltaAngle(0f, offWindDegrees));
		if (off > MaxApproachOffWindDegrees || leanDegrees <= 0f)
		{
			return 0f;
		}

		// Rounded to a tenth of a degree so neighbouring headings share a plan.
		return MathF.Round(leanDegrees * MathF.Cos(off * MathF.PI / 180f) * 10f) / 10f;
	}

	internal static float DeltaAngle(float from, float to)
	{
		float d = Repeat(to - from, 360f);
		return d > 180f ? d - 360f : d;
	}

	private static float Repeat(float t, float length) => t - MathF.Floor(t / length) * length;
}
