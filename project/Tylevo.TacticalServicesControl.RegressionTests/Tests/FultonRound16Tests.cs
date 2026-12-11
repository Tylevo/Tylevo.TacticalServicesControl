using SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Round 16, from your playtest of round 15: the aircraft camera's feed was dark, as through sunglasses. EFT makes its picture
/// with image effects on its own camera (PRISM's exposure and tone mapping, the atmosphere's scattering, Colorful's brightness
/// and sharpening), which Camera.CopyFrom does not carry. The feed now copies them from the game camera when it comes on:
/// their settings only, the ones that are on there, in its order, nothing of your own view's, and the shaders' globals their
/// render sets are put back once it has drawn.
/// </summary>
internal static class FultonRound16Tests
{
	[RegressionTest]
	private static void TheAircraftCameraDrawsWithTheGameCamerasLook()
	{
		string camera = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraftCamera.cs");
		string build = FultonWindAndWinchTests.Between(camera, "private bool Build()", "private void BuildOverlay()");
		// Built inactive, the look copied, then woken: each copy starts with its settings in place and can draw this frame.
		FultonWindAndWinchTests.AssertBefore(build, "lensObject.SetActive(false);", "_camera = lensObject.AddComponent<Camera>();");
		FultonWindAndWinchTests.AssertBefore(build, "_camera.CopyFrom(main);", "look = FultonCameraLook.CopyOnto(main, _camera);", "after the camera's own settings");
		FultonWindAndWinchTests.AssertBefore(build, "look = FultonCameraLook.CopyOnto(main, _camera);", "lensObject.SetActive(true);");
		FultonWindAndWinchTests.AssertBefore(build, "lensObject.SetActive(true);", "FultonCameraLook.Wake(lensObject);");
		FultonWindAndWinchTests.AssertBefore(build, "FultonCameraLook.Wake(lensObject);", "_camera.enabled = true;", "before its first render");
		FultonWindAndWinchTests.AssertBefore(build, "_camera.allowHDR = false;", "look = FultonCameraLook.CopyOnto(main, _camera);", "HDR as the game's once the look is on");
		AssertEx.Contains("if (FultonSettings.AircraftCameraLook?.Value ?? true)", build, "with its setting");
		AssertEx.Contains("its look on the feed: {look}", build, "and the log says what it carried");
		AssertEx.Contains("lensObject.AddComponent<FultonAircraftLens>().Owner = this;", build);
		string lens = FultonWindAndWinchTests.Between(camera, "internal sealed class FultonAircraftLens : MonoBehaviour", "private void OnPostRender()");
		FultonWindAndWinchTests.AssertBefore(lens, "FultonCameraLook.Capture();", "Owner.BeforeRender();", "the globals as the game left them, before the lens draws");
		string components = FultonWindAndWinchTests.Between(camera, "private static string Components(Camera camera)", "private static void Notify(");
		AssertEx.Contains("sb.Append(\" (off)\");", components, "the log tells the game camera's effects that are off from those on");
		AssertEx.False(camera.Contains("MainCamera"), "no main camera tag anywhere");

		string look = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonCameraLook.cs");
		foreach (string effect in new[] { "TOD_Scattering", "PrismEffects", "CC_BrightnessContrastGamma", "CC_Sharpen" })
		{
			AssertEx.True(Array.IndexOf(FultonCameraLookNames.Effects, effect) >= 0 && look.Contains($"\"{effect}\""), $"{effect} is part of EFT's look");
		}

		foreach (string yours in new[] { "useNightVision", "useDof", "useUIBlur", "useFullScreenBlur", "useAmbientObscurance", "isParentPrism", "useRays", "_mboit" })
		{
			AssertEx.True(look.Contains($"\"{yours}\""), $"{yours}: your own view's, or written into the game camera's globals: off on the copies");
		}

		foreach (string other in new[] { "\"NightVision\"", "\"ThermalVision\"", "\"DeathFade\"", "\"BloodOnScreen\"", "\"DepthOfField\"", "\"InventoryBlur\"", "\"GradingPostFX\"", "\"MBOIT_Scattering\"" })
		{
			AssertEx.False(look.Contains(other), $"{other} follows your player or holds its settings privately: not copied");
		}

		string copy = FultonWindAndWinchTests.Between(look, "internal static string CopyOnto(Camera from, Camera to)", "internal static void Wake(GameObject lens)");
		AssertEx.Contains("if (!effect.enabled && !evenWhenOff)", copy, "only what is on on the game camera");
		AssertEx.Contains("internal static readonly string[] EvenWhenOff = { \"TOD_Scattering\" };", look,
			"but the haze is always carried: where EFT's MBOIT version does it, that needs the game camera's transparency renderer");
		AssertEx.Contains("foreach (Behaviour effect in from.GetComponents<Behaviour>())", copy, "in the game camera's order");
		FultonWindAndWinchTests.AssertBefore(copy, "CopySettings(effect, copy);", "SetBool(copy, name, false);", "settings first, your view's switched off after");
		FultonWindAndWinchTests.AssertBefore(copy, "to.allowHDR = from.allowHDR;", "to.gameObject.AddComponent<FultonCameraLookEnd>();");
		AssertEx.Contains("catch (Exception ex)", copy, "an effect that cannot be copied is left out, the feed goes on");
		string settings = FultonWindAndWinchTests.Between(look, "internal static void CopySettings(Component from, Component to)", "internal static bool IsSetting(Type type)");
		AssertEx.Contains("field.IsNotSerialized", settings, "only what Unity keeps in a scene");
		AssertEx.Contains("if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), false))", settings);
		AssertEx.Contains("if (value is RenderTexture || value is Texture3D)", settings,
			"never one of the game camera's render textures, nor its 3D colour look-up (PRISM destroys its own as it is switched off)");
		string setting = FultonWindAndWinchTests.Between(look, "internal static bool IsSetting(Type type) =>", "internal static void Release(GameObject lens)");
		AssertEx.False(setting.Contains("Material") || setting.Contains("Component") || setting.Contains("Camera"), "values and assets only: each copy makes its own materials");
		AssertEx.Contains("!typeof(RenderTexture).IsAssignableFrom(type) && !typeof(Texture3D).IsAssignableFrom(type)", setting);
		// What a copy was given is taken back before it goes: switched off or destroyed, it destroys only what it made.
		string release = FultonWindAndWinchTests.Between(look, "internal static void Release(GameObject lens)", "private static void SetBool(");
		AssertEx.Contains("field.SetValue(effect, null);", release);
		AssertEx.Contains("!IsAsset(field.FieldType)", release, "the same shaders and textures it was given");
		string stop = FultonWindAndWinchTests.Between(camera, "private void Stop(string reason)", "private static string Components(Camera camera)");
		FultonWindAndWinchTests.AssertBefore(stop, "_camera.enabled = false;", "FultonCameraLook.Release(_camera.gameObject);", "the lens draws no more");
		FultonWindAndWinchTests.AssertBefore(stop, "FultonCameraLook.Release(_camera.gameObject);", "Destroy(_root);", "before it goes");
		string end = FultonWindAndWinchTests.Between(look, "internal sealed class FultonCameraLookEnd : MonoBehaviour", "\n}\n");
		FultonWindAndWinchTests.AssertBefore(end, "Graphics.Blit(source, destination);", "FultonCameraLook.Restore();", "the picture passed on, then the globals put back");
		string restore = FultonWindAndWinchTests.Between(look, "internal static void Restore()", "\n\t}\n");
		AssertEx.Contains("Shader.SetGlobalVector(s_density, s_densityBefore);", restore, "the scattering's density, set from the lens's height");
		AssertEx.Contains("Shader.SetGlobalTexture(s_scatteringTexture, s_scatteringBefore);", restore, "and its texture");
		string wake = FultonWindAndWinchTests.Between(look, "internal static void Wake(GameObject lens)", "internal static void CopySettings(");
		AssertEx.Contains("GetMethod(\"Init\", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)", wake, "the scatterings' own set-up");

		string fultonSettings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("AircraftCameraLook = config.Bind(DeveloperSection, \"Aircraft camera look\", true,", fultonSettings, "on, in the developer settings");
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);
}

/// <summary>The names the plugin's FultonCameraLook copies, read from its source (it needs Unity, which the tests do not load).</summary>
internal static class FultonCameraLookNames
{
	internal static readonly string[] Effects = Parse();

	private static string[] Parse()
	{
		string look = FultonWindAndWinchTests.Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonCameraLook.cs");
		string line = FultonWindAndWinchTests.Between(look, "internal static readonly string[] Effects = {", "};");
		return System.Text.RegularExpressions.Regex.Matches(line, "\"([A-Za-z_]+)\"").Select(m => m.Groups[1].Value).ToArray();
	}
}
