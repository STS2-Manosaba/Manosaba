"""升級差距：比較 upgrade_ab.ps1 的兩份試煉（A = 加入未升級版、B = 加入升級版；同牌組、同種子、同遭遇）。
差距 = 每組配對 (勝 − 損血比例) 的差的平均，換算成網頁分數尺度：0.4 × Δ ÷ SD（SD = merge_dsim 的原版 Δu 標準差）。
bot 用的值依誤差收縮：g × g² ÷ (g² + se²)（雜訊大的卡趨近 0）。
輸出：output/upgrade_gaps.json（角色 → 卡 → 收縮後差距；共用卡另存 "Common" 鍵 = 各角色平均）
      output/upgrade_gaps_detail.json（角色|卡 → 原始差距、標準誤、配對數，網頁用）
用法：python upgrade_gaps.py output/upg_A output/upg_B [--sd 0.0787] [--merge]"""
import csv, glob, json, os, sys, statistics as st
from collections import defaultdict

SD = float(sys.argv[sys.argv.index("--sd") + 1]) if "--sd" in sys.argv else 0.0787
SCALE = 0.4 / SD
NO_SHARED = {"HoshoMago"}   # 拿不到共用卡（試煉只當對齊量尺）


def load(d):
    rows = {}
    for f in glob.glob(os.path.join(d, "dgauntlet_*.csv")):
        for r in csv.DictReader(open(f, encoding="utf-8")):
            rows[(r["character"], r["card"], r["seed"], r["encounter"])] = float(r["win"]) - float(r["hp_loss"])
    return rows


a, b = load(sys.argv[1]), load(sys.argv[2])
per = defaultdict(list)
for k in a.keys() & b.keys():
    per[(k[0], k[1])].append(b[k] - a[k])

shared = set()
here = os.path.dirname(os.path.abspath(__file__))
try:
    data = json.load(open(os.path.join(here, "..", "card_score", "output", "data.json"), encoding="utf-8"))["cards"]
    shared = {c["name"] for c in data if c["pool"] in ("Common", "Colorless")}
except Exception:
    pass

out, detail, common = defaultdict(dict), {}, defaultdict(list)
# --merge：只更新這次有資料的角色，其他角色沿用既有的 upgrade_gaps_detail.json（apply.ps1 單角色重建用）
if "--merge" in sys.argv:
    chars_now = {ch for ch, _ in per}
    dp = os.path.join(here, "output", "upgrade_gaps_detail.json")
    if os.path.exists(dp):
        for k, v in json.load(open(dp, encoding="utf-8")).items():
            ch, card = k.split("|", 1)
            if ch in chars_now:
                continue
            detail[k] = v
            out[ch][card] = v["used"]
            if card in shared:
                common[card].append(v["used"])
for (ch, card), ds in sorted(per.items()):
    if ch in NO_SHARED and card in shared:
        continue
    n = len(ds)
    g = st.fmean(ds) * SCALE
    se = (st.stdev(ds) / n ** 0.5) * SCALE if n > 1 else float("inf")
    shrunk = g * g * g / (g * g + se * se) if g != 0 else 0.0
    detail[f"{ch}|{card}"] = {"gap": round(g, 3), "se": round(se, 3), "n": n, "used": round(shrunk, 3)}
    out[ch][card] = round(shrunk, 3)
    if card in shared:
        common[card].append(shrunk)
for card, v in common.items():
    out["Common"][card] = round(st.fmean(v), 3)

json.dump(out, open(os.path.join(here, "output", "upgrade_gaps.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
json.dump(detail, open(os.path.join(here, "output", "upgrade_gaps_detail.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
gs = [v["gap"] for v in detail.values()]
print(f"{len(detail)} 張（角色×卡）；升級差距中位數 {st.median(gs):+.3f}、平均 {st.fmean(gs):+.3f}；"
      f"明顯（>2 標準誤）{sum(1 for v in detail.values() if abs(v['gap']) > 2 * v['se'])} 張")
top = sorted(detail.items(), key=lambda kv: -kv[1]["gap"])
print("差距最大:", [(k, v["gap"]) for k, v in top[:10]])
print("差距最小:", [(k, v["gap"]) for k, v in top[-6:]])
