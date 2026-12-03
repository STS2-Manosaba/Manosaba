"""Potion audit: in fights where the player died, which potions were still held on the last turn.
Reads TurnLog end lines (" | pot A,B | left ...") from --boss-trace runs. Usage: python potion_audit.py [dir]
"""
import collections
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
d = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "audit_s0c")
pot = re.compile(r"\| pot ([^|]*)")
deaths = collections.Counter()
with_pot = collections.Counter()
held = collections.Counter()
for f in glob.glob(os.path.join(d, "*.json")):
    c = os.path.splitext(os.path.basename(f))[0]
    for run in json.load(open(f, encoding="utf-8")):
        if run["Won"]:
            continue
        last = run["Rooms"][-1]
        tl = last.get("TurnLog") or []
        ends = [l for l in tl if l.strip().startswith("end")]
        if not ends:
            continue
        deaths[c] += 1
        m = pot.search(ends[-1])
        ps = [p for p in (m.group(1).strip().split(",") if m else []) if p]
        if ps:
            with_pot[c] += 1
            for p in ps:
                held[p] += 1
for c in sorted(deaths):
    print(f"{c:16} deaths {deaths[c]:3}  died holding potions {with_pot[c]:3}")
print("most held at death:", held.most_common(15))
