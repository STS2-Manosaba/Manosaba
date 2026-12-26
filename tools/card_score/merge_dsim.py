"""把 HeadlessSim 的「實戰牌組快照試煉」（dgauntlet_*.csv）換算成模擬強度，寫入 output/sim.json，由 build_report.py 併入網頁。

試煉（Program.cs gauntlet --snap-dir）：基準牌組取自 bot 完整跑 A10 的第一幕 Boss 前牌組（含升級與遺物），
打第一幕菁英＋Boss 與第二幕全部遭遇；同一份牌組、同一種子，加卡與不加卡配對比較。
效用 u = 勝 1／敗 0 − 損失生命比例；Δu = 加卡 − 不加卡。

換算（原版同稀有度中位數 = 1.00）：rel = 1 + 0.4 ×（Δu − 原版同稀有度 Δu 中位數）÷ 原版 Δu 標準差
95% 區間：Δu ± 1.96 × 標準誤（以「每份牌組的平均 Δu」為單位計算，避免同一牌組內各場戰鬥相關造成低估）。
共用卡（Common／Colorless 卡池）取各角色試煉的平均。

用法：python tools/card_score/merge_dsim.py → python tools/card_score/build_report.py
"""
import csv
import glob
import json
import math
import os
import statistics as st
import sys
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / "HeadlessSim" / "output"
VANILLA = {"Ironclad", "Silent", "Regent", "Necrobinder", "Defect"}
BUCKETS = ("Common", "Uncommon", "Rare")


def kind(enc):
    return "boss" if enc.endswith("_BOSS") else "elite" if enc.endswith("_ELITE") else "normal"


# (角色, 卡) → 紀錄
recs = defaultdict(list)
rarity = {}
encs, snaps = set(), set()
for f in glob.glob(str(OUT / os.environ.get("DGAUNTLET_DIR", ".") / "dgauntlet_*.csv")):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        k = (r["character"], r["card"])
        rarity[k] = r["rarity"]
        recs[k].append(r)
        encs.add(r["encounter"]); snaps.add((r["character"], r["seed"]))


def stats(rows):
    du = [int(x["win"]) - float(x["hp_loss"]) - int(x["base_win"]) + float(x["base_hp_loss"]) for x in rows]
    per_seed = defaultdict(list)
    for x, d in zip(rows, du):
        per_seed[x["seed"]].append(d)
    seeds = [st.fmean(v) for v in per_seed.values()]
    se = st.stdev(seeds) / math.sqrt(len(seeds)) if len(seeds) > 1 else float("nan")
    by = {}
    for t in ("normal", "elite", "boss"):
        xs = [x for x in rows if kind(x["encounter"]) == t]
        if xs:
            by[t] = {"n": len(xs),
                     "base_win": round(st.fmean(int(x["base_win"]) for x in xs), 3),
                     "dwin": round(st.fmean(int(x["win"]) - int(x["base_win"]) for x in xs), 3),
                     "du": round(st.fmean(int(x["win"]) - float(x["hp_loss"]) - int(x["base_win"]) + float(x["base_hp_loss"]) for x in xs), 4)}
    return st.fmean(du), se, st.fmean(int(x["win"]) - int(x["base_win"]) for x in rows), by, len(per_seed)


S = {k: stats(v) for k, v in recs.items()}

# 基準修正（logit 敏感度）：各角色「不加卡」的基準勝率 p 不同，p 越接近 0 或 1，加一張卡能改變的勝率越小。
# 以 logit 斜率換算回 p = 0.5 的尺度：Δ × 0.25 /（p(1−p)），p 限制在 [0.1, 0.9]。
LOGIT = "--logit" in sys.argv   # 預設關：會放大強牌組的「稀釋」負值（蕾亞更低），改用下方共用卡錨定
base_p = {}
for ch in {c for c, _ in recs}:
    seen = {}
    for (c2, _), rows in recs.items():
        if c2 == ch:
            for x in rows:
                seen[(x["seed"], x["encounter"])] = int(x["base_win"])
    base_p[ch] = st.fmean(seen.values())
