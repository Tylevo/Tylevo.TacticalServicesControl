using SamSWAT.FireSupport.ArysReloaded.Unity;
using System.Numerics;
using System.Text.RegularExpressions;

/// <summary>
/// Round 12: the aircraft camera in game (its own camera, the player drawn as from outside for its render only, everything
/// put back), and the four lens flashes of playtest 6 (the body and the harness drawn while the view was still in the
/// neck, a marker flag rising past the face).
/// </summary>
internal static class FultonRound12Tests
{
	[RegressionTest]
	private static void TheAircraftCameraIsACameraOfItsOwnDrawnBeforeTheGames()
	{
		string source = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraftCamera.cs");
		string build = FultonWindAndWinchTests.Between(source, "private bool Build()", "private void BuildOverlay()");
		AssertEx.Contains("_camera.CopyFrom(main);", build, "the game camera's settings");
		FultonWindAndWinchTests.AssertBefore(build, "_camera.CopyFrom(main);", "lensObject.tag = \"Untagged\";", "and never the main camera's tag");
		FultonWindAndWinchTests.AssertBefore(build, "_camera.CopyFrom(main);", "_camera.depth = main.depth - 1f;", "drawn just before the game's");
		FultonWindAndWinchTests.AssertBefore(build, "_camera.CopyFrom(main);", "_camera.targetTexture = null;");
		AssertEx.Contains("_camera.enabled = false;", build, "off until its texture is set");
		FultonWindAndWinchTests.AssertBefore(build, "Layout();", "_camera.enabled = true;");
		AssertEx.Contains("if (_camera.clearFlags is CameraClearFlags.Depth or CameraClearFlags.Nothing)", build, "a texture of its own is cleared");
		AssertEx.Contains("lensObject.AddComponent<FultonAircraftLens>().Owner = this;", build);
		AssertEx.Contains("canvas.renderMode = RenderMode.ScreenSpaceOverlay;", source);
		AssertEx.Contains("canvas.sortingOrder = CanvasOrder;", source);
		Match order = Regex.Match(source, @"public const int CanvasOrder = (\d+);");
		AssertEx.True(order.Success && int.Parse(order.Groups[1].Value) < FultonHudFade.TopOrder && int.Parse(order.Groups[1].Value) > 1,
			"over EFT's HUD, under the ride's fade to black");
		AssertEx.False(source.Contains("MainCamera"), "no main camera tag anywhere");
		AssertEx.False(source.Contains("DontDestroyOnLoad"), "the feed goes with the scene");
	}

