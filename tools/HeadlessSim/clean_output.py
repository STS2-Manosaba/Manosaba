"""Shrink tools/HeadlessSim/output (simulation outputs grow to tens of GB).

1. Every *.log / *.err / *.out / *.txt larger than --keep-kb is cut down to its last --keep-kb KB
   (summaries and the "SHARD DONE" resume marker are at the end; the rest is engine/mod debug noise).
2. Experiment folders untouched for --days days are packed into output/archive/<name>.tar.gz and removed.
   Folders the tools still read are never packed (KEEP).

Usage: python clean_output.py [--keep-kb 64] [--days 7] [--dry]
"""
import os, sys, tarfile, time, shutil

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "output")
KEEP = {"archive", "mpsnap", "effects", "snapshots", "snap", "teams", "snap_a10", "snap_act2", "snap_merge"}


def arg(name, default):
    return type(default)(sys.argv[sys.argv.index(name) + 1]) if name in sys.argv else default


keep_kb, days, dry = arg("--keep-kb", 64), arg("--days", 7), "--dry" in sys.argv
keep = keep_kb * 1024
saved = 0
for root, _, files in os.walk(OUT):
    if os.path.relpath(root, OUT).split(os.sep)[0] == "archive":
        continue
    for f in files:
        if not f.endswith((".log", ".err", ".out", ".txt")):
            continue
        p = os.path.join(root, f)
        n = os.path.getsize(p)
        if n <= keep:
            continue
        saved += n - keep
        if dry:
            continue
        with open(p, "rb") as fh:
            fh.seek(n - keep)
            tail = fh.read()
        nl = tail.find(b"\n")
        st0 = os.stat(p)
        with open(p, "wb") as fh:
            fh.write(b"[trimmed by clean_output.py: kept last %d KB of %d KB]\n" % (keep_kb, n // 1024))
            fh.write(tail[nl + 1:] if nl >= 0 else tail)
        os.utime(p, (st0.st_atime, st0.st_mtime))   # keep the age the folder check below relies on
print(f"logs trimmed: {saved / 1e9:.2f} GB")

cut = time.time() - days * 86400
arch = os.path.join(OUT, "archive")
packed = 0
for d in sorted(os.listdir(OUT)):
    p = os.path.join(OUT, d)
    if not os.path.isdir(p) or d in KEEP:
        continue
    # age from the data files only (logs may have been rewritten by the trim step)
    newest = max((os.path.getmtime(os.path.join(r, f)) for r, _, fs in os.walk(p) for f in fs
                  if not f.endswith((".log", ".err", ".out", ".txt"))), default=os.path.getmtime(p))
    if newest > cut:
        continue
    size = sum(os.path.getsize(os.path.join(r, f)) for r, _, fs in os.walk(p) for f in fs)
    packed += size
    if dry:
        continue
    os.makedirs(arch, exist_ok=True)
    with tarfile.open(os.path.join(arch, d + ".tar.gz"), "w:gz") as t:
        t.add(p, arcname=d)
    shutil.rmtree(p)
print(f"folders packed (before compression): {packed / 1e9:.2f} GB")
