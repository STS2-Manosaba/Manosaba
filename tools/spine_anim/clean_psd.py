"""Strip See-through background noise from a PSD and drop empty layers.

usage: python clean_psd.py <in.psd> <out.psd> [min_pixels]

The See-through output sometimes keeps faint background speckles (a pale frame, low-alpha
noise) in many layers, so every layer's bbox becomes the whole canvas. This keeps only pixels
inside the character silhouette (largest connected blob of solid pixels across all layers,
slightly dilated), zeroes near-transparent pixels, and removes layers with fewer than
min_pixels solid pixels (default 30).
"""
import sys
import numpy as np
from PIL import Image
from scipy import ndimage
from psd_tools import PSDImage
from psd_tools.api.layers import PixelLayer

src, dst = sys.argv[1], sys.argv[2]
min_px = int(sys.argv[3]) if len(sys.argv) > 3 else 30
psd = PSDImage.open(src)
W, H = psd.size

layers = []
for l in psd.descendants():
    if l.is_group():
        continue
    im = l.composite()
    if im is None:
        continue
    full = Image.new('RGBA', (W, H))
    full.paste(im.convert('RGBA'), l.bbox[:2])
    layers.append((l.name, np.array(full)))

solid = np.zeros((H, W), bool)
for _, a in layers:
    solid |= a[..., 3] > 128
lab, n = ndimage.label(ndimage.binary_dilation(solid, iterations=2))
sizes = ndimage.sum(np.ones_like(lab), lab, range(1, n + 1))
keep = np.isin(lab, [i + 1 for i, s in enumerate(sizes) if s >= 0.02 * sizes.max()])
keep = ndimage.binary_fill_holes(ndimage.binary_dilation(keep, iterations=3))

out = PSDImage.new('RGBA', (W, H))
for name, a in layers:
    a = a.copy()
    a[..., 3][(~keep) | (a[..., 3] < 24)] = 0
    cnt = int((a[..., 3] > 128).sum())
    if cnt < min_px:
        print('drop', name, cnt)
        continue
    ys, xs = np.nonzero(a[..., 3])
    x0, y0, x1, y1 = xs.min(), ys.min(), xs.max() + 1, ys.max() + 1
    out.append(PixelLayer.frompil(Image.fromarray(a[y0:y1, x0:x1]), out, name, int(y0), int(x0)))
    print('keep', name, (int(x0), int(y0), int(x1), int(y1)), cnt)
out.save(dst)
