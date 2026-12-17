"""card_balance/check.ps1 的報告：把模擬結果整理成給開發者看的 report.md 與給 agent 讀的 report.json。

判讀依據（都用同一把尺：起始牌組單卡試煉的 Δ效用，效用 = 勝 1−損血比例、敗 −0.5）：
- 卡牌強度：與 mod 角色同稀有度卡牌的分布比較（tools/HeadlessSim/output/gauntlet_summary.csv）。
  < p25 偏弱、p25–p90 合理、p90–p95 偏強、> p95 過強。基礎卡用「多一張／少一張」邊際價值，與各角色起始卡比較。
- 角色整體：第一幕通關率、勝率、平均分（候選 − 基準，同種子配對，附標準誤）；並列出其他角色的第一幕通關率作參考。
用法：python report.py <run 目錄>
"""
import csv, glob, json, math, os, statistics, sys
sys.stdout.reconfigure(encoding='utf-8')
RUN = sys.argv[1]
SIM = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'HeadlessSim', 'output')
VANILLA = {'Ironclad', 'Silent', 'Defect', 'Regent', 'Necrobinder'}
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
dist = {}
gs = os.path.join(SIM, 'gauntlet_summary.csv')
if os.path.exists(gs):
    for r in csv.DictReader(open(gs, encoding='utf-8')):
        if r['character'] not in VANILLA:
            dist.setdefault(r['rarity'], []).append(float(r['delta_utility']))
for v in dist.values():
    v.sort()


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
gb, _ = gauntlet('base')


def picks(rs, card):
    off = sum(1 for r in rs for o in r.get('Offers', []) if card in o.split('|')[1].split('/'))
    return sum(r['Picks'].count(card) for r in rs), off


def basic(side):
    out = {}
    for f in glob.glob(os.path.join(RUN, f'vgauntlet_cb_*-{side}_*.csv')):
        acc = {}
        for r in csv.DictReader(open(f, encoding='utf-8')):
            acc.setdefault(r['card'], []).append(util(r['win'], r['hp_loss']) - util(r['base_win'], r['base_hp_loss']))
        for k in {k[:-2] for k in acc}:
            p, m = acc.get(k + '+1'), acc.get(k + '-1')
            if p and m:
                out[k] = (statistics.fmean(p) - statistics.fmean(m)) / 2
        out['_start_win'] = statistics.fmean(int(r['base_win']) for r in csv.DictReader(open(f, encoding='utf-8')))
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
     '## 角色整體', '', '| | 第一幕通關 | 勝率 | 平均層數 | 平均分 |', '|---|---|---|---|---|',
     f'| 基準 | {sb["act1"]:.1%} | {sb["win"]:.1%} | {sb["floor"]:.1f} | {sb["score"]:.2f} |',
     f'| 候選 | {sc["act1"]:.1%} | {sc["win"]:.1%} | {sc["floor"]:.1f} | {sc["score"]:.2f} |', '',
     f'- 平均分差 {dscore[0]:+.2f} ± {dscore[1]:.2f}（同種子配對）；第一幕通關差 {dact1:+.1%} ± {se_act1:.1%}。',
     f'- 起始牌組對第一幕遭遇勝率：基準 {bb.get("_start_win", float("nan")):.0%} → 候選 {bc.get("_start_win", float("nan")):.0%}。']
if ref:
    L.append('- 其他角色第一幕通關率（最近一次全角色比較，種子不同，只作量級參考）：' +
             '、'.join(f'{k} {v:.0%}' for k, v in sorted(ref.items(), key=lambda kv: -kv[1])))
