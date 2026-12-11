using System;
using System.Globalization;
using System.Numerics;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>Where on the pickup aircraft the aircraft camera sits (<see cref="FultonAircraftCameraPolicy"/>).</summary>
public enum FultonAircraftCameraMount
{
	/// <summary>Under the belly aft of the bomb bay, looking ahead and down: the fuselage's underside, the engine nacelles and the nose across the top of the picture, you below, as the aircraft comes in.</summary>
	Belly = 0,
	/// <summary>The same place beside the line's fairlead, looking back and down: the line leaving the belly past the lens down to you on the tow and the winch.</summary>
	Tail = 1
}

/// <summary>
/// The two lenses' places in the aircraft's frame from its yoke lock (x right, y up, z forward, m): measured from the
/// model's own points where it has them (the Neptune's belly and tail anchors), else from the airframe's volumes.
/// </summary>
public readonly struct FultonAircraftCameraMounts
{
	public FultonAircraftCameraMounts(Vector3 belly, Vector3 tail)
	{
		Belly = belly;
		Tail = tail;
	}

	public Vector3 Belly { get; }
	public Vector3 Tail { get; }

	/// <summary>How far the tail lens is behind the lock, m.</summary>
	public float TailBehindLock => Math.Max(FultonAircraftCameraPolicy.TailLeastBehindLock, -Tail.Z);

	public Vector3 Offset(FultonAircraftCameraMount mount) => mount == FultonAircraftCameraMount.Belly ? Belly : Tail;

	/// <summary>
	/// From the model's points in the lock's frame: both lenses hang <see cref="FultonAircraftCameraPolicy.LensBelowBelly"/> under
	/// the belly's lowest point, <see cref="FultonAircraftCameraPolicy.LensAlongBelly"/> of the way from the lock to the tail (about
	/// where the towed line bears on the belly), the tail lens <see cref="FultonAircraftCameraPolicy.TailLensBeside"/> to the
	/// right so the line runs past it.
	/// </summary>
	public static FultonAircraftCameraMounts FromPoints(float bellyY, float tailZ)
	{
		float z = MathF.Min(0f, tailZ) * FultonAircraftCameraPolicy.LensAlongBelly;
		float y = bellyY - FultonAircraftCameraPolicy.LensBelowBelly;
		return new FultonAircraftCameraMounts(new Vector3(0f, y, z), new Vector3(FultonAircraftCameraPolicy.TailLensBeside, y, z));
	}

	/// <summary>From the airframe's swept volumes, for a model without authored points (the transport, the placeholder).</summary>
	public static FultonAircraftCameraMounts ForAirframe(FultonAirframe airframe) =>
		FromPoints(airframe.ReleaseAboveCatch, -(airframe.ReleaseBehindCatch + airframe.FuselageRadius * 1.5f));
}

/// <summary>Which corner of the screen the aircraft camera's picture sits in.</summary>
public enum FultonInsetCorner
{
	TopLeft = 0,
	TopRight = 1,
	BottomLeft = 2,
	BottomRight = 3
}

/// <summary>The aircraft camera from one frame to the next (<see cref="FultonAircraftCameraPolicy.Step"/>): default to start.</summary>
public struct FultonAircraftCameraState
{
	public bool Started;
	public FultonAircraftCameraMount Mount;
	/// <summary>Where the lens points (unit, eased toward the target).</summary>
	public Vector3 Look;
	/// <summary>The vertical field of view, degrees (eased toward <see cref="FultonAircraftCameraPolicy.FieldOfView"/>).</summary>
	public float FieldOfView;
	/// <summary>How many times the feed has cut from one mount to the other.</summary>
	public int Cuts;
	/// <summary>The close-up: how far from you the picture is drawn from, m (0: not yet).</summary>
	public float DrawnFrom;
	/// <summary>Round 19's zoom: how far from you, at most, the picture may be drawn from once it has left the lens (short of what is in the way), m.</summary>
	public float ZoomLimit;
}

/// <summary>The aircraft camera's view for one frame.</summary>
public readonly struct FultonAircraftCameraView
{
	public FultonAircraftCameraView(Vector3 position, Vector3 look, Vector3 up, float fieldOfView, FultonAircraftCameraMount mount, bool cut, float distance)
	{
		Position = position;
		Look = look;
		Up = up;
		FieldOfView = fieldOfView;
		Mount = mount;
		Cut = cut;
		Distance = distance;
	}

	/// <summary>Where the picture is drawn from, world: the lens (or, in the close-up, a point on its line to you nearer you).</summary>
	public Vector3 Position { get; }
	/// <summary>Where it points (unit).</summary>
	public Vector3 Look { get; }
	/// <summary>Which way is up in the picture (a hint: the camera's up is this made square to <see cref="Look"/>).</summary>
	public Vector3 Up { get; }
	public float FieldOfView { get; }
	public FultonAircraftCameraMount Mount { get; }
	/// <summary>This frame starts the feed or cuts to the other mount (nothing eased from the frame before).</summary>
	public bool Cut { get; }
	/// <summary>From the lens to what it looks at, m.</summary>
	public float Distance { get; }
}

