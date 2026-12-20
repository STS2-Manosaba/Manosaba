"""Failure-driven fight set: turn the fights where full runs were lost into replay specs.
Idea from "Zero-Search RL for StS2 with Failure-Driven Restarts" (arXiv 2611.12088): spend test effort
where complete runs are actually lost. Needs run JSONs made with --room-snapshots (deck, relics, potions,
slots, HP and max HP on entering each room).
usage: python -I fail_set.py <out_dir> <run_json> [<run_json> ...] [--near 0.15]
  writes <out_dir>/<Character>.json (replay spec list) and prints counts per character / act / room type.
  --near F also adds won fights that ended at or below F x max HP (near deaths).
  --sample P also adds each other fight with probability P (deterministic hash), so a tuning set also
  covers the ordinary fights where HP is kept or lost."""
import json, sys, os, collections, zlib

args = sys.argv[1:]
near = None; sample = 0.0
if '--near' in args:
    i = args.index('--near'); near = float(args[i + 1]); del args[i:i + 2]
if '--sample' in args:
    i = args.index('--sample'); sample = float(args[i + 1]); del args[i:i + 2]
out, files = args[0], args[1:]
os.makedirs(out, exist_ok=True)
specs = collections.defaultdict(list)
stat = collections.Counter()
for fn in files:
    for r in json.load(open(fn, encoding='utf-8')):
        rooms = r.get('Rooms') or []
        for k, room in enumerate(rooms):
            if room.get('Type') not in ('Monster', 'Elite', 'Boss') or not room.get('Deck'):
                continue
            last = k == len(rooms) - 1
            died = last and not r['Won']
            mh = room.get('MaxHpBefore') or r['MaxHp']
            close = near is not None and not died and room['HpAfter'] <= near * mh
            picked = not (died or close) and sample > 0 and \
                zlib.crc32(f"{r['Character']}|{r['Seed']}|{room['Floor']}".encode()) % 100000 < sample * 100000
            if not (died or close or picked):
                continue
            kind = 'died' if died else 'near' if close else 'sample'
            enc = room['Detail'].split(' ')[0]
            specs[r['Character']].append({
                'character': r['Character'], 'seed': r['Seed'], 'floor': room['Floor'], 'act': room['Act'], 'type': room['Type'],
                'encounter': enc, 'asc': 10, 'deck': [d.split('|')[0] for d in room['Deck']],
                'relics': room['Relics'],   # "name|rarity|state" strings, same format the snapshot gauntlet uses
                'potions': room.get('Potions') or [], 'slots': room.get('Slots') or 3,
                'hp': room['HpBefore'], 'maxHp': mh, 'died': died, 'kind': kind,
            })
            stat[(r['Character'], room['Act'], room['Type'], kind)] += 1
for ch, lst in specs.items():
    json.dump(lst, open(os.path.join(out, ch + '.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=0)
by = collections.Counter()
for (ch, a, t, kind), n in stat.items(): by[(a, t, kind)] += n
for k in sorted(by): print(k, by[k])
print({ch: len(v) for ch, v in sorted(specs.items())})
