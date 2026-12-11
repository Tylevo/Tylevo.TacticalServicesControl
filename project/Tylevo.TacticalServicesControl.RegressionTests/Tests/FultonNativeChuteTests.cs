/// <summary>
/// The airdropped kit's parachute borrowed from EFT's airdrop crate (EFT.Airdrop.ClientAirDrop in
/// SPT 4.1.5 drives it with the animator bool "collision" and the material float "_Crossfade"),
/// with TSC's authored canopy as the fallback.
/// </summary>
internal static class FultonNativeChuteTests
{
	private const string ChutePath = "project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonNativeChute.cs";

	[RegressionTest]
	private static void CanopyIsDrivenTheWayEftDrivesItsOwnAirdrop()
	{
		string chute = Read(ChutePath);
		AssertEx.Contains("internal const string CollisionParameter = \"collision\";", chute);
		AssertEx.Contains("internal const string CrossfadeProperty = \"_Crossfade\";", chute);
		AssertEx.Contains("internal const float FadeInSeconds = 1f;", chute, "ParachuteDisplayingCoroutine fades in over 1 s.");
		AssertEx.Contains("internal const float FadeOutDelaySeconds = 1f;", chute, "ParachuteFadeCoroutine waits 1 s after touchdown...");
		AssertEx.Contains("internal const float FadeOutSeconds = 1f;", chute, "...then fades out over 1 s.");

		string pose = Between(chute, "public void Pose(in FultonChutePose pose)", "public void Dispose()");
		AssertBefore(pose, "_parachute.SetActive(true);", "_animator?.SetBool(CollisionParameter, false);",
			"Opening: the canopy is switched on with collision false, as on ParachuteStartOpen.");
		AssertEx.Contains("_animator?.SetBool(CollisionParameter, true);", pose, "Touchdown plays the collapse, as CloseParachute.");
		AssertEx.Contains("_parachute.SetActive(false);", pose, "Faded out, the canopy is switched off.");
	}

	[RegressionTest]
	private static void BorrowedCrateIsInertAndReturnedAsItWasFound()
	{
		string chute = Read(ChutePath);
		string create = Between(chute, "public static FultonNativeChute TryCreate(", "public void SetVisible(");
		AssertEx.Contains("InGameBundles.SynchronizableObjectPath.TryGetValue(SynchronizableObjectType.AirDrop, out ResourceKey key)", create);
		AssertEx.Contains("factory.CreateFromPool<AirdropSynchronizableObject>(key)", create, "Borrowed from the raid's pool, like the IL-76.");
		AssertEx.Contains("return null;", create, "No crate in this raid: the caller uses the authored canopy.");
		AssertEx.True(!create.Contains("SetLogic", StringComparison.Ordinal),
			"No airdrop logic: the crate never falls, lands, plays sounds or registers loot.");

		string ctor = Between(chute, "private FultonNativeChute(AirdropSynchronizableObject crate, float kitFootprint)", "public static FultonNativeChute TryCreate(");
		AssertEx.Contains("_body.isKinematic = true;", ctor);
		AssertEx.Contains("_body.detectCollisions = false;", ctor);
		AssertEx.Contains("collider.enabled = false;", ctor, "Nothing to walk into, shoot or loot.");
		AssertEx.Contains("effect.SetActive(false);", ctor, "No flare smoke or landing dust.");
		AssertEx.Contains("if (!renderer.transform.IsChildOf(canopy))", ctor, "Only the canopy is shown; the box stays hidden.");
		AssertEx.Contains("_root.localScale = _originalScale * _scale;", ctor);

		string dispose = Between(chute, "public void Dispose()", "private void SetFade(float value)");
		foreach (string restore in new[]
		         {
			         "_canopyRenderers[i].sharedMaterial = _canopyMaterials[i];", "_canopyRenderers[i].enabled = _canopyEnabled[i];",
			         "renderer.enabled = enabled;", "collider.enabled = enabled;", "effect.SetActive(active);",
			         "_body.isKinematic = _bodyKinematic;", "_body.detectCollisions = _bodyDetectsCollisions;", "_root.localScale = _originalScale;",
			         "_animator?.SetBool(CollisionParameter, false);"
		         })
		{
			AssertEx.Contains(restore, dispose, "A later real airdrop gets the crate exactly as the pool gave it.");
		}

		AssertBefore(dispose, "_root.localScale = _originalScale;", "Release(_crate.gameObject);");
		AssertEx.Contains("Object.Destroy(_material);", dispose, "The canopy's own material copy is not leaked.");
		string release = Between(chute, "private static void Release(GameObject crate)", "\n}");
		AssertEx.Contains("AssetPoolObject.ReturnToPool(crate);", release);
	}

	[RegressionTest]
	private static void KitUsesTheNativeCanopyWithTheAuthoredOneAsFallback()
	{
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("private IFultonChute _chute;", sequence);
		AssertEx.Contains("_chute = CreateKitParachute(_kit);", Between(sequence, "private void LaunchAirdrop()", "private FultonIngress PlanIngress("));
		string create = Between(sequence, "private static IFultonChute CreateKitParachute(FultonKitProp kit)", "private Quaternion KitDropRotation(");
		AssertBefore(create, "FultonNativeChute.TryCreate(kit.Footprint)", "return new FultonChuteProp();");
		AssertEx.Contains("FultonKitParachute.Native", create);
		string animate = Between(sequence, "private void AnimateDrop(bool announce)", "private void TickDelivery()");
		AssertEx.Contains("float opening = t - _drop.ReleaseTime - FultonDropPlanner.FreefallSeconds;", animate,
			"The canopy opens when the free fall ends, as the planner's descent assumes.");
		AssertEx.Contains("float landed = pose.Landed ? t - _drop.LandTime : -1f;", animate);
		AssertEx.Contains("_chute?.Dispose();", Between(sequence, "private void DisposeProps()", "\n\t}"),
			"The borrowed crate goes back to the pool with the other props, including at raid teardown.");

		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("internal sealed class FultonChuteProp : IFultonChute", props);
		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("config.Bind(Section, \"Kit parachute\", FultonKitParachute.Native,", settings);
	}

	private static string Read(string relative) =>
		// Checkouts on Windows may have CRLF line endings; the checks are written with LF.
		File.ReadAllText(Path.Combine(PilotPolicyTestFixture.RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");

	private static string Between(string text, string start, string end)
	{
		int a = text.IndexOf(start, StringComparison.Ordinal);
		AssertEx.True(a >= 0, $"Missing: {start}");
		int b = text.IndexOf(end, a + start.Length, StringComparison.Ordinal);
		AssertEx.True(b >= 0, $"Missing after {start}: {end}");
		return text.Substring(a, b - a);
	}

	private static void AssertBefore(string text, string first, string second, string? message = null)
	{
		int a = text.IndexOf(first, StringComparison.Ordinal);
		int b = text.IndexOf(second, StringComparison.Ordinal);
		AssertEx.True(a >= 0 && b >= 0 && a < b, message ?? $"'{first}' must come before '{second}'.");
	}
}
