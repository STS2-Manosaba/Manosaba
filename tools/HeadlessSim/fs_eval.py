"""Failure-set evaluation: a ~6-minute combat A/B screen instead of a 1.5-hour full-run validation.
Replays every fight in <set_dir>/<Character>.json (made by fail_set.py) with a given policy (greedy play, --loss-depth).
usage: python -I fs_eval.py <tag> --set DIR [--policy p.json | --vals v.json] [--base TAG] [--runs 2] [--seed 1001]
                            [--par P] [--chunk 12] [--pot-cost 0.1] [--bin FS] [--parse-only]
                            [--extra "--pimc --pimc-log {JOB}.pimc.csv"]   ({JOB} = per-job file prefix)
utility per fight = win_rate + 0.5 - 0.5*mean(hp_loss) - pot_cost*mean(potions used, net)
  (losses score hp_loss 1 + enemy HP left fraction). Writes output/<tag>_fs.json; --base TAG prints the paired
  difference against output/<TAG>_fs.json (same set, seed and runs).
Build the set (sim built with this repo, room snapshots on):
  validate.ps1 -Runs 60 -Seed S -Asc 10 -Bin FS -ExtraA "--room-snapshots" ...   (or any `run ... --room-snapshots --json`)
  python -I fail_set.py output/fs_ho output/<val>/A_*.json --near 0.15 --sample 0.03
Calibration (2026-12-20, 2374 fights, runs 2): null change (w_damage x1.01) -0.0001 +- 0.0012; turning off rules that
helped full runs: gambit_rule -0.0099, vuln_rule -0.0043, hand_hits_first -0.0021 (same sign as full runs).
potion_judge off was +0.0206 with free potions (+0.20 potions per fight); break-even cost 0.103 per potion, so potion
rules still need a full-run check. A 20-weight CMA-ES tuned on one set did not carry over to another set: judge
changes on a set they were not tuned on."""
import json, os, subprocess, sys, time, glob, re, argparse

SIM = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(SIM, 'output')
DLL = os.path.join(SIM, 'bin', 'FS', 'net9.0', 'HeadlessSim.dll')   # Debug build output (ModLoader finds the mod dll from there)
POT_COST = float(os.environ.get('FS_POT_COST', '0.1'))   # utility charged per potion used (net)
LINE = re.compile(r'^F\s*(\d+) (\S+)\s+(\S+)\s+start .*?bot win (\d+)/(\d+).*?\| hl (-?[0-9.]+) n (\d+)(?: pu (-?[0-9.]+))?')


EXTRA = ''   # extra sim args; {JOB} is replaced by the job's file prefix


def _run(jobs, d, eid, policy_file, runs, seed, par, dll, tagsuf):
    procs, i = [], 0
    while i < len(jobs) or procs:
        while i < len(jobs) and len(procs) < par:
            ch, k, pf, _ = jobs[i]; i += 1
            args = ['dotnet', dll, 'replay', ch, '--spec', pf, '--runs', str(runs), '--seed', str(seed), '--asc', '10',
                    '--search', '0', '--loss-depth', '--policy', policy_file]
            base = os.path.join(d, f'r_{eid}_{ch}_{k}{tagsuf}')
            args += EXTRA.replace('{JOB}', base).split()
            lf = open(base + '.log', 'w', encoding='utf-8', errors='replace')
            ef = open(base + '.err', 'w', encoding='utf-8', errors='replace')
            p = subprocess.Popen(args, cwd=OUT, stdout=lf, stderr=ef, creationflags=0x00000040)
            p.fs = (lf, ef); procs.append(p)
        time.sleep(0.5)
        for p in procs:
            if p.poll() is not None: p.fs[0].close(); p.fs[1].close()
        procs = [p for p in procs if p.poll() is None]


def _parse(jobs, d, eid, tagsuf, res):
    """res[(ch, idx)] = row; specs in a job are matched to output lines in order by floor + encounter."""
    for ch, k, pf, part in jobs:
        fn = os.path.join(d, f'r_{eid}_{ch}_{k}{tagsuf}.log')
        txt = open(fn, encoding='utf-8', errors='replace').read().splitlines() if os.path.exists(fn) else []
        got = [m for m in (LINE.match(l) for l in txt) if m]; j = 0
        for off, s in enumerate(part):
            if j < len(got) and int(got[j].group(1)) == s['floor'] and got[j].group(3) == s['encounter']:
                m = got[j]; j += 1
                w, n, hl = int(m.group(4)), int(m.group(5)), float(m.group(6))
                pu = float(m.group(8)) if m.group(8) else 0.0
                res[(ch, k + off)] = {'pu': pu, 'ch': ch, 'act': s['act'], 'type': s['type'], 'enc': m.group(3), 'died': s.get('died', True),
                                      'kind': s.get('kind', ''), 'win': w / n, 'hl': hl, 'u': w / n + 0.5 - 0.5 * hl - POT_COST * pu}


