using System.Reflection;
using EFT;
using RootMotion.FinalIK;
using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPT.Reflection.Patching;

namespace SamSWAT.FireSupport.ArysReloaded.Patches;

/// <summary>
/// Uplink model "Wrist": the wrist raise (UplinkWristRaise) sets the left arm solver's target before the game's arm
/// solve and turns the forearm after it. The settings that it changed go back after the solve.
/// </summary>
internal sealed class UplinkWristIkPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return typeof(Player).GetMethod(nameof(Player.IkApply), BindingFlags.Public | BindingFlags.Instance);
	}

	[PatchPrefix]
	private static void Prefix(Player __instance, LimbIK[] ____limbs, ref UplinkWristSolveState __state)
	{
		UplinkWristRaise.BeforeSolve(__instance, ____limbs, ref __state);
	}

	[PatchPostfix]
	private static void Postfix(Player __instance, LimbIK[] ____limbs, UplinkWristSolveState __state)
	{
		UplinkWristRaise.AfterSolve(__instance, ____limbs, __state);
	}
}
