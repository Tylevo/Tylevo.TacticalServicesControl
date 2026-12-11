"""Make the TSC arm tablet's strap files from the original CGTrader model ("Military wrist tablet" by cgtdg).

Usage: python -I make_tscstraps.py <Obj.obj> <PBR folder> <EXO-7 *.exotablet.bin> <output folder>

The straps ("Helper" in the OBJ) go into the same tablet space as uplink_tablet.bin (see make_tsctab.py):
metres, real size, +X the picture's long side (key pad end), +Y its short side, +Z into the device,
origin the picture's centre on the glass. The script finds EXO-7's own placement of the OBJ from the device
(the two device meshes have the same texture coordinates), so the straps sit on the device exactly as in the model.

uplink_straps.bin ("TSCSTR1", raw deflate), little endian:
  8 bytes  "TSCSTR1\\0"
  u32 vertex count, u32 index count
  per vertex: position xyz, normal xyz, uv (8 floats)
  indices: u32
  bounds: min xyz, max xyz

The four textures (1024 x 1024) follow the device's layout: albedo (gloss goes into its alpha in the plugin),
gloss, normal (DirectX, as the device's), specular.
"""
import os, struct, sys, zlib
import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import exotab

EXO_SCALE = 1.2
SIZE = 1024


def read_obj(path):
    pos, uv, nrm, groups, cur = [], [], [], {}, None
    with open(path, 'r', errors='replace') as f:
        for line in f:
            if line.startswith('v '):
                pos.append([float(t) for t in line.split()[1:4]])
            elif line.startswith('vt '):
                uv.append([float(t) for t in line.split()[1:3]])
            elif line.startswith('vn '):
                nrm.append([float(t) for t in line.split()[1:4]])
            elif line.startswith('g '):
                cur = line.split(None, 1)[1].strip()
                groups.setdefault(cur, [])
            elif line.startswith('f '):
                c = []
                for tok in line.split()[1:]:
                    p = tok.split('/')
                    c.append((int(p[0]) - 1, int(p[1]) - 1, int(p[2]) - 1))
                for k in range(1, len(c) - 1):
                    groups[cur].append((c[0], c[k], c[k + 1]))
    return np.array(pos), np.array(uv), np.array(nrm), {g: np.array(t) for g, t in groups.items() if t}


def exo_placement(pos, uv, device, exo):
    """The affine map from OBJ units to EXO-7's forearm space, found from the device's shared uvs."""
    def key(a):
        return int(round(float(a[0]) * 20000)), int(round(float(a[1]) * 20000))
    corner = {}
    for tri in device:
        for vi, ti, ni in tri:
            corner.setdefault(key(uv[ti]), set()).add(vi)
    used = np.unique(exo['parts'][0])
    ek = {}
    for i in used:
        ek.setdefault(key(exo['uv'][i]), []).append(i)
    pairs = [(next(iter(v)), ek[k][0]) for k, v in corner.items() if len(v) == 1 and len(ek.get(k, [])) == 1]
    if len(pairs) < 1000:
        raise SystemExit(f'only {len(pairs)} device corners matched EXO-7\'s device')
    A = pos[[p[0] for p in pairs]]
    B = exo['pos'][[p[1] for p in pairs]].astype(np.float64)
    X = np.hstack([A, np.ones((len(A), 1))])
    sol = np.linalg.lstsq(X, B, rcond=None)[0]
    err = np.linalg.norm(X @ sol - B, axis=1)
    if err.max() > 1e-5:
        raise SystemExit(f'EXO-7\'s placement does not fit the OBJ device (largest miss {err.max() * 1000:.3f} mm)')
    return sol[:3], sol[3]


def strap_mesh(obj, pbr_unused, exo_path):
    pos, uv, nrm, groups = read_obj(obj)
    exo = exotab.read(exo_path)
    M, c = exo_placement(pos, uv, groups['Device'], exo)
    fr = exo['frame']
    R = np.array([fr['right'], fr['up'], -fr['normal']], dtype=np.float64)
    lin = R @ M.T                                   # OBJ direction -> tablet direction (times the scale)
    scale = np.cbrt(abs(np.linalg.det(lin)))
    mirror = np.linalg.det(lin) < 0
    helper = groups['Helper']
    corners = helper.reshape(-1, 3)
    uniq, inv = np.unique(corners, axis=0, return_inverse=True)
    p = ((pos[uniq[:, 0]] @ M + c - fr['centre']) @ R.T) / EXO_SCALE
    n = nrm[uniq[:, 2]] @ (lin / scale).T
    n /= np.linalg.norm(n, axis=1, keepdims=True)
    t = uv[uniq[:, 1]]
    idx = inv.reshape(-1, 3)
    if mirror:
        idx = idx[:, [0, 2, 1]]                     # a mirror turns the corners round: turn them back
    face = np.cross(p[idx[:, 1]] - p[idx[:, 0]], p[idx[:, 2]] - p[idx[:, 0]])
    agree = np.einsum('ij,ij->i', face, n[idx].sum(1)) > 0
    if agree.mean() < 0.98:
        raise SystemExit(f'only {agree.mean():.1%} of the strap triangles face their normals')
    return p, n, t, idx.reshape(-1), dict(mirror=bool(mirror), scale_m_per_unit=scale / EXO_SCALE, agree=float(agree.mean()))


