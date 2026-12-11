#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>Which model flies the pickup.</summary>
public enum FultonAirframeKind
{
	/// <summary>
	/// The Lockheed P2V Neptune (helijah, CC BY 4.0) shipped with the mod: the aircraft of the
	/// first Fulton pickup of a person (12 August 1958).
	/// </summary>
	Neptune = 0,
	/// <summary>EFT's own airdrop transport (IL-76MD-90), borrowed from the raid's object pool.</summary>
	EftTransport = 1,
	/// <summary>Primitive placeholder transport, IL-76 sized.</summary>
	Placeholder = 2
}

/// <summary>
/// Clearance and drop geometry of a pickup aircraft, relative to its yoke lock (the catch
/// point): the site validator sweeps these volumes along the approach, climb-out and airdrop
/// turn, and the airdrop planner releases the kit from the drop point. Dependency-free so the
/// regression tests can compare it with the shipped model's anchors.
/// </summary>
public readonly struct FultonAirframe
{
	private FultonAirframe(FultonAirframeKind kind, float bodyAboveCatch, float fuselageRadius, float wingOffset, float wingRadius,
		float finAboveCatch, float finRadius, float releaseBehindCatch, float releaseAboveCatch)
	{
		Kind = kind;
		BodyAboveCatch = bodyAboveCatch;
		FuselageRadius = fuselageRadius;
		WingOffset = wingOffset;
		WingRadius = wingRadius;
		FinAboveCatch = finAboveCatch;
		FinRadius = finRadius;
		ReleaseBehindCatch = releaseBehindCatch;
		ReleaseAboveCatch = releaseAboveCatch;
	}

	public FultonAirframeKind Kind { get; }
	/// <summary>Centre of the swept fuselage volume above the lock (the lock is at chin level).</summary>
	public float BodyAboveCatch { get; }
	/// <summary>Covers the fuselage and, on the Neptune, the propeller discs beside it.</summary>
	public float FuselageRadius { get; }
	public float WingOffset { get; }
	public float WingRadius { get; }
	public float FinAboveCatch { get; }
	public float FinRadius { get; }
	/// <summary>Where an airdropped kit leaves the aircraft: the IL-76's ramp, the Neptune's bomb bay.</summary>
	public float ReleaseBehindCatch { get; }
	public float ReleaseAboveCatch { get; }
	/// <summary>Furthest the airframe reaches sideways from the lock (wingtip with margin).</summary>
	public float HalfSpan => WingOffset + WingRadius;

	/// <summary>
	/// P2V-7 Neptune (31.6 m span, 27.9 m long): fuselage centre about 1.9 m over the lock, props
	/// to 6 m out, wingtip tanks at 15.8 m, fin 7.6 m over the lock; bomb bay 10.1 m behind it.
	/// </summary>
	public static FultonAirframe Neptune { get; } = new(FultonAirframeKind.Neptune,
		bodyAboveCatch: 2f, fuselageRadius: 6.3f, wingOffset: 11f, wingRadius: 5.2f,
		finAboveCatch: 6.5f, finRadius: 2.5f, releaseBehindCatch: 10.1f, releaseAboveCatch: 0.47f);

	/// <summary>IL-76 (50.5 m span): the original clearance volumes, cargo ramp 30 m behind the lock.</summary>
	public static FultonAirframe Il76 { get; } = new(FultonAirframeKind.EftTransport,
		bodyAboveCatch: 3f, fuselageRadius: 6f, wingOffset: 17f, wingRadius: 5f,
		finAboveCatch: 11f, finRadius: 3f, releaseBehindCatch: FultonDropPlanner.RampBehindCatchPoint,
		releaseAboveCatch: FultonDropPlanner.RampAboveCatchPoint);

	public static FultonAirframe For(FultonAirframeKind kind) => kind switch
	{
		FultonAirframeKind.Neptune => Neptune,
		// The placeholder is IL-76 sized (40 m wing, 30 m body).
		FultonAirframeKind.Placeholder => new FultonAirframe(FultonAirframeKind.Placeholder, Il76.BodyAboveCatch, Il76.FuselageRadius,
			Il76.WingOffset, Il76.WingRadius, Il76.FinAboveCatch, Il76.FinRadius, Il76.ReleaseBehindCatch, Il76.ReleaseAboveCatch),
		_ => Il76
	};
}
