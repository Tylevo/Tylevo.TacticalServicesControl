"""Builds the TSC Fulton Skyhook props in Blender (tested with Blender 4.2 LTS).

    python make_decals.py <work>/decals
    blender -b --factory-startup --python build_fulton_assets.py -- <work> <work>/decals [--only Kit] [--fast]

Outputs, all regenerated from this file and the decals (the durable sources):
  <work>/blend/Fulton_<Asset>_source.blend  editable modelling scene with the procedural materials
  <work>/blend/Fulton_<Asset>.blend         the same scene with the baked texture set applied
  <work>/fbx/Fulton_<Asset>.fbx             Unity-ready FBX (for a future bundle build)
  <work>/textures/fulton_<asset>_*.{jpg,png} baked texture set per asset (see below)
  <work>/runtime/fulton_props.json          TSC runtime mesh payload (loaded without bundles)

How the props are made
  Each asset is modelled from primitives, lathes, soft (padded) boxes and straps,
  shaded with procedural Cycles materials (fabric grain, painted metal with edge
  chips and grime, gore-seamed balloon skin) plus stencil and placard decals
  projected from empties. Every asset is then unwrapped into one atlas and baked:
    albedo  base colour x ambient occlusion (sRGB JPEG)
    normal  tangent-space detail from the materials' bump (OpenGL +Y, PNG)
    mask    Unity Standard metallic-gloss map: R metallic, A smoothness (PNG)
  The runtime loads the three maps into a Standard material; without the shader's
  normal or gloss-map variants it still shows the albedo, which carries the look.

Conventions
  * Metres. Blender +Z up. Each asset's forward is Blender +Y, which the payload
    maps to Unity +Z (forward) with Unity +Y up.
  * Runtime coordinate mapping is Unity (x, y, z) = Blender (x, z, y). That swap
    is a reflection, which also mirrors every triangle, so the payload reverses
    each triangle's corner order (as Unity's FBX importer does). verify_payload.py
    checks this on the written file.
  * Empties named ANCHOR_* are exported as attachment points (rope endpoints).
  * Objects named PART_* are exported as separately pivoted parts (animated at
    runtime: the kit's lid and clips, the harness's pieces, the balloon's marker flags);
    everything else is merged into "Body".
"""
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
POSITIONAL = [a for i, a in enumerate(ARGS) if not a.startswith("--") and (i == 0 or ARGS[i - 1] != "--only")]
OUT = Path(POSITIONAL[0] if POSITIONAL else "build").resolve()
DECALS = Path(POSITIONAL[1] if len(POSITIONAL) > 1 else OUT / "decals").resolve()
ONLY = ARGS[ARGS.index("--only") + 1] if "--only" in ARGS else None
FAST = "--fast" in ARGS
PAYLOAD_SCHEMA = 1

# Atlas size per asset (pixels), the AO reach used for its bake (metres), and the
# fraction of the atlas size the normal map is stored at (the balloon and yoke are
# seen from tens of metres; the metallic-gloss masks are always stored at half size).
ATLAS = {"Kit": (1024, 0.18, 1.0), "Balloon": (1024, 1.2, 0.5), "Harness": (512, 0.12, 1.0), "Yoke": (1024, 0.6, 0.5),
         "Chute": (1024, 0.5, 0.5)}
# Share of the albedo that baked occlusion may darken. The canopy's inside is a cavity to the AO
# bake, but thin nylon glows with light through it, so it keeps more of its colour.
AO_WEIGHT = {"Chute": 0.35}
# Islands sit this many pixels apart in the atlas, so distant mip levels stay clean.
ATLAS_GAP_PIXELS = 4
# Sweeps (straps, tubes, horns) are unrolled in strips at most this many girths long.
SWEEP_MAX_ASPECT, SWEEP_MIN_PIECE = 5.0, 0.25


def srgb(r, g, b):
    def c(v):
        v /= 255.0
        return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4
    return (c(r), c(g), c(b), 1.0)


# name: (kind, base colour, roughness)
SURFACES = {
    "Canvas": ("fabric", srgb(94, 98, 68), 0.92),
    "CanvasDark": ("fabric", srgb(50, 52, 39), 0.95),
    "Webbing": ("webbing", srgb(62, 65, 47), 0.86),
    "Padding": ("fabric", srgb(70, 72, 54), 0.95),
    # The grab handles' foam sleeves: the red of the line's marker flags, so the hands' holds read at a glance.
    "GripSleeve": ("fabric", srgb(128, 36, 26), 0.9),
    "Line": ("webbing", srgb(150, 141, 108), 0.82),
    "FlagRed": ("fabric", srgb(152, 34, 24), 0.88),
    "PaintBrown": ("paint", srgb(92, 56, 34), 0.55),
    "PaintGrey": ("paint", srgb(108, 112, 110), 0.5),
    "PaintOlive": ("paint", srgb(80, 86, 62), 0.55),
    "PaintSeaGrey": ("paint", srgb(84, 88, 83), 0.62),  # the Neptune's worn sea grey
    "HazardYellow": ("paint", srgb(196, 150, 34), 0.5),
    "HazardBlack": ("paint", srgb(24, 24, 22), 0.5),
    "Steel": ("metal", srgb(152, 152, 150), 0.4),
    "SteelDull": ("metal", srgb(118, 118, 114), 0.62),
    "Brass": ("metal", srgb(178, 142, 82), 0.36),
    "Rubber": ("rubber", srgb(20, 20, 19), 0.78),
    "BalloonSkin": ("balloon", srgb(178, 178, 170), 0.42),
    "BalloonPlain": ("plainfabric", srgb(172, 172, 164), 0.45),
    "BalloonTrim": ("plainfabric", srgb(116, 116, 108), 0.5),
    "BalloonRed": ("plainfabric", srgb(140, 42, 30), 0.5),
    "ChuteCanopy": ("chute", srgb(98, 103, 72), 0.62),
    "Label": ("plain", srgb(172, 164, 130), 0.62),
    "GaugeFace": ("plain", srgb(222, 220, 206), 0.25),
    # Round 22: the clips' side tags (with FlagRed and HazardYellow), one colour to a side.
    "TagBlue": ("fabric", srgb(44, 74, 138), 0.88),
    "TagGreen": ("fabric", srgb(58, 116, 54), 0.88),
}

_materials = {}
_state = {}  # material name -> {"color": socket, "rough": socket}


# --------------------------------------------------------------------------- procedural materials

class Graph:
    def __init__(self, mat):
        self.tree = mat.node_tree
        self.nodes = self.tree.nodes

    def new(self, kind, **values):
        node = self.nodes.new(kind)
        for key, value in values.items():
            if key == "op":
                node.operation = value
            elif key in ("data_type", "blend_type", "wave_type", "bands_direction", "noise_dimensions",
                         "extension", "interpolation", "interpolation_type", "clamp"):
                setattr(node, key, value)
            else:
                node.inputs[key].default_value = value
        return node

    def link(self, a, b):
        self.tree.links.new(a, b)

    def math(self, op, a, b=None, clamp=False):
        n = self.new("ShaderNodeMath", op=op)
        n.use_clamp = clamp
        for i, v in enumerate((a, b)):
            if v is None:
                continue
            if isinstance(v, (int, float)):
                n.inputs[i].default_value = v
            else:
                self.link(v, n.inputs[i])
        return n.outputs[0]

    def mix(self, fac, a, b, blend="MIX"):
        n = self.new("ShaderNodeMixRGB", blend_type=blend)
        for sock, v in ((n.inputs["Fac"], fac), (n.inputs["Color1"], a), (n.inputs["Color2"], b)):
            if isinstance(v, (int, float, tuple)):
                sock.default_value = v
            else:
                self.link(v, sock)
        return n.outputs["Color"]

    def noise(self, coord, scale, detail=4.0, rough=0.5, distortion=0.0):
        n = self.new("ShaderNodeTexNoise", Scale=scale, Detail=detail, Roughness=rough, Distortion=distortion)
        self.link(coord, n.inputs["Vector"])
        return n.outputs["Fac"]

    def ramp(self, value, lo, hi):
        n = self.new("ShaderNodeMapRange", clamp=True)
        n.inputs["From Min"].default_value = lo
        n.inputs["From Max"].default_value = hi
        self.link(value, n.inputs["Value"])
        return n.outputs["Result"]

    def bump(self, height, strength, distance, normal=None):
        n = self.new("ShaderNodeBump", Strength=strength, Distance=distance)
        self.link(height, n.inputs["Height"])
        if normal is not None:
            self.link(normal, n.inputs["Normal"])
        return n.outputs["Normal"]


def scale_colour(c, k):
    return (c[0] * k, c[1] * k, c[2] * k, 1.0)


