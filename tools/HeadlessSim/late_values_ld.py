"""Late-game pick bonus from --loss-depth snapshot gauntlets (late11.ps1: ld11_a1 / ld11_a2 / ld11_a3).

Per character and act snapshot, each card's mean du = (win - hp_loss) - (base_win - base_hp_loss) is standardized
within the character (z). With --loss-depth a loss scores 1 + enemy HP left, so decks that never win still rank cards.
Bonus = z(late) - z(early), shrunk by sample size, where early = the act-1 snapshot and late = the mean of the act-2
and act-3 snapshots the character has. Output {Character: {Card: bonus}} for Policy.LateValues (late_pick_w).
Usage: python late_values_ld.py [tag=ld11] [out=output/late_values_ld11.json]
"""
import collections, csv, glob, json, os, statistics as st, sys

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
tag = sys.argv[1] if len(sys.argv) > 1 else "ld11"
dst = sys.argv[2] if len(sys.argv) > 2 else os.path.join(OUT, f"late_values_{tag}.json")
SHRINK = 40
EXCLUDE = {"WitchIslandExpedition"}


def load(d):
    rows = collections.defaultdict(list)
    for f in glob.glob(os.path.join(OUT, d, "dgauntlet_*.csv")):
        for r in csv.DictReader(open(f, encoding="utf-8")):
            if r["card"] in EXCLUDE:
                continue
            rows[(r["character"], r["card"])].append(
                (float(r["win"]) - float(r["hp_loss"])) - (float(r["base_win"]) - float(r["base_hp_loss"])))
    by = collections.defaultdict(dict)
    for (c, card), v in rows.items():
        by[c][card] = (st.fmean(v), len(v))
    z = {}
    for c, cards in by.items():
        mu = st.fmean(m for m, _ in cards.values())
        sd = st.pstdev([m for m, _ in cards.values()]) or 1
        for card, (m, n) in cards.items():
            z[(c, card)] = ((m - mu) / sd, n)
    return z


acts = {a: load(f"{tag}_a{a}") for a in (1, 2, 3)}
res = collections.defaultdict(dict)
rows = []
for (c, card), (ze, ne) in acts[1].items():
    late = [acts[a][(c, card)] for a in (2, 3) if (c, card) in acts[a]]
    if not late:
        continue
    zl = st.fmean(z for z, _ in late)
    n = min(ne, min(n for _, n in late))
    b = (zl - ze) * n / (n + SHRINK)
    res[c][card] = round(b, 4)
    rows.append((b, c, card, ze, zl, n))
json.dump(res, open(dst, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
rows.sort(reverse=True)
print(f"{len(rows)} cards -> {dst}; sd of bonus {st.pstdev([r[0] for r in rows]):.3f}")
for r in rows[:15]:
    print(f"  + {r[1]:16} {r[2]:26} z early {r[3]:+.2f} late {r[4]:+.2f} bonus {r[0]:+.3f} n={r[5]}")
for r in rows[-8:]:
    print(f"  - {r[1]:16} {r[2]:26} z early {r[3]:+.2f} late {r[4]:+.2f} bonus {r[0]:+.3f} n={r[5]}")
