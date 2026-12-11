using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.UI;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public readonly struct UavPhoneScreenContext
{
	public UavPhoneScreenContext(int costRoubles, int balanceRoubles, int durationSeconds)
		: this(ESupportType.Uav, costRoubles, balanceRoubles, durationSeconds)
	{
	}

	public UavPhoneScreenContext(ESupportType supportType, int costRoubles, int balanceRoubles, int durationSeconds)
		: this(
			supportType,
			costRoubles,
			balanceRoubles,
			durationSeconds,
			FireSupportPayment.GetActivePaymentCurrency(supportType))
	{
	}

	public UavPhoneScreenContext(
		ESupportType supportType,
		int cost,
		int balance,
		int durationSeconds,
		PaymentCurrency currency)
	{
		SupportType = supportType;
		Cost = cost;
		Balance = balance;
		DurationSeconds = durationSeconds;
		Currency = currency;
	}

	public ESupportType SupportType { get; }
	public int Cost { get; }
	public int Balance { get; }
	public int DurationSeconds { get; }
	public PaymentCurrency Currency { get; }
	public int CostRoubles => Cost;
	public int BalanceRoubles => Balance;
}

public sealed partial class UavPhoneScreenRenderer : MonoBehaviour
{
	private const int RenderLayer = 31;

	/// <summary>The screen wear layer (assets/content/ui/phone): dust, finger smudges and fine scratches on the glass.</summary>
	internal const string ScreenWearRelativePath = "screen/screen_wear.png";

	/// <summary>How strongly the wear layer shows by default (the "Screen dust and smudges" setting, 0 to 1).</summary>
	internal const float DefaultScreenWear = 0.75f;

	/// <summary>The wear layer's canvas is drawn after the screen's own (-100): over the whole picture, the UI and its fades.</summary>
	private const int ScreenWearSortingOrder = -50;
	private const int LongSide = 1024;
	private const int MinSide = 256;
	private const string PhoneAssetRoot = "assets/content/ui/phone";
	private const int RadarHudTextureWidth = 432;
	private const int RadarHudTextureHeight = 768;
	private const float RadarHudPlotX = 28f;
	private const float RadarHudPlotTop = 170f;
	private const float RadarHudPlotSize = 376f;
	private const float RadarHudDisplayScale = 0.5f;
	private const float RadarHudMargin = 24f;
	private const string SwipeArrowRelativePath = "animations/swipe_up/swipe_arrow_sprite.png";
	private const float UavRadarTextRefreshSeconds = 0.1f;

	private static Sprite s_whiteSprite;
	private static readonly Dictionary<string, Sprite> s_overlaySprites = new();
	private static readonly HashSet<string> s_missingPhoneSprites = new();
	private static string s_pluginDirectory;

	private int _texWidth = 432;
	private int _texHeight = 768;
	private float _canvasRotation = 90f;
	private UavPhoneScreenContext _context;

	private Camera _camera;
	private Canvas _canvas;
	private Canvas _hudOutputCanvas;
	private RawImage _hudOutputImage;
	private RenderTexture _renderTexture;
	private Renderer _screenRenderer;
	private Transform _rendererRoot;
	private Material _previousScreenMaterial;
	private Material[] _previousScreenMaterials;
	private Material _screenMaterial;
	private Canvas _wearCanvas;
	private RawImage _wearImage;
	private Texture _previousMainTex;
	private Vector2 _previousTextureScale = Vector2.one;
	private Vector2 _previousTextureOffset = Vector2.zero;
	private bool _texTransformApplied;
	private bool _forceOpaqueDebug;
	private bool _previousScreenRendererEnabled = true;
	private UnityEngine.Rendering.ShadowCastingMode _previousShadowCastingMode;
	private bool _previousReceiveShadows;
	private UnityEngine.Rendering.LightProbeUsage _previousLightProbeUsage;
	private UnityEngine.Rendering.ReflectionProbeUsage _previousReflectionProbeUsage;
	private bool _rendererPresentationCaptured;
	private bool _shutdown;
	private bool _radarHudMode;
	private bool _radarHudPositionSubscribed;
	private Coroutine _stateFadeCoroutine;
	private GameObject _opaqueScreenObject;
	private Mesh _opaqueScreenMesh;
	private MeshRenderer _opaqueScreenRenderer;
	private MeshFilter _opaqueScreenMeshFilter;
	private GameObject _opaqueBackplateObject;
	private Mesh _opaqueBackplateMesh;
	private MeshRenderer _opaqueBackplateRenderer;
	private MeshFilter _opaqueBackplateMeshFilter;
	private Material _opaqueBackplateMaterial;
	private Texture2D _opaqueBackplateTexture;
	private readonly List<Renderer> _debugDisabledRenderers = new();
	private readonly List<bool> _debugDisabledRendererStates = new();
	private Font _font;
	private TerraGroupPhoneState _currentState = TerraGroupPhoneState.Home;
	private bool _settingsSubscribed;

	private CanvasGroup _homeGroup;
	private CanvasGroup _tacticalServicesGroup;
	private CanvasGroup _serviceCategoryGroup;
	private CanvasGroup _requestGroup;
	private CanvasGroup _rotateGroup;
	private CanvasGroup _confirmPaymentGroup;
	private CanvasGroup _authorizingGroup;
	private CanvasGroup _authorizedGroup;
	private CanvasGroup _deniedGroup;
	private CanvasGroup _deployGroup;
	private CanvasGroup _deployBootGroup;
	private CanvasGroup _uavRadarGroup;
	private CanvasGroup _dangerCloseWarningGroup;
	private int _deploySelectionIndex;
	private Text _deniedReasonText;
	private Text _deniedDetailText;
	private RectTransform _uavRadarPlot;
	private RectTransform _uavRadarSweepTransform;
	private Image _uavRadarScanProgressImage;
	private Text _uavRadarStatusText;
	private Text _uavRadarRemainingText;
	private Text _uavRadarRangeText;
	private Text _uavRadarContactsText;
	private Text _uavRadarNextScanText;
	private readonly List<UavReconOverlay.ReconContactSnapshot> _uavRadarContactSnapshots = new(32);
	private readonly List<Image> _uavRadarBlips = new(32);
	private float _uavRadarPlotRadius;
	private float _uavRadarUiScale = 1f;
	private float _uavRadarNextTextRefreshAt;
	private int _uavRadarLastRemainingSeconds = int.MinValue;
	private int _uavRadarLastRangeMeters = int.MinValue;
	private int _uavRadarLastContactCount = int.MinValue;
	private int _uavRadarLastNextScanTenths = int.MinValue;
	private Text _dangerCloseEtaText;
	private int _dangerCloseLastEtaSeconds = int.MinValue;

	public void Initialize(
		Renderer screenRenderer,
		Rect uvRect,
		float canvasRotation,
		UavPhoneScreenContext context,
		Transform rendererRoot = null)
	{
		_screenRenderer = screenRenderer;
		_rendererRoot = rendererRoot ?? screenRenderer?.transform.root;
		_canvasRotation = canvasRotation;
		_context = context;
		_font = Resources.GetBuiltinResource<Font>("Arial.ttf");
		_forceOpaqueDebug = PluginSettings.PhoneForceOpaqueLcdDebug?.Value ?? false;

		(_texWidth, _texHeight) = ComputeRTDimensions(screenRenderer, canvasRotation);
		SubscribeSettingChanges();

		BuildRenderTextureCamera();
		BuildCanvas();
		BuildHomeScreen();
		BuildTacticalServicesScreen();
		BuildServiceCategoryScreen();
		BuildRequestScreen();
		BuildRotateToConfirmScreen();
		BuildConfirmPaymentPortraitScreen();
		BuildAuthorizingScreen();
		BuildAuthorizedScreen();
		BuildDeniedScreen();
		BuildDeploySelectScreen();
		BuildDeployBootScreen();
		BuildUavRadarLiveScreen();
		BuildDangerCloseWarningScreen();
		BuildScreenWear();
		BindRenderTexture(uvRect);
		if (TscDiagnostics.VerboseLcd)
		{
			StartCoroutine(LogRenderTextureAlpha(_renderTexture));
		}

		ShowState(TerraGroupPhoneState.Home);
		FireSupportPlugin.LogSource.LogInfo("TSC Uplink UI started.");
	}

	internal void InitializeRadarHud(UavRadarHudPosition position)
	{
		if (_canvas != null || _renderTexture != null)
		{
			throw new InvalidOperationException("TSC radar HUD renderer was already initialized.");
		}

		_radarHudMode = true;
		_texWidth = RadarHudTextureWidth;
		_texHeight = RadarHudTextureHeight;
		_canvasRotation = 0f;
		_font = Resources.GetBuiltinResource<Font>("Arial.ttf");

		BuildRenderTextureCamera();
		BuildCanvas();
		BuildUavRadarLiveScreen();
		BuildRadarHudOutput(position);
		SubscribeRadarHudPosition();
		ShowState(TerraGroupPhoneState.UavRadarLive);
		FireSupportPlugin.LogSource.LogInfo(
			$"TSC scanner-only UAV radar HUD started. position={position}.");
	}

	public void Rebuild(UavPhoneScreenContext context, TerraGroupPhoneState state)
	{
		_context = context;
		if (_canvas == null)
		{
			return;
		}

		StopSwipeAnimation();
		if (_stateFadeCoroutine != null)
		{
			StopCoroutine(_stateFadeCoroutine);
			_stateFadeCoroutine = null;
		}
		ResetNativeScreens();
		ResetUavRadarUiReferences();
		for (int i = _canvas.transform.childCount - 1; i >= 0; i--)
		{
			_canvas.transform.GetChild(i).gameObject.SetActive(false);
			Destroy(_canvas.transform.GetChild(i).gameObject);
		}

		BuildHomeScreen();
		BuildTacticalServicesScreen();
		BuildServiceCategoryScreen();
		BuildRequestScreen();
		BuildRotateToConfirmScreen();
		BuildConfirmPaymentPortraitScreen();
		BuildAuthorizingScreen();
		BuildAuthorizedScreen();
		BuildDeniedScreen();
		BuildDeploySelectScreen();
		BuildDeployBootScreen();
		BuildUavRadarLiveScreen();
		BuildDangerCloseWarningScreen();
		ShowState(state);
	}

	public void ShowState(TerraGroupPhoneState state)
	{
		ResetPhonePointer();
		if (_stateFadeCoroutine != null)
		{
			StopCoroutine(_stateFadeCoroutine);
			_stateFadeCoroutine = null;
		}

		_currentState = state;
		SetScreenState(GetGroupForState(state));
		HandleVisibleState(state);
	}

	public void FadeToState(TerraGroupPhoneState state, float durationSeconds)
	{
		ResetPhonePointer();
		RefreshNativeState(state);
		if (_canvas == null || durationSeconds <= 0f || GetGroupForState(state) == GetGroupForState(_currentState))
		{
			ShowState(state);
			return;
		}

		if (_stateFadeCoroutine != null)
		{
			StopCoroutine(_stateFadeCoroutine);
		}

		_stateFadeCoroutine = StartCoroutine(FadeToStateCoroutine(state, durationSeconds));
	}

	public void ShowAuthorizing()
	{
		ShowState(TerraGroupPhoneState.Authorizing);
	}

	public void ShowAuthorized()
	{
		ShowState(TerraGroupPhoneState.Authorized);
	}

	public void ShowDenied()
	{
		ShowState(TerraGroupPhoneState.Denied);
	}

	private void Update()
	{
		UpdateNativeScreen();
		if (_currentState == TerraGroupPhoneState.UavRadarLive &&
		    _uavRadarGroup != null)
		{
			UpdateUavRadarLiveScreen();
			return;
		}

		if (_currentState == TerraGroupPhoneState.DangerCloseWarning &&
		    _dangerCloseWarningGroup != null)
		{
			UpdateDangerCloseWarningScreen();
		}
	}