def material(name):
    if name in _materials:
        return _materials[name]
    kind, base, rough = SURFACES[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    g = Graph(mat)
    bsdf = g.nodes["Principled BSDF"]
    coords = g.new("ShaderNodeTexCoord").outputs["Object"]
    geo = g.new("ShaderNodeNewGeometry")
    convex = g.ramp(geo.outputs["Pointiness"], 0.52, 0.62)
    concave = g.ramp(geo.outputs["Pointiness"], 0.48, 0.40)
    grime = g.noise(coords, 3.0, 6.0, 0.6)
    blotch = g.ramp(g.noise(coords, 1.4, 3.0), 0.55, 0.75)
    colour = g.mix(g.ramp(grime, 0.25, 0.75), scale_colour(base, 0.80), scale_colour(base, 1.10))
    # Dirt blotches suit fabric; on paint and metal they read as camouflage, so keep them faint.
    blotch_weight = 0.35 if kind in ("fabric", "webbing", "plainfabric") else 0.12
    colour = g.mix(g.math("MULTIPLY", blotch, blotch_weight), colour, scale_colour(base, 0.62))
    roughness = rough
    metallic = 0.0
    normal = None
    if kind in ("fabric", "webbing", "plainfabric"):
        worn = g.math("MULTIPLY", convex, g.ramp(g.noise(coords, 18.0), 0.35, 0.65))
        light = (min(1.0, base[0] * 1.5 + 0.03), min(1.0, base[1] * 1.5 + 0.03), min(1.0, base[2] * 1.45 + 0.03), 1)
        colour = g.mix(g.math("MULTIPLY", worn, 0.45 if kind != "plainfabric" else 0.2), colour, light)
        colour = g.mix(g.math("MULTIPLY", concave, 0.35), colour, scale_colour(base, 0.55))
        grain_scale = 900.0 if kind == "webbing" else 520.0
        fibre = g.noise(coords, grain_scale, 2.0, 0.5)
        lumps = g.noise(coords, 30.0, 3.0)
        crease = g.new("ShaderNodeMapping")
        crease.inputs["Scale"].default_value = (1.0, 1.0, 0.25)
        g.link(coords, crease.inputs["Vector"])
        creases = g.ramp(g.noise(crease.outputs["Vector"], 9.0, 6.0, 0.6, 1.5), 0.35, 0.65)
        normal = g.bump(fibre, 0.16 if kind != "plainfabric" else 0.06, 0.003)
        normal = g.bump(lumps, 0.45, 0.01, normal)
        normal = g.bump(creases, 0.6 if kind == "fabric" else 0.2, 0.012, normal)
        roughness = g.math("ADD", g.math("MULTIPLY", fibre, 0.08), rough - 0.04)
    elif kind == "paint":
        # Chips only on real edges: thin tubes are convex all round, and a low threshold
        # spotted the 9 m yoke horns from end to end.
        edge = g.ramp(geo.outputs["Pointiness"], 0.60, 0.70)
        chip_noise = g.ramp(g.noise(coords, 22.0, 4.0), 0.58, 0.64)
        chips = g.math("MULTIPLY", g.math("MULTIPLY", edge, chip_noise), 1.5, clamp=True)
        scratch = g.new("ShaderNodeTexWave", wave_type="BANDS", Scale=55.0, Distortion=28.0, Detail=3.0)
        g.link(coords, scratch.inputs["Vector"])
        scratches = g.ramp(scratch.outputs["Fac"], 0.97, 1.0)
        rust = g.math("MULTIPLY", concave, g.ramp(g.noise(coords, 7.0, 5.0), 0.55, 0.8))
        colour = g.mix(g.math("MULTIPLY", rust, 0.45), colour, srgb(84, 50, 30))
        colour = g.mix(g.math("MULTIPLY", scratches, 0.2), colour, scale_colour(base, 1.3))
        colour = g.mix(chips, colour, srgb(148, 148, 144))  # bare steel shows through
        metallic = g.math("MULTIPLY", chips, 0.8)
        roughness = g.mix(chips, (rough, rough, rough, 1), (0.45, 0.45, 0.45, 1))
        peel = g.noise(coords, 160.0, 3.0)
        dents = g.noise(coords, 12.0, 4.0)
        normal = g.bump(peel, 0.12, 0.002)
        normal = g.bump(dents, 0.15, 0.01, normal)
        normal = g.bump(g.math("SUBTRACT", 1.0, chips), 0.8, 0.004, normal)
    elif kind == "metal":
        colour = g.mix(g.math("MULTIPLY", concave, 0.6), colour, scale_colour(base, 0.45))
        metallic = 1.0
        roughness = g.math("ADD", g.math("MULTIPLY", g.noise(coords, 60.0, 4.0), 0.2), rough - 0.1)
        normal = g.bump(g.noise(coords, 400.0, 2.0), 0.04, 0.001)
    elif kind == "rubber":
        normal = g.bump(g.noise(coords, 260.0, 3.0), 0.1, 0.002)
    elif kind == "balloon":
        # Round 20's teardrop: its gores run from the crown to the neck (round the Z axis), one panel each,
        # under the load tapes.
        sep = g.new("ShaderNodeSeparateXYZ")
        g.link(coords, sep.inputs["Vector"])
        angle = g.math("ARCTAN2", sep.outputs["Y"], sep.outputs["X"])
        gore = g.math("MULTIPLY", g.math("ADD", angle, math.pi), BALLOON_GORES / (2 * math.pi))
        gore_f = g.math("FRACT", gore)
        gore_d = g.math("MINIMUM", gore_f, g.math("SUBTRACT", 1.0, gore_f))
        seams = g.ramp(gore_d, 0.03, 0.012)
        panel = g.new("ShaderNodeTexWhiteNoise", noise_dimensions="1D")
        g.link(g.math("FLOOR", gore), panel.inputs["W"])
        tone = g.mix(panel.outputs["Value"], (0.95, 0.95, 0.95, 1), (1.04, 1.04, 1.04, 1))
        colour = g.mix(1.0, colour, tone, blend="MULTIPLY")
        underside = g.ramp(sep.outputs["Z"], 0.2, -1.1)
        colour = g.mix(g.math("MULTIPLY", underside, 0.3), colour, scale_colour(base, 0.6))
        colour = g.mix(g.math("MULTIPLY", seams, 0.6), colour, srgb(196, 192, 170))
        stretch = g.new("ShaderNodeMapping")
        stretch.inputs["Scale"].default_value = (1.0, 1.0, 0.12)
        g.link(coords, stretch.inputs["Vector"])
        wrinkles = g.noise(stretch.outputs["Vector"], 9.0, 4.0)
        normal = g.bump(seams, 0.45, 0.004)
        normal = g.bump(wrinkles, 0.06, 0.01, normal)
    elif kind == "chute":
        # Gores run apex to skirt (around Z); horizontal panel seams every 0.42 m; alternate
        # gores differ slightly in shade, as dyed nylon from different bolts does.
        sep = g.new("ShaderNodeSeparateXYZ")
        g.link(coords, sep.inputs["Vector"])
        angle = g.math("ARCTAN2", sep.outputs["Y"], sep.outputs["X"])
        gore = g.math("MULTIPLY", g.math("ADD", angle, math.pi), CHUTE_GORES / (2 * math.pi))
        gore_f = g.math("FRACT", gore)
        gore_d = g.math("MINIMUM", gore_f, g.math("SUBTRACT", 1.0, gore_f))
        seam_a = g.ramp(gore_d, 0.035, 0.012)
        band_f = g.math("FRACT", g.math("MULTIPLY", sep.outputs["Z"], 1.0 / 0.42))
        band_d = g.math("MINIMUM", band_f, g.math("SUBTRACT", 1.0, band_f))
        seam_b = g.ramp(band_d, 0.03, 0.01)
        seams = g.math("MAXIMUM", seam_a, seam_b)
        alternate = g.math("MODULO", g.math("FLOOR", gore), 2.0)
        tone = g.mix(alternate, (1.06, 1.06, 1.04, 1), (0.9, 0.91, 0.9, 1))
        colour = g.mix(1.0, colour, tone, blend="MULTIPLY")
        colour = g.mix(g.math("MULTIPLY", seams, 0.55), colour, scale_colour(base, 1.35))
        stretch = g.new("ShaderNodeMapping")
        stretch.inputs["Scale"].default_value = (2.0, 2.0, 0.3)
        g.link(coords, stretch.inputs["Vector"])
        wrinkles = g.noise(stretch.outputs["Vector"], 6.0, 4.0)
        normal = g.bump(seams, 0.35, 0.004)
        normal = g.bump(wrinkles, 0.12, 0.012, normal)
        normal = g.bump(g.noise(coords, 420.0, 2.0, 0.5), 0.05, 0.002, normal)
    elif kind == "plain":
        normal = g.bump(g.noise(coords, 300.0, 2.0), 0.04, 0.001)

    for sock_name, value in (("Base Color", colour), ("Roughness", roughness), ("Metallic", metallic)):
        if isinstance(value, (int, float, tuple)):
            bsdf.inputs[sock_name].default_value = value
        else:
            g.link(value, bsdf.inputs[sock_name])
    if normal is not None:
        g.link(normal, bsdf.inputs["Normal"])
    _state[name] = {"color": colour, "rough": roughness}
    _materials[name] = mat
    return mat


def decal(mat_name, image, location, normal, right, width, height, depth=0.03, tint=None, opacity=0.92,
          parent=None, col=None, skip_index=None):
    """Project an RGBA decal onto `mat_name` from an empty placed on the surface.

    skip_index leaves out objects with that pass index (another part sharing the
    material that passes through the projector, such as the kit lid in its bake pose).
    """
    mat = material(mat_name)
    g = Graph(mat)
    n = Vector(normal).normalized()
    r = (Vector(right) - n * Vector(right).dot(n)).normalized()
    up = n.cross(r).normalized()
    proj = bpy.data.objects.new(f"DECAL_{Path(image).stem}", None)
    proj.empty_display_type = "CUBE"
    m = Matrix((r, up, n)).transposed().to_4x4()
    m.translation = Vector(location)
    proj.matrix_world = m @ Matrix.Diagonal((width / 2, height / 2, depth, 1.0))
    (col or bpy.context.scene.collection).objects.link(proj)
    if parent is not None:
        bpy.context.view_layer.update()
        world = proj.matrix_world.copy()
        proj.parent = parent
        proj.matrix_world = world
    tc = g.new("ShaderNodeTexCoord")
    tc.object = proj
    sep = g.new("ShaderNodeSeparateXYZ")
    g.link(tc.outputs["Object"], sep.inputs["Vector"])
    uvec = g.new("ShaderNodeCombineXYZ")
    for axis in ("X", "Y"):
        half = g.new("ShaderNodeMath", op="MULTIPLY_ADD")
        g.link(sep.outputs[axis], half.inputs[0])
        half.inputs[1].default_value = 0.5
        half.inputs[2].default_value = 0.5
        g.link(half.outputs[0], uvec.inputs[axis])
    tex = g.new("ShaderNodeTexImage", extension="CLIP", interpolation="Linear")
    tex.image = bpy.data.images.load(str(DECALS / image), check_existing=True)
    g.link(uvec.outputs["Vector"], tex.inputs["Vector"])
    inside = g.math("LESS_THAN", g.math("ABSOLUTE", sep.outputs["Z"]), 1.0)
    if skip_index is not None:
        info = g.new("ShaderNodeObjectInfo")
        other = g.math("GREATER_THAN", g.math("ABSOLUTE", g.math("SUBTRACT", info.outputs["Object Index"], skip_index)), 0.5)
        inside = g.math("MULTIPLY", inside, other)
    alpha = g.math("MULTIPLY", g.math("MULTIPLY", tex.outputs["Alpha"], inside), opacity)
    state = _state[mat_name]
    ink = tint if tint is not None else tex.outputs["Color"]
    state["color"] = g.mix(alpha, state["color"], ink)
    rough_now = state["rough"]
    if isinstance(rough_now, (int, float)):
        rough_now = (rough_now, rough_now, rough_now, 1)
    state["rough"] = g.mix(g.math("MULTIPLY", alpha, 0.5), rough_now, (0.62, 0.62, 0.62, 1))
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    g.link(state["color"], bsdf.inputs["Base Color"])
    g.link(state["rough"], bsdf.inputs["Roughness"])
    return proj


# --------------------------------------------------------------------------- scene helpers

def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _materials.clear()
    _state.clear()
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    scene.world = bpy.data.worlds.new("World")


def collection(name):
    col = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(col)
    return col


def link(obj, col):
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    col.objects.link(obj)
    return obj


def assign(obj, mat_name):
    obj.data.materials.clear()
    obj.data.materials.append(material(mat_name))
    return obj


def bevel(obj, width, segments=2, angle=45.0):
    mod = obj.modifiers.new("Bevel", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.limit_method = "ANGLE"
    mod.angle_limit = math.radians(angle)
    mod.harden_normals = False
    return obj


def apply_modifiers(obj):
    bpy.context.view_layer.objects.active = obj
    for mod in list(obj.modifiers):
        bpy.ops.object.modifier_apply(modifier=mod.name)


def shade_smooth(obj, angle_deg=40.0):
    for poly in obj.data.polygons:
        poly.use_smooth = True
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    limit = math.radians(angle_deg)
    for e in bm.edges:
        if len(e.link_faces) == 2 and e.calc_face_angle(0.0) > limit:
            e.smooth = False
    bm.to_mesh(obj.data)
    bm.free()


def mesh_object(name, bm, col, mat, smooth_angle=60, location=(0, 0, 0)):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    col.objects.link(obj)
    assign(obj, mat)
    shade_smooth(obj, smooth_angle)
    return obj


def box(name, size, location, col, mat, bevel_w=0.0, segs=2, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=location, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if bevel_w > 0:
        bevel(obj, bevel_w, segs)
        apply_modifiers(obj)
    assign(obj, mat)
    shade_smooth(obj)
    return link(obj, col)


def cylinder(name, radius, depth, location, col, mat, verts=24, rot=(0, 0, 0), bevel_w=0.0):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=radius, depth=depth, location=location, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    if bevel_w > 0:
        bevel(obj, bevel_w, 2)
        apply_modifiers(obj)
    assign(obj, mat)
    shade_smooth(obj)
    return link(obj, col)


def tube_between(name, a, b, radius, col, mat, verts=12):
    a, b = Vector(a), Vector(b)
    d = b - a
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=radius, depth=d.length, location=(a + b) / 2)
    obj = bpy.context.active_object
    obj.name = name
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized())
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=False)
    assign(obj, mat)
    shade_smooth(obj, 60)
    return link(obj, col)


