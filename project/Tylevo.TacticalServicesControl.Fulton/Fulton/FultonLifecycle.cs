using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public enum FultonPhase
{
	Idle = 0,
	/// <summary>Kit is planted and opening.</summary>
	Deploying = 1,
	/// <summary>Balloon is rising and paying out the pickup line.</summary>
	Inflating = 2,
	/// <summary>Line is up; the aircraft is inbound. The player may still reposition.</summary>
	Approaching = 3,
	/// <summary>Control taken; the player is clipped in and braced at the kit.</summary>
	Bracing = 4,
	/// <summary>Line caught, slack paying out and snatch building.</summary>
	Caught = 5,
	/// <summary>Player is airborne behind the aircraft.</summary>
	Towing = 6,
	/// <summary>The extraction call was made; holding the player until the raid ends.</summary>
	Extracting = 7,
	/// <summary>Airborne interruption: the player is being lowered to the ground.</summary>
	Recovering = 8,
	Finished = 9,
	/// <summary>The kit is on its way by air: the aircraft's drop run and the parachute descent. Precedes Deploying.</summary>
	Delivering = 10
}

public enum FultonOutcome
{
	None = 0,
	/// <summary>Player extracted alive through the normal session-stop endpoint.</summary>
	Extracted,
	/// <summary>Player cancelled before the catch.</summary>
	Cancelled,
	/// <summary>Player was not clipped in, or clearance changed, at brace time.</summary>
	MissedPickup,
	/// <summary>The pickup could not be created or started.</summary>
	InitializationFailed,
	/// <summary>Player died.</summary>
	PlayerDied,
	/// <summary>The raid or game world ended underneath the sequence.</summary>
	RaidEnded,
	/// <summary>Airborne fault; the player was lowered safely and released.</summary>
	Recovered,
	/// <summary>Cargo pickup: the aircraft caught the line and the cargo is aboard (it is delivered after the raid).</summary>
	CargoDelivered
}

public enum FultonSettlement
{
	None = 0,
	/// <summary>The reserved authorization must be committed (spent).</summary>
	Commit,
	/// <summary>The reserved authorization must be refunded.</summary>
	Refund
}

/// <summary>
/// Pure Fulton phase and settlement rules.
///
/// Payment policy: the authorization is reserved before the kit is deployed,
/// committed exactly once when the aircraft catches the line with a living
/// player clipped in, and refunded exactly once for every pre-catch terminal
/// outcome. After the catch it is never refunded. The extraction endpoint is
/// requested at most once, only after the commit and only for a living player.
/// </summary>
public sealed class FultonLifecycle
{
	private bool _commitIssued;
	private bool _refundIssued;
	private bool _extractionRequested;
	private bool _extractionFailed;

	public FultonPhase Phase { get; private set; } = FultonPhase.Idle;
	public FultonOutcome Outcome { get; private set; } = FultonOutcome.None;
	public bool IsCommitted => _commitIssued;
	public bool IsRefunded => _refundIssued;
	public bool ExtractionRequested => _extractionRequested;
	/// <summary>True when the extraction endpoint was requested and actually invoked.</summary>
	public bool ExtractionInvoked => _extractionRequested && !_extractionFailed;
	public bool IsTerminal => Phase == FultonPhase.Finished;
	/// <summary>True from the brace until release: the sequence owns the player.</summary>
	public bool OwnsPlayer => Phase is FultonPhase.Bracing or FultonPhase.Caught or FultonPhase.Towing
		or FultonPhase.Extracting or FultonPhase.Recovering;
	public bool IsAirborneOrCommitted => _commitIssued;

	public static bool IsPreCatch(FultonPhase phase) =>
		phase is FultonPhase.Idle or FultonPhase.Delivering or FultonPhase.Deploying or FultonPhase.Inflating
			or FultonPhase.Approaching or FultonPhase.Bracing;

