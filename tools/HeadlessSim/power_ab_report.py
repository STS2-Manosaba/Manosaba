"""Compare power-card snapshot gauntlet A vs B (same decks/seeds/encounters).
Usage: python power_ab_report.py output/pturns_A output/pturns_B"""
import csv, glob, os, sys, statistics as st

def load(d):
    rows = {}
    for f in glob.glob(os.path.join(d, "dgauntlet_*.csv")):
        for r in csv.DictReader(open(f, encoding="utf-8")):
            if len(sys.argv) <= 3 and r["type"] != "Power":   # 第 3 參數（任意）= 不限能力牌
                continue
            k = (r["character"], r["card"], r["seed"], r["encounter"])
            rows[k] = r
    return rows

a, b = load(sys.argv[1]), load(sys.argv[2])
keys = sorted(set(a) & set(b))
def util(r):  # win counts most, then hp loss
    return float(r["win"]) - float(r["hp_loss"])
diffs = [util(b[k]) - util(a[k]) for k in keys]
base = [(float(b[k]["base_win"]) - float(b[k]["base_hp_loss"])) - (float(a[k]["base_win"]) - float(a[k]["base_hp_loss"])) for k in keys]
n = len(diffs)
se = st.stdev(diffs) / n ** 0.5 if n > 1 else 0
print(f"pairs {n}  with-power B-A {st.fmean(diffs):+.4f} ± {1.96*se:.4f}  (win A {sum(float(a[k]['win']) for k in keys)/n:.3f} B {sum(float(b[k]['win']) for k in keys)/n:.3f})")
print(f"anchor (deck without the card) B-A {st.fmean(base):+.4f}")
by = {}
for k, d in zip(keys, diffs):
    by.setdefault(k[0], []).append(d)
for c, v in sorted(by.items()):
    print(f"  {c:16s} {st.fmean(v):+.4f}  n={len(v)}")
card = {}
for k, d in zip(keys, diffs):
    card.setdefault((k[0], k[1]), []).append(d)
top = sorted(card.items(), key=lambda kv: st.fmean(kv[1]))
print("worst:", [(c[1], round(st.fmean(v), 3)) for c, v in top[:6]])
print("best:", [(c[1], round(st.fmean(v), 3)) for c, v in top[-6:]])
