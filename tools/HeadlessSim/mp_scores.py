"""P3 multiplayer card scores from mpgauntlet CSVs.

Per card: team value = mean over (seed, fight) of [(win - base_win) + (base_hp_loss - hp_loss)], i.e. the same paired
"win plus HP saved" utility the single-player trials use, but for the whole team. Also split by teammate.
Usage: python mp_scores.py <csv glob> [--single output/card_sim_values.json]
Writes output/mp_card_values.json {Character: {Card: score}} and prints the top/bottom cards and the multiplayer-only cards.
"""
import collections, csv, glob, json, os, statistics as st, sys

HERE = os.path.dirname(os.path.abspath(__file__))
pat = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "output", "mpg_*", "*.csv")
single_path = sys.argv[sys.argv.index("--single") + 1] if "--single" in sys.argv else None

vals = collections.defaultdict(list)
by_mate = collections.defaultdict(lambda: collections.defaultdict(list))
info = {}
for f in glob.glob(pat):
    for r in csv.DictReader(open(f, encoding="utf-8")):
        u = (int(r["win"]) - int(r["base_win"])) + (float(r["base_hp_loss"]) - float(r["hp_loss"]))
        key = r["character"] + "|" + r["card"]
        vals[key].append(u)
        by_mate[key][r["mates"]].append(u)
        info[key] = (r["character"], r["rarity"], r["mp_only"] == "1")

if not vals:
    sys.exit(f"no rows in {pat}")
out = {k: round(st.fmean(v), 4) for k, v in vals.items()}
nested = collections.defaultdict(dict)
for k, v in sorted(out.items(), key=lambda kv: -kv[1]):
    ch, card = k.split("|", 1)
    nested[ch][card] = v
json.dump(nested, open(os.path.join(HERE, "output", "mp_card_values.json"), "w", encoding="utf-8"), indent=1)

single = json.load(open(single_path, encoding="utf-8")) if single_path and os.path.exists(single_path) else {}
def se(v): return st.stdev(v) / len(v) ** 0.5 if len(v) > 1 else 0
rows = sorted(out, key=lambda k: -out[k])
print(f"{len(rows)} cards, {sum(len(v) for v in vals.values())} paired fights")
print(f"{'card':28s} {'char':16s} {'rar':9s} mp  score   se     n  single")
for k in rows[:15] + ["..."] + rows[-10:]:
    if k == "...": print("  ..."); continue
    c, rar, mp = info[k]
    print(f"{k.split('|', 1)[1]:28s} {c:16s} {rar:9s} {'Y' if mp else ' '}  {out[k]:+.3f} {se(vals[k]):.3f} {len(vals[k]):5d}  {single.get(info[k][0], {}).get(k.split('|', 1)[1], '')}")
mp_cards = [k for k in rows if info[k][2]]
if mp_cards:
    print("\nmultiplayer-only cards:")
    for k in mp_cards:
        best = max(by_mate[k].items(), key=lambda kv: st.fmean(kv[1]))
        worst = min(by_mate[k].items(), key=lambda kv: st.fmean(kv[1]))
        print(f"  {k.split('|', 1)[1]:28s} {info[k][0]:16s} {out[k]:+.3f}  best with {best[0]} {st.fmean(best[1]):+.3f}, worst with {worst[0]} {st.fmean(worst[1]):+.3f}")

# detail for the report page (build_report.py): se, rarity, multiplayer-only flag, best/worst teammate
detail = {}
for k in rows:
    m = {mate: st.fmean(v) for mate, v in by_mate[k].items() if len(v) >= 40}
    b = max(m.items(), key=lambda kv: kv[1]) if m else ("", 0)
    w = min(m.items(), key=lambda kv: kv[1]) if m else ("", 0)
    detail[k] = {"mp": out[k], "se": round(se(vals[k]), 4), "n": len(vals[k]), "rarity": info[k][1], "mp_only": info[k][2],
                 "best": b[0], "best_v": round(b[1], 4), "worst": w[0], "worst_v": round(w[1], 4)}
json.dump(detail, open(os.path.join(HERE, "output", "mp_card_detail.json"), "w", encoding="utf-8"), indent=1)
