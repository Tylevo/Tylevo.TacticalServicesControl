using BepInEx.Configuration;
using UnityEngine;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

internal enum FultonDeveloperEnding
{
	/// <summary>After the winch, set the player back down at the pickup point (behind the fade); the raid continues.</summary>
	LowerToGround = 0,
	/// <summary>Complete the tow with the normal extraction endpoint (ends the raid).</summary>
	Extract = 1
}

/// <summary>
/// BepInEx settings for the Fulton Skyhook service (F12 "Fulton Skyhook").
/// Timings and dimensions are captured once per request into a sanitized
/// <see cref="FultonTuning"/>, so a mid-flight edit cannot desynchronize the
/// validated corridor from the flown path.
/// </summary>
internal static class FultonSettings
{
	private const string Section = "Fulton Skyhook";
	private const string DeveloperSection = "Fulton Skyhook (Developer)";

	internal const int DefaultCost = 175000;

	internal static ConfigEntry<bool> Enabled { get; private set; }
	internal static ConfigEntry<int> CostRoubles { get; private set; }
	internal static ConfigEntry<int> RequestsPerRaid { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> CancelKey { get; private set; }
	internal static ConfigEntry<FultonAirframeKind> AircraftModel { get; private set; }
	internal static ConfigEntry<bool> AirdropKit { get; private set; }
	internal static ConfigEntry<FultonKitParachute> KitParachute { get; private set; }
	internal static ConfigEntry<bool> AircraftLights { get; private set; }
	internal static ConfigEntry<bool> AircraftFlares { get; private set; }
	internal static ConfigEntry<bool> AircraftJetSound { get; private set; }
	internal static ConfigEntry<bool> ClipInCamera { get; private set; }
	internal static ConfigEntry<bool> BodyOnTheLine { get; private set; }
	internal static ConfigEntry<bool> FirstPersonBody { get; private set; }
	internal static ConfigEntry<bool> BraceStance { get; private set; }
	internal static ConfigEntry<bool> SuitUp { get; private set; }
	/// <summary>Round 23: the player pulls the kit's launch handle, and clips in at the kit after the suit-up.</summary>
	internal static ConfigEntry<bool> LaunchPull { get; private set; }
	internal static ConfigEntry<bool> ClipInAtKit { get; private set; }
	internal static ConfigEntry<bool> SuitUpCamera { get; private set; }
	internal static ConfigEntry<bool> SnatchCamera { get; private set; }
	internal static ConfigEntry<bool> GoAround { get; private set; }
	internal static ConfigEntry<bool> IntoWind { get; private set; }
	internal static ConfigEntry<bool> NightLights { get; private set; }
	internal static ConfigEntry<bool> BalloonAttention { get; private set; }
	internal static ConfigEntry<bool> RideEffects { get; private set; }
	internal static ConfigEntry<bool> CargoFulton { get; private set; }
	internal static ConfigEntry<float> KitDeploySeconds { get; private set; }
	internal static ConfigEntry<float> BalloonRiseSeconds { get; private set; }
	internal static ConfigEntry<float> AircraftApproachSeconds { get; private set; }
	internal static ConfigEntry<float> BraceLeadSeconds { get; private set; }
	internal static ConfigEntry<float> LineLengthMeters { get; private set; }
	internal static ConfigEntry<float> AircraftSpeed { get; private set; }
	internal static ConfigEntry<float> ClimbRate { get; private set; }
	internal static ConfigEntry<float> MaxLiftAcceleration { get; private set; }
	internal static ConfigEntry<float> SlackRatio { get; private set; }
	internal static ConfigEntry<float> TowSeconds { get; private set; }
	internal static ConfigEntry<float> AttachRadius { get; private set; }
	internal static ConfigEntry<float> ReelInSpeed { get; private set; }
	internal static ConfigEntry<bool> DeveloperTriggerEnabled { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> DeveloperTriggerKey { get; private set; }
	internal static ConfigEntry<FultonDeveloperEnding> DeveloperEnding { get; private set; }
	internal static ConfigEntry<bool> DeveloperStartNow { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> PoseLabKey { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> PoseLabNextKey { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> PoseLabViewKey { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> PoseLabReportKey { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> FollowCameraKey { get; private set; }
	internal static ConfigEntry<float> FollowCameraDistance { get; private set; }
	internal static ConfigEntry<float> FollowCameraHeight { get; private set; }
	internal static ConfigEntry<bool> AircraftCamera { get; private set; }
	internal static ConfigEntry<KeyboardShortcut> AircraftCameraKey { get; private set; }
	internal static ConfigEntry<FultonInsetCorner> AircraftCameraCorner { get; private set; }
	internal static ConfigEntry<float> AircraftCameraSize { get; private set; }
	internal static ConfigEntry<bool> AircraftCameraLook { get; private set; }
	internal static ConfigEntry<bool> AircraftCameraCloseUp { get; private set; }
	internal static ConfigEntry<bool> AircraftCameraLighting { get; private set; }
	internal static ConfigEntry<float> AircraftCameraZoomFrom { get; private set; }
	internal static ConfigEntry<float> AircraftCameraZoomTo { get; private set; }
	internal static ConfigEntry<float> RideNearClip { get; private set; }
	internal static ConfigEntry<float> RideEyeForward { get; private set; }
	private static ConfigEntry<int> DefaultsRevision { get; set; }

	/// <summary>
	/// 1: the 100 m line and 7 s balloon rise replaced 70 m and 5 s.
	/// 2: the 9 s balloon rise (the envelope stands up out of the bag before it climbs) replaced 7 s.
	/// 3: round 20's canister: a 4 s rise and a 10 s approach replaced 9 s and 7 s.
	/// </summary>
	private const int CurrentDefaultsRevision = 3;

	internal static bool IsInitialized => Enabled != null;

	private sealed class ConfigurationManagerAttributes
	{
		public bool? Browsable;
	}

	private static bool s_neptuneMissingLogged;
	private static bool s_startRequested;

	/// <summary>True once after "Start a development run now" was ticked in F12 (the box unticks itself).</summary>
	internal static bool TakeStartRequest()
	{
		bool requested = s_startRequested;
		s_startRequested = false;
		return requested;
	}

	/// <summary>
	/// The aircraft a new pickup is cleared for and flown with. The Neptune needs its model in
	/// the props payload; without it the pickup uses EFT's transport (and is cleared for its size).
	/// </summary>
	internal static FultonAirframeKind ResolveAirframe()
	{
		FultonAirframeKind kind = AircraftModel?.Value ?? FultonAirframeKind.Neptune;
		if (kind == FultonAirframeKind.Neptune && !FultonPropLibrary.HasAsset(FultonAircraft.NeptuneAsset))
		{
			if (!s_neptuneMissingLogged)
			{
				s_neptuneMissingLogged = true;
				FireSupportPlugin.LogSource?.LogWarning("TSC Fulton: the Neptune model is not in the props payload; using EFT's transport aircraft.");
			}

			return FultonAirframeKind.EftTransport;
		}

		return kind;
	}

	internal static void Initialize(ConfigFile config)
	{
		FultonTuning d = FultonTimingPolicy.Defaults;
		Enabled = config.Bind(Section, "Enable Fulton Skyhook", true,
			new ConfigDescription("Allows the Fulton Skyhook extraction service (solo, or a Fika raid that you host). A server config value overrides this."));
		CostRoubles = config.Bind(Section, "Fulton cost", DefaultCost,
			new ConfigDescription("Local fallback price in the selected currency when no server config price is available.",
				new AcceptableValueRange<int>(0, 10000000)));
		RequestsPerRaid = config.Bind(Section, "Fulton requests per raid", 1,
			new ConfigDescription("Direct-pay Fulton requests available per raid (prepaid authorizations are counted separately).",
				new AcceptableValueRange<int>(0, 5)));
		CancelKey = config.Bind(Section, "Cancel pending pickup", new KeyboardShortcut(KeyCode.End),
			new ConfigDescription("Cancels a Fulton pickup before the aircraft catches the line. The authorization is refunded."));
		AircraftModel = config.Bind(Section, "Pickup aircraft", FultonAirframeKind.Neptune,
			new ConfigDescription("Neptune: the Lockheed P2V Neptune, as on the first Fulton pickup of a person in 1958 (model by helijah, CC BY 4.0). " +
			                      "EftTransport: the raid's own airdrop IL-76. Placeholder: a primitive stand-in. Clearance checks use the chosen aircraft's size."));
		AirdropKit = config.Bind(Section, "Airdrop the kit", true,
			new ConfigDescription("Phone pickups: the aircraft first drops the kit to you by parachute, then flies round for the catch (about 40 s longer). " +
			                      "Where the drop or the turn would not be clear, or off, the kit is set down beside you at once."));
		KitParachute = config.Bind(Section, "Kit parachute", FultonKitParachute.Native,
			new ConfigDescription("Native: the parachute from EFT's own airdrops, borrowed from the raid like the transport aircraft (raids without " +
			                      "airdrops fall back to Authored). Authored: TSC's own canopy."));

		AircraftLights = config.Bind(Section, "Aircraft lights", true,
			new ConfigDescription("Navigation lights, flashing red beacons and white strobes on the pickup aircraft, and landing lights " +
			                      "on its runs in (they show to whoever it is flying toward). Off: an unlit aircraft."));
		AircraftFlares = config.Bind(Section, "Aircraft flares", true,
			new ConfigDescription("The pickup aircraft pops infrared flares, the TSC A-10's, after the kit drop and as it climbs away " +
			                      "with you. Needs the A-10 bundle that ships with TSC."));
		AircraftJetSound = config.Bind(Section, "Jet engine sound", true,
			new ConfigDescription("The pickup aircraft sounds like the TSC A-10 (the P2V-7 Neptune flew with two jet pods beside its " +
			                      "radials): a steady jet roar and the A-10's flyby on each pass over you. Off: only the transport's drone."));
		ClipInCamera = config.Bind(Section, "Clip-in camera", true,
			new ConfigDescription("When you brace, the view tips down to watch the line's carabiner come up from the kit and clip in " +
			                      "at your chest, then comes back up toward the aircraft (about 1.7 s). Off: the carabiner still clips in; the view is yours."));
		BodyOnTheLine = config.Bind(Section, "Body on the line", true,
			new ConfigDescription("From the snatch your body hangs from the harness's chest ring and swings on the line, gripping the " +
			                      "harness's two handles: yanked off your feet as the line goes taut, streaming back on the tow, hanging " +
			                      "under the bay on the winch. Your view keeps its direction (within what your neck can turn) and rides at " +
			                      "your head. Off: you ride standing, as EFT animates you (turned off during a ride, the body is handed back within a second)."));
		FirstPersonBody = config.Bind(Section, "First-person body on the line", true,
			new ConfigDescription("While your body is on the line, first person draws your own torso, gloved hands and the rig, armour " +
			                      "and pack you wear (EFT normally hides them in first person and draws a separate pair of arms, which " +
			                      "are turned off). Your head and headgear stay as EFT draws them in first person. Every way the ride " +
			                      "ends hands rendering back to EFT. Off: EFT's first-person rendering throughout."));
		BraceStance = config.Bind(Section, "Braced stance", true,
			new ConfigDescription("While you wait for the catch, holding the harness's handles, your whole body stands braced: knees bent " +
			                      "and a little apart, hips sat back and down, back rounded over them, feet where they are, and the snatch " +
			                      "yanks you out of it. Off: EFT's own crouch under your arms, as before. Needs Body on the line."));
		SuitUp = config.Bind(Section, "Suit up at the kit", true,
			new ConfigDescription("While the balloon climbs, you put the harness on: you step up to the kit's bag, take the harness out by " +
			                      "its shoulder straps, lift it over your head and down onto your shoulders, click the belt's two side " +
			                      "buckles shut, cinch it and check the D-ring (about 8 s, starting once the balloon is off the bag; " +
			                      "you cannot move meanwhile, and you then wait at the kit for the brace). It starts only when you are " +
			                      "at the kit then, with room to stand beside it and time before the brace. Off (or when it cannot " +
			                      "start), the harness is on you from the brace, as before. Needs the authored props."));
		LaunchPull = config.Bind(Section, "Pull the launch handle", true,
			new ConfigDescription("When the kit is down and you are at it with nothing in your hands, you crouch at its arming panel and " +
			                      "yank the red launch handle out: the charge hisses and fires the balloon half a second later (about 2 s; " +
			                      "you cannot move meanwhile), and the suit-up follows straight on. The kit waits for you until it would " +
			                      "launch by itself (Kit deploy seconds). Off, or when nobody is at the kit in time, it launches by itself, " +
			                      "as before. Needs the authored props."));
		ClipInAtKit = config.Bind(Section, "Clip in at the kit", true,
			new ConfigDescription("After the suit-up, while you wait at the kit for the brace, you bend to the clip on your side of the " +
			                      "can, take its carabiner off with your right hand, click it into the harness's D-ring and tug it twice " +
			                      "(about 3 s, timed to be over just before the brace). Off, or when there is no time for it, the " +
			                      "carabiner clips in at the brace, as before."));
		SuitUpCamera = config.Bind(Section, "Suit-up camera", true,
			new ConfigDescription("First person: during the suit-up the view follows your head, into the kit, up at the harness going " +
			                      "over it, down at the buckles and the D-ring, and back up at the end. Off: the view stays yours (at your eyes)."));
		SnatchCamera = config.Bind(Section, "Snatch camera", true,
			new ConfigDescription("First person: at the hook-up the view swings down to your feet, in front of you, and follows them as " +
			                      "the line sweeps you off the ground; it is yours again about two seconds after lift-off. Off: the view stays yours."));
		GoAround = config.Bind(Section, "Go-around", true,
			new ConfigDescription("If you are not braced at the kit when the aircraft is about to catch (away from it, prone, phone or " +
			                      "inventory open), it pulls up over the balloon and comes round once more (about 44 s) instead of " +
			                      "calling the pickup off. A paid pickup only goes round when the second pass still fits its payment window."));
		IntoWind = config.Bind(Section, "Approach into the wind", true,
			new ConfigDescription("In the raid's wind the balloon streams downwind, its line leaning, and the aircraft flies its approach " +
			                      "into the wind to meet it, as the real crews did. Off, or in calm air: the line stands straight up and " +
			                      "the aircraft comes from where you are looking."));
		NightLights = config.Bind(Section, "Balloon night lights", true,
			new ConfigDescription("Strobes flash on top of and under the balloon and red lamps mark the line, brightest at dusk and " +
			                      "night (the strobes still show faintly by day)."));
		BalloonAttention = config.Bind(Section, "Balloon draws attention", true,
			new ConfigDescription("Bots within about 150 m, or 350 m with a clear view of the balloon, come to check it out once " +
			                      "it is up, and again if the aircraft has to go round."));
		RideEffects = config.Bind(Section, "Snatch and tow effects", true,
			new ConfigDescription("A harder jolt and a blur at the snatch, the view darkening under the load, and the wind roaring " +
			                      "past during the tow and the winch."));
		CargoFulton = config.Bind(Section, "Cargo Fulton", true,
			new ConfigDescription("Send a backpack home: in a raid, right-click a backpack (or look at one on the ground) and choose " +
			                      "\"Fulton to stash\". A Fulton kit from your inventory lifts it; the Pilot mails it to you after the raid. " +
			                      "Needs the raid's item delivery (transit or BTR), as the UH-60 cargo does."));

		KitDeploySeconds = BindFloat("Kit deploy seconds", d.KitDeploySeconds,
			FultonTimingPolicy.MinKitDeploySeconds, FultonTimingPolicy.MaxKitDeploySeconds,
			"Seconds for the kit to open before the balloon starts rising.");
		BalloonRiseSeconds = BindFloat("Balloon rise seconds", d.BalloonRiseSeconds,
			FultonTimingPolicy.MinBalloonRiseSeconds, FultonTimingPolicy.MaxBalloonRiseSeconds,
			"Seconds from the canister firing the balloon to the line at full height: it fills in about a second on the way up.");
		AircraftApproachSeconds = BindFloat("Aircraft approach seconds", d.AircraftApproachSeconds,
			FultonTimingPolicy.MinAircraftApproachSeconds, FultonTimingPolicy.MaxAircraftApproachSeconds,
			"Seconds from a fully raised line to the catch.");
		BraceLeadSeconds = BindFloat("Brace lead seconds", d.BraceLeadSeconds,
			FultonTimingPolicy.MinBraceLeadSeconds, FultonTimingPolicy.MaxBraceLeadSeconds,
			"Seconds before the catch when you are clipped in and control is taken.");
		LineLengthMeters = BindFloat("Line length (m)", d.LineLengthMeters,
			FultonTimingPolicy.MinLineLengthMeters, FultonTimingPolicy.MaxLineLengthMeters,
			"Pickup line length between the harness and the aircraft yoke at the catch. Under the snatch load the line stretches and the reel pays out, so the towed distance grows well beyond this.");
		AircraftSpeed = BindFloat("Aircraft speed (m/s)", d.AircraftSpeedMetersPerSecond,
			FultonTimingPolicy.MinAircraftSpeed, FultonTimingPolicy.MaxAircraftSpeed,
			"Pickup aircraft ground speed.");
		ClimbRate = BindFloat("Aircraft climb rate (m/s)", d.ClimbRateMetersPerSecond,
			FultonTimingPolicy.MinClimbRate, FultonTimingPolicy.MaxClimbRate,
			"Climb rate the aircraft reaches after the catch.");
		MaxLiftAcceleration = BindFloat("Max lift acceleration (m/s2)", d.MaxLiftAcceleration,
			FultonTimingPolicy.MinLiftAcceleration, FultonTimingPolicy.MaxLiftAccelerationLimit,
			"Upper bound of the line acceleration applied to the player during the snatch.");
		SlackRatio = BindFloat("Line slack ratio", d.SlackRatio,
			FultonTimingPolicy.MinSlackRatio, FultonTimingPolicy.MaxSlackRatio,
			"Line length divided by the catch distance. Higher values show more slack before the snatch.");
		TowSeconds = BindFloat("Tow seconds", d.TowSeconds,
			FultonTimingPolicy.MinTowSeconds, FultonTimingPolicy.MaxTowSeconds,
			"Seconds of tow after the catch before the extraction completes.");
		AttachRadius = BindFloat("Attach radius (m)", d.AttachRadiusMeters,
			FultonTimingPolicy.MinAttachRadius, FultonTimingPolicy.MaxAttachRadius,
			"How far from the kit you may be at the brace and still be clipped in.");
		ReelInSpeed = BindFloat("Winch reel-in (m/s)", d.ReelInMetersPerSecond,
			FultonTimingPolicy.MinReelIn, FultonTimingPolicy.MaxReelIn,
			"Line reel-in rate during the tow.");

		DeveloperTriggerEnabled = config.Bind(DeveloperSection, "Enable development trigger", false,
			new ConfigDescription("Development only: enables a hotkey that runs a free Fulton pickup at your position (solo, or a Fika raid that you host)."));
		DeveloperTriggerKey = config.Bind(DeveloperSection, "Development trigger key",
			new KeyboardShortcut(KeyCode.F9, KeyCode.LeftControl),
			new ConfigDescription("Hotkey for the development Fulton trigger. To set it, click it and press the key: that records the key " +
			                      "as the game sees it, which a typed name may not be on your keyboard layout. It works while you move."));
		DeveloperEnding = config.Bind(DeveloperSection, "Development run ending", FultonDeveloperEnding.LowerToGround,
			new ConfigDescription("LowerToGround: after the winch the view fades out and you are set back down at the pickup point, " +
			                      "so the raid keeps running for repeat tests. Extract uses the normal extraction endpoint."));
		DeveloperStartNow = config.Bind(DeveloperSection, "Start a development run now", false,
			new ConfigDescription("Development only (with the development trigger enabled): tick this in a raid to start a development " +
			                      "run at your position without the hotkey, then close F12. It unticks itself. Ticked again during the run, " +
			                      "it cancels the run before the catch, as the key does."));
		// A box left ticked (the game closed in between) is not a request.
		DeveloperStartNow.Value = false;
		DeveloperStartNow.SettingChanged += (_, _) =>
		{
			if (DeveloperStartNow.Value)
			{
				s_startRequested = true;
				DeveloperStartNow.Value = false;
			}
		};
		PoseLabKey = config.Bind(DeveloperSection, "Pose lab",
			new KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl),
			new ConfigDescription("Development only (with the development trigger enabled): holds your own player still in one pose on " +
			                      "the line, with the harness, the line and the first-person camera as on a ride but no swing or jolt, " +
			                      "to check the body, the hands on the handles and the view. Each pose writes a report to the log. Press again to stop."));
		PoseLabNextKey = config.Bind(DeveloperSection, "Pose lab next pose",
			new KeyboardShortcut(KeyCode.F11, KeyCode.LeftControl),
			new ConfigDescription("Pose lab: the next pose (tow, snatch, winch, brace, clip-in)."));
		PoseLabViewKey = config.Bind(DeveloperSection, "Pose lab side view",
			new KeyboardShortcut(KeyCode.F8, KeyCode.LeftControl),
			new ConfigDescription("Pose lab: switches between your eye and a view of the same pose from the side."));
		PoseLabReportKey = config.Bind(DeveloperSection, "Pose lab report",
			new KeyboardShortcut(KeyCode.F7, KeyCode.LeftControl),
			new ConfigDescription("Pose lab: writes the report for the pose again (what is drawn, the camera, the hands, the harness, " +
			                      "and how near the lens the body and its gear come)."));
		FollowCameraKey = config.Bind(DeveloperSection, "Follow camera",
			new KeyboardShortcut(KeyCode.F5, KeyCode.LeftControl),
			new ConfigDescription("Development only (with the development trigger enabled): a third-person camera that follows your player " +
			                      "anywhere in a raid, at any speed, so it stays with you onto the line and through the snatch, the tow and the " +
			                      "winch. Your player is drawn as EFT draws everyone else. It sits behind your chest along your look: move the " +
			                      "mouse to go round. Press again for first person (so do dying, the Uplink and turning the development trigger off)."));
		FollowCameraDistance = config.Bind(DeveloperSection, "Follow camera distance (m)", 3f,
			new ConfigDescription("How far behind your chest the follow camera sits. It comes closer where a wall or the ground is in the way.",
				new AcceptableValueRange<float>(1f, 20f)));
		FollowCameraHeight = config.Bind(DeveloperSection, "Follow camera height (m)", 0.5f,
			new ConfigDescription("How far above that the follow camera sits; it always looks at your chest.",
				new AcceptableValueRange<float>(-2f, 5f)));
		AircraftCamera = config.Bind(DeveloperSection, "Aircraft camera", false,
			new ConfigDescription("For recording: a feed from the pickup aircraft in a corner of the screen while it is in the air, " +
			                      "looking at you. Under the nose as it comes in; once it has passed over you, from the belly by the bomb " +
			                      "bay, back down the line at you on the tow and the winch. It zooms to keep you a fair size and keeps the " +
			                      "horizon level. Your own view is not changed. A second camera: it costs some frame rate while it shows. " +
			                      "Its key turns it on and off."));
		AircraftCameraKey = config.Bind(DeveloperSection, "Aircraft camera key",
			new KeyboardShortcut(KeyCode.F6, KeyCode.LeftControl),
			new ConfigDescription("Turns the aircraft camera on and off, at any time (it shows while a pickup's aircraft is in the air)."));
		AircraftCameraCorner = config.Bind(DeveloperSection, "Aircraft camera corner", FultonInsetCorner.TopLeft,
			new ConfigDescription("Which corner of the screen the aircraft camera's picture sits in."));
		AircraftCameraSize = config.Bind(DeveloperSection, "Aircraft camera size", FultonAircraftCameraPolicy.DefaultSize,
			new ConfigDescription("The aircraft camera's picture height as a share of the screen's (the picture is 16:9).",
				new AcceptableValueRange<float>(FultonAircraftCameraPolicy.MinSize, FultonAircraftCameraPolicy.MaxSize)));
		AircraftCameraCloseUp = config.Bind(DeveloperSection, "Aircraft camera close-up", true,
			new ConfigDescription("The aircraft camera frames you close up, as a long lens on the aircraft would, and draws the picture " +
			                      "from near you along that lens's line to you, so the world round you is drawn as your own view draws it " +
			                      "(shadows, grass and detail are only drawn near a camera). As you are reeled up to the bay it is the " +
			                      "lens itself again. Off: the wide lens, the aircraft's belly across the top of the picture and you small " +
			                      "far out."));
		AircraftCameraZoomFrom = config.Bind(DeveloperSection, "Aircraft camera zoom from (m)", FultonAircraftCameraPolicy.DefaultZoomFrom,
			new ConfigDescription("With the close-up on: further out than this the aircraft camera is the wide lens, the aircraft's " +
			                      "belly, nacelles and nose across the top of the picture as it comes in. From here it zooms in on you, " +
			                      "gradually, as the aircraft comes in, and back out the same way as it goes.",
				new AcceptableValueRange<float>(50f, 3000f)));
		AircraftCameraZoomTo = config.Bind(DeveloperSection, "Aircraft camera zoom to (m)", FultonAircraftCameraPolicy.DefaultZoomTo,
			new ConfigDescription("With the close-up on: the aircraft this near you, the zoom is all the way in (the close-up). Set it " +
			                      "at or above the zoom-from range for a cut instead of a zoom.",
				new AcceptableValueRange<float>(25f, 3000f)));
		AircraftCameraLook = config.Bind(DeveloperSection, "Aircraft camera look", true,
			new ConfigDescription("The aircraft camera's picture with your camera's own look: EFT's exposure and tone mapping, the " +
			                      "atmosphere's haze, brightness and sharpening, copied from your camera when the feed comes on (its night " +
			                      "vision, depth of field and blur stay yours). Off: the plain picture, much darker. Takes effect the next " +
			                      "time the feed comes on."));
		AircraftCameraLighting = config.Bind(DeveloperSection, "Aircraft camera lighting", true,
			new ConfigDescription("The aircraft camera's picture lit as the game lights its own cameras: EFT's ambient light (the sky's " +
			                      "light on everything, the dark of rooms) and its lamps, which it hands only your view and the scope's " +
			                      "camera. Off: the sun alone, black in the shade and under cloud. Takes effect the next time the feed " +
			                      "comes on."));
		RideNearClip = config.Bind(DeveloperSection, "Ride near clip (m)", 0f,
			new ConfigDescription("Development experiment: while the body is on the line, the first-person camera's near clip plane is " +
			                      "set to this. 0: EFT's own. Put back when the ride ends.", new AcceptableValueRange<float>(0f, 0.2f)));
		// The ride camera is TSC's (the hoist rides on it too), so TSC reads this setting from its own holder.
		FultonRideSettings.RideNearClip = RideNearClip;
		RideEyeForward = config.Bind(DeveloperSection, "Ride eye forward (m)", 0f,
			new ConfigDescription("Development experiment: while the body is on the line, the camera sits this far in front of the " +
			                      "posed eye. 0: at the eye.", new AcceptableValueRange<float>(-0.05f, 0.15f)));
		DefaultsRevision = config.Bind(DeveloperSection, "Fulton defaults revision", 0,
			new ConfigDescription("Internal: which Fulton default changes have been applied to this config.", null,
				new ConfigurationManagerAttributes { Browsable = false }));
		MigrateDefaults();

		ConfigEntry<float> BindFloat(string key, float value, float min, float max, string description)
		{
			return config.Bind(Section, key, value,
				new ConfigDescription(description, new AcceptableValueRange<float>(min, max)));
		}
	}

	/// <summary>
	/// A saved config keeps its values when a default changes, so a value still at an old default
	/// is moved to the new one once. Values someone changed themselves are left alone.
	/// </summary>
	private static void MigrateDefaults()
	{
		if (DefaultsRevision == null || DefaultsRevision.Value >= CurrentDefaultsRevision)
		{
			return;
		}

		FultonTuning d = FultonTimingPolicy.Defaults;
		if (DefaultsRevision.Value < 1)
		{
			if (Mathf.Approximately(LineLengthMeters.Value, FultonTimingPolicy.PreviousDefaultLineLengthMeters) &&
			    !Mathf.Approximately(d.LineLengthMeters, FultonTimingPolicy.PreviousDefaultLineLengthMeters))
			{
				LineLengthMeters.Value = d.LineLengthMeters;
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton: line length moved from the old default {FultonTimingPolicy.PreviousDefaultLineLengthMeters:0} m to {d.LineLengthMeters:0} m.");
			}

			MoveRiseFromOldDefault(FultonTimingPolicy.PreviousDefaultBalloonRiseSeconds, d.BalloonRiseSeconds);
		}

		if (DefaultsRevision.Value < 2)
		{
			MoveRiseFromOldDefault(FultonTimingPolicy.Revision1DefaultBalloonRiseSeconds, d.BalloonRiseSeconds);
		}

		if (DefaultsRevision.Value < 3)
		{
			// Round 20: the canister fires the balloon (a 4 s rise), and the approach is longer so the suit-up still fits.
			MoveRiseFromOldDefault(FultonTimingPolicy.Revision2DefaultBalloonRiseSeconds, d.BalloonRiseSeconds);
			if (Mathf.Approximately(AircraftApproachSeconds.Value, FultonTimingPolicy.Revision2DefaultAircraftApproachSeconds) &&
			    !Mathf.Approximately(d.AircraftApproachSeconds, FultonTimingPolicy.Revision2DefaultAircraftApproachSeconds))
			{
				AircraftApproachSeconds.Value = d.AircraftApproachSeconds;
				FireSupportPlugin.LogSource?.LogInfo(
					$"TSC Fulton: aircraft approach moved from the old default {FultonTimingPolicy.Revision2DefaultAircraftApproachSeconds:0} s to {d.AircraftApproachSeconds:0} s.");
			}
		}

		DefaultsRevision.Value = CurrentDefaultsRevision;
	}

	private static void MoveRiseFromOldDefault(float oldDefault, float newDefault)
	{
		if (Mathf.Approximately(BalloonRiseSeconds.Value, oldDefault) && !Mathf.Approximately(newDefault, oldDefault))
		{
			BalloonRiseSeconds.Value = newDefault;
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton: balloon rise moved from the old default {oldDefault:0} s to {newDefault:0} s.");
		}
	}

	/// <summary>Sanitized snapshot of the configured tuning (defaults when not initialized).</summary>
	internal static FultonTuning CaptureTuning()
	{
		if (!IsInitialized)
		{
			return FultonTimingPolicy.Defaults;
		}

		return FultonTimingPolicy.Sanitize(new FultonTuning(
			KitDeploySeconds.Value,
			BalloonRiseSeconds.Value,
			AircraftApproachSeconds.Value,
			BraceLeadSeconds.Value,
			LineLengthMeters.Value,
			AircraftSpeed.Value,
			ClimbRate.Value,
			MaxLiftAcceleration.Value,
			SlackRatio.Value,
			TowSeconds.Value,
			AttachRadius.Value,
			ReelInSpeed.Value));
	}

	/// <summary>
	/// Flight plan for the configured tuning. A combination that would skim the
	/// player along the ground, end the tow too low or overshoot the aircraft
	/// falls back to the default tuning (logged), never to a degraded pickup.
	/// </summary>
	internal static FultonFlightPlan CapturePlan()
	{
		FultonTuning tuning = CaptureTuning();
		FultonFlightPlan plan = FultonFlightPlanner.Plan(tuning);
		if (FultonFlightPlanner.IsAcceptable(plan, out string reason))
		{
			return plan;
		}

		FireSupportPlugin.LogSource?.LogWarning(
			$"TSC Fulton tuning rejected ({reason}); using the default Fulton timings and dimensions.");
		return FultonFlightPlanner.Plan(FultonTimingPolicy.Defaults);
	}

	internal static bool GetConfiguredEnabled() => Enabled?.Value ?? true;

	internal static int GetConfiguredCost() => CostRoubles?.Value ?? DefaultCost;

	internal static int GetRequestsPerRaid() => RequestsPerRaid?.Value ?? 1;
}
