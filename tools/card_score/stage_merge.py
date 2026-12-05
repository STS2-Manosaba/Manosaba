"""分階段強度與實際貢獻 → HeadlessSim/output/stage_scores.json（build_report.py 併入網頁）。

來源：
- output/sim_a1.json、sim_a2.json、sim_a3.json：分別以第 1／2／3 幕 Boss 前的實戰牌組做快照試煉（merge_dsim.py，SIM_OUT=...，DGAUNTLET_DIR=stage_aN）。
  rel_a1/a2/a3 = 該階段「加入這張卡」的強度（尺度同模擬強度：原版同稀有度中位數 = 1.00）。
- 加權分數 rel_stage：依完整跑局中這張卡「在牌組裡打過的戰鬥」落在各幕的比例加權（卡牌一生中多少戰鬥在前／中／後期）。
  樣本少於 MIN_PRES 場時改用該角色所有非基礎卡的平均比例。
- HeadlessSim/output/loo/loogauntlet_*.csv（gauntlet --loo）：在第二幕的實戰牌組中抽掉一張換成起始打擊，與完整牌組比較。
  rel_loo = 1 + 0.4 ×（貢獻 − 全部 mod 卡貢獻中位數）÷ 原版快照試煉標準差；loo_n = 含這張卡的牌組數（也代表 bot 多常選它）。
用法：python stage_merge.py [跑局資料夾，預設最新 finalN_a10]
"""
import csv
import glob
import json
import math
import re
import statistics as st
import sys
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
HS = HERE.parent / "HeadlessSim" / "output"
MIN_PRES = 30
MIN_LOO = 3


def latest():
    ds = [d for d in HS.glob("final*_a10") if d.is_dir() and re.fullmatch(r"final(\d+)_a10", d.name)]
    return max(ds, key=lambda d: int(d.name[5:-4])).name


RUNS = HS / (sys.argv[1] if len(sys.argv) > 1 else latest())
sys.stdout.reconfigure(encoding="utf-8")

stage = {a: json.load(open(HERE / "output" / f"sim_a{a}.json", encoding="utf-8")) for a in (1, 2, 3)}
sd = stage[1]["meta"]["vanilla_sd"]

# 在牌組中打過的戰鬥，依幕統計（角色, 卡）→ [a1, a2, a3]
pres = defaultdict(lambda: [0, 0, 0])
for f in RUNS.glob("*.json"):
    for r in json.load(open(f, encoding="utf-8")):
        for x in r["Rooms"]:
            if x["Type"] not in ("Monster", "Elite", "Boss") or not x.get("Deck"):
                continue
            a = min(3, x["Act"]) - 1
            for nm in {d.split("|")[0].rstrip("+") for d in x["Deck"] if not d.endswith("|Basic") and not d.endswith("|Curse")}:
                pres[(r["Character"], nm)][a] += 1
char_avg = defaultdict(lambda: [0, 0, 0])
for (ch, _), v in pres.items():
    for i in range(3):
        char_avg[ch][i] += v[i]


def weights(ch, nm):
    v = pres.get((ch, nm))
    if not v or sum(v) < MIN_PRES:
        v = char_avg.get(ch) or [1, 1, 1]
    t = sum(v) or 1
    return [x / t for x in v]


# 抽掉試煉：每份牌組 = 一個樣本（該牌組所有遭遇的平均差）
loo = defaultdict(lambda: defaultdict(list))
for f in glob.glob(str(HS / "loo" / "loogauntlet_*.csv")):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        d = int(r["base_win"]) - float(r["base_hp_loss"]) - int(r["win"]) + float(r["hp_loss"])
        loo[(r["character"], r["card"])][r["seed"]].append(d)
lv = {}
for k, seeds in loo.items():
    per = [st.fmean(v) for v in seeds.values()]
    lv[k] = (st.fmean(per), st.stdev(per) / math.sqrt(len(per)) if len(per) > 1 else float("nan"), len(per))
lmed = st.median(v[0] for v in lv.values()) if lv else 0


def lrel(x):
    return 1 + 0.4 * (x - lmed) / sd


out = {}
for key, it in stage[1]["cards"].items():
    if it.get("sim_kind") == "basic":
        continue
    src, pool, nm = key.split("|")
    rels = [stage[a]["cards"].get(key, {}).get("rel_sim") for a in (1, 2, 3)]
    if any(r is None for r in rels):
        continue
    chars = list(it["sim_per_char"]) if it.get("sim_per_char") else [pool]
    # 共用卡：各角色分別加權後平均
    if it.get("sim_per_char"):
        per = []
        for ch in chars:
            rs = [stage[a]["cards"][key].get("sim_per_char", {}).get(ch, {}).get("rel") for a in (1, 2, 3)]
            if None not in rs:
                per.append(sum(w * r for w, r in zip(weights(ch, nm), rs)))
        rstage = st.fmean(per) if per else None
        w = [st.fmean(weights(ch, nm)[i] for ch in chars) for i in range(3)]
    else:
        w = weights(pool, nm)
        rstage = sum(a * b for a, b in zip(w, rels))
    e = {"rel_a1": rels[0], "rel_a2": rels[1], "rel_a3": rels[2], "stage_w": [round(x, 2) for x in w],
         "rel_stage": None if rstage is None else round(rstage, 3)}
    ls = [lv[(ch, nm)] for ch in chars if (ch, nm) in lv and lv[(ch, nm)][2] >= MIN_LOO]
    if ls:
        m = st.fmean(x[0] for x in ls)
        ses = [x[1] for x in ls if x[1] == x[1]]
        se = math.sqrt(sum(s * s for s in ses)) / len(ses) if ses else float("nan")
        e.update({"rel_loo": round(lrel(m), 3), "loo_se": None if se != se else round(0.4 * se / sd, 3), "loo_n": sum(x[2] for x in ls)})
    out[key] = e
json.dump({"meta": {"runs": RUNS.name, "loo_median": round(lmed, 4), "sd": sd}, "cards": out},
          open(HS / "stage_scores.json", "w", encoding="utf-8"), ensure_ascii=False, indent=0)
print(f"{len(out)} 張卡 → stage_scores.json；抽掉試煉 {sum('rel_loo' in v for v in out.values())} 張（中位數 {lmed:+.4f}）")
