"""Compare snapshot gauntlet results between an early deck snapshot (round-4, act-1 boss decks) and a late one (act-2 boss decks).
Per card: du = mean over rows of (win - hp_loss) - (base_win - base_hp_loss), averaged per character.
Late bonus = du_late - du_early (shrunk by sample size). Output output/late_values.json {Character: {Card: bonus}} used by PickValue
(late_pick_w: bonus scaled by how much of the run remains).
Usage: python tools/HeadlessSim/late_values.py [early_dir=dgauntlet_r4] [late_glob=output/dgauntlet_*.csv]
"""
import collections
import csv
import glob
import json
import os
import statistics as st
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "output")
early_dir = sys.argv[1] if len(sys.argv) > 1 else "dgauntlet_r4"
late_glob = sys.argv[2] if len(sys.argv) > 2 else os.path.join(OUT, "dgauntlet_*.csv")
SKIP_EARLY = {"JogasakiNoah", "KurobeNanoka", "HasumiLeia", "TachibanaSherry"}  # round 4 already used act-2 decks for these
SHRINK = 40


def load(files):
    d = collections.defaultdict(list)
    for f in files:
        for r in csv.DictReader(open(f, encoding="utf-8")):
            try:
                du = (float(r["win"]) - float(r["hp_loss"])) - (float(r["base_win"]) - float(r["base_hp_loss"]))
            except (ValueError, KeyError):
                continue
            d[(r["character"], r["card"])].append(du)
    return d


early = load(glob.glob(os.path.join(OUT, early_dir, "dgauntlet_*.csv")))
late = load(glob.glob(late_glob))
EXCLUDE = {"WitchIslandExpedition"}  # realtime card, unusable by the bot


def zscores(d):
    """Per character: standardize each card's mean du within that snapshot (removes the deck-strength shift)."""
    out = {}
    by = collections.defaultdict(list)
    for (c, card), v in d.items():
        if card not in EXCLUDE:
            by[c].append((card, st.mean(v)))
    for c, xs in by.items():
        mu = st.mean(m for _, m in xs)
        sd = st.pstdev([m for _, m in xs]) or 1
        for card, m in xs:
            out[(c, card)] = (m - mu) / sd
    return out


ze, zl = zscores(early), zscores(late)
res = collections.defaultdict(dict)
rows = []
for (c, card), v in late.items():
    if c in SKIP_EARLY or (c, card) not in ze or (c, card) not in zl:
        continue
    e = early[(c, card)]
    n = min(len(v), len(e))
    diff = (zl[(c, card)] - ze[(c, card)]) * n / (n + SHRINK)
    res[c][card] = round(diff, 4)
    rows.append((diff, c, card, st.mean(e), st.mean(v), n))

json.dump(res, open(os.path.join(OUT, "late_values.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
rows.sort(reverse=True)
print(f"{len(rows)} cards (z-score change); sd of bonus {st.pstdev([r[0] for r in rows]):.4f}")
print("top late-game risers:")
for r in rows[:20]:
    print(f"  {r[1]:16} {r[2]:26} early {r[3]:+.3f} late {r[4]:+.3f} bonus {r[0]:+.3f} n={r[5]}")
print("biggest fallers:")
for r in rows[-10:]:
    print(f"  {r[1]:16} {r[2]:26} early {r[3]:+.3f} late {r[4]:+.3f} bonus {r[0]:+.3f} n={r[5]}")
