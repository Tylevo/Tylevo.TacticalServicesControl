using System;

// The regression tests compile this file with null checks on; the plugin does not.
#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The math of the Uplink model "Wrist": your left forearm comes up so that the tablet's glass is in front of your
/// eyes and faces them, and the TSC screen goes onto that glass. Eye space: x right, y up, z ahead, in metres.
/// Forearm space: the bone "Base HumanLForearm1", with the hand toward -x. Tablet space as in UplinkTabletData.
/// No Unity types (regression tests). A rotation here has the same four numbers as Unity's (x, y, z, w), so the
/// plugin copies them across one for one.
/// </summary>
internal static class UplinkWristMath
{
	/// <summary>Where the centre of the glass goes in the eye space: a little left and down, 20 cm ahead.</summary>
	public static readonly V3 GlassInView = new(-0.045f, -0.035f, 0.20f);

	/// <summary>The glass can slide along its eye ray by these shares, so that the arm reaches it with less turn.</summary>
	public const float NearShare = 0.9f;
	public const float FarShare = 1.35f;

	/// <summary>The cost of a slide, in degrees of turn for each 100 % of slide.</summary>
	public const float SlideCost = 35f;

	public const float RaiseSeconds = 0.35f;
	public const float MaxRollDegrees = 100f;

	/// <summary>Where the right hand goes while the left wrist is up: down at your side, out of view.</summary>
	public static readonly V3 RightHandAway = new(0.20f, -0.62f, 0.05f);

	/// <summary>Where the left hand goes while you sprint: down at your side, out of view. The wrist comes back up after.</summary>
	public static readonly V3 LeftHandAway = new(-0.20f, -0.62f, 0.05f);

	/// <summary>The time for the wrist to go down when you start to sprint, and to come back up when you stop.</summary>
	public const float SprintLowerSeconds = 0.25f;

	/// <summary>
	/// The turn of the TSC screen on the arm tablet. The old screen's (x, y, z) go to the tablet's (y, x, -z): the
	/// screen's top goes to the tablet's +Y and its right side to the tablet's +X (the keypad end).
	/// </summary>
	public static readonly Q ScreenTurn = new(0.70710678f, 0.70710678f, 0f, 0f);

	/// <summary>The left wrist's pose in the eye space.</summary>
	public struct Hold
	{
		public V3 Elbow;
		public Q Forearm;
		public V3 Hand;
		public V3 Glass;
		public bool Reached;
		public float SwingDegrees;
	}

	/// <summary>From 0 to 1, smooth at both ends.</summary>
	public static float Weight(float raise)
	{
		float t = raise < 0f ? 0f : raise > 1f ? 1f : raise;
		return t * t * (3f - 2f * t);
	}

	/// <summary>The tablet's turn in the eye space: the glass faces the eye, the tablet's X goes right and Y goes up.</summary>
	public static Q TabletInView(V3 glass)
	{
		V3 z = glass.Normalized(new V3(0f, 0f, 1f));
		V3 x = new V3(1f, 0f, 0f) - z * z.X;
		if (x.Length < 1e-4f)
		{
			x = V3.Cross(new V3(0f, 1f, 0f), z);
		}

		x = x.Normalized(new V3(1f, 0f, 0f));
		V3 y = V3.Cross(z, x);
		return Q.FromAxes(x, y, z);
	}

	/// <summary>The forearm bone's turn in the eye space that gives the tablet the turn above.</summary>
	public static Q ForearmInView(V3 glass, Q turn)
	{
		return (TabletInView(glass) * turn.Inverse()).Normalized();
	}

