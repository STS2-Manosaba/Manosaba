"""combat_sweep.ps1 report: each variant's base-deck utility (win - hp_loss) vs the 'base' variant, paired by
(character, seed, encounter). Usage: python combat_sweep_report.py [tag=cs]"""
import collections, csv, glob, os, statistics as st, sys

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
tag = sys.argv[1] if len(sys.argv) > 1 else "cs"
d = os.path.join(OUT, tag)
data = collections.defaultdict(dict)
for f in glob.glob(os.path.join(d, f"{tag}-*_*.csv")):
    v = os.path.basename(f)[len(tag) + 1:].rsplit("_", 2)[0]
    for r in csv.DictReader(open(f, encoding="utf-8")):
        k = (r["character"], r["seed"], r["encounter"])
        data[v][k] = (float(r["base_win"]) - min(1.0, float(r["base_hp_loss"])), float(r["base_win"]))
base = data.pop("base", {})
print(f"base: {len(base)} fights, win {st.fmean(w for _, w in base.values()):.3f}")
for v, m in sorted(data.items()):
    ks = [k for k in m if k in base]
    dd = [m[k][0] - base[k][0] for k in ks]
    se = 1.96 * st.stdev(dd) / len(dd) ** 0.5
    dw = st.fmean(m[k][1] - base[k][1] for k in ks)
    byc = collections.defaultdict(list)
    for k, x in zip(ks, dd):
        byc[k[0]].append(x)
    pos = sum(1 for x in byc.values() if st.fmean(x) > 0)
    print(f"{v:10s} n={len(ks)} du {st.fmean(dd):+.4f} +- {se:.4f}  dwin {dw:+.4f}  chars up {pos}/{len(byc)}")
