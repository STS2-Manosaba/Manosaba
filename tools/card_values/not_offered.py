"""Cards of a character that the web page lists but that have no row in pick_stats.json, because they are (almost) never offered as a card
reward (generated cards, cards given by events or powers, cards of another reward pool). Prints a comma list; used by card_balance/apply.ps1.

  python tools/card_values/not_offered.py <Character>"""
import re
import sys
from common import *

ch = names(sys.argv[1])[0]
src = re.sub(r"//[^\n]*", "", (REPO / "Manosaba" / "Characters" / "Common" / "CommonCardExclusions.cs").read_text(encoding="utf-8-sig"))
m = re.search(ch + r"CardPool\)\]\s*=\s*\[([\s\S]*?)\]", src)
excluded = set(re.findall(r"typeof\((\w+)\)", m[1])) if m else set()
listed = {c["name"] for c in load(STATS.parent / "data.json")["cards"]
          if c.get("source") == "mod" and (c["pool"] == ch or c["pool"] == "Common" and ch != "HoshoMago")   # Mago draws tarot cards only
          and c.get("rarity") in ("Common", "Uncommon", "Rare", "Ancient")
          and c.get("mp") != "MultiplayerOnly" and not (c["pool"] == "Common" and c["name"] in excluded)}
have = {k.split("|")[1] for k in (load(STATS)["cards"] if STATS.exists() else {}) if k.startswith(ch + "|")}
raw = load(STATS.parent / "midscan.json").get("raw", {}).get("cards", {})   # scanned before: generated cards too
print(",".join(sorted((listed | {k.split("|")[1] for k in raw if k.startswith(ch + "|")}) - have)))
