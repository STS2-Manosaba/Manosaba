"""Learn card pick values from exploration runs (pick_explore > 0, RunResult.Offers).

Only explored decisions are used (the choice among "offered cards + skip" was uniformly random), so comparing outcomes is
an unbiased natural experiment, like event_values.py:
  residual = run score - mean score of that character's runs
  value(char, card) = mean residual of runs where the card was offered and taken in an explored decision
                      - mean residual of runs where it was offered and NOT taken (other card or skip)
Shrunk toward 0 for small samples. Also reports the value of skipping per character.
Output: output/pick_values.json {Character: {Card: delta}} (score units: floor + 10*boss + 30*win).
Usage: python pick_values.py [glob=output/explore_picks/*.json]
"""
import collections
import glob
import json
import os
import statistics as st
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
pat = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "explore_picks", "*.json")
MIN_N = 12
SHRINK = 25


def score(r):
    return r["Floor"] + 10 * r["BossesKilled"] + 30 * r["Won"]


runs = collections.defaultdict(list)
for f in glob.glob(pat):
    if f.endswith("policy_explore.json"):
        continue
    try:
        rs = json.load(open(f, encoding="utf-8"))
    except Exception:
        continue
    for r in rs:
        runs[r["Character"]].append(r)

out, report = {}, []
for c, rs in runs.items():
    mu = st.mean(score(r) for r in rs)
    taken = collections.defaultdict(list)
    passed = collections.defaultdict(list)
    skip_t, skip_p = [], []
    for r in rs:
        res = score(r) - mu
        for o in r.get("Offers") or []:
            parts = o.split("|")
            if len(parts) < 4 or parts[3] != "1":
                continue
            offered = [x for x in parts[1].split("/") if x]
            choice = parts[2]
            for card in offered:
                (taken if card == choice else passed)[card].append(res)
            (skip_t if choice == "-" else skip_p).append(res)
    vals = {}
    for card in set(taken) | set(passed):
        t, p = taken.get(card, []), passed.get(card, [])
        if len(t) < MIN_N or len(p) < MIN_N:
            continue
        n = min(len(t), len(p))
        vals[card] = round((st.mean(t) - st.mean(p)) * n / (n + SHRINK), 2)
    out[c] = vals
    sk = st.mean(skip_t) - st.mean(skip_p) if len(skip_t) >= MIN_N and len(skip_p) >= MIN_N else float("nan")
    report.append((c, len(rs), len(vals), sk, sorted(vals.items(), key=lambda kv: -kv[1])))

json.dump(out, open(os.path.join(HERE, "output", "pick_values.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
for c, n, nv, sk, items in sorted(report):
    print(f"{c:16} runs {n:4}  cards {nv:3}  skip value {sk:+.2f}")
    print("    best : " + ", ".join(f"{k} {v:+.1f}" for k, v in items[:5]))
    print("    worst: " + ", ".join(f"{k} {v:+.1f}" for k, v in items[-5:]))
