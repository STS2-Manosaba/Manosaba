"""After an accepted card change: new two-player values of the changed cards, the clear rates of the pairs of these characters, and the four-player
values derived from them. Called by apply.ps1 (one character) and apply_all.ps1 (all). The mod must be built with the change.

  python tools/card_balance/team_update.py --chars TonoHanna --cards Card1,Card2 --tag <name> [--runs 100] [--win-runs 40]
  python tools/card_balance/team_update.py --four          only derive the four-player values again (seconds)

--runs / --win-runs are per pair; one character has 12 pairs. 100 + 40 runs: about 40 minutes on 6 cores for one character. 0 skips that part.
The same command continues after an interruption. Other cards keep their values."""
import argparse, statistics, subprocess, sys, time
from pathlib import Path

HERE = Path(__file__).resolve().parent
CV = HERE.parent / "card_values"
sys.path.insert(0, str(CV))
from common import *
from card_sig import sigs

ap = argparse.ArgumentParser()
ap.add_argument("--chars", default="")
ap.add_argument("--cards", default="")
ap.add_argument("--tag", default="")
ap.add_argument("--runs", type=int, default=100)
ap.add_argument("--win-runs", type=int, default=40)
ap.add_argument("--par", type=int, default=0)
ap.add_argument("--mod-bin", default="")
ap.add_argument("--four", action="store_true")
ap.add_argument("--all", action="store_true", help="with --four: every card, after a new measurement of all two-player values")
a = ap.parse_args()


def tool(name, *args):
    cmd = [sys.executable, "-X", "utf8", str(CV / name), *args]
    if subprocess.run(cmd).returncode:
        sys.exit(f"{name} failed: {' '.join(args)}")


def four():
    """four players = slope x two-player points + a bonus for powers (see fit.py --size 4); only for cards whose two-player value is newer"""
    if not STATS_4P.exists() or not STATS_MP.exists():
        return
    F, two, data = load(STATS_4P), load(STATS_MP), load(STATS.parent / "data.json")
    kind = {(c["pool"], c["name"]): c.get("type") for c in data["cards"] if c.get("source") == "mod"}
    m, n = F["model"], 0
    if a.all:       # the model compares a card with the average of its character
        for ch, c in m["chars"].items():
            c["two"] = round(statistics.fmean(v[0] for k, v in two["cards"].items() if k.startswith(ch + "|")), 4)
    for key, v in two["cards"].items():
        ch, k = key.split("|")
        # measured again although the card is the same: the bot plays it differently now
        again = a.all or ch in a.chars.split(",") and k in a.cards.split(",")
        if ch not in m["chars"] or not again and key in F["cards"] and F["sig"].get(key) == two["sig"].get(key):
            continue
        c = m["chars"][ch]
        power = float((kind.get((ch, k)) or kind.get(("Common", k))) == "Power")
        F["cards"][key] = [round(m["slope"] * (v[0] - c["two"]) + m["power"] * (power - c["power"]) + c["base"], 3),
                           round((m["tau"] + (m["slope"] * v[1]) ** 2) ** .5, 3), 0, {f"act{x}": {"n": 0, "d": 0, "se": 0} for x in (1, 2, 3)}, 0]
        if key in two["sig"]:
            F["sig"][key] = two["sig"][key]
        n += 1
    save(F, STATS_4P)
    print(f"four players: {n} cards derived from the new two-player values", flush=True)


if not a.four:
    if not a.chars or not a.tag:
        sys.exit("--chars and --tag are needed (or --four)")
    names(a.chars)
    more = (["--par", str(a.par)] if a.par else []) + (["--mod-bin", a.mod_bin] if a.mod_bin else [])
    # new seeds for every tag, the same ones when the command is repeated
    f = OUT / f"explore_{a.tag}_mp" / "seed.txt"
    f.parent.mkdir(parents=True, exist_ok=True)
    if not f.exists():
        f.write_text(str(6000000 + int(time.time() / 60) % 3000000 * 1000 % 900000000))
    seed = int(f.read_text())
    built = []
    if a.cards and a.runs:
        print(f"two players: random choices with {a.cards}", flush=True)
        tool("party.py", "explore", "--tag", a.tag + "_mp", "--chars", a.chars, "--force", a.cards, "--runs", str(a.runs), "--seed", str(seed), *more)
        built = ["--no-build"]
        tool("fit.py", "--tag", a.tag + "_mp", "--party", "--chars", a.chars, "--changed", a.cards, "--only-changed", "--write", *(["--mod-bin", a.mod_bin] if a.mod_bin else []))
    if a.win_runs:
        print("two players: clear rates", flush=True)
        tool("party.py", "win", "--tag", a.tag + "_mpwin", "--chars", a.chars, "--runs", str(a.win_runs), "--seed", str(seed + 500000), "--write", *built, *more)
four()
