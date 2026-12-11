namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public static class FireSupportDeploymentSelection
{
	/// <summary>
	/// Gives the family of a service: fire support (A-10 strafe, double pass,
	/// mortar strike), helicopter (UH-60 extraction, cargo transfer, covered extraction) or UAV (recon, focused sweep).
	/// </summary>
	public static ESupportType GetServiceFamily(ESupportType supportType)
	{
		return supportType switch
		{
			ESupportType.Strafe or ESupportType.DoubleStrafe or ESupportType.Mortar => ESupportType.Strafe,
			ESupportType.Extract or ESupportType.PriorityExfil or ESupportType.Escort or ESupportType.Fulton => ESupportType.Extract,
			ESupportType.Uav or ESupportType.FocusedSweep => ESupportType.Uav,
			_ => ESupportType.None
		};
	}
}