/// <summary>
/// The aircraft camera (round 12, for recording: your idea): a picture-in-picture feed from the pickup aircraft, looking at
/// you. Dependency-free so the regression tests and plan-export run the same rules the game does.
/// <list type="bullet">
/// <item>A wide lens under the belly, aft (<see cref="FultonAircraftCameraMounts"/>), as a camera strapped to an
/// aircraft shows it: looking ahead and down while you are ahead of the aircraft, with the fuselage's underside, the engine
/// nacelles and the nose across the top of the picture and you below; once you are behind it, the same place beside the
/// line's fairlead looking back and down, the line leaving the belly past the lens down to you on the tow and the winch.
/// Between the two the mount holds (<see cref="SwitchMargin"/>), so passing over you cuts once.</item>
/// <item>The lens turns to you, with you <see cref="FrameBias"/> of the picture below its middle so the airframe keeps the
/// top. It is wide (<see cref="MinFieldOfView"/> to <see cref="MaxFieldOfView"/>: the airframe stays in the shot; far out
/// you are small, as you would be), opening a little as you come near. The zoom eases (<see cref="ZoomSeconds"/>) except
/// on a cut; the aim does not (<see cref="AimSeconds"/>).</item>
/// <item>The horizon stays level (up is the sky) for any look less than <see cref="LevelDown"/> degrees down; from there to
/// straight down the top of the picture tips over to the way the aircraft flies (under the nose) or the way it came
/// (from the bay), so it does not spin as the aircraft passes over you (<see cref="UpHint"/>).</item>
/// <item>Round 17's close-up (<see cref="CloseDistance"/>) and round 19's zoom to it: the wide lens far out, zooming in on you
/// as the aircraft comes in (<see cref="DefaultZoomFrom"/>, <see cref="DefaultZoomTo"/>) and back out as it goes.</item>
/// </list>
/// </summary>
public static class FultonAircraftCameraPolicy
{
	/// <summary>The lenses hang this far under the belly's lowest point, m, this share of the way from the lock to the tail (FultonAircraft's fairlead is at 0.62).</summary>
	public const float LensBelowBelly = 0.45f;
	public const float LensAlongBelly = 0.66f;
	/// <summary>The tail lens is this far to the right of the line's fairlead, m: the line runs past it, and you come up the winch beside it, never under it (the picture would spin).</summary>
	public const float TailLensBeside = 2.5f;
	/// <summary>The tail lens is never further forward than this behind the lock, m.</summary>
	public const float TailLeastBehindLock = 1f;
	/// <summary>How far below the picture's middle you sit, as a share of its height (the airframe keeps the top).</summary>
	public const float FrameBias = 0.3f;
	/// <summary>The mount goes back to the belly lens once you are this far ahead of the lock again, m along the aircraft's axis (the cut to the tail lens comes as you pass under it, so the top of the picture flips at the cut, not after).</summary>
	public const float SwitchMargin = 2f;
	/// <summary>The picture's half height at you: this, m, plus <see cref="FrameHalfHeightPerMetre"/> of the range (it opens a little as you come near).</summary>
	public const float FrameHalfHeightNear = 3f;
	public const float FrameHalfHeightPerMetre = 0.45f;
	/// <summary>Vertical field of view, degrees: wide, so the airframe stays in the picture over you.</summary>
	public const float MinFieldOfView = 50f;
	public const float MaxFieldOfView = 70f;
	/// <summary>
	/// Round 17, the close-up (your idea after round 15: far out you were a speck, and the picture was mostly a world the feed
	/// cannot draw as your own view draws it from that far, as shadows, grass and the finest detail are only drawn near a
	/// camera). The picture is framed on you as a long lens on the aircraft frames you: you in the middle, its half height at
	/// you <see cref="CloseHalfHeight"/>, m. It is drawn from no further than <see cref="CloseDistance"/>, m, from you along the
	/// lens's line to you, so the world round you is drawn as near your own view draws it; nearer than that it is the lens itself,
	/// opening as you come up to it, the airframe coming into the top of the picture as it did (<see cref="FrameBias"/>).
	/// </summary>
	public const float CloseDistance = 25f;
	public const float CloseHalfHeight = 1.6f;
	/// <summary>The narrowest field of view the feed is drawn with, degrees.</summary>
	public const float NarrowestFieldOfView = 2f;
	/// <summary>
	/// Something on the line from you to the lens nearer than <see cref="CloseDistance"/> (a tree, a wall, the ground rising):
	/// the close-up is drawn from this much short of it, never nearer you than <see cref="CloseNearest"/>, m. It comes in at once
	/// (never through what is in the way) and goes back out over <see cref="CloseOutSeconds"/>.
	/// </summary>
	public const float CloseMargin = 0.4f;
	public const float CloseNearest = 2f;
	public const float CloseOutSeconds = 0.5f;
	/// <summary>
	/// Round 19, the zoom (your idea after round 18: wait to zoom in until the aircraft is well into the map, zoom in
	/// gradually, and see its underbelly as it comes in). Further out than <see cref="DefaultZoomFrom"/>, m, the feed is the wide
	/// lens (the belly, the nacelles and the nose across the top of the picture); from there it zooms in on you as the aircraft
	/// comes in, the close-up's all the way from <see cref="DefaultZoomTo"/>, m, and zooms back out the same way as it goes. The
	/// zoom goes at an even pace through the middle, easing in and out over <see cref="ZoomRamp"/> of it at each end
	/// (<see cref="ZoomShare"/>). Both ranges are settings.
	/// </summary>
	public const float DefaultZoomFrom = 500f;
	public const float DefaultZoomTo = 150f;
	public const float ZoomRamp = 0.25f;
	/// <summary>
	/// How much of the zoom is the lens's own, drawn from the lens: by then the airframe has gone out of the top of the picture,
	/// and from there the picture is drawn from nearer and nearer you along the lens's line to you, ending at the close-up's.
	/// </summary>
	public const float ZoomAtLens = 0.3f;
	/// <summary>Back out from in front of something that was in the way, at least this fast, m/s: faster than the zoom ever moves the picture's place.</summary>
	public const float ZoomOutLeast = 300f;
	/// <summary>
	/// Easing time constants, s: the aim (none: the lens is on you every frame, as a tracker is; eased, it would lag you out
	/// of a narrow picture as the aircraft passes over you, about half a degree a frame) and the zoom.
	/// </summary>
	public const float AimSeconds = 0f;
	public const float ZoomSeconds = 0.3f;
	/// <summary>The picture's shape (width over height).</summary>
	public const float Aspect = 16f / 9f;
	/// <summary>The picture's height as a share of the screen's: the setting's range.</summary>
	public const float MinSize = 0.15f;
	public const float MaxSize = 0.5f;
	public const float DefaultSize = 0.3f;
	/// <summary>Gap from the screen's edges, as a share of the screen's height.</summary>
	public const float MarginShare = 0.025f;
	/// <summary>The render texture's height, pixels: within these (even).</summary>
	public const int MinTexturePixels = 180;
	public const int MaxTexturePixels = 720;
	/// <summary>The line in the feed: about this many of its pixels wide wherever it is (FultonTether sizes it per point).</summary>
	public const float LinePixels = 1.5f;
	/// <summary>Looks less steep than this, degrees down, keep the horizon level; steeper ones tip the top to the heading.</summary>
	public const float LevelDown = 60f;
	/// <summary>Straight down (from <see cref="TopDown"/> degrees on), how far the heading tips the up hint (the sky's 1).</summary>
	public const float TopDown = 85f;
	public const float TopTip = 3f;

