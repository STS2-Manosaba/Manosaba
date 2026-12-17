"""Pick-rate vs midscan run value: cards the bot over-picks (picked >= 40%, CI below 1.00) or under-picks
(picked <= 30%, CI above 1.00). Feeds Policy MidNudge / HiroNudge. Usage: python tools/card_score/pickgap.py [run-json glob tag]
Default reads HeadlessSim/output/hv_ANK30_6*000/B_<char>.json; pass another validate tag (e.g. hv_MN1_6) to use newer runs.
"""
import json, glob, collections, sys
sys.stdout.reconfigure(encoding="utf-8")
base = r"e:\slay_the_spire\Manosaba\tools\HeadlessSim\output"
m = json.load(open(r"e:\slay_the_spire\Manosaba\tools\card_score\output\midscan.json", encoding="utf-8"))
TAG = sys.argv[1] if len(sys.argv) > 1 else "hv_ANK30_6"
chars = "HasumiLeia HikamiMeruru HoshoMago JogasakiNoah KurobeNanoka NatsumeAnan SaekiMiria SakurabaEma SawatariCoco ShitoAlisa TachibanaSherry TonoHanna".split()
for ch in chars:
    mid = {}
    for k, v in m["cards"].items():
        name = k.split("|")[-1]
        pc = (v.get("run_per_char") or {}).get(ch)
        if pc: mid[name] = (pc.get("rel"), pc.get("lo"), pc.get("hi"))
        elif k.split("|")[1] == ch: mid[name] = (v.get("run_rel"), v.get("run_lo"), v.get("run_hi"))
    pk = collections.Counter(); off = collections.Counter()
    for f in glob.glob(base + rf"\{TAG}*\B_{ch}.json"):
        for r in json.load(open(f, encoding="utf-8")):
            for o in r["Offers"]:
                parts = o.split("|")
                for c in parts[1].split("/"): off[c] += 1
                if parts[2]: pk[parts[2]] += 1
    over, under = [], []
    for c, n in off.items():
        if n < 15 or c not in mid or mid[c][0] is None: continue
        rate = pk[c] / n; rel, lo, hi = mid[c]
        if rate >= 0.4 and hi is not None and hi < 1.0: over.append((c, rate, rel, lo, hi))
        if rate <= 0.3 and lo is not None and lo > 1.0: under.append((c, rate, rel, lo, hi))
    print(f"== {ch}")
    for c, rate, rel, lo, hi in sorted(over, key=lambda x: x[2]):
        print(f"  常選但弱 {c:24} 選取率 {rate:4.0%} rel {rel:.2f} [{lo:.2f},{hi:.2f}]")
    for c, rate, rel, lo, hi in sorted(under, key=lambda x: -x[2]):
        print(f"  少選但強 {c:24} 選取率 {rate:4.0%} rel {rel:.2f} [{lo:.2f},{hi:.2f}]")
