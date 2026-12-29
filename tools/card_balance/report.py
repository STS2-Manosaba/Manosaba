"""card_balance/check.ps1 的報告：把模擬結果整理成給開發者看的 report.md 與給 agent 讀的 report.json。

判讀依據（都用同一把尺：起始牌組單卡試煉的 Δ效用，效用 = 勝 1−損血比例、敗 −0.5）：
- 卡牌強度：與同一次試煉裡這位角色同稀有度的其他卡（專屬＋共用，改動前的版本）比較，不需要其他檔案。
  < p25 偏弱、p25–p90 合理、p90–p95 偏強、> p95 過強。基礎卡用「多一張／少一張」邊際價值，與各角色起始卡比較。
- 角色整體：第一幕通關率、勝率、平均分（候選 − 基準，同種子配對，附標準誤）；並列出其他角色的第一幕通關率作參考。
用法：python report.py <run 目錄>
"""
import csv, glob, json, math, os, statistics, sys
sys.stdout.reconfigure(encoding='utf-8')
RUN = sys.argv[1]
SIM = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'HeadlessSim', 'output')
cfg = json.load(open(os.path.join(RUN, 'config.json'), encoding='utf-8-sig'))
CH = cfg['character']
cards = [c for c in (cfg.get('cards') or '').split(',') if c]
it = max(int(d[2:]) for d in os.listdir(RUN) if d.startswith('it') and os.path.isdir(os.path.join(RUN, d)))


def util(w, hp):
    return 1 - float(hp) if str(w) == '1' else -0.5


def mse(x):
    if len(x) < 2:
        return (x[0] if x else float('nan')), float('nan')
    m = statistics.fmean(x)
    return m, statistics.stdev(x) / math.sqrt(len(x))


# ---- 整體 ----
def runs(side):
    return json.load(open(os.path.join(RUN, f'it{it}', f'{side}.json'), encoding='utf-8'))


def summary(rs):
    n = len(rs)
    return {'n': n, 'win': sum(r['Won'] for r in rs) / n, 'act1': sum(1 for r in rs if r['Won'] or r['Act'] >= 1) / n,
            'score': statistics.fmean(r['Score'] for r in rs), 'floor': statistics.fmean(r['Floor'] for r in rs)}


rc, rb = runs('cand'), runs('base')
sc, sb = summary(rc), summary(rb)
bs = {r['Seed']: r['Score'] for r in rb}
dscore = mse([r['Score'] - bs[r['Seed']] for r in rc if r['Seed'] in bs])
dact1 = sc['act1'] - sb['act1']
se_act1 = math.sqrt(sc['act1'] * (1 - sc['act1']) / sc['n'] + sb['act1'] * (1 - sb['act1']) / sb['n'])

# 其他角色參考（最近一次全角色比較，若存在）
ref = {}
for f in glob.glob(os.path.join(SIM, 'cmp_new', '*.json')):
    rs = json.load(open(f, encoding='utf-8'))
    ref[os.path.basename(f)[:-5]] = sum(1 for r in rs if r['Won'] or r['Act'] >= 1) / len(rs)

# ---- 卡牌強度 ----
dist = {}   # 稀有度 → 其他卡的 Δ效用；在 gauntlet() 之後填入


def pct(rarity, x):
    v = dist.get(rarity)
    if not v or x != x:
        return float('nan')
    return sum(1 for y in v if y <= x) / len(v)


def verdict(p):
    if p != p:
        return '無分布可比'
    return '過強' if p > 0.95 else '偏強' if p > 0.90 else '合理' if p >= 0.25 else '偏弱'


def gauntlet(side):
    d, meta = {}, {}
    for f in glob.glob(os.path.join(RUN, f'ctxgauntlet_cb_*-{side}-{it}0_*of*.csv')):
        for r in csv.DictReader(open(f, encoding='utf-8')):
            d.setdefault(r['card'], []).append(util(r['win'], r['hp_loss']) - util(r['base_win'], r['base_hp_loss']))
            meta[r['card']] = r['rarity']
    return d, meta


gc, meta = gauntlet('cand')
gb, mb_ = gauntlet('base')
for _c, _v in gb.items():
    if _c not in cards:
        dist.setdefault(mb_[_c], []).append(statistics.fmean(_v))
dist = {k: v for k, v in dist.items() if len(v) >= 5}


def picks(rs, card):
    off = sum(1 for r in rs for o in r.get('Offers', []) if card in o.split('|')[1].split('/'))
    return sum(r['Picks'].count(card) for r in rs), off


