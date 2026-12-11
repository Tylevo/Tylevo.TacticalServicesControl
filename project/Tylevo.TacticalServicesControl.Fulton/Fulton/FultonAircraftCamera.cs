using EFT;
using EFT.CameraControl;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.Visual;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using NQuaternion = System.Numerics.Quaternion;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The aircraft camera (round 12, for recording): a picture-in-picture feed from the pickup aircraft in a corner of the
/// screen while it is in the air, looking at you (<see cref="FultonAircraftCameraPolicy"/>: a wide lens under the belly,
/// the fuselage, nacelles and nose across the top of the picture as it comes in, looking back down the line at you once it
/// has passed over you, the horizon level). It is a second camera of its own, drawn just before the game's into a texture shown on its own overlay, under
/// the ride's fade to black; the game's camera and your view are not touched. For its render only your player is drawn
/// as from outside (<see cref="FultonOutsideView"/>: in first person EFT draws your torso, head and what you wear as
/// shadows only, with a separate pair of first-person arms) and the line is sized for its lens
/// (<see cref="FultonTether.WidthFor"/>); both are put back as soon as it has drawn. Round 16: it draws with the game
/// camera's look (<see cref="FultonCameraLook"/>: EFT's exposure, tone mapping, haze, brightness and sharpening), copied
/// onto it when it comes on ("Aircraft camera look" in F12). Round 18: it is lit as the game lights its own cameras
/// (<see cref="FultonCameraLighting"/>: EFT's ambient light and lamps, which it hands only your view and the scope's camera;
/// without them the feed had the sun alone, "Aircraft camera lighting" in F12). "Aircraft camera" (off), its key,
/// corner and size are in F12 (Fulton Skyhook (Developer)). Cosmetic: a failure is logged once, puts back everything it
/// changed and ends the feed for that pickup.
/// </summary>
internal sealed class FultonAircraftCamera : MonoBehaviour
{
	/// <summary>The overlay's order: over EFT's HUD (1), under the ride's fade to black (32000) and the countdown kept over it.</summary>
	public const int CanvasOrder = 2900;
	/// <summary>Near the lens, m: the belly is half a metre over the lens and in the picture, the line a metre beside it.</summary>
	private const float NearClip = 0.15f;
	/// <summary>The far plane: at least the game camera's, out past you by this, up to <see cref="MaxFar"/>, m.</summary>
	private const float FarPastTarget = 400f;
	private const float MaxFar = 8000f;
	/// <summary>The dark frame round the picture, pixels.</summary>
	private const float Border = 3f;
	/// <summary>The close-up's clearance test: a sphere this big, m, from you toward the lens.</summary>
	private const float ClearanceRadius = 0.3f;

	private static FultonAircraftCamera s_instance;

	private readonly FultonOutsideView _outside = new();
	private readonly StringBuilder _text = new();
	private FultonSequence _sequence;
	private FultonSequence _failedFor;
	private GameObject _root;
	private Camera _camera;
	private FultonCameraLighting _lighting;
	private RenderTexture _texture;
	private RectTransform _frame;
	private RawImage _image;
	private TextMeshProUGUI _label;
	private TextMeshProUGUI _range;
	private TextMeshProUGUI _rec;
	private FultonAircraftCameraState _state;
	private FultonAircraftCameraView _view;
	private bool _hasView;
	private bool _rendering;
	private FultonTether _sizedLine;
	private int _steppedFrame = -1;
	private int _laidOutWidth;
	private int _laidOutHeight;
	private float _laidOutSize = float.NaN;
	private FultonInsetCorner _laidOutCorner;
	private float _baseFar = 1000f;
	private FultonAircraftCameraMount? _labelMount;
	private int _labelRange = -1;
	/// <summary>Round 19: the zoom as last logged (-1: not yet; 0 wide, 1 part way, 2 close up).</summary>
	private int _zoomPhase = -1;

	/// <summary>Whether the feed is on screen now.</summary>
	public static bool IsShowing => s_instance != null && s_instance._root != null;

