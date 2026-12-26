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
basef = {}   # (char, seed) -> 不拿卡的基準局 (score, won, floor)
for f in glob.glob(str(OUT / tag / "midscan_*.csv")):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        k = (r["char"], r["card"])
        af, bf, bw = int(r["add_floor"]), int(r["base_floor"]), r["base_won"] == "1"
        reach[k][1] += 1
        basef[(r["char"], r["seed"])] = (float(r["base_score"]), bw, bf)
        if bf < af and not bw:
            continue
        reach[k][0] += 1
        rows[k].append((float(r["card_score"]) - float(r["base_score"]), int(r["card_won"]) - int(r["base_won"]), af,
                        float(r["card_score"]), int(r["card_won"]), int(r["base_won"])))


def summary(xs):
    d = [x[0] for x in xs]
    se = st.stdev(d) / math.sqrt(len(d)) if len(d) > 1 else float("nan")
    by = {}
    for name, lo, hi in (("act1", 2, ACT1_LAST), ("act2", ACT1_LAST + 1, 99)):
        ys = [x[0] for x in xs if lo <= x[2] <= hi]
        if ys:
            by[name] = {"n": len(ys), "d": round(st.fmean(ys), 3),
                        "se": round(st.stdev(ys) / math.sqrt(len(ys)), 3) if len(ys) > 1 else None}
    # 後三項：拿到這張卡那些局的平均整局分數、通關率，以及同一批種子不拿卡的通關率
    return (st.fmean(d), se, st.fmean(x[1] for x in xs), by, len(d),
            st.fmean(x[3] for x in xs), st.fmean(x[4] for x in xs), st.fmean(x[5] for x in xs))


S = {k: summary(v) for k, v in rows.items() if len(v) >= 5}
# 原始 CSV 很大（數百 MB，不進 git）。midscan.json 的 "raw" 保存每張卡的統計與基準局，
# 本機沒有某角色的 CSV 時沿用上次的統計；apply.ps1 只重跑一位角色，其他角色照樣保留，校正仍用全部角色。
bstat = {}
for ch in {k[0] for k in basef}:
    bs = [v for k, v in basef.items() if k[0] == ch]
    bstat[ch] = {"n": len(bs), "win": st.fmean(v[1] for v in bs), "score": st.fmean(v[0] for v in bs), "floor": st.fmean(v[2] for v in bs)}
_old = HERE / "output" / "midscan.json"
if _old.exists():
    _raw = json.loads(_old.read_text(encoding="utf-8")).get("raw", {})
    have = {k[0] for k in basef}
    for key, v in _raw.get("cards", {}).items():
        ch, card = key.split("|")
        if ch not in have and len(v) >= 8:
            S[(ch, card)] = (v[0], v[1] if v[1] is not None else float("nan"), *v[2:8])
    for key, v in _raw.get("reach", {}).items():
        ch, card = key.split("|")
        if ch not in have:
            reach[(ch, card)] = v
    for ch, v in _raw.get("base", {}).items():
        if ch not in have:
            bstat[ch] = v
# 隨機選牌資料（tools/card_values/fit.py --write → output/pick_stats.json）：量的是同一件事（拿到這張卡比不拿多幾分），
# 誤差約為逐張掃描的三分之一。有這份資料的卡一律改用它；其餘（原版角色、不會出現在卡牌獎勵的卡）沿用中途加卡掃描。
_ps = HERE / "output" / "pick_stats.json"
from_picks = set()
if _ps.exists():
    _p = json.loads(_ps.read_text(encoding="utf-8"))
    for key, v in _p["cards"].items():
        ch, card = key.split("|")
        S[(ch, card)] = (v[0], v[1], *v[2:8])
        reach[(ch, card)] = [v[4], v[4]]
        from_picks.add((ch, card))
    bstat.update(_p["base"])
raw = {"cards": {f"{c}|{k}": [s[0], s[1] if s[1] == s[1] else None, *s[2:8]] for (c, k), s in S.items() if (c, k) not in from_picks},
       "reach": {f"{c}|{k}": v for (c, k), v in reach.items() if (c, k) not in from_picks}, "base": bstat}
# 每位角色各自校正：1.00 = 該角色可拿到的卡（專屬＋共用）同稀有度中位數。
# 強角色加卡容易到頂、弱角色容易受益，跨角色直接比 Δ 會混進角色強弱。
anchor = "per_char"
bych = defaultdict(lambda: defaultdict(list))
for (ch, card), s in S.items():
    if rar_of.get(card) in BUCKETS + ("Ancient",):   # 寶生瑪格卡池全是 Ancient
        bych[ch][rar_of[card]].append(s[0])
