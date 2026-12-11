using SamSWAT.FireSupport.ArysReloaded.Unity;
using V3 = SamSWAT.FireSupport.ArysReloaded.Unity.UplinkWristMath.V3;
using Q = SamSWAT.FireSupport.ArysReloaded.Unity.UplinkWristMath.Q;

/// <summary>
/// The wrist raise of the Uplink model "Wrist" (EXO-7 tablet step 2c): the turn of the tablet in front of the eyes,
/// the arm solve that keeps the glass in place, the forearm roll and the TSC screen moved onto the arm tablet.
/// </summary>
internal static class UplinkWristMathTests
{
	private const string AssetRoot = "project/SamSWAT.FireSupport/EmbeddedAssets/UplinkTablet/";

	// A left shoulder, arm lengths and a glass place as on the first-person arms (metres).
	private static readonly V3 Shoulder = new(-0.17f, -0.20f, -0.03f);
	private const float UpperArm = 0.30f;
	private const float Forearm = 0.27f;
	private static readonly V3 GlassInForearm = new(-0.157f, 0.062f, 0f);
	private static readonly Q BaseTurn = new(
		UplinkArmFit.BaseTurnX, UplinkArmFit.BaseTurnY, UplinkArmFit.BaseTurnZ, UplinkArmFit.BaseTurnW);

	[RegressionTest]
	private static void RotationsMultiplyAndTurnPointsAsUnityDoes()
	{
		Q a = Q.AxisAngle(new V3(0.3f, 1f, -0.2f), 37f);
		Q b = Q.AxisAngle(new V3(-1f, 0.4f, 0.5f), -71f);
		var v = new V3(0.2f, -0.5f, 0.9f);
		Near(a.Rotate(b.Rotate(v)), (a * b).Rotate(v), 1e-5f, "a * b turns by b first, then by a");
		Near(new V3(0f, 1f, 0f), Q.AxisAngle(new V3(0f, 0f, 1f), 90f).Rotate(new V3(1f, 0f, 0f)), 1e-5f,
			"90 degrees about z turns x onto y, as Unity's Quaternion.AngleAxis does");
		Near(v, a.Inverse().Rotate(a.Rotate(v)), 1e-5f, "the inverse turns back");

		var x = new V3(0.36f, 0.48f, -0.8f);
		var y = new V3(-0.8f, 0.6f, 0f);
		V3 z = V3.Cross(x, y);
		Q f = Q.FromAxes(x, y, z);
		Near(x, f.Rotate(new V3(1f, 0f, 0f)), 1e-5f, "FromAxes sends x onto the first axis");
		Near(y, f.Rotate(new V3(0f, 1f, 0f)), 1e-5f, "FromAxes sends y onto the second axis");
		Near(z, f.Rotate(new V3(0f, 0f, 1f)), 1e-5f, "FromAxes sends z onto the third axis");

		var from = new V3(0.2f, 0.9f, -0.1f);
		var to = new V3(-0.7f, 0.1f, 0.4f);
		Near(to.Normalized(to), Q.FromTo(from, to).Rotate(from.Normalized(from)), 1e-5f, "FromTo turns one direction onto the other");
		Near(new V3(0f, 0f, -1f), Q.FromTo(new V3(0f, 0f, 1f), new V3(0f, 0f, -1f)).Rotate(new V3(0f, 0f, 1f)), 1e-5f,
			"FromTo also turns a direction onto its opposite");
	}

	[RegressionTest]
	private static void TabletInViewFacesTheEyeWithTheScreenUpright()
	{
		V3 glass = UplinkWristMath.GlassInView;
		Q turn = UplinkWristMath.TabletInView(glass);
		V3 towardGlass = glass.Normalized(glass);
		Near(towardGlass, turn.Rotate(new V3(0f, 0f, 1f)), 1e-5f, "the tablet's +Z (into the device) points away from the eye");
		V3 right = turn.Rotate(new V3(1f, 0f, 0f));
		V3 up = turn.Rotate(new V3(0f, 1f, 0f));
		AssertEx.True(right.X > 0.95f, $"the tablet's +X (the keypad end) goes to the right (across the eye ray), not ({right.X:F3}, {right.Y:F3}, {right.Z:F3})");
		AssertEx.True(up.Y > 0.95f, $"the tablet's +Y goes up, not ({up.X:F3}, {up.Y:F3}, {up.Z:F3})");
		AssertEx.Near(0f, V3.Dot(right, towardGlass), 1e-5f, "the tablet's +X lies across the eye ray");

		Q forearm = UplinkWristMath.ForearmInView(glass, BaseTurn);
		Q tablet = forearm * BaseTurn;
		foreach (V3 axis in new[] { new V3(1f, 0f, 0f), new V3(0f, 1f, 0f), new V3(0f, 0f, 1f) })
		{
			Near(turn.Rotate(axis), tablet.Rotate(axis), 1e-5f, "the forearm's turn times the tablet's turn on the arm gives the tablet's turn in view");
		}

		V3 handward = forearm.Rotate(new V3(-1f, 0f, 0f));
		AssertEx.True(handward.X > 0.95f, $"the forearm points to the right, toward the hand (left arm across the body), not x {handward.X:F3}");
	}