	private void Awake()
	{
		s_instance = this;
	}

	private void OnDestroy()
	{
		Stop("the plugin was unloaded");
		if (ReferenceEquals(s_instance, this))
		{
			s_instance = null;
		}
	}

	private void Update()
	{
		try
		{
			if (FultonSettings.IsInitialized && FultonHotkey.Pressed(FultonSettings.AircraftCameraKey))
			{
				Toggle();
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft camera key failed: {ex.Message}");
		}
	}

	private void LateUpdate()
	{
		try
		{
			Tick();
		}
		catch (Exception ex)
		{
			Fail(ex);
		}
	}

	/// <summary>Raid teardown: the feed goes with the raid (everything its render changed is back already).</summary>
	public static void StopForTeardown(string reason)
	{
		s_instance?.Stop(reason);
	}

	private static void Toggle()
	{
		bool on = !FultonSettings.AircraftCamera.Value;
		FultonSettings.AircraftCamera.Value = on;
		string key = FultonSettings.AircraftCameraKey.Value.ToString();
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton aircraft camera turned {(on ? "on" : "off")} ({key}).");
		Notify(on
			? $"[DEV] Aircraft camera on: a feed from the pickup aircraft while it is in the air. {key} again to hide it."
			: "[DEV] Aircraft camera off.");
	}

	/// <summary>Once a frame, after the frame's updates: on for a pickup with its aircraft in the air, laid out, labelled.</summary>
	private void Tick()
	{
		FultonSequence sequence = FultonSequence.Active;
		bool on = FultonSettings.IsInitialized && FultonSettings.AircraftCamera.Value;
		if (!on || sequence == null || ReferenceEquals(sequence, _failedFor) || !sequence.TryGetAircraftPose(out _, out _) ||
		    !sequence.TryGetCameraTarget(out _))
		{
			if (_root != null)
			{
				Stop(!on ? "turned off" : sequence == null ? "the pickup is over" : "the aircraft is gone");
			}

			return;
		}

		if (!ReferenceEquals(sequence, _sequence))
		{
			if (_root != null)
			{
				Stop("another pickup");
			}

			_sequence = sequence;
			_state = default;
			_hasView = false;
		}

		if (_root == null && !Build())
		{
			return;
		}

		Layout();
		Label();
	}

	/// <summary>The lens, its texture and the overlay; false (tried again next frame) while the game has no camera.</summary>
	private bool Build()
	{
		Camera main = CameraManager.Instance != null ? CameraManager.Instance.Camera : null;
		if (main == null)
		{
			main = Camera.main;
		}

		if (main == null)
		{
			return false;
		}

		_root = new GameObject("TSC Fulton Aircraft Camera");
		var lensObject = new GameObject("TSC Fulton Aircraft Camera Lens");
		// Built inactive: the game camera's look is copied onto it before any of its effects wakes (FultonCameraLook).
		lensObject.SetActive(false);
		lensObject.transform.SetParent(_root.transform, false);
		_camera = lensObject.AddComponent<Camera>();
		_camera.enabled = false;
		// The game camera's settings (what it draws, how it clears, its rendering path), not its components or command buffers.
		_camera.CopyFrom(main);
		// Not the game's camera: EFT and the mod ask Camera.main and CameraManager for the view.
		lensObject.tag = "Untagged";
		_camera.targetTexture = null;
		// Its own projection from its own field of view and texture (not one the game camera had set, e.g. for jitter), plain
		// lens properties, and no per-layer cull distances: you are drawn at any range within its far plane.
		_camera.usePhysicalProperties = false;
		_camera.ResetProjectionMatrix();
		_camera.ResetWorldToCameraMatrix();
		_camera.ResetCullingMatrix();
		_camera.layerCullDistances = new float[32];
		_camera.layerCullSpherical = false;
		_camera.depth = main.depth - 1f;
		_camera.stereoTargetEye = StereoTargetEyeMask.None;
		_camera.allowMSAA = false;
		_camera.allowHDR = false;
		_camera.useOcclusionCulling = true;
		_camera.nearClipPlane = NearClip;
		_baseFar = Mathf.Max(1000f, main.farClipPlane);
		_camera.farClipPlane = _baseFar;
		if (_camera.clearFlags is CameraClearFlags.Depth or CameraClearFlags.Nothing)
		{
			// A texture of its own has nothing under it to keep.
			_camera.clearFlags = CameraClearFlags.SolidColor;
			_camera.backgroundColor = RenderSettings.fogColor;
		}

		lensObject.AddComponent<FultonAircraftLens>().Owner = this;
		// Round 16: the game camera's look (its exposure and tone mapping, the atmosphere's haze, brightness and sharpening are
		// image effects on the game camera, which CopyFrom does not carry: without them the feed was dark, as through sunglasses).
		string look = "off (setting)";
		if (FultonSettings.AircraftCameraLook?.Value ?? true)
		{
			look = FultonCameraLook.CopyOnto(main, _camera);
			lensObject.GetComponent<FultonAircraftLens>().RestoresGlobals = lensObject.GetComponent<FultonCameraLookEnd>() != null;
		}

		lensObject.SetActive(true);
		if (lensObject.GetComponent<FultonCameraLookEnd>() != null)
		{
			FultonCameraLook.Wake(lensObject);
		}

		BuildOverlay();
		_laidOutWidth = 0;
		Layout();
		// Round 18: lit as the game lights its own cameras, its texture set (FultonCameraLighting): EFT's ambient light and
		// lamps are handed only your view and the scope's camera, and without them the feed had the sun alone.
		string lighting = "off (setting)";
		if (FultonSettings.AircraftCameraLighting?.Value ?? true)
		{
			try
			{
				_lighting = FultonCameraLighting.Attach(_camera, out lighting);
				lensObject.GetComponent<FultonAircraftLens>().Lighting = _lighting;
			}
			catch (Exception ex)
			{
				_lighting = null;
				lighting = $"none ({ex.GetType().Name}: {ex.Message})";
			}
		}

		_camera.enabled = true;
		FireSupportPlugin.LogSource?.LogInfo(
			$"TSC Fulton aircraft camera on: {_texture.width}x{_texture.height} in the {_laidOutCorner} corner; " +
			$"from the game's camera: clear {main.clearFlags}, {main.actualRenderingPath}, HDR {main.allowHDR}, far {main.farClipPlane:0} m, " +
			$"mask 0x{main.cullingMask:X8}, its components: {Components(main)}; its look on the feed: {look}; " +
			$"the game's lighting it is handed to: {lighting}.");
		return true;
	}

	private void BuildOverlay()
	{
		var canvasObject = new GameObject("TSC Fulton Aircraft Camera Overlay");
		canvasObject.transform.SetParent(_root.transform, false);
		var canvas = canvasObject.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = CanvasOrder;
		var scaler = canvasObject.AddComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
		scaler.scaleFactor = 1f;

		var frameObject = new GameObject("Frame");
		frameObject.transform.SetParent(canvasObject.transform, false);
		_frame = frameObject.AddComponent<RectTransform>();
		Image back = frameObject.AddComponent<Image>();
		back.color = new Color(0f, 0f, 0f, 0.85f);
		back.raycastTarget = false;

		var feedObject = new GameObject("Feed");
		feedObject.transform.SetParent(frameObject.transform, false);
		RectTransform feed = feedObject.AddComponent<RectTransform>();
		feed.anchorMin = Vector2.zero;
		feed.anchorMax = Vector2.one;
		feed.offsetMin = new Vector2(Border, Border);
		feed.offsetMax = new Vector2(-Border, -Border);
		_image = feedObject.AddComponent<RawImage>();
		_image.color = Color.white;
		_image.raycastTarget = false;

		_label = MakeText(feed, "Label", TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Color(1f, 1f, 1f, 0.9f));
		_rec = MakeText(feed, "Rec", TextAlignmentOptions.TopRight, new Vector2(1f, 1f), new Color(1f, 0.23f, 0.2f, 1f));
		_rec.text = "REC";
		_range = MakeText(feed, "Range", TextAlignmentOptions.BottomLeft, new Vector2(0f, 0f), new Color(1f, 1f, 1f, 0.9f));
		_labelMount = null;
		_labelRange = -1;
	}

	private static TextMeshProUGUI MakeText(RectTransform parent, string name, TextAlignmentOptions alignment, Vector2 corner, Color color)
	{
		var textObject = new GameObject(name);
		textObject.transform.SetParent(parent, false);
		RectTransform rect = textObject.AddComponent<RectTransform>();
		rect.anchorMin = corner;
		rect.anchorMax = corner;
		rect.pivot = corner;
		TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
		text.alignment = alignment;
		text.color = color;
		text.fontStyle = FontStyles.Bold;
		text.enableWordWrapping = false;
		text.overflowMode = TextOverflowModes.Overflow;
		text.raycastTarget = false;
		try
		{
			text.outlineWidth = 0.2f;
			text.outlineColor = new Color32(0, 0, 0, 200);
		}
		catch (Exception)
		{
			// A font without an outline: the frame's dark corners carry it.
		}

		return text;
	}

	/// <summary>Size, corner and texture for the screen and the settings, when either has changed.</summary>
	private void Layout()
	{
		int width = Screen.width;
		int height = Screen.height;
		float size = FultonSettings.AircraftCameraSize?.Value ?? FultonAircraftCameraPolicy.DefaultSize;
		FultonInsetCorner corner = FultonSettings.AircraftCameraCorner?.Value ?? FultonInsetCorner.TopLeft;
		if (_texture != null && width == _laidOutWidth && height == _laidOutHeight && size.Equals(_laidOutSize) && corner == _laidOutCorner)
		{
			return;
		}

		_laidOutWidth = width;
		_laidOutHeight = height;
		_laidOutSize = size;
		_laidOutCorner = corner;
		NVector2 inset = FultonAircraftCameraPolicy.InsetSize(width, height, size);
		FultonAircraftCameraPolicy.Place(corner, height, out NVector2 anchor, out NVector2 offset);
		var unityAnchor = new Vector2(anchor.X, anchor.Y);
		_frame.anchorMin = unityAnchor;
		_frame.anchorMax = unityAnchor;
		_frame.pivot = unityAnchor;
		_frame.anchoredPosition = new Vector2(offset.X, offset.Y);
		_frame.sizeDelta = new Vector2(inset.X, inset.Y);

		float pad = Mathf.Max(4f, inset.Y * 0.03f);
		float fontSize = Mathf.Max(11f, Mathf.Round(inset.Y * 0.055f));
		foreach (TextMeshProUGUI text in new[] { _label, _rec, _range })
		{
			text.fontSize = fontSize;
			RectTransform rect = text.rectTransform;
			rect.sizeDelta = new Vector2(inset.X * 0.7f, fontSize * 1.4f);
			Vector2 c = rect.pivot;
			rect.anchoredPosition = new Vector2(c.x > 0.5f ? -pad : pad, c.y > 0.5f ? -pad : pad);
		}

		FultonAircraftCameraPolicy.TextureSize(inset.Y - 2f * Border, out int textureWidth, out int textureHeight);
		if (_texture != null && _texture.width == textureWidth && _texture.height == textureHeight)
		{
			return;
		}

		RenderTexture old = _texture;
		_texture = new RenderTexture(textureWidth, textureHeight, 24, RenderTextureFormat.ARGB32)
		{
			name = "TSC.FultonAircraftCamera",
			useMipMap = false,
			autoGenerateMips = false,
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp,
			antiAliasing = 1
		};
		_texture.Create();
		_camera.targetTexture = _texture;
		// The picture's shape from its texture, not the screen's the game camera had.
		_camera.ResetAspect();
		_image.texture = _texture;
		if (old != null)
		{
			old.Release();
			Destroy(old);
		}
	}

	/// <summary>The callsign and lens, REC blinking, the range: rebuilt only when what they read changes.</summary>
	private void Label()
	{
		if (_rec != null)
		{
			_rec.alpha = Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f ? 1f : 0.25f;
		}

		if (!_hasView || _label == null || _range == null)
		{
			return;
		}

		if (_labelMount != _view.Mount)
		{
			_labelMount = _view.Mount;
			_label.text = $"{FultonCallouts.Callsign.ToUpperInvariant()} - {(_view.Mount == FultonAircraftCameraMount.Belly ? "BELLY" : "TAIL")} CAM";
		}

		int range = float.IsFinite(_view.Distance) ? Mathf.RoundToInt(_view.Distance < 1000f ? _view.Distance : _view.Distance / 100f) : -2;
		if (range != _labelRange)
		{
			_labelRange = range;
			_range.text = "RNG " + FultonAircraftCameraPolicy.Range(_view.Distance);
		}
	}

	/// <summary>
	/// Just before the lens draws (its OnPreCull, after every update of the frame): it is put on the aircraft where the policy
	/// has it, looking at you, and for this render your player is drawn as from outside and the line sized for it.
	/// </summary>
	internal void BeforeRender()
	{
		if (_rendering)
		{
			AfterRender();
		}

		if (_camera == null || _sequence == null)
		{
			return;
		}

		try
		{
			_rendering = true;
			if (!_sequence.TryGetAircraftPose(out Vector3 lockPoint, out Quaternion rotation) || !_sequence.TryGetCameraTarget(out Vector3 target))
			{
				return;
			}

			FultonAircraftCameraMounts mounts = _sequence.CameraMounts;
			float dt = _steppedFrame == Time.frameCount ? 0f : Time.deltaTime;
			_steppedFrame = Time.frameCount;
			// Round 17: close up on you by default (FultonAircraftCameraPolicy.CloseDistance), round 12's wide lens with the setting off.
			// Round 19: the wide lens far out, zooming in on you as the aircraft comes in, back out as it goes (FultonAircraftCameraPolicy.ZoomShare).
			bool closeUp = FultonSettings.AircraftCameraCloseUp?.Value ?? true;
			float zoomFrom = FultonSettings.AircraftCameraZoomFrom?.Value ?? FultonAircraftCameraPolicy.DefaultZoomFrom;
			float zoomTo = FultonSettings.AircraftCameraZoomTo?.Value ?? FultonAircraftCameraPolicy.DefaultZoomTo;
			float clearance = closeUp ? Clearance(target, ToU(FultonAircraftCameraPolicy.LensFor(_state, ToN(lockPoint), ToN(rotation), ToN(target), mounts))) : float.PositiveInfinity;
			FultonAircraftCameraView view = FultonAircraftCameraPolicy.Step(ref _state, ToN(lockPoint), ToN(rotation), ToN(target), mounts, dt, closeUp, clearance, zoomFrom, zoomTo);
			float share = closeUp ? FultonAircraftCameraPolicy.ZoomShare(view.Distance, zoomFrom, zoomTo) : 0f;
			if (view.Cut)
			{
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton aircraft camera: {(_hasView ? "cut to" : "starts on")} the {(view.Mount == FultonAircraftCameraMount.Belly ? "belly" : "tail")} lens " +
					$"(at {mounts.Offset(view.Mount)} from the lock), {FultonAircraftCameraPolicy.Range(view.Distance)} from you, {view.FieldOfView:0.0} degrees" +
					$"{(closeUp ? $", zoomed in {share:0.00} (drawn from {FultonAircraftCameraPolicy.Range(NVector3.Distance(view.Position, ToN(target)))})" : string.Empty)}.");
			}

			LogZoom(closeUp, share, view.Distance, zoomFrom, zoomTo);

			_view = view;
			_hasView = true;
			Vector3 eye = ToU(view.Position);
			Vector3 look = ToU(view.Look);
			Vector3 up = ToU(view.Up);
			_camera.transform.SetPositionAndRotation(eye, look.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(look, up) : rotation);
			_camera.fieldOfView = view.FieldOfView;
			_camera.farClipPlane = Mathf.Clamp(view.Distance + FarPastTarget, _baseFar, MaxFar);
			_outside.Begin(_sequence.CameraPlayer, _sequence.CameraHarness);
			_sizedLine = _sequence.CameraTether;
			_sizedLine?.WidthFor(eye, FultonAircraftCameraPolicy.LineWidthPerMetre(view.FieldOfView, _texture != null ? _texture.height : 360));
		}
		catch (Exception ex)
		{
			AfterRender();
			Fail(ex);
		}
	}

