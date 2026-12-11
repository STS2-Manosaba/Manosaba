# Extract fight-start states (deck, relics, potions, HP) of one manual run from the autopilot decisions.log.
# Usage: python replay_extract.py <decisions.log> <first_line> <out.json>
import json, re, sys

log, first, out = sys.argv[1], int(sys.argv[2]), sys.argv[3]
lines = open(log, encoding="utf-8", errors="replace").read().splitlines()[first - 1:]

def items(s):
    s = s.strip()
    return [] if not s else [x.strip() for x in s.split(",")]

fights, cur, maxPots = [], None, 0
potsAny = re.compile(r"potions \[([^\]]*)\]")
start = re.compile(r"fight start \((\w+)\) (\w+) A(\d+) act (\d+) floor (\d+) HP (\d+)/(\d+) .*enemies \[(.*)\]")
for ln in lines:
    # Old logs have no slots line: estimate slots as the most potions held so far in this run.
    for pm in potsAny.finditer(ln):
        maxPots = max(maxPots, len(items(pm[1])))
    m = start.search(ln)
    if m:
        cur = dict(type=m[1], character=m[2], asc=int(m[3]), act=int(m[4]), floor=int(m[5]),
                   hp=int(m[6]), maxHp=int(m[7]), enemies=items(m[8]))
        fights.append(cur)
        continue
    if cur is None:
        continue
    if (d := re.search(r"^\S+\s+deck \[(.*)\]$", ln)):
        cur["deck"] = items(d[1])
    elif (r := re.search(r"^\S+\s+relics \[(.*)\] potions \[(.*)\]$", ln)):
        cur["relics"], cur["potions"] = items(r[1]), items(r[2])
    elif (e := re.search(r"^\S+\s+encounter (\S*) slots (\d+) relicstate \[(.*)\]$", ln)):
        cur["encounter"], cur["slots"] = e[1], int(e[2])
        cur["relicState"] = dict(x.split("|", 1) for x in items(e[3]) if "|" in x)
    elif (f := re.search(r"fight done \((\w+)\) HP (\d+) -> (\d+)", ln)):
        cur["hpEnd"] = int(f[3])
        cur.setdefault("slots", max(maxPots, len(cur.get("potions", [])), 3))
        cur["slotsEstimated"] = "encounter" not in cur
        # The estimate already counts the Photo slot bonus; mark it applied so combat start does not add it again.
        if cur["slotsEstimated"] and "PhotoOfTheGreatWitch" in cur.get("relics", []):
            cur["relicState"] = {"PhotoOfTheGreatWitch": "AppliedPotionSlotBonus=1"}
        cur = None

fights = [f for f in fights if "deck" in f]
json.dump(fights, open(out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
for f in fights:
    print(f"{f['floor']:>2} {f['type']:<7} {'/'.join(f['enemies']):<45} HP {f['hp']}->{f.get('hpEnd')} deck {len(f['deck'])} pots {len(f.get('potions', []))}")
