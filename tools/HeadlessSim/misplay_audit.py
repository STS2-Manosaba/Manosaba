"""Misplay audit for search-0 (in-game autopilot) runs with turn traces (--boss-trace keeps boss fights and fights where the player died).

Per turn: energy left at end, cards left in hand that were affordable, block vs incoming damage.
Flags:
  idle_energy   : ended the turn with >= 1 energy and an affordable non-status card still in hand while incoming > block
  under_block   : incoming damage exceeded end-of-turn block and an affordable block card stayed in hand
Output: summary per character + most common unplayed cards in those turns -> output/misplay_audit.md
Usage: python misplay_audit.py [dir=output/audit_s0]
"""
import collections
import csv
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
d = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "audit_s0")
cost, typ, block = {}, {}, {}
for r in csv.DictReader(open(os.path.join(HERE, "..", "card_score", "output", "cards.csv"), encoding="utf-8-sig")):
    try:
        cost[r["name"]] = int(r["cost"])
    except ValueError:
        cost[r["name"]] = 99
    typ[r["name"]] = r["type"]
    block[r["name"]] = "Block=" in r["vars"]
for n in ("StrikeIronclad",):
    pass

head = re.compile(r"^T(\d+) HP (\d+) blk (\d+) E (\d+) in (\d+) \|.*\| hand (.*)$")
endl = re.compile(r"^\s+end HP (-?\d+) blk (\d+) E (\d+).*?(?:\| left (.*))?$")
playl = re.compile(r"^\s+> (\w+)")

stats = collections.defaultdict(collections.Counter)
left = collections.defaultdict(collections.Counter)
examples = collections.defaultdict(list)
for f in glob.glob(os.path.join(d, "*.json")):
    c = os.path.splitext(os.path.basename(f))[0]
    for run in json.load(open(f, encoding="utf-8")):
        for room in run["Rooms"]:
            tl = room.get("TurnLog")
            if not tl:
                continue
            cur = None
            for line in tl:
                m = head.match(line)
                if m:
                    cur = {"E": int(m.group(4)), "in": int(m.group(5)), "hand": [h.rstrip("+") for h in m.group(6).split(",") if h], "played": [], "line": line}
                    continue
                m = playl.match(line)
                if m and cur:
                    cur["played"].append(m.group(1))
                    continue
                m = endl.match(line)
                if m and cur:
                    e_left, blk = int(m.group(3)), int(m.group(2))
                    hand = list(cur["hand"])
                    for p in cur["played"]:
                        if p in hand:
                            hand.remove(p)
                    if m.group(4) is not None:   # actual end-of-turn hand: Name[!]:cost ("!" = cannot be played)
                        toks = [t for t in m.group(4).split(",") if ":" in t]
                        afford = [t.split(":")[0] for t in toks if "!" not in t.split(":")[0] and 0 <= int(t.split(":")[1]) <= e_left
                                  and typ.get(t.split(":")[0]) not in ("Status", "Curse")]
                    else:
                        afford = [h for h in hand if cost.get(h, 99) <= e_left and typ.get(h) not in ("Status", "Curse")]
                    stats[c]["turns"] += 1
                    if cur["in"] > blk:
                        stats[c]["hit_turns"] += 1
                        if e_left >= 1 and afford:
                            stats[c]["idle_energy"] += 1
                            for h in afford:
                                left[c][h] += 1
                            if len(examples[c]) < 3:
                                examples[c].append(f"{room['Detail'].split(' ')[0]}: {cur['line'][:160]} | played {cur['played']} | end E {e_left} blk {blk}")
                        if any(block.get(h) for h in afford):
                            stats[c]["under_block"] += 1
                    cur = None

out = os.path.join(HERE, "output", "misplay_audit.md")
with open(out, "w", encoding="utf-8") as w:
    w.write("# 失誤盤點（不搜尋、陣亡戰與 Boss 戰的逐回合記錄）\n\n| 角色 | 回合 | 受傷回合 | 有能量有牌卻結束 | 有格擋牌沒打 |\n|---|---|---|---|---|\n")
    for c, s in sorted(stats.items()):
        w.write(f"| {c} | {s['turns']} | {s['hit_turns']} | {s['idle_energy']} | {s['under_block']} |\n")
    for c in sorted(left):
        w.write(f"\n## {c}\n\n常留在手上的牌：{', '.join(f'{k} {v}' for k, v in left[c].most_common(8))}\n\n")
        for e in examples[c]:
            w.write(f"- {e}\n")
for c, s in sorted(stats.items()):
    print(f"{c:16} turns {s['turns']:4} hit {s['hit_turns']:4} idle_energy {s['idle_energy']:3} under_block {s['under_block']:3}  top left: {left[c].most_common(4)}")
print("->", out)
