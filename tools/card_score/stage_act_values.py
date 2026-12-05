"""由分階段強度（stage_scores.json）產生 bot 用的分幕選牌值 card_sim_values_act.json（CardValues.LoadActSim 讀取）。

值 = 目前選牌值（card_sim_values.json）×（該幕分數 ÷ 加權分數）的收縮比例。
分階段分數雜訊約 ±0.2，比例先往 1 收縮：r' = 1 + K ×（r − 1），再限制在 [0.6, 1.6]。
用法：python stage_act_values.py [輸出檔，預設 HeadlessSim/output/card_sim_values_act.json] [K，預設 0.5]
"""
import json
import sys
from pathlib import Path

HS = Path(__file__).resolve().parent.parent / "HeadlessSim" / "output"
dst = Path(sys.argv[1]) if len(sys.argv) > 1 else HS / "card_sim_values_act.json"
K = float(sys.argv[2]) if len(sys.argv) > 2 else 0.5
ss = json.load(open(HS / "stage_scores.json", encoding="utf-8"))["cards"]
sim = json.load(open(HS / "card_sim_values.json", encoding="utf-8"))
out = {}
for ch, cards in sim.items():
    if not isinstance(cards, dict):
        continue
    for nm, v in cards.items():
        if not isinstance(v, (int, float)):
            continue
        e = ss.get(f"mod|{ch}|{nm}") or ss.get(f"mod|Common|{nm}")
        if not e or e.get("rel_stage") is None:
            continue
        base = max(0.3, e["rel_stage"])
        arr = []
        for a in ("rel_a1", "rel_a2", "rel_a3"):
            r = max(0.3, e[a]) / base
            arr.append(round(v * min(1.6, max(0.6, 1 + K * (r - 1))), 3))
        out.setdefault(ch, {})[nm] = arr
json.dump(out, open(dst, "w", encoding="utf-8"), ensure_ascii=False, indent=0)
print(f"{sum(len(x) for x in out.values())} 張 → {dst}")
