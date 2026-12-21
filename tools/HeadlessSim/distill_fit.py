"""Fit the card-play re-ranker (Policy.ChoosePlay, policy distill=1) on PIMC search logs.
usage: python -I distill_fit.py <pimc log glob>... [--out output/distill.json] [--clip 50] [--lam 30]
Logs come from the sim with --pimc --pimc-log (columns pdiff = paired rollout gain of each candidate vs the bot's first
choice, feat = Policy.DistillFeatures per candidate, ';'-separated). Ridge regression of the clipped gain on the features;
leave-one-character-out cross-validation reports how much of the search's gain a re-ranker with each margin keeps
(sum of the out-of-fold chosen candidates' logged gain / sum of the best logged gains), and how often it swaps."""
import csv, glob, sys
import numpy as np

args = sys.argv[1:]
def opt(k, d):
    return type(d)(args[args.index(k) + 1]) if k in args else d
OUT = opt('--out', 'output/distill.json'); CLIP = opt('--clip', 50.0); LAM = opt('--lam', 30.0)
files = [f for a in args if not a.startswith('--') and (args.index(a) == 0 or not args[args.index(a) - 1].startswith('--')) for f in glob.glob(a)]

dec = []   # per decision: (char, [features per rank], [gain per rank])
for f in files:
    for r in csv.DictReader(open(f, encoding='utf-8')):
        if not r.get('feat'): continue
        feats = [np.array([float(v) for v in s.split()]) for s in r['feat'].split(';')]
        gains = [float(v) if v != 'na' else np.nan for v in r['pdiff'].split('/')]
        if len(feats) < 2 or len(feats) != len(gains): continue
        dec.append((r['character'], feats, gains))
print(f'{len(files)} logs, {len(dec)} decisions with >= 2 candidates')
if not dec: sys.exit()
nf = len(dec[0][1][0])


def rows(ds):
    X, y = [], []
    for _, fs, gs in ds:
        for i in range(1, len(fs)):
            if not np.isnan(gs[i]): X.append(fs[i]); y.append(np.clip(gs[i], -CLIP, CLIP))
    return np.array(X), np.array(y)


def fit(ds, lam):
    X, y = rows(ds)
    if len(y) == 0: return np.zeros(nf)
    A = X.T @ X + lam * np.eye(nf); A[0, 0] -= lam   # no penalty on the intercept
    return np.linalg.solve(A, X.T @ y)


def evaluate(ds, w, margin):
    got = best = swaps = 0.0
    for _, fs, gs in ds:
        g = np.nan_to_num(np.array(gs))
        best += max(0.0, g[1:].max())
        p = [float(fs[i] @ w) for i in range(1, len(fs))]
        i = int(np.argmax(p))
        if p[i] > margin: got += g[i + 1]; swaps += 1
    return got, best, swaps


chars = sorted({c for c, _, _ in dec})
for lam in (3.0, 30.0, 300.0):
    for margin in (0.0, 1.0, 2.0, 4.0, 8.0):
        G = B = S = 0.0
        for c in chars:   # leave one character out
            w = fit([d for d in dec if d[0] != c], lam)
            g, b, s = evaluate([d for d in dec if d[0] == c], w, margin)
            G += g; B += b; S += s
        print(f'lam {lam:6.0f} margin {margin:4.1f}: out-of-fold gain {G:8.1f} HP ({100 * G / max(B, 1e-9):5.1f}% of best-logged {B:.0f}), '
              f'swaps {100 * S / len(dec):4.1f}% of decisions')
w = fit(dec, LAM)
import json
json.dump({'w': [round(float(v), 6) for v in w], 'lam': LAM, 'clip': CLIP, 'decisions': len(dec)}, open(OUT, 'w'), indent=1)
print('weights', ' '.join(f'{v:+.2f}' for v in w))
print('wrote', OUT)
