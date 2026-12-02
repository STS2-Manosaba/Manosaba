"""盤點所有事件：每個選項 bot 學到的價值、目前會怎麼選、出現頻率。
輸出 output/event_audit.md。只讀資料，不跑模擬。

選擇規則（Decisions.EventPick）：
1. 排除會致死的選項；血量不足或本幕菁英死亡率高時避開戰鬥選項（*.FIGHT）。
2. 斷橋：依顯示的牌決定（event_card_aware）。
3. 第一步：本事件有任何選項有學到的價值 → 選價值最高的（未上榜 = 0；會接著開戰的選項依角色扣分）。
4. 其他情況（沒有學到的價值、第二步以後的頁面）→ 隨機。
"""
import collections
import glob
import json
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
loc = {}
for p in (os.path.join(ROOT, "..", "decompile1118", "localization", "zht", "events.json"),
          os.path.join(ROOT, "Manosaba", "Manosaba", "localization", "zht", "events.json")):
    try:
        loc.update(json.load(open(p, encoding="utf-8")))
    except Exception:
        pass
vals = json.load(open(os.path.join(HERE, "output", "event_values.json"), encoding="utf-8"))

# 事件 → 第一頁選項（來自本地化）
opts = collections.defaultdict(list)
for k in loc:
    m = re.match(r"(.+?)\.pages\.INITIAL\.options\.([A-Z0-9_]+)\.title$", k)
    if m:
        opts[m.group(1)].append(m.group(2))
for k in vals:
    ev, o = k.split("|", 1)
    if o not in opts[ev]:
        opts[ev].append(o)

# 出現頻率與實際選擇（第 4／5 輪 A10 跑局）
seen = collections.Counter()
chosen = collections.defaultdict(collections.Counter)
for f in glob.glob(os.path.join(HERE, "output", "final4_a10", "*.json")) + glob.glob(os.path.join(HERE, "output", "final5_a10", "*.json")):
    try:
        rs = json.load(open(f, encoding="utf-8"))
    except Exception:
        continue
    for r in rs:
        for x in r.get("Rooms", []):
            if x["Type"] != "Event":
                continue
            d = x["Detail"]
            ev = d.split(" ")[0]
            seen[ev] += 1
            if "[" in d and not d.split("[", 1)[1].startswith("v"):
                first = d.split("[", 1)[1].split("]")[0].split(">")[0].split("(")[0]
                chosen[ev][first] += 1


def title(ev, o):
    t = loc.get(f"{ev}.pages.INITIAL.options.{o}.title")
    return f"{o}（{t}）" if t else o


def desc(ev, o):
    d = loc.get(f"{ev}.pages.INITIAL.options.{o}.description", "")
    d = re.sub(r"\[/?[a-z]+\]", "", d).replace("\n", " ")
    return d[:60] + ("…" if len(d) > 60 else "")


ANCIENTS = {"NEOW", "OROBAS", "TEZCATARA", "PAEL", "DARV", "NONUPEIPE", "VAKUU", "TANX"}
SPECIAL = {"SLIPPERY_BRIDGE": "依顯示的牌：好牌且撐住後血量 ≥ 50% 撐住，否則跨越",
           "DENSE_VEGETATION": "REST 會接著開戰，依角色普通戰損失扣分",
           "MANOSABA-BASEMENT_EXPLORATION_EVENT": "直接開戰，沒有選項",
           "FAKE_MERCHANT": "直接離開（按前進）"}
rows = []
for ev in sorted(opts, key=lambda e: -seen[e]):
    os_ = opts[ev]
    known = {o: vals.get(f"{ev}|{o}") for o in os_}
    has = any(v is not None for v in known.values())
    if ev in SPECIAL:
        rule = SPECIAL[ev]
    elif has:
        best = max(os_, key=lambda o: known[o] if known[o] is not None else 0)
        rule = f"學到的價值最高：{title(ev, best)}"
    else:
        rule = "隨機（沒有學到的價值）"
    rows.append((ev, os_, known, rule, has))

out = os.path.join(HERE, "output", "event_audit.md")
with open(out, "w", encoding="utf-8") as w:
    w.write("# 事件選擇盤點\n\n價值 = 選這個比在此事件隨機選好多少（分數單位：樓層 + 10×Boss + 30×通關）。第二頁以後的選擇目前都是隨機。\n\n")
    for ev, os_, known, rule, has in rows:
        kind = "先史" if ev in ANCIENTS else "事件"
        w.write(f"## {ev}（{kind}，A10 跑局出現 {seen[ev]} 次）\n\n目前選法：**{rule}**\n\n")
        if chosen[ev]:
            w.write("實際選擇：" + "、".join(f"{o} {n}" for o, n in chosen[ev].most_common(6)) + "\n\n")
        w.write("| 選項 | 效果 | 學到的價值 |\n|---|---|---|\n")
        for o in sorted(os_, key=lambda o: -(known[o] if known[o] is not None else -99)):
            v = known[o]
            w.write(f"| {title(ev, o)} | {desc(ev, o)} | {'–' if v is None else f'{v:+.2f}'} |\n")
        w.write("\n")
print(out, len(rows), "events;", sum(1 for r in rows if not r[4] and r[0] not in SPECIAL), "random")
print("random events:", [r[0] for r in rows if not r[4] and r[0] not in SPECIAL])
