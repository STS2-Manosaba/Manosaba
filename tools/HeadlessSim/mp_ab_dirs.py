"""Compare two mp_ab output dirs run on the same seeds (e.g. old vs new build).
Usage: python mp_ab_dirs.py output/mpa_old A output/mpa_new A"""
import json, glob, os, sys, statistics as st

def load(d, side):
    res = {}
    for f in glob.glob(os.path.join(d, f'{side}_*.json')):
        team = os.path.basename(f)[len(side) + 1:-5]
        rows = json.load(open(f, encoding='utf-8'))
        runs = {}
        for r in rows:
            runs.setdefault(r['Seed'], r)   # first row per seed = the team result (all rows share Won/Floor)
        res[team] = runs
    return res

a, b = load(sys.argv[1], sys.argv[2]), load(sys.argv[3], sys.argv[4])
tw = [0, 0]; fl = []; bk = 0
for team in sorted(set(a) & set(b)):
    seeds = sorted(set(a[team]) & set(b[team]))
    wa = sum(a[team][s]['Won'] for s in seeds); wb = sum(b[team][s]['Won'] for s in seeds)
    d = [b[team][s]['Floor'] - a[team][s]['Floor'] for s in seeds]
    k = sum(b[team][s]['BossesKilled'] - a[team][s]['BossesKilled'] for s in seeds)
    tw[0] += wa; tw[1] += wb; fl += d; bk += k
    print(f'{team:34s} n {len(seeds):3d} win {wa:3d} -> {wb:3d}  floor d {st.mean(d):+.2f}  bosses d {k:+d}')
print(f'ALL n {len(fl)} win {tw[0]} -> {tw[1]}  floor d {st.mean(fl):+.2f}  bosses d {bk:+d}')
