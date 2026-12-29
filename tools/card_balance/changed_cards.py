"""Which cards changed, and a copy of the bot's pick table without them.

  python changed_cards.py --character TonoHanna --baseline <snapshot name> [--cards A,B] [--table out.json]

Prints the changed card classes (comma list, last line). Found by comparing the card files of the character and of Common/ with the commit of the
snapshot (class by class); --cards adds to them. A changed POWER or RELIC is not traced to the cards that use it: pass those cards with --cards.
--table writes output/pick_run_values.json without the rows of these cards. The bot then judges them by its re-valued pick value (revalue_char.py)
instead of the value measured before the change, for the candidate and the baseline alike."""
import argparse, json, re, subprocess, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
ap = argparse.ArgumentParser()
ap.add_argument("--character", required=True)
ap.add_argument("--baseline", default="")
ap.add_argument("--cards", default="")
ap.add_argument("--table", default="")
a = ap.parse_args()


def git(*x):
    r = subprocess.run(["git", "-C", str(REPO), *x], capture_output=True)
    return r.stdout.decode("utf-8", "replace") if r.returncode == 0 else ""


def classes(text):
    """class name -> its source text"""
    text = re.sub(r"//.*", "", text.replace("\r", ""))
    m = list(re.finditer(r"\bclass\s+(\w+)", text))
    return {x[1]: re.sub(r"\s+", " ", text[x.start():(m[i + 1].start() if i + 1 < len(m) else len(text))]) for i, x in enumerate(m)}


found = set()
if a.baseline:
    info = HERE / "baselines" / a.baseline / "baseline.json"
    if not info.exists():
        sys.exit(f"no snapshot {a.baseline}: {info} is missing (run snapshot.ps1 before editing cards)")
    commit = json.loads(info.read_text(encoding="utf-8-sig"))["commit"]
    dirs = [f"Manosaba/Characters/{a.character}/Cards", "Manosaba/Characters/Common/Cards"]
    files = git("diff", "--name-only", commit, "--", *dirs).split() + git("ls-files", "--others", "--exclude-standard", "--", *dirs).split()
    for f in sorted({x for x in files if x.endswith(".cs")}):
        p = REPO / f
        new = classes(p.read_text(encoding="utf-8-sig", errors="replace")) if p.exists() else {}
        old = classes(git("show", f"{commit}:{f}").lstrip("﻿"))
        found |= {k for k, v in new.items() if old.get(k) != v}
given = {c.strip() for c in a.cards.split(",") if c.strip()}
cards = sorted(found | given)
if a.table:
    t = json.load(open(REPO / "tools/HeadlessSim/output/pick_run_values.json", encoding="utf-8"))
    n = 0
    for ch in t:
        for c in cards:
            n += t[ch].pop(c, None) is not None
    json.dump(t, open(a.table, "w", encoding="utf-8"), ensure_ascii=False)
    print(f"pick table without {n} rows -> {a.table}")
if found - given and a.cards:
    print("also changed since the snapshot:", ",".join(sorted(found - given)))
print(",".join(cards))
