using Comfort.Common;
using Cysharp.Threading.Tasks;
using EFT.UI;
using EFT.UI.Gestures;
using SamSWAT.FireSupport.ArysReloaded.Utils;
using System;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Loads the fire-support UI bundle. TSC uses its spotter notice panel and its
/// cooldown timer text. The bundle root is the retired YY radial wheel; it stays
/// hidden. The class name and the public fields must not change, because the
/// bundle prefab refers to them.
/// </summary>
public class FireSupportUI : UpdatableComponentBase, IDisposable
{
	public GameObject SpotterNotice;
	public GameObject SpotterHeliNotice;
	public Text timerText;

	public static FireSupportUI Instance { get; private set; }

	public static async UniTask<FireSupportUI> Load(
		GesturesMenu gesturesMenu,
		CancellationToken cancellationToken = default)
	{
		GameObject prefab =
			await AssetLoader.LoadAssetAsync("assets/content/ui/firesupport_ui.bundle");
		cancellationToken.ThrowIfCancellationRequested();

		GameObject uiObject = null;
		try
		{
			uiObject = Instantiate(prefab);
			FireSupportUI instance = uiObject.GetComponent<FireSupportUI>();
			if (instance == null)
			{
				throw new InvalidOperationException(
					"Fire-support UI prefab did not contain FireSupportUI.");
			}

			cancellationToken.ThrowIfCancellationRequested();
			instance.Initialize(gesturesMenu);
			cancellationToken.ThrowIfCancellationRequested();
			Instance = instance;
			return instance;
		}
		catch
		{
			if (uiObject != null)
			{
				DestroyImmediate(uiObject);
			}

			throw;
		}
	}

	public void Dispose()
	{
		if (ReferenceEquals(Instance, this))
		{
			Instance = null;
		}

		DestroyImmediate(gameObject);
	}

	public override void ManualUpdate()
	{
	}

	private void Initialize(GesturesMenu gesturesMenu)
	{
		Transform fireSupportUiT = transform;
		fireSupportUiT.parent = gesturesMenu.transform;
		fireSupportUiT.localPosition = new Vector3(0, -255, 0);
		fireSupportUiT.localScale = new Vector3(1.4f, 1.4f, 1);

		Transform infoPanelTransform = SpotterNotice.transform.parent;
		infoPanelTransform.parent = Singleton<GameUI>.Instance.transform;
		infoPanelTransform.localPosition = new Vector3(0, -370f, 0);
		infoPanelTransform.localScale = Vector3.one;

		HasFinishedInitialization = true;

		// The spotter notice panel now lives under GameUI and keeps working.
		// The bundle root is the retired YY radial wheel: keep it hidden.
		gameObject.SetActive(false);
	}
}
