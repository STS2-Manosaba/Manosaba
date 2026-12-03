"""彙整 hanna_variants.ps1：每個方案的跑局勝率、第一幕通關率、平均分（對 base 配對差與標準誤）、
起始牌組對第一幕遭遇的勝率，以及懷疑／勤儉／羞怯目光的邊際價值。用法：python hanna_variants.py [目錄名，預設 hanna_var]"""
import csv, glob, json, os, sys, math
sys.stdout.reconfigure(encoding='utf-8')
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'output')
DIR = sys.argv[1] if len(sys.argv) > 1 else 'hanna_var'
D = os.path.join(OUT, DIR)


def util(w, hp):
    return 1 - hp if w else -0.5


def load(tag):
    return json.load(open(os.path.join(D, tag + '.json'), encoding='utf-8'))


base = {r['Seed']: r['Score'] for r in load('base')} if os.path.exists(os.path.join(D, 'base.json')) else {}
print(f'{"方案":26} {"勝率":>6} {"一幕通關":>8} {"平均分":>7} {"對 base":>12} {"起手勝率":>8} {"懷疑":>7} {"勤儉":>7} {"羞怯":>7}')
for f in sorted(glob.glob(os.path.join(D, '*.json'))):
    tag = os.path.basename(f)[:-5]
    runs = load(tag)
    n = len(runs)
    w = sum(1 for r in runs if r['Won'])
    a1 = sum(1 for r in runs if r['Won'] or r['Act'] >= 1)   # Act 從 0 起算：≥1 表示已通過第一幕
    sc = sum(r['Score'] for r in runs) / n
    d = [r['Score'] - base[r['Seed']] for r in runs if r['Seed'] in base]
    dm = sum(d) / len(d) if d else float('nan')
    dse = math.sqrt(sum((x - dm) ** 2 for x in d) / (len(d) - 1) / len(d)) if len(d) > 1 else float('nan')
    g = next(iter(glob.glob(os.path.join(OUT, f'vgauntlet_{DIR}-{tag}_TonoHanna_0of1.csv')) +
                  glob.glob(os.path.join(OUT, f'vgauntlet_{tag}_TonoHanna_0of1.csv'))), None)
    base_w, vals = float('nan'), {}
    if g:
        rows = list(csv.DictReader(open(g, encoding='utf-8')))
        base_w = sum(int(r['base_win']) for r in rows) / len(rows)
        acc = {}
        for r in rows:
            acc.setdefault(r['card'], []).append(util(r['win'] == '1', float(r['hp_loss'])) - util(r['base_win'] == '1', float(r['base_hp_loss'])))
        for card in ('Suspicion', 'Thrifty', 'ShyGlance'):
            p, m = acc.get(card + '+1'), acc.get(card + '-1')
            vals[card] = (sum(p) / len(p) - sum(m) / len(m)) / 2 if p and m else float('nan')
    nan = float('nan')
    print(f'{tag:26} {w / n:6.1%} {a1 / n:8.1%} {sc:7.2f} {dm:+6.2f}±{dse:4.2f} {base_w:8.1%} '
          f'{vals.get("Suspicion", nan):+7.3f} {vals.get("Thrifty", nan):+7.3f} {vals.get("ShyGlance", nan):+7.3f}')