if LOGIT:
    def fac(ch):
        p = min(0.9, max(0.1, base_p[ch]))
        return 0.25 / (p * (1 - p))
    S = {k: (s[0] * fac(k[0]), s[1] * fac(k[0]), s[2] * fac(k[0]), s[3], s[4]) for k, s in S.items()}

# 共用卡錨定（預設）：同一批共用卡（Common 卡池）在每個 mod 角色牌組裡都測過。
# 角色偏移 = 該角色共用卡 Δu 與各角色同卡 Δu 中位數之差的中位數。牌組強（加卡＝稀釋）偏移為負，牌組弱（任何補強都有用）偏移為正。
# 各角色的 Δu 扣掉偏移，讓不同角色的分數在同一把尺上。原版角色以無色卡為量尺；沒有量尺資料的角色偏移 0。
ANCHOR = "--no-anchor" not in sys.argv
_data0 = json.load(open(HERE / "output" / "data.json", encoding="utf-8"))
SHARED = {c["name"] for c in _data0["cards"] if c["pool"] in ("Common", "Colorless")}
# 拿不到共用卡的角色（瑪格：卡池不含共用卡，獎勵全換成塔羅牌）：共用卡只當對齊量尺（算偏移），
# 不參與各卡的跨角色中位數，算完偏移後丟掉（不計入共用卡分數與角色分項）
NO_SHARED = {"HoshoMago"}
offset = {}
if ANCHOR:
    have = {ch for ch, card in S if card in SHARED}
    common_cards = set.intersection(*[{card for c2, card in S if c2 == ch and card in SHARED} for ch in have]) if have else set()
    gmed = {card: st.median(S[(ch, card)][0] for ch in have - NO_SHARED) for card in common_cards}
    for ch in have:
        offset[ch] = st.median(S[(ch, card)][0] - gmed[card] for card in common_cards)
    S = {k: (s[0] - offset.get(k[0], 0.0),) + s[1:] for k, s in S.items()}
    print("角色偏移:", {ch: round(v, 4) for ch, v in sorted(offset.items())})
S = {k: v for k, v in S.items() if not (k[0] in NO_SHARED and k[1] in SHARED)}
van = defaultdict(list)
for (ch, card), s in S.items():
    if ch in VANILLA and rarity[(ch, card)] in BUCKETS:
        van[rarity[(ch, card)]].append(s[0])
allv = [x for v in van.values() for x in v]
sd = st.pstdev(allv)
med = {b: st.median(v) for b, v in van.items()}
med_all = st.median(allv)


def rel(du, rar):
    return 1 + 0.4 * (du - med.get(rar, med_all)) / sd


data = json.load(open(HERE / "output" / "data.json", encoding="utf-8"))
pools = {(c["pool"], c["name"]) for c in data["cards"]}
out, shared = {}, defaultdict(list)


def item(du, se, dwin, by, nseed, rar, chars=1):
    lo = rel(du - 1.96 * se, rar) if se == se else None
    hi = rel(du + 1.96 * se, rar) if se == se else None
    return {"rel_sim": round(rel(du, rar), 3), "rel_lo": None if lo is None else round(lo, 3), "rel_hi": None if hi is None else round(hi, 3),
            "sim_du": round(du, 4), "sim_se": None if se != se else round(se, 4), "sim_dwin": round(dwin, 4),
            "sim_by": by, "sim_snaps": nseed, "sim_chars": chars}


# 不在卡牌圖鑑（shouldShowInCardLibrary: false）的卡只會由其他卡在戰鬥中生成（例如出路＝小紙條 10% 生成的特殊勝利），
# 不能經由獎勵／商店進牌組；直接加進牌組測試沒有意義，排除。
import re
NONLIB = {p.stem for p in (HERE.parents[1] / "Manosaba" / "Characters").rglob("*.cs")
          if re.search(r"shouldShowInCardLibrary(:|\s*=)\s*false", p.read_text(encoding="utf-8", errors="ignore"))}
# 有特殊取得條件、不會出現在獎勵中的卡：世界（集滿其餘 21 種塔羅牌後由塔羅牌組遺物加入；抽牌堆空時打出即勝利）
NONLIB |= {"TheWorld"}
S = {k: v for k, v in S.items() if k[1] not in NONLIB}
excluded = sorted({c for _, c in recs} & NONLIB)

