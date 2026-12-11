using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Temporary pickup line renderer. Draws a sagging curve whose depth follows
/// the unused line length, so slack visibly pulls straight as tension builds,
/// plus a short travelling kink at the snatch. Width grows with camera distance
/// so the cable stays readable from the ground and from the harness.
///
/// The private rope integration in this workspace (procedural rope body, EFT
/// rope adapter and hand pose) is not part of this repository and is not
/// redistributable, so it is not linked here; see FULTON_PROGRESS.md.
/// </summary>
internal sealed class FultonTether : IDisposable
{
	private const int Segments = 28;
	/// <summary>Points on the straight belly run when the line is routed via the fairlead.</summary>
	private const int ViaSegments = 6;
	/// <summary>
	/// True line diameter (about 9 mm braided nylon). Seen from the harness in
	/// first person the line starts a hand's width from the camera, so anything
	/// thicker reads as a wedge across the view.
	/// </summary>
	private const float NearWidth = 0.009f;
	private const float PixelWidthPerMetre = 0.0016f;
	/// <summary>Within arm's reach of the camera the line thins to this (it passes the face clipped to the chest).</summary>
	private const float EyeWidth = 0.006f;
	private const float EyeReach = 0.6f;
	private const int WidthKeys = 12;

	private readonly GameObject _root;
	private readonly LineRenderer _line;
	private readonly Vector3[] _points = new Vector3[Segments + 1 + ViaSegments];
	private readonly float[] _arc = new float[Segments + 1 + ViaSegments];
	private readonly Keyframe[] _widthKeys = new Keyframe[WidthKeys];
	private readonly AnimationCurve _widthCurve = new();
	private float _kinkTime = -1f;
	private float _kinkStrength;
	private int _count;
	/// <summary>The game camera's sizes while another camera draws the line (<see cref="WidthFor"/>, <see cref="RestoreWidth"/>).</summary>
	private AnimationCurve _savedWidthCurve;
	private float _savedWidthMultiplier;
	private bool _widthSaved;

	public FultonTether()
	{
		_root = new GameObject("TSC Fulton Line");
		_line = _root.AddComponent<LineRenderer>();
		_line.useWorldSpace = true;
		_line.positionCount = Segments + 1;
		_line.alignment = LineAlignment.View;
		_line.numCapVertices = 0;
		_line.numCornerVertices = 1;
		_line.textureMode = LineTextureMode.Stretch;
		_line.shadowCastingMode = ShadowCastingMode.Off;
		_line.receiveShadows = false;
		_line.sharedMaterial = FultonPropFactory.GetMaterial(FultonPropFactory.LineColor);
		_line.startColor = FultonPropFactory.LineColor;
		_line.endColor = FultonPropFactory.LineColor;
		_line.enabled = false;
	}

	public bool Visible
	{
		get => _line != null && _line.enabled;
		set
		{
			if (_line != null)
			{
				_line.enabled = value;
			}
		}
	}

	/// <summary>Starts a snatch kink travelling from the aircraft end toward the harness.</summary>
	public void Snatch(float strength)
	{
		_kinkTime = 0f;
		_kinkStrength = Mathf.Clamp01(strength);
	}

