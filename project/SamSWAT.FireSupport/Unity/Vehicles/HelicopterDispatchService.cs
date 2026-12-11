using Cysharp.Threading.Tasks;
using System;
using System.Threading;
using UnityEngine;
using Random = UnityEngine.Random;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Shared request, payment, and dispatch lifecycle for UH-60 services.
/// Product-specific behavior belongs to the concrete extraction, cargo and
/// covered extraction services rather than being selected inside an
/// extraction service.
/// </summary>
public abstract class HelicopterDispatchService : FireSupportService
{
	private readonly FireSupportSpotter _spotter;

	protected HelicopterDispatchService(
		FireSupportSpotter spotter,
		int maxRequests)
		: base(maxRequests)
	{
		_spotter = spotter;
	}

	public override async UniTaskVoid PlanRequest(
		CancellationToken cancellationToken,
		bool requirePrepaidAuthorization)
	{
		// A service that cannot fly now stops before the player marks the
		// pickup point. The service shows its own notice; nothing is charged.
		if (!CanStartPlanning())
		{
			return;
		}

		SetLocationResult locationResult =
			await _spotter.SetLocation(checkSpace: true, cancellationToken);

		if (!locationResult.Success)
		{
			return;
		}

		await _spotter.ConfirmLocation(cancellationToken);
		// The raid can change while the player marks. Check again before payment.
		if (!CanStartPlanning())
		{
			return;
		}

		FireSupportAuthorizationUse authorizationUse =
			await FireSupportPayment.TryPayForDeploymentAsync(SupportType, requirePrepaidAuthorization);
		if (!authorizationUse.Ok)
		{
			return;
		}

		ConfirmRequest(
				locationResult.TargetLocation,
				authorizationUse,
				cancellationToken)
			.Forget();
	}

	protected virtual void PlayRequestAcknowledgement()
	{
	}

	/// <summary>
	/// False stops the request before the player marks or pays. The service
	/// shows the reason to the player itself.
	/// </summary>
	protected virtual bool CanStartPlanning()
	{
		return true;
	}

	/// <summary>
	/// False keeps the request on this PC: it is never sent over the Fika
	/// network, and this PC starts the helicopter itself.
	/// </summary>
	protected virtual bool SendOverFikaNetwork => true;

	/// <summary>Called once after the helicopter started and the payment was kept.</summary>
	protected virtual void OnDispatchAccepted()
	{
	}

	/// <summary>Called after a dispatch that did not start was refunded.</summary>
	protected virtual void OnDispatchFailed(FireSupportNetworkRequestResult result)
	{
	}