def write_straps(path, p, n, t, idx):
    out = bytearray(b'TSCSTR1\0')
    out += struct.pack('<II', len(p), len(idx))
    out += np.hstack([p, n, t]).astype('<f4').tobytes()
    out += idx.astype('<u4').tobytes()
    out += np.concatenate([p.min(0), p.max(0)]).astype('<f4').tobytes()
    comp = zlib.compressobj(9, zlib.DEFLATED, -15)
    data = comp.compress(bytes(out)) + comp.flush()
    with open(path, 'wb') as f:
        f.write(data)
    return len(data)


def load(path, mode, size=SIZE):
    return np.asarray(Image.open(path).convert(mode).resize((size, size), Image.LANCZOS)).astype(np.float64) / 255.0


def save(arr, path, mode):
    img = Image.fromarray(np.clip(np.round(arr * 255.0), 0, 255).astype(np.uint8), mode)
    options = dict(quality=92, optimize=True)
    if mode == 'RGB':
        options['subsampling'] = 0
    img.save(path, **options)


def strap_textures(pbr, out):
    """The device's look (its EXO-7 textures), carried over to the straps' PBR maps."""
    base = load(os.path.join(pbr, 'Helper_Base_Color.jpg'), 'RGB')
    ao = load(os.path.join(pbr, 'Helper_Mixed_AO.jpg'), 'L')[..., None]
    rough = load(os.path.join(pbr, 'Helper_Roughness.jpg'), 'L')
    metal = load(os.path.join(pbr, 'Helper_Metallic.jpg'), 'L')[..., None]
    grey = base.mean(-1, keepdims=True)
    colour = (grey + (base - grey) * 0.7) * (0.4 + 0.6 * ao) * 0.64          # less colour, darker, occlusion mixed in
    save(colour, os.path.join(out, 'uplink_straps_albedo.jpg'), 'RGB')
    save(np.clip((1.0 - rough) * 0.6, 0, 1), os.path.join(out, 'uplink_straps_gloss.jpg'), 'L')
    spec = (0.04 + (base - 0.04) * metal) * (0.4 + 0.6 * ao) * 1.6
    save(np.clip(spec, 0, 1), os.path.join(out, 'uplink_straps_spec.jpg'), 'RGB')
    big = np.asarray(Image.open(os.path.join(pbr, 'Helper_Normal.jpg')).convert('RGB')).astype(np.float64) / 255.0 * 2 - 1
    f = big.shape[0] // SIZE
    small = big[:SIZE * f, :SIZE * f].reshape(SIZE, f, SIZE, f, 3).mean(axis=(1, 3))
    small /= np.maximum(np.linalg.norm(small, axis=2, keepdims=True), 1e-6)
    save((small + 1) * 0.5, os.path.join(out, 'uplink_straps_normal.jpg'), 'RGB')


def main(obj, pbr, exo_path, out):
    os.makedirs(out, exist_ok=True)
    p, n, t, idx, info = strap_mesh(obj, pbr, exo_path)
    packed = write_straps(os.path.join(out, 'uplink_straps.bin'), p, n, t, idx)
    print(f'straps: {len(p)} vertices, {len(idx) // 3} triangles, {packed} bytes packed; {info}')
    print('bounds (mm):', np.round(p.min(0) * 1000, 2), np.round(p.max(0) * 1000, 2))
    strap_textures(pbr, out)
    for name in ('albedo', 'gloss', 'normal', 'spec'):
        f = os.path.join(out, f'uplink_straps_{name}.jpg')
        print(f'{os.path.basename(f)}: {os.path.getsize(f)} bytes')


if __name__ == '__main__':
    if len(sys.argv) != 5:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])