def torus(name, major, minor, location, col, mat, rot=(0, 0, 0), major_seg=24, minor_seg=8):
    bpy.ops.mesh.primitive_torus_add(major_radius=major, minor_radius=minor, major_segments=major_seg,
                                     minor_segments=minor_seg, location=location, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    assign(obj, mat)
    shade_smooth(obj, 80)
    return link(obj, col)


def ring_solid(name, sections, col, mat, closed, smooth_angle=60):
    """Bridge a list of vertex rings (each a list of Vectors) into a solid; caps open ends.

    The sweep gets its own UVs, unrolled in metres (u along the path, v round the
    section), so loops and straps pack as strips instead of hollow rings. Long
    sweeps are cut into strips no longer than SWEEP_MAX_ASPECT times their girth:
    a 9 m horn left whole packs diagonally and starves the rest of the atlas.
    """
    bm = bmesh.new()
    rings = [[bm.verts.new(p) for p in ring] for ring in sections]
    n = len(rings[0])
    m = len(rings)
    centres = [sum(ring, Vector()) / n for ring in sections]
    along = [0.0]
    for j in range(1, m + (1 if closed else 0)):
        along.append(along[-1] + (centres[j % m] - centres[j - 1]).length)
    around = [0.0]
    for k in range(1, n + 1):
        around.append(around[-1] + (sections[0][k % n] - sections[0][k - 1]).length)
    count = m if closed else m - 1
    pieces = max(1, math.ceil(along[count] / max(SWEEP_MIN_PIECE, SWEEP_MAX_ASPECT * around[-1])))
    piece_len = along[count] / pieces
    uv_faces = []
    for j in range(count):
        a, b = rings[j], rings[(j + 1) % m]
        piece = min(pieces - 1, int((along[j] + along[j + 1]) / 2 // piece_len))
        u0, u1 = along[j] - piece * piece_len, along[j + 1] - piece * piece_len
        dv = piece * (around[-1] + 0.05)
        for k in range(n):
            face = bm.faces.new((a[k], a[(k + 1) % n], b[(k + 1) % n], b[k]))
            uv_faces.append((face, {a[k]: (u0, dv + around[k]), a[(k + 1) % n]: (u0, dv + around[k + 1]),
                                    b[(k + 1) % n]: (u1, dv + around[k + 1]), b[k]: (u1, dv + around[k])}))
    if not closed:
        for idx, ring in ((0, list(reversed(rings[0]))), (m - 1, rings[-1])):
            face = bm.faces.new(ring)
            c = centres[idx]
            ax = (sections[idx][0] - c).normalized()
            ay = (sections[idx][max(1, n // 4)] - c)
            ay = (ay - ax * ay.dot(ax)).normalized()
            off = -1.0 - idx * 0.01
            uv_faces.append((face, {v: (off + (v.co - c).dot(ax), off + (v.co - c).dot(ay)) for v in ring}))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    layer = bm.loops.layers.uv.new("UVMap")
    for face, spec in uv_faces:
        for loop in face.loops:
            loop[layer].uv = spec[loop.vert]
    obj = mesh_object(name, bm, col, mat, smooth_angle)
    obj["tsc_uv"] = "sweep"
    return obj


def flat_strap(name, points, width, thickness, col, mat, outward=(0, 0, 1)):
    """Flat webbing strap following a polyline; the wide side faces `outward`."""
    pts = [Vector(p) for p in points]
    out = Vector(outward).normalized()
    sections = []
    for i, p in enumerate(pts):
        d = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        side = d.cross(out)
        if side.length < 1e-4:
            side = d.cross(Vector((1, 0, 0)))
        side.normalize()
        normal = side.cross(d).normalized()
        hw, ht = side * (width / 2), normal * (thickness / 2)
        sections.append([p - hw - ht, p + hw - ht, p + hw + ht, p - hw + ht])
    return ring_solid(name, sections, col, mat, closed=False, smooth_angle=30)


def loop_strap(name, points, width, thickness, col, mat, up=(0, 0, 1)):
    """Closed webbing loop (a belt or band); the wide side runs along `up`."""
    pts = [Vector(p) for p in points]
    n = len(pts)
    upv = Vector(up).normalized()
    sections = []
    for i, p in enumerate(pts):
        d = (pts[(i + 1) % n] - pts[(i - 1) % n]).normalized()
        out = d.cross(upv).normalized()
        side = out.cross(d).normalized()
        hw, ht = side * (width / 2), out * (thickness / 2)
        sections.append([p - hw - ht, p + hw - ht, p + hw + ht, p - hw + ht])
    return ring_solid(name, sections, col, mat, closed=True, smooth_angle=30)


def fixed_strap(name, points, width, thickness, col, mat, width_axis=(1, 0, 0)):
    """Webbing folded along a path whose width keeps one direction (`width_axis`): a loop sewn over
    an edge, where the wide face turns with the fold."""
    pts = [Vector(p) for p in points]
    n = len(pts)
    side = Vector(width_axis).normalized()
    sections = []
    for i, p in enumerate(pts):
        d = (pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]).normalized()
        normal = side.cross(d).normalized()
        hw, ht = side * (width / 2), normal * (thickness / 2)
        sections.append([p - hw - ht, p + hw - ht, p + hw + ht, p - hw + ht])
    return ring_solid(name, sections, col, mat, closed=False, smooth_angle=30)


def open_strap(name, points, width, thickness, col, mat, up=(0, 0, 1)):
    """Open webbing strap along a curve (a belt cut at a buckle); the wide side runs along `up`, as
    loop_strap's does, and the ends are capped."""
    pts = [Vector(p) for p in points]
    n = len(pts)
    upv = Vector(up).normalized()
    sections = []
    for i, p in enumerate(pts):
        d = (pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]).normalized()
        out = d.cross(upv).normalized()
        side = out.cross(d).normalized()
        hw, ht = side * (width / 2), out * (thickness / 2)
        sections.append([p - hw - ht, p + hw - ht, p + hw + ht, p - hw + ht])
    return ring_solid(name, sections, col, mat, closed=False, smooth_angle=30)


def flat_loop(name, points, width, thickness, col, mat, normal=(0, 0, 1)):
    """Closed strip lying on a surface (zip track); the wide side faces `normal`."""
    pts = [Vector(p) for p in points]
    n = len(pts)
    nv = Vector(normal).normalized()
    sections = []
    for i, p in enumerate(pts):
        d = (pts[(i + 1) % n] - pts[(i - 1) % n]).normalized()
        side = nv.cross(d).normalized()
        hw, ht = side * (width / 2), nv * (thickness / 2)
        sections.append([p - hw - ht, p + hw - ht, p + hw + ht, p - hw + ht])
    return ring_solid(name, sections, col, mat, closed=True, smooth_angle=30)


def loop_tube(name, points, radius, col, mat, verts=8):
    """Closed round tube through `points` (piping, rims), parallel-transported round the loop."""
    pts = [Vector(p) for p in points]
    n = len(pts)
    sections = []
    normal = None
    for i, p in enumerate(pts):
        d = (pts[(i + 1) % n] - pts[(i - 1) % n]).normalized()
        if normal is None:
            normal = d.orthogonal().normalized()
        normal = (normal - d * normal.dot(d)).normalized()
        binormal = d.cross(normal).normalized()
        sections.append([p + (normal * math.cos(t) + binormal * math.sin(t)) * radius
                         for t in (2 * math.pi * k / verts for k in range(verts))])
    # Close the loop without a twist: rotate the last frame's ring to match the first.
    first, last = sections[0], sections[-1]
    shift = min(range(verts), key=lambda s: sum((last[(k + s) % verts] - first[k]).length for k in range(verts)))
    sections[-1] = last[shift:] + last[:shift]
    return ring_solid(name, sections, col, mat, closed=True, smooth_angle=70)


def catmull(points, samples=6):
    pts = [Vector(p) for p in points]
    out = []
    for i in range(len(pts) - 1):
        p0, p1, p2, p3 = pts[max(i - 1, 0)], pts[i], pts[i + 1], pts[min(i + 2, len(pts) - 1)]
        for s in range(samples):
            t = s / samples
            out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                              + (-p0 + 3 * p1 - 3 * p2 + p3) * t * t * t))
    out.append(pts[-1])
    return out


def curve_tube(name, points, radius, col, mat, verts=12, samples=6, radius_end=None):
    """Round tube along a smooth (Catmull-Rom) path through `points`, with end caps."""
    path = catmull(points, samples)
    radius_end = radius if radius_end is None else radius_end
    sections = []
    normal = None
    for i, p in enumerate(path):
        d = (path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]).normalized()
        if normal is None:
            normal = d.orthogonal().normalized()
        normal = (normal - d * normal.dot(d)).normalized()  # parallel transport
        binormal = d.cross(normal).normalized()
        r = radius + (radius_end - radius) * i / (len(path) - 1)
        sections.append([p + (normal * math.cos(a) + binormal * math.sin(a)) * r
                         for a in (2 * math.pi * k / verts for k in range(verts))])
    return ring_solid(name, sections, col, mat, closed=False, smooth_angle=70)


def taper_between(name, a, b, r0, r1, col, mat, verts=16):
    """Straight tapered tube; rings every 0.5 m so ring_solid can cut long ones into strips."""
    a, b = Vector(a), Vector(b)
    count = max(1, math.ceil((b - a).length / 0.5))
    return curve_tube(name, [a.lerp(b, k / count) for k in range(count + 1)], r0, col, mat, verts, samples=1,
                      radius_end=r1)


def lathe(name, profile, col, mat, segments=32, axis="Y", location=(0, 0, 0), seam=math.pi / 2, caps=True):
    """Revolve a (radius, position) profile around an axis into a solid.

    UVs are unrolled like a sweep: u runs down the profile in metres, v round the
    axis (scaled by the widest radius), with the seam at angle `seam` (+Z for the Y
    and X axes, +Y for Z). Hulls and bottles then pack as one island with the seam
    out of sight, instead of smart-project fragments whose edges bleed in the
    distance. caps=False leaves open end rings open (ends hidden inside another
    part), so no atlas space goes on faces nobody sees.
    """
    bm = bmesh.new()

    def point(r, p, t):
        c, s = math.cos(t) * r, math.sin(t) * r
        return {"Y": (c, p, s), "Z": (c, s, p), "X": (p, c, s)}[axis]

    angles = [seam + 2 * math.pi * i / segments for i in range(segments)]
    rings = []
    for r, p in profile:
        if r <= 1e-6:
            rings.append([bm.verts.new(point(0.0, p, 0.0))])
        else:
            rings.append([bm.verts.new(point(r, p, angles[i])) for i in range(segments)])
    along = [0.0]
    for (r0, p0), (r1, p1) in zip(profile, profile[1:]):
        along.append(along[-1] + math.hypot(r1 - r0, p1 - p0))
    step = 2 * math.pi * max(r for r, _ in profile) / segments
    uv_faces = []
    for j in range(len(rings) - 1):
        ra, rb = rings[j], rings[j + 1]
        ua, ub = along[j], along[j + 1]
        if len(ra) == 1 and len(rb) == 1:
            continue
        for i in range(segments):
            i1 = (i + 1) % segments
            va, vb, vm = i * step, (i + 1) * step, (i + 0.5) * step
            if len(ra) == 1:
                face = bm.faces.new((ra[0], rb[i1], rb[i]))
                spec = {ra[0]: (ua, vm), rb[i1]: (ub, vb), rb[i]: (ub, va)}
            elif len(rb) == 1:
                face = bm.faces.new((ra[i], ra[i1], rb[0]))
                spec = {ra[i]: (ua, va), ra[i1]: (ua, vb), rb[0]: (ub, vm)}
            else:
                face = bm.faces.new((ra[i], ra[i1], rb[i1], rb[i]))
                spec = {ra[i]: (ua, va), ra[i1]: (ua, vb), rb[i1]: (ub, vb), rb[i]: (ub, va)}
            uv_faces.append((face, spec))
    if caps:
        for idx in (0, len(rings) - 1):
            ring = rings[idx]
            if len(ring) > 2:
                r = profile[idx][0]
                centre = -3.0 - 3.0 * (idx > 0)
                face = bm.faces.new(ring)
                uv_faces.append((face, {v: (centre + r * math.cos(angles[k]), centre + r * math.sin(angles[k]))
                                        for k, v in enumerate(ring)}))
    layer = bm.loops.layers.uv.new("UVMap")
    for face, spec in uv_faces:
        for loop in face.loops:
            loop[layer].uv = spec[loop.vert]
    obj = mesh_object(name, bm, col, mat, 50, location)
    obj["tsc_uv"] = "sweep"
    return obj


def oriented_lathe(name, profile, base, direction, col, mat, segments=16):
    """Lathe along +Y, then turned so +Y follows `direction` and moved to `base`."""
    obj = lathe(name, profile, col, mat, segments, "Y")
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = Vector((0, 1, 0)).rotation_difference(Vector(direction).normalized())
    obj.location = base
    bpy.context.view_layer.update()
    return obj


def soft_point(p, half, radius, bulge, bulge_top=True):
    """Map a point on an axis-aligned box surface to a soft bag: rounded edges, bulging faces."""
    hx, hy, hz = half
    inner = Vector((max(-hx + radius, min(hx - radius, p.x)),
                    max(-hy + radius, min(hy - radius, p.y)),
                    max(-hz + radius, min(hz - radius, p.z))))
    d = Vector(p) - inner
    q = inner + d.normalized() * radius if d.length > 1e-9 else Vector(p)
    if bulge:
        def flat(t):
            return max(0.0, 1.0 - t * t)
        ux, uy, uz = q.x / hx, q.y / hy, q.z / hz
        q.x *= 1.0 + bulge * flat(uy) * flat(uz)
        q.y *= 1.0 + bulge * flat(ux) * flat(uz)
        if q.z > 0 and bulge_top:
            q.z *= 1.0 + bulge * 0.6 * flat(ux) * flat(uy)
    return q


def soft_box(name, size, location, col, mat, radius=0.03, bulge=0.0, cuts=12, bulge_top=True):
    """Soft, rounded box (a padded bag or panel). Vertices crowd toward the edges for round corners."""
    half = Vector(size) / 2
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=cuts, use_grid_fill=True)

    def crowd(t):
        s = max(-1.0, min(1.0, t * 2.0))
        return math.copysign(1.0 - (1.0 - abs(s)) ** 1.7, s) * 0.5

    for v in bm.verts:
        p = Vector((crowd(v.co.x) * size[0], crowd(v.co.y) * size[1], crowd(v.co.z) * size[2]))
        v.co = soft_point(p, half, radius, bulge, bulge_top)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    return mesh_object(name, bm, col, mat, 70, location)


def join(objs, name):
    """Merge objects into the first one (its origin is kept)."""
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = name
    return obj


def anchor(name, location, col, rotation=(0, 0, 0)):
    obj = bpy.data.objects.new(f"ANCHOR_{name}", None)
    obj.empty_display_type = "ARROWS"
    obj.empty_display_size = 0.15
    obj.location = location
    obj.rotation_euler = rotation
    col.objects.link(obj)
    return obj


# --------------------------------------------------------------------------- kit

# Round 20: the kit is a steel launch canister. The player stands on its -X side, facing +X.
KIT_R, KIT_RIM, KIT_FLOOR = 0.21, 0.62, 0.06  # wall radius, top of the rim, the inside's floor
# Round 22: the lid is hinged at the back (+X), away from the side you stand, so that open it hangs between the two
# back clips instead of over one. It is built hinged on +Y (its pin along X, as rounds 20-21 had it) and turned
# KIT_LID_TURN about the can's axis, so its part is turned in the payload and the runtime swings it about its own X.
# The launch kicks it open; it swings over and hangs down the back (keep equal to FultonKitProp.LidOpenDegrees;
# Blender turns it -253 degrees about its +X, Unity +253; it rests on its bail against the wall).
KIT_LID_HINGE_BUILT = (0.0, KIT_R + 0.024, KIT_RIM + 0.01)
KIT_LID_TURN = -90.0
KIT_LID_HINGE = (KIT_R + 0.024, 0.0, KIT_RIM + 0.01)
KIT_LID_OPEN_DEGREES = 253.0
# Round 22, from your note of 2026-10-25 ("a clip on each side ... so u can stand around it and not in the same
# spot"): a clip on each side, at the can's four diagonals, so up to four people stand round it, each at their own
# side. Each carabiner hangs against the wall just under the rim on a short lead that runs over the rim into the
# can, where the leads are spliced into the line's last 5 m (FultonLineTail.ClipAt, 1.5 m apart). Each side has its
# own colour of tag. PART_Clip1..4 pivot where the lead goes over the rim; ANCHOR_ClipRest1..4 are their lower bows
# (where the clip-in takes the harness's carabiner from: the player takes the one on their side, the others come
# off one after another as the line pays out after them at the snatch).
KIT_CLIP_ANGLES = (45.0, 135.0, 225.0, 315.0)  # back-left, front-left, front-right, back-right (the player is on -X)
KIT_CLIP_TAGS = ("TagGreen", "FlagRed", "HazardYellow", "TagBlue")
KIT_CLIP_OUT = 0.016  # the carabiner's loop off the wall, clear of the upper hoop it hangs over
KIT_CLIP_TOP = 0.596  # the top of a carabiner's eye, under the closed lid's skirt
KIT_CLIP_EYE = 0.1465  # a carabiner's eye above its lower bow (build_clip)
# The line leaves the can through a fairlead on the inside of the back rim, by the lid's hinge (ANCHOR_LineOrigin).
KIT_LINE_EXIT = (KIT_R - 0.021, 0.0, KIT_RIM + 0.006)
KIT_HOOPS = (0.16, 0.46)


def kit_wall_point(angle_deg, z, out=0.0):
    a = math.radians(angle_deg)
    return Vector(((KIT_R + out) * math.cos(a), (KIT_R + out) * math.sin(a), z))


