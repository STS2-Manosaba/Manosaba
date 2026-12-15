"""Report for mp_quads.ps1: team clear / act reach, per-character presence effect and a ridge fit of
win ~ sum(character effects). Usage: python mp_quads_report.py output/<Tag>"""
import glob
import json
import os
import statistics as st
import sys
from collections import Counter, defaultdict

import numpy as np

sys.stdout.reconfigure(encoding="utf-8")
d = sys.argv[1]
games = []   # (team tuple, won, act reached (0-based), floor, death cause)
for f in glob.glob(os.path.join(d, "*.json")):
    rows = json.load(open(f, encoding="utf-8-sig"))
    by = defaultdict(list)
    for r in rows:
        by[r["Seed"]].append(r)
    for s, rs in by.items():
        team = tuple(sorted(r["Character"] for r in rs))
        games.append((team, rs[0]["Won"], max(r["Act"] for r in rs), max(r["Floor"] for r in rs),
                      rs[0].get("DeathCause") or "", sum(r["Errors"] for r in rs)))
n = len(games)
print(f"teams {len({g[0] for g in games})}, games {n}, errors {sum(g[5] for g in games)}")
print(f"clear {st.fmean(g[1] for g in games):.1%}  act1 {st.fmean(g[2] >= 1 for g in games):.1%}  "
      f"act2 {st.fmean(g[2] >= 2 for g in games):.1%}  mean floor {st.fmean(g[3] for g in games):.1f}")
print("deaths:", ", ".join(f"{k} {v}" for k, v in Counter(g[4] for g in games if not g[1]).most_common(10)))

chars = sorted({c for g in games for c in g[0]})
X = np.array([[1.0 if c in g[0] else 0.0 for c in chars] for g in games])
y = np.array([float(g[1]) for g in games])
yf = np.array([g[3] for g in games], dtype=float)
lam = 5.0
def ridge(t):
    Xc, tc = X - X.mean(0), t - t.mean()
    return np.linalg.solve(Xc.T @ Xc + lam * np.eye(len(chars)), Xc.T @ tc)
bw, bf = ridge(y), ridge(yf)
print(f"\n{'character':16} {'games':>5} {'clear with':>10} {'clear w/o':>9} {'ridge win':>9} {'ridge floor':>11}")
for i, c in sorted(enumerate(chars), key=lambda x: -bw[x[0]]):
    w = [g[1] for g in games if c in g[0]]; o = [g[1] for g in games if c not in g[0]]
    print(f"{c:16} {len(w):5} {st.fmean(w):10.1%} {st.fmean(o):9.1%} {bw[i]:+9.3f} {bf[i]:+11.2f}")

teams = defaultdict(list)
for g in games:
    teams[g[0]].append(g[1])
rank = sorted(teams.items(), key=lambda kv: -st.fmean(kv[1]))
print("\nbest teams:"); [print(f"  {st.fmean(v):.0%}  {'+'.join(t)}") for t, v in rank[:5]]
print("worst teams:"); [print(f"  {st.fmean(v):.0%}  {'+'.join(t)}") for t, v in rank[-5:]]
