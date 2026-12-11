using System;

// The regression tests compile this file with null checks on; the plugin does not.
#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Where the Uplink tablet goes in place of the old phone body. All numbers are in the space of the old
/// phone body ("PowerButton"), which is also the space of the old "Screen": metres, +z is the front.
/// </summary>
internal readonly struct UplinkTabletPlacement
{
	public readonly float Scale;

	/// <summary>Where the tablet's origin goes: the picture's centre on the glass.</summary>
	public readonly float X;
	public readonly float Y;
	public readonly float Z;

	/// <summary>The plane of the new picture, a little in front of the glass.</summary>
	public readonly float PictureZ;

	/// <summary>Half the picture's size along the body's x and y.</summary>
	public readonly float PictureHalfX;
	public readonly float PictureHalfY;

	public UplinkTabletPlacement(float scale, float x, float y, float z, float pictureZ, float pictureHalfX, float pictureHalfY)
	{
		Scale = scale;
		X = x;
		Y = y;
		Z = z;
		PictureZ = pictureZ;
		PictureHalfX = pictureHalfX;
		PictureHalfY = pictureHalfY;
	}
}

/// <summary>
/// Fits the tablet to the old phone. The tablet lies as the old phone did: its long side along the phone's
/// length, the key pad end at the bottom (-y, where the old phone has its wider lower edge), the glass to the
/// front (+z). It is made as wide as the old phone, so the left hand holds it as it held the phone. Its glass goes
/// where the old screen was, so the right hand's tap and the left thumb stay on the glass; the thicker tablet
/// goes back into the palm, where the view does not see it. This file has no Unity types (regression tests).
/// </summary>
internal static class UplinkTabletFit
{
	/// <summary>
	/// The tablet's turn in the body's space: a half turn about the axis (1, -1, 0), as a Unity quaternion
	/// (x, y, z, w). It sends tablet +X to -y, +Y to -x and +Z to -z.
	/// </summary>
	public const float TurnX = 0.70710678f;
	public const float TurnY = -0.70710678f;
	public const float TurnZ = 0f;
	public const float TurnW = 0f;

	public const float MinScale = 1f;
	public const float MaxScale = 2.5f;

	/// <summary>The picture's two triangles, in the order of the old screen's, so that they face the front.</summary>
	public static readonly int[] PictureTriangles = { 0, 1, 2, 0, 2, 3 };

	public static bool TryFit(
		float[]? bodyMin,
		float[]? bodyMax,
		float screenZ,
		UplinkTabletData? tablet,
		out UplinkTabletPlacement placement,
		out string? problem)
	{
		placement = default;
		if (tablet == null || bodyMin == null || bodyMax == null || bodyMin.Length != 3 || bodyMax.Length != 3)
		{
			problem = "the fit has no tablet or no phone size";
			return false;
		}

		for (int i = 0; i < 3; i++)
		{
			if (!IsFinite(bodyMin[i]) || !IsFinite(bodyMax[i]))
			{
				problem = "the old phone's size is not a finite number";
				return false;
			}
		}

		if (!IsFinite(screenZ))
		{
			problem = "the old screen's place is not a finite number";
			return false;
		}

		float width = bodyMax[0] - bodyMin[0];
		float length = bodyMax[1] - bodyMin[1];
		float depth = bodyMax[2] - bodyMin[2];
		if (!(width > 0.02f && width < 0.3f && length > width && length < 0.5f && depth > 0.002f && depth < width))
		{
			problem = $"the old phone's size is not a phone's ({width:F4} x {length:F4} x {depth:F4} m)";
			return false;
		}

		if (!(screenZ >= bodyMin[2] && screenZ <= bodyMax[2] + 0.001f))
		{
			problem = $"the old screen ({screenZ:F4} m) is not at the front of the old phone ({bodyMin[2]:F4} to {bodyMax[2]:F4} m)";
			return false;
		}

		float tabletWidth = tablet.BoundsMax[1] - tablet.BoundsMin[1];
		if (!(tabletWidth > 0.005f))
		{
			problem = "the tablet has no width";
			return false;
		}

		float scale = width / tabletWidth;
		if (!(scale >= MinScale && scale <= MaxScale))
		{
			problem = $"the tablet would be {scale:F2} times its real size (allowed {MinScale:F1} to {MaxScale:F1})";
			return false;
		}

		float tabletCentreX = (tablet.BoundsMin[0] + tablet.BoundsMax[0]) * 0.5f;
		float tabletCentreY = (tablet.BoundsMin[1] + tablet.BoundsMax[1]) * 0.5f;
		float x = (bodyMin[0] + bodyMax[0]) * 0.5f + scale * tabletCentreY;
		float y = (bodyMin[1] + bodyMax[1]) * 0.5f + scale * tabletCentreX;
		float z = screenZ;
		float halfX = scale * tablet.PictureHalfHeight;
		float halfY = scale * tablet.PictureHalfWidth;
		if (x - halfX < bodyMin[0] || x + halfX > bodyMax[0] || y - halfY < bodyMin[1] || y + halfY > bodyMax[1])
		{
			problem = "the tablet's picture would not lie inside the old phone's outline";
			return false;
		}

		placement = new UplinkTabletPlacement(scale, x, y, z, z + scale * tablet.PictureLift, halfX, halfY);
		problem = null;
		return true;
	}

	/// <summary>Sends a point from tablet space into the body's space, with the same turn as the quaternion.</summary>
	public static void ToBody(in UplinkTabletPlacement placement, float tx, float ty, float tz,
		out float x, out float y, out float z)
	{
		x = placement.X - placement.Scale * ty;
		y = placement.Y - placement.Scale * tx;
		z = placement.Z - placement.Scale * tz;
	}

	/// <summary>
	/// The picture's four corners (x, y, z each) and their uv (u, v each), in the order of the old screen's:
	/// (+x, top), (-x, top), (-x, bottom), (+x, bottom). As on the old screen, +x is u 0 and the top is v 1,
	/// so every TSC screen shows the same way up as before.
	/// </summary>
	public static void PictureCorners(in UplinkTabletPlacement placement, float[]? corners, float[]? uvs)
	{
		if (corners == null || corners.Length != 12 || uvs == null || uvs.Length != 8)
		{
			throw new ArgumentException("the picture needs 12 corner numbers and 8 uv numbers");
		}

		float left = placement.X + placement.PictureHalfX;
		float right = placement.X - placement.PictureHalfX;
		float top = placement.Y + placement.PictureHalfY;
		float bottom = placement.Y - placement.PictureHalfY;
		float z = placement.PictureZ;
		Set(corners, 0, left, top, z);
		Set(corners, 1, right, top, z);
		Set(corners, 2, right, bottom, z);
		Set(corners, 3, left, bottom, z);
		uvs[0] = 0f; uvs[1] = 1f;
		uvs[2] = 1f; uvs[3] = 1f;
		uvs[4] = 1f; uvs[5] = 0f;
		uvs[6] = 0f; uvs[7] = 0f;
	}

	private static void Set(float[] corners, int corner, float x, float y, float z)
	{
		corners[corner * 3] = x;
		corners[corner * 3 + 1] = y;
		corners[corner * 3 + 2] = z;
	}

	private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
