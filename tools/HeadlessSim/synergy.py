"""從抽掉試煉（loogauntlet_*.csv）學兩卡搭配 → output/synergy.json（Policy.PickValue，w_syn_pick）。

每份牌組（seed）中每種非基礎卡 X 都有一個貢獻 c_X = 完整牌組效用 − 抽掉 X 後效用（各遭遇平均）。
先扣掉該牌組所有卡貢獻的平均（去掉「牌組本身強弱」的影響），得 a_X。
X 在有 Y 的牌組裡比沒有 Y 時多貢獻 d(X|Y) = mean(a_X | Y) − mean(a_X | 無 Y)；
搭配值 S(X,Y) = d(X|Y) + d(Y|X)（拿 X 會提高 X 本身與既有 Y 的貢獻），雙向各自收縮 n/(n+K)，
只保留 |t| ≥ T 的組合；換成品質單位（× 0.4 ÷ 原版快照標準差）。
用法：python synergy.py "output/loo*/loogauntlet_*.csv" [K=10] [T=1.5]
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
pat = sys.argv[1] if len(sys.argv) > 1 else str(HERE / "output" / "loo*" / "loogauntlet_*.csv")
K = float(sys.argv[2]) if len(sys.argv) > 2 else 10
T = float(sys.argv[3]) if len(sys.argv) > 3 else 1.5
SCALE = 0.4 / 0.0844
sys.stdout.reconfigure(encoding="utf-8")

raw = defaultdict(lambda: defaultdict(list))   # (char, deckid) -> card -> [d]
for f in glob.glob(pat):
    tag = Path(f).parent.name
    for r in csv.DictReader(open(f, encoding="utf-8")):
        d = int(r["base_win"]) - float(r["base_hp_loss"]) - int(r["win"]) + float(r["hp_loss"])
        raw[(r["character"], tag + r["seed"])][r["card"]].append(d)

per = defaultdict(list)   # char -> [(set(cards), {card: a})]
for (ch, _), cards in raw.items():
    c = {k: st.fmean(v) for k, v in cards.items()}
    if len(c) < 3:
        continue
    m = st.fmean(c.values())
    per[ch].append((set(c), {k: v - m for k, v in c.items()}))

out, tot = {}, 0
for ch, decks in per.items():
    cards = sorted({k for s, _ in decks for k in s})

    def d(x, y):
        w = [a[x] for s, a in decks if x in s and y in s]
        wo = [a[x] for s, a in decks if x in s and y not in s]
        if len(w) < 5 or len(wo) < 5:
            return None
        diff = st.fmean(w) - st.fmean(wo)
        se = math.sqrt(st.variance(w) / len(w) + st.variance(wo) / len(wo))
        return diff * len(w) / (len(w) + K), se

    res = {}
    for i, x in enumerate(cards):
        for y in cards[i + 1:]:
            a, b = d(x, y), d(y, x)
            if a is None or b is None:
                continue
            v = a[0] + b[0]
            se = math.sqrt(a[1] ** 2 + b[1] ** 2)
            if se > 0 and abs(v) / se >= T:
                res[f"{x}|{y}"] = round(v * SCALE, 3)
    out[ch] = dict(sorted(res.items(), key=lambda kv: -abs(kv[1])))
    tot += len(res)
    top = list(out[ch].items())[:4]
    print(f"{ch}: {len(decks)} decks, {len(cards)} cards, {len(res)} pairs  {top}")
json.dump(out, open(HERE / "output" / "synergy.json", "w", encoding="utf-8"), ensure_ascii=False, indent=0)
print(f"{tot} pairs -> output/synergy.json")
