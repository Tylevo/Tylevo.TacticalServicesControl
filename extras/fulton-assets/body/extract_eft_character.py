"""Extracts EFT's skinned character meshes (LOD0) from bundles of your own install, for the
development preview only (preview_body.py). Read-only: point it at copies of the bundles; nothing it
writes is part of the mod or the repository.

Writes one .npz per mesh: positions, normals, uvs, triangles, bone indices and weights, bindposes,
and the bone paths from EFT's Skin component (the order of the mesh's bone indices), plus
meshes.json. Textures are written as PNG with --textures.

    python -I extract_eft_character.py <out dir> usec_body.bundle usec_feet.bundle usec_head_1.bundle [--textures]
"""
import sys, json, os, numpy as np, UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

def extract(bundle, outdir, lod='lod0'):
    env = UnityPy.load(bundle)
    objs = {o.path_id: o for o in env.objects}
    out = []
    for o in env.objects:
        if o.type.name != 'MonoBehaviour':
            continue
        try:
            mb = o.read()
            cls = mb.m_Script.read().m_ClassName
        except Exception:
            continue
        if cls not in ('Skin', 'HeadSkin', 'TorsoSkin'):
            continue
        tt = o.read_typetree()
        if '_bonePaths' not in tt:
            print('  no bone paths on', cls, list(tt.keys())); continue
        smr = objs[tt['_skinnedMeshRenderer']['m_PathID']].read_typetree()
        mesh_obj = objs[smr['m_Mesh']['m_PathID']]
        mesh = mesh_obj.read()
        name = mesh.m_Name
        if lod not in name.lower():
            continue
        h = MeshHandler(mesh); h.process()
        V = np.array(h.m_Vertices, np.float32)
        N = np.array(h.m_Normals, np.float32) if h.m_Normals else np.zeros_like(V)
        UV = np.array(h.m_UV0, np.float32) if h.m_UV0 else np.zeros((len(V), 2), np.float32)
        BI = np.array(h.m_BoneIndices, np.int32)
        BW = np.array(h.m_BoneWeights, np.float32)
        tris = h.get_triangles()
        subs = [np.array(t, np.int32).reshape(-1, 3) for t in tris]
        bp = np.array([[getattr(m, f'e{r}{c}') for r in range(4) for c in range(4)] for m in mesh.m_BindPose], np.float32).reshape(-1, 4, 4) if hasattr(mesh.m_BindPose[0], 'e00') else np.array(mesh.m_BindPose, np.float32).reshape(-1, 4, 4)
        mats = [m['m_PathID'] for m in smr['m_Materials']]
        rec = dict(name=name, skin=cls, bones=tt['_bonePaths'], root=tt.get('_rootBonePath'), verts=len(V),
                   submeshes=[len(s) for s in subs], bindposes=len(bp), materials=mats)
        np.savez_compressed(os.path.join(outdir, name + '.npz'), V=V, N=N, UV=UV, BI=BI, BW=BW, BP=bp,
                            T=np.concatenate(subs) if subs else np.zeros((0, 3), np.int32),
                            S=np.array([len(s) for s in subs], np.int32), bones=np.array(tt['_bonePaths']))
        out.append(rec)
        print(' ', json.dumps(rec)[:400])
    return out

def textures(bundle, outdir):
    env = UnityPy.load(bundle)
    for o in env.objects:
        if o.type.name == 'Texture2D':
            t = o.read()
            t.image.save(os.path.join(outdir, t.m_Name + '.png'))
            print('  texture', t.m_Name)


if __name__ == '__main__':
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    outdir = args[0]; os.makedirs(outdir, exist_ok=True)
    allrec = {}
    for b in args[1:]:
        print(b)
        allrec[os.path.basename(b)] = extract(b, outdir)
        if '--textures' in sys.argv:
            textures(b, outdir)
    json.dump(allrec, open(os.path.join(outdir, 'meshes.json'), 'w'), indent=1)
