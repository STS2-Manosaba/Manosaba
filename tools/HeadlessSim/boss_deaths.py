"""統計完整跑局中第一幕 Boss 戰：死亡率、入場血量、回合數、事前菁英數、各角色分布，
並比較死亡與勝利局的入場狀態（血量、牌組大小）。
用法：python tools/HeadlessSim/boss_deaths.py [輸出資料夾名，預設 final2_a10]
"""
import collections as C
import glob
import json
import os
import sys

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
tag = sys.argv[1] if len(sys.argv) > 1 else "final2_a10"
act = int(sys.argv[2]) if len(sys.argv) > 2 else 1
stat = C.defaultdict(lambda: {True: [], False: []})
by = C.defaultdict(C.Counter)
for f in glob.glob(os.path.join(OUT, tag, "*.json")):
    for r in json.load(open(f, encoding="utf-8")):
        rm = r["Rooms"]
        for i, x in enumerate(rm):
            if x["Type"] != "Boss" or x["Act"] != act:
                continue
            k = x["Detail"].split(" ")[0]
            died = x["HpAfter"] <= 0
            elites = sum(1 for y in rm[:i] if y["Type"] == "Elite")
            stat[k][died].append((x["HpBefore"] / max(1, r["MaxHp"]), x["Turns"], elites, x["HpBefore"]))
            if died:
                by[k][r["Character"]] += 1


def avg(xs, j):
    return sum(x[j] for x in xs) / len(xs) if xs else float("nan")


for k, s in sorted(stat.items()):
    d, w = s[True], s[False]
    print(f"{k}: 死 {len(d)}/{len(d)+len(w)}")
    print(f"  死亡: 入場HP {avg(d,0):.2f} ({avg(d,3):.0f}) 回合 {avg(d,1):.1f} 菁英 {avg(d,2):.2f}")
    print(f"  勝利: 入場HP {avg(w,0):.2f} ({avg(w,3):.0f}) 回合 {avg(w,1):.1f} 菁英 {avg(w,2):.2f}")
    print("  角色:", dict(by[k].most_common()))