	/// <summary>
	/// The elbow, forearm and hand for the glass at this place. The glass stays where it is wanted and the forearm
	/// swings about it, as little as possible, until the elbow is one upper-arm length from the shoulder. If no swing
	/// can do it, the glass moves along the line from the shoulder until the arm reaches it.
	/// </summary>
	public static Hold Solve(V3 shoulder, float upperArm, float forearm, V3 glassInForearm, Q forearmInView, V3 glass)
	{
		forearmInView = forearmInView.Normalized();
		upperArm = Math.Max(0.05f, upperArm);
		float reach = glassInForearm.Length;
		V3 elbowWanted = glass - forearmInView.Rotate(glassInForearm);
		V3 fromShoulder = glass - shoulder;
		float distance = fromShoulder.Length;
		if (distance < 1e-5f)
		{
			fromShoulder = new V3(0f, 0f, 1f);
			distance = 1f;
		}

		V3 axis = fromShoulder / distance;
		bool reached = true;
		float far = (upperArm + reach) * 0.999f;
		float near = Math.Abs(upperArm - reach) * 1.001f + 0.001f;
		if (distance > far || distance < near)
		{
			float moved = distance > far ? far : near;
			V3 newGlass = shoulder + axis * moved;
			elbowWanted += newGlass - glass;
			glass = newGlass;
			distance = moved;
			reached = false;
		}

		// The elbow is on the circle where the shoulder's sphere (upper arm) meets the glass's sphere (reach).
		float along = (distance * distance + upperArm * upperArm - reach * reach) / (2f * distance);
		float radius = (float)Math.Sqrt(Math.Max(0f, upperArm * upperArm - along * along));
		V3 centre = shoulder + axis * along;
		V3 side = elbowWanted - centre;
		side -= axis * V3.Dot(side, axis);
		if (side.Length < 1e-5f)
		{
			side = new V3(0f, -1f, 0f) - axis * axis.Y;
			if (side.Length < 1e-5f)
			{
				side = new V3(1f, 0f, 0f) - axis * axis.X;
			}
		}

		V3 elbow = centre + side.Normalized(new V3(0f, -1f, 0f)) * radius;
		Q swing = Q.FromTo(elbowWanted - glass, elbow - glass);
		Q turned = (swing * forearmInView).Normalized();
		return new Hold
		{
			Elbow = elbow,
			Forearm = turned,
			Hand = elbow + turned.Rotate(new V3(-forearm, 0f, 0f)),
			Glass = glass,
			Reached = reached,
			SwingDegrees = swing.AngleDegrees
		};
	}

	/// <summary>
	/// The share of the wanted distance (NearShare to FarShare) at which the arm needs the least swing; a slide costs
	/// a little too, so that the glass stays near its place when the swing is the same.
	/// </summary>
	public static float BestShare(V3 shoulder, float upperArm, float forearm, V3 glassInForearm, Q turn, V3 glassWanted)
	{
		Q forearmInView = ForearmInView(glassWanted, turn);
		float Cost(float share)
		{
			Hold hold = Solve(shoulder, upperArm, forearm, glassInForearm, forearmInView, glassWanted * share);
			return (hold.Reached ? 0f : 1000f) + hold.SwingDegrees + SlideCost * Math.Abs(share - 1f);
		}

		// Golden-section search: the answer moves smoothly when the shoulder moves.
		const float golden = 0.618034f;
		float a = NearShare;
		float b = FarShare;
		float c = b - golden * (b - a);
		float d = a + golden * (b - a);
		float fc = Cost(c);
		float fd = Cost(d);
		for (int i = 0; i < 24; i++)
		{
			if (fc < fd)
			{
				b = d;
				d = c;
				fd = fc;
				c = b - golden * (b - a);
				fc = Cost(c);
			}
			else
			{
				a = c;
				c = d;
				fc = fd;
				d = a + golden * (b - a);
				fd = Cost(d);
			}
		}

		return (a + b) * 0.5f;
	}

	/// <summary>The roll about the forearm (from the elbow to the hand) that turns this forearm's +y onto the wanted one.</summary>
	public static float RollDegrees(Q have, Q want)
	{
		V3 axis = have.Rotate(new V3(-1f, 0f, 0f)).Normalized(new V3(-1f, 0f, 0f));
		V3 now = have.Rotate(new V3(0f, 1f, 0f));
		V3 wanted = want.Rotate(new V3(0f, 1f, 0f));
		now -= axis * V3.Dot(now, axis);
		wanted -= axis * V3.Dot(wanted, axis);
		if (now.Length < 1e-4f || wanted.Length < 1e-4f)
		{
			return 0f;
		}

		now = now.Normalized(now);
		wanted = wanted.Normalized(wanted);
		float degrees = (float)(Math.Atan2(V3.Dot(V3.Cross(now, wanted), axis), V3.Dot(now, wanted)) * 180.0 / Math.PI);
		return Math.Max(-MaxRollDegrees, Math.Min(MaxRollDegrees, degrees));
	}

	/// <summary>The normal of the arm's plane, as the game's arm solver takes it.</summary>
	public static V3 BendNormal(V3 shoulder, V3 elbow, V3 hand)
	{
		return V3.Cross(elbow - shoulder, hand - shoulder);
	}

	/// <summary>
	/// Where the old screen goes in the arm tablet's space so that its picture lies on the arm tablet's glass. x, y
	/// and z are where the tablet's origin went on the old phone body, and scale is the hand-held tablet's size.
	/// </summary>
	public static V3 ScreenPosition(float x, float y, float z, float scale)
	{
		return new V3(-y / scale, -x / scale, z / scale);
	}

