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
# 升級資料（HeadlessSim/output：upgrade_gaps.py 的升級差距、upgrade_p.py 的升級機率；可選）
# rel_upg = 未升級分數 + 差距；rel_exp = 未升級 × (1 − p) + 升級後 × p（含升級潛力的整體分數）
_hs = HERE.parent / "HeadlessSim" / "output"
_gd = json.loads((_hs / "upgrade_gaps_detail.json").read_text(encoding="utf-8")) if (_hs / "upgrade_gaps_detail.json").exists() else {}
_up = json.loads((_hs / "upgrade_p.json").read_text(encoding="utf-8")) if (_hs / "upgrade_p.json").exists() else {}
if _gd:
    data["has_upg"] = True
    for c in data["cards"]:
        if c.get("rel_sim") is None:
            continue
        if c.get("sim_per_char"):   # 共用卡：各角色差距的平均
            gs = [_gd[f"{ch}|{c['name']}"] for ch in c["sim_per_char"] if f"{ch}|{c['name']}" in _gd]
            if not gs:
                continue
            gap = sum(g["gap"] for g in gs) / len(gs)
            se = (sum(g["se"] ** 2 for g in gs) ** 0.5) / len(gs)
            pp = _up.get("Common", {}).get(c["name"])
        else:
            g = _gd.get(f"{c['pool']}|{c['name']}")
            if not g:
                continue
            gap, se = g["gap"], g["se"]
            pp = _up.get(c["pool"], {}).get(c["name"])
        p = pp["p"] if pp and pp["n"] >= 20 else None
        c["upg_gap"] = round(gap, 3)
        c["upg_se"] = round(se, 3)
        c["rel_upg"] = round(c["rel_sim"] + gap, 3)
        c["upg_p"] = p
        c["rel_exp"] = round(c["rel_sim"] + (p or 0) * gap, 3)
# 整局強度（merge_midscan.py → output/midscan.json；可選）：有整局資料的卡改用整局強度當主分數，
# 原本的快照戰鬥試煉分數保留在 snap_*，網頁當參考值。升級後分數沿用快照試煉的升級差距。
_mp = HERE / "output" / "midscan.json"
if _mp.exists():
    _ms = json.loads(_mp.read_text(encoding="utf-8"))
    data["run_meta"] = _ms["meta"]
    for c in data["cards"]:
        e = _ms["cards"].get(f"{c['source']}|{c['pool']}|{c['name']}")
        if not e or c.get("sim_kind") == "basic":
            continue
        c["snap_rel"], c["snap_lo"], c["snap_hi"] = c.get("rel_sim"), c.get("rel_lo"), c.get("rel_hi")
        if c.get("sim_per_char"):
            c["snap_per_char"] = c["sim_per_char"]
        c.update(e)
        c["rel_sim"], c["rel_lo"], c["rel_hi"], c["sim_dwin"] = e["run_rel"], e["run_lo"], e["run_hi"], e["run_dwin"]
        if e.get("run_per_char"):
            c["sim_per_char"] = e["run_per_char"]
        if c.get("upg_gap") is not None:
            c["rel_upg"] = round(c["rel_sim"] + c["upg_gap"], 3)
            c["rel_exp"] = round(c["rel_sim"] + (c.get("upg_p") or 0) * c["upg_gap"], 3)
# 分階段強度與實際貢獻（stage_merge.py；可選）
_ss = json.loads((_hs / "stage_scores.json").read_text(encoding="utf-8")) if (_hs / "stage_scores.json").exists() else {}
if _ss:
    data["has_stage"] = True
    for c in data["cards"]:
        e = _ss["cards"].get(f"{c['source']}|{c['pool']}|{c['name']}")
        if e and c.get("rel_sim") is not None:
            c.update(e)
