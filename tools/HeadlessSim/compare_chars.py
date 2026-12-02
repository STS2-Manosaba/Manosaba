"""比較各角色（含原版）的起始牌組戰力與單卡邊際效用分布（來自單卡試煉 gauntlet_*of*.csv）。
用法：python tools/HeadlessSim/compare_chars.py
"""
import collections
import csv
import glob
import os
import statistics as st
import sys

sys.stdout.reconfigure(encoding="utf-8")
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
VANILLA = {"Ironclad", "Silent", "Regent", "Necrobinder", "Defect"}

base = collections.defaultdict(list)
for f in glob.glob(os.path.join(OUT, "gauntlet_*of*.csv")):
    seen = set()
    for r in csv.DictReader(open(f, encoding="utf-8")):
        k = (r["seed"], r["encounter"])
        if k in seen:
            continue
        seen.add(k)
        base[r["character"]].append((int(r["base_win"]), float(r["base_hp_loss"]), r["encounter"]))

du = collections.defaultdict(list)
for r in csv.DictReader(open(os.path.join(OUT, "gauntlet_summary.csv"), encoding="utf-8-sig")):
    du[r["character"]].append(float(r["delta_utility"]))

print(f"{'角色':14} {'起始勝率':>6} {'Boss勝率':>7} {'普通戰損':>7} | {'卡數':>4} {'平均Δ':>7} {'前10%Δ':>7} {'Δ>0比例':>7}")
for c in sorted(base, key=lambda c: (c not in VANILLA, c)):
    b = base[c]
    boss = [w for w, h, e in b if "BOSS" in e]
    norm = [h for w, h, e in b if "NORMAL" in e or "WEAK" in e]
    d = sorted(du[c], reverse=True)
    top = d[:max(1, len(d) // 10)]
    tag = "（原版）" if c in VANILLA else ""
    print(f"{c + tag:14} {st.mean(w for w, h, e in b):6.2f} {st.mean(boss):7.2f} {st.mean(norm):7.2f} | "
          f"{len(d):4} {st.mean(d):+7.3f} {st.mean(top):+7.3f} {sum(x > 0 for x in d) / len(d):7.0%}")