	[RegressionTest]
	private static void SolveKeepsTheGlassInPlaceAndTheElbowOnTheShoulderSphere()
	{
		V3 glass = UplinkWristMath.GlassInView;
		Q forearm = UplinkWristMath.ForearmInView(glass, BaseTurn);
		UplinkWristMath.Hold hold = UplinkWristMath.Solve(Shoulder, UpperArm, Forearm, GlassInForearm, forearm, glass);
		AssertEx.True(hold.Reached, "the arm reaches a glass 20 cm in front of the eyes");
		AssertEx.Near(UpperArm, (hold.Elbow - Shoulder).Length, 1e-4f, "the elbow is one upper-arm length from the shoulder");
		Near(glass, hold.Elbow + hold.Forearm.Rotate(GlassInForearm), 1e-4f, "the glass stays where it is wanted");
		AssertEx.Near(Forearm, (hold.Hand - hold.Elbow).Length, 1e-4f, "the hand is one forearm length from the elbow");
		AssertEx.True(hold.SwingDegrees < 60f, $"the forearm swings only a little to reach ({hold.SwingDegrees:F1} degrees)");

		V3 normal = (hold.Forearm * BaseTurn).Rotate(new V3(0f, 0f, -1f));
		float facing = V3.Dot(normal, (-glass).Normalized(glass));
		AssertEx.True(facing > 0.5f, $"after the swing the glass still faces the eye (cosine {facing:F2})");
	}

	[RegressionTest]
	private static void BestShareStaysInItsRangeAndCostsNoMoreThanNoSlide()
	{
		V3 glass = UplinkWristMath.GlassInView;
		float share = UplinkWristMath.BestShare(Shoulder, UpperArm, Forearm, GlassInForearm, BaseTurn, glass);
		AssertEx.True(share >= UplinkWristMath.NearShare - 1e-4f && share <= UplinkWristMath.FarShare + 1e-4f,
			$"the share {share:F3} is in its range");
		Q forearm = UplinkWristMath.ForearmInView(glass, BaseTurn);
		float Cost(float s)
		{
			UplinkWristMath.Hold h = UplinkWristMath.Solve(Shoulder, UpperArm, Forearm, GlassInForearm, forearm, glass * s);
			return (h.Reached ? 0f : 1000f) + h.SwingDegrees + UplinkWristMath.SlideCost * System.Math.Abs(s - 1f);
		}

		AssertEx.True(Cost(share) <= Cost(1f) + 0.05f, $"the best share ({share:F3}, cost {Cost(share):F2}) is no worse than no slide (cost {Cost(1f):F2})");
		float nearby = UplinkWristMath.BestShare(Shoulder + new V3(0.002f, -0.001f, 0.001f), UpperArm, Forearm, GlassInForearm, BaseTurn, glass);
		AssertEx.True(System.Math.Abs(nearby - share) < 0.05f, $"a small shoulder move gives a near share ({share:F3} and {nearby:F3})");
	}

	[RegressionTest]
	private static void GlassOutOfReachMovesTowardTheShoulder()
	{
		var glass = new V3(0f, 0f, 1.5f);
		Q forearm = UplinkWristMath.ForearmInView(glass, BaseTurn);
		UplinkWristMath.Hold hold = UplinkWristMath.Solve(Shoulder, UpperArm, Forearm, GlassInForearm, forearm, glass);
		AssertEx.False(hold.Reached, "a glass 1.5 m ahead is out of reach");
		AssertEx.Near(UpperArm, (hold.Elbow - Shoulder).Length, 1e-3f, "the elbow is still one upper-arm length from the shoulder");
		Near(hold.Glass, hold.Elbow + hold.Forearm.Rotate(GlassInForearm), 1e-3f, "the glass is where the arm puts it");
		AssertEx.True((hold.Glass - Shoulder).Length <= UpperArm + GlassInForearm.Length + 1e-3f, "the moved glass is in reach");
	}

