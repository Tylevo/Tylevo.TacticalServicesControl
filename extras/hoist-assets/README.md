# Hoist props

The hoist's props, made from scratch in Blender 4.2 with the Fulton asset pipeline
(`../fulton-assets/build_fulton_assets.py`): the rescue hoist unit (`Boom`), the hook block
(`Hook`), the chest harness (`Harness`, the Fulton chest harness with a second D-ring, two
lifting straps and a master link) and the sit harness (`Seat`: waist belt, belay loop, leg
loops and the three joining straps). The game loads them without asset bundles
(`HoistPropLibrary`) from `assets/content/hoist`.

## Build

```
python make_hoist_decals.py <work>/decals
cp ../fulton-assets/decals/harness_lift.png <work>/decals/
blender -b --factory-startup --python build_hoist_assets.py -- <work> <work>/decals
```

With Blender as a Python module (bpy 4.2 on Python 3.11) use
`python blender_run.py build_hoist_assets.py -- <work> <work>/decals` (the wrapper imports
`bpy` first). `--fast` makes a quick, low-sample bake for checks. Then copy
`<work>/runtime/hoist_props.json` and `<work>/textures/hoist_*` into
`project/SamSWAT.FireSupport/CopyToOutput/assets/content/hoist/`. The regression tests
(`HoistPropPayloadTests`) check the payload against the game code's numbers.

## Previews

- `preview_hoist.py <out.png> --blend <work>/blend/Hoist_<Asset>.blend`: a textured sheet of one prop.
- `preview_rider.py --rig <rig.blend> --pose <pose.json> --work <work> --out <prefix>`: the
  harness on an EFT character in the hoist pose (`--views full|close`, `--hide <object>`).

The character rig for `preview_rider.py` holds meshes and textures from the game. It is
for development previews only: it is not in this repository, and nothing made from it
ships.
