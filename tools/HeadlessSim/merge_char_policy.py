"""Per-character policy files for tuning.

  python merge_char_policy.py --prepare A,B,...  write output/tune_char/<C>.start.json = policy.json + current overrides
  python merge_char_policy.py                    merge accepted changes (tune logs) into output/policy_char.json,
                                                 keeping earlier overrides
"""
import glob
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "output")
TUNE = os.path.join(OUT, "tune_char")
PC = os.path.join(OUT, "policy_char.json")
base = json.load(open(os.path.join(OUT, "policy.json"), encoding="utf-8"))
current = json.load(open(PC, encoding="utf-8")) if os.path.exists(PC) else {}

if len(sys.argv) > 2 and sys.argv[1] == "--prepare":
    os.makedirs(TUNE, exist_ok=True)
    for c in sys.argv[2].split(","):
        json.dump(dict(base, **current.get(c, {})), open(os.path.join(TUNE, c + ".start.json"), "w", encoding="utf-8"))
    print("prepared start policies")
    sys.exit(0)

out = {c: dict(v) for c, v in current.items()}
for f in sorted(glob.glob(os.path.join(TUNE, "*.json"))):
    if f.endswith(".start.json"):
        continue
    c = os.path.splitext(os.path.basename(f))[0]
    try:
        tuned = json.load(open(f, encoding="utf-8"))
    except Exception:
        continue
    log = os.path.join(TUNE, c + ".log")
    accepted = set()
    if os.path.exists(log):
        for line in open(log, encoding="utf-8", errors="ignore"):
            if "ACCEPT" in line and "] " in line:
                accepted.add(line.split("] ", 1)[1].split(":")[0].strip())
    diff = {k: tuned[k] for k in accepted if k in tuned}
    if diff:
        out.setdefault(c, {}).update(diff)
    print(f"{c:16} +{len(diff)} params: {diff}")
json.dump(out, open(PC, "w", encoding="utf-8"), indent=1)
print("->", PC, {c: len(v) for c, v in out.items()})
