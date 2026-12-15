"""用一組 ctxgauntlet csv（起始牌組單卡試煉）重算單一角色的選牌價值，寫成新的 card_sim_values 檔（不覆蓋正式檔）。

公式與 gauntlet_report.py 相同：角色內 Δ效用的 z 分數 → 1 + 0.25z，限制在 0.3～2.0。
用法：python revalue_char.py <角色> <csv glob> <輸出檔> [基礎檔，預設 output/card_sim_values.json]
"""
import csv, glob, json, os, statistics, sys
from collections import defaultdict
sys.stdout.reconfigure(encoding='utf-8')
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'output')
char, pat, dst = sys.argv[1], sys.argv[2], sys.argv[3]
src = sys.argv[4] if len(sys.argv) > 4 else os.path.join(OUT, 'card_sim_values.json')


def util(w, hp):
    # loss: hp_loss is 1.0, or 1 + enemy HP left (0..1) with --loss-depth -> deeper losses score lower
    return 1 - hp if w else -0.5 - 0.5 * max(0.0, hp - 1.0)


d = defaultdict(list)
files = glob.glob(os.path.join(OUT, pat))
for f in files:
    for r in csv.DictReader(open(f, encoding='utf-8')):
        if r['character'] == char:
            d[r['card']].append(util(r['win'] == '1', float(r['hp_loss'])) - util(r['base_win'] == '1', float(r['base_hp_loss'])))
if not d:
    sys.exit(f'沒有資料：{pat}')
du = {k: statistics.fmean(v) for k, v in d.items()}
mu, sd = statistics.fmean(du.values()), statistics.pstdev(du.values()) or 1e-9
vals = {k: round(min(2.0, max(0.3, 1 + 0.25 * (v - mu) / sd)), 3) for k, v in du.items()}
base = json.load(open(src, encoding='utf-8'))
base[char] = vals
json.dump(base, open(dst, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
print(f'{char}: {len(vals)} 張（{len(files)} 個檔）→ {dst}')
for k in sorted(vals, key=lambda k: -vals[k])[:8]:
    print(f'  {k:22} {vals[k]}  Δ={du[k]:+.3f}')
