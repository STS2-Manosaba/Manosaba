"""Damage actually dealt per turn by character, from TurnLog (boss fights and death fights in --boss-trace runs).
Damage = drop of total enemy HP+block between consecutive turn headers. Also energy left at end of turn and cards played.
Usage: python damage_rate.py [dir=output/audit_s0e]
"""
import collections
import glob
import json
import os
import re
import statistics as st
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
d = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "audit_s0e")
head = re.compile(r"^T(\d+) HP (\d+) blk (\d+) E (\d+) in (\d+) \| (.*?) \| hand")
enemy = re.compile(r"(\w+) (\d+)\+(\d+)")
endl = re.compile(r"^\s+end HP (-?\d+) blk (\d+) E (\d+)")
stats = collections.defaultdict(lambda: collections.defaultdict(list))
for f in glob.glob(os.path.join(d, "*.json")):
    c = os.path.splitext(os.path.basename(f))[0]
    for r in json.load(open(f, encoding="utf-8")):
        for x in r["Rooms"]:
            tl = x.get("TurnLog") or []
            prev = None
            plays = 0
            for line in tl:
                m = head.match(line)
                if m:
                    tot = sum(int(h) + int(b) for _, h, b in enemy.findall(m.group(6)))
                    if prev is not None and prev >= tot:
                        stats[c]["dmg"].append(prev - tot)
                    prev = tot
                    plays = 0
                    continue
                if line.strip().startswith(">"):
                    plays += 1
                    continue
                m = endl.match(line)
                if m:
                    stats[c]["eleft"].append(int(m.group(3)))
                    stats[c]["plays"].append(plays)
for c, s in sorted(stats.items(), key=lambda kv: st.mean(kv[1]["dmg"]) if kv[1]["dmg"] else 0):
    if not s["dmg"]:
        continue
    print(f"{c:16} dmg/turn {st.median(s['dmg']):5.1f} (mean {st.mean(s['dmg']):5.1f})  cards/turn {st.mean(s['plays']):4.2f}  energy left {st.mean(s['eleft']):4.2f}  turns {len(s['dmg'])}")