	/// <summary>
	/// Draws the line from <paramref name="lower"/> to <paramref name="upper"/>.
	/// <paramref name="slack"/> is unused line length in metres (0 = taut).
	/// <paramref name="sway"/> is a lateral world-space offset for the mid-span.
	/// With <paramref name="via"/>, the free span ends at that point and a straight
	/// run continues to <paramref name="upper"/> (the line bearing on the belly).
	/// </summary>
	public void Draw(Vector3 lower, Vector3 upper, float slack, Vector3 sway, float deltaTime, Vector3? via = null)
	{
		if (_line == null)
		{
			return;
		}

		Vector3 spanEnd = via ?? upper;
		Vector3 span = spanEnd - lower;
		float length = span.magnitude;
		if (length < 0.01f)
		{
			_line.enabled = false;
			return;
		}

		// Parabolic sag approximating a catenary: depth d for extra length s
		// over span L is about sqrt(3 L s / 8).
		float sag = slack > 0f ? Mathf.Sqrt(3f * length * slack / 8f) : 0f;
		sag = Mathf.Min(sag, length * 0.45f);
		Vector3 sagDirection = Vector3.ProjectOnPlane(Vector3.down, span / length);
		if (sagDirection.sqrMagnitude < 1e-4f)
		{
			// Vertical line: slack bows sideways instead.
			sagDirection = sway.sqrMagnitude > 1e-6f ? sway.normalized : Vector3.right;
		}
		else
		{
			sagDirection.Normalize();
		}

		Vector3 kinkAxis = Vector3.Cross(span / length, Vector3.up);
		if (kinkAxis.sqrMagnitude < 1e-4f)
		{
			kinkAxis = Vector3.right;
		}

		kinkAxis.Normalize();
		bool kinkActive = _kinkTime >= 0f;
		if (kinkActive)
		{
			_kinkTime += deltaTime;
			if (_kinkTime > 0.9f)
			{
				_kinkTime = -1f;
				kinkActive = false;
			}
		}

		for (int i = 0; i <= Segments; i++)
		{
			float u = i / (float)Segments;
			Vector3 p = lower + span * u;
			float bow = 4f * u * (1f - u);
			p += sagDirection * (sag * bow);
			p += sway * bow;
			if (kinkActive)
			{
				// Wave travels from the aircraft (u=1) to the harness (u=0) in ~0.6 s.
				// The sin(pi u) taper keeps both ends pinned to the yoke and harness.
				float front = 1f - _kinkTime / 0.6f;
				float envelope = Mathf.Exp(-Mathf.Pow((u - front) / 0.08f, 2f));
				float amplitude = 1.6f * _kinkStrength * (1f - _kinkTime / 0.9f);
				p += kinkAxis * (amplitude * envelope * Mathf.Sin(u * 40f) * Mathf.Sin(u * Mathf.PI));
			}

			_points[i] = p;
		}

		int count = Segments + 1;
		if (via.HasValue)
		{
			for (int i = 1; i <= ViaSegments; i++)
			{
				_points[count++] = Vector3.Lerp(spanEnd, upper, i / (float)ViaSegments);
			}
		}

		_count = count;
		_line.positionCount = count;
		for (int i = 0; i < count; i++)
		{
			_line.SetPosition(i, _points[i]);
		}

		UpdateWidth();
		_line.enabled = true;
	}

	/// <summary>Draws the line through the first <paramref name="count"/> of <paramref name="points"/> as they are (round 21: the tail below the player).</summary>
	public void DrawPolyline(Vector3[] points, int count)
	{
		if (_line == null)
		{
			return;
		}

		count = Math.Min(Math.Min(count, points?.Length ?? 0), _points.Length);
		float length = 0f;
		for (int i = 1; i < count; i++)
		{
			length += Vector3.Distance(points[i - 1], points[i]);
		}

		if (count < 2 || length < 0.01f)
		{
			_line.enabled = false;
			return;
		}

		_count = count;
		_line.positionCount = count;
		for (int i = 0; i < count; i++)
		{
			_points[i] = points[i];
			_line.SetPosition(i, points[i]);
		}

		UpdateWidth();
		_line.enabled = true;
	}

	/// <summary>
	/// The point <paramref name="metres"/> along the drawn line below its upper end,
	/// and the direction back up the line there. False when the line is hidden or shorter.
	/// </summary>
	public bool TryPointFromUpper(float metres, out Vector3 point, out Vector3 up)
	{
		point = default;
		up = Vector3.up;
		if (_line == null || !_line.enabled || _count < 2)
		{
			return false;
		}

		float remaining = metres;
		for (int i = _count - 1; i > 0; i--)
		{
			Vector3 a = _points[i];
			Vector3 b = _points[i - 1];
			float segment = Vector3.Distance(a, b);
			if (segment > 1e-5f && segment >= remaining)
			{
				point = Vector3.Lerp(a, b, remaining / segment);
				up = (a - b) / segment;
				return true;
			}

			remaining -= segment;
		}

		return false;
	}