	[RegressionTest]
	private static void EverythingTheFeedsRenderChangesIsPutBack()
	{
		string source = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraftCamera.cs");
		string lens = FultonWindAndWinchTests.Between(source, "internal sealed class FultonAircraftLens : MonoBehaviour", "internal sealed class FultonOutsideView");
		AssertEx.Contains("private void OnPreCull()", lens);
		AssertEx.Contains("Owner.BeforeRender();", lens);
		AssertEx.Contains("private void OnPostRender()", lens);
		AssertEx.Contains("private void OnDisable()", lens, "a lens turned off between the two puts it back too");
		Assert.Count(2, "Owner.AfterRender();", lens);

		string before = FultonWindAndWinchTests.Between(source, "internal void BeforeRender()", "internal void AfterRender()");
		FultonWindAndWinchTests.AssertBefore(before, "if (_rendering)\n\t\t{\n\t\t\tAfterRender();", "_rendering = true;", "never begun twice without the end");
		FultonWindAndWinchTests.AssertBefore(before, "_rendering = true;", "_outside.Begin(_sequence.CameraPlayer, _sequence.CameraHarness);");
		FultonWindAndWinchTests.AssertBefore(before, "_rendering = true;", "_sizedLine?.WidthFor(eye,");
		string failed = FultonWindAndWinchTests.Between(before, "catch (Exception ex)", "\n\t}\n");
		FultonWindAndWinchTests.AssertBefore(failed, "AfterRender();", "Fail(ex);", "a failure puts it back before it stops");

		string after = FultonWindAndWinchTests.Between(source, "internal void AfterRender()", "private void Fail(Exception ex)");
		AssertEx.Contains("if (!_rendering)", after);
		AssertEx.Contains("_outside.End();", after);
		AssertEx.Contains("_sizedLine?.RestoreWidth();", after);
		FultonWindAndWinchTests.AssertBefore(after, "_outside.End();", "_sizedLine?.RestoreWidth();");
		// Each on its own: a player that cannot be put back does not keep the line sized for the feed.
		Assert.Count(2, "try\n\t\t{", after);

		string stop = FultonWindAndWinchTests.Between(source, "private void Stop(string reason)", "private static string Components(Camera camera)");
		FultonWindAndWinchTests.AssertBefore(stop, "AfterRender();", "Destroy(_root);", "taken down only once it has put everything back");
		AssertEx.Contains("_texture.Release();", stop, "and its texture freed");

		string view = FultonWindAndWinchTests.Between(source, "internal sealed class FultonOutsideView", "private void Draw(Renderer renderer)");
		AssertEx.Contains("if (pair.Key == EBodyModelPart.Hands)", view, "the first-person arms are not drawn for it");
		AssertEx.Contains("Hide(renderer);", view);
		AssertEx.Contains("foreach (PlayerBody.SlotView view in body.SlotViews.GetValuesEnumerator())", view, "what you wear is drawn");
		AssertEx.Contains("watches.GetComponentsInChildren(false, _scratch);", view, "the watch is not");
		AssertEx.Contains("harness?.ForEachRenderer(_drawHarness);", view, "the harness is drawn, parts hidden near the game's lens shown");
		string end = FultonWindAndWinchTests.Between(view, "public void End()", "\n\t}\n");
		AssertEx.Contains("renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;", end, "back to shadows only");
		AssertEx.Contains("renderer.enabled = true;", end, "hidden ones back on");
		AssertEx.Contains("renderer.enabled = false;", end, "shown ones back off");
		string begin = FultonWindAndWinchTests.Between(view, "public void Begin(Player player, FultonHarnessProp harness)", "public void End()");
		FultonWindAndWinchTests.AssertBefore(begin, "End();", "PlayerBody body =", "never two begun");
		AssertEx.Contains("catch (Exception)\n\t\t{\n\t\t\tEnd();\n\t\t\tthrow;", begin, "a failure part way puts back what it had changed");
		string draw = FultonWindAndWinchTests.Between(source, "private void Draw(Renderer renderer)", "private void Hide(Renderer renderer)");
		AssertEx.Contains("renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly", draw, "only what is shadows only is changed: third person is left alone");

		string tether = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonTether.cs");
		string widthFor = FultonWindAndWinchTests.Between(tether, "public void WidthFor(Vector3 eye, float metresPerMetre)", "public void RestoreWidth()");
		FultonWindAndWinchTests.AssertBefore(widthFor, "_savedWidthCurve = _line.widthCurve;", "UpdateWidth(eye, metresPerMetre, thinAtEye: false);", "the game camera's sizes kept first");
		string restore = FultonWindAndWinchTests.Between(tether, "public void RestoreWidth()", "private void UpdateWidth(Vector3 eye, float metresPerMetre, bool thinAtEye)");
		AssertEx.Contains("_line.widthCurve = _savedWidthCurve;", restore);
		AssertEx.Contains("_line.widthMultiplier = _savedWidthMultiplier;", restore);
		AssertEx.Contains("UpdateWidth(camera.transform.position, PixelWidthPerMetre, thinAtEye: true);", tether, "the game camera's own sizes as before");
	}