	/// <summary>
	/// How far the line from you toward the lens is clear, m (infinity: all of it): the close-up, and round 19's zoom once it has
	/// left the lens, are drawn short of a tree, a wall or the ground in the way (the follow camera's own obstacle test).
	/// </summary>
	private static float Clearance(Vector3 target, Vector3 lens)
	{
		Vector3 toLens = lens - target;
		float length = toLens.magnitude;
		if (!(length > 0.05f))
		{
			return float.PositiveInfinity;
		}

		return Physics.SphereCast(target, ClearanceRadius, toLens.normalized, out RaycastHit hit, length, FultonSiteValidator.ObstacleMask, QueryTriggerInteraction.Ignore)
			? hit.distance
			: float.PositiveInfinity;
	}

	/// <summary>Round 19: the log says where the zoom starts and ends, each way (wide, part way in or out, close up).</summary>
	private void LogZoom(bool closeUp, float share, float distance, float zoomFrom, float zoomTo)
	{
		int phase = !closeUp ? -1 : share <= 0f ? 0 : share >= 1f ? 2 : 1;
		if (phase == _zoomPhase)
		{
			return;
		}

		int was = _zoomPhase;
		_zoomPhase = phase;
		string range = FultonAircraftCameraPolicy.Range(distance);
		string text = phase switch
		{
			0 => $"the wide lens, the aircraft {range} from you (it zooms in on you from {FultonAircraftCameraPolicy.Range(zoomFrom)})",
			1 when was == 2 => $"zooming back out, the aircraft {range} from you",
			1 => $"zooming in on you, the aircraft {range} from you (all the way in by {FultonAircraftCameraPolicy.Range(zoomTo)})",
			2 => $"close up on you, the aircraft {range} from you",
			_ => null
		};

		if (text != null)
		{
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton aircraft camera: {text}.");
		}
	}

