using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI.Screens;
using System;
using System.Collections;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public sealed class UavDeviceController : Player.UsableItemController, IQuickUseItem
{
	private const int HandsLayer = 1;
	private const float TapAudioDelaySeconds = 7f / 30f;
	private const float StartupAnimatorLogSeconds = 2f;
	private const float StartupAnimatorLogIntervalSeconds = 0.25f;
	private const float AuthorizationIdleWaitSeconds = 6f;
	private const float PortraitOutroPoseTimeoutSeconds = 1.45f;
	private const float ConfirmAnimatorWaitTimeoutSeconds = 1.25f;
	private const float AuthorizingFadeSeconds = 0.2f;
	private const float AuthorizedFadeSeconds = 0.25f;
	private const string TapAudioClipName = "Blastgang_finger_tap_oneshot_FP";
	private const float PhoneZoomStartDelaySeconds = 0.08f;
	private const float UprightRevealSeconds = 0.26f;
	private const float UprightRevealLowerOffset = 0.16f;
	private const float UprightHiddenEquipSpeedMultiplier = 2.5f;
	private const float UprightDeferredRestoreTimeoutSeconds = 2.25f;
	private const float UprightHiddenHandsCameraOffset = 1.5f;

	private static UavDeviceController s_uprightPhoneGripOwner;
	private static UavDeviceController s_phoneZoomOwner;
	private static float s_phoneZoomOriginalFov;
	private static Vector3 s_phoneFramingOriginalOffset;
	private static WeakReference<CameraManager> s_phoneZoomRestoreCamera;
	private static float s_phoneZoomRestoreUntil;
	private static int s_phoneSessionGeneration;

	internal static int PhoneSessionGeneration => s_phoneSessionGeneration;
	internal static bool IsPhoneZoomRestorePending =>
		s_phoneZoomRestoreCamera != null &&
		s_phoneZoomRestoreCamera.TryGetTarget(out CameraManager camera) &&
		CameraManager.Exist && ReferenceEquals(camera, CameraManager.Instance) &&
		Time.time < s_phoneZoomRestoreUntil;

	private Player _ownerPlayer;
	private AudioSource _tapAudioSource;
	private UavPhoneScreenRenderer _phoneScreen;
	private TerraGroupPhoneState _phoneState = TerraGroupPhoneState.Home;
	private ESupportType _selectedSupportType = ESupportType.Uav;
	private bool _authorizationSessionActive;
	private bool _authorizationInputLocked;
	private Callback<IQuickUseItem> _onUsedCallback;
	private bool _handsUseCallbackCompleted;
	private event Action<UavDeviceController, bool> _authorizationSessionFinished;
	private bool _finishNotified;
	private bool _finishPending;
	private bool _finishSuccess;
	private bool _authorizationOutroPreplayed;
	private bool _phoneAnimatorSpeedCustomized;
	private bool _confirmationSequenceRunning;
	private bool _paymentAttempted;
	private bool _authorizationGranted;
	private readonly PhonePurchaseDeploymentTransition _purchaseDeploymentTransition = new();
	private bool _restoreStarted;
	private bool _phoneVisualTerminalPhaseSent;
	private Coroutine _confirmationSequenceCoroutine;
	private bool _deployPoseReady;
	private System.Collections.Generic.List<ESupportType> _deployEntries;
	private int _deploySelectionIndex;
	private readonly System.Collections.Generic.List<(Transform upperArm, Transform forearm)> _tuckedRightArms = new();
	private readonly System.Collections.Generic.List<(Renderer renderer, bool forceRenderingOff)> _uprightPhoneRenderers = new();
	private readonly System.Collections.Generic.List<(Renderer renderer, bool forceRenderingOff)> _uprightHandRenderers = new();
	private bool _beforeRenderHooked;
	private bool _rightArmHideActive;
	private bool _deployPosePinned;
	private float _deployInputArmedAt;
	private bool _uprightEquipCompleted;
	private float _uprightRevealStartedAt = -1f;
	private bool _uprightPresentationRevealScheduled;
	private bool _uprightRendererRestoreDeferred;
	private float _uprightDeferredRestoreDeadline = -1f;
	private int _uprightPhoneRestoreAfterFrame = -1;
	private float _uprightPhoneRestoreDeadline = -1f;
	private bool _uprightAnimatorCullingCaptured;
	private AnimatorCullingMode _uprightAnimatorCullingMode;
	private bool _uprightAnimatorSpeedCaptured;
	private float _uprightAnimatorSpeed;
	private float _uprightHiddenEquipSpeed;
	private bool _uprightFallbackCameraOffsetActive;
	private Vector3 _uprightFallbackCameraOffset;
	private bool _phoneZoomApplied;
	private bool _phoneFramingApplied;
	private readonly PhonePresentationTransition _phonePresentationTransition = new();
	private CameraManager _phoneZoomCamera;
	private Vector3 _phoneFramingStartOffset;
	private float _phoneZoomStartFov;
	private float _phoneZoomTargetFov;
	private float _phoneZoomRaisedFov;
	private bool _phoneZoomSprintSuppressed;
	private int _phoneZoomFirstWritableFrame = -1;
	private bool _phonePresentationOwnershipObserved;
	private bool _phonePointerActive;
	private bool _phonePointerNeedsModifierRelease;
	private bool _phonePointerMouseOwned;
	private int _phonePointerMouseFrame = -1;
	private UavPhonePointerInputNode _phonePointerInputNode;
	private UavPhoneGripBinding _phoneGripBinding;

	public Animator PhoneAnimator { get; private set; }
	public UavPhoneLaunchMode LaunchMode { get; set; } = UavPhoneLaunchMode.ManualAuthorization;
	public bool IsAuthorizationSessionActive => _authorizationSessionActive;

	/// <summary>
	/// Support type committed from the deploy selector or purchase handoff.
	/// The raid controller dispatches it after camera restoration, and the
	/// authorization is consumed only when deployment is confirmed.
	/// </summary>
	public ESupportType PendingDeployment { get; private set; } = ESupportType.None;

	public static bool ShouldSuppressQuickUse(Player player)
	{
		return player?.HandsController is UavDeviceController controller &&
		       controller.LaunchMode != UavPhoneLaunchMode.InternalUavActivation;
	}

	public event Action<UavDeviceController, bool> AuthorizationSessionFinished
	{
		add
		{
			_authorizationSessionFinished += value;
			if (_finishPending)
			{
				value?.Invoke(this, _finishSuccess);
			}
		}
		remove => _authorizationSessionFinished -= value;
	}

	/// <summary>
	/// True when EFT's quick-use flow owns this session: EFT installed a
	/// completion callback and will restore the previous item itself after
	/// the session finishes. External code must not run its own restore
	/// (DestroyController/TrySetLastEquippedWeapon) on top of that, or the
	/// two hand swaps race and wedge EFT's interaction state machine.
	/// </summary>
	public bool IsQuickUseSession => _onUsedCallback != null;

	private static bool IsUprightPhoneMode(UavPhoneLaunchMode launchMode)
	{
		return launchMode == UavPhoneLaunchMode.DeployMenu ||
		       launchMode == UavPhoneLaunchMode.UavRadarMonitor ||
		       launchMode == UavPhoneLaunchMode.DangerCloseIncomingCall;
	}

	/// <summary>
	/// Marks the end of EFT's SpawnController transaction for an upright phone session.
	/// Radar expiry is allowed to request the outro only after this point;
	/// doing it while SpawnController is still waiting can strand the hand swap.
	/// </summary>
	public void NotifyExternalEquipCompleted()
	{
		if (!IsUprightPhoneMode(LaunchMode))
		{
			return;
		}

		_uprightEquipCompleted = true;
		if (LaunchMode == UavPhoneLaunchMode.UavRadarMonitor &&
		    !_finishNotified &&
		    !UavReconOverlay.IsReconActive)
		{
			FinishRadarMonitorSession("recon link ended during phone equip");
		}
		else if (LaunchMode == UavPhoneLaunchMode.DangerCloseIncomingCall &&
		         !UavPhoneHotkeyController.IsDangerCloseAnswerActive)
		{
			FinishDangerCloseWarningSession("warning ended during phone equip");
		}
	}

	public void SetOnUsedCallback(Callback<IQuickUseItem> callback)
	{
		_onUsedCallback = callback;
		if (_finishPending)
		{
			InvokeHandsUseCallbackOnce("late quick-use callback registration");
		}
	}

	public Callback<IQuickUseItem> GetOnUsedCallback()
	{
		return _onUsedCallback;
	}

	private void Awake()
	{
		TscDiagnostics.LogPhone($"TSC Uplink controller awake on '{gameObject.name}'.");
	}

	public override void InitializeController(Player player, WeaponPrefab weaponPrefab)
	{
		TscDiagnostics.LogPhone(
			$"TSC Uplink controller binding prefab '{(weaponPrefab == null ? "<null>" : weaponPrefab.gameObject.name)}'. {DescribeItem(Item)}");

		try
		{
			_ownerPlayer = player;
			if (player?.IsYourPlayer == true)
			{
				unchecked { s_phoneSessionGeneration++; }
			}
			base.InitializeController(player, weaponPrefab);
			EnsurePhonePointerInputNode();
			ApplyPhoneZoom();

			if (weaponPrefab == null)
			{
				FireSupportPlugin.LogSource.LogWarning(
					$"UAV activation device controller loaded without a usable prefab. {DescribeItem(Item)}");
				return;
			}

			PhoneAnimator = weaponPrefab.GetComponentInChildren<Animator>(true);
			if (PhoneAnimator == null)
			{
				FireSupportPlugin.LogSource.LogWarning("UAV activation device prefab has no phone animator.");
			}
			else
			{
				int layer = GetHandsLayer(PhoneAnimator);
				PhoneAnimator.SetBool("Tap", false);
				PhoneAnimator.SetBool("Success", false);
				PhoneAnimator.SetBool("Fail", false);
				PhoneAnimator.Play("Spawn", layer, 0f);
				PhoneAnimator.Update(0f);
				PhoneAnimator.SetBool("Active", true);

				TscDiagnostics.LogPhone(
					$"TSC Uplink animator bound. runtimeItemType={Item?.GetType().FullName ?? "<null>"}, parentTpl={Item?.Template?.ParentId?.ToString() ?? "<null>"}, usablePrefab={(weaponPrefab == null ? "<null>" : weaponPrefab.gameObject.name)}, animatorController={PhoneAnimator.runtimeAnimatorController?.name ?? "<null>"}.");
				if (TscDiagnostics.VerbosePhone)
				{
					StartCoroutine(LogAnimatorStartup(weaponPrefab));
				}
			}

			BindTapAudio(weaponPrefab);

			// The EXO-7 tablet in place of the old phone body (setting "Uplink model"). It must come before
			// StartPhoneScreen, which reads the picture rectangle, and before the upright raise, which hides
			// every renderer that the prefab has at that time.
			UplinkTabletModel.Apply(
				PhoneAnimator != null ? PhoneAnimator.transform : weaponPrefab.transform,
				UplinkTabletModel.WantTabletFor(Item));

			if (LaunchMode == UavPhoneLaunchMode.InternalUavActivation)
			{
				TscDiagnostics.LogPhone("TSC Uplink authorization phone session skipped for internal activation launch mode.");
				return;
			}

			if (IsUprightPhoneMode(LaunchMode))
			{
				if (PhoneAnimator == null)
				{
					FireSupportPlugin.LogSource.LogWarning(
						$"TerraGroup phone {LaunchMode} session deferred: phone animator was null.");
					NotifyAuthorizationFinished(success: false);
				}
				else
				{
					// Landscape boot splash during the raise. The vertical pose
					// must wait for EFT's equip to complete: pinning the
					// animator from frame zero starves EFT's spawn callback and
					// wedges the hand-swap state machine.
					string context = LaunchMode switch
					{
						UavPhoneLaunchMode.UavRadarMonitor => "UavRadarMonitorBoot",
						UavPhoneLaunchMode.DangerCloseIncomingCall => "DangerCloseIncomingCallBoot",
						_ => "DeployMenuBoot"
					};
					StartPhoneScreen(
						weaponPrefab,
						TerraGroupPhoneState.DeployBoot,
						context);
					SuppressUprightPresentationUntilVertical(weaponPrefab);
					StartCoroutine(StartUprightPhoneSessionWhenEquipped(weaponPrefab, LaunchMode));
				}

				return;
			}

			if (PhoneAnimator == null)
			{
				FireSupportPlugin.LogSource.LogWarning("TerraGroup phone authorization deferred: phone animator was null.");
				if (LaunchMode == UavPhoneLaunchMode.ManualAuthorization)
				{
					NotifyAuthorizationFinished(success: false);
				}
			}
			else
			{
				StartPhoneScreen(weaponPrefab, TerraGroupPhoneState.Home, "ManualAuthorizationBoot");
				StartCoroutine(StartAuthorizationSessionWhenIdle(weaponPrefab));
			}
		}
		catch (System.Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"UAV activation device controller failed to initialize. {ex}");
			if (LaunchMode != UavPhoneLaunchMode.InternalUavActivation)
			{
				NotifyAuthorizationFinished(success: false);
			}
		}
	}

	public void PlayTap(float crossFadeSeconds = 0f)
	{
		if (PhoneAnimator == null)
		{
			return;
		}

		try
		{
			ResetPhoneAnimatorSpeed("tap");
			if (crossFadeSeconds > 0f)
			{
				PhoneAnimator.CrossFade("Tap", crossFadeSeconds, GetHandsLayer(PhoneAnimator), 0f);
			}
			else
			{
				PhoneAnimator.Play("Tap", GetHandsLayer(PhoneAnimator), 0f);
			}

			if (_tapAudioSource?.clip != null)
			{
				StartCoroutine(PlayTapAudioAfter(TapAudioDelaySeconds));
			}
		}
		catch (System.Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"UAV activation device tap animation failed. {ex}");
		}
	}

	public void PlayOutroSuccess()
	{
		PlayOutro("Outro Success");
	}

	public void PlayOutroFail()
	{
		PlayOutro("Outro Fail");
	}

	public void CancelAuthorizationSession()
	{
		FireSupportPlugin.LogSource.LogInfo("TSC phone session cancelled.");
		if (LaunchMode == UavPhoneLaunchMode.DeployMenu)
		{
			FinishDeploySession(success: false);
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.UavRadarMonitor)
		{
			FinishRadarMonitorSession("hold released or session cancelled");
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.DangerCloseIncomingCall)
		{
			FinishDangerCloseWarningSession("session cancelled");
			return;
		}

		// Once payment starts it must settle, but closing the phone still cancels
		// the optional deployment. A late successful receipt remains available.
		_purchaseDeploymentTransition.Cancel();
		if (_confirmationSequenceRunning && (_paymentAttempted || _restoreStarted))
		{
			TscDiagnostics.LogPhone("TSC phone deployment cancelled; committed payment/restore will finish.");
			return;
		}

		if (_authorizationSessionActive || LaunchMode == UavPhoneLaunchMode.ManualAuthorization)
		{
			if (_confirmationSequenceRunning)
			{
				CancelConfirmationSequenceBeforeCommit();
				return;
			}

			FinishAuthorizationSession(playOutro: true, success: false);
		}
	}

	private void Update()
	{
		// Remove last render's mesh-only correction before EFT samples the
		// item animation again. The authored rig always remains authoritative.
		_phoneGripBinding?.RestoreAuthoredPose();
		if (_phoneGripBinding != null && !ShouldFollowUprightPhoneGrip())
		{
			StopUprightPhoneGripFollow();
		}
		if (_ownerPlayer?.IsYourPlayer == true && ReferenceEquals(_ownerPlayer.HandsController, this) && !_finishNotified)
		{
			EnsurePhonePointerInputNode();
		}
		else
		{
			DetachPhonePointerInputNode();
		}
		bool pointerActionDispatched = UpdatePhonePointer();
		if (s_phoneZoomOwner == this && !HasPhonePresentationOwnership())
		{
			RestorePhoneZoom();
		}
		MaintainPhoneFraming();
		MaintainUprightFallbackCameraOffset();
		MaintainHiddenUprightEquipSpeed();
		RetryUprightHandRendererSuppression();
		MaintainDeferredUprightPresentationRestore();

		if (!_authorizationSessionActive)
		{
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.UavRadarMonitor &&
		    _uprightEquipCompleted &&
		    !UavReconOverlay.IsReconActive)
		{
			FinishRadarMonitorSession("recon link expired");
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.DangerCloseIncomingCall &&
		    _uprightEquipCompleted &&
		    !UavPhoneHotkeyController.IsDangerCloseAnswerActive)
		{
			FinishDangerCloseWarningSession("warning display elapsed or ended");
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.DangerCloseIncomingCall &&
		    _uprightEquipCompleted &&
		    _ownerPlayer?.IsInventoryOpened == true)
		{
			FinishDangerCloseWarningSession("inventory opened");
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.UavRadarMonitor &&
		    _uprightEquipCompleted &&
		    _ownerPlayer?.IsInventoryOpened == true)
		{
			FinishRadarMonitorSession("inventory opened");
			return;
		}

		// Menus, focus loss and other cursor-owning overlays own their input.
		if (!HasLocalPhoneInputOwnership())
		{
			return;
		}

		if (IsUprightPhoneMode(LaunchMode))
		{
			// EFT rewrites the hands animator speed after equip, so a frozen
			// speed cannot hold the pose (the outro played through and stowed
			// the phone ~1s in). Re-pin the hold frame every frame instead;
			// the animator evaluates after Update, so it renders this pose.
			if (_deployPosePinned && PhoneAnimator != null)
			{
				PhoneAnimator.Play("Outro Success", GetHandsLayer(PhoneAnimator), GetDeployPoseNormalizedTime());
			}

			if (!_authorizationInputLocked && _deployPoseReady && !pointerActionDispatched)
			{
				if (LaunchMode == UavPhoneLaunchMode.UavRadarMonitor)
				{
					HandleRadarMonitorInput();
				}
				else if (LaunchMode == UavPhoneLaunchMode.DangerCloseIncomingCall)
				{
					HandleDangerCloseWarningInput();
				}
				else
				{
					HandleDeployInput();
				}
			}

			return;
		}

		if (pointerActionDispatched)
		{
			return;
		}

		if (_confirmationSequenceRunning)
		{
			if (Input.GetKeyDown(KeyCode.Escape) || (!SuppressLegacyPhoneMouse && Input.GetMouseButtonDown(1)))
			{
				CancelAuthorizationSession();
			}

			return;
		}

		if (_authorizationInputLocked)
		{
			return;
		}

		if (Input.GetKeyDown(KeyCode.Escape))
		{
			FinishAuthorizationSession(playOutro: true, success: false);
			return;
		}

		// RMB steps back one screen instead of cancelling the whole session;
		// Escape remains the full cancel.
		if (!SuppressLegacyPhoneMouse && Input.GetMouseButtonDown(1))
		{
			HandleBack();
			return;
		}

		if (IsRotatePromptState(_phoneState) && IsRotateConfirmPressed())
		{
			BeginConfirmationSequence();
			return;
		}

		if (_phoneState == TerraGroupPhoneState.ConfirmPaymentPortrait)
		{
			HandleConfirmInput();
			return;
		}

		if (HandleServiceSelectionShortcuts())
		{
			return;
		}

		if (!SuppressLegacyPhoneMouse && Input.GetMouseButtonDown(0))
		{
			HandleTap();
		}
	}

	private bool SuppressLegacyPhoneMouse =>
		_phonePointerActive || _phonePointerMouseOwned || _phonePointerMouseFrame == Time.frameCount;

	/// <summary>
	/// Queried by EFT's input node before this component's Update. Read the live
	/// modifier here so the first held frame cannot reach the player's look/fire input.
	/// </summary>
	internal void GetPhonePointerInputCapture(out bool capture, out bool suppressMouse)
	{
		capture = RefreshPhonePointerCapture();
		suppressMouse = HasLocalPhoneInputOwnership() && SuppressLegacyPhoneMouse;
	}

	internal bool OwnsPhoneCancelInput()
	{
		if (!HasLocalPhoneInputOwnership() || !_authorizationSessionActive || _finishNotified || _restoreStarted)
		{
			return false;
		}
		if (IsUprightPhoneMode(LaunchMode))
		{
			return !_authorizationInputLocked && _deployPoseReady && Time.unscaledTime >= _deployInputArmedAt;
		}
		return _confirmationSequenceRunning || !_authorizationInputLocked;
	}

	private void EnsurePhonePointerInputNode()
	{
		if (_phonePointerInputNode?.IsRegistered == true || _ownerPlayer?.IsYourPlayer != true ||
		    LaunchMode == UavPhoneLaunchMode.InternalUavActivation || _finishNotified)
		{
			return;
		}
		DetachPhonePointerInputNode();
		_phonePointerInputNode = gameObject.AddComponent<UavPhonePointerInputNode>();
		if (!_phonePointerInputNode.Attach(_ownerPlayer, this))
		{
			DetachPhonePointerInputNode();
		}
	}

	private void DetachPhonePointerInputNode()
	{
		ReleasePhonePointer();
		if (_phonePointerInputNode != null)
		{
			_phonePointerInputNode.Detach();
			Destroy(_phonePointerInputNode);
			_phonePointerInputNode = null;
		}
	}

	private bool HasLocalPhoneInputOwnership()
	{
		return isActiveAndEnabled && Application.isFocused &&
		       !Cursor.visible && Cursor.lockState == CursorLockMode.Locked &&
		       _ownerPlayer?.IsYourPlayer == true &&
		       _ownerPlayer.ActiveHealthController?.IsAlive == true &&
		       ReferenceEquals(_ownerPlayer.HandsController, this) &&
		       Singleton<GameWorld>.Instantiated &&
		       ReferenceEquals(Singleton<GameWorld>.Instance.MainPlayer, _ownerPlayer) &&
		       !_ownerPlayer.IsInventoryOpened &&
		       EftScreenManager.Instance != null &&
		       EftScreenManager.Instance.CheckCurrentScreen(EEftScreenType.BattleUI);
	}

	private bool RefreshPhonePointerCapture()
	{
		KeyCode modifier = PluginSettings.PhoneMouseModifier?.Value ?? KeyCode.LeftAlt;
		bool held = modifier != KeyCode.None && Input.GetKey(modifier);
		if (Application.isFocused && !held)
		{
			_phonePointerNeedsModifierRelease = false;
		}

		bool eligible = HasLocalPhoneInputOwnership() &&
		                _phonePointerInputNode?.IsRegistered == true &&
		                (PluginSettings.PhoneMouseEnabled?.Value ?? true) &&
		                _authorizationSessionActive && !_authorizationInputLocked &&
		                !_confirmationSequenceRunning && !_restoreStarted && !_finishNotified &&
		                _phoneScreen?.CanUsePointer == true &&
		                (LaunchMode != UavPhoneLaunchMode.DeployMenu ||
		                 (_uprightEquipCompleted && _deployPoseReady && Time.unscaledTime >= _deployInputArmedAt));
		bool capture = eligible && held && !_phonePointerNeedsModifierRelease;
		if (capture)
		{
			_phonePointerActive = true;
			_phonePointerMouseFrame = Time.frameCount;
			_phonePointerMouseOwned |= Input.GetMouseButton(0) || Input.GetMouseButton(1);
			_phoneScreen.SetPointerActive(true);
		}
		else
		{
			ReleasePhonePointer();
			if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1))
			{
				if (_phonePointerMouseOwned)
				{
					_phonePointerMouseFrame = Time.frameCount;
				}
				_phonePointerMouseOwned = false;
			}
		}

		return capture;
	}

	private void ReleasePhonePointer()
	{
		if (_phonePointerActive)
		{
			_phonePointerMouseFrame = Time.frameCount;
			_phonePointerMouseOwned |= Input.GetMouseButton(0) || Input.GetMouseButton(1);
		}
		_phonePointerActive = false;
		_phoneScreen?.SetPointerActive(false);
	}

	private bool UpdatePhonePointer()
	{
		if (!RefreshPhonePointerCapture())
		{
			return false;
		}

		float sensitivity = Mathf.Clamp(PluginSettings.PhoneMouseSensitivity?.Value ?? 20f, 1f, 80f);
		_phoneScreen.MovePointer(Input.GetAxisRaw("Mouse X") * sensitivity, Input.GetAxisRaw("Mouse Y") * sensitivity);
		if (Input.GetMouseButtonDown(1))
		{
			ReleasePhonePointer();
			if (LaunchMode == UavPhoneLaunchMode.DeployMenu)
			{
				FinishDeploySession(success: false);
			}
			else
			{
				HandleBack();
			}
			return true;
		}

		if (Input.GetMouseButtonDown(0))
		{
			_phoneScreen.BeginPointerPress();
		}
		if (Input.GetMouseButtonUp(0) && _phoneScreen.EndPointerPress(out PhonePointerAction action))
		{
			DispatchPhonePointerAction(action);
			return true;
		}
		return false;
	}

	private void DispatchPhonePointerAction(PhonePointerAction action)
	{
		// The renderer validates press/release against its current view. Validate
		// the controller and live services again before any action can spend or deploy.
		if (!RefreshPhonePointerCapture())
		{
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.DeployMenu)
		{
			if (_phoneState != TerraGroupPhoneState.DeploySelect)
			{
				return;
			}
			if (action.Kind == PhonePointerActionKind.Back || action.Kind == PhonePointerActionKind.Close)
			{
				FinishDeploySession(success: false);
				return;
			}
			if (RefreshDeployEntries())
			{
				ShowDeployScreen();
				return;
			}
			if (_deployEntries == null || action.Index < 0 || action.Index >= _deployEntries.Count ||
			    _deployEntries[action.Index] != action.SupportType)
			{
				return;
			}
			if (action.Kind == PhonePointerActionKind.SelectDeployment)
			{
				_deploySelectionIndex = action.Index;
				PlayDeployTapAudio();
				ShowDeployScreen();
			}
			else if (action.Kind == PhonePointerActionKind.DeploySelected && action.Index == _deploySelectionIndex)
			{
				TryDeploySelectedService();
			}
			return;
		}

		switch (action.Kind)
		{
			case PhonePointerActionKind.OpenServices when _phoneState == TerraGroupPhoneState.Home:
				PlayTap(0.05f);
				ShowPhoneState(TerraGroupPhoneState.TacticalServices);
				break;
			case PhonePointerActionKind.OpenCategory when _phoneState == TerraGroupPhoneState.TacticalServices || _phoneState == TerraGroupPhoneState.ServiceCategory:
				if (action.SupportType == ESupportType.Extract || action.SupportType == ESupportType.Strafe || action.SupportType == ESupportType.Uav)
				{
					OpenServiceCategory(action.SupportType);
				}
				break;
			case PhonePointerActionKind.SelectService when _phoneState == TerraGroupPhoneState.ServiceCategory:
				// Locked rows remain inspectable; proceeding and payment still
				// require the current service to be enabled.
				if (FireSupportDeploymentSelection.GetServiceFamily(action.SupportType) != ESupportType.None &&
				    FireSupportDeploymentSelection.GetServiceFamily(action.SupportType) == FireSupportDeploymentSelection.GetServiceFamily(_selectedSupportType))
				{
					PlayTap(0.05f);
					SelectSupportType(action.SupportType);
				}
				break;
			case PhonePointerActionKind.ReviewService when _phoneState == TerraGroupPhoneState.ServiceCategory:
				if (action.SupportType == _selectedSupportType && CanProceedWithSelectedSupport())
				{
					PlayTap(0.05f);
					ShowPhoneState(TerraGroupPhoneState.RotateToConfirm);
				}
				break;
			case PhonePointerActionKind.ConfirmPurchase when IsRotatePromptState(_phoneState):
				if (action.SupportType == _selectedSupportType)
				{
					BeginConfirmationSequence();
				}
				break;
			case PhonePointerActionKind.Back:
				HandleBack();
				break;
			case PhonePointerActionKind.Close:
				FinishAuthorizationSession(playOutro: true, success: false);
				break;
		}
	}

	private void OnApplicationFocus(bool hasFocus)
	{
		if (!hasFocus)
		{
			_phonePointerNeedsModifierRelease = true;
			ReleasePhonePointer();
		}
	}

	private void PlayOutro(string stateName)
	{
		if (PhoneAnimator == null)
		{
			return;
		}

		try
		{
			ResetPhoneAnimatorSpeed($"play outro {stateName}");
			PhoneAnimator.SetBool("Active", false);
			PhoneAnimator.Play(stateName, GetHandsLayer(PhoneAnimator), 0f);
		}
		catch (System.Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"UAV activation device outro animation failed. {ex}");
		}
	}

	private void BindTapAudio(WeaponPrefab weaponPrefab)
	{
		try
		{
			AudioSource prefabSource = weaponPrefab.GetComponentInChildren<AudioSource>(true);
			if (prefabSource?.clip != null)
			{
				prefabSource.playOnAwake = false;
				_tapAudioSource = prefabSource;
				return;
			}

			foreach (AudioClip clip in Resources.FindObjectsOfTypeAll<AudioClip>())
			{
				if (clip == null ||
				    !string.Equals(clip.name, TapAudioClipName, System.StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				_tapAudioSource = gameObject.AddComponent<AudioSource>();
				_tapAudioSource.clip = clip;
				_tapAudioSource.playOnAwake = false;
				_tapAudioSource.spatialBlend = 0f;
				_tapAudioSource.volume = 0.8f;
				return;
			}
		}
		catch (System.Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"UAV activation device tap audio setup failed. {ex}");
		}
	}

	private IEnumerator StartAuthorizationSessionWhenIdle(WeaponPrefab weaponPrefab)
	{
		float stop = Time.unscaledTime + AuthorizationIdleWaitSeconds;
		while (PhoneAnimator != null && Time.unscaledTime < stop)
		{
			if (IsIdleLoop(PhoneAnimator))
			{
				TscDiagnostics.LogPhone("TSC phone animator reached Idle_Loop.");
				if (LaunchMode == UavPhoneLaunchMode.ManualAuthorization)
				{
					TscDiagnostics.LogPhone("TSC manual uplink: Idle_Loop reached");
				}

				if (StartAuthorizationSession(weaponPrefab))
				{
					PlayTap(0.05f);
					ShowPhoneState(TerraGroupPhoneState.TacticalServices);
				}
				else if (LaunchMode == UavPhoneLaunchMode.ManualAuthorization)
				{
					NotifyAuthorizationFinished(success: false);
				}

				yield break;
			}

			yield return null;
		}

		FireSupportPlugin.LogSource.LogWarning(
			$"TerraGroup phone authorization not started: animator did not reach Hands.Idle_Loop within {AuthorizationIdleWaitSeconds:0.0}s. {DescribeAnimatorState(PhoneAnimator, FindScreenRenderer(weaponPrefab?.transform))}");
		if (LaunchMode == UavPhoneLaunchMode.ManualAuthorization)
		{
			NotifyAuthorizationFinished(success: false);
		}
	}

	private bool StartAuthorizationSession(WeaponPrefab weaponPrefab)
	{
		if (!StartPhoneScreen(weaponPrefab, TerraGroupPhoneState.Home, "ManualAuthorization"))
		{
			return false;
		}

		_authorizationSessionActive = true;
		_authorizationInputLocked = false;
		_confirmationSequenceRunning = false;
		_paymentAttempted = false;
		_authorizationGranted = false;
		_restoreStarted = false;
		_phoneVisualTerminalPhaseSent = false;
		_confirmationSequenceCoroutine = null;
		FireSupportPlugin.LogSource.LogInfo("TSC phone session started.");
		if (LaunchMode == UavPhoneLaunchMode.ManualAuthorization)
		{
			TscDiagnostics.LogPhone("TSC manual uplink authorization session started");
		}

		PublishPhoneVisualPhase(UavPhoneVisualPhase.StartPurchasePhone, duration: 9.0f);
		return true;
	}

	private bool StartPhoneScreen(WeaponPrefab weaponPrefab, TerraGroupPhoneState initialState, string context)
	{
		if (weaponPrefab == null)
		{
			return false;
		}

		if (_phoneScreen != null)
		{
			ShowPhoneState(initialState);
			return true;
		}

		try
		{
			Renderer screenRenderer = UavPhoneScreenRenderer.FindBestScreenRenderer(
				weaponPrefab.transform,
				context,
				logCandidates: true);
			if (screenRenderer == null)
			{
				FireSupportPlugin.LogSource.LogWarning("TerraGroup phone authorization UI skipped: screen mesh was not found.");
				return false;
			}

			_phoneScreen = gameObject.AddComponent<UavPhoneScreenRenderer>();
			_phoneScreen.Initialize(
				screenRenderer,
				UavPhoneScreenRenderer.CaptureScreenUVRect(screenRenderer),
				canvasRotation: 90f,
				BuildPhoneContext(),
				weaponPrefab.transform);
			ShowPhoneState(initialState);

			return true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone authorization UI failed to start. {ex}");
			return false;
		}
	}

	private IEnumerator StartUprightPhoneSessionWhenEquipped(
		WeaponPrefab weaponPrefab,
		UavPhoneLaunchMode launchMode)
	{
		bool radarMonitor = launchMode == UavPhoneLaunchMode.UavRadarMonitor;
		bool dangerCloseWarning =
			launchMode == UavPhoneLaunchMode.DangerCloseIncomingCall;
		string context = launchMode switch
		{
			UavPhoneLaunchMode.UavRadarMonitor => "UavRadarMonitor",
			UavPhoneLaunchMode.DangerCloseIncomingCall => "DangerCloseIncomingCall",
			_ => "DeployMenu"
		};
		if (_phoneScreen == null && !StartPhoneScreen(weaponPrefab, TerraGroupPhoneState.DeployBoot, context))
		{
			NotifyAuthorizationFinished(success: false);
			yield break;
		}

		// A very short hold can finish from the spawn callback before this
		// coroutine receives its first frame. Do not reactivate the session after
		// the finish callback has already started restoring the previous weapon.
		if (_finishNotified)
		{
			yield break;
		}

		_authorizationSessionActive = true;
		_authorizationInputLocked = true;
		_confirmationSequenceRunning = false;
		_paymentAttempted = false;
		_authorizationGranted = false;
		_restoreStarted = false;
		_phoneVisualTerminalPhaseSent = false;
		_confirmationSequenceCoroutine = null;
		_deployEntries = radarMonitor || dangerCloseWarning
			? null
			: FireSupportDeployMenu.GetOwnedEntries();
		_deploySelectionIndex = 0;
		_deployPoseReady = false;
		_deployPosePinned = false;
		PendingDeployment = ESupportType.None;
		FireSupportPlugin.LogSource.LogInfo($"TSC {context} upright phone session started.");
		if (!radarMonitor && !dangerCloseWarning)
		{
			PublishPhoneVisualPhase(UavPhoneVisualPhase.StartPurchasePhone, duration: 9.0f);
		}

		// Keep EFT's Spawn/Equip animation running untouched, but invisible. The
		// vertical pose is only sampled after SpawnController's callback confirms
		// the hand transaction is complete; seeking earlier wedges EFT's restore.
		float stop = Time.unscaledTime + AuthorizationIdleWaitSeconds;
		while (!_uprightEquipCompleted &&
		       PhoneAnimator != null &&
		       Time.unscaledTime < stop &&
		       !_finishNotified)
		{
			yield return null;
		}

		if (_finishNotified)
		{
			yield break;
		}

		if (PhoneAnimator == null || !_uprightEquipCompleted)
		{
			FireSupportPlugin.LogSource.LogWarning(
				$"TerraGroup {context} phone not started: SpawnController did not complete within {AuthorizationIdleWaitSeconds:0.0}s. {DescribeAnimatorState(PhoneAnimator, FindScreenRenderer(weaponPrefab?.transform))}");
			if (radarMonitor)
			{
				FinishRadarMonitorSession("phone equip timed out");
			}
			else if (dangerCloseWarning)
			{
				FinishDangerCloseWarningSession("phone equip timed out");
			}
			else
			{
				FinishDeploySession(success: false);
			}
			yield break;
		}

		// Let the callback stack unwind before changing animator state.
		yield return null;
		if (_finishNotified)
		{
			yield break;
		}

		if (radarMonitor && !UavReconOverlay.IsReconActive)
		{
			FinishRadarMonitorSession("recon link ended while phone was raising");
			yield break;
		}

		if (dangerCloseWarning &&
		    !UavPhoneHotkeyController.IsDangerCloseAnswerActive)
		{
			FinishDangerCloseWarningSession("warning ended while phone was raising");
			yield break;
		}

		RetryUprightHandRendererSuppression();
		if (_uprightHandRenderers.Count == 0)
		{
			FireSupportPlugin.LogSource.LogWarning(
				"TSC upright phone reveal cancelled because first-person hand renderers were unavailable.");
			FailUprightPhoneReveal("first-person hand renderers were unavailable");
			yield break;
		}

		RestoreHiddenUprightEquipSpeed();
		HideRightArmForDeployHold();

		// Sample the existing outro directly at its portrait hold frame. The
		// underlying landscape equip remains alive for EFT's hand transaction,
		// but the complete local first-person presentation stays concealed until
		// this pose is latched at the render boundary.
		int layer = GetHandsLayer(PhoneAnimator);
		float holdTime = GetDeployPoseNormalizedTime();
		PhoneAnimator.SetBool("Active", false);
		PhoneAnimator.Play("Outro Success", layer, holdTime);
		PhoneAnimator.Update(0f);
		_authorizationOutroPreplayed = true;
		_deployPosePinned = true;

		if (radarMonitor)
		{
			ShowPhoneState(TerraGroupPhoneState.UavRadarLive);
		}
		else if (dangerCloseWarning)
		{
			ShowPhoneState(TerraGroupPhoneState.DangerCloseWarning);
			if (!UavPhoneHotkeyController.NotifyDangerClosePhonePresented())
			{
				FinishDangerCloseWarningSession("warning ended before portrait reveal");
				yield break;
			}
		}
		else
		{
			ShowDeployScreen();
		}

		ScheduleUprightPresentationReveal();
		// Arm the commit/cancel inputs slightly later so stray input right
		// after the deploy key cannot instantly spend an authorization.
		yield return null;
		if (_finishNotified)
		{
			yield break;
		}

		_deployInputArmedAt = Time.unscaledTime + 0.4f;
		_authorizationInputLocked = false;
		_deployPoseReady = true;
	}

	private void HandleRadarMonitorInput()
	{
		if (!_uprightEquipCompleted || Time.unscaledTime < _deployInputArmedAt)
		{
			return;
		}

		bool escape = Input.GetKeyDown(KeyCode.Escape);
		bool backspace = Input.GetKeyDown(KeyCode.Backspace);
		bool rightMouse = Input.GetMouseButtonDown(1);
		if (!escape && !backspace && !rightMouse)
		{
			return;
		}

		FireSupportPlugin.LogSource.LogInfo(
			$"TSC UAV radar monitor cancelled by input. escape={escape}, backspace={backspace}, rmb={rightMouse}.");
		FinishRadarMonitorSession("cancel input");
	}

	private void HandleDangerCloseWarningInput()
	{
		if (!_uprightEquipCompleted || Time.unscaledTime < _deployInputArmedAt)
		{
			return;
		}

		bool escape = Input.GetKeyDown(KeyCode.Escape);
		bool backspace = Input.GetKeyDown(KeyCode.Backspace);
		bool rightMouse = Input.GetMouseButtonDown(1);
		if (!escape && !backspace && !rightMouse)
		{
			return;
		}

		FireSupportPlugin.LogSource.LogInfo(
			$"TSC Danger Close warning dismissed by input. escape={escape}, backspace={backspace}, rmb={rightMouse}.");
		FinishDangerCloseWarningSession("dismiss input");
	}

	private void ShowDeployScreen()
	{
		RefreshDeployEntries();
		if (_deployEntries != null && _deployEntries.Count > 0)
		{
			int index = Mathf.Clamp(_deploySelectionIndex, 0, _deployEntries.Count - 1);
			_selectedSupportType = _deployEntries[index];
		}

		_phoneScreen?.SetDeploySelection(_deploySelectionIndex);
		ShowPhoneState(TerraGroupPhoneState.DeploySelect);
	}

	private void HandleDeployInput()
	{
		if (RefreshDeployEntries())
		{
			// SettingsChanged rebuilds the renderer when hydration completes,
			// while this refresh keeps the controller's selectable list atomic
			// with that display without rebuilding the phone every frame.
			ShowDeployScreen();
		}

		// Cancel is gated behind the same arming delay as deploy: stale input
		// state from the equip frame phantom-fired these on open, stowing the
		// phone instantly.
		if (Time.unscaledTime >= _deployInputArmedAt)
		{
			bool escape = Input.GetKeyDown(KeyCode.Escape);
			bool backspace = Input.GetKeyDown(KeyCode.Backspace);
			bool rightMouse = !SuppressLegacyPhoneMouse && Input.GetMouseButtonDown(1);
			if (escape || backspace || rightMouse)
			{
				FireSupportPlugin.LogSource.LogInfo(
					$"TSC deploy phone cancelled by input. escape={escape}, backspace={backspace}, rmb={rightMouse}, sinceArmed={Time.unscaledTime - _deployInputArmedAt:F2}s.");
				FinishDeploySession(success: false);
				return;
			}
		}

		if (_deployEntries == null || _deployEntries.Count == 0)
		{
			return;
		}

		for (var i = 0; i < _deployEntries.Count && i < 6; i++)
		{
			if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i)) ||
			    Input.GetKeyDown((KeyCode)((int)KeyCode.Keypad1 + i)))
			{
				Input.ResetInputAxes();
				if (_deploySelectionIndex != i)
				{
					_deploySelectionIndex = i;
					PlayDeployTapAudio();
					ShowDeployScreen();
				}

				return;
			}
		}

		// LMB taps the screen to deploy, matching the ready-to-tap hand pose;
		// Enter is kept as a keyboard alternative.
		if (Time.unscaledTime >= _deployInputArmedAt &&
		    ((!SuppressLegacyPhoneMouse && Input.GetMouseButtonDown(0)) ||
		     Input.GetKeyDown(KeyCode.Return) ||
		     Input.GetKeyDown(KeyCode.KeypadEnter)))
		{
			TryDeploySelectedService();
		}
	}

	private void TryDeploySelectedService()
	{
		if (LaunchMode != UavPhoneLaunchMode.DeployMenu ||
		    _phoneState != TerraGroupPhoneState.DeploySelect ||
		    !_authorizationSessionActive || _authorizationInputLocked || !_deployPoseReady ||
		    Time.unscaledTime < _deployInputArmedAt || _deployEntries == null || _deployEntries.Count == 0)
		{
			return;
		}

		int index = Mathf.Clamp(_deploySelectionIndex, 0, _deployEntries.Count - 1);
		ESupportType selected = _deployEntries[index];
		if (!FireSupportAuthorizations.HasDeployable(selected))
		{
			FireSupportPlugin.LogSource.LogInfo($"TSC deploy phone entry no longer deployable: {selected}.");
			if (!FireSupportServiceAvailability.IsServiceEnabled(selected))
			{
				FireSupportPayment.NotifyServiceUnavailable(selected);
				ShowDeployScreen();
				return;
			}
			_deployEntries = FireSupportDeployMenu.GetOwnedEntries();
			_deploySelectionIndex = 0;
			ShowDeployScreen();
			return;
		}
		if (FireSupportController.Instance?.IsInitialized != true)
		{
			FireSupportPlugin.LogSource.LogWarning(
				$"TSC deploy phone kept open: fire-support controller is not ready for {selected}.");
			ShowDeployScreen();
			return;
		}

		PendingDeployment = selected;
		PlayDeployTapAudio();
		FireSupportPlugin.LogSource.LogInfo($"TSC deploy phone committed deployment: {selected}.");
		FinishDeploySession(success: true);
	}

	private bool RefreshDeployEntries()
	{
		System.Collections.Generic.List<ESupportType> currentEntries = FireSupportDeployMenu.GetOwnedEntries();
		if (HaveSameDeployEntries(_deployEntries, currentEntries))
		{
			return false;
		}

		ESupportType previousSelection = ESupportType.None;
		if (_deployEntries != null && _deployEntries.Count > 0)
		{
			int previousIndex = Mathf.Clamp(_deploySelectionIndex, 0, _deployEntries.Count - 1);
			previousSelection = _deployEntries[previousIndex];
		}

		_deployEntries = currentEntries;
		if (_deployEntries.Count == 0)
		{
			_deploySelectionIndex = 0;
			_selectedSupportType = ESupportType.None;
		}
		else
		{
			int preservedIndex = previousSelection == ESupportType.None
				? -1
				: _deployEntries.IndexOf(previousSelection);
			_deploySelectionIndex = preservedIndex >= 0
				? preservedIndex
				: Mathf.Clamp(_deploySelectionIndex, 0, _deployEntries.Count - 1);
			_selectedSupportType = _deployEntries[_deploySelectionIndex];
		}

		TscDiagnostics.LogPhone(
			$"TSC deploy phone entries refreshed count={_deployEntries.Count} selection={_selectedSupportType}.");
		return true;
	}

	private static bool HaveSameDeployEntries(
		System.Collections.Generic.List<ESupportType> left,
		System.Collections.Generic.List<ESupportType> right)
	{
		if (ReferenceEquals(left, right))
		{
			return true;
		}

		if (left == null || right == null || left.Count != right.Count)
		{
			return false;
		}

		for (var i = 0; i < left.Count; i++)
		{
			if (left[i] != right[i])
			{
				return false;
			}
		}

		return true;
	}

	private void HideRightArmForDeployHold()
	{
		if (!(PluginSettings.PhoneDeployHideRightHand?.Value ?? true) ||
		    _tuckedRightArms.Count > 0 ||
		    PhoneAnimator == null)
		{
			return;
		}

		// Rotation-only, and at the ELBOW (RForearm1), not the shoulder:
		// scale-collapse culled the whole hands mesh via broken skinning
		// bounds, and in the rendered FPS hands rig ("Top_Operator_..._hands")
		// RUpperarm is the skeleton root, so rotating it swung the entire
		// assembly — phone included — out of view. RForearm1's subtree is only
		// the right forearm/palm chain, so bending it down moves just the free
		// hand out of frame.
		var searchRoots = new System.Collections.Generic.List<Transform>();
		Transform prefabRoot = PhoneAnimator.transform.root;
		searchRoots.Add(prefabRoot);
		if (_ownerPlayer != null)
		{
			Transform playerRoot = ((Component)_ownerPlayer).transform.root;
			if (playerRoot != null && playerRoot != prefabRoot)
			{
				searchRoots.Add(playerRoot);
			}
		}

		var visited = new System.Collections.Generic.HashSet<Transform>();
		foreach (Transform searchRoot in searchRoots)
		{
			foreach (Transform transform in searchRoot.GetComponentsInChildren<Transform>(true))
			{
				if (!visited.Add(transform))
				{
					continue;
				}

				string name = transform.name.ToLowerInvariant().Replace("_", " ").Replace("-", " ");
				bool isRightForearmRoot = name.EndsWith("rforearm1") ||
				                          name.EndsWith("r forearm1") ||
				                          (name.Contains("right") && name.EndsWith("forearm1"));
				if (!isRightForearmRoot)
				{
					continue;
				}

				Transform direction = null;
				foreach (Transform child in transform.GetComponentsInChildren<Transform>(true))
				{
					if (child == transform)
					{
						continue;
					}

					string childName = child.name.ToLowerInvariant();
					if (childName.Contains("forearm") || childName.Contains("palm"))
					{
						direction = child;
						break;
					}
				}

				if (direction != null)
				{
					_tuckedRightArms.Add((transform, direction));
					TscDiagnostics.LogPhone($"TSC deploy right-arm tuck '{GetBonePath(transform)}'.");
				}
			}
		}

		FireSupportPlugin.LogSource.LogInfo($"TSC deploy right-arm hide: tucked={_tuckedRightArms.Count}.");
		if (_tuckedRightArms.Count > 0)
		{
			// Stays active through the stow as well so the swipe motion never
			// shows the free hand; restored on controller teardown.
			_rightArmHideActive = true;
			HookBeforeRender();
		}
	}

	// Application.onBeforeRender runs after every LateUpdate — including
	// EFT's procedural animation and IK passes — so poses written here are
	// what actually reaches the screen.
	private void HookBeforeRender()
	{
		if (_beforeRenderHooked)
		{
			return;
		}

		Application.onBeforeRender += ApplyDeployHoldArmPose;
		_beforeRenderHooked = true;
	}

	private void UnhookBeforeRender()
	{
		if (!_beforeRenderHooked)
		{
			return;
		}

		Application.onBeforeRender -= ApplyDeployHoldArmPose;
		_beforeRenderHooked = false;
	}

	private void ApplyDeployHoldArmPose()
	{
		if (!_rightArmHideActive)
		{
			return;
		}

		foreach ((Transform upperArm, Transform forearm) in _tuckedRightArms)
		{
			if (upperArm == null || forearm == null)
			{
				continue;
			}

			Vector3 armDirection = forearm.position - upperArm.position;
			if (armDirection.sqrMagnitude < 1e-8f)
			{
				continue;
			}

			// Bend the elbow so the forearm points straight down, dropping the
			// free hand below the camera's view.
			upperArm.rotation = Quaternion.FromToRotation(armDirection, Vector3.down) * upperArm.rotation;
		}
	}

	private void RestoreRightArmAfterDeployHold()
	{
		_rightArmHideActive = false;
		UnhookBeforeRender();
		// Tucked rotations need no restore: the animator rewrites bone
		// rotations every frame once the before-render hook stops re-applying
		// the tuck.
		_tuckedRightArms.Clear();
	}

	private bool ShouldFollowUprightPhoneGrip()
	{
		return IsUprightPhoneMode(LaunchMode) &&
		       _ownerPlayer?.IsYourPlayer == true &&
		       ReferenceEquals(_ownerPlayer.HandsController, this) &&
		       _deployPosePinned && !_finishNotified && !_restoreStarted;
	}

	internal static bool ShouldDampenUprightPhoneMotion(EFT.Animations.ProceduralWeaponAnimation animation)
	{
		UavDeviceController owner = s_uprightPhoneGripOwner;
		return owner != null && owner._phoneGripBinding != null &&
		       owner.ShouldFollowUprightPhoneGrip() &&
		       owner._ownerPlayer.PointOfView == EPointOfView.FirstPerson &&
		       ReferenceEquals(owner._ownerPlayer.ProceduralWeaponAnimation, animation);
	}

	private void StartUprightPhoneGripFollow()
	{
		if (_phoneGripBinding != null || !ShouldFollowUprightPhoneGrip())
		{
			return;
		}

		try
		{
			_phoneGripBinding = UavPhoneGripBinding.TryCreate(_ownerPlayer, PhoneAnimator);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC upright phone grip binding skipped. mode={LaunchMode}. {ex}");
			return;
		}
		if (_phoneGripBinding == null)
		{
			FireSupportPlugin.LogSource.LogWarning(
				$"TSC upright phone grip could not bind the local hand; keeping the authored phone presentation. mode={LaunchMode}.");
			return;
		}

		// EFT finishes its sprint/body IK in LateUpdate. Follow the visible
		// gripping hand only after that pass, without moving the animation rig.
		s_uprightPhoneGripOwner = this;
		Application.onBeforeRender += ApplyUprightPhoneGrip;
		FireSupportPlugin.LogSource.LogInfo($"TSC upright phone grip follow enabled. mode={LaunchMode}.");
	}

	private void ApplyUprightPhoneGrip()
	{
		if (!ShouldFollowUprightPhoneGrip())
		{
			StopUprightPhoneGripFollow();
			return;
		}

		try
		{
			if (_ownerPlayer.PointOfView != EPointOfView.FirstPerson)
			{
				_phoneGripBinding?.RestoreAuthoredPose();
				return;
			}
			_phoneGripBinding?.Apply();
		}
		catch (Exception ex)
		{
			StopUprightPhoneGripFollow();
			FireSupportPlugin.LogSource.LogWarning($"TSC upright phone grip follow stopped. mode={LaunchMode}. {ex}");
		}
	}

	private void StopUprightPhoneGripFollow()
	{
		if (ReferenceEquals(s_uprightPhoneGripOwner, this))
		{
			s_uprightPhoneGripOwner = null;
		}
		Application.onBeforeRender -= ApplyUprightPhoneGrip;
		_phoneGripBinding?.Dispose();
		_phoneGripBinding = null;
	}

	private void SuppressUprightPresentationUntilVertical(WeaponPrefab weaponPrefab)
	{
		if (weaponPrefab == null ||
		    _uprightPhoneRenderers.Count > 0 ||
		    _uprightHandRenderers.Count > 0)
		{
			return;
		}

		var captured = new System.Collections.Generic.HashSet<Renderer>();
		int phoneRendererCount = 0;
		int handsRendererCount = 0;
		foreach (Renderer renderer in weaponPrefab.GetComponentsInChildren<Renderer>(true))
		{
			if (!CaptureUprightPresentationRenderer(
				    renderer,
				    captured,
				    _uprightPhoneRenderers))
			{
				continue;
			}

			phoneRendererCount++;
		}

		// The usable-item prefab and EFT's local first-person hands are separate
		// renderer trees. Hiding only the prefab left the hands visibly miming
		// the concealed landscape phone. PlayerBody's Hands skin is the exact
		// first-person-only renderer set that EFT itself toggles with point of
		// view, so this never reaches the third-person/Fika-visible body.
		handsRendererCount = CaptureLocalFirstPersonHandRenderers(
			captured,
			logIfMissing: true);
		if (handsRendererCount == 0)
		{
			BeginUprightFallbackCameraConcealment(logIfUnavailable: true);
		}

		if (PhoneAnimator != null && !_uprightAnimatorCullingCaptured)
		{
			_uprightAnimatorCullingMode = PhoneAnimator.cullingMode;
			_uprightAnimatorCullingCaptured = true;
			PhoneAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
		}

		if (PhoneAnimator != null && !_uprightAnimatorSpeedCaptured)
		{
			_uprightAnimatorSpeed = PhoneAnimator.speed;
			_uprightHiddenEquipSpeed =
				Mathf.Max(_uprightAnimatorSpeed, UprightHiddenEquipSpeedMultiplier);
			_uprightAnimatorSpeedCaptured = true;
			PhoneAnimator.speed = _uprightHiddenEquipSpeed;
		}

		TscDiagnostics.LogPhone(
			$"TSC upright phone presentation concealed during EFT equip. phoneRenderers={phoneRendererCount}, handsRenderers={handsRendererCount}, total={_uprightPhoneRenderers.Count + _uprightHandRenderers.Count}.");
	}

	private void MaintainHiddenUprightEquipSpeed()
	{
		if (!_uprightAnimatorSpeedCaptured ||
		    _uprightEquipCompleted ||
		    PhoneAnimator == null)
		{
			return;
		}

		// EFT can rewrite animator speed during the hand swap. Accelerate only
		// the still-concealed native Spawn/Equip state; never seek or replace
		// that state before SpawnController completes.
		PhoneAnimator.speed = _uprightHiddenEquipSpeed;
	}

	private void RestoreHiddenUprightEquipSpeed()
	{
		if (!_uprightAnimatorSpeedCaptured)
		{
			return;
		}

		if (PhoneAnimator != null)
		{
			PhoneAnimator.speed = _uprightAnimatorSpeed;
		}

		_uprightAnimatorSpeedCaptured = false;
		_uprightAnimatorSpeed = 0f;
		_uprightHiddenEquipSpeed = 0f;
	}

	private bool CaptureUprightPresentationRenderer(
		Renderer renderer,
		System.Collections.Generic.HashSet<Renderer> captured,
		System.Collections.Generic.List<(Renderer renderer, bool forceRenderingOff)> target)
	{
		if (renderer == null || !captured.Add(renderer))
		{
			return false;
		}

		target.Add((renderer, renderer.forceRenderingOff));
		renderer.forceRenderingOff = true;
		return true;
	}

	private int CaptureLocalFirstPersonHandRenderers(
		System.Collections.Generic.HashSet<Renderer> captured,
		bool logIfMissing)
	{
		if (_ownerPlayer?.IsYourPlayer != true ||
		    _ownerPlayer.PlayerBody == null)
		{
			return 0;
		}

		int capturedCount = 0;
		EFT.PlayerBody playerBody = _ownerPlayer.PlayerBody;
		if (playerBody.BodySkins != null &&
		    playerBody.BodySkins.TryGetValue(
			    EBodyModelPart.Hands,
			    out EFT.Visual.LoddedSkin handsSkin) &&
		    handsSkin != null)
		{
			foreach (Renderer renderer in handsSkin.GetRenderers())
			{
				if (CaptureUprightPresentationRenderer(
					    renderer,
					    captured,
					    _uprightHandRenderers))
				{
					capturedCount++;
				}
			}

			if (capturedCount > 0)
			{
				return capturedCount;
			}
		}

		if (logIfMissing)
		{
			FireSupportPlugin.LogSource.LogWarning(
				"TSC upright phone could not capture PlayerBody's first-person Hands skin yet; it will retry until reveal.");
		}

		return capturedCount;
	}

	private void RetryUprightHandRendererSuppression()
	{
		if (_uprightPhoneRenderers.Count == 0 ||
		    _finishNotified)
		{
			return;
		}

		var captured = new System.Collections.Generic.HashSet<Renderer>();
		foreach ((Renderer renderer, _) in _uprightPhoneRenderers)
		{
			if (renderer != null)
			{
				captured.Add(renderer);
			}
		}
		foreach ((Renderer renderer, _) in _uprightHandRenderers)
		{
			if (renderer != null)
			{
				captured.Add(renderer);
			}
		}

		int handsRendererCount = CaptureLocalFirstPersonHandRenderers(
			captured,
			logIfMissing: false);
		if (handsRendererCount > 0)
		{
			TscDiagnostics.LogPhone(
				$"TSC upright phone captured delayed first-person hand renderers. handsRenderers={handsRendererCount}.");
		}
		else if (_uprightHandRenderers.Count == 0 &&
		         !_uprightFallbackCameraOffsetActive)
		{
			BeginUprightFallbackCameraConcealment(logIfUnavailable: false);
		}
	}

	private void BeginUprightFallbackCameraConcealment(bool logIfUnavailable)
	{
		if (_uprightFallbackCameraOffsetActive)
		{
			return;
		}

		var handsContainer = _ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer;
		if (handsContainer == null)
		{
			if (logIfUnavailable)
			{
				FireSupportPlugin.LogSource.LogWarning(
					"TSC upright phone could not apply fallback hands concealment because HandsContainer was unavailable.");
			}
			return;
		}

		_uprightFallbackCameraOffset = handsContainer.CameraOffset;
		_uprightFallbackCameraOffsetActive = true;
		MaintainUprightFallbackCameraOffset();
		TscDiagnostics.LogPhone(
			"TSC upright phone moved the first-person rig below view while waiting for its Hands skin.");
	}

	private void MaintainUprightFallbackCameraOffset()
	{
		if (!_uprightFallbackCameraOffsetActive)
		{
			return;
		}

		var handsContainer = _ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer;
		if (handsContainer != null)
		{
			Vector3 hiddenOffset = _uprightFallbackCameraOffset;
			hiddenOffset.y += UprightHiddenHandsCameraOffset;
			handsContainer.CameraOffset = hiddenOffset;
		}
	}

	private void RestoreUprightFallbackCameraOffset()
	{
		if (!_uprightFallbackCameraOffsetActive)
		{
			return;
		}

		var handsContainer = _ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer;
		if (handsContainer != null)
		{
			handsContainer.CameraOffset = _uprightFallbackCameraOffset;
		}

		_uprightFallbackCameraOffsetActive = false;
		_uprightFallbackCameraOffset = Vector3.zero;
	}

	private void ScheduleUprightPresentationReveal()
	{
		if (_uprightPresentationRevealScheduled)
		{
			return;
		}

		_uprightPresentationRevealScheduled = true;
		Application.onBeforeRender += RevealUprightPresentationBeforeRender;
	}

	private void RevealUprightPresentationBeforeRender()
	{
		if (!_uprightPresentationRevealScheduled)
		{
			return;
		}

		_uprightPresentationRevealScheduled = false;
		Application.onBeforeRender -= RevealUprightPresentationBeforeRender;

		bool ownsHands = _ownerPlayer != null &&
		                 ReferenceEquals(_ownerPlayer.HandsController, this);
		if (_finishNotified && ownsHands)
		{
			// Let a hidden outro keep evaluating so the external restore does
			// not have to wait for its timeout. Only remove the temporary equip
			// acceleration here; culling is restored with the renderers.
			RestoreHiddenUprightEquipSpeed();
			DeferUprightPresentationRestore();
			TscDiagnostics.LogPhone(
				"TSC upright phone reveal cancelled; presentation remains concealed until hands restore.");
			return;
		}

		if (!ownsHands)
		{
			TscDiagnostics.LogPhone(
				"TSC upright phone reveal skipped because hands ownership changed.");
			RestoreUprightHandRenderersAfterOwnershipChange(
				"reveal skipped after hands ownership changed");
			return;
		}

		RetryUprightHandRendererSuppression();
		if (!_uprightEquipCompleted ||
		    !_deployPosePinned ||
		    PhoneAnimator == null ||
		    _uprightHandRenderers.Count == 0)
		{
			FireSupportPlugin.LogSource.LogWarning(
				"TSC upright phone reveal aborted because its portrait pose was not ready.");
			FailUprightPhoneReveal("portrait pose was not ready");
			return;
		}

		// Animator/procedural passes can run after the coroutine. Re-latch the
		// portrait frame here, immediately before rendering, so no landscape
		// frame can leak through when the saved renderer states are restored.
		try
		{
			int layer = GetHandsLayer(PhoneAnimator);
			PhoneAnimator.SetBool("Active", false);
			PhoneAnimator.Play(
				"Outro Success",
				layer,
				GetDeployPoseNormalizedTime());
			PhoneAnimator.Update(0f);
			ApplyDeployHoldArmPose();
			_uprightRevealStartedAt = Time.unscaledTime;
			RestoreUprightFallbackCameraOffset();
			MaintainPhoneFraming();
			RestoreUprightPresentationRenderers(
				"portrait pose render boundary completed");
			StartUprightPhoneGripFollow();
		}
		catch (Exception ex)
		{
			_uprightRevealStartedAt = -1f;
			FireSupportPlugin.LogSource.LogWarning(
				$"TSC upright phone render-boundary pose latch failed. {ex}");
			FailUprightPhoneReveal("render-boundary portrait pose latch failed");
		}
	}

	private void FailUprightPhoneReveal(string reason)
	{
		if (_finishNotified)
		{
			return;
		}

		if (LaunchMode == UavPhoneLaunchMode.UavRadarMonitor)
		{
			FinishRadarMonitorSession(reason);
		}
		else if (LaunchMode == UavPhoneLaunchMode.DangerCloseIncomingCall)
		{
			FinishDangerCloseWarningSession(reason);
		}
		else
		{
			FinishDeploySession(success: false);
		}
	}

	private void CancelScheduledUprightPresentationReveal()
	{
		if (_uprightPresentationRevealScheduled)
		{
			_uprightPresentationRevealScheduled = false;
			Application.onBeforeRender -= RevealUprightPresentationBeforeRender;
		}
	}

	private void RestoreUprightAnimatorOverrides()
	{
		if (_uprightAnimatorCullingCaptured)
		{
			if (PhoneAnimator != null)
			{
				PhoneAnimator.cullingMode = _uprightAnimatorCullingMode;
			}

			_uprightAnimatorCullingCaptured = false;
		}

		RestoreHiddenUprightEquipSpeed();
	}

	private void MaintainDeferredUprightPresentationRestore()
	{
		MaintainDeferredUprightPhoneRestore();

		if (!_uprightRendererRestoreDeferred)
		{
			return;
		}

		if (_ownerPlayer == null ||
		    !ReferenceEquals(_ownerPlayer.HandsController, this))
		{
			RestoreUprightHandRenderersAfterOwnershipChange(
				"deferred cleanup after hands ownership changed");
			return;
		}

		if (_uprightDeferredRestoreDeadline >= 0f &&
		    Time.unscaledTime >= _uprightDeferredRestoreDeadline)
		{
			FireSupportPlugin.LogSource.LogWarning(
				"TSC upright phone hands ownership did not change before the concealment safety timeout; restoring shared first-person state.");
			CancelScheduledUprightPresentationReveal();
			RestoreUprightAnimatorOverrides();
			RestoreUprightFallbackCameraOffset();
			RestorePhoneZoom();
			RestoreRightArmAfterDeployHold();
			_uprightRendererRestoreDeferred = false;
			_uprightDeferredRestoreDeadline = -1f;
			int restored = RestoreRendererList(_uprightHandRenderers);
			ScheduleDeferredUprightPhoneRestore();
			TscDiagnostics.LogPhone(
				$"TSC upright phone shared hands released after ownership timeout. renderers={restored}; old phone remains concealed through the next frame.");
		}
	}

	private void DeferUprightPresentationRestore()
	{
		if (_uprightPhoneRenderers.Count == 0 &&
		    _uprightHandRenderers.Count == 0)
		{
			RestoreUprightAnimatorOverrides();
			return;
		}

		_uprightRendererRestoreDeferred = true;
		_uprightPhoneRestoreAfterFrame = -1;
		_uprightPhoneRestoreDeadline = -1f;
		if (_uprightDeferredRestoreDeadline < 0f)
		{
			_uprightDeferredRestoreDeadline =
				Time.unscaledTime + UprightDeferredRestoreTimeoutSeconds;
		}
	}

	private void RestoreUprightHandRenderersAfterOwnershipChange(string reason)
	{
		CancelScheduledUprightPresentationReveal();
		RestoreUprightAnimatorOverrides();
		RestoreUprightFallbackCameraOffset();
		RestorePhoneZoom();
		RestoreRightArmAfterDeployHold();
		_uprightRendererRestoreDeferred = false;
		_uprightDeferredRestoreDeadline = -1f;

		int restored = RestoreRendererList(_uprightHandRenderers);
		if (restored > 0)
		{
			TscDiagnostics.LogPhone(
				$"TSC upright phone shared hands restored after ownership change. renderers={restored}, reason={reason}.");
		}

		// The old usable-item prefab can outlive HandsController ownership for
		// the remainder of this frame. Keep only that phone concealed until
		// the next frame so its horizontal/outro pose cannot flash during the
		// swap, then release the scoped override for safe prefab pooling/reuse.
		ScheduleDeferredUprightPhoneRestore();
	}

	private void ScheduleDeferredUprightPhoneRestore()
	{
		if (_uprightPhoneRenderers.Count == 0)
		{
			return;
		}

		_uprightPhoneRestoreAfterFrame = Time.frameCount + 1;
		_uprightPhoneRestoreDeadline = Time.unscaledTime + 0.25f;
	}

	private void MaintainDeferredUprightPhoneRestore()
	{
		if (_uprightPhoneRestoreAfterFrame < 0)
		{
			return;
		}

		if (Time.frameCount < _uprightPhoneRestoreAfterFrame &&
		    Time.unscaledTime < _uprightPhoneRestoreDeadline)
		{
			return;
		}

		int restored = RestoreRendererList(_uprightPhoneRenderers);
		_uprightPhoneRestoreAfterFrame = -1;
		_uprightPhoneRestoreDeadline = -1f;
		if (restored > 0)
		{
			TscDiagnostics.LogPhone(
				$"TSC upright phone prefab renderer state released after ownership-change frame. renderers={restored}.");
		}
	}

	private void RestoreUprightPresentationRenderers(string reason)
	{
		CancelScheduledUprightPresentationReveal();
		RestoreUprightAnimatorOverrides();
		_uprightRendererRestoreDeferred = false;
		_uprightDeferredRestoreDeadline = -1f;
		_uprightPhoneRestoreAfterFrame = -1;
		_uprightPhoneRestoreDeadline = -1f;

		int phoneRestored = RestoreRendererList(_uprightPhoneRenderers);
		int handsRestored = RestoreRendererList(_uprightHandRenderers);
		if (phoneRestored == 0 && handsRestored == 0)
		{
			return;
		}

		TscDiagnostics.LogPhone(
			$"TSC upright phone presentation revealed. phoneRenderers={phoneRestored}, handsRenderers={handsRestored}, reason={reason}.");
	}

	private static int RestoreRendererList(
		System.Collections.Generic.List<(Renderer renderer, bool forceRenderingOff)> renderers)
	{
		int restored = 0;
		foreach ((Renderer renderer, bool forceRenderingOff) in renderers)
		{
			if (renderer == null)
			{
				continue;
			}

			// forceRenderingOff is our scoped override. Other EFT visibility
			// decisions use renderer enabled/skin state and remain intact.
			if (renderer.forceRenderingOff)
			{
				renderer.forceRenderingOff = forceRenderingOff;
			}
			restored++;
		}

		renderers.Clear();
		return restored;
	}

	private static string GetBonePath(Transform bone)
	{
		string path = bone.name;
		Transform current = bone.parent;
		var depth = 0;
		while (current != null && depth < 24)
		{
			path = current.name + "/" + path;
			current = current.parent;
			depth++;
		}

		return path;
	}

	private void PlayDeployTapAudio()
	{
		// The animator is frozen in the deploy pose, so play the tap sound
		// without triggering the Tap animation state.
		if (_tapAudioSource?.clip != null)
		{
			_tapAudioSource.PlayOneShot(_tapAudioSource.clip);
		}
	}

	private void FinishDeploySession(bool success)
	{
		StopUprightPhoneGripFollow();
		if (_finishNotified)
		{
			return;
		}

		FireSupportPlugin.LogSource.LogInfo(
			$"TSC deploy phone session finishing. success={success}, pending={PendingDeployment}, outroPreplayed={_authorizationOutroPreplayed}.");
		_deployPoseReady = false;
		_uprightRevealStartedAt = -1f;
		// Stop pinning the hold frame so the outro can play out the stow from
		// here. The right arm stays hidden through it (restored on teardown)
		// so the outro's swipe motion never shows the free hand.
		_deployPosePinned = false;
		if (_authorizationOutroPreplayed)
		{
			SetPhoneAnimatorSpeed(GetConfirmOutroSpeedMultiplier(), "deploy session finish; resume outro");
		}

		if (success && PendingDeployment != ESupportType.None)
		{
			RestorePhoneZoom();
		}
		FinishAuthorizationSession(playOutro: !_authorizationOutroPreplayed, success);

		// Dispatch from the raid-lifetime controller, not the phone restore
		// chain: the phone controller and its restore callbacks are torn down
		// by whichever hand-swap path EFT takes, which is not reliable enough
		// to carry the deployment.
		if (success && PendingDeployment != ESupportType.None)
		{
			FireSupportController fireSupportController = FireSupportController.Instance;
			if (fireSupportController != null)
			{
				fireSupportController.ScheduleDeployAfterHandsRestore(PendingDeployment, requirePrepaidAuthorization: true);
			}
			else
			{
				FireSupportPlugin.LogSource.LogWarning("TSC deploy commit dropped: FireSupportController instance was null.");
			}
		}
	}

	private void FinishRadarMonitorSession(string reason)
	{
		FinishLocalUprightPresentation("UAV radar monitor", reason);
	}

	private void FinishDangerCloseWarningSession(string reason)
	{
		FinishLocalUprightPresentation("Danger Close warning", reason);
	}

	private void FinishLocalUprightPresentation(
		string presentationName,
		string reason)
	{
		StopUprightPhoneGripFollow();
		// Radar and warning views are presentation-only. Their outro must not
		// publish purchase/cancel visual packets.
		if (_finishNotified)
		{
			return;
		}

		FireSupportPlugin.LogSource.LogInfo(
			$"TSC {presentationName} phone finishing. reason={reason}, outroPreplayed={_authorizationOutroPreplayed}.");
		_deployPoseReady = false;
		_uprightRevealStartedAt = -1f;
		_deployPosePinned = false;
		_authorizationSessionActive = false;
		_authorizationInputLocked = true;
		_restoreStarted = true;
		_confirmationSequenceRunning = false;
		_confirmationSequenceCoroutine = null;
		_phoneScreen?.StopConfirmSwipeAnimation();

		if (_authorizationOutroPreplayed)
		{
			SetPhoneAnimatorSpeed(
				GetConfirmOutroSpeedMultiplier(),
				$"{presentationName} finish; resume outro");
		}
		else
		{
			PlayOutroSuccess();
		}

		NotifyAuthorizationFinished(success: true);
	}

	private bool HandleServiceSelectionShortcuts()
	{
		if (!CanSelectSupportType(_phoneState))
		{
			return false;
		}

		bool onePressed = Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1);
		bool twoPressed = Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2);
		bool threePressed = Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3);
		bool fourPressed = Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4);

		if (_phoneState == TerraGroupPhoneState.ServiceCategory)
		{
			if (onePressed)
			{
				Input.ResetInputAxes();
				ESupportType baseSupportType = FireSupportDeploymentSelection.GetServiceFamily(_selectedSupportType);
				if (baseSupportType != ESupportType.None)
				{
					SelectSupportType(baseSupportType);
				}

				PlayTap(0.05f);
				ShowPhoneState(TerraGroupPhoneState.RotateToConfirm);
				return true;
			}

			if (twoPressed)
			{
				ESupportType variantSupportType = FireSupportDeploymentSelection.GetServiceFamily(_selectedSupportType) switch
				{
					ESupportType.Extract => ESupportType.PriorityExfil,
					ESupportType.Strafe => ESupportType.DoubleStrafe,
					ESupportType.Uav => ESupportType.FocusedSweep,
					_ => ESupportType.None
				};

				if (variantSupportType == ESupportType.None)
				{
					Input.ResetInputAxes();
					TscDiagnostics.LogPhone("TSC phone ignored locked/offline service card shortcut.");
					return true;
				}

				Input.ResetInputAxes();
				if (!FireSupportServiceAvailability.IsServiceEnabled(variantSupportType))
				{
					TscDiagnostics.LogPhone($"TSC phone blocked disabled service card shortcut: {variantSupportType}.");
					FireSupportPayment.NotifyServiceUnavailable(variantSupportType);
					return true;
				}

				PlayTap(0.05f);
				SelectSupportType(variantSupportType);
				ShowPhoneState(TerraGroupPhoneState.RotateToConfirm);
				return true;
			}

			// Fire support has a third card (the mortar strike). The helicopter family has a
			// third (the covered extraction) and a fourth (the Fulton pickup).
			ESupportType extraSupportType = FireSupportDeploymentSelection.GetServiceFamily(_selectedSupportType) switch
			{
				ESupportType.Strafe when threePressed => ESupportType.Mortar,
				ESupportType.Extract when threePressed => ESupportType.Escort,
				ESupportType.Extract when fourPressed && Integration.FultonBridge.IsInstalled => ESupportType.Fulton,
				_ => ESupportType.None
			};
			if (extraSupportType != ESupportType.None)
			{
				Input.ResetInputAxes();
				if (!FireSupportServiceAvailability.IsServiceEnabled(extraSupportType))
				{
					TscDiagnostics.LogPhone($"TSC phone blocked disabled service card shortcut: {extraSupportType}.");
					FireSupportPayment.NotifyServiceUnavailable(extraSupportType);
					return true;
				}

				PlayTap(0.05f);
				SelectSupportType(extraSupportType);
				ShowPhoneState(TerraGroupPhoneState.RotateToConfirm);
				return true;
			}

			if (twoPressed || threePressed || fourPressed)
			{
				Input.ResetInputAxes();
				TscDiagnostics.LogPhone("TSC phone ignored locked/offline service card shortcut.");
				return true;
			}

			return false;
		}

		if (onePressed)
		{
			Input.ResetInputAxes();
			OpenServiceCategory(ESupportType.Extract);
			return true;
		}
		else if (twoPressed)
		{
			Input.ResetInputAxes();
			OpenServiceCategory(ESupportType.Strafe);
			return true;
		}
		else if (threePressed)
		{
			Input.ResetInputAxes();
			OpenServiceCategory(ESupportType.Uav);
			return true;
		}

		return false;
	}

	// One keypress opens the category directly. Requiring a separate LMB tap
	// after highlighting a tab was the single most reported point of confusion.
	private void OpenServiceCategory(ESupportType supportType)
	{
		SelectSupportType(supportType);
		PlayTap(0.05f);
		ShowPhoneState(TerraGroupPhoneState.ServiceCategory);
	}

	private void HandleTap()
	{
		PlayTap(0.05f);

		switch (_phoneState)
		{
			case TerraGroupPhoneState.Home:
				ShowPhoneState(TerraGroupPhoneState.TacticalServices);
				break;
			case TerraGroupPhoneState.TacticalServices:
				ShowPhoneState(TerraGroupPhoneState.ServiceCategory);
				break;
			case TerraGroupPhoneState.ServiceCategory:
				if (CanProceedWithSelectedSupport())
				{
					ShowPhoneState(TerraGroupPhoneState.RotateToConfirm);
				}
				break;
			case TerraGroupPhoneState.ServiceReview:
				if (CanProceedWithSelectedSupport())
				{
					ShowPhoneState(TerraGroupPhoneState.RotateToConfirm);
				}
				break;
			case TerraGroupPhoneState.RotateToConfirm:
				// Rotation/confirm is intentionally keyboard-gated so stray taps do not spend money.
				break;
			case TerraGroupPhoneState.Authorized:
			case TerraGroupPhoneState.Denied:
				FinishAuthorizationSession(playOutro: true, success: _phoneState == TerraGroupPhoneState.Authorized);
				break;
		}
	}

	private void HandleConfirmInput()
	{
		// Manual portrait swipe input is intentionally disabled for release.
		// The swipe is a visual overlay in the Enter-confirm sequence.
	}

	private void HandleBack()
	{
		PlayTap(0.05f);

		switch (_phoneState)
		{
			case TerraGroupPhoneState.TacticalServices:
				ShowPhoneState(TerraGroupPhoneState.Home);
				break;
			case TerraGroupPhoneState.ServiceCategory:
				ShowPhoneState(TerraGroupPhoneState.TacticalServices);
				break;
			case TerraGroupPhoneState.ServiceReview:
			case TerraGroupPhoneState.RotateToConfirm:
				ShowPhoneState(TerraGroupPhoneState.ServiceCategory);
				break;
			case TerraGroupPhoneState.Authorized:
			case TerraGroupPhoneState.Denied:
				FinishAuthorizationSession(playOutro: true, success: _phoneState == TerraGroupPhoneState.Authorized);
				break;
			default:
				// Home and any unexpected state: backing out closes the phone.
				FinishAuthorizationSession(playOutro: true, success: false);
				break;
		}
	}

	private static bool IsRotatePromptState(TerraGroupPhoneState state)
	{
		return state == TerraGroupPhoneState.RotateToConfirm ||
		       state == TerraGroupPhoneState.ServiceReview;
	}

	private static bool IsRotateConfirmPressed()
	{
		return Input.GetKeyDown(KeyCode.Return) ||
		       Input.GetKeyDown(KeyCode.KeypadEnter);
	}

	private static bool CanSelectSupportType(TerraGroupPhoneState state)
	{
		return state == TerraGroupPhoneState.TacticalServices ||
		       state == TerraGroupPhoneState.ServiceCategory;
	}

	private void BeginConfirmationSequence()
	{
		if (_confirmationSequenceRunning || _restoreStarted)
		{
			TscDiagnostics.LogPhone("TSC phone ignored duplicate confirmation sequence start.");
			return;
		}

		if (!CanProceedWithSelectedSupport())
		{
			return;
		}

		_confirmationSequenceRunning = true;
		_purchaseDeploymentTransition.Begin(
			PluginSettings.PhoneAutoDeployAfterPurchase?.Value == true &&
			PhonePurchaseDeploymentTransition.UsesPrepaidAuthorization(FireSupportPayment.GetActivePaymentMode()),
			LaunchMode == UavPhoneLaunchMode.ManualAuthorization,
			_selectedSupportType);
		ReleasePhonePointer();
		PublishPhoneVisualPhase(UavPhoneVisualPhase.Confirming, duration: 4.0f);
		_confirmationSequenceCoroutine = StartCoroutine(RunConfirmationSequence());
	}

	private void CancelConfirmationSequenceBeforeCommit()
	{
		if (!_confirmationSequenceRunning || _paymentAttempted || _restoreStarted)
		{
			return;
		}

		if (_confirmationSequenceCoroutine != null)
		{
			StopCoroutine(_confirmationSequenceCoroutine);
			_confirmationSequenceCoroutine = null;
		}

		_confirmationSequenceRunning = false;
		_phoneScreen?.StopConfirmSwipeAnimation();
		ResetPhoneAnimatorSpeed("cancel before payment commit");
		FireSupportPlugin.LogSource.LogInfo("TSC phone confirmation cancelled before payment commit.");
		PublishPhoneVisualPhase(UavPhoneVisualPhase.Cancelled, duration: 0.85f);
		FinishAuthorizationSession(playOutro: true, success: false);
	}

	private IEnumerator RunConfirmationSequence()
	{
		bool handedOffToRestore = false;
		float sequenceStartedAt = Time.unscaledTime;

		try
		{
			_authorizationInputLocked = true;
			_paymentAttempted = false;
			_authorizationGranted = false;
			_restoreStarted = false;
			_phoneScreen?.StopConfirmSwipeAnimation();
			ResetPhoneAnimatorSpeed("confirmation sequence start");

			ESupportType selectedSupportType = _selectedSupportType;
			bool expectedSuccess = FireSupportPayment.CanAfford(selectedSupportType, notify: false);
			LogConfirmSequence("sequence started", sequenceStartedAt, $"expectedPaymentSuccess={expectedSuccess}");

			TscDiagnostics.LogPhone("TSC phone rotate confirmed; using authorization outro pose for portrait payment view.");
			yield return MovePhoneToPortraitOutroPose(expectedSuccess, GetConfirmPortraitTextureDelaySeconds());
			if (!_confirmationSequenceRunning || _finishNotified)
			{
				yield break;
			}

			ShowPhoneState(TerraGroupPhoneState.ConfirmPaymentPortrait);
			LogConfirmSequence("portrait texture shown", sequenceStartedAt);

			int layer = GetHandsLayer(PhoneAnimator);
			float swipeStartNormalizedTime = GetConfirmSwipeStartNormalizedTime();
			float swipeCommitNormalizedTime = Mathf.Max(
				swipeStartNormalizedTime + 0.01f,
				GetConfirmSwipeCommitNormalizedTime());
			yield return WaitForAnimatorNormalizedTime(
				PhoneAnimator,
				layer,
				swipeStartNormalizedTime,
				ConfirmAnimatorWaitTimeoutSeconds,
				"swipe start",
				sequenceStartedAt);
			if (!_confirmationSequenceRunning || _finishNotified)
			{
				yield break;
			}

			SetPhoneAnimatorSpeed(GetConfirmSwipeSpeedMultiplier(), "confirm swipe start reached");
			_phoneScreen?.SetConfirmSwipeAnimationProgress(0f);
			LogConfirmSequence("swipe start reached", sequenceStartedAt, $"targetNormalizedTime={swipeStartNormalizedTime:F3}");
			yield return WaitForAnimatorNormalizedTime(
				PhoneAnimator,
				layer,
				swipeCommitNormalizedTime,
				ConfirmAnimatorWaitTimeoutSeconds,
				"payment commit",
				sequenceStartedAt,
				normalizedTime => _phoneScreen?.SetConfirmSwipeAnimationProgress(
					ComputeSwipeProgress(normalizedTime, swipeStartNormalizedTime, swipeCommitNormalizedTime)));
			if (!_confirmationSequenceRunning || _finishNotified)
			{
				yield break;
			}

			_phoneScreen?.SetConfirmSwipeAnimationProgress(1f);
			_phoneScreen?.StopConfirmSwipeAnimation();
			// Continue the authored swipe directly into stowing. Payment still owns
			// completion below, but network/result presentation must not freeze the rig.
			SetPhoneAnimatorSpeed(GetConfirmOutroSpeedMultiplier(), "payment commit; continue outro");

			ShowPhoneState(TerraGroupPhoneState.Authorizing, AuthorizingFadeSeconds);
			LogConfirmSequence("authorizing shown", sequenceStartedAt);
			_paymentAttempted = true;
			LogConfirmSequence("payment commit fired", sequenceStartedAt);
			bool purchaseCompleted = false;
			bool success = false;
			FireSupportPurchaseResponse purchaseResult = null;
			FireSupportPayment.TryPurchaseAuthorizationAsync(
				selectedSupportType,
				notify: false,
				(paid, result) =>
				{
					success = paid;
					purchaseResult = result;
					purchaseCompleted = true;
				});
			while (!purchaseCompleted && _confirmationSequenceRunning && !_finishNotified)
			{
				yield return null;
			}

			if (!_confirmationSequenceRunning || _finishNotified)
			{
				yield break;
			}

			_authorizationGranted = success;
			bool openDesignationAfterPurchase = _purchaseDeploymentTransition.RecordPurchaseResult(success, purchaseResult);
			LogConfirmSequence(
				"payment result",
				sequenceStartedAt,
				$"paid={success}, source={purchaseResult?.PaymentSource ?? "<unknown>"}, reason={purchaseResult?.Reason ?? string.Empty}, serverRevision={purchaseResult?.ServerRevision ?? 0}");
			if (success != expectedSuccess)
			{
				// Report the actual outcome without replaying the already-running swipe.
				TscDiagnostics.LogPhone(
					$"TSC phone expected payment success changed during confirmation. expected={expectedSuccess}, actual={success}.");
			}

			ShowPhoneState(
				success ? TerraGroupPhoneState.Authorized : TerraGroupPhoneState.Denied,
				AuthorizedFadeSeconds);
			LogConfirmSequence(success ? "authorized shown" : "denied shown", sequenceStartedAt);
			PublishPhoneVisualPhase(
				success ? UavPhoneVisualPhase.Authorized : UavPhoneVisualPhase.Cancelled,
				success,
				0.9f);
			if (success)
			{
				LogConfirmSequence("authorization granted", sequenceStartedAt);
				if (openDesignationAfterPurchase)
				{
					NotificationManager.DisplayMessageNotification(
						$"{FireSupportPayment.GetSupportName(selectedSupportType)} authorization ready. Deploying after the phone is stowed.",
						ENotificationDurationType.Default,
						ENotificationIconType.Default,
						null);
				}
				else
				{
					FireSupportPayment.NotifyAuthorizationPurchased(selectedSupportType);
				}
				LogConfirmSequence("notification shown", sequenceStartedAt);
			}
			else
			{
				FireSupportPayment.NotifyAuthorizationPurchaseDenied(selectedSupportType, purchaseResult);
				LogConfirmSequence("payment denied notification shown", sequenceStartedAt);
			}

			// Let result fades and remote status use the remaining stow frames.
			// This waits for motion already in progress, never a frozen display hold.
			if (_authorizationOutroPreplayed)
			{
				yield return WaitForAuthorizationOutro();
				if (!_confirmationSequenceRunning || _finishNotified)
				{
					yield break;
				}
			}

			_restoreStarted = true;
			LogConfirmSequence("restore started", sequenceStartedAt);
			_confirmationSequenceRunning = false;
			_confirmationSequenceCoroutine = null;
			handedOffToRestore = true;
			FinishAuthorizationSession(playOutro: !_authorizationOutroPreplayed, success: success);
		}
		finally
		{
			if (!handedOffToRestore)
			{
				_phoneScreen?.StopConfirmSwipeAnimation();
				ResetPhoneAnimatorSpeed("confirmation sequence cleanup");
			}
		}
	}

	private IEnumerator WaitForAnimatorNormalizedTime(
		Animator animator,
		int layer,
		float target,
		float timeoutSeconds,
		string phaseName,
		float sequenceStartedAt,
		Action<float> normalizedTick = null)
	{
		float deadline = Time.unscaledTime + Mathf.Max(0.1f, timeoutSeconds);
		while (_confirmationSequenceRunning &&
		       !_finishNotified &&
		       Time.unscaledTime < deadline)
		{
			if (animator == null)
			{
				yield break;
			}

			AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(layer);
			if (IsAuthorizationOutroState(state))
			{
				float normalizedTime = state.normalizedTime;
				normalizedTick?.Invoke(normalizedTime);
				if (normalizedTime >= target)
				{
					LogConfirmSequence(
						$"{phaseName} reached",
						sequenceStartedAt,
						$"targetNormalizedTime={target:F3}, actualNormalizedTime={normalizedTime:F3}");
					yield break;
				}
			}

			yield return null;
		}

		FireSupportPlugin.LogSource.LogWarning(
			$"TerraGroup phone confirm sequence timed out waiting for {phaseName} normalizedTime={target:F3}. {DescribeAnimatorState(animator, null)}");
	}

	private void SetPhoneAnimatorSpeed(float speed, string reason)
	{
		if (PhoneAnimator == null)
		{
			return;
		}

		PhoneAnimator.speed = Mathf.Max(0f, speed);
		_phoneAnimatorSpeedCustomized = true;
		TscDiagnostics.LogPhone($"TSC phone animator speed={PhoneAnimator.speed:F2}, reason={reason}.");
	}

	private void ResetPhoneAnimatorSpeed(string reason)
	{
		if (PhoneAnimator == null)
		{
			return;
		}

		if (_phoneAnimatorSpeedCustomized || !Mathf.Approximately(PhoneAnimator.speed, 1f))
		{
			PhoneAnimator.speed = 1f;
			_phoneAnimatorSpeedCustomized = false;
			TscDiagnostics.LogPhone($"TSC phone animator speed reset to 1.00, reason={reason}.");
		}
	}

	private static float ComputeSwipeProgress(float normalizedTime, float start, float commit)
	{
		if (commit <= start + 0.0001f)
		{
			return 1f;
		}

		return Mathf.Clamp01((normalizedTime - start) / (commit - start));
	}

	private IEnumerator MovePhoneToPortraitOutroPose(bool success, float portraitPoseSeconds, float crossFadeSeconds = 0f)
	{
		_authorizationOutroPreplayed = false;
		if (PhoneAnimator == null)
		{
			yield break;
		}

		string stateName = success ? "Outro Success" : "Outro Fail";
		int layer = GetHandsLayer(PhoneAnimator);
		try
		{
			ResetPhoneAnimatorSpeed("portrait outro start");
			PhoneAnimator.SetBool("Active", false);
			if (crossFadeSeconds > 0f)
			{
				PhoneAnimator.CrossFade(stateName, crossFadeSeconds, layer, 0f);
			}
			else
			{
				PhoneAnimator.Play(stateName, layer, 0f);
			}

			_authorizationOutroPreplayed = true;
			TscDiagnostics.LogPhone($"TSC phone portrait pose animation started: {stateName}.");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone portrait pose animation failed. {ex}");
			yield break;
		}

		float startedAt = Time.unscaledTime;
		float stop = startedAt + PortraitOutroPoseTimeoutSeconds;
		while (Time.unscaledTime < stop)
		{
			AnimatorStateInfo info = PhoneAnimator.GetCurrentAnimatorStateInfo(layer);
			if (Time.unscaledTime - startedAt >= portraitPoseSeconds &&
			    IsAuthorizationOutroState(info))
			{
				yield break;
			}

			yield return null;
		}
	}

	private void LogConfirmSequence(string eventName, float sequenceStartedAt, string extra = null)
	{
		if (!TscDiagnostics.VerbosePhone)
		{
			return;
		}

		string animatorState = "<null>";
		float normalizedTime = 0f;
		if (PhoneAnimator != null)
		{
			AnimatorStateInfo info = PhoneAnimator.GetCurrentAnimatorStateInfo(GetHandsLayer(PhoneAnimator));
			animatorState = GetKnownAnimatorStateName(info);
			normalizedTime = info.normalizedTime;
		}

		string suffix = string.IsNullOrWhiteSpace(extra) ? string.Empty : $", {extra}";
		FireSupportPlugin.LogSource.LogInfo(
			$"TSC phone confirm sequence: event={eventName}, currentState={_phoneState}, selectedProduct={_selectedSupportType}, animatorState={animatorState}, animatorNormalizedTime={normalizedTime:F3}, elapsed={Time.unscaledTime - sequenceStartedAt:F3}, paymentAttempted={_paymentAttempted}, authorizationGranted={_authorizationGranted}{suffix}.");
	}

	private static string GetKnownAnimatorStateName(AnimatorStateInfo info)
	{
		if (info.IsName("Hands.Outro Success") || info.IsName("Outro Success"))
		{
			return "Outro Success";
		}

		if (info.IsName("Hands.Outro Fail") || info.IsName("Outro Fail"))
		{
			return "Outro Fail";
		}

		if (info.IsName("Hands.Idle_Loop") || info.IsName("Idle_Loop"))
		{
			return "Idle_Loop";
		}

		if (info.IsName("Hands.Tap") || info.IsName("Tap"))
		{
			return "Tap";
		}

		if (info.IsName("Hands.Spawn") || info.IsName("Spawn"))
		{
			return "Spawn";
		}

		return $"hash:{info.fullPathHash}/{info.shortNameHash}";
	}

	private static float GetConfirmPortraitTextureDelaySeconds()
	{
		return Mathf.Clamp(PluginSettings.PhoneConfirmPortraitTextureDelaySeconds?.Value ?? 0.45f, 0f, 3f);
	}

	private static float GetConfirmSwipeSpeedMultiplier()
	{
		return Mathf.Clamp(PluginSettings.PhoneConfirmSwipeSpeedMultiplier?.Value ?? 1.4f, 0.25f, 4f);
	}

	private static float GetConfirmSwipeStartNormalizedTime()
	{
		return Mathf.Clamp01(PluginSettings.PhoneConfirmSwipeStartNormalizedTime?.Value ?? 0.36f);
	}

	private static float GetDeployPoseNormalizedTime()
	{
		return Mathf.Clamp01(PluginSettings.PhoneDeployPoseNormalizedTime?.Value ?? 0.24f);
	}

	private static float GetConfirmSwipeCommitNormalizedTime()
	{
		return Mathf.Clamp01(PluginSettings.PhoneConfirmSwipeCommitNormalizedTime?.Value ?? 0.78f);
	}

	private static float GetConfirmOutroSpeedMultiplier()
	{
		return Mathf.Clamp(PluginSettings.PhoneConfirmOutroSpeedMultiplier?.Value ?? 1.6f, 0.25f, 4f);
	}

	private void SelectSupportType(ESupportType supportType)
	{
		if (_selectedSupportType == supportType)
		{
			return;
		}

		_selectedSupportType = supportType;
		ShowPhoneState(_phoneState);
	}

	private bool CanProceedWithSelectedSupport()
	{
		if (FireSupportServiceAvailability.IsServiceEnabled(_selectedSupportType))
		{
			return true;
		}

		TscDiagnostics.LogPhone($"TSC phone blocked disabled selected service: {_selectedSupportType}.");
		FireSupportPayment.NotifyServiceUnavailable(_selectedSupportType);
		return false;
	}

	private void ShowPhoneState(TerraGroupPhoneState state)
	{
		ReleasePhonePointer();
		_phoneState = state;
		_phoneScreen?.Rebuild(BuildPhoneContext(), state);
	}

	private void ShowPhoneState(TerraGroupPhoneState state, float fadeSeconds)
	{
		ReleasePhonePointer();
		_phoneState = state;
		_phoneScreen?.FadeToState(state, fadeSeconds);
	}

	private UavPhoneScreenContext BuildPhoneContext()
	{
		if (LaunchMode == UavPhoneLaunchMode.DangerCloseIncomingCall)
		{
			return new UavPhoneScreenContext(
				ESupportType.Strafe,
				costRoubles: 0,
				balanceRoubles: 0,
				durationSeconds: UavPhoneHotkeyController.DangerCloseSecondsRemaining);
		}

		return new UavPhoneScreenContext(
			_selectedSupportType,
			FireSupportPayment.GetActiveCost(_selectedSupportType),
			FireSupportPayment.GetEffectiveBalance(_selectedSupportType),
			UavReconSettings.GetDurationSeconds(_selectedSupportType));
	}

	private void FinishAuthorizationSession(bool playOutro, bool success)
	{
		DetachPhonePointerInputNode();
		if (_finishNotified)
		{
			return;
		}

		// Commit the optional handoff only after the normal purchase/result/outro
		// sequence finishes. Consume this intent before callbacks can re-enter or
		// destroy the phone; the raid controller owns the actual deferred request.
		FireSupportController deploymentController = FireSupportController.Instance;
		bool continueToDesignation = _purchaseDeploymentTransition.TryComplete(
			success,
			PhonePurchaseDeploymentTransition.UsesPrepaidAuthorization(FireSupportPayment.GetActivePaymentMode()),
			FireSupportAuthorizations.HasDeployable(_purchaseDeploymentTransition.PendingSupport),
			deploymentController?.IsInitialized == true &&
			_ownerPlayer?.IsYourPlayer == true && _ownerPlayer.ActiveHealthController?.IsAlive == true,
			out ESupportType purchasedSupport);
		if (continueToDesignation)
		{
			PendingDeployment = purchasedSupport;
			RestorePhoneZoom();
		}

		_authorizationSessionActive = false;
		_authorizationInputLocked = true;
		_restoreStarted = true;
		_confirmationSequenceRunning = false;
		_confirmationSequenceCoroutine = null;
		_phoneScreen?.StopConfirmSwipeAnimation();

		if (playOutro)
		{
			if (success)
			{
				PlayOutroSuccess();
			}
			else
			{
				PlayOutroFail();
			}
		}

		if (!success && !_phoneVisualTerminalPhaseSent)
		{
			PublishPhoneVisualPhase(UavPhoneVisualPhase.Cancelled, duration: 0.85f);
		}

		PublishPhoneVisualPhase(UavPhoneVisualPhase.End, success, 0.35f);

		NotifyAuthorizationFinished(success);
		if (continueToDesignation && deploymentController != null)
		{
			deploymentController.ScheduleDeployAfterHandsRestore(purchasedSupport, requirePrepaidAuthorization: true);
		}
	}

	private void PublishPhoneVisualPhase(UavPhoneVisualPhase phase, bool success = false, float duration = 0f)
	{
		if (phase == UavPhoneVisualPhase.Authorized || phase == UavPhoneVisualPhase.Cancelled)
		{
			_phoneVisualTerminalPhaseSent = true;
		}

		UavPhoneVisualNetworkService.PublishLocal(
			_selectedSupportType,
			phase,
			duration,
			success);
	}

	private void NotifyAuthorizationFinished(bool success)
	{
		DetachPhonePointerInputNode();
		if (_finishNotified)
		{
			return;
		}

		_finishNotified = true;
		_finishPending = true;
		_finishSuccess = success;
		// Teardown and late purchase callbacks cannot revive a cancelled session.
		_purchaseDeploymentTransition.Cancel();

		if (IsUprightPhoneMode(LaunchMode))
		{
			CancelScheduledUprightPresentationReveal();
			RestoreHiddenUprightEquipSpeed();
			if (_uprightPhoneRenderers.Count > 0 ||
			    _uprightHandRenderers.Count > 0)
			{
				if (_ownerPlayer != null &&
				    ReferenceEquals(_ownerPlayer.HandsController, this))
				{
					// A short J tap can finish immediately after EFT's equip
					// callback but before the portrait pose is sampled. Keep
					// that native landscape/outro presentation concealed until
					// the controller no longer owns hands.
					DeferUprightPresentationRestore();
					TscDiagnostics.LogPhone(
						"TSC upright phone cleanup deferred until hands ownership changes.");
				}
				else
				{
					RestoreUprightHandRenderersAfterOwnershipChange(
						"upright phone finished after hands ownership changed");
				}
			}
			else
			{
				RestoreUprightAnimatorOverrides();
			}
		}

		InvokeHandsUseCallbackOnce("phone session finished");

		try
		{
			_authorizationSessionFinished?.Invoke(this, success);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone authorization finish callback failed. {ex}");
		}
	}

	private void InvokeHandsUseCallbackOnce(string reason)
	{
		if (_handsUseCallbackCompleted || _onUsedCallback == null)
		{
			return;
		}

		_handsUseCallbackCompleted = true;
		try
		{
			_onUsedCallback.Invoke(new Result<IQuickUseItem>(this));
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning(
				$"TerraGroup phone quick-use callback failed ({reason}). {ex}");
		}
	}

	public IEnumerator WaitForAuthorizationOutro(float timeoutSeconds = 1.7f)
	{
		if (PhoneAnimator == null)
		{
			yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, timeoutSeconds));
			yield break;
		}

		int layer = GetHandsLayer(PhoneAnimator);
		float stop = Time.unscaledTime + timeoutSeconds;
		while (Time.unscaledTime < stop)
		{
			// The animator can be torn down mid-wait if EFT's own hand-swap
			// completes the usable-item session; treat that as outro done.
			if (PhoneAnimator == null)
			{
				yield break;
			}

			AnimatorStateInfo info = PhoneAnimator.GetCurrentAnimatorStateInfo(layer);
			if (IsAuthorizationOutroState(info) &&
			    info.normalizedTime >= 0.95f)
			{
				ResetPhoneAnimatorSpeed("authorization outro complete");
				yield break;
			}

			yield return null;
		}

		ResetPhoneAnimatorSpeed("authorization outro wait timeout");
	}

	public void ShutdownPhoneScreenForExternalRestore()
	{
		StopUprightPhoneGripFollow();
		RestorePhoneZoom();
		ResetPhoneAnimatorSpeed("external restore");
		ShutdownPhoneScreen();
	}

	private void LateUpdate()
	{
		if (!_phoneZoomApplied || s_phoneZoomOwner != this)
		{
			return;
		}

		MaintainPurchasePhoneSprintZoom();
		if (!_phoneZoomApplied || _phoneZoomFirstWritableFrame < 0)
		{
			return;
		}

		if (!HasPhonePresentationOwnership() || !CameraManager.Exist ||
		    !ReferenceEquals(_phoneZoomCamera, CameraManager.Instance) || _phoneZoomCamera.Camera == null)
		{
			RestorePhoneZoom();
			return;
		}

		// SetFov(current, 0) stops the previous native tween but its replacement
		// completes on the following frame. LateUpdate runs after that coroutine.
		if (Time.frameCount < _phoneZoomFirstWritableFrame)
		{
			return;
		}

		if (!_phonePresentationTransition.TrySample(Time.unscaledTime, s_phoneZoomOwner, out float blend))
		{
			RestorePhoneZoom();
			return;
		}

		try
		{
			float fov = Mathf.Lerp(_phoneZoomStartFov, _phoneZoomTargetFov, blend);
			// This is the same write path as CameraManager.SetFovCoroutine. The Fov
			// setter preserves native LOD bias and OnFovChanged notifications. Calling
			// SetFov every frame would restart its coroutine before it can advance.
			_phoneZoomCamera.Camera.fieldOfView = fov;
			_phoneZoomCamera.Fov = fov;
			if (blend >= 1f)
			{
				_phoneZoomFirstWritableFrame = -1;
			}
		}
		catch (Exception ex)
		{
			RestorePhoneZoom();
			FireSupportPlugin.LogSource.LogWarning($"TSC Uplink phone zoom transition stopped. {ex}");
		}
	}

	private bool HasPhonePresentationOwnership()
	{
		if (IsUprightPhoneMode(LaunchMode) && LaunchMode != UavPhoneLaunchMode.DeployMenu)
		{
			return true;
		}
		if (_ownerPlayer?.IsYourPlayer != true)
		{
			return false;
		}
		if (ReferenceEquals(_ownerPlayer.HandsController, this))
		{
			_phonePresentationOwnershipObserved = true;
			return true;
		}
		// InitializeController can run before EFT installs the new hands owner.
		// Once installed, relinquish every incoming write when ownership changes.
		return !_phonePresentationOwnershipObserved;
	}

	private void ApplyPhoneZoom()
	{
		if (_phoneZoomApplied ||
		    _phoneFramingApplied ||
		    !PhoneZoomPolicy.IsPresentationEnabled(LaunchMode,
			    PluginSettings.PhoneAutoZoomEnabled?.Value == true,
			    PluginSettings.PhoneDeployZoomEnabled?.Value == true) ||
		    _ownerPlayer?.IsYourPlayer != true ||
		    !CameraManager.Exist ||
		    CameraManager.Instance == null)
		{
			return;
		}

		try
		{
			CameraManager cameraClass = CameraManager.Instance;
			if (s_phoneZoomOwner == null)
			{
				// A quick reopen can interrupt the native zoom-out before it
				// reaches the real raid FOV. Retain that original restore target.
				bool restorePending = s_phoneZoomRestoreCamera != null &&
				                      s_phoneZoomRestoreCamera.TryGetTarget(out CameraManager restoreCamera) &&
				                      ReferenceEquals(restoreCamera, cameraClass) && Time.time < s_phoneZoomRestoreUntil;
				if (!restorePending)
				{
					s_phoneZoomRestoreCamera = null;
					s_phoneZoomOriginalFov = cameraClass.Fov;
				}
				if (_ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer != null)
				{
					s_phoneFramingOriginalOffset =
						_ownerPlayer.ProceduralWeaponAnimation.HandsContainer.CameraOffset;
				}
			}

			_phoneFramingApplied = _ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer != null;
			_phoneFramingStartOffset = _phoneFramingApplied
				? _ownerPlayer.ProceduralWeaponAnimation.HandsContainer.CameraOffset
				: s_phoneFramingOriginalOffset;
			_phonePresentationOwnershipObserved = ReferenceEquals(_ownerPlayer.HandsController, this);

			bool preserveRaidFov = PhoneZoomPolicy.PreservesRaidFov(LaunchMode);
			float targetFov = s_phoneZoomOriginalFov;
			if (!preserveRaidFov)
			{
				// The TSC Wrist Uplink has its own zoom (75 by default: the arm tablet reads well with little zoom).
				bool wrist = UavDeviceConstants.IsWristUplink(Item);
				float wristFov = PluginSettings.WristUplinkZoomFov?.Value ?? 75f;
				_phoneZoomRaisedFov = PhoneZoomPolicy.GetRaisedFov(LaunchMode, s_phoneZoomOriginalFov,
					wrist ? wristFov : PluginSettings.PhoneZoomFov?.Value ?? 45f,
					wrist ? wristFov : PluginSettings.PhoneDeployZoomFov?.Value ?? 45f);
				_phoneZoomSprintSuppressed = IsPurchasePhoneSprinting();
				targetFov = _phoneZoomSprintSuppressed ? s_phoneZoomOriginalFov : _phoneZoomRaisedFov;
				_phoneZoomApplied = true;
			}

			if (!_phoneZoomApplied && !_phoneFramingApplied)
			{
				return;
			}

			s_phoneZoomOwner = this;
			_phoneZoomCamera = cameraClass;
			if (_phoneZoomApplied)
			{
				s_phoneZoomRestoreCamera = null;
				_phoneZoomStartFov = cameraClass.Camera != null ? cameraClass.Camera.fieldOfView : cameraClass.Fov;
				_phoneZoomTargetFov = targetFov;
				_phonePresentationTransition.Begin(this,
					Time.unscaledTime + PhoneZoomStartDelaySeconds, GetPhoneZoomInSeconds());
				_phoneZoomFirstWritableFrame = Time.frameCount + 1;
				cameraClass.SetFov(_phoneZoomStartFov, 0f, true);
			}

			MaintainPhoneFraming();
			string targetFovLabel = preserveRaidFov ? "unchanged" : targetFov.ToString("F1");
			TscDiagnostics.LogPhone(
				$"TSC Uplink phone presentation applied. mode={LaunchMode}, originalFov={s_phoneZoomOriginalFov:F1}, " +
				$"targetFov={targetFovLabel}, " +
				$"verticalFraming={GetPhoneVerticalFraming():F3}, " +
				$"horizontalFraming={GetPhoneHorizontalFraming():F3}.");
		}
		catch (Exception ex)
		{
			RestorePhoneZoom();
			FireSupportPlugin.LogSource.LogWarning($"TSC Uplink phone zoom could not be applied. {ex}");
		}
	}

	private void MaintainPhoneFraming()
	{
		MaintainPurchasePhoneSprintZoom();
		if (!_phoneFramingApplied || s_phoneZoomOwner != this)
		{
			return;
		}

		var handsContainer = _ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer;
		if (handsContainer == null)
		{
			return;
		}

		Vector3 framedOffset = s_phoneFramingOriginalOffset;
		if (!_phoneZoomSprintSuppressed)
		{
			framedOffset.x -= GetPhoneHorizontalFraming();
			framedOffset.y -= GetPhoneVerticalFraming();
		}
		framedOffset.y += GetUprightRevealLowerOffset();
		if (_phonePresentationTransition.TrySample(Time.unscaledTime, s_phoneZoomOwner, out float blend))
		{
			framedOffset = Vector3.Lerp(_phoneFramingStartOffset, framedOffset, blend);
		}
		handsContainer.CameraOffset = framedOffset;
	}

	private bool IsPurchasePhoneSprinting()
	{
		return PhoneZoomPolicy.SupportsSprintZoom(LaunchMode) &&
		       _ownerPlayer?.MovementContext != null && _ownerPlayer.IsSprintEnabled;
	}

	private void MaintainPurchasePhoneSprintZoom()
	{
		if (!_phoneZoomApplied || s_phoneZoomOwner != this ||
		    _finishNotified || _restoreStarted ||
		    !PhoneZoomPolicy.SupportsSprintZoom(LaunchMode))
		{
			return;
		}

		bool sprinting = IsPurchasePhoneSprinting();
		if (sprinting == _phoneZoomSprintSuppressed)
		{
			return;
		}

		if (!HasPhonePresentationOwnership() || !CameraManager.Exist ||
		    !ReferenceEquals(_phoneZoomCamera, CameraManager.Instance) || _phoneZoomCamera.Camera == null)
		{
			RestorePhoneZoom();
			return;
		}

		try
		{
			// Keep both directions on the original zoom-in clock. Rebase from
			// the currently visible presentation so a rapid sprint toggle does
			// not jump to the endpoint of an unfinished transition.
			if (!_phonePresentationTransition.TryRestart(Time.unscaledTime, s_phoneZoomOwner))
			{
				RestorePhoneZoom();
				return;
			}
			_phoneZoomStartFov = _phoneZoomCamera.Camera.fieldOfView;
			if (_ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer != null)
			{
				_phoneFramingStartOffset = _ownerPlayer.ProceduralWeaponAnimation.HandsContainer.CameraOffset;
			}
			_phoneZoomSprintSuppressed = sprinting;
			_phoneZoomTargetFov = sprinting ? s_phoneZoomOriginalFov : _phoneZoomRaisedFov;
			_phoneZoomFirstWritableFrame = Time.frameCount + 1;
			_phoneZoomCamera.SetFov(_phoneZoomStartFov, 0f, true);
			FireSupportPlugin.LogSource.LogInfo(
				$"TSC phone sprint zoom. mode={LaunchMode}, sprinting={sprinting}, fromFov={_phoneZoomStartFov:F1}, targetFov={_phoneZoomTargetFov:F1}.");
		}
		catch (Exception ex)
		{
			RestorePhoneZoom();
			FireSupportPlugin.LogSource.LogWarning($"TSC Uplink phone sprint zoom stopped. {ex}");
		}
	}

	private float GetUprightRevealLowerOffset()
	{
		if (_uprightRevealStartedAt < 0f)
		{
			return 0f;
		}

		float progress = (Time.unscaledTime - _uprightRevealStartedAt) / UprightRevealSeconds;
		if (progress >= 1f)
		{
			_uprightRevealStartedAt = -1f;
			return 0f;
		}

		float eased = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress));
		return Mathf.Lerp(UprightRevealLowerOffset, 0f, eased);
	}

	private static float GetPhoneVerticalFraming()
	{
		return Mathf.Clamp(PluginSettings.PhoneZoomVerticalFraming?.Value ?? 0.09f, -0.25f, 0.25f);
	}

	private static float GetPhoneHorizontalFraming()
	{
		return Mathf.Clamp(PluginSettings.PhoneZoomHorizontalFraming?.Value ?? -0.004f, -0.15f, 0.15f);
	}

	private static float GetPhoneZoomInSeconds()
	{
		return Mathf.Clamp(PluginSettings.PhoneZoomInSeconds?.Value ?? 0.75f, 0.25f, 1.5f);
	}

	private static float GetPhoneZoomOutSeconds()
	{
		return Mathf.Clamp(PluginSettings.PhoneZoomOutSeconds?.Value ?? 0.35f, 0.15f, 0.8f);
	}

	private void RestorePhoneZoom()
	{
		_uprightRevealStartedAt = -1f;
		_phonePresentationTransition.Cancel();
		_phoneZoomFirstWritableFrame = -1;
		_phoneZoomSprintSuppressed = false;
		if (!_phoneZoomApplied && !_phoneFramingApplied)
		{
			return;
		}

		bool restoreFov = _phoneZoomApplied;
		bool restoreFraming = _phoneFramingApplied;
		_phoneZoomApplied = false;
		_phoneFramingApplied = false;
		if (s_phoneZoomOwner != this)
		{
			return;
		}

		try
		{
			if (restoreFraming &&
			    _ownerPlayer?.ProceduralWeaponAnimation?.HandsContainer != null)
			{
				_ownerPlayer.ProceduralWeaponAnimation.HandsContainer.CameraOffset =
					s_phoneFramingOriginalOffset;
			}

			if (restoreFov && CameraManager.Exist && CameraManager.Instance != null &&
			    ReferenceEquals(_phoneZoomCamera, CameraManager.Instance))
			{
				float restoreSeconds = GetPhoneZoomOutSeconds();
				CameraManager.Instance.SetFov(s_phoneZoomOriginalFov, restoreSeconds, true);
				s_phoneZoomRestoreCamera = new WeakReference<CameraManager>(CameraManager.Instance);
				// Native SetFov uses scaled deltaTime and completes one frame
				// after the duration countdown, unlike the phone's UI clock.
				s_phoneZoomRestoreUntil = Time.time + restoreSeconds + Time.deltaTime;
				TscDiagnostics.LogPhone(
					$"TSC Uplink phone zoom restored. fov={s_phoneZoomOriginalFov:F1}.");
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC Uplink phone zoom restore failed. {ex}");
		}
		finally
		{
			s_phoneZoomOwner = null;
			_phoneZoomCamera = null;
		}
	}

	private void ShutdownPhoneScreen()
	{
		DetachPhonePointerInputNode();
		if (_phoneScreen == null)
		{
			return;
		}

		try
		{
			_phoneScreen.Shutdown();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone UI shutdown failed. {ex}");
		}

		Destroy(_phoneScreen);
		_phoneScreen = null;
	}

	private IEnumerator LogAnimatorStartup(WeaponPrefab weaponPrefab)
	{
		Renderer screenRenderer = FindScreenRenderer(weaponPrefab?.transform);
		float stop = Time.unscaledTime + StartupAnimatorLogSeconds;
		while (Time.unscaledTime <= stop)
		{
			TscDiagnostics.LogPhone($"TSC phone animator startup: {DescribeAnimatorState(PhoneAnimator, screenRenderer)}");
			yield return new WaitForSecondsRealtime(StartupAnimatorLogIntervalSeconds);
		}
	}

	private static int GetHandsLayer(Animator animator)
	{
		return animator != null && animator.layerCount > HandsLayer ? HandsLayer : 0;
	}

	private static bool IsIdleLoop(Animator animator)
	{
		if (animator == null)
		{
			return false;
		}

		AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(GetHandsLayer(animator));
		return info.IsName("Hands.Idle_Loop") || info.IsName("Idle_Loop");
	}

	private static bool IsAuthorizationOutroState(AnimatorStateInfo info)
	{
		return info.IsName("Outro Success") || info.IsName("Hands.Outro Success") ||
		       info.IsName("Outro Fail") || info.IsName("Hands.Outro Fail");
	}

	private static string DescribeAnimatorState(Animator animator, Renderer screenRenderer)
	{
		if (animator == null)
		{
			return "animator=<null>";
		}

		int layer = GetHandsLayer(animator);
		AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(layer);
		Vector3 phonePosition = animator.transform.position;
		Vector3 screenCenter = screenRenderer == null ? Vector3.zero : screenRenderer.bounds.center;
		return
			$"layer={layer}, fullHash={info.fullPathHash}, shortHash={info.shortNameHash}, " +
			$"Hands.Spawn={info.IsName("Hands.Spawn")}, Spawn={info.IsName("Spawn")}, " +
			$"Hands.Equip={info.IsName("Hands.Equip")}, Equip={info.IsName("Equip")}, " +
			$"Hands.Idle_Loop={info.IsName("Hands.Idle_Loop")}, Idle_Loop={info.IsName("Idle_Loop")}, " +
			$"normalizedTime={info.normalizedTime:F3}, layerWeight={animator.GetLayerWeight(layer):F3}, " +
			$"phonePos=({phonePosition.x:F3},{phonePosition.y:F3},{phonePosition.z:F3}), " +
			$"screenCenter={(screenRenderer == null ? "<null>" : $"({screenCenter.x:F3},{screenCenter.y:F3},{screenCenter.z:F3})")}";
	}

	private static Renderer FindScreenRenderer(Transform root)
	{
		Transform screen = FindChildByName(root, "Screen");
		return screen == null ? null : screen.GetComponent<Renderer>();
	}

	private static Transform FindChildByName(Transform root, string name)
	{
		if (root == null)
		{
			return null;
		}

		foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
		{
			if (child.name == name)
			{
				return child;
			}
		}

		return null;
	}

	private static string DescribeItem(Item item)
	{
		if (item == null)
		{
			return "item=<null>";
		}

		try
		{
			string parentId = item.Template?.ParentId?.ToString() ?? "<null>";
			string prefabPath = item.Prefab.FileName ?? item.Template?.Prefab.FileName ?? "<null>";
			string usePrefabPath = item.UsePrefab.FileName ?? item.Template?.UsePrefab.FileName ?? "<null>";

			return
				$"item={item.Id}, tpl={item.StringTemplateId}, parent={parentId}, type={item.GetType().FullName}, prefab={prefabPath}, usePrefab={usePrefabPath}";
		}
		catch (Exception ex)
		{
			return $"itemDiagnosticsFailed={ex.GetType().Name}:{ex.Message}";
		}
	}

	private void OnDisable()
	{
		StopUprightPhoneGripFollow();
		_phonePointerNeedsModifierRelease = true;
		DetachPhonePointerInputNode();
		_phonePointerMouseOwned = false;
		bool hasScopedPresentationState =
			_uprightPhoneRenderers.Count > 0 ||
			_uprightHandRenderers.Count > 0 ||
			_uprightPresentationRevealScheduled ||
			_uprightRendererRestoreDeferred ||
			_uprightPhoneRestoreAfterFrame >= 0 ||
			_uprightAnimatorCullingCaptured ||
			_uprightAnimatorSpeedCaptured ||
			_uprightFallbackCameraOffsetActive ||
			_beforeRenderHooked ||
			_rightArmHideActive ||
			_phoneFramingApplied ||
			_phoneZoomApplied ||
			_phoneAnimatorSpeedCustomized;
		if (!hasScopedPresentationState)
		{
			return;
		}

		// Pooled usable-item controllers may be disabled without receiving
		// OnDestroy. Release every scoped override while the object is not
		// renderable so a later pool reuse cannot inherit an invisible phone.
		RestoreUprightPresentationRenderers("controller disabled during deferred cleanup");
		RestoreUprightFallbackCameraOffset();
		RestorePhoneZoom();
		RestoreRightArmAfterDeployHold();
		ResetPhoneAnimatorSpeed("controller disabled");
	}

	private void OnDestroy()
	{
		StopUprightPhoneGripFollow();
		DetachPhonePointerInputNode();
		_phonePointerMouseOwned = false;
		if (!_finishNotified &&
		    LaunchMode != UavPhoneLaunchMode.InternalUavActivation)
		{
			_authorizationSessionActive = false;
			_authorizationInputLocked = true;
			_restoreStarted = true;
			NotifyAuthorizationFinished(success: false);
		}

		RestoreUprightPresentationRenderers("controller destroy");
		RestoreUprightFallbackCameraOffset();
		_uprightRevealStartedAt = -1f;
		RestorePhoneZoom();
		RestoreRightArmAfterDeployHold();
		ResetPhoneAnimatorSpeed("controller destroy");
		ShutdownPhoneScreen();
	}

	private System.Collections.IEnumerator PlayTapAudioAfter(float delay)
	{
		yield return new WaitForSecondsRealtime(delay);

		if (_tapAudioSource?.clip == null)
		{
			yield break;
		}

		try
		{
			_tapAudioSource.PlayOneShot(_tapAudioSource.clip);
		}
		catch (System.Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"UAV activation device tap audio failed. {ex}");
		}
	}
}
