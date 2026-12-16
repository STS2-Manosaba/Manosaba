"""Map multiplayer team-trial deltas (mp_card_values.json) onto the single-player quality scale
(card_sim_values.json, ~1 = average) per character: z-score within the character, rescaled by the
character's single-player spread. Cards with no single-player value (multiplayer-only) use the
character's single-player mean/sd. Writes output/mp_card_quality.json."""
import json, statistics as st, sys
SFX = sys.argv[sys.argv.index("--suffix") + 1] if "--suffix" in sys.argv else ""   # e.g. _4p
m = json.load(open('output/mp_card_values' + SFX + '.json', encoding='utf-8'))
s = json.load(open('output/card_sim_values.json', encoding='utf-8'))
out = {}
for ch, d in m.items():
    sv = [v for v in s.get(ch, {}).values() if isinstance(v, (int, float))]
    smu, ssd = (st.mean(sv), st.pstdev(sv)) if len(sv) > 2 else (1.0, 0.3)
    mv = list(d.values()); mmu, msd = st.mean(mv), max(1e-6, st.pstdev(mv))
    out[ch] = {k: round(smu + (v - mmu) / msd * ssd, 4) for k, v in d.items()}
json.dump(out, open('output/mp_card_quality' + SFX + '.json', 'w', encoding='utf-8'), indent=1, ensure_ascii=False)
print(sum(len(v) for v in out.values()), 'entries')

# per-teammate quality, shrunk toward the card's overall value: est = all + n/(n+K) * (mate - all)
K = 200
mp_path = 'output/mp_card_mates' + SFX + '.json'
import os
if os.path.exists(mp_path):
    mates = json.load(open(mp_path, encoding='utf-8'))
    mout = {}
    for ch, d in mates.items():
        sv = [v for v in s.get(ch, {}).values() if isinstance(v, (int, float))]
        smu, ssd = (st.mean(sv), st.pstdev(sv)) if len(sv) > 2 else (1.0, 0.3)
        mv = list(m[ch].values()); mmu, msd = st.mean(mv), max(1e-6, st.pstdev(mv))
        mout[ch] = {}
        for card, per in d.items():
            allv = m[ch][card]
            mout[ch][card] = {mate: round(smu + ((allv + n / (n + K) * (mean - allv)) - mmu) / msd * ssd, 4) for mate, (mean, n) in per.items()}
    json.dump(mout, open('output/mp_card_quality_mates' + SFX + '.json', 'w', encoding='utf-8'), indent=1, ensure_ascii=False)
    print('mates', sum(len(v) for v in mout.values()))
