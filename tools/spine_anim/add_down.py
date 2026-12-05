# Swap the whole body to a single flattened "downed" image partway through "die" and keep it to the end.
# usage: python add_down.py <in.json> <out.json> <down.png> <psd_x0> <psd_y0> <t_in> [ground_y=13] [shift_x=-30]
import sys, json
from PIL import Image
src, dst, png = sys.argv[1:4]
x0, y0, t_in = float(sys.argv[4]), float(sys.argv[5]), float(sys.argv[6])
ground = float(sys.argv[7]) if len(sys.argv) > 7 else 13
shift = float(sys.argv[8]) if len(sys.argv) > 8 else -30
im = Image.open(png)
cx = x0 + im.width / 2 - 384 + shift
cy = ground + im.height / 2                     # image bottom sits on the ground line
j = json.load(open(src, encoding='utf-8'))
j['bones'].append({'name': 'down', 'parent': 'root'})
names = [s['name'] for s in j['slots']]
j['slots'].append({'name': 'down', 'bone': 'down'})
j['skins'][0]['attachments']['down'] = {'down': {'x': round(cx, 2), 'y': round(cy, 2), 'width': im.width, 'height': im.height}}
die = j['animations']['die']
tl = die.setdefault('slots', {})
for n in names:                                  # hide every other part from t_in on
    tl.setdefault(n, {})['attachment'] = [{'time': t_in, 'name': None}]
tl['down'] = {'attachment': [{'time': t_in, 'name': 'down'}]}
die.setdefault('bones', {})['down'] = {'translate': [
    {'time': t_in, 'y': 34}, {'time': t_in + 0.1, 'y': 0}, {'time': t_in + 0.16, 'y': 7}, {'time': t_in + 0.24, 'y': 0}]}
json.dump(j, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
print('down at', round(cx, 1), round(cy, 1), 'from', t_in)