def build_kit(col):
    """Launch canister: a painted steel can on a rubber foot with two rolling hoops, a padded liner
    and the harness inside (the runtime packs it there), the balloon packed above it under a domed
    lid (PART_Lid) hinged at the back; an arming panel (charge gauge and the red launch handle) on the
    player's side; a clip on each side at the diagonals (PART_Clip1..4) and the line's fairlead on the back
    of the rim; a carry handle and the stencils. Origin on the ground under its centre, the player on -X."""
    R, RIM, FLOOR = KIT_R, KIT_RIM, KIT_FLOOR
    shell = [(0.0, 0.034), (R - 0.012, 0.034), (R - 0.004, 0.04), (R, 0.056), (R, RIM - 0.024), (R + 0.006, RIM - 0.016),
             (R + 0.006, RIM - 0.005), (R + 0.0015, RIM), (R - 0.0075, RIM), (R - 0.0095, RIM - 0.008)]
    lathe("KitShell", shell, col, "PaintOlive", 56, "Z", caps=False)  # open at the top: the liner carries on inside
    liner = [(R - 0.0095, RIM - 0.008), (R - 0.0095, FLOOR + 0.012), (R - 0.02, FLOOR), (0.0, FLOOR)]
    lathe("KitLiner", liner, col, "CanvasDark", 56, "Z", caps=False)
    foot = [(R - 0.034, 0.0), (R - 0.004, 0.0), (R + 0.003, 0.007), (R + 0.003, 0.034), (R - 0.004, 0.042), (R - 0.034, 0.042)]
    lathe("KitFoot", foot, col, "Rubber", 56, "Z")
    for i, z in enumerate(KIT_HOOPS):
        torus(f"KitHoop{i}", R + 0.002, 0.0062, (0.0, 0.0, z), col, "PaintOlive", major_seg=72, minor_seg=8)

    # The arming panel on the player's side (-X): a housing under the rim, the charge gauge on its left and
    # the red T-handle that launches it on its right, with its tag.
    fx = -(R + 0.012)
    box("KitArmHousing", (0.036, 0.13, 0.062), (fx + 0.005, 0.0, 0.535), col, "SteelDull", 0.005, 2)
    gauge = Vector((-(R + 0.03), 0.034, 0.535))
    cylinder("KitGauge", 0.023, 0.014, gauge, col, "Steel", 24, rot=(0, math.pi / 2, 0))
    cylinder("KitGaugeFace", 0.0195, 0.002, gauge + Vector((-0.0075, 0, 0)), col, "GaugeFace", 24, rot=(0, math.pi / 2, 0))
    box("KitGaugeNeedle", (0.002, 0.0018, 0.016), gauge + Vector((-0.0092, -0.003, 0.003)), col, "HazardBlack", 0.0, 1,
        rot=(0.55, 0, 0))
    stem = Vector((-(R + 0.025), -0.036, 0.535))
    # Round 23: the T-handle is its own part (PART_LaunchHandle, pivoted where its stem leaves the housing), pulled straight
    # out of the panel (-X) on its cable by the launch pull (FultonLaunchPull.PullOut); ANCHOR_LaunchGrip is its bar's middle
    # where the hand takes it, ANCHOR_LaunchCable where the cable leaves the housing.
    handle = [tube_between("KitLaunchStem", stem, stem + Vector((-0.032, 0, 0)), 0.0055, col, "Steel", 10),
              taper_between("KitLaunchGrip", stem + Vector((-0.036, -0.03, 0)), stem + Vector((-0.036, 0.03, 0)), 0.0095, 0.0095, col,
                            "FlagRed", 14),
              box("KitLaunchTag", (0.003, 0.028, 0.05), stem + Vector((-0.04, 0.0, -0.04)), col, "FlagRed", 0.001, 1)]
    handle_part = join(handle, "PART_LaunchHandle")
    set_origin(handle_part, stem)
    anchor("LaunchGrip", stem + Vector((-0.036, 0.0, 0.0)), col)
    anchor("LaunchCable", stem + Vector((0.002, 0.0, 0.0)), col)
    decal("PaintOlive", "kit_side_ru.png", kit_wall_point(180.0, 0.36), (-1, 0, 0), (0, -1, 0), 0.26, 0.065, 0.06,
          tint=srgb(224, 222, 206))
    plate = kit_wall_point(180.0, 0.25, -0.002)  # a thick plate let into the curved wall, its face 4 mm proud
    box("KitPlate", (0.012, 0.084, 0.032), plate, col, "Label", 0.0015, 1)
    for k, y in enumerate((-0.036, 0.036)):
        cylinder(f"KitPlateRivet{k}", 0.003, 0.004, plate + Vector((-0.006, y, 0.0)), col, "Steel", 8, rot=(0, math.pi / 2, 0))
    decal("Label", "kit_plate.png", plate + Vector((-0.006, 0, 0)), (-1, 0, 0), (0, -1, 0), 0.066, 0.022, 0.006)

    # The gas markings and the carry handle on the right (-Y).
    decal("PaintOlive", "helium_ru.png", kit_wall_point(270.0, 0.545), (0, -1, 0), (1, 0, 0), 0.17, 0.05, 0.05,
          tint=srgb(232, 230, 220))
    decal("PaintOlive", "helium_en.png", kit_wall_point(270.0, 0.28), (0, -1, 0), (1, 0, 0), 0.19, 0.03, 0.05,
          tint=srgb(232, 230, 220))
    decal("PaintOlive", "helium_stamp.png", kit_wall_point(270.0, 0.1), (0, -1, 0), (1, 0, 0), 0.15, 0.019, 0.05)
    for k, dx in enumerate((-0.065, 0.065)):
        box(f"KitHandleLug{k}", (0.02, 0.022, 0.03), kit_wall_point(270.0, 0.4, 0.008) + Vector((dx, 0, 0)), col,
            "SteelDull", 0.003, 1)
    bow = [kit_wall_point(270.0, 0.4, 0.012) + Vector((x, -o, 0)) for x, o in
           ((-0.065, 0.0), (-0.06, 0.03), (-0.035, 0.046), (0.0, 0.05), (0.035, 0.046), (0.06, 0.03), (0.065, 0.0))]
    curve_tube("KitHandle", bow, 0.0065, col, "Steel", 10, 5)
    taper_between("KitHandleGrip", bow[2] + Vector((0.0, -0.002, 0)), bow[4] + Vector((0.0, -0.002, 0)), 0.011, 0.011, col,
                  "Rubber", 12)

    # The lid's hinge at the back (+X): two knuckles welded to the wall and the pin along Y.
    # Each knuckle stands on an arm welded under the rim, outside the lid's skirt.
    hx, hy, hz = KIT_LID_HINGE
    for k, y in enumerate((-0.05, 0.05)):
        box(f"KitHingeArm{k}", (0.03, 0.03, 0.012), (R + 0.012, y, 0.592), col, "SteelDull", 0.002, 1)
        box(f"KitHingeKnuckle{k}", (0.014, 0.03, 0.036), (hx, y, hz - 0.008), col, "SteelDull", 0.003, 1)
    cylinder("KitHingePin", 0.0065, 0.14, KIT_LID_HINGE, col, "Steel", 12, rot=(math.pi / 2, 0, 0))

    # The line's fairlead on the inside of the back rim, under the closed lid and clear of the packed balloon: a
    # steel block against the liner with a rubber-lined ring on top that the line runs out through.
    ex, ey, ez = KIT_LINE_EXIT
    box("KitFairleadBlock", (0.022, 0.034, 0.02), (R - 0.0205, 0.0, RIM - 0.008), col, "SteelDull", 0.003, 1)
    torus("KitFairleadRing", 0.0085, 0.0026, (ex, ey, ez - 0.002), col, "Steel", major_seg=16, minor_seg=6)
    torus("KitFairleadLining", 0.0062, 0.0012, (ex, ey, ez - 0.002), col, "Rubber", major_seg=16, minor_seg=4)
    anchor("LineOrigin", KIT_LINE_EXIT, col)

    clips = build_kit_clips(col)
    lid = build_kit_lid(col)
    return col


def build_kit_clips(col):
    """Round 22: a clip on each side, at the can's diagonals (KIT_CLIP_ANGLES), each built as the harness's is
    (build_clip) and hanging flat against the wall just under the rim, over the upper hoop, on a short lead that
    runs up under the closed lid's skirt and over the rim into the can; a tag of its side's colour on the lead
    (KIT_CLIP_TAGS). PART_Clip1..4 pivot where the lead goes over the rim (the runtime hangs them from the line's
    splices there, FultonLineTail); ANCHOR_ClipRest1..4 are their lower bows, turned as the harness's PART_Clip is."""
    R, RIM = KIT_R, KIT_RIM
    parts = []
    for k, angle in enumerate(KIT_CLIP_ANGLES):
        a = math.radians(angle)
        radial = Vector((math.cos(a), math.sin(a), 0.0))
        tangent = Vector((-math.sin(a), math.cos(a), 0.0))

        def at(r, z):
            return Vector((r * radial.x, r * radial.y, z))

        pivot = at(R + KIT_CLIP_OUT, KIT_CLIP_TOP - KIT_CLIP_EYE)
        top = at(R - 0.004, RIM + 0.0035)
        # In from the liner's top, over the rim and down the outside under the skirt (in the 3.5 mm between the rim's
        # bead and the skirt) to the carabiner's eye.
        path = [at(R - 0.013, RIM - 0.014), at(R - 0.009, RIM + 0.001), top, at(R + 0.0035, RIM + 0.0025),
                at(R + 0.008, RIM - 0.006), at(R + 0.008, RIM - 0.017), at(R + KIT_CLIP_OUT - 0.002, KIT_CLIP_TOP - 0.004)]
        lead = fixed_strap(f"KitLead{k + 1}", path, 0.016, 0.003, col, "Webbing", width_axis=tuple(tangent))
        clip = build_clip(col, pivot)
        clip.name = f"KitClip{k + 1}"
        clip.rotation_euler = (0.0, 0.0, a + math.pi / 2)  # its loop flat against the wall
        tag_at = at(R + 0.011, RIM - 0.047) + tangent * 0.052
        tag = box(f"KitClipTag{k + 1}", (0.004, 0.024, 0.028), tag_at, col, KIT_CLIP_TAGS[k], 0.0015, 1, rot=(0.0, 0.0, a))
        cord = tube_between(f"KitClipTagCord{k + 1}", at(R + 0.009, RIM - 0.024) + tangent * 0.007,
                            tag_at + Vector((0.0, 0.0, 0.013)), 0.0012, col, "Webbing", 6)
        anchor(f"ClipRest{k + 1}", pivot, col, rotation=(0.0, 0.0, a + math.pi / 2))
        part = join([lead, clip, tag, cord], f"PART_Clip{k + 1}")
        set_origin(part, top)
        parts.append(part)
    bpy.context.view_layer.update()
    return parts


def build_kit_lid(col):
    """The domed lid: a pressed cap over the rim with a rubber gasket, a bail handle, the hinge leaf on
    its +Y edge and the stencil on top; the instructions placard inside, readable once it hangs open
    down the left side. Pivoted on the hinge pin (PART_Lid)."""
    R, RIM = KIT_R, KIT_RIM
    dome = [(0.0, 0.074), (0.06, 0.071), (0.12, 0.06), (0.17, 0.041), (0.206, 0.021), (0.226, 0.006), (0.226, -0.02),
            (0.2195, -0.02), (0.2185, 0.0), (0.205, 0.012), (0.0, 0.012)]
    lid = lathe("PART_Lid", dome, col, "PaintOlive", 56, "Z", (0.0, 0.0, RIM))
    gasket = torus("KitLidGasket", 0.208, 0.0045, (0.0, 0.0, RIM + 0.004), col, "Rubber", major_seg=72, minor_seg=6)
    boss = cylinder("KitLidBoss", 0.04, 0.012, (0.0, 0.0, RIM + 0.077), col, "SteelDull", 28, bevel_w=0.003)
    lugs = [box(f"KitLidBailLug{k}", (0.012, 0.016, 0.014), (x, 0.0, RIM + 0.076), col, "SteelDull", 0.002, 1)
            for k, x in enumerate((-0.07, 0.07))]
    bail = curve_tube("KitLidBail", [(-0.07, 0.0, RIM + 0.08), (-0.065, -0.022, RIM + 0.083), (-0.03, -0.05, RIM + 0.085),
                                     (0.0, -0.054, RIM + 0.085), (0.03, -0.05, RIM + 0.085), (0.065, -0.022, RIM + 0.083),
                                     (0.07, 0.0, RIM + 0.08)], 0.0045, col, "Steel", 8, 5)
    # The leaf from the skirt to the pin, between the knuckles.
    leaf = box("KitLidLeaf", (0.05, 0.018, 0.008), (0.0, R + 0.022, RIM + 0.012), col, "SteelDull", 0.002, 1)
    lid = join([lid, gasket, boss, bail, leaf] + lugs, "PART_Lid")
    bpy.context.view_layer.update()
    pivot = Matrix.Translation(Vector(KIT_LID_HINGE_BUILT))
    lid.data.transform(pivot.inverted() @ lid.matrix_world)
    lid.matrix_world = pivot
    bpy.context.view_layer.update()
    # Projected after the pivot so they turn with the lid. Round 22: the stencil on top runs along +X as built, so that once the
    # lid is turned to the back it still reads from the front, where you stand; the card inside reads as before once it hangs.
    decal("PaintOlive", "kit_lid_stars.png", (0.0, 0.02, RIM + 0.071), (0, 0, 1), (1, 0, 0), 0.26, 0.1, 0.03,
          tint=srgb(220, 216, 198), parent=lid, col=col)
    decal("PaintOlive", "kit_placard.png", (0.0, 0.0, RIM + 0.012), (0, 0, -1), (-1, 0, 0), 0.27, 0.168, 0.008,
          parent=lid, col=col)
    # Round 22: turned about the can's axis to the back, with its decals (KIT_LID_HINGE).
    lid.matrix_world = Matrix.Rotation(math.radians(KIT_LID_TURN), 4, "Z") @ lid.matrix_world
    bpy.context.view_layer.update()
    return lid


def kit_bake_pose(col, open_):
    """Baked open (the lid down the back), so its underside and the rim bake without each other's shadow."""
    lid = col.objects.get("PART_Lid")
    if lid is not None:
        # About its own pin (its X as built), then turned to the back (Blender's XYZ order turns X first).
        lid.rotation_euler = (-math.radians(KIT_LID_OPEN_DEGREES) if open_ else 0.0, 0.0, math.radians(KIT_LID_TURN))
        bpy.context.view_layer.update()


# --------------------------------------------------------------------------- balloon

# Round 20: a compact, tough teardrop that the canister fires out of its mouth and that fills in about a
# second, instead of the dirigible that came out of the bag. Axis Blender +Z (Unity +Y), origin at its middle.
BALLOON_RADIUS, BALLOON_WIDEST_Z = 1.38, 0.12  # FultonBalloonProp.Diameter = 2 x the radius
BALLOON_CROWN_Z = 1.4  # FultonBalloonProp.CrownAbove
BALLOON_NECK_Z, BALLOON_NECK_R = -1.48, 0.09
BALLOON_RING = (0.0, 0.0, -1.78)  # the line's ring (FultonBalloonProp.AuthoredRingBelowCentre)
BALLOON_GORES = 16


