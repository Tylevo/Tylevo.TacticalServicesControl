using EFT;
using EFT.Vehicle;
using System;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Temporarily owns the living local player's movement and hands so a Fulton
/// line can carry the real body. This is the same mechanism EFT uses for BTR
/// passengers: character-controller motion is ignored and the player is
/// teleported every frame, which moves the movement controller, skeleton,
/// damage hitboxes, interaction origin and first-person camera together and
/// resets fall tracking so no fall damage accumulates during the sequence.
/// Everything changed here is restored by <see cref="Release"/>.
/// </summary>
internal sealed class FultonPlayerCarrier
{
	private Player _player;
	private bool _acquired;
	private bool _previousMoveIgnored;
	private float _previousPoseLevel = 1f;
	private bool _hidWeapon;
	private Vector3 _lastRoot;

	public Player Player => _player;
	public bool IsAcquired => _acquired;
	public Vector3 LastRoot => _lastRoot;

	public bool TryAcquire(Player player, out string error)
	{
		error = string.Empty;
		if (_acquired)
		{
			error = "carrier already owns a player";
			return false;
		}

		if (player == null || !player.HealthController.IsAlive)
		{
			error = "player is not alive";
			return false;
		}

		if (player.BtrState != EPlayerBtrState.Outside)
		{
			error = "player is using a vehicle";
			return false;
		}

		if (!TryGetMoveIgnored(player.CharacterController, out _previousMoveIgnored))
		{
			error = $"unsupported character controller {player.CharacterController?.GetType().Name ?? "<null>"}";
			return false;
		}

		MovementContext context = player.MovementContext;
		if (context.IsInMountedState)
		{
			context.ExitMountedState();
		}

		if (context.IsInPronePose)
		{
			// The sequence asks EFT's state machine to stand up ahead of the brace
			// (RequestStandUp). Forcing the pose flag here would desync it.
			error = "player is still prone";
			return false;
		}

		_previousPoseLevel = context.PoseLevel;
		context.EnableSprint(false);
		context.SetTilt(0f, force: true);
		context.SetPoseLevel(1f, force: true);

		_player = player;
		SetMoveIgnored(player.CharacterController, true);
		FultonPlayerControl.Begin(player);
		try
		{
			player.HideWeapon();
			_hidWeapon = true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton could not stow the player's hands: {ex.Message}");
		}

		_lastRoot = player.Position;
		_acquired = true;
		return true;
	}

	/// <summary>
	/// Asks EFT's own movement state machine to leave prone, the same path as
	/// the prone key. Returns true when the player is not prone.
	/// </summary>
	public static bool RequestStandUp(Player player)
	{
		if (player == null || !player.IsInPronePose)
		{
			return true;
		}

		try
		{
			player.ToggleProne();
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton stand-up request failed: {ex.Message}");
		}

		return !player.IsInPronePose;
	}

	/// <summary>Places the player's feet (transform root) at <paramref name="root"/>.</summary>
	public void Carry(Vector3 root)
	{
		if (!_acquired || _player == null)
		{
			return;
		}

		_lastRoot = root;
		_player.Teleport(root);
	}

	public void Shake(float strength)
	{
		if (!_acquired || _player == null || strength <= 0f)
		{
			return;
		}

		try
		{
			_player.ProceduralWeaponAnimation?.ForceReact?.HardShake(strength);
		}
		catch (Exception)
		{
			// Camera shake is cosmetic.
		}
	}

	/// <summary>
	/// Hands every changed state back. <paramref name="restoreHands"/> is false
	/// for a dead player or a world that is being torn down.
	/// </summary>
	public void Release(bool restoreHands)
	{
		if (!_acquired)
		{
			return;
		}

		_acquired = false;
		Player player = _player;
		_player = null;
		FultonPlayerControl.End(player);
		if (player == null)
		{
			return;
		}

		try
		{
			SetMoveIgnored(player.CharacterController, _previousMoveIgnored);
			if (restoreHands && player.HealthController.IsAlive)
			{
				// Settle on the last carried position so EFT's fall tracking starts from rest.
				player.Teleport(_lastRoot);
				// The brace crouches the player; hand back the stance they had.
				player.MovementContext.SetPoseLevel(_previousPoseLevel, force: true);
				if (_hidWeapon)
				{
					player.RevealWeapon();
				}
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton player release was incomplete: {ex.Message}");
		}
		finally
		{
			_hidWeapon = false;
		}
	}

	private static bool TryGetMoveIgnored(ICharacterController controller, out bool value)
	{
		switch (controller)
		{
			case SimpleCharacterController simple:
				value = simple.IsMoveIgnored;
				return true;
			case PlayerCharacterController playerController:
				value = playerController.IsMoveIgnored;
				return true;
			case PlayerSpiritCharacterController spirit:
				value = spirit.IsMoveIgnored;
				return true;
			default:
				value = false;
				return false;
		}
	}

	private static void SetMoveIgnored(ICharacterController controller, bool value)
	{
		switch (controller)
		{
			case SimpleCharacterController simple:
				simple.IsMoveIgnored = value;
				break;
			case PlayerCharacterController playerController:
				playerController.IsMoveIgnored = value;
				break;
			case PlayerSpiritCharacterController spirit:
				spirit.IsMoveIgnored = value;
				break;
		}
	}
}
