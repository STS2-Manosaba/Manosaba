"""從完整一局的模擬紀錄找出「兩張卡一起時特別強」的組合（連動候選）。

對每個角色、每對卡 (A, B)：
  lift = mean(分數 | 牌組同時有 A、B) − mean(分數 | 有 A 無 B) − mean(分數 | 有 B 無 A) + mean(分數 | 兩者皆無)
（交互作用項：>0 表示一起時比各自效果相加更好）。
注意：牌組是死亡／通關時的最終牌組，活得久的局牌組較大 → 只作為「值得檢查的候選」，不是因果結論。
用法：python tools/HeadlessSim/synergy_report.py → output/synergy_report.md
"""
import collections
import glob
import itertools
import json
import os
import statistics as st

HERE = os.path.dirname(os.path.abspath(__file__))
MIN_BOTH = 15
runs = collections.defaultdict(list)
for f in glob.glob(os.path.join(HERE, "output", "val*", "*.json")):
    try:
        rs = json.load(open(f, encoding="utf-8"))
    except Exception:
        continue
    if not (isinstance(rs, list) and rs and isinstance(rs[0], dict) and "Rooms" in rs[0]):
        continue
    for r in rs:
        score = r["Floor"] + 10 * r["BossesKilled"] + 30 * r["Won"]
        deck = {d.rstrip("+") for d in r["Deck"]}
        runs[r["Character"]].append((score, deck))

lines = ["# 卡牌連動候選（交互作用 lift）", "",
         "lift = 同時擁有 − 只有 A − 只有 B + 都沒有；正值＝一起時比各自相加更好。最終牌組有存活偏差，僅供檢查方向。", ""]
for ch in sorted(runs):
    rs = runs[ch]
    cnt = collections.Counter(c for _, d in rs for c in d)
    # 起始牌組（幾乎每局都有）不比較
    cards = [c for c, n in cnt.items() if MIN_BOTH <= n <= 0.9 * len(rs)]
    res = []
    for a, b in itertools.combinations(sorted(cards), 2):
        g = {(x, y): [] for x in (0, 1) for y in (0, 1)}
        for s, d in rs:
            g[(a in d, b in d)].append(s)
        if min(len(v) for v in g.values()) < MIN_BOTH:
            continue
        lift = st.mean(g[(1, 1)]) - st.mean(g[(1, 0)]) - st.mean(g[(0, 1)]) + st.mean(g[(0, 0)])
        se = sum(st.pvariance(v) / len(v) for v in g.values()) ** 0.5
        res.append((lift / se if se else 0, lift, se, a, b, len(g[(1, 1)])))
    res.sort(reverse=True)
    lines += [f"## {ch}（{len(rs)} 局）", "", "| A | B | lift | ±SE | z | 同時擁有局數 |", "|---|---|---|---|---|---|"]
    for z, lift, se, a, b, n in res[:10]:
        lines.append(f"| {a} | {b} | {lift:+.1f} | {se:.1f} | {z:+.1f} | {n} |")
    lines.append("")
out = os.path.join(HERE, "output", "synergy_report.md")
open(out, "w", encoding="utf-8").write("\n".join(lines))
print(f"{sum(len(v) for v in runs.values())} runs -> {out}")
