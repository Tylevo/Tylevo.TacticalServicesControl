"""A minimal reader for binary glTF (.glb) files: accessors, meshes with their skin weights, and the
node tree, as NumPy arrays (for gear_from_glb.py). No dependencies beyond NumPy."""
import json, struct, numpy as np
CT = {5120:np.int8,5121:np.uint8,5122:np.int16,5123:np.uint16,5125:np.uint32,5126:np.float32}
NC = {'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}
def load(path):
    b = open(path,'rb').read()
    clen, _ = struct.unpack('<II', b[12:20]); j = json.loads(b[20:20+clen])
    off = 20+clen; blen, _ = struct.unpack('<II', b[off:off+8]); bin_ = b[off+8:off+8+blen]
    def acc(i):
        a = j['accessors'][i]; bv = j['bufferViews'][a['bufferView']]
        dt = CT[a['componentType']]; n = NC[a['type']]
        start = bv.get('byteOffset',0) + a.get('byteOffset',0)
        stride = bv.get('byteStride', 0)
        cnt = a['count']; isz = np.dtype(dt).itemsize*n
        if stride and stride != isz:
            raw = np.frombuffer(bin_, dtype=np.uint8, count=stride*cnt, offset=start).reshape(cnt, stride)[:, :isz]
            arr = np.frombuffer(raw.tobytes(), dtype=dt).reshape(cnt, n)
        else:
            arr = np.frombuffer(bin_, dtype=dt, count=cnt*n, offset=start).reshape(cnt, n)
        if a.get('normalized'):
            arr = arr.astype(np.float32) / np.iinfo(dt).max
        return arr
    prims = []
    for mi, m in enumerate(j['meshes']):
        for p in m['primitives']:
            d = {k: acc(v) for k, v in p['attributes'].items()}
            if 'indices' in p: d['indices'] = acc(p['indices']).reshape(-1)
            d['mesh'] = m.get('name', str(mi)); d['material'] = p.get('material')
            prims.append(d)
    return j, prims
