# Card frequency in bot decks (validate output) vs a reference deck, and death floors / causes.
# Usage: python deck_compare.py <runs.json> [<runs.json> ...]
import collections, json, sys

runs = []
for p in sys.argv[1:]:
    runs += json.load(open(p, encoding="utf-8"))
n = len(runs)
cnt = collections.Counter()
for r in runs:
    for c in set(x.rstrip("+") for x in r["Deck"]):
        cnt[c] += 1
print(f"{n} runs, won {sum(r['Won'] for r in runs)}, avg floor {sum(r['Floor'] for r in runs) / n:.1f}")
print("share of runs with the card in the final deck:")
for c, k in cnt.most_common(45):
    print(f"  {c:<28} {k / n:5.0%}")
causes = collections.Counter((r.get("DeathCause") or "")[:40] for r in runs if not r["Won"])
print("death causes:", causes.most_common(12))
floors = collections.Counter(r["Floor"] for r in runs if not r["Won"])
print("death floors:", sorted(floors.items()))
