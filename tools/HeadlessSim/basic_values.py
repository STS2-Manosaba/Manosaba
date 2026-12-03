"""基礎卡試煉分析：讀 output/bgauntlet_*.csv，列出每個角色每種起始卡「多一張」「少一張」的效用差。

效用 = 勝利 1 − 損血比例，戰敗 −0.5（與 Program.Utility 相同）。
邊際價值 = (Δ(+1) − Δ(−1)) / 2：正值表示這張卡在起始牌組中是加分的，越大越重要；
負值表示多一張反而變差、少一張反而變好（拖累牌組）。
"""
import csv, glob, os, sys, json, collections, math
sys.stdout.reconfigure(encoding='utf-8')
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'output')


def util(win, hp):
    return 1 - hp if win else -0.5


rows = collections.defaultdict(list)   # (char, card, tag) -> [Δ per seed-encounter]
wins = collections.defaultdict(list)
PAT = sys.argv[1] if len(sys.argv) > 1 else 'bgauntlet_*.csv'   # 例如 vgauntlet_susp_hand_*.csv
for f in glob.glob(os.path.join(OUT, PAT)):
    for r in csv.DictReader(open(f, encoding='utf-8')):
        name = r['card']
        card, tag = name[:-2], name[-2:]
        d = util(r['win'] == '1', float(r['hp_loss'])) - util(r['base_win'] == '1', float(r['base_hp_loss']))
        rows[(r['character'], card, tag)].append(d)
        wins[(r['character'], card, tag)].append(int(r['win']) - int(r['base_win']))


def ms(x):
    m = sum(x) / len(x)
    se = math.sqrt(sum((v - m) ** 2 for v in x) / (len(x) - 1) / len(x)) if len(x) > 1 else float('nan')
    return m, se


result = {}
for ch in sorted({k[0] for k in rows}):
    print(f'\n== {ch}')
    print(f'  {"card":26} {"+1 Δ":>14} {"-1 Δ":>14} {"邊際價值":>8} {"+1 勝率":>7} {"-1 勝率":>7}')
    for card in sorted({k[1] for k in rows if k[0] == ch}):
        p, ps = ms(rows[(ch, card, '+1')])
        m, mse = ms(rows[(ch, card, '-1')])
        v = (p - m) / 2
        wp = sum(wins[(ch, card, '+1')]) / len(wins[(ch, card, '+1')])
        wm = sum(wins[(ch, card, '-1')]) / len(wins[(ch, card, '-1')])
        result.setdefault(ch, {})[card] = {'plus': round(p, 4), 'plus_se': round(ps, 4), 'minus': round(m, 4),
                                           'minus_se': round(mse, 4), 'value': round(v, 4), 'win_plus': round(wp, 4), 'win_minus': round(wm, 4)}
        print(f'  {card:26} {p:+.3f}±{ps:.3f} {m:+.3f}±{mse:.3f} {v:+8.3f} {wp:+7.1%} {wm:+7.1%}')
if len(sys.argv) == 1:
    json.dump(result, open(os.path.join(OUT, 'basic_values.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print('\n→ output/basic_values.json')
