# Known issues

The **TSC v2.0.0** candidate builds against SPT 4.1.5 with standalone
**UnityToolkit 2.0.2** and **WTT CommonLib 3.0.8**. The maintainer accepted the
phone movement and sprint zoom changes in-game on v1.3.12. Custom cargo grids passed
configuration/editor checks; their layout and delivery still need gameplay
coverage. See the [validation record](validation/v1.3.12.md).

## Multiplayer

The optional [Pilot Questline add-on](pilot-questline.md#validation) retains unrecorded gameplay
checks, including the weather-station installation and survival after
death. Matching server, Core, and Fika components with service protocol 2 are
required for manual support. Earlier package test results do not validate
these new progression paths.

**Fika support has not been tested on the current SPT/Fika versions.**
Compiling against Fika 2.4.2 does not establish multiplayer compatibility.

- UH-60 Cargo Transfer is available to solo players and a requesting human
  host. Other Fika clients and dedicated-headless requesters cannot use it
  until the native cargo transaction and delivery are supported by the host.
  The 1.3.13 candidate removes the extra handling fee for supported requesters;
  this does not enable cargo transfers for non-host clients.
- Dedicated-headless A-10 damage is experimental and must be enabled
  separately. Bot death/corpse synchronization and remote-player death or
  downed behavior still need live testing.
- Request acceptance, refunds, requester-only UAV state, extraction/cargo
  timing, stash payments, and non-host A-10 effects still need matched-version
  multiplayer testing. See the [Fika guide](fika.md).

Two recovery limits remain: if both acceptance paths and cancellation
settlement time out, a service that already ran can still be refunded.
Commit/refund retries are also held in memory, so a client crash, permanent
logout, or sufficiently long backend outage can refund an already delivered
service.

## Presentation and service checks

- The phone's inventory inspect model may need more polish.
- A-10 impacts, collisions, and replay effects need broader testing across maps.
- Phone and store layouts need broader coverage across resolutions and combat
  conditions. Pilot's registration and portrait have server checks; exact
  portrait framing and a paid purchase were not individually documented in
  earlier local test reports. The remaining Services checklist cases are not closed by phone testing.

Mortar/artillery support and remote third-person phone animation sync are
not included.
