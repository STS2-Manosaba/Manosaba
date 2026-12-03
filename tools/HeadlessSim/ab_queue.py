"""Run a queue of A/B validations (validate.ps1) where B = output/policy.json with some parameters changed.

Usage: python ab_queue.py BIN tag1 'k=v,k=v' tag2 'k=v' ...
  A = output/policy.json (current defaults), B = A with the given overrides.
  Optional flag per test: prefix the spec with '!' to make A = overrides-off variant instead
  (e.g. '!w_next_threat=0' tests the current default against the parameter set to 0).
Results: output/val_<tag>.out
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "output")
bin_ = sys.argv[1]
args = sys.argv[2:]
# optional: --only A,B  --runs N  --seed S  (before the tag/spec pairs)
only, runs, seed = "", "30", "2000"
while args and args[0].startswith("--"):
    if args[0] == "--only": only = args[1]
    elif args[0] == "--runs": runs = args[1]
    elif args[0] == "--seed": seed = args[1]
    args = args[2:]
base = json.load(open(os.path.join(OUT, "policy.json"), encoding="utf-8"))
for tag, spec in zip(args[::2], args[1::2]):
    reverse = spec.startswith("!")
    kv = dict(x.split("=") for x in spec.lstrip("!").split(",") if x)
    changed = dict(base, **{k: float(v) for k, v in kv.items()})
    pol = os.path.join(OUT, f"policy_{tag}.json")
    json.dump(changed, open(pol, "w", encoding="utf-8"))
    a, b = (pol, os.path.join(OUT, "policy.json")) if reverse else (os.path.join(OUT, "policy.json"), pol)
    print(f"[{tag}] A={os.path.basename(a)} B={os.path.basename(b)} {kv}", flush=True)
    with open(os.path.join(OUT, f"val_{tag}.out"), "w", encoding="utf-8") as f:
        cmd = ["powershell", "-File", os.path.join(HERE, "validate.ps1"), "-Runs", runs, "-Seed", seed, "-Asc", "10",
               "-Bin", bin_, "-Tag", f"val_{tag}", "-PolicyA", a, "-PolicyB", b]
        if only:
            cmd += ["-Only", only]
        subprocess.run(cmd, stdout=f, stderr=subprocess.STDOUT, cwd=HERE)
    print(open(os.path.join(OUT, f"val_{tag}.out"), encoding="utf-8", errors="ignore").read()[:300], flush=True)
