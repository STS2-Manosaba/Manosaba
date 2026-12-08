"""Map multiplayer team-trial deltas (mp_card_values.json) onto the single-player quality scale
(card_sim_values.json, ~1 = average) per character: z-score within the character, rescaled by the
character's single-player spread. Cards with no single-player value (multiplayer-only) use the
character's single-player mean/sd. Writes output/mp_card_quality.json."""
import json, statistics as st
m = json.load(open('output/mp_card_values.json', encoding='utf-8'))
s = json.load(open('output/card_sim_values.json', encoding='utf-8'))
out = {}
for ch, d in m.items():
    sv = [v for v in s.get(ch, {}).values() if isinstance(v, (int, float))]
    smu, ssd = (st.mean(sv), st.pstdev(sv)) if len(sv) > 2 else (1.0, 0.3)
    mv = list(d.values()); mmu, msd = st.mean(mv), max(1e-6, st.pstdev(mv))
    out[ch] = {k: round(smu + (v - mmu) / msd * ssd, 4) for k, v in d.items()}
json.dump(out, open('output/mp_card_quality.json', 'w', encoding='utf-8'), indent=1, ensure_ascii=False)
print(sum(len(v) for v in out.values()), 'entries')
