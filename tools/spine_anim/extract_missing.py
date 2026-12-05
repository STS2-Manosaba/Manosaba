# Recover parts See-through dropped by diffing the original sprite against the PSD layers.
# usage: python extract_missing.py <orig.png> <layers.psd> <out_dir> <preview.png> name:x0,y0,x1,y1 [...]
# Each named box (PSD pixel coords) yields <out_dir>/<name>.png holding its largest connected diff blob,
# and prints "name x y" = the crop's top-left in PSD coords.
import sys
from PIL import Image, ImageFilter
import numpy as np
from scipy import ndimage
from psd_tools import PSDImage
orig, psd_path, out_dir, preview = sys.argv[1:5]
psd = PSDImage.open(psd_path); W, H = psd.size
o = Image.open(orig).convert('RGBA'); k = H / o.height
o = o.resize((round(o.width * k), H), Image.LANCZOS)
ref = Image.new('RGBA', (W, H), (0, 0, 0, 0)); ref.alpha_composite(o, (round((W - o.width) / 2), 0))
comp = Image.new('RGBA', (W, H), (0, 0, 0, 0))
for l in psd.descendants():
    if not l.is_group() and l.bbox[2] > l.bbox[0]:
        comp.alpha_composite(l.composite().convert('RGBA'), (l.bbox[0], l.bbox[1]))
R, C = np.asarray(ref).astype(int), np.asarray(comp).astype(int)
diff = np.abs(R[:, :, :3] - C[:, :, :3]).sum(2)
base = (R[:, :, 3] > 40) & ((C[:, :, 3] < 40) | (diff > 110))
prev = comp.copy()
for spec in sys.argv[5:]:
    name, box = spec.split(':'); x0, y0, x1, y1 = map(int, box.split(','))
    m = np.zeros_like(base); m[y0:y1, x0:x1] = base[y0:y1, x0:x1]
    m = ndimage.median_filter(m.astype(np.uint8), 5).astype(bool)
    op = ndimage.binary_opening(m, iterations=2)
    lab, n = ndimage.label(op)
    keep = lab == (1 + int(np.argmax(ndimage.sum(op, lab, range(1, n + 1)))))
    keep = ndimage.binary_fill_holes(ndimage.binary_dilation(keep, iterations=2) & m)
    part = ref.copy()
    part.putalpha(Image.fromarray((R[:, :, 3] * keep).astype('uint8')).filter(ImageFilter.GaussianBlur(0.6)))
    bb = part.getbbox(); part.crop(bb).save(f'{out_dir}/{name}.png'); prev.alpha_composite(part)
    print(name, bb[0], bb[1])
bg = Image.new('RGBA', (W * 2, H), (70, 70, 80, 255)); bg.alpha_composite(ref, (0, 0)); bg.alpha_composite(prev, (W, 0))
bg.save(preview)
