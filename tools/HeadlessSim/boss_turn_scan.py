import json, glob, re, collections, sys
d = sys.argv[1] if len(sys.argv) > 1 else 'output/val_trace'
zero_block = collections.Counter(); unplayed = collections.Counter(); ex = []
turns = 0
for f in sorted(glob.glob(d + '/A_*.json')):
    for r in json.load(open(f, encoding='utf-8')):
        for room in r['Rooms']:
            tl = room.get('TurnLog')
            if not tl or room['Type'] != 'Boss': continue
            cur = None; plays = []
            for line in tl:
                if line.startswith('T'):
                    m = re.match(r'T(\d+) HP (\d+) blk (\d+) E (\d+) in (\d+)', line)
                    cur = dict(t=int(m.group(1)), inc=int(m.group(5)), line=line); plays = []
                elif line.strip().startswith('>'):
                    plays.append(line.strip()[2:])
                elif line.strip().startswith('end') and cur:
                    turns += 1
                    m = re.match(r'\s*end HP (\d+) blk (\d+) E (\d+)', line)
                    blk, e = int(m.group(2)), int(m.group(3))
                    left = line.split('| left ')[-1].split(',') if '| left ' in line else []
                    playable = []
                    for x in left:
                        if not x or '!' in x: continue
                        nm, _, cost = x.rpartition(':')
                        try: cost = int(cost)
                        except: continue
                        if 0 <= cost <= e: playable.append(nm)
                    if cur['inc'] == 0 and blk >= 10:
                        zero_block[r['Character']] += 1
                        if len(ex) < 6: ex.append(('ZERO', r['Character'], room['Detail'], cur['line'][:200], plays, line[:160]))
                    if playable:
                        unplayed[r['Character']] += 1
                        if len(ex) < 12: ex.append(('UNPLAYED', r['Character'], room['Detail'], cur['line'][:200], plays, playable))
print('boss turns', turns)
print('zero-incoming turns ending with >=10 block', sum(zero_block.values()), dict(zero_block))
print('turns ending with affordable playable cards left', sum(unplayed.values()), dict(unplayed))
for e in ex: print(e)
