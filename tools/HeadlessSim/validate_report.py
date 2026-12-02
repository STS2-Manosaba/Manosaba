"""validate.ps1 的 A/B 結果彙總：整體與各角色的分數、通關、配對差。"""
import glob
import json
import statistics as s
import sys
from collections import defaultdict


def load(d, p):
    res = {}
    for f in glob.glob(f"{d}/{p}_*.json"):
        for r in json.load(open(f, encoding="utf-8")):
            res[(r["Character"], str(r["Seed"]))] = r
    return res


def main(d):
    a, b = load(d, "A"), load(d, "B")
    keys = [k for k in a if k in b]
    for n, x in (("A", a), ("B", b)):
        v = list(x.values())
        print(f"{n}: {len(v)} runs  score {s.fmean(r['Score'] for r in v):.2f}  win {sum(r['Won'] for r in v)}"
              f"  act1 {sum(r['BossesKilled'] >= 1 for r in v)}  bosses {s.fmean(r['BossesKilled'] for r in v):.2f}  floor {s.fmean(r['Floor'] for r in v):.1f}")
    df = [b[k]["Score"] - a[k]["Score"] for k in keys]
    print(f"paired B-A: {s.fmean(df):+.2f} ± {s.stdev(df) / len(df) ** .5:.2f} (n={len(df)})")
    per = defaultdict(list)
    for k in keys:
        per[k[0]].append((a[k], b[k]))
    print("character        A score  B score  A act1  B act1  A win  B win")
    for c, ps in sorted(per.items()):
        print(f"{c:16} {s.fmean(x['Score'] for x, _ in ps):7.2f}  {s.fmean(y['Score'] for _, y in ps):7.2f}"
              f"  {sum(x['BossesKilled'] >= 1 for x, _ in ps):6}  {sum(y['BossesKilled'] >= 1 for _, y in ps):6}"
              f"  {sum(x['Won'] for x, _ in ps):5}  {sum(y['Won'] for _, y in ps):5}")


if __name__ == "__main__":
    main(sys.argv[1])