tpl = (HERE / "report_template.html").read_text(encoding="utf-8")
fp = HERE / "findings.html"   # 人工撰寫的重點結論（HTML 片段）
tpl = tpl.replace("__FINDINGS__", fp.read_text(encoding="utf-8") if fp.exists() else "<p class=\"note\">（尚未撰寫）</p>")
def starters_html() -> str:
    """起始牌組偏弱的原因與建議：每次重建時由最新數據產生（不再手寫）。
    來源：起始卡試煉（HeadlessSim/output/bgauntlet_*.csv：起手勝率、各起始卡多一張／少一張的邊際價值，已由 merge_dsim 併入 sim.json）
    與 A10 完整跑局（sim.json meta.perf：第一幕通過率）。"""
    import glob
    from html import escape
    NAME = {"HasumiLeia": "Leia", "HikamiMeruru": "Meruru", "HoshoMago": "Mago", "JogasakiNoah": "Noah", "KurobeNanoka": "Nanoka",
            "NatsumeAnan": "Anan", "NikaidoHiro": "Hiro", "SaekiMiria": "Miria", "SakurabaEma": "Ema", "SawatariCoco": "Coco",
            "ShitoAlisa": "Alisa", "TachibanaSherry": "Sherry", "TonoHanna": "Hanna"}
    perf = data.get("sim_meta", {}).get("perf", {})
    start_win = {}
    for f in glob.glob(str(HERE.parent / "HeadlessSim" / "output" / "bgauntlet_*.csv")):
        rows = list(csv.DictReader(open(f, encoding="utf-8")))
        if rows:
            seen = {(r["seed"], r["encounter"]): int(r["base_win"]) for r in rows}
            start_win[rows[0]["character"]] = sum(seen.values()) / len(seen)
    basics = {}
    for c in data["cards"]:
        if c.get("sim_kind") == "basic" and c["pool"] in NAME:
            basics.setdefault(c["pool"], []).append(c)
    if not basics:
        return "<p class=\"note\">（尚未執行起始卡試煉：HeadlessSim gauntlet --basic）</p>"
    generic = lambda n: n.startswith(("Strike", "Defend", "Trauma"))
    link = lambda c: f"<a class=\"cardlink\" data-card=\"{escape(c['name'])}\">{escape(c.get('title') or c['name'])}</a>"
    # 多一張、少一張都完全沒差的卡（例如多人導向的交換、社交在單人試煉中不會打出）不算拖累
    inert = lambda c: abs(c.get("sim_plus") or 0) < 1e-9 and abs(c.get("sim_minus") or 0) < 1e-9
    sure_lo = lambda c: c.get("rel_hi") is not None and c["rel_hi"] < 1 and not inert(c)
    sure_hi = lambda c: c.get("rel_lo") is not None and c["rel_lo"] > 1
    chars = sorted(basics, key=lambda ch: start_win.get(ch, 1))
    ref = sorted(v for v in start_win.values())
    med = ref[len(ref) // 2] if ref else 0.6
    out = [f"<p class=\"note\"><b>怎麼判斷</b>：<b>起手勝率</b>＝只用 A10 起始牌組（不加任何獎勵卡）打第一幕全部遭遇的勝率；"
           f"每張起始卡的分數來自「多放一張／抽掉一張」的起始卡試煉（1.00＝原版角色起始卡中位數，低於 1.00 且 95% 區間整段在 1.00 以下＝確定拖累起始牌組）。"
           f"起手勝率低於 mod 角色中位數（<span class=\"num\">{med:.0%}</span>）且第一幕通過率偏低的角色列為起始牌組偏弱。此段每次重建網頁時依最新試煉自動產生。</p>",
           "<div class=\"scroll\"><table class=\"mini\"><thead><tr><th>角色</th><th class=\"r\">起手勝率</th><th class=\"r\">A10 第一幕通過</th>"
           "<th>拖累起始牌組的卡</th><th>起始牌組的核心</th></tr></thead><tbody>"]
    weak_chars = []
    for ch in chars:
        cs = sorted(basics[ch], key=lambda c: c["rel_sim"])
        drag = [c for c in cs if sure_lo(c)]
        core = [c for c in reversed(cs) if sure_hi(c)][:2]
        sw, a1 = start_win.get(ch), perf.get(ch, {}).get("act1")
        weak = sw is not None and sw < med and (a1 is None or a1 < 0.45)
        if weak:
            weak_chars.append(ch)
        data.setdefault("starter", {})[ch] = {"win": sw, "weak": weak}   # A10 實戰表現表格用同一個判定
        fmt = lambda c: f"{link(c)} <span class=\"num\">{c['rel_sim']:.2f}</span>"
        out.append(f"<tr{' class=\"starter-weak\"' if weak else ''}><td>{NAME[ch]}</td><td class=\"r num\">{'' if sw is None else f'{sw:.0%}'}</td>"
                   f"<td class=\"r num\">{'' if a1 is None else f'{a1:.0%}'}</td><td>{'、'.join(map(fmt, drag)) or '—'}</td><td>{'、'.join(map(fmt, core)) or '—'}</td></tr>")
    out.append("</tbody></table></div>")
    for ch in weak_chars:
        cs = sorted(basics[ch], key=lambda c: c["rel_sim"])
        own_drag = [c for c in cs if sure_lo(c) and not generic(c["name"])]
        gen_drag = [c for c in cs if sure_lo(c) and generic(c["name"])]
        own_core = [c for c in reversed(cs) if sure_hi(c) and not generic(c["name"])]
        lines = []
        for c in own_drag:
            lines.append(f"{link(c)}（{c['rel_sim']:.2f}；多一張 Δ {c.get('sim_plus', 0):+.3f}、少一張 Δ {c.get('sim_minus', 0):+.3f}）拖累起始牌組："
                         "建議保留主題，追加打出當下就有用的效果（傷害、格擋、抽牌或能量），或改成配合角色機制的效果。")
        if gen_drag:
            lines.append("通用卡 " + "、".join(link(c) for c in gen_drag) + " 也偏低，但這類卡各角色共用，不建議單獨調整；"
                         "多數角色的防禦為負值，部分原因是 bot 在第一幕偏好速攻。")
        if own_core:
            lines.append("核心卡 " + "、".join(f"{link(c)}（{c['rel_sim']:.2f}）" for c in own_core) + " 已經很有用，加強它不是優先選項。")
        if not own_drag:
            lines.append("專屬起始卡沒有明顯拖累的；起手偏弱主要來自整體輸出不足，可考慮加強卡池中的普通卡。")
        sw, a1 = start_win.get(ch), perf.get(ch, {}).get("act1")
        out.append(f"<div class=\"starter-card\"><h3>{NAME[ch]}（起手勝率 {sw:.0%}"
                   + (f"、A10 第一幕通過 {a1:.0%}" if a1 is not None else "") + f"）</h3><ul>{''.join(f'<li>{x}</li>' for x in lines)}</ul></div>")
    return "\n".join(out)


tpl = tpl.replace("__STARTERS__", starters_html())
CHAR_ZH = {"NikaidoHiro": "二階堂希羅", "TonoHanna": "遠野漢娜", "TachibanaSherry": "橘雪莉", "SawatariCoco": "澤渡可可",
           "ShitoAlisa": "紫藤亞里莎", "HasumiLeia": "蓮見蕾亞", "HikamiMeruru": "冰上梅露露", "HoshoMago": "寶生瑪格",
           "JogasakiNoah": "城崎諾亞", "KurobeNanoka": "黑部奈葉香", "NatsumeAnan": "夏目安安", "SaekiMiria": "佐伯米莉亞",
           "SakurabaEma": "櫻羽艾瑪"}
RAR_ZH = {"Common": "普通", "Uncommon": "罕見", "Rare": "稀有", "Ancient": "先古", "Basic": "基本"}


def pairs_html() -> str:
    """雙人組合通關率（HeadlessSim/output/mp_pairs.json，mp_pairs_report.py 產生）。"""
    pp = _hs / "mp_pairs.json"
    if not pp.exists():
        return ""
    import html as _h
    d = json.loads(pp.read_text(encoding="utf-8"))
    pairs, chars = d["pairs"], d["chars"]
    order = sorted(chars, key=lambda c: (-chars[c]["win"], -chars[c]["floor"]))
    n = next(iter(pairs.values()))["n"] if pairs else 0

    def cell(a, b):
        p = pairs.get(f"{a}+{b}") or pairs.get(f"{b}+{a}")
        if not p:
            return "<td></td>"
        w = p["win"]
        alpha = min(1.0, w / 0.6)
        return (f'<td class="num" style="background: rgba(230,140,40,{alpha * 0.55:.2f})" title="平均層數 {p["floor"]:.1f}">'
                f'{w * 100:.0f}%</td>')

    head = "".join(f"<th>{_h.escape(CHAR_ZH.get(c, c))}</th>" for c in order)
    rows = "".join(f"<tr><th>{_h.escape(CHAR_ZH.get(a, a))}</th>" + "".join(cell(a, b) for b in order) + "</tr>" for a in order)
    def solo(c, k, f):
        v = chars[c].get("solo_" + k)
        return "" if v is None else f(v)

    summary = "".join(f"<tr><td>{_h.escape(CHAR_ZH.get(c, c))}</td><td class=\"num\">{chars[c]['win'] * 100:.0f}%</td>"
                      f"<td class=\"num\">{chars[c]['floor']:.1f}</td>"
                      f"<td class=\"num\">{solo(c, 'win', lambda v: f'{v * 100:.0f}%')}</td>"
                      f"<td class=\"num\">{solo(c, 'floor', lambda v: f'{v:.1f}')}</td></tr>" for c in order)
    return f"""<h3>雙人組合通關率</h3>
    <p class="note">13 位角色兩兩組隊（含同角色，共 {len(pairs)} 組），每組 A10 整局 {n} 次，兩個 bot 用與遊戲內自動戰鬥相同的打法。格子為三幕通關率（對角線是同角色組隊），滑鼠停留可看平均層數。每組只有 {n} 局，單格誤差約 ±10%，請看整列趨勢。</p>
    <p class="note">「單人」欄是同一批種子單人跑的結果。原版多人規則下敵人血量為人數 × 1.1～1.3 倍（兩人約 2.2～2.6 倍），敵方格檔與能力層數也放大，怪物攻擊又會同時打到每位玩家，所以多人通常比單人難。大廳的敵人血量／攻擊倍率預設 100%，沒有額外加難度。</p>
    <div class="scroll"><table><thead><tr><th>角色</th><th>與所有隊友平均通關率</th><th>平均層數</th><th>單人通關率</th><th>單人平均層數</th></tr></thead><tbody>{summary}</tbody></table></div>
    <div class="scroll"><table class="heat"><thead><tr><th></th>{head}</tr></thead><tbody>{rows}</tbody></table></div>"""


def multi_html() -> str:
    """多人模式分數（HeadlessSim/output/mp_card_detail.json，mp_scores.py 產生）：靜態 HTML 區塊。"""
    dp = _hs / "mp_card_detail.json"
    if not dp.exists():
        return ""
    import html as _h
    det = json.loads(dp.read_text(encoding="utf-8"))
    titles = {}
    for c in data["cards"]:
        titles.setdefault(c["name"], c.get("title") or c["name"])
    sp_ = _hs / "card_sim_values.json"
    single = json.loads(sp_.read_text(encoding="utf-8")) if sp_.exists() else {}
    by_char = {}
    for k, e in det.items():
        ch, card = k.split("|", 1)
        by_char.setdefault(ch, []).append((card, e))
    n_rows = sum(e["n"] for e in det.values())

    def sgn(v):
        return f"{v:+.3f}"

    def mate(m, v):
        return f'{_h.escape(CHAR_ZH.get(m, m))} <span class="num">{sgn(v)}</span>' if m else "–"

    order = list(CHAR_ZH)
    parts = []
    for ch in sorted(by_char, key=lambda c: order.index(c) if c in order else 99):
        rows = sorted(by_char[ch], key=lambda r: -r[1]["mp"])
        trs = []
        for card, e in rows:
            sv = single.get(ch, {}).get(card)
            tag = ' <span class="note">多人限定</span>' if e["mp_only"] else ""
            svs = "" if sv is None else f"{sv:.2f}"
            trs.append(f'<tr><td>{_h.escape(titles.get(card, card))}{tag}</td><td>{RAR_ZH.get(e["rarity"], e["rarity"])}</td>'
                       f'<td class="num">{sgn(e["mp"])} ± {1.96 * e["se"]:.3f}</td><td class="num">{svs}</td>'
                       f'<td>{mate(e["best"], e["best_v"])}</td><td>{mate(e["worst"], e["worst_v"])}</td></tr>')
        parts.append(f'<details class="perchar"><summary>{_h.escape(CHAR_ZH.get(ch, ch))}（{len(rows)} 張）</summary>'
                     f'<div class="scroll"><table><thead><tr><th>卡牌</th><th>稀有度</th><th>多人分數（95% 區間）</th><th>單人強度</th>'
                     f'<th>最搭隊友</th><th>最不搭隊友</th></tr></thead><tbody>{"".join(trs)}</tbody></table></div></details>')
    return f"""<section aria-labelledby="mp-title">
    <h2 id="mp-title">多人模式（雙人）</h2>
    <div class="method">
      <ol>
        <li><b>基準隊伍</b>：讓兩個 bot 組隊完整跑 A10 冒險（隊友隨機），取第一幕 Boss 前兩人的真實牌組與遺物。</li>
        <li><b>戰鬥</b>：同一支隊伍、同一個隨機種子，「這位角色的牌組加入這張卡」與「不加」各打一次第一幕菁英、Boss 與第二幕全部遭遇。</li>
        <li><b>多人分數</b>：兩次的差 = 隊伍勝負差 + 全隊少損失的生命比例，取平均。0 代表加了沒差，正值代表對隊伍有幫助。共 {n_rows:,} 場配對戰鬥，每張卡 40 支隊伍。</li>
        <li><b>最搭／最不搭隊友</b>：依隊友角色分開平均。每位隊友只有數支隊伍，誤差較大，僅供參考。</li>
      </ol>
      <p class="note">多人分數與單人強度尺度不同（單人以 1.00 為同稀有度中位數），只適合在同一角色內比較排序。</p>
    </div>
    {pairs_html()}
    {"".join(parts)}
  </section>"""


tpl = tpl.replace("__MULTI__", multi_html())


def pool_config() -> dict:
    """各角色的共用卡排除清單與權重：直接讀遊戲程式碼（CommonCardExclusions.cs／CommonCardWeights.cs），改設定後重建網頁即更新。"""
    import re
    common_dir = Path(__file__).resolve().parents[2] / "Manosaba" / "Characters" / "Common"
    strip = lambda s: re.sub(r"//[^\n]*", "", s)
    ex_src = strip((common_dir / "CommonCardExclusions.cs").read_text(encoding="utf-8"))
    w_src = strip((common_dir / "CommonCardWeights.cs").read_text(encoding="utf-8"))
    excl = {m.group(1): sorted(set(re.findall(r"typeof\((\w+)\)", m.group(2))))
            for m in re.finditer(r"(\w+)CardPool\)\]\s*=\s*\[([\s\S]*?)\]", ex_src)}
    weights = {m.group(1): float(m.group(2))
               for m in re.finditer(r"(\w+)CardPool\)\]\s*=\s*new\(CommonWeight:\s*([\d.]+)f", w_src)}
    return {"exclusions": excl, "weights": weights}


def pool_share_html(cfg: dict) -> str:
    """卡牌獎勵中共用卡的占比：每個角色的卡池張數、排除後共用卡張數、各權重下的占比。"""
    import re
    from html import escape
    chars_dir = Path(__file__).resolve().parents[2] / "Manosaba" / "Characters"
    nonlib = {p.stem for p in chars_dir.rglob("*.cs")
              if re.search(r"shouldShowInCardLibrary(:|\s*=)\s*false", p.read_text(encoding="utf-8", errors="ignore"))}
    R = ("Common", "Uncommon", "Rare")
    RW = {"Common": 0.55, "Uncommon": 0.33, "Rare": 0.12}
    # 一般獎勵卡：普通／罕見／稀有、會出現在卡牌圖鑑；唯一卡在擁有前也會出現所以要算；多人限定卡單人不會出現，不算
    elig = [c for c in data["cards"] if c.get("source") == "mod" and c.get("rarity") in R
            and c.get("mp") != "MultiplayerOnly" and c["name"] not in nonlib]
    common = [c for c in elig if c["pool"] == "Common"]

    def cnt(cs):
        return {r: sum(1 for c in cs if c["rarity"] == r) for r in R}

    def share(own, com, w):
        per = {r: (com[r] * w / (own[r] + com[r] * w)) if own[r] + com[r] * w else 0 for r in R}
        return sum(RW[r] * per[r] for r in R), per

    fmt3 = lambda d: "／".join(str(d[r]) for r in R)
    pct = lambda x: f"{x:.0%}"
    rows = []
    order = list(CHAR_ZH)
    for ch in sorted({c["pool"] for c in elig} - {"Common"}, key=lambda c: order.index(c) if c in order else 99):
        if ch not in CHAR_ZH:
            continue
        own = cnt([c for c in elig if c["pool"] == ch])
        ex = set(cfg["exclusions"].get(ch, []))
        com = cnt([c for c in common if c["name"] not in ex])
        w = cfg["weights"].get(ch, 1.0)
        cur, per = share(own, com, w)
        alt = "".join(f'<td class="r num">{pct(share(own, com, x)[0])}</td>' for x in (1.0, 0.6, 0.25))
        setting = "原版" if w == 1.0 and not ex else f"權重 {w:g}" + (f"、排除 {len(ex)} 張" if ex else "")
        rows.append((cur, f'<tr><td>{escape(CHAR_ZH[ch])}</td><td class="r num">{fmt3(own)}</td><td class="r num">{fmt3(com)}</td>'
                          f'<td>{setting}</td><td class="r num"><b>{pct(cur)}</b> <small class="note">{"／".join(pct(per[r]) for r in R)}</small></td>{alt}</tr>'))
    total = cnt(common)
    ex_list = "".join(f"<li>{escape(CHAR_ZH.get(ch, ch))}：{escape('、'.join(next((c.get('title') or n for c in common if c['name'] == n), n) for n in names))}</li>"
                      for ch, names in cfg["exclusions"].items() if names)
    return f"""<section aria-labelledby="ps-title">
    <h2 id="ps-title">共用卡在卡牌獎勵中的占比</h2>
    <p class="note">抽卡獎勵、商店與變化先決定稀有度，再從該稀有度的候選卡中抽一張：角色卡權重固定 1，共用卡用該角色的權重（預設 1 = 原版平均抽）。
    「占比」＝抽到共用卡的機率，依 A10 卡牌獎勵稀有度機率（普通 55%／罕見 33%／稀有 12%）加權，小字為普通／罕見／稀有各自的占比。
    張數只算一般獎勵卡（普通／罕見／稀有；含唯一卡，擁有前仍會出現；不含多人限定卡與不在圖鑑的衍生卡）。共用卡共 {fmt3(total)} 張。
    設定直接讀取 <code>CommonCardWeights.cs</code> 與 <code>CommonCardExclusions.cs</code>。</p>
    <div class="scroll"><table class="mini"><thead><tr><th>角色</th><th class="r">角色卡<br><small>普通／罕見／稀有</small></th><th class="r">可抽到的共用卡<br><small>普通／罕見／稀有</small></th>
    <th>目前設定</th><th class="r">目前占比</th><th class="r">權重 1</th><th class="r">權重 0.6</th><th class="r">權重 0.25</th></tr></thead>
    <tbody>{"".join(r for _, r in rows)}</tbody></table></div>
    {f'<details><summary>各角色排除的共用卡</summary><ul>{ex_list}</ul></details>' if ex_list else ""}
    <p class="note">「權重 1／0.6／0.25」欄都以目前的排除清單計算，供比較調整幅度。</p>
  </section>"""


data["pool_cfg"] = pool_config()
tpl = tpl.replace("__POOLSHARE__", pool_share_html(data["pool_cfg"]))


def starter_counts() -> dict:
    """mod 角色起始牌組張數（解析 <Character>.cs 的 StartingDeck）；牌組期望分數用。"""
    import re
    root = Path(__file__).resolve().parents[2] / "Manosaba" / "Characters"
    res = {}
    for d in root.iterdir():
        f = d / f"{d.name}.cs"
        if not f.exists():
            continue
        txt = f.read_text(encoding="utf-8", errors="ignore")
        m = re.search(r"StartingDeck(.*?)(StartingRelics|;\s*\n\s*public)", txt, re.S)
        if not m:
            continue
        names = re.findall(r"ModelDb\.Card<(\w+)>\(\)", m.group(1))
        if names:
            res[d.name] = {n: names.count(n) for n in dict.fromkeys(names)}
    return res


def attach_mp_scores() -> None:
    """多人限定卡沒有單人模擬分數：把多人模式分數（mp_card_detail.json）掛到卡牌清單，讓網頁顯示而不是「無法評分」。
    共用卡在多位角色下各有分數，取平均。"""
    dp = _hs / "mp_card_detail.json"
    if not dp.exists():
        return
    det = json.loads(dp.read_text(encoding="utf-8"))
    by_card = {}
    for k, e in det.items():
        ch, card = k.split("|", 1)
        by_card.setdefault(card, []).append((ch, e))
    for c in data["cards"]:
        if c.get("source") != "mod" or c.get("mp") != "MultiplayerOnly" or c.get("rel_sim") is not None:
            continue
        es = by_card.get(c["name"], [])
        own = [e for ch, e in es if ch == c["pool"]]
        use = own or [e for _, e in es]
        if not use:
            continue
        n = len(use)
        c["mp_score"] = round(sum(e["mp"] for e in use) / n, 4)
        c["mp_se"] = round((sum(e["se"] ** 2 for e in use) ** 0.5) / n, 4)
        c["mp_chars"] = n
        if n == 1:
            e = use[0]
            c["mp_best"], c["mp_best_v"], c["mp_worst"], c["mp_worst_v"] = e["best"], e["best_v"], e["worst"], e["worst_v"]


attach_mp_scores()
data["starter_counts"] = starter_counts()
payload = json.dumps(data, ensure_ascii=False, separators=(",", ":")).replace("</", "<\\/")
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