	[RegressionTest]
	private static void TheFeedFollowsThePickupAndItsSettings()
	{
		string source = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraftCamera.cs");
		string tick = FultonWindAndWinchTests.Between(source, "private void Tick()", "private bool Build()");
		AssertEx.Contains("bool on = FultonSettings.IsInitialized && FultonSettings.AircraftCamera.Value;", tick);
		AssertEx.Contains("!sequence.TryGetAircraftPose(out _, out _)", tick, "only while a pickup's aircraft is in the air");
		AssertEx.Contains("ReferenceEquals(sequence, _failedFor)", tick, "not again for a pickup it failed on");
		AssertEx.Contains("Stop(\"another pickup\");", tick);
		string fail = FultonWindAndWinchTests.Between(source, "private void Fail(Exception ex)", "private void Stop(string reason)");
		FultonWindAndWinchTests.AssertBefore(fail, "_failedFor = _sequence;", "Stop(\"failed\");");
		AssertEx.Contains("if (FultonSettings.IsInitialized && FultonHotkey.Pressed(FultonSettings.AircraftCameraKey))", source, "its key, at any time");

		string settings = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSettings.cs");
		AssertEx.Contains("AircraftCamera = config.Bind(DeveloperSection, \"Aircraft camera\", false,", settings, "off unless turned on");
		AssertEx.Contains("AircraftCameraKey = config.Bind(DeveloperSection, \"Aircraft camera key\",\n\t\t\tnew KeyboardShortcut(KeyCode.F6, KeyCode.LeftControl),", settings);
		AssertEx.Contains("AircraftCameraCorner = config.Bind(DeveloperSection, \"Aircraft camera corner\", FultonInsetCorner.TopLeft,", settings);
		AssertEx.Contains("new AcceptableValueRange<float>(FultonAircraftCameraPolicy.MinSize, FultonAircraftCameraPolicy.MaxSize)", settings);

		string plugin = Read("project/Tylevo.TacticalServicesControl.Fulton/FultonAddonPlugin.cs");
		FultonWindAndWinchTests.AssertBefore(plugin, "gameObject.AddComponent<FultonFollowCamera>();", "gameObject.AddComponent<FultonAircraftCamera>();");
		string service = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonService.cs");
		string reset = FultonWindAndWinchTests.Between(service, "public static void ResetForRaidBoundary(string reason)", "\n\t}\n");
		AssertEx.Contains("TeardownStep(\"the aircraft camera\", () => FultonAircraftCamera.StopForTeardown(reason));", reset, "the feed goes with the raid");
		AssertEx.Contains("List<string> feed = FultonHotkey.AlsoOnTheKey(FultonSettings.AircraftCameraKey);", service, "its key's clashes logged with the raid's");

		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		string pose = FultonWindAndWinchTests.Between(sequence, "internal bool TryGetAircraftPose(out Vector3 lockPoint, out Quaternion rotation)", "internal bool TryGetCameraTarget(out Vector3 target)");
		AssertEx.Contains("if (root == null || !root.gameObject.activeInHierarchy)", pose, "not while the aircraft is not drawn");
		AssertEx.Contains("lockPoint = _aircraft.CatchPointWorld;", pose, "from its yoke lock, as the policy's mounts are");
		string target = FultonWindAndWinchTests.Between(sequence, "internal bool TryGetCameraTarget(out Vector3 target)", "/// <summary>For the aircraft camera: where its lenses");
		AssertEx.Contains("target = _options.Cargo.LineAttach;", target, "cargo where the line holds it");
		AssertEx.Contains("Transform chest = _player.PlayerBones?.Spine3?.Original;", target, "you at your chest, as posed this frame");
		AssertEx.Contains("internal Player CameraPlayer => _options.IsCargo ? null : _player;", sequence);
		// The lenses from the model's own points: the Neptune's wingtip, belly beacon and tail anchors, else the airframe's volumes.
		string aircraft = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonAircraft.cs");
		AssertEx.Contains("aircraft.SetCameraMounts(belly.y, root.InverseTransformPoint(tail.position).z);", aircraft);
		AssertEx.Contains("public FultonAircraftCameraMounts CameraMounts(FultonAirframe airframe) => _cameraMounts ?? FultonAircraftCameraMounts.ForAirframe(airframe);", aircraft);
	}