	/// <summary>
	/// The mount for this frame from where you are along the aircraft's axis from its lock (<paramref name="aheadOfLock"/>,
	/// m, negative behind): the belly until you pass under the tail lens, the tail until you are <see cref="SwitchMargin"/>
	/// ahead of the lock. A reading that is not a number keeps the mount.
	/// </summary>
	public static FultonAircraftCameraMount Choose(FultonAircraftCameraMount current, float aheadOfLock, float tailBehindLock)
	{
		if (!float.IsFinite(aheadOfLock))
		{
			return current;
		}

		return current == FultonAircraftCameraMount.Belly
			? aheadOfLock < -tailBehindLock ? FultonAircraftCameraMount.Tail : FultonAircraftCameraMount.Belly
			: aheadOfLock > SwitchMargin ? FultonAircraftCameraMount.Belly : FultonAircraftCameraMount.Tail;
	}

	/// <summary>The first frame's mount: the tail when you are behind its lens, else the belly.</summary>
	public static FultonAircraftCameraMount First(float aheadOfLock, float tailBehindLock) =>
		float.IsFinite(aheadOfLock) && aheadOfLock < -tailBehindLock ? FultonAircraftCameraMount.Tail : FultonAircraftCameraMount.Belly;

	/// <summary>
	/// The look with you <see cref="FrameBias"/> of the picture below its middle: the direction to you
	/// (<paramref name="toTarget"/>, unit) tipped up about the picture's right axis by that share of the field of view.
	/// </summary>
	public static Vector3 Biased(Vector3 toTarget, Vector3 up, float fieldOfView) => Biased(toTarget, up, fieldOfView, FrameBias);