	public static float ScreenScale(float scale) => 1f / scale;

	public readonly struct V3
	{
		public readonly float X;
		public readonly float Y;
		public readonly float Z;

		public V3(float x, float y, float z)
		{
			X = x;
			Y = y;
			Z = z;
		}

		public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);

		public V3 Normalized(V3 fallback)
		{
			float length = Length;
			return length > 1e-6f ? this / length : fallback;
		}

		public static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

		public static V3 Cross(V3 a, V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

		public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
		public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
		public static V3 operator -(V3 a) => new(-a.X, -a.Y, -a.Z);
		public static V3 operator *(V3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
		public static V3 operator /(V3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);
	}

	/// <summary>A rotation (unit quaternion), with Unity's product and Unity's way to turn a point.</summary>
	public readonly struct Q
	{
		public readonly float X;
		public readonly float Y;
		public readonly float Z;
		public readonly float W;

		public Q(float x, float y, float z, float w)
		{
			X = x;
			Y = y;
			Z = z;
			W = w;
		}

		public static Q Identity => new(0f, 0f, 0f, 1f);

		/// <summary>First b, then a (as Unity's a * b).</summary>
		public static Q operator *(Q a, Q b) => new(
			a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
			a.W * b.Y + a.Y * b.W + a.Z * b.X - a.X * b.Z,
			a.W * b.Z + a.Z * b.W + a.X * b.Y - a.Y * b.X,
			a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

		public V3 Rotate(V3 v)
		{
			var u = new V3(X, Y, Z);
			V3 t = V3.Cross(u, v) * 2f;
			return v + t * W + V3.Cross(u, t);
		}

		public Q Inverse() => new(-X, -Y, -Z, W);

		public Q Normalized()
		{
			float length = (float)Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
			return length > 1e-8f ? new Q(X / length, Y / length, Z / length, W / length) : Identity;
		}

		public float AngleDegrees => (float)(2.0 * Math.Acos(Math.Min(1.0, Math.Abs(W))) * 180.0 / Math.PI);

		public static Q AxisAngle(V3 axis, float degrees)
		{
			V3 n = axis.Normalized(new V3(1f, 0f, 0f));
			double half = degrees * Math.PI / 360.0;
			float s = (float)Math.Sin(half);
			return new Q(n.X * s, n.Y * s, n.Z * s, (float)Math.Cos(half));
		}

		/// <summary>The rotation that sends the axes x, y and z (orthonormal, right-handed) onto these three.</summary>
		public static Q FromAxes(V3 x, V3 y, V3 z)
		{
			float m00 = x.X, m10 = x.Y, m20 = x.Z;
			float m01 = y.X, m11 = y.Y, m21 = y.Z;
			float m02 = z.X, m12 = z.Y, m22 = z.Z;
			float trace = m00 + m11 + m22;
			Q q;
			if (trace > 0f)
			{
				float s = (float)Math.Sqrt(trace + 1f) * 2f;
				q = new Q((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
			}
			else if (m00 > m11 && m00 > m22)
			{
				float s = (float)Math.Sqrt(1f + m00 - m11 - m22) * 2f;
				q = new Q(0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
			}
			else if (m11 > m22)
			{
				float s = (float)Math.Sqrt(1f + m11 - m00 - m22) * 2f;
				q = new Q((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
			}
			else
			{
				float s = (float)Math.Sqrt(1f + m22 - m00 - m11) * 2f;
				q = new Q((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
			}

			return q.Normalized();
		}

		/// <summary>The smallest rotation that turns the direction "from" onto the direction "to".</summary>
		public static Q FromTo(V3 from, V3 to)
		{
			V3 a = from.Normalized(new V3(1f, 0f, 0f));
			V3 b = to.Normalized(new V3(1f, 0f, 0f));
			float dot = V3.Dot(a, b);
			if (dot >= 1f - 1e-7f)
			{
				return Identity;
			}

			if (dot <= -1f + 1e-7f)
			{
				V3 side = V3.Cross(new V3(1f, 0f, 0f), a);
				if (side.Length < 1e-4f)
				{
					side = V3.Cross(new V3(0f, 1f, 0f), a);
				}

				side = side.Normalized(new V3(0f, 0f, 1f));
				return new Q(side.X, side.Y, side.Z, 0f);
			}

			V3 c = V3.Cross(a, b);
			float s = (float)Math.Sqrt((1f + dot) * 2f);
			return new Q(c.X / s, c.Y / s, c.Z / s, s * 0.5f).Normalized();
		}
	}
}
