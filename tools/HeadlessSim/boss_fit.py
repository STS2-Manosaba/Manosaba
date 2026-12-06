# Build output/boss_fit.json: "Character|BOSS_ID" -> card -> fit.
# fit = (card's mean score on that boss) - (card's mean score on all encounters), shrunk by n / (n + K).
# score per row = (win - base_win) - (hp_loss - base_hp_loss).
# Usage: python boss_fit.py [dgauntlet_dir] [out_json]
import csv, glob, json, os, sys, collections

src = sys.argv[1] if len(sys.argv) > 1 else "output/dgauntlet_r9"
dst = sys.argv[2] if len(sys.argv) > 2 else "output/boss_fit.json"
K = 20.0

allv = collections.defaultdict(list)
boss = collections.defaultdict(list)
for f in glob.glob(os.path.join(src, "dgauntlet_*.csv")):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        s = (float(r["win"]) - float(r["base_win"])) - (float(r["hp_loss"]) - float(r["base_hp_loss"]))
        key = (r["character"], r["card"])
        allv[key].append(s)
        if r["encounter"].endswith("_BOSS"):
            boss[(r["character"], r["encounter"], r["card"])].append(s)

out = collections.defaultdict(dict)
for (ch, enc, card), v in boss.items():
    # Boss fights the deck never survives give identical rows with and without the card: no signal.
    if all(x == 0 for x in v):
        continue
    base = allv[(ch, card)]
    fit = (sum(v) / len(v) - sum(base) / len(base)) * len(v) / (len(v) + K)
    out[f"{ch}|{enc}"][card] = round(fit, 4)

json.dump(out, open(dst, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
n = sum(len(m) for m in out.values())
print(f"{len(out)} character-boss pairs, {n} entries -> {dst}")
for k in sorted(out)[:3]:
    top = sorted(out[k].items(), key=lambda x: -x[1])[:5]
    print(k, top)
