# Changelog

## 2.0.0 - Public Beta (unreleased)

- Updated the build references and install guidance to WTT CommonLib 3.0.8. Install CommonLib separately.

- Added UH-60 hoist pickup. Clip onto the hook, ride in the v2 harness, and keep the equipped weapon in hand during the lift.
- Added rotor wash that strengthens as the helicopter descends. Adjust its strength in F12.
- Added the wrist-mounted TerraGroup Uplink and a separate wrist zoom setting.
- Added mortar support through Harmony's Bring Back Artillery Strikes. Co-op mortar also requires Harmony's separate Fika Sync add-on on each client and the headless host.
- Added covered extraction through the optional HH-60 add-on.
- Included item delivery in the UH-60 Cargo Transfer price. Added per-service currencies and five dashboard presets, with custom presets and import and export.
- Removed unused F12 settings. The five hoist clip-on timings and the two deploy animation settings are still available in the configuration file.
- Kept Fulton Skyhook as a separate development add-on. Base TSC hides its controls and leaves Fulton settings out of presets when the add-on is absent. Existing preset files keep their saved values.

### Development notes leading to 1.4.0

### Source integration - October 7, 2026 (no new release)

- Preserve the original optional HH-60 companion and its contributor history,
  then add the separately reviewed appearance selector and experimental solo
  escort, targeting, door-gun, and inbound/pickup cover-fire work (0.10.1).
- Fix UH-60 muzzle flashes binding to a cached HH-60 visual. Cover fire still
  stops on departure; multiplayer firing remains disabled.
- Keep refunded cash requests tied to their original per-raid budget and allow
  cancelling deployment after payment has committed without cancelling settlement.
- Use explicit ignored local reference configuration; ordinary builds do not deploy.
  Add synthetic helicopter checks to CI and audit the exact Core binary before
  building its hash-pinned companion.
- Keep later A-10 audio/round-planner work on a separate development branch.
  Private rope integration and extracted assets remain outside Git.

See [validation and required in-raid checks](docs/validation/consolidation-20261007.md).

### Source cleanup - December 3, 2026 (no new release)

- Remove about 1,900 lines of code that never ran: the old picture-based phone
  screens, the old swipe animation, unused payment and tracer helpers, and the
  old SPT 4.0 build configurations. Retire four unused source files.
- Remove the old YY radial menu, its rangefinder deploy flow, and the
  `DirectRadial` and `Hybrid` payment modes. The radial bundle stays because the
  spotter notices and the cooldown timer still use it. Old configs, presets and
  Fika packets that hold a retired mode are read as `PhoneAuthorizations`.

### Uplink tablet - December 6, 2026 (no new release)

- New setting **Uplink model** (TerraGroup Phone). **Tablet** (the default) shows
  the EXO-7 wrist tablet, without its straps, in place of the old phone body
  when the TSC Uplink is in your hands. The TSC screen is on its glass.
  **Phone** shows the original phone. The change shows the next time you take
  out the Uplink.
- The tablet is as wide as the old phone (1.46 times its real size), so the left
  hand holds it as before. Its glass is where the old screen was, so the tap
  and the thumb stay on the glass. The TSC screens keep their layout; the
  glass is less long for its width, so the screens get dark bands at two edges.
- If the Uplink model is not as the code expects, the original phone stays and
  the log says why. The tablet files are built into the plugin
  (`tools/uplink-tablet`). Tested in the game: the tablet shows in the hands
  and the TSC screen works on its glass.
- **Uplink model** has a third value, **Wrist** (test build). While you carry
  the TSC Uplink, the EXO-7 tablet with its straps stays on your left forearm,
  at 1.4 times its real size, next to the watch. The straps are shaped to the
  arm of your outfit: the plugin measures the arm mesh one time, on a worker
  thread, and keeps the result for the session. The tablet on the arm looks as
  the tablet in the hands does, and it shows only when the arm shows. To use
  the Uplink, it still goes into your hands as the tablet, and the tablet on
  the arm hides while it is there. Tested in the game: the plugin fits the
  tablet to the arm and puts it on (log), but the back of the forearm faces
  away from you while you hold a rifle, so you do not see it.
- **Wrist** (test build, step 2c): when you use the Uplink, your left wrist comes
  up in front of your eyes with the arm tablet's glass toward you, and the TSC
  screen moves onto that glass, upright. The hand-held tablet hides and your
  right hand goes down out of view. The game's left arm solver gets the new
  target; after the solve, the forearm turns until the glass faces you, and
  the wrist bones go back to the arm's own rest turn. The radar, deploy and
  incoming-call screens still use the tablet in your hands. If the raise fails,
  it stops for the session and the Uplink stays in your hands (log).
- The item's inspect window shows the EXO-7 tablet in place of the old phone
  (Uplink model Tablet or Wrist). The loot on the ground and the item icon
  still show the old phone.
- The log has a check line for the arm tablet (3 s after it goes on, and when
  the wrist is up): is it drawn, where is it, and does its glass face you.
  Not yet tested in the game.
- New item **TerraGroup TSC Wrist Uplink** (`66f51f3a0000000000000a06`, short
  name "TSC Wrist"), in place of the setting value Wrist. Put it in a special
  slot: the strapped tablet stays on your left forearm, and when you use it,
  your wrist comes up with the TSC screen on the arm tablet. A wrist Uplink
  that is not in a special slot is not used. The Uplink key takes the TSC
  device in a special slot first (hand-held or wrist), then a hand-held TSC
  Uplink that you carry. The incoming-call screen also takes the TSC device in
  a special slot (it still shows the tablet in your hands).
- Only one TSC device (the hand-held Uplink or the wrist Uplink) can be in the
  special slots at a time. The game's own slot check gets this rule, so drag
  and drop, quick moves and the drop highlights all follow it; the message is
  "Only one TSC device can be in your special slots." Items that are already
  in place when a profile loads stay there. If the rule fails, it stops for
  the session and the game's own checks stay on (log).
