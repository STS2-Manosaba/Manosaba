"""比較第一幕 Boss 戰勝負局的牌組構成（需 --room-snapshots 跑出的資料）。
1. 牌組構成：張數、稀有度、升級、剩餘基本牌、遺物數（全部局／只看 0 菁英局，排除倖存者偏差）
2. 關鍵卡：Boss 戰時持有某卡 vs 未持有的勝率差（同角色內比較），以及該卡的取得來源
用法：python tools/HeadlessSim/boss_decks.py [snap_a10] [act]
"""
import collections as C
import glob
import json
import os
import sys

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
tag = sys.argv[1] if len(sys.argv) > 1 else "snap_a10"
ACT = int(sys.argv[2]) if len(sys.argv) > 2 else 1
VANILLA = {"Ironclad", "Silent", "Regent", "Necrobinder", "Defect"}

fights = []  # dict per boss fight
source = C.defaultdict(C.Counter)  # card -> room type it came from
for f in glob.glob(os.path.join(OUT, tag, "*.json")):
    for r in json.load(open(f, encoding="utf-8")):
        rooms = [x for x in r["Rooms"] if x.get("Deck") is not None]
        # 取得來源：下一個房間進場牌組 − 本房間進場牌組
        for a, b in zip(rooms, rooms[1:]):
            gained = C.Counter(c.split("|")[0].rstrip("+") for c in b["Deck"]) - C.Counter(c.split("|")[0].rstrip("+") for c in a["Deck"])
            for c in gained.elements():
                source[c][a["Type"]] += 1
        for i, x in enumerate(rooms):
            if x["Type"] != "Boss" or x["Act"] != ACT:
                continue
            deck = [c.split("|") for c in x["Deck"]]
            rar = C.Counter(c[1] for c in deck)
            names = [c[0].rstrip("+") for c in deck]
            fights.append(dict(
                ch=r["Character"], won=x["HpAfter"] > 0, boss=x["Detail"].split(" ")[0],
                hp=x["HpBefore"] / max(1, r["MaxHp"]), turns=x["Turns"],
                elites=sum(1 for y in rooms[:i] if y["Type"] == "Elite" and y["Act"] == ACT),
                size=len(deck), rare=rar["Rare"], unc=rar["Uncommon"], com=rar["Common"],
                basic=rar["Basic"], other=len(deck) - rar["Rare"] - rar["Uncommon"] - rar["Common"] - rar["Basic"],
                up=sum(1 for c in deck if c[0].endswith("+")), relics=len(x["Relics"] or []),
                cards=set(names)))

KEYS = ["hp", "turns", "elites", "size", "rare", "unc", "com", "basic", "other", "up", "relics"]


def table(title, fs):
    w = [f for f in fs if f["won"]]
    l = [f for f in fs if not f["won"]]
    if not w or not l:
        return
    print(f"\n== {title}：勝 {len(w)}／敗 {len(l)}（敗率 {len(l)/len(fs):.2f}）")
    print("  " + " ".join(f"{k:>7}" for k in KEYS))
    for name, g in (("勝", w), ("敗", l)):
        print(f"{name} " + " ".join(f"{sum(f[k] for f in g)/len(g):7.2f}" for k in KEYS))


for grp, cond in (("全部", lambda f: True), ("mod", lambda f: f["ch"] not in VANILLA), ("原版", lambda f: f["ch"] in VANILLA)):
    fs = [f for f in fights if cond(f)]
    table(f"{grp}：全部局", fs)
    table(f"{grp}：0 菁英局", [f for f in fs if f["elites"] == 0])

# 每個 Boss
for b in sorted({f["boss"] for f in fights}):
    table(b, [f for f in fights if f["boss"] == b])

# 關鍵卡：同角色內，持有 vs 未持有的勝率差（持有與未持有都至少 5 場）
print("\n== 關鍵卡（同角色內 持有勝率 − 未持有勝率；n=持有場數；來源=全資料取得房間）")
rows = []
for ch in sorted({f["ch"] for f in fights}):
    fs = [f for f in fights if f["ch"] == ch]
    allc = C.Counter(c for f in fs for c in f["cards"])
    for c, n in allc.items():
        if n < 5 or len(fs) - n < 5:
            continue
        yes = [f["won"] for f in fs if c in f["cards"]]
        no = [f["won"] for f in fs if c not in f["cards"]]
        d = sum(yes) / len(yes) - sum(no) / len(no)
        rows.append((d, ch, c, n, len(fs)))
rows.sort(reverse=True)
for part, rs in (("最有幫助", rows[:25]), ("最不利", rows[-15:])):
    print(f"-- {part}")
    for d, ch, c, n, tot in rs:
        src = ", ".join(f"{k}{v}" for k, v in source[c].most_common(3))
        print(f"  {d:+.2f}  {ch:15} {c:28} n={n}/{tot}  來源 {src}")
