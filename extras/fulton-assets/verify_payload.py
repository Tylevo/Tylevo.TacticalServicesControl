"""Checks the Fulton runtime payload the way Unity will read it (plain Python 3).

    python3 verify_payload.py <fulton_props.json>

For every triangle, Unity's front side is Cross(b - a, c - a) in its own
(left-handed) coordinates; it must agree with the stored vertex normals or the
mesh renders inside out. Also reports bounds per asset (metres, Unity axes:
+Y up, +Z forward) and every anchor, so scale and orientation can be read
without opening Unity.
"""
import json
import sys

data = json.load(open(sys.argv[1]))
ok = True
for name, asset in data["assets"].items():
    lo, hi = [1e9] * 3, [-1e9] * 3
    for part in asset["parts"]:
        mesh = part["mesh"]
        p, n, idx = mesh["positions"], mesh["normals"], mesh["indices"]
        offset = part.get("position", [0, 0, 0])
        agree = oppose = 0
        for k in range(0, len(idx), 3):
            a, b, c = (p[3 * idx[k + j]:3 * idx[k + j] + 3] for j in range(3))
            u = [b[i] - a[i] for i in range(3)]
            v = [c[i] - a[i] for i in range(3)]
            cross = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
            normal = [sum(n[3 * idx[k + j] + i] for j in range(3)) for i in range(3)]
            dot = sum(cross[i] * normal[i] for i in range(3))
            if dot > 0:
                agree += 1
            elif dot < 0:
                oppose += 1
        for i in range(0, len(p), 3):
            for axis in range(3):
                value = p[i + axis] + offset[axis]
                lo[axis], hi[axis] = min(lo[axis], value), max(hi[axis], value)
        fraction = agree / max(1, agree + oppose)
        status = "OK" if fraction >= 0.99 else "INSIDE-OUT"
        ok &= status == "OK"
        print(f"{name}/{part['name']}: {agree} front-facing, {oppose} reversed -> {status}")
    size = [round(hi[i] - lo[i], 3) for i in range(3)]
    print(f"{name}: bounds min {[round(v, 3) for v in lo]} max {[round(v, 3) for v in hi]} size(x,y,z) {size}")
    for anchor, value in asset["anchors"].items():
        print(f"{name}: anchor {anchor} at {value}")
print("PAYLOAD_OK" if ok else "PAYLOAD_FAILED")
sys.exit(0 if ok else 1)
