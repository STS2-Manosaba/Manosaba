"""比較情境試煉（基準牌組先帶同類卡）與一般單卡試煉的 Δ 效用。
用法：python tools/HeadlessSim/compare_ctx.py TonoHanna Puppet3
"""
import collections
import csv
import glob
import os
import statistics as st
import sys

sys.stdout.reconfigure(encoding="utf-8")
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
import re
ch, tag = sys.argv[1], sys.argv[2]
group = re.compile(sys.argv[3] if len(sys.argv) > 3 else "Puppet$")  # 同類卡（基準牌組所帶的卡）


def util(win, loss):
    return (1.0 if win else 0.0) - float(loss)


def load(pattern):
    d = collections.defaultdict(list)
    for f in glob.glob(os.path.join(OUT, pattern)):
        for r in csv.DictReader(open(f, encoding="utf-8")):
            d[r["card"]].append(util(int(r["win"]), r["hp_loss"]) - util(int(r["base_win"]), r["base_hp_loss"]))
    return {k: st.mean(v) for k, v in d.items()}


norm = load(f"gauntlet_{ch}_*of*.csv")
ctx = load(f"ctxgauntlet_{tag}_{ch}_*of*.csv")
both = sorted(set(norm) & set(ctx), key=lambda k: ctx[k] - norm[k], reverse=True)
xs = [norm[k] for k in both]
ys = [ctx[k] for k in both]
print(f"{len(both)} 張；相關係數 {st.correlation(xs, ys):+.2f}")
for grp, f in [("同類", lambda k: bool(group.search(k))), ("其他", lambda k: not group.search(k))]:
    ks = [k for k in both if f(k)]
    print(f"{grp}：{len(ks)} 張，一般 Δ 平均 {st.mean(norm[k] for k in ks):+.3f} → 情境 Δ 平均 {st.mean(ctx[k] for k in ks):+.3f}")
rank_n = {k: i + 1 for i, k in enumerate(sorted(both, key=lambda k: -norm[k]))}
rank_c = {k: i + 1 for i, k in enumerate(sorted(both, key=lambda k: -ctx[k]))}
print("\n| 卡 | 一般 Δ（排名） | 情境 Δ（排名） |\n|---|---|---|")
for k in sorted(both, key=lambda k: -ctx[k]):
    if group.search(k) or abs(rank_n[k] - rank_c[k]) >= 15:
        print(f"| {k} | {norm[k]:+.3f}（{rank_n[k]}） | {ctx[k]:+.3f}（{rank_c[k]}） |")