def balloon_radius(z):
    """The teardrop's profile: an ellipse over its widest point, tapering to the neck under it."""
    if z >= BALLOON_WIDEST_Z:
        u = min(1.0, (z - BALLOON_WIDEST_Z) / (BALLOON_CROWN_Z - BALLOON_WIDEST_Z))
        return BALLOON_RADIUS * math.sqrt(max(0.0, 1.0 - u * u))
    u = max(0.0, (z - BALLOON_NECK_Z) / (BALLOON_WIDEST_Z - BALLOON_NECK_Z))
    return BALLOON_NECK_R + (BALLOON_RADIUS - BALLOON_NECK_R) * math.sin(0.5 * math.pi * u) ** 1.3


def balloon_surface(angle, z, lift=0.0):
    """A point on the envelope at `angle` round its axis and height `z`, `lift` out along its normal."""
    dz = 0.004
    slope = (balloon_radius(z + dz) - balloon_radius(z - dz)) / (2 * dz)
    n_radial, n_up = 1.0 / math.hypot(1.0, slope), -slope / math.hypot(1.0, slope)
    r = balloon_radius(z) + lift * n_radial
    return Vector((r * math.cos(angle), r * math.sin(angle), z + lift * n_up))


def balloon_meridian(r_from, z_to, count):
    """Heights evenly spaced along the profile, from where it is r_from wide under the crown down to z_to."""
    zs = [BALLOON_NECK_Z + (BALLOON_CROWN_Z - BALLOON_NECK_Z) * (0.5 - 0.5 * math.cos(math.pi * i / 4000)) for i in range(4001)]
    zs = [z for z in zs if z <= BALLOON_WIDEST_Z or balloon_radius(z) >= r_from]
    zs = [z for z in reversed(zs) if z >= z_to]
    arc = [0.0]
    for z0, z1 in zip(zs, zs[1:]):
        arc.append(arc[-1] + math.hypot(balloon_radius(z1) - balloon_radius(z0), z1 - z0))
    out, j = [], 0
    for k in range(count):
        target = arc[-1] * k / (count - 1)
        while j < len(arc) - 2 and arc[j + 1] < target:
            j += 1
        f = (target - arc[j]) / max(1e-9, arc[j + 1] - arc[j])
        out.append(zs[j] + (zs[j + 1] - zs[j]) * min(1.0, max(0.0, f)))
    return out


def build_balloon(col):
    """Teardrop lift balloon (2.76 m across, 2.9 m tall), axis up: a gore-seamed light envelope with
    sixteen load tapes from the crown valve to the neck, two red sighting bands, stencils, a rubber
    fill sleeve and load ring at the neck, a four-leg bridle to the swivel and the line's ring under
    it, and three red marker flags (PART_Flag*) that the runtime hangs on the line below."""
    zs = [BALLOON_NECK_Z + (BALLOON_CROWN_Z - BALLOON_NECK_Z) * (0.5 - 0.5 * math.cos(math.pi * i / 60)) for i in range(61)]
    prof = [(0.0, BALLOON_NECK_Z + 0.03)] + [(balloon_radius(z), z) for z in zs[:-1]] + [(0.0, BALLOON_CROWN_Z)]
    lathe("BalloonEnvelope", prof, col, "BalloonSkin", 64, "Z")
    for i, z0 in enumerate((0.42, 0.72)):  # red sighting bands: thin shells, edges tucked into the skin
        band = [(balloon_radius(z0) - 0.005, z0), (balloon_radius(z0 + 0.006) + 0.006, z0 + 0.006),
                (balloon_radius(z0 + 0.144) + 0.006, z0 + 0.144), (balloon_radius(z0 + 0.15) - 0.005, z0 + 0.15)]
        lathe(f"BalloonBand{i}", band, col, "BalloonRed", 64, "Z", caps=False)
    crown_top = BALLOON_CROWN_Z
    meridian = balloon_meridian(0.19, BALLOON_NECK_Z + 0.06, 44)
    for k in range(BALLOON_GORES):  # load tapes on the gore seams, crown plate to neck
        a = 2 * math.pi * k / BALLOON_GORES
        path = [balloon_surface(a, z, 0.006) for z in meridian]
        fixed_strap(f"BalloonTape{k}", path, 0.036, 0.007, col, "BalloonTrim", width_axis=(-math.sin(a), math.cos(a), 0.0))
    cylinder("BalloonCrownPlate", 0.17, 0.03, (0.0, 0.0, crown_top - 0.004), col, "SteelDull", 32, bevel_w=0.006)
    cylinder("BalloonValveCap", 0.06, 0.035, (0.0, 0.0, crown_top + 0.025), col, "Steel", 20, bevel_w=0.004)
    torus("BalloonCrownRing", 0.13, 0.012, (0.0, 0.0, crown_top + 0.012), col, "BalloonTrim", major_seg=32, minor_seg=6)
    neck = BALLOON_NECK_Z
    lathe("BalloonNeckSleeve", [(BALLOON_NECK_R + 0.012, neck + 0.1), (BALLOON_NECK_R + 0.016, neck), (0.07, neck - 0.08),
                                (0.06, neck - 0.13)], col, "Rubber", 24, "Z", caps=False)
    load = Vector((0.0, 0.0, neck - 0.05))
    torus("BalloonLoadRing", 0.1, 0.013, load, col, "Steel", major_seg=32, minor_seg=8)
    ring = Vector(BALLOON_RING)
    swivel = ring + Vector((0, 0, 0.075))
    for k in range(4):
        a = 2 * math.pi * (k + 0.5) / 4
        tube_between(f"BalloonBridle{k}", load + Vector((0.1 * math.cos(a), 0.1 * math.sin(a), -0.01)), swivel + Vector((0, 0, 0.03)),
                     0.007, col, "Line", 6)
    cylinder("BalloonSwivel", 0.015, 0.05, swivel, col, "Steel", 12)
    torus("BalloonRing", 0.04, 0.0105, ring, col, "Steel", rot=(math.pi / 2, 0, 0))
    for s in (-1, 1):  # stencils on the widest part, under the bands
        decal("BalloonSkin", "balloon_flank.png", balloon_surface(0.0 if s > 0 else math.pi, 0.1), (s, 0, -0.05), (0, s, 0),
              1.25, 0.27, 0.2)
        decal("BalloonSkin", "balloon_number.png", balloon_surface(s * math.pi / 2, 0.08), (0, s, -0.05), (-s, 0, 0), 0.8, 0.4,
              0.2, tint=srgb(44, 44, 42))
    for i in range(3):  # marker flags; rest pose hanging below the ring, pivot at the hoist top
        top = Vector((ring[0], ring[1], ring[2] - 2.5 - 1.5 * i))
        bm = bmesh.new()
        front, back = [], []
        for r_ in range(6):
            frow, brow = [], []
            for c in range(9):
                x = c / 8 * 0.42
                z = -r_ / 5 * 0.28
                y = 0.025 * math.sin(x * 14.0 + i) * (x / 0.42)
                frow.append(bm.verts.new((x, y - 0.002, z)))
                brow.append(bm.verts.new((x, y + 0.002, z)))
            front.append(frow)
            back.append(brow)
        for r_ in range(5):
            for c in range(8):
                bm.faces.new((front[r_][c], front[r_][c + 1], front[r_ + 1][c + 1], front[r_ + 1][c]))
                bm.faces.new((back[r_][c], back[r_ + 1][c], back[r_ + 1][c + 1], back[r_][c + 1]))
            bm.faces.new((front[r_][0], front[r_ + 1][0], back[r_ + 1][0], back[r_][0]))
            bm.faces.new((front[r_][8], back[r_][8], back[r_ + 1][8], front[r_ + 1][8]))
        for c in range(8):
            bm.faces.new((front[0][c], back[0][c], back[0][c + 1], front[0][c + 1]))
            bm.faces.new((front[5][c], front[5][c + 1], back[5][c + 1], back[5][c]))
        flag = mesh_object(f"PART_Flag{i}", bm, col, "FlagRed", 50)
        snap = cylinder(f"FlagSnap{i}", 0.008, 0.05, (0.0, 0.0, -0.01), col, "Steel", 10)
        flag = join([flag, snap], f"PART_Flag{i}")
        flag.location = top
    anchor("LineAttach", ring, col)
    return col


# --------------------------------------------------------------------------- harness

# First-person eye relative to Spine3, from EFT's skeleton (skeleton.bundle, bind
# pose): the head bone is 0.314 m above and 0.067 m in front of Spine3; the eye a
# further ~0.07 m up and ~0.09 m forward. Blender axes: X right, Y forward, Z up.
EFT_EYE_FROM_SPINE3 = (0.0, 0.157, 0.384)
# Nothing in front of the eye comes closer than this, and nothing inside the straight-ahead
# view (35 degrees down, 50 degrees either side) closer than HARNESS_VIEW_CLEARANCE.
HARNESS_EYE_CLEARANCE = 0.17
HARNESS_VIEW_CLEARANCE = 0.35
# The chest D-ring the line's carabiner clips into (round 6 clip-in), on the right shoulder strap.
HARNESS_CHEST_RING = (0.15, 0.222, 0.17)
# The belt round the chest: centre forward of Spine3, half-width, half-depth (FultonHarnessFit's sizes).
HARNESS_BELT = (0.02, 0.215, 0.20)
# The right shoulder strap: belt front, up the chest past the D-ring, over the shoulder, down to the back pad.
HARNESS_STRAP_PATH = [(0.105, 0.226, 0.02), (0.13, HARNESS_CHEST_RING[1] - 0.004, 0.09),
                      (HARNESS_CHEST_RING[0], HARNESS_CHEST_RING[1] - 0.006, HARNESS_CHEST_RING[2] - 0.035),
                      (HARNESS_CHEST_RING[0] + 0.006, HARNESS_CHEST_RING[1] - 0.014, HARNESS_CHEST_RING[2] + 0.03),
                      (0.165, 0.15, 0.205), (0.17, 0.06, 0.225), (0.168, -0.06, 0.22), (0.15, -0.16, 0.19), (0.11, -0.214, 0.15)]
# The grab handles (round 10): their bars' height above Spine3, how far they stand off the strap,
# their length and the foam sleeve's radius.
HARNESS_GRIP_HEIGHT = 0.07
HARNESS_GRIP_STANDOFF = 0.035
HARNESS_GRIP_LENGTH = 0.14
HARNESS_GRIP_RADIUS = 0.013
HARNESS_GRIP_TURN = 40.0
HARNESS_GRIP_TILT = 15.0
# The suit-up (round 11): the belt opens at a quick-release buckle on each side, this far round from the
# front centre, degrees (FultonHarnessRig.SideBuckleDegrees); the front piece carries the housings, the
# back piece the tongues.
HARNESS_SIDE_BUCKLE = 45.0
# The haul loop over the back pad's top edge, its inside top (where the bottle's valve holds it until
# the suit-up; ANCHOR_HangLoop).
HARNESS_HANG_LOOP = (0.0, -0.198, 0.236)
# The carabiner: pivot on its lower bow (through the D-ring), 0.105 m long along its own +Z.
CLIP_LENGTH, CLIP_WIDTH, CLIP_ROD = 0.105, 0.058, 0.0055


def set_origin(obj, point):
    """Moves an object's origin to `point` (world) without moving its geometry."""
    offset = obj.matrix_world.inverted() @ Vector(point)
    obj.data.transform(Matrix.Translation(-offset))
    obj.matrix_world = obj.matrix_world @ Matrix.Translation(offset)
    return obj


def build_clip(col, pivot):
    """Locking carabiner on the line's end: a D-shaped steel loop, a screw-gate sleeve and the
    line's sewn webbing eye round its top bow. Built standing up from `pivot` (the bottom of its
    lower bow, where it passes through the D-ring); exported as PART_Clip."""
    px, py, pz = pivot
    w, L = CLIP_WIDTH, CLIP_LENGTH
    r = w / 2
    pts = []
    for k in range(6):  # spine, straight, on -X
        pts.append((-r, r + (L - 2 * r) * k / 5))
    for k in range(1, 9):  # top bow
        a = math.pi - math.pi * k / 9
        pts.append((r * math.cos(a), L - r + r * math.sin(a)))
    for k in range(6):  # gate side, slightly bowed out
        t = k / 5
        pts.append((r + 0.006 * math.sin(math.pi * t), L - r - (L - 2 * r) * t))
    for k in range(1, 9):  # lower bow
        a = -math.pi * k / 9
        pts.append((r * math.cos(a), r + r * math.sin(a)))
    loop = loop_tube("ClipBody", [(px + x, py, pz + z) for x, z in pts], CLIP_ROD, col, "Steel", 10)
    sleeve = cylinder("ClipSleeve", CLIP_ROD * 1.9, 0.028, (px + r + 0.004, py, pz + L * 0.42), col, "SteelDull", 12)
    # The line's sewn eye: two plies of webbing gripping the top bow, and the line's thimble above them.
    eye = box("ClipLineEye", (0.017, 0.011, 0.034), (px, py, pz + L + 0.012), col, "Webbing", 0.003, 1)
    thimble = torus("ClipThimble", 0.007, 0.0025, (px, py, pz + L + 0.032), col, "SteelDull", rot=(0, math.pi / 2, 0),
                    major_seg=12, minor_seg=6)
    clip = join([loop, sleeve, eye, thimble], "PART_Clip")
    set_origin(clip, pivot)
    return clip


