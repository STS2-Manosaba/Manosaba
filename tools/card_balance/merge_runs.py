"""Merge sharded `run --json` outputs (lists of RunResult) into one file, in seed order.
Usage: python merge_runs.py OUT.json "DIR/side_*.json"   (check.ps1 runs each side as seed-block shards)"""
import glob
import json
import re
import sys

out, pattern = sys.argv[1], sys.argv[2]
files = sorted(glob.glob(pattern), key=lambda f: int(re.search(r"_(\d+)\.json$", f).group(1)))
if not files:
    sys.exit(f"merge_runs: no shard matches {pattern}")
runs = []
for f in files:
    with open(f, encoding="utf-8-sig") as fh:
        runs.extend(json.load(fh))
with open(out, "w", encoding="utf-8") as fh:
    json.dump(runs, fh, ensure_ascii=False, indent=2)
print(f"merge_runs: {len(files)} shards, {len(runs)} runs -> {out}")