	public void Shutdown()
	{
		if (_shutdown)
		{
			return;
		}

		_shutdown = true;
		UnsubscribeSettingChanges();
		if (PluginSettings.PhoneScreenWear != null)
		{
			PluginSettings.PhoneScreenWear.SettingChanged -= OnScreenWearChanged;
		}
		UnsubscribeRadarHudPosition();
		StopSwipeAnimation();
		if (_stateFadeCoroutine != null)
		{
			StopCoroutine(_stateFadeCoroutine);
			_stateFadeCoroutine = null;
		}
		ResetNativeScreens();

		RestoreDebugDisabledRenderers();
		DestroyOpaqueScreenPlane();

		if (_screenRenderer != null && _rendererPresentationCaptured)
		{
			_screenRenderer.enabled = _previousScreenRendererEnabled;
			_screenRenderer.shadowCastingMode = _previousShadowCastingMode;
			_screenRenderer.receiveShadows = _previousReceiveShadows;
			_screenRenderer.lightProbeUsage = _previousLightProbeUsage;
			_screenRenderer.reflectionProbeUsage = _previousReflectionProbeUsage;

			try
			{
				if (_previousScreenMaterial != null)
				{
					if (_previousScreenMaterials is { Length: > 0 })
					{
						_screenRenderer.materials = _previousScreenMaterials;
					}
					else
					{
						_screenRenderer.material = _previousScreenMaterial;
					}
				}
				else
				{
					Material material = _screenRenderer.material;
					if (_previousMainTex != null)
					{
						material.mainTexture = _previousMainTex;
					}

					if (_texTransformApplied)
					{
						material.mainTextureScale = _previousTextureScale;
						material.mainTextureOffset = _previousTextureOffset;
					}
				}
			}
			catch
			{
			}
		}

		if (_screenMaterial != null)
		{
			Destroy(_screenMaterial);
			_screenMaterial = null;
		}

		if (_hudOutputImage != null)
		{
			_hudOutputImage.texture = null;
			_hudOutputImage = null;
		}

		if (_hudOutputCanvas != null)
		{
			Destroy(_hudOutputCanvas.gameObject);
			_hudOutputCanvas = null;
		}

		if (_canvas != null)
		{
			Destroy(_canvas.gameObject);
			_canvas = null;
		}

		if (_wearCanvas != null)
		{
			Destroy(_wearCanvas.gameObject);
			_wearCanvas = null;
			_wearImage = null;
		}

		if (_camera != null)
		{
			_camera.targetTexture = null;
			Destroy(_camera.gameObject);
			_camera = null;
		}

		if (_renderTexture != null)
		{
			_renderTexture.Release();
			Destroy(_renderTexture);
			_renderTexture = null;
		}

		_screenRenderer = null;
		_rendererRoot = null;
		_previousScreenMaterial = null;
		_previousScreenMaterials = null;
		ResetUavRadarUiReferences();
	}

	private void OnDestroy()
	{
		Shutdown();
	}

	public static Renderer FindBestScreenRenderer(Transform root, string context, bool logCandidates = true)
	{
		if (root == null)
		{
			FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone LCD renderer scan skipped for {context}: root was null.");
			return null;
		}

		Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
		if (logCandidates)
		{
			TscDiagnostics.LogLcd(
				$"TerraGroup phone LCD renderer scan started. context={context}, root='{root.name}', rendererCount={renderers.Length}.");
		}

		Renderer bestRenderer = null;
		int bestScore = int.MinValue;
		for (int i = 0; i < renderers.Length; i++)
		{
			Renderer renderer = renderers[i];
			int score = ScoreLcdRenderer(renderer, root);
			if (logCandidates)
			{
				LogRendererCandidate(root, renderer, i, score, context);
			}

			if (bestRenderer == null || score > bestScore)
			{
				bestRenderer = renderer;
				bestScore = score;
			}
		}

		if (bestRenderer == null)
		{
			FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone LCD renderer scan found no renderer. context={context}");
			return null;
		}

		Material selectedMaterial = bestRenderer.sharedMaterial;
		TscDiagnostics.LogLcd(
			$"TerraGroup phone LCD renderer selected. context={context}, renderer='{GetTransformPath(bestRenderer.transform, root)}', material='{selectedMaterial?.name ?? "<null>"}', shader='{selectedMaterial?.shader?.name ?? "<null>"}', renderQueue={selectedMaterial?.renderQueue.ToString() ?? "<null>"}, score={bestScore}.");
		return bestRenderer;
	}

	private static int ScoreLcdRenderer(Renderer renderer, Transform root)
	{
		if (renderer == null)
		{
			return int.MinValue;
		}

		string path = GetTransformPath(renderer.transform, root).ToLowerInvariant();
		string materialSummary = GetMaterialSummary(renderer.sharedMaterials).ToLowerInvariant();
		int score = 0;

		if (path.Contains("screen"))
		{
			score += 120;
		}

		if (path.Contains("lcd") || path.Contains("display") || path.Contains("monitor") || path.Contains("panel"))
		{
			score += 80;
		}

		if (materialSummary.Contains("screen") || materialSummary.Contains("lcd") || materialSummary.Contains("display"))
		{
			score += 60;
		}

		if (path.Contains("glass") || path.Contains("cover") || path.Contains("lens") ||
		    materialSummary.Contains("glass") || materialSummary.Contains("transparent") || materialSummary.Contains("fade"))
		{
			score -= 120;
		}

		Mesh mesh = GetRendererMesh(renderer);
		if (mesh != null)
		{
			Vector3 size = mesh.bounds.size;
			float[] dimensions = { Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z) };
			Array.Sort(dimensions);
			float thin = dimensions[0];
			float medium = dimensions[1];
			float large = dimensions[2];
			if (large > 0.0001f && medium > 0.0001f)
			{
				float aspect = large / medium;
				float thinness = thin / large;
				if (thinness < 0.12f)
				{
					score += 35;
				}

				if (aspect >= 1.15f && aspect <= 3.4f)
				{
					score += 25;
				}

				score += Mathf.Clamp(Mathf.RoundToInt(large * medium * 250f), 0, 40);
			}
		}

