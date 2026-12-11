namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>How the root canvas of EFT's extraction countdown is drawn.</summary>
public enum FultonHudDrawing
{
	/// <summary>
	/// Screen-space overlay, or screen-space camera without a camera (Unity draws that as an overlay).
	/// EFT's raid HUD ("Game Scene" in GameUIScene, which holds the countdown) is an overlay at order 1.
	/// </summary>
	Overlay,

	/// <summary>Screen-space camera on a camera: drawn by that camera, so under every overlay.</summary>
	Camera,

	/// <summary>World space, or not known.</summary>
	Other,
}

/// <summary>
/// The order of the fade to black at the end of the winch and of EFT's extraction countdown over it.
/// The fade is an overlay over everything EFT draws (its raid HUD is at order 1, the common UI at 0,
/// the preloader's black screen at 102 and its console at 999). While the fade is up and the
/// countdown runs, the countdown's panel gets a canvas of its own one order above the fade, so it
/// can be read on the black as it runs out. Dependency-free so the rules are unit tested.
/// </summary>
public static class FultonHudFade
{
	/// <summary>The fade's sorting order (default sorting layer).</summary>
	public const int TopOrder = 32000;

	/// <summary>The countdown's sorting order while it is lifted over the fade.</summary>
	public const int CountdownOrder = TopOrder + 1;

	/// <summary>Unity's canvas sorting orders are 16-bit.</summary>
	public const int HighestOrder = short.MaxValue;

	/// <summary>
	/// Whether the countdown can be lifted over the fade: a canvas of its own with an order of its own
	/// only sorts among overlays when its root is one, and a panel that already has a canvas of its
	/// own is left alone.
	/// </summary>
	public static bool CanLift(FultonHudDrawing drawing, bool panelHasOwnCanvas) =>
		drawing == FultonHudDrawing.Overlay && !panelHasOwnCanvas;
}
