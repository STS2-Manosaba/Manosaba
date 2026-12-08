"""從模擬紀錄學習遺物價值。

寶箱／菁英／商店（舊版商店對遺物一視同仁）給的遺物近似隨機，可視為自然實驗：
對每次取得遺物 R（在第 f 層首次出現於遺物快照），殘差 = 該局分數 − 同角色「活到第 f 層」各局的平均分數；
遺物價值 = R 的平均殘差 − 所有取得事件的平均殘差（扣掉「拿到遺物本身代表進了菁英／寶箱」的效應），樣本少時往 0 收縮。
起始遺物與古代（Ancient，由事件選項價值處理）不計。
輸出 output/relic_values.json：{遺物類別名: 分數差}，由 Decisions.RelicValue 讀取。
用法：python tools/HeadlessSim/relic_values.py [資料夾 glob，預設 output/val*/*.json 與 output/final*/*.json]
"""
import collections
import glob
import json
import os
import statistics as st
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
patterns = sys.argv[1:] or [os.path.join(HERE, "output", "val*", "*.json"), os.path.join(HERE, "output", "final*", "*.json")]
MIN_N = 15
SHRINK = 30
SKIP_RARITY = {"Starter", "Ancient", "Event", "None"}

runs = []
for pat in patterns:
    for f in glob.glob(pat):
        try:
            rs = json.load(open(f, encoding="utf-8"))
        except Exception:
            continue
        if isinstance(rs, list) and rs and isinstance(rs[0], dict) and "Rooms" in rs[0]:
            runs.extend(r for r in rs if r.get("Rooms") and "Relics" in r["Rooms"][0])

def score(r):
    return r["Floor"] + 10 * r["BossesKilled"] + 30 * r["Won"]

def gfloor(x):
    return (x["Act"] - 1) * 20 + x["Floor"]

# 同角色、活到第 g 層（全域層數）的平均分數
reach = collections.defaultdict(list)
for r in runs:
    s = score(r)
    gl = max(gfloor(x) for x in r["Rooms"])
    for g in range(1, gl + 1):
        reach[(r["Character"], g)].append(s)
reach_mean = {k: st.mean(v) for k, v in reach.items()}

acq = collections.defaultdict(list)
acq_c = collections.defaultdict(list)
allres = []
for r in runs:
    s = score(r)
    seen = set()
    for x in r["Rooms"]:
        for rr in x.get("Relics") or []:
            name, _, rar = rr.partition("|")
            if name in seen:
                continue
            seen.add(name)
            if rar in SKIP_RARITY or x is r["Rooms"][0] and gfloor(x) <= 1:
                continue
            res = s - reach_mean[(r["Character"], gfloor(x))]
            acq[name].append(res)
            acq_c[(r["Character"], name)].append(res)
            allres.append(res)

mu = st.mean(allres)
out = {}
for name, v in acq.items():
    if len(v) < MIN_N:
        continue
    out[name] = round((st.mean(v) - mu) * len(v) / (len(v) + SHRINK), 2)

# per character ("Character|Relic"): shrink toward the shared value (n_c samples vs SHRINK pseudo-samples of the shared value)
MIN_NC = 5
for (ch, name), v in acq_c.items():
    if len(v) < MIN_NC:
        continue
    g = out.get(name, 0.0)
    out[ch + "|" + name] = round((len(v) * (st.mean(v) - mu) + SHRINK * g) / (len(v) + SHRINK), 2)

path = os.path.join(HERE, "output", "relic_values.json")
json.dump(dict(sorted(out.items(), key=lambda kv: -kv[1])), open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(f"{len(runs)} runs, {len(allres)} acquisitions, {len(out)} relics -> {path}")
glob_only = {k: v for k, v in out.items() if "|" not in k}
print(f"  per-character entries: {len(out) - len(glob_only)}")
for k, v in list(sorted(glob_only.items(), key=lambda kv: -kv[1]))[:12]: print(f"  {k:28} {v:+.2f} n={len(acq[k])}")
print("  ...")
for k, v in list(sorted(glob_only.items(), key=lambda kv: kv[1]))[:12]: print(f"  {k:28} {v:+.2f} n={len(acq[k])}")
