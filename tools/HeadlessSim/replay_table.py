# Side-by-side table of replay logs: python replay_table.py <tag> <policy1,policy2,...>
import os, re, sys

here = os.path.dirname(os.path.abspath(__file__))
tag, pols = sys.argv[1], sys.argv[2].split(",")
pat = re.compile(r"^F\s*(\d+) (\w+)\s+(\S+)\s+start (\d+)/(\d+) you\s+(-?\d+) \| bot win (\d+)/(\d+) avg ([\d.]+).*?(?:eff you (-?\d+) bot ([\d.]+))?$")
rows, order = {}, []
for p in pols:
    for ln in open(os.path.join(here, "output", f"{tag}_{p}.log"), encoding="utf-8", errors="replace"):
        m = pat.match(ln)
        if not m:
            continue
        key = int(m[1])
        if key not in rows:
            rows[key] = dict(type=m[2], enc=m[3], start=int(m[4]), you=int(m[6]), ye=int(m[10]) if m[10] else int(m[6]), res={})
            order.append(key)
        rows[key]["res"][p] = (int(m[7]), int(m[8]), float(m[9]), float(m[11]) if m[11] else float(m[9]))
# each cell: wins/runs, end HP avg, effective HP avg (end HP + heal still held in potions); you: end / effective
print(f"{'floor':>5} {'type':<7} {'encounter':<28} {'start':>5} {'you':>7} | " + " | ".join(f"{p:>22}" for p in pols))
tot = {p: [0, 0, 0.0, 0.0] for p in pols}
for k in sorted(order):
    r = rows[k]
    cells = []
    for p in pols:
        if p in r["res"]:
            w, n, a, e = r["res"][p]
            tot[p][0] += w; tot[p][1] += n; tot[p][2] += a; tot[p][3] += e
            cells.append(f"{w:>2}/{n:<2} {a:5.1f} {e:5.1f}")
        else:
            cells.append(" " * 22)
    print(f"{k:>5} {r['type']:<7} {r['enc'][:28]:<28} {r['start']:>5} {r['you']:>3}/{r['ye']:<3} | " + " | ".join(f"{c:>22}" for c in cells))
print(f"{'total':>5} {'':<7} {'':<28} {'':>5} {sum(r['you'] for r in rows.values()):>4}/{sum(r['ye'] for r in rows.values()):<4} | "
      + " | ".join(f"{t[0]:>3}/{t[1]:<3} {t[2]:6.1f} {t[3]:6.1f}" for t in tot.values()))
