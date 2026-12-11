"""The animator's keys out of the suit-up's Blender file (export_don_blend.py), as an animation file for the plugin.

    blender -b fulton_suitup_rig_60fps.blend -P export_don_keys.py -- --out suitup_keys.json [--fps 60] [--armature "EFT Skeleton"]

(Any of the suit-up's files: the rigged one, whose game bones follow the controls, or the plain one with keys on them.)

Run inside Blender's own Python from the Scripting workspace too (Text Editor: open this file, Run Script), with
`--out` left out: the file is written next to the .blend as `<blend name>_keys.json`.

The file (schema `tsc-fulton-anim-1`) carries every frame of the armature's action at `--fps` (the file's rate by
default): the time, and for every bone of EFT's skeleton its position and rotation in the game's frame (Unity's: x right,
y up, z forward, metres; the quaternion as x, y, z, w), world, in the suit-up's frame (the spot at the origin, the kit
ahead along +Z), the same layout as `plan-export --don` writes. Whatever was keyed over, moved or retimed is in it;
nothing of the file's materials, meshes or cameras is. The plugin's side (reading the file, the hands and feet kept by the
solver) is the next round's work.
"""
import json
import sys
from pathlib import Path

import bpy
from mathutils import Matrix


def arg(name, default=None):
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    return argv[argv.index(name) + 1] if name in argv else default


SWAP = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))
arm = bpy.data.objects[arg("--armature", "EFT Skeleton")]
scene = bpy.context.scene
file_fps = int(arm.get("fulton_fps", scene.render.fps))
fps = int(arg("--fps", str(file_fps)))
bones = list(arm.get("fulton_bones", [b.name for b in arm.data.bones]))
duration = float(arm.get("fulton_duration", (scene.frame_end - scene.frame_start) / file_fps))
out = Path(arg("--out", str(Path(bpy.data.filepath).with_name(Path(bpy.data.filepath).stem + "_keys.json"))))

frames = []
depsgraph = bpy.context.evaluated_depsgraph_get()
count = int(round(duration * fps)) + 1
for k in range(count):
    t = k / fps
    # The scene's frame for this time (fractional frames are evaluated between keys).
    scene.frame_set(scene.frame_start + int(t * file_fps), subframe=(t * file_fps) % 1.0)
    record = {"t": round(t, 5), "bones": []}
    # The evaluated armature: the bones as the rig's constraints leave them (the rigged file's bones follow controls).
    evaluated = arm.evaluated_get(depsgraph)
    for name in bones:
        pb = evaluated.pose.bones[name]
        # Armature space is the world (the armature sits at the origin); back to the game's axes.
        m = SWAP @ (evaluated.matrix_world @ pb.matrix) @ SWAP
        p = m.translation
        q = m.to_quaternion()
        record["bones"].append([round(p.x, 5), round(p.y, 5), round(p.z, 5), round(q.x, 6), round(q.y, 6), round(q.z, 6), round(q.w, 6)])
    frames.append(record)

doc = {
    "schema": "tsc-fulton-anim-1",
    "clip": arm.get("fulton_clip", "suitup"),
    "source": Path(bpy.data.filepath).name,
    "fps": fps,
    "duration": duration,
    "kit": list(arm.get("fulton_kit", [0.0, 0.0, 0.52])),
    "fit": list(arm.get("fulton_fit", [1.0, 1.0, 1.0])),
    "bones": bones,
    "frames": frames,
}
out.write_text(json.dumps(doc, separators=(",", ":")))
print(f"wrote {out}: {len(bones)} bones, {len(frames)} frames at {fps} fps over {duration} s")
