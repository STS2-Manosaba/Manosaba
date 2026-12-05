# Add the hat (lost by See-through, cut from the original sprite) to the base rig.
# usage: python add_hat.py <in.json> <out.json> <hat.png> <psd_x0> <psd_y0> <head_wx> <head_wy> <head_wrot>
import sys, json, math, shutil, os
from PIL import Image
src, dst, png, x0, y0, hx, hy, hr = sys.argv[1:9]
x0, y0, hx, hy, hr = map(float, (x0, y0, hx, hy, hr))
im = Image.open(png); W = H = 768
cx, cy = x0 + im.width / 2 - W / 2, H - (y0 + im.height / 2)   # world centre (y up)
dx, dy = cx - hx, cy - hy; r = math.radians(-hr)
lx, ly = dx * math.cos(r) - dy * math.sin(r), dx * math.sin(r) + dy * math.cos(r)
j = json.load(open(src, encoding='utf-8'))
j['slots'].append({'name': 'hat', 'bone': 'head', 'attachment': 'hat'})
j['skins'][0]['attachments']['hat'] = {'hat': {'x': round(lx, 2), 'y': round(ly, 2), 'rotation': -hr, 'width': im.width, 'height': im.height}}
json.dump(j, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
print('hat local', round(lx, 1), round(ly, 1))
