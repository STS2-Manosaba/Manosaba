"""Cut a single AI pose image (plain white background) out to a trimmed transparent PNG.

usage: python cutout_white.py <in image> <out.png> <target_width> [preview.png]

Background = near-white, low-saturation pixels connected to the image border (so white
clothing inside the silhouette is kept); the soft floor shadow goes with it. The result is
cropped to the character and scaled to target_width (the 768-canvas size, e.g. ~720 for a
lying full-body pose). Prints the output size.
"""
import sys
import numpy as np
from PIL import Image
from scipy import ndimage

src, dst, tw = sys.argv[1], sys.argv[2], int(sys.argv[3])
im = Image.open(src).convert('RGBA')
a = np.asarray(im).astype(int)
rgb = a[..., :3]
light = rgb.min(-1)
sat = rgb.max(-1) - rgb.min(-1)
bg_like = (light > 175) & (sat < 22)
lab, _ = ndimage.label(bg_like)
border = np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))
bg = np.isin(lab, border[border > 0])
fg = ndimage.binary_opening(~bg, iterations=1)
lab, n = ndimage.label(fg)
sizes = ndimage.sum(np.ones_like(lab), lab, range(1, n + 1))
fg = np.isin(lab, [i + 1 for i, s in enumerate(sizes) if s >= 0.002 * fg.size])
alpha = ndimage.gaussian_filter(fg.astype(float), 0.8)
alpha = np.clip((alpha - 0.15) / 0.7, 0, 1)
out = a.copy()
out[..., 3] = (alpha * 255).astype(int)
res = Image.fromarray(out.astype(np.uint8))
res = res.crop(res.getbbox())
res = res.resize((tw, round(res.height * tw / res.width)), Image.LANCZOS)
res.save(dst)
if len(sys.argv) > 4:
    bgc = Image.new('RGBA', res.size, (40, 40, 50, 255))
    bgc.alpha_composite(res)
    bgc.save(sys.argv[4])
print(res.size)
