"""把 HeadlessSim midscan（整局中途加卡試驗）換算成「實戰強度」，寫入 output/midscan.json，由 build_report.py 併入網頁。

試驗（HeadlessSim midscan，tools/HeadlessSim/midscan_all.ps1）：每個種子在第 2～35 層之間固定抽一層，
在進入那一層前把這張卡加進牌組，跑完整 A10 冒險；同一種子不加卡再跑一次，兩者整局分數相減。
整局分數 = 到達層數 + 每幕 Boss 10 + 通關 30 + 剩餘生命比例（RunResult.Score）。
只計入「基準局有活到加卡那一層」的種子（沒活到就不會拿到這張卡）。
換算：原版 5 角色同稀有度卡 Δ 的中位數 = 1.00，rel = 1 + 0.4 ×（Δ − 中位數）÷ 原版標準差（與快照試煉同形式）。
分期：加卡層數 2～16（第一幕拿到）、17～35（第二幕拿到）各自的 Δ。

用法：python tools/card_score/merge_midscan.py [HeadlessSim/output 下的資料夾，預設 midscan_a1]
"""
import csv
import glob
import json
import math
import statistics as st
import sys
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / "HeadlessSim" / "output"
tag = sys.argv[1] if len(sys.argv) > 1 else "midscan_a1"
VANILLA = {"Ironclad", "Silent", "Defect", "Regent", "Necrobinder"}
BUCKETS = ("Common", "Uncommon", "Rare")
ACT1_LAST = 16

data = json.load(open(HERE / "output" / "data.json", encoding="utf-8"))
pools = {(c["pool"], c["name"]): c for c in data["cards"]}
rar_of = {}
for c in data["cards"]:
    rar_of.setdefault(c["name"], c.get("rarity"))

rows = defaultdict(list)   # (char, card) -> [(delta, dwin, add_floor)]
reach = defaultdict(lambda: [0, 0])
for f in glob.glob(str(OUT / tag / "midscan_*.csv")):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        k = (r["char"], r["card"])
        af, bf, bw = int(r["add_floor"]), int(r["base_floor"]), r["base_won"] == "1"
        reach[k][1] += 1
        if bf < af and not bw:
            continue
        reach[k][0] += 1
        rows[k].append((float(r["card_score"]) - float(r["base_score"]), int(r["card_won"]) - int(r["base_won"]), af))


def summary(xs):
    d = [x[0] for x in xs]
    se = st.stdev(d) / math.sqrt(len(d)) if len(d) > 1 else float("nan")
    by = {}
    for name, lo, hi in (("act1", 2, ACT1_LAST), ("act2", ACT1_LAST + 1, 99)):
        ys = [x[0] for x in xs if lo <= x[2] <= hi]
        if ys:
            by[name] = {"n": len(ys), "d": round(st.fmean(ys), 3),
                        "se": round(st.stdev(ys) / math.sqrt(len(ys)), 3) if len(ys) > 1 else None}
    return st.fmean(d), se, st.fmean(x[1] for x in xs), by, len(d)


S = {k: summary(v) for k, v in rows.items() if len(v) >= 5}
van = defaultdict(list)
for (ch, card), s in S.items():
    if ch in VANILLA and rar_of.get(card) in BUCKETS:
        van[rar_of[card]].append(s[0])
allv = [x for v in van.values() for x in v]
if len(allv) < 10:
    # 還沒有原版角色資料：暫以 mod 角色同稀有度卡為基準（網頁註明）
    for (ch, card), s in S.items():
        if rar_of.get(card) in BUCKETS:
            van[rar_of[card]].append(s[0])
    allv = [x for v in van.values() for x in v]
    anchor = "mod"
else:
    anchor = "vanilla"
sd = st.pstdev(allv) or 1.0
med = {b: st.median(v) for b, v in van.items()}
med_all = st.median(allv)
rel = lambda du, rar: 1 + 0.4 * (du - med.get(rar, med_all)) / sd


def item(s, rar, chars=1):
    du, se, dwin, by, n = s
    ok = se == se
    return {"run_rel": round(rel(du, rar), 3), "run_lo": round(rel(du - 1.96 * se, rar), 3) if ok else None,
            "run_hi": round(rel(du + 1.96 * se, rar), 3) if ok else None, "run_d": round(du, 3),
            "run_se": round(se, 3) if ok else None, "run_dwin": round(dwin, 4), "run_by": by, "run_n": n, "run_chars": chars,
            "run_a1": round(rel(by["act1"]["d"], rar), 3) if by.get("act1", {}).get("n", 0) >= 10 else None,
            "run_a2": round(rel(by["act2"]["d"], rar), 3) if by.get("act2", {}).get("n", 0) >= 10 else None}


out, shared = {}, defaultdict(list)
for (ch, card), s in S.items():
    if (ch, card) in pools:
        out[f"{'original' if ch in VANILLA else 'mod'}|{ch}|{card}"] = item(s, rar_of.get(card))
    else:
        shared[card].append((ch, s))
for card, lst in shared.items():
    for pool, src in (("Common", "mod"), ("Colorless", "original")):
        if (pool, card) not in pools:
            continue
        xs = [x for x in lst if (x[0] in VANILLA) == (src == "original")]
        if not xs:
            continue
        rar = rar_of.get(card)
        du = st.fmean(x[1][0] for x in xs)
        ses = [x[1][1] for x in xs if x[1][1] == x[1][1]]
        se = math.sqrt(sum(e * e for e in ses)) / len(ses) if ses else float("nan")
        by = {}
        for ph in ("act1", "act2"):
            ps = [x[1][3][ph] for x in xs if ph in x[1][3]]
            if ps:
                by[ph] = {"n": sum(p["n"] for p in ps), "d": round(st.fmean(p["d"] for p in ps), 3), "se": None}
        it = item((du, se, st.fmean(x[1][2] for x in xs), by, sum(x[1][4] for x in xs)), rar, chars=len(xs))
        it["run_per_char"] = {ch: {"rel": round(rel(s[0], rar), 3),
                                   "lo": round(rel(s[0] - 1.96 * s[1], rar), 3) if s[1] == s[1] else None,
                                   "hi": round(rel(s[0] + 1.96 * s[1], rar), 3) if s[1] == s[1] else None} for ch, s in xs}
        out[f"{src}|{pool}|{card}"] = it

meta = {"tag": tag, "anchor": anchor, "median": {b: round(v, 3) for b, v in med.items()}, "sd": round(sd, 3),
        "n_cards": len(out), "seeds": max((reach[k][1] for k in reach), default=0),
        "reach": {ch: round(sum(v[0] for k, v in reach.items() if k[0] == ch) / max(1, sum(v[1] for k, v in reach.items() if k[0] == ch)), 3)
                  for ch in sorted({k[0] for k in reach})}}
json.dump({"meta": meta, "cards": out}, open(HERE / "output" / "midscan.json", "w", encoding="utf-8"), ensure_ascii=False, indent=0)
sys.stdout.reconfigure(encoding="utf-8")
print(f"{len(out)} 張卡 → output/midscan.json；基準 {anchor}，中位數 {meta['median']}，標準差 {sd:.3f}")
