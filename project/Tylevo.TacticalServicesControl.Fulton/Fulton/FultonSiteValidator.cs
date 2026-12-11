using Comfort.Common;
using EFT;
using EFT.Interactive;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public enum FultonSiteRejection
{
	None = 0,
	NoPlayer,
	Indoors,
	NoGround,
	SteepGround,
	SkyBlocked,
	NoClearHeading,
	NearMapBoundary,
	PlayerNotAtKit,
	AttachPathBlocked,
	PlayerUnavailable
}

public readonly struct FultonSite
{
	public FultonSite(Vector3 kitPosition, float headingDegrees, FultonAirframeKind airframe = FultonAirframeKind.Neptune)
	{
		KitPosition = kitPosition;
		HeadingDegrees = headingDegrees;
		AirframeKind = airframe;
	}

	/// <summary>The aircraft this site was cleared for; the pickup flies that model.</summary>
	public FultonAirframeKind AirframeKind { get; }
	public FultonAirframe Airframe => FultonAirframe.For(AirframeKind);

	/// <summary>Ground point under the kit; origin of the flight plan.</summary>
	public Vector3 KitPosition { get; }
	/// <summary>Aircraft heading (yaw) in degrees; +Z of the plan frame.</summary>
	public float HeadingDegrees { get; }
	public Quaternion Rotation => Quaternion.Euler(0f, HeadingDegrees, 0f);

	public Vector3 ToWorld(System.Numerics.Vector3 local)
	{
		return KitPosition + Rotation * new Vector3(local.X, local.Y, local.Z);
	}

	public Vector3 ToWorldDirection(System.Numerics.Vector3 local)
	{
		return Rotation * new Vector3(local.X, local.Y, local.Z);
	}
}

public readonly struct FultonSiteResult
{
	private FultonSiteResult(bool ok, FultonSite site, FultonSiteRejection rejection, string detail, FultonFlightPlan plan)
	{
		Ok = ok;
		Site = site;
		Rejection = rejection;
		Detail = detail;
		Plan = plan;
	}

	public bool Ok { get; }
	public FultonSite Site { get; }
	public FultonSiteRejection Rejection { get; }
	public string Detail { get; }
	/// <summary>
	/// The flight the site was cleared for: in wind, the plan for its heading with the balloon line
	/// leaning (FultonWindMath); otherwise the plan that was evaluated. The pickup must fly this one.
	/// </summary>
	public FultonFlightPlan Plan { get; }

	public static FultonSiteResult Valid(FultonSite site, FultonFlightPlan plan = null) =>
		new(true, site, FultonSiteRejection.None, string.Empty, plan);

	public static FultonSiteResult Invalid(FultonSiteRejection rejection, string detail) =>
		new(false, default, rejection, detail, null);

	public string PlayerMessage => Rejection switch
	{
		FultonSiteRejection.Indoors => "Fulton needs open sky. Move outside.",
		FultonSiteRejection.NoGround or FultonSiteRejection.SteepGround => "Fulton needs firm, level ground.",
		FultonSiteRejection.SkyBlocked => "Something overhead would snag the balloon line.",
		FultonSiteRejection.NoClearHeading => "No clear approach and climb-out for the pickup aircraft here.",
		FultonSiteRejection.NearMapBoundary => "Too close to the area boundary for a Fulton tow.",
		FultonSiteRejection.PlayerNotAtKit => "You are not clipped in at the kit.",
		FultonSiteRejection.AttachPathBlocked => "The pickup line is fouled between you and the kit.",
		_ => "Fulton pickup unavailable here."
	};
}

/// <summary>
/// Checks open sky, ground, the aircraft approach and climb-out, the cable
/// sweep, the full player ascent corridor and the map boundary zones for a
/// precomputed flight plan. The same routine is used before payment and again
/// immediately before control is taken.
/// </summary>
public static class FultonSiteValidator
{
	public const int HeadingCandidates = 16;
	public const float MaxGroundSlopeDegrees = 30f;
	public const float BalloonClearanceAboveCatch = 14f;
	public const float SkyColumnRadius = 0.9f;
	public const float BodyRadius = 0.42f;
	public const float BodyHeight = 1.85f;
	public const float CorridorStep = 0.1f;
	public const float CableStep = 0.2f;
	public const float BoundaryMargin = 2f;
	/// <summary>
	/// After the winch the player rides at the hatch, behind the black screen, while the raid ends; if
	/// it has not ended this long after the extraction call, they are set down at the pickup point.
	/// The hold is cleared of the area's boundary zones like the tow.
	/// </summary>
	public const float ExtractionHoldSeconds = 6f;
	public const float AircraftDepartureSeconds = 6f;

