"""把 HeadlessSim 單卡試煉（實際戰鬥模擬）的結果換算成「模擬相對強度」，寫入 output/sim.json，由 build_report.py 併入網頁。

試煉：每張卡加入起始牌組，以 bot（整回合規劃＋戰鬥搜尋＋各角色機制規則）打第 1 幕全部普通／菁英／Boss 遭遇，
與不加卡的基準配對比較，得到 Δ 效用（勝 1、敗 0，減去損失 HP 比例）。Hanna 的人偶使用「基準先帶 3 張人偶」的情境試煉。

換算（與網頁相對強度同一概念：原版同稀有度中位數 = 1.00）：
  rel_sim = 1 + 0.4 ×（Δ − 原版同稀有度 Δ 中位數）÷ 原版 Δ 標準差
共用卡（Common 卡池）取各 mod 角色試煉的平均。

用法：python tools/card_score/merge_sim.py → 再執行 build_report.py
"""
import csv
import json
import statistics as st
import sys
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
SUMMARY = HERE.parent / "HeadlessSim" / "output" / "gauntlet_summary.csv"
VANILLA = {"Ironclad", "Silent", "Regent", "Necrobinder", "Defect"}
BUCKETS = ("Common", "Uncommon", "Rare")

rows = list(csv.DictReader(open(SUMMARY, encoding="utf-8-sig")))
van = defaultdict(list)
for r in rows:
    if r["character"] in VANILLA and r["rarity"] in BUCKETS:
        van[r["rarity"]].append(float(r["delta_utility"]))
allv = [x for v in van.values() for x in v]
sd = st.pstdev(allv)
med = {b: st.median(v) for b, v in van.items()}
med_all = st.median(allv)


def rel(du, rarity):
    return 1 + 0.4 * (du - med.get(rarity, med_all)) / sd


data = json.load(open(HERE / "output" / "data.json", encoding="utf-8"))
pools = {(c["pool"], c["name"]) for c in data["cards"]}
by_name = defaultdict(list)  # 共用卡：同名在多個角色試煉
out = {}
# Mago 塔羅「牌組內有搭檔才加強」：以搭檔情境試煉（ctxgauntlet）與一般試煉各半計分（假設約一半機率持有搭檔）
# 搭檔情境試煉由 HeadlessSim/tarot_pairs.ps1 產生：ctxgauntlet_T_<卡名><張數>_HoshoMago_0of1.csv
pair_du = {}
for f in SUMMARY.parent.glob("ctxgauntlet_T_*_HoshoMago_0of1.csv"):
    card = f.name[len("ctxgauntlet_T_"):].split("_HoshoMago")[0].rstrip("0123456789")
    if True:
        d = [int(x["win"]) - float(x["hp_loss"]) - int(x["base_win"]) + float(x["base_hp_loss"])
             for x in csv.DictReader(open(f, encoding="utf-8"))]
        pair_du[card] = st.fmean(d)
for r in rows:
    du = float(r["delta_utility"])
    if r["character"] == "HoshoMago" and r["card"] in pair_du:
        du = (du + pair_du[r["card"]]) / 2
    item = {"rel_sim": round(rel(du, r["rarity"]), 3), "sim_du": round(du, 4), "sim_se": float(r["se"] or "nan"),
            "sim_dwin": float(r["delta_winrate"]), "sim_n": 1}
    if (r["character"], r["card"]) in pools:
        src = "original" if r["character"] in VANILLA else "mod"
        out[f"{src}|{r['character']}|{r['card']}"] = item
    else:
        by_name[r["card"]].append((r["character"], du, r["rarity"]))
for name, lst in by_name.items():
    for pool, src in (("Common", "mod"), ("Colorless", "original")):
        if (pool, name) in pools:
            chars = [x for x in lst if (x[0] in VANILLA) == (src == "original")]
            if not chars:
                continue
            du = st.fmean(x[1] for x in chars)
            out[f"{src}|{pool}|{name}"] = {"rel_sim": round(rel(du, chars[0][2]), 3), "sim_du": round(du, 4),
                                           "sim_se": float("nan"), "sim_dwin": float("nan"), "sim_n": len(chars)}
meta = {"vanilla_median": {b: round(v, 4) for b, v in med.items()}, "vanilla_sd": round(sd, 4), "n": len(out)}
json.dump({"meta": meta, "cards": out}, open(HERE / "output" / "sim.json", "w", encoding="utf-8"), ensure_ascii=False, indent=0)
sys.stdout.reconfigure(encoding="utf-8")
print(f"{len(out)} 張卡 → output/sim.json；原版中位數 {meta['vanilla_median']}，標準差 {sd:.4f}")
