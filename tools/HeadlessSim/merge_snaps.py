"""Merge runs that reached the act-N boss with a deck snapshot from all logged A10 run folders into output/<out>/<Character>.json,
so the snapshot gauntlet (--snap-dir <out> --snap-act-map Char=N) has enough late-game decks even for weak characters.
Usage: python tools/HeadlessSim/merge_snaps.py [out=snap_merge] [act=2] [max_per_char=60]
"""
import glob
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = sys.argv[1] if len(sys.argv) > 1 else "snap_merge"
ACT = int(sys.argv[2]) if len(sys.argv) > 2 else 2
CAP = int(sys.argv[3]) if len(sys.argv) > 3 else 60
A10 = ("a10", "10")  # folder name hints for A10 data

by = {}
seen = set()
for f in sorted(glob.glob(os.path.join(HERE, "output", "*", "*.json"))):
    try:
        rs = json.load(open(f, encoding="utf-8"))
    except Exception:
        continue
    if not (isinstance(rs, list) and rs and isinstance(rs[0], dict) and "Rooms" in rs[0]):
        continue
    for r in rs:
        rooms = r.get("Rooms") or []
        hit = [x for x in rooms if x["Type"] == "Boss" and x["Act"] == ACT and x.get("Deck")]
        if not hit:
            continue
        key = (r["Character"], r["Seed"], tuple(hit[0]["Deck"]))
        if key in seen:
            continue
        seen.add(key)
        by.setdefault(r["Character"], []).append(r)

d = os.path.join(HERE, "output", OUT)
os.makedirs(d, exist_ok=True)
for c, rs in sorted(by.items()):
    rs = rs[:CAP]
    json.dump(rs, open(os.path.join(d, c + ".json"), "w", encoding="utf-8"), ensure_ascii=False)
    print(c, len(rs))