		return score;
	}

	private static void LogRendererCandidate(Transform root, Renderer renderer, int index, int score, string context)
	{
		if (renderer == null)
		{
			return;
		}

		Mesh mesh = GetRendererMesh(renderer);
		Vector3 localSize = mesh == null ? Vector3.zero : mesh.bounds.size;
		Vector3 worldSize = renderer.bounds.size;
		TscDiagnostics.LogLcd(
			$"TSC phone renderer[{index}] context={context} path='{GetTransformPath(renderer.transform, root)}', type={renderer.GetType().Name}, enabled={renderer.enabled}, localBounds=({localSize.x:F4},{localSize.y:F4},{localSize.z:F4}), worldBounds=({worldSize.x:F4},{worldSize.y:F4},{worldSize.z:F4}), materials=[{GetMaterialSummary(renderer.sharedMaterials)}], score={score}.");
	}

	public static Rect CaptureScreenUVRect(Renderer renderer)
	{
		if (renderer == null)
		{
			return new Rect(0f, 0f, 1f, 1f);
		}

		Mesh mesh = null;
		MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
		if (meshFilter != null)
		{
			mesh = meshFilter.sharedMesh;
		}
		else if (renderer is SkinnedMeshRenderer skinnedMeshRenderer)
		{
			mesh = skinnedMeshRenderer.sharedMesh;
		}

		if (mesh?.uv == null || mesh.uv.Length == 0)
		{
			return new Rect(0f, 0f, 1f, 1f);
		}

		Vector2[] uvs = mesh.uv;
		float u0 = uvs[0].x;
		float u1 = uvs[0].x;
		float v0 = uvs[0].y;
		float v1 = uvs[0].y;

		for (int i = 1; i < uvs.Length; i++)
		{
			u0 = Mathf.Min(u0, uvs[i].x);
			u1 = Mathf.Max(u1, uvs[i].x);
			v0 = Mathf.Min(v0, uvs[i].y);
			v1 = Mathf.Max(v1, uvs[i].y);
		}

		Rect rect = Rect.MinMaxRect(u0, v0, u1, v1);
		TscDiagnostics.LogLcd($"TSC phone screen UV rect: u({u0:F3}-{u1:F3}) v({v0:F3}-{v1:F3})");
		return rect;
	}

	private void BuildRenderTextureCamera()
	{
		_renderTexture = new RenderTexture(_texWidth, _texHeight, 16, RenderTextureFormat.ARGB32)
		{
			name = "TSC.PhoneRT",
			useMipMap = false,
			autoGenerateMips = false,
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp,
			antiAliasing = 1
		};
		_renderTexture.Create();
		TscDiagnostics.LogLcd(
			$"TSC phone render texture created: {_texWidth}x{_texHeight}, format={_renderTexture.format}, mipChain=false, wrap=Clamp, filter=Bilinear, alphaBackground=1.");

		GameObject cameraObject = new("TSC Phone Camera");
		cameraObject.transform.SetParent(transform, false);
		DontDestroyOnLoad(cameraObject);

		_camera = cameraObject.AddComponent<Camera>();
		_camera.orthographic = true;
		_camera.orthographicSize = _texHeight / 2f;
		_camera.aspect = (float)_texWidth / _texHeight;
		_camera.clearFlags = CameraClearFlags.SolidColor;
		_camera.backgroundColor = PhoneScreenBackground();
		_camera.cullingMask = 1 << RenderLayer;
		_camera.targetTexture = _renderTexture;
		_camera.depth = -100;
		_camera.allowHDR = false;
		_camera.allowMSAA = false;
	}

	private void BuildCanvas()
	{
		GameObject canvasObject = new("TSC Phone Canvas");
		canvasObject.transform.SetParent(transform, false);
		canvasObject.layer = RenderLayer;

		_canvas = canvasObject.AddComponent<Canvas>();
		_canvas.renderMode = RenderMode.ScreenSpaceCamera;
		_canvas.worldCamera = _camera;
		_canvas.planeDistance = 1f;
		_canvas.sortingOrder = -100;

		CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
		scaler.referencePixelsPerUnit = 100f;
	}

	/// <summary>
	/// The screen wear layer: a canvas of its own in front of the screen's canvas (a rebuild of the screens leaves it),
	/// drawn by the same camera into the screen's picture, so the marks are on the glass of the phone and of the wrist
	/// tablet alike, whatever the UI shows or how it turns. It covers the picture at one texel to one pixel (cropped,
	/// never stretched), takes no clicks, and shows as strongly as the setting says. Cosmetic: without its picture the
	/// screen is clean.
	/// </summary>
	private void BuildScreenWear()
	{
		try
		{
			Sprite sprite = LoadOverlaySprite(ScreenWearRelativePath);
			if (sprite == null || sprite.texture == null)
			{
				return;
			}

			GameObject wearObject = new("TSC Phone Screen Wear");
			wearObject.transform.SetParent(transform, false);
			wearObject.layer = RenderLayer;
			_wearCanvas = wearObject.AddComponent<Canvas>();
			_wearCanvas.renderMode = RenderMode.ScreenSpaceCamera;
			_wearCanvas.worldCamera = _camera;
			_wearCanvas.planeDistance = 0.5f;
			_wearCanvas.sortingOrder = ScreenWearSortingOrder;
			CanvasScaler scaler = wearObject.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
			scaler.referencePixelsPerUnit = 100f;

			GameObject imageObject = new("dust and smudges");
			imageObject.layer = RenderLayer;
			imageObject.transform.SetParent(wearObject.transform, false);
			RectTransform rect = imageObject.AddComponent<RectTransform>();
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = Vector2.zero;
			rect.offsetMax = Vector2.zero;
			_wearImage = imageObject.AddComponent<RawImage>();
			_wearImage.texture = sprite.texture;
			_wearImage.raycastTarget = false;
			_wearImage.uvRect = new Rect(0f, 0f, Mathf.Min(1f, (float)_texWidth / sprite.texture.width),
				Mathf.Min(1f, (float)_texHeight / sprite.texture.height));
			ApplyScreenWear();
			if (PluginSettings.PhoneScreenWear != null)
			{
				PluginSettings.PhoneScreenWear.SettingChanged += OnScreenWearChanged;
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TSC phone screen wear layer skipped: {ex.Message}");
		}
	}

	private void OnScreenWearChanged(object sender, EventArgs args) => ApplyScreenWear();

	/// <summary>The wear layer as strong as the setting says; at 0 it is not drawn.</summary>
	private void ApplyScreenWear()
	{
		if (_wearImage == null)
		{
			return;
		}

		float strength = Mathf.Clamp01(PluginSettings.PhoneScreenWear?.Value ?? DefaultScreenWear);
		_wearImage.color = new Color(1f, 1f, 1f, strength);
		_wearImage.enabled = strength > 0.001f;
	}

	private void BuildRadarHudOutput(UavRadarHudPosition position)
	{
		GameObject outputObject = new("TSC UAV Radar HUD Canvas");
		outputObject.transform.SetParent(transform, false);
		outputObject.layer = 0;

		_hudOutputCanvas = outputObject.AddComponent<Canvas>();
		_hudOutputCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
		_hudOutputCanvas.sortingOrder = 3000;

		CanvasScaler scaler = outputObject.AddComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		scaler.referenceResolution = new Vector2(1920f, 1080f);
		scaler.matchWidthOrHeight = 0.5f;

		GameObject imageObject = new("TSC UAV Radar HUD Image");
		imageObject.transform.SetParent(outputObject.transform, false);
		imageObject.layer = 0;
		RectTransform imageTransform = imageObject.AddComponent<RectTransform>();
		imageTransform.sizeDelta =
			Vector2.one * (RadarHudPlotSize * RadarHudDisplayScale);

		_hudOutputImage = imageObject.AddComponent<RawImage>();
		_hudOutputImage.texture = _renderTexture;
		_hudOutputImage.uvRect = new Rect(
			RadarHudPlotX / RadarHudTextureWidth,
			(RadarHudTextureHeight - RadarHudPlotTop - RadarHudPlotSize) /
			RadarHudTextureHeight,
			RadarHudPlotSize / RadarHudTextureWidth,
			RadarHudPlotSize / RadarHudTextureHeight);
		_hudOutputImage.color = Color.white;
		_hudOutputImage.raycastTarget = false;
		ApplyRadarHudPosition(position);
	}

	private void ApplyRadarHudPosition(UavRadarHudPosition position)
	{
		RectTransform imageTransform = _hudOutputImage?.rectTransform;
		if (imageTransform == null)
		{
			return;
		}

		Vector2 anchor;
		Vector2 pivot;
		Vector2 offset;
		switch (position)
		{
			case UavRadarHudPosition.TopLeft:
				anchor = new Vector2(0f, 1f);
				pivot = new Vector2(0f, 1f);
				offset = new Vector2(RadarHudMargin, -RadarHudMargin);
				break;
			case UavRadarHudPosition.TopRight:
				anchor = new Vector2(1f, 1f);
				pivot = new Vector2(1f, 1f);
				offset = new Vector2(-RadarHudMargin, -RadarHudMargin);
				break;
			case UavRadarHudPosition.BottomLeft:
				anchor = new Vector2(0f, 0f);
				pivot = new Vector2(0f, 0f);
				offset = new Vector2(RadarHudMargin, RadarHudMargin);
				break;
			case UavRadarHudPosition.BottomRight:
			default:
				anchor = new Vector2(1f, 0f);
				pivot = new Vector2(1f, 0f);
				offset = new Vector2(-RadarHudMargin, RadarHudMargin);
				break;
		}

		imageTransform.anchorMin = anchor;
		imageTransform.anchorMax = anchor;
		imageTransform.pivot = pivot;
		imageTransform.anchoredPosition = offset;
	}

	private void SubscribeRadarHudPosition()
	{
		if (_radarHudPositionSubscribed ||
		    PluginSettings.RadarHudPosition == null)
		{
			return;
		}

		PluginSettings.RadarHudPosition.SettingChanged += OnRadarHudPositionChanged;
		_radarHudPositionSubscribed = true;
	}

	private void UnsubscribeRadarHudPosition()
	{
		if (!_radarHudPositionSubscribed)
		{
			return;
		}

		if (PluginSettings.RadarHudPosition != null)
		{
			PluginSettings.RadarHudPosition.SettingChanged -= OnRadarHudPositionChanged;
		}

		_radarHudPositionSubscribed = false;
	}

	private void OnRadarHudPositionChanged(object sender, EventArgs args)
	{
		UavRadarHudPosition position =
			PluginSettings.RadarHudPosition?.Value ??
			UavRadarHudPosition.BottomRight;
		ApplyRadarHudPosition(position);
		TscDiagnostics.LogPhone(
			$"TSC scanner-only UAV radar HUD moved. position={position}.");
	}

	private IEnumerator LogRenderTextureAlpha(RenderTexture target)
	{
		yield return new WaitForEndOfFrame();

		if (target == null)
		{
			yield break;
		}

		RenderTexture previous = RenderTexture.active;
		Texture2D sample = null;
		try
		{
			RenderTexture.active = target;
			sample = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
			sample.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
			sample.Apply(updateMipmaps: false, makeNoLongerReadable: false);

			Color32[] pixels = sample.GetPixels32();
			byte minAlpha = byte.MaxValue;
			byte maxAlpha = byte.MinValue;
			int nonOpaque = 0;
			for (int i = 0; i < pixels.Length; i++)
			{
				byte alpha = pixels[i].a;
				minAlpha = Math.Min(minAlpha, alpha);
				maxAlpha = Math.Max(maxAlpha, alpha);
				if (alpha != byte.MaxValue)
				{
					nonOpaque++;
				}
			}

			TscDiagnostics.LogLcd(
				$"Phone RT alpha: min={minAlpha}, max={maxAlpha}, nonOpaque={nonOpaque}/{pixels.Length}");
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"Phone RT alpha diagnostic failed. {ex}");
		}
		finally
		{
			RenderTexture.active = previous;
			if (sample != null)
			{
				Destroy(sample);
			}
		}
	}

	private void BindRenderTexture(Rect uvRect)
	{
		if (_screenRenderer == null)
		{
			return;
		}

		_previousScreenMaterials = _screenRenderer.materials;
		_previousScreenMaterial = _previousScreenMaterials is { Length: > 0 }
			? _previousScreenMaterials[0]
			: _screenRenderer.material;
		_previousMainTex = _previousScreenMaterial.mainTexture;
		_previousTextureScale = _previousScreenMaterial.mainTextureScale;
		_previousTextureOffset = _previousScreenMaterial.mainTextureOffset;
		_previousScreenRendererEnabled = _screenRenderer.enabled;
		_previousShadowCastingMode = _screenRenderer.shadowCastingMode;
		_previousReceiveShadows = _screenRenderer.receiveShadows;
		_previousLightProbeUsage = _screenRenderer.lightProbeUsage;
		_previousReflectionProbeUsage = _screenRenderer.reflectionProbeUsage;
		_rendererPresentationCaptured = true;

		_screenMaterial = CreateOpaqueLcdMaterial(_renderTexture, _forceOpaqueDebug);

		Material material = _screenMaterial;
		material.mainTexture = _renderTexture;
		if (uvRect.width > 0.001f && uvRect.height > 0.001f &&
		    !(Mathf.Approximately(uvRect.width, 1f) &&
		      Mathf.Approximately(uvRect.height, 1f) &&
		      Mathf.Approximately(uvRect.x, 0f) &&
		      Mathf.Approximately(uvRect.y, 0f)))
		{
			material.mainTextureScale = new Vector2(1f / uvRect.width, 1f / uvRect.height);
			material.mainTextureOffset = new Vector2(-uvRect.x / uvRect.width, -uvRect.y / uvRect.height);
			_texTransformApplied = true;
		}

		bool usingOpaquePlane = TryCreateOpaqueScreenPlane();

		_screenRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		_screenRenderer.receiveShadows = false;
		_screenRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
		_screenRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

		Material[] replacementMaterials = new Material[Mathf.Max(1, _previousScreenMaterials?.Length ?? 1)];
		for (int i = 0; i < replacementMaterials.Length; i++)
		{
			replacementMaterials[i] = material;
		}

		if (usingOpaquePlane)
		{
			TscDiagnostics.LogLcd(
				$"TerraGroup phone LCD material bound to runtime opaque plane. selectedRenderer='{GetTransformPath(_screenRenderer.transform, _rendererRoot)}', selectedMaterial='{_previousScreenMaterial?.name ?? "<null>"}', shader='{_screenMaterial.shader?.name ?? "<null>"}', renderQueue={_screenMaterial.renderQueue}, texture={_renderTexture.width}x{_renderTexture.height}, alphaForcedOpaque=true, forceDebug={_forceOpaqueDebug}.");
		}
		else
		{
			_screenRenderer.materials = replacementMaterials;
			TscDiagnostics.LogLcd(
				$"TerraGroup phone LCD material replaced original renderer slots. selectedRenderer='{GetTransformPath(_screenRenderer.transform, _rendererRoot)}', selectedMaterial='{_previousScreenMaterial?.name ?? "<null>"}', shader='{_screenMaterial.shader?.name ?? "<null>"}', renderQueue={_screenMaterial.renderQueue}, texture={_renderTexture.width}x{_renderTexture.height}, materialSlots={replacementMaterials.Length}, alphaForcedOpaque=true, forceDebug={_forceOpaqueDebug}.");
		}
	}

	private static Material CreateOpaqueLcdMaterial(Texture texture, bool forceDebug)
	{
		Shader shader = Shader.Find("Unlit/Texture") ??
		                Shader.Find("Standard") ??
		                Shader.Find("Legacy Shaders/Self-Illumin/Diffuse") ??
		                Shader.Find("Legacy Shaders/Diffuse");
		Material material = new(shader)
		{
			name = forceDebug
				? "TSC TerraGroup Force Opaque LCD Debug"
				: "TSC TerraGroup Opaque LCD",
			mainTexture = texture,
			color = Color.white
		};

		material.mainTextureScale = Vector2.one;
		material.mainTextureOffset = Vector2.zero;
		ForceOpaqueMaterial(material);
		return material;
	}

	private static void ForceOpaqueMaterial(Material material)
	{
		if (material == null)
		{
			return;
		}

		material.SetOverrideTag("RenderType", "Opaque");
		material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
		material.DisableKeyword("_NORMALMAP");
		material.DisableKeyword("_METALLICGLOSSMAP");
		material.DisableKeyword("_PARALLAXMAP");
		material.DisableKeyword("_DETAIL_MULX2");
		material.DisableKeyword("_ALPHATEST_ON");
		material.DisableKeyword("_ALPHABLEND_ON");
		material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
		SetMaterialFloatIfPresent(material, "_Mode", 0f);
		SetMaterialFloatIfPresent(material, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
		SetMaterialFloatIfPresent(material, "_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
		SetMaterialFloatIfPresent(material, "_ZWrite", 1f);
		SetMaterialFloatIfPresent(material, "_Glossiness", 0f);
		SetMaterialFloatIfPresent(material, "_Metallic", 0f);
		SetMaterialFloatIfPresent(material, "_Cull", (float)UnityEngine.Rendering.CullMode.Off);
		SetMaterialColorIfPresent(material, "_Color", Color.white);
		SetMaterialColorIfPresent(material, "_TintColor", Color.white);
		SetMaterialColorIfPresent(material, "_SpecColor", Color.black);
		if (material.HasProperty("_BumpMap"))
		{
			material.SetTexture("_BumpMap", null);
		}

		if (material.HasProperty("_DetailAlbedoMap"))
		{
			material.SetTexture("_DetailAlbedoMap", null);
		}

		if (material.HasProperty("_MetallicGlossMap"))
		{
			material.SetTexture("_MetallicGlossMap", null);
		}
	}

	private static void SetMaterialFloatIfPresent(Material material, string property, float value)
	{
		if (material.HasProperty(property))
		{
			material.SetFloat(property, value);
		}
	}

	private static void SetMaterialColorIfPresent(Material material, string property, Color value)
	{
		if (material.HasProperty(property))
		{
			material.SetColor(property, value);
		}
	}

	private Material FindPhoneBodyMaterial()
	{
		Transform root = _rendererRoot ?? _screenRenderer?.transform.root;
		if (root == null)
		{
			return null;
		}

		Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
		for (int i = 0; i < renderers.Length; i++)
		{
			Renderer renderer = renderers[i];
			if (renderer == null)
			{
				continue;
			}

			string path = GetTransformPath(renderer.transform, root);
			Material[] materials = renderer.sharedMaterials;
			for (int j = 0; j < materials.Length; j++)
			{
				Material material = materials[j];
				if (material == null ||
				    material.name.IndexOf("PhoneBody", StringComparison.OrdinalIgnoreCase) < 0)
				{
					continue;
				}

				TscDiagnostics.LogLcd(
					$"TerraGroup phone LCD backplate source material found. renderer='{path}', slot={j}, material='{material.name}', shader='{material.shader?.name ?? "<null>"}', renderQueue={material.renderQueue}.");
				return material;
			}
		}

		FireSupportPlugin.LogSource.LogWarning("TerraGroup phone LCD backplate did not find PhoneBody material; using fallback opaque black material.");
		return null;
	}

	private static Material CreateOpaqueBackplateMaterial(Material source, out Texture2D blackTexture)
	{
		Shader shader = source?.shader ??
		                Shader.Find("Standard") ??
		                Shader.Find("Unlit/Texture") ??
		                Shader.Find("Legacy Shaders/Diffuse");
		Material material = new(shader)
		{
			name = "TSC LCD Opaque Backplate",
			color = Color.black
		};

		if (source != null)
		{
			material.CopyPropertiesFromMaterial(source);
			material.shader = source.shader;
			material.color = Color.black;
		}

		blackTexture = new Texture2D(2, 2, TextureFormat.RGB24, false)
		{
			name = "TSC LCD Opaque Black",
			hideFlags = HideFlags.HideAndDontSave,
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp,
			anisoLevel = 0
		};
		blackTexture.SetPixels(new[] { Color.black, Color.black, Color.black, Color.black });
		blackTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);

		material.mainTexture = blackTexture;
		material.SetOverrideTag("RenderType", "Opaque");
		material.renderQueue = 1999;
		material.DisableKeyword("_ALPHATEST_ON");
		material.DisableKeyword("_ALPHABLEND_ON");
		material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
		material.DisableKeyword("_NORMALMAP");
		material.DisableKeyword("_METALLICGLOSSMAP");
		material.DisableKeyword("_PARALLAXMAP");
		SetMaterialFloatIfPresent(material, "_Mode", 0f);
		SetMaterialFloatIfPresent(material, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
		SetMaterialFloatIfPresent(material, "_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
		SetMaterialFloatIfPresent(material, "_ZWrite", 1f);
		SetMaterialFloatIfPresent(material, "_Glossiness", 0f);
		SetMaterialFloatIfPresent(material, "_Glossness", 0f);
		SetMaterialFloatIfPresent(material, "_Specularness", 0f);
		SetMaterialFloatIfPresent(material, "_Metallic", 0f);
		SetMaterialFloatIfPresent(material, "_Cull", (float)UnityEngine.Rendering.CullMode.Off);
		SetMaterialColorIfPresent(material, "_Color", Color.black);
		SetMaterialColorIfPresent(material, "_BaseTintColor", Color.black);
		SetMaterialColorIfPresent(material, "_ReflectColor", new Color(0f, 0f, 0f, 0f));
		SetMaterialColorIfPresent(material, "_SpecColor", Color.black);

		if (material.HasProperty("_BumpMap"))
		{
			material.SetTexture("_BumpMap", null);
		}

		if (material.HasProperty("_DetailAlbedoMap"))
		{
			material.SetTexture("_DetailAlbedoMap", null);
		}

		if (material.HasProperty("_MetallicGlossMap"))
		{
			material.SetTexture("_MetallicGlossMap", null);
		}

		return material;
	}

	private bool TryCreateOpaqueScreenPlane()
	{
		DestroyOpaqueScreenPlane();

		if (_screenRenderer == null || _screenMaterial == null)
		{
			return false;
		}

		Mesh sourceMesh = GetRendererMesh(_screenRenderer);
		if (sourceMesh == null)
		{
			FireSupportPlugin.LogSource.LogWarning("TerraGroup phone opaque LCD plane skipped: screen renderer has no mesh.");
			return false;
		}

		Bounds bounds = sourceMesh.bounds;
		Vector3 size = bounds.size;
		if (size.sqrMagnitude < 0.000001f)
		{
			FireSupportPlugin.LogSource.LogWarning("TerraGroup phone opaque LCD plane skipped: screen mesh bounds are empty.");
			return false;
		}

		Material phoneBodySource = FindPhoneBodyMaterial();
		_opaqueBackplateMaterial = CreateOpaqueBackplateMaterial(phoneBodySource, out _opaqueBackplateTexture);
		_opaqueBackplateObject = CreateScreenMeshClone(
			"TSC LCD Backplate",
			sourceMesh,
			_opaqueBackplateMaterial,
			out _opaqueBackplateMesh,
			out _opaqueBackplateMeshFilter,
			out _opaqueBackplateRenderer);
		_opaqueBackplateObject.transform.localPosition = new Vector3(0f, 0f, -0.00020f);

		_opaqueScreenObject = CreateScreenMeshClone(
			"TSC LCD UI",
			sourceMesh,
			_screenMaterial,
			out _opaqueScreenMesh,
			out _opaqueScreenMeshFilter,
			out _opaqueScreenRenderer);
		_opaqueScreenObject.transform.localPosition = new Vector3(0f, 0f, 0.00005f);

		_screenRenderer.enabled = false;
		if (_forceOpaqueDebug)
		{
			DisableGlassLikeRenderersForDebug();
		}

		TscDiagnostics.LogLcd(
			$"TerraGroup phone opaque LCD stack created. sourceRenderer='{_screenRenderer.name}', bounds={size}, subMeshes={_opaqueScreenMesh.subMeshCount}, uvCount={_opaqueScreenMesh.uv?.Length ?? 0}, uiRenderQueue={_screenMaterial.renderQueue}, backplateMaterial='{phoneBodySource?.name ?? "<fallback>"}', backplateShader='{_opaqueBackplateMaterial?.shader?.name ?? "<null>"}', backplateRenderQueue={_opaqueBackplateMaterial?.renderQueue.ToString() ?? "<null>"}, uiOffset={_opaqueScreenObject.transform.localPosition}, backplateOffset={_opaqueBackplateObject.transform.localPosition}, textureScale={_screenMaterial.mainTextureScale}, textureOffset={_screenMaterial.mainTextureOffset}.");
		return true;
	}

	private GameObject CreateScreenMeshClone(
		string name,
		Mesh sourceMesh,
		Material material,
		out Mesh mesh,
		out MeshFilter meshFilter,
		out MeshRenderer meshRenderer)
	{
		mesh = Instantiate(sourceMesh);
		mesh.name = $"{name} Mesh Clone";

		GameObject gameObject = new(name);
		gameObject.layer = _screenRenderer.gameObject.layer;
		gameObject.transform.SetParent(_screenRenderer.transform, false);
		gameObject.transform.localPosition = Vector3.zero;
		gameObject.transform.localRotation = Quaternion.identity;
		gameObject.transform.localScale = Vector3.one;

		meshFilter = gameObject.AddComponent<MeshFilter>();
		meshFilter.sharedMesh = mesh;
		meshRenderer = gameObject.AddComponent<MeshRenderer>();

		int materialCount = Mathf.Max(1, mesh.subMeshCount);
		Material[] materials = new Material[materialCount];
		for (int i = 0; i < materials.Length; i++)
		{
			materials[i] = material;
		}

		meshRenderer.sharedMaterials = materials;
		meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		meshRenderer.receiveShadows = false;
		meshRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
		meshRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
		return gameObject;
	}

	private void DestroyOpaqueScreenPlane()
	{
		if (_opaqueBackplateObject != null)
		{
			Destroy(_opaqueBackplateObject);
			_opaqueBackplateObject = null;
		}

		if (_opaqueScreenObject != null)
		{
			Destroy(_opaqueScreenObject);
			_opaqueScreenObject = null;
		}

		if (_opaqueBackplateMesh != null)
		{
			Destroy(_opaqueBackplateMesh);
			_opaqueBackplateMesh = null;
		}

		if (_opaqueScreenMesh != null)
		{
			Destroy(_opaqueScreenMesh);
			_opaqueScreenMesh = null;
		}

		if (_opaqueBackplateMaterial != null)
		{
			Destroy(_opaqueBackplateMaterial);
			_opaqueBackplateMaterial = null;
		}

		if (_opaqueBackplateTexture != null)
		{
			Destroy(_opaqueBackplateTexture);
			_opaqueBackplateTexture = null;
		}

		_opaqueBackplateRenderer = null;
		_opaqueBackplateMeshFilter = null;
		_opaqueScreenRenderer = null;
		_opaqueScreenMeshFilter = null;
	}

	private void DisableGlassLikeRenderersForDebug()
	{
		if (_screenRenderer == null)
		{
			return;
		}

		Transform root = _rendererRoot ?? _screenRenderer.transform.root;
		Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
		for (int i = 0; i < renderers.Length; i++)
		{
			Renderer renderer = renderers[i];
			if (renderer == null || renderer == _screenRenderer || renderer == _opaqueScreenRenderer)
			{
				continue;
			}

			if (!LooksLikeGlassRenderer(renderer))
			{
				continue;
			}

			_debugDisabledRenderers.Add(renderer);
			_debugDisabledRendererStates.Add(renderer.enabled);
			renderer.enabled = false;
			TscDiagnostics.LogLcd(
				$"TSC phone Force Opaque LCD Debug disabled glass/cover renderer '{GetTransformPath(renderer.transform, root)}' materials=[{GetMaterialSummary(renderer.sharedMaterials)}].");
		}
	}

	private void RestoreDebugDisabledRenderers()
	{
		for (int i = 0; i < _debugDisabledRenderers.Count; i++)
		{
			Renderer renderer = _debugDisabledRenderers[i];
			if (renderer != null)
			{
				renderer.enabled = _debugDisabledRendererStates[i];
			}
		}

		_debugDisabledRenderers.Clear();
		_debugDisabledRendererStates.Clear();
	}

	private static bool LooksLikeGlassRenderer(Renderer renderer)
	{
		if (renderer == null)
		{
			return false;
		}

		string path = GetTransformPath(renderer.transform, null).ToLowerInvariant();
		string materials = GetMaterialSummary(renderer.sharedMaterials).ToLowerInvariant();
		return path.Contains("glass") ||
		       path.Contains("cover") ||
		       path.Contains("lens") ||
		       path.Contains("reflection") ||
		       materials.Contains("glass") ||
		       materials.Contains("transparent") ||
		       materials.Contains("fade") ||
		       materials.Contains("reflection");
	}

	private static Mesh GetRendererMesh(Renderer renderer)
	{
		if (renderer == null)
		{
			return null;
		}

		MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
		if (meshFilter != null)
		{
			return meshFilter.sharedMesh;
		}

		return renderer is SkinnedMeshRenderer skinnedMeshRenderer
			? skinnedMeshRenderer.sharedMesh
			: null;
	}

	private static string GetTransformPath(Transform transform, Transform root)
	{
		if (transform == null)
		{
			return "<null>";
		}

		Stack<string> names = new();
		Transform current = transform;
		while (current != null)
		{
			names.Push(current.name);
			if (root != null && current == root)
			{
				break;
			}

			current = current.parent;
		}

		return string.Join("/", names.ToArray());
	}

	private static string GetMaterialSummary(Material[] materials)
	{
		if (materials == null || materials.Length == 0)
		{
			return "<none>";
		}

		List<string> parts = new(materials.Length);
		for (int i = 0; i < materials.Length; i++)
		{
			Material material = materials[i];
			if (material == null)
			{
				parts.Add($"{i}:<null>");
				continue;
			}

			parts.Add($"{i}:{material.name}|shader={material.shader?.name ?? "<null>"}|queue={material.renderQueue}");
		}

		return string.Join("; ", parts);
	}

	private static float GetAxis(Vector3 value, int axis)
	{
		return axis switch
		{
			0 => value.x,
			1 => value.y,
			_ => value.z
		};
	}

	public void SetDeploySelection(int index)
	{
		_deploySelectionIndex = Mathf.Max(0, index);
	}

	private void BuildDeploySelectScreen()
	{
		RectTransform root = CreateScreenRoot("TerraGroup Deploy Select Screen", portrait: true);
		_deployGroup = root.gameObject.AddComponent<CanvasGroup>();
		RegisterPointerRoot(TerraGroupPhoneState.DeploySelect, root, portrait: true);

		float w = root.sizeDelta.x;
		float h = root.sizeDelta.y;
		float sx = Mathf.Min(w / 432f, h / 768f);
		int F(int size) => Mathf.RoundToInt(size * sx);

		// TerraGroup phone palette: the same colors as the code-drawn purchase
		// screens. (The old design_system.json is in the Workshop backups.)
		Color text = new(0.863f, 0.847f, 0.784f);          // #DCD8C8
		Color muted = new(0.616f, 0.600f, 0.549f);         // #9D998C
		Color amber = new(0.804f, 0.620f, 0.329f);         // #CD9E54
		Color amberHigh = new(0.910f, 0.725f, 0.404f);     // #E8B967
		Color green = new(0.443f, 0.616f, 0.275f);         // #719D46
		Color panel = new(0.071f, 0.082f, 0.082f);         // #121515
		Color panelSelected = new(0.090f, 0.090f, 0.075f); // #171713
		Color line = new(0.282f, 0.294f, 0.278f, 0.55f);   // #484B47

		AddText(root, "TERRAGROUP", F(22), FontStyle.Bold, text, new Rect(26 * sx, 18 * sx, 240 * sx, 28 * sx), TextAnchor.MiddleLeft);
		AddText(root, "TACTICAL SERVICES", F(10), FontStyle.Bold, muted, new Rect(27 * sx, 44 * sx, 220 * sx, 18 * sx), TextAnchor.MiddleLeft);
		AddText(root, "OS v2.4.1.7", F(12), FontStyle.Normal, muted, new Rect(0, 26 * sx, w, 20 * sx), TextAnchor.MiddleCenter);
		AddText(root, DateTime.Now.ToString("HH:mm"), F(15), FontStyle.Bold, text, new Rect(w - 116 * sx, 24 * sx, 90 * sx, 24 * sx), TextAnchor.MiddleRight);
		AddLine(root, new Rect(20 * sx, 70 * sx, w - 40 * sx, 1), line);

		AddText(root, "DEPLOY AUTHORIZATION", F(25), FontStyle.Bold, text, new Rect(28 * sx, 92 * sx, w - 56 * sx, 34 * sx), TextAnchor.MiddleLeft);

		FireSupportController stationController = FireSupportController.Instance;
		if (!string.IsNullOrEmpty(FireSupportProgression.RestrictionReason))
		{
			AddText(root, FireSupportProgression.RestrictionReason, F(14), FontStyle.Normal, amber,
				new Rect(28 * sx, 128 * sx, w - 56 * sx, 22 * sx), TextAnchor.MiddleLeft);
		}
		else if (stationController != null && !stationController.IsSupportAvailable())
		{
			int cooldown = stationController.CooldownSecondsRemaining;
			string busyText = cooldown > 0
				? $"Station busy. Ready in {cooldown / 60:00}:{cooldown % 60:00}."
				: "Station busy.";
			AddText(root, busyText, F(14), FontStyle.Normal, amber, new Rect(28 * sx, 128 * sx, w - 56 * sx, 22 * sx), TextAnchor.MiddleLeft);
		}
		else
		{
			AddText(root, "Select a purchased service.", F(14), FontStyle.Normal, green, new Rect(28 * sx, 128 * sx, w - 56 * sx, 22 * sx), TextAnchor.MiddleLeft);
		}

		List<ESupportType> entries = FireSupportDeployMenu.GetOwnedEntries();
		if (entries.Count == 0)
		{
			RectTransform empty = AddPanel(root, new Rect(36 * sx, 240 * sx, w - 72 * sx, 140 * sx), panel);
			AddText(empty, "NO AUTHORIZATIONS HELD", F(20), FontStyle.Bold, amber, new Rect(0, 30 * sx, w - 72 * sx, 34 * sx), TextAnchor.MiddleCenter);
			string purchaseKey = PluginSettings.OpenUplinkKey != null
				? PluginSettings.OpenUplinkKey.Value.MainKey.ToString()
				: "U";
			string emptyHint = string.IsNullOrEmpty(FireSupportProgression.RestrictionReason)
				? $"Press [{purchaseKey}] to purchase." : FireSupportProgression.RestrictionReason;
			AddText(empty, emptyHint, F(15), FontStyle.Normal, muted, new Rect(0, 74 * sx, w - 72 * sx, 30 * sx), TextAnchor.MiddleCenter);
		}
		else
		{
			int selected = Mathf.Clamp(_deploySelectionIndex, 0, entries.Count - 1);
			float rowHeight = 64f * sx;
			float rowSpacing = 12f * sx;
			float rowWidth = w - 56 * sx;
			float y = 170f * sx;
			for (int i = 0; i < entries.Count; i++)
			{
				ESupportType type = entries[i];
				bool isEnabled = FireSupportServiceAvailability.IsServiceEnabled(type);
				bool isSelected = i == selected;
				RectTransform row = AddPanel(root, new Rect(28 * sx, y, rowWidth, rowHeight), isSelected ? panelSelected : panel);
				if (isSelected)
				{
					// Green outline like the confirmation card in the purchase PNGs.
					AddLine(row, new Rect(0, 0, rowWidth, 2), green);
					AddLine(row, new Rect(0, rowHeight - 2, rowWidth, 2), green);
					AddLine(row, new Rect(0, 0, 2, rowHeight), green);
					AddLine(row, new Rect(rowWidth - 2, 0, 2, rowHeight), green);
				}

				AddText(row, (i + 1).ToString(), F(22), FontStyle.Bold, isSelected ? amberHigh : muted, new Rect(14 * sx, 0, 40 * sx, rowHeight), TextAnchor.MiddleCenter);
				AddText(row, GetServiceTitle(type), F(18), FontStyle.Bold, isEnabled && isSelected ? amberHigh : isEnabled ? text : muted, new Rect(62 * sx, 0, rowWidth - 150 * sx, rowHeight), TextAnchor.MiddleLeft);
				AddText(
					row,
					isEnabled ? $"x{FireSupportAuthorizations.Get(type)}" : "LOCKED",
					F(17),
					FontStyle.Bold,
					isEnabled ? green : muted,
					new Rect(rowWidth - 92 * sx, 0, 76 * sx, rowHeight),
					TextAnchor.MiddleRight);
				AddPointerRegion(TerraGroupPhoneState.DeploySelect, root, new Rect(28 * sx, y, rowWidth, rowHeight),
					new PhonePointerAction(PhonePointerActionKind.SelectDeployment, type, i),
					() => NativeAvailable(type) && FireSupportAuthorizations.Get(type) > 0);
				y += rowHeight + rowSpacing;
			}
		}

		RectTransform footer = AddPanel(root, new Rect(28 * sx, h - 96 * sx, w - 56 * sx, 60 * sx), panel);
		if (entries.Count == 0)
		{
			AddText(footer, "BACKSPACE  CLOSE", F(14), FontStyle.Bold, muted, new Rect(0, 0, w - 56 * sx, 60 * sx), TextAnchor.MiddleCenter);
			AddPointerRegion(TerraGroupPhoneState.DeploySelect, root, new Rect(28 * sx, h - 96 * sx, w - 56 * sx, 60 * sx),
				new PhonePointerAction(PhonePointerActionKind.Close));
		}
		else
		{
			AddText(footer, "TAP TO DEPLOY", F(14), FontStyle.Bold, green, new Rect(0, 0, (w - 56 * sx) / 2f, 60 * sx), TextAnchor.MiddleCenter);
			AddText(footer, "BACKSPACE  CANCEL", F(14), FontStyle.Bold, muted, new Rect((w - 56 * sx) / 2f, 0, (w - 56 * sx) / 2f, 60 * sx), TextAnchor.MiddleCenter);
			int selected = Mathf.Clamp(_deploySelectionIndex, 0, entries.Count - 1);
			ESupportType selectedType = entries[selected];
			AddPointerRegion(TerraGroupPhoneState.DeploySelect, root,
				new Rect(28 * sx, h - 96 * sx, (w - 56 * sx) / 2f, 60 * sx),
				new PhonePointerAction(PhonePointerActionKind.DeploySelected, selectedType, selected),
				() => NativeAvailable(selectedType) && FireSupportAuthorizations.Get(selectedType) > 0);
			AddPointerRegion(TerraGroupPhoneState.DeploySelect, root,
				new Rect(w / 2f, h - 96 * sx, (w - 56 * sx) / 2f, 60 * sx),
				new PhonePointerAction(PhonePointerActionKind.Close));
		}
	}

	// Landscape splash shown while the deploy phone is being raised, before it
	// rotates upright. The portrait selector would render sideways during that
	// phase, so this covers the raise instead.
	private void BuildDeployBootScreen()
	{
		RectTransform root = CreateScreenRoot("TerraGroup Deploy Boot Screen");
		_deployBootGroup = root.gameObject.AddComponent<CanvasGroup>();

		float w = root.sizeDelta.x;
		float h = root.sizeDelta.y;
		Color text = new(0.863f, 0.847f, 0.784f);
		Color muted = new(0.616f, 0.600f, 0.549f);
		Color green = new(0.443f, 0.616f, 0.275f);

		AddText(root, "TERRAGROUP", 46, FontStyle.Bold, text, new Rect(0, h / 2f - 70f, w, 56f), TextAnchor.MiddleCenter);
		AddText(root, "UPLINK DEPLOY", 22, FontStyle.Bold, green, new Rect(0, h / 2f - 8f, w, 32f), TextAnchor.MiddleCenter);
		AddText(root, "ESTABLISHING SECURE LINK", 15, FontStyle.Normal, muted, new Rect(0, h / 2f + 30f, w, 26f), TextAnchor.MiddleCenter);
	}

	private void BuildUavRadarLiveScreen()
	{
		RectTransform root = CreateScreenRoot("TerraGroup UAV Radar Live Screen", portrait: true);
		_uavRadarGroup = root.gameObject.AddComponent<CanvasGroup>();

		float w = root.sizeDelta.x;
		float h = root.sizeDelta.y;
		float scale = Mathf.Max(0.1f, Mathf.Min(w / 432f, h / 768f));
		float left = (w - 432f * scale) * 0.5f;
		_uavRadarUiScale = scale;
		int F(int size) => Mathf.Max(8, Mathf.RoundToInt(size * scale));
		Rect R(float x, float y, float width, float height) =>
			new(left + x * scale, y * scale, width * scale, height * scale);
		Rect L(float x, float y, float width, float height) =>
			new(x * scale, y * scale, width * scale, height * scale);

		Color text = new(0.863f, 0.847f, 0.784f);
		Color muted = new(0.616f, 0.600f, 0.549f);
		Color greenHigh = new(0.58f, 0.82f, 0.36f);
		Color amber = new(0.804f, 0.620f, 0.329f);
		Color panel = new(0.041f, 0.055f, 0.052f, 0.98f);
		Color radarBackground = new(0.025f, 0.055f, 0.05f, 0.98f);
		Color grid = new(0.30f, 0.56f, 0.39f, 0.24f);
		Color line = new(0.282f, 0.294f, 0.278f, 0.55f);

		AddText(root, "TERRAGROUP", F(22), FontStyle.Bold, text, R(26, 18, 240, 28), TextAnchor.MiddleLeft);
		AddText(root, "TACTICAL SERVICES", F(10), FontStyle.Bold, muted, R(27, 44, 220, 18), TextAnchor.MiddleLeft);
		AddText(root, "OS v2.4.1.7", F(12), FontStyle.Normal, muted, R(126, 26, 180, 20), TextAnchor.MiddleCenter);
		AddText(root, DateTime.Now.ToString("HH:mm"), F(15), FontStyle.Bold, text, R(316, 24, 90, 24), TextAnchor.MiddleRight);
		AddLine(root, R(20, 70, 392, 1), line);

		AddText(root, "UAV RECON LINK", F(24), FontStyle.Bold, text, R(28, 88, 250, 34), TextAnchor.MiddleLeft);
		RectTransform statusPanel = AddPanel(root, R(28, 126, 376, 32), panel);
		_uavRadarStatusText = AddText(statusPanel, "ACTIVE", F(14), FontStyle.Bold, greenHigh, L(12, 0, 112, 32), TextAnchor.MiddleLeft);
		AddText(statusPanel, "ENCRYPTED // LIVE FEED", F(11), FontStyle.Bold, muted, L(128, 0, 236, 32), TextAnchor.MiddleRight);

		float radarSize = RadarHudPlotSize * scale;
		_uavRadarPlot = AddPanel(
			root,
			R(
				RadarHudPlotX,
				RadarHudPlotTop,
				RadarHudPlotSize,
				RadarHudPlotSize),
			radarBackground);
		_uavRadarPlotRadius = radarSize * 0.5f - 14f * scale;

		AddLine(_uavRadarPlot, new Rect(radarSize * 0.5f, 10f * scale, 1f, radarSize - 20f * scale), grid);
		AddLine(_uavRadarPlot, new Rect(10f * scale, radarSize * 0.5f, radarSize - 20f * scale, 1f), grid);
		AddRadarGridSquare(_uavRadarPlot, 52f * scale, radarSize - 104f * scale, grid);
		AddRadarGridSquare(_uavRadarPlot, 104f * scale, radarSize - 208f * scale, grid);
		AddText(_uavRadarPlot, "FWD", F(9), FontStyle.Bold, greenHigh, new Rect(radarSize * 0.5f - 28f * scale, 8f * scale, 56f * scale, 18f * scale), TextAnchor.MiddleCenter);
		AddText(_uavRadarPlot, "R", F(10), FontStyle.Bold, muted, new Rect(radarSize - 28f * scale, radarSize * 0.5f - 9f * scale, 18f * scale, 18f * scale), TextAnchor.MiddleCenter);
		AddText(_uavRadarPlot, "AFT", F(9), FontStyle.Bold, muted, new Rect(radarSize * 0.5f - 28f * scale, radarSize - 27f * scale, 56f * scale, 18f * scale), TextAnchor.MiddleCenter);
		AddText(_uavRadarPlot, "L", F(10), FontStyle.Bold, muted, new Rect(10f * scale, radarSize * 0.5f - 9f * scale, 18f * scale, 18f * scale), TextAnchor.MiddleCenter);

		GameObject sweepObject = new("UAV Radar Sweep");
		sweepObject.layer = RenderLayer;
		sweepObject.transform.SetParent(_uavRadarPlot, false);
		_uavRadarSweepTransform = sweepObject.AddComponent<RectTransform>();
		_uavRadarSweepTransform.anchorMin = new Vector2(0.5f, 0.5f);
		_uavRadarSweepTransform.anchorMax = new Vector2(0.5f, 0.5f);
		_uavRadarSweepTransform.pivot = new Vector2(0.5f, 0f);
		_uavRadarSweepTransform.anchoredPosition = Vector2.zero;
		_uavRadarSweepTransform.sizeDelta = new Vector2(Mathf.Max(1f, 2f * scale), _uavRadarPlotRadius);
		Image sweepImage = sweepObject.AddComponent<Image>();
		sweepImage.sprite = WhiteSprite;
		sweepImage.color = new Color(greenHigh.r, greenHigh.g, greenHigh.b, 0.58f);
		sweepImage.raycastTarget = false;

		GameObject playerMarkerObject = new("Local Player Marker");
		playerMarkerObject.layer = RenderLayer;
		playerMarkerObject.transform.SetParent(_uavRadarPlot, false);
		RectTransform playerMarker = playerMarkerObject.AddComponent<RectTransform>();
		playerMarker.anchorMin = new Vector2(0.5f, 0.5f);
		playerMarker.anchorMax = new Vector2(0.5f, 0.5f);
		playerMarker.pivot = new Vector2(0.5f, 0.5f);
		playerMarker.anchoredPosition = Vector2.zero;
		playerMarker.sizeDelta = Vector2.one * (12f * scale);
		playerMarker.localRotation = Quaternion.Euler(0f, 0f, 45f);
		Image playerMarkerImage = playerMarkerObject.AddComponent<Image>();
		playerMarkerImage.sprite = WhiteSprite;
		playerMarkerImage.color = greenHigh;
		playerMarkerImage.raycastTarget = false;

		RectTransform metrics = AddPanel(root, R(28, 558, 376, 46), panel);
		AddText(metrics, "TIME", F(9), FontStyle.Bold, muted, L(12, 4, 102, 14), TextAnchor.MiddleLeft);
		AddText(metrics, "RANGE", F(9), FontStyle.Bold, muted, L(137, 4, 102, 14), TextAnchor.MiddleCenter);
		AddText(metrics, "CONTACTS", F(9), FontStyle.Bold, muted, L(262, 4, 102, 14), TextAnchor.MiddleRight);
		_uavRadarRemainingText = AddText(metrics, "--:--", F(18), FontStyle.Bold, greenHigh, L(12, 18, 102, 24), TextAnchor.MiddleLeft);
		_uavRadarRangeText = AddText(metrics, "--- M", F(17), FontStyle.Bold, text, L(137, 18, 102, 24), TextAnchor.MiddleCenter);
		_uavRadarContactsText = AddText(metrics, "0", F(18), FontStyle.Bold, amber, L(262, 18, 102, 24), TextAnchor.MiddleRight);

		RectTransform scanPanel = AddPanel(root, R(28, 614, 376, 46), panel);
		_uavRadarNextScanText = AddText(scanPanel, "NEXT SWEEP --.-s", F(11), FontStyle.Bold, muted, L(12, 3, 352, 20), TextAnchor.MiddleCenter);
		GameObject progressObject = new("UAV Sweep Progress");
		progressObject.layer = RenderLayer;
		progressObject.transform.SetParent(scanPanel, false);
		RectTransform progressTransform = progressObject.AddComponent<RectTransform>();
		progressTransform.anchorMin = new Vector2(0f, 1f);
		progressTransform.anchorMax = new Vector2(0f, 1f);
		progressTransform.pivot = new Vector2(0f, 1f);
		progressTransform.anchoredPosition = new Vector2(12f * scale, -29f * scale);
		progressTransform.sizeDelta = new Vector2(352f * scale, 4f * scale);
		_uavRadarScanProgressImage = progressObject.AddComponent<Image>();
		_uavRadarScanProgressImage.sprite = WhiteSprite;
		_uavRadarScanProgressImage.color = greenHigh;
		_uavRadarScanProgressImage.type = Image.Type.Filled;
		_uavRadarScanProgressImage.fillMethod = Image.FillMethod.Horizontal;
		_uavRadarScanProgressImage.fillOrigin = 0;
		_uavRadarScanProgressImage.fillAmount = 0f;
		_uavRadarScanProgressImage.raycastTarget = false;

		string radarKey = PluginSettings.OpenUavRadarKey != null
			? PluginSettings.OpenUavRadarKey.Value.ToString().ToUpperInvariant()
			: "J";
		RectTransform footer = AddPanel(root, new Rect(left + 28f * scale, h - 74f * scale, 376f * scale, 50f * scale), panel);
		string footerText = _radarHudMode
			? "REQUESTER-LOCAL // LIVE HUD"
			: $"RELEASE [{radarKey}] TO RESTORE WEAPON";
		AddText(footer, footerText, F(12), FontStyle.Bold, greenHigh, new Rect(0, 0, 376f * scale, 50f * scale), TextAnchor.MiddleCenter);

		_uavRadarNextTextRefreshAt = 0f;
	}

	private void BuildDangerCloseWarningScreen()
	{
		RectTransform root = CreateScreenRoot(
			"TerraGroup Danger Close Warning Screen",
			portrait: true);
		_dangerCloseWarningGroup = root.gameObject.AddComponent<CanvasGroup>();

		float w = root.sizeDelta.x;
		float h = root.sizeDelta.y;
		float scale = Mathf.Max(0.1f, Mathf.Min(w / 432f, h / 768f));
		float left = (w - 432f * scale) * 0.5f;
		int F(int size) => Mathf.Max(8, Mathf.RoundToInt(size * scale));
		Rect R(float x, float y, float width, float height) =>
			new(left + x * scale, y * scale, width * scale, height * scale);
		Rect L(float x, float y, float width, float height) =>
			new(x * scale, y * scale, width * scale, height * scale);

		Color text = new(0.863f, 0.847f, 0.784f);
		Color muted = new(0.616f, 0.600f, 0.549f);
		Color amber = new(0.95f, 0.64f, 0.22f);
		Color warning = new(0.92f, 0.26f, 0.16f);
		Color panel = new(0.065f, 0.045f, 0.038f, 0.98f);
		Color urgentPanel = new(0.13f, 0.035f, 0.025f, 0.98f);
		Color line = new(0.55f, 0.24f, 0.18f, 0.72f);

		AddText(root, "TERRAGROUP", F(22), FontStyle.Bold, text, R(26, 18, 240, 28), TextAnchor.MiddleLeft);
		AddText(root, "TACTICAL SERVICES", F(10), FontStyle.Bold, muted, R(27, 44, 220, 18), TextAnchor.MiddleLeft);
		AddText(root, DateTime.Now.ToString("HH:mm"), F(15), FontStyle.Bold, text, R(316, 24, 90, 24), TextAnchor.MiddleRight);
		AddLine(root, R(20, 70, 392, 1), line);

		AddText(root, "DANGER CLOSE", F(31), FontStyle.Bold, warning, R(28, 90, 376, 42), TextAnchor.MiddleCenter);
		AddText(root, "LOCAL SAFETY ADVISORY", F(11), FontStyle.Bold, amber, R(28, 132, 376, 22), TextAnchor.MiddleCenter);

		RectTransform taskingPanel = AddPanel(root, R(28, 174, 376, 104), panel);
		AddText(taskingPanel, "A-10 STRAFE TASKED", F(24), FontStyle.Bold, text, L(12, 14, 352, 34), TextAnchor.MiddleCenter);
		AddText(taskingPanel, "GUN RUN APPROACHING YOUR AREA", F(11), FontStyle.Bold, muted, L(12, 54, 352, 22), TextAnchor.MiddleCenter);
		AddText(taskingPanel, "INBOUND SOON", F(14), FontStyle.Bold, amber, L(12, 77, 352, 20), TextAnchor.MiddleCenter);

		RectTransform coverPanel = AddPanel(root, R(28, 306, 376, 238), urgentPanel);
		AddText(coverPanel, "SEEK", F(45), FontStyle.Bold, text, L(12, 22, 352, 58), TextAnchor.MiddleCenter);
		AddText(coverPanel, "COVER NOW", F(45), FontStyle.Bold, warning, L(12, 78, 352, 62), TextAnchor.MiddleCenter);
		AddLine(coverPanel, L(24, 151, 328, 2), line);
		_dangerCloseEtaText = AddText(
			coverPanel,
			$"ETA ~{Mathf.Max(0, _context.DurationSeconds)} SEC",
			F(27),
			FontStyle.Bold,
			amber,
			L(12, 166, 352, 46),
			TextAnchor.MiddleCenter);

		RectTransform footer = AddPanel(root, R(28, 574, 376, 76), panel);
		AddText(footer, "THIS CALL DOES NOT DELAY THE STRIKE", F(10), FontStyle.Bold, muted, L(10, 8, 356, 24), TextAnchor.MiddleCenter);
		string answerKey = PluginSettings.OpenUavRadarKey != null
			? PluginSettings.OpenUavRadarKey.Value.ToString().ToUpperInvariant()
			: "J";
		AddText(footer, $"[{answerKey}] STOW / REOPEN UNTIL INBOUND", F(12), FontStyle.Bold, text, L(10, 35, 356, 30), TextAnchor.MiddleCenter);

		_dangerCloseLastEtaSeconds = int.MinValue;
		UpdateDangerCloseWarningScreen();
	}

	private void UpdateDangerCloseWarningScreen()
	{
		int secondsRemaining = Mathf.Max(
			0,
			UavPhoneHotkeyController.DangerCloseSecondsRemaining);
		if (secondsRemaining == _dangerCloseLastEtaSeconds)
		{
			return;
		}

		_dangerCloseLastEtaSeconds = secondsRemaining;
		SetTextIfChanged(_dangerCloseEtaText, $"ETA ~{secondsRemaining} SEC");
	}

	private static void AddRadarGridSquare(RectTransform parent, float inset, float size, Color color)
	{
		if (parent == null || size <= 0f)
		{
			return;
		}

		AddStaticLine(parent, new Rect(inset, inset, size, 1f), color);
		AddStaticLine(parent, new Rect(inset, inset + size - 1f, size, 1f), color);
		AddStaticLine(parent, new Rect(inset, inset, 1f, size), color);
		AddStaticLine(parent, new Rect(inset + size - 1f, inset, 1f, size), color);
	}

	private static void AddStaticLine(RectTransform parent, Rect rect, Color color)
	{
		GameObject gameObject = new("Radar Grid Line");
		gameObject.layer = RenderLayer;
		gameObject.transform.SetParent(parent, false);

		RectTransform rt = gameObject.AddComponent<RectTransform>();
		rt.anchorMin = new Vector2(0f, 1f);
		rt.anchorMax = new Vector2(0f, 1f);
		rt.pivot = new Vector2(0f, 1f);
		rt.anchoredPosition = new Vector2(rect.x, -rect.y);
		rt.sizeDelta = new Vector2(rect.width, rect.height);

		Image image = gameObject.AddComponent<Image>();
		image.sprite = WhiteSprite;
		image.color = color;
		image.raycastTarget = false;
	}

	private void UpdateUavRadarLiveScreen()
	{
		if (!UavReconOverlay.TryGetSessionSnapshot(out UavReconOverlay.ReconSessionSnapshot snapshot))
		{
			SetUavRadarLinkLost();
			return;
		}

		if (_uavRadarStatusText != null)
		{
			SetTextIfChanged(_uavRadarStatusText, "ACTIVE");
			_uavRadarStatusText.color = new Color(0.58f, 0.82f, 0.36f);
		}

		float scanInterval = Mathf.Max(0.1f, snapshot.ScanIntervalSeconds);
		float sweepProgress = 1f - Mathf.Clamp01(snapshot.NextScanInSeconds / scanInterval);
		if (_uavRadarScanProgressImage != null)
		{
			_uavRadarScanProgressImage.fillAmount = sweepProgress;
		}

		if (_uavRadarSweepTransform != null)
		{
			_uavRadarSweepTransform.gameObject.SetActive(true);
			_uavRadarSweepTransform.localEulerAngles = new Vector3(0f, 0f, -360f * sweepProgress);
		}

		Player player = Singleton<GameWorld>.Instance?.MainPlayer;
		if (player?.Transform == null || _uavRadarPlot == null)
		{
			_uavRadarContactSnapshots.Clear();
			HideUavRadarBlips(0);
		}
		else
		{
			UavReconOverlay.CopyContactSnapshots(_uavRadarContactSnapshots);
			UpdateUavRadarContacts(player, Mathf.Max(1f, snapshot.RangeMeters));
		}

		if (Time.unscaledTime < _uavRadarNextTextRefreshAt)
		{
			return;
		}

		_uavRadarNextTextRefreshAt = Time.unscaledTime + UavRadarTextRefreshSeconds;
		RefreshUavRadarText(snapshot, _uavRadarContactSnapshots.Count);
	}

	private void RefreshUavRadarText(UavReconOverlay.ReconSessionSnapshot snapshot, int visibleContactCount)
	{
		int remainingSeconds = Mathf.Max(0, Mathf.CeilToInt(snapshot.RemainingSeconds));
		if (remainingSeconds != _uavRadarLastRemainingSeconds)
		{
			_uavRadarLastRemainingSeconds = remainingSeconds;
			SetTextIfChanged(_uavRadarRemainingText, $"{remainingSeconds / 60:00}:{remainingSeconds % 60:00}");
		}

		int rangeMeters = Mathf.Max(0, Mathf.RoundToInt(snapshot.RangeMeters));
		if (rangeMeters != _uavRadarLastRangeMeters)
		{
			_uavRadarLastRangeMeters = rangeMeters;
			SetTextIfChanged(_uavRadarRangeText, $"{rangeMeters} M");
		}

		if (visibleContactCount != _uavRadarLastContactCount)
		{
			_uavRadarLastContactCount = visibleContactCount;
			SetTextIfChanged(_uavRadarContactsText, visibleContactCount.ToString(CultureInfo.InvariantCulture));
		}

		int nextScanTenths = Mathf.Max(0, Mathf.CeilToInt(snapshot.NextScanInSeconds * 10f));
		if (nextScanTenths != _uavRadarLastNextScanTenths)
		{
			_uavRadarLastNextScanTenths = nextScanTenths;
			SetTextIfChanged(_uavRadarNextScanText, $"NEXT SWEEP {nextScanTenths / 10f:0.0}s");
		}
	}

	private void UpdateUavRadarContacts(Player player, float rangeMeters)
	{
		int count = _uavRadarContactSnapshots.Count;
		EnsureUavRadarBlipCapacity(count);

		Vector3 origin = player.Transform.position;
		Vector3 right = player.Transform.right;
		Vector3 forward = player.Transform.forward;
		right.y = 0f;
		forward.y = 0f;
		if (right.sqrMagnitude < 0.001f || forward.sqrMagnitude < 0.001f)
		{
			right = Vector3.right;
			forward = Vector3.forward;
		}
		else
		{
			right.Normalize();
			forward.Normalize();
		}

		for (int i = 0; i < count; i++)
		{
			UavReconOverlay.ReconContactSnapshot contact = _uavRadarContactSnapshots[i];
			Vector3 relative = contact.WorldPosition - origin;
			relative.y = 0f;
			Vector2 normalized = new(
				Vector3.Dot(relative, right) / rangeMeters,
				Vector3.Dot(relative, forward) / rangeMeters);
			if (normalized.sqrMagnitude > 1f)
			{
				normalized.Normalize();
			}

			Image blip = _uavRadarBlips[i];
			blip.enabled = true;
			blip.rectTransform.anchoredPosition = normalized * _uavRadarPlotRadius;
			Color color = contact.Color;
			color.a = Mathf.Max(0.9f, color.a);
			blip.color = color;
		}

		HideUavRadarBlips(count);
	}

	private void EnsureUavRadarBlipCapacity(int requiredCount)
	{
		while (_uavRadarBlips.Count < requiredCount && _uavRadarPlot != null)
		{
			GameObject blipObject = new($"UAV Radar Contact {_uavRadarBlips.Count + 1}");
			blipObject.layer = RenderLayer;
			blipObject.transform.SetParent(_uavRadarPlot, false);

			RectTransform rt = blipObject.AddComponent<RectTransform>();
			rt.anchorMin = new Vector2(0.5f, 0.5f);
			rt.anchorMax = new Vector2(0.5f, 0.5f);
			rt.pivot = new Vector2(0.5f, 0.5f);
			rt.sizeDelta = Vector2.one * (10f * _uavRadarUiScale);
			rt.localRotation = Quaternion.Euler(0f, 0f, 45f);

			Image image = blipObject.AddComponent<Image>();
			image.sprite = WhiteSprite;
			image.color = Color.white;
			image.raycastTarget = false;
			image.enabled = false;
			_uavRadarBlips.Add(image);
		}
	}

	private void HideUavRadarBlips(int firstHiddenIndex)
	{
		for (int i = Mathf.Max(0, firstHiddenIndex); i < _uavRadarBlips.Count; i++)
		{
			Image blip = _uavRadarBlips[i];
			if (blip != null)
			{
				blip.enabled = false;
			}
		}
	}

	private void SetUavRadarLinkLost()
	{
		if (_uavRadarStatusText != null)
		{
			SetTextIfChanged(_uavRadarStatusText, "LINK LOST");
			_uavRadarStatusText.color = new Color(0.804f, 0.620f, 0.329f);
		}

		SetTextIfChanged(_uavRadarRemainingText, "--:--");
		SetTextIfChanged(_uavRadarRangeText, "--- M");
		SetTextIfChanged(_uavRadarContactsText, "0");
		SetTextIfChanged(_uavRadarNextScanText, "NEXT SWEEP --.-s");
		if (_uavRadarScanProgressImage != null)
		{
			_uavRadarScanProgressImage.fillAmount = 0f;
		}

		if (_uavRadarSweepTransform != null)
		{
			_uavRadarSweepTransform.gameObject.SetActive(false);
		}

		_uavRadarContactSnapshots.Clear();
		HideUavRadarBlips(0);
		_uavRadarLastRemainingSeconds = int.MinValue;
		_uavRadarLastRangeMeters = int.MinValue;
		_uavRadarLastContactCount = int.MinValue;
		_uavRadarLastNextScanTenths = int.MinValue;
	}

	private static void SetTextIfChanged(Text label, string value)
	{
		if (label != null && !string.Equals(label.text, value, StringComparison.Ordinal))
		{
			label.text = value;
		}
	}

	private void ResetUavRadarUiReferences()
	{
		_uavRadarGroup = null;
		_uavRadarPlot = null;
		_uavRadarSweepTransform = null;
		_uavRadarScanProgressImage = null;
		_uavRadarStatusText = null;
		_uavRadarRemainingText = null;
		_uavRadarRangeText = null;
		_uavRadarContactsText = null;
		_uavRadarNextScanText = null;
		_uavRadarContactSnapshots.Clear();
		_uavRadarBlips.Clear();
		_uavRadarPlotRadius = 0f;
		_uavRadarUiScale = 1f;
		_uavRadarNextTextRefreshAt = 0f;
		_uavRadarLastRemainingSeconds = int.MinValue;
		_uavRadarLastRangeMeters = int.MinValue;
		_uavRadarLastContactCount = int.MinValue;
		_uavRadarLastNextScanTenths = int.MinValue;
	}

	private void UpdateDeniedReasonText()
	{
		if (_deniedReasonText != null)
		{
			_deniedReasonText.text = FireSupportPayment.GetLastPurchaseDenialTitle(_context.SupportType);
		}

		if (_deniedDetailText != null)
		{
			_deniedDetailText.text = FireSupportPayment.GetLastPurchaseDenialDetail(_context.SupportType);
		}
	}

	private string FormatLayoutCurrency(int amount)
	{
		return FormatLayoutCurrency(amount, _context.Currency);
	}

	private static string FormatLayoutCurrency(
		int amount,
		PaymentCurrency currency)
	{
		if (amount < 0)
		{
			return "SYNC";
		}

		if (!PaymentCurrencyInfo.TryParse(currency.ToString(), out _)) return "UNAVAILABLE";
		if (PaymentCurrencyInfo.IsBarter(currency)) return PaymentCurrencyInfo.FormatCode(amount, currency);
		return PaymentCurrencyInfo.GetSymbol(currency) +
		       " " +
		       Mathf.Max(0, amount).ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ');
	}

	private void SubscribeSettingChanges()
	{
		if (_settingsSubscribed)
		{
			return;
		}

		_settingsSubscribed = true;
		FireSupportPayment.SettingsChanged += OnDynamicSettingChanged;
		if (PluginSettings.StrafeRequestCostRoubles != null)
		{
			PluginSettings.StrafeRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}
		if (PluginSettings.DoubleStrafeRequestCostRoubles != null)
		{
			PluginSettings.DoubleStrafeRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.ExtractionRequestCostRoubles != null)
		{
			PluginSettings.ExtractionRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.PriorityExfilRequestCostRoubles != null)
		{
			PluginSettings.PriorityExfilRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.UavRequestCostRoubles != null)
		{
			PluginSettings.UavRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepRequestCostRoubles != null)
		{
			PluginSettings.FocusedSweepRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.MortarRequestCostRoubles != null)
		{
			PluginSettings.MortarRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.EscortRequestCostRoubles != null)
		{
			PluginSettings.EscortRequestCostRoubles.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.UavDurationSeconds != null)
		{
			PluginSettings.UavDurationSeconds.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.UavRangeMeters != null)
		{
			PluginSettings.UavRangeMeters.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepDurationSeconds != null)
		{
			PluginSettings.FocusedSweepDurationSeconds.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepScanInterval != null)
		{
			PluginSettings.FocusedSweepScanInterval.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepRangeMeters != null)
		{
			PluginSettings.FocusedSweepRangeMeters.SettingChanged += OnDynamicSettingChanged;
		}

		if (PluginSettings.OpenUavRadarKey != null)
		{
			PluginSettings.OpenUavRadarKey.SettingChanged += OnDynamicSettingChanged;
		}
	}

	private void UnsubscribeSettingChanges()
	{
		if (!_settingsSubscribed)
		{
			return;
		}

		_settingsSubscribed = false;
		FireSupportPayment.SettingsChanged -= OnDynamicSettingChanged;
		if (PluginSettings.StrafeRequestCostRoubles != null)
		{
			PluginSettings.StrafeRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}
		if (PluginSettings.DoubleStrafeRequestCostRoubles != null)
		{
			PluginSettings.DoubleStrafeRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.ExtractionRequestCostRoubles != null)
		{
			PluginSettings.ExtractionRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.PriorityExfilRequestCostRoubles != null)
		{
			PluginSettings.PriorityExfilRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.UavRequestCostRoubles != null)
		{
			PluginSettings.UavRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepRequestCostRoubles != null)
		{
			PluginSettings.FocusedSweepRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.MortarRequestCostRoubles != null)
		{
			PluginSettings.MortarRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.EscortRequestCostRoubles != null)
		{
			PluginSettings.EscortRequestCostRoubles.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.UavDurationSeconds != null)
		{
			PluginSettings.UavDurationSeconds.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.UavRangeMeters != null)
		{
			PluginSettings.UavRangeMeters.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepDurationSeconds != null)
		{
			PluginSettings.FocusedSweepDurationSeconds.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepScanInterval != null)
		{
			PluginSettings.FocusedSweepScanInterval.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.FocusedSweepRangeMeters != null)
		{
			PluginSettings.FocusedSweepRangeMeters.SettingChanged -= OnDynamicSettingChanged;
		}

		if (PluginSettings.OpenUavRadarKey != null)
		{
			PluginSettings.OpenUavRadarKey.SettingChanged -= OnDynamicSettingChanged;
		}
	}

	private void OnDynamicSettingChanged(object sender, EventArgs args)
	{
		if (_canvas == null)
		{
			return;
		}

		Rebuild(
			new UavPhoneScreenContext(
				_context.SupportType,
				FireSupportPayment.GetActiveCost(_context.SupportType),
				FireSupportPayment.GetEffectiveBalance(_context.SupportType),
				UavReconSettings.GetDurationSeconds(_context.SupportType),
				FireSupportPayment.GetActivePaymentCurrency(_context.SupportType)),
			_currentState);
	}

	private static Sprite LoadOverlaySprite(string relativePath)
	{
		if (string.IsNullOrWhiteSpace(relativePath))
		{
			return null;
		}

		if (s_overlaySprites.TryGetValue(relativePath, out Sprite cachedSprite))
		{
			return cachedSprite;
		}

		string fullPath = GetPhoneAssetPath(relativePath);
		if (!File.Exists(fullPath))
		{
			if (s_missingPhoneSprites.Add(relativePath))
			{
				FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone overlay asset missing: {fullPath}");
			}

			s_overlaySprites[relativePath] = null;
			return null;
		}

		try
		{
			byte[] bytes = File.ReadAllBytes(fullPath);
			Texture2D texture = new(2, 2, TextureFormat.RGBA32, false)
			{
				name = $"TerraGroup Phone Overlay - {Path.GetFileName(relativePath)}",
				hideFlags = HideFlags.HideAndDontSave,
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				anisoLevel = 0
			};

			if (!texture.LoadImage(bytes, markNonReadable: false))
			{
				Destroy(texture);
				FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone overlay asset failed to decode: {fullPath}");
				s_overlaySprites[relativePath] = null;
				return null;
			}

			texture.filterMode = FilterMode.Bilinear;
			texture.wrapMode = TextureWrapMode.Clamp;
			texture.anisoLevel = 0;

			Sprite sprite = Sprite.Create(
				texture,
				new Rect(0, 0, texture.width, texture.height),
				new Vector2(0.5f, 0.5f),
				100f);
			sprite.hideFlags = HideFlags.HideAndDontSave;
			s_overlaySprites[relativePath] = sprite;
			TscDiagnostics.LogLcd($"TSC phone overlay asset loaded: {relativePath} ({texture.width}x{texture.height}), alphaPreserved=true");
			return sprite;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource.LogWarning($"TerraGroup phone overlay asset load failed: {fullPath}. {ex}");
			s_overlaySprites[relativePath] = null;
			return null;
		}
	}

	private static Color PhoneScreenBackground()
	{
		return new Color(0.025f, 0.03f, 0.032f, 1f);
	}

	private static string GetPhoneAssetPath(string relativePath)
	{
		string normalizedPath = relativePath.Replace('/', Path.DirectorySeparatorChar);
		return Path.Combine(GetPluginDirectory(), PhoneAssetRoot.Replace('/', Path.DirectorySeparatorChar), normalizedPath);
	}

	private static string GetPluginDirectory()
	{
		if (!string.IsNullOrEmpty(s_pluginDirectory))
		{
			return s_pluginDirectory;
		}

		s_pluginDirectory = Path.GetDirectoryName(typeof(UavPhoneScreenRenderer).Assembly.Location) ?? string.Empty;
		return s_pluginDirectory;
	}

	private RectTransform CreateScreenRoot(string name, bool portrait = false)
	{
		GameObject rootObject = new(name);
		rootObject.layer = RenderLayer;
		rootObject.transform.SetParent(_canvas.transform, false);

		RectTransform rectTransform = rootObject.AddComponent<RectTransform>();
		rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
		rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
		rectTransform.pivot = new Vector2(0.5f, 0.5f);
		rectTransform.anchoredPosition = Vector2.zero;
		rectTransform.sizeDelta = portrait ? new Vector2(_texWidth, _texHeight) : GetRotatedRootSize();
		rectTransform.localRotation = portrait ? Quaternion.identity : Quaternion.Euler(0f, 0f, _canvasRotation);

		Image background = rootObject.AddComponent<Image>();
		background.sprite = WhiteSprite;
		background.color = PhoneScreenBackground();
		background.raycastTarget = false;

		return rectTransform;
	}

	private RectTransform AddPanel(RectTransform parent, Rect rect, Color color)
	{
		GameObject gameObject = new("Panel");
		gameObject.layer = RenderLayer;
		gameObject.transform.SetParent(parent, false);

		RectTransform rt = gameObject.AddComponent<RectTransform>();
		rt.anchorMin = new Vector2(0f, 1f);
		rt.anchorMax = new Vector2(0f, 1f);
		rt.pivot = new Vector2(0f, 1f);
		rt.anchoredPosition = new Vector2(rect.x, -rect.y);
		rt.sizeDelta = new Vector2(rect.width, rect.height);

		Image image = gameObject.AddComponent<Image>();
		image.sprite = WhiteSprite;
		image.color = color;
		image.raycastTarget = false;

		AddLine(rt, new Rect(0, 0, rect.width, 1), new Color(0.67f, 0.76f, 0.72f, 0.22f));
		AddLine(rt, new Rect(0, rect.height - 1, rect.width, 1), new Color(0.67f, 0.76f, 0.72f, 0.16f));
		AddLine(rt, new Rect(0, 0, 1, rect.height), new Color(0.67f, 0.76f, 0.72f, 0.16f));
		AddLine(rt, new Rect(rect.width - 1, 0, 1, rect.height), new Color(0.67f, 0.76f, 0.72f, 0.16f));

		return rt;
	}

	private Text AddText(
		RectTransform parent,
		string text,
		int fontSize,
		FontStyle style,
		Color color,
		Rect rect,
		TextAnchor alignment)
	{
		GameObject gameObject = new("Text");
		gameObject.layer = RenderLayer;
		gameObject.transform.SetParent(parent, false);

		RectTransform rt = gameObject.AddComponent<RectTransform>();
		rt.anchorMin = new Vector2(0f, 1f);
		rt.anchorMax = new Vector2(0f, 1f);
		rt.pivot = new Vector2(0f, 1f);
		rt.anchoredPosition = new Vector2(rect.x, -rect.y);
		rt.sizeDelta = new Vector2(rect.width, rect.height);

		Text label = gameObject.AddComponent<Text>();
		label.font = _font;
		label.text = text;
		label.fontSize = fontSize;
		label.fontStyle = style;
		label.color = color;
		label.alignment = alignment;
		label.horizontalOverflow = HorizontalWrapMode.Wrap;
		label.verticalOverflow = VerticalWrapMode.Truncate;
		label.raycastTarget = false;
		return label;
	}

	private void AddLine(RectTransform parent, Rect rect, Color color)
	{
		GameObject gameObject = new("Line");
		gameObject.layer = RenderLayer;
		gameObject.transform.SetParent(parent, false);

		RectTransform rt = gameObject.AddComponent<RectTransform>();
		rt.anchorMin = new Vector2(0f, 1f);
		rt.anchorMax = new Vector2(0f, 1f);
		rt.pivot = new Vector2(0f, 1f);
		rt.anchoredPosition = new Vector2(rect.x, -rect.y);
		rt.sizeDelta = new Vector2(rect.width, rect.height);

		Image image = gameObject.AddComponent<Image>();
		image.sprite = WhiteSprite;
		image.color = color;
		image.raycastTarget = false;
	}

	private void SetScreenState(CanvasGroup activeGroup)
	{
		SetGroup(_homeGroup, _homeGroup == activeGroup);
		SetGroup(_tacticalServicesGroup, _tacticalServicesGroup == activeGroup);
		SetGroup(_serviceCategoryGroup, _serviceCategoryGroup == activeGroup);
		SetGroup(_requestGroup, _requestGroup == activeGroup);
		SetGroup(_rotateGroup, _rotateGroup == activeGroup);
		SetGroup(_confirmPaymentGroup, _confirmPaymentGroup == activeGroup);
		SetGroup(_authorizingGroup, _authorizingGroup == activeGroup);
		SetGroup(_authorizedGroup, _authorizedGroup == activeGroup);
		SetGroup(_deniedGroup, _deniedGroup == activeGroup);
		SetGroup(_deployGroup, _deployGroup == activeGroup);
		SetGroup(_deployBootGroup, _deployBootGroup == activeGroup);
		SetGroup(_uavRadarGroup, _uavRadarGroup == activeGroup);
		SetGroup(_dangerCloseWarningGroup, _dangerCloseWarningGroup == activeGroup);
	}

	private IEnumerator FadeToStateCoroutine(TerraGroupPhoneState state, float durationSeconds)
	{
		CanvasGroup fromGroup = GetGroupForState(_currentState);
		CanvasGroup toGroup = GetGroupForState(state);
		if (toGroup == null || fromGroup == toGroup)
		{
			ShowState(state);
			yield break;
		}

		_currentState = state;
		CanvasGroup[] groups =
		{
			_homeGroup,
			_tacticalServicesGroup,
			_serviceCategoryGroup,
			_requestGroup,
			_rotateGroup,
			_confirmPaymentGroup,
			_authorizingGroup,
			_authorizedGroup,
			_deniedGroup,
			_deployGroup,
			_deployBootGroup,
			_uavRadarGroup,
			_dangerCloseWarningGroup
		};

		foreach (CanvasGroup group in groups)
		{
			if (group == null)
			{
				continue;
			}

			group.alpha = group == fromGroup ? 1f : 0f;
			group.interactable = false;
			group.blocksRaycasts = false;
		}

		float startedAt = Time.unscaledTime;
		while (Time.unscaledTime - startedAt < durationSeconds)
		{
			float t = Mathf.Clamp01((Time.unscaledTime - startedAt) / durationSeconds);
			t = Mathf.SmoothStep(0f, 1f, t);
			if (fromGroup != null)
			{
				fromGroup.alpha = 1f - t;
			}

			toGroup.alpha = t;
			yield return null;
		}

		SetScreenState(toGroup);
		HandleVisibleState(state);
		_stateFadeCoroutine = null;
	}

	private void HandleVisibleState(TerraGroupPhoneState state)
	{
		RefreshNativeState(state);
		if (state != TerraGroupPhoneState.ConfirmPaymentPortrait)
		{
			StopSwipeAnimation();
		}

		if (state == TerraGroupPhoneState.Denied)
		{
			UpdateDeniedReasonText();
		}

		if (state == TerraGroupPhoneState.UavRadarLive)
		{
			_uavRadarNextTextRefreshAt = 0f;
			UpdateUavRadarLiveScreen();
		}

		if (state == TerraGroupPhoneState.DangerCloseWarning)
		{
			_dangerCloseLastEtaSeconds = int.MinValue;
			UpdateDangerCloseWarningScreen();
		}
	}

	private CanvasGroup GetGroupForState(TerraGroupPhoneState state)
	{
		return state switch
		{
			TerraGroupPhoneState.Home => _homeGroup,
			TerraGroupPhoneState.TacticalServices => _tacticalServicesGroup,
			TerraGroupPhoneState.ServiceCategory => _serviceCategoryGroup,
			TerraGroupPhoneState.ServiceReview => _requestGroup,
			TerraGroupPhoneState.RotateToConfirm => _rotateGroup,
			TerraGroupPhoneState.ConfirmPaymentPortrait => _confirmPaymentGroup,
			TerraGroupPhoneState.Authorizing => _authorizingGroup,
			TerraGroupPhoneState.Authorized => _authorizedGroup,
			TerraGroupPhoneState.Denied => _deniedGroup,
			TerraGroupPhoneState.DeploySelect => _deployGroup,
			TerraGroupPhoneState.DeployBoot => _deployBootGroup,
			TerraGroupPhoneState.UavRadarLive => _uavRadarGroup,
			TerraGroupPhoneState.DangerCloseWarning => _dangerCloseWarningGroup,
			_ => _homeGroup
		};
	}

	private static void SetGroup(CanvasGroup group, bool active)
	{
		if (group == null)
		{
			return;
		}

		group.alpha = active ? 1f : 0f;
		group.interactable = false;
		group.blocksRaycasts = false;
	}

	public void StopConfirmSwipeAnimation()
	{
		StopSwipeAnimation();
	}

	public void SetConfirmSwipeAnimationProgress(float progress)
	{
		if (_nativeSwipeArrow == null)
		{
			return;
		}

		StopSwipeAnimation();
		SetSwipeArrowProgress(progress);
	}

	private void StopSwipeAnimation()
	{
		if (_nativeSwipeVisual != null) _nativeSwipeVisual.alpha = 0f;
	}

	private void SetSwipeArrowProgress(float progress)
	{
		SetNativeSwipeProgress(progress);
	}

	private static float ComputeSwipeArrowAlpha(float progress)
	{
		if (progress <= 0f || progress >= 1f)
		{
			return 0f;
		}

		float fadeIn = Mathf.Clamp01(progress / 0.18f);
		float fadeOut = Mathf.Clamp01((1f - progress) / 0.18f);
		return Mathf.SmoothStep(0f, 1f, Mathf.Min(fadeIn, fadeOut));
	}

	private Vector2 GetRotatedRootSize()
	{
		bool perpendicular = Mathf.Abs(((_canvasRotation % 180f) + 180f) % 180f - 90f) < 0.5f;
		return perpendicular
			? new Vector2(_texHeight, _texWidth)
			: new Vector2(_texWidth, _texHeight);
	}

	private static (int width, int height) ComputeRTDimensions(Renderer renderer, float canvasRotation)
	{
		float meshAspect = ComputeMeshAspect(renderer);
		bool perpendicular = Mathf.Abs(((canvasRotation % 180f) + 180f) % 180f - 90f) < 0.5f;
		float texAspect = perpendicular ? 1f / meshAspect : meshAspect;

		if (texAspect >= 1f)
		{
			return (LongSide, Mathf.Max(MinSide, Mathf.RoundToInt(LongSide / texAspect)));
		}

		return (Mathf.Max(MinSide, Mathf.RoundToInt(LongSide * texAspect)), LongSide);
	}

	private static float ComputeMeshAspect(Renderer renderer)
	{
		if (renderer == null)
		{
			return 1.6f;
		}

		Mesh mesh = null;
		MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
		if (meshFilter != null)
		{
			mesh = meshFilter.sharedMesh;
		}
		else if (renderer is SkinnedMeshRenderer skinnedMeshRenderer)
		{
			mesh = skinnedMeshRenderer.sharedMesh;
		}

		if (mesh == null)
		{
			return 1.6f;
		}

		Vector3 size = mesh.bounds.size;
		float[] dimensions = { size.x, size.y, size.z };
		Array.Sort(dimensions);
		return dimensions[1] < 0.0001f ? 1.6f : Mathf.Max(1f, dimensions[2] / dimensions[1]);
	}

	private static string GetServiceTitle(ESupportType supportType)
	{
		return supportType switch
		{
			ESupportType.Extract => "UH-60 EXTRACTION",
			ESupportType.PriorityExfil => "UH-60 CARGO TRANSFER",
			ESupportType.Strafe => "A-10 STRAFE",
			ESupportType.DoubleStrafe => "A-10 DOUBLE PASS",
			ESupportType.Uav => "UAV RECON",
			ESupportType.FocusedSweep => "FOCUSED SWEEP",
			ESupportType.Mortar => "MORTAR STRIKE",
			ESupportType.Escort => "COVERED EXTRACTION",
			ESupportType.Fulton => "FULTON SKYHOOK",
			_ => "FIRE SUPPORT"
		};
	}

	private static string GetServiceDescription(ESupportType supportType)
	{
		return supportType switch
		{
			ESupportType.Extract => "Authorize helicopter pickup. Aim to mark the LZ.",
			ESupportType.PriorityExfil => "Dispatch cargo pickup. Handling is charged when items are loaded.",
			ESupportType.Strafe => "Authorize autocannon pass. Aim to mark the gun run.",
			ESupportType.DoubleStrafe => "Authorize two autocannon passes. Aim to mark the gun run.",
			ESupportType.Uav => "Authorize local recon scan from the Uplink.",
			ESupportType.FocusedSweep => "Authorize narrow fast-refresh recon from the Uplink.",
			ESupportType.Mortar => "Authorize a mortar strike. Aim to mark the target.",
			ESupportType.Escort => "Authorize a covered pickup. Aim to mark the LZ.",
			ESupportType.Fulton => "Balloon line pickup by fixed-wing aircraft at your position. Needs open sky.",
			_ => "Authorize tactical support."
		};
	}

	private string FormatCurrency(int amount)
	{
		return FormatCurrency(amount, _context.Currency);
	}

	private static string FormatCurrency(int amount, PaymentCurrency currency)
	{
		if (amount < 0)
		{
			return "SYNC";
		}

		return PaymentCurrencyInfo.TryParse(currency.ToString(), out _) ? PaymentCurrencyInfo.Format(amount, currency) : "UNAVAILABLE";
	}

	private static Color Amber()
	{
		return new Color(0.95f, 0.68f, 0.34f, 1f);
	}

	private static Sprite WhiteSprite
	{
		get
		{
			if (s_whiteSprite == null)
			{
				Texture2D texture = new(1, 1, TextureFormat.RGBA32, false)
				{
					hideFlags = HideFlags.HideAndDontSave,
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp
				};
				texture.SetPixel(0, 0, Color.white);
				texture.Apply();

				s_whiteSprite = Sprite.Create(texture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f));
				s_whiteSprite.hideFlags = HideFlags.HideAndDontSave;
			}

			return s_whiteSprite;
		}
	}
}
