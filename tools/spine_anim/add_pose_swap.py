# Add a whole-body pose swap (Ironclad-style attack art) to a Spine 4.2 JSON exported by Rigby2D.
# usage: python add_pose_swap.py <in.json> <pose.psd> <out.json> <img_out_dir> <anim> <t_in> <t_out> [hat.png base.psd]
import sys, json, os
from psd_tools import PSDImage
src, psd_path, dst, img_dir, anim, t_in, t_out = sys.argv[1:8]
t_in, t_out = float(t_in), float(t_out)
j = json.load(open(src, encoding='utf-8'))
psd = PSDImage.open(psd_path); W, H = psd.size
layers = [l for l in psd.descendants() if not l.is_group() and l.bbox[2] > l.bbox[0]]
ground = max(l.bbox[3] for l in layers)
BASE_GROUND = float(os.environ.get('POSE_GROUND', '13'))   # base rig's ground line (y up)
POSE_SCALE = float(os.environ.get('POSE_SCALE', '1'))      # match the pose's size to the base rig
dy = -(768 - ground) + BASE_GROUND / POSE_SCALE
def world(px, py): return px - W / 2, (H - py) + dy

HEAD = {'back hair','face','front hair','headwear','ears-l','ears-r','nose','mouth','eyebrow-l','eyebrow-r',
        'eyewhite-l','eyewhite-r','irides-l','irides-r','eyelash-l','eyelash-r'}
ARM_LAYER = os.environ.get('POSE_ARM', 'handwear-l')   # the extended arm's layer (side varies per pose art)
ARM = {ARM_LAYER, 'objects'}   # See-through splits fists / held props (e.g. a fan) off as 'objects'
neck = next(l for l in layers if l.name == 'neck').bbox
arm = next(l for l in layers if l.name == ARM_LAYER).bbox
pivots = {'pose': (0.0, 0.0),
          'pose_head': world((neck[0] + neck[2]) / 2, neck[1] + 8),
          'pose_arm': world(arm[0] + 30, (arm[1] + arm[3]) / 2)}
j['bones'] += [{'name': 'pose', 'parent': 'root', 'scaleX': POSE_SCALE, 'scaleY': POSE_SCALE},
               {'name': 'pose_head', 'parent': 'pose', 'x': round(pivots['pose_head'][0], 2), 'y': round(pivots['pose_head'][1], 2)},
               {'name': 'pose_arm', 'parent': 'pose', 'x': round(pivots['pose_arm'][0], 2), 'y': round(pivots['pose_arm'][1], 2)}]
os.makedirs(img_dir, exist_ok=True)
base_slots = [(s['name'], s.get('attachment')) for s in j['slots']]
skin = j['skins'][0]['attachments']
HAT = sys.argv[8] if len(sys.argv) > 9 else None
if HAT: layers = [l for l in layers if l.name != 'headwear']   # the shared hat carries the ornament
for l in layers:                       # psd order = bottom-most first = draw order
    name = 'pose_' + l.name
    bone = 'pose_head' if l.name in HEAD else 'pose_arm' if l.name in ARM else 'pose'
    cx, cy = world((l.bbox[0] + l.bbox[2]) / 2, (l.bbox[1] + l.bbox[3]) / 2)
    bx, by = pivots[bone] if bone != 'pose' else (0.0, 0.0)
    l.composite().save(f'{img_dir}/{name}.png')
    j['slots'].append({'name': name, 'bone': bone})
    skin[name] = {name: {'x': round(cx - bx, 2), 'y': round(cy - by, 2), 'width': l.width, 'height': l.height}}
pose_names = ['pose_' + l.name for l in layers]
if HAT:
    from PIL import Image
    base = PSDImage.open(sys.argv[9])
    fh = lambda p: next(l for l in p.descendants() if l.name == 'front hair').bbox
    b, q = fh(base), fh(psd)
    k = ((q[2] - q[0]) / (b[2] - b[0]) + (q[3] - q[1]) / (b[3] - b[1])) / 2   # head scale between poses
    hat = Image.open(HAT); hx0, hy0 = map(int, os.environ.get('HAT_XY', '325,8').split(','))   # hat position in base psd
    # map hat centre from base head (front-hair box) into pose head
    bcx, bcy = hx0 + hat.width / 2, hy0 + hat.height / 2
    px = q[0] + (bcx - b[0]) * (q[2] - q[0]) / (b[2] - b[0])
    py = q[1] + (bcy - b[1]) * (q[3] - q[1]) / (b[3] - b[1])
    cx, cy = world(px, py); bx, by = pivots['pose_head']
    shutil_src = HAT
    import shutil; shutil.copy(HAT, f'{img_dir}/pose_hat.png')
    j['slots'].append({'name': 'pose_hat', 'bone': 'pose_head'})
    skin['pose_hat'] = {'pose_hat': {'x': round(cx - bx, 2), 'y': round(cy - by, 2), 'scaleX': round(k, 3), 'scaleY': round(k, 3), 'width': hat.width, 'height': hat.height}}
    pose_names.append('pose_hat')
a = j['animations'][anim]
slots_tl = a.setdefault('slots', {})
for name, att in base_slots:
    if att: slots_tl.setdefault(name, {})['attachment'] = [{'time': t_in, 'name': None}, {'time': t_out, 'name': att}]
for name in pose_names:
    slots_tl[name] = {'attachment': [{'time': t_in, 'name': name}, {'time': t_out, 'name': None}]}
bt = a.setdefault('bones', {})
# snap-in: pose starts slightly back, pops forward; arm extends; head whips
def ease2(t0, v0, t1, v1, y0, y1):
    # Spine bezier for a 2-channel timeline (translate/scale): 4 numbers per channel = 8 numbers
    a, b = t0 + (t1 - t0) * 0.25, t0 + (t1 - t0) * 0.5
    return [a, v0, b, v1, a, y0, b, y1]
bt['pose'] = {'translate': [{'time': t_in, 'x': -28, 'curve': ease2(t_in, -28, t_in + 0.05, 18, 0, 0)},
                            {'time': t_in + 0.05, 'x': 18}, {'time': t_out, 'x': 8}]}
bt['pose_arm'] = {'scale': [{'time': t_in, 'x': 0.82, 'curve': ease2(t_in, 0.82, t_in + 0.04, 1.1, 1, 1)},
                            {'time': t_in + 0.04, 'x': 1.1}, {'time': t_in + 0.1, 'x': 1.0}]}
bt['pose_head'] = {'rotate': [{'time': t_in, 'value': 6}, {'time': t_in + 0.06, 'value': -3}, {'time': t_out, 'value': 0}]}
# Guard: the native spine-godot parser crashes on short curve arrays.
CH = {'rotate': 1, 'translate': 2, 'scale': 2, 'shear': 2, 'translatex': 1, 'translatey': 1}
for an in j['animations'].values():
    for bone, tls in an.get('bones', {}).items():
        for kind, keys in tls.items():
            for k in keys:
                c = k.get('curve')
                if isinstance(c, list) and len(c) != 4 * CH.get(kind, 1):
                    raise SystemExit(f'bad curve length {len(c)} on {bone}.{kind}')
json.dump(j, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
print('pose layers', len(layers), 'dy', dy, 'pivots', {k: tuple(round(v, 1) for v in p) for k, p in pivots.items()})
