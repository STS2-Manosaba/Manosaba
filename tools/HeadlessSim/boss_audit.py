"""Boss fight audit from --boss-trace runs: per boss, death rate, average turns, HP lost per turn, and what the bot played.
Usage: python boss_audit.py [dir] [BOSS_ID ...]   (with boss ids: also print one death trace per boss)
"""
import collections
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
d = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "audit_s0d")
show = set(sys.argv[2:])
stat = collections.defaultdict(lambda: collections.Counter())
played = collections.defaultdict(collections.Counter)
sample = {}
for f in glob.glob(os.path.join(d, "*.json")):
    c = os.path.splitext(os.path.basename(f))[0]
    for r in json.load(open(f, encoding="utf-8")):
        for x in r["Rooms"]:
            if x["Type"] != "Boss":
                continue
            b = x["Detail"].split(" ")[0]
            s = stat[b]
            s["fights"] += 1
            died = x["HpAfter"] <= 0
            s["deaths"] += died
            tl = x.get("TurnLog") or []
            turns = sum(1 for l in tl if l.startswith("T"))
            s["turns"] += turns
            s["hp_lost"] += max(0, x["HpBefore"] - max(0, x["HpAfter"]))
            for l in tl:
                m = re.match(r"\s+> (\w+)", l)
                if m:
                    played[b][m.group(1)] += 1
            if died and b in show and b not in sample:
                sample[b] = (c, x["HpBefore"], r["MaxHp"], tl)
for b, s in sorted(stat.items(), key=lambda kv: -kv[1]["deaths"] / max(1, kv[1]["fights"])):
    print(f"{b:24} fights {s['fights']:3} deaths {s['deaths']:3} ({s['deaths'] / max(1, s['fights']) * 100:4.1f}%)  "
          f"turns/fight {s['turns'] / max(1, s['fights']):4.1f}  hp lost/turn {s['hp_lost'] / max(1, s['turns']):4.1f}")
for b, (c, hp, mx, tl) in sample.items():
    print(f"\n== {b} ({c}, entry {hp}/{mx})")
    for l in tl[:60]:
        print("  " + l[:210])