	/// <summary>Right after the lens has drawn (its OnPostRender): everything its render changed, put back.</summary>
	internal void AfterRender()
	{
		if (!_rendering)
		{
			return;
		}

		_rendering = false;
		try
		{
			_outside.End();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft camera: your player could not be put back after its render: {ex.Message}");
		}

		try
		{
			_sizedLine?.RestoreWidth();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft camera: the line's width could not be put back: {ex.Message}");
		}

		_sizedLine = null;
	}

	private void Fail(Exception ex)
	{
		FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft camera stopped for this pickup (it is only a picture; the pickup goes on): {ex}");
		_failedFor = _sequence;
		Stop("failed");
	}

	/// <summary>Takes the feed down; whatever a render had changed is back first.</summary>
	private void Stop(string reason)
	{
		AfterRender();
		if (_root == null)
		{
			_hasView = false;
			return;
		}

		int cuts = _state.Cuts;
		try
		{
			if (_camera != null)
			{
				_camera.enabled = false;
				_camera.targetTexture = null;
				// Round 18: out of the game's lighting's tables, what it made for the lens freed, before the lens goes.
				if (_lighting != null)
				{
					try
					{
						_lighting.Detach();
					}
					catch (Exception ex)
					{
						FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft camera: could not take it out of the game's lighting: {ex.Message}");
					}
				}

				// The game camera's look copied onto the lens gives back what it was given before it goes (FultonCameraLook).
				try
				{
					FultonCameraLook.Release(_camera.gameObject);
				}
				catch (Exception ex)
				{
					FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft camera: its copy of the game camera's look could not be let go: {ex.Message}");
				}
			}

			Destroy(_root);
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton aircraft camera could not be taken down cleanly: {ex.Message}");
		}

		if (_texture != null)
		{
			_texture.Release();
			Destroy(_texture);
		}

		_root = null;
		_camera = null;
		_lighting = null;
		_texture = null;
		_frame = null;
		_image = null;
		_label = null;
		_range = null;
		_rec = null;
		_hasView = false;
		_state = default;
		_zoomPhase = -1;
		FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton aircraft camera off ({reason}); it cut between the lenses {cuts} time{(cuts == 1 ? string.Empty : "s")}.");
	}

