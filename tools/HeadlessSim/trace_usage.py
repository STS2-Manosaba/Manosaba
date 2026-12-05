"""從 SIM_TRACE 輸出統計每張牌的使用情形：回合開始在手上的次數、打出次數、回合結束仍有能量卻沒打的次數。
用法：python trace_usage.py trace.txt [只看這些卡名，逗號分隔]
"""
import re
import sys
from collections import Counter

sys.stdout.reconfigure(encoding="utf-8")
only = set(sys.argv[2].split(",")) if len(sys.argv) > 2 else None
inhand, played, idle = Counter(), Counter(), Counter()
hand, energy, plays = [], 0, []


def flush():
    if not hand:
        return
    for c in set(hand):
        inhand[c] += 1
    for p in plays:
        played[p] += 1
    left = [c for c in hand if c not in plays]
    for c in set(left):
        idle[c] += 1


for line in open(sys.argv[1], encoding="utf-8", errors="ignore"):
    m = re.match(r"\s+T\d+ HP \d+ blk \d+ E (\d+) .* hand \[(.*)\]", line)
    if m:
        flush()
        energy, hand, plays = int(m.group(1)), [x.strip() for x in m.group(2).split(",") if x.strip()], []
        continue
    m = re.match(r"\s+play (\S+) ->", line)
    if m:
        plays.append(m.group(1))
        if m.group(1) not in hand:
            inhand[m.group(1)] += 0   # generated mid-turn
flush()
rows = sorted(set(inhand) | set(played), key=lambda c: -inhand[c])
print(f"{'card':34} {'inHand':>7} {'played':>7} {'held':>6}")
for c in rows:
    if only and c not in only:
        continue
    print(f"{c:34} {inhand[c]:7} {played[c]:7} {idle[c]:6}")
