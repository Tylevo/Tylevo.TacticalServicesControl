# Fulton kit loot bundle

The Fulton kit item works without this. Until the bundle is installed, the kit borrows the military battery's model in inventories and trader screens. When the kit is dropped in a raid, the plugin hides the battery and shows the kit model. Building this bundle gives the item its own model everywhere, including the inventory icon (EFT renders icons from the item's prefab).

The bundle has to come from your Unity project for TSC's item bundles (the one that built `raidops/uav_uplink_loot.bundle`). It cannot be built outside Unity. Keep that project on its current 2022.3 version: this script uses nothing newer.

## Files

Put these four files in `Assets/TSC/FultonKit` in that project:

| File | From |
| --- | --- |
| `Fulton_Kit.fbx` | this folder (made from `build_fulton_assets.py`'s kit: round 22's canister closed, lid shut, a clip hanging on each side, Unity axes, 1:1 scale). A bundle built from an earlier round's FBX shows the old kit (round 19's bag, or round 20 or 21's can): build it again from this one. |
| `fulton_kit_albedo.jpg` | `project/Tylevo.TacticalServicesControl.Fulton/CopyToOutput/assets/content/fulton/` |
| `fulton_kit_normal.png` | same folder |
| `fulton_kit_mask.png` | same folder (metallic in red, smoothness in alpha) |

Copy the `Editor` folder (with `TscFultonKitBundle.cs`) anywhere under `Assets`.

## Build

1. **TSC > Fulton > 1. Make kit loot prefab.** This writes `fulton_kit_loot.prefab` with the model, a Standard material using the three textures, and one box collider around the kit. It also assigns the prefab to the bundle `raidops/fulton_kit_loot.bundle`.
2. **Compare it with your Uplink loot prefab.** Your project's Uplink loot prefab is the reference for what EFT expects on a loot item: layers, any EFT components, and the shader. Give the kit prefab the same setup. If the Uplink prefab uses EFT shaders, use them here too. The server already declares the `shaders` and `cubemaps` dependencies for this bundle.
3. **TSC > Fulton > 2. Build kit loot bundle.** The bundle is written to `Build/TscFultonKit/raidops/fulton_kit_loot.bundle` (Windows, chunk-compressed, as SPT expects).

## Install

Copy the bundle to `SPT_Runtime/user/mods/Tylevo.TacticalServicesControl/bundles/raidops/fulton_kit_loot.bundle` and restart the server. The server log then shows `TSC Fulton kit uses its own bundle.`

- The server registers the bundle only when the file is there. It is deliberately not listed in `bundles.json`, because SPT logs an error for every listed bundle that is missing.
- The kit item's prefab then points at the bundle.
- The plugin sees `fulton_kit` in that path and no longer adds its own model to a dropped kit.

To go back to the borrowed model, delete the file and restart the server.
