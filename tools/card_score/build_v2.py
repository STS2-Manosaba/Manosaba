"""新版網頁（單人）：第一頁看角色勝率，點進角色看哪些卡強、哪些卡弱。每件事只留一個數字。

用法：python tools/card_score/build_v2.py
輸出：tools/card_score/output/Manosaba_card_strength_v2.html（單檔，可直接分享）

資料都在 git 裡：
  output/data.json         卡牌名稱、費用、說明（card_score.py）
  output/sim.json          每位角色 A10 整局的通關率、過第一幕比例；起始牌的多一張／少一張試煉（merge_dsim.py）
  output/pick_stats.json   每張卡「拿比跳過多幾分」，分三幕（tools/card_values/fit.py --write）
  output/midscan.json      強度換算（merge_midscan.py）；不會出現在卡牌獎勵的卡的補測
  HeadlessSim/output/upgrade_gaps_detail.json   升級差距
多人（有通關率的檔案才會出現那個人數的切換鈕；沒有卡牌分數的檔案時只顯示通關率）：
  output/party.json          每位角色和每位隊友一起的通關率（tools/card_values/party.py win --write）
  output/pick_stats_mp.json  雙人時每張卡「拿比跳過多幾分」（tools/card_values/fit.py --party --write）
  output/party4.json         四人的通關率（tools/card_values/party.py win --size 4 --write）
  output/pick_stats_4p.json  四人時每張卡的分數
"""
import json
import math
import re
import statistics
import sys
from pathlib import Path

from card_sig import sigs

HERE = Path(__file__).resolve().parent
OUT = HERE / "output"
HS = HERE.parent / "HeadlessSim" / "output"
load = lambda p: json.loads(p.read_text(encoding="utf-8"))
sys.path.insert(0, str(HERE))

CHAR_ZH = {"NikaidoHiro": "二階堂希羅", "TonoHanna": "遠野漢娜", "TachibanaSherry": "橘雪莉", "SawatariCoco": "澤渡可可",
           "ShitoAlisa": "紫藤亞里莎", "HasumiLeia": "蓮見蕾亞", "HikamiMeruru": "冰上梅露露", "HoshoMago": "寶生瑪格",
           "JogasakiNoah": "城崎諾亞", "KurobeNanoka": "黑部奈葉香", "NatsumeAnan": "夏目安安", "SaekiMiria": "佐伯米莉亞",
           "SakurabaEma": "櫻羽艾瑪"}


# 只在戰鬥中由別張卡產生的卡 -> 產生它的卡。牌組裡不會有它們，「直接放進牌組」量出來的分數會虛高，所以不列分數，
# 效果寫在產生它的卡（與提到它的卡）的說明裡。
MADE_BY = {"SimpleSpear": "ForgeSpear", "GushaGusha2": "GushaGusha1", "GushaGusha3": "GushaGusha1"}


def exclusions():
    """各角色排除的共用卡（直接讀遊戲程式碼）"""
    src = (HERE.parents[1] / "Manosaba" / "Characters" / "Common" / "CommonCardExclusions.cs").read_text(encoding="utf-8")
    src = re.sub(r"//[^\n]*", "", src)
    return {m[1]: set(re.findall(r"typeof\((\w+)\)", m[2])) for m in re.finditer(r"(\w+)CardPool\)\]\s*=\s*\[([\s\S]*?)\]", src)}


cards = {(c["pool"], c["name"]): c for c in load(OUT / "data.json")["cards"] if c.get("source") == "mod"}
sim = load(OUT / "sim.json")
ms = load(OUT / "midscan.json")
ps = load(OUT / "pick_stats.json")
gaps = load(HS / "upgrade_gaps_detail.json") if (HS / "upgrade_gaps_detail.json").exists() else {}
excl = exclusions()
r3 = lambda x: None if x is None or x != x else round(x, 3)


def strength(ch, card, pool):
    """強度與 95% 區間；共用卡用這位角色身上的分數"""
    e = ms["cards"].get(f"mod|{pool}|{card}")
    if not e:
        return None
    if e.get("run_per_char"):
        p = e["run_per_char"].get(ch)
        return p and (p["rel"], p["lo"], p["hi"])
    return e["run_rel"], e["run_lo"], e["run_hi"]


