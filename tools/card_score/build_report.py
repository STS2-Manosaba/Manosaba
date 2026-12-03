"""把 output/data.json 嵌進 report_template.html，產生可直接分享的單檔靜態報告。

用法：python tools/card_score/build_report.py（需先執行 card_score.py）
輸出：tools/card_score/output/Manosaba_card_strength.html
"""
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
data = json.loads((HERE / "output" / "data.json").read_text(encoding="utf-8"))
up = HERE / "output" / "uncertainty.json"   # uncertainty.py 的蒙地卡羅結果（可選）
if up.exists():
    data["uncertainty"] = json.loads(up.read_text(encoding="utf-8"))
sp = HERE / "output" / "sim.json"   # merge_sim.py 的戰鬥模擬結果（可選）
if sp.exists():
    sim = json.loads(sp.read_text(encoding="utf-8"))
    data["sim_meta"] = sim["meta"]
    for c in data["cards"]:
        s = sim["cards"].get(f"{c['source']}|{c['pool']}|{c['name']}")
        if s:
            c.update({k: (None if isinstance(v, float) and v != v else v) for k, v in s.items()})
# 卡牌數值與升級效果（修改建議用）
import csv
cv = {(r["source"], r["pool"], r["name"]): r for r in csv.DictReader(open(HERE / "output" / "cards.csv", encoding="utf-8-sig"))}
for c in data["cards"]:
    r = cv.get((c["source"], c["pool"], c["name"]))
    if r:
        c["vars_s"] = r.get("vars", ""); c["upg_s"] = r.get("upgrade", "")
payload = json.dumps(data, ensure_ascii=False, separators=(",", ":")).replace("</", "<\\/")
tpl = (HERE / "report_template.html").read_text(encoding="utf-8")
fp = HERE / "findings.html"   # 人工撰寫的重點結論（HTML 片段）
tpl = tpl.replace("__FINDINGS__", fp.read_text(encoding="utf-8") if fp.exists() else "<p class=\"note\">（尚未撰寫）</p>")
sp = HERE / "starter_notes.html"   # 起始牌組偏弱的原因與建議（HTML 片段，卡名用 a.cardlink 連到卡牌清單）
tpl = tpl.replace("__STARTERS__", sp.read_text(encoding="utf-8") if sp.exists() else "")
# 範本省略了 <html>/<head>，單檔分享時補上完整文件骨架
head, sep, rest = tpl.partition("<style>")
html = ("<!doctype html>\n<html lang=\"zh-Hant\">\n<head>\n<meta charset=\"utf-8\">\n"
        "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1, viewport-fit=cover\">\n"
        + head + sep + rest.replace("</style>", "</style>\n</head>\n<body>", 1)
        .replace("__REPORT_DATA__", payload) + "\n</body>\n</html>\n")
out = HERE / "output" / "Manosaba_card_strength.html"
out.write_text(html, encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8")
print(f"{out}（{out.stat().st_size / 1024:.0f} KB，{len(data['cards'])} 張卡）")
