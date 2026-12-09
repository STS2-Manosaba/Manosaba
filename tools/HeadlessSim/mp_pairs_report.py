"""Team clear-rate table from mp_pairs.ps1 output.

Usage: python mp_pairs_report.py output/mpp_a1
Prints per-pair win rate / mean floor and per-character averages over partners, compared with the
character's single-player win rate when output/char_baseline.json exists, and writes
output/mp_pairs.json {"pairs": {"A+B": {...}}, "chars": {...}} for the report page.
"""
import glob, json, os, statistics as st, sys, collections

d = sys.argv[1]
pairs = {}
for f in glob.glob(os.path.join(d, "*.json")):
    name = os.path.basename(f)[:-5]
    rows = json.load(open(f, encoding="utf-8"))
    by_seed = collections.defaultdict(list)
    for r in rows:
        by_seed[r["Seed"]].append(r)
    runs = [rs[0] for rs in by_seed.values()]
    if not runs:
        continue
    wins = [int(r["Won"]) for r in runs]
    pairs[name] = {"n": len(runs), "win": round(st.fmean(wins), 3), "floor": round(st.fmean(r["Floor"] for r in runs), 2),
                   "bosses": round(st.fmean(r["BossesKilled"] for r in runs), 2), "errors": sum(r["Errors"] for r in runs)}

chars = collections.defaultdict(list)
solo = {n[5:]: pairs.pop(n) for n in [n for n in pairs if n.startswith("solo_")]}
for name, p in pairs.items():
    for c in set(name.split("+")):
        chars[c].append(p)
cs = {c: {"partners": len(v), "win": round(st.fmean(p["win"] for p in v), 3), "floor": round(st.fmean(p["floor"] for p in v), 2)}
      for c, v in chars.items()}
for c, v in cs.items():
    if c in solo:
        v["solo_win"], v["solo_floor"] = solo[c]["win"], solo[c]["floor"]

print(f"{'pair':36s}   n   win  floor bosses err")
for name, p in sorted(pairs.items(), key=lambda kv: (-kv[1]["win"], -kv[1]["floor"])):
    print(f"{name:36s} {p['n']:3d} {p['win']:5.2f} {p['floor']:6.1f} {p['bosses']:6.2f} {p['errors']:3d}")
print(f"\n{'character':18s} partners  win  floor  solo_win solo_floor")
for c, v in sorted(cs.items(), key=lambda kv: (-kv[1]["win"], -kv[1]["floor"])):
    print(f"{c:18s} {v['partners']:8d} {v['win']:5.2f} {v['floor']:6.1f}  {v.get('solo_win', -1):8.2f} {v.get('solo_floor', -1):10.1f}")
json.dump({"pairs": pairs, "chars": cs}, open(os.path.join(os.path.dirname(d.rstrip('/\\')), "mp_pairs.json"), "w", encoding="utf-8"), indent=1)