	/// <summary>As <see cref="Biased(Vector3, Vector3, float)"/>, with you <paramref name="bias"/> of the picture below its middle.</summary>
	public static Vector3 Biased(Vector3 toTarget, Vector3 up, float fieldOfView, float bias)
	{
		if (!(bias > 0f))
		{
			return toTarget;
		}

		Vector3 right = Vector3.Cross(up, toTarget);
		if (right.LengthSquared() < 1e-10f)
		{
			return toTarget;
		}

		right = Vector3.Normalize(right);
		// A share of the picture's half height below the middle is that share of the half height's tangent.
		float angle = MathF.Atan(2f * bias * MathF.Tan(fieldOfView * 0.5f * (MathF.PI / 180f)));
		Vector3 tipped = Vector3.Transform(toTarget, Quaternion.CreateFromAxisAngle(right, -angle));
		return tipped.LengthSquared() > 1e-8f ? Vector3.Normalize(tipped) : toTarget;
	}

	/// <summary>The vertical field of view that frames you at <paramref name="distance"/> m, degrees.</summary>
	public static float FieldOfView(float distance)
	{
		if (!(distance > 0.01f) || !float.IsFinite(distance))
		{
			return float.IsPositiveInfinity(distance) ? MinFieldOfView : MaxFieldOfView;
		}

		float half = FrameHalfHeightNear + FrameHalfHeightPerMetre * distance;
		float degrees = 2f * MathF.Atan(half / distance) * (180f / MathF.PI);
		return Math.Clamp(degrees, MinFieldOfView, MaxFieldOfView);
	}

	/// <summary>The close-up's vertical field of view drawn from <paramref name="drawnFrom"/> m from you, degrees (<see cref="CloseHalfHeight"/> at you).</summary>
	public static float CloseFieldOfView(float drawnFrom)
	{
		if (!(drawnFrom > 0.01f) || !float.IsFinite(drawnFrom))
		{
			return MaxFieldOfView;
		}

		float degrees = 2f * MathF.Atan(CloseHalfHeight / drawnFrom) * (180f / MathF.PI);
		return Math.Clamp(degrees, NarrowestFieldOfView, MaxFieldOfView);
	}

	/// <summary>Where the close-up is drawn from: on the lens's line to you, no further than <see cref="CloseDistance"/> from you.</summary>
	public static float CloseDrawnFrom(float distance) => float.IsFinite(distance) ? Math.Clamp(distance, 0f, CloseDistance) : CloseDistance;

	/// <summary>
	/// How far below the middle the close-up has you: in the middle far out, the airframe's share of the top (<see cref="FrameBias"/>)
	/// coming back as you come within twice <see cref="CloseDistance"/> of the lens, all of it by the time the lens itself draws.
	/// </summary>
	public static float CloseBias(float distance)
	{
		if (!float.IsFinite(distance))
		{
			return 0f;
		}

		float x = Math.Clamp((2f * CloseDistance - distance) / CloseDistance, 0f, 1f);
		return FrameBias * x * x * (3f - 2f * x);
	}

	/// <summary>
	/// How far the feed has zoomed in from the wide lens to the close-up with the aircraft <paramref name="distance"/> m from you:
	/// 0 from <paramref name="zoomFrom"/> out, 1 from <paramref name="zoomTo"/> in, at an even pace between but for its ends
	/// (<see cref="ZoomRamp"/>). <paramref name="zoomTo"/> infinite: always the close-up (round 17). A range not a number: the
	/// close-up.
	/// </summary>
	public static float ZoomShare(float distance, float zoomFrom, float zoomTo)
	{
		if (float.IsPositiveInfinity(zoomTo) || float.IsNaN(zoomTo) || !float.IsFinite(distance))
		{
			return 1f;
		}

		float to = Math.Max(0f, zoomTo);
		float from = float.IsFinite(zoomFrom) ? Math.Max(zoomFrom, to + 1f) : to + 1f;
		return Ramp((from - distance) / (from - to), ZoomRamp);
	}

	/// <summary>
	/// 0 to 1 over 0 to 1 at an even pace, but eased in and out over <paramref name="ramp"/> of it at each end (the pace in
	/// the middle 1 / (1 - <paramref name="ramp"/>), its ends' change of pace smooth).
	/// </summary>
	public static float Ramp(float t, float ramp)
	{
		if (!float.IsFinite(t))
		{
			return t > 0f ? 1f : 0f;
		}

		t = Math.Clamp(t, 0f, 1f);
		float r = Math.Clamp(ramp, 0f, 0.5f);
		if (!(r > 0f))
		{
			return t;
		}

		float pace = 1f / (1f - r);
		if (t < r)
		{
			return 0.5f * pace * t * t / r;
		}

		if (t > 1f - r)
		{
			float u = 1f - t;
			return 1f - 0.5f * pace * u * u / r;
		}

		return pace * (t - 0.5f * r);
	}

