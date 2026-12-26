"""Step 1: full A10 runs in which 30% of the card rewards are answered at random (uniform over the offered cards and "skip").
Random choices are what makes the values unbiased: a card is not good only because the bot took it in good runs.

  python tools/card_values/explore.py --tag <name> [--chars A,B] [--runs 1800] [--par N] [--seed 3000000] [--mod-bin folder] [--no-build]

Writes output/explore_<tag>/<Character>_<seed>.json (60 runs a file) and can be started again with the same command after an interruption:
finished files are kept. Settings are frozen in the folder at the first start. About 1800 runs per character are needed for a new table."""
import argparse, concurrent.futures as cf, json, os, shutil, subprocess, sys, time
from common import *

ap = argparse.ArgumentParser()
ap.add_argument("--tag", required=True)
ap.add_argument("--chars", default="")
ap.add_argument("--runs", type=int, default=1800, help="runs per character")
ap.add_argument("--par", type=int, default=max(1, (os.cpu_count() or 4) - 3), help="simulations at the same time")
ap.add_argument("--seed", type=int, default=3000000, help="first seed; use another block for every new round")
ap.add_argument("--mod-bin", default=None, help="folder of another Manosaba.dll (a snapshot); default: the current build")
ap.add_argument("--drop", default="", help="changed cards: their row of the present table is not used while playing")
ap.add_argument("--sim-values", default="", help="other card_sim_values.json, e.g. with the re-valued new or changed cards")
ap.add_argument("--extra", default="", help="more options for the simulator, e.g. a sim-only variant (card_balance/check.ps1)")
ap.add_argument("--no-build", action="store_true")
a = ap.parse_args()
chars = names(a.chars)
D = OUT / f"explore_{a.tag}"
D.mkdir(parents=True, exist_ok=True)
if not a.no_build:
    build()
# a second start continues with the seeds of the first one
sf = D / "first_seed.txt"
if sf.exists():
    a.seed = int(sf.read_text())
else:
    sf.write_text(str(a.seed))
pol, chp, tab = D / "policy_used.txt", D / "char_used.txt", D / "table_used.txt"
if not pol.exists():
    save(dict(load(OUT / "policy.json"), pick_explore=0.3), pol, 1)
    shutil.copy(OUT / "policy_char.json", chp)
    t = load(TABLE)
    for ch in t:
        for c in filter(None, a.drop.split(",")):
            t[ch].pop(c, None)
    save(t, tab)
E = env(a.mod_bin)


def run(j):
    s, c = j
    f = D / f"{c}_{s}.json"
    if f.exists():
        return 0
    tmp = str(f) + ".tmp"
    r = subprocess.run(["dotnet", str(BIN / "HeadlessSim.dll"), "run", c, "--runs", "60", "--seed", str(s), "--asc", "10", "--policy", str(pol), "--char-policy", str(chp),
                        "--pick-run-values", str(tab), "--json", tmp, *(["--sim-values", a.sim_values] if a.sim_values else []), *a.extra.split()], cwd=OUT, env=E, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, creationflags=IDLE)
    if r.returncode != 0 or not os.path.exists(tmp):
        print(f"FAILED {c} seed {s}: {r.stderr.decode('utf-8', 'replace')[-400:]}", flush=True)
        return 1
    os.replace(tmp, f)
    return 0


jobs = [(a.seed + 100 * i, c) for i in range(-(-a.runs // 60)) for c in chars]
t0 = time.time()
done = bad = 0
with cf.ThreadPoolExecutor(a.par) as ex:
    for r in ex.map(run, jobs):
        done += 1
        bad += r
        if done % 10 == 0 or done == len(jobs):
            print(f"{done}/{len(jobs)} files, {(time.time() - t0) / 60:.0f} min, failed {bad}", flush=True)
sys.exit(1 if bad else 0)
