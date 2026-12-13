"""共用卡權重掃描報告：python tools/card_balance/common_weight_report.py <runs 資料夾>
讀 <角色>_w<權重>.json，對每個角色以權重 1.0 為基準做同種子配對比較，輸出 report.md。"""
import collections, glob, json, math, os, re, sys

run_dir = sys.argv[1]
root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
common = set()
for f in glob.glob(os.path.join(root, 'Manosaba/Characters/Common/Cards/*.cs')):
    t = open(f, encoding='utf-8-sig').read()
    if 'CommonCardPool' in t:
        common.update(re.findall(r'class\s+(\w+)', t))

data = collections.defaultdict(dict)
for p in glob.glob(os.path.join(run_dir, '*_w*.json')):
    m = re.match(r'(\w+)_w([\d.]+)\.json$', os.path.basename(p))
    data[m.group(1)][m.group(2)] = {r['Seed']: r for r in json.load(open(p, encoding='utf-8'))}

lines = ['# 共用卡權重掃描', '',
         '每格：平均分差（對權重 1.0，同種子配對 ± 標準誤）／勝率／第一幕通關。粗體 = 差距超過 2 倍標準誤。', '']
weights = sorted({w for d in data.values() for w in d}, key=float, reverse=True)
lines.append('| 角色 | ' + ' | '.join(f'w={w}' for w in weights) + ' | 共用卡占出現（1.0） |')
lines.append('|---|' + '---|' * (len(weights) + 1))
for ch in sorted(data):
    base = data[ch].get('1.0')
    if not base:
        continue
    cells = []
    for w in weights:
        runs = data[ch].get(w)
        if not runs:
            cells.append('–'); continue
        rs = list(runs.values()); n = len(rs)
        win = sum(r['Won'] for r in rs) / n
        a1 = sum(r['Won'] or r['Act'] >= 1 for r in rs) / n
        d = [runs[s]['Score'] - base[s]['Score'] for s in runs if s in base]
        mean = sum(d) / len(d)
        se = math.sqrt(sum((x - mean) ** 2 for x in d) / (len(d) - 1) / len(d)) if len(d) > 1 else 0
        diff = f'{mean:+.1f}±{se:.1f}'
        if w != '1.0' and se > 0 and abs(mean) > 2 * se:
            diff = f'**{diff}**'
        cells.append(f'{diff}／{win:.0%}／{a1:.0%}' if w != '1.0' else f'{sum(r["Score"] for r in rs)/n:.1f} 分／{win:.0%}／{a1:.0%}')
    off = tot = 0
    for r in base.values():
        for o in r['Offers']:
            opts = o.split('|')[1].split('/')
            tot += len(opts); off += sum(c in common for c in opts)
    lines.append(f'| {ch} | ' + ' | '.join(cells) + f' | {off / max(tot, 1):.0%} |')
text = '\n'.join(lines) + '\n'
open(os.path.join(run_dir, 'report.md'), 'w', encoding='utf-8').write(text)
print(text)