	/// <summary>
	/// <paramref name="share"/> of the way from the wide lens to the close-up (<see cref="ZoomShare"/>), with the aircraft's lens
	/// <paramref name="distance"/> m from you and the close-up drawn from <paramref name="close"/> m with
	/// <paramref name="closeFieldOfView"/>. Your size in the picture changes at an even pace (the picture's half height at you goes
	/// from the wide lens's to the close-up's in equal ratios). For the first <see cref="ZoomAtLens"/> of it the picture is drawn
	/// from the lens, its field of view narrowing as a zoom lens's does, the airframe going out of the top; then from nearer and
	/// nearer you on the lens's line to you (starting and ending gently, in equal ratios), to the close-up's own.
	/// <paramref name="drawnFrom"/>: how far from you it is drawn from, m.
	/// </summary>
	public static void Zoomed(float distance, float close, float closeFieldOfView, float share, out float drawnFrom, out float fieldOfView)
	{
		if (!CanZoom(distance, close, share))
		{
			drawnFrom = close;
			fieldOfView = closeFieldOfView;
			return;
		}

		drawnFrom = ZoomedFrom(distance, close, share);
		fieldOfView = Framing(ZoomedHalfHeight(distance, close, closeFieldOfView, share), drawnFrom);
	}

	/// <summary>Whether there is a zoom to draw (the ranges are numbers, it is not all the way in).</summary>
	public static bool CanZoom(float distance, float close, float share)
	{
		float closeAt = Math.Min(close, distance);
		return distance > 0.01f && float.IsFinite(distance) && closeAt > 0.01f && float.IsFinite(closeAt) && share < 1f;
	}

	/// <summary>The picture's half height at you <paramref name="share"/> of the way in (<see cref="Zoomed"/>), m.</summary>
	public static float ZoomedHalfHeight(float distance, float close, float closeFieldOfView, float share)
	{
		float closeAt = Math.Min(close, distance);
		float s = Math.Clamp(float.IsFinite(share) ? share : 1f, 0f, 1f);
		float wideHalf = distance * MathF.Tan(FieldOfView(distance) * 0.5f * (MathF.PI / 180f));
		float closeHalf = closeAt * MathF.Tan(Math.Clamp(closeFieldOfView, NarrowestFieldOfView, MaxFieldOfView) * 0.5f * (MathF.PI / 180f));
		return MathF.Exp(MathF.Log(wideHalf) + (MathF.Log(closeHalf) - MathF.Log(wideHalf)) * s);
	}

	/// <summary>How far from you the picture is drawn <paramref name="share"/> of the way in (<see cref="Zoomed"/>), m.</summary>
	public static float ZoomedFrom(float distance, float close, float share)
	{
		float closeAt = Math.Min(close, distance);
		float s = Math.Clamp(float.IsFinite(share) ? share : 1f, 0f, 1f);
		float u = Math.Clamp((s - ZoomAtLens) / (1f - ZoomAtLens), 0f, 1f);
		float slide = u * u * (3f - 2f * u);
		return MathF.Exp(MathF.Log(distance) + (MathF.Log(closeAt) - MathF.Log(distance)) * slide);
	}

	/// <summary>
	/// How far from you, at most, the zoom may be drawn from once it has left the lens: short of what is in the way
	/// (<paramref name="limit"/>, infinite: nothing), in at once, and once that is clear out eased (<see cref="CloseOutSeconds"/>,
	/// but never slower than <see cref="ZoomOutLeast"/>, so it always catches the zoom up) to where the zoom has it
	/// (<paramref name="slid"/>), then no limit. The zoom's own coming and going is never eased: only what was in the way.
	/// </summary>
	public static float ZoomLimitFor(float current, float limit, float slid, bool cut, float deltaTime)
	{
		if (cut || float.IsNaN(current) || !(current > 0f) || limit < current || float.IsPositiveInfinity(current))
		{
			return float.IsNaN(limit) ? float.PositiveInfinity : limit;
		}

		float toward = Math.Min(limit, slid);
		float dt = deltaTime > 0f && float.IsFinite(deltaTime) ? deltaTime : 0f;
		float step = Math.Max((toward - current) * (1f - MathF.Exp(-dt / CloseOutSeconds)), ZoomOutLeast * dt);
		float eased = Math.Min(toward, current + step);
		return eased >= toward - 1e-3f ? limit : eased;
	}

	/// <summary>The vertical field of view, degrees, that makes the picture <paramref name="halfHeight"/> m high either side of you <paramref name="drawnFrom"/> m away.</summary>
	public static float Framing(float halfHeight, float drawnFrom)
	{
		float degrees = 2f * MathF.Atan(halfHeight / drawnFrom) * (180f / MathF.PI);
		return float.IsFinite(degrees) ? Math.Clamp(degrees, NarrowestFieldOfView, MaxFieldOfView) : MaxFieldOfView;
	}

