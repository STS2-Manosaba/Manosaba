"""彙整 hanna_variants.ps1：每個方案的跑局勝率、第一幕通關率、起始牌組對第一幕遭遇的勝率，以及懷疑／勤儉的邊際價值。"""
import csv, glob, json, os, sys, math
sys.stdout.reconfigure(encoding='utf-8')
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'output')
D = os.path.join(OUT, 'hanna_var')


def util(w, hp):
    return 1 - hp if w else -0.5


print(f'{"方案":22} {"勝率":>6} {"一幕通關":>8} {"平均分":>7} {"起手勝率":>8} {"懷疑":>7} {"勤儉":>7} {"羞怯":>7}')
for f in sorted(glob.glob(os.path.join(D, '*.json'))):
    tag = os.path.basename(f)[:-5]
    runs = json.load(open(f, encoding='utf-8'))
    n = len(runs)
    w = sum(1 for r in runs if r['Won'])
    a1 = sum(1 for r in runs if r['Won'] or r['Act'] >= 2)
    sc = sum(r['Score'] for r in runs) / n
    g = os.path.join(OUT, f'vgauntlet_{tag}_TonoHanna_0of1.csv')
    base_w, vals = float('nan'), {}
    if os.path.exists(g):
        rows = list(csv.DictReader(open(g, encoding='utf-8')))
        base_w = sum(int(r['base_win']) for r in rows) / len(rows)
        acc = {}
        for r in rows:
            d = util(r['win'] == '1', float(r['hp_loss'])) - util(r['base_win'] == '1', float(r['base_hp_loss']))
            acc.setdefault(r['card'], []).append(d)
        for card in ('Suspicion', 'Thrifty', 'ShyGlance'):
            p, m = acc.get(card + '+1'), acc.get(card + '-1')
            vals[card] = (sum(p) / len(p) - sum(m) / len(m)) / 2 if p and m else float('nan')
    print(f'{tag:22} {w / n:6.1%} {a1 / n:8.1%} {sc:7.2f} {base_w:8.1%} {vals.get("Suspicion", float("nan")):+7.3f} {vals.get("Thrifty", float("nan")):+7.3f} {vals.get("ShyGlance", float("nan")):+7.3f}')
