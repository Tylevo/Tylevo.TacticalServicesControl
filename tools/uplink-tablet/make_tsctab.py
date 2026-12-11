"""Make the TSC Uplink tablet files from the EXO-7 wrist tablet.

Usage: python -I make_tsctab.py <folder with the EXO-7 files> <output folder>

The input folder holds the five EXO-7 plugin resources (Tylevo.HeliCrash.ArmGunTest):
  *.exotablet.bin, *.tablet_device_albedo.jpg, *.tablet_device_gloss.jpg,
  *.tablet_device_normal.jpg, *.tablet_device_spec.jpg

Only the device (the file's part 0) is kept: no armored housing, no straps.

uplink_tablet.bin ("TSCTAB1", raw deflate) is in tablet space, metres, real size
(the EXO-7 file is 1.2 times real size, in the left forearm bone's space):
  +X = the picture's long side (EXO-7 "right"; the key pad end is at +X)
  +Y = the picture's short side (EXO-7 "up")
  +Z = into the device (the glass faces -Z); X, Y, Z is a turn of the EXO-7 axes, not a mirror
  Origin = the picture's centre on the glass

Layout (little endian, before deflate):
  8 bytes  "TSCTAB1\\0"
  u32 vertex count (at most 65535), u32 index count
  per vertex: position xyz, normal xyz, uv (8 floats)
  indices: u16
  picture: half width (X), half height (Y), lift over the glass (metres)
  device bounds: min xyz, max xyz

The four textures are halved to 1024 x 1024: at the Uplink's distance from the eye the game
draws the tablet from that mip level anyway, and the textures then take 17 MB of video memory, not 67 MB.
"""
import os, struct, sys, zlib
import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import exotab

EXO_SCALE = 1.2
EXO_LIFT = 0.0006            # the EXO-7 draws its picture 0.6 mm over the glass (at 1.2 times real size)
TEXTURE_SIZE = 1024


def find(folder, suffix):
    hits = [f for f in os.listdir(folder) if f.endswith(suffix)]
    if len(hits) != 1:
        raise SystemExit(f'expected one file ending in {suffix} in {folder}, found {hits}')
    return os.path.join(folder, hits[0])


def convert_mesh(src, dst):
    t = exotab.read(src)
    fr = t['frame']
    R = np.array([fr['right'], fr['up'], -fr['normal']], dtype=np.float64)   # rows: tablet X, Y, Z in EXO-7 space
    if abs(np.linalg.det(R) - 1.0) > 1e-6 or np.abs(R @ R.T - np.eye(3)).max() > 1e-6:
        raise SystemExit('the EXO-7 frame is not a plain turn')
    tris = t['parts'][0]
    used = np.unique(tris.ravel())
    if len(used) > 65535:
        raise SystemExit(f'the device has {len(used)} vertices; the file keeps 16-bit indices')
    remap = -np.ones(len(t['pos']), dtype=np.int64)
    remap[used] = np.arange(len(used))
    pos = ((t['pos'][used] - fr['centre']) @ R.T) / EXO_SCALE
    nrm = t['nrm'][used] @ R.T
    nrm /= np.linalg.norm(nrm, axis=1, keepdims=True)
    uv = t['uv'][used]
    idx = remap[tris].reshape(-1)
    half_w = fr['half_w'] / EXO_SCALE
    half_h = fr['half_h'] / EXO_SCALE
    lift = EXO_LIFT / EXO_SCALE
    bmin, bmax = pos.min(0), pos.max(0)
    out = bytearray(b'TSCTAB1\0')
    out += struct.pack('<II', len(pos), len(idx))
    out += np.hstack([pos, nrm, uv]).astype('<f4').tobytes()
    out += idx.astype('<u2').tobytes()
    out += struct.pack('<3f', half_w, half_h, lift)
    out += np.concatenate([bmin, bmax]).astype('<f4').tobytes()
    comp = zlib.compressobj(9, zlib.DEFLATED, -15)
    data = comp.compress(bytes(out)) + comp.flush()
    with open(dst, 'wb') as f:
        f.write(data)
    return dict(vertices=len(pos), triangles=len(idx) // 3, picture_mm=(2000 * half_w, 2000 * half_h),
                lift_mm=1000 * lift, bounds_mm=(np.round(1000 * bmin, 2), np.round(1000 * bmax, 2)),
                packed_bytes=len(data))


def halve(src, dst, normal=False):
    im = Image.open(src)
    im.load()
    if normal:
        a = np.asarray(im.convert('RGB'), dtype=np.float64) / 255.0 * 2.0 - 1.0
        h, w, _ = a.shape
        a = a.reshape(h // 2, 2, w // 2, 2, 3).mean(axis=(1, 3))
        a /= np.maximum(np.linalg.norm(a, axis=2, keepdims=True), 1e-6)
        out = Image.fromarray(np.clip(np.round((a + 1.0) * 0.5 * 255.0), 0, 255).astype(np.uint8), 'RGB')
    else:
        out = im.resize((TEXTURE_SIZE, TEXTURE_SIZE), Image.LANCZOS)
    if out.size != (TEXTURE_SIZE, TEXTURE_SIZE):
        raise SystemExit(f'{src}: expected {TEXTURE_SIZE} after halving, got {out.size}')
    options = dict(quality=92, optimize=True)
    if out.mode == 'RGB':
        options['subsampling'] = 0          # keep full colour detail: the normal map's x and y live in its channels
    out.save(dst, **options)


def main(src_folder, out_folder):
    os.makedirs(out_folder, exist_ok=True)
    info = convert_mesh(find(src_folder, '.exotablet.bin'), os.path.join(out_folder, 'uplink_tablet.bin'))
    for k, v in info.items():
        print(f'{k}: {v}')
    for name in ('albedo', 'gloss', 'normal', 'spec'):
        dst = os.path.join(out_folder, f'uplink_tablet_{name}.jpg')
        halve(find(src_folder, f'.tablet_device_{name}.jpg'), dst, normal=(name == 'normal'))
        print(f'{os.path.basename(dst)}: {os.path.getsize(dst)} bytes')


if __name__ == '__main__':
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    main(sys.argv[1], sys.argv[2])