	/// <summary>
	/// Which way is up in the picture. The sky, for any look less than <see cref="LevelDown"/> degrees down: the horizon level
	/// (a hint with any sideways part would roll a look to the side). Steeper, the sky tipped more and more toward the way the
	/// aircraft flies (the belly) or the way it came (the tail), <see cref="TopTip"/> to 1 from <see cref="TopDown"/> degrees
	/// down, so a look straight down still has a top, and the top stays the same way as the look swings through straight
	/// down (a lens past the point right under it looks back by a few degrees; the tip outweighs that). Never along
	/// <paramref name="look"/>: then the sky, or the heading.
	/// </summary>
	public static Vector3 UpHint(FultonAircraftCameraMount mount, Vector3 aircraftForward, Vector3 look)
	{
		Vector3 heading = new(aircraftForward.X, 0f, aircraftForward.Z);
		heading = heading.LengthSquared() > 1e-8f ? Vector3.Normalize(heading) : Vector3.UnitZ;
		if (mount == FultonAircraftCameraMount.Tail)
		{
			heading = -heading;
		}

		if (!(look.LengthSquared() > 1e-8f) || !float.IsFinite(look.X + look.Y + look.Z))
		{
			return Vector3.UnitY;
		}

		Vector3 unit = Vector3.Normalize(look);
		float down = MathF.Asin(Math.Clamp(-unit.Y, -1f, 1f)) * (180f / MathF.PI);
		float u = Math.Clamp((down - LevelDown) / (TopDown - LevelDown), 0f, 1f);
		float tip = TopTip * u * u * (3f - 2f * u);
		Vector3 hint = Vector3.Normalize(Vector3.UnitY + heading * tip);
		if (MathF.Abs(Vector3.Dot(hint, unit)) < 0.98f)
		{
			return hint;
		}

		return MathF.Abs(unit.Y) < 0.98f ? Vector3.UnitY : heading;
	}

	/// <summary>Eases <paramref name="current"/> toward <paramref name="target"/> with time constant <paramref name="seconds"/>.</summary>
	public static float Ease(float current, float target, float deltaTime, float seconds)
	{
		if (!float.IsFinite(current))
		{
			return target;
		}

		if (!(deltaTime > 0f))
		{
			return current;
		}

		if (!(seconds > 0f))
		{
			return target;
		}

		float k = 1f - MathF.Exp(-deltaTime / seconds);
		return current + (target - current) * k;
	}

	/// <summary>Eases a unit direction toward another, staying unit; a broken one takes the target.</summary>
	public static Vector3 EaseDirection(Vector3 current, Vector3 target, float deltaTime, float seconds)
	{
		if (!(current.LengthSquared() > 1e-8f) || !float.IsFinite(current.X + current.Y + current.Z))
		{
			return target;
		}

		if (!(deltaTime > 0f))
		{
			return current;
		}

		float k = seconds > 0f ? 1f - MathF.Exp(-deltaTime / seconds) : 1f;
		Vector3 v = Vector3.Lerp(current, target, k);
		return v.LengthSquared() > 1e-8f ? Vector3.Normalize(v) : target;
	}

	/// <summary>
	/// One frame of the feed: the mount for where you are, the lens there on the aircraft as it is this frame
	/// (<paramref name="lockPoint"/>, <paramref name="aircraftRotation"/>, <paramref name="mounts"/>), its look (you below
	/// the middle) and zoom eased toward you (<paramref name="target"/>), except on the first frame and a cut.
	/// </summary>
	public static FultonAircraftCameraView Step(ref FultonAircraftCameraState state, Vector3 lockPoint, Quaternion aircraftRotation, Vector3 target,
		in FultonAircraftCameraMounts mounts, float deltaTime) => Step(ref state, lockPoint, aircraftRotation, target, mounts, deltaTime, false, float.PositiveInfinity);