L += ['', '## 卡牌強度', '', '| 卡 | 類型 | 基準 Δ | 候選 Δ | 同稀有度百分位 | 判定 | 被選／出現（基準被選） |', '|---|---|---|---|---|---|---|']
for r in card_rows:
    if r['kind'] == 'pool':
        L.append(f'| {r["card"]} | {r["rarity"]} | {r["base"]:+.3f} | {r["cand"]:+.3f} ± {r["se"]:.3f} | {r["pct"]:.0%} | {r["verdict"]} | {r["picks"]}／{r["offered"]}（{r["base_picks"]}） |')
    elif r['kind'] == 'basic':
        L.append(f'| {r["card"]} | 起始卡（邊際價值） | {r["base"]:+.3f} | {r["cand"]:+.3f} | — | {r["verdict"]} | — |')
    else:
        L.append(f'| {r["card"]} | — | — | — | — | {r["verdict"]} | — |')
L += ['', '判定尺度：同稀有度 mod 卡 < 25 百分位偏弱、25–90 合理、90–95 偏強、> 95 過強；起始卡邊際價值 > +0.13 偏強、> +0.24 過強（各角色核心起始卡約 +0.13～+0.24）。']

# ---- 整局強度（網頁主分數同一種測法）：冒險途中（第 2～35 層）拿到這張卡 vs 同種子沒拿，整局分數差 ----
MS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'card_score', 'output', 'midscan.json')


def run_delta(side):
    out = {}
    for f in glob.glob(os.path.join(RUN, f'midscan_{side}', '*.csv')):
        for r in csv.DictReader(open(f, encoding='utf-8')):
            if int(r['base_floor']) < int(r['add_floor']) and r['base_won'] != '1':
                continue   # 基準局沒活到加卡那一層：拿不到這張卡
            out.setdefault(r['card'], []).append(float(r['card_score']) - float(r['base_score']))
    return out


mc, mb = run_delta('cand'), run_delta('base')
if mc and os.path.exists(MS):
    ms = json.load(open(MS, encoding='utf-8'))
    med, sd = ms['meta']['median'], ms['meta']['sd']
    mch = med.get(CH, {})  # 每位角色各自校正
    rel = lambda d, rar: 1 + 0.4 * (d - mch.get(rar, mch.get('_all', 0))) / sd
    rar_of = {r['card']: r.get('rarity') for r in card_rows}
    allrel = sorted(x for k, e in ms['cards'].items() if k.startswith('mod|') for x in [e['run_rel']])
    L += ['', '## 整局強度（與網頁主分數相同測法）', '',
          '冒險途中（第 2～35 層隨機一層）把這張卡加進牌組，跑完整 A10；同種子沒拿這張卡的整局分數相減。強度 1.00 = 同角色（專屬＋共用）同稀有度卡的中位數。', '',
          '| 卡 | 基準 Δ 整局分數 | 候選 Δ 整局分數 | 候選強度（95% 區間） | 全 mod 卡百分位 | 判定 |', '|---|---|---|---|---|---|']
    res['run'] = {}
    for c in sorted(mc):
        m, se = mse(mc[c])
        b = statistics.fmean(mb[c]) if mb.get(c) else float('nan')
        rar = rar_of.get(c) or ''
        r_, lo, hi = rel(m, rar), rel(m - 1.96 * se, rar), rel(m + 1.96 * se, rar)
        p = sum(1 for x in allrel if x <= r_) / len(allrel) if allrel else float('nan')
        v = '偏強（區間整段 > 1.00）' if lo > 1 else '偏弱（區間整段 < 1.00）' if hi < 1 else '在誤差內'
        res['run'][c] = {'cand': m, 'se': se, 'base': b, 'rel': r_, 'lo': lo, 'hi': hi, 'pct': p, 'verdict': v}
        L.append(f'| {c} | {b:+.2f} | {m:+.2f} ± {se:.2f} | {r_:.2f}（{lo:.2f}～{hi:.2f}） | {p:.0%} | {v} |')
    L += ['', '整局強度包含整局影響（副作用、拖慢牌組、後期才發揮），是判斷太強／太弱的主要依據；上方「卡牌強度」是起始牌組戰鬥試煉，只作參考。']
    json.dump(res, open(os.path.join(RUN, 'report.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1, default=str)
open(os.path.join(RUN, 'report.md'), 'w', encoding='utf-8').write('\n'.join(L) + '\n')
print('\n'.join(L))
