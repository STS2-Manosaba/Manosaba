# Build Coco's skeleton-only animations (idle / attack / hurt / cast / power / die) into a .rigby via rig.mjs batch_edit.
# Coco has no pose-swap images: outfits are mixed per piece with Spine skins, so every frame must stay on the rig.
# usage: python coco_anims.py <work_dir> <file.rigby>
import sys, json, subprocess, os

work, rig = sys.argv[1:3]
here = os.path.dirname(os.path.abspath(__file__))
ops = []
E = 'easeInOut'


def anim(name):
    ops.append({'op': 'add_animation', 'name': name})


def key(a, bone, ch, t, curve=E, **v):
    op = {'op': 'set_bone_key', 'animation': a, 'bone': bone, 'channel': ch, 'time': t, 'curve': curve}
    op.update(v)
    ops.append(op)


def track(a, bone, ch, frames, curve=E):
    """frames: [(t, value)] for rotate, [(t, x, y)] for translate/scale."""
    for f in frames:
        if ch == 'rotate':
            key(a, bone, ch, f[0], curve, value=f[1])
        else:
            key(a, bone, ch, f[0], curve, x=f[1], y=f[2])


# idle: 2 s loop, gentle breathing; the phone hand bobs a little
anim('idle')
track('idle', 'hip', 'translate', [(0, 0, 0), (1, 0, -3), (2, 0, 0)])
track('idle', 'chest', 'rotate', [(0, 0), (1, 1.2), (2, 0)])
track('idle', 'head', 'rotate', [(0, 0), (1, -1.5), (2, 0)])
track('idle', 'hair', 'rotate', [(0, 0), (1, 2), (2, 0)])
track('idle', 'ik_hand_l', 'translate', [(0, 0, 0), (1, 2, -4), (2, 0, 0)])

# attack: selfie. At 0.16 s add_skins.py swaps every outfit piece to its "selfie" pose image (phone held
# high, V sign by the cheek, one leg kicked back; skins.json "poses"), so the bones stay near the setup
# pose while it is shown: only a crouch before the swap, a small hop, and a settle after the swap back.
anim('attack')
T = [0, 0.14, 0.24, 0.36, 1.0, 1.1, 1.18, 1.4]
track('attack', 'root', 'translate', [(T[0], 0, 0), (T[1], 0, -10), (T[2], 6, 12), (T[3], 6, 2), (T[4], 6, 4), (T[5], 6, 0), (T[6], 2, -6), (T[7], 0, 0)])
track('attack', 'head', 'rotate', [(T[0], 0), (T[1], 2), (T[3], 0), (T[5], 0), (T[7], 0)])
track('attack', 'hair', 'rotate', [(T[0], 0), (T[1], -3), (T[2], 4), (T[3], 0), (T[6], -3), (T[7], 0)])

# power (PowerUp / Cast): steady both-hands shot toward the enemy, hold, flash (keyed in add_skins.py)
anim('power')
T = [0, 0.25, 0.42, 0.95, 1.3]
track('power', 'root', 'translate', [(T[0], 0, 0), (T[1], -8, 0), (T[2], 35, 0), (T[3], 32, 0), (T[4], 0, 0)])
# lean with the chest only: bottomwear / legclip ride on hip but the legs on root, so rotating hip slides the cuffs over the legs
track('power', 'chest', 'rotate', [(T[0], 0), (T[1], 7), (T[2], -12), (T[3], -10), (T[4], 0)])
track('power', 'head', 'rotate', [(T[0], 0), (T[1], 1), (T[2], -2), (T[3], -2), (T[4], 0)])
track('power', 'hair', 'rotate', [(T[0], 0), (T[1], -2), (T[2], 4), (T[3], 3), (T[4], 0)])
track('power', 'ik_hand_l', 'translate', [(T[0], 0, 0), (T[1], -12, 15), (T[2], 70, 5), (T[3], 66, 5), (T[4], 0, 0)])

# hurt: knocked back to the left
anim('hurt')
T = [0, 0.08, 0.45]
track('hurt', 'root', 'translate', [(T[0], 0, 0), (T[1], -20, 0), (T[2], 0, 0)])
track('hurt', 'chest', 'rotate', [(T[0], 0), (T[1], 6), (T[2], 0)])
track('hurt', 'head', 'rotate', [(T[0], 0), (T[1], 9), (T[2], 0)])
track('hurt', 'hair', 'rotate', [(T[0], 0), (T[1], -7), (T[2], 0)])
track('hurt', 'ik_hand_l', 'translate', [(T[0], 0, 0), (T[1], -12, 10), (T[2], 0, 0)])

# cast: hop up and lift the phone high, like posting to the timeline
anim('cast')
T = [0, 0.14, 0.3, 0.48, 0.62]
track('cast', 'root', 'translate', [(T[0], 0, 0), (T[1], 0, -6), (T[2], 0, 14), (T[3], 0, 4), (T[4], 0, 0)])
track('cast', 'chest', 'rotate', [(T[0], 0), (T[1], -2), (T[2], 4), (T[3], 2), (T[4], 0)])
track('cast', 'head', 'rotate', [(T[0], 0), (T[1], -2), (T[2], 6), (T[3], 3), (T[4], 0)])
track('cast', 'hair', 'rotate', [(T[0], 0), (T[1], 2), (T[2], -5), (T[3], -2), (T[4], 0)])
track('cast', 'ik_hand_l', 'translate', [(T[0], 0, 0), (T[1], 0, -8), (T[2], 10, 40), (T[3], 6, 30), (T[4], 0, 0)])

# die: knees buckle and she slumps forward; at DIE_SWAP add_down.py swaps the body to the kneeling image
# (coco/down.png, default outfit for every mix and for majoka)
anim('die')
T = [0, 0.1, 0.2]
track('die', 'hip', 'translate', [(T[0], 0, 0), (T[1], 0, -18), (T[2], 0, -40)], curve='easeIn')
track('die', 'chest', 'rotate', [(T[0], 0), (T[1], -6), (T[2], -14)])
track('die', 'head', 'rotate', [(T[0], 0), (T[1], -10), (T[2], -20)])
track('die', 'hair', 'rotate', [(T[0], 0), (T[1], 3), (T[2], 6)])
track('die', 'ik_hand_l', 'translate', [(T[0], 0, 0), (T[1], -20, -40), (T[2], -30, -90)])

env = dict(os.environ, RIGBY_WORK=work)
# start every animation from scratch so removed keys do not linger
for name in [o['name'] for o in ops if o['op'] == 'add_animation']:
    subprocess.run(['node', os.path.join(here, 'rig.mjs'), 'delete_animation', json.dumps({'path': rig, 'animation': name})],
                   env=env, capture_output=True, text=True)
args = json.dumps({'path': rig, 'operations': ops})
r = subprocess.run(['node', os.path.join(here, 'rig.mjs'), 'batch_edit', args], env=env, capture_output=True, text=True)
print(r.stdout[-600:])
sys.exit(r.returncode)
