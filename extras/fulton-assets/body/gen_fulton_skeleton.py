"""Writes the bind-pose table of FultonSkeleton.cs from a dump of EFT's skeleton.bundle.

The dump (skeleton.json: path id -> name, local position, local rotation, scale, parent) is made
read-only from your own SPT install with dump_skeleton.py; the bundle itself is never copied into
the repository. Only the bones the body on the line poses are written, in FultonBone order.

    python gen_fulton_skeleton.py skeleton.json > table.txt
"""
import json, sys

ORDER = ["Pelvis", "Spine1", "Spine2", "Spine3", "Ribcage", "Neck", "Head"]
for side in "LR":
    ORDER += [f"{side}Collarbone", f"{side}Upperarm", f"{side}Forearm1", f"{side}Forearm2", f"{side}Forearm3", f"{side}Palm"]
    ORDER += [f"{side}Digit{f}{j}" for f in range(1, 6) for j in range(1, 4)]
for side in "LR":
    ORDER += [f"{side}Thigh1", f"{side}Thigh2", f"{side}Calf", f"{side}Foot", f"{side}Toe"]


def main(path):
    recs = json.load(open(path))
    by_name = {r["name"]: (pid, r) for pid, r in recs.items()}
    index = {n: i for i, n in enumerate(ORDER)}
    lines = []
    for n in ORDER:
        pid, r = by_name["Base Human" + n]
        parent = recs.get(str(r["parent"]))
        pname = parent["name"].replace("Base Human", "") if parent else None
        p = index.get(pname, -1) if pname else -1
        if n != "Pelvis" and p < 0:
            raise SystemExit(f"{n}: parent {pname} is not in the table")
        pos = ", ".join(f"{v:.6f}f" for v in r["pos"])
        rot = ", ".join(f"{v:.7f}f" for v in r["rot"])
        parent_name = f"FultonBone.{ORDER[p]}" if p >= 0 else "FultonBone.None"
        lines.append(f'\t\tnew("Base Human{n}", {parent_name}, new Vector3({pos}), new Quaternion({rot})),')
    print("\n".join(lines))


if __name__ == "__main__":
    main(sys.argv[1])
