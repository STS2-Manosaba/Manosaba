"""Cut an AI hand image (white background) to a transparent PNG with the sleeve cuff removed.

usage: python prep_hand.py <in> <out.png> <cut_y> <target_height>
Rows from cut_y down (the cuff, which belongs to the outfit) are dropped; the last 30 rows fade out
so the wrist blends under whatever top is worn. The result is trimmed and scaled to target_height.
"""
import sys
import numpy as np
from PIL import Image
from scipy import ndimage

src, dst, cut, th = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4])
a = np.asarray(Image.open(src).convert('RGB')).astype(int)[:cut]
light, sat = a.min(-1), a.max(-1) - a.min(-1)
lab, _ = ndimage.label((light > 200) & (sat < 25))
border = np.unique(np.concatenate([lab[0], lab[:, 0], lab[:, -1]]))
fg = ~np.isin(lab, border[border > 0])
lab, n = ndimage.label(fg)
sizes = ndimage.sum(np.ones_like(lab), lab, range(1, n + 1))
fg = lab == (int(np.argmax(sizes)) + 1)
alpha = np.clip((ndimage.gaussian_filter(fg.astype(float), 1.0) - 0.15) / 0.7, 0, 1)
alpha[-30:] *= np.linspace(1, 0, 30)[:, None]
im = Image.fromarray(np.dstack([a, alpha * 255]).astype('uint8'))
im = im.crop(im.getbbox())
im = im.resize((round(im.width * th / im.height), th), Image.LANCZOS)
im.save(dst)
print(im.size)
