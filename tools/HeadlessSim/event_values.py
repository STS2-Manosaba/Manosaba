"""從模擬紀錄學習事件選項價值。

過去的事件選項是隨機選的，可視為隨機對照實驗：
對每個 (事件, 第一步選項)，計算該局分數減去角色平均（殘差），再減去同事件所有選項的平均，
得到「選這個比在此事件隨機選好多少」。輸出 output/event_values.json，由 RunSim.Event 讀取。
用法：python tools/HeadlessSim/event_values.py [資料夾 glob，預設 output/val*/*.json]
"""
import collections
import glob
import json
import os
import statistics as st
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
pattern = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "val*", "*.json")
MIN_N = 20
SHRINK = 20  # 樣本少時往 0 收縮

runs = []
for f in glob.glob(pattern):
    try:
        rs = json.load(open(f, encoding="utf-8"))
    except Exception:
        continue
    if isinstance(rs, list) and rs and isinstance(rs[0], dict) and "Rooms" in rs[0]:
        runs.extend(rs)

base = collections.defaultdict(list)
for r in runs:
    r["_s"] = r["Floor"] + 10 * r["BossesKilled"] + 30 * r["Won"]
    base[r["Character"]].append(r["_s"])
mean = {c: st.mean(v) for c, v in base.items()}

E = collections.defaultdict(list)
for r in runs:
    for x in r["Rooms"]:
        d = x.get("Detail", "")
        if x["Type"] != "Event" or "[" not in d or "skipped" in d or d.split("[", 1)[1].startswith("v"):
            continue
        ev = d.split(" ")[0]
        first = d.split("[", 1)[1].split("]")[0].split(">")[0].split("(")[0]  # 去掉 (combat …)／(fail) 後綴
        E[(ev, first)].append(r["_s"] - mean[r["Character"]])

by_ev = collections.defaultdict(list)
for (ev, o), v in E.items():
    by_ev[ev].extend(v)
out = {}
for (ev, o), v in E.items():
    if len(v) < MIN_N or len(by_ev[ev]) < 2 * MIN_N:
        continue
    delta = st.mean(v) - st.mean(by_ev[ev])
    out[f"{ev}|{o}"] = round(delta * len(v) / (len(v) + SHRINK), 3)

path = os.path.join(HERE, "output", "event_values.json")
json.dump(dict(sorted(out.items())), open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(f"{len(runs)} runs, {len(out)} options -> {path}")