for (ch, card), s in S.items():
    if (ch, card) in pools:
        out[f"{'original' if ch in VANILLA else 'mod'}|{ch}|{card}"] = item(*s, rarity[(ch, card)])
    else:
        shared[card].append((ch, s, rarity[(ch, card)]))
for card, lst in shared.items():
    for pool, src in (("Common", "mod"), ("Colorless", "original")):
        if (pool, card) not in pools:
            continue
        xs = [x for x in lst if (x[0] in VANILLA) == (src == "original")]
        if not xs:
            continue
        du = st.fmean(x[1][0] for x in xs)
        ses = [x[1][1] for x in xs if x[1][1] == x[1][1]]
        se = math.sqrt(sum(e * e for e in ses)) / len(ses) if ses else float("nan")
        dwin = st.fmean(x[1][2] for x in xs)
        it = item(du, se, dwin, xs[0][1][3], xs[0][1][4], xs[0][2], chars=len(xs))
        # 各角色自己的分數（共用卡對不同角色價值不同）：網頁的角色分項與「含共用卡」角色統計使用
        per = {}
        for ch, s, rar in xs:
            e = s[1] if s[1] == s[1] else None
            per[ch] = {"rel": round(rel(s[0], rar), 3),
                       "lo": None if e is None else round(rel(s[0] - 1.96 * e, rar), 3),
                       "hi": None if e is None else round(rel(s[0] + 1.96 * e, rar), 3)}
        it["sim_per_char"] = per
        out[f"{src}|{pool}|{card}"] = it

# 基本卡（起始牌組卡）：來自 bgauntlet_*.csv（gauntlet --basic）。在 A10 起始牌組中分別「多放一張」與「抽掉一張」，
# 打第一幕全部遭遇；邊際價值 = (Δu(多一張) − Δu(少一張)) ÷ 2，以每個種子為單位求平均與標準誤。
# 換算：原版五角色起始卡邊際價值的中位數 = 1.00，rel = 1 + 0.4 ×（值 − 中位數）÷ 標準差（與其他稀有度同形式，但尺度各自獨立）。
B_NOTE = ("基本卡用另一套試煉：在 A10 起始牌組中分別「多放一張」和「抽掉一張」，打第一幕全部遭遇，"
          "取兩者差的一半作為這張卡的邊際價值。1.00 = 原版角色起始卡的中位數；和其他稀有度（第一幕結束時的實戰牌組試煉）不能直接比較。")
bre = defaultdict(lambda: defaultdict(lambda: {"+1": [], "-1": []}))   # (角色, 卡) → 種子 → {±1: [Δu]}
bw = defaultdict(lambda: {"+1": [], "-1": []})
for f in glob.glob(str(OUT / "bgauntlet_*.csv")):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        card, tag = r["card"][:-2], r["card"][-2:]
        d = int(r["win"]) - float(r["hp_loss"]) - int(r["base_win"]) + float(r["base_hp_loss"])
        bre[(r["character"], card)][r["seed"]][tag].append(d)
        bw[(r["character"], card)][tag].append(int(r["win"]) - int(r["base_win"]))
bval = {}
for k, seeds in bre.items():
    per = [(st.fmean(s["+1"]) - st.fmean(s["-1"])) / 2 for s in seeds.values() if s["+1"] and s["-1"]]
    if len(per) < 2:
        continue
    dwin = (st.fmean(bw[k]["+1"]) - st.fmean(bw[k]["-1"])) / 2
    bval[k] = (st.fmean(per), st.stdev(per) / math.sqrt(len(per)), dwin, len(per),
               st.fmean(x for s in seeds.values() for x in s["+1"]), st.fmean(x for s in seeds.values() for x in s["-1"]))
