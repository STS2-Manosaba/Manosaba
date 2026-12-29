"""Shared paths and helpers of tools/card_values (see README.md). Everything is relative to the repository; nothing outside it is needed."""
import json, os, subprocess, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
SIM = REPO / "tools" / "HeadlessSim"
OUT = SIM / "output"
TABLE = OUT / "pick_run_values.json"          # what the bot reads (simulator and game)
STATS = REPO / "tools" / "card_score" / "output" / "pick_stats.json"   # what the web page reads
TABLE_MP = OUT / "pick_run_values_mp.json"    # the same for runs with a teammate
STATS_4P = REPO / "tools" / "card_score" / "output" / "pick_stats_4p.json"
STATS_MP = REPO / "tools" / "card_score" / "output" / "pick_stats_mp.json"
BIN = SIM / "bin" / "CV" / "net9.0"           # own build of the simulator, so that other running simulations are not disturbed
REALTIME = {"WitchIslandExpedition"}          # played by pressing a key in time (CardValues.Realtime): the bot cannot, no value for it
MIN_TAKEN = 15                                # fewer choices than this in the random-pick runs: not a measurement, scanned mid-run instead
IDLE = 0x40 if os.name == "nt" else 0         # Idle priority: long runs must not slow the computer down
sys.path.insert(0, str(REPO / "tools" / "card_score"))      # card_sig.py
CH = ("HasumiLeia HikamiMeruru HoshoMago JogasakiNoah KurobeNanoka NatsumeAnan NikaidoHiro SaekiMiria SakurabaEma "
      "SawatariCoco ShitoAlisa TachibanaSherry TonoHanna").split()


def load(p):
    return json.load(open(p, encoding="utf-8"))


def save(obj, p, indent=0):
    Path(p).parent.mkdir(parents=True, exist_ok=True)
    json.dump(obj, open(p, "w", encoding="utf-8", newline="\n"), indent=indent, ensure_ascii=False)


def build():
    """build the simulator into its own folder; stops with the compiler output on an error"""
    r = subprocess.run(["dotnet", "build", ".", "-o", str(BIN), "-nologo"], cwd=SIM, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode != 0:
        print("\n".join(l for l in r.stdout.splitlines() if " error " in l) or r.stdout[-3000:])
        sys.exit("HeadlessSim did not build")


def env(mod_bin=None):
    """MANOSABA_BIN = folder of the Manosaba.dll to play with; None = the current build of the mod"""
    e = dict(os.environ)
    e.pop("MANOSABA_BIN", None)
    if mod_bin:
        if not (Path(mod_bin) / "Manosaba.dll").exists():
            sys.exit(f"no Manosaba.dll in {mod_bin}")
        e["MANOSABA_BIN"] = str(Path(mod_bin).resolve())
    return e


def names(arg):
    """comma list of character classes -> list, checked"""
    if not arg:
        return list(CH)
    out = arg.split(",")
    bad = [c for c in out if c not in CH]
    if bad:
        sys.exit(f"unknown character {bad}; choose from {', '.join(CH)}")
    return out
