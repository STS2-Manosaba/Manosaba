"""Full A10 runs of two characters together (every pair of the 13, or --chars).

  python tools/card_values/party.py win     --tag <name> [--runs 40]  [--seed 900000] [--mirror] [--write]
        clear rates with the bot as it is; --write puts them into tools/card_score/output/party.json (web page, "multiplayer")
  python tools/card_values/party.py explore --tag <name> [--runs 130] [--seed 950000]
        30% random card choices, for: python tools/card_values/fit.py --tag <name> --party --write

Runs are per pair, in files of 10; output/explore_<tag>/A+B_<seed>.json. The same command continues after an interruption. Settings are frozen
in the folder at the first start. About 7 s a run on one core: 78 pairs x 40 = 1 to 2 hours, 78 x 130 = 2.5 to 5 hours on 6 cores."""
import argparse, collections, concurrent.futures as cf, datetime, itertools, json, os, re, shutil, subprocess, sys, time
from common import *

ap = argparse.ArgumentParser()
ap.add_argument("mode", choices=["win", "explore"])
ap.add_argument("--tag", required=True)
ap.add_argument("--chars", default="", help="only pairs with one of these characters")
ap.add_argument("--runs", type=int, default=0, help="runs per pair")
ap.add_argument("--par", type=int, default=max(1, (os.cpu_count() or 4) - 3))
ap.add_argument("--seed", type=int, default=0, help="first seed; a new block for every new round of explore")
ap.add_argument("--mod-bin", default=None, help="folder of another Manosaba.dll")
ap.add_argument("--no-build", action="store_true")
ap.add_argument("--mirror", action="store_true", help="also two players with the same character (listed as teammate, not part of the character's average)")
ap.add_argument("--few", type=int, default=0, help="explore: cards taken fewer times than this in pick_stats_mp.json join the random choices as extra options")
ap.add_argument("--write", action="store_true")
a = ap.parse_args()
sel = set(names(a.chars))
runs, seed = a.runs or (40 if a.mode == "win" else 130), a.seed or (900000 if a.mode == "win" else 950000)
D = OUT / f"explore_{a.tag}"
D.mkdir(parents=True, exist_ok=True)
if not a.no_build:
    build()
frozen = {}
for n in ("policy.json", "policy_char.json", "pick_run_values.json", "pick_run_values_mp.json"):
    f = frozen[n] = D / (n.replace(".json", "") + "_used.txt")
    if not f.exists() and (OUT / n).exists():
        save(dict(load(OUT / n), pick_explore=0.3), f, 1) if n == "policy.json" and a.mode == "explore" else shutil.copy(OUT / n, f)
E = env(a.mod_bin)


def few_cards(limit):
    """{character: [cards seldom taken as a reward, and the Ancient ones (magic of a character), which never are one]}; those and the cards only for
    parties are listed three times, so they come up more often"""
    cards = [c for c in load(STATS.parent / "data.json")["cards"] if c.get("source") == "mod" and c.get("rarity") in ("Common", "Uncommon", "Rare", "Ancient")]
    seen = load(STATS_MP)["cards"] if STATS_MP.exists() else {}
    src = re.sub(r"//[^\n]*", "", (REPO / "Manosaba" / "Characters" / "Common" / "CommonCardExclusions.cs").read_text(encoding="utf-8-sig"))
    excl = {m[1]: set(re.findall(r"typeof\((\w+)\)", m[2])) for m in re.finditer(r"(\w+)CardPool\)\]\s*=\s*\[([\s\S]*?)\]", src)}
    made = set(re.findall(r'"(\w+)": "', re.search(r"^MADE_BY = \{(.*)\}", (REPO / "tools" / "card_score" / "build_v2.py").read_text(encoding="utf-8"), re.M)[1]))   # exist only during a fight
    return {ch: [c["name"] for c in cards for _ in range(3 if c.get("mp") == "MultiplayerOnly" or c["rarity"] == "Ancient" else 1)
                 if c["name"] not in made | REALTIME and (c["pool"] == ch or c["pool"] == "Common" and ch != "HoshoMago" and c["name"] not in excl.get(ch, ()))   # Mago draws tarot cards only
                 and seen.get(f"{ch}|{c['name']}", [0] * 5)[4] < limit] for ch in CH}