- The wrist Uplink was first an armband-slot item (Ty's test: it had problems).
  It is now a special-slot item: TSC's special-slot service adds both devices
  to every special slot (also TSC's fourth slot) and adds each one only once.
  The armband model patch and its hider are retired. Take a wrist Uplink out
  of the armband slot after you install this build.
- The Pilot trades the wrist Uplink for one TSC Uplink and 25,000 roubles
  (offer `66f51f3a0000000000000a07`, loyalty level 1, its own file
  `db/CustomAssortSchemes/pilot_wrist_uplink.json`). So the Uplink's quest
  gate also gates the wrist Uplink. The item is in
  `db/CustomItems/TscWristUplink.json`.
- The setting **Uplink model** is now for the hand-held Uplink only (Tablet or
  Phone). A saved value of Wrist goes back to Tablet.
- While you sprint, the raised wrist goes down by your side (0.25 s), and it
  comes back up when you stop. The TSC screen stays on the arm tablet. (Ty's
  game test of the raise: it works; it looked wonky while running.)
- The inspect window shows the wrist Uplink as the tablet with its straps.
- The tablet on the forearm shows only in first person for now.

### Mortar strike - December 6, 2026 (no new release)

- New service **Mortar Strike** in the FIRE SUPPORT category (card 3, key 3).
  It uses the mod Mortar Strikes 1.1.0 by harmonyzt (`com.harmonyzt.mortar`).
  Mortar is optional: TSC has no build reference to it, finds its public
  strike API at run time, and loads after it when it is installed. Without
  Mortar, the Mortar card is locked and says why; all other services work.
- When Fika is installed, the service also needs the Mortar Fika addon
  (`com.harmonyzt.Mortar.Fika`) on every PC and on the headless. Fika raids do
  not run the solo map setup of the base Mortar mod, and the addon also syncs
  the map setup, warnings and shell settings to the clients.
- You mark one point like the A-10 target (no direction step), then pay like
  the A-10. Default price 200,000 RUB (Casual 100,000, Hardcore 600,000,
  Barter 2 GP, Classic 200,000). The Pilot quest gate is the same as for the
  other services. The server dashboard has Mortar price, currency and switch.
- The raid authority starts the strike: in a solo raid this PC, in a Fika raid
  the host. A Fika client sends the request to the host through TSC (Mortar's
  own Fika forwarding accepts only hotkey and flare strikes). The host checks
  Mortar first (installed, cooldown, active strikes, map artillery). A strike
  that does not start returns the authorization and tells the player why.
- Mortar's own limits stay: its strike cooldown (30 s default) and its limit
  of active strikes (3 default). After a strike, the TSC station cooldown
  starts, as after an A-10 pass. Factory and Labs need Mortar's setting
  **Enable On Unsupported Maps**.
- Fika: the service wire version is now 4. The host sends the Mortar price,
  currency and switch to the clients. All PCs and the headless must run this
  TSC version; with different versions, the services stay locked (as before).
- Server configs from before this change get the Mortar defaults when they
  load; their other values do not change. A TSC server from before this change
  does not break the Pilot store: the Mortar row shows as unavailable.
- New icon `mortar_strike` (neutral, amber and mask). The Pilot store fits
  seven service rows in the same space. Not yet tested in the game.

### Helicopter escort - December 7, 2026 (no new release)

- New service **Helicopter Escort** in the EXTRACTION category (card 3,
  key 3). It uses the optional TSC HH-60 add-on (`local.tsc.hh60visual`,
  0.11.0 or newer). TSC has no build reference to the add-on and no BepInEx
  dependency on it (the add-on depends on TSC); TSC finds the add-on's public
  escort API (`TscHh60Visual.TscEscortApi`) at run time. Without the add-on,
  the card is locked and says why; all other services work.
- You mark a point like the A-10 target, then pay like the A-10. The HH-60
  comes in from far away over the mark, then patrols near you, and its door
  gunners engage hostile AI. Default price 300,000 RUB (Casual 150,000,
  Hardcore 900,000, Barter 3 GP, Classic 300,000). The server dashboard has
  the escort price, currency and switch. The Pilot quest gate is the same.
- TSC keeps the payment only when the add-on reports the helicopter in the
  air (90 s limit). An escort that does not take off returns the
  authorization and tells the player why. A raid that ends during the
  take-off check gets no escort and no charge.
- Solo raids that this PC hosts only. With Fika, this PC must be the raid
  host; a Fika client sees the card locked ("RAID HOST ONLY"). The escort is
  never sent over the Fika network: no new wire version, and the settings
  packet does not change. The escort price and switch come from the server
  URL config, not from a Fika host.
- New phone and store icon `helicopter_escort` (neutral, amber, mask).
- Tests: 9 new escort tests and 3 updated tests (435 pass).

### Covered extraction - December 7, 2026 (no new release)

- The **Helicopter Escort** card is now **Covered Extraction** (same card 3,
  key 3, same `Escort` service key, prices, switch and held authorizations).
  In the game the patrol was too strong: the helicopter circled the player
  and the door gunners hit bots in the head with every burst.
- A covered extraction is the normal UH-60 extraction: you mark the
  landing zone, pay, and the helicopter comes in, waits and extracts like the
  plain extraction, with the extraction timing. It does not patrol or circle.
  The request type on the helicopter stays `Escort`; the TSC HH-60 add-on
  (0.12.0 or newer, API version 2) reads that type and its door gunners give
  suppressive fire from the approach until the departure. The plain
  extraction card does not change.
- The shared UH-60 dispatch gets service hooks: a check before the mark and
  again before payment, a local-only switch, and accept and fail notices.
  The covered extraction uses the host rule and the add-on check
  (`TscEscortApi.CanCoverExtraction`). It stays on this PC: it is never sent
  over the Fika network. Payment and refunds follow the normal extraction.
- TSC no longer calls the add-on's patrol escort (`TryStart`, `State`,
  `Recall`). The add-on 0.11.x is too old for the card; the card says so.
- Texts: phone title **COVERED EXTRACTION**, store name **COVERED
  EXTRACTION**, server dashboard **Covered Extraction**. The service is in the
  extraction preset scope now. Not yet tested in the game.

### Hoist pickup - December 7, 2026 (no new release)

- New setting **Hoist pickup** (Main Settings, on by default). When the
  extraction helicopter reaches its hover, the crew lowers a steel cable from a
  hoist over the right cabin door. The hook stops at waist height over the
  ground below the door (about 2.5 m/s, so about 6 s for 15 m).
- Go to the hook. Use your interact key for **CLIP ON TO HOIST** (within 1.6 m
  of the hook). You hear a click, the hook goes to your chest and the crew
  winches you up. You cannot move, lean, crouch or use items or weapons on the
  cable (your hands are empty); mouse look stays. EFT's "Extraction in" timer
  shows the time to the door. The lift takes the extraction time (default
  10 s), but the winch speed stays between 0.8 and 3 m/s. The extraction
  completes at the door, through the same endpoint as the ground zone (Fika's
  extract in a Fika raid, otherwise the session stop).
- While the hoist works, the ground zone under the helicopter is off. The
  helicopter does not leave while the cable goes down or carries you (at most
  100 s more than its window). After a pickup it leaves with the
  "leaving after pickup" call.
- If the cable cannot reach the ground at the landing point (no ground, a
  roof edge more than 3 m above or below the landing point, or a cable under
  3 m or over 45 m), the ground zone works as before and a notice says so.
  The same happens with the setting off, and on a PC with no living local
  player (a dedicated host).
- If you die on the cable, the hook reels in. If the pickup stops for another
  reason, you are set down on the ground below you.
- Both looks (UH-60 and the HH-60 add-on) and the covered extraction use the
  hoist. It is made from code (boom, pulley, cable, hook; sounds made at run
  time): no asset and no outside rope code. The player carrier, the input
  lock, the countdown and the click come from the Fulton work; the hoist
  position comes from the earlier local rope add-on's helicopter bridge.
- Local player only: in Fika each player has their own hook, and the other
  players see you go up without the cable. The clip-on was tested in the game
  (December 7). The harness pose below replaces the standing pose on the
  cable.

### Hoist harness pose - December 7, 2026 (no new release)

- New settings **Hoist harness pose** (on by default) and **Hoist lean back
  (degrees)** (20 by default, 0 to 30), in Main Settings. They apply from the
  next clip-on.
- On the hoist you now hang in a harness. Two straps go from your chest to a
  ring in front of it, and the hook clips into the ring. Your body lies back a
  little, your legs hang forward with the knees bent, and both hands hold the
  cable above the hook, to the right of your face. At the clip-on the hands go
  to the cable first; then, as the cable takes up the slack, the body goes
  into the harness pose and your feet come just off the ground.
- In first person you see your own body, legs, hands and the straps. The view
  is at the eyes of the posed head. When you look further than the head and
  chest can turn, your body turns on the cable after the look.
- The pose is made with the body parts of the Fulton work: the pose solver,
  the skeleton table, the first-person body and the ride camera (copied
  without change), plus two small helper files. No Fulton service code and no
  Fulton asset came over.
- With the setting off, or if the body's skeleton is not EFT's player
  skeleton, you hang standing up as before. Every way the ride ends (the
  extraction, set down, death, the end of the raid) gives the body, the
  rendering and the camera back to EFT.
- Local player only: other Fika players still see the standing pose. Not yet
  tested in the game.

### Hoist models and screen dust - December 7, 2026 (no new release)

- New hoist models, made in Blender for TSC (extras/hoist-assets), in place of
  the simple shapes: a rescue hoist unit over the right cabin door (an olive
  drum with its motor, gearbox and boom, and "RESCUE HOIST" and "KEEP CLEAR OF
  HOOK" stencils), and a hook block (a rubber bumper, a yellow weight rated
  600 lb / 272 kg, a swivel and a hook with a spring latch). The cable has a
  wire-rope look. Without the model files the simple shapes stay.
- In the harness pose you now wear a full rescue harness: a sit harness (a
  padded waist belt and a padded loop round each leg) and a chest harness.
  Three lifting straps (from the left and right chest D-rings and from the
  front of the waist belt) meet in a steel link, and the hook holds the link.
  The leg loops move with the legs. The two line straps stay only for when the
  model files are missing.
- The harness is fitted to what you wear, one time at the clip-on: the chest
  harness gets wider over a plate carrier and smaller over a shirt, the waist
  belt goes round your pants, and each leg loop gets bigger or smaller for
  your pants. The chest harness is the Fulton chest harness and uses its fit
  rules (FultonHarnessFit, copied for this).
- The right hand holds the hook under its top, and the left hand holds the
  left chest strap.
- The hoist models are decoded while the raid loads, so the hover does not
  stop for them.
- The TSC Uplink screen (the phone and the wrist tablet) now has light dust,
  finger smudges and fine scratches on its glass (harmony's idea). New
  setting **Screen dust and smudges** (TerraGroup Phone, 0 to 1, 0.75 by
  default; 0 is a clean screen). Changes show at once.
- Not yet tested in the game.

### Fulton Skyhook on the phone, as an add-on - December 7, 2026 (no new release)

- The Fulton Skyhook (the Fulton work, round 23) is now the TSC Fulton add-on:
  its own plugin, `Tylevo.TacticalServicesControl.Fulton`, in its own folder
  next to TSC (`BepInEx/plugins/Tylevo.TacticalServicesControl.Fulton`). Its
  source is `project/Tylevo.TacticalServicesControl.Fulton`, built with the TSC
  solution. Its settings are in F12 under the add-on.
- TSC has the Fulton Skyhook card: the fourth card of the phone's Extraction
  tab (key 4; the four cards there are smaller), and a row in the Pilot's
  store. TSC also has its price (175,000 roubles by default, "Fulton" in the
  server settings and presets), its payment, and the Pilot's Fulton kit offer
  and kit item on the server.
- Without the add-on, TSC runs and the card stays locked ("NEEDS FULTON
  ADD-ON"). TSC accepts only an add-on from the same TSC build; another build
  is refused, and the card stays locked ("WRONG FULTON ADD-ON").
- The Fulton service number is 18 (14 and 16 are the mortar strike and the
  covered extraction). No other service number or payment key changed.
- The body parts that the hoist shares with the Fulton stay in TSC. Two small
  helper files have their own names in TSC (FultonBodyMath, FultonRideSettings),
  because two plugins cannot both have a FultonDangle or a FultonSettings.
- Not yet tested in the game.

### Candidate features

- **Choose how you pay.** Each service can use RUB, USD, EUR, GP coins or Bitcoin. GP and Bitcoin come from your stash, including containers. Changing currency doesn't convert the price.
- **Pay once for cargo pickup.** Buying UH-60 Cargo Transfer now covers sending your items home. There's no second charge when you load the helicopter.
- **Five gameplay presets.** Pick Balanced, Casual, Hardcore, Barter or Classic 1.3.12. Preview the changes and apply everything or just one category.
- **Save and share your setup.** Save custom presets and share them as JSON files or codes that work offline. **Save Config** activates the settings; saving a preset just keeps a copy.
- **Stash-only payments.** Every service uses stash funds, including Classic and imported presets. Older carried-money settings migrate automatically; prices and purchased credits are preserved.
- **Use any special slot.** The Uplink fits existing special slots, including modded pocket layouts, without moving saved items or replacing other mods' slot filters.
- **Phone-only deployment.** The old YY radial menu and its DirectRadial and Hybrid payment modes are gone. Every deployment uses a phone authorization. Older configs and presets that use those modes switch automatically.
- **Optional deployment after purchase.** Enable **Deploy after phone purchase** in F12 to finish the purchase animation and continue into designation or UAV activation using the purchased authorization.
- **Readable deployment phone.** Separate deployment zoom controls default to a 45-degree FOV, ease out during sprint, and restore the raid view when the phone closes.
- **A cleaner dashboard.** Darker Tarkov-style colors, green switches, wider dropdowns and a dedicated presets page with the sharing controls always visible.
- **Smoother phone payments.** Removed the pause after the confirmation swipe and added a larger arrow that slides up with your hand.
- **Keep your questline add-on.** The existing **1.3.12 add-on for SPT 4.1.5** still works. The quests haven't changed, so only the main ZIP needs updating.

**Lower Balanced prices (RUB):** Focused Sweep 25,000; UAV 50,000; A-10 150,000; Double Pass 250,000; Extraction 125,000; Cargo Transfer 75,000.

Your saved prices stay unchanged until you edit them or apply a preset.

## 1.3.12 - Public Beta

September 8, 2026, for SPT 4.1.5.

- Keep the first-person upright deployment, radar, and Danger Close phone
  attached to the animated left hand during sprint.
- Reduce walking bob and turning sway while holding an upright phone.
- Ease the horizontal purchase phone out of zoom during sprint and back in
  after stopping, using the same curve and duration in both directions.
- Add UH-60 Cargo Grid Columns and Rows to the dashboard and SIC config
  editor. Zero keeps the native size for that dimension; custom grids support
  up to 10 columns and 30 rows and apply when the next cargo screen opens.
- Supply the matching 1.3.12 optional Pilot Questline add-on. Quest behavior
  is unchanged from 1.3.11; update an installed add-on alongside the main mod.

The maintainer accepted the phone changes in-game on September 8. The tested
candidate passed 305 C# regression tests and 10 dashboard tests; cargo settings
also passed 27 native SIC checks. Cargo grid gameplay and current Fika
multiplayer remain unverified. See the [1.3.12 release notes](docs/release-notes-v1.3.12.md).

## 1.3.11 - Public Beta

Published September 7, 2026, for SPT 4.1.5.

- Move pre-raid purchases into Pilot's Services tab, with refreshed artwork,
  purchase history, and native trader balance synchronization.
- Offer the separate optional Pilot Questline add-on. The main mod retains
  immediate Pilot access; the add-on introduces three quests to earn the Uplink.
- Require UnityToolkit 2.0.2 and WTT CommonLib 3.0.6 as separate dependencies.
  Remove Toolkit binaries and companion libraries from the TSC package.
- Correct the earlier claim of permission to bundle Toolkit and retain
  v1.3.9 and v1.3.10 as archived drafts; see the [permission record](PERMISSIONS.md).
- Carry forward the phone, Cargo Transfer, Pilot, radar, payment, A-10, and
  SIC improvements since the SPT 4.0.13 Forge release.

See the [historical cumulative 1.3.11 release notes](docs/release-notes-v1.3.11.md).

## 1.3.10 - Public Beta

> Historical release, now held as a draft. The bundling-permission claim below
> was incorrect; see the [corrected permission record](PERMISSIONS.md).

Published September 5, 2026 for SPT 4.1.5.

**Forge upgrade summary:** this is the package prepared to follow TSC v1.0.8
for SPT 4.0.13. The intervening GitHub test builds were not published on Forge,
so the player-facing release notes cover their cumulative changes:

- UH-60 Cargo Transfer replaces Priority Exfil, with Pilot mail delivery and
  a separate item-handling fee paid from carried roubles or the stash.
- Add the pre-raid support store, redesigned phone UI and service artwork,
  Alt-and-mouse selection, and eased phone zoom.
- Move the Uplink shop to the unlocked UH-60 Pilot and add its dedicated
  fourth special slot.
- Add physical-phone and corner-HUD radar display options, multi-currency
  support pricing, and stronger authorization/payment recovery.
- Correct A-10 shot origins and trajectory compensation to address impacts
  landing short of the designated target.
- Integrate the themed dashboard and native config editor with SIC, including
  validation and protection against conflicting or failed saves.
- Bundle the compatible UnityToolkit 2.0.1 rebuild, companion libraries, and
  license notices with Arys's permission. WTT CommonLib 3.0.6 is still required
  separately; no Toolkit or compatibility-overlay download is needed.

This build targets SPT 4.1.5 with a matched v1.3.10 identity for all four TSC
DLLs. The version-by-version development entries below record when the
individual changes landed.

The maintainer reports successful local use on SPT 4.1.5. Current SPT/Fika
multiplayer remains untested; Fika 2.4.2 is an optional build reference, not a
compatibility claim.

See the [cumulative v1.3.10 release notes](docs/release-notes-v1.3.10.md).

## 1.3.9 - Public Beta

> Historical release, now held as a draft. The bundling-permission claim below
> was incorrect; see the [corrected permission record](PERMISSIONS.md).

Published September 5, 2026 for SPT 4.1.4.

- Bundle UnityToolkit 2.0.1 with its plugin and prepatcher rebuilt against
  SPT 4.1, companion libraries, and license notices. No separate Toolkit or
  compatibility-overlay download is needed for this release. The maintainer
  confirmed Arys's explicit bundling permission on 2026-09-05.
- Keep WTT CommonLib separately required and Fika optional. SPT 4.1.5 and
  multiplayer on the current SPT/Fika versions remain untested.
- Add a Tactical Services Control mod-page link in SPT's SIC that opens the
  existing themed dashboard. Add links back to SIC and its config editor.
- Keep the dashboard's colors, typography, service cards, and controls.
- Separate SIC's runtime Apply and disk Save actions. Load Disk now reads
  the saved file, and each editor receives its own configuration snapshot.
- Reject stale dashboard and SIC edits, preserving unsaved dashboard values
  when another editor has changed the settings.
- Write config files atomically before publishing changes to runtime.
  Failed writes and invalid disk reloads leave the active settings intact.
- Protect unsaved dashboard edits when navigating or reloading and prevent
  simultaneous dashboard operations. Mark Fika as untested in the page.

See [SIC and dashboard setup](docs/dashboard.md) and the
[v1.3.9 notes](docs/release-notes-v1.3.9.md).

## 1.3.8 - Public Beta

Published September 5, 2026 for SPT 4.1.4. This release includes the preceding
1.3.0â€“1.3.7 development updates listed below; see the cumulative
[release notes](docs/release-notes-v1.3.8.md) for the full upgrade overview.

- Move the physical TSC Uplink offer from Jaeger to UH-60 Pilot, preserving
  its â‚½50,000 price, loyalty level 1 requirement, and five-per-restock limit.
- Make Pilot available by default and unlock existing locked Pilot profile
  entries without resetting standing, sales, loyalty, or other traders.
- Use the supplied Pilot portrait for both Trading and cargo mail, with a
  new avatar URL to avoid the cached temporary icon.
- Register Pilot before importing the offer and preserve his existing shop
  on repeat identity initialization. Keep native BTR delivery separate.

See `docs/release-notes-v1.3.8.md`; validation is recorded externally.

## 1.3.7 - Public Beta (unreleased)

- Move the pre-raid TSC Uplink entry to the bottom bar immediately left of
  Character. Use EFT's native tab wrapper and horizontal layout.
- Remove center-menu insertion and position rewrites, preserving EFT's
  normal main-menu spacing.
- Give the cloned shortcut its own toggle group and action so opening TSC
  cannot select Character or modify the native navigation registrations.
- Hide the shortcut outside the active main menu and reject disabled, stale,
  and in-raid callbacks. Preserve Seasonal client suppression and purchase
  authentication, confirmation, and recovery behavior.

See `docs/release-notes-v1.3.7.md`; verification results are recorded in the
candidate's external evidence sidecars.

## 1.3.6 - Public Beta (unreleased)

- Remove the pale rounded perimeter frames baked into the six service icons.
- Keep the aircraft, pickup, cargo, and recon symbols and their tactical palette.
  Update both icon variants and the cargo asset alias used by the package.
- Preserve the store card outlines and all runtime code and layouts.

The edited PNGs retain the image tool's native resolution and may differ in
fine shading and antialiasing. See `docs/release-notes-v1.3.6.md`; verification
results are recorded in the candidate's external evidence sidecars.

## 1.3.5 - Public Beta (unreleased)

Tactical icon pack refresh for SPT 4.1.4.

- Replace the store and native phone icon assets with the supplied 512-pixel
  artwork, preserving its ivory, amber, and olive colors and dark rounded tiles.
- Use the pickup helicopter for extraction and the helicopter carrying a crate
  for Cargo Transfer, including the UH-60 Pilot mail avatar.
- Keep the same artwork in normal and selected icon slots; selection remains
  visible through the existing UI borders, text, and controls.
- Refresh the matching status and supporting icons. Runtime code, phone
  animations, controls, payment behavior, and A-10 targeting are unchanged.

Build, asset, package, and installation results are recorded in the candidate's
external evidence sidecars. See `docs/release-notes-v1.3.5.md`.

## 1.3.4 - Public Beta (unreleased)

Pre-raid TSC Uplink storefront redesign for SPT 4.1.4.

- Replace the six plain purchase rows with selectable service cards, existing
  aircraft artwork, and a selected-service detail panel in the phone's palette.
- Show price, owned authorizations, storage limit, availability, and purchase
  status together. Keep the separate confirmation step before spending.
- Fit the store and confirmation dialog to the available menu canvas when
  the resolution changes.
- Preserve authenticated stash purchases, original-term payment recovery,
  service restrictions, and the UH-60 cargo handling-fee disclosure.
- Retain the in-raid phone UI, Alt selection, eased zoom, and A-10 corrections.

Build, layout, regression, package, and installation results are recorded in
the candidate's external evidence sidecars. See `docs/release-notes-v1.3.4.md`.

## 1.3.3 - Public Beta (unreleased)

Native phone purchase screens and optional mouse selection for SPT 4.1.4.

- Draw the purchase interface with native panels, text, and existing service
  artwork in the deploy menu's dark, ivory, amber, and green palette.
- Keep purchase browsing and review in landscape, with the existing portrait
  hand swipe and payment commit sequence at final confirmation.
- Add hold-Alt mouse selection through a cursor drawn on the phone. Selection
  and explicit review/confirmation controls share the existing authorization
  and deployment validation paths. Keyboard shortcuts remain available.
- Scope mouse input to the active phone; cancel pending clicks when releasing
  the modifier, changing screens, closing the phone, or losing input ownership.
- Retain the v1.3.2 eased zoom and v1.3.1 A-10 targeting corrections.

Build, package, and regression results are recorded in the candidate's
external evidence sidecars. In-game phone and Fika acceptance remain separate
checks. See `docs/release-notes-v1.3.3.md`.

## 1.3.2 - Public Beta (unreleased)

Authorization-phone zoom polish for SPT 4.1.4 / EFT 0.16.9.5.40743.

- Add a 0.08-second lead-in before the incoming authorization phone begins its
  zoom, followed by eased camera FOV and hand framing over 0.75 seconds by
  default.
- Add F12 **Phone zoom in seconds** (0.25-1.5, default 0.75) and
  **Phone zoom out seconds** (0.15-0.8, default 0.35). Zoom-out uses the native
  FOV transition.
- Preserve the original raid FOV when restoring the view or reopening the
  phone quickly. Deploy and radar phone presentation retain their existing
  behavior.
- Retain the v1.3.1 A-10 ballistic targeting corrections. The proposed native
  purchase interface remains a concept preview and is not included in v1.3.2.

The regression suite passes 198/198 tests. Build and package results are
recorded in the candidate's external evidence sidecars; in-game phone
acceptance remains pending. See `docs/release-notes-v1.3.2.md`.

## 1.3.1 - Public Beta (unreleased)

A-10 targeting correction for SPT 4.1.4 / EFT 0.16.9.5.40743.

- Solve each GAU-8 launch direction using EFT's native gravity and drag
  calculation, the loaded ammunition, and the actual weapon speed factor.
- Preserve the moving muzzle and seeded strike footprint. Unreachable rounds
  are skipped instead of reverting to uncompensated straight-line aim.
- Trace curved trajectories against EFT's ballistic collision layers and time
  terminal tracer/impact replay for arrival. Keep the existing packet layout.
- Carry the confirmed laser position directly into the strike. Use nearby
  terrain/low-poly surfaces closest to its elevation instead of overhead roofs.
- Align headless visual/damage arrival times; wait for projectile arrival before
  the existing fallback health check and suppress synthetic fallback when paths
  are invalid, obstructed, or native firing fails.
- Add bounded, sampled actual-collision diagnostics with explicit unavailable
  results when EFT's shot pooling prevents observation.

Live solo and multiplayer acceptance remain required; see
`docs/a10-ballistics-v1.3.1.md` for validation and limitations.

## 1.3.0 - Public Beta (unreleased)

SPT 4.1.4 warning-and-Uplink integration release for Tylevo Seasonal
Modifiers. The candidate filename is
`Tylevo.TacticalServicesControl-v1.3.0-SPT4.1.4-TESTER.zip`.

### Added

- Raised the optional Danger Close client bridge and server marker to API v3.
  Host-authored advance, cancellation, and accepted inbound alerts use one
  replay-protected opportunity identity.
- Added reliable ordered Fika warning delivery. Each peer independently checks
  its own Uplink equipment for the advance notice; the accepted inbound alert
  remains universal.
- Added a bounded incoming Danger Close call for eligible peers. The configured
  UAV-radar key answers it, the existing upright phone pose shows A-10 ETA and
  cover guidance, and subsequent presses stow or reopen the countdown through
  its original ETA. The local ringtone stops on answer, timeout, stand-down,
  accepted inbound, or raid/network reset without changing strike timing.
- Added a data-driven, Uplink-only `SpecialSlot4` to the standard and Unheard
  pockets templates. The device is never granted, forced, or locked in place.
- Added an idempotent profile migration that moves one directly equipped legacy
  Uplink from slots 1-3 into slot 4, while leaving stash/backpack devices and
  ambiguous or occupied destinations untouched.

### Changed

- Retargeted the v1.3.0 tester to SPT 4.1.4 / EFT 0.16.9.5.40743, with WTT
  CommonLib 3.0.6 and optional Fika client 2.4.2. UnityToolkit remains the
  existing SPT 4.1 rebuild of 2.0.1. The published 4.1.4 serialized-field
  renames have no matching TSC source references.
- Manual TSC services still recognize a carried Uplink outside slot 4. Only the
  90-second Danger Close advance notice requires the dedicated slot.
- Ambient A-10 shots use a validated real EFT player bridge so impact handling
  remains functional; the request retains its separate Seasonal origin and
  bypasses payment, authorizations, and manual service controls.

### Fixed

- Re-decode the local Danger Close ringtone for every incoming call and release
  its runtime clip when ringing stops. This prevents a disposed, process-cached
  Unity audio clip from making later raids silently ring without sound.
- Restored the soft main-menu handoff to Seasonal Modifiers. When its client
  plugin is loaded, TSC removes its redundant **TSC UPLINK** row, restores the
  native menu stack, and stops its layout scanner; standalone and in-raid TSC
  behavior is unchanged.
- Corrected A-10 GAU-8 shot origins in solo and human-host raids. The first
  round now starts at the visible muzzle instead of a point 515 metres ahead,
  and every later origin advances with the aircraft at the same strafe speed.
- Fika headless visual replay and authoritative damage now derive from one
  deterministic intended-impact plan. The gated headless executor retains its
  shorter experimental damage origin, so this aligns impact intent rather than
  claiming exact ballistic-path or replay-arrival parity.

### Validation Status

- Historical SPT 4.1.2 local verification passed 160 regression tests. The
  user-supplied ringtone remains excluded from public release archives pending
  redistribution rights.
- All four runtime projects compiled against the historical SPT 4.1.2, Fika
  2.4.1, and WTT pins with deployment disabled.
- The combined SPT 4.1.4 candidate passes 168/168 regression tests and its
  exact-version five-project build with 0 errors and four existing warnings.
  Final package, server bootstrap, solo and Fika warning, migration UI, and
  in-raid ballistic acceptance are pending in
  `docs/port/SPT-4.1.4-PORT-LOG.md`.

## 1.2.0 - Public Beta (unreleased)

SPT 4.1.2 integration release for Tylevo Seasonal Modifiers. The candidate
filename is `Tylevo.TacticalServicesControl-v1.2.0-SPT4.1.2-TESTER.zip`.

### Added

- Added a versioned, optional Seasonal Modifiers bridge and matching server
  capability marker. TSC remains fully usable when Seasonal Modifiers is not
  installed.
- Added host-authoritative ambient A-10 dispatch with explicit packet origin,
  replay fingerprints, peer-spoof rejection, and one-pass-at-a-time lifecycle
  tracking. Ambient passes retain their distinct Seasonal origin while using a
  validated real-player ballistic owner required by EFT 4.1 impact processing.
- Added source-leased Danger Close state so independent integrations cannot
  release each other's A-10 tasking lock.
- Raised the Danger Close bridge and server marker to API v2 and added an
  optional ambient-dispatch acknowledgement callback so integration
  callers commit strike caps and success feedback only after the authority or
  local executor accepts the pass, not merely when the async request is queued.

### Changed

- While Danger Close is active, manual A-10 Strafe and Double Pass entries are
  visibly locked. UAV Recon, Focused Sweep, UH-60 Extraction, and UH-60 Cargo
  Transfer remain available.
- Hardened A-10 teardown so temporary flares, audio, particles, reservations,
  and pooled aircraft state are cleaned up across cancellation and raid exit.

### Validation Status

- Proprietary-free verification passes 111 regression tests.
- All four runtime projects compile against the pinned SPT 4.1.2, Fika 2.4.1,
  and WTT references with deployment disabled. Solo/listen-host and Fika
  behavior still require live raid acceptance before a stable release.

## 1.1.0 - Public Beta

Beta 1 tester prerelease: `v1.1.0-beta.1`, published 2026-07-31.

SPT 4.1.2 port tester: in progress. The candidate filename is
`Tylevo.TacticalServicesControl-v1.1.0-SPT4.1.2-TESTER.zip`; this does not
declare build, server-boot, client, raid, or Fika acceptance.

### Added

- Added a curated native SPT config-editor provider using TSC's canonical
  validation, revision-conflict checks, normalization, and atomic save path.
- Added one-time targeting guidance for middle-mouse/Enter confirmation and
  made the F12 dashboard address follow the active SPT host and port.
- Added an authenticated pre-raid authorization store to the main menu. **TSC UPLINK** is placed below **Records**, with a fallback below **Character**, and shows the active PMC stash balance, server prices, service availability, and persistent authorization counts.
- Added an explicit pre-raid purchase confirmation showing the selected service, authoritative price, and projected balance. Cancelling creates no request, while duplicate delivery of a confirmed request cannot charge or grant twice.
- Added a dashboard shortcut derived from the active SPT backend connection instead of a hard-coded host.
- Added configurable UAV presentation in F12. `Phone` raises the physical Uplink while the radar key is held; `HUD` renders only the live scanner square in any selected corner.
- Added server-authoritative RUB, USD, and EUR purchasing across carried cash, stash debit, the pre-raid store, persistent journal replay, and Fika settings sync.
- Added requester-local loading to **UH-60 Cargo Transfer** for solo players and human Fika hosts using EFT's canonical Transit/BTR transfer controller. Accepted cargo uses the native RUB fee and post-raid mail delivery; loading spends no additional TSC authorization and does not use configured TSC currencies or immediate stash insertion. Valid TSC-marked cargo is isolated under a **UH-60 Pilot** messenger, while unmarked native cargo remains under **BTR Driver** and marker/routing failure safely falls back to that stock delivery path. Non-host Fika clients fail closed until native item-dependent pricing has an authoritative host synchronization contract.
- Added focused proprietary-free regression coverage and CI verification for authorization hydration, ledger lifecycle, Fika request state, extraction timing, package layout, source wiring, and tracked-file hygiene.

### Fixed

- Repaired the Uplink container's serialized default-state list and `OutUse`
  event hash. Packaging overlays only the reviewed, hash-pinned repair while
  retaining the immutable v1.0.8 asset archive as provenance.
- Missing UH-60 Pilot artwork preserves the cloned native BTR Driver avatar
  instead of requesting a guessed 4.1 file route.
- Targeting resolves the exact four-parameter `InputManager.Create` overload
  and fails readiness after five seconds if no manager is captured.
- Main-menu placement prefers measured adjacent rows over the potentially
  multi-row Play-to-Character gap, with bounded spacing fallbacks.
- Persistent authorization hydration now distinguishes omitted state from an authoritative empty ledger, updates an already-open deploy menu, and does not depend on the retired server-URL toggle.
- Persistent use now follows one server-backed begin, accept, commit, or refund lifecycle instead of decrementing only the client mirror.
- Networked support requests now wait for raid-authority acceptance. Rejections, timeouts, cancellation, and executor-start failures converge on one idempotent refund/settlement result.
- Duplicate Fika request, acceptance, commit, refund, tracer, and replay packets are keyed by `SupportRequestId` and cannot execute or settle the same request twice.
- Dedicated-headless A-10 fallback damage now resolves the target through Fika's authoritative player registry. Headless-owned bots enter `FikaBot.ApplyDamageInfo`, while remote humans enter `ObservedPlayer.HandleExplosive`; the raw health-controller call that could leave a bot upright in a half-dead state has been removed. A short sync-settle and current-health comparison suppress the fallback when the ballistic volley already damaged or killed that target.
- UAV contracts now carry authoritative requester identity, duration, range, and scan cadence. Requester phone/HUD state and the visible loiter aircraft share one lifetime, while headless hosts create no presentation objects.
- Hardened physical-phone equip, release-during-equip, death, raid teardown, render-texture, input, and previous-weapon restoration paths.
- Restored the direct upright presentation for the `K` deployment phone and held `J` radar phone without exposing a ghost landscape phone first.
- Standard Extraction and Cargo Transfer retain distinct dispatch, wait, and speed settings through server config, Fika sync, and runtime use. Only standard Extraction creates a countdown or ends the raid.
- A successful paid Cargo item move now makes the UH-60 depart immediately with the successful-pickup voice. Cancelled and rejected submissions retain the remaining wait, while human-host Fika mirrors the one request-bound departure to every observer visual.
- Hardened currency changes during in-flight purchases so quotes, retries, prepared transactions, and accepted replay remain bound to their original currency.

### Changed

- Retargeted the active tester contract to SPT 4.1.2 / EFT
  0.16.9.5.40743, .NET SDK 10.0.201, the `SPT-4.1 Release` build
  configuration, and the SPT 4.1 server runtime layout.
- The SPT 4.1.2 tester archive now has exactly two top-level roots,
  `BepInEx/` and `SPT_Runtime/`, and installs the server half below
  `SPT_Runtime/user/mods/Tylevo.TacticalServicesControl/`.
- The SPT 4.1 port requires a pinned WTT CommonLib 3.x pair and a verified
  4.1-compatible UnityToolkit build. Fika remains optional but must use one
  coherent 4.1 client/server pair when multiplayer is tested.
- Beta 1 aligns its package, plugin, server, assembly, and file versions on one `1.1.0` identity and is published separately under prerelease tag `v1.1.0-beta.1`, leaving `v1.1.0` available for the final release. All four DLLs must be installed as one matched set.
- The published v1.0.8/4.0.13 archive remains the immutable asset baseline;
  its name, size, SHA-256, contents, and historical layout are preserved.
- The redundant legacy `raidops-firesupport.json` template is no longer shipped. Existing installs using that filename still migrate to `tsc-config.json`.
- The mutable `tsc-config.json` is no longer shipped in the installer, preventing overlay upgrades from replacing custom settings. Clean installs create current defaults on first server start.
- **UH-60 Cargo Transfer** replaces Priority Exfil in the released `PriorityExfil` authorization/config slot. Existing authorizations carry forward one-for-one, while the legacy key, enum value, and existing Priority artwork remain intact for compatibility.

### Validation Status

- The pre-port 4.0.13 baseline's 101-test regression suite passed, including
  dedicated guards for Fika ownership-safe A-10 damage routing, and its full
  deploy-suppressed solution build passed for Core, Server, Fika Interop, Fika
  bootstrap, and the regression project.
- The pre-port solo SPT and main-menu purchase flow have user-reported smoke
  coverage; those reports are not 4.1.2 evidence.
- The later SPT 4.1.2 CI-safe suite passed 109/109 tests; the exact five-project
  solution built with 0 errors and two obsolete Core inventory-API warnings.
  Exact server boot and dashboard shell smoke passed.
- A client session reached the menu and a solo raid but exposed input/menu
  defects. Corrected DLL deployment and the repaired Uplink bundle still
  needed an equip/stow, menu, and solo-raid acceptance run. These historical
  findings do not certify the SPT 4.1.4 candidate.
- Matched-version human-host, Fika-client, and dedicated-headless live acceptance remains open. Dedicated-headless A-10 damage is separately gated and experimental.

## 0.9.8 - Public Beta (released as v1.0.8)

### Added

- Added a complete phone-based deployment workflow. Purchased authorizations are now selected and deployed from the vertical TSC Uplink interface instead of requiring the YY gesture wheel.
- Added visible F12 keybinds for opening the purchase phone (`U` by default), opening the deployment phone (`K` by default), and confirming spotter targets (`Mouse 2`/middle mouse by default).
- Added optional automatic phone zoom with FOV, vertical framing, and horizontal framing controls. The previous camera FOV and viewmodel offset are restored when the phone is stowed.
- Added explicit A-10 authority roles and unique support request IDs for Fika. The raid authority tracks in-flight and completed requests so duplicate packets cannot fire the same strike twice.
- Added an experimental dedicated-headless A-10 damage executor. It uses the headless raid authority and Fika damage packets while clients remain visual-only.

### Controls

- Press `U` to open the TSC Uplink in purchase mode. Number keys `1`-`3` open Extraction, Fire Support, or UAV Recon; then `1` selects the standard service and `2` selects its upgraded variant when enabled. Press Enter on the confirmation screen to authorize payment. RMB goes back one screen and Escape closes the phone.
- Press `K` after purchasing to open the Uplink in deployment mode. It lists only authorizations you currently own. Number keys `1`-`6` select an entry; LMB or Enter deploys it. RMB, Backspace, or Escape stows the phone without consuming an authorization.
- A-10 and UH-60 deployment then enters camera-based target designation, so the rangefinder is no longer required. Press the configurable spotter-confirm key (`Mouse 2`/middle mouse by default) or Enter to confirm targeting steps. Use Alt+RMB or Backspace to cancel. LMB target confirmation remains available only while the rangefinder is actually in your hands so a held weapon is not fired accidentally.
- UAV Recon and Focused Sweep begin directly after deployment; the requester receives the radar overlay without replaying the purchase-phone animation.

### Fixed

- Fixed authorization counts becoming duplicated, not being consumed, or returning as the wrong A-10 option. Single-pass and double-pass authorizations now remain separate through purchase, deployment, consume, commit, and refund.
- Hardened stash purchases into a serialized transaction. Invalid quantities are rejected, profile inventory is restored if saving or authorization persistence fails, and failed mutations no longer leave the player charged without an authorization.
- Fixed `PreferStashThenCarried` purchases failing when stash payment is unavailable even though the player has enough carried roubles.
- Fixed compressed `/tsc/purchase` request bodies failing JSON parsing. The server now accepts plain JSON plus zlib/deflate request bodies and returns a controlled denial if purchase handling throws.
- Made the authorization ledger durable with atomic file replacement, backup recovery, corrupt-file preservation, and rollback when a ledger write fails.
- Fixed Fika A-10 clients starting prediction before the host accepted a strike. Clients now wait for the authority broadcast, render the accepted visual pass, and never execute authoritative damage.
- Synchronized Fika tracer and impact replay to the visible A-10 firing pass. Replay is keyed by support request, seed, and pass so double passes do not create early fake bursts or mismatched impacts.
- Fixed UAV HUD ownership in Fika: only the requesting client creates the radar overlay, and a dedicated headless host does not create client HUD objects.
- Fixed concurrent or repeated AssetBundle loads, including the UAV radar HUD double-load failure. A per-bundle load gate now reuses a load that won the race.
- Added HackerMod phone-bundle compatibility. When Manimal's complete HackerMod phone bundle set is installed, TSC reuses it instead of loading a conflicting duplicate phone asset.
- Fixed `SimpleSpinBlur`, fire-support pools, UI controllers, and phone zoom teardown paths that could throw null-reference errors during raid shutdown or repeated initialization.
- Hardened UH-60 extraction trigger cleanup and Fika extraction routing to reduce stuck black-screen exits and stale extraction coroutines.
- Restored the full-volume A-10 strike flyover sound while keeping the UAV loiter aircraft quiet and non-looping.

### Changed

- The YY gesture wheel is retired from the main workflow. Deployment now goes through the TSC Uplink phone: after purchasing an authorization, a notification shows the deploy key, and pressing it (default `K`, configurable as "Open deploy key") pulls the phone out already vertical with a deploy selector listing only the authorizations you currently hold, styled to match the purchase screens. The phone is held one-handed (the free hand is tucked out of view; "Deploy hide right hand" config). Number keys (1-6) select a service, tapping (LMB, or Enter) deploys it â€” the spotter or UAV starts within half a second while the phone stows â€” and Backspace/Escape/RMB puts the phone away. A short arming delay after opening prevents stray clicks from spending an authorization, and the selector shows a "Station busy" countdown while the support cooldown runs. The authorization is only consumed when the deployment actually starts, exactly as before. UAV deploys from the Uplink no longer replay the activation-device phone animation; the radar starts immediately.
- The rangefinder is no longer required as a target designator. A-10 and UH-60 targeting uses the same spotter view raycast from your camera with any item in hands; Enter confirms each targeting step (LMB still works, but fires a held weapon), and Alt+RMB or Backspace cancels. Purchase and deploy remain separate phone states, so buying a double pass and deploying it can no longer disagree about which A-10 option is used.
- The old YY radial and its rangefinder flow are still available behind the new "Enable legacy YY radial" config toggle (default off) for this release, and will be removed once the deploy phone is stable.
- Fika A-10 authority is now explicit: single-player and a human Fika host keep the original Arys runtime/ballistic path; a Fika client is visual-only; a dedicated headless host may use only the gated experimental damage path.
- A-10 requester attribution is tracked separately from projectile ownership, with detailed authority, owner, candidate, tracer, and fallback diagnostics for headless testing.
- Increased the default automatic phone zoom FOV from 42 to 45 for a slightly wider, more natural view. Existing custom FOV values are preserved; only the previous untouched 42 default is migrated.

### Known Issues

- Dedicated-headless Fika A-10 damage remains experimental. It has been tested successfully, but it is intentionally gated and is not claimed to be identical to the original player-host ballistic path on every map or mod combination.
- Remote third-person phone animation sync is still not included.
- Phone inventory inspect presentation may still need polish.

## 0.9.7 - Public Beta (released as v1.0.7)

### Fixed

- The F12 "Configure TSC at" address now points at the dashboard (`/tsc/admin`) instead of the config endpoint (`/tsc`), which returned raw JSON. Opening the shown address now loads the dashboard directly.
- Reduced TSC server request logging and idle memory/CPU use. The config was polled every 10 seconds continuously, including in the menu and hideout where it is never used, and since v1.0.6 each poll also logged a request line. Polling now runs only during a raid and defaults to every 60 seconds, cutting the request volume and log spam by roughly 50-100x for a typical session. Dashboard edits still apply within a minute in-raid, and a fresh config is loaded at the start of every raid.

## 0.9.6 - Public Beta (released as v1.0.6)

### Fixed

- Stash purchases now work for every Fika client with no network configuration. TSC calls to the server (purchases and config/stash sync) now route through SPT's own backend connection instead of a separately configured HTTP URL, so they automatically reach the correct server for the host and for clients on any network (LAN, Radmin VPN, direct) and charge the right player's stash. The Server Config URL setting is no longer needed and can be left at its default; a wrong value no longer causes "Check the TSC server and dashboard connection."

## 0.9.5 - Public Beta (released as v1.0.5)

### Fixed

- Fika clients can now use stash-based purchases when they point their TSC server URL at the host. A host running default config broadcasts its own loopback address (127.0.0.1), which used to override each client's configured host address and send the purchase to the client's own machine. A loopback host broadcast is now ignored so the client's own Server Config URL takes effect. (For zero-config clients, the host can instead set its Server Config URL to its LAN IP; or use the CarriedRoubles payment source, which is fully client-side.)
- UH-60 extraction as a Fika host no longer strands the lobby. Extraction routed through EFT's session stop instead of Fika's extract flow, so a host extracting first killed the hosted session while other players kept playing into a dead lobby. Extraction now goes through Fika's extract path (host to spectate, session stays alive); solo and non-Fika installs are unchanged.

### Changed

- Phone navigation simplified. Number keys (1-3) now open a category directly instead of only highlighting it, RMB steps back one screen, and Escape closes the phone. Enter still only confirms on the final screen so stray input cannot spend money.
- The TerraGroup TSC Uplink now uses the special-equipment look: orange grid background and the orange SPEC tag, matching the rangefinder, so it sorts and reads as special-slot gear.

## 0.9.4 - Public Beta (released as v1.0.4)

### Fixed

- Carried-rouble purchases no longer lose your money. Authorizations bought with carried roubles used to vanish within seconds of purchase â€” the service showed AUTH REQ again unless you deployed it almost immediately, and the roubles were spent either way. These purchases now persist for the whole raid and can be deployed whenever you're ready.
- Non-host Fika players now see A-10 tracers reliably. Tracer playback was scheduled against the host's clock, which is unrelated to the client's; depending on which machine had more uptime, tracers rendered all at once or never. Clients now anchor playback to their own packet arrival time.
- Non-host Fika players now see the GAU-8 impact explosions. Only the host simulates the A-10 ballistics, so detonation effects existed only there; clients now emit the same big_smoky_explosion effect at each round's impact point during tracer playback, matching the host's view.
- Potentially fixed a freeze (movement and camera locked, weapon still usable) affecting loot pickups after the phone had been opened from its special slot and cancelled with the uplink hotkey. Two hand-restore flows raced; quick-use sessions are now restored by the game alone. The race was intermittent by nature, so please report if it still occurs on this version.
- Carried-rouble payment now counts money stored in the secure container. The previous inventory scan excluded it, so purchases failed with "Carried Roubles: 0" despite cash being on the character.
- Stash balance now syncs outside raids too. Config requests previously carried no profile id in menus, the hideout, or the first seconds of a raid, so stash-based payment sources displayed carried-only balances until an in-raid sync completed.

### Changed

- Rebalanced default prices for new installs: Extraction 300k (was 50k), Priority Exfil 450k (was 150k), UAV 125k (was 100k), Focused Sweep 90k (was 75k). A-10 Strafe and Double Pass unchanged. Max stored authorizations per service reduced from 3 to 2. Existing configs keep their saved values.
- TSC now declares a BepInEx incompatibility with SamSWAT's Fire Support: Arys Reloaded (requested by Arys). TSC is its derivative replacement and the two cannot run together; BepInEx now skips TSC with a clear message instead of letting them corrupt each other.
- Dashboard is easier to find: opening `/tsc` in a browser now redirects to the dashboard at `/tsc/admin` (the game's config polling is unaffected), the dashboard asset error now names the folder it expects so missing installs are self-diagnosable, and the README dashboard URL was corrected.

## 0.9.3 - Public Beta (released as v1.0.3)

### Fixed

- Rebuilt all eight asset bundles with unique internal archive (CAB) identities. The phone bundles previously shared CAB IDs with Manimal's Hacker mod, the radar HUD bundle was a byte-copy of Tyrian Radar Standalone's bundle, and the FireSupport-lineage bundles shared IDs with the original SamSWAT Fire Support. Unity refuses to load a bundle whose archive ID is already loaded, so running TSC alongside any of those mods broke the phone: missing inventory icon, red ERROR model (inventory and inspect screen), and crashes or failed raid loads with the phone equipped.
- Picking a dropped TSC Uplink off the ground with F no longer freezes the player. The equip patches previously intercepted items that were not yet in the player's inventory, breaking EFT's pickup interaction.
- Quick-using meds, grenades, or other items while the phone session is active no longer freezes the player; the swap is now declined cleanly instead of leaving EFT waiting forever.
- The phone no longer reacts to mouse clicks, number keys, or cancel input while the inventory screen is open.
- The uplink hotkey is ignored while the inventory screen is open.

## 0.9.2 - Public Beta (released as v1.0.2)

### Fixed

- Fixed infinite loading on installs without Fika, introduced in 0.9.1. The Fika plugin DLL contained packet types referencing Fika.Core; once the plugin started loading on non-Fika installs, other mods' assembly-wide type scans (for example WTT Client Common Lib) crashed with ReflectionTypeLoadException. All Fika-typed code now lives in `Tylevo.TacticalServicesControl.Fika.Interop.dll`, which is only loaded after Fika is confirmed present, so it stays invisible to type scans on single-player installs.

## 0.9.1 - Public Beta (released as v1.0.1)

### Fixed

- Fika is now a soft dependency. The TSC Fika plugin loads cleanly on installs without Fika and no longer logs a missing `com.fika.core` dependency error; multiplayer sync simply stays disabled.

## 0.9.0 - Public Beta

### Added

- TerraGroup TSC Uplink item.
- TerraGroup phone authorization flow.
- PhoneAuthorizations and Hybrid payment modes.
- Stash rouble payment support.
- Carried rouble payment support.
- A-10 Strafe support authorization.
- A-10 Double Pass support authorization.
- UH-60 Extraction support authorization.
- Priority Exfil support authorization.
- UAV Recon support authorization.
- Focused Sweep support authorization.
- Fika support request sync.
- Fika host-authoritative settings sync.
- Dynamic phone UI pricing.
- Opaque LCD backplate renderer.
- Local dashboard configuration UI.
- UAV radar overlay.
- UAV A-10 loiter visual.

### Changed

- Support purchase and support deployment are separated.
- Phone buys prepaid authorizations.
- YY/rangefinder deploys targeted support later.
- Base request amounts can be set to 0 without blocking prepaid phone authorizations.
- Public-facing branding now uses Tylevo's Tactical Services Control / TSC.

### Fixed

- Phone no longer shows white screen during startup.
- Phone LCD no longer shows world/xray transparency.
- Previous weapon restores after phone close.
- Non-host A-10 tracer visibility confirmed in Fika testing.

### Known Issues

- Phone inventory inspect model may still need polish.
- Mortar/artillery support is deferred.
- Phone-as-designator is deferred.
- Remote third-person phone animation sync is deferred.
