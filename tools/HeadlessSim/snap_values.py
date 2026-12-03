"""Build bot card quality values from the snapshot gauntlet (output/dgauntlet_*.csv).

Per character: mean utility change du = (win - hp_loss) - (base_win - base_hp_loss) per card, averaged per deck snapshot,
standardized within the character (z-score) and mapped to the same scale as the old card_sim_values.json
(mean 1.0, same spread). Cards with few rows shrink toward 1.0.
Output: output/card_sim_values_snap.json (use --sim-values to test, then copy over card_sim_values.json once validated).
"""
import collections
import csv
import glob
import json
import os
import statistics as st

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "output")
old = json.load(open(os.path.join(OUT, "card_sim_values.json"), encoding="utf-8"))
spread = st.mean(st.pstdev(v.values()) for v in old.values() if len(v) > 5)

rows = collections.defaultdict(lambda: collections.defaultdict(list))
for f in glob.glob(os.path.join(OUT, "dgauntlet_*.csv")):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        try:
            du = (float(r["win"]) - float(r["hp_loss"])) - (float(r["base_win"]) - float(r["base_hp_loss"]))
        except (KeyError, ValueError):
            continue
        rows[r["character"]][(r["card"], r["seed"])].append(du)

res = {}
for c, by in rows.items():
    per_card = collections.defaultdict(list)
    for (card, _), v in by.items():
        per_card[card].append(st.mean(v))   # one value per deck snapshot
    means = {k: st.mean(v) for k, v in per_card.items()}
    if len(means) < 5:
        continue
    mu, sd = st.mean(means.values()), st.pstdev(means.values()) or 1
    res[c] = {}
    for k, m in means.items():
        n = len(per_card[k])
        z = (m - mu) / sd * n / (n + 2)   # shrink when few snapshots
        res[c][k] = round(1 + spread * z, 3)
json.dump(res, open(os.path.join(OUT, "card_sim_values_snap.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(f"spread {spread:.3f}; {sum(len(v) for v in res.values())} values for {len(res)} characters")