EXTRA = []
if a.few and a.mode == "explore":
    if not (D / "extra_cards.txt").exists():
        save(few_cards(a.few), D / "extra_cards.txt", 1)
    EXTRA = ["--explore-extra", str(D / "extra_cards.txt")]


def run(j):
    (x, y), s = j
    f = D / f"{x}+{y}_{s}.json"
    if f.exists():
        return 0
    tmp = str(f) + ".tmp"
    cmd = ["dotnet", str(BIN / "HeadlessSim.dll"), "mprun", f"{x},{y}", "--runs", "10", "--seed", str(s), "--asc", "10", "--policy", str(frozen["policy.json"]),
           "--char-policy", str(frozen["policy_char.json"]), "--pick-run-values", str(frozen["pick_run_values.json"]), "--pick-run-values-mp", str(frozen["pick_run_values_mp.json"]), "--json", tmp, *EXTRA]
    for _ in range(2):      # a rare crash of the simulator between two threads does not repeat
        r = subprocess.run(cmd, cwd=OUT, env=E, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, creationflags=IDLE)
        if r.returncode == 0 and os.path.exists(tmp):
            os.replace(tmp, f)
            return 0
    print(f"FAILED {x}+{y} seed {s}: {r.stderr.decode('utf-8', 'replace')[-400:]}", flush=True)
    return 1


jobs = [(p, seed + 10 * k) for k in range(-(-runs // 10)) for p in [*itertools.combinations(CH, 2), *([(c, c) for c in CH] if a.mirror else [])] if sel & set(p)]
t0, done, bad = time.time(), 0, 0
with cf.ThreadPoolExecutor(a.par) as ex:
    for r in ex.map(run, jobs):
        done, bad = done + 1, bad + r
        if done % 20 == 0 or done == len(jobs):
            print(f"{done}/{len(jobs)} files, {(time.time() - t0) / 60:.0f} min, failed {bad}", flush=True)
if a.mode == "win":
    R = collections.defaultdict(list)        # pair -> (won, act 1 passed)
    for f in D.glob("*+*.json"):
        rows = load(f)
        for x, y in zip(rows[::2], rows[1::2]):
            R[x["Character"], y["Character"]].append((x["Won"], x["Won"] or x["Act"] >= 1))
    rate = lambda v, k: round(sum(x[k] for x in v) / len(v), 4)
    P = {"built": datetime.date.today().isoformat(), "chars": {}}
    for c in CH:
        mine = {p: v for p, v in R.items() if c in p}
        if mine:
            allv = [x for p, v in mine.items() if p[0] != p[1] for x in v]
            P["chars"][c] = {"n": len(allv), "win": rate(allv, 0), "act1": rate(allv, 1), "with": {p[1] if p[0] == c else p[0]: [rate(v, 0), len(v)] for p, v in mine.items()}}
    for c, v in sorted(P["chars"].items(), key=lambda t: -t[1]["win"]):
        w = sorted(v["with"].items(), key=lambda t: -t[1][0])
        print(f"{c:16s} clear {v['win']:.0%}  act 1 {v['act1']:.0%}  runs {v['n']}  best with {w[0][0]} {w[0][1][0]:.0%}, worst with {w[-1][0]} {w[-1][1][0]:.0%}")
    if a.write:
        if len(P["chars"]) < len(CH) or bad:
            sys.exit("not written: not every pair has been played")
        save(P, REPO / "tools" / "card_score" / "output" / "party.json", 1)
        print("written: tools/card_score/output/party.json")
sys.exit(1 if bad else 0)