chars, missing = [], []
for ch, zh in CHAR_ZH.items():
    perf = sim["meta"]["perf"].get(ch)
    if not perf:
        missing.append(ch)
        continue
    n, w = perf["runs"], perf["win"]
    rows, starters, unscored = [], [], []
    for (pool, name), c in cards.items():
        shared = pool == "Common"
        if pool != ch and not shared or shared and name in excl.get(ch, ()):
            continue
        base = {"id": name, "t": c.get("title") or name, "r": c.get("rarity"), "k": c.get("type"), "c": "X" if c.get("x_ec") is not None else c.get("cost"),
                "d": c.get("desc") or "", "u": c.get("desc_upg") or "", "e": c.get("power_desc") or "", "s": int(shared)}
        if name in MADE_BY:
            continue
        if c.get("rarity") == "Basic":
            e = sim["cards"].get(f"mod|{pool}|{name}")
            if e and e.get("rel_sim") is not None and not shared:
                starters.append({**base, "v": r3(e["rel_sim"]), "lo": r3(e.get("rel_lo")), "hi": r3(e.get("rel_hi"))})
            continue
        st = strength(ch, name, pool)
        p = ps["cards"].get(f"{ch}|{name}")
        src = "pick" if p else "add"
        p = p or ms["raw"]["cards"].get(f"{ch}|{name}")
        if not st or not p:
            if c.get("mp") == "MultiplayerOnly" or not shared:
                unscored.append({**base, "why": "多人限定" if c.get("mp") == "MultiplayerOnly" else "沒有資料"})
            continue
        by = p[3] or {}
        g = gaps.get(f"{ch}|{name}")
        rows.append({**base, "v": r3(st[0]), "lo": r3(st[1]), "hi": r3(st[2]), "p": round(p[0], 1), "se": r3(p[1]), "w": round(100 * p[2], 1), "n": p[4], "src": src,
                     "a": [round(by[a]["d"], 1) if by.get(a) and (by[a].get("n") or 0) >= (25 if src == "pick" else 10) else None for a in ("act1", "act2", "act3")],
                     "g": r3(g["gap"]) if g else None})
    half = 1.96 * math.sqrt(max(w * (1 - w), .01) / n)
    chars.append({"id": ch, "zh": zh, "win": w, "err": round(half, 4), "act1": perf["act1"], "n": n, "date": perf["updated"], "cards": rows, "starters": starters, "unscored": unscored})
    # 同名的卡（同一張卡的不同階段）加上階段，否則網頁上分不出來
    titles = [r["t"] for r in rows]
    for r in rows:
        if titles.count(r["t"]) > 1 and r["id"][-1].isdigit():
            r["t"] += f"（第 {r['id'][-1]} 階段）"
chars.sort(key=lambda c: -c["win"])
for r in (r for c in chars for r in c["cards"] + c["starters"] + c["unscored"]):   # numbers that depend on the fight: X, explained under the text
    for f in ("d", "u"):
        r[f], n = re.subn(r" ?（依當下數值） ?", " X ", r[f])
        r["x"] = int(n > 0 or r.get("x", 0))
        r[f] = r[f].replace(" X %", " X%").strip()
for r in (r for c in chars for r in c["cards"] + c["starters"] + c["unscored"]):
    r["y"] = [[m.get("title") or n, re.sub(r" ?（依當下數值） ?", " X ", m.get("desc") or "").strip()] for (p, n), m in cards.items()
              if n in MADE_BY and (r["id"] == MADE_BY[n] or p == "Common" and (m.get("title") or n) in r["d"])]
