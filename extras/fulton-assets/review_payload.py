"""Rebuilds the runtime payload in Blender the way Unity will see it and renders it.

    blender -b --factory-startup --python review_payload.py -- <fulton_props.json> <out_prefix> [--size 320]

Each part is built from the JSON exactly as FultonPropLibrary builds its Unity
Mesh (positions, normals, part position/rotation, triangle order) and mapped
back to Blender axes for display. Unity's front face is Cross(b - a, c - a) in
Unity coordinates; the mapping back is a mirror, so the triangle order is
reversed once here to keep Unity's front side as Blender's front side. Back
faces are culled in the render, so an inside-out payload shows up as missing
or hollow geometry. ANCHOR markers are drawn where the runtime will find them.
Writes <out_prefix>_<Asset>.png (front, side, three-quarter, top).
"""
import json
import math
import sys

import bmesh
import bpy
from mathutils import Quaternion, Vector

args = sys.argv[sys.argv.index("--") + 1:]
payload = json.load(open(args[0]))
prefix = args[1]
size = int(args[args.index("--size") + 1]) if "--size" in args else 320


def u2b(v):
    return Vector((v[0], v[2], v[1]))


def unity_quat_to_blender(q):
    # Unity quaternion (x, y, z, w) in left-handed axes -> Blender rotation for the mirrored axes.
    x, y, z, w = q
    return Quaternion((w, -x, -z, -y))


bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
shading = scene.display.shading
shading.light = "STUDIO"
shading.color_type = "OBJECT"
shading.show_backface_culling = True
shading.show_cavity = True
scene.render.resolution_x = scene.render.resolution_y = size
scene.world = bpy.data.worlds.new("World")
scene.world.color = (0.18, 0.19, 0.2)
cam_data = bpy.data.cameras.new("Cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

for asset_name, asset in payload["assets"].items():
    for obj in list(scene.objects):
        if obj is not cam:
            bpy.data.objects.remove(obj, do_unlink=True)
    objects = []
    for part in asset["parts"]:
        mesh = part["mesh"]
        p, idx = mesh["positions"], mesh["indices"]
        bm = bmesh.new()
        verts = [bm.verts.new(u2b(p[i:i + 3])) for i in range(0, len(p), 3)]
        for k in range(0, len(idx), 3):
            a, b, c = idx[k], idx[k + 1], idx[k + 2]
            try:
                bm.faces.new((verts[a], verts[c], verts[b]))
            except ValueError:
                pass
        me = bpy.data.meshes.new(part["name"])
        bm.to_mesh(me)
        bm.free()
        obj = bpy.data.objects.new(f"{asset_name}_{part['name']}", me)
        obj.location = u2b(part["position"])
        obj.rotation_mode = "QUATERNION"
        obj.rotation_quaternion = unity_quat_to_blender(part["rotation"])
        obj.color = (0.62, 0.64, 0.58, 1) if part["name"] == "Body" else (0.85, 0.6, 0.25, 1)
        scene.collection.objects.link(obj)
        objects.append(obj)
    bpy.context.view_layer.update()
    pts = [o.matrix_world @ Vector(c) for o in objects for c in o.bound_box]
    lo = Vector([min(v[i] for v in pts) for i in range(3)])
    hi = Vector([max(v[i] for v in pts) for i in range(3)])
    centre, extent = (lo + hi) / 2, max((hi - lo).length, 0.1)
    for anchor_name, anchor in asset["anchors"].items():
        bpy.ops.mesh.primitive_uv_sphere_add(radius=extent * 0.025, location=u2b(anchor["position"]))
        marker = bpy.context.active_object
        marker.color = (1.0, 0.1, 0.6, 1)
        marker.name = f"ANCHOR_{anchor_name}"
    cam_data.ortho_scale = extent * 1.1
    views = [Vector((0, -1, 0)), Vector((1, 0, 0)), Vector((1, -1, 0.6)).normalized(), Vector((0, 0.001, 1))]
    paths = []
    for i, direction in enumerate(views):
        cam.location = centre + direction * extent * 3
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = f"{prefix}_{asset_name}.view{i}.png"
        bpy.ops.render.render(write_still=True)
        paths.append(scene.render.filepath)
    print("PAYLOAD_VIEWS", asset_name, ";".join(paths))
