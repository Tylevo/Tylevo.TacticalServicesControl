"""The torso and its gear as points in the harness's frame (Unity axes, origin Spine3, the bind
pose's body frame), for plan-export --fit-points: the preview fits the harness over the outfit as
FultonHarnessFit does in game (where the plugin measures the skinned meshes themselves).

    python gear_points.py <skeleton.json> <out.json> <mesh.npz> [<mesh.npz> ...] [--chest <chest.json>]

--chest also writes the upper chest's points (above the belt, in front; not the neck's, which turns with
the head) for plan-export --chest-points: looking down, the head stops where the face would meet them, as
FultonHarnessProp.Fit measures them in game for FultonBodySolver's chin stop.
"""
import json, sys
import numpy as np

# Only the torso is measured (FultonHarnessProp.Fit does the same): the arms, wherever they are, are not the chest.
TORSO = {'Base HumanPelvis', 'Base HumanSpine1', 'Base HumanSpine2', 'Base HumanSpine3', 'Base HumanRibcage', 'Base HumanNeck',
         'Base HumanLCollarbone', 'Base HumanRCollarbone'}


def qmat(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def is_upper_chest(p):
    """FultonHarnessProp.IsUpperChest: above the belt's bottom, below the top of the head, in front."""
    return (p[:, 1] > -0.05) & (p[:, 1] < 0.35) & (p[:, 2] > -0.02)


def main(skel_path, out, meshes, chest_out=None):
    recs = json.load(open(skel_path))
    by_name = {r['name']: pid for pid, r in recs.items()}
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
    spine3 = world(by_name['Base HumanSpine3'])[:3, 3]
    points = []
    chest = []
    for path in meshes:
        d = np.load(path)
        V = np.concatenate([d['V'], np.ones((len(d['V']), 1), np.float32)], 1)
        bones = [str(b).split('/')[-1] for b in d['bones']]
        m = np.array([world(by_name[b]) for b in bones]) @ d['BP']
        posed = np.zeros((len(V), 4))
        for j in range(4):
            w = d['BW'][:, j]
            posed += w[:, None] * np.einsum('nij,nj->ni', m[d['BI'][:, j]], V)
        p = posed[:, :3] - spine3
        dominant = d['BI'][np.arange(len(V)), d['BW'].argmax(1)]
        keep = np.array([bones[i] in TORSO for i in dominant])
        neck = np.array([bones[i] == 'Base HumanNeck' for i in dominant])
        upper = p[keep & ~neck]
        chest.append(upper[is_upper_chest(upper)])
        p = p[keep]
        points.append(p[::2])
        print(path, len(p), 'z range', p[:, 2].min().round(3), p[:, 2].max().round(3))
    pts = np.concatenate(points)
    json.dump([[round(float(a), 4) for a in row] for row in pts], open(out, 'w'))
    if chest_out:
        c = np.concatenate(chest)
        # FultonHarnessProp keeps at most 800, evenly through them.
        if len(c) > 800:
            c = c[(np.arange(800) * len(c)) // 800]
        json.dump([[round(float(a), 4) for a in row] for row in c], open(chest_out, 'w'))
        print('upper chest', len(c), 'points')


if __name__ == '__main__':
    args = sys.argv[1:]
    chest_path = None
    if '--chest' in args:
        i = args.index('--chest')
        chest_path = args[i + 1]
        del args[i:i + 2]
    main(args[0], args[1], args[2:], chest_path)
