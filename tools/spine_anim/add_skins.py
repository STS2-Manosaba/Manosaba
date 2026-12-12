"""Turn a rigged base body into a mix-and-match outfit skeleton with Spine skins.

usage: python add_skins.py <config.json> <in.json> <out.json> <img_dir> [preview_dir]

Every outfit piece (headwear / top / skirt / shoes) of every series becomes a skin named
"<series>/<piece>"; the body (hair, face, wings, phone ...) stays in the "default" skin. The game
combines one skin per piece at runtime, so any mix of series renders on the same skeleton.

Pieces are cut from each outfit's See-through PSD (or recovered PNGs), mapped onto the base canvas
with a per-outfit similarity transform (two anchors: face centre and feet bottom) plus optional
per-piece nudges, then attached to the base rig:
  - region slots: placed on the slot's bone;
  - mesh slots (template = the base weighted mesh): a grid mesh whose vertex weights are
    interpolated from the template, so the new piece bends with the same bones.

Config (JSON):
{
  "canvas": 768,
  "base": {"psd": "...", "parts": {"catear_l": ["png", "parts/catear_l.png", 387, 19]}},
  "slots": [ {"name": "topwear", "piece": "top", "bone": "hip", "template": "topwear", "after": "..."} ],
  "body_slots": [ {"name": "phone", "bone": "forearm_l", "src": ["png", "parts/phone.png", 464, 66], "after": "handwear"} ],
  "outfits": {
    "plain":    {"psd": "<base psd>", "pieces": {"top": {"topwear": [["layer", "topwear"]]}}},
    "punk_cat": {"psd": "...", "anchor": {"face": "face", "feet": "footwear"}, "nudge": {"top": [0, 4]},
                 "pieces": {...}}
  }
}
A piece maps slot names to source lists; sources are ["layer", name] (from the outfit PSD) or
["png", path, x0, y0] (outfit canvas coords), ["layer_part", name, x0, y0, x1, y1, dx, dy] or ["base", layer] (a base-PSD layer, not transformed). Several sources in one slot are merged into one image.
["missing", y_min] takes the original sprite's pixels that no PSD layer covers (parts See-through dropped);
inside "poses", ["pose", series, source] borrows another pose outfit's source with that outfit's transform.
"""
import sys, json, math, os
import numpy as np
from scipy import ndimage
from PIL import Image
from psd_tools import PSDImage

cfg_path, src, dst, img_dir = sys.argv[1:5]
preview_dir = sys.argv[5] if len(sys.argv) > 5 else None
cfg = json.load(open(cfg_path, encoding='utf-8'))
root = os.path.dirname(os.path.abspath(cfg_path))
N = cfg.get('canvas', 768)
# pose outfits by series, for ["pose", series, source] (body slots may use them too)
_pose_outfits = {k: v for pose in cfg.get('poses', {}).values() for k, v in pose['outfits'].items()}
_orig_cfg = {o['psd']: o['orig'] for o in cfg['outfits'].values() if o.get('orig')}
_orig_cfg.update({o['psd']: o['orig'] for pose in cfg.get('poses', {}).values()
                  for o in pose['outfits'].values() if o.get('orig')})
os.makedirs(img_dir, exist_ok=True)
j = json.load(open(src, encoding='utf-8'))

# ---------------------------------------------------------------- bones (setup pose, world space)
bones = {b['name']: b for b in j['bones']}
order = [b['name'] for b in j['bones']]
world = {}
for n in order:
    b = bones[n]
    r = math.radians(b.get('rotation', 0))
    sx, sy = b.get('scaleX', 1), b.get('scaleY', 1)
    local = np.array([[math.cos(r) * sx, -math.sin(r) * sy, b.get('x', 0)],
                      [math.sin(r) * sx, math.cos(r) * sy, b.get('y', 0)],
                      [0, 0, 1]])
    world[n] = local if b.get('parent') is None else world[b['parent']] @ local
bone_index = {n: i for i, n in enumerate(order)}


def to_local(bone, wx, wy):
    v = np.linalg.inv(world[bone]) @ np.array([wx, wy, 1])
    return float(v[0]), float(v[1])


def bone_rot(bone):
    m = world[bone]
    return math.degrees(math.atan2(m[1, 0], m[0, 0]))


# extra bones from the config: {"name", "parent", "at": [canvas x, canvas y], "length"}; world rotation 0
for nb in cfg.get('bones', []):
    if nb['name'] in bones:
        continue
    wx, wy = nb['at'][0] - N / 2, N - nb['at'][1]
    lx, ly = to_local(nb['parent'], wx, wy)
    bd = {'name': nb['name'], 'parent': nb['parent'], 'x': round(lx, 3), 'y': round(ly, 3),
          'rotation': round(-bone_rot(nb['parent']), 4), 'length': nb.get('length', 20)}
    j['bones'].append(bd); bones[nb['name']] = bd; order.append(nb['name'])
    bone_index[nb['name']] = len(order) - 1
    world[nb['name']] = np.array([[1, 0, wx], [0, 1, wy], [0, 0, 1]], float)


# ---------------------------------------------------------------- image sources
_psd = {}


def psd_layers(path):
    if path not in _psd:
        p = PSDImage.open(os.path.join(root, path))
        _psd[path] = {l.name: l for l in p.descendants() if not l.is_group()}
    return _psd[path]


_restored = {}
_ref = {}


def restored_layers(psd, orig):
    """See-through repaints every layer; where a layer is the visible top one, copy the original
    sprite's pixels back so prints and logos stay sharp. Hidden (inpainted) areas are kept."""
    key = (psd, orig)
    if key in _restored:
        return _restored[key]
    p = PSDImage.open(os.path.join(root, psd)); W, H = p.size
    o = Image.open(os.path.join(root, orig)).convert('RGBA')
    k = H / o.height
    def fit(im):
        im = im.resize((round(im.width * k), H), Image.LANCZOS)
        ref = Image.new('RGBA', (W, H), (0, 0, 0, 0)); ref.alpha_composite(im, (round((W - im.width) / 2), 0))
        return np.asarray(ref).astype(np.float32)
    raw = fit(o)
    if o.getpixel((0, 0))[3] > 0:   # opaque white background: key it out
        a = np.asarray(o).astype(int)
        white = (a[:, :, :3].min(2) > 245)
        a[:, :, 3] = np.where(white, 0, a[:, :, 3]); o = Image.fromarray(a.astype('uint8'))
    R = fit(o)
    layers = [l for l in p.descendants() if not l.is_group() and l.bbox[2] > l.bbox[0]]
    full = []
    for l in layers:
        c = np.zeros((H, W, 4), np.float32)
        x0, y0, x1, y1 = l.bbox
        c[y0:y1, x0:x1] = np.asarray(l.composite().convert('RGBA')).astype(np.float32)
        full.append(c)
    # per layer: colour distance to the original, and the best distance among the layers below it
    diffs = [np.where(c[:, :, 3] > 128, np.abs(c[:, :, :3] - R[:, :, :3]).sum(2), 1e9) for c in full]
    below_best = []
    best = np.full((H, W), 1e9, np.float32)
    for d in diffs:
        below_best.append(best.copy()); best = np.minimum(best, d)
    cover = np.zeros((H, W), np.float32)   # alpha of everything drawn above
    sil = None
    if psd in CLIP:   # nothing outside the original's silhouette (See-through sometimes invents shapes there)
        # background = pure white or empty, reached from the border (white socks or frills at the edge
        # are only near-white, so the colour key above would cut them off here)
        bg, n = ndimage.label((raw[:, :, 3] < 10) | (raw[:, :, :3].min(2) > 252))
        edge = np.unique(np.concatenate([bg[0], bg[-1], bg[:, 0], bg[:, -1]]))
        sil = ndimage.binary_dilation(~np.isin(bg, edge[edge > 0]), iterations=3)
    out = {}
    for l, c, d, bb in zip(reversed(layers), reversed(full), reversed(diffs), reversed(below_best)):
        a = c[:, :, 3] / 255
        top = (a > 0.5) & (cover < 0.15) & (R[:, :, 3] > 200)
        # the original shows a lower layer here (e.g. skin inside a collar): keep See-through's pixels
        top &= ~((d > 100) & (bb + 60 < d))
        top = ndimage.binary_erosion(top, iterations=1)   # keep See-through's own anti-aliased rim
        c = c.copy(); c[top, :3] = R[top, :3]
        if sil is not None:
            c[~sil, 3] = 0
        x0, y0, x1, y1 = l.bbox
        out[l.name] = Image.fromarray(c[y0:y1, x0:x1].astype('uint8'))
        cover = 1 - (1 - cover) * (1 - a)
    _restored[key] = out
    union = np.zeros((H, W), np.float32)
    for c in full:
        union = np.maximum(union, c[:, :, 3])
    _ref[psd] = (R, union)
    return out


