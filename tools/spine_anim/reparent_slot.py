"""Move a region slot of a .rigby work file to a child bone of its current bone, keeping it in place.

usage: python reparent_slot.py <file.rigby> <slot> <child_bone>

AutoRig attaches unidentified layers (e.g. a hand holding a prop in front of the chest) to the
nearest bone, which may be the hip; this rebinds it to e.g. the chest so it follows the torso.
Only direct parent -> child moves of region attachments are supported.
"""
import sys, json, math, zipfile, shutil, os

path, slot_name, child_name = sys.argv[1:4]
z = zipfile.ZipFile(path)
files = {n: z.read(n) for n in z.namelist()}
z.close()
j = json.loads(files['project.json'])
bones = j['bones']
ci = next(i for i, b in enumerate(bones) if b['name'] == child_name)
slot = next(s for s in j['slots'] if s['name'] == slot_name)
child = bones[ci]
if child.get('parent') != slot['bone']:
    raise SystemExit(f'{child_name} is not a child of the slot bone {bones[slot["bone"]]["name"]}')
sx, sy = child.get('scaleX', 1), child.get('scaleY', 1)
if abs(sx - 1) > 1e-6 or abs(sy - 1) > 1e-6:
    raise SystemExit('child bone is scaled; not supported')
r = math.radians(child['rotation'])
c, s = math.cos(-r), math.sin(-r)
for a in slot['attachments']:
    if a.get('type', 'region') != 'region':
        raise SystemExit('only region attachments are supported')
    dx, dy = a['x'] - child['x'], a['y'] - child['y']
    a['x'], a['y'] = dx * c - dy * s, dx * s + dy * c
    a['rotation'] = a.get('rotation', 0) - child['rotation']
slot['bone'] = ci
files['project.json'] = json.dumps(j, ensure_ascii=False, indent=2).encode('utf-8')
tmp = path + '.tmp'
with zipfile.ZipFile(tmp, 'w', zipfile.ZIP_DEFLATED) as out:
    for n, data in files.items():
        out.writestr(n, data)
shutil.move(tmp, path)
print(f'{slot_name} -> {child_name}')
