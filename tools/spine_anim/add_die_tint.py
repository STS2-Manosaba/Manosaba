# Darken every slot during "die" and reset colours at the start of "idle" (so a revive is not left dark).
# usage: python add_die_tint.py <in.json> <out.json>
import sys, json
src, dst = sys.argv[1:3]
j = json.load(open(src, encoding='utf-8'))
anims = j['animations']
for s in j['slots']:
    name = s['name']
    die = anims['die'].setdefault('slots', {}).setdefault(name, {})
    die['rgba'] = [{'time': 0.3, 'color': 'ffffffff'}, {'time': 0.9, 'color': '84849aff'}]
    anims['idle'].setdefault('slots', {}).setdefault(name, {})['rgba'] = [{'time': 0, 'color': 'ffffffff'}]
json.dump(j, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
print('tinted slots', len(j['slots']))
