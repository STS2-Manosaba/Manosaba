"""升級機率 p：這張卡在戰鬥中出現時已升級的比例（最新一輪完整跑局的房間快照；每場戰鬥 × 每張複本算一次）。
戰鬥中臨時升級（手牌升級類卡牌／藥水）未計入。共用卡另存 "Common" 鍵（各角色合計）。
輸出 output/upgrade_p.json：角色 → 卡 → {"p": 比例, "n": 樣本數}
用法：python upgrade_p.py [runs 資料夾，預設最新 finalN_a10]"""
import glob, json, os, re, sys
from collections import defaultdict

here = os.path.dirname(os.path.abspath(__file__))
out_dir = os.path.join(here, "output")
if len(sys.argv) > 1:
    runs = sys.argv[1]
else:
    ds = [d for d in os.listdir(out_dir) if re.fullmatch(r"final(\d+)_a10", d)]
    runs = os.path.join(out_dir, max(ds, key=lambda d: int(re.fullmatch(r"final(\d+)_a10", d).group(1))))
cnt = defaultdict(lambda: [0, 0])   # (char, card) -> [upgraded, total]
common = defaultdict(lambda: [0, 0])
try:
    data = json.load(open(os.path.join(here, "..", "card_score", "output", "data.json"), encoding="utf-8"))["cards"]
    shared = {c["name"] for c in data if c["pool"] in ("Common", "Colorless")}
except Exception:
    shared = set()
for f in glob.glob(os.path.join(runs, "*.json")):
    for r in json.load(open(f, encoding="utf-8")):
        ch = r["Character"]
        for room in r.get("Rooms") or []:
            if room.get("Type") not in ("Monster", "Elite", "Boss"):
                continue
            for e in room.get("Deck") or []:
                name = e.split("|")[0]
                up = name.endswith("+")
                name = name.rstrip("+")
                c = cnt[(ch, name)]
                c[0] += up; c[1] += 1
                if name in shared:
                    cc = common[name]; cc[0] += up; cc[1] += 1
out = defaultdict(dict)
for (ch, card), (u, n) in cnt.items():
    out[ch][card] = {"p": round(u / n, 3), "n": n}
for card, (u, n) in common.items():
    out["Common"][card] = {"p": round(u / n, 3), "n": n}
json.dump(out, open(os.path.join(out_dir, "upgrade_p.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
allp = [v["p"] for ch, d in out.items() if ch != "Common" for v in d.values() if v["n"] >= 30]
print(f"{os.path.basename(runs)}: {sum(len(d) for d in out.values())} entries; median p {sorted(allp)[len(allp)//2]:.3f} (n>=30, {len(allp)} cards)")
