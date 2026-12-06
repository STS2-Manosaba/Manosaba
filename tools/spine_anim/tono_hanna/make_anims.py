"""Write Hanna's idle/attack/hurt/cast/die into a .rigby via Rigby2D batch_edit.

usage: python make_anims.py <file.rigby>   (run from tools/spine_anim; RIGBY_WORK = this folder)

Timing follows Sherry's animations. Hanna is a side-view character with no arm layers (both
hands hold her fan in front of her chest), so motion lives in root/hip/chest/head/hair; the
attack reads through the fan-sweep pose swap added later by add_pose_swap.py. Her twin tails
are long, so hair swings are about half of Sherry's; the attack lunge is shorter (a fan sweep,
not a punch).
"""
import sys, json, subprocess, os

rig = sys.argv[1]
ops = []

def anim(name, dur):
    ops.append({'op': 'add_animation', 'name': name, 'duration': dur})

def keys(a, bone, channel, frames, curve='easeInOut'):
    """frames: list of (time, value) for rotate, (time, x, y) for translate/scale."""
    for i, f in enumerate(frames):
        k = {'op': 'set_bone_key', 'animation': a, 'bone': bone, 'channel': channel, 'time': f[0]}
        if channel == 'rotate':
            k['value'] = f[1]
        else:
            k['x'], k['y'] = f[1], f[2]
        k['curve'] = curve if i < len(frames) - 1 else 'linear'
        ops.append(k)

# idle: slow breathing bob, gentle hair sway (loops: last key equals first)
anim('idle', 2.0)
keys('idle', 'hip', 'translate', [(0, 0, 0), (1, 0, -4), (2, 0, 0)])
keys('idle', 'chest', 'rotate', [(0, 0), (1, 1.2), (2, 0)])
keys('idle', 'head', 'rotate', [(0, 0), (1, -1.5), (2, 0)])
keys('idle', 'hair', 'rotate', [(0, 0), (1, 0.8), (2, 0)])

# attack: wind back, sweep forward (pose swap 0.21-0.42 shows the fan sweep), settle
T = [0, 0.18, 0.24, 0.38, 0.75]
anim('attack', 0.75)
keys('attack', 'root', 'translate', list(zip(T, [0, -18, 55, 50, 0], [0] * 5)))
keys('attack', 'hip', 'rotate', list(zip(T, [0, 4, -6, -5, 0])))
keys('attack', 'chest', 'rotate', list(zip(T, [0, 3, -4, -3, 0])))
keys('attack', 'head', 'rotate', list(zip(T, [0, 4, -5, -4, 0])))
keys('attack', 'hair', 'rotate', list(zip(T, [0, -2, 2, 6, 0])))

# hurt: knocked back, head snaps, hair whips
T = [0, 0.08, 0.45]
anim('hurt', 0.45)
keys('hurt', 'hip', 'rotate', list(zip(T, [0, 5, 0])), 'easeOut')
keys('hurt', 'hip', 'translate', list(zip(T, [0, -20, 0], [0, 0, 0])), 'easeOut')
keys('hurt', 'head', 'rotate', list(zip(T, [0, 8, 0])), 'easeOut')
keys('hurt', 'hair', 'rotate', list(zip(T, [0, -5, 0])), 'easeOut')

# cast: crouch then rise with head lifted (power / skill cards)
T = [0, 0.14, 0.3, 0.48, 0.62]
anim('cast', 0.62)
keys('cast', 'root', 'translate', list(zip(T, [0] * 5, [0, -8, 22, 18, 0])))
keys('cast', 'hip', 'rotate', list(zip(T, [0, 2, 5, 4, 0])))
keys('cast', 'chest', 'rotate', list(zip(T, [0, 2, 5, 4, 0])))
keys('cast', 'head', 'rotate', list(zip(T, [0, 4, -8, -7, 0])))
keys('cast', 'hair', 'rotate', list(zip(T, [0, -2, 4, 6, 0])))

# die: stagger back and sink; the downed image swap (add_down.py) takes over at the end
T = [0, 0.12, 0.55, 0.75, 1.2]
anim('die', 1.2)
keys('die', 'hip', 'rotate', list(zip(T, [0, 6, 9, 10, 10])))
keys('die', 'hip', 'translate', list(zip(T, [0, -14, -18, -20, -20], [0, 2, -50, -58, -58])))
keys('die', 'chest', 'rotate', list(zip(T, [0, 3, 6, 7, 7])))
keys('die', 'head', 'rotate', list(zip(T, [0, 8, -16, -22, -22])))
keys('die', 'hair', 'rotate', list(zip(T, [0, -3, 4, 6, 5])))

args = json.dumps({'path': rig, 'operations': ops})
here = os.path.dirname(os.path.abspath(__file__))
r = subprocess.run(['node', os.path.join(here, '..', 'rig.mjs'), 'batch_edit', args],
                   capture_output=True, text=True, encoding='utf-8')
out = json.loads(r.stdout)
if out.get('isError') or r.returncode:
    raise SystemExit(out)
print(rig, len(ops), 'ops ok')
