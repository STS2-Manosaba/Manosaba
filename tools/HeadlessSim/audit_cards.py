"""盤點模組卡牌中 bot 可能沒考慮到的機制。

對每張卡（Manosaba/Characters/*/Cards/*.cs）找出：
- 施加的能力（PowerCmd.Apply<X> / CommonActions.Apply<X>）與產生的卡（CreateCard<X> / FromCard<X> 等）
- 自訂關鍵字／tag（ManosabaKeywords.X、CardTag.X、CanonicalKeywords 中的非原版關鍵字）
- 特殊目標或輸入（TargetedNoCreature、自訂 GameAction、Pending 屬性）
再檢查 bot 程式（tools/HeadlessSim/*.cs）是否提到該卡名、能力名或關鍵字。
都沒提到、而且能力有自訂掛鉤（After*/Before*/Modify*）的卡列為「可能未建模」，依影響類型分組輸出。
輸出：output/card_audit.md
"""
import glob
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", "..", "Manosaba", "Characters"))
bot_src = "\n".join(open(f, encoding="utf-8").read() for f in glob.glob(os.path.join(HERE, "*.cs")))

# 能力類別 → 是否有自訂掛鉤（延遲或觸發型效果，打出當下量不到）
power_hooks = {}
for f in glob.glob(os.path.join(ROOT, "**", "*.cs"), recursive=True):
    src = open(f, encoding="utf-8", errors="ignore").read()
    for m in re.finditer(r"class (\w+Power)\b[^{]*\{", src):
        body = src[m.end():m.end() + 20000]
        hooks = sorted(set(re.findall(r"override (?:async )?\w+(?:<[^>]+>)? ((?:After|Before|Modify|On)\w+)\(", body)))
        power_hooks[m.group(1)] = hooks

rows = []
for f in sorted(glob.glob(os.path.join(ROOT, "*", "Cards", "*.cs"))):
    src = open(f, encoding="utf-8", errors="ignore").read()
    char = f.split(os.sep)[-3]
    for m in re.finditer(r"class (\w+)\s*:\s*(?:PathCustomCardModel|\w*CardModel|\w+Card)\b", src):
        name = m.group(1)
        body = src[m.start():]
        nxt = re.search(r"\n\s*(?:public |internal )?(?:sealed )?class \w+", body[10:])
        if nxt:
            body = body[:nxt.start() + 10]
        powers = sorted(set(re.findall(r"Apply<(\w+Power)>", body)))
        created = sorted(set(re.findall(r"(?:CreateCard|FromCard|Card)<(\w+)>", body)) - {name})
        keywords = sorted(set(re.findall(r"ManosabaKeywords\.(\w+)", body)) | set(re.findall(r"CardTag\.(\w+)", body)))
        special = []
        if "TargetedNoCreature" in body:
            special.append("特殊目標")
        if re.search(r"Pending\w+\s*\{", body):
            special.append("需玩家指定")
        if "SkillPower" in "".join(powers) or re.search(r"Apply<\w*Skill\w*>", body):
            special.append("技能")
        known_card = re.search(r"\b" + re.escape(name) + r"\b", bot_src) is not None
        unknown_powers = [p for p in powers if p not in ("StrengthPower", "DexterityPower", "WeakPower", "VulnerablePower", "FrailPower", "MajokaPower")
                          and not re.search(r"\b" + p + r"\b", bot_src) and power_hooks.get(p)]
        unknown_kw = [k for k in keywords if not re.search(r"\b" + k + r"\b", bot_src) and k not in ("Strike", "Defend")]
        if known_card and not special:
            continue
        if not (unknown_powers or unknown_kw or special or created):
            continue
        rows.append((char, name, unknown_powers, created, unknown_kw, special, known_card))

out = os.path.join(HERE, "output", "card_audit.md")
with open(out, "w", encoding="utf-8") as w:
    w.write("# 模組卡牌：bot 可能沒考慮到的機制\n\n")
    w.write("欄位：觸發型能力＝施加的能力有自訂掛鉤但 bot 程式沒提到；產生卡＝打出會產生的卡；關鍵字＝bot 沒提到的自訂關鍵字／tag；特殊＝特殊目標、需玩家指定或技能。\n")
    w.write("bot 有提到卡名的卡已排除（除非有特殊操作）。CardEffects 的實測效果只能量到打出當下，觸發型能力的後續價值量不到。\n\n")
    cur = None
    for char, name, up, cr, kw, sp, known in sorted(rows):
        if char != cur:
            w.write(f"\n## {char}\n\n| 卡牌 | 觸發型能力 | 產生卡 | 關鍵字 | 特殊 |\n|---|---|---|---|---|\n")
            cur = char
        w.write(f"| {name}{' ✓' if known else ''} | {', '.join(up)} | {', '.join(cr[:4])} | {', '.join(kw)} | {', '.join(sp)} |\n")
print(f"{len(rows)} cards -> {out}")
cnt = {}
for r in rows:
    cnt[r[0]] = cnt.get(r[0], 0) + 1
print(cnt)