	private static string Components(Camera camera)
	{
		var sb = new StringBuilder();
		foreach (Component component in camera.GetComponents<Component>())
		{
			if (component == null || component is Transform || component is Camera)
			{
				continue;
			}

			if (sb.Length > 0)
			{
				sb.Append(", ");
			}

			sb.Append(component.GetType().Name);
			if (component is Behaviour { enabled: false })
			{
				sb.Append(" (off)");
			}
		}

		return sb.Length > 0 ? sb.ToString() : "none";
	}

	private static void Notify(string message)
	{
		try
		{
			NotificationManager.DisplayMessageNotification(message, ENotificationDurationType.Default, ENotificationIconType.Default, null);
		}
		catch (Exception)
		{
		}
	}

	private static NVector3 ToN(Vector3 v) => new(v.x, v.y, v.z);

	private static NQuaternion ToN(Quaternion q) => new(q.x, q.y, q.z, q.w);

	private static Vector3 ToU(NVector3 v) => new(v.X, v.Y, v.Z);
}

/// <summary>On the aircraft camera's lens: hands its render to <see cref="FultonAircraftCamera"/> and puts it all back after.</summary>
internal sealed class FultonAircraftLens : MonoBehaviour
{
	internal FultonAircraftCamera Owner;
	/// <summary>Whether the lens has the game camera's look, whose render the shaders' globals are put back after (FultonCameraLook).</summary>
	internal bool RestoresGlobals;
	/// <summary>Round 18: the game's own lighting, handed the lens's camera while it draws (FultonCameraLighting).</summary>
	internal FultonCameraLighting Lighting;

