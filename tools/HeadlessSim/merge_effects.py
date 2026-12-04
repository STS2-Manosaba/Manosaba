# 合併 output/effects/*.json → output/card_effects.json（遊戲內自動戰鬥內嵌，與模擬器同一份出牌實測效果）
import glob, json, os
here = os.path.dirname(os.path.abspath(__file__))
known = {}
for f in glob.glob(os.path.join(here, 'output', 'effects', '*.json')):
    try:
        d = json.load(open(f, encoding='utf-8'))
    except Exception:
        continue
    for k, v in d.items():
        s = known.setdefault(k, {'N': 0, 'Dmg': 0, 'Hit': 0, 'Block': 0, 'Draw': 0, 'Energy': 0, 'HpLoss': 0})
        for key in s:
            s[key] += v.get(key, 0)
json.dump(known, open(os.path.join(here, 'output', 'card_effects.json'), 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
print(len(known), 'cards', sum(s['N'] for s in known.values()), 'plays')
