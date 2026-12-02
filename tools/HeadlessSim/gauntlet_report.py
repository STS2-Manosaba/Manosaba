"""彙整單卡試煉結果，與 card_score 靜態評分比較，並輸出 bot 用的模擬品質值。

輸入：tools/HeadlessSim/output/gauntlet_*.csv（run_gauntlet.ps1 產生）
輸出：
  output/gauntlet_summary.csv   每張卡（角色 × 卡）的 Δ 效用、標準誤、Δ 勝率、Δ 回合、靜態 relative
  output/gauntlet_report.md     各角色排名、與靜態評分的相關、差距最大的卡
  output/card_sim_values.json   bot 選牌用的模擬品質（同角色卡池內 z 分數換算，≈1 為平均）

用法：python tools/HeadlessSim/gauntlet_report.py
"""
from __future__ import annotations

import csv
import glob
import json
import math
import statistics
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE / "output"
STATIC = HERE.parent / "card_score" / "output" / "cards.csv"


MOD_SRC = HERE.parent.parent / "Manosaba"
# 需要玩家即時操作（按鍵格擋等）的卡：bot 無法模擬，結果不代表強度
REALTIME = {"WitchIslandExpedition": "需即時按鍵格擋，bot 無法操作"}


def excluded_cards() -> dict[str, str]:
    """掃描 mod 原始碼：多人專用卡（單人不會出現）與需即時操作的卡。"""
    import re
    res = dict(REALTIME)
    for p in MOD_SRC.rglob("*.cs"):
        text = p.read_text(encoding="utf-8", errors="ignore")
        if "CardMultiplayerConstraint.MultiplayerOnly" in text:
            for m in re.finditer(r"class\s+(\w+)\s*:", text):
                res.setdefault(m.group(1), "多人專用（單人模式不會出現）")
    return res


def utility(win: int, loss: float) -> float:
    return (1 - loss) if win else -0.5


def load_static() -> dict[str, dict]:
    res = {}
    if STATIC.exists():
        with open(STATIC, encoding="utf-8-sig") as f:
            for r in csv.DictReader(f):
                res[r["name"]] = r
    return res


def merge_bias() -> None:
    """learnbias 的分片結果 → output/play_bias.json（只記非 0 的傾向）。"""
    files = glob.glob(str(OUT / "bias_*of*.csv"))
    if not files:
        return
    bias: dict[str, dict[str, float]] = defaultdict(dict)
    counts = defaultdict(int)
    for path in files:
        with open(path, encoding="utf-8") as f:
            for r in csv.DictReader(f):
                b = float(r["best_bias"])
                counts[b] += 1
                if b != 0:
                    bias[r["character"]][r["card"]] = b
    with open(OUT / "play_bias.json", "w", encoding="utf-8") as f:
        json.dump(bias, f, ensure_ascii=False, indent=1)
    print(f"play_bias.json: {dict(counts)}")


CONTEXT = [("TonoHanna", "Puppet3", "Puppet")]  # (角色, 情境試煉標籤, 卡名篩選)


