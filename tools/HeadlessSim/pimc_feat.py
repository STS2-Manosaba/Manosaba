"""Where does PIMC search overrule the greedy bot? Situation table for distillation (sim --pimc --pimc-log logs).
usage: python -I pimc_feat.py <log.csv or glob>... [--min 30]
Each logged decision: state (T/HP/E/MaxHp/Blk/In/Foes/FoeHp/Draw/Pots/Cand types), candidates (greedy first), best,
gain (HP-unit utility, see Pimc.Utility), switched. Prints switch rate and gain per situation bin, and the most common
greedy -> search card-type changes, so a concentrated situation can become a rule (rules of the "avoid a fatal
mistake" kind have worked best here; scoring bonuses mostly failed)."""
import csv, glob, re, sys, collections

args = [a for a in sys.argv[1:] if not a.startswith('--')]
MIN = int(sys.argv[sys.argv.index('--min') + 1]) if '--min' in sys.argv else 30
files = [f for a in args for f in glob.glob(a)]
R = re.compile(r'T(\d+) HP (\d+) E (\d+) MaxHp (\d+) Blk (\d+) In (\d+) Foes (\d+) FoeHp (\d+) Draw (\d+) Pots (\d+) Cand (\S+)')
rows = []
for f in files:
    for r in csv.DictReader(open(f, encoding='utf-8')):
        m = R.match(r['state'])
        if not m: continue
        t, hp, e, mx, blk, inc, foes, foehp, draw, pots = map(int, m.groups()[:10])
        ctypes = m.group(11).split('/')
        cands = [c.split('=')[0] for c in r['candidates'].split('/')]
        if len(set(cands)) < 2: continue
        best = r['best']
        bi = cands.index(best) if best in cands else 0
        sw = r['switched'] == '1' and bi != 0
        rows.append(dict(ch=r['character'], enc=r['encounter'], t=t, hp=hp, e=e, mx=mx, blk=blk, inc=inc, foes=foes, foehp=foehp,
                         draw=draw, pots=pots, g=ctypes[0], b=ctypes[bi] if sw else ctypes[0], sw=sw,
                         gain=float(r['gain']) if sw else 0.0, gname=cands[0], bname=best if sw else cands[0]))
print(f'{len(rows)} decisions with >= 2 distinct candidates, {sum(r["sw"] for r in rows)} switched '
      f'({100 * sum(r["sw"] for r in rows) / max(1, len(rows)):.1f}%), total gain {sum(r["gain"] for r in rows):.0f}')


def table(name, key):
    d = collections.defaultdict(list)
    for r in rows: d[key(r)].append(r)
    print(f'\n-- {name}: bin  n  switch%  gain/decision  share of total gain')
    tot = sum(r['gain'] for r in rows) or 1
    for k in sorted(d, key=lambda k: str(k)):
        v = d[k]
        if len(v) < MIN: continue
        g = sum(r['gain'] for r in v)
        print(f'   {str(k):28s} {len(v):6d} {100 * sum(r["sw"] for r in v) / len(v):6.1f} {g / len(v):8.2f} {100 * g / tot:6.1f}%')


def threat(r):
    left = r['hp'] + r['blk'] - r['inc']
    return 'lethal' if left <= 0 else 'below25%' if left < 0.25 * r['mx'] else 'hit' if r['inc'] > r['blk'] else 'safe'


table('incoming threat after current block', threat)
table('HP fraction', lambda r: f'{min(4, int(5 * r["hp"] / r["mx"])) * 20}%+')
table('turn', lambda r: min(r['t'], 8))
table('energy left', lambda r: min(r['e'], 4))
table('foe HP left', lambda r: '<=20' if r['foehp'] <= 20 else '<=60' if r['foehp'] <= 60 else '<=150' if r['foehp'] <= 150 else '>150')
table('foes alive', lambda r: min(r['foes'], 4))
table('greedy card type:cost', lambda r: r['g'])
table('character', lambda r: r['ch'])
table('encounter', lambda r: r['enc'])
tr = collections.Counter((r['g'].split(':')[0], r['b'].split(':')[0]) for r in rows if r['sw'])
print('\n-- switched: greedy type -> search type')
for (a, b), n in tr.most_common(12): print(f'   {a:8s} -> {b:8s} {n}')
cn = collections.Counter((r['ch'], r['gname'], r['bname']) for r in rows if r['sw'])
print('\n-- most common switches (character, greedy -> search)')
for k, n in cn.most_common(25): print(f'   {k[0]:16s} {k[1]:26s} -> {k[2]:26s} {n}')