	private static readonly List<Collider> s_boundaryColliders = new();

	public static int ObstacleMask =>
		LayersMaskController.TerrainLowPoly |
		LayersMaskController.HighPolyCollider |
		LayersMaskController.PlayerStaticDoorMask;

	/// <summary>Obstacles including tree/foliage colliders, for the sky column, aircraft and cable.</summary>
	public static int AirObstacleMask => ObstacleMask | LayersMaskController.Foliage;

	/// <summary>
	/// Kit prop spots beside the brace point, in the site frame (+Z is the
	/// aircraft heading, so the player faces -Z and +X is their left).
	/// </summary>
	private static readonly Vector3[] s_kitPropOffsets =
	{
		new(0.75f, 0f, -0.3f),
		new(-0.75f, 0f, -0.3f),
		new(0f, 0f, -0.85f)
	};

	/// <summary>
	/// Ground spot for the kit prop next to the brace point, so the braced
	/// player never stands inside it. Falls back to the brace point itself.
	/// </summary>
	public static Vector3 FindKitPropPosition(FultonSite site)
	{
		Vector3 from = site.KitPosition + Vector3.up * 0.4f;
		foreach (Vector3 offset in s_kitPropOffsets)
		{
			Vector3 candidate = site.KitPosition + site.Rotation * offset;
			if (Physics.Linecast(from, candidate + Vector3.up * 0.4f, ObstacleMask, QueryTriggerInteraction.Ignore) ||
			    !TryFindGround(candidate, out Vector3 ground, out Vector3 normal) ||
			    Mathf.Abs(ground.y - site.KitPosition.y) > 0.35f ||
			    Vector3.Angle(normal, Vector3.up) > MaxGroundSlopeDegrees)
			{
				continue;
			}

			return ground;
		}

		return site.KitPosition;
	}

	/// <summary>Highest a carried kit may sit above or below the brace point (a step, a low wall, not a vehicle roof).</summary>
	public const float MaxCarriedKitStep = 0.6f;

	/// <summary>
	/// A kit the player carried in opens where it was set down, so its own spot is checked:
	/// near the brace point's height, nothing solid between the two, and the same open sky
	/// above it that the balloon climbs through.
	/// </summary>
	public static bool IsCarriedKitSpotClear(Vector3 kitGround, FultonSite site, FultonFlightPlan plan, out string detail)
	{
		float step = kitGround.y - site.KitPosition.y;
		if (Mathf.Abs(step) > MaxCarriedKitStep)
		{
			detail = $"kit {step:+0.0;-0.0} m from the brace height (limit {MaxCarriedKitStep:0.0})";
			return false;
		}

		Vector3 lift = Vector3.up * 0.4f;
		if (Physics.Linecast(site.KitPosition + lift, kitGround + lift, out RaycastHit hit, ObstacleMask, QueryTriggerInteraction.Ignore))
		{
			detail = $"'{hit.collider.name}' between the kit and the brace point";
			return false;
		}

		return IsSkyColumnClear(kitGround, plan, out detail);
	}

	/// <summary>Where an airdropped kit may land, in the site frame: beside or ahead of the player, never on the tow path behind.</summary>
	private static readonly Vector3[] s_dropLandingOffsets =
	{
		new(1.8f, 0f, -0.6f),
		new(-1.8f, 0f, -0.6f),
		new(0f, 0f, -2f)
	};

	/// <summary>Radius kept clear around the falling kit and its open canopy.</summary>
	public const float ChuteClearanceRadius = 2f;
	private const float DropFallCheckFloor = 6f;

