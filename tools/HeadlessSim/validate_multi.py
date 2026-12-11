"""Pool validate.ps1 results over several seed folders and compare any two arms by paired run score.
Usage: python validate_multi.py "output/mroom_*:A" "output/mroom_*:B" [more arms...]
Each arm is <folder glob>:<A|B>; arms are paired by (folder seed, character, run seed); every arm is compared with the first."""
import glob, json, re, statistics as s, sys


def load(arm):
    pat, side = arm.rsplit(":", 1)
    res = {}
    for d in sorted(glob.glob(pat)):
        seed = re.search(r"(\d+)$", d.rstrip("/\\"))
        for f in glob.glob(f"{d}/{side}_*.json"):
            for r in json.load(open(f, encoding="utf-8")):
                res[(seed[1] if seed else d, r["Character"], str(r["Seed"]))] = r
    return res


by_char = "--by-char" in sys.argv
arms = [(a, load(a)) for a in sys.argv[1:] if a != "--by-char"]
base_name, base = arms[0]
for name, x in arms:
    v = list(x.values())
    if not v:
        print(f"{name}: no runs"); continue
    line = (f"{name:28} {len(v):5} runs  score {s.fmean(r['Score'] for r in v):6.2f}  win {sum(r['Won'] for r in v):4}"
            f"  act1 {sum(r['BossesKilled'] >= 1 for r in v):4}  floor {s.fmean(r['Floor'] for r in v):5.1f}")
    if x is not base:
        keys = [k for k in x if k in base]
        df = [x[k]["Score"] - base[k]["Score"] for k in keys]
        if len(df) > 1:
            line += f"  | vs first {s.fmean(df):+.2f} ± {s.stdev(df) / len(df) ** .5:.2f} (n={len(df)})"
    print(line)

# --by-char: per-character paired difference of every arm vs the first (for per-character adoption via policy_char.json)
if by_char:
    chars = sorted({k[1] for k in base})
    for name, x in arms[1:]:
        print(f"\n{name} vs {base_name} by character")
        for c in chars:
            keys = [k for k in x if k in base and k[1] == c]
            if len(keys) < 2:
                continue
            df = [x[k]["Score"] - base[k]["Score"] for k in keys]
            wd = sum(x[k]["Won"] for k in keys) - sum(base[k]["Won"] for k in keys)
            ad = sum(x[k]["BossesKilled"] >= 1 for k in keys) - sum(base[k]["BossesKilled"] >= 1 for k in keys)
            print(f"  {c:16} n={len(keys):4} {s.fmean(df):+6.2f} ± {s.stdev(df) / len(df) ** .5:.2f}  wins {wd:+3}  act1 {ad:+3}")