# ---- teams ----
def team(size, rates, values):
    """page of one team size; without a file of card values the page has the clear rates only"""
    if not (OUT / rates).exists():
        return None
    pt, pf = load(OUT / rates), load(OUT / values) if (OUT / values).exists() else {"cards": {}}
    pm, was = pf["cards"], pf.get("sig", {})
    now = sigs(load(OUT / "data.json"), pm)      # a card that is different now: its strength is outdated
    solo = {c["id"]: {r["id"]: r for r in c["cards"]} for c in chars}
    med, dl = {}, []       # as in merge_midscan.py: 1.00 = middle of the cards of the same rarity of this character, 0.4 = one standard deviation
    for ch in CHAR_ZH:
        by = {}
        for k, v in pm.items():
            c = cards.get((ch, k.split("|")[1])) or cards.get(("Common", k.split("|")[1]))
            if k.startswith(ch + "|") and c:
                by.setdefault(c["rarity"], []).append(v[0])
        allv = [x for v in by.values() for x in v]
        med[ch] = {r: statistics.median(v) if len(v) >= 5 else statistics.median(allv) for r, v in by.items()}
        dl += [x - med[ch][r] for r, v in by.items() for x in v]
    sd = statistics.pstdev(dl) if dl else 1
    duo = {"chars": [], "built": pt["built"], "note": pt.get("note", "")}   # note: shown on every page of this team size
    for ch, v in pt["chars"].items():
        rows, texts = [], {}
        for k, p in pm.items():
            name = k.split("|")[1]
            c = cards.get((ch, name)) or cards.get(("Common", name))
            if not k.startswith(ch + "|") or not c or c.get("rarity") == "Basic" or (ch, name) not in cards and name in excl.get(ch, ()):
                continue
            rel = lambda x: r3(1 + .4 * (x - med[ch][c["rarity"]]) / sd)
            rows.append([name, rel(p[0]), rel(p[0] - 1.96 * p[1]), rel(p[0] + 1.96 * p[1]), round(p[0], 1), r3(p[1]), p[4], [round(p[3][a]["d"], 1) if p[3][a]["n"] >= 25 else None for a in ("act1", "act2", "act3")] if any(x["n"] for x in p[3].values()) else None, *([1] if k in was and was[k] != now.get(k) else [])])
            if name not in solo[ch]:       # only with teammates: its text is not in the single-player list
                texts[name] = {"t": c.get("title") or name, "r": c.get("rarity"), "k": c.get("type"), "c": "X" if c.get("x_ec") is not None else c.get("cost"), "d": c.get("desc") or "", "u": c.get("desc_upg") or "",
                               "e": c.get("power_desc") or "", "s": int((ch, name) not in cards), "m": int(c.get("mp") == "MultiplayerOnly"), "x": 0}
        for r in texts.values():
            for f in ("d", "u"):
                r[f], n = re.subn(r" ?（依當下數值） ?", " X ", r[f])
                r["x"] = int(n > 0 or r["x"]); r[f] = r[f].replace(" X %", " X%").strip()
        half = 1.96 * math.sqrt(max(v["win"] * (1 - v["win"]), .01) / v["n"])
        duo["chars"].append({"id": ch, "zh": CHAR_ZH[ch], "win": v["win"], "err": round(half, 4), "act1": v["act1"], "n": v["n"],
                             "with": sorted((["同角色" if m == ch else CHAR_ZH[m], x[0]] for m, x in v["with"].items()), key=lambda t: -t[1]), "cards": rows, "texts": texts,
                             "none": [c.get("title") or n for (p, n), c in cards.items() if pm and p == ch and c.get("rarity") != "Basic" and n not in MADE_BY and f"{ch}|{n}" not in pm]})
    duo["chars"].sort(key=lambda c: -c["win"])
    duo["avg"] = {"win": sum(c["win"] for c in duo["chars"]) / len(duo["chars"])}
    if len(duo["chars"]) < len(CHAR_ZH) or pm and any(not c["cards"] for c in duo["chars"]):
        sys.exit(f"incomplete data for {size} players: {rates} and {values} need every character")
    return duo


teams = {n: t for n, t in ((2, team(2, "party.json", "pick_stats_mp.json")), (4, team(4, "party4.json", "pick_stats_4p.json"))) if t}
data = {"teams": teams, "chars": chars, "built": sim["meta"].get("built", ""), "avg": {"win": sum(c["win"] for c in chars) / len(chars), "act1": sum(c["act1"] for c in chars) / len(chars)}}
tpl = (HERE / "report_template_v2.html").read_text(encoding="utf-8")
html = tpl.replace("__DATA__", json.dumps(data, ensure_ascii=False, separators=(",", ":")).replace("</", "<\\/"))
sys.stdout.reconfigure(encoding="utf-8")
if missing or any(not c["cards"] for c in chars):   # stop instead of publishing a page with holes
    sys.exit(f"incomplete data: no run data for {missing}, no cards for {[c['id'] for c in chars if not c['cards']]}")
bad = [f"{c['id']}|{r['id']}" for c in chars for r in c["cards"] + c["starters"] + c["unscored"] if not r["d"] or "\u3014" in r["d"] + r["u"]]
if bad:   # run "HeadlessSim cardvars" and card_score.py again; new kinds of numbers: render_desc in card_score.py
    sys.exit(f"card text missing or with an unresolved number: {bad}")
out = OUT / "Manosaba_card_strength_v2.html"
out.write_text(html, encoding="utf-8", newline="\n")
if "--site" in sys.argv:   # folder that can be uploaded to a static web host
    site = Path(sys.argv[sys.argv.index("--site") + 1])
    site.mkdir(parents=True, exist_ok=True)
    (site / "index.html").write_text(html, encoding="utf-8", newline="\n")
    (site / "_headers").write_text("/*\n  X-Content-Type-Options: nosniff\n  Referrer-Policy: strict-origin-when-cross-origin\n  Cache-Control: public, max-age=0, must-revalidate\n", encoding="utf-8", newline="\n")
print(f"{out} ({out.stat().st_size / 1024:.0f} KB)：" + "、".join(f"{c['zh']} {c['win']:.0%}（{len(c['cards'])} 張，{c['date']}）" for c in chars))
if "--site" not in sys.argv:
    print("以上只更新這台電腦上的 HTML；線上網頁由另外的專案（manosaba-tier）從 GitHub 的 pre 分支發布，不在這個 repo 進行。")
