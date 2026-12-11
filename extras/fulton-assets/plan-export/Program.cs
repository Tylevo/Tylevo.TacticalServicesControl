// Writes the default Fulton flight plan as JSON for preview_sequence.py.
//   dotnet run --project extras/fulton-assets/plan-export -- <out.json> [--drop <drop.json> [--landing x,y,z] [--side 1|-1] [--airframe neptune|il76]]
// --drop also writes the airdropped-kit plan (FultonDropPlanner): drop run, parachute descent and
// the turn back onto the approach. Its frame columns: time since launch, aircraft catch point
// (x, y, z), heading, pitch, bank, speed, kit released (0/1), landed (0/1), kit (x, y, z), kit yaw,
// chute open, chute collapse, kit velocity (x, y, z). The sequence's time zero (kit opening) is
// at deliverySeconds.
// The drop JSON also carries "arrival": the aircraft's arrival leg (FultonIngress) onto the drop
// run, frames [time before the run starts (negative), catch point (x, y, z), velocity (x, y, z)].
// Frame columns: time, aircraft catch point (x, y, z), harness (x, y, z), slack,
// lift acceleration, taut (0/1), aircraft velocity (y, z), aircraft present (0/1), the view's
// fade to black (FultonWinch.Fade), and the line's upper end (x, y, z: the yoke lock during the
// tow, the hatch during the winch). Unity axes, site frame: +Z is the aircraft heading, the brace
// point is the origin, time 0 is the kit deploy. Before "arrivalStart" the aircraft is not in the
// scene yet; from there until the approach starts it flies its arrival leg (far out and above the
// line, descending onto it). After the tow the frames follow the winch up to the hatch
// (FultonSiteValidator.HarnessAt) for --airframe (default the Neptune's bomb bay).
// --lean <degrees>: the balloon line leans that far in the wind (FultonFlightPlanner.Plan's lean);
//   "catchZ" and "lineDir" give the leaning catch point and line.
// --go-around <out.json>: the go-around (FultonGoAroundPlanner) for this plan, frames [time since
//   the break-off, catch point (x, y, z), heading, pitch, bank, speed].
// --sounds <dir>: WAVs of the synthesised wind roar loop (played round three times), radio squelch, and the suit-up's
//   buckle click, cinch and rustle, and fulton_suitup.wav: the suit-up's sounds at their times (FultonDonning.Sounds).
// --dangle <out.json>: the body on the line (FultonDangle) for this plan and --airframe, facing the incoming
//   aircraft (-Z), in --wind x,z (EFT's wind vector, strength 0..1; the air moves toward it). Frames at 60 Hz from
//   the catch: [time since the catch, weight, ring (x, y, z), body rotation (x, y, z, w), then each joint of
//   "joints" (x, y, z)], site frame.
// --body <out.json>: the whole skeleton as the plugin poses it (FultonBodySolver over the --dangle body on
//   the line, the harness from --payload <fulton_props.json> when it has its handle anchors): every bone's
//   world transform, the eye, the harness, the carabiner and the handles, site frame. Frames from --body-from
//   to --body-to seconds after the catch at --body-fps, the head turned to --body-look (feet, hands, ahead,
//   level, ring for the chest ring, and clip for the carabiner in the hand); or only --body-shots "name:tau:look[:pose],...", where a
//   pose (ClipIn|Brace|Snatch|Tow|Winch) holds that authored pose for the shot, as --body-pose does for all of
//   them (the pose lab's frozen poses); the clip-in puts the carabiner in the right hand where FultonClipIn shows it.
//   --fit-points <points.json> fits the harness over an outfit first (FultonHarnessFit; body/gear_points.py writes
//   the torso's points), and --chest-points <chest.json> gives the solver's chin stop the upper chest's
//   (gear_points.py --chest), as FultonHarnessProp.Fit measures them in game.
// --motion suitup|pull|clip --motion-out <out.json> --payload <fulton_props.json> [--fit-points points.json] [--motion-fps 60] [--side 1|-1]:
//   round 23's standing motions at the kit (MotionExport: the suit-up, the launch pull, the clip-in with the clip on the right (1) or
//   left (-1) front of the can), as --don writes the suit-up, with the kit's handle, lid and carabiner per frame.
// --tail <out.json> --payload <fulton_props.json> [--tail-seconds 6] [--tail-fps 60]: round 21's line tail (TailExport,
//   FultonLineTail) paying out of the kit's tube after the body on the line, with the teammates' clips, for preview_tail.py.
// --don <out.json> --payload <fulton_props.json> [--fit-points points.json] [--don-fps 24] [--don-at t,t,...]: the
//   suit-up (FultonDonning) as the plugin poses it, for preview_don.py: every bone's world transform, the eye and the
//   view, frame by frame, and every point of the fitted harness where FultonHarnessRig puts it (out.f32: float32
//   x, y, z per point, the payload's parts in order without the carabiner, a frame after another). The suit-up's own
//   frame: the player's spot at the origin, facing +Z, the kit's bag FultonDonning.KitDistance ahead.
using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Globalization;
using System.Text;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
string Arg(string name, string fallback)
{
	int i = Array.IndexOf(args, name);
	return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

FultonTuning t = FultonTimingPolicy.Defaults;
float lean = float.Parse(Arg("--lean", "0"));
FultonFlightPlan plan = FultonFlightPlanner.Plan(t, FultonFlightPlanner.DefaultHarnessHeight, lean);
FultonAirframe airframe = Arg("--airframe", "neptune") == "il76" ? FultonAirframe.Il76 : FultonAirframe.Neptune;
const float fps = 24f;
// As FultonSequence.Launch: the arrival leg ends where the approach starts.
float approachStartTime = t.KitDeploySeconds + t.BalloonRiseSeconds;
FultonIngress arrival = FultonIngress.Plan(plan.GetApproachPoint(t.AircraftApproachSeconds), 0f, t.AircraftSpeedMetersPerSecond, approachStartTime);
float arrivalStart = arrival != null ? approachStartTime - arrival.Seconds : approachStartTime;
var sb = new StringBuilder();
sb.Append("{\"fps\":24,");
sb.Append($"\"kitDeploy\":{t.KitDeploySeconds},\"balloonRise\":{t.BalloonRiseSeconds},\"approach\":{t.AircraftApproachSeconds},\"braceLead\":{t.BraceLeadSeconds},\"tow\":{t.TowSeconds},");
sb.Append($"\"preCatch\":{t.PreCatchSeconds},\"catchHeight\":{plan.CatchHeight},\"harnessHeight\":{plan.HarnessHeight},\"lineLength\":{t.LineLengthMeters},\"speed\":{t.AircraftSpeedMetersPerSecond},");
sb.Append($"\"arrivalStart\":{arrivalStart},\"arrivalSeconds\":{arrival?.Seconds ?? 0f},\"arrivalHeight\":{arrival?.Height ?? 0f},\"arrivalDistance\":{arrival?.Distance ?? 0f},");
sb.Append($"\"tautTime\":{plan.TautTime},\"liftOffTime\":{plan.LiftOffTime},\"peakLift\":{plan.PeakLiftAcceleration},\"peakLiftTime\":{plan.PeakLiftTime},");
System.Numerics.Vector3 lineDir = plan.LineDirection;
sb.Append($"\"lean\":{plan.LeanDegrees},\"catchZ\":{plan.CatchZ},\"lineDir\":[{lineDir.X},{lineDir.Y},{lineDir.Z}],");
sb.Append($"\"winchSeconds\":{FultonWinch.Seconds},\"winchFade\":{FultonWinch.FadeSeconds},\"hatchBehind\":{airframe.ReleaseBehindCatch},\"hatchAbove\":{airframe.ReleaseAboveCatch},");
sb.Append("\"frames\":[");
float total = t.PreCatchSeconds + t.TowSeconds + FultonWinch.Seconds + 1.0f;
int n = (int)(total * fps);
for (int i = 0; i <= n; i++)
{
	float time = i / fps;
	float tau = time - t.PreCatchSeconds;
	System.Numerics.Vector3 air;
	System.Numerics.Vector3 harness;
	float slack = 0f;
	float lift = 0f;
	bool taut = false;
	System.Numerics.Vector3 arrivalVelocity = default;
	bool onArrival = arrival != null && time < approachStartTime;
	if (onArrival)
	{
		air = arrival!.Sample(time - arrivalStart, out arrivalVelocity);
		harness = new System.Numerics.Vector3(0f, plan.HarnessHeight, 0f);
	}
	else if (tau < 0f)
	{
		air = plan.GetApproachPoint(-tau);
		harness = new System.Numerics.Vector3(0f, plan.HarnessHeight, 0f);
	}
	else if (tau <= t.TowSeconds)
	{
		FultonFlightSample s = plan.Evaluate(tau);
		air = s.AircraftCatchPoint;
		// The ride the game flies (FultonRidePath), with its hand-over to the winch.
		harness = FultonRidePath.HarnessAt(plan, airframe, tau);
		slack = s.Slack;
		lift = s.LiftAcceleration;
		taut = s.LineTaut;
	}
	else
	{
		// The winch: reeled up to the hatch, then held there (FultonRidePath, as the game flies it).
		air = plan.AircraftPointAt(tau);
		harness = FultonRidePath.HarnessAt(plan, airframe, tau);
		taut = true;
	}

	float fade = tau > t.TowSeconds ? FultonWinch.Fade(tau - t.TowSeconds) : 0f;
	System.Numerics.Vector3 upper = tau > t.TowSeconds ? FultonWinch.Hatch(plan, airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, tau) : air;

	System.Numerics.Vector3 velocity = onArrival
		? arrivalVelocity
		: tau < 0f
			? new System.Numerics.Vector3(0f, 0f, t.AircraftSpeedMetersPerSecond)
			: FultonFlightPlanner.AircraftVelocity(t, tau);
	bool present = time >= arrivalStart;
	if (i > 0)
	{
		sb.Append(',');
	}

	sb.Append($"[{time:0.####},{air.X:0.###},{air.Y:0.###},{air.Z:0.###},{harness.X:0.###},{harness.Y:0.###},{harness.Z:0.###},{slack:0.###},{lift:0.###},{(taut ? 1 : 0)},{velocity.Y:0.###},{velocity.Z:0.###},{(present ? 1 : 0)},{fade:0.####},{upper.X:0.###},{upper.Y:0.###},{upper.Z:0.###}]");
}

sb.Append("]}");
File.WriteAllText(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "plan_default.json", sb.ToString());
Console.WriteLine($"frames={n + 1} catch={plan.CatchHeight:0.0}m preCatch={t.PreCatchSeconds:0.0}s taut={plan.TautTime:0.00} liftoff={plan.LiftOffTime:0.00} " +
	$"peak={plan.PeakLiftAcceleration:0.0}@{plan.PeakLiftTime:0.00} towEnd={plan.Evaluate(t.TowSeconds).Harness.Y - plan.HarnessHeight:0.0}m " +
	$"arrival={arrival?.Seconds ?? 0f:0.0}s from {(arrival == null ? 0f : -arrival.Start.Z):0}m out at {(arrival == null ? 0f : arrival.Start.Y):0}m (appears t={arrivalStart:0.0}s), " +
	$"maxDescent={(arrival == null ? 0f : Enumerable.Range(0, 91).Max(k => arrival.DescentDegrees(k * arrival.Seconds / 90f))):0.0}deg");
int dangleArg = Array.IndexOf(args, "--dangle");
if (dangleArg >= 0)
{
	float[] w = Arg("--wind", "0,0").Split(',').Select(float.Parse).ToArray();
	var windSite = new System.Numerics.Vector3(w[0], 0f, w[1]) * FultonDangle.WindSpeedPerStrength;
	FultonDanglePlan dangle = FultonDangle.Plan(plan, airframe, windSite, -System.Numerics.Vector3.UnitZ);
	var gb = new StringBuilder();
	gb.Append($"{{\"fps\":60,\"tautTime\":{dangle.TautTime},\"liftOffTime\":{dangle.LiftOffTime},\"tow\":{t.TowSeconds},\"winchSeconds\":{FultonWinch.Seconds},\"joints\":[");
	gb.Append(string.Join(",", Enum.GetNames(typeof(FultonDangleJoint)).Select(name => $"\"{name}\"")));
	gb.Append("],\"frames\":[");
	for (int i = 0; i < dangle.Samples.Length; i++)
	{
		FultonDanglePose pose = dangle.Samples[i];
		if (i > 0)
		{
			gb.Append(',');
		}

		gb.Append($"[{pose.Time:0.####},{pose.Weight:0.###},{pose.Ring.X:0.####},{pose.Ring.Y:0.####},{pose.Ring.Z:0.####},");
		gb.Append($"{pose.Body.X:0.#####},{pose.Body.Y:0.#####},{pose.Body.Z:0.#####},{pose.Body.W:0.#####}");
		foreach (System.Numerics.Vector3 joint in pose.Joints)
		{
			gb.Append($",{joint.X:0.####},{joint.Y:0.####},{joint.Z:0.####}");
		}

		gb.Append(']');
	}

	gb.Append("]}");
	File.WriteAllText(args[dangleArg + 1], gb.ToString());
	Console.WriteLine($"dangle: {dangle.Samples.Length} samples over {dangle.Duration:0.0}s, taut={dangle.TautTime:0.00}s liftoff={dangle.LiftOffTime:0.00}s");
}

int bodyArg = Array.IndexOf(args, "--body");
if (bodyArg >= 0)
{
	float[] w = Arg("--wind", "0,0").Split(',').Select(float.Parse).ToArray();
	var windSite = new System.Numerics.Vector3(w[0], 0f, w[1]) * FultonDangle.WindSpeedPerStrength;
	FultonDanglePlan dangle = FultonDangle.Plan(plan, airframe, windSite, -System.Numerics.Vector3.UnitZ);
	BodyExport.Harness harness = BodyExport.Harness.Load(Arg("--payload", ""));
	string fitPoints = Arg("--fit-points", "");
	if (fitPoints.Length > 0)
	{
		var points = System.Text.Json.JsonSerializer.Deserialize<float[][]>(File.ReadAllText(fitPoints))!
			.Select(p => new System.Numerics.Vector3(p[0], p[1], p[2])).ToList();
		harness.FitOver(points);
	}

	string chestPoints = Arg("--chest-points", "");
	if (chestPoints.Length > 0)
	{
		harness.Chest = System.Text.Json.JsonSerializer.Deserialize<float[][]>(File.ReadAllText(chestPoints))!
			.Select(p => new System.Numerics.Vector3(p[0], p[1], p[2])).ToArray();
		Console.WriteLine($"chin stop: {harness.Chest.Length} points of the upper chest");
	}
	var shots = new List<BodyExport.Shot>();
	string list = Arg("--body-shots", "");
	if (list.Length > 0)
	{
		foreach (string item in list.Split(','))
		{
			string[] f = item.Split(':');
			shots.Add(new BodyExport.Shot(f[0], float.Parse(f[1]), f.Length > 2 ? f[2] : "level", f.Length > 3 ? f[3] : ""));
		}
	}
	else
	{
		float from = float.Parse(Arg("--body-from", "0"));
		float to = float.Parse(Arg("--body-to", (t.TowSeconds + FultonWinch.Seconds).ToString(CultureInfo.InvariantCulture)));
		float bodyFps = float.Parse(Arg("--body-fps", "30"));
		string look = Arg("--body-look", "feet");
		for (int k = 0; from + k / bodyFps <= to + 1e-4f; k++)
		{
			shots.Add(new BodyExport.Shot($"f{k:0000}", from + k / bodyFps, look));
		}
	}

	BodyExport.Write(args[bodyArg + 1], plan, airframe, dangle, harness, shots, Arg("--body-pose", ""));
}

int tailArg = Array.IndexOf(args, "--tail");
if (tailArg >= 0)
{
	FultonDanglePlan tailDangle = FultonDangle.Plan(plan, airframe, System.Numerics.Vector3.Zero, -System.Numerics.Vector3.UnitZ);
	TailExport.Write(args[tailArg + 1], Arg("--payload", ""), plan, tailDangle, float.Parse(Arg("--tail-seconds", "6")), float.Parse(Arg("--tail-fps", "60")));
}

int sceneArg = Array.IndexOf(args, "--scene");
if (sceneArg >= 0)
{
	// The brace with its clip-in, or the ride (SceneExport), on EFT's skeleton for export_don_blend.py:
	//   --scene brace|ride --scene-out <out.json> [--scene-fps 60] --payload <fulton_props.json> --fit-points <torso.json> [--chest-points <chest.json>]
	//   [--scene-stance off]: without the braced stance (round 15), the body under the arms standing as before.
	float[] w = Arg("--wind", "0,0").Split(',').Select(float.Parse).ToArray();
	var windSite = new System.Numerics.Vector3(w[0], 0f, w[1]) * FultonDangle.WindSpeedPerStrength;
	FultonDanglePlan dangle = FultonDangle.Plan(plan, airframe, windSite, -System.Numerics.Vector3.UnitZ);
	BodyExport.Harness harness = BodyExport.Harness.Load(Arg("--payload", ""));
	string fitPoints = Arg("--fit-points", "");
	if (fitPoints.Length > 0)
	{
		harness.FitOver(System.Text.Json.JsonSerializer.Deserialize<float[][]>(File.ReadAllText(fitPoints))!
			.Select(p => new System.Numerics.Vector3(p[0], p[1], p[2])).ToList());
	}

	string chestPoints = Arg("--chest-points", "");
	if (chestPoints.Length > 0)
	{
		harness.Chest = System.Text.Json.JsonSerializer.Deserialize<float[][]>(File.ReadAllText(chestPoints))!
			.Select(p => new System.Numerics.Vector3(p[0], p[1], p[2])).ToArray();
	}

	SceneExport.Write(Arg("--scene-out", "scene.json"), args[sceneArg + 1], plan, airframe, dangle, harness, Arg("--payload", ""),
		float.Parse(Arg("--scene-fps", "60"), CultureInfo.InvariantCulture), Arg("--scene-stance", "on") != "off");
}

int donArg = Array.IndexOf(args, "--don");
if (donArg >= 0)
{
	// The suit-up (FultonDonning) on EFT's skeleton with the harness as the plugin moves it, for preview_don.py.
	BodyExport.Harness harness = BodyExport.Harness.Load(Arg("--payload", ""));
	string fitPoints = Arg("--fit-points", "");
	if (fitPoints.Length > 0)
	{
		var points = System.Text.Json.JsonSerializer.Deserialize<float[][]>(File.ReadAllText(fitPoints))!
			.Select(p => new System.Numerics.Vector3(p[0], p[1], p[2])).ToList();
		harness.FitOver(points);
	}

	DonExport.Write(args[donArg + 1], Arg("--payload", ""), harness, float.Parse(Arg("--don-fps", "24")), Arg("--don-at", ""));
}

int motionArg = Array.IndexOf(args, "--motion");
if (motionArg >= 0)
{
	// Round 23: a standing motion at the kit (suitup, pull or clip) as the plugin poses it, for preview_don.py and export_don_blend.py.
	BodyExport.Harness harness = BodyExport.Harness.Load(Arg("--payload", ""));
	string fitPoints = Arg("--fit-points", "");
	if (fitPoints.Length > 0)
	{
		var points = System.Text.Json.JsonSerializer.Deserialize<float[][]>(File.ReadAllText(fitPoints))!
			.Select(p => new System.Numerics.Vector3(p[0], p[1], p[2])).ToList();
		harness.FitOver(points);
	}

	MotionExport.Write(Arg("--motion-out", $"{args[motionArg + 1]}.json"), Arg("--payload", ""), harness, float.Parse(Arg("--motion-fps", "60")),
		args[motionArg + 1], float.Parse(Arg("--side", "1")));
}

int dropArg = Array.IndexOf(args, "--drop");
if (dropArg >= 0)
{
	float[] l = Arg("--landing", "1.8,0,-0.6").Split(',').Select(float.Parse).ToArray();
	int side = int.Parse(Arg("--side", "1"));
	if (!FultonDropPlanner.TryPlan(t, plan.CatchHeight, new System.Numerics.Vector3(l[0], l[1], l[2]), side, out FultonDropPlan drop, out string reason,
		    airframe.ReleaseBehindCatch, airframe.ReleaseAboveCatch, plan.CatchZ))
	{
		Console.Error.WriteLine($"drop plan failed: {reason}");
		return 1;
	}

	var db = new StringBuilder();
	db.Append($"{{\"fps\":24,\"airframe\":\"{airframe.Kind}\",\"releaseBehind\":{airframe.ReleaseBehindCatch},\"releaseAbove\":{airframe.ReleaseAboveCatch},\"side\":{drop.TurnSide},\"landing\":[{drop.LandingPoint.X},{drop.LandingPoint.Y},{drop.LandingPoint.Z}],\"kitYaw\":{drop.KitYawDegrees:0.###},");
	db.Append($"\"dropHeight\":{drop.DropHeight:0.###},\"dropSpeed\":{drop.DropSpeed},\"release\":[{drop.ReleasePoint.X:0.###},{drop.ReleasePoint.Y:0.###},{drop.ReleasePoint.Z:0.###}],");
	db.Append($"\"releaseTime\":{drop.ReleaseTime:0.###},\"landTime\":{drop.LandTime:0.###},\"joinTime\":{drop.JoinTime:0.###},\"deliverySeconds\":{drop.DeliverySeconds:0.###},\"holdSeconds\":{drop.HoldSeconds:0.###},");
	db.Append($"\"totalPreCatch\":{drop.TotalPreCatchSeconds:0.###},\"pathLength\":{drop.PathLength:0.#},\"maxBank\":{drop.MaxBankDegrees:0.##},\"r1\":{drop.FirstTurnRadius:0.#},\"r2\":{drop.SecondTurnRadius:0.#},\"throw\":{drop.HorizontalTravel:0.##},");
	FultonDropAircraftPose runStart = drop.SampleAircraft(0f);
	FultonIngress dropArrival = FultonIngress.Plan(runStart.CatchPoint, runStart.HeadingDegrees, runStart.Speed, FultonIngress.MaxSeconds);
	if (dropArrival != null)
	{
		db.Append($"\"arrival\":{{\"seconds\":{dropArrival.Seconds:0.###},\"height\":{dropArrival.Height:0.###},\"distance\":{dropArrival.Distance:0.#},\"frames\":[");
		int a = (int)(dropArrival.Seconds * fps);
		for (int i = 0; i <= a; i++)
		{
			float time = i / fps;
			System.Numerics.Vector3 p = dropArrival.Sample(time, out System.Numerics.Vector3 v);
			db.Append(i > 0 ? "," : "");
			db.Append($"[{time - dropArrival.Seconds:0.####},{p.X:0.###},{p.Y:0.###},{p.Z:0.###},{v.X:0.###},{v.Y:0.###},{v.Z:0.###}]");
		}

		db.Append("]},");
	}

	db.Append("\"frames\":[");
	int m = (int)((drop.JoinTime + 0.5f) * fps);
	for (int i = 0; i <= m; i++)
	{
		float time = i / fps;
		FultonDropAircraftPose a = drop.SampleAircraft(time);
		FultonDropKitPose k = drop.SampleKit(time);
		if (i > 0)
		{
			db.Append(',');
		}

		db.Append($"[{time:0.####},{a.CatchPoint.X:0.###},{a.CatchPoint.Y:0.###},{a.CatchPoint.Z:0.###},{a.HeadingDegrees:0.###},{a.PitchDegrees:0.###},{a.BankDegrees:0.###},{a.Speed:0.###},");
		db.Append($"{(k.Released ? 1 : 0)},{(k.Landed ? 1 : 0)},{k.Position.X:0.###},{k.Position.Y:0.###},{k.Position.Z:0.###},{k.YawDegrees:0.###},{k.ChuteOpen01:0.####},{k.ChuteCollapse01:0.####},{k.Velocity.X:0.###},{k.Velocity.Y:0.###},{k.Velocity.Z:0.###}]");
	}

	db.Append("]}");
	File.WriteAllText(args[dropArg + 1], db.ToString());
	Console.WriteLine($"drop: release={drop.ReleaseTime:0.0}s land={drop.LandTime:0.0}s join={drop.JoinTime:0.0}s delivery={drop.DeliverySeconds:0.0}s hold={drop.HoldSeconds:0.0}s " +
		$"total pre-catch={drop.TotalPreCatchSeconds:0.0}s path={drop.PathLength:0}m r1={drop.FirstTurnRadius:0} r2={drop.SecondTurnRadius:0} " +
		$"maxBank={drop.MaxBankDegrees:0.0} dropHeight={drop.DropHeight:0.0} throw={drop.HorizontalTravel:0.0} " +
		$"arrival={dropArrival?.Seconds ?? 0f:0.0}s from {(dropArrival == null ? 0f : MathF.Abs(dropArrival.Start.Z - drop.ReleasePoint.Z)):0}m short of the release at {(dropArrival == null ? 0f : dropArrival.Start.Y):0}m " +
		$"=> order to catch {drop.TotalPreCatchSeconds + (dropArrival?.Seconds ?? 0f):0.0}s");
}

int goAroundArg = Array.IndexOf(args, "--go-around");
if (goAroundArg >= 0)
{
	int side = int.Parse(Arg("--side", "1"));
	float breakOff = Math.Max(t.BraceLeadSeconds, FultonGoAroundPlanner.MinBreakOffSeconds);
	if (!FultonGoAroundPlanner.TryPlan(plan, breakOff, 9f, side, out FultonGoAroundPlan goAround, out string reason))
	{
		Console.Error.WriteLine($"go-around plan failed: {reason}");
		return 1;
	}

	var gb = new StringBuilder();
	gb.Append($"{{\"fps\":24,\"side\":{goAround.TurnSide},\"breakOff\":{goAround.BreakOffSecondsBeforeCatch},\"balloonSeconds\":{goAround.BalloonSeconds:0.###},");
	gb.Append($"\"passHeight\":{goAround.PassHeight:0.###},\"balloonTop\":{goAround.BalloonTop:0.###},\"joinTime\":{goAround.JoinTime:0.###},");
	gb.Append($"\"secondsToNewCatch\":{goAround.SecondsToNewCatch:0.###},\"addedSeconds\":{goAround.AddedSeconds:0.###},\"radius\":{goAround.TurnRadius:0.#},");
	gb.Append($"\"maxBank\":{goAround.MaxBankDegrees:0.##},\"pathLength\":{goAround.PathLength:0.#},\"frames\":[");
	int g = (int)((goAround.JoinTime + 0.5f) * fps);
	for (int i = 0; i <= g; i++)
	{
		float time = i / fps;
		FultonDropAircraftPose a = goAround.Sample(time);
		gb.Append(i > 0 ? "," : "");
		gb.Append($"[{time:0.####},{a.CatchPoint.X:0.###},{a.CatchPoint.Y:0.###},{a.CatchPoint.Z:0.###},{a.HeadingDegrees:0.###},{a.PitchDegrees:0.###},{a.BankDegrees:0.###},{a.Speed:0.###}]");
	}

	gb.Append("]}");
	File.WriteAllText(args[goAroundArg + 1], gb.ToString());
	float firstCatch = t.PreCatchSeconds;
	Console.WriteLine($"go-around: break off {breakOff:0.0}s before the catch, over the balloon {goAround.BalloonSeconds:0.0}s later at {goAround.PassHeight:0} m " +
		$"(balloon top {goAround.BalloonTop:0} m), join {goAround.JoinTime:0.0}s, second catch {goAround.AddedSeconds:0.0}s after the first " +
		$"(at {firstCatch - breakOff + goAround.SecondsToNewCatch:0.0}s), r={goAround.TurnRadius:0}, maxBank={goAround.MaxBankDegrees:0.0}, path={goAround.PathLength:0}m");
}

int soundsArg = Array.IndexOf(args, "--sounds");
if (soundsArg >= 0)
{
	string dir = args[soundsArg + 1];
	Directory.CreateDirectory(dir);
	float[] wind = FultonAudioMath.WindRoarLoopSamples();
	var round = new float[wind.Length * 3];
	for (int k = 0; k < 3; k++)
	{
		Array.Copy(wind, 0, round, k * wind.Length, wind.Length);
	}

	WriteWav(Path.Combine(dir, "fulton_wind_roar_loop3.wav"), round);
	WriteWav(Path.Combine(dir, "fulton_radio_squelch.wav"), FultonAudioMath.RadioSquelchSamples());
	float[] buckle = FultonAudioMath.BuckleSamples();
	float[] cinch = FultonAudioMath.CinchSamples();
	float[] rustle = FultonAudioMath.RustleSamples();
	WriteWav(Path.Combine(dir, "fulton_buckle.wav"), buckle);
	WriteWav(Path.Combine(dir, "fulton_cinch.wav"), cinch);
	WriteWav(Path.Combine(dir, "fulton_rustle.wav"), rustle);
	// The suit-up as it is heard, at the plugin's volumes (FultonSuitUp.Play): 0.8 buckle, 0.65 cinch, 0.5 rustle.
	var suitUp = new float[(int)((FultonDonning.Duration + 0.5f) * FultonAudioMath.SampleRate)];
	foreach ((float at, FultonDonSound sound) in FultonDonning.Sounds)
	{
		(float[] clip, float volume) = sound switch
		{
			FultonDonSound.Buckle => (buckle, 0.8f),
			FultonDonSound.Cinch => (cinch, 0.65f),
			_ => (rustle, 0.5f),
		};
		int start = (int)(at * FultonAudioMath.SampleRate);
		for (int i = 0; i < clip.Length && start + i < suitUp.Length; i++)
		{
			suitUp[start + i] = Math.Clamp(suitUp[start + i] + clip[i] * volume, -1f, 1f);
		}
	}

	WriteWav(Path.Combine(dir, "fulton_suitup.wav"), suitUp);
	Console.WriteLine($"sounds: wind loop {wind.Length / (float)FultonAudioMath.SampleRate:0.0}s (written 3x), squelch {FultonAudioMath.SquelchSeconds:0.00}s, " +
	                  $"buckle {FultonAudioMath.BuckleSeconds:0.00}s, cinch {FultonAudioMath.CinchSeconds:0.00}s, rustle {FultonAudioMath.RustleSeconds:0.00}s, " +
	                  $"the suit-up's {FultonDonning.Sounds.Length} sounds over {FultonDonning.Duration:0.0}s -> {dir}");
}

return 0;

static void WriteWav(string path, float[] samples)
{
	using var stream = File.Create(path);
	using var w = new BinaryWriter(stream);
	int rate = FultonAudioMath.SampleRate;
	w.Write(Encoding.ASCII.GetBytes("RIFF"));
	w.Write(36 + samples.Length * 2);
	w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
	w.Write(16);
	w.Write((short)1);
	w.Write((short)1);
	w.Write(rate);
	w.Write(rate * 2);
	w.Write((short)2);
	w.Write((short)16);
	w.Write(Encoding.ASCII.GetBytes("data"));
	w.Write(samples.Length * 2);
	foreach (float s in samples)
	{
		w.Write((short)Math.Clamp((int)MathF.Round(s * 32767f), -32768, 32767));
	}
}
