"""Compare boss turns of teams vs the same characters solo (output of mp_boss_trace.ps1).
Usage: python boss_trace_report.py output/mpt_boss
Per boss and mode: incoming damage per player turn, block at end of turn, unblocked part, cards played, turns."""
import json, glob, os, re, sys, collections, statistics as st

D = sys.argv[1] if len(sys.argv) > 1 else 'output/mpt_boss'
T = re.compile(r'^T(\d+) HP (-?\d+) blk (\d+) E (-?\d+) in (-?\d+)')
E = re.compile(r'^\s+end HP (-?\d+) blk (\d+)')
S = collections.defaultdict(lambda: collections.defaultdict(list))
for f in glob.glob(os.path.join(D, '*.json')):
    mode = 'team' if os.path.basename(f).startswith('team_') else 'solo'
    for r in json.load(open(f, encoding='utf-8')):
        for rm in r['Rooms'] or []:
            if rm['Type'] != 'Boss' or not rm.get('TurnLog'):
                continue
            key = (rm['Act'], rm['Detail'].split(' ')[0], mode)
            s = S[key]
            s['fights'].append(rm['HpAfter'] <= 0)
            cur = None
            for line in rm['TurnLog']:
                m = T.match(line)
                if m:
                    cur = {'in': int(m.group(5)), 'E': int(m.group(4)), 'cards': 0}
                    continue
                if cur is None:
                    continue
                if line.startswith('  > '):
                    cur['cards'] += 1
                m = E.match(line)
                if m:
                    blk = int(m.group(2))
                    s['in'].append(cur['in']); s['blk'].append(blk)
                    s['unb'].append(max(0, cur['in'] - blk)); s['cards'].append(cur['cards'])
                    cur = None
print(f"{'act':3s} {'boss':24s} {'mode':5s} {'fights':>6s} {'died':>5s} {'turns':>6s} {'in':>6s} {'blk':>6s} {'unblk':>6s} {'cards':>6s}")
for k in sorted(S):
    s = S[k]
    if not s['in']:
        continue
    n = len(s['fights'])
    print(f"{k[0]:<3d} {k[1][:24]:24s} {k[2]:5s} {n:6d} {st.mean(s['fights']):5.2f} {len(s['in']) / n:6.1f} {st.mean(s['in']):6.1f} {st.mean(s['blk']):6.1f} {st.mean(s['unb']):6.1f} {st.mean(s['cards']):6.2f}")
