"""4-player team list for mp_quads.ps1: balanced blocks (each block = every mod character 4 times, shuffled into
13 teams of 4 with no repeat inside a team). Deterministic. Usage: python mp_quads.py <blocks> <out.txt> [seed]"""
import random
import sys

CHARS = ["HasumiLeia", "HikamiMeruru", "HoshoMago", "JogasakiNoah", "KurobeNanoka", "NatsumeAnan", "NikaidoHiro",
         "SaekiMiria", "SakurabaEma", "SawatariCoco", "ShitoAlisa", "TachibanaSherry", "TonoHanna"]
blocks, out = int(sys.argv[1]), sys.argv[2]
rng = random.Random(int(sys.argv[3]) if len(sys.argv) > 3 else 4)
teams = []
for _ in range(blocks):
    while True:
        slots = CHARS * 4
        rng.shuffle(slots)
        block = [slots[i:i + 4] for i in range(0, len(slots), 4)]
        if all(len(set(t)) == 4 for t in block):
            break
    teams += [sorted(t) for t in block]
with open(out, "w", encoding="ascii") as f:
    f.write("\n".join(",".join(t) for t in teams) + "\n")
print(f"{len(teams)} teams -> {out}")
