"""解析 SIM_TRACE 文字輸出，比較各角色每回合的輸出、格擋與目標選擇。
用法：python tools/HeadlessSim/turn_stats.py output/startrace/*.txt
指標（每回合平均）：
  in     敵方預告傷害          blk   回合結束格擋        leak  沒擋到的傷害 = max(0, in − blk)
  dmg    敵方總血量減少（到下回合開始，含格擋破除）   turns 每場回合數
  hpLoss 實際每回合掉血（含召喚物替擋等格檔以外的減傷）
  leakDef  有漏傷且手上仍有未打出的 Defend 類牌的回合比例（未檢查剩餘能量，是上限）
  split  多敵人回合中，攻擊分散到 ≥2 個目標且沒有擊殺任何敵人的比例
  focusLow 多敵人回合中，第一張單體攻擊打向「當下血量最低」敵人的比例
"""
import collections as C
import os
import re
import sys

T = re.compile(r'\s+T(\d+) HP (\d+) blk (\d+) E (\d+) incoming (\d+) enemies \[(.*)\] hand \[(.*)\]')
P = re.compile(r'\s+play (\w+) -> ?(\w*)')
END = re.compile(r'\s+end T\d+ HP (\d+) blk (\d+)')


def enemies(s):
    out = []
    for part in re.findall(r'(\w+) (\d+)\+(\d+) ([\w/]+)', s):
        out.append((part[0], int(part[1]) + int(part[2]), part[3]))
    return out


for path in sys.argv[1:]:
    name = os.path.basename(path).rsplit('.', 1)[0]
    S = C.defaultdict(list)
    turns_per_fight = []
    cur = None  # 目前回合
    prev_total = None
    fight_turns = 0
    for line in open(path, encoding='utf-8', errors='replace'):
        m = T.match(line)
        if m:
            t, hp, blk, e, inc = map(int, m.group(1, 2, 3, 4, 5))
            ens = enemies(m.group(6))
            hand = [h.strip() for h in m.group(7).split(',') if h.strip()]
            total = sum(x[1] for x in ens)
            if t == 1:
                if fight_turns: turns_per_fight.append(fight_turns)
                fight_turns = 0
                prev_total = None
            elif prev_total is not None and cur is not None:
                S['dmg'].append(max(0, prev_total - total))
                S['hpLoss'].append(max(0, cur['hp'] - hp))
                if cur['multi']:
                    alive_now = {x[0] for x in ens}
                    killed = len(cur['names']) > len(ens)
                    S['split'].append(1.0 if len(cur['targets']) >= 2 and not killed else 0.0)
            fight_turns = t
            prev_total = total
            cur = dict(hp=hp, inc=inc, hand=hand, plays=[], targets=set(), multi=len(ens) >= 2,
                       names=[x[0] for x in ens], ens=ens, first_low=None)
            continue
        m = P.match(line)
        if m and cur is not None:
            card, tgt = m.group(1), m.group(2)
            cur['plays'].append(card)
            if tgt:
                cur['targets'].add(tgt)
                if cur['multi'] and cur['first_low'] is None:
                    low = min(cur['ens'], key=lambda x: x[1])[0]
                    cur['first_low'] = 1.0 if tgt == low else 0.0
            continue
        m = END.match(line)
        if m and cur is not None:
            blk = int(m.group(2))
            S['in'].append(cur['inc']); S['blk'].append(blk)
            leak = max(0, cur['inc'] - blk); S['leak'].append(leak)
            if leak > 0:
                unplayed = C.Counter(cur['hand']) - C.Counter(cur['plays'])
                S['leakDef'].append(1.0 if any('Defend' in k for k in unplayed.elements()) else 0.0)
            if cur['multi'] and cur['first_low'] is not None:
                S['focusLow'].append(cur['first_low'])
    if fight_turns: turns_per_fight.append(fight_turns)

    def a(k):
        v = S[k]
        return sum(v) / len(v) if v else float('nan')
    print(f"{name:14} turns {sum(turns_per_fight)/max(1,len(turns_per_fight)):4.1f}  in {a('in'):5.1f}  blk {a('blk'):5.1f}  "
          f"leak {a('leak'):4.1f}  hpLoss {a('hpLoss'):4.1f}  dmg {a('dmg'):5.1f}  leakDef {a('leakDef'):.2f}  split {a('split'):.2f}  focusLow {a('focusLow'):.2f}  (n turns {len(S['in'])})")