def build_harness(col):
    """Chest harness for the clip-in, sized for EFT's skeleton.

    Origin is the Spine3 bone the runtime attaches it to, as the bind pose has it; forward +Y, up
    +Z. A padded belt runs round the chest at Spine3 height; two shoulder straps climb from the
    belt's front over the shoulders to the back pad, the right one carrying a steel D-ring high on
    the right chest. The line's locking carabiner (PART_Clip) clips into that ring: in game it rises
    from the kit into the ring as the player braces (FultonClipIn) and then aims along the line.
    ANCHOR_LineAttach is the line's eye on top of the clip in its rest pose.

    Round 10: the harness is in separate parts, so only a part that is actually at the lens hides
    (FultonHarnessProp.KeepClearOf): PART_BeltFront, PART_BeltBack, PART_BackPad, PART_StrapLeft,
    PART_StrapRight, PART_Ring, PART_GripLeft, PART_GripRight and PART_Clip; the chest buckle stays in
    the body. Round 11 (the suit-up, FultonDonning): the belt opens at a quick-release buckle on each
    side (HARNESS_SIDE_BUCKLE), so the harness goes on over the head as a plate carrier does: the front
    piece (PART_BeltFront with the housings, the straps' fronts, the handles, the D-ring and the chest
    buckle) and the back piece (PART_BackPad and PART_BeltBack, whose ends are the tongues) hinge at
    the shoulders, and the back piece's sides wrap round to the housings. ANCHOR_HangLoop is the inside
    of the haul loop on the pad's top edge, where it hangs on the kit's bottle until then.
    Each shoulder strap carries a padded grab handle on the front of the chest, a hand's breadth
    below the ring, standing proud of the strap: the hands hold these on the line
    (FultonBodySolver). ANCHOR_GripLeft and ANCHOR_GripRight are the handles' bars, their +Z (Unity
    +Y) along the bar, upward, and their +Y (Unity +Z) away from the chest. In game the harness is
    fitted over whatever the player wears (FultonHarnessFit): these are its sizes over a shirt.

    Seen from the eye: the belt, handles, ring and clip show when looking down; nothing is in the
    straight-ahead view, and the line leaves the ring well to the right of the face.
    """
    cy, rx, ry = HARNESS_BELT

    def belt_point(a, grow=0.0, z_tilt=0.012):
        """The belt's middle line at angle `a` round the chest (0 the front centre, +90 degrees the right side)."""
        sx, cx_ = math.sin(a), math.cos(a)
        return Vector(((rx + grow) * math.copysign(abs(sx) ** 0.8, sx),
                       cy + (ry + grow) * math.copysign(abs(cx_) ** 0.8, cx_), -z_tilt * cx_))

    def belt_arc(a0, a1, grow=0.0, count=24):
        return [belt_point(a0 + (a1 - a0) * i / (count - 1), grow) for i in range(count)]

    # The suit-up: the belt opens at a buckle on each side, so the harness goes on over the head like a
    # plate carrier (FultonDonning). The front piece runs round the chest between the side buckles, with
    # the chest buckle in the middle (in the body); the back piece runs from the side buckles round the
    # back, its ends the buckles' tongues.
    cut = math.radians(HARNESS_SIDE_BUCKLE)
    front = [open_strap("HarnessBeltFront", belt_arc(-cut, cut), 0.048, 0.008, col, "Webbing"),
             open_strap("HarnessPaddingFront", belt_arc(-cut + 0.03, cut - 0.03, -0.008), 0.075, 0.012, col, "Padding")]
    back = [open_strap("HarnessBeltBack", belt_arc(cut, 2 * math.pi - cut, count=44), 0.048, 0.008, col, "Webbing"),
            open_strap("HarnessPaddingBack", belt_arc(cut + 0.03, 2 * math.pi - cut - 0.03, -0.008, count=44), 0.075, 0.012,
                       col, "Padding")]
    for s in (-1, 1):
        a = s * cut
        p = belt_point(a)
        along = (belt_point(a + 0.01) - belt_point(a - 0.01)).normalized()
        out = Vector((p.x, p.y - cy, 0.0)).normalized()
        toward_front = -s * along
        yaw = math.atan2(along.y, along.x)
        # The housing (front piece) and its release tab; the tongue (back piece), half in the housing when closed.
        housing = p + toward_front * 0.010 + out * 0.005
        front.append(box(f"HarnessSideBuckle{s}", (0.034, 0.016, 0.054), housing, col, "SteelDull", 0.004, 2, rot=(0, 0, yaw)))
        front.append(box(f"HarnessSideRelease{s}", (0.012, 0.005, 0.022), housing + out * 0.009, col, "Steel", 0.0015, 1,
                         rot=(0, 0, yaw)))
        back.append(box(f"HarnessSideTongue{s}", (0.030, 0.010, 0.040), p - toward_front * 0.006 + out * 0.004, col, "Steel",
                        0.002, 1, rot=(0, 0, yaw)))
        back.append(box(f"HarnessSideBar{s}", (0.008, 0.013, 0.052), p - toward_front * 0.022 + out * 0.003, col, "SteelDull",
                        0.002, 1, rot=(0, 0, yaw)))
        # The side strap's adjuster and its stitching ride on the back piece.
        back.append(box(f"HarnessTriGlide{s}", (0.012, 0.055, 0.06), (s * (rx + 0.007), cy + 0.06, 0.0), col, "Steel", 0.003, 1))
        back.append(box(f"HarnessBartack{s}", (0.012, 0.03, 0.05), (s * (rx + 0.004), cy - 0.08, 0.0), col, "Webbing", 0.002, 1))
    join(front, "PART_BeltFront")
    join(back, "PART_BeltBack")
    fy = cy + ry
    box("HarnessBucklePlate", (0.085, 0.012, 0.066), (0.0, fy + 0.009, -0.012), col, "Steel", 0.006, 2)
    box("HarnessBuckleLatch", (0.05, 0.012, 0.03), (0.0, fy + 0.019, -0.012), col, "SteelDull", 0.004, 2)
    for k, x in enumerate((-0.032, 0.032)):
        cylinder(f"HarnessRivet{k}", 0.005, 0.006, (x, fy + 0.017, 0.01), col, "Steel", 8, rot=(math.pi / 2, 0, 0))
    pad = soft_box("HarnessBackPad", (0.20, 0.035, 0.26), (0.0, -0.198, 0.07), col, "Canvas", 0.015, 0.1, 10)
    pals = []
    for r, z in enumerate((0.0, 0.035)):
        row = [(x, -0.218, z) for x in np.linspace(-0.08, 0.08, 7)]
        pals.append(flat_strap(f"HarnessPals{r}", row, 0.022, 0.004, col, "Webbing", outward=(0, -1, 0)))
    # The haul loop sewn over the pad's top edge: the harness hangs by it on the kit's bottle until it is put on.
    lx, ly, lz = HARNESS_HANG_LOOP
    loop = fixed_strap("HarnessHangLoop", [(0.0, ly + 0.024, lz - 0.06), (0.0, ly + 0.024, lz - 0.012), (0.0, ly + 0.014, lz + 0.006),
                                            (0.0, ly, lz + 0.012), (0.0, ly - 0.014, lz + 0.006), (0.0, ly - 0.024, lz - 0.012),
                                            (0.0, ly - 0.024, lz - 0.06)], 0.024, 0.004, col, "Webbing", width_axis=(1, 0, 0))
    join([pad, loop] + pals, "PART_BackPad")
    anchor("HangLoop", (lx, ly, lz), col)
    decal("Canvas", "harness_lift.png", (0.0, -0.216, 0.0805), (0, -1, 0), (1, 0, 0), 0.128, 0.064, 0.02)
    # Shoulder straps: belt front, up the chest (past the D-ring on the right), over the shoulder,
    # down to the pad. The left one is the right one mirrored.
    rx_, ry_, rz_ = HARNESS_CHEST_RING
    strap = HARNESS_STRAP_PATH
    right = flat_strap("HarnessShoulderStrap", strap, 0.042, 0.006, col, "Webbing", outward=(0.25, 0.6, 0.75))
    tab = box("HarnessRingTab", (0.03, 0.012, 0.032), (rx_, ry_ - 0.002, rz_ - 0.018), col, "Webbing", 0.003, 1)
    join([right, tab], "PART_StrapRight")
    left = flat_strap("HarnessShoulderStrapLeft", [(-x, y, z) for x, y, z in strap], 0.042, 0.006, col, "Webbing",
                      outward=(-0.25, 0.6, 0.75))
    left.name = "PART_StrapLeft"
    ring = torus("HarnessChestRing", 0.026, 0.006, (rx_, ry_ + 0.006, rz_), col, "Steel", rot=(math.pi / 2, 0, 0),
                 major_seg=20, minor_seg=8)
    ring.name = "PART_Ring"
    for side, label in ((1, "Right"), (-1, "Left")):
        build_grip(col, side, label)
    build_clip(col, (rx_, ry_ + 0.006, rz_ - 0.018))
    anchor("LineAttach", (rx_, ry_ + 0.006, rz_ - 0.018 + CLIP_LENGTH + 0.034), col)
    bpy.context.view_layer.update()
    eye = Vector(EFT_EYE_FROM_SPINE3)
    worst_front = worst_view = 9.0
    for o in col.objects:
        if o.type != "MESH":
            continue
        for v in o.data.vertices:
            p = o.matrix_world @ v.co - eye
            if p.y > -0.02:
                worst_front = min(worst_front, p.length)
                down = math.degrees(math.atan2(-p.z, max(p.y, 1e-6)))
                side = math.degrees(math.atan2(abs(p.x), max(p.y, 1e-6)))
                if down < 35.0 and side < 50.0:
                    worst_view = min(worst_view, p.length)
    print(f"HARNESS_EYE_CLEARANCE front {worst_front:.3f} m (minimum {HARNESS_EYE_CLEARANCE}), "
          f"straight-ahead view {worst_view:.3f} m (minimum {HARNESS_VIEW_CLEARANCE})")
    if worst_front < HARNESS_EYE_CLEARANCE or worst_view < HARNESS_VIEW_CLEARANCE:
        raise RuntimeError("the harness would sit in the first-person view")
    return col


def grip_frame(side):
    """The handle on one shoulder strap's front: its bar centre, its direction (up the strap) and
    the way it stands out from the chest (Blender axes, harness frame)."""
    a, b = (Vector(p) for p in HARNESS_STRAP_PATH[:2])
    if side < 0:
        a.x, b.x = -a.x, -b.x
    along = (b - a).normalized()
    t = (HARNESS_GRIP_HEIGHT - a.z) / (b.z - a.z)
    on_strap = a.lerp(b, t)
    out = Vector((0.0, 1.0, 0.0))
    out = (out - along * out.dot(along)).normalized()
    # Turned toward the side and leaning out at the top, so a hand coming up from an elbow at the
    # side closes round it with its wrist nearly straight (FultonBodySolver: about 15-30 degrees,
    # against 50-65 for a handle facing straight ahead).
    out = Matrix.Rotation(math.radians(-side * HARNESS_GRIP_TURN), 3, along) @ out
    along = Matrix.Rotation(math.radians(side * HARNESS_GRIP_TILT), 3, out) @ along
    return on_strap + out * HARNESS_GRIP_STANDOFF, along.normalized(), out.normalized()


def build_grip(col, side, label):
    """A padded grab handle sewn to a shoulder strap: a webbing loop out from the strap and back,
    its outer bar in a foam sleeve. The hand closes round the sleeve (PART_Grip*, ANCHOR_Grip*)."""
    centre, along, out = grip_frame(side)
    half = HARNESS_GRIP_LENGTH / 2
    base = centre - out * HARNESS_GRIP_STANDOFF
    loop = [base - along * (half + 0.012), centre - along * half, centre + along * half, base + along * (half + 0.012)]
    side_axis = along.cross(out).normalized()
    web = flat_strap(f"Grip{label}Web", loop, 0.025, 0.004, col, "Webbing", outward=tuple(side_axis))
    sleeve = curve_tube(f"Grip{label}Sleeve", [centre - along * (half - 0.004), centre, centre + along * (half - 0.004)],
                        HARNESS_GRIP_RADIUS, col, "GripSleeve", verts=12, samples=2)
    grip = join([sleeve, web], f"PART_Grip{label}")
    set_origin(grip, centre)
    x_axis = out.cross(along).normalized()
    rotation = Matrix((x_axis, out, along)).transposed().to_euler()
    anchor(f"Grip{label}", tuple(centre), col, rotation=tuple(rotation))
    return grip


# --------------------------------------------------------------------------- yoke

YOKE_HORN_LENGTH = 9.0       # two 30 ft tubular steel horns ...
YOKE_SPREAD_DEGREES = 70.0   # ... spread at 70 degrees (MC-130E Fulton yoke)


