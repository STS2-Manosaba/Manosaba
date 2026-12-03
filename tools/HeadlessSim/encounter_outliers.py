"""Per character x encounter outliers: fights that take much longer (low damage output) or cost much more HP than the
same encounter does for other characters. Long fights against one enemy type usually mean the character's damage runs
into a mechanic (damage caps, artifact, block gain, revive, thorns...).

turns ratio = character's mean turns / mean turns of all other characters on that encounter
loss  ratio = same for HP lost (% of max HP)
Usage: python encounter_outliers.py [run dir=output/audit_s0e] [min fights=8]
"""
import collections
import glob
import json
import os
import statistics as st
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
d = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "audit_s0e")
MIN = int(sys.argv[2]) if len(sys.argv) > 2 else 8
data = collections.defaultdict(lambda: collections.defaultdict(list))   # enc -> char -> [(turns, loss)]
for f in glob.glob(os.path.join(d, "*.json")):
    c = os.path.splitext(os.path.basename(f))[0]
    for r in json.load(open(f, encoding="utf-8")):
        for x in r["Rooms"]:
            if x["Type"] not in ("Monster", "Elite", "Boss") or x["HpAfter"] <= 0:
                continue   # exclude deaths (turn count cut short)
            enc = f"{x['Type'][0]} {x['Detail'].split(' ')[0]}"
            data[enc][c].append((x["Turns"], max(0, x["HpBefore"] - x["HpAfter"]) / r["MaxHp"]))

rows = []
for enc, byc in data.items():
    for c, v in byc.items():
        if len(v) < MIN:
            continue
        others = [t for oc, ov in byc.items() if oc != c for t in ov]
        if len(others) < 3 * MIN:
            continue
        tm, lm = st.mean(t for t, _ in v), st.mean(l for _, l in v)
        to, lo = st.mean(t for t, _ in others), st.mean(l for _, l in others)
        rows.append((tm / max(0.1, to), lm / max(0.01, lo), enc, c, len(v), tm, to, lm, lo))

print("== slow fights (turns ratio >= 1.5): low damage output against this encounter")
for r in sorted(rows, key=lambda r: -r[0])[:20]:
    if r[0] < 1.5:
        break
    print(f"  {r[3]:16} {r[2]:34} n={r[4]:3} turns {r[5]:4.1f} vs {r[6]:4.1f} (x{r[0]:.2f})  loss {r[7]*100:4.1f}% vs {r[8]*100:4.1f}%")
print("\n== costly fights (loss ratio >= 1.8 and loss >= 10%)")
for r in sorted(rows, key=lambda r: -r[1])[:20]:
    if r[1] < 1.8:
        break
    if r[7] < 0.10:
        continue
    print(f"  {r[3]:16} {r[2]:34} n={r[4]:3} loss {r[7]*100:4.1f}% vs {r[8]*100:4.1f}% (x{r[1]:.2f})  turns {r[5]:4.1f} vs {r[6]:4.1f}")