bvan = [v[0] for (ch, _), v in bval.items() if ch in VANILLA]
if len(bvan) >= 3:
    bmed, bsd = st.median(bvan), st.pstdev(bvan) or 1e-9
    brel = lambda x: 1 + 0.4 * (x - bmed) / bsd
    for (ch, card), (v, se, dwin, n, dp, dm) in bval.items():
        if (ch, card) not in pools:
            continue
        out[f"{'original' if ch in VANILLA else 'mod'}|{ch}|{card}"] = {
            "rel_sim": round(brel(v), 3), "rel_lo": round(brel(v - 1.96 * se), 3), "rel_hi": round(brel(v + 1.96 * se), 3),
            "sim_du": round(v, 4), "sim_se": round(se, 4), "sim_dwin": round(dwin, 4), "sim_by": {},
            "sim_snaps": n, "sim_chars": 1, "sim_kind": "basic", "sim_plus": round(dp, 4), "sim_minus": round(dm, 4),
            "sim_note": B_NOTE}
    print(f"基本卡 {sum(1 for k in out.values() if k.get('sim_kind') == 'basic')} 張；原版起始卡邊際價值中位數 {bmed:+.4f}、標準差 {bsd:.4f}")

# 各角色 A10 實戰表現（快照來源的完整跑局）：第一幕通過率、通關率、起始牌組階段（前兩場普通戰）平均損失生命比例
perf = {}
def _latest_runs():
    """最新一輪完整跑局資料夾 finalN_a10（N 最大）。"""
    ds = [d for d in OUT.glob("final*_a10") if d.is_dir() and re.fullmatch(r"final(\d+)_a10", d.name)]
    return max(ds, key=lambda d: int(re.fullmatch(r"final(\d+)_a10", d.name).group(1))).name if ds else "final4_a10"


RUNS = OUT / (os.environ.get("PERF_RUNS") or _latest_runs())
for f in RUNS.glob("*.json"):
    rs = json.load(open(f, encoding="utf-8"))
    first2 = []
    for r in rs:
        ms = [x for x in r["Rooms"] if x["Act"] == 1 and x["Type"] == "Monster"][:2]
        first2 += [max(0, x["HpBefore"] - x["HpAfter"]) / max(1, r["MaxHp"]) for x in ms]
    import datetime
    perf[f.stem] = {"runs": len(rs), "updated": datetime.datetime.fromtimestamp(f.stat().st_mtime).strftime("%m/%d %H:%M"),
                    "act1": round(sum(r["BossesKilled"] >= 1 for r in rs) / len(rs), 3),
                    "win": round(sum(r["Won"] for r in rs) / len(rs), 3),
                    "first2": round(st.fmean(first2), 3) if first2 else None}
# 完整跑局資料（finalN_a10，約 130 MB）不進 git：別人的電腦上只有自己重跑過的角色。
# 缺的角色沿用 git 裡現有 sim.json 的實戰表現，避免重建網頁時把其他角色的資料洗掉。
_prev = HERE / "output" / os.environ.get("SIM_OUT", "sim.json")
if _prev.exists():
    for ch, v in json.load(open(_prev, encoding="utf-8")).get("meta", {}).get("perf", {}).items():
        perf.setdefault(ch, v)

meta = {"method": "snapshot", "built": __import__("datetime").date.today().isoformat(), "logit": LOGIT, "anchor": ANCHOR, "offset": {k: round(v, 4) for k, v in offset.items()},"base_win": {k: round(v, 3) for k, v in base_p.items()},"asc": 10, "encounters": len(encs), "perf": perf, "perf_source": RUNS.name,
        "snaps": round(len(snaps) / max(1, len({c for c, _ in snaps}))), "vanilla_median": {b: round(v, 4) for b, v in med.items()},
        "vanilla_sd": round(sd, 4), "n": len(out)}
# SIM_OUT：輸出檔名（分階段試煉另存 sim_a1.json 等，預設 sim.json）
json.dump({"meta": meta, "cards": out}, open(HERE / "output" / os.environ.get("SIM_OUT", "sim.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=0)
sys.stdout.reconfigure(encoding="utf-8")
print("排除生成卡:", excluded)
print(f"{len(out)} 張卡 → output/sim.json；遭遇 {meta['encounters']}、每角色快照 {meta['snaps']}；原版中位數 {meta['vanilla_median']}，標準差 {sd:.4f}")