	[RegressionTest]
	private static void RollMeasuresTheTurnAboutTheForearm()
	{
		Q have = Q.AxisAngle(new V3(0.4f, -0.3f, 0.8f), 63f);
		V3 axis = have.Rotate(new V3(-1f, 0f, 0f));
		Q want = Q.AxisAngle(axis, 25f) * have;
		float roll = UplinkWristMath.RollDegrees(have, want);
		AssertEx.Near(25f, roll, 0.01f, "the roll is the turn about the forearm");
		Q rolled = Q.AxisAngle(axis, roll) * have;
		Near(want.Rotate(new V3(0f, 1f, 0f)), rolled.Rotate(new V3(0f, 1f, 0f)), 1e-4f, "the roll puts +y where it is wanted");
		AssertEx.Near(-40f, UplinkWristMath.RollDegrees(have, Q.AxisAngle(axis, -40f) * have), 0.01f, "a roll the other way is negative");
		AssertEx.Near(UplinkWristMath.MaxRollDegrees, UplinkWristMath.RollDegrees(have, Q.AxisAngle(axis, 150f) * have), 0.01f, "a large roll stops at the limit");
	}

	[RegressionTest]
	private static void ScreenOnTheArmTabletLiesOnTheGlassWithItsTopUpAndItsRightAtTheKeypad()
	{
		UplinkTabletData tablet = UplinkTabletData.ReadPacked(File.ReadAllBytes(
			Path.Combine(FindRepositoryRoot(), (AssetRoot + "uplink_tablet.bin").Replace('/', Path.DirectorySeparatorChar))));
		// The old phone body and screen of uav_uplink_container.bundle.
		AssertEx.True(UplinkTabletFit.TryFit(
			new[] { -0.0452f, -0.1639f, -0.0038f },
			new[] { 0.044f, -0.0075f, 0.0054f },
			0.004607765f,
			tablet,
			out UplinkTabletPlacement placement,
			out string? problem), problem ?? string.Empty);
		var corners = new float[12];
		var uvs = new float[8];
		UplinkTabletFit.PictureCorners(placement, corners, uvs);

		V3 position = UplinkWristMath.ScreenPosition(placement.X, placement.Y, placement.Z, placement.Scale);
		float scale = UplinkWristMath.ScreenScale(placement.Scale);
		float hw = tablet.PictureHalfWidth;
		float hh = tablet.PictureHalfHeight;
		for (int i = 0; i < 4; i++)
		{
			var corner = new V3(corners[i * 3], corners[i * 3 + 1], corners[i * 3 + 2]);
			V3 onArm = position + UplinkWristMath.ScreenTurn.Rotate(corner * scale);
			float u = uvs[i * 2];
			float v = uvs[i * 2 + 1];
			// The screen's top is u = 0 and its right side is v = 1 (TSC's canvas turn of 90 degrees).
			var expected = new V3(v > 0.5f ? hw : -hw, u < 0.5f ? hh : -hh, -tablet.PictureLift);
			Near(expected, onArm, 2e-5f, $"picture corner {i} (uv {u}, {v}) lies on the arm tablet's glass, upright");
		}
	}

	[RegressionTest]
	private static void RaiseWeightIsSmoothFromZeroToOne()
	{
		AssertEx.Near(0f, UplinkWristMath.Weight(-1f), 1e-6f);
		AssertEx.Near(0f, UplinkWristMath.Weight(0f), 1e-6f);
		AssertEx.Near(0.5f, UplinkWristMath.Weight(0.5f), 1e-6f);
		AssertEx.Near(1f, UplinkWristMath.Weight(1f), 1e-6f);
		AssertEx.Near(1f, UplinkWristMath.Weight(2f), 1e-6f);
		float last = 0f;
		for (int i = 1; i <= 20; i++)
		{
			float w = UplinkWristMath.Weight(i / 20f);
			AssertEx.True(w >= last, "the weight only grows");
			last = w;
		}
	}

