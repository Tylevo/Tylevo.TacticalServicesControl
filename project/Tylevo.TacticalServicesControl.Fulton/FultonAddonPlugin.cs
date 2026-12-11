using BepInEx;
using SamSWAT.FireSupport.ArysReloaded.Integration;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;
using System;
using System.IO;
using System.Reflection;

namespace SamSWAT.FireSupport.ArysReloaded.Fulton;

/// <summary>
/// The TSC Fulton add-on: the Fulton Skyhook pickup (the aircraft, the balloon, the kit and the
/// ride). TSC has the Fulton card on the phone, its price and its payment. This plugin loads after
/// TSC, gives TSC the pickup (<see cref="FultonBridge.Register"/>), and then starts its settings,
/// its game patches and its development tools. If TSC refuses this build (it was built for another
/// TSC version), the add-on does nothing more and the Fulton card stays locked.
/// </summary>
[BepInPlugin(FultonBridge.AddonGuid, "Tylevo-TacticalServicesControl-Fulton", ModMetadata.VERSION)]
[BepInDependency("com.tylevo.tacticalservicescontrol")]
public class FultonAddonPlugin : BaseUnityPlugin
{
	/// <summary>This add-on's plugin folder. Its props and textures are in assets/content/fulton.</summary>
	internal static string Directory { get; private set; }

	private void Awake()
	{
		Directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

		// First: TSC must accept this build, because the rest of the add-on runs TSC's own code.
		if (!FultonBridge.Register(new FultonAddonApi(), global::SamSWAT.FireSupport.ArysReloaded.ModMetadata.VERSION))
		{
			Logger.LogError("TSC did not accept this TSC Fulton add-on build. The Fulton Skyhook stays off.");
			return;
		}

		FultonSettings.Initialize(Config);
		try
		{
			new PatchManager(this, true).EnablePatches();
		}
		catch (Exception ex)
		{
			Logger.LogError($"TSC Fulton add-on could not start its game patches: {ex.Message}");
		}

		// The development tools of the Fulton work (F12 > Fulton Skyhook (Developer), and their keys).
		gameObject.AddComponent<FultonDevTrigger>();
		gameObject.AddComponent<FultonPoseLab>();
		gameObject.AddComponent<FultonFollowCamera>();
		gameObject.AddComponent<FultonAircraftCamera>();
	}
}