	/// <summary>
	/// Plans the airdropped kit for a validated site: a landing spot beside the player with open
	/// sky above it, a drop run and racetrack the aircraft can fly without hitting anything
	/// (either turn direction), and a clear fall for the kit and its canopy. Returns false when
	/// no drop fits; the pickup then delivers the kit beside the player as before.
	/// </summary>
	public static bool TryPlanDrop(FultonSite site, FultonFlightPlan plan, out FultonDropPlan drop, out string detail)
	{
		drop = null;
		detail = "no landing spot";
		foreach (Vector3 offset in s_dropLandingOffsets)
		{
			if (!TryFindGround(site.KitPosition + site.Rotation * offset, out Vector3 ground, out Vector3 normal) ||
			    Vector3.Angle(normal, Vector3.up) > MaxGroundSlopeDegrees ||
			    !IsCarriedKitSpotClear(ground, site, plan, out detail))
			{
				detail = $"landing {offset}: {detail}";
				continue;
			}

			Vector3 local = Quaternion.Inverse(site.Rotation) * (ground - site.KitPosition);
			foreach (int side in new[] { 1, -1 })
			{
				FultonAirframe airframe = site.Airframe;
				if (!FultonDropPlanner.TryPlan(plan.Tuning, plan.CatchHeight, new System.Numerics.Vector3(local.x, local.y, local.z), side,
					    out FultonDropPlan candidate, out string reason, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, plan.CatchZ))
				{
					// Timing does not depend on the side or spot: no drop fits at all.
					detail = reason;
					return false;
				}

				if (IsDropClear(site, candidate, out detail))
				{
					drop = candidate;
					return true;
				}

				detail = $"turn {(side > 0 ? "right" : "left")}: {detail}";
			}
		}

		return false;
	}

	/// <summary>
	/// The aircraft's arrival leg (far out and above its run, descending onto it) must clear the
	/// terrain and buildings it would be seen flying over. When it does not, the aircraft starts on
	/// its run instead; the run itself was cleared with the site.
	/// </summary>
	public static bool IsIngressClear(FultonSite site, FultonIngress ingress, out string detail)
	{
		IReadOnlyList<System.Numerics.Vector3> track = ingress.Track(1f);
		for (int i = 1; i < track.Count; i++)
		{
			Vector3 from = site.ToWorld(track[i - 1]);
			Vector3 to = site.ToWorld(track[i]);
			Vector3 direction = to - from;
			if (direction.sqrMagnitude < 1e-4f)
			{
				continue;
			}

			if (!IsAircraftSegmentClear(from, to, Quaternion.LookRotation(direction, Vector3.up), site.Airframe, out detail))
			{
				detail = $"arrival {Vector3.Distance(to, site.KitPosition):0} m out {detail}";
				return false;
			}
		}

		detail = string.Empty;
		return true;
	}

	/// <summary>The go-around (pull-up over the balloon, racetrack, back onto the approach) must be clear of everything.</summary>
	public static bool IsGoAroundClear(FultonSite site, FultonGoAroundPlan goAround, out string detail)
	{
		IReadOnlyList<FultonDropAircraftPose> track = goAround.Track(0.5f);
		for (int i = 1; i < track.Count; i++)
		{
			FultonDropAircraftPose from = track[i - 1];
			if (!IsAircraftSegmentClear(site.ToWorld(from.CatchPoint), site.ToWorld(track[i].CatchPoint),
				    site.Rotation * DropAttitude(from), site.Airframe, out detail))
			{
				detail = $"go-around at {i * 0.5f:0.0}s {detail}";
				return false;
			}
		}

		detail = string.Empty;
		return true;
	}

	private static bool IsDropClear(FultonSite site, FultonDropPlan drop, out string detail)
	{
		IReadOnlyList<FultonDropAircraftPose> track = drop.AircraftTrack(0.5f);
		for (int i = 1; i < track.Count; i++)
		{
			FultonDropAircraftPose from = track[i - 1];
			if (!IsAircraftSegmentClear(site.ToWorld(from.CatchPoint), site.ToWorld(track[i].CatchPoint),
				    site.Rotation * DropAttitude(from), site.Airframe, out detail))
			{
				detail = $"drop run at {i * 0.5f:0.0}s {detail}";
				return false;
			}
		}

		// The canopy's sweep down to the landing spot; the spot's own sky column covers the last metres
		// (a wide sphere there would only find the fence or vehicle beside a good spot).
		float floor = drop.LandingPoint.Y + DropFallCheckFloor;
		IReadOnlyList<System.Numerics.Vector3> fall = drop.KitTrack(0.25f);
		for (int i = 1; i < fall.Count; i++)
		{
			if (fall[i].Y < floor)
			{
				break;
			}

			Vector3 a = site.ToWorld(fall[i - 1]);
			Vector3 b = site.ToWorld(fall[i]);
			Vector3 delta = b - a;
			if (delta.sqrMagnitude > 1e-6f &&
			    Physics.SphereCast(a, ChuteClearanceRadius, delta.normalized, out RaycastHit hit, delta.magnitude, AirObstacleMask,
				    QueryTriggerInteraction.Ignore))
			{
				detail = $"kit fall blocked by '{hit.collider.name}'";
				return false;
			}
		}

		detail = string.Empty;
		return true;
	}

