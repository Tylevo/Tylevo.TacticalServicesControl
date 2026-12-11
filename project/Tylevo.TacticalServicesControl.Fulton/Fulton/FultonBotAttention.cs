using Comfort.Common;
using EFT;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// A balloon 100 m up on a line is seen for miles: nearby bots come to check it out. Each bot group
/// with a member close by, or further out with a clear view of the balloon, gets the pickup point
/// as a place to search (EFT's own "go and look" for heard shots and grenades, at a power that
/// makes them approach with caution). Follows the "Balloon draws attention" setting; never throws.
/// </summary>
internal static class FultonBotAttention
{
	/// <summary>Bots this close come whether they can see the balloon or not (they hear the kit and aircraft).</summary>
	public const float NearRadius = 150f;
	/// <summary>Bots this close come if the balloon is in plain view.</summary>
	public const float SightRadius = 350f;
	/// <summary>Above EFT's danger power (38): the bots treat it as a threat to check, using cover.</summary>
	public const float SearchPower = 60f;
	private const float EyeHeight = 1.6f;

	/// <summary>
	/// Sends the bots near <paramref name="ground"/> to search there; <paramref name="balloon"/> is what
	/// they can see from further out. Returns how many groups were sent.
	/// </summary>
	public static int Alert(Vector3 ground, Vector3 balloon, string reason)
	{
		if (FultonSettings.BalloonAttention != null && !FultonSettings.BalloonAttention.Value)
		{
			return 0;
		}

		try
		{
			GameWorld world = Singleton<GameWorld>.Instance;
			if (world == null || world.AllAlivePlayersList == null)
			{
				return 0;
			}

			var groups = new HashSet<BotsGroup>();
			int sent = 0;
			foreach (Player player in world.AllAlivePlayersList)
			{
				if (player == null || player.IsYourPlayer || !player.IsAI)
				{
					continue;
				}

				BotOwner bot = player.AIData?.BotOwner;
				BotsGroup group = bot != null ? bot.BotsGroup : null;
				if (group == null || groups.Contains(group))
				{
					continue;
				}

				float distance = Vector3.Distance(player.Position, ground);
				if (distance > SightRadius || (distance > NearRadius && !CanSee(player.Position + Vector3.up * EyeHeight, balloon)))
				{
					continue;
				}

				groups.Add(group);
				try
				{
					if (group.AddPointToSearch(ground, SearchPower, bot) != null)
					{
						sent++;
					}
				}
				catch (Exception ex)
				{
					// One bot's brain refusing does not stop the others.
					FireSupportPlugin.LogSource?.LogDebug($"TSC Fulton bot attention skipped one group: {ex.Message}");
				}
			}

			if (sent > 0)
			{
				FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton balloon drew attention ({reason}): {sent} bot group(s) sent to check it out.");
			}

			return sent;
		}
		catch (Exception ex)
		{
			FireSupportPlugin.LogSource?.LogWarning($"TSC Fulton bot attention skipped: {ex.Message}");
			return 0;
		}
	}

	private static bool CanSee(Vector3 eye, Vector3 target)
	{
		return !Physics.Linecast(eye, target, FultonSiteValidator.AirObstacleMask, QueryTriggerInteraction.Ignore);
	}
}
