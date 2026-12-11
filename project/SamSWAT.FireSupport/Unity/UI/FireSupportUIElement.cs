using UnityEngine;
using UnityEngine.UI;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Script of the buttons of the retired YY radial wheel. No code uses it, but the
/// fire-support UI bundle still refers to it, so it must stay.
/// </summary>
public class FireSupportUIElement : ComponentBase
{
	public Image Icon;
	public Image BackgroundImage;
	public Sprite DefaultSubColor;
	public Sprite SelectedSubColor;
	public Text AmountText;
	private bool _isUnderPointer;

	public bool IsUnderPointer
	{
		set
		{
			if (_isUnderPointer == value) return;
			_isUnderPointer = value;
			UnderPointerChanged(_isUnderPointer);
		}
	}

	protected void UnderPointerChanged(bool isUnderPointer)
	{
		BackgroundImage.sprite = isUnderPointer ? SelectedSubColor : DefaultSubColor;
	}
}