"""由完整跑局（output/final_a0、final_a10 的 *.json）統計各角色 × 難度 × 幕的菁英戰平均損失與死亡率，
寫入 output/elite_risk.json，供 RunSim.PlanPath 評估路線（--no-elite-risk 可關閉）。
少於 5 場的格子以同難度同幕全角色平均補（收縮估計，先驗權重 5 場）。
用法：python tools/HeadlessSim/elite_risk.py [a0資料夾] [a10資料夾]   （預設 final_a0 final_a10）
只給到的難度會被重算；其他難度沿用既有 elite_risk.json 的格子。
"""
import glob
import json
import os
import sys
from collections import defaultdict

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
cell = defaultdict(list)  # (char, asc, act) -> [(loss, died)]
mons = defaultdict(list)  # (char, asc, act) -> 普通戰損失（典型牌組強度，供 RunSim 比較本局牌組強弱）
srcs = [(t, a) for t, a in zip(sys.argv[1:3] or ["final_a0", "final_a10"], (0, 10)) if t != "-"]
for tag, asc in srcs:
    for f in glob.glob(os.path.join(OUT, tag, "*.json")):
        for r in json.load(open(f, encoding="utf-8")):
            mx = max(1, r["MaxHp"])
            for room in r["Rooms"]:
                if room["Type"] == "Monster" and room["HpAfter"] > 0:
                    mons[(r["Character"], asc, room["Act"])].append(max(0, room["HpBefore"] - room["HpAfter"]) / mx)
                if room["Type"] == "Elite":
                    cell[(r["Character"], asc, room["Act"])].append(
                        (max(0, room["HpBefore"] - room["HpAfter"]) / mx, room["HpAfter"] <= 0))
pooled = defaultdict(list)
for (c, asc, act), xs in cell.items():
    pooled[(asc, act)] += xs
K = 5
done = {a for _, a in srcs}
old_path = os.path.join(OUT, "elite_risk.json")
res = {k: v for k, v in json.load(open(old_path, encoding="utf-8")).items() if int(k.split("|")[1]) not in done} if os.path.exists(old_path) else {}
for (c, asc, act), xs in cell.items():
    px = pooled[(asc, act)]
    pl, pd = sum(x[0] for x in px) / len(px), sum(x[1] for x in px) / len(px)
    n = len(xs)
    loss = (sum(x[0] for x in xs) + K * pl) / (n + K)
    death = (sum(x[1] for x in xs) + K * pd) / (n + K)
    m = mons.get((c, asc, act)) or [0.05]
    res[f"{c}|{asc}|{act}"] = [round(loss, 3), round(death, 3), round(sum(m) / len(m), 4)]
json.dump(res, open(os.path.join(OUT, "elite_risk.json"), "w", encoding="utf-8"), indent=0, sort_keys=True)
print(len(res), "cells -> output/elite_risk.json")
