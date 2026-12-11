"""Round 21 preview (development only, not shipped): the line's tail paying out of the kit's tube at the snatch, with the
teammates' three clips coming off the can in turn, then streaming below the player in the tow. The kit and the clips are
the shipped payload's; the tail, the clips' placement and the body come from plan-export --tail (TailExport, the
plugin's own FultonLineTail and FultonDangle). The body is a stand-in: the two capsules the tail drapes round and a head.

    plan-export -- plan.json --tail tail.json --payload <fulton_props.json>
    blender -b --factory-startup --python preview_tail.py -- <tail.json> <fulton_props.json> <textures_dir> <out_dir> [samples]
"""
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Euler, Quaternion, Vector

args = sys.argv[sys.argv.index("--") + 1:]
tail = json.load(open(args[0]))
payload = json.load(open(args[1]))
textures = Path(args[2])
OUT = Path(args[3])
OUT.mkdir(parents=True, exist_ok=True)
SAMPLES = int(args[4]) if len(args) > 4 else 24
TORSO_R, LEGS_R = 0.16, 0.12  # FultonLineTail.TorsoRadius, LegsRadius
SPARES = tuple(tail["spares"])  # round 22: the other three sides' clips, in the order they come off
MINE = tail["mine"]  # the clip on the player's side, taken at the clip-in


def u2b(v):
    return Vector((v[0], v[2], v[1]))


def uq2b(q):
    x, y, z, w = q
    return Quaternion((w, -x, -z, -y))


def material(name):
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    spec = payload["materials"][name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 1.0 - spec["smoothness"]
    bsdf.inputs["Metallic"].default_value = spec["metallic"]
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(str(textures / spec["texture"]), check_existing=True)
    links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    ntex = nodes.new("ShaderNodeTexImage")
    ntex.image = bpy.data.images.load(str(textures / spec["normal"]), check_existing=True)
    ntex.image.colorspace_settings.name = "Non-Color"
    nmap = nodes.new("ShaderNodeNormalMap")
    links.new(ntex.outputs["Color"], nmap.inputs["Color"])
    links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def flat(name, rgba, rough=0.6):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Roughness"].default_value = rough
    return mat


def part_mesh(part):
    m = part["mesh"]
    p, n, uv, idx = m["positions"], m["normals"], m["uv"], m["indices"]
    mesh = bpy.data.meshes.new(part["name"])
    verts = [u2b(p[i:i + 3]) for i in range(0, len(p), 3)]
    faces = [(idx[k], idx[k + 2], idx[k + 1]) for k in range(0, len(idx), 3)]
    mesh.from_pydata([tuple(v) for v in verts], [], faces)
    mesh.update()
    layer = mesh.uv_layers.new(name="UV")
    for poly in mesh.polygons:
        for li in poly.loop_indices:
            vi = mesh.loops[li].vertex_index
            layer.data[li].uv = (uv[2 * vi], uv[2 * vi + 1])
    mesh.normals_split_custom_set_from_vertices([u2b(n[i:i + 3]).normalized() for i in range(0, len(n), 3)])
    for sub in m["submeshes"]:
        mesh.materials.append(material(sub["material"]))
    for poly in mesh.polygons:
        poly.use_smooth = True
    return mesh


bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True
scene.render.resolution_x, scene.render.resolution_y = 800, 600
world = bpy.data.worlds.new("Sky")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.5, 0.62, 0.8, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.8
scene.world = world
sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
sun.data.energy = 3.5
sun.data.angle = math.radians(3)
sun.rotation_euler = Euler((math.radians(40), 0, math.radians(-50)))
scene.collection.objects.link(sun)
bpy.ops.mesh.primitive_plane_add(size=400, location=(0, 0, 0))
ground = bpy.context.active_object
ground.data.materials.append(flat("Ground", (0.16, 0.14, 0.1, 1), 0.95))

# The kit where the plugin puts it, its lid hung open (about its own pin, its part turned to the back), its four
# clips parked (parked_view) or the player's taken and the others placed per frame (shoot).
kit_asset = payload["assets"]["Kit"]
kit_root = bpy.data.objects.new("Kit_root", None)
scene.collection.objects.link(kit_root)
kit_root.location = u2b(tail["kit"])
kit_root.rotation_mode = "QUATERNION"
kit_root.rotation_quaternion = uq2b(tail["kitTurn"])
clips = {}
for part in kit_asset["parts"]:
    obj = bpy.data.objects.new(f"Kit_{part['name']}", part_mesh(part))
    scene.collection.objects.link(obj)
    obj.rotation_mode = "QUATERNION"
    obj.parent = kit_root
    obj.location = u2b(part["position"])
    obj.rotation_quaternion = uq2b(part["rotation"])
    if part["name"] == "Lid":
        obj.rotation_quaternion = uq2b(part["rotation"]) @ Quaternion((1, 0, 0), math.radians(-253.0))
    if part["name"].startswith("Clip"):
        clips[part["name"]] = (obj, part)

line_mat = flat("Line", (0.7, 0.66, 0.48, 1), 0.7)
body_mat = flat("Body", (0.42, 0.44, 0.46, 1), 0.8)
made = []


def tube(points, radius, mat):
    curve = bpy.data.curves.new("Line", "CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = radius
    curve.bevel_resolution = 2
    spline = curve.splines.new("POLY")
    spline.points.add(len(points) - 1)
    for i, p in enumerate(points):
        spline.points[i].co = (p.x, p.y, p.z, 1.0)
    obj = bpy.data.objects.new("Line", curve)
    obj.data.materials.append(mat)
    scene.collection.objects.link(obj)
    made.append(obj)


def capsule(a, b, r):
    d = b - a
    bpy.ops.mesh.primitive_cylinder_add(vertices=24, radius=r, depth=max(d.length, 1e-3), location=(a + b) / 2)
    cyl = bpy.context.active_object
    cyl.rotation_mode = "QUATERNION"
    cyl.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized())
    for p in (a, b):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=24, ring_count=12, radius=r, location=p)
        made.append(bpy.context.active_object)
    made.append(cyl)
    for o in made[-3:]:
        o.data.materials.append(body_mat)
        bpy.ops.object.shade_smooth()


cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
scene.collection.objects.link(cam)
scene.camera = cam
frames = tail["frames"]


def frame_at(t):
    return min(frames, key=lambda f: abs(f["t"] - t))


def shoot(t, eye, target, lens, name, follow=False):
    for o in made:
        bpy.data.objects.remove(o, do_unlink=True)
    made.clear()
    f = frame_at(t)
    top = u2b(f["top"])
    drawn = [u2b(p) for p in f["points"]] if f["free"] else [top, u2b(tail["guide"])]
    tube(drawn, 0.01, line_mat)
    tube([top, u2b(f["upper"])], 0.012, line_mat)
    capsule(u2b(f["chest"]), u2b(f["pelvis"]), TORSO_R)
    capsule(u2b(f["pelvis"]), u2b(f["feet"]), LEGS_R)
    bpy.ops.mesh.primitive_uv_sphere_add(segments=24, ring_count=12, radius=0.11, location=u2b(f["head"]))
    head = bpy.context.active_object
    head.data.materials.append(body_mat)
    made.append(head)
    clips[MINE][0].hide_render = True
    for name_, c in zip(SPARES, f["clips"]):
        obj = clips[name_][0]
        obj.parent = None
        obj.location = u2b(c[:3])
        obj.rotation_quaternion = uq2b(c[3:])
    base = top if follow else Vector((0, 0, 0))
    cam.data.lens = lens
    cam.location = base + u2b(eye)
    cam.rotation_euler = ((base + u2b(target)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = str(OUT / name)
    bpy.ops.render.render(write_still=True)
    print("SHOT", name, f["t"], "free", f["free"], "paidOut", f["paidOut"])


def parked_view(eye, target, lens, name):
    """The kit alone with its four clips where they hang, before anyone takes one."""
    for o in made:
        bpy.data.objects.remove(o, do_unlink=True)
    made.clear()
    for obj, part in clips.values():
        obj.hide_render = False
        obj.parent = kit_root
        obj.location = u2b(part["position"])
        obj.rotation_quaternion = uq2b(part["rotation"])
    kit = u2b(tail["kit"])
    cam.data.lens = lens
    cam.location = kit + u2b(eye)
    cam.rotation_euler = ((kit + u2b(target)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = str(OUT / name)
    bpy.ops.render.render(write_still=True)
    print("SHOT", name)


# Round 22: round the kit, a clip on each side (kit offsets in the site frame; the kit's front, its arming panel, faces +Z).
for name, eye in (("k1_front_right.png", (-1.25, 1.05, 0.75)), ("k2_front_left.png", (1.25, 1.05, 0.75)),
                  ("k3_back_left.png", (1.25, 1.05, -1.25)), ("k4_back_right.png", (-1.25, 1.05, -1.25))):
    parked_view(eye, (0.0, 0.42, 0.0), 42, name)
# Wide: braced at the kit, the tail all out under the player, and the tow from beside them.
shoot(0.60, (-5.5, 1.6, -2.5), (0.35, 1.0, -0.25), 35, "w1_braced.png")
shoot(1.80, (-11.0, 4.0, 1.0), (0.0, 6.4, 5.4), 30, "w2_all_out.png")
shoot(4.00, (-5.5, 1.2, -2.0), (0.0, -0.8, -2.6), 30, "w3_tow.png", follow=True)
# Close on the line tube: the three clips parked, then each yanked off as its splice leaves the tube.
near_eye, near_at = (-0.55, 1.75, -1.45), (0.75, 0.62, -0.3)
out = tail["clipOutAt"]
shoot(0.88, near_eye, near_at, 32, "c1_parked.png")
for k, name in enumerate(("c2_clip2_off.png", "c3_clip3_off.png", "c4_clip4_off.png")):
    shoot(out[k] + 0.04, near_eye, near_at, 32, name)
print("TAIL_PREVIEW_DONE", tail["clipOutAt"], tail["allOutAt"])