def evaluate(tag, eid, policy_file, set_dir, runs=5, seed=1, par=11, chunk=6, dll=DLL, parse_only=False, retries=2):
    d = os.path.join(OUT, tag); os.makedirs(d, exist_ok=True)
    jobs, allspec = [], []
    for sf in sorted(glob.glob(os.path.join(set_dir, '*.json'))):
        specs = json.load(open(sf, encoding='utf-8'))
        ch = os.path.basename(sf)[:-5]
        for idx, s in enumerate(specs): allspec.append((ch, idx, s))
        for k in range(0, len(specs), chunk):
            part = specs[k:k + chunk]
            pf = os.path.join(d, f'spec_{ch}_{k}.json')
            json.dump(part, open(pf, 'w', encoding='utf-8'))
            jobs.append((ch, k, pf, part))
    res = {}
    if not parse_only: _run(jobs, d, eid, policy_file, runs, seed, par, dll, '')
    _parse(jobs, d, eid, '', res)
    for t in range(retries):
        miss = [(ch, idx, s) for ch, idx, s in allspec if (ch, idx) not in res]
        if not miss or parse_only: break
        rj = []
        for ch, idx, s in miss:
            pf = os.path.join(d, f'spec_{ch}_{idx}_r.json'); json.dump([s], open(pf, 'w', encoding='utf-8'))
            rj.append((ch, idx, pf, [s]))
        print(f'[fs_eval] {eid}: retry {len(miss)} fights (round {t + 1})', file=sys.stderr, flush=True)
        _run(rj, d, eid, policy_file, runs, seed, par, dll, f'_r{t}')
        _parse(rj, d, eid, f'_r{t}', res)
    rows = []
    for ch, idx, s in allspec:
        if (ch, idx) in res: rows.append(res[(ch, idx)])
        else:   # still crashing: count as a full loss so a crash-prone policy is not rewarded
            print(f'[fs_eval] {eid}: {ch} #{idx} F{s["floor"]} {s["encounter"]} failed, scored as loss', file=sys.stderr, flush=True)
            rows.append({'ch': ch, 'act': s['act'], 'type': s['type'], 'enc': s['encounter'], 'died': s.get('died', True),
                         'kind': s.get('kind', ''), 'win': 0.0, 'hl': 2.0, 'u': -0.5, 'failed': True})
    return rows


def summary(rows):
    def agg(rs): return (sum(r['u'] for r in rs) / len(rs), sum(r['win'] for r in rs) / len(rs), len(rs)) if rs else (0, 0, 0)
    out = {'all': agg(rows)}
    for key in sorted({(r['act'], r['type']) for r in rows}):
        out[f'a{key[0]}_{key[1]}'] = agg([r for r in rows if (r['act'], r['type']) == key])
    for ch in sorted({r['ch'] for r in rows}):
        out[ch] = agg([r for r in rows if r['ch'] == ch])
    return out


if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('tag'); ap.add_argument('--set', required=True)
    ap.add_argument('--policy'); ap.add_argument('--vals'); ap.add_argument('--runs', type=int, default=2)
    ap.add_argument('--seed', type=int, default=1001); ap.add_argument('--par', type=int, default=11); ap.add_argument('--chunk', type=int, default=12); ap.add_argument('--parse-only', action='store_true')
    ap.add_argument('--base'); ap.add_argument('--pot-cost', type=float); ap.add_argument('--bin', default='FS'); ap.add_argument('--extra', default='')
    a = ap.parse_args()
    if a.pot_cost is not None: POT_COST = a.pot_cost
    EXTRA = a.extra
    dll = os.path.join(SIM, 'bin', a.bin, 'net9.0', 'HeadlessSim.dll')
    pf = a.policy or os.path.join(OUT, 'policy.json')
    if a.vals:
        pol = json.load(open(pf, encoding='utf-8')); pol.update(json.load(open(a.vals, encoding='utf-8')))
        pf = os.path.join(OUT, a.tag + '_policy.json'); json.dump(pol, open(pf, 'w', encoding='utf-8'), indent=1)
    pf = os.path.abspath(pf)   # the sim runs with cwd = output/: a relative path would silently load the Spec defaults
    if not os.path.exists(pf): sys.exit(f'policy file not found: {pf}')
    a.set = os.path.abspath(a.set)
    t = time.time()
    rows = evaluate(a.tag, 'e', pf, a.set, a.runs, a.seed, a.par, a.chunk, dll=dll, parse_only=a.parse_only)
    for r in rows: r['u'] = r['win'] + 0.5 - 0.5 * r['hl'] - POT_COST * r.get('pu', 0.0)
    s = summary(rows)
    json.dump({'rows': rows, 'summary': s}, open(os.path.join(OUT, a.tag + '_fs.json'), 'w', encoding='utf-8'), indent=1)
    for k, (u, w, n) in s.items(): print(f'{k:24s} u {u:.4f} win {w:.3f} n {n}')
    if a.base:
        import statistics as st
        b = json.load(open(os.path.join(OUT, a.base + '_fs.json'), encoding='utf-8'))['rows']
        if len(b) != len(rows): sys.exit(f'base has {len(b)} fights, this run {len(rows)}')
        for r in b: r['u'] = r['win'] + 0.5 - 0.5 * r['hl'] - POT_COST * r.get('pu', 0.0)
        d = [x['u'] - y['u'] for x, y in zip(rows, b)]
        print(f'vs {a.base}: {st.fmean(d):+.4f} +- {st.stdev(d) / len(d) ** .5:.4f} (paired, {len(d)} fights, '
              f'{sum(abs(v) > 1e-9 for v in d)} changed; potions/fight {st.fmean(r.get("pu", 0) for r in rows):.3f} vs {st.fmean(r.get("pu", 0) for r in b):.3f})')
    print(f'time {time.time() - t:.0f}s')
