using EFT.Communications;
using SamSWAT.FireSupport.ArysReloaded.Integration;
using System;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Covered extraction (the Escort service key and card). It is the normal UH-60
/// extraction (with the hoist when that setting is on), with the request type
/// Escort. The optional TSC HH-60 add-on
/// sees that type on the helicopter and its door gunners give suppressive cover
/// fire from the approach until departure. The helicopter does not patrol.
/// The request stays on this PC, in a raid that this PC hosts: it is never sent
/// over the Fika network. Payment and refunds follow the normal extraction.
/// </summary>
public sealed class HelicopterEscortService(
	FireSupportSpotter spotter,
	int maxRequests) : HelicopterDispatchService(spotter, maxRequests)
{
	public override ESupportType SupportType => ESupportType.Escort;

	// The door-gun cover runs only on the PC that requests the pickup.
	protected override bool SendOverFikaNetwork => false;

	// Checked before the player marks the pickup point and pays.
	protected override bool CanStartPlanning()
	{
		if (FireSupportServerConfigClient.IsFikaClientHostAuthorityActive)
		{
			NotifyNotStarted(EscortServiceMessages.HostOnly, null, authorizationReturned: false);
			return false;
		}

		if (!EscortBridge.TryCheckReady(out string readyReason, out string readyDetail))
		{
			NotifyNotStarted(readyReason, readyDetail, authorizationReturned: false);
			return false;
		}

		return true;
	}

	protected override void PlayRequestAcknowledgement()
	{
		FireSupportAudio.Instance.PlayVoiceover(
			EVoiceoverType.StationExtractionRequest);
	}

	protected override void OnDispatchAccepted()
	{
		NotificationManager.DisplayMessageNotification(
			"TSC: Covered extraction confirmed. The HH-60 door gunners cover the approach and the pickup.",
			ENotificationDurationType.Long,
			ENotificationIconType.Default,
			null);
	}

	protected override void OnDispatchFailed(FireSupportNetworkRequestResult result)
	{
		if (result.State == FireSupportNetworkRequestState.Cancelled)
		{
			return;
		}

		NotifyNotStarted(EscortServiceMessages.Failed, null, authorizationReturned: true);
	}

	private static void NotifyNotStarted(string reason, string detail, bool authorizationReturned)
	{
		try
		{
			string text = $"TSC: {EscortServiceMessages.DescribeFailure(reason, detail)}";
			if (authorizationReturned)
			{
				text += " Your authorization was returned.";
			}

			NotificationManager.DisplayWarningNotification(text, ENotificationDurationType.Long);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"Covered extraction notice failed. {ex.Message}");
		}
	}
}
