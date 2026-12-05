#!/usr/bin/env bash
# Rebuild Sherry's Spine assets (normal + majoka) into Manosaba/Manosaba/animations/tachibana_sherry.
# Needs: node + a Rigby2D checkout (RIGBY2D_DIR), python with pillow, psd-tools, scipy, numpy.
# Sources live in ./sherry (Rigby2D work files, See-through PSDs, recovered parts). See README.md.
set -e
T="$(cd "$(dirname "$0")" && pwd)"; cd "$T"
W="$T/sherry"; O="$W/out"                      # O = intermediate output (gitignored)
D="$T/../../Manosaba/Manosaba/animations/tachibana_sherry"
mkdir -p "$O" "$D"
conv() { node rig.mjs convert_project "{\"input\":\"$1\",\"output\":\"out/$2\",\"version\":\"4.2\",\"overwrite\":true}" >/dev/null; }

# --- normal: rig -> hat -> punch pose swap -> downed swap -> death tint
conv sherry.rigby sherry.json
python add_hat.py "$O/sherry.json" "$O/sherry_hat.json" "$W/hat_full.png" 325 8 11.288 609.91 90 >/dev/null
rm -rf "$O/pose_img"
python add_pose_swap.py "$O/sherry_hat.json" "$W/seethrough_punch.psd" "$O/sherry_swap.json" "$O/pose_img" attack 0.21 0.42 \
    "$W/hat_full.png" "$W/seethrough_output.psd" >/dev/null
cp "$W/hat_full.png" "$O/pose_img/hat.png"
python add_down.py "$O/sherry_swap.json" "$O/sherry_swap.json" "$W/down.png" 23 280 0.4 >/dev/null
cp "$W/down.png" "$O/pose_img/down.png"
python add_die_tint.py "$O/sherry_swap.json" "$O/sherry_swap.json" >/dev/null
rm -f "$D/tachibana_sherry.spine-json"
python pack_atlas.py "$W/sherry.rigby" "$O/sherry_swap.json" "$D" tachibana_sherry "$O/pose_img"
mv -f "$D/tachibana_sherry.json" "$D/tachibana_sherry.spine-json"

# --- majoka: rig -> hat + shoe -> punch pose swap -> downed swap (shares the normal image) -> death tint
conv sherry_m.rigby sherry_m.json
python add_part.py "$O/sherry_m.json" "$O/sherry_m_parts.json" hat "$W/m_hat.png" 332 12 head 9.7 635.3 90 >/dev/null
python add_part.py "$O/sherry_m_parts.json" "$O/sherry_m_parts.json" shoe "$W/m_shoe.png" 181 629 root 0 0 0 >/dev/null
rm -rf "$O/m_pose_img"
POSE_GROUND=6 POSE_SCALE=1.086 HAT_XY=332,12 python add_pose_swap.py "$O/sherry_m_parts.json" "$W/seethrough_punch_2M.psd" \
    "$O/sherry_m_swap.json" "$O/m_pose_img" attack 0.21 0.42 "$W/m_hat.png" "$W/seethrough_output_2M.psd" >/dev/null
cp "$W/m_hat.png" "$O/m_pose_img/hat.png"; cp "$W/m_shoe.png" "$O/m_pose_img/shoe.png"
python add_down.py "$O/sherry_m_swap.json" "$O/sherry_m_swap.json" "$W/down.png" 23 280 0.4 6 >/dev/null
cp "$W/down.png" "$O/m_pose_img/down.png"
python add_die_tint.py "$O/sherry_m_swap.json" "$O/sherry_m_swap.json" >/dev/null
rm -f "$D/tachibana_sherry_majoka.spine-json"
python pack_atlas.py "$W/sherry_m.rigby" "$O/sherry_m_swap.json" "$D" tachibana_sherry_majoka "$O/m_pose_img"
mv -f "$D/tachibana_sherry_majoka.json" "$D/tachibana_sherry_majoka.spine-json"

# --- validate both skeletons with Rigby2D (catches malformed timelines before the game's native parser does)
for f in sherry_swap sherry_m_swap; do
  node rig.mjs validate_project "{\"path\":\"out/$f.json\"}" | python -c "
import sys, json
r = json.loads(json.load(sys.stdin)['content'][0]['text'])
errs = [e for e in r['errors'] if 'image' not in str(e).lower()]
print('$f', 'valid' if not errs else errs)
sys.exit(1 if errs else 0)"
done
ls "$D"