	/// <summary>Called for every camera's render: only the lens's own is handed to the game's lighting, as EFT hands its own.</summary>
	private void OnRenderObject()
	{
		FultonCameraLighting lighting = Lighting;
		if (lighting != null && Camera.current == lighting.Camera)
		{
			lighting.OnRender();
		}
	}

	private void OnPreCull()
	{
		if (RestoresGlobals)
		{
			FultonCameraLook.Capture();
		}

		if (Owner != null)
		{
			Owner.BeforeRender();
		}
	}

	private void OnPostRender()
	{
		if (Owner != null)
		{
			Owner.AfterRender();
		}
	}

	/// <summary>Never left half changed: a lens turned off between the two puts everything back.</summary>
	private void OnDisable()
	{
		if (Owner != null)
		{
			Owner.AfterRender();
		}
	}
}

/// <summary>
/// For one camera's render (the aircraft camera's): the player drawn as from outside, then put back exactly as it was. In
/// first person EFT draws its own player's torso, head and what is worn on them as shadows only, with a separate pair of
/// first-person arms and the watch (PlayerBody.UpdatePlayerRenders, Dress.AdjustShadowMode); the rig's first-person body
/// draws the torso and its gear from the brace (<see cref="FultonFirstPersonBody"/>), and the harness is shadows only in
/// first person before the brace or hidden part by part near the lens. For this render everything of the player's and
/// the harness's that is shadows only is drawn, parts hidden near the game's lens are shown, and the first-person arms and
/// the watch are not drawn; after it every renderer it changed has its mode and its switch back. In third person nothing
/// is shadows only and it changes nothing. Allocates nothing in a frame.
/// </summary>
internal sealed class FultonOutsideView
{
	private static readonly FieldInfo WatchesField = AccessTools.Field(typeof(PlayerBody), "_watches");

