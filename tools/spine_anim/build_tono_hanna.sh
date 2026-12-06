#!/usr/bin/env bash
# Rebuild Hanna's Spine assets (normal + majoka) into Manosaba/Manosaba/animations/tono_hanna.
# Needs: node + a Rigby2D checkout (RIGBY2D_DIR), python with pillow, psd-tools, scipy, numpy.
# Sources live in ./tono_hanna. See README.md.
#
# Regenerating the work files from the See-through PSDs (only when the art changes):
#   python clean_psd.py tono_hanna/seethrough_output.psd tono_hanna/clean.psd 5        (same for _2M, punch, punch_2M)
#   RIGBY_WORK=tono_hanna node rig.mjs autorig '{"psd_file":"clean.psd","output":"hanna.rigby","overwrite":true,"roles":{...}}'
#     roles: legwear/footwear none, topwear torso, bottomwear pelvis, handwear-* extra, eyes eye/pupil, headwear head
#   python cutout_white.py tono_hanna/down.webp tono_hanna/down.png 720   (AI downed image, white bg)
#   python reparent_slot.py tono_hanna/hanna.rigby handwear-l chest     (hanna_m.rigby: handwear-r)
#   RIGBY_WORK=tono_hanna python tono_hanna/make_anims.py hanna.rigby   (and hanna_m.rigby)
set -e
T="$(cd "$(dirname "$0")" && pwd)"; cd "$T"
W="$T/tono_hanna"; O="$W/out"                  # O = intermediate output (gitignored)
D="$T/../../Manosaba/Manosaba/animations/tono_hanna"
export RIGBY_WORK="$W"
mkdir -p "$O" "$D"
conv() { node rig.mjs convert_project "{\"input\":\"$1\",\"output\":\"out/$2\",\"version\":\"4.2\",\"overwrite\":true}" >/dev/null; }
GROUND=18                                       # base PSD feet at py=750 -> y = 768 - 750

# build <rigby> <stem> <punch.psd> <arm layer> <pose scale> <output id>
build() {
  local rig=$1 stem=$2 punch=$3 arm=$4 scale=$5 id=$6
  conv "$rig" "$stem.json"
  rm -rf "$O/${stem}_img"
  POSE_GROUND=$GROUND POSE_SCALE=$scale POSE_ARM=$arm python add_pose_swap.py "$O/$stem.json" "$W/$punch" \
      "$O/${stem}_swap.json" "$O/${stem}_img" attack 0.21 0.42 >/dev/null
  if [ -f "$W/down.png" ]; then
    python add_down.py "$O/${stem}_swap.json" "$O/${stem}_swap.json" "$W/down.png" 44 280 0.4 $GROUND >/dev/null
    cp "$W/down.png" "$O/${stem}_img/down.png"
  else
    echo "note: $W/down.png missing, die has no downed swap"
  fi
  python add_die_tint.py "$O/${stem}_swap.json" "$O/${stem}_swap.json" >/dev/null
  rm -f "$D/$id.spine-json"
  python pack_atlas.py "$W/$rig" "$O/${stem}_swap.json" "$D" "$id" "$O/${stem}_img"
  mv -f "$D/$id.json" "$D/$id.spine-json"
}

build hanna.rigby hanna clean_punch.psd handwear-r 0.93 tono_hanna
build hanna_m.rigby hanna_m clean_punch_2M.psd handwear-l 0.90 tono_hanna_majoka

# validate both skeletons with Rigby2D (catches malformed timelines before the game's native parser does)
for f in hanna_swap hanna_m_swap; do
  node rig.mjs validate_project "{\"path\":\"out/$f.json\"}" | python -c "
import sys, json
r = json.loads(json.load(sys.stdin)['content'][0]['text'])
errs = [e for e in r['errors'] if 'image' not in str(e).lower()]
print('$f', 'valid' if not errs else errs)
sys.exit(1 if errs else 0)"
done
ls "$D"
