"""What a card looked like when it was measured: cost, type, rarity and text (with the numbers of the game). The multiplayer strengths keep it per
card; when the card is different now, the web page says that its strength is waiting for a new measurement (tools/card_balance/team_update.py)."""
import hashlib


def sig(card):
    return hashlib.md5("|".join(str(card.get(k) or "") for k in ("cost", "x_ec", "type", "rarity", "desc", "desc_upg", "power_desc")).encode("utf-8")).hexdigest()[:10]


def sigs(data, keys):
    """{"Character|Card": sig} for the keys of a statistics file; data = output/data.json"""
    cards = {(c["pool"], c["name"]): c for c in data["cards"] if c.get("source") == "mod"}
    found = {k: cards.get(tuple(k.split("|"))) or cards.get(("Common", k.split("|")[1])) for k in keys}
    return {k: sig(c) for k, c in found.items() if c}
