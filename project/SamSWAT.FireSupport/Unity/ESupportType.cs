using System.Collections.Generic;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

public enum ESupportType
{
	None = -1,
	Strafe = 2,
	Extract = 4,
	Uav = 6,
	DoubleStrafe = 8,
	PriorityExfil = 10,
	FocusedSweep = 12,
	/// <summary>A mortar strike from the Mortar Strikes mod (com.harmonyzt.mortar), started on the raid host.</summary>
	Mortar = 14,
	/// <summary>Covered extraction: a UH-60 extraction whose HH-60 door gunners give suppressive cover. Needs the optional TSC HH-60 add-on (local.tsc.hh60visual). Solo raids that the player hosts only. The key stays "Escort" so held authorizations carry forward.</summary>
	Escort = 16,
	/// <summary>Fulton Skyhook extraction (the balloon line and the pickup aircraft). Needs the optional TSC Fulton add-on. It was 14 on its own branch; 14 is Mortar's, so it is 18 here. Its key "fulton" is what is kept.</summary>
	Fulton = 18
}

public class SupportTypeComparer : IEqualityComparer<ESupportType>
{
	public bool Equals(ESupportType x, ESupportType y)
	{
		return x == y;
	}

	public int GetHashCode(ESupportType obj)
	{
		return (int)obj;
	}
}
