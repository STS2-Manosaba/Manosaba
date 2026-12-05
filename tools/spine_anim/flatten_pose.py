# Flatten a See-through PSD whose background leaked into the layers into one clean cut-out.
# usage: python flatten_pose.py <in.psd> <out.png> <preview.png>
# Prints the crop's top-left in PSD coords.
import sys
from PIL import Image, ImageFilter
import numpy as np
from scipy import ndimage
from psd_tools import PSDImage
psd_path, out, preview = sys.argv[1:4]
psd = PSDImage.open(psd_path); W, H = psd.size
comp = Image.new('RGBA', (W, H), (0, 0, 0, 0))
for l in psd.descendants():
    if not l.is_group() and l.bbox[2] > l.bbox[0]:
        comp.alpha_composite(l.composite().convert('RGBA'), (l.bbox[0], l.bbox[1]))
A = np.asarray(comp).astype(int)
# background colour = median of an inner ring away from the dark frame border
ring = np.concatenate([A[30:60, 30:-30].reshape(-1, 4), A[-60:-30, 30:-30].reshape(-1, 4)])
bg = np.median(ring[:, :3], axis=0)
dist = np.abs(A[:, :, :3] - bg).sum(2)
fg = (A[:, :, 3] > 100) & (dist > 60)
fg[:25, :] = fg[-25:, :] = False; fg[:, :25] = fg[:, -25:] = False      # drop the dark frame
fg = ndimage.binary_opening(fg, iterations=1)
lab, n = ndimage.label(fg)
keep = lab == (1 + int(np.argmax(ndimage.sum(fg, lab, range(1, n + 1)))))
keep = ndimage.binary_fill_holes(ndimage.binary_closing(keep, iterations=3))
alpha = Image.fromarray((keep * 255).astype('uint8')).filter(ImageFilter.GaussianBlur(0.8))
cut = comp.copy(); cut.putalpha(alpha)
bb = cut.getbbox(); cut.crop(bb).save(out)
pv = Image.new('RGBA', (W, H), (70, 70, 80, 255)); pv.alpha_composite(cut); pv.save(preview)
print('bg', bg.round(), 'bbox', bb)
