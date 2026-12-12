# usage: python pack_atlas.py <in.rigby> <skeleton.json> <out_dir> <base_name> [extra_png_dir]
import sys, io, json, zipfile, shutil, os
from PIL import Image
rig, skel, out, base = sys.argv[1:5]
z = zipfile.ZipFile(rig)
imgs = {n[len('images/'):-4]: Image.open(io.BytesIO(z.read(n))).convert('RGBA')
        for n in z.namelist() if n.startswith('images/') and n.endswith('.png')}
import glob
if len(sys.argv) > 5:
    for f in glob.glob(sys.argv[5] + '/*.png'): imgs[os.path.basename(f)[:-4]] = Image.open(f).convert('RGBA')
if os.environ.get('PACK_USED_ONLY'):   # drop rig images no attachment refers to (e.g. replaced by skins)
    sk = json.load(open(skel, encoding='utf-8'))
    used = {a.get('path', n) for s in sk['skins'] for v in s['attachments'].values() for n, a in v.items()}
    imgs = {k: v for k, v in imgs.items() if k in used}
pad, W = 2, 2048
items = sorted(imgs.items(), key=lambda kv: -kv[1].height)
x = y = rowh = 0; pos = {}
for name, im in items:
    if x + im.width + pad > W: x, y, rowh = 0, y + rowh + pad, 0
    pos[name] = (x, y); x += im.width + pad; rowh = max(rowh, im.height)
H = 1 << (y + rowh).bit_length()
page = Image.new('RGBA', (W, H), (0, 0, 0, 0))
for name, im in imgs.items(): page.paste(im, pos[name])
os.makedirs(out, exist_ok=True)
page.save(f'{out}/{base}.png')
lines = [f'{base}.png', f'size:{W},{H}', 'filter:Linear,Linear', 'pma:false']
for name, im in imgs.items():
    lines += [name, f'bounds:{pos[name][0]},{pos[name][1]},{im.width},{im.height}']
open(f'{out}/{base}.atlas', 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
shutil.copy(skel, f'{out}/{base}.json')
print(len(imgs), 'regions', (W, H))
