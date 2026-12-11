/// <summary>
/// Round 18, from your playtest of round 17: the aircraft camera's feed was still black, but for the rain and, faintly, you.
/// Most of the light on EFT's world is EFT's own (its AmbientLight, the sky's light on everything, and its LightManager's
/// lamps), drawn into command buffers on the camera that draws, and EFT hands those only to your view and the scope's
/// camera (OnRenderObjectManager). The feed's lens is now handed to them as EFT hands its scope camera, and taken back out of
/// their tables before it goes.
/// </summary>
internal static class FultonRound18Tests
{
	[RegressionTest]
	private static void TheFeedIsLitAsTheGameLightsItsOwnCameras()
	{
		string camera = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraftCamera.cs");
		string build = FultonWindAndWinchTests.Between(camera, "private bool Build()", "private void BuildOverlay()");
		AssertEx.Contains("if (FultonSettings.AircraftCameraLighting?.Value ?? true)", build, "on unless the setting is off");
		// Its texture set first (the ambient light makes its own of the camera's size), and before its first picture.
		FultonWindAndWinchTests.AssertBefore(build, "Layout();", "_lighting = FultonCameraLighting.Attach(_camera, out lighting);");
		FultonWindAndWinchTests.AssertBefore(build, "_lighting = FultonCameraLighting.Attach(_camera, out lighting);", "_camera.enabled = true;");
		AssertEx.Contains("lensObject.GetComponent<FultonAircraftLens>().Lighting = _lighting;", build, "the lens hands its renders to it");
		AssertEx.Contains("the game's lighting it is handed to: {lighting}", build, "and the log says what it found");

		// Only the lens's own render is handed over, as EFT hands only its own cameras' (OnRenderObject is called for every camera).
		string lens = FultonWindAndWinchTests.Between(camera, "internal sealed class FultonAircraftLens : MonoBehaviour", "private void OnPreCull()");
		string onRender = FultonWindAndWinchTests.Between(lens, "private void OnRenderObject()", "\n\t}\n");
		FultonWindAndWinchTests.AssertBefore(onRender, "Camera.current == lighting.Camera", "lighting.OnRender();");

		// Taken out of the game's lighting before it goes: the lens draws no more, then its tables, then the lens is destroyed.
		string stop = FultonWindAndWinchTests.Between(camera, "private void Stop(string reason)", "private static string Components(Camera camera)");
		FultonWindAndWinchTests.AssertBefore(stop, "_camera.enabled = false;", "_lighting.Detach();");
		FultonWindAndWinchTests.AssertBefore(stop, "_lighting.Detach();", "Destroy(_root);");
		AssertEx.Contains("_lighting = null;", stop);

		string lighting = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonCameraLighting.cs");
		string attach = FultonWindAndWinchTests.Between(lighting, "internal static FultonCameraLighting Attach(Camera camera, out string found)", "internal void OnRender()");
		AssertEx.Contains("FindObjectsOfType<OnRenderObjectConnector>()", attach, "what EFT's OnRenderObjectManager hands its cameras");
		AssertEx.Contains("if (lighting._connectors[i] is AmbientLight)", attach,
			"the ambient light takes a camera at any time: given it before its first picture (the lamps want it while it draws)");
		string onRenderLighting = FultonWindAndWinchTests.Between(lighting, "internal void OnRender()", "private void Hand(int index)");
		AssertEx.Contains("for (int i = _connectors.Count - 1; i >= 0; i--)", onRenderLighting, "each of them, every time it draws");
		string hand = FultonWindAndWinchTests.Between(lighting, "private void Hand(int index)", "internal int Detach()");
		FultonWindAndWinchTests.AssertBefore(hand, "try", "connector.ManualOnRenderObject(Camera);");
		AssertEx.Contains("_connectors.RemoveAt(index);", hand, "one that fails, or is gone, is left off; the feed goes on");

		string detach = FultonWindAndWinchTests.Between(lighting, "internal int Detach()", "private static int TakeOut(");
		FultonWindAndWinchTests.AssertBefore(detach, "Camera.RemoveAllCommandBuffers();", "taken += TakeOut(connector, Camera, true);", "its buffers off it first");
		string takeOut = FultonWindAndWinchTests.Between(lighting, "private static int TakeOut(", "private static bool IsCameraTable(Type type)");
		// The ambient light's own table, and its lamps' buffer manager's (a camera's buffer, and its SSAA, which has none).
		FultonWindAndWinchTests.AssertBefore(takeOut, "table.Remove(camera);", "(made as IDisposable)?.Dispose();", "what was made for it freed");
		AssertEx.Contains("else if (managers && field.FieldType == typeof(CommandBufferManager)", takeOut, "and its buffer managers' tables");
		AssertEx.Contains("taken += TakeOut(buffers, camera, false);", takeOut, "one level down only");
		AssertEx.Contains("type.GetGenericArguments()[0] == typeof(Camera)", lighting, "only tables of cameras, and only this camera in them");

		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("AircraftCameraLighting = config.Bind(DeveloperSection, \"Aircraft camera lighting\", true,", settings, "on, in the developer settings");
		string docs = Read("docs/fulton-skyhook.md");
		AssertEx.Contains("| Aircraft camera lighting | on |", docs);
		AssertEx.Contains("- **Lighting (round 18):**", docs);
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);
}