med = {}
for ch, b in bych.items():
    allc = [x for v in b.values() for x in v]
    med[ch] = {r: st.median(v) if len(v) >= 5 else st.median(allc) for r, v in b.items()}
    med[ch]["_all"] = st.median(allc)
resid = [s[0] - med[ch].get(rar_of.get(card), med[ch]["_all"]) for (ch, card), s in S.items() if ch in med]
sd = st.pstdev(resid) or 1.0
rel = lambda du, rar, ch: 1 + 0.4 * (du - med.get(ch, {}).get(rar, med.get(ch, {}).get("_all", 0))) / sd


def item(s, rar, ch, chars=1):
    du, se, dwin, by, n = s[:5]
    ok = se == se
    return {"run_rel": round(rel(du, rar, ch), 3), "run_lo": round(rel(du - 1.96 * se, rar, ch), 3) if ok else None,
            "run_hi": round(rel(du + 1.96 * se, rar, ch), 3) if ok else None, "run_d": round(du, 3),
            "run_se": round(se, 3) if ok else None, "run_dwin": round(dwin, 4), "run_by": by, "run_n": n, "run_chars": chars,
            "run_a1": round(rel(by["act1"]["d"], rar, ch), 3) if by.get("act1", {}).get("n", 0) >= 10 else None,
            "run_a2": round(rel(by["act2"]["d"], rar, ch), 3) if by.get("act2", {}).get("n", 0) >= 10 else None}


out, shared = {}, defaultdict(list)
for (ch, card), s in S.items():
    if (ch, card) in pools:
        out[f"{'original' if ch in VANILLA else 'mod'}|{ch}|{card}"] = item(s, rar_of.get(card), ch)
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
        # 共用卡：各角色先各自校正，再平均（rel 是線性的，等同平均校正後的 Δ）
        per = [(ch, s, item(s, rar, ch)) for ch, s in xs]
        m = lambda f: st.fmean(f(p) for p in per)
        ses = [s[1] for _, s, _ in per if s[1] == s[1]]
        se = math.sqrt(sum(e * e for e in ses)) / len(ses) if ses else float("nan")
        rr = m(lambda p: p[2]["run_rel"])
        half = 1.96 * 0.4 * se / sd if se == se else None
        by = {}
        for ph in ("act1", "act2"):
            ps = [p[1][3][ph] for p in per if ph in p[1][3]]
            if ps:
                by[ph] = {"n": sum(p["n"] for p in ps), "d": round(st.fmean(p["d"] for p in ps), 3), "se": None}
        ph = lambda k: (lambda v: round(st.fmean(v), 3) if v else None)([p[2][k] for p in per if p[2][k] is not None])
        it = {"run_rel": round(rr, 3), "run_lo": round(rr - half, 3) if half is not None else None,
              "run_hi": round(rr + half, 3) if half is not None else None, "run_d": round(m(lambda p: p[1][0]), 3),
              "run_se": round(se, 3) if se == se else None, "run_dwin": round(m(lambda p: p[1][2]), 4), "run_by": by,
              "run_n": sum(p[1][4] for p in per), "run_chars": len(per), "run_a1": ph("run_a1"), "run_a2": ph("run_a2")}
        it["run_per_char"] = {ch: {"rel": i["run_rel"], "lo": i["run_lo"], "hi": i["run_hi"]} for ch, _, i in per}
        out[f"{src}|{pool}|{card}"] = it

# ---- 跨角色強度：以「同一角色身上的共用卡」當共同量尺 ----
# 共用卡每位角色都測過；強角色加卡容易到頂，共用卡的 Δ 也會一起被壓縮。
# run_x = 1 + 0.4 × (Δ − 該角色共用卡 Δ 中位數) ÷ 該角色共用卡 Δ 標準差：1.00 = 該角色身上的典型共用卡，
# 位置與幅度都用同角色的共用卡校正，所以不同角色的專屬卡可以互相比較。
yard = defaultdict(list)
for card, lst in shared.items():
    for ch, s in lst:
        yard[ch].append(s[0])
ystat = {ch: (st.median(v), st.pstdev(v) or 1.0) for ch, v in yard.items() if len(v) >= 10}
xrel = lambda du, ch: 1 + 0.4 * (du - ystat[ch][0]) / ystat[ch][1] if ch in ystat else None
for key, it in out.items():
    src, ch, card = key.split("|")
    if it.get("run_per_char"):
        xs = []
        for c, s in shared.get(card, []):
            if c in it["run_per_char"] and c in ystat:
                x = xrel(s[0], c)
                it["run_per_char"][c]["x"] = round(x, 3)   # 網頁「含共用卡」時用該角色身上的跨角色分數
                xs.append(x)
        it["run_x"] = round(st.fmean(xs), 3) if xs else None
    else:
        x = xrel(it["run_d"], ch)
        it["run_x"] = round(x, 3) if x is not None else None