	[RegressionTest]
	private static void TheBodyAndTheHarnessWaitForTheViewToLeaveTheNeck()
	{
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		AssertEx.Contains("public const float DrawBodyFrom = 0.5f;", rig);
		string donning = FultonWindAndWinchTests.Between(rig, "private void ApplyDonning()", "/// <summary>A point of the suit-up's frame");
		AssertEx.Contains("if (firstPerson && drawn && (!_hasEftCamera || weight >= DrawBodyFrom))", donning, "the suit-up's start and end");
		AssertEx.Contains("_body.Restore(!firstPerson ? \"not first person\" : !drawn ? \"setting off\" : \"the view is still near EFT's camera spot\");", donning);
		string donView = FultonWindAndWinchTests.Between(rig, "private void DonView(Quaternion look, float weight, float lookWeight)", "\n\t}\n");
		AssertEx.Contains("eye = Vector3.Lerp(_eftCameraPosition, eye, weight);", donView, "the view goes from EFT's spot to the eyes by the same weight");
		string ride = FultonWindAndWinchTests.Between(rig, "private void Apply()", "private void MeasureEye(");
		AssertEx.Contains("if (firstPerson && drawn && (_outside || !_hasEftCamera || arms >= DrawBodyFrom))", ride, "the brace");
		string view = FultonWindAndWinchTests.Between(rig, "private void View(Quaternion look, float body, float arms)", "/// <summary>Puts the camera at the view");
		AssertEx.Contains("eye = Vector3.Lerp(_eftCameraPosition, eye, Mathf.Clamp01(arms));", view, "by the arms' weight");

		// The harness with the body: before the brace as before; from it, waiting for the body where the rig is to draw it.
		AssertEx.True(FultonSuitUpPolicy.HarnessShadowOnly(firstPerson: true, inKit: false, bodyDrawn: false, braced: false, bodyComing: true), "waiting at the kit");
		AssertEx.False(FultonSuitUpPolicy.HarnessShadowOnly(true, false, bodyDrawn: true, braced: false, bodyComing: true), "drawn with the body in the suit-up");
		AssertEx.False(FultonSuitUpPolicy.HarnessShadowOnly(true, inKit: true, false, false, true), "in the kit, drawn");
		AssertEx.True(FultonSuitUpPolicy.HarnessShadowOnly(true, false, bodyDrawn: false, braced: true, bodyComing: true), "the brace's first frames: still its shadow");
		AssertEx.False(FultonSuitUpPolicy.HarnessShadowOnly(true, false, bodyDrawn: true, braced: true, bodyComing: true), "drawn once the body is");
		AssertEx.False(FultonSuitUpPolicy.HarnessShadowOnly(true, false, bodyDrawn: false, braced: true, bodyComing: false), "no body coming: drawn in full from the brace, as before");
		AssertEx.False(FultonSuitUpPolicy.HarnessShadowOnly(firstPerson: false, false, false, false, true), "third person: drawn");
		// The same as before round 12 wherever the rig is not to draw the body.
		foreach (bool firstPerson in new[] { false, true })
		{
			foreach (bool inKit in new[] { false, true })
			{
				foreach (bool braced in new[] { false, true })
				{
					bool before = !braced && firstPerson && !inKit;
					AssertEx.Equal(before, FultonSuitUpPolicy.HarnessShadowOnly(firstPerson, inKit, bodyDrawn: false, braced, bodyComing: false), $"{firstPerson}/{inKit}/{braced}");
				}
			}
		}
	}