ORIG = _orig_cfg   # psd -> original sprite
CLIP = {o['psd'] for pose in cfg.get('poses', {}).values() if pose.get('clip_to_orig')
        for o in pose['outfits'].values() if o.get('orig')}


_missing = {}


def missing_pixels(psd, y_min, y_max=None, x_min=None, x_max=None):
    """Pixels of the original sprite that no See-through layer covers (e.g. an ankle or a boot the
    split dropped), between y_min and y_max (and x_min..x_max), as one image on the outfit canvas."""
    key = (psd, y_min, y_max, x_min, x_max)
    if key not in _missing:
        restored_layers(psd, ORIG[psd])
        R, U = _ref[psd]
        m = (R[:, :, 3] > 60) & ~ndimage.binary_dilation(U > 60, iterations=2)
        m[:y_min] = False
        if y_max:
            m[y_max:] = False
        if x_min is not None:
            m[:, :x_min] = False; m[:, x_max:] = False
        lab, n = ndimage.label(m)
        sizes = ndimage.sum(np.ones_like(lab), lab, range(1, n + 1)) if n else []
        keep = np.isin(lab, [i + 1 for i, z in enumerate(sizes) if z >= 60])
        keep = ndimage.binary_dilation(keep, iterations=2) & (R[:, :, 3] > 0)
        out = R.copy(); out[~keep] = 0
        im = Image.fromarray(out.astype('uint8'))
        bb = im.getbbox() or (0, 0, 1, 1)
        _missing[key] = (im.crop(bb), bb[0], bb[1])
    return _missing[key]


