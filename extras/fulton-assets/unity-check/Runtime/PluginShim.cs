// Stand-ins for TSC's FireSupportPlugin (LogSource) and the TSC Fulton add-on's FultonAddonPlugin
// (Directory) so the unchanged FultonPropLibrary compiles in this disposable check project.
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded
{
	internal static class FireSupportPlugin
	{
		public static string Directory;
		public static ShimLog LogSource = new ShimLog();
	}

	internal sealed class ShimLog
	{
		public void LogInfo(object message) => Debug.Log(message);
		public void LogWarning(object message) => Debug.LogWarning(message);
		public void LogError(object message) => Debug.LogError(message);
	}
}

namespace SamSWAT.FireSupport.ArysReloaded.Fulton
{
	internal static class FultonAddonPlugin
	{
		public static string Directory;
	}
}