	/// <summary>The lens this frame would be drawn from (the mount <see cref="Step(ref FultonAircraftCameraState, Vector3, Quaternion, Vector3, in FultonAircraftCameraMounts, float)"/> would choose), world; the state is not changed.</summary>
	public static Vector3 LensFor(in FultonAircraftCameraState state, Vector3 lockPoint, Quaternion aircraftRotation, Vector3 target, in FultonAircraftCameraMounts mounts)
	{
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, aircraftRotation);
		float ahead = Vector3.Dot(target - lockPoint, forward);
		FultonAircraftCameraMount mount = state.Started ? Choose(state.Mount, ahead, mounts.TailBehindLock) : First(ahead, mounts.TailBehindLock);
		return lockPoint + Vector3.Transform(mounts.Offset(mount), aircraftRotation);
	}

	/// <summary>
	/// As <see cref="Step(ref FultonAircraftCameraState, Vector3, Quaternion, Vector3, in FultonAircraftCameraMounts, float)"/>; with
	/// <paramref name="closeUp"/> the close-up (<see cref="CloseDistance"/>): the view's place is where it is drawn from, its
	/// distance still the lens's to you (for the range). <paramref name="clearance"/>: how far the line from you to the lens is
	/// clear of anything in the way, m (infinity: all of it).
	/// </summary>
	public static FultonAircraftCameraView Step(ref FultonAircraftCameraState state, Vector3 lockPoint, Quaternion aircraftRotation, Vector3 target,
		in FultonAircraftCameraMounts mounts, float deltaTime, bool closeUp, float clearance) =>
		Step(ref state, lockPoint, aircraftRotation, target, mounts, deltaTime, closeUp, clearance, float.PositiveInfinity, float.PositiveInfinity);

	/// <summary>
	/// As <see cref="Step(ref FultonAircraftCameraState, Vector3, Quaternion, Vector3, in FultonAircraftCameraMounts, float, bool, float)"/>;
	/// with <paramref name="closeUp"/>, round 19's zoom: the wide lens with the aircraft further out than
	/// <paramref name="zoomFrom"/>, m, zooming in on you as it comes in to the close-up's all the way from <paramref name="zoomTo"/>
	/// in, and back out as it goes (<see cref="ZoomShare"/>, <see cref="Zoomed"/>).
	/// </summary>
	public static FultonAircraftCameraView Step(ref FultonAircraftCameraState state, Vector3 lockPoint, Quaternion aircraftRotation, Vector3 target,
		in FultonAircraftCameraMounts mounts, float deltaTime, bool closeUp, float clearance, float zoomFrom, float zoomTo)
	{
		Vector3 forward = Vector3.Transform(Vector3.UnitZ, aircraftRotation);
		float ahead = Vector3.Dot(target - lockPoint, forward);
		float tailBehind = mounts.TailBehindLock;
		FultonAircraftCameraMount mount = state.Started ? Choose(state.Mount, ahead, tailBehind) : First(ahead, tailBehind);
		bool cut = !state.Started || mount != state.Mount;
		Vector3 position = lockPoint + Vector3.Transform(mounts.Offset(mount), aircraftRotation);
		Vector3 toTarget = target - position;
		float distance = toTarget.Length();
		Vector3 direct = distance > 1e-4f && float.IsFinite(distance) ? toTarget / distance : state.Started ? state.Look : forward;
		float drawnFrom = distance;
		float bias = closeUp ? CloseBias(distance) : FrameBias;
		if (cut && state.Started)
		{
			state.Cuts++;
		}

		if (closeUp)
		{
			// Drawn from near you on the lens's line to you, short of anything in the way: in at once, out eased; the field of view
			// keeps you the same size from wherever that is.
			float clear = float.IsNaN(clearance) ? float.PositiveInfinity : clearance;
			float from = Math.Min(CloseDrawnFrom(distance), Math.Max(CloseNearest, clear - CloseMargin));
			from = Math.Min(from, float.IsFinite(distance) ? distance : from);
			state.DrawnFrom = cut || !(state.DrawnFrom > 0f) || from < state.DrawnFrom
				? from
				: Ease(state.DrawnFrom, from, deltaTime, CloseOutSeconds);
			drawnFrom = state.DrawnFrom;
			state.FieldOfView = CloseFieldOfView(drawnFrom);
			// Round 19: part of the way from the wide lens while the aircraft is further out, you framed between the two. Once
			// it has left the lens it is never behind something in the way on the line to you (a hill, a building): in front of
			// it at once, back out eased, as the close-up is. The lens's own zoom sees what is in the way, as a lens would.
			float share = ZoomShare(distance, zoomFrom, zoomTo);
			if (CanZoom(distance, drawnFrom, share))
			{
				float half = ZoomedHalfHeight(distance, drawnFrom, state.FieldOfView, share);
				float slid = ZoomedFrom(distance, drawnFrom, share);
				float limit = float.IsFinite(clear) ? Math.Max(CloseNearest, clear - CloseMargin) : float.PositiveInfinity;
				state.ZoomLimit = ZoomLimitFor(state.ZoomLimit, limit, slid, cut, deltaTime);
				drawnFrom = share > ZoomAtLens ? Math.Min(slid, Math.Max(drawnFrom, state.ZoomLimit)) : slid;
				state.FieldOfView = Framing(half, drawnFrom);
				bias = FrameBias + (bias - FrameBias) * share;
			}
			else
			{
				state.ZoomLimit = float.PositiveInfinity;
			}
		}
		else if (cut)
		{
			state.FieldOfView = FieldOfView(distance);
		}
		else
		{
			state.FieldOfView = Ease(state.FieldOfView, FieldOfView(distance), deltaTime, ZoomSeconds);
		}

		// The bias from the field of view the picture is drawn with this frame, so you sit where it says whatever the zoom is doing.
		Vector3 wanted = Biased(direct, UpHint(mount, forward, direct), state.FieldOfView, bias);
		state.Look = cut ? wanted : EaseDirection(state.Look, wanted, deltaTime, AimSeconds);

		state.Started = true;
		state.Mount = mount;
		Vector3 drawn = closeUp && drawnFrom < distance - 1e-3f ? target - direct * drawnFrom : position;
		return new FultonAircraftCameraView(drawn, state.Look, UpHint(mount, forward, state.Look), state.FieldOfView, mount, cut, distance);
	}

	/// <summary>Unity's LookRotation: +Z along <paramref name="look"/>, +Y as near <paramref name="up"/> as it can be (for plan-export and the tests).</summary>
	public static Quaternion LookRotation(Vector3 look, Vector3 up)
	{
		Vector3 forward = look.LengthSquared() > 1e-12f ? Vector3.Normalize(look) : Vector3.UnitZ;
		Vector3 right = Vector3.Cross(up, forward);
		if (right.LengthSquared() < 1e-10f)
		{
			right = Vector3.Cross(MathF.Abs(forward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitZ, forward);
		}

		right = Vector3.Normalize(right);
		Vector3 trueUp = Vector3.Cross(forward, right);
		var m = new Matrix4x4(
			right.X, right.Y, right.Z, 0f,
			trueUp.X, trueUp.Y, trueUp.Z, 0f,
			forward.X, forward.Y, forward.Z, 0f,
			0f, 0f, 0f, 1f);
		return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
	}

	/// <summary>The picture's size on a screen <paramref name="screenWidth"/> by <paramref name="screenHeight"/> pixels: its height the share set, narrower screens permitting.</summary>
	public static Vector2 InsetSize(float screenWidth, float screenHeight, float sizeShare)
	{
		float share = float.IsFinite(sizeShare) ? Math.Clamp(sizeShare, MinSize, MaxSize) : DefaultSize;
		float height = Math.Max(1f, screenHeight) * share;
		float width = height * Aspect;
		float room = Math.Max(1f, screenWidth - 2f * Margin(screenHeight));
		if (width > room)
		{
			width = room;
			height = width / Aspect;
		}

		return new Vector2(width, height);
	}

	/// <summary>The gap from the screen's edges, pixels.</summary>
	public static float Margin(float screenHeight) => MathF.Round(Math.Max(1f, screenHeight) * MarginShare);

	/// <summary>
	/// Where the picture sits for <paramref name="corner"/>: the anchor and pivot (0 or 1 on each axis, Unity UI's: y up) and
	/// the offset from that corner, pixels.
	/// </summary>
	public static void Place(FultonInsetCorner corner, float screenHeight, out Vector2 anchor, out Vector2 offset)
	{
		float m = Margin(screenHeight);
		bool right = corner is FultonInsetCorner.TopRight or FultonInsetCorner.BottomRight;
		bool top = corner is FultonInsetCorner.TopLeft or FultonInsetCorner.TopRight;
		anchor = new Vector2(right ? 1f : 0f, top ? 1f : 0f);
		offset = new Vector2(right ? -m : m, top ? -m : m);
	}

	/// <summary>The render texture for a picture this many pixels high on screen: even sizes, its height within the limits.</summary>
	public static void TextureSize(float screenPixelsHigh, out int width, out int height)
	{
		float wanted = float.IsFinite(screenPixelsHigh) ? screenPixelsHigh : MinTexturePixels;
		height = (int)MathF.Round(Math.Clamp(wanted, MinTexturePixels, MaxTexturePixels) / 2f) * 2;
		width = (int)MathF.Round(height * Aspect / 2f) * 2;
	}

	/// <summary>The line's width per metre of range in the feed, m (<see cref="LinePixels"/> of its pixels at that field of view).</summary>
	public static float LineWidthPerMetre(float fieldOfViewDegrees, int pixelsHigh)
	{
		float fov = Math.Clamp(float.IsFinite(fieldOfViewDegrees) ? fieldOfViewDegrees : MaxFieldOfView, NarrowestFieldOfView, MaxFieldOfView);
		return 2f * MathF.Tan(fov * 0.5f * (MathF.PI / 180f)) / Math.Max(1, pixelsHigh) * LinePixels;
	}

	/// <summary>The range for the label: metres to a kilometre, then kilometres (the same in any language's number format).</summary>
	public static string Range(float metres) =>
		!float.IsFinite(metres) || metres < 0f ? "---"
		: metres < 999.5f ? MathF.Round(metres).ToString("0", CultureInfo.InvariantCulture) + " m"
		: (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
}