	[RegressionTest]
	private static void AMarkerFlagNearTheLensIsHidden()
	{
		string props = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonProps.cs");
		AssertEx.Contains("public const float FlagLensClearance = 0.5f;", props);
		AssertEx.Contains("public void PlaceFlags(FultonTether tether, Vector3 wind, float time, Vector3? lens = null)", props);
		string place = FultonWindAndWinchTests.Between(props, "public void PlaceFlags(FultonTether tether, Vector3 wind, float time, Vector3? lens = null)", "private void KeepFlagClear(int i, Vector3? lens)");
		FultonWindAndWinchTests.AssertBefore(place, "flag.SetPositionAndRotation(point,", "KeepFlagClear(i, lens);", "measured where the flag is this frame");
		string keep = FultonWindAndWinchTests.Between(props, "private void KeepFlagClear(int i, Vector3? lens)", "/// <summary>Cut free at the catch");
		AssertEx.Contains("float limit = FlagLensClearance + (_flagNearLens[i] ? FlagLensHysteresis : 0f);", keep, "with hysteresis, no flicker");
		AssertEx.Contains("renderer.bounds.SqrDistance(lens.Value) < limitSquared", keep);
		AssertEx.Contains("renderer.enabled = !near;", keep);
		string release = FultonWindAndWinchTests.Between(props, "public void Release(Vector3 initialVelocity)", "public void Tick(float deltaTime)");
		FultonWindAndWinchTests.AssertBefore(release, "KeepFlagClear(i, null);", "_flags[i].gameObject.SetActive(true);", "a flag hidden at the lens goes up with the balloon all the same");
		string sequence = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonSequence.cs");
		AssertEx.Contains("_balloon.PlaceFlags(_tether, flagWind, _clock, lens != null ? lens.transform.position : (Vector3?)null);", sequence);
	}