	private readonly List<Renderer> _drawn = new();
	private readonly List<Renderer> _hidden = new();
	private readonly List<Renderer> _shown = new();
	private readonly List<Renderer> _scratch = new();
	private readonly Action<Renderer> _drawHarness;

	public FultonOutsideView()
	{
		_drawHarness = DrawAndShow;
	}

	/// <summary>Whether something is changed now (between <see cref="Begin"/> and <see cref="End"/>).</summary>
	public bool IsChanged => _drawn.Count + _hidden.Count + _shown.Count > 0;

	public void Begin(Player player, FultonHarnessProp harness)
	{
		End();
		try
		{
			PlayerBody body = player != null ? player.PlayerBody : null;
			if (body != null)
			{
				foreach (KeyValuePair<EBodyModelPart, LoddedSkin> pair in body.BodySkins)
				{
					var lods = pair.Value != null ? pair.Value._lods : null;
					if (lods == null)
					{
						continue;
					}

					foreach (var lod in lods)
					{
						SkinnedMeshRenderer renderer = lod != null ? lod.SkinnedMeshRenderer : null;
						if (pair.Key == EBodyModelPart.Hands)
						{
							// The first-person arms: the body's own arms are drawn instead.
							Hide(renderer);
						}
						else
						{
							Draw(renderer);
						}
					}
				}

				foreach (PlayerBody.SlotView view in body.SlotViews.GetValuesEnumerator())
				{
					if (view?.Dresses == null)
					{
						continue;
					}

					foreach (Dress dress in view.Dresses)
					{
						// Unity's null: a destroyed piece is skipped.
						Renderer[] renderers = dress != null ? dress.Renderers : null;
						if (renderers == null)
						{
							continue;
						}

						foreach (Renderer renderer in renderers)
						{
							Draw(renderer);
						}
					}
				}

				if (WatchesField?.GetValue(body) is Component watches && watches != null && watches.gameObject.activeInHierarchy)
				{
					watches.GetComponentsInChildren(false, _scratch);
					foreach (Renderer renderer in _scratch)
					{
						Hide(renderer);
					}

					_scratch.Clear();
				}
			}

			harness?.ForEachRenderer(_drawHarness);
		}
		catch (Exception)
		{
			End();
			throw;
		}
	}

	/// <summary>Every renderer changed, back as it was (one gone with the raid is skipped).</summary>
	public void End()
	{
		foreach (Renderer renderer in _drawn)
		{
			if (renderer != null)
			{
				renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
			}
		}

		foreach (Renderer renderer in _hidden)
		{
			if (renderer != null)
			{
				renderer.enabled = true;
			}
		}

		foreach (Renderer renderer in _shown)
		{
			if (renderer != null)
			{
				renderer.enabled = false;
			}
		}

		_drawn.Clear();
		_hidden.Clear();
		_shown.Clear();
		_scratch.Clear();
	}

	private void Draw(Renderer renderer)
	{
		if (renderer != null && renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
		{
			renderer.shadowCastingMode = ShadowCastingMode.On;
			_drawn.Add(renderer);
		}
	}

	private void Hide(Renderer renderer)
	{
		if (renderer != null && renderer.enabled)
		{
			renderer.enabled = false;
			_hidden.Add(renderer);
		}
	}

	private void DrawAndShow(Renderer renderer)
	{
		Draw(renderer);
		if (renderer != null && !renderer.enabled)
		{
			renderer.enabled = true;
			_shown.Add(renderer);
		}
	}
}
