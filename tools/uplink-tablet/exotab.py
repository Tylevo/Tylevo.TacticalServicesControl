"""Read the EXO-7 wrist tablet file (EXOTAB2, deflate) into numpy arrays."""
import struct, zlib, numpy as np
def read(path):
    raw = zlib.decompress(open(path,'rb').read(), -15)
    assert raw[:8] == b'EXOTAB2\0', raw[:8]
    n, parts = struct.unpack_from('<II', raw, 8); off = 16
    vtx = np.frombuffer(raw, dtype='<f4', count=n*8, offset=off).reshape(n, 8).copy(); off += n*32
    idx = []
    for _ in range(parts):
        c, = struct.unpack_from('<I', raw, off); off += 4
        idx.append(np.frombuffer(raw, dtype='<u4', count=c, offset=off).reshape(-1,3).copy()); off += 4*c
    f = np.frombuffer(raw, dtype='<f4', count=12+2+3, offset=off); off += 17*4
    assert off == len(raw)
    frame = dict(centre=f[0:3], right=f[3:6], up=f[6:9], normal=f[9:12], half_w=float(f[12]), half_h=float(f[13]), press=f[14:17])
    return dict(pos=vtx[:,0:3], nrm=vtx[:,3:6], uv=vtx[:,6:8], parts=idx, frame=frame)
