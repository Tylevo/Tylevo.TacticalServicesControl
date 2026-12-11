using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Where the development follow camera sits: behind the player's chest along the look and a little
/// above, as far out as a sphere can travel from the chest without meeting a wall or the ground, and
/// eased back out once the way is clear again. Pure, so the regression tests run it;
/// <see cref="FultonFollowCamera"/> puts the game's camera there.
/// </summary>
internal static class FultonFollowView
{
	/// <summary>The point the camera turns round and looks at, this far above the player's feet, m (the chest, and on the line the chest ring).</summary>
	public const float PivotHeight = 1.3f;
	/// <summary>The steepest look the camera follows up, degrees (EFT's pitch, positive down): lower, it would be under the ground.</summary>
	public const float MinPitch = -45f;
	/// <summary>The steepest look the camera follows down, degrees: steeper, it would look straight down on the head.</summary>
	public const float MaxPitch = 75f;
	/// <summary>How far the camera keeps from walls and the ground, m (the radius of the sphere cast out from the chest).</summary>
	public const float Clearance = 0.25f;
	/// <summary>Pushed in by a wall, the camera comes back out this fast once the way is clear, m/s.</summary>
	public const float EaseOutSpeed = 3f;

	/// <summary>
	/// The look's direction for EFT's look angles (MovementContext.Rotation): yaw in degrees from +Z
	/// toward +X, pitch in degrees, positive looking down, held within <see cref="MinPitch"/> to
	/// <see cref="MaxPitch"/>. The same as Unity's Quaternion.Euler(pitch, yaw, 0) applied to +Z.
	/// </summary>
	public static Vector3 Direction(float yawDegrees, float pitchDegrees)
	{
		float yaw = yawDegrees * (MathF.PI / 180f);
		float pitch = Math.Clamp(float.IsFinite(pitchDegrees) ? pitchDegrees : 0f, MinPitch, MaxPitch) * (MathF.PI / 180f);
		if (!float.IsFinite(yaw))
		{
			yaw = 0f;
		}

		float level = MathF.Cos(pitch);
		return new Vector3(MathF.Sin(yaw) * level, -MathF.Sin(pitch), MathF.Cos(yaw) * level);
	}

	/// <summary>Where the camera would sit with nothing in the way: <paramref name="distance"/> behind the pivot along the look, <paramref name="height"/> above that.</summary>
	public static Vector3 Wanted(Vector3 pivot, Vector3 look, float distance, float height) =>
		pivot - look * distance + Vector3.UnitY * height;

	/// <summary>
	/// How far out from the pivot to hold the camera this frame, along the way to where it wants to be
	/// (<paramref name="wanted"/> metres out): never further than is clear (<paramref name="clear"/>,
	/// the sphere cast's distance), pulled in at once, and back out no faster than <see cref="EaseOutSpeed"/>.
	/// The first frame (<paramref name="previous"/> not a number) starts where it may.
	/// </summary>
	public static float Hold(float previous, float clear, float wanted, float deltaTime)
	{
		float limit = MathF.Max(0f, MathF.Min(float.IsFinite(clear) ? clear : wanted, wanted));
		if (!float.IsFinite(previous) || previous >= limit)
		{
			return limit;
		}

		return MathF.Min(limit, previous + EaseOutSpeed * MathF.Max(0f, deltaTime));
	}
}
