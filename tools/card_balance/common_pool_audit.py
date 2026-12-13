"""共用卡排除前的檢查：python tools/card_balance/common_pool_audit.py <角色> [runs.json ...] [--exclude A,B,...]
- 每張共用卡：bot 出現／被選次數、是否處刑卡、與哪些角色卡池有連動（程式碼互相引用）。
- 排除後卡池的「稀有度×類型」張數（不含唯一、僅多人），檢查：
  藥水的未來事件每個 普通/罕見/稀有 × 攻擊/技能（能力只有罕見/稀有）至少 3 張；
  吃不完的糖至少 4 張能力卡。"""
import collections, csv, glob, json, os, re, sys

root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
char = sys.argv[1]
args = sys.argv[2:]
exclude = set()
if '--exclude' in args:
    i = args.index('--exclude'); exclude = set(filter(None, args[i + 1].split(','))); args = args[:i] + args[i + 2:]
run_files = args

def read(p):
    return open(p, encoding='utf-8-sig', errors='replace').read() if os.path.exists(p) else ''

cards = {}
for row in csv.DictReader(open(os.path.join(root, 'tools/card_score/output/cards.csv'), encoding='utf-8-sig')):
    if row['source'] != 'mod':
        continue
    src = read(os.path.join(root, row['file']))
    m = re.search(r'class\s+' + row['name'] + r'\b[\s\S]*?(?=\n(?:public |internal )?(?:sealed )?class\s|\Z)', src)
    body = m.group(0) if m else src
    row['mp_only'] = 'MultiplayerOnly' in body and 'CardMultiplayerConstraint.MultiplayerOnly' in body
    row['unique'] = 'Unique' in row['keywords'] or 'ManosabaKeywords.Unique' in body
    row['execution'] = 'Execution' in row['keywords'] or 'ExecutionCardHelper' in body or 'ManosabaKeywords.Execution' in body
    cards[row['name']] = row

common = {n: r for n, r in cards.items() if r['pool'] == 'Common'}
own = {n: r for n, r in cards.items() if r['pool'] == char}

# 連動：角色資料夾內提到共用卡類別名；共用卡程式碼提到該角色的卡名或角色名
char_dir = os.path.join(root, 'Manosaba/Characters', char)
char_src = ''.join(read(f) for f in glob.glob(char_dir + '/**/*.cs', recursive=True))
links = {}
for n, r in common.items():
    why = []
    if re.search(r'\b' + n + r'\b', char_src):
        why.append('角色程式碼引用')
    src = read(os.path.join(root, r['file']))
    hit = [o for o in own if len(o) > 4 and re.search(r'\b' + o + r'\b', src)]
    if hit or re.search(char, src):
        why.append('引用角色卡/角色:' + ','.join(hit[:3] or [char]))
    links[n] = why

offer = collections.Counter(); pick = collections.Counter()
for f in run_files:
    for run in json.load(open(f, encoding='utf-8')):
        for o in run['Offers']:
            parts = o.split('|')
            for c in parts[1].split('/'):
                offer[c] += 1; pick[c] += c == parts[2]

print(f'== {char} 共用卡（依被選率）')
for n in sorted(common, key=lambda n: (pick[n] / offer[n]) if offer[n] else 9):
    r = common[n]
    if r['rarity'] not in ('Common', 'Uncommon', 'Rare'):
        continue
    rate = f'{pick[n] / offer[n]:.0%}' if offer[n] else '-'
    flags = ''.join([' 處刑' if r['execution'] else '', ' 唯一' if r['unique'] else '', ' 僅多人' if r['mp_only'] else '', ' 已排除' if n in exclude else ''])
    print(f'{n:22s} {r["title"]:12s} {r["rarity"]:8s} {r["type"]:6s} {pick[n]:4d}/{offer[n]:<4d} {rate:>4s}{flags} {";".join(links[n])}')

print(f'\n== 排除後卡池張數（不含唯一／僅多人），排除 {len(exclude)} 張')
grid = collections.Counter()
for n, r in list(own.items()) + list(common.items()):
    if n in exclude or r['unique'] or r['mp_only'] or r['rarity'] not in ('Common', 'Uncommon', 'Rare'):
        continue
    grid[(r['rarity'], r['type'])] += 1
problems = []
for rar in ('Common', 'Uncommon', 'Rare'):
    line = []
    for t in ('Attack', 'Skill', 'Power'):
        k = grid[(rar, t)]; line.append(f'{t}={k}')
        need = 0 if (t == 'Power' and rar == 'Common') else 3
        if k < need:
            problems.append(f'藥水的未來 {rar}×{t} 只有 {k} 張（需 ≥3）')
    print(f'{rar:8s} ' + ' '.join(line))
powers = sum(v for (rar, t), v in grid.items() if t == 'Power')
if powers < 4:
    problems.append(f'吃不完的糖：能力卡只有 {powers} 張（需 ≥4）')
print('檢查：' + ('OK' if not problems else '；'.join(problems)))
