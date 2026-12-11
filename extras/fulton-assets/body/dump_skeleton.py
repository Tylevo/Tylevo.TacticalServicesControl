"""Dumps the transforms of EFT's skeleton.bundle (read-only, from your own SPT install) to JSON: path id ->
name, local position, local rotation, scale and parent. gen_fulton_skeleton.py writes FultonSkeleton.cs's
bind-pose table from it, and gear_points.py and gear_from_glb.py read it. Needs UnityPy.

    python -I dump_skeleton.py <skeleton.bundle> skeleton.json
"""
import sys, json
import UnityPy
env = UnityPy.load(sys.argv[1])
objs = {}
for obj in env.objects:
    if obj.type.name in ("Transform", "GameObject"):
        objs[obj.path_id] = obj
names = {}
trs = {}
for pid, obj in objs.items():
    if obj.type.name == "Transform":
        t = obj.read()
        trs[pid] = t
print(len(trs), "transforms")
def go_name(t):
    try:
        return t.m_GameObject.read().m_Name
    except Exception as e:
        return "?"
recs = {}
for pid, t in trs.items():
    p = t.m_LocalPosition; r = t.m_LocalRotation; s = t.m_LocalScale
    parent = t.m_Father.path_id if t.m_Father else 0
    recs[pid] = dict(name=go_name(t), pos=[p.x,p.y,p.z], rot=[r.x,r.y,r.z,r.w], scale=[s.x,s.y,s.z], parent=parent)
json.dump(recs, open(sys.argv[2], "w"), indent=0)
for pid, r in list(recs.items())[:400]:
    print(r["name"])
