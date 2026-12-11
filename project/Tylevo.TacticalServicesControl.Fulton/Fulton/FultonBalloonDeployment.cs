using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>The balloon at one moment of the launch.</summary>
public readonly struct FultonBalloonPhase
{
	public FultonBalloonPhase(bool visible, float scale, float climb, Vector2 wobble)
	{
		Visible = visible;
		Scale = scale;
		Climb = climb;
		Wobble = wobble;
	}

	public bool Visible { get; }
	/// <summary>The envelope's size: the packed balloon (<see cref="FultonBalloonLaunch.PackedScale"/>) to full (1).</summary>
	public float Scale { get; }
	/// <summary>How far the line's ring has come from the kit's mouth to its station, 0..1.</summary>
	public float Climb { get; }
	/// <summary>Pitch (X) and roll (Y) of the filling envelope, degrees, dying away as it fills.</summary>
	public Vector2 Wobble { get; }
}

/// <summary>
/// Round 20, from your idea of 2026-10-25 ("change it from a blimp to a more robust fast deploy version ... where it
/// shoots out the top instead of slowly deploying"): when the kit has opened (<see cref="LaunchTime"/>) the canister's
/// charge kicks its lid open and fires the packed balloon out of its mouth (<see cref="FireTime"/>); it fills in about a
/// second on the way up and is on its station when the rise is over (round 21: the clips stay on the can's line tube
/// until the snatch, FultonLineTail). Pure and deterministic; times are sequence seconds (zero when the kit starts to open).
/// </summary>
public static class FultonBalloonLaunch
{
	/// <summary>The packed balloon's size, of full size, as it leaves the mouth.</summary>
	public const float PackedScale = 0.12f;
	/// <summary>It leaves the mouth this long after the lid is kicked (the lid is past standing by then).</summary>
	public const float FireDelay = 0.06f;
	/// <summary>From leaving the mouth to full size.</summary>
	public const float FillSeconds = 1.1f;
	/// <summary>How fast it leaves the mouth, m/s.</summary>
	public const float MuzzleSpeed = 14f;
	/// <summary>The kicked lid reaches the wall this long after the launch, and bounces off it twice.</summary>
	public const float LidSwingSeconds = 0.16f;
	private const float LidDamping = 0.126f;
	/// <summary>The balloon is clear of the kit this long after it is fired (1.4 m up): the harness under it shows and can be reached.</summary>
	public const float ClearSeconds = 0.1f;

	public static float LaunchTime(float kitDeploySeconds) => kitDeploySeconds;

	public static float FireTime(float kitDeploySeconds) => kitDeploySeconds + FireDelay;

	public static float RiseEndTime(float kitDeploySeconds, float balloonRiseSeconds) => kitDeploySeconds + balloonRiseSeconds;

	/// <summary>When the balloon is clear of the kit's mouth.</summary>
	public static float ClearOfKitTime(float kitDeploySeconds) => FireTime(kitDeploySeconds) + ClearSeconds;

	/// <summary>
	/// The lid's angle from closed, degrees, <paramref name="sinceLaunch"/> seconds after the kick: thrown open, it hits
	/// the wall at <see cref="LidSwingSeconds"/> as it comes down the side to <paramref name="openDegrees"/>, bounces off it
	/// twice and rests there.
	/// </summary>
	public static float LidDegrees(float sinceLaunch, float openDegrees)
	{
		if (!(sinceLaunch > 0f))
		{
			return 0f;
		}

		float omega = MathF.PI / (2f * LidSwingSeconds);
		return openDegrees * (1f - MathF.Exp(-sinceLaunch / LidDamping) * MathF.Abs(MathF.Cos(omega * sinceLaunch)));
	}

	/// <summary>
	/// The balloon at <paramref name="clock"/>, for a climb of <paramref name="pathMeters"/> from the mouth to the line's ring
	/// at its station: it leaves the mouth at <see cref="MuzzleSpeed"/>, speeds up and slows to a stop on the station at the
	/// end of the rise, filling to full size in <see cref="FillSeconds"/>.
	/// </summary>
	public static FultonBalloonPhase Evaluate(float clock, float kitDeploySeconds, float balloonRiseSeconds, float pathMeters)
	{
		float fire = FireTime(kitDeploySeconds);
		if (clock < fire)
		{
			return new FultonBalloonPhase(false, PackedScale, 0f, Vector2.Zero);
		}

		float t = clock - fire;
		float fill = Math.Clamp(t / FillSeconds, 0f, 1f);
		float grow = 1f - (1f - fill) * (1f - fill) * (1f - fill);
		float scale = PackedScale + (1f - PackedScale) * grow;
		float duration = Math.Max(0.2f, RiseEndTime(kitDeploySeconds, balloonRiseSeconds) - fire);
		return new FultonBalloonPhase(true, scale, Climb(t / duration, StartSlope(duration, pathMeters)), Wobble(t));
	}

	/// <summary>The climb's start, as a share of its average pace: the mouth's speed over the climb's average speed.</summary>
	public static float StartSlope(float duration, float pathMeters) =>
		Math.Clamp(MuzzleSpeed * duration / Math.Max(1f, pathMeters), 0.2f, 2.5f);

	/// <summary>
	/// The share of the climb at <paramref name="u"/> of its time (0..1): leaving at <paramref name="startSlope"/> times
	/// the average pace and stopping on the station (a cubic: no jump, no overshoot, monotonic for slopes up to 3).
	/// </summary>
	public static float Climb(float u, float startSlope)
	{
		float x = Math.Clamp(u, 0f, 1f);
		float k = startSlope;
		return k * x + (3f - 2f * k) * x * x + (k - 2f) * x * x * x;
	}

	/// <summary>The envelope rocking as it fills, degrees (pitch, roll), gone within about two seconds.</summary>
	public static Vector2 Wobble(float sinceFired)
	{
		if (!(sinceFired > 0f))
		{
			return Vector2.Zero;
		}

		float fade = MathF.Exp(-sinceFired / 0.45f);
		return new Vector2(9f * fade * MathF.Sin(2f * MathF.PI * 2.2f * sinceFired), 7f * fade * MathF.Sin(2f * MathF.PI * 1.7f * sinceFired + 0.9f));
	}
}
