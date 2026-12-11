# Uplink tablet files

These scripts make the files for the setting **Uplink model: Tablet**. The TSC
Uplink in your hands then shows the EXO-7 wrist tablet (the device only, with no
straps and no armored housing) in place of the old phone body.

## What they make

`make_tsctab.py` writes five files into
`project/SamSWAT.FireSupport/EmbeddedAssets/UplinkTablet/`. The plugin has them
as built-in resources:

| File | What it is |
| --- | --- |
| `uplink_tablet.bin` | The device mesh (8,870 vertices, 12,548 triangles) at real size, with the picture frame of the glass. Format "TSCTAB1", raw deflate. `UplinkTabletData.cs` reads it. |
| `uplink_tablet_albedo.jpg` | Colour. |
| `uplink_tablet_gloss.jpg` | Gloss. The plugin puts it in the alpha of the colour texture. |
| `uplink_tablet_normal.jpg` | Normal map. The plugin packs it as the game packs its own (x in alpha, y in green). |
| `uplink_tablet_spec.jpg` | Specular colour. |

The textures are 1024 x 1024 (the EXO-7 has them at 2048 x 2048). At the
Uplink's distance from the eye the game draws from that mip level anyway, and
the three textures then use about 17 MB of video memory, not 67 MB.

## How to make them again

1. Get the five tablet resources from the EXO-7 plugin
   (`Tylevo.HeliCrash.ArmGunTest.dll`), for example with ILSpy's
   "Save resources": `*.exotablet.bin` and `*.tablet_device_{albedo,gloss,normal,spec}.jpg`.
   Put them in one empty folder.
2. Run, with Python 3, numpy and Pillow:

   ```
   python -I tools/uplink-tablet/make_tsctab.py <that folder> project/SamSWAT.FireSupport/EmbeddedAssets/UplinkTablet
   ```

3. Run the regression tests. `UplinkTabletTests` checks the new files.

## The arm tablet's straps (step 2)

`make_tscstraps.py` makes the straps from the original CGTrader files (the "Helper" part of
`Obj.obj` in `Obj.rar`, and the `Helper_*` maps in `PBR.rar`). It finds EXO-7's own placement of
the model from the device, so the straps sit on the device exactly as in the model:

```
python -I tools/uplink-tablet/make_tscstraps.py <Obj.obj> <PBR folder> <EXO-7 *.exotablet.bin> project/SamSWAT.FireSupport/EmbeddedAssets/UplinkTablet
```

| File | What it is |
| --- | --- |
| `uplink_straps.bin` | The two straps (91,565 vertices, 78,352 triangles) in the device's tablet space, real size. Format "TSCSTR1", raw deflate, 32-bit indices. `UplinkStrapData.cs` reads it. |
| `uplink_straps_{albedo,gloss,normal,spec}.jpg` | The straps' textures (1024 x 1024), made to match the device's look. |

On the arm, `UplinkArmFit.cs` puts the tablet on the left forearm bone ("Base HumanLForearm1") at
1.4 times real size: the device follows the slope of the arm's top and sits 4 mm over it, and each
strap closes round the arm's outline with a 3 mm gap. It takes the arm as the first-person arm
mesh in its bind pose, so the straps fit every outfit. The watch stays on the wrist.

## The model's licence

The tablet is CGTrader's "Military wrist tablet" by cgtdg, bought by Tylevo,
under CGTrader's Royalty Free License (no AI). See `THIRD_PARTY_NOTICES.md`
before a release goes to other people.