def basic(side):
    out, acc, start = {}, {}, []
    for f in glob.glob(os.path.join(RUN, f'vgauntlet_cb_*-{side}_*.csv')):   # 分片：同一張卡的 +1／-1 可能在不同檔案
        for r in csv.DictReader(open(f, encoding='utf-8')):
            acc.setdefault(r['card'], []).append(util(r['win'], r['hp_loss']) - util(r['base_win'], r['base_hp_loss']))
            start.append(int(r['base_win']))
    if acc:
        for k in {k[:-2] for k in acc}:
            p, m = acc.get(k + '+1'), acc.get(k + '-1')
            if p and m:
                out[k] = (statistics.fmean(p) - statistics.fmean(m)) / 2
        out['_start_win'] = statistics.fmean(start)
    return out


bc, bb = basic('cand'), basic('base')
card_rows = []
for c in cards or sorted(set(gc) & set(gb), key=lambda k: -(statistics.fmean(gc[k]) - statistics.fmean(gb[k])))[:5]:
    row = {'card': c}
    if c in gc:
        m, se = mse(gc[c])
        row.update(kind='pool', rarity=meta.get(c), cand=m, se=se, base=statistics.fmean(gb[c]) if c in gb else float('nan'))
        row['pct'] = pct(row['rarity'], m)
        row['verdict'] = verdict(row['pct'])
        row['picks'], row['offered'] = picks(rc, c)
        row['base_picks'], _ = picks(rb, c)
    elif c in bc:
        row.update(kind='basic', cand=bc[c], base=bb.get(c, float('nan')))
        row['verdict'] = '過強' if bc[c] > 0.24 else '偏強' if bc[c] > 0.13 else '偏弱' if bc[c] < 0 else '合理'
    else:
        row.update(kind='missing', verdict='沒有試煉資料（多人專用或未進卡池？）')
    card_rows.append(row)

res = {'character': CH, 'iter': it, 'cand': sc, 'base': sb, 'dscore': dscore, 'dact1': dact1, 'se_act1': se_act1,
       'reference_act1': ref, 'cards': card_rows, 'start_win': {'cand': bc.get('_start_win'), 'base': bb.get('_start_win')}}