	/// <summary>
	/// The suit-up made less mechanical (round 12): every reach pulls back a touch before it goes and slows into its hold
	/// without a bounce; the fingers close after the hand lands; the eyes go to a hold before the hand; the hands land
	/// apart; the body breathes and the stance sways the whole way through.
	/// </summary>
	[RegressionTest]
	private static void TheSuitUpMovesLikeAPerson()
	{
		// The reach: a pull back first, then forward, quicker off the mark than it lands, at the hold at the end, never past it.
		AssertEx.Near(0f, FultonDonning.Reach(0f), 1e-6f);
		AssertEx.Near(1f, FultonDonning.Reach(1f), 1e-5f);
		float lowest = 0f;
		float last = 0f;
		bool turned = false;
		for (float x = 0f; x <= 1f; x += 0.005f)
		{
			float r = FultonDonning.Reach(x);
			AssertEx.True(r <= 1f + 1e-5f, $"never past the hold ({x:0.000}: {r})");
			lowest = MathF.Min(lowest, r);
			if (x > FultonDonning.ReachAnticipationShare)
			{
				AssertEx.True(r >= last - 1e-5f, $"forward all the way after the pull back ({x:0.000})");
				turned = true;
			}

			last = r;
		}

		AssertEx.True(turned && lowest < -0.03f && lowest >= -FultonDonning.ReachAnticipation - 1e-5f, $"a pull back of about {FultonDonning.ReachAnticipation} ({lowest})");
		float early = FultonDonning.Reach(FultonDonning.ReachAnticipationShare + 0.25f * (1f - FultonDonning.ReachAnticipationShare));
		float late = 1f - FultonDonning.Reach(1f - 0.25f * (1f - FultonDonning.ReachAnticipationShare));
		AssertEx.True(early > late * 1.5f, $"quicker off the mark than into the hold ({early:0.00} in the first quarter, {late:0.00} left in the last)");

		var frame = new FultonDonFrame();
		FultonDonContext context = FultonDonContext.Level;
		// The pull back shows in the move (a little below zero) at the start of each reach, and the hands do not land together.
		FultonDonning.Sample(4.9f - 0.55f + 0.05f, context, frame);
		AssertEx.True(frame.MoveLeft < 0f, $"the left hand gathers before it goes for the side ({frame.MoveLeft})");
		FultonDonning.Sample(4.92f, context, frame);
		AssertEx.True(frame.HoldLeft == FultonDonHold.SideEnd && frame.HoldRight != FultonDonHold.SideEnd, "the left hand on its side first, the right still on its way");
		FultonDonning.Sample(5.87f, context, frame);
		AssertEx.True(frame.HoldLeft == FultonDonHold.Grip && frame.HoldRight == FultonDonHold.SideEnd, "and back to the handle first");

		// The fingers close after the hand lands, not as it lands.
		FultonDonning.Sample(4.9f, context, frame);
		AssertEx.True(frame.CurlLeft < 0.7f, $"fingers still open as the left hand lands on the side ({frame.CurlLeft:0.00})");
		FultonDonning.Sample(4.9f + FultonDonning.CurlAfterLanding + 0.02f, context, frame);
		AssertEx.True(frame.CurlLeft > 0.95f, $"and closed {FultonDonning.CurlAfterLanding} s later ({frame.CurlLeft:0.00})");
		FultonDonning.Sample(FultonDonning.GrabAt, context, frame);
		AssertEx.True(frame.CurlLeft < 0.7f, "the same at the grab in the bag");

		// The eyes go to the ring before the right hand does, and to the buckles before the clicks.
		FultonDonning.Sample(6.52f - FultonDonning.LookLead + 0.01f, context, frame);
		AssertEx.Equal(FultonDonLook.Ring, frame.Look, "looking at the ring before the hand is on it");
		AssertEx.NotEqual(FultonDonHold.Ring, frame.HoldRight);
		FultonDonning.Sample(FultonDonning.ClickLeftAt - 0.25f, context, frame);
		AssertEx.Equal(FultonDonLook.Buckles, frame.Look, "looking at the buckles before the clicks");

		// Breathing and sway: the chest and the stance never hold still, by small amounts, and the feet do.
		float flexLow = float.MaxValue, flexHigh = float.MinValue;
		Vector3 pelvisLow = new(float.MaxValue), pelvisHigh = new(float.MinValue);
		for (float t = 4.2f; t <= 4.5f; t += 0.01f)
		{
			FultonDonning.Sample(t, context, frame);
			flexLow = MathF.Min(flexLow, frame.Key.SpineFlex);
			flexHigh = MathF.Max(flexHigh, frame.Key.SpineFlex);
			pelvisLow = Vector3.Min(pelvisLow, frame.Pelvis);
			pelvisHigh = Vector3.Max(pelvisHigh, frame.Pelvis);
			AssertEx.Near(0f, frame.FootLeft.X + 0.14f, 1e-6f, "the feet planted");
		}

		AssertEx.True(flexHigh - flexLow > 0.05f && flexHigh - flexLow < 2f, $"the chest breathes a little ({flexHigh - flexLow:0.00} degrees over 0.3 s)");
		AssertEx.True(pelvisHigh.X - pelvisLow.X > 0.0005f && pelvisHigh.X - pelvisLow.X < 2f * FultonDonning.SwayX + 1e-4f, $"the stance sways a few millimetres ({(pelvisHigh.X - pelvisLow.X) * 1000f:0.0} mm)");

		// Where the solver takes the hands, the pull back and the slow landing are what it sees: the same frames as the game (source pins).
		string donning = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDonning.cs");
		AssertEx.Contains("move = holds[i - 1].What == FultonDonHold.StrapTop ? Smooth(x) : Reach(x);", donning, "every reach but the hand-over from the straps' tops");
		AssertEx.Contains("float k = Math.Clamp(move, -ReachAnticipation, 1f);", donning, "the blend lets the hand pull back");
		AssertEx.Contains("move = Math.Max(0f, move);", donning, "the arcs on the way over the forward part only");
	}

