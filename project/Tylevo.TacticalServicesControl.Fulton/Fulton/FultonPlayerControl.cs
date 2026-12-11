using EFT;
using EFT.InputSystem;
using System.Collections.Generic;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Input gate read by the Fulton input patches. While a pickup owns the local
/// player, movement, lean and stance input are dropped and gameplay commands
/// that would fight the carrier are ignored. Mouse look stays live so the
/// first-person camera remains usable. Nothing here mutates EFT's shared
/// ignored-command set, so there is no ownership to hand back.
/// </summary>
public static class FultonPlayerControl
{
	private static readonly HashSet<ECommand> s_blockedCommands = new()
	{
		ECommand.Jump,
		ECommand.ToggleDuck,
		ECommand.ToggleProne,
		ECommand.NextWalkPose,
		ECommand.PreviousWalkPose,
		ECommand.ToggleSprinting,
		ECommand.ToggleStepLeft,
		ECommand.ToggleStepRight,
		ECommand.ReturnFromLeftStep,
		ECommand.ReturnFromRightStep,
		ECommand.ToggleLeanLeft,
		ECommand.ToggleLeanRight,
		ECommand.LeanLeftSlow,
		ECommand.Vaulting,
		ECommand.ToggleInventory,
		ECommand.SelectKnife,
		ECommand.SelectFirstPrimaryWeapon,
		ECommand.SelectSecondPrimaryWeapon,
		ECommand.SelectSecondaryWeapon,
		ECommand.QuickSelectSecondaryWeapon,
		ECommand.SelectFastSlot4,
		ECommand.SelectFastSlot5,
		ECommand.SelectFastSlot6,
		ECommand.SelectFastSlot7,
		ECommand.SelectFastSlot8,
		ECommand.SelectFastSlot9,
		ECommand.SelectFastSlot0,
		ECommand.PressSlot4,
		ECommand.PressSlot5,
		ECommand.PressSlot6,
		ECommand.PressSlot7,
		ECommand.PressSlot8,
		ECommand.PressSlot9,
		ECommand.PressSlot0,
		ECommand.ThrowGrenade,
		ECommand.PressThrowGrenade,
		ECommand.QuickKnifeKick,
		ECommand.BeginInteracting,
		ECommand.BeginSpecialInteracting,
		ECommand.DropBackpack,
		ECommand.ThrowItem,
		ECommand.WeaponMounting,
		ECommand.ToggleBipods,
		ECommand.ToggleShooting,
		ECommand.ToggleAlternativeShooting,
		ECommand.ReloadWeapon,
		ECommand.QuickReloadWeapon,
		ECommand.TryHighThrow,
		ECommand.TryLowThrow
	};

	private static Player s_owner;

	public static bool IsActive => s_owner != null;

	public static Player Owner => s_owner;

	internal static void Begin(Player player)
	{
		s_owner = player;
	}

	internal static void End(Player player)
	{
		if (ReferenceEquals(s_owner, player) || player == null)
		{
			s_owner = null;
		}
	}

	internal static void Reset()
	{
		s_owner = null;
	}

	public static bool BlocksCommand(ECommand command)
	{
		return s_owner != null && s_blockedCommands.Contains(command);
	}

	public static bool OwnsTranslator(Player controller)
	{
		return s_owner != null && ReferenceEquals(controller, s_owner);
	}

	/// <summary>Drops movement (0, 1) and lean (6) axes and keeps look/rotate axes.</summary>
	public static void FilterAxes(float[] axes)
	{
		if (axes == null)
		{
			return;
		}

		if (axes.Length > 1)
		{
			axes[0] = 0f;
			axes[1] = 0f;
		}

		if (axes.Length > 6)
		{
			axes[6] = 0f;
		}
	}
}