	/// <summary>Moves forward through the pre-catch phases. Returns false for an illegal transition.</summary>
	public bool TryAdvance(FultonPhase next)
	{
		if (IsTerminal)
		{
			return false;
		}

		bool legal = (Phase, next) switch
		{
			(FultonPhase.Idle, FultonPhase.Deploying) => true,
			(FultonPhase.Idle, FultonPhase.Delivering) => true,
			(FultonPhase.Delivering, FultonPhase.Deploying) => true,
			(FultonPhase.Deploying, FultonPhase.Inflating) => true,
			(FultonPhase.Inflating, FultonPhase.Approaching) => true,
			(FultonPhase.Approaching, FultonPhase.Bracing) => true,
			(FultonPhase.Caught, FultonPhase.Towing) => true,
			(FultonPhase.Towing, FultonPhase.Extracting) => true,
			(FultonPhase.Caught, FultonPhase.Recovering) => true,
			(FultonPhase.Towing, FultonPhase.Recovering) => true,
			(FultonPhase.Extracting, FultonPhase.Recovering) => _extractionFailed,
			_ => false
		};

		if (legal)
		{
			Phase = next;
		}

		return legal;
	}

	/// <summary>
	/// The aircraft caught the line. Only legal while braced; a dead player
	/// is never committed, the caller must finish with <see cref="FultonOutcome.PlayerDied"/> instead.
	/// </summary>
	public FultonSettlement Catch(bool playerAlive)
	{
		if (Phase != FultonPhase.Bracing || !playerAlive || _commitIssued || _refundIssued)
		{
			return FultonSettlement.None;
		}

		Phase = FultonPhase.Caught;
		_commitIssued = true;
		return FultonSettlement.Commit;
	}

	/// <summary>
	/// Returns true exactly once, when the player is alive, the payment is
	/// committed and the tow is in progress. The caller then invokes the
	/// extraction endpoint.
	/// </summary>
	public bool TryRequestExtraction(bool playerAlive)
	{
		if (_extractionRequested || !_commitIssued || !playerAlive || Phase != FultonPhase.Towing)
		{
			return false;
		}

		_extractionRequested = true;
		Phase = FultonPhase.Extracting;
		return true;
	}

	/// <summary>
	/// The extraction endpoint could not be invoked after it was requested.
	/// The player is recovered instead and can never be reported extracted.
	/// </summary>
	public void MarkExtractionFailed()
	{
		if (!_extractionRequested || IsTerminal)
		{
			return;
		}

		_extractionFailed = true;
		Phase = FultonPhase.Recovering;
	}

	/// <summary>
	/// Ends the sequence. Returns the settlement the caller must perform
	/// (at most one refund in the life of the sequence).
	/// </summary>
	public FultonSettlement Finish(FultonOutcome outcome)
	{
		if (outcome == FultonOutcome.None)
		{
			throw new ArgumentOutOfRangeException(nameof(outcome));
		}

		if (IsTerminal)
		{
			return FultonSettlement.None;
		}

		if (outcome == FultonOutcome.Extracted && !ExtractionInvoked)
		{
			throw new InvalidOperationException("A Fulton pickup cannot report extraction unless the extraction endpoint was invoked.");
		}

		if (outcome == FultonOutcome.CargoDelivered && !_commitIssued)
		{
			throw new InvalidOperationException("A Fulton cargo pickup cannot report delivery before the aircraft caught the line.");
		}

		Phase = FultonPhase.Finished;
		Outcome = outcome;
		if (_commitIssued || _refundIssued)
		{
			return FultonSettlement.None;
		}

		_refundIssued = true;
		return FultonSettlement.Refund;
	}

	/// <summary>
	/// Outcome to use when the sequence must stop for <paramref name="reason"/>,
	/// taking the committed/airborne state into account.
	/// </summary>
	public FultonOutcome ResolveInterruption(FultonOutcome reason)
	{
		if (reason is FultonOutcome.PlayerDied or FultonOutcome.RaidEnded)
		{
			return reason;
		}

		if (ExtractionInvoked)
		{
			return FultonOutcome.Extracted;
		}

		// Airborne faults never become a refunded cancellation: once caught the
		// player is recovered to the ground instead.
		return _commitIssued ? FultonOutcome.Recovered : reason;
	}
}
