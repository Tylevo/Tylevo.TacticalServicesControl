using System;

#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The pickup pilot's radio calls, shown on screen as the pickup goes (free of Unity so the wording
/// can be tested). The aircraft is "Skyhook 17", after the bort number painted on the Neptune.
/// </summary>
public static class FultonCallouts
{
	public const string Callsign = "Skyhook 17";
	/// <summary>"Ten seconds" is called this long before the catch, when there is time for it.</summary>
	public const float FinalCallSeconds = 10f;

	/// <summary>A radio call: the callsign, then the message.</summary>
	public static string Say(string message) => $"{Callsign}: {message}";

	/// <summary>How far out the aircraft is, the way a pilot says it ("two minutes out", "30 seconds out").</summary>
	public static string TimeOut(float seconds)
	{
		if (float.IsNaN(seconds) || seconds < 0f)
		{
			seconds = 0f;
		}

		if (seconds >= 105f)
		{
			int minutes = (int)MathF.Round(seconds / 60f);
			return $"{Words(minutes)} minutes out";
		}

		if (seconds >= 80f)
		{
			return "a minute and a half out";
		}

		if (seconds >= 52f)
		{
			return "one minute out";
		}

		if (seconds >= 12f)
		{
			// The nearest five seconds.
			return $"{(int)(MathF.Round(seconds / 5f) * 5f)} seconds out";
		}

		return "seconds out";
	}

	private static string Words(int n) => n switch
	{
		2 => "two",
		3 => "three",
		4 => "four",
		5 => "five",
		_ => n.ToString(System.Globalization.CultureInfo.InvariantCulture)
	};
}
