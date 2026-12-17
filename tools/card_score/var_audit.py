"""卡面變數語意檢查：找出 bot 可能誤讀的卡（變數名看起來是「獲得」，描述裡其實是門檻、花費、條件或倍率）。

bot（tools/HeadlessSim/Policy.cs Features / PlayValue）依 DynamicVar 名稱估值：Damage/Block/Cards/Energy/Heal、
以及 *Power（MajokaPower、SusPower、StrengthPower…）都被當成「打出後獲得的量」。若描述把該變數用在
「若／至少／需要／大於／消耗／最多／每…」等語境，估值就會錯（例：世界征服者的 MajokaPower=250 是勝利門檻）。

用法：python tools/card_score/var_audit.py   → 印出可疑項目並寫 output/var_audit.md
只做初篩：列出的卡要人工對照 C# 實作確認，再決定是否在 Policy 加例外（如 MajokaGain 的 MajokaReqCards）。
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LOC = ROOT / "Manosaba" / "Manosaba" / "localization" / "zht" / "cards.json"
SRC = ROOT / "Manosaba" / "Characters"
OUT = Path(__file__).resolve().parent / "output" / "var_audit.md"

# 變數名 → bot 視為獲得的類別（Policy.Features 的 switch 與 PlayValue 直接讀取的變數）
GAIN = re.compile(r"^(Damage|Block|Cards|Energy|Heal|HpLoss|Repeat|Summon|CalculatedDamage|CalculatedBlock|ExtraDamage|\w+Power)$")
# 條件／花費語境：placeholder 前方同一子句內出現這些詞
CTX = [
    ("門檻", r"(若|如果|當|只要|直到)[^。；，\n]{0,24}$"),
    ("至少／大於", r"(至少|大於|超過|不少於|達到|滿)[^。；，\n]{0,10}$"),
    ("需要", r"(需要|需|要求)[^。；，\n]{0,20}$"),
    ("消耗／失去", r"(消耗|失去|移除|花費|支付|減少)[^。；，\n]{0,10}$"),
    ("最多", r"(最多|至多|上限)[^。；，\n]{0,10}$"),
    ("每", r"每[^。；，\n]{0,8}$"),
]
VAR = re.compile(r"\{(\w+)(?::[^}]*)?\}")


def cs_classes():
    """類別名 → (檔案, 原始碼)；卡牌 ID = MANOSABA-<SCREAMING_SNAKE>"""
    out = {}
    for f in SRC.rglob("Cards/*.cs"):
        txt = f.read_text(encoding="utf-8", errors="ignore")
        m = re.search(r"class\s+(\w+)\s*:\s*PathCustomCardModel", txt)
        if m:
            out[m.group(1)] = (f, txt)
    return out


def snake(name):
    return re.sub(r"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", "_", name).upper()


def main():
    loc = json.loads(LOC.read_text(encoding="utf-8"))
    classes = cs_classes()
    rows = []
    for cls, (f, txt) in sorted(classes.items()):
        key = f"MANOSABA-{snake(cls)}"
        desc = loc.get(key + ".description") or loc.get(key + ".smartDescription")
        if not desc:
            continue
        plain = re.sub(r"\[/?\w+\]", "", desc)
        for m in VAR.finditer(plain):
            var = m.group(1)
            if not GAIN.match(var) or var.startswith("IfUpgraded"):
                continue
            before = plain[:m.start()]
            for label, pat in CTX:
                if re.search(pat, before):
                    # 同一變數另有直接「獲得／給予／造成」語境時降為提示
                    direct = re.search(r"(獲得|給予|造成|抽|回復|恢復)[^。；，\n]{0,6}$", before) is not None
                    rows.append((cls, var, label, "弱" if direct else "強", plain.replace("\n", " ")[:90], f.relative_to(ROOT).as_posix()))
                    break
    sys.stdout.reconfigure(encoding="utf-8")
    lines = ["# 卡面變數語意檢查（初篩）", "", "變數名會被 bot 當成「獲得」，但描述在條件／花費語境使用。「強」= 前方沒有獲得／給予／造成等詞。", "",
             "| 卡 | 變數 | 語境 | 可疑度 | 描述（節錄） | 檔案 |", "|---|---|---|---|---|---|"]
    for r in rows:
        lines.append("| " + " | ".join(r) + " |")
    OUT.write_text("\n".join(lines) + "\n", encoding="utf-8")
    for r in rows:
        print(f"{r[3]} {r[0]:24} {r[1]:18} {r[2]:6} {r[4]}")
    print(f"\n{len(rows)} 項 → {OUT}")


if __name__ == "__main__":
    main()