def build_yoke(col):
    """Skyhook nose yoke: two 9 m tubular steel horns spread at 70 degrees guide the line
    into the sky-anchor lock. Each horn swings on its own pivot bolt in a clevis on the lock
    housing, is braced back to the housing underneath, and carries clamp collars, hazard-banded
    tips and rubber end caps. A
    streamlined strut and two side struts carry the housing up into the nose; a small mast on
    the strut takes the deflector cables to the wingtips. Painted in the Neptune's worn sea
    grey. Origin and ANCHOR_CatchPoint are the lock; the runtime places it 0.6 m ahead of and
    0.4 m below the aircraft's nose. ANCHOR_FendRoot is where the deflector cables leave the mast."""
    soft_box("YokeHousing", (0.42, 0.72, 0.36), (0.0, -0.26, 0.0), col, "PaintSeaGrey", 0.07, 0.05, 10)
    soft_box("YokeSlot", (0.07, 0.03, 0.22), (0.0, 0.085, 0.0), col, "Rubber", 0.012, 0.0, 4)
    for side in (-1, 1):  # funnel cheeks guiding the line into the slot
        cheek = box(f"YokeFunnel{side}", (0.03, 0.34, 0.26), (side * 0.12, 0.17, 0.0), col, "Steel", 0.01, 2)
        cheek.rotation_euler = (0.0, 0.0, side * math.radians(28))
        box(f"YokeJaw{side}", (0.05, 0.08, 0.16), (side * 0.06, 0.06, 0.0), col, "SteelDull", 0.008, 2)
        for k, z in enumerate((-0.11, 0.11)):
            for j, y in enumerate((-0.45, -0.25, -0.05)):
                cylinder(f"YokeBolt{side}{k}{j}", 0.012, 0.012, (side * 0.215, y, z), col, "Steel", 6,
                         rot=(0, math.pi / 2, 0))
    decal("PaintSeaGrey", "yoke_anchor.png", (0.0, -0.26, 0.188), (0, 0, 1), (1, 0, 0), 0.34, 0.054, 0.02)
    # Streamlined main strut up into the chin, flattened sideways, with two side struts.
    strut = taper_between("YokePylon", (0.0, -0.42, 0.10), (0.0, -1.32, 0.78), 0.15, 0.11, col, "PaintSeaGrey", 20)
    strut.scale = (0.5, 1.0, 1.0)
    for side in (-1, 1):
        s_ = taper_between(f"YokeSideStrut{side}", (side * 0.17, -0.5, -0.06), (side * 0.36, -1.55, 0.52), 0.05, 0.04, col,
                           "PaintSeaGrey", 12)
        cylinder(f"YokeSideStrutFoot{side}", 0.06, 0.03, (side * 0.36, -1.55, 0.52), col, "SteelDull", 12,
                 rot=(math.radians(60), 0, 0))
    # Deflector-cable mast on the strut: a short faired post with an eye for each cable.
    mast = taper_between("YokeFendMast", (0.0, -1.02, 0.5), (0.0, -1.1, 0.64), 0.035, 0.025, col, "PaintSeaGrey", 10)
    for side in (-1, 1):
        torus(f"YokeFendEye{side}", 0.018, 0.005, (side * 0.025, -1.1, 0.62), col, "Steel", rot=(0, math.pi / 2, 0),
              major_seg=12, minor_seg=6)
    half = math.radians(YOKE_SPREAD_DEGREES / 2)
    for side in (-1, 1):
        root = Vector((side * 0.16, 0.05, 0.0))
        d = Vector((side * math.sin(half), math.cos(half), 0.02)).normalized()
        tip = root + d * YOKE_HORN_LENGTH
        # Pivot: clevis plates above and below the horn root and the vertical pivot bolt through them.
        for z in (-0.135, 0.135):
            box(f"YokeClevis{side}{'u' if z > 0 else 'l'}", (0.2, 0.22, 0.026), root + Vector((side * 0.02, -0.04, z)), col,
                "SteelDull", 0.008, 2)
        cylinder(f"YokePivotBolt{side}", 0.032, 0.34, root, col, "Steel", 16)
        for z in (-0.18, 0.18):
            cylinder(f"YokePivotNut{side}{'u' if z > 0 else 'l'}", 0.045, 0.03, root + Vector((0, 0, z)), col, "SteelDull", 6)
        taper_between(f"YokeHorn{side}", root, tip, 0.13, 0.078, col, "PaintSeaGrey", 20)
        # A gusset sleeve where the horn leaves the clevis.
        taper_between(f"YokeHornSleeve{side}", root + d * 0.12, root + d * 0.62, 0.142, 0.136, col, "SteelDull", 20)
        for k in range(1, 6):  # clamp collars
            c = root + d * (k * 1.5)
            r = 0.13 + (0.078 - 0.13) * (k * 1.5 / YOKE_HORN_LENGTH)
            taper_between(f"YokeCollar{side}{k}", c - d * 0.045, c + d * 0.045, r + 0.014, r + 0.014, col, "SteelDull", 20)
        mid = root + d * (YOKE_HORN_LENGTH * 0.4)
        taper_between(f"YokeBrace{side}", (side * 0.20, -0.5, -0.15), mid - Vector((0, 0, 0.05)), 0.065, 0.055, col,
                      "PaintSeaGrey", 14)
        cylinder(f"YokeBraceClamp{side}", 0.1, 0.07, mid - Vector((0, 0, 0.06)), col, "SteelDull", 14,
                 rot=(math.pi / 2, 0, -side * half))
        for k in range(6):  # hazard bands toward the tip
            a = tip - d * (0.95 - k * 0.13)
            taper_between(f"YokeHazard{side}{k}", a, a + d * 0.13, 0.082, 0.082, col,
                          "HazardYellow" if k % 2 == 0 else "HazardBlack", 20)
        oriented_lathe(f"YokeTip{side}", [(0.0, -0.02), (0.085, 0.0), (0.09, 0.1), (0.06, 0.2), (0.0, 0.25)],
                       tip, d, col, "Rubber", 18)
    anchor("CatchPoint", (0.0, 0.0, 0.0), col)
    anchor("FendRoot", (0.0, -1.1, 0.62), col)
    return col


# --------------------------------------------------------------------------- cargo parachute

CHUTE_GORES = 20
CHUTE_CONFLUENCE_Z = 0.75   # rigging ring above the kit's lift point (the asset origin)
CHUTE_SKIRT_Z = 3.9         # skirt above the lift point: 3.6 m suspension lines
CHUTE_SKIRT_R = 1.68
CHUTE_MAX_R = 1.85          # 3.7 m inflated diameter: a 25 kg load comes down at about 7 m/s
CHUTE_DOME_B = 1.0
CHUTE_VENT_R = 0.16
CHUTE_SHELL = 0.012


def chute_profile(samples=18):
    """Inflated round canopy, skirt to vent: (radius, height above the skirt) along the gore centreline."""
    a, b = CHUTE_MAX_R, CHUTE_DOME_B
    lo = -math.acos(CHUTE_SKIRT_R / a)
    hi = math.acos(CHUTE_VENT_R / a)
    z0 = -b * math.sin(lo)
    return [(a * math.cos(lo + (hi - lo) * k / samples), z0 + b * math.sin(lo + (hi - lo) * k / samples))
            for k in range(samples + 1)]


def build_chute(col):
    """Round cargo parachute for the airdropped kit, origin at the kit's lift point (the bag's
    top centre), canopy up +Z. Body: four risers from the bag's lift loops to the rigging ring.
    PART_Lines (pivot at the ring): twenty suspension lines up to the skirt. PART_Canopy
    (pivot at the skirt centre): a two-sided canopy with bulging gores, a scalloped skirt and
    an apex vent, so it reads from below as well as above. The runtime streams, opens, tips
    and deflates it by moving and scaling the two parts."""
    for i, (x, y) in enumerate(((-0.14, -0.25), (0.14, -0.25), (-0.14, 0.25), (0.14, 0.25))):
        flat_strap(f"ChuteRiser{i}", [Vector((x, y, 0.0)), Vector((x * 0.5, y * 0.5, CHUTE_CONFLUENCE_Z * 0.5)),
                                      Vector((0.0, 0.0, CHUTE_CONFLUENCE_Z - 0.03))], 0.035, 0.004, col, "Webbing",
                   outward=(x, y, 0.0))
        torus(f"ChuteLiftLoop{i}", 0.022, 0.006, (x, y, 0.004), col, "SteelDull", rot=(math.pi / 2, 0, math.atan2(y, x)),
              major_seg=12, minor_seg=6)
    torus("ChuteRing", 0.045, 0.011, (0.0, 0.0, CHUTE_CONFLUENCE_Z), col, "Steel", major_seg=20)
    cylinder("ChuteClevis", 0.018, 0.07, (0.0, 0.0, CHUTE_CONFLUENCE_Z - 0.04), col, "SteelDull", 12)

    ring = Vector((0.0, 0.0, CHUTE_CONFLUENCE_Z))
    lines = []
    for k in range(CHUTE_GORES):
        t = 2 * math.pi * k / CHUTE_GORES
        top = Vector((CHUTE_SKIRT_R * math.cos(t), CHUTE_SKIRT_R * math.sin(t), CHUTE_SKIRT_Z))
        lines.append(tube_between(f"ChuteLine{k}", ring + (top - ring).normalized() * 0.03, top, 0.009, col, "Line", 6))
    lines_obj = join(lines, "PART_Lines")
    # join keeps the first tube's origin (its midpoint): bake the transform, then pivot on the ring.
    bpy.context.view_layer.update()
    lines_obj.data.transform(Matrix.Translation(-ring) @ lines_obj.matrix_world)
    lines_obj.matrix_world = Matrix.Translation(ring)

    # Canopy shell: gores bulge between the line seams; the skirt scallops up between them.
    prof = chute_profile()
    per_gore = 6
    count = CHUTE_GORES * per_gore
    bm = bmesh.new()

    normals = []  # outward normal of the profile in the (radius, height) plane
    for k in range(len(prof)):
        (r0, z0), (r1, z1) = prof[max(0, k - 1)], prof[min(len(prof) - 1, k + 1)]
        dr, dz = r1 - r0, z1 - z0
        length = math.hypot(dr, dz)
        normals.append((dz / length, -dr / length))

    def surface(k, theta, inset):
        r, z = prof[k]
        nr, nz = normals[k]
        r, z = r - inset * nr, z - inset * nz
        gore = math.sin(CHUTE_GORES * theta / 2) ** 2  # 0 on a seam, 1 mid-gore
        open_ = max(0.0, min(1.0, (r - CHUTE_VENT_R) / 0.5))
        rr = r * (1.0 + 0.045 * gore * open_)
        zz = z + (0.09 * gore if k == 0 else 0.0)
        return Vector((rr * math.cos(theta), rr * math.sin(theta), zz))

    shells = []
    for inset in (0.0, CHUTE_SHELL):
        rows = []
        for k in range(len(prof)):
            rows.append([bm.verts.new(surface(k, 2 * math.pi * i / count, inset)) for i in range(count)])
        shells.append(rows)
    along = [0.0]
    for (r0, z0), (r1, z1) in zip(prof, prof[1:]):
        along.append(along[-1] + math.hypot(r1 - r0, z1 - z0))
    step = 2 * math.pi * CHUTE_MAX_R / count
    layer = bm.loops.layers.uv.new("UVMap")
    offset_u = along[-1] + 0.25
    for s, rows in enumerate(shells):
        for j in range(len(rows) - 1):
            for i in range(count):
                i1 = (i + 1) % count
                quad = (rows[j][i], rows[j][i1], rows[j + 1][i1], rows[j + 1][i])
                uv = ((along[j], i * step), (along[j], (i + 1) * step), (along[j + 1], (i + 1) * step), (along[j + 1], i * step))
                if s == 1:  # inner surface faces the other way, on its own island
                    quad = quad[::-1]
                    uv = uv[::-1]
                face = bm.faces.new(quad)
                for loop, (u, v) in zip(face.loops, uv):
                    loop[layer].uv = (u + offset_u * s, v)
    hem_u = 2 * offset_u
    for j, w in ((0, 0.0), (len(prof) - 1, 0.05)):  # skirt hem and vent rim close the shell
        outer, inner = shells[0][j], shells[1][j]
        for i in range(count):
            i1 = (i + 1) % count
            quad = (outer[i], inner[i], inner[i1], outer[i1]) if j == 0 else (outer[i], outer[i1], inner[i1], inner[i])
            face = bm.faces.new(quad)
            for loop, (u, v) in zip(face.loops, ((0, i), (1, i), (1, i + 1), (0, i + 1))):
                loop[layer].uv = (hem_u + w + u * 0.03, v * step)
    canopy = mesh_object("PART_Canopy", bm, col, "ChuteCanopy", 70, (0.0, 0.0, CHUTE_SKIRT_Z))
    canopy["tsc_uv"] = "sweep"
    # Vent band and skirt band: reinforcing tapes, as on cargo canopies.
    vent_r, vent_z = prof[-1]
    lathe("ChuteVentBand", [(vent_r - 0.004, vent_z - 0.002), (vent_r + 0.015, vent_z + 0.004),
                            (vent_r + 0.06, vent_z - 0.012), (vent_r + 0.07, vent_z - 0.03)], col, "Webbing", 40, "Z",
          location=(0.0, 0.0, CHUTE_SKIRT_Z), caps=False)
    canopy = join([canopy, bpy.data.objects["ChuteVentBand"]], "PART_Canopy")
    canopy["tsc_uv"] = "sweep"
    anchor("Apex", (0.0, 0.0, CHUTE_SKIRT_Z + prof[-1][1]), col)
    anchor("Confluence", tuple(ring), col)
    return col


# --------------------------------------------------------------------------- bake

def ensure_single_uv(obj):
    me = obj.data
    while len(me.uv_layers) > 1:
        me.uv_layers.remove(me.uv_layers[-1])
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")


def bake_image(name, size, colour=False):
    img = bpy.data.images.new(name, size, size, alpha=True, float_buffer=True)
    img.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    return img


def route_emission(mat, socket_name):
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    out = nt.nodes["Material Output"]
    emit = nt.nodes.get("BakeEmit") or nt.nodes.new("ShaderNodeEmission")
    emit.name = "BakeEmit"
    for lnk in list(emit.inputs["Color"].links):
        nt.links.remove(lnk)
    src = bsdf.inputs[socket_name]
    if src.is_linked:
        nt.links.new(src.links[0].from_socket, emit.inputs["Color"])
    else:
        v = src.default_value
        emit.inputs["Color"].default_value = tuple(v) if hasattr(v, "__len__") else (v, v, v, 1.0)
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])


def restore_bsdf(mat):
    nt = mat.node_tree
    nt.links.new(nt.nodes["Principled BSDF"].outputs["BSDF"], nt.nodes["Material Output"].inputs["Surface"])


