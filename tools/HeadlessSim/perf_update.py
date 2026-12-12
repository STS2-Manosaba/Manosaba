"""Merge final12_perf.ps1 parts into one JSON per character and rewrite only meta.perf in card_score/output/sim.json.
Usage: python perf_update.py <output/finalN_a10>
Same fields as merge_dsim.py's perf block (act1, win, first2); card scores are left as they are."""
import datetime
import glob
import json
import os
import statistics as st
import sys
from pathlib import Path

d = Path(sys.argv[1])
by = {}
for f in sorted(glob.glob(str(d / "parts" / "*.json"))):
    ch = Path(f).stem.rsplit("_", 1)[0]
    by.setdefault(ch, []).extend(json.load(open(f, encoding="utf-8")))
perf = {}
now = datetime.datetime.now().strftime("%m/%d %H:%M")
for ch, rs in sorted(by.items()):
    json.dump(rs, open(d / f"{ch}.json", "w", encoding="utf-8"), ensure_ascii=False)
    first2 = []
    for r in rs:
        ms = [x for x in r["Rooms"] if x["Act"] == 1 and x["Type"] == "Monster"][:2]
        first2 += [max(0, x["HpBefore"] - x["HpAfter"]) / max(1, r["MaxHp"]) for x in ms]
    perf[ch] = {"runs": len(rs), "updated": now,
                "act1": round(sum(r["BossesKilled"] >= 1 for r in rs) / len(rs), 3),
                "win": round(sum(r["Won"] for r in rs) / len(rs), 3),
                "first2": round(st.fmean(first2), 3) if first2 else None}
sp = Path(__file__).resolve().parent.parent / "card_score" / "output" / "sim.json"
sim = json.load(open(sp, encoding="utf-8"))
old = sim["meta"].get("perf", {})
sim["meta"]["perf"] = perf
sim["meta"]["perf_source"] = d.name
json.dump(sim, open(sp, "w", encoding="utf-8"), ensure_ascii=False, indent=0)
for ch, p in perf.items():
    o = old.get(ch, {})
    print(f"{ch:16} runs {p['runs']:4}  act1 {o.get('act1', 0):.3f} -> {p['act1']:.3f}  win {o.get('win', 0):.3f} -> {p['win']:.3f}")
