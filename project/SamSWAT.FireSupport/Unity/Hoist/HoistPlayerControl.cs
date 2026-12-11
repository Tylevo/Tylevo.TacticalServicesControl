using EFT;
using EFT.InputSystem;
using System;
using System.Collections.Generic;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Input gate read by the hoist input patches (taken from the Fulton player control). While the
/// hoist carries the local player, movement, lean and stance input are dropped and gameplay
/// commands that would fight the carrier are ignored. Mouse look stays live, so the player can
/// look around on the way up. Nothing here changes EFT's shared ignored-command set, so there is
/// no ownership to hand back.
/// </summary>
public static class HoistPlayerControl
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
	private static bool s_cancelArmed;
	private static bool s_moveReleased;
	private static bool s_cancelWanted;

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
			ArmCancel(false);
		}
	}

	internal static void Reset()
	{
		s_owner = null;
		ArmCancel(false);
	}

	/// <summary>
	/// While the clip-on runs (before the hook clicks in), a fresh move input or a jump asks to let go of the hook
	/// (<see cref="TakeCancel"/>). Both stay blocked: the player neither walks nor jumps. A move key already held when the
	/// clip-on starts does not count until it is let go once.
	/// </summary>
	internal static void ArmCancel(bool armed)
	{
		s_cancelArmed = armed;
		s_moveReleased = false;
		s_cancelWanted = false;
	}

	/// <summary>Whether the player asked to let go since the last call (and clears it).</summary>
	internal static bool TakeCancel()
	{
		bool wanted = s_cancelWanted;
		s_cancelWanted = false;
		return wanted;
	}

	public static bool BlocksCommand(ECommand command)
	{
		bool blocked = s_owner != null && s_blockedCommands.Contains(command);
		if (blocked && s_cancelArmed && command == ECommand.Jump)
		{
			s_cancelWanted = true;
		}

		return blocked;
	}

	public static bool OwnsTranslator(Player controller)
	{
		return s_owner != null && ReferenceEquals(controller, s_owner);
	}

	/// <summary>Drops the movement (0, 1) and lean (6) axes and keeps the look axes.</summary>
	public static void FilterAxes(float[] axes)
	{
		if (axes == null)
		{
			return;
		}

		if (axes.Length > 1)
		{
			if (s_cancelArmed)
			{
				float move = Math.Max(Math.Abs(axes[0]), Math.Abs(axes[1]));
				if (move < 0.2f)
				{
					s_moveReleased = true;
				}
				else if (move > 0.5f && s_moveReleased)
				{
					s_cancelWanted = true;
				}
			}

			axes[0] = 0f;
			axes[1] = 0f;
		}

		if (axes.Length > 6)
		{
			axes[6] = 0f;
		}
	}
}