	/// <summary>
	/// The ride made less mechanical: the jolt knocks the body slack for a beat before it clenches, the clench overshoots
	/// and settles, a shiver dies away as the body settles into the tow, the breathing is hard after the snatch and calms,
	/// the grip eases and re-tightens, and the brace's arms take the handles as a reach. The lab's frozen poses and the
	/// brace itself are untouched.
	/// </summary>
	[RegressionTest]
	private static void TheRideIsAlive()
	{
		const float taut = 0.62f;
		const float liftOff = 1.1f;
		const float tow = 5f;
		FultonBodyKey brace = FultonBodyKeys.At(0.3f, taut, liftOff, tow, out FultonBodyPhase phase);
		AssertEx.Equal(FultonBodyPhase.Brace, phase);
		AssertEx.Near(FultonBodyKeys.Brace.SpineFlex, brace.SpineFlex, 1e-6f, "the brace is the brace: nothing breathes before the taut");
		AssertEx.Near(FultonBodyKeys.Brace.FingerCurl, brace.FingerCurl, 1e-6f);

		// The shock: slack for a beat right after the taut, below the brace's flex and grip.
		FultonBodyKey shock = FultonBodyKeys.At(taut + FultonBodyKeys.ShockSeconds * 0.9f, taut, liftOff, tow, out phase);
		AssertEx.Equal(FultonBodyPhase.Snatch, phase);
		AssertEx.True(shock.SpineFlex < FultonBodyKeys.Brace.SpineFlex - 2f, $"knocked slack: flex {shock.SpineFlex:0.0} under the brace's {FultonBodyKeys.Brace.SpineFlex}");
		AssertEx.True(shock.FingerCurl < 0.95f, $"the grip loosens for the beat ({shock.FingerCurl:0.00})");

		// The clench: past the snatch pose, then back onto it.
		float peak = float.MinValue;
		float peakAt = 0f;
		for (float t = taut; t < taut + 1f; t += 0.005f)
		{
			FultonBodyKey k = FultonBodyKeys.Staged(t, taut, liftOff, tow, out _);
			if (k.SpineFlex > peak)
			{
				peak = k.SpineFlex;
				peakAt = t;
			}
		}

		AssertEx.True(peak > FultonBodyKeys.Snatch.SpineFlex + 1.5f && peak < FultonBodyKeys.Snatch.SpineFlex + 4f, $"the clench overshoots the snatch pose ({peak:0.0} over {FultonBodyKeys.Snatch.SpineFlex})");
		AssertEx.True(peakAt > taut + FultonBodyKeys.ShockSeconds && peakAt < taut + FultonBodyKeys.ShockSeconds + FultonBodyKeys.SnatchInSeconds + 0.05f, $"at the end of the snatch-in ({peakAt - taut:0.00} s after the taut)");
		FultonBodyKey settled = FultonBodyKeys.Staged(taut + FultonBodyKeys.ShockSeconds + FultonBodyKeys.SnatchInSeconds + FultonBodyKeys.ClenchSettleSeconds + 0.05f, taut, liftOff, tow, out _);
		AssertEx.Near(FultonBodyKeys.Snatch.SpineFlex, settled.SpineFlex, 0.05f, "and settles onto it");
		AssertEx.True(FultonBodyKeys.Snatch.SpineFlex + 4f < 25f, "never past what the solver poses as a crouch");

		// Settling into the tow: a shiver that dies away, and hard breathing that calms; the grip eases and re-tightens, never opening far.
		float early = Swing(liftOff + FultonBodyKeys.SnatchHoldAfterLiftOff, 0.6f, taut, liftOff, tow);
		float late = Swing(liftOff + FultonBodyKeys.SnatchHoldAfterLiftOff + 3f, 0.6f, taut, liftOff, tow);
		AssertEx.True(early > late * 1.5f && early > 1.5f, $"the shiver as it settles into the tow dies away ({early:0.00} then {late:0.00} degrees over 0.6 s)");
		float breathingHard = Swing(taut + 2f, 2f, taut, liftOff, tow);
		float breathingCalm = Swing(taut + 30f, 4f, taut, liftOff, tow);
		AssertEx.True(breathingHard > breathingCalm * 1.3f && breathingCalm > 0.8f && breathingCalm < 1.6f, $"breathing hard after the snatch ({breathingHard:0.00}), calmer later ({breathingCalm:0.00})");
		float lowestGrip = 1f;
		float highestGrip = 0f;
		for (float t = taut + 2f; t < taut + 40f; t += 0.02f)
		{
			FultonBodyKey k = FultonBodyKeys.At(t, taut, liftOff, tow, out _);
			lowestGrip = MathF.Min(lowestGrip, k.FingerCurl);
			highestGrip = MathF.Max(highestGrip, k.FingerCurl);
			AssertEx.True(k.FingerCurl >= 0f && k.FingerCurl <= 1f && k.ThumbWrap >= 0f && k.ThumbWrap <= 1f, "the grip stays a grip");
		}

		AssertEx.True(lowestGrip < 0.95f && lowestGrip > 1f - FultonBodyKeys.RegripDepth - 1e-4f && highestGrip > 0.999f, $"the grip eases and re-tightens ({lowestGrip:0.00} to {highestGrip:0.00})");

		// The lab's frozen poses are the authored keys, untouched.
		AssertEx.Near(FultonBodyKeys.Tow.SpineFlex, FultonBodyKeys.Of(FultonBodyPhase.Tow).SpineFlex, 1e-6f);
		AssertEx.Near(FultonBodyKeys.Tow.SpineFlex, FultonBodyKeys.Alive(FultonBodyKeys.Tow, float.NaN, taut, FultonBodyPhase.Tow).SpineFlex, 1e-6f, "a broken time changes nothing");

		// The brace's arms take the handles as a reach.
		string rig = Read("project/Tylevo.TacticalServicesControl.Fulton/Fulton/FultonDangleRig.cs");
		AssertEx.Contains("float arms = _armsRunning ? Mathf.Max(0f, FultonDonning.Reach((Time.time - _armsStart) / ArmsInSeconds)) * fade : 0f;", rig);

		// The eyes wander a little on what they look at in the suit-up, and not on the way between things.
		var parts = new FultonDonHarness();
		var frame = new FultonDonFrame();
		FultonDonning.Sample(5.2f, FultonDonContext.Level, frame);
		AssertEx.True(frame.LookMove <= 0f || frame.LookMove >= 1f, "looking at one thing at 5.2 s");
		Vector3 eye = new(0f, 1.6f, 0f);
		Vector3 steady = FultonDonning.LookDirectionSteady(frame, parts, new Vector3(0f, 1.3f, 0.1f), Quaternion.Identity, eye, Vector3.UnitZ, new Vector3(0f, 0.26f, 0.52f));
		Vector3 wandered = FultonDonning.LookDirection(frame, parts, new Vector3(0f, 1.3f, 0.1f), Quaternion.Identity, eye, Vector3.UnitZ, new Vector3(0f, 0.26f, 0.52f));
		float off = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(steady), wandered), -1f, 1f)) * (180f / MathF.PI);
		AssertEx.True(off > 0.05f && off <= FultonDonning.LookWanderDegrees * 1.3f, $"the eyes wander a degree or so ({off:0.00})");
		AssertEx.Near(1f, wandered.Length(), 1e-4f);
	}

	/// <summary>The spine flex's swing (highest minus lowest) over <paramref name="seconds"/> from <paramref name="from"/>, the living layer alone.</summary>
	private static float Swing(float from, float seconds, float taut, float liftOff, float tow)
	{
		float low = float.MaxValue;
		float high = float.MinValue;
		for (float t = from; t <= from + seconds; t += 0.01f)
		{
			FultonBodyKey staged = FultonBodyKeys.Staged(t, taut, liftOff, tow, out FultonBodyPhase phase);
			float alive = FultonBodyKeys.Alive(staged, t, taut, phase).SpineFlex - staged.SpineFlex;
			low = MathF.Min(low, alive);
			high = MathF.Max(high, alive);
		}

		return high - low;
	}

	private static string Read(string relative) => FultonWindAndWinchTests.Read(relative);

	private static class Assert
	{
		public static void Count(int expected, string needle, string haystack)
		{
			int count = 0;
			for (int at = haystack.IndexOf(needle, System.StringComparison.Ordinal); at >= 0; at = haystack.IndexOf(needle, at + 1, System.StringComparison.Ordinal))
			{
				count++;
			}

			AssertEx.Equal(expected, count, $"'{needle}' {expected} times");
		}
	}
}
