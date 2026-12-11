"""Turns gear exported as GLB (AssetRipper-style: skin weights but no bone list) into the .npz the
preview skins, for the development preview only.

Skinned gear (a plate carrier, a rig): each joint index is matched to the EFT bone its vertices sit
around in the bind pose (skeleton.json), among the torso bones. Rigid gear (a helmet): carried by
the head bone, its origin at the head and lifted until its liner clears the head's top.

    python gear_from_glb.py skinned <in.glb> <out.npz> <skeleton.json>
    python gear_from_glb.py helmet <in.glb> <out.npz> <skeleton.json> <head.npz>
"""
import sys, json, numpy as np
from glbread import load

# EFT's tops skin to these (never to Ribcage), so gear does too.
TORSO = ['Pelvis', 'Spine1', 'Spine2', 'Spine3', 'Neck', 'LCollarbone', 'RCollarbone', 'LUpperarm', 'RUpperarm']


def qmat(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def skeleton(path):
    recs = json.load(open(path))
    cache = {}

    def world(pid):
        pid = str(pid)
        if pid in cache:
            return cache[pid]
        r = recs[pid]
        m = np.eye(4); m[:3, :3] = qmat(r['rot']); m[:3, 3] = r['pos']
        if r['parent'] and str(r['parent']) in recs:
            m = world(r['parent']) @ m
        cache[pid] = m
        return m
    byname = {r['name']: pid for pid, r in recs.items()}
    children = {}
    for pid, r in recs.items():
        children.setdefault(str(r['parent']), []).append(pid)
    return recs, byname, children, world


def to_unity(P):
    """GLB (right-handed, the mesh's Z-up space) to Unity's world in the bind pose (as the bundles' bindposes give)."""
    return np.stack([-P[:, 0], P[:, 2] - 0.027, -P[:, 1] + 0.001], 1)


def segdist(p, a, b):
    ab = b - a; L = ab @ ab
    t = 0 if L < 1e-12 else np.clip(((p - a) @ ab) / L, 0, 1)
    return np.linalg.norm(p - (a + t * ab))


def skinned(glb, out, skel):
    from scipy.optimize import linear_sum_assignment
    recs, byname, children, world = skeleton(skel)
    j, prims = load(glb)
    P = np.concatenate([p['POSITION'] for p in prims]); J = np.concatenate([p['JOINTS_0'] for p in prims])
    W = np.concatenate([p['WEIGHTS_0'] for p in prims]); N = np.concatenate([p['NORMAL'] for p in prims])
    UV = np.concatenate([p['TEXCOORD_0'] for p in prims])
    T, off = [], 0
    for p in prims:
        T.append(p['indices'].reshape(-1, 3)[:, ::-1] + off)  # back to Unity's winding
        off += len(p['POSITION'])
    U = to_unity(P); NU = np.stack([-N[:, 0], N[:, 2], -N[:, 1]], 1)
    names = ['Base Human' + n for n in TORSO]
    segs = {}
    for n in names:
        a = world(byname[n])[:3, 3]
        kids = [recs[c]['name'] for c in children.get(byname[n], []) if recs[c]['name'].startswith('Base Human')]
        segs[n] = (a, [world(byname[k])[:3, 3] for k in kids] or [a])
    joints = sorted(set(J[W > 0].tolist()))
    cost = np.zeros((len(joints), len(names)))
    for ji, jt in enumerate(joints):
        w = np.where(J == jt, W, 0).sum(1)
        sel = w > 0.5
        if sel.sum() < 3:
            sel = w > 0
        pts = U[sel][::max(1, sel.sum() // 80)]
        for bi, n in enumerate(names):
            a, ends = segs[n]
            cost[ji, bi] = np.mean([min(segdist(p, a, e) for e in ends) for p in pts])
    r, c = linear_sum_assignment(cost)
    mapping = {joints[i]: names[k] for i, k in zip(r, c)}
    bones = sorted(set(mapping.values()), key=names.index)
    print('joint map', {int(k): v for k, v in mapping.items()})
    BI = np.zeros_like(J, dtype=np.int32)
    for jt, n in mapping.items():
        BI[J == jt] = bones.index(n)
    # Bindposes: the bind world of each bone, inverted (the mesh is already in the bind world).
    BP = np.array([np.linalg.inv(world(byname[n])) for n in bones], np.float32)
    np.savez_compressed(out, V=U.astype(np.float32), N=NU.astype(np.float32), UV=UV.astype(np.float32), BI=BI, BW=W.astype(np.float32),
                        BP=BP, T=np.concatenate(T).astype(np.int32), S=np.array([len(t) for t in T], np.int32), bones=np.array(['/' + b for b in bones]),
                        world=np.array(1))


def helmet(glb, out, skel, head_npz):
    recs, byname, children, world = skeleton(skel)
    j, prims = load(glb)
    P = np.concatenate([p['POSITION'] for p in prims]); N = np.concatenate([p['NORMAL'] for p in prims])
    UV = np.concatenate([p['TEXCOORD_0'] for p in prims])
    T, off = [], 0
    for p in prims:
        T.append(p['indices'].reshape(-1, 3)[:, ::-1] + off)
        off += len(p['POSITION'])
    local = np.stack([-P[:, 0], P[:, 2], -P[:, 1]], 1)
    head = world(byname['Base HumanHead'])[:3, 3]
    U = local + head
    hd = np.load(head_npz)
    hv = hd['V']; hv = np.stack([hv[:, 0], hv[:, 2] - 0.027, -hv[:, 1] + 0.001], 1)
    top = hv[:, 1].max()
    # The liner over the crown: the lowest helmet point above the head's middle, high up.
    centre = (np.abs(U[:, 0] - head[0]) < 0.03) & (np.abs(U[:, 2] - (head[2] + 0.02)) < 0.04) & (U[:, 1] > head[1] + 0.08)
    liner = U[centre, 1].min() if centre.any() else U[:, 1].max() - 0.02
    lift = max(0.0, top + 0.012 - liner)
    U[:, 1] += lift
    print(f'helmet lifted {lift:.3f} m (head top {top:.3f}, liner {liner:.3f})')
    NU = np.stack([-N[:, 0], N[:, 2], -N[:, 1]], 1)
    BI = np.zeros((len(U), 4), np.int32); BW = np.zeros((len(U), 4), np.float32); BW[:, 0] = 1
    BP = np.array([np.linalg.inv(world(byname['Base HumanHead']))], np.float32)
    np.savez_compressed(out, V=U.astype(np.float32), N=NU.astype(np.float32), UV=UV.astype(np.float32), BI=BI, BW=BW, BP=BP,
                        T=np.concatenate(T).astype(np.int32), S=np.array([len(t) for t in T], np.int32), bones=np.array(['/Base HumanHead']),
                        world=np.array(1))


if __name__ == '__main__':
    kind = sys.argv[1]
    if kind == 'skinned':
        skinned(sys.argv[2], sys.argv[3], sys.argv[4])
    else:
        helmet(sys.argv[2], sys.argv[3], sys.argv[4], sys.argv[5])