	private async UniTaskVoid ConfirmRequest(
		Vector3 position,
		FireSupportAuthorizationUse authorizationUse,
		CancellationToken cancellationToken)
	{
		requestAvailable = false;
		bool consumedBaseRequest = authorizationUse.ConsumesBaseRequest;
		ESupportType effectiveSupportType = authorizationUse.ConsumedAuthorization
			? authorizationUse.ConsumedAuthorizationType
			: SupportType;
		HelicopterTimingSnapshot timingSnapshot =
			FireSupportTuningSettings.CaptureHelicopterTiming(effectiveSupportType);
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
			PlayRequestAcknowledgement();

			var randomEulerAngles =
				new Vector3(0, Random.Range(0, 360), 0);
			string supportRequestId =
				BuildDispatchRequestId(authorizationUse);
			bool playLocalArrivalAudio = false;
			FireSupportNetworkRequestResult dispatchResult = SendOverFikaNetwork
				? await FireSupportNetworking.TryHandleSupportRequestAsync(
					effectiveSupportType,
					position,
					Vector3.zero,
					randomEulerAngles,
					cancellationToken,
					supportRequestId: supportRequestId,
					helicopterTimingSnapshot: timingSnapshot)
				: FireSupportNetworkRequestResult.NotHandled("LocalOnlyService");
			if (!dispatchResult.Handled)
			{
				if (cancellationToken.IsCancellationRequested)
				{
					dispatchResult = FireSupportNetworkRequestResult.Cancel();
				}
				else
				{
					await UniTask.WaitForSeconds(
						timingSnapshot.DispatchDelaySeconds,
						cancellationToken: cancellationToken);
					bool localSuccess =
						await FireSupportRuntime.TryProcessRequest(
							effectiveSupportType,
							position,
							Vector3.zero,
							randomEulerAngles,
							visualOnly: false,
							visualSeed: 0,
							cancellationToken: cancellationToken,
							helicopterTimingSnapshot: timingSnapshot,
							supportRequestId: supportRequestId);
					dispatchResult = localSuccess
						? FireSupportNetworkRequestResult.Accept(
							"LocalRuntimeStarted")
						: FireSupportNetworkRequestResult.Reject(
							"LocalRuntimeStartFailed");
					playLocalArrivalAudio = localSuccess;
				}
			}

			if (!dispatchResult.Accepted)
			{
				failureFinalized = true;
				await RestoreFailedDispatch(
					authorizationUse,
					consumedBaseRequest,
					dispatchResult);
				return;
			}

			accepted = true;
			FireSupportPayment.CommitConsumedAuthorization(authorizationUse);
			NotifyDispatchAccepted();
			if (playLocalArrivalAudio)
			{
				TryPlayHeliArrivalAudio();
			}

			await UniTask.WaitForSeconds(
				GetCompletionDelay(timingSnapshot),
				cancellationToken: cancellationToken);

			controller
				.StartCooldown(
					FireSupportTuningSettings.GetRequestCooldown(),
					cancellationToken,
					OnCooldownOver)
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
					FireSupportNetworkRequestResult.Reject(
						"LocalDispatchException"));
			}
		}
	}

	private static void TryPlayHeliArrivalAudio()
	{
		try
		{
			FireSupportAudio.Instance?.PlayVoiceover(
				EVoiceoverType.SupportHeliArrivingToPickup);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning(
				$"UH-60 arrival voiceover failed after dispatch acceptance. {ex}");
		}
	}

	private async UniTask RestoreFailedDispatch(
		FireSupportAuthorizationUse authorizationUse,
		bool consumedBaseRequest,
		FireSupportNetworkRequestResult result)
	{
		await FireSupportPayment.RefundConsumedAuthorizationAsync(
			authorizationUse);
		if (consumedBaseRequest)
		{
			availableRequests++;
		}

		requestAvailable = true;
		FireSupportController.Instance?.CanCallSupport(true);
		FireSupportPlugin.LogSource.LogWarning(
			$"UH-60 dispatch did not start. state={result.State}, reason={result.Reason}, requestId={authorizationUse.RequestId}.");
		NotifyDispatchFailed(result);
	}

	private void NotifyDispatchAccepted()
	{
		try
		{
			OnDispatchAccepted();
		}
		catch (Exception ex)
		{
			// The helicopter already started. A notice failure cannot cancel it.
			FireSupportPlugin.LogSource?.LogWarning(
				$"UH-60 dispatch notice failed after acceptance. {ex.Message}");
		}
	}

	private void NotifyDispatchFailed(FireSupportNetworkRequestResult result)
	{
		try
		{
			OnDispatchFailed(result);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning(
				$"UH-60 dispatch failure notice failed. {ex.Message}");
		}
	}

	private static string BuildDispatchRequestId(
		FireSupportAuthorizationUse authorizationUse)
	{
		string parentId =
			string.IsNullOrWhiteSpace(authorizationUse?.RequestId)
				? Guid.NewGuid().ToString("N")
				: authorizationUse.RequestId;
		return $"{parentId}:pass:0";
	}

	private void OnCooldownOver()
	{
		requestAvailable = true;
	}

	private static float GetCompletionDelay(
		HelicopterTimingSnapshot timingSnapshot)
	{
		const float baseArrivalAnimationSeconds = 35f;
		float speedMultiplier =
			Mathf.Max(0.01f, timingSnapshot.SpeedMultiplier);
		return baseArrivalAnimationSeconds / speedMultiplier +
		       timingSnapshot.WaitTimeSeconds;
	}
}