def merged_src(psd, s):
    """One source, or a list of sources of the same PSD merged into one image."""
    if not isinstance(s[0], list):
        return load_src(psd, s)
    c = Image.new('RGBA', (2 * N, 2 * N), (0, 0, 0, 0))
    for sd in s:
        im, x0, y0 = load_src(psd, sd)
        c.alpha_composite(im, (x0 + N // 2, y0 + N // 2))
    bb = c.getbbox()
    return c.crop(bb), bb[0] - N // 2, bb[1] - N // 2


def load_src(psd, s):
    """-> (RGBA image, x0, y0) in that outfit's canvas."""
    if s[0] == 'missing':   # ["missing", y_min, y_max, x_min, x_max]: original-sprite pixels no layer covers
        return missing_pixels(psd, *s[1:5])
    if s[0] == 'orig_gap':   # ["orig_gap", x0, y0, x1, y1]: like "missing" inside a rect, without keying out
        x0, y0, x1, y1 = s[1:5]   # near-white (pale skin there would read as background)
        restored_layers(psd, ORIG[psd]); _, U = _ref[psd]
        o = Image.open(os.path.join(root, ORIG[psd])).convert('RGBA')
        o = o.resize((round(o.width * N / o.height), N), Image.LANCZOS)
        ref = Image.new('RGBA', (N, N), (0, 0, 0, 0)); ref.paste(o, (round((N - o.width) / 2), 0))
        a = np.array(ref)[y0:y1, x0:x1]
        gap = ndimage.binary_dilation(~ndimage.binary_dilation(U[y0:y1, x0:x1] > 60, iterations=1), iterations=2)
        a[~gap] = 0
        return Image.fromarray(a), x0, y0
    if s[0] == 'layer_part':   # ["layer_part", name, x0, y0, x1, y1, dx, dy]: a rect of a layer, moved by dx, dy
        im, lx, ly = load_src(psd, ['layer', s[1]])
        rx0, ry0, rx1, ry1, dx, dy = s[2:8]
        part = im.crop((rx0 - lx, ry0 - ly, rx1 - lx, ry1 - ly))
        return part, rx0 + dx, ry0 + dy
    if s[0] == 'mirror_up':   # ["mirror_up", source, y]: above row y the source's own cloth mirrored up
        im, lx, ly = load_src(psd, s[1])   # (an inpainted waist a long top hid; a short top shows it)
        a = np.array(im); yc = s[2] - ly
        for r in range(max(0, 2 * yc - a.shape[0] + 1), yc):
            m = a[2 * yc - r]
            keep = m[:, 3] > 0
            a[r, keep, :3] = m[keep, :3]
            a[r, :, 3] = np.where(keep, a[r, :, 3], 0)   # the silhouette narrows to the cloth below
        return Image.fromarray(a), lx, ly
    if s[0] == 'layer_cut':   # ["layer_cut", name, [[x0, y0, x1, y1], ...], [dx, dy]]: a layer with those
        im, lx, ly = load_src(psd, ['layer', s[1]])   # rects cleared, optionally moved
        a = np.array(im)
        for rx0, ry0, rx1, ry1 in s[2]:
            a[max(0, ry0 - ly):max(0, ry1 - ly), max(0, rx0 - lx):max(0, rx1 - lx)] = 0
        dx, dy = s[3] if len(s) > 3 else (0, 0)
        return Image.fromarray(a), lx + dx, ly + dy
    if s[0] == 'layer_minus':   # ["layer_minus", name, cover, erode]: a layer without what its own `cover`
        im, lx, ly = load_src(psd, ['layer', s[1]])   # layer hides (e.g. stocking tops under the skirt)
        if s[2] not in psd_layers(psd):
            return im, lx, ly
        cl = psd_layers(psd)[s[2]]
        cov = np.zeros((N, N), bool)
        cx0, cy0, cx1, cy1 = cl.bbox
        cov[cy0:cy1, cx0:cx1] = np.asarray(cl.composite().convert('RGBA'))[:, :, 3] > 128
        if len(s) > 3 and s[3]:   # erode > 0 keeps a margin under the cover, < 0 cuts that much past it
            cov = (ndimage.binary_erosion if s[3] > 0 else ndimage.binary_dilation)(cov, iterations=abs(s[3]))
        a = np.array(im)
        a[cov[ly:ly + a.shape[0], lx:lx + a.shape[1]]] = 0
        return Image.fromarray(a), lx, ly
    if s[0] == 'orig_png':   # ["orig_png", path, y0, y1, cut_left]: rows y0..y1 (canvas) of a full-size
        o = Image.open(os.path.join(root, s[1])).convert('RGBA')   # sprite drawn like the original (same
        a = np.array(o)   # pose and framing, white background), fitted to the canvas like restored_layers
        bg, _ = ndimage.label(a[:, :, :3].min(2) > 245)   # white reached from the border = background
        edge = np.unique(np.concatenate([bg[0], bg[-1], bg[:, 0], bg[:, -1]]))
        a[np.isin(bg, edge[edge > 0]), 3] = 0
        o = Image.fromarray(a); o = o.resize((round(o.width * N / o.height), N), Image.LANCZOS)
        ox = round((N - o.width) / 2); a = np.array(o)
        y0, y1 = s[2], s[3]
        out = np.zeros((N, N, 4), np.uint8); out[y0:y1, ox:ox + o.width] = a[y0:y1]
        cut = s[4] if len(s) > 4 else None   # [[y, x], ...]: drop what lies left of this line (hair beside
        if cut:   # the waist), only between its first and last y
            for y in range(max(y0, cut[0][0]), min(y1, cut[-1][0] + 1)):
                out[y, :int(round(np.interp(y, [p[0] for p in cut], [p[1] for p in cut])))] = 0
        im = Image.fromarray(out); bb = im.getbbox()
        return im.crop(bb), bb[0], bb[1]
    if s[0] == 'belly_fill':   # ["belly_fill", source, y_ref, y_to, [[y, L, R], ...]]: bare belly of a crop top
        im, lx, ly = load_src(psd, s[1])   # carried down to y_to (behind a lower skirt): the skin on row y_ref
        a = np.asarray(im)   # (source's own pixels) is stretched across the body span L..R of every row below
        r = s[2] - ly; row = a[r]
        rw = row.astype(int)   # skin: pinkish (white cloth beside it is neutral); the longest run of it
        skin = (rw[:, 3] > 200) & (rw[:, 0] > 200) & (rw[:, 0] - rw[:, 2] >= 12) & (rw[:, 0] - rw[:, 1] >= 5)
        lab, n = ndimage.label(skin)
        big = 1 + int(np.argmax(ndimage.sum(skin, lab, range(1, n + 1))))
        xs = np.nonzero(lab == big)[0]
        ref = row[xs.min():xs.max() + 1].astype(np.float32)
        ys = [p[0] for p in s[4]]; Ls = [p[1] for p in s[4]]; Rs = [p[2] for p in s[4]]
        y0, y1 = s[2] - 4, s[3]
        x0 = int(min(Ls)); W = int(max(Rs)) - x0 + 1
        out = np.zeros((y1 - y0, W, 4), np.uint8)
        for y in range(y0, y1):
            L, R = np.interp(y, ys, Ls), np.interp(y, ys, Rs)
            xx = np.arange(W) + x0
            u = (xx - L) / max(1, R - L) * (len(ref) - 1)
            for k in range(3):
                out[y - y0, :, k] = np.interp(u, np.arange(len(ref)), ref[:, k])
            out[y - y0, :, 3] = np.where((xx >= L) & (xx <= R), 255, 0)
        return Image.fromarray(out), x0, y0
    if s[0] == 'shrink':   # ["shrink", px, source]: a source with its edges pulled in (an underlay that must
        im, lx, ly = load_src(psd, s[2])   # only fill gaps, never show past the clothes around it)
        a = np.array(im)
        a[~ndimage.binary_erosion(a[:, :, 3] > 0, iterations=s[1]), 3] = 0
        return Image.fromarray(a), lx, ly
    if s[0] == 'straight':   # ["straight", y0, y1, source, sides]: between rows y0 and y1 no edge (sides "lr",
        im, lx, ly = merged_src(psd, s[3])   # "l" or "r") dips inside the line joining its ends; rows are stretched
        sides = s[4] if len(s) > 4 else 'lr'   # out to it (a pinched waist made plain)
        a = np.asarray(im).astype(np.float32); al = a[:, :, 3] > 128
        r0, r1 = s[1] - ly, s[2] - ly
        edge = lambda r: (np.where(al[r])[0].min(), np.where(al[r])[0].max())
        (l0, e0), (l1, e1) = edge(r0), edge(r1)
        out = a.copy()
        for r in range(r0 + 1, r1):
            if not al[r].any():
                continue
            f = (r - r0) / (r1 - r0); L, R = edge(r)
            nl = min(L, l0 + f * (l1 - l0)) if 'l' in sides else L
            nr = max(R, e0 + f * (e1 - e0)) if 'r' in sides else R
            xs = np.arange(a.shape[1]); src = L + (xs - nl) * (R - L) / max(1, nr - nl)
            inside = (xs >= nl) & (xs <= nr)
            pm = a[r, :, :3] * a[r, :, 3:4] / 255
            for c in range(3):
                out[r, :, c] = np.interp(src, xs, pm[:, c])
            out[r, :, 3] = np.interp(src, xs, a[r, :, 3]) * inside
            out[r, :, :3] = np.where(out[r, :, 3:4] > 0, out[r, :, :3] * 255 / np.maximum(out[r, :, 3:4], 1), 0)
        return Image.fromarray(np.clip(out, 0, 255).astype('uint8')), lx, ly
    if s[0] == 'layer':
        l = psd_layers(psd)[s[1]]
        if psd in ORIG:
            return restored_layers(psd, ORIG[psd])[s[1]], l.bbox[0], l.bbox[1]
        return l.composite().convert('RGBA'), l.bbox[0], l.bbox[1]
    return Image.open(os.path.join(root, s[1])).convert('RGBA'), s[2], s[3]


def bbox_of(psd, layer):
    return psd_layers(psd)[layer].bbox


def outfit_transform(o):
    """Similarity (scale s, offset t) from the outfit canvas onto the base canvas."""
    if 'anchor' not in o:
        return 1.0, (0.0, 0.0)
    a = o['anchor']
    if 'like' in a:   # drawn on the same canvas as another pose outfit (e.g. redrawn from it): same transform
        return outfit_transform(_pose_outfits[a['like']])
    base_psd = cfg['base']['psd']
    bf, bt = bbox_of(base_psd, a.get('base_face', 'face')), bbox_of(base_psd, a.get('base_feet', 'footwear'))
    of, ot = bbox_of(o['psd'], a['face']), bbox_of(o['psd'], a['feet'])
    b1 = np.array([(bf[0] + bf[2]) / 2, (bf[1] + bf[3]) / 2]); b2 = np.array([(bt[0] + bt[2]) / 2, bt[3]])
    o1 = np.array([(of[0] + of[2]) / 2, (of[1] + of[3]) / 2]); o2 = np.array([(ot[0] + ot[2]) / 2, ot[3]])
    s = a.get('scale', (b2[1] - b1[1]) / (o2[1] - o1[1]))
    t = b1 - s * o1
    return s, (float(t[0]), float(t[1]))


def thigh_bridge(o, sdef, s, t, nudge, PAD):
    """Bare thighs from another pose image (the base body) joining the hips to this outfit's legs, which
    its own skirt cut short. Row by row the base thighs are stretched from their own width at y_hip to
    the width of this outfit's legs at y_top ("auto": where the legs reach full width); nothing of them is
    kept below y_top, so they never show beside the legs. -> (image, (x, y)) on the PAD canvas."""
    _, series, src, legs_src, y_hip, y_top = sdef[:6]
    o2 = _pose_outfits[series]; s2, t2 = outfit_transform(o2)
    C = N + 2 * PAD
    def place(got):
        a = np.zeros((C, C, 4), np.float32)
        if got:
            im, x0, y0 = got
            a[y0 + PAD:y0 + PAD + im.height, x0 + PAD:x0 + PAD + im.width] = np.asarray(im)
        return a
    sh = o.get('shift', {}); dx = sh.get('pieces', {}).get('shoes', sh.get('dx', 0))
    B = place(compose(o2, [src], s2, t2, (-dx, 0)))   # the outfit's "shift" moves this piece later: hips stay put
    L = place(compose(o, [legs_src], s, t, nudge))[:, :, 3] > 128
    ba = B[:, :, 3] > 128
    def edges(m, y, lo=0, hi=C):
        xs = np.where(m[y + PAD, lo:hi])[0] + lo
        return (xs.min(), xs.max()) if len(xs) else None
    bl, br = edges(ba, y_hip)
    lo, hi = bl - 40, br + 40   # the thigh window: skip a raised foot far to the side
    if y_top == 'auto':
        y_top = next(y for y in range(y_hip, N) if (e := edges(L, y, lo, hi)) and e[1] - e[0] > 0.6 * (br - bl)) + 3
    cl, cr = edges(L, y_top, lo, hi)
    print(f'  bridge {series}: hips {bl}-{br} at y {y_hip}, legs {cl - PAD}-{cr - PAD} at y {y_top}')
    if os.environ.get('BRIDGE_DUMP'):
        k = f"{os.environ['BRIDGE_DUMP']}/{o['psd'].split('/')[-1].split('.')[0]}"
        Image.fromarray(B.astype('uint8')).crop((PAD, PAD, PAD + N, PAD + N)).save(k + '_B.png')
        Image.fromarray(place(compose(o, [legs_src], s, t, nudge)).astype('uint8')).crop((PAD, PAD, PAD + N, PAD + N)).save(k + '_L.png')
    # Each leg on its own: the base's inner-thigh line ("thigh_seam" of the series, [[y, x], ...] in its
    # unshifted canvas) goes to the split between this outfit's two legs at y_top ("split", same canvas).
    opt = sdef[6] if len(sdef) > 6 else {}
    seam = o2.get('thigh_seam')
    if seam and 'split' in opt:
        sy, sx = zip(*seam)
        seam_at = lambda y: float(np.interp(y, sy, sx)) - dx + PAD
        sp = opt['split'] + PAD
    else:
        seam_at = sp = None
    xs = np.arange(C, dtype=np.float32)
    pm = B[:, :, :3] * B[:, :, 3:4] / 255
    out = np.zeros_like(B)   # premultiplied until the end
    out[:y_hip + PAD, :, :3] = pm[:y_hip + PAD]; out[:y_hip + PAD, :, 3] = B[:y_hip + PAD, :, 3]
    for y in range(y_hip, y_top + 15):   # a little past y_top, behind the legs, so no sliver opens there
        r = y + PAD; e = edges(ba, y)
        if not e:
            continue
        f = min(1, (y - y_hip) / max(1, y_top - y_hip))
        if y <= y_top:
            tl, tr = bl + f * (cl - bl), br + f * (cr - br)
        else:
            if not (el := edges(L, y, lo, hi)):
                continue
            tl, tr = max(cl, el[0]) + 4, min(cr, el[1]) - 4   # inset: the legs drawn may be clipped tighter
        if seam_at:   # two pieces: [tl, split] <- [left edge, seam], [split, tr] <- [seam, right edge]
            sb = seam_at(y); s0 = seam_at(y_hip); tm = s0 + f * (sp - s0)
            src_x = np.where(xs < tm, e[0] + (xs - tl) * (sb - e[0]) / max(1, tm - tl),
                             sb + (xs - tm) * (e[1] - sb) / max(1, tr - tm))
        else:
            src_x = e[0] + (xs - tl) * (e[1] - e[0]) / max(1, tr - tl)
        inside = (xs >= tl) & (xs <= tr)
        for c in range(3):
            out[r, :, c] = np.interp(src_x, xs, pm[r, :, c])
        out[r, :, 3] = np.interp(src_x, xs, B[r, :, 3]) * inside
    out[:, :, :3] = np.where(out[:, :, 3:4] > 0, out[:, :, :3] * 255 / np.maximum(out[:, :, 3:4], 1e-3), 0)
    return Image.fromarray(np.clip(out, 0, 255).astype('uint8')), (0, 0)


def compose(o, sources, s, t, nudge):
    """Merge sources into one image placed on the base canvas -> (img, x0, y0) or None."""
    PAD = N // 2
    canvas = Image.new('RGBA', (N + 2 * PAD, N + 2 * PAD), (0, 0, 0, 0))
    for sdef in sources:
        if sdef[0] == 'base':   # a base-PSD layer (or ["base", source]), already on the base canvas
            im, x0, y0 = load_src(cfg['base']['psd'], sdef[1] if isinstance(sdef[1], list) else ['layer', sdef[1]])
            canvas.alpha_composite(im, (x0 + PAD, y0 + PAD))
            continue
        if sdef[0] == 'pose':   # ["pose", series, source]: another pose outfit's source, with its transform
            o2 = _pose_outfits[sdef[1]]; s2, t2 = outfit_transform(o2)
            got = compose(o2, [sdef[2]], s2, t2, nudge)
            if got:
                canvas.alpha_composite(got[0], (got[1] + PAD, got[2] + PAD))
            continue
        if sdef[0] == 'underlay':   # ["underlay", series, source, grow]: like "pose", but only inside this
            o2 = _pose_outfits[sdef[1]]; s2, t2 = outfit_transform(o2)   # outfit's own silhouette
            got = compose(o2, [sdef[2]], s2, t2, (0, 0))
            if got:
                im, gx, gy = got
                restored_layers(o['psd'], ORIG[o['psd']])
                R, U = _ref[o['psd']]
                sil = ndimage.binary_dilation((R[:, :, 3] > 60) | (U > 60), iterations=sdef[3] if len(sdef) > 3 else 3)
                m = Image.fromarray((sil * 255).astype('uint8'))
                m = m.resize((max(1, round(m.width * s)), max(1, round(m.height * s))), Image.NEAREST)
                mc = Image.new('L', canvas.size, 0); mc.paste(m, (round(t[0] + nudge[0]) + PAD, round(t[1] + nudge[1]) + PAD))
                a = np.array(im)
                a[:, :, 3] = np.minimum(a[:, :, 3], np.asarray(mc)[gy + PAD:gy + PAD + im.height, gx + PAD:gx + PAD + im.width])
                canvas.alpha_composite(Image.fromarray(a), (gx + PAD, gy + PAD))
            continue
        if sdef[0] == 'fill_holes':   # ["fill_holes", [sources...], max_area, (rows)]: enclosed transparent specks
            got = compose(o, sdef[1], s, t, nudge)   # (up to max_area px each) take the nearest opaque colour
            if got:
                im, gx, gy = got; a = np.array(im); sol = a[:, :, 3] >= 250
                body = ndimage.binary_fill_holes(ndimage.binary_closing(a[:, :, 3] > 128, iterations=2))
                lab, nl = ndimage.label(ndimage.binary_erosion(body, iterations=2) & ~sol)   # inside, not the rim
                if nl:
                    sizes = ndimage.sum(np.ones_like(lab), lab, range(1, nl + 1))
                    fill = np.isin(lab, [k + 1 for k in range(nl) if sizes[k] <= sdef[2]])
                    _, (iy, ix) = ndimage.distance_transform_edt(~sol, return_indices=True)
                    a[fill] = a[iy[fill], ix[fill]]; a[fill, 3] = 255
                if len(sdef) > 3:   # 4th value: a ragged bottom (inside the shoe) made solid over its last rows
                    H_ = a.shape[0]; sol = a[:, :, 3] >= 250
                    for k in range(a.shape[1]):
                        rs = np.nonzero(sol[H_ - sdef[3] - 12:H_ - sdef[3], k])[0]
                        if len(rs):
                            r0 = H_ - sdef[3] - 12 + rs.max(); a[r0:, k] = a[r0, k]
                canvas.alpha_composite(Image.fromarray(a), (gx + PAD, gy + PAD))
            continue
        if sdef[0] == 'bridge':   # ["bridge", series, source, legs, y_hip, y_top]: that series' thighs
            canvas.alpha_composite(*thigh_bridge(o, sdef, s, t, nudge, PAD))   # reshaped onto this outfit's legs
            continue
        im, x0, y0 = load_src(o['psd'], sdef)
        w, h = max(1, round(im.width * s)), max(1, round(im.height * s))
        if (w, h) != im.size:
            im = im.resize((w, h), Image.LANCZOS)
        canvas.alpha_composite(im, (round(x0 * s + t[0] + nudge[0]) + PAD, round(y0 * s + t[1] + nudge[1]) + PAD))
    bb = canvas.getbbox()
    if not bb:
        return None
    return canvas.crop(bb), bb[0] - PAD, bb[1] - PAD


# ---------------------------------------------------------------- attachments
def region_att(bone, im, x0, y0, path):
    cx, cy = x0 + im.width / 2 - N / 2, N - (y0 + im.height / 2)
    lx, ly = to_local(bone, cx, cy)
    return {'type': 'region', 'path': path, 'x': round(lx, 3), 'y': round(ly, 3),
            'rotation': round(-bone_rot(bone), 4), 'width': im.width, 'height': im.height}


def mesh_world_verts(att, slot_bone):
    """Template mesh -> list of (wx, wy, {bone: weight})."""
    v, n = att['vertices'], len(att['uvs']) // 2
    out = []
    if len(v) == 2 * n:   # unweighted
        for i in range(n):
            p = world[slot_bone] @ np.array([v[2 * i], v[2 * i + 1], 1])
            out.append((p[0], p[1], {slot_bone: 1.0}))
        return out
    i = 0
    while i < len(v):
        cnt = int(v[i]); i += 1
        wx = wy = 0.0; ws = {}
        for _ in range(cnt):
            bi, bx, by, w = int(v[i]), v[i + 1], v[i + 2], v[i + 3]; i += 4
            bn = order[bi]
            p = world[bn] @ np.array([bx, by, 1])
            wx += p[0] * w; wy += p[1] * w; ws[bn] = ws.get(bn, 0) + w
        out.append((wx, wy, ws))
    return out


def grid_mesh(im, x0, y0, template, path, cell=48):
    """Weighted grid mesh over the image; weights interpolated (inverse distance) from the template."""
    W, H = im.width, im.height
    cols, rows = max(1, round(W / cell)), max(1, round(H / cell))
    grid = [(c / cols, r / rows) for r in range(rows + 1) for c in range(cols + 1)]
    idx = lambda c, r: r * (cols + 1) + c
    hull = ([idx(c, 0) for c in range(cols + 1)] + [idx(cols, r) for r in range(1, rows + 1)]
            + [idx(c, rows) for c in range(cols - 1, -1, -1)] + [idx(0, r) for r in range(rows - 1, 0, -1)])
    hull_set = set(hull)
    order_v = hull + [i for i in range(len(grid)) if i not in hull_set]
    remap = {old: new for new, old in enumerate(order_v)}
    tris = []
    for r in range(rows):
        for c in range(cols):
            a, b, d, e = idx(c, r), idx(c + 1, r), idx(c, r + 1), idx(c + 1, r + 1)
            tris += [remap[a], remap[d], remap[b], remap[b], remap[d], remap[e]]
    tv = template
    uvs, verts = [], []
    for old in order_v:
        u, vv = grid[old]
        uvs += [round(u, 5), round(vv, 5)]
        wx, wy = x0 + u * W - N / 2, N - (y0 + vv * H)
        d = np.array([math.hypot(wx - p[0], wy - p[1]) for p in tv]) + 1e-3
        k = np.argsort(d)[:4]
        acc = {}
        for i in k:
            for bn, w in tv[i][2].items():
                acc[bn] = acc.get(bn, 0) + w / d[i] ** 2
        top = sorted(acc.items(), key=lambda kv: -kv[1])[:2]
        tot = sum(w for _, w in top)
        verts.append(len(top))
        for bn, w in top:
            lx, ly = to_local(bn, wx, wy)
            verts += [bone_index[bn], round(lx, 4), round(ly, 4), round(w / tot, 6)]
    return {'type': 'mesh', 'path': path, 'uvs': uvs, 'triangles': tris, 'vertices': verts,
            'hull': len(hull), 'width': W, 'height': H}


# ---------------------------------------------------------------- build
default_skin = next(sk for sk in j['skins'] if sk['name'] == 'default')
datt = default_skin['attachments']
slot_names = [s['name'] for s in j['slots']]


def insert_slot(name, bone, after, attachment=None, blend=None):
    sd = {'name': name, 'bone': bone}
    if attachment:
        sd['attachment'] = attachment
    if blend:
        sd['blend'] = blend
    existing = next((s for s in j['slots'] if s['name'] == name), None)
    if existing:
        existing.update(sd); return
    i = slot_names.index(after) + 1 if after in slot_names else len(slot_names)
    j['slots'].insert(i, sd); slot_names.insert(i, name)


# templates of base meshes, captured before the default skin is emptied
slot_cfg = {s['name']: s for s in cfg['slots']}
templates = {}
for s in cfg['slots']:
    if s.get('template'):
        tslot = next(x for x in j['slots'] if x['name'] == s['template'])
        att = next(iter(datt[s['template']].values()))
        templates[s['name']] = mesh_world_verts(att, tslot['bone'])

# draw-order fixes from the config: [[slot, put_before_slot], ...] (e.g. eye whites under the irises)
for name, before in cfg.get('move_before', []):
    s = next(x for x in j['slots'] if x['name'] == name)
    j['slots'].remove(s); slot_names.remove(name)
    i = slot_names.index(before)
    j['slots'].insert(i, s); slot_names.insert(i, name)

# base slots superseded by outfit slots (e.g. legwear/footwear -> shoes_under/shoes_over)
for name in cfg.get('remove_slots', []):
    j['slots'] = [s for s in j['slots'] if s['name'] != name]
    slot_names.remove(name)
    datt.pop(name, None)
    for a in j.get('animations', {}).values():
        a.get('slots', {}).pop(name, None)

# outfit slots: created (or re-pointed) and emptied from the default skin
for s in cfg['slots']:
    insert_slot(s['name'], s['bone'], s.get('after'), attachment=s['name'])
    datt.pop(s['name'], None)

# body extras (phone, flash ...) stay in the default skin
base_ident = {'psd': cfg['base']['psd']}
_placed = {}   # body / pose region -> canvas position, written to img_dir for alignment checks
body_srcs = lambda b: b['src'] if isinstance(b['src'][0], list) else [b['src']]   # one source or a list
for b in cfg.get('body_slots', []):
    got = compose(base_ident, body_srcs(b), 1.0, (0, 0), tuple(b.get('nudge', (0, 0))))
    im, x0, y0 = got
    name = b['name']
    im.save(f'{img_dir}/{name}.png')
    _placed[name] = [x0, y0]
    insert_slot(name, b['bone'], b.get('after'), attachment=None if b.get('hidden') else name, blend=b.get('blend'))
    datt[name] = {name: region_att(b['bone'], im, x0, y0, name)}

def row_shift(im, x0, y0, fn):
    """Shift every row of a canvas-placed image sideways by fn(canvas y) px (sub-pixel) -> (img, x0, y0)."""
    a = np.asarray(im).astype(np.float32)
    sh = np.array([fn(y0 + r) for r in range(a.shape[0])])
    lo, hi = math.floor(min(0, sh.min())), math.ceil(max(0, sh.max()))
    W = a.shape[1] - lo + hi
    out = np.zeros((a.shape[0], W, 4), np.float32)
    pm = a.copy(); pm[:, :, :3] *= a[:, :, 3:4] / 255
    xs = np.arange(W)
    for r in range(a.shape[0]):
        src = xs + lo - sh[r]
        for c in range(4):
            out[r, :, c] = np.interp(src, np.arange(a.shape[1]), pm[r, :, c], left=0, right=0)
    out[:, :, :3] = np.where(out[:, :, 3:4] > 0, out[:, :, :3] * 255 / np.maximum(out[:, :, 3:4], 1e-3), 0)
    return Image.fromarray(np.clip(out, 0, 255).astype('uint8')), x0 + lo, y0


def waist_shift(po, piece):
    """Outfit "shift": {"dx": px, "waist_y": y, "neck_y": y, "pieces": {piece: px}}: move an outfit's body
    below the neck sideways so every outfit's hips and legs line up (the face/feet anchors leave them apart
    when a pose leans or its raised foot widens the feet box; measure on the standing leg). The top shears
    about the neck (the head joins as before, the waist moves dx); skirt and shoes move whole.
    "pieces" overrides dx per piece (e.g. shoes borrowed from another pose image)."""
    sh = po.get('shift')
    if not sh:
        return None
    dx = sh.get('pieces', {}).get(piece, sh.get('dx', 0))
    if not dx:
        return None
    if piece == 'top':
        yn, wy = sh.get('neck_y', 120), sh['waist_y']
        return lambda y: dx * min(1, max(0, (y - yn) / (wy - yn)))
    if piece in ('skirt', 'shoes'):
        return lambda y: dx
    return None


skins = [sk for sk in j['skins'] if sk['name'] == 'default']
previews = {}
fit_skins = {}
for series, o in cfg['outfits'].items():
    s, t = outfit_transform(o)
    print(f'{series}: scale {s:.3f} offset ({t[0]:.1f}, {t[1]:.1f})')
    for piece, slots in o['pieces'].items():
        nudge = o.get('nudge', {}).get(piece, (0, 0))
        sk = {'name': f'{series}/{piece}', 'attachments': {}}
        for slot, sources in slots.items():
            got = compose(o, sources, s * o.get('piece_scale', {}).get(piece, 1.0), t, nudge)
            if got is None:
                continue
            im, x0, y0 = got
            fn = waist_shift(o, piece) if slot != 'handwear' else None   # arms stay with the phone
            if fn:
                im, x0, y0 = row_shift(im, x0, y0, fn)
            for sp in cfg.get('splits', []):
                if slot not in sp['slots']:
                    continue
                # cut the part inside rect onto its own slot/bone (e.g. one shin, so the leg can bend);
                # the source keeps `overlap` rows of the cut so no seam opens when the part rotates
                ov = sp.get('overlap', 0)
                A = np.asarray(im).copy()
                inside = np.zeros(A.shape[:2], bool)
                for rx0, ry0, rx1, ry1 in sp.get('rects', [sp.get('rect')]):
                    b = (max(rx0 - x0, 0), max(ry0 - y0, 0), min(rx1 - x0, im.width), min(ry1 - y0, im.height))
                    if b[2] > b[0] and b[3] > b[1]:
                        inside[b[1]:b[3], b[0]:b[2]] = True
                if not inside.any():
                    continue
                box = (0, int(np.argmax(inside.any(1))), im.width, im.height)
                # take only the big connected blobs (the leg itself), not slivers of the other leg
                lab, n = ndimage.label((A[:, :, 3] > 40) & inside)
                if n == 0:
                    continue
                sizes = ndimage.sum(np.ones_like(lab), lab, range(1, n + 1))
                big = np.isin(lab, [i + 1 for i, z in enumerate(sizes) if z >= sp.get('min_blob', 0.15) * sizes.max()])
                take = ndimage.binary_dilation(big, iterations=2) & inside
                P = A.copy(); P[~take] = 0
                part = Image.fromarray(P)
                pb = part.getbbox()
                if not pb:
                    continue
                if not sp.get('copy'):   # a copy keeps the pixels in the source too
                    cut = take.copy(); cut[:min(box[1] + ov, box[3])] = False
                    A[cut] = 0
                    im = Image.fromarray(A)
                pname = slot + sp['suffix']
                pim = part.crop(pb); preg = f'{series}__{pname}'
                pim.save(f'{img_dir}/{preg}.png')
                previews.setdefault(series, {})[pname] = (pim, x0 + pb[0], y0 + pb[1])
                insert_slot(pname, sp['bone'], slot, attachment=None if sp.get('hidden') else pname)
                sk['attachments'][pname] = {pname: region_att(sp['bone'], pim, x0 + pb[0], y0 + pb[1], preg)}
            if slot in o.get('extend_up', {}):   # {"slot": [y_to, y_max]} canvas rows: leg tops cut flat
                eu = o['extend_up'][slot]   # above this outfit's hem, carried up behind any skirt; optional
                y_to, y_max = eu[:2]   # [.., y_from, y_shut]: the thigh gap closes from row y_from up to y_shut
                a = np.array(im); top_pad = max(0, y0 - y_to)
                if top_pad:
                    a = np.concatenate([np.zeros((top_pad, a.shape[1], 4), np.uint8), a]); y0 -= top_pad
                solid = a[:, :, 3] > 200
                tops = []
                for c in range(a.shape[1]):
                    rows = np.nonzero(solid[:, c])[0]
                    if len(rows) and y_to < y0 + rows[0] <= y_max:   # repeat a pixel below the cut edge
                        a[y_to - y0:rows[0] + 2, c] = a[min(rows[0] + 2, a.shape[0] - 1), c]
                        tops.append(rows[0])
                if tops:   # the thighs meet at the crotch: the gap between the two legs closes going up
                    r_top = int(np.median(tops)); r_to = y_to - y0
                    if len(eu) > 3:
                        r_top, r_shut = max(r_top, eu[2] - y0), eu[3] - y0
                    else:
                        r_shut = r_to
                    for r in range(r_to, min(r_top, a.shape[0])):
                        f = min(1, (r_top - r) / max(1, r_top - r_shut))
                        xs = np.nonzero(a[r, :, 3] > 200)[0]
                        if not len(xs):
                            continue
                        g = np.nonzero(np.diff(xs) > 1)[0]
                        mid = (xs.min() + xs.max()) / 2
                        g = [k for k in g if abs((xs[k] + xs[k + 1]) / 2 - mid) < 0.2 * (xs.max() - xs.min())]
                        if not g:
                            continue
                        l, rr = xs[g[0]], xs[g[0] + 1]
                        w = (rr - l - 1) * f / 2
                        if w < 0.5:
                            continue
                        lc, rc = a[r, max(l - 2, 0)].copy(), a[r, min(rr + 2, a.shape[1] - 1)].copy()
                        a[r, l + 1:l + 1 + int(round(w))] = lc
                        a[r, rr - int(round(w)):rr] = rc
                im = Image.fromarray(a)
            if o.get('leg_clip') == slot:   # trousers: other outfits' legs must not show between the trouser
                clip_slot = 'legclip'   # legs, so a clipping attachment drops everything from shoes_under to
                A = np.asarray(im)[:, :, 3] > 128   # shoes_over inside the gap (crotch down to the higher hem)
                found = []   # rows with a gap near the middle; the longest run of them (breaks <= 3 rows)
                for r in range(A.shape[0]):
                    xs = np.nonzero(A[r])[0]
                    if not len(xs):
                        continue
                    gaps = np.nonzero(np.diff(xs) > 3)[0]
                    mid = (xs.min() + xs.max()) / 2
                    g = [k for k in gaps if abs((xs[k] + xs[k + 1]) / 2 - mid) < 0.25 * (xs.max() - xs.min())]
                    if g:
                        k = g[0]; found.append((r, int(xs[k]) - 1, int(xs[k + 1]) + 1))
                runs = []
                for f in found:
                    p = runs[-1][-1] if runs else None   # a jump of an edge = one trouser leg ended (its hem)
                    if p and f[0] - p[0] <= 4 and abs(f[1] - p[1]) <= 6 and abs(f[2] - p[2]) <= 6:
                        runs[-1].append(f)
                    else:
                        runs.append([f])
                best = max(runs, key=len)
                if o.get('leg_clip_hem'):   # legs show only below the trouser hem line: per column the lowest
                    ylow = np.array([np.nonzero(A[:, c])[0].max() if A[:, c].any() else -1 for c in range(A.shape[1])])
                    cuff = np.nonzero(ylow > ylow.max() - o.get('leg_clip_hem_band', 40))[0]   # cuff columns
                    cs = np.arange(A.shape[1]); hem = np.interp(cs, cuff, ylow[cuff])   # gap / outside: interpolated
                    top = [(x0 + c, y0 + hem[c] - 3) for c in range(A.shape[1])]
                    def rdp(P, eps=1.0):   # drop near-collinear points (the triangulator dislikes them)
                        if len(P) < 3:
                            return P
                        (ax, ay), (bx, by) = P[0], P[-1]; L = max(1e-9, ((bx - ax) ** 2 + (by - ay) ** 2) ** .5)
                        d = [abs((bx - ax) * (ay - py) - (ax - px) * (by - ay)) / L for px, py in P[1:-1]]
                        k = int(np.argmax(d)) + 1
                        return rdp(P[:k + 1], eps)[:-1] + rdp(P[k:], eps) if d[k - 1] > eps else [P[0], P[-1]]
                    top = rdp(top)
                    poly = [(-200, top[0][1])] + top + [(N + 200, top[-1][1]), (N + 200, N + 200), (-200, N + 200)]
                else:
                    best = best[:max(2, len(best) - o.get('leg_clip_keep', 0))]   # leave the cuff rows unclipped
                    left = [(r, l) for r, l, _ in best]; right = [(r, rr) for r, _, rr in best]
                    pts = [(x0 + x, y0 + r) for r, x in left] + [(x0 + x, y0 + r) for r, x in reversed(right)]
                    ap = (x0 + (left[0][1] + right[0][1]) / 2, y0 + left[0][0] - 2)
                    poly = [(-200, -200), (ap[0] - 1, -200), (ap[0] - 1, ap[1])] + pts + [(ap[0] + 1, ap[1]), (ap[0] + 1, -200),
                            (N + 200, -200), (N + 200, N + 200), (-200, N + 200)]
                vs = []
                for px, py in poly:
                    lx_, ly_ = to_local('hip', px - N / 2, N - py); vs += [round(lx_, 2), round(ly_, 2)]
                ref = slot_names[slot_names.index('shoes_under') - 1]
                insert_slot(clip_slot, 'hip', ref, attachment=clip_slot)
                sk['attachments'][clip_slot] = {clip_slot: {'type': 'clipping', 'end': 'shoes_over',
                                                            'vertexCount': len(poly), 'vertices': vs, 'color': 'ce3a3aff'}}
            region = f'{series}__{slot}'
            im.save(f'{img_dir}/{region}.png')
            _placed[region] = [x0, y0]
            previews.setdefault(series, {})[slot] = (im, x0, y0)
            sc = slot_cfg[slot]
            att = (grid_mesh(im, x0, y0, templates[slot], region) if slot in templates
                   else region_att(sc['bone'], im, x0, y0, region))
            sk['attachments'][slot] = {slot: att}
            # "fit": {skirt series: {slot: [x_split, dx_left, dx_right]}}: this outfit's legs moved under that
            # series' trouser legs (outfits stand with their feet apart differently); a skin
            # "<series>/<piece>@<skirt series>" the game adds on top when both are worn
            for fs, fslots in o.get('fit', {}).items():
                if slot not in fslots:
                    continue
                fv = fslots[slot]
                if isinstance(fv, dict):   # {"cut_below": y}: nothing from canvas row y down (shows under the hem)
                    fv = dict(fv); A = np.array(im)
                    if 'cut_below' in fv:
                        A[max(0, fv['cut_below'] - y0):] = 0
                    if 'extend_up' in fv:   # {"extend_up": [y_to, rows]}: tops within `rows` of the highest one go up to y_to
                        yt, nr = fv['extend_up']; pad = max(0, y0 - yt)
                        A = np.concatenate([np.zeros((pad, A.shape[1], 4), np.uint8), A]); ya = y0 - pad
                        sol = A[:, :, 3] > 200; tops_ = [np.argmax(sol[:, k]) for k in range(A.shape[1]) if sol[:, k].any()]
                        hi = min(tops_)
                        for k in range(A.shape[1]):
                            if sol[:, k].any() and np.argmax(sol[:, k]) <= hi + nr:
                                t0 = np.argmax(sol[:, k]); A[yt - ya:t0 + 2, k] = A[min(t0 + 2, A.shape[0] - 1), k]
                    else:
                        ya = y0
                    im_cut = Image.fromarray(A); fb = im_cut.getbbox(); F = im_cut.crop(fb); fx0, fy0 = x0 + fb[0], ya + fb[1]
                    freg = f'{series}__{slot}__fit_{fs}'
                    F.save(f'{img_dir}/{freg}.png'); _placed[freg] = [fx0, fy0]
                    fit_skins.setdefault(f'{series}/{piece}@{fs}', {})[slot] = {slot: (
                        grid_mesh(F, fx0, fy0, templates[slot], freg) if slot in templates
                        else region_att(sc['bone'], F, fx0, fy0, freg))}
                    continue
                xs_, dl, dr = fv
                A = np.asarray(im); c = int(round(xs_ - x0))
                left = np.broadcast_to(np.arange(A.shape[1])[None, :] < c, A.shape[:2]).copy()
                lab, nl = ndimage.label(A[:, :, 3] > 0)   # whole pieces go with their leg: a toe or heel that
                for k in range(1, nl + 1):   # crosses x_split is not torn off (unless both legs are one piece)
                    m = lab == k; cols = np.nonzero(m.any(0))[0]; nlft = (left & m).sum()
                    if min(nlft, m.sum() - nlft) < 0.3 * m.sum():
                        left[m] = nlft * 2 > m.sum()
                L = Image.fromarray(np.where(left[:, :, None], A, 0).astype('uint8'))
                R = Image.fromarray(np.where(left[:, :, None], 0, A).astype('uint8'))
                lo = min(0, dl, dr); W = A.shape[1] + max(0, dl, dr) - lo
                F = Image.new('RGBA', (W, A.shape[0]), (0, 0, 0, 0))
                F.alpha_composite(L, (dl - lo, 0)); F.alpha_composite(R, (dr - lo, 0))
                fx0 = x0 + lo; fb = F.getbbox(); F = F.crop(fb); fx0 += fb[0]; fy0 = y0 + fb[1]
                freg = f'{series}__{slot}__fit_{fs}'
                F.save(f'{img_dir}/{freg}.png'); _placed[freg] = [fx0, fy0]
                fit_skins.setdefault(f'{series}/{piece}@{fs}', {})[slot] = {slot: (
                    grid_mesh(F, fx0, fy0, templates[slot], freg) if slot in templates
                    else region_att(sc['bone'], F, fx0, fy0, freg))}
        skins.append(sk)
skins += [{'name': n, 'attachments': a} for n, a in fit_skins.items()]
# ---------------------------------------------------------------- pose swaps (e.g. the attack selfie)
# "poses": {name: {"anim": "attack", "on": t, "off": t, "fallback": "plain", "hide": [slots],
#                  "outfits": {series: {"psd", "anchor", "pieces": {piece: {slot: [sources]}}}}}}
# Every piece slot gets a second attachment "<slot>_<name>" (region on the slot's bone, drawn for the
# bones' setup pose) in that piece's skin; the animation swaps all piece slots to it between on and off,
# so any mix of series switches pose together. A series without its own pose images uses the fallback
# series' pose images for that piece.
by_name = {sk['name']: sk for sk in skins}


def col_bend(im, x0, y0, b):
    """Outfit "bend": {"piece": p, "box": [x0, y0, x1, y1], "dy": px, "full_x": x, "pivot_x": x} in canvas
    px: what lies in the box moves up/down by dy at x <= full_x, easing to 0 at pivot_x, and goes behind
    the rest (e.g. a lower leg the pose let hang, bent to where every other outfit's raised foot is)."""
    a = np.asarray(im).astype(np.float32)
    bx0, by0, bx1, by1 = b['box']; dy = b['dy']; fx, px = b['full_x'], b['pivot_x']
    pad = abs(math.floor(min(0, dy)))
    big = np.zeros((a.shape[0] + 2 * pad, a.shape[1], 4), np.float32); big[pad:pad + a.shape[0]] = a
    moved = np.zeros_like(big)
    for x in range(max(bx0, x0), min(bx1, x0 + a.shape[1])):
        c = x - x0; d = dy * min(1, max(0, (px - x) / max(1, px - fx)))
        r0, r1 = max(by0, y0) - y0 + pad, min(by1, y0 + a.shape[0]) - y0 + pad
        col = big[r0:r1, c].copy(); big[r0:r1, c] = 0
        rows = np.arange(big.shape[0], dtype=np.float32)
        pm = np.zeros((big.shape[0], 4), np.float32); pm[r0:r1] = col; pm[:, :3] *= pm[:, 3:4] / 255
        for k in range(4):
            moved[:, c, k] = np.interp(rows - d, rows, pm[:, k], left=0, right=0)
    moved[:, :, :3] = np.where(moved[:, :, 3:4] > 0, moved[:, :, :3] * 255 / np.maximum(moved[:, :, 3:4], 1e-3), 0)
    out = Image.fromarray(np.clip(moved, 0, 255).astype('uint8'))
    out.alpha_composite(Image.fromarray(np.clip(big, 0, 255).astype('uint8')))
    bb = out.getbbox()
    return out.crop(bb), x0 + bb[0], y0 - pad + bb[1]


def trimmed(sd, cover, erode=0):
    """["layer", X] -> X without what the same PSD's `cover` layer hides (through ["pose", ...] too)."""
    if sd[0] == 'layer':
        return ['layer_minus', sd[1], cover, erode]
    if sd[0] == 'pose':
        return ['pose', sd[1], trimmed(sd[2], cover, erode)]
    return sd


def split_shift(im, x0, y0, xs_, dl, dr):
    """Left / right leg of an image moved by dl / dr (whole connected pieces go with their side of xs_)."""
    A = np.asarray(im); c = int(round(xs_ - x0))
    left = np.broadcast_to(np.arange(A.shape[1])[None, :] < c, A.shape[:2]).copy()
    lab, nl = ndimage.label(A[:, :, 3] > 0)
    for k in range(1, nl + 1):
        m = lab == k; nlft = (left & m).sum()
        if min(nlft, m.sum() - nlft) < 0.3 * m.sum():
            left[m] = nlft * 2 > m.sum()
    L = Image.fromarray(np.where(left[:, :, None], A, 0).astype('uint8'))
    R = Image.fromarray(np.where(left[:, :, None], 0, A).astype('uint8'))
    lo = min(0, dl, dr); W = A.shape[1] + max(0, dl, dr) - lo
    F = Image.new('RGBA', (W, A.shape[0]), (0, 0, 0, 0))
    F.alpha_composite(L, (dl - lo, 0)); F.alpha_composite(R, (dr - lo, 0))
    fb = F.getbbox()
    return F.crop(fb), x0 + lo + fb[0], y0 + fb[1]


def fit_skin(name):
    if name not in by_name:
        by_name[name] = {'name': name, 'attachments': {}}; skins.append(by_name[name])
    return by_name[name]


for pname_, pose in cfg.get('poses', {}).items():
    built = {}
    _pose_outfits = pose['outfits']
    for series, po in pose['outfits'].items():
        s_, t_ = outfit_transform(po)
        print(f'pose {pname_} {series}: scale {s_:.3f} offset ({t_[0]:.1f}, {t_[1]:.1f})')
        for piece, slots in po['pieces'].items():
            for slot, sources in slots.items():
                if piece in pose.get('trim', {}):   # e.g. shoes: drop what the outfit's own skirt hides
                    sources = [trimmed(sd, *pose['trim'][piece]) for sd in sources]
                got = compose(po, sources, s_, t_, po.get('nudge', {}).get(piece, (0, 0)))
                if got is None:
                    continue
                im, x0, y0 = got
                fn = waist_shift(po, piece)
                if fn:
                    im, x0, y0 = row_shift(im, x0, y0, fn)
                for b in po.get('bend', []):
                    if b['piece'] == piece and b.get('slot', slot) == slot:
                        im, x0, y0 = col_bend(im, x0, y0, b)
                region = f'{series}__{slot}__{pname_}'
                im.save(f'{img_dir}/{region}.png')
                _placed[region] = [x0, y0]
                previews.setdefault(f'{series}~{pname_}', {})[slot] = (im, x0, y0)
                built.setdefault((series, piece), {})[slot] = region_att(slot_cfg[slot]['bone'], im, x0, y0, region)
                # pose "fit": {skirt series: {slot: [x_split, dx_left, dx_right]}}: like the standing "fit"
                # (into the same skin "<series>/<piece>@<skirt series>"), for this pose's attachment
                for fs, fslots in po.get('fit', {}).items():
                    if isinstance(fslots.get(slot), list):
                        F, fx0, fy0 = split_shift(im, x0, y0, *fslots[slot]); freg = f'{region}__fit_{fs}'
                        F.save(f'{img_dir}/{freg}.png'); _placed[freg] = [fx0, fy0]
                        fit_skin(f'{series}/{piece}@{fs}')['attachments'].setdefault(slot, {})[f'{slot}_{pname_}'] = \
                            region_att(slot_cfg[slot]['bone'], F, fx0, fy0, freg)
        # {"bottomwear": {"stand": region, "piece": "shoes"}}: a standing image kept for this pose (e.g.
        # straight trousers over a pose that stands on both feet, where that skirt's pose image lifts a leg)
        for fs, fslots in po.get('fit', {}).items():
            for slot, fv in fslots.items():
                if isinstance(fv, dict) and 'stand' in fv:
                    im = Image.open(f"{img_dir}/{fv['stand']}.png"); x0, y0 = _placed[fv['stand']]; reg = fv['stand']
                    if 'mirror_up' in fv:   # canvas row: above it the cloth below mirrored up (what a long top hid)
                        a = np.array(im); yc = fv['mirror_up'] - y0
                        for r in range(max(0, 2 * yc - a.shape[0] + 1), yc):
                            m = a[2 * yc - r]; keep = m[:, 3] > 0
                            a[r, keep, :3] = m[keep, :3]; a[r, :, 3] = np.where(keep, a[r, :, 3], 0)
                        im = Image.fromarray(a); reg = f"{fv['stand']}__{pname_}_fit_{fs}"
                        im.save(f'{img_dir}/{reg}.png'); _placed[reg] = [x0, y0]
                    x0 += fv.get('dx', 0); y0 += fv.get('dy', 0)   # onto this pose's waist
                    fit_skin(f"{series}/{fv.get('piece', 'shoes')}@{fs}")['attachments'].setdefault(slot, {})[f'{slot}_{pname_}'] = \
                        region_att(slot_cfg[slot]['bone'], im, x0, y0, reg)
    # only slots the pose images provide (headwear stays on the head as it is)
    piece_slots = sorted({sl for d in built.values() for sl in d})
    for series, o in cfg['outfits'].items():
        for piece in o['pieces']:
            src = built.get((series, piece)) or built.get((pose['fallback'], piece), {})
            sk = by_name[f'{series}/{piece}']
            for slot, att in src.items():
                sk['attachments'].setdefault(slot, {})[f'{slot}_{pname_}'] = att
    a = j['animations'].setdefault(pose['anim'], {}).setdefault('slots', {})
    on, off = pose['on'], pose['off']
    for slot in piece_slots:
        a.setdefault(slot, {})['attachment'] = [{'time': on, 'name': f'{slot}_{pname_}'}, {'time': off, 'name': slot}]
    for slot in pose.get('hide', []):
        sd = next(x for x in j['slots'] if x['name'] == slot)
        a.setdefault(slot, {})['attachment'] = [{'time': on, 'name': None}, {'time': off, 'name': sd.get('attachment')}]

json.dump(_placed, open(f'{img_dir}/_pose_placed.json', 'w'))
j['skins'] = skins
j['skins'][0]['attachments'] = datt

# keys for the config's extra bones: "bone_anims": {anim: {bone: {"rotate": [[t, v]], "scale": [[t, x, y]]}}}
for anim, bs in cfg.get('bone_anims', {}).items():
    a = j['animations'].setdefault(anim, {}).setdefault('bones', {})
    for bn, chans in bs.items():
        tl = a.setdefault(bn, {})
        for ch, keys in chans.items():
            tl[ch] = [{'time': k[0], 'value': k[1]} if ch == 'rotate' else {'time': k[0], 'x': k[1], 'y': k[2]} for k in keys]

# outfit slots hidden / shown during some animations: "slot_hide" / "slot_show": {anim: {slot: [t0, t1]}}
for key, on in (('slot_hide', False), ('slot_show', True)):
    for anim, sl in cfg.get(key, {}).items():
        a = j['animations'].setdefault(anim, {}).setdefault('slots', {})
        for sn, (t0, t1) in sl.items():
            keys = [{'time': t0, 'name': sn if on else None}, {'time': t1, 'name': None if on else sn}]
            if on and t0 > 0:
                keys.insert(0, {'time': 0, 'name': None})
            a.setdefault(sn, {})['attachment'] = keys

# body slots shown only in some animations: "show": {"attack": [t_on, t_off]}
for b in cfg.get('body_slots', []):
    for anim, (t0, t1) in b.get('show', {}).items():
        a = j['animations'].setdefault(anim, {})
        keys = ([{'time': 0, 'name': None}] if t0 > 0 else []) + [{'time': t0, 'name': b['name']}, {'time': t1, 'name': None}]
        a.setdefault('slots', {}).setdefault(b['name'], {})['attachment'] = keys

# body slots hidden during part of some animations: "hide": {"attack": [t_off, t_on]}
for b in cfg.get('body_slots', []):
    for anim, (t0, t1) in b.get('hide', {}).items():
        a = j['animations'].setdefault(anim, {})
        keys = ([{'time': 0, 'name': b['name']}] if t0 > 0 else []) + [{'time': t0, 'name': None}, {'time': t1, 'name': b['name']}]
        a.setdefault('slots', {}).setdefault(b['name'], {})['attachment'] = keys

# attack flash: keyed alpha on the flash slot
for b in cfg.get('body_slots', []):
    for anim, keys in b.get('alpha_keys', {}).items():
        a = j['animations'].setdefault(anim, {})
        a.setdefault('slots', {}).setdefault(b['name'], {})['attachment'] = [{'time': 0, 'name': b['name']}, {'time': keys[-1][0], 'name': None}]
        keys = ([[0, keys[0][1]]] if keys[0][0] > 0 else []) + keys   # hold the first alpha from t=0
        a['slots'][b['name']]['rgba'] = [{'time': tm, 'color': 'ffffff%02x' % round(al * 255)} for tm, al in keys]

json.dump(j, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
print('skins:', [sk['name'] for sk in j['skins']])

# ---------------------------------------------------------------- setup-pose previews (static, base canvas)
if preview_dir:
    os.makedirs(preview_dir, exist_ok=True)
    base_layers = psd_layers(cfg['base']['psd'])
    order_draw = [s['name'] for s in j['slots']]
    body = {}
    for n in order_draw:
        if n in base_layers and n not in slot_cfg:
            l = base_layers[n]
            body[n] = (l.composite().convert('RGBA'), l.bbox[0], l.bbox[1])
    for b in cfg.get('body_slots', []):
        if not b.get('hidden'):
            body[b['name']] = (Image.open(f"{img_dir}/{b['name']}.png"), *compose(base_ident, body_srcs(b), 1.0, (0, 0), tuple(b.get('nudge', (0, 0))))[1:])
    piece_of = {s['name']: s['piece'] for s in cfg['slots']}
    piece_of.update({n + sp['suffix']: piece_of[n] for sp in cfg.get('splits', []) for n in sp['slots']})

    def render(choice):
        c = Image.new('RGBA', (N, N), (70, 70, 80, 255))
        for n in order_draw:
            if n in body:
                im, x0, y0 = body[n]
            else:
                p = piece_of.get(n)
                got = previews.get(choice.get(p, 'plain'), {}).get(n) if p else None
                if not got:
                    continue
                im, x0, y0 = got
            c.alpha_composite(im, (x0, y0)) if x0 >= 0 and y0 >= 0 else c.paste(im, (x0, y0), im)
        return c

    pieces = ['headwear', 'top', 'skirt', 'shoes']
    sheets = [render({})]
    for series in cfg['outfits']:
        if series == 'plain':
            continue
        sheets.append(render({p: series for p in pieces}))
        for p in pieces:
            sheets.append(render({p: series}))
    crop = [im.crop((N // 4, 0, N * 3 // 4, N)) for im in sheets]
    sheet = Image.new('RGBA', (len(crop) * N // 2, N))
    for i, im in enumerate(crop):
        sheet.paste(im, (i * N // 2, 0))
    sheet.save(f'{preview_dir}/skins_preview.png')
    print('preview', f'{preview_dir}/skins_preview.png')
