using System;
using System.Numerics;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The frame helpers that the body solver (FultonBodySolver) and the hoist's harnessed pose use.
/// They are the first three helpers of the Fulton add-on's FultonDangle, unchanged. The simulated
/// body on the line stays in the TSC Fulton add-on, so TSC keeps only these, under their own name
/// (two assemblies cannot both have a FultonDangle).
/// </summary>
public static class FultonBodyMath
{
	/// <summary>The rotation whose body axes (+X, +Y, +Z) are the given orthonormal vectors.</summary>
	public static Quaternion Basis(Vector3 right, Vector3 up, Vector3 forward)
	{
		var m = new Matrix4x4(
			right.X, right.Y, right.Z, 0f,
			up.X, up.Y, up.Z, 0f,
			forward.X, forward.Y, forward.Z, 0f,
			0f, 0f, 0f, 1f);
		return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
	}

	/// <summary>The shortest rotation taking unit <paramref name="from"/> to unit <paramref name="to"/>.</summary>
	public static Quaternion FromTo(Vector3 from, Vector3 to)
	{
		float d = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
		if (d > 0.999999f)
		{
			return Quaternion.Identity;
		}

		Vector3 axis = Vector3.Cross(from, to);
		if (d < -0.999999f || axis.LengthSquared() < 1e-12f)
		{
			axis = Vector3.Cross(from, Vector3.UnitX);
			if (axis.LengthSquared() < 1e-6f)
			{
				axis = Vector3.Cross(from, Vector3.UnitZ);
			}

			return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
		}

		return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(d));
	}

	/// <summary>
	/// The axis a knee or an elbow bends about, for the limb whose upper segment (thigh, upper arm) is
	/// along unit <paramref name="upper"/>: the body's <paramref name="right"/> across that segment.
	/// The lower segment stays square to it (knees bend back, elbows forward, whichever way the limb
	/// points), and the rig turns both bones about it.
	/// </summary>
	public static Vector3 HingeAxis(Vector3 upper, Vector3 right)
	{
		Vector3 hinge = Reject(right, upper);
		if (hinge.LengthSquared() > 1e-6f)
		{
			return Vector3.Normalize(hinge);
		}

		// Straight along the right (outside the limits): any axis square to it.
		hinge = Vector3.Cross(upper, Vector3.UnitY);
		return hinge.LengthSquared() > 1e-6f ? Vector3.Normalize(hinge) : Vector3.UnitZ;
	}

	private static Vector3 Reject(Vector3 v, Vector3 unitAxis) => v - unitAxis * Vector3.Dot(v, unitAxis);
}