	[RegressionTest]
	private static void WristRaiseScreenMoveAndInspectTabletAreWiredUp()
	{
		string root = Path.Combine(FindRepositoryRoot(), "project", "SamSWAT.FireSupport");
		string patch = File.ReadAllText(Path.Combine(root, "Patches", "UplinkWristIkPatch.cs"));
		string raise = File.ReadAllText(Path.Combine(root, "Unity", "UplinkWristRaise.cs"));
		string arm = File.ReadAllText(Path.Combine(root, "Unity", "UplinkArmTabletController.cs"));
		string inspectPatch = File.ReadAllText(Path.Combine(root, "Patches", "UplinkInspectPreviewPatch.cs"));
		string inspect = File.ReadAllText(Path.Combine(root, "Unity", "UplinkInspectTablet.cs"));

		// The raise runs around the game's arm solve, and only in wrist mode for a normal Uplink session.
		AssertEx.Contains("typeof(Player).GetMethod(nameof(Player.IkApply)", patch);
		AssertEx.Contains("UplinkWristRaise.BeforeSolve(__instance, ____limbs, ref __state);", patch);
		AssertEx.Contains("UplinkWristRaise.AfterSolve(__instance, ____limbs, __state);", patch);
		AssertEx.Contains("UavDeviceConstants.IsWristUplink(controller.Item)", raise);
		AssertEx.False(raise.Contains("UplinkModelStyle.Wrist"), "the raise follows the wrist item, not a setting");
		AssertEx.Contains("controller.LaunchMode == UavPhoneLaunchMode.ManualAuthorization", raise);
		AssertEx.Contains("PutBack(limbs, state);", raise);
		AssertEx.Contains("bool sprinting = player.MovementContext != null && player.IsSprintEnabled;", raise);
		AssertEx.Contains("hand = Vector3.Lerp(hand, eye + look * ToU(UplinkWristMath.LeftHandAway), down);", raise);
		AssertEx.Contains("s_turnWeight = weight * (1f - down);", raise);
		AssertEx.Contains("left.bendModifier = state.LeftModifier;", raise);

		// The screen goes onto the arm tablet's glass with the tested turn and size, and back when the wrist goes down.
		AssertEx.Contains("UplinkWristMath.ScreenPosition(placement.X, placement.Y, placement.Z, placement.Scale)", arm);
		AssertEx.Contains("screen.localRotation = UplinkWristRaise.ToU(UplinkWristMath.ScreenTurn);", arm);
		AssertEx.Contains("screen.localScale = Vector3.one * UplinkWristMath.ScreenScale(placement.Scale);", arm);
		AssertEx.Contains("(!UplinkInHands() || UplinkWristRaise.Up)", arm);
		int detach = arm.IndexOf("private void Detach()", StringComparison.Ordinal);
		AssertEx.True(detach >= 0 && arm.IndexOf("ReturnScreen();", detach, StringComparison.Ordinal) > detach,
			"the screen goes back to the phone before the arm tablet is removed");

		// The inspect window shows the tablet and puts the old phone back when its model goes back to the pool.
		AssertEx.Contains("typeof(WeaponPreview).GetMethod(nameof(WeaponPreview.PositionGameObject)", inspectPatch);
		AssertEx.Contains("if (____currentItem is UavDeviceItem)", inspectPatch);
		AssertEx.Contains("bodyRenderer.enabled = false;", inspect);
		AssertEx.Contains("Body.enabled = true;", inspect);
		AssertEx.Contains("UplinkTabletModel.Style == UplinkModelStyle.Phone", inspect);
		AssertEx.Contains("UplinkInspectTablet.Apply(itemGameObject, UavDeviceConstants.IsWristUplink(____currentItem));", inspectPatch);
		AssertEx.Contains("UplinkArmTabletController.OriginalStraps()", inspect);
	}