json.dump(res, open(os.path.join(RUN, 'report.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1, default=str)

L = [f'# 卡牌平衡驗證：{CH}', '',
     f'設定：候選 = 目前程式碼{" + 模擬變體 " + cfg["variant"] if cfg.get("variant") else ""}{" + 數值 " + cfg["override"] if cfg.get("override") else ""}；'
     f'基準 = {"快照 " + cfg["baseline"] if cfg.get("baseline") else "目前程式碼（不套變體）"}。'
     f'選牌價值重新評分 {it} 輪，每邊 {sc["n"]} 局（A10，種子 {cfg["seed"]} 起）。', '',
     '@@RUN@@', '## 角色整體', '', '| | 第一幕通關 | 勝率 | 平均層數 | 平均分 |', '|---|---|---|---|---|',
     f'| 基準 | {sb["act1"]:.1%} | {sb["win"]:.1%} | {sb["floor"]:.1f} | {sb["score"]:.2f} |',
     f'| 候選 | {sc["act1"]:.1%} | {sc["win"]:.1%} | {sc["floor"]:.1f} | {sc["score"]:.2f} |', '',
     f'- 平均分差 {dscore[0]:+.2f} ± {dscore[1]:.2f}（同種子配對）；第一幕通關差 {dact1:+.1%} ± {se_act1:.1%}。',
     f'- 起始牌組對第一幕遭遇勝率：基準 {bb.get("_start_win", float("nan")):.0%} → 候選 {bc.get("_start_win", float("nan")):.0%}。']
diff = sum(1 for r in rc if r['Seed'] in bs and abs(r['Score'] - bs[r['Seed']]) > 1e-9)
L.append(f'- 兩邊結果不同的有 {diff}／{len(rc)} 局。' + ('bot 很少拿改動的卡，所以這一段不能用來判斷卡的強弱，請看「整局強度」。' if diff < 0.2 * len(rc) else ''))
if ref:
    L.append('- 其他角色第一幕通關率（最近一次全角色比較，種子不同，只作量級參考）：' +
             '、'.join(f'{k} {v:.0%}' for k, v in sorted(ref.items(), key=lambda kv: -kv[1])))
L += ['', '## 起始牌組試煉（只作參考）', '', '把這張卡加進起始牌組，打第一幕的戰鬥。和整局強度不一致時，以整局強度為準。', '', '| 卡 | 類型 | 基準 Δ | 候選 Δ | 同稀有度百分位 | 判定 | 被選／出現（基準被選） |', '|---|---|---|---|---|---|---|']
for r in card_rows:
    if r['kind'] == 'pool':
        L.append(f'| {r["card"]} | {r["rarity"]} | {"新卡" if r["base"] != r["base"] else format(r["base"], "+.3f")} | {r["cand"]:+.3f} ± {r["se"]:.3f} | {r["pct"]:.0%} | {r["verdict"]} | {r["picks"]}／{r["offered"]}（{r["base_picks"]}） |')
    elif r['kind'] == 'basic':
        L.append(f'| {r["card"]} | 起始卡（邊際價值） | {r["base"]:+.3f} | {r["cand"]:+.3f} | — | {r["verdict"]} | — |')
    else:
        L.append(f'| {r["card"]} | — | — | — | — | {r["verdict"]} | — |')
L += ['', '判定尺度：與這位角色同稀有度的其他卡相比，< 25 百分位偏弱、25–90 合理、90–95 偏強、> 95 過強；起始卡邊際價值 > +0.13 偏強、> +0.24 過強（各角色核心起始卡約 +0.13～+0.24）。']

# ---- 整局強度（網頁主分數同一種測法）：隨機選牌的完整跑局，拿這張卡比跳過多幾分；不會出現在獎勵的卡改用途中加卡 ----
MS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'card_score', 'output', 'midscan.json')


def run_delta(side):
    out = {}
    for f in glob.glob(os.path.join(RUN, f'midscan_{side}', '*.csv')):
        for r in csv.DictReader(open(f, encoding='utf-8')):
            if int(r['base_floor']) < int(r['add_floor']) and r['base_won'] != '1':
                continue   # 基準局沒活到加卡那一層：拿不到這張卡
            out.setdefault(r['card'], []).append(float(r['card_score']) - float(r['base_score']))
    return out


FIT = os.path.join(RUN, 'fit.json')
fit = {k.split('|')[1]: v for k, v in json.load(open(FIT, encoding='utf-8-sig')).items() if v} if os.path.exists(FIT) else {}
mc, mb = run_delta('cand'), run_delta('base')
if (fit or mc) and os.path.exists(MS):
    ms = json.load(open(MS, encoding='utf-8'))
    med, sd = ms['meta']['median'], ms['meta']['sd']
    mch = med.get(CH, {})  # 每位角色各自校正
    rel = lambda d, rar, m=mch: 1 + 0.4 * (d - m.get(rar, m.get('_all', 0))) / sd
    data = json.load(open(os.path.join(os.path.dirname(MS), 'data.json'), encoding='utf-8'))['cards']
    rar_of = {c['name']: c.get('rarity') for c in data if c.get('source') == 'mod' and c['pool'] in (CH, 'Common')}
    old, olo = {}, {}   # 改動前：網頁現有的強度與區間
    before = len(L)
    for k, e in ms['cards'].items():
        src, pool, name = k.split('|')
        if src == 'mod' and pool == CH:
            old[name] = e['run_rel']
            olo[name] = (e.get('run_lo'), e.get('run_hi'))
        elif src == 'mod' and pool == 'Common' and (e.get('run_per_char') or {}).get(CH):
            old[name] = e['run_per_char'][CH]['rel']
            olo[name] = (e['run_per_char'][CH].get('lo'), e['run_per_char'][CH].get('hi'))
    # 「比跳過多幾分」的整體水位每一輪會浮動約 1 分，所以改動卡要跟同一輪量到的其他卡比，不能跟網頁舊資料的中間值比
    mfit, others = {}, sorted(v for k, v in old.items() if k not in cards)
    if fit:
        by = {}
        for k, v in fit.items():
            by.setdefault(rar_of.get(k), []).append(v[0])
        mfit = {r: statistics.median(v) for r, v in by.items() if len(v) >= 5}
        mfit['_all'] = statistics.median(v[0] for v in fit.values())
        fit_rel = sorted(rel(v[0], rar_of.get(k), mfit) for k, v in fit.items() if k not in cards)
    band = lambda x: '強' if x >= 1.4 else '偏強' if x >= 1.15 else '普通' if x >= .85 else '偏弱' if x >= .6 else '弱'
    L += ['', '## 整局強度（與網頁主分數相同測法）', '',
          'bot 在三成的卡牌獎勵隨機選牌，跑完整 A10，比較拿這張卡與跳過之後的整局分數。強度 1.00 = 這位角色（專屬＋共用）同稀有度卡的中間值；'
          '分區與網頁相同：1.40 以上強、1.15 偏強、0.85 普通、0.60 偏弱、以下弱。', '',
          '| 卡 | 改動前強度（網頁資料） | 改動後強度（95% 區間） | 有沒有變 | 贏過這位角色的卡 | 比跳過多幾分 | 改動後判定 |', '|---|---|---|---|---|---|---|']
    res['run'] = {}
    for c in [c for c in cards if c in fit] + sorted(k for k in mc if k not in fit):
        if c in fit:
            m, se, src, md, oth = fit[c][0], fit[c][1], '', mfit, fit_rel
        else:
            m, se = mse(mc[c])
            src, md, oth = '（途中加入測得）', mch, others
        rar = rar_of.get(c) or ''
        r_, lo, hi = rel(m, rar, md), rel(m - 1.96 * se, rar, md), rel(m + 1.96 * se, rar, md)
        p = sum(1 for x in oth if x <= r_) / len(oth) if oth else float('nan')
        sure = lo > 1 if r_ >= 1.15 else hi < 1 if r_ < .85 else True
        v = band(r_) + ('' if sure else '（誤差大，還不能確定）') + ('；不如跳過' if m + 1.64 * math.hypot(se, 1) < 0 else '')   # 1 = 整體水位的浮動
        b_, w_ = '新卡', '—'
        if c in old:
            b_ = f'{old[c]:.2f}' + (f'（{olo[c][0]:.2f}～{olo[c][1]:.2f}）' if None not in olo[c] else '')
            if None not in olo[c]:
                h = 1.96 * math.hypot((hi - lo) / 3.92, (olo[c][1] - olo[c][0]) / 3.92)
                w_ = f'{r_ - old[c]:+.2f} ± {h:.2f}：' + ('變強' if r_ - old[c] > h else '變弱' if old[c] - r_ > h else '看不出差別')
        res['run'][c] = {'change': w_, 'points': m, 'se': se, 'before': old.get(c), 'rel': r_, 'lo': lo, 'hi': hi, 'pct': p, 'verdict': v}
        L.append(f'| {c}{src} | {b_} | {r_:.2f}（{lo:.2f}～{hi:.2f}） | {w_} | {p:.0%} | {m:+.1f} ± {se:.1f} | {v} |')
    L += ['', '整局強度包含整局影響（副作用、拖慢牌組、後期才發揮），是判斷太強／太弱的主要依據。「有沒有變」的 ± 是 95% 誤差；改動前後不是同一批跑局。各幕分數見 `fit.txt` 裡 `CHANGED` 開頭的行。', '']
    run_part, L[before:] = L[before:], []   # 最重要的一段放在最前面
    L[L.index('@@RUN@@'):L.index('@@RUN@@') + 1] = run_part[1:]
    json.dump(res, open(os.path.join(RUN, 'report.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1, default=str)
L = [x for x in L if x != '@@RUN@@']
# check.ps1 -Apply：沒有需要開發者決定的事才自動接著同步
why = [f'{c}：{e["verdict"]}' for c, e in res.get('run', {}).items() if '不能確定' not in e['verdict'] and (e['verdict'][0] in '強弱' or '不如跳過' in e['verdict'])]
if dscore[0] < -2 * dscore[1]:
    why.append(f'角色整體變差：平均分 {dscore[0]:+.2f} ± {dscore[1]:.2f}')
BC = os.path.join(RUN, 'bot_check.json')
bot = json.load(open(BC, encoding='utf-8')) if os.path.exists(BC) else {'bad': [], 'cards': {}}
for c in cards:
    b = bot['cards'].get(c, {})
    why += [f'{c}：{p}' for p in b.get('problems', [])]
    if c not in res.get('run', {}) and not b.get('mp_only') and not any(r['card'] == c and r['kind'] == 'basic' for r in card_rows):
        why.append(f'{c}：沒有量到整局強度')
res['auto'] = {'ok': not why, 'why': why}
json.dump(res, open(os.path.join(RUN, 'report.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1, default=str)
if bot['bad']:
    L += ['', '## bot 會不會打這張卡', ''] + [f'- **{c}**：{p}' for c in bot['bad'] for p in bot['cards'][c]['problems']] + ['', '上面的卡測出的強度可能偏低，不要直接當成卡弱。']
L += ['', '這份報告不會更新網頁。同步（apply）只更新這台電腦上的 HTML；線上網頁由另外的專案發布，不在這個 repo 進行。']
open(os.path.join(RUN, 'report.md'), 'w', encoding='utf-8').write('\n'.join(L) + '\n')
print('\n'.join(L))
