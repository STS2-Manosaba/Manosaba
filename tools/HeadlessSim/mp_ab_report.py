"""Pair A/B multiplayer runs by team and seed. Usage: python mp_ab_report.py output/<tag>"""
import glob, json, os, sys, collections

d = sys.argv[1]
def load(side):
    out = {}
    for f in glob.glob(os.path.join(d, side + "_*.json")):
        team = os.path.basename(f)[2:-5]
        rows = json.load(open(f, encoding="utf-8"))
        by_seed = collections.defaultdict(list)
        for r in rows:
            by_seed[r["Seed"]].append(r)
        for s, rs in by_seed.items():
            out[(team, s)] = rs
    return out

A, B = load("A"), load("B")
def floor(rs): return rs[0]["Floor"]
def won(rs): return int(rs[0]["Won"])
def bosses(rs): return rs[0]["BossesKilled"]
tot = collections.defaultdict(lambda: [0, 0, 0, 0, 0])
for k in sorted(set(A) & set(B)):
    t = tot[k[0]]
    t[0] += 1; t[1] += won(A[k]); t[2] += won(B[k]); t[3] += floor(B[k]) - floor(A[k]); t[4] += bosses(B[k]) - bosses(A[k])
n = wa = wb = fl = bo = 0
for team, (c, a, b, f, bs) in sorted(tot.items()):
    print(f"{team:34s} n {c:3d}  win A {a:3d} B {b:3d}  floor d {f / max(1, c):+.2f}  bosses d {bs:+d}")
    n += c; wa += a; wb += b; fl += f; bo += bs
print(f"{'ALL':34s} n {n:3d}  win A {wa:3d} B {wb:3d}  floor d {fl / max(1, n):+.2f}  bosses d {bo:+d}")
errs = sum(r[0]["Errors"] for side in (A, B) for r in side.values())
print("errors", errs)