	/// <summary>The aircraft's attitude on the drop plan, in the site frame (Unity: pitch about X nose-down positive, roll about Z).</summary>
	public static Quaternion DropAttitude(FultonDropAircraftPose pose) =>
		Quaternion.Euler(-pose.PitchDegrees, pose.HeadingDegrees, -pose.BankDegrees);

	public static bool TryFindGround(Vector3 near, out Vector3 ground, out Vector3 normal)
	{
		Vector3 origin = near + Vector3.up * 1.2f;
		if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 4f, ObstacleMask, QueryTriggerInteraction.Ignore))
		{
			ground = hit.point;
			normal = hit.normal;
			return true;
		}

		ground = near;
		normal = Vector3.up;
		return false;
	}

	/// <summary>
	/// Finds a site and heading for <paramref name="player"/>. In calm air (or with the wind setting
	/// off) the headings that bring the aircraft toward the player's view are tried first; in wind,
	/// those into the wind, each with the balloon line leaning as the wind blows it
	/// (FultonSiteResult.Plan is the flight for the heading found).
	/// </summary>
	public static FultonSiteResult Evaluate(Player player, FultonFlightPlan plan, FultonAirframeKind? airframe = null)
	{
		FultonAirframeKind kind = airframe ?? FultonSettings.ResolveAirframe();
		if (player == null || plan == null)
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.NoPlayer, "player or plan missing");
		}

		if (player.Environment == EnvironmentType.Indoor)
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.Indoors, "player environment is indoor");
		}

		return EvaluateAt(player.Position, player.LookDirection, player.Rotation.x, plan, kind, CaptureWind());
	}

	/// <summary>The raid's wind when the pickup flies into it ("Approach into the wind"), calm otherwise.</summary>
	public static FultonWind CaptureWind() => FultonSettings.IntoWind == null || FultonSettings.IntoWind.Value
		? FultonWeather.CaptureWind()
		: new FultonWind(Vector2.zero);

	/// <summary>
	/// A site on the ground at <paramref name="near"/> (a player's feet, or a bag to be lifted),
	/// trying headings toward <paramref name="look"/> first in calm air and into <paramref name="wind"/> otherwise.
	/// </summary>
	public static FultonSiteResult EvaluateAt(Vector3 near, Vector3 look, float fallbackYaw, FultonFlightPlan plan, FultonAirframeKind kind,
		FultonWind wind)
	{
		if (!TryFindGround(near, out Vector3 ground, out Vector3 normal))
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.NoGround, "no ground under the pickup point");
		}

		if (Vector3.Angle(normal, Vector3.up) > MaxGroundSlopeDegrees)
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.SteepGround, $"slope {Vector3.Angle(normal, Vector3.up):0}°");
		}

		if (!IsSkyColumnClear(ground, plan, out string skyDetail))
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.SkyBlocked, skyDetail);
		}

		// The aircraft flies toward the view so the approach is visible, or into the wind when there is one.
		look.y = 0f;
		float viewYaw = look.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(look).eulerAngles.y : fallbackYaw;
		float preferred = wind.IsWindy ? wind.IntoWindYaw : viewYaw + 180f;
		var plans = new Dictionary<float, FultonFlightPlan>();
		bool boundaryRejected = false;
		string lastDetail = string.Empty;
		for (int i = 0; i < HeadingCandidates; i++)
		{
			// 0, +22.5, -22.5, +45, -45, ...
			int step = (i + 1) / 2;
			float sign = i % 2 == 1 ? 1f : -1f;
			float heading = Mathf.Repeat(preferred + sign * step * (360f / HeadingCandidates), 360f);
			var site = new FultonSite(ground, heading, kind);
			FultonFlightPlan headingPlan = PlanForHeading(plan, wind, heading, plans);
			if (headingPlan.LeanDegrees > 0f && !IsLineColumnClear(site, headingPlan, out lastDetail))
			{
				continue;
			}

			if (IsHeadingClear(site, headingPlan, out bool hitBoundary, out lastDetail))
			{
				if (headingPlan.LeanDegrees > 0f || wind.IsWindy)
				{
					FireSupportPlugin.LogSource?.LogInfo(
						$"TSC Fulton {wind}: heading {heading:0} ({FultonWindMath.DeltaAngle(wind.IntoWindYaw, heading):+0;-0;0} off into-wind), " +
						$"line lean {headingPlan.LeanDegrees:0.0} deg, catch {headingPlan.CatchHeight:0.0} m up and {-headingPlan.CatchZ:0.0} m toward the aircraft.");
				}

				return FultonSiteResult.Valid(site, headingPlan);
			}

			boundaryRejected |= hitBoundary;
		}

		return boundaryRejected
			? FultonSiteResult.Invalid(FultonSiteRejection.NearMapBoundary, lastDetail)
			: FultonSiteResult.Invalid(FultonSiteRejection.NoClearHeading, lastDetail);
	}

	/// <summary>
	/// The flight for an approach on <paramref name="heading"/>: in wind the balloon line leans
	/// downwind, and the part of the lean along the approach moves the catch toward the aircraft
	/// (FultonWindMath.LeanAlongApproach); a plan that would not be acceptable falls back to the calm one.
	/// </summary>
	private static FultonFlightPlan PlanForHeading(FultonFlightPlan plan, FultonWind wind, float heading,
		Dictionary<float, FultonFlightPlan> cache)
	{
		if (!wind.IsWindy || plan.LeanDegrees > 0f)
		{
			return plan;
		}

		float lean = FultonWindMath.LeanAlongApproach(wind.LeanDegrees, FultonWindMath.DeltaAngle(wind.IntoWindYaw, heading));
		if (lean < 0.5f)
		{
			return plan;
		}

		if (cache.TryGetValue(lean, out FultonFlightPlan cached))
		{
			return cached;
		}

		FultonFlightPlan leaning;
		try
		{
			leaning = FultonFlightPlanner.Plan(plan.Tuning, plan.HarnessHeight, lean);
			if (!FultonFlightPlanner.IsAcceptable(leaning, out string reason))
			{
				FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton: a {lean:0.0} deg line lean is not flyable ({reason}); planned as calm.");
				leaning = plan;
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton: the leaning-line plan failed ({ex.Message}); planned as calm.");
			leaning = plan;
		}

		cache[lean] = leaning;
		return leaning;
	}

	/// <summary>The leaning line and balloon, from the harness up past the balloon, must not foul anything.</summary>
	private static bool IsLineColumnClear(FultonSite site, FultonFlightPlan plan, out string detail)
	{
		Vector3 harness = site.ToWorld(new System.Numerics.Vector3(0f, plan.HarnessHeight, 0f));
		Vector3 direction = site.ToWorldDirection(plan.LineDirection);
		Vector3 origin = harness + direction * (BodyHeight - plan.HarnessHeight + SkyColumnRadius + 0.2f) / Mathf.Max(0.5f, direction.y);
		float length = Vector3.Distance(harness, site.ToWorld(plan.CatchPoint)) + BalloonClearanceAboveCatch;
		if (Physics.SphereCast(origin, SkyColumnRadius, direction, out RaycastHit hit, length, AirObstacleMask, QueryTriggerInteraction.Ignore))
		{
			detail = $"heading {site.HeadingDegrees:0}: the leaning line meets '{hit.collider.name}' at {hit.point.y - site.KitPosition.y:0.0} m";
			return false;
		}

		detail = string.Empty;
		return true;
	}

	/// <summary>
	/// Rechecks a committed site right before control is taken: the player must
	/// still be at the kit, the short attach slide must be clear, and the sky,
	/// approach and full corridor must still be open.
	/// </summary>
	public static FultonSiteResult Recheck(Player player, FultonSite site, FultonFlightPlan plan, float attachRadius)
	{
		if (player == null || !player.HealthController.IsAlive)
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.PlayerUnavailable, "player missing or dead");
		}

		if (player.Environment == EnvironmentType.Indoor)
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.Indoors, "player moved indoors");
		}

		Vector3 offset = player.Position - site.KitPosition;
		float vertical = Mathf.Abs(offset.y);
		offset.y = 0f;
		if (offset.magnitude > attachRadius || vertical > 1.6f)
		{
			return FultonSiteResult.Invalid(
				FultonSiteRejection.PlayerNotAtKit,
				$"player {offset.magnitude:0.0} m from the kit (limit {attachRadius:0.0}), vertical {vertical:0.0} m");
		}

		if (offset.magnitude > 0.05f && !IsAttachSlideClear(player.Position, site.KitPosition))
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.AttachPathBlocked, "attach slide blocked");
		}

		if (!IsSkyColumnClear(site.KitPosition, plan, out string skyDetail))
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.SkyBlocked, skyDetail);
		}

		if (plan.LeanDegrees > 0f && !IsLineColumnClear(site, plan, out string lineDetail))
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.SkyBlocked, lineDetail);
		}

		if (!IsHeadingClear(site, plan, out bool hitBoundary, out string detail))
		{
			return FultonSiteResult.Invalid(
				hitBoundary ? FultonSiteRejection.NearMapBoundary : FultonSiteRejection.NoClearHeading,
				detail);
		}

		return FultonSiteResult.Valid(site, plan);
	}

	/// <summary>
	/// Rechecks a committed site without a player (the cargo Fulton, just before the catch): the sky,
	/// the leaning line, the approach, the tow and the winch must still be clear.
	/// </summary>
	public static FultonSiteResult RecheckSite(FultonSite site, FultonFlightPlan plan)
	{
		if (!IsSkyColumnClear(site.KitPosition, plan, out string skyDetail))
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.SkyBlocked, skyDetail);
		}

		if (plan.LeanDegrees > 0f && !IsLineColumnClear(site, plan, out string lineDetail))
		{
			return FultonSiteResult.Invalid(FultonSiteRejection.SkyBlocked, lineDetail);
		}

		if (!IsHeadingClear(site, plan, out bool hitBoundary, out string detail))
		{
			return FultonSiteResult.Invalid(hitBoundary ? FultonSiteRejection.NearMapBoundary : FultonSiteRejection.NoClearHeading, detail);
		}

		return FultonSiteResult.Valid(site, plan);
	}

	public static bool IsAttachSlideClear(Vector3 from, Vector3 to) => IsAttachSlideClear(from, to, out _);

	/// <summary>The same, with the name of what is in the way when the slide is not clear (null when it is).</summary>
	public static bool IsAttachSlideClear(Vector3 from, Vector3 to, out string blocker)
	{
		blocker = null;
		Vector3 lift = Vector3.up * 0.35f;
		Vector3 start = from + lift;
		Vector3 end = to + lift;
		Vector3 delta = end - start;
		float distance = delta.magnitude;
		if (distance < 0.01f)
		{
			return true;
		}

		Vector3 p1 = start + Vector3.up * BodyRadius;
		Vector3 p2 = start + Vector3.up * (BodyHeight - BodyRadius - 0.35f);
		if (!Physics.CapsuleCast(p1, p2, BodyRadius * 0.85f, delta / distance, out RaycastHit hit, distance, ObstacleMask,
			    QueryTriggerInteraction.Ignore))
		{
			return true;
		}

		blocker = hit.collider != null ? hit.collider.name : "something";
		return false;
	}

	private static bool IsSkyColumnClear(Vector3 ground, FultonFlightPlan plan, out string detail)
	{
		Vector3 origin = ground + Vector3.up * (BodyHeight + SkyColumnRadius + 0.2f);
		float height = plan.CatchHeight + BalloonClearanceAboveCatch - (origin.y - ground.y);
		if (Physics.SphereCast(origin, SkyColumnRadius, Vector3.up, out RaycastHit hit, height, AirObstacleMask,
			    QueryTriggerInteraction.Ignore))
		{
			detail = $"overhead obstruction '{hit.collider.name}' at {hit.point.y - ground.y:0.0} m";
			return false;
		}

		detail = string.Empty;
		return true;
	}

	/// <summary>
	/// The approach, the tow and the winch to the hatch, flown for this heading: the aircraft's
	/// approach and climb-out (through the winch, the hold at the hatch and its departure), the
	/// player's body along the tow and the winch, the line between them, and the boundary zones
	/// along the tow, the winch and the hold.
	/// </summary>
	private static bool IsHeadingClear(FultonSite site, FultonFlightPlan plan, out bool hitBoundary, out string detail)
	{
		hitBoundary = false;
		FultonTuning tuning = plan.Tuning;
		float towSeconds = tuning.TowSeconds;
		float winchEnd = towSeconds + FultonWinch.Seconds;
		float holdEnd = winchEnd + ExtractionHoldSeconds;
		float departureSeconds = holdEnd + AircraftDepartureSeconds;
		FultonAirframe airframe = site.Airframe;

		// Aircraft: level approach into the catch point, then the planned climb-out.
		Vector3 approachStart = site.ToWorld(plan.GetApproachPoint(tuning.AircraftApproachSeconds));
		Vector3 catchPoint = site.ToWorld(plan.CatchPoint);
		if (!IsAircraftSegmentClear(approachStart, catchPoint, site.Rotation, airframe, out detail))
		{
			detail = $"heading {site.HeadingDegrees:0}: approach {detail}";
			return false;
		}

		Vector3 previousAircraft = catchPoint;
		for (float t = 1f; t <= departureSeconds + 0.001f; t += 1f)
		{
			Vector3 aircraft = site.ToWorld(plan.AircraftPointAt(t));
			if (!IsAircraftSegmentClear(previousAircraft, aircraft, site.Rotation, airframe, out detail))
			{
				detail = $"heading {site.HeadingDegrees:0}: climb-out {detail}";
				return false;
			}

			previousAircraft = aircraft;
		}

		// Player body corridor for the tow, then the winch up to the hatch.
		Vector3 previousHarness = site.ToWorld(plan.Evaluate(0f).Harness);
		float harnessHeight = plan.HarnessHeight;
		CollectBoundaryColliders();
		for (float t = CorridorStep; t <= winchEnd + 0.001f; t += CorridorStep)
		{
			Vector3 harness = site.ToWorld(HarnessAt(plan, airframe, t));
			if (!IsBodySegmentClear(previousHarness, harness, harnessHeight, out detail))
			{
				detail = $"heading {site.HeadingDegrees:0}: body corridor at t={t:0.0}s {detail}";
				return false;
			}

			if (IsNearBoundary(harness, out string zone))
			{
				hitBoundary = true;
				detail = $"heading {site.HeadingDegrees:0}: tow enters boundary zone '{zone}' at t={t:0.0}s";
				return false;
			}

			previousHarness = harness;
		}

		// Riding at the hatch, behind the black screen, until the raid ends.
		for (float t = winchEnd; t <= holdEnd + 0.001f; t += 0.5f)
		{
			Vector3 harness = site.ToWorld(HarnessAt(plan, airframe, t));
			if (IsNearBoundary(harness, out string zone))
			{
				hitBoundary = true;
				detail = $"heading {site.HeadingDegrees:0}: hold at the hatch enters boundary zone '{zone}' at t={t:0.0}s";
				return false;
			}
		}

		// Cable: the line between the yoke (the hatch during the winch) and the harness must not cut through geometry.
		for (float t = 0f; t <= winchEnd + 0.001f; t += CableStep)
		{
			Vector3 harness = site.ToWorld(HarnessAt(plan, airframe, t)) + Vector3.up * 0.5f;
			Vector3 upper = site.ToWorld(t <= towSeconds
				? plan.Evaluate(t).AircraftCatchPoint
				: FultonWinch.Hatch(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, t));
			if (Vector3.Distance(harness, upper) > 1f &&
			    Physics.Linecast(harness, upper, out RaycastHit hit, AirObstacleMask, QueryTriggerInteraction.Ignore))
			{
				detail = $"heading {site.HeadingDegrees:0}: cable fouls '{hit.collider.name}' at t={t:0.0}s";
				return false;
			}
		}

		detail = string.Empty;
		return true;
	}

	/// <summary>
	/// The harness <paramref name="time"/> seconds after the catch: on the tow, then reeled up to
	/// the hatch, then riding there (FultonWinch).
	/// </summary>
	public static System.Numerics.Vector3 HarnessAt(FultonFlightPlan plan, FultonAirframe airframe, float time) =>
		FultonRidePath.HarnessAt(plan, airframe, time);

	/// <summary>Sweeps the airframe's fuselage, wing and fin volumes from one catch-point position to the next.</summary>
	private static bool IsAircraftSegmentClear(Vector3 from, Vector3 to, Quaternion rotation, FultonAirframe airframe, out string detail)
	{
		Vector3 delta = to - from;
		float distance = delta.magnitude;
		if (distance < 0.01f)
		{
			detail = string.Empty;
			return true;
		}

		Vector3 direction = delta / distance;
		// Banked flight (the airdrop turn) tilts the wings and fin with the airframe.
		Vector3 right = rotation * Vector3.right;
		Vector3 up = rotation * Vector3.up;
		Vector3 body = from + up * airframe.BodyAboveCatch;
		if (Physics.SphereCast(body, airframe.FuselageRadius, direction, out RaycastHit hit, distance, AirObstacleMask,
			    QueryTriggerInteraction.Ignore) ||
		    Physics.SphereCast(body + right * airframe.WingOffset, airframe.WingRadius, direction, out hit, distance,
			    AirObstacleMask, QueryTriggerInteraction.Ignore) ||
		    Physics.SphereCast(body - right * airframe.WingOffset, airframe.WingRadius, direction, out hit, distance,
			    AirObstacleMask, QueryTriggerInteraction.Ignore) ||
		    Physics.SphereCast(from + up * airframe.FinAboveCatch, airframe.FinRadius, direction, out hit, distance,
			    AirObstacleMask, QueryTriggerInteraction.Ignore))
		{
			detail = $"blocked by '{hit.collider.name}'";
			return false;
		}

		detail = string.Empty;
		return true;
	}

	private static bool IsBodySegmentClear(Vector3 fromHarness, Vector3 toHarness, float harnessHeight, out string detail)
	{
		Vector3 delta = toHarness - fromHarness;
		float distance = delta.magnitude;
		if (distance < 0.001f)
		{
			detail = string.Empty;
			return true;
		}

		Vector3 feet = fromHarness - Vector3.up * harnessHeight;
		// Keep the capsule bottom just above the start so the planted ground is not reported.
		Vector3 p1 = feet + Vector3.up * (BodyRadius + 0.08f);
		Vector3 p2 = feet + Vector3.up * (BodyHeight - BodyRadius);
		int mask = fromHarness.y - harnessHeight > 3f || toHarness.y - harnessHeight > 3f
			? AirObstacleMask
			: ObstacleMask;
		if (Physics.CapsuleCast(p1, p2, BodyRadius, delta / distance, out RaycastHit hit, distance, mask,
			    QueryTriggerInteraction.Ignore))
		{
			detail = $"blocked by '{hit.collider.name}'";
			return false;
		}

		detail = string.Empty;
		return true;
	}

	private static void CollectBoundaryColliders()
	{
		s_boundaryColliders.Clear();
		BorderZone[] zones = Singleton<GameWorld>.Instance?.BorderZones;
		if (zones == null)
		{
			return;
		}

		foreach (BorderZone zone in zones)
		{
			if (zone != null && zone.isActiveAndEnabled && zone.Collider != null && zone.Collider.enabled)
			{
				s_boundaryColliders.Add(zone.Collider);
			}
		}
	}

	private static bool IsNearBoundary(Vector3 harness, out string zoneName)
	{
		Vector3 centre = harness - Vector3.up * 0.4f;
		foreach (Collider collider in s_boundaryColliders)
		{
			if (collider == null)
			{
				continue;
			}

			Vector3 closest = collider.ClosestPoint(centre);
			if ((closest - centre).sqrMagnitude <= BoundaryMargin * BoundaryMargin)
			{
				zoneName = collider.name;
				return true;
			}
		}

		zoneName = string.Empty;
		return false;
	}
}