# ---- 拿到後表現與卡本身貢獻 ----
# 拿到後表現（run_pwin / run_pscore）：拿到這張卡那些局的通關率與平均整局分數。包含角色本身多強，最直觀，
#   但不能用來判斷這張卡要不要調整。
# 卡本身貢獻（run_c）：對數勝算（logit）尺度的通關率提升 = logit(拿到後通關率) − logit(同一批種子不拿卡的通關率)。
#   logit 會攤平到頂效應：同樣 +0.3，67% 的角色變 73%，3% 的角色變 4%，代表同等的實力。
#   網頁顯示成 run_c50 = 「若是通關率 50% 的角色，拿到後通關率提高幾個百分點」。
#   基準局通關不到 5 局的角色 logit 太不穩，改用整局分數差 × 全體迴歸斜率（logit 對整局分數差）估計（run_cest = true）。
def lg(p, n):
    return math.log((p * n + 0.5) / (n - p * n + 0.5))


lgc = {k: lg(s[6], s[4]) - lg(s[7], s[4]) for k, s in S.items() if s[7] * s[4] >= 5}
_den = sum(S[k][0] ** 2 for k in lgc)
slope = sum(lgc[k] * S[k][0] for k in lgc) / _den if _den else 0.0
contrib = lambda k: (lgc[k], False) if k in lgc else (slope * S[k][0], True)
c50 = lambda c: 1 / (1 + math.exp(-c)) - 0.5
for key, it in out.items():
    src, ch, card = key.split("|")
    if it.get("run_per_char"):
        pw, ps, cs, ests = [], [], [], []
        for c, s in shared.get(card, []):
            if c not in it["run_per_char"]:
                continue
            cv, est = contrib((c, card))
            it["run_per_char"][c].update({"pwin": round(s[6], 4), "pscore": round(s[5], 2), "c50": round(c50(cv), 4)})
            pw.append(s[6]); ps.append(s[5]); cs.append(c50(cv)); ests.append(est)
        if pw:
            it.update({"run_pwin": round(st.fmean(pw), 4), "run_pscore": round(st.fmean(ps), 2),
                       "run_c50": round(st.fmean(cs), 4), "run_cest": all(ests)})
    else:
        s = S[(ch, card)]
        cv, est = contrib((ch, card))
        it.update({"run_pwin": round(s[6], 4), "run_pscore": round(s[5], 2), "run_bwin": round(s[7], 4),
                   "run_c": round(cv, 4), "run_c50": round(c50(cv), 4), "run_cest": est})

# ---- 角色強度：不拿任何卡的基準局 ----
chars = {}
for ch in sorted(bstat):
    b = bstat[ch]
    own = [it["run_x"] for key, it in out.items() if key.split("|")[1] == ch and it.get("run_x") is not None]
    chars[ch] = {"vanilla": ch in VANILLA, "n": b["n"], "win": round(b["win"], 4),
                 "score": round(b["score"], 2), "floor": round(b["floor"], 2),
                 "pool_x": round(st.median(own), 3) if own else None, "pool_n": len(own),
                 "pool_pwin": (lambda v: round(st.median(v), 4) if v else None)([it["run_pwin"] for key, it in out.items() if key.split("|")[1] == ch and it.get("run_pwin") is not None]),
                 "pool_c50": (lambda v: round(st.median(v), 4) if v else None)([it["run_c50"] for key, it in out.items() if key.split("|")[1] == ch and it.get("run_c50") is not None]),
                 "c_est": b["win"] * b["n"] < 5,
                 "yard_med": round(ystat[ch][0], 3) if ch in ystat else None, "yard_sd": round(ystat[ch][1], 3) if ch in ystat else None}

meta = {"tag": tag, "chars": chars, "c_slope": round(slope, 4), "anchor": anchor, "median": {ch: {b: round(v, 3) for b, v in m.items()} for ch, m in med.items()}, "sd": round(sd, 3),
        "n_cards": len(out), "seeds": max((reach[k][1] for k in reach), default=0),
        "reach": {ch: round(sum(v[0] for k, v in reach.items() if k[0] == ch) / max(1, sum(v[1] for k, v in reach.items() if k[0] == ch)), 3)
                  for ch in sorted({k[0] for k in reach})}}
json.dump({"meta": meta, "cards": out, "raw": raw}, open(HERE / "output" / "midscan.json", "w", encoding="utf-8"), ensure_ascii=False, indent=0)
sys.stdout.reconfigure(encoding="utf-8")
print(f"{len(out)} 張卡 → output/midscan.json；基準 {anchor}，中位數 {meta['median']}，標準差 {sd:.3f}")
