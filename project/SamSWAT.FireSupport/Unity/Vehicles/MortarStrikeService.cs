using Cysharp.Threading.Tasks;
using EFT.Communications;
using SamSWAT.FireSupport.ArysReloaded.Integration;
using System;
using System.Threading;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Mortar strike from the optional Mortar Strikes mod. The player marks one
/// point like the A-10 target, pays like the A-10, and the raid authority
/// (solo raid or Fika host) starts the strike through <see cref="MortarBridge"/>.
/// A strike that does not start returns the authorization.
/// </summary>
public sealed class MortarStrikeService(
	FireSupportSpotter spotter,
	int maxRequests) : FireSupportService(maxRequests)
{
	public override ESupportType SupportType => ESupportType.Mortar;

	public override async UniTaskVoid PlanRequest(CancellationToken cancellationToken, bool requirePrepaidAuthorization)
	{
		// A Fika client cannot see the host's mortar state. Every other peer is the
		// raid authority, so it checks Mortar before the player marks and pays.
		if (!FireSupportServerConfigClient.IsFikaClientHostAuthorityActive &&
		    !MortarBridge.TryCheckStrikeReady(out string readyReason))
		{
			NotifyNotStarted(readyReason, authorizationReturned: false);
			return;
		}

		SetLocationResult locationResult = await spotter.SetLocation(checkSpace: false, cancellationToken);
		if (!locationResult.Success)
		{
			return;
		}

		Vector3 targetLocation = locationResult.TargetLocation;
		await spotter.ConfirmLocation(targetLocation, cancellationToken);
		FireSupportAuthorizationUse authorizationUse =
			await FireSupportPayment.TryPayForDeploymentAsync(SupportType, requirePrepaidAuthorization);
		if (!authorizationUse.Ok)
		{
			return;
		}

		ConfirmRequest(targetLocation, authorizationUse, cancellationToken).Forget();
	}

	private async UniTaskVoid ConfirmRequest(
		Vector3 targetLocation,
		FireSupportAuthorizationUse authorizationUse,
		CancellationToken cancellationToken)
	{
		requestAvailable = false;
		bool consumedBaseRequest = authorizationUse.ConsumesBaseRequest;
		if (consumedBaseRequest)
		{
			availableRequests--;
		}

		bool accepted = false;
		bool failureFinalized = false;
		try
		{
			cancellationToken.ThrowIfCancellationRequested();
			FireSupportController controller = FireSupportController.Instance;
			if (controller == null)
			{
				throw new InvalidOperationException(
					"Fire support controller was unavailable after payment.");
			}

			controller.CanCallSupport(false);
			FireSupportNetworkRequestResult result = await DispatchStrike(
				targetLocation,
				BuildDispatchRequestId(authorizationUse),
				cancellationToken);
			if (!result.Accepted)
			{
				failureFinalized = true;
				await RestoreFailedDispatch(authorizationUse, consumedBaseRequest, result);
				return;
			}

			accepted = true;
			FireSupportPayment.CommitConsumedAuthorization(authorizationUse);
			NotifyStrikeConfirmed();
			controller
				.StartCooldown(FireSupportTuningSettings.GetRequestCooldown(), cancellationToken, OnCooldownOver)
				.Forget();
		}
		catch (OperationCanceledException)
		{
			if (!accepted && !failureFinalized)
			{
				await RestoreFailedDispatch(
					authorizationUse,
					consumedBaseRequest,
					FireSupportNetworkRequestResult.Cancel());
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogError(ex);
			if (!accepted && !failureFinalized)
			{
				await RestoreFailedDispatch(
					authorizationUse,
					consumedBaseRequest,
					FireSupportNetworkRequestResult.Reject("LocalDispatchException"));
			}
		}
	}

	private static async UniTask<FireSupportNetworkRequestResult> DispatchStrike(
		Vector3 targetLocation,
		string supportRequestId,
		CancellationToken cancellationToken)
	{
		// In a Fika raid the host owns the artillery. TSC sends the request to the
		// host, and the host calls Mortar. Mortar's own Fika forwarding is not used.
		FireSupportNetworkRequestResult networkResult =
			await FireSupportNetworking.TryHandleSupportRequestAsync(
				ESupportType.Mortar,
				targetLocation,
				Vector3.zero,
				Vector3.zero,
				cancellationToken,
				supportRequestId: supportRequestId);
		if (networkResult.Handled)
		{
			return networkResult;
		}

		if (cancellationToken.IsCancellationRequested)
		{
			return FireSupportNetworkRequestResult.Cancel();
		}

		return MortarBridge.TryCallStrike(targetLocation, out string reason)
			? FireSupportNetworkRequestResult.Accept("LocalMortarStarted")
			: FireSupportNetworkRequestResult.Reject(reason);
	}

	private async UniTask RestoreFailedDispatch(
		FireSupportAuthorizationUse authorizationUse,
		bool consumedBaseRequest,
		FireSupportNetworkRequestResult result)
	{
		await FireSupportPayment.RefundConsumedAuthorizationAsync(authorizationUse);
		if (consumedBaseRequest)
		{
			availableRequests++;
		}

		requestAvailable = true;
		FireSupportController.Instance?.CanCallSupport(true);
		FireSupportPlugin.LogSource.LogWarning(
			$"Mortar strike did not start. state={result.State}, reason={result.Reason}, requestId={authorizationUse.RequestId}.");
		if (result.State != FireSupportNetworkRequestState.Cancelled)
		{
			NotifyNotStarted(result.Reason, authorizationReturned: true);
		}
	}

	private static void NotifyStrikeConfirmed()
	{
		try
		{
			NotificationManager.DisplayMessageNotification(
				"TSC: Mortar strike confirmed. Shells are on the way. Take cover.",
				ENotificationDurationType.Long,
				ENotificationIconType.Default,
				null);
		}
		catch (Exception ex)
		{
			// The strike already started. A notice failure cannot cancel it.
			FireSupportPlugin.LogSource?.LogWarning($"Mortar confirmation notice failed. {ex.Message}");
		}
	}

	private static void NotifyNotStarted(string reason, bool authorizationReturned)
	{
		try
		{
			string text = $"TSC: {MortarStrikeMessages.DescribeFailure(reason)}";
			if (authorizationReturned)
			{
				text += " Your authorization was returned.";
			}

			NotificationManager.DisplayWarningNotification(text, ENotificationDurationType.Long);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"Mortar notice failed. {ex.Message}");
		}
	}

	private static string BuildDispatchRequestId(FireSupportAuthorizationUse authorizationUse)
	{
		string parentId = string.IsNullOrWhiteSpace(authorizationUse?.RequestId)
			? Guid.NewGuid().ToString("N")
			: authorizationUse.RequestId;
		return $"{parentId}:pass:0";
	}

	private void OnCooldownOver()
	{
		requestAvailable = true;
	}
}
