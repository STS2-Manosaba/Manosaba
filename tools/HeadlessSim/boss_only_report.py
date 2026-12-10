"""Read boss_only_ab.ps1 logs: baseline win rate per policy and character.
Usage: python boss_only_report.py output/bo_sand"""
import glob, os, re, sys, collections
D = sys.argv[1]
R = collections.defaultdict(dict)
H = collections.defaultdict(dict)
for f in glob.glob(os.path.join(D, '*.log')):
    pol, ch = os.path.basename(f)[:-4].split('__')
    txt = open(f, encoding='utf-8', errors='replace').read()
    m = re.search(r'shard 0/1\].*?(\d+)%', txt) or re.search(r'base win (\d+)%', txt)
    if m: R[pol][ch] = int(m.group(1))
    h = re.search(r'base_hp_loss ([0-9.]+)', txt)
    if h: H[pol][ch] = float(h.group(1))
pols = sorted(R)
chars = sorted({c for p in R.values() for c in p})
print(f"{'char':16s}" + ''.join(f'{p[:12]:>13s}' for p in pols))
for c in chars:
    print(f'{c:16s}' + ''.join(f"{R[p].get(c, float('nan')):13.0f}" for p in pols))
print(f"{'MEAN':16s}" + ''.join(f'{sum(R[p].values()) / max(1, len(R[p])):13.1f}' for p in pols))
if any(H.values()):
    print('hp loss (fraction of max HP; wins 0..1, losses 1+)')
    for c in chars:
        print(f'{c:16s}' + ''.join(f"{H[p].get(c, float('nan')):13.4f}" for p in pols))
    print(f"{'MEAN':16s}" + ''.join(f'{sum(H[p].values()) / max(1, len(H[p])):13.4f}' for p in pols))