def pixels(img):
    a = np.empty(img.size[0] * img.size[1] * 4, np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(img.size[1], img.size[0], 4)


def downsample(arr, factor):
    """Box-filter an (h, w, c) array by an integer factor."""
    if factor <= 1:
        return arr
    h, w, c = arr.shape
    return arr.reshape(h // factor, factor, w // factor, factor, c).mean(axis=(1, 3))


def write_image(name, arr, path, fmt, colour, alpha=True, quality=90):
    """Save 8-bit: colour data converted linear -> sRGB here, data maps stored as they are."""
    data = np.clip(np.asarray(arr, np.float32), 0.0, 1.0)
    if colour:
        rgb = data[..., :3]
        data = data.copy()
        data[..., :3] = np.where(rgb <= 0.0031308, rgb * 12.92, 1.055 * np.power(rgb, 1 / 2.4) - 0.055)
    h, w = data.shape[:2]
    img = bpy.data.images.new(name, w, h, alpha=alpha, float_buffer=False)
    img.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    img.pixels.foreach_set(np.ascontiguousarray(data, np.float32).ravel())
    img.filepath_raw = str(path)
    img.file_format = fmt
    if fmt == "JPEG":
        img.save(quality=quality)
    else:
        img.save()
    return path


def bake_atlas(asset_name, col):
    """Unwrap all meshes of the asset into one atlas, bake and write its texture set."""
    size, ao_distance, normal_fraction = ATLAS[asset_name]
    if FAST:
        size //= 2
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.seed = 1945
    scene.render.bake.margin = max(4, size // 128)
    scene.render.bake.margin_type = "EXTEND"
    scene.world.light_settings.distance = ao_distance
    objs = [o for o in col.objects if o.type == "MESH"]
    for o in objs:
        ensure_single_uv(o)

    def edit(selection):
        bpy.ops.object.select_all(action="DESELECT")
        for o in selection:
            o.select_set(True)
        bpy.context.view_layer.objects.active = selection[0]
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.select_all(action="SELECT")

    projected = [o for o in objs if o.get("tsc_uv") != "sweep"]
    if projected:  # sweeps (straps, tubes, loops) keep their unrolled UVs
        edit(projected)
        bpy.ops.uv.smart_project(angle_limit=math.radians(58), island_margin=0.003, area_weight=0.0,
                                 correct_aspect=True, scale_to_bounds=False)
        bpy.ops.object.mode_set(mode="OBJECT")
    edit(objs)
    bpy.ops.uv.average_islands_scale()
    bpy.ops.object.mode_set(mode="OBJECT")
    for o in objs:  # parts carrying small lettering get a higher texel density ("tsc_texel")
        k = float(o.get("tsc_texel", 1.0))
        if k != 1.0:
            for loop_uv in o.data.uv_layers.active.data:
                loop_uv.uv = loop_uv.uv * k
    edit(objs)
    # Right-angle turns only: free rotation tips long strips diagonally and wastes the corners.
    bpy.ops.uv.pack_islands(rotate=True, rotate_method="CARDINAL", margin_method="FRACTION",
                            margin=ATLAS_GAP_PIXELS / size)
    bpy.ops.object.mode_set(mode="OBJECT")
    mats = sorted({m for o in objs for m in o.data.materials if m}, key=lambda m: m.name)
    images = {k: bake_image(f"{asset_name}_{k}", size, colour=(k == "color")) for k in ("color", "rough", "metal", "normal", "ao")}

    def target(img):
        for m in mats:
            node = m.node_tree.nodes.get("BakeTarget") or m.node_tree.nodes.new("ShaderNodeTexImage")
            node.name = "BakeTarget"
            node.image = img
            m.node_tree.nodes.active = node

    if asset_name == "Kit":
        kit_bake_pose(col, True)
    for key, socket in (("color", "Base Color"), ("rough", "Roughness"), ("metal", "Metallic")):
        for m in mats:
            route_emission(m, socket)
        target(images[key])
        scene.cycles.samples = 4 if FAST else 8
        bpy.ops.object.bake(type="EMIT", margin=scene.render.bake.margin, use_clear=True)
    for m in mats:
        restore_bsdf(m)
    target(images["normal"])
    scene.cycles.samples = 4 if FAST else 8
    bpy.ops.object.bake(type="NORMAL", normal_space="TANGENT", margin=scene.render.bake.margin, use_clear=True)
    target(images["ao"])
    scene.cycles.samples = 16 if FAST else 64
    bpy.ops.object.bake(type="AO", margin=scene.render.bake.margin, use_clear=True)
    if asset_name == "Kit":
        kit_bake_pose(col, False)

    colour = pixels(images["color"])[..., :3]
    ao = pixels(images["ao"])[..., :1]
    weight = AO_WEIGHT.get(asset_name, 0.70)
    albedo = colour * (1.0 - weight + weight * ao)  # occlusion baked into the albedo, as Tarkov props do
    rough = pixels(images["rough"])[..., 0]
    metal = pixels(images["metal"])[..., 0]
    mask = np.zeros(rough.shape + (4,), np.float32)
    mask[..., 0] = np.clip(metal, 0, 1)
    mask[..., 3] = np.clip(1.0 - rough, 0, 1)
    normal = pixels(images["normal"]).copy()
    normal[..., 3] = 1.0
    factor = int(round(1.0 / normal_fraction))
    if factor > 1:
        normal = downsample(normal, factor)
        xyz = normal[..., :3] * 2.0 - 1.0
        xyz /= np.maximum(np.linalg.norm(xyz, axis=-1, keepdims=True), 1e-6)
        normal[..., :3] = xyz * 0.5 + 0.5
    mask = downsample(mask, 2)
    tex_dir = OUT / "textures"
    tex_dir.mkdir(parents=True, exist_ok=True)
    stem = f"fulton_{asset_name.lower()}"
    files = {
        "texture": write_image(f"{stem}_albedo", np.dstack([albedo, np.ones(rough.shape)]), tex_dir / f"{stem}_albedo.jpg",
                               "JPEG", True).name,
        "normal": write_image(f"{stem}_normal", normal, tex_dir / f"{stem}_normal.png", "PNG", False, alpha=False).name,
        "metallicGloss": write_image(f"{stem}_mask", mask, tex_dir / f"{stem}_mask.png", "PNG", False).name,
    }
    files["smoothness"] = round(float(np.mean(mask[..., 3])), 3)
    files["metallic"] = round(float(np.mean(mask[..., 0])), 3)
    apply_atlas_material(asset_name, objs, tex_dir, files)
    return files


def apply_atlas_material(asset_name, objs, tex_dir, files):
    """Swap the procedural materials for the baked texture set (for the .blend and FBX)."""
    mat = bpy.data.materials.new(f"{asset_name}Atlas")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    albedo = nt.nodes.new("ShaderNodeTexImage")
    albedo.image = bpy.data.images.load(str(tex_dir / files["texture"]))
    nt.links.new(albedo.outputs["Color"], bsdf.inputs["Base Color"])
    normal_tex = nt.nodes.new("ShaderNodeTexImage")
    normal_tex.image = bpy.data.images.load(str(tex_dir / files["normal"]))
    normal_tex.image.colorspace_settings.name = "Non-Color"
    normal_map = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(normal_tex.outputs["Color"], normal_map.inputs["Color"])
    nt.links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])
    mask_tex = nt.nodes.new("ShaderNodeTexImage")
    mask_tex.image = bpy.data.images.load(str(tex_dir / files["metallicGloss"]))
    mask_tex.image.colorspace_settings.name = "Non-Color"
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(mask_tex.outputs["Color"], sep.inputs["Color"])
    nt.links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
    inv = nt.nodes.new("ShaderNodeMath")
    inv.operation = "SUBTRACT"
    inv.inputs[0].default_value = 1.0
    nt.links.new(mask_tex.outputs["Alpha"], inv.inputs[1])
    nt.links.new(inv.outputs[0], bsdf.inputs["Roughness"])
    for o in objs:
        o.data.materials.clear()
        o.data.materials.append(mat)


# --------------------------------------------------------------------------- export

B2U = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))


def to_unity_vec(v):
    return [round(v.x, 6), round(v.z, 6), round(v.y, 6)]


def to_unity_quat(mat3):
    m = B2U.to_3x3() @ mat3 @ B2U.to_3x3()
    q = m.to_quaternion()
    return [round(q.x, 6), round(q.y, 6), round(q.z, 6), round(q.w, 6)]


def mesh_payload(objects, pivot_world):
    """Merge objects into one Unity-space mesh (one submesh per material), sharing
    identical vertices."""
    inv = pivot_world.inverted()
    deps = bpy.context.evaluated_depsgraph_get()
    buckets = {}
    for obj in objects:
        ev = obj.evaluated_get(deps)
        me = ev.to_mesh()
        me.calc_loop_triangles()
        uv_layer = me.uv_layers.active.data if me.uv_layers else None
        to_local = inv @ obj.matrix_world
        normal_mat = to_local.to_3x3().inverted().transposed()
        mats = [m.name for m in obj.data.materials if m] or ["Missing"]
        for tri in me.loop_triangles:
            mname = mats[min(tri.material_index, len(mats) - 1)]
            corner = []
            for li in tri.loops:
                loop = me.loops[li]
                p = to_local @ me.vertices[loop.vertex_index].co
                n = (normal_mat @ (loop.normal if tri.use_smooth else tri.normal)).normalized()
                u, v = uv_layer[li].uv if uv_layer else (0.0, 0.0)
                corner.append((tuple(to_unity_vec(p)), tuple(to_unity_vec(n)), (round(u, 5), round(v, 5))))
            # Reverse the winding to undo the mirror of the axis swap (see Conventions).
            buckets.setdefault(mname, []).append([corner[0], corner[2], corner[1]])
        ev.to_mesh_clear()
    positions, normals, uvs, indices, submeshes = [], [], [], [], []
    lookup = {}
    for mname, tris in buckets.items():
        start = len(indices)
        for corner in tris:
            for key in corner:
                if key not in lookup:
                    lookup[key] = len(positions)
                    positions.append(key[0])
                    normals.append(key[1])
                    uvs.append(key[2])
                indices.append(lookup[key])
        submeshes.append({"material": mname, "offset": start, "count": len(indices) - start})
    flat = lambda rows: [c for row in rows for c in row]
    return {
        "vertexCount": len(positions),
        "positions": flat(positions),
        "normals": flat(normals),
        "uv": flat(uvs),
        "indices": indices,
        "submeshes": submeshes,
    }


def export_asset(name, col):
    # matrix_world of freshly placed empties is stale until the view layer
    # updates; without this the balloon and harness anchors exported at 0,0,0.
    bpy.context.view_layer.update()
    root = Matrix.Identity(4)
    parts, anchors, body = [], {}, []
    for obj in col.objects:
        if obj.type == "EMPTY" and obj.name.startswith("ANCHOR_"):
            anchors[obj.name[len("ANCHOR_"):]] = {
                "position": to_unity_vec(obj.matrix_world.translation),
                "rotation": to_unity_quat(obj.matrix_world.to_3x3().normalized()),
            }
        elif obj.type == "MESH":
            if obj.name.startswith("PART_"):
                parts.append({
                    "name": obj.name[len("PART_"):],
                    "position": to_unity_vec(obj.matrix_world.translation),
                    "rotation": to_unity_quat(obj.matrix_world.to_3x3().normalized()),
                    "mesh": mesh_payload([obj], obj.matrix_world),
                })
            else:
                body.append(obj)
    parts.sort(key=lambda p: p["name"])
    parts.insert(0, {"name": "Body", "position": [0, 0, 0], "rotation": [0, 0, 0, 1], "mesh": mesh_payload(body, root)})
    tri_count = sum(len(p["mesh"]["indices"]) // 3 for p in parts)
    return {"name": name, "parts": parts, "anchors": anchors, "triangles": tri_count}


def export_fbx(col, path):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in col.objects:
        if obj.type == "MESH" or obj.name.startswith("ANCHOR_"):
            obj.select_set(True)
    # Checked in the Unity editor (6000.5.3f1, extras/fulton-assets/unity-check):
    # Unity converts the axis system declared in the FBX GlobalSettings, so
    # axis_forward alone does not change what the editor shows; a plain export
    # imports as Unity (x, y, z) = Blender (-x, z, -y), facing backwards. The
    # asset forward is Blender +Y, so it is turned 180 degrees about Z for the
    # export only. Unity then sees Unity (x, y, z) = Blender (x, z, y), the same
    # mapping as the runtime payload, at 1:1 scale with an identity root.
    roots = [obj for obj in col.objects if obj.parent is None]
    saved = {obj: obj.matrix_world.copy() for obj in roots}
    turn = Matrix.Rotation(math.pi, 4, "Z")
    for obj in roots:
        obj.matrix_world = turn @ saved[obj]
    bpy.context.view_layer.update()
    try:
        bpy.ops.export_scene.fbx(
            filepath=str(path), use_selection=True, apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
            axis_forward="-Z", axis_up="Y", bake_space_transform=True, object_types={"MESH", "EMPTY"},
            mesh_smooth_type="FACE", use_mesh_modifiers=True, add_leaf_bones=False, path_mode="COPY", embed_textures=False)
    finally:
        for obj in roots:
            obj.matrix_world = saved[obj]
        bpy.context.view_layer.update()


def save_blend(path):
    """Save with image paths relative to the .blend, so the folder can be moved as a whole."""
    bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True)
    bpy.ops.file.make_paths_relative()
    bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True, copy=False)


BUILDERS = {
    "Kit": build_kit,
    "Balloon": build_balloon,
    "Harness": build_harness,
    "Yoke": build_yoke,
    "Chute": build_chute,
}


def main():
    for sub in ("blend", "fbx", "runtime", "textures"):
        (OUT / sub).mkdir(parents=True, exist_ok=True)
    payload = {"schema": PAYLOAD_SCHEMA, "root": "TSC_FULTON_PROPS", "generator": f"Blender {bpy.app.version_string}",
               "materials": {}, "assets": {}}
    summary = {}
    for name, builder in BUILDERS.items():
        if ONLY and name != ONLY:
            continue
        reset_scene()
        col = collection(f"Fulton{name}")
        builder(col)
        save_blend(OUT / "blend" / f"Fulton_{name}_source.blend")
        files = bake_atlas(name, col)
        payload["materials"][f"{name}Atlas"] = {
            "texture": files["texture"], "normal": files["normal"], "metallicGloss": files["metallicGloss"],
            "tint": [1.0, 1.0, 1.0, 1.0], "smoothness": files["smoothness"], "metallic": files["metallic"],
        }
        asset = export_asset(name, col)
        payload["assets"][name] = asset
        summary[name] = {"triangles": asset["triangles"], "anchors": list(asset["anchors"].keys()),
                         "parts": [p["name"] for p in asset["parts"]],
                         "vertices": sum(p["mesh"]["vertexCount"] for p in asset["parts"])}
        save_blend(OUT / "blend" / f"Fulton_{name}.blend")
        export_fbx(col, OUT / "fbx" / f"Fulton_{name}.fbx")
        print(f"FULTON_ASSET_DONE {name} {json.dumps(summary[name])}")
    out = OUT / "runtime" / (f"fulton_props.{ONLY}.json" if ONLY else "fulton_props.json")
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, separators=(",", ":"))
    with open(OUT / "runtime" / "fulton_props.summary.json", "w", encoding="utf-8") as fh:
        json.dump(summary, fh, indent=2)
    print("FULTON_ASSETS_OK", json.dumps(summary))


if __name__ == "__main__":  # build_neptune.py imports the helpers without building
    main()