	/// <summary>
	/// Width along the line from each point's distance to the camera, so it keeps about the same
	/// thickness on screen from the harness to the aircraft: true rope width close up (a little
	/// thinner right at the face), a couple of pixels far away.
	/// </summary>
	private void UpdateWidth()
	{
		Camera camera = Camera.main;
		if (camera == null || _count < 2)
		{
			_line.widthMultiplier = NearWidth;
			_line.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);
			return;
		}

		UpdateWidth(camera.transform.position, PixelWidthPerMetre, thinAtEye: true);
	}

	/// <summary>
	/// For one other camera's render (the aircraft camera's): the line sized for a lens at <paramref name="eye"/>, about as
	/// wide on its picture everywhere (<paramref name="metresPerMetre"/> of the range, at least the rope's own width), the
	/// game camera's sizes kept for <see cref="RestoreWidth"/> right after that render.
	/// </summary>
	public void WidthFor(Vector3 eye, float metresPerMetre)
	{
		if (_line == null || !_line.enabled || _count < 2 || !(metresPerMetre > 0f))
		{
			return;
		}

		if (!_widthSaved)
		{
			_savedWidthCurve = _line.widthCurve;
			_savedWidthMultiplier = _line.widthMultiplier;
			_widthSaved = true;
		}

		UpdateWidth(eye, metresPerMetre, thinAtEye: false);
	}

	/// <summary>The game camera's sizes back after another camera's render (no-op when nothing was changed).</summary>
	public void RestoreWidth()
	{
		if (!_widthSaved)
		{
			return;
		}

		_widthSaved = false;
		if (_line != null)
		{
			_line.widthCurve = _savedWidthCurve;
			_line.widthMultiplier = _savedWidthMultiplier;
		}

		_savedWidthCurve = null;
	}

	private void UpdateWidth(Vector3 eye, float metresPerMetre, bool thinAtEye)
	{
		_arc[0] = 0f;
		for (int i = 1; i < _count; i++)
		{
			_arc[i] = _arc[i - 1] + Vector3.Distance(_points[i - 1], _points[i]);
		}

		float total = Mathf.Max(_arc[_count - 1], 1e-4f);
		float widest = NearWidth;
		for (int k = 0; k < WidthKeys; k++)
		{
			// Keys crowd toward the lower end, where the camera usually is.
			float u = Mathf.Pow(k / (float)(WidthKeys - 1), 2f);
			float width = WidthAt(u * total, eye, metresPerMetre, thinAtEye);
			_widthKeys[k] = new Keyframe(u, width);
			widest = Mathf.Max(widest, width);
		}

		for (int k = 0; k < WidthKeys; k++)
		{
			_widthKeys[k].value /= widest;
		}

		// Finite-difference tangents, so the width runs smoothly between keys instead of
		// flattening at each one.
		for (int k = 0; k < WidthKeys; k++)
		{
			int a = Mathf.Max(k - 1, 0);
			int b = Mathf.Min(k + 1, WidthKeys - 1);
			float dt = _widthKeys[b].time - _widthKeys[a].time;
			float slope = dt > 1e-6f ? (_widthKeys[b].value - _widthKeys[a].value) / dt : 0f;
			_widthKeys[k].inTangent = slope;
			_widthKeys[k].outTangent = slope;
		}

		_widthCurve.keys = _widthKeys;
		_line.widthMultiplier = widest;
		_line.widthCurve = _widthCurve;
	}

	private float WidthAt(float arc, Vector3 eye, float metresPerMetre, bool thinAtEye)
	{
		int i = 1;
		while (i < _count - 1 && _arc[i] < arc)
		{
			i++;
		}

		float span = _arc[i] - _arc[i - 1];
		Vector3 p = span > 1e-5f ? Vector3.Lerp(_points[i - 1], _points[i], (arc - _arc[i - 1]) / span) : _points[i];
		float distance = Vector3.Distance(eye, p);
		float near = thinAtEye ? Mathf.Lerp(EyeWidth, NearWidth, Mathf.Clamp01(distance / EyeReach)) : NearWidth;
		return Mathf.Max(near, distance * metresPerMetre);
	}

	public void Dispose()
	{
		if (_root != null)
		{
			Object.Destroy(_root);
		}
	}
}