	[RegressionTest]
	private static void WristUplinkIsAnItemInASpecialSlot()
	{
		string root = Path.Combine(FindRepositoryRoot(), "project", "SamSWAT.FireSupport");
		string constants = File.ReadAllText(Path.Combine(root, "Unity", "UavDeviceConstants.cs"));
		string inventory = File.ReadAllText(Path.Combine(root, "Unity", "UavDeviceInventory.cs"));
		string model = File.ReadAllText(Path.Combine(root, "Unity", "UplinkTabletModel.cs"));
		string controller = File.ReadAllText(Path.Combine(root, "Unity", "UavDeviceController.cs"));

		AssertEx.Contains("return IsTemplate(item, UavDeviceTpl) || IsTemplate(item, UavWristDeviceTpl);", constants);
		int worn = inventory.IndexOf("public static UavDeviceItem FindWornWristUplink", StringComparison.Ordinal);
		int wornEnd = inventory.IndexOf("public static string DescribeLocation", StringComparison.Ordinal);
		AssertEx.True(worn >= 0 && wornEnd > worn, "FindWornWristUplink is there");
		string wornBody = inventory.Substring(worn, wornEnd - worn);
		AssertEx.Contains("GetSlot(EquipmentSlot.Pockets)?.ContainedItem as CompoundItem", wornBody);
		AssertEx.Contains("slot.IsSpecial && slot.ContainedItem is UavDeviceItem device", wornBody);
		AssertEx.False(wornBody.Contains("AllRealPlayerItems", StringComparison.Ordinal),
			"it runs every frame, so it reads only the pockets' slots");
		int carried = inventory.IndexOf("public static UavDeviceItem FindCarriedUplink", StringComparison.Ordinal);
		AssertEx.True(carried >= 0 && inventory.IndexOf("FindUplinkInSpecialSlot(player)", carried, StringComparison.Ordinal) > carried,
			"the TSC device in a special slot is the first choice");
		AssertEx.Contains("item is UavDeviceItem device && UavDeviceConstants.IsUavDeviceTemplate(item) &&", inventory);
		AssertEx.Contains("!UavDeviceConstants.IsWristUplink(item)", inventory);
		AssertEx.False(model.Contains("Wrist\r\n}") || model.Contains("\tWrist\n"), "the setting has no Wrist value");
		AssertEx.Contains("UplinkTabletModel.WantTabletFor(Item)", controller);

		AssertEx.False(File.Exists(Path.Combine(root, "Patches", "UplinkWristSlotModelPatch.cs")), "the armband model patch is retired");
		AssertEx.False(File.Exists(Path.Combine(root, "Unity", "UplinkSlotModelHider.cs")), "the armband model hider is retired");
		foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
		{
			if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
			    file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
			{
				continue;
			}

			string text = File.ReadAllText(file);
			if (Path.GetFileName(file) == "FultonFirstPersonBody.cs")
			{
				// The ride's first-person body draws whatever is worn on the torso and arm with the body (an armband
				// included): rendering only, never the Uplink. Exactly that one use, in its list of drawn slots.
				string slots = text[text.IndexOf("BodySlots =", StringComparison.Ordinal)..text.IndexOf("};", text.IndexOf("BodySlots =", StringComparison.Ordinal), StringComparison.Ordinal)];
				AssertEx.Equal(1, System.Text.RegularExpressions.Regex.Matches(text, @"EquipmentSlot\.ArmBand").Count, "the first-person body names the armband slot once");
				AssertEx.Contains("EquipmentSlot.ArmBand", slots, "only in the slots it draws");
				continue;
			}

			AssertEx.False(text.Contains("EquipmentSlot.ArmBand", StringComparison.Ordinal),
				$"{Path.GetFileName(file)} must not use the armband slot");
		}
	}

	[RegressionTest]
	private static void OnlyOneTscDeviceCanBeInTheSpecialSlots()
	{
		string root = Path.Combine(FindRepositoryRoot(), "project", "SamSWAT.FireSupport");
		string rule = File.ReadAllText(Path.Combine(root, "Unity", "UavSpecialSlotRule.cs"));
		string patch = File.ReadAllText(Path.Combine(root, "Patches", "UavSpecialSlotRulePatch.cs"));

		AssertEx.Contains("AccessTools.Method(typeof(Slot), nameof(Slot.CheckConditions), new[] { typeof(Item), typeof(bool), typeof(bool) })", patch);
		AssertEx.Contains("if (ignoreRestrictions || s_failed || __result.Failed)", patch);
		AssertEx.Contains("__result = new OneTscDeviceInSpecialSlotsError();", patch);
		AssertEx.Contains("s_failed = true;", patch);
		AssertEx.Contains("!slot.IsSpecial || !UavDeviceConstants.IsUavDeviceTemplate(item)", rule);
		AssertEx.Contains("slot.ParentItem is not CompoundItem parent", rule);
		AssertEx.Contains("ReferenceEquals(other, slot) || !other.IsSpecial", rule);
		AssertEx.Contains("!ReferenceEquals(contained, item) && UavDeviceConstants.IsUavDeviceTemplate(contained)", rule);
		AssertEx.Contains("internal sealed class OneTscDeviceInSpecialSlotsError : InventoryError", rule);
		AssertEx.Contains("\"Only one TSC device can be in your special slots.\"", rule);
	}

	private static void Near(V3 expected, V3 actual, float tolerance, string message)
	{
		float distance = (expected - actual).Length;
		AssertEx.True(distance <= tolerance,
			$"{message}: expected ({expected.X:F5}, {expected.Y:F5}, {expected.Z:F5}), got ({actual.X:F5}, {actual.Y:F5}, {actual.Z:F5})");
	}

	private static string FindRepositoryRoot()
	{
		foreach (string seed in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
		{
			DirectoryInfo? directory = new(seed);
			while (directory != null)
			{
				if (File.Exists(Path.Combine(directory.FullName, "SamSWAT.FireSupport.ArysReloaded.sln")))
				{
					return directory.FullName;
				}

				directory = directory.Parent;
			}
		}

		throw new InvalidOperationException("The repository root was not found.");
	}
}
