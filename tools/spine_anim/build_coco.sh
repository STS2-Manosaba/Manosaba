#!/usr/bin/env bash
# Rebuild Coco's Spine assets into Manosaba/Manosaba/animations/sawatari_coco.
# Coco mixes outfit pieces at runtime: each piece of each series is a skin "<series>/<piece>" built by
# add_skins.py from coco/skins.json (normal) and coco/skins_m.json (majoka). No pose-swap images.
# Needs: node + a Rigby2D checkout (RIGBY2D_DIR), python with pillow, psd-tools, scipy, numpy.
set -e
T="$(cd "$(dirname "$0")" && pwd)"; cd "$T"
W="$T/coco"; O="$W/out"
D="$T/../../Manosaba/Manosaba/animations/sawatari_coco"
mkdir -p "$O" "$D"
export RIGBY_WORK="$W"

# Kneeling "die" image (default outfit, shared by every mix and by majoka): cut out at 270 px wide,
# centred on the body (PSD x 367) with its bottom on the ground line of each rig.


python cutout_white.py "$W/down.png" "$W/parts/down.png" 270 >/dev/null
DOWN_X0=$((367 - 135)); DOWN_T=0.2

build() {   # <rig name> <skins config> <output base name> <ground y>
  local rig="$1" cfg="$2" name="$3" ground="$4"
  node rig.mjs convert_project "{\"input\":\"$rig.rigby\",\"output\":\"out/$rig.json\",\"version\":\"4.2\",\"overwrite\":true}" >/dev/null
  rm -rf "$O/${rig}_img"
  python add_skins.py "$W/$cfg" "$O/$rig.json" "$O/${rig}_skins.json" "$O/${rig}_img"
  python add_down.py "$O/${rig}_skins.json" "$O/${rig}_skins.json" "$W/parts/down.png" $DOWN_X0 0 $DOWN_T "$ground" 0 >/dev/null
  cp "$W/parts/down.png" "$O/${rig}_img/down.png"
  python add_die_tint.py "$O/${rig}_skins.json" "$O/${rig}_skins.json" >/dev/null
  node rig.mjs validate_project "{\"path\":\"out/${rig}_skins.json\"}" | python -c "
import sys, json
r = json.loads(json.load(sys.stdin)['content'][0]['text'])
errs = [e for e in r['errors'] if 'image' not in str(e).lower()]
print('$rig', 'valid' if not errs else errs)
sys.exit(1 if errs else 0)"
  rm -f "$D/$name.spine-json"
  PACK_USED_ONLY=1 python pack_atlas.py "$W/$rig.rigby" "$O/${rig}_skins.json" "$D" "$name" "$O/${rig}_img"
  mv -f "$D/$name.json" "$D/$name.spine-json"
}

build coco skins.json sawatari_coco 56
if [ -f "$W/coco_m.rigby" ] && [ -f "$W/skins_m.json" ]; then
  build coco_m skins_m.json sawatari_coco_majoka 15
fi
ls -la "$D"