def main() -> None:
    merge_bias()
    # (char, card) -> seed -> list of Δu ; plus Δwin, Δturns
    du = defaultdict(lambda: defaultdict(list))
    dwin = defaultdict(list)
    dturn = defaultdict(list)
    meta = {}
    for path in glob.glob(str(OUT / "gauntlet_*of*.csv")):
        with open(path, encoding="utf-8") as f:
            for r in csv.DictReader(f):
                key = (r["character"], r["card"])
                meta[key] = (r["rarity"], r["type"], r["cost"])
                d = utility(int(r["win"]), float(r["hp_loss"])) - utility(int(r["base_win"]), float(r["base_hp_loss"]))
                du[key][r["seed"]].append(d)
                dwin[key].append(int(r["win"]) - int(r["base_win"]))
                dturn[key].append(int(r["turns"]) - int(r["base_turns"]))
    if not du:
        print("沒有試煉資料")
        return
    # 情境覆寫：同類卡越多越強的卡（例如 Hanna 的人偶）改用情境試煉（基準牌組先帶同類卡）的 Δ。
    # 驗證（Hanna，基準先帶 3 張人偶）：人偶平均 Δ +0.049 → +0.164，其他卡 +0.090 → +0.092（不變）。
    for (c, tag, name_filter) in CONTEXT:
        ctx = defaultdict(lambda: defaultdict(list))
        for path in glob.glob(str(OUT / f"ctxgauntlet_{tag}_{c}_*of*.csv")):
            with open(path, encoding="utf-8") as f:
                for r in csv.DictReader(f):
                    if name_filter in r["card"]:
                        d = utility(int(r["win"]), float(r["hp_loss"])) - utility(int(r["base_win"]), float(r["base_hp_loss"]))
                        ctx[r["card"]][r["seed"]].append(d)
        for card, seeds in ctx.items():
            du[(c, card)] = seeds
    static = load_static()
    excl = excluded_cards()
    skipped = sorted({(k[1], excl[k[1]]) for k in du if k[1] in excl})
    rows = []
    for key, seeds in du.items():
        if key[1] in excl:
            continue
        per_seed = [statistics.fmean(v) for v in seeds.values()]
        mean = statistics.fmean(per_seed)
        se = statistics.stdev(per_seed) / math.sqrt(len(per_seed)) if len(per_seed) > 1 else float("nan")
        st = static.get(key[1], {})
        rows.append({
            "character": key[0], "card": key[1], "title": st.get("title", ""),
            "rarity": meta[key][0], "type": meta[key][1], "cost": meta[key][2],
            "delta_utility": round(mean, 4), "se": round(se, 4), "seeds": len(per_seed),
            "delta_winrate": round(statistics.fmean(dwin[key]), 4),
            "delta_turns": round(statistics.fmean(dturn[key]), 3),
            "static_relative": st.get("relative", ""), "static_verdict": st.get("verdict", ""),
        })

    # 角色內 z 分數 → 模擬品質（≈1 平均，0.25/標準差，限制 0.3~2.0）
    by_char = defaultdict(list)
    for r in rows:
        by_char[r["character"]].append(r)
    sim_values: dict[str, dict[str, float]] = {}
    for c, rs in by_char.items():
        vals = [r["delta_utility"] for r in rs]
        mu, sd = statistics.fmean(vals), (statistics.pstdev(vals) or 1e-9)
        sim_values[c] = {}
        for r in rs:
            z = (r["delta_utility"] - mu) / sd
            r["sim_z"] = round(z, 2)
            r["sim_quality"] = round(min(2.0, max(0.3, 1 + 0.25 * z)), 3)
            sim_values[c][r["card"]] = r["sim_quality"]

    rows.sort(key=lambda r: (r["character"], -r["delta_utility"]))
    with open(OUT / "gauntlet_summary.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)
    with open(OUT / "card_sim_values.json", "w", encoding="utf-8") as f:
        json.dump(sim_values, f, ensure_ascii=False, indent=1)

    lines = ["# 單卡試煉報告", "",
             "Δ 效用：牌組加入該卡後，第 1 幕全部普通／菁英／Boss 戰（每場滿血開始）的平均效用差；"
             "效用 = 勝利時 1 − 損血比例，戰敗 −0.5。正值代表加入後打得更好。", ""]
    if skipped:
        lines += ["排除（結果不代表強度）：", ""] + [f"- {n}：{why}" for n, why in skipped] + [""]
    for c, rs in sorted(by_char.items()):
        rs = sorted(rs, key=lambda r: -r["delta_utility"])
        paired = [(float(r["static_relative"]), r["delta_utility"]) for r in rs if r["static_relative"] not in ("", None)]
        corr = ""
        if len(paired) > 3:
            xs, ys = zip(*paired)
            try:
                corr = f"，與靜態 relative 的相關係數 {statistics.correlation(xs, ys):+.2f}"
            except statistics.StatisticsError:
                pass
        lines += [f"## {c}（{len(rs)} 張{corr}）", "",
                  "| 排名 | 卡 | 稀有度 | 類型 | 費用 | Δ 效用 | ±SE | Δ 勝率 | Δ 回合 | 靜態 relative |",
                  "|---|---|---|---|---|---|---|---|---|---|"]
        for i, r in enumerate(rs, 1):
            lines.append(f"| {i} | {r['card']} {r['title']} | {r['rarity']} | {r['type']} | {r['cost']} | "
                         f"{r['delta_utility']:+.3f} | {r['se']:.3f} | {r['delta_winrate']:+.3f} | {r['delta_turns']:+.2f} | {r['static_relative']} |")
        lines.append("")
    (OUT / "gauntlet_report.md").write_text("\n".join(lines), encoding="utf-8")
    print(f"{len(rows)} 筆 → {OUT / 'gauntlet_summary.csv'}, gauntlet_report.md, card_sim_values.json")


if __name__ == "__main__":
    main()
