using EFT;
using System;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Owns the living local player's movement and hands while the hoist carries them (taken from the
/// Fulton player carrier). This is the mechanism EFT uses for BTR passengers: the character
/// controller's own motion is ignored and the player is teleported every frame, which moves the
/// movement controller, skeleton, hit boxes, interaction origin and first-person camera together
/// and resets fall tracking, so no fall damage builds up on the way. Fika does not override the
/// teleport; it sends the local player's position as usual. <see cref="Release"/> gives back
/// everything changed here.
/// </summary>
internal sealed class HoistPlayerCarrier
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
			error = "the hoist already carries a player";
			return false;
		}

		if (player == null || player.HealthController == null || !player.HealthController.IsAlive)
		{
			error = "you are not alive";
			return false;
		}

		if (player.BtrState != EPlayerBtrState.Outside)
		{
			error = "you are in a vehicle";
			return false;
		}

		if (!TryGetMoveIgnored(player.CharacterController, out _previousMoveIgnored))
		{
			error = $"unsupported character controller {player.CharacterController?.GetType().Name ?? "<null>"}";
			return false;
		}

		MovementContext context = player.MovementContext;
		if (context.IsInPronePose)
		{
			// Forcing the pose flag would put EFT's state machine out of step: the player stands up first.
			error = "stand up first";
			return false;
		}

		if (context.IsInMountedState)
		{
			context.ExitMountedState();
		}

		_previousPoseLevel = context.PoseLevel;
		context.EnableSprint(false);
		context.SetTilt(0f, force: true);
		context.SetPoseLevel(1f, force: true);

		_player = player;
		SetMoveIgnored(player.CharacterController, true);
		HoistPlayerControl.Begin(player);
		try
		{
			player.HideWeapon();
			_hidWeapon = true;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist could not stow the player's hands: {ex.Message}");
		}

		_lastRoot = player.Position;
		_acquired = true;
		return true;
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
	/// Gives back every changed state. With <paramref name="restoreHands"/> the player is put down on
	/// <paramref name="setDownAt"/> (or the last carried spot) and gets the weapon and stance back. It is
	/// false for a dead player, a raid that is ending, or an extraction that moved the player itself.
	/// </summary>
	public void Release(bool restoreHands, Vector3? setDownAt = null)
	{
		if (!_acquired)
		{
			return;
		}

		_acquired = false;
		Player player = _player;
		_player = null;
		HoistPlayerControl.End(player);
		if (player == null)
		{
			return;
		}

		try
		{
			SetMoveIgnored(player.CharacterController, _previousMoveIgnored);
			if (restoreHands && player.HealthController != null && player.HealthController.IsAlive)
			{
				// Settle on the ground so EFT's fall tracking starts from rest.
				player.Teleport(setDownAt ?? _lastRoot);
				player.MovementContext.SetPoseLevel(_previousPoseLevel, force: true);
				if (_hidWeapon)
				{
					player.RevealWeapon();
				}
			}
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC hoist player release was incomplete: {ex.Message}");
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
