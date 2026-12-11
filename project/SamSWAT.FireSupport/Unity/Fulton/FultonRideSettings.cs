using BepInEx.Configuration;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The development setting that the ride camera reads (FultonRideCamera: a larger near clip).
/// TSC does not bind it, so it is off (an unbound entry reads as 0). The TSC Fulton add-on binds
/// its own "Ride near clip (m)" setting and puts it here, so the same camera code reads it.
/// </summary>
internal static class FultonRideSettings
{
	internal static ConfigEntry<float> RideNearClip { get; set; }
}
