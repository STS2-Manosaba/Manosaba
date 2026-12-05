# Attach a recovered part (cut from the original sprite, PSD pixel coords) to a bone of a Spine JSON.
# usage: python add_part.py <in.json> <out.json> <slot> <part.png> <psd_x0> <psd_y0> <bone> <bone_wx> <bone_wy> <bone_wrot> [psd_size]
import sys, json, math
from PIL import Image
src, dst, slot, png = sys.argv[1:5]
x0, y0 = float(sys.argv[5]), float(sys.argv[6]); bone = sys.argv[7]
bx, by, br = map(float, sys.argv[8:11]); N = float(sys.argv[11]) if len(sys.argv) > 11 else 768
im = Image.open(png)
cx, cy = x0 + im.width / 2 - N / 2, N - (y0 + im.height / 2)
dx, dy = cx - bx, cy - by; r = math.radians(-br)
lx, ly = dx * math.cos(r) - dy * math.sin(r), dx * math.sin(r) + dy * math.cos(r)
j = json.load(open(src, encoding='utf-8'))
j['slots'].append({'name': slot, 'bone': bone, 'attachment': slot})
att = {'x': round(lx, 2), 'y': round(ly, 2), 'width': im.width, 'height': im.height}
if br: att['rotation'] = -br
j['skins'][0]['attachments'][slot] = {slot: att}
json.dump(j, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
print(slot, 'on', bone, round(lx, 1), round(ly, 1))
