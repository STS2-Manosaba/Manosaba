"""Step 2: value of taking each card (points of run score over skipping the reward), per character and act, from the runs of explore.py.

  python tools/card_values/fit.py --tag <name>[,<name2>] [--chars A,B] [--changed Card1,Card2] [--write]

The present table (output/pick_run_values.json) is the prior: a card keeps its old value where the new runs say little, and moves where they say much.
--changed   cards whose effect changed (or that are new): their old value is NOT used as a prior.
--write     write the bot's table and the web page's statistics; without it only the report is printed and the files go next to the runs.
Only the characters present in the runs are changed; all others keep their rows.

Run score = floors + 10 per boss + 30 for a win. Method:
 1 every reward decision of the runs -> (character, act, floor, HP, room, picks so far, offered cards, choice, random or not)
 2 the bot's own value of each offered card without the table (HeadlessSim xcpick) = "usual value": carries what the deck needs right now
 3 regression of the run score on the card taken (character x act, controls for the state before the choice), errors clustered by seed
 4 shrinkage towards the prior (line per act + card effect shared by the characters + character effect)
 5 random decisions only: slope, skip level and weight of the deck part; then a cross-fitted check (values from one half of the seeds, judged on the other)"""
import argparse, collections, ctypes, json, os, subprocess, sys, warnings
import numpy as np
from common import *
from card_sig import sigs

warnings.filterwarnings("ignore")
ap = argparse.ArgumentParser()
ap.add_argument("--tag", required=True)
ap.add_argument("--chars", default="")
ap.add_argument("--changed", default="")
ap.add_argument("--write", action="store_true")
ap.add_argument("--mod-bin", default=None)
ap.add_argument("--sim-values", default="", help="as in explore.py")
ap.add_argument("--extra", default="", help="as in explore.py")
ap.add_argument("--log", default="", help="write the report to this file instead of the screen")
ap.add_argument("--party", action="store_true", help="runs of two characters (explore_party.py); reads and writes the multiplayer table")
ap.add_argument("--size", type=int, default=2, help="with --party: players in a run. 4 = only the statistics for the web page (pick_stats_4p.json); the bot uses the two-player table")
ap.add_argument("--only-changed", action="store_true", help="--write the --changed cards only and leave the rows of all others (few runs made for these cards)")
ap.add_argument("--json", default="", help="write the statistics of all cards of these characters to this file")
a_ = ap.parse_args()
if a_.log:
    sys.stdout = open(a_.log, "w", encoding="utf-8")
dirs = [OUT / f"explore_{t}" for t in a_.tag.split(",")]
for d in dirs:
    if not d.is_dir():
        sys.exit(f"{d} does not exist: run explore.py --tag {d.name[8:]} first")
sel = names(a_.chars)
CHANGED = set(filter(None, a_.changed.split(",")))
if os.name == "nt":
    ctypes.windll.kernel32.SetPriorityClass(ctypes.windll.kernel32.GetCurrentProcess(), 0x40)
ROOM = {"Monster": 0, "Elite": 1, "Boss": 2}
NOT_CARDS = {k.split("|")[-1] for f in ("relic_char_values.json", "potion_values.json") for k in load(OUT / f)}
if a_.party:   # the single-player table is the starting point
    solo = load(TABLE)
    OLD = solo
    TABLE, STATS = (TABLE_MP, STATS_MP) if a_.size == 2 else (dirs[0] / "table_4p.txt", STATS_4P)
else:
    OLD = load(TABLE)

# ───────────── 1 decisions ─────────────
runs, dec = [], []      # runs: char, seed id, score, won, half, folder ; dec: run, act, floor, room, hp, picks, own copies, random, chosen, options, deck
seeds, files, dropped, stats = {}, 0, 0, collections.defaultdict(list)
for di, d in enumerate(dirs):
    for f in sorted(d.glob("*.json")):
        ch = f.name.split("_")[0]
        if not a_.party and ch not in sel:
            continue
        files += 1
        rows = load(f)
        for n_, r in enumerate(rows):
            mate = CH.index(rows[n_ ^ 1]["Character"]) + 1 if a_.party and a_.size == 2 else 0      # two rows a run; in a team of four one teammate says little
            if r["Character"] not in sel:
                continue
            off = r.get("Offers") or []
            if not off:
                continue
            if r.get("ErrorMessages") or r.get("Errors", 0) > 0:
                dropped += 1
                continue
            c = CH.index(r["Character"])
            score = r["Floor"] + 10 * r["BossesKilled"] + 30 * r["Won"]
            stats[r["Character"]].append((score, int(r["Won"]), r["Floor"]))
            fights, shop = {}, []
            for x in r["Rooms"]:
                if x["Type"] in ROOM and x["HpAfter"] > 0:
                    fights.setdefault(x["Act"], []).append((x["Floor"], ROOM[x["Type"]], x["HpAfter"]))
                det = x.get("Detail") or ""
                if det.startswith("bought"):
                    shop += [(x["Floor"], n) for n in det[7:].split(",") if n and n not in NOT_CARDS and not n.endswith("Potion")]
            by = {}
            for o in off:
                p = o.split("|")
                if p[0].split("-")[0].isdigit():
                    by.setdefault(int(p[0].split("-")[0]), []).append(p)
            q = seeds.setdefault((c, r["Seed"]), len(seeds))
            ri = len(runs)
            runs.append((c, q, score, int(r["Won"]), (q * 2654435761 % 2 ** 32 >> 9) % 2, di * 20 + mate))
            deck, own, picks = [], collections.Counter(), 0
            shop.sort()
            for act, L in sorted(by.items()):
                C = fights.get(act, []) or [(17 * (act - 1) + 1, 3, 40)]
                for i, p in enumerate(L):
                    same = len(L) == len(C)
                    fl, room, hp = C[i] if same else C[min(len(C) - 1, i * len(C) // len(L))]
                    while shop and shop[0][0] < fl:
                        n = shop.pop(0)[1]
                        if n == "remove":
                            picks -= 1
                            deck.append("-")
                        else:
                            picks += 1
                            own[n] += 1
                            deck.append(n)
                    opts = tuple(x for x in p[1].split("/") if x)[:4]
                    ch_, rnd = p[2], int(p[3]) if len(p) > 3 else 0
                    if ch_ == "sacrifice":
                        ch_, rnd = "-", 2
                    if act <= 3 and rnd != 2:
                        dec.append((ri, act - 1, fl, room if same else 3, hp, picks, own[ch_] if ch_ != "-" else 0, rnd, ch_, opts, tuple(deck), tuple(own[x] for x in opts)))
                    if ch_ != "-":
                        picks += 1
                        own[ch_] += 1
                        deck.append(ch_)
if not runs:
    sys.exit("no runs found")
R = np.array([r[:6] for r in runs], float)
present = sorted({int(r[0]) for r in runs})
print(f"{files} files, {len(runs)} runs ({dropped} with errors left out), win {R[:, 3].mean():.3f}, decisions {len(dec)}, random {sum(d[7] == 1 for d in dec)}")
for c in present:
    n = int((R[:, 0] == c).sum())
    if n < 1000:
        print(f"  WARNING {CH[c]}: only {n} runs; 1800 are recommended, fewer leave most cards at their old value" if not a_.json else f"  {CH[c]}: {n} runs (quick check; the changed cards do not use an old value)")
ids = {"-": 0}
for d in dec:
    for x in d[9]:
        ids.setdefault(x, len(ids))
    ids.setdefault(d[8], len(ids))
nm = sorted(ids, key=ids.get)
D = np.array([[d[0], d[1], d[2], d[3], d[4], d[5], d[6], d[7], ids[d[8]]] for d in dec], int)     # run act floor room hp picks own random chosen
RUN, ACT, FL, RM, HP, NP, OWN, RND, CHO = range(9)
DC = R[D[:, RUN], 0].astype(int)
DS = R[D[:, RUN], 1].astype(int)
DH = R[D[:, RUN], 4].astype(int)
DY = R[D[:, RUN], 2]

# ───────────── 2 usual value of the cards without the table ─────────────
pol, chp = dirs[0] / "fit_policy.txt", dirs[0] / "fit_char.txt"
save(dict(load(OUT / "policy.json"), pick_run_values=0), pol)
save({c: {k: v for k, v in x.items() if k != "pick_run_values"} for c, x in load(OUT / "policy_char.json").items()}, chp)


def xcpick(spec):
    """-> per entry (threshold, {card: value}) or None"""
    out = [None] * len(spec)
    if a_.size > 2:       # not needed there
        return out
    for q in range(0, len(spec), 20000):
        f = dirs[0] / "fit_spec.txt"
        save(spec[q:q + 20000], f)
        r = subprocess.run(["dotnet", str(BIN / "HeadlessSim.dll"), "xcpick", "X", "--spec", str(f), "--policy", str(pol), "--char-policy", str(chp), *(["--sim-values", a_.sim_values] if a_.sim_values else []), *a_.extra.split()], cwd=OUT, env=env(a_.mod_bin),
                           capture_output=True, text=True, encoding="utf-8", errors="replace", creationflags=IDLE)
        n = 0
        for l in r.stdout.splitlines():
            p = l.split("|")
            if p[0] == "XP" and p[2] != "err":
                out[q + int(p[1])] = (float(p[2]), {x.split("=")[0]: float(x.split("=")[1].split(":")[0]) for x in p[3].split(",") if x})
                n += 1
        if not n:
            sys.exit("xcpick gave no values:\n" + r.stdout[-1500:] + r.stderr[-1500:])
        print(f"  usual values: {q + len(spec[q:q + 20000])}/{len(spec)} decks", flush=True)
    return out


if not (BIN / "HeadlessSim.dll").exists():
    build()
PARTY = {"party": 1} if a_.party else {}
rnd = np.nonzero(D[:, RND] == 1)[0]
uniq, spec, where = {}, [], np.zeros(len(rnd), int)
for j, i in enumerate(rnd):
    d = dec[i]
    k = (int(DC[i]), d[1], d[10], d[9])
    if k not in uniq:
        uniq[k] = len(spec)
        spec.append({"character": CH[k[0]], "start": 1, "act": d[1] + 1, "deck": ["AscendersBane", *d[10]], "relics": [], "offered": list(d[9]), **PARTY})
    where[j] = uniq[k]
# usual value of every card of the pool: average over decks of the runs themselves (12 decks per character and act)
rng = np.random.default_rng(1)
pool = {c: sorted({nm[k] for k, n in collections.Counter(ids[x] for i in np.nonzero(DC == c)[0] for x in dec[i][9]).items() if n >= 10 and k and nm[k] not in REALTIME}) for c in present}
mark = []
for c in present:
    for act in range(3):
        q = np.nonzero((DC == c) & (D[:, ACT] == act))[0]
        for i in rng.choice(q, min(12, len(q)), replace=False) if len(q) else []:
            mark.append((c, act, len(spec)))
            spec.append({"character": CH[c], "start": 1, "act": act + 1, "deck": ["AscendersBane", *dec[i][10]], "relics": [], "offered": pool[c], **PARTY})
XP = xcpick(spec)
acc, thr = collections.defaultdict(list), collections.defaultdict(list)
for c, act, i in mark:
    if XP[i]:
        thr[act].append(XP[i][0])
        for k, v in XP[i][1].items():
            acc[c, k, act].append(v)
USUAL = {k: float(np.mean(v)) for k, v in acc.items()}
TH = [float(np.mean(thr[x])) if thr[x] else 1.2 for x in range(3)]

# ───────────── 3 regression ─────────────


def onehot(cols, dense=None):
    n = len(cols[0][0])
    X = np.zeros((n, sum(m for _, m in cols) + (0 if dense is None else dense.shape[1])), np.float32)
    o = 0
    for idx, m in cols:
        ok = idx >= 0
        X[np.nonzero(ok)[0], o + idx[ok]] = 1
        o += m
    if dense is not None:
        X[:, o:] = dense
    return X


def demean(X, g):
    n = np.bincount(g)
    for j in range(X.shape[1]):
        X[:, j] -= (np.bincount(g, X[:, j]) / np.maximum(1, n))[g]
    return X


def state(d):
    act, hp, np_ = d[:, ACT], np.clip(d[:, HP] // 10, 0, 9), np.clip(d[:, NP], 0, 29) // 2
    return [(np.clip(d[:, FL], 0, 52), 53), (act * 10 + hp, 30), (act * 4 + d[:, RM], 12), (act * 15 + np_, 45)]


def solve(X, y, cl, keep, ridge=1e-2):
    A = np.linalg.inv((X.T @ X).astype(float) + ridge * np.eye(X.shape[1]))
    b = A @ (X.T @ y).astype(float)
    r = y - X @ b
    q = np.unique(cl, return_inverse=True)[1]
    U = X @ A[keep].T.astype(np.float32) * r[:, None]
    S = np.stack([np.bincount(q, U[:, j]) for j in range(len(keep))], 1)
    return b[keep], (S ** 2).sum(0) ** .5


def values(c, half=None, minn=25):
    """-> {(card, act): (points, se, n)}, duplicates (points, se)"""
    m = DC == c if half is None else (DC == c) & (DH == half)
    d = D[m]
    if len(d) < 300:
        return {}, (np.zeros(3), np.full(3, 9.))
    key = d[:, CHO] * 3 + d[:, ACT]
    n = np.bincount(key, minlength=3 * len(nm))
    ks = [k for k in np.nonzero(n >= minn)[0] if k >= 3]
    mp = np.full(len(n), -1)
    mp[ks] = np.arange(len(ks))
    t = d[:, CHO] > 0
    dup = np.where(t, np.clip(d[:, OWN], 0, 3), 0) - 1
    mu = [d[d[:, ACT] == i, NP].mean() if (d[:, ACT] == i).any() else 0 for i in range(3)]
    size = np.stack([(d[:, ACT] == i) * t * (d[:, NP] - mu[i]) for i in range(3)], 1).astype(np.float32)
    X = onehot([(mp[key], len(ks)), (np.where(t & (mp[key] < 0), 0, -1), 1), (dup, 3)] + state(d), size)
    # the runs of one folder were played with one bot: folders are compared only with themselves
    g = np.unique(R[d[:, RUN], 5], return_inverse=True)[1]
    X = demean(X, g)
    y = DY[m] - DY[m].mean()
    b, s = solve(X, y, DS[m], np.arange(len(ks) + 4))
    return {(nm[k // 3], int(k % 3)): (b[i], s[i], int(n[k])) for i, k in enumerate(ks)}, (b[len(ks) + 1:], s[len(ks) + 1:])


if a_.party and a_.size > 2:
    # One card moves the result of a team of four about a quarter as much as that of a pair: measured alone the strengths are mostly noise (12/29: two
    # halves of 6500 runs correlate 0.14; two players 0.74), but the order is nearly the one of two players, which predicts them as well as any
    # measurement could. So: strength = slope x points with two players + a bonus for power cards (long fights), moved a little by the runs of four.
    two = load(STATS_MP)["cards"]
    kind = {(c["pool"], c["name"]): c.get("type") for c in load(STATS.parent / "data.json")["cards"]}
    mean = lambda v, k: ((v[k, 0][0] + v[k, 1][0]) / 2, (v[k, 0][1] ** 2 + v[k, 1][1] ** 2) ** .5 / 2)
    rows, base = [], {}
    for c in present:
        full, h0, h1 = values(c)[0], values(c, 0)[0], values(c, 1)[0]
        ks = [k for k in {k for k, _ in full} if k not in REALTIME and f"{CH[c]}|{k}" in two and all((k, x) in full for x in (0, 1))]
        x = np.array([[two[f"{CH[c]}|{k}"][0], float((kind.get((CH[c], k)) or kind.get(("Common", k))) == "Power")] for k in ks])
        y = np.array([mean(full, k) for k in ks])
        base[c] = float(np.average(y[:, 0], weights=1 / (y[:, 1] ** 2 + .5)))      # the average card against skipping
        for i, k in enumerate(ks):
            halves = [mean(h, k)[0] if all((k, z) in h for z in (0, 1)) else np.nan for h in (h0, h1)]
            rows.append((c, k, *(x[i] - x.mean(0)), y[i, 0] - y[:, 0].mean(), y[i, 1], *halves))
    A = np.array([r_[2:] for r_ in rows], float)
    cs = np.array([r_[0] for r_ in rows])
    w = 1 / (A[:, 3] ** 2 + .1)
    b = np.linalg.solve((A[:, :2] * w[:, None]).T @ A[:, :2], (A[:, :2] * w[:, None]).T @ A[:, 2])
    m = A[:, :2] @ b
    ok = np.isfinite(A[:, 4:]).all(1)
    res = [A[ok, 4 + h] - m[ok] for h in (0, 1)]
    for v in res:
        for c in present:
            v[cs[ok] == c] -= v[cs[ok] == c].mean()
    tau = max(.03, float((res[0] * res[1] * w[ok] ** 2).sum() / (w[ok] ** 2).sum()))      # what is really different with four, free of noise
    print(f"four players: slope on the two-player points {b[0]:.3f}, power cards {b[1]:+.2f}; own variance {tau:.3f}, explained {m.var():.3f}, noise {np.mean(A[:, 3] ** 2):.2f}")
    W = {"cards": {}, "base": {CH[c]: {"n": len(stats[CH[c]]), "win": round(float(np.mean([v[1] for v in stats[CH[c]]])), 4)} for c in present}, "from_two": round(float(b[0]), 3)}
    seen = collections.Counter((int(c), nm[int(k)]) for c, k in zip(DC, D[:, CHO]) if k)
    # all that team_update.py needs to turn a new two-player value into one for four players, without these runs
    share = {c: float(np.mean([(kind.get((CH[c], k)) or kind.get(("Common", k))) == "Power" for q, k, *_ in rows if q == c])) for c in present}
    W["model"] = {"slope": round(float(b[0]), 4), "power": round(float(b[1]), 4), "tau": round(tau, 4), "chars": {
        CH[c]: {"two": round(float(np.mean([two[f"{CH[c]}|{k}"][0] for q, k, *_ in rows if q == c])), 4), "power": round(share[c], 4), "base": round(base[c], 4)} for c in present}}
    level = {c: np.mean([two[f"{CH[c]}|{k}"][0] for q, k, *_ in rows if q == c]) for c in present}
    est = {(c, k): m[i] + tau / (tau + A[i, 3] ** 2) * (A[i, 2] - m[i]) for i, (c, k, *_) in enumerate(rows)}
    err = {(c, k): (tau * A[i, 3] ** 2 / (tau + A[i, 3] ** 2)) ** .5 for i, (c, k, *_) in enumerate(rows)}
    for key, v in two.items():
        c, k = CH.index(key.split("|")[0]), key.split("|")[1]
        if c not in present:
            continue
        a, e = (est[c, k], err[c, k]) if (c, k) in est else (b[0] * (v[0] - level[c]), tau ** .5)
        W["cards"][key] = [round(float(a) + base[c], 3), round(float((e ** 2 + (b[0] * v[1]) ** 2) ** .5), 3), 0, {f"act{x}": {"n": 0, "d": 0, "se": 0} for x in (1, 2, 3)}, seen[c, k]]
    W["sig"] = sigs(load(STATS.parent / "data.json"), W["cards"])
    save(W, STATS if a_.write else dirs[0] / "stats_new.txt")
    print(f"{len(W['cards'])} cards ->", STATS if a_.write else dirs[0] / "stats_new.txt")
    sys.exit()


# ───────────── 4 shrinkage ─────────────


def prior(c, k, act):
    """old points of the card; a changed or new card: what the old table says about cards with this usual value"""
    row = OLD.get(CH[c], {}).get(k)
    if row and k not in CHANGED:
        return row[act]
    ln, u = OLD.get(CH[c], {}).get("#line"), USUAL.get((c, k, act))
    return None if ln is None or u is None else float(np.clip(ln[2 * act] + ln[2 * act + 1] * (u - TH[act]), -8, 8))


def psd(M, lo=0.05):
    w, U = np.linalg.eigh((M + M.T) / 2)
    return U @ np.diag(np.maximum(w, lo)) @ U.T


def shrink(E, say=False):
    """{c: {(card, act): (points, se, n)}} -> {(c, card, act): (posterior points, sd)}"""
    line, res, SL, IC = {}, collections.defaultdict(dict), {}, {}
    for act in range(3):         # one slope per act over all characters first, every character then stays close to it
        xx = xy = 0.
        ic = []
        for c in E:
            q = [(prior(c, k, act), v) for (k, x), v in E[c].items() if x == act and prior(c, k, act) is not None]
            if len(q) < 5:
                continue
            x, y = np.array([p for p, _ in q]), np.array([v[0] for _, v in q])
            w = 1 / (np.array([v[1] for _, v in q]) ** 2 + 1)
            mx, my = np.average(x, weights=w), np.average(y, weights=w)
            ic.append((mx, my))
            xx += (w * (x - mx) ** 2).sum()
            xy += (w * (x - mx) * (y - my)).sum()
        SL[act] = (xy + 1 / .09) / (xx + 1 / .09)
        IC[act] = float(np.mean([v - SL[act] * u for u, v in ic])) if ic else 0.
    for c in E:
        for act in range(3):
            q = [(k, prior(c, k, act), v) for (k, x), v in E[c].items() if x == act and prior(c, k, act) is not None]
            if len(q) < 5:
                line[c, act] = (IC[act], SL[act])
                continue
            x, y, s2, t2 = np.array([z[1] for z in q]), np.array([z[2][0] for z in q]), np.array([z[2][1] ** 2 for z in q]), 4.
            X = np.c_[np.ones(len(x)), x]
            for _ in range(20):
                w = 1 / (s2 + t2)
                b = np.linalg.solve((X * w[:, None]).T @ X + np.diag([1 / .49, 1 / .01]), (X * w[:, None]).T @ y + np.array([IC[act] / .49, SL[act] / .01]))
                t2 = max(0.3, np.average((y - X @ b) ** 2 - s2, weights=w))
            line[c, act] = tuple(b)
            for z, r in zip(q, y - X @ b):
                res[z[0]][c, act] = (r, z[2][1] ** 2 + .01)
    # cards of several characters: their change is a shared part (SC) and a part of the character (SI); cards of one character have one variance of their own (SO)
    T, W, TC, WC, TO, WO = (np.zeros((3, 3)) for _ in range(6))
    for d in res.values():
        L = list(d.items())
        one = len({c for c, _ in d}) == 1
        for i, ((c, x), (z, s)) in enumerate(L):
            for (c2, x2), (z2, s2) in L[i:]:
                w = 1 / ((s + 4) * (s2 + 4))
                p, q = min(x, x2), max(x, x2)
                if one:
                    TO[p, q] += w * (z * z2 - (s if x == x2 else 0))
                    WO[p, q] += w
                elif c == c2:
                    T[p, q] += w * (z * z2 - (s if x == x2 else 0))
                    W[p, q] += w
                else:
                    TC[p, q] += w * z * z2
                    WC[p, q] += w
    sym = lambda A, B: (lambda M: np.triu(M) + np.triu(M, 1).T)(A / np.maximum(1e-12, B))
    SC = psd(sym(TC, WC)) if len(E) > 1 else np.eye(3) * .05
    SI = psd(sym(T, W) - SC, .1)
    SO = psd(sym(TO, WO), .3)
    if say:
        print("  change against the old table, sd by act: shared by the characters", np.sqrt(np.diag(SC)).round(2), "of one character", np.sqrt(np.diag(SI)).round(2), "own cards", np.sqrt(np.diag(SO)).round(2),
              "| slope new on old", [round(float(SL[x]), 2) for x in range(3)])
    post = {}
    for k in {k for c in E for k in pool[c]}:
        L = [(c, x) for c in E if k in pool[c] for x in range(3)]
        d = res.get(k, {})
        o = list(d)
        # a changed card has no old value worth keeping: its effect may be anything
        big = 25. if k in CHANGED or not any(k in OLD.get(CH[c], {}) for c in E) else 0.
        single = len({c for c, _ in L}) == 1
        C = lambda A, B: np.array([[SO[x, z] + big if single else SC[x, z] + (SI[x, z] if c == e else 0) + big for e, z in B] for c, x in A]).reshape(len(A), len(B))
        v = np.diag(C(L, L))
        mm = np.zeros(len(L))
        if o:
            K = C(L, o) @ np.linalg.inv(C(o, o) + np.diag([d[i][1] for i in o]))
            mm, v = K @ np.array([d[i][0] for i in o]), v - np.einsum("ij,ij->i", K, C(L, o))
        for (c, x), y, z in zip(L, mm, v):
            p = prior(c, k, x)
            if p is not None:
                post[c, k, x] = (line[c, x][0] + line[c, x][1] * p + y, max(0, z) ** .5)
    return post


# ───────────── 5 random decisions ─────────────
r_ = D[rnd]
rc, rs, rh, ra = DC[rnd], DS[rnd], DH[rnd], r_[:, ACT]
opt = np.array([[ids[x] for x in dec[i][9]] + [0] * (4 - len(dec[i][9])) for i in rnd])
pos = opt > 0
no = pos.sum(1)
chosen = np.where(r_[:, CHO] == 0, -1, (opt == r_[:, CHO][:, None]).argmax(1))
OV = np.full((len(rnd), 4), np.nan)        # usual-value part of every option now
TV = np.full(len(rnd), np.nan)
for j, i in enumerate(rnd):
    x = XP[where[j]]
    if x:
        TV[j] = x[0]
        for m, k in enumerate(dec[i][9]):
            if k in x[1]:
                OV[j, m] = x[1][k]
U = np.array([[USUAL.get((int(c), nm[o], int(x)), np.nan) if o else np.nan for o in op] for c, x, op in zip(rc, ra, opt)])
own = np.array([[*dec[i][11], *[0] * (4 - len(dec[i][11]))] for i in rnd])
# score minus what the state before the decision predicts
X = demean(onehot(state(D) + [(DC * 3 + D[:, ACT], 39), (DC * 10 + np.clip(D[:, HP] // 10, 0, 9), 130), (DC * 8 + np.clip(D[:, NP], 0, 23) // 3, 104)]), DC)
y0 = DY - (np.bincount(DC, DY, 13) / np.maximum(1, np.bincount(DC, minlength=13)))[DC]
RES = (y0 - X @ np.linalg.solve((X.T @ X).astype(float) + np.eye(X.shape[1]), (X.T @ y0).astype(float)))[rnd]
del X
ii = np.arange(len(rnd))
cen = lambda M: np.where(chosen >= 0, np.nan_to_num(M[ii, chosen.clip(0)]), 0) - np.nan_to_num(np.where(pos, M, 0)).sum(1) / (no + 1)
take = (chosen >= 0) - no / (no + 1)


def reg(X, y, cl):
    A = np.linalg.inv(X.T @ X + 1e-9 * np.eye(X.shape[1]))
    b = A @ X.T @ y
    q = np.unique(cl, return_inverse=True)[1]
    S = np.array([np.bincount(q, X[:, j] * (y - X @ b)) for j in range(X.shape[1])])
    return b, np.diag(A @ S @ S.T @ A) ** .5


def option_values(post):
    return np.array([[post.get((int(c), nm[o], int(x)), (np.nan,))[0] if o else np.nan for o in op] for c, x, op in zip(rc, ra, opt)])


def calibrate(V, m0, say=False):
    Q = np.clip(OV - U, -1, 1)
    m = m0 & np.isfinite(np.where(pos, V, 0)).all(1) & np.isfinite(np.where(pos, Q, 0)).all(1)
    X = np.stack([cen(V) * (ra == j) for j in range(3)] + [cen(Q) * (ra == j) for j in range(3)] + [take * (ra == j) for j in range(3)], 1)
    b, s = reg(X[m], RES[m], rs[m])
    s = np.maximum(s, 1e-3)
    mix = lambda e, se, mu, sd: float((e / se ** 2 + mu / sd ** 2) / (1 / se ** 2 + 1 / sd ** 2))
    k = dict(slope=[mix(b[j], s[j], 1, .1) for j in range(3)], dyn=[max(0., mix(b[3 + j], s[3 + j], 2, 2)) for j in range(3)], level=[-mix(b[6 + j], s[6 + j], 0, 2) for j in range(3)])
    if say:
        print(f"  random decisions used {m.sum()}; act 1/2/3: slope on the value (1 = right) {b[:3].round(2)} ~ {s[:3].round(2)}, deck part {b[3:6].round(2)} ~ {s[3:6].round(2)}, taking against skipping {b[6:].round(2)} ~ {s[6:].round(2)}")
    return k, m


def points(V, k):
    return np.where(pos, np.nan_to_num(V) * np.array(k["slope"])[ra][:, None] + np.array(k["dyn"])[ra][:, None] * np.nan_to_num(np.clip(OV - U, -1, 1)) - np.array(k["level"])[ra][:, None], -99)


print("values")
fitv = {c: values(c) for c in present}
for v, _ in fitv.values():      # known to the regression, but no result and no part of the spread of the cards
    for k in [k for k in v if k[0] in REALTIME]:
        del v[k]
post = shrink({c: v[0] for c, v in fitv.items()}, True)
ALL = np.ones(len(rnd), bool)
V = option_values(post)
cal, ok = calibrate(V, ALL, True)
# table, "take the best option above 0" by the values of the other half of the seeds, against the present table
halves = [shrink({c: {k: v for k, v in values(c, h)[0].items() if k[0] not in REALTIME} for c in present}) for h in (0, 1)]
HV = [option_values(p) for p in halves]
HP_ = [points(HV[h], calibrate(HV[h], rh == h)[0]) for h in (0, 1)]
old = np.array([[(lambda row, c=int(c), x=int(x): (row[x] if row else -1e9))(OLD.get(CH[int(c)], {}).get(nm[o])) if o else -1e9 for o in op] for c, x, op in zip(rc, ra, opt)])
od = np.where(old.max(1) > 0, old.argmax(1), -1)
new, model = np.zeros(len(rnd), int), np.zeros(len(rnd))
for h in (0, 1):
    m = rh != h
    n = np.where(HP_[h].max(1) > 0, HP_[h].argmax(1), -1)
    val = lambda s: np.where(s >= 0, HP_[1 - h][ii, s.clip(0)], 0)
    new[m], model[m] = n[m], (val(n) - val(od))[m]
direct = (no + 1) * ((chosen == new) * 1. - (chosen == od)) * RES
per = np.array([(D[:, ACT] == j).sum() / len(runs) for j in range(3)])
g = [direct[ok & (ra == j)] for j in range(3)]
se = [(np.bincount(np.unique(rs[ok & (ra == j)], return_inverse=True)[1], g[j]) ** 2).sum() ** .5 / max(1, len(g[j])) for j in range(3)]
print("check on unseen seeds: new values against the present table, points per run")
print(f"  by the values of the other half {sum(model[ok & (ra == j)].mean() * per[j] for j in range(3)):+.1f}; by the random choices alone {sum(x.mean() * p for x, p in zip(g, per)):+.1f} ~ {sum((s * p) ** 2 for s, p in zip(se, per)) ** .5:.1f}; choice changed {np.mean((new != od)[ok]):.0%}")
kk = [k for k in post if k in halves[0] and k in halves[1]]
print("  agreement of the two halves, act 1/2/3:", [round(float(np.corrcoef([halves[0][k][0] for k in kk if k[2] == j], [halves[1][k][0] for k in kk if k[2] == j])[0, 1]), 2) for j in range(3)])

# ───────────── output ─────────────
T = {c: dict(v) for c, v in OLD.items()}
for c in present:
    row = {}
    for k in pool[c]:
        if all((c, k, x) in post and (c, k, x) in USUAL for x in range(3)):
            row[k] = [round(post[c, k, x][0] * cal["slope"][x] - cal["level"][x], 2) for x in range(3)] + [round(USUAL[c, k, x], 3) for x in range(3)]
    keep = {k: v for k, v in OLD.get(CH[c], {}).items() if k[0] != "#" and k not in row and k not in CHANGED}      # not offered in these runs
    ln = []
    for x in range(3):
        u, v = np.array([row[k][3 + x] for k in row]) - TH[x], np.array([row[k][x] for k in row])
        p = np.polyfit(u, v, 1)
        ln += [round(float(p[1]), 2), round(float(p[0]), 2)]
    d1, s1 = fitv[c][1]
    d0 = np.array(OLD.get(CH[c], {}).get("#dup", [0, 0, 0]), float)
    dup = (d0 / .25 + d1 / s1 ** 2) / (1 / .25 + 1 / s1 ** 2)
    T[CH[c]] = {**row, **keep, "#line": ln, "#dup": [round(float(z), 2) for z in np.minimum.accumulate(np.minimum(0, dup))],
                "#dyn": [round(z, 2) for z in cal["dyn"]], "#size": [0.0, 20.0, 0.0, 20.0, 0.0, 20.0]}
L = sorted(((T[CH[c]][k][x] - OLD[CH[c]][k][x], CH[c], k, x + 1, post[c, k, x][1]) for c in present for k in pool[c] for x in (0, 1)
            if k in T[CH[c]] and k in OLD.get(CH[c], {}) and (c, k, x) in post), key=lambda z: -abs(z[0]))
print("largest changes against the present table:")
for d_, c, k, x, s in L[:12]:
    print(f"  {c:16s} {k:28s} act {x}: {OLD[c][k][x - 1]:+.1f} -> {T[c][k][x - 1]:+.1f} (sd {s:.1f})")
for k in sorted(CHANGED):
    for c in present:
        if k in T[CH[c]]:
            v = T[CH[c]][k]
            pct = [round(100 * np.mean([z[x] < v[x] for q, z in T[CH[c]].items() if q[0] != "#"])) for x in range(3)]
            n = [fitv[c][0].get((k, x), (0, 0, 0))[2] for x in range(3)]
            print(f"  CHANGED {CH[c]} {k}: {v[0]:+.1f} / {v[1]:+.1f} / {v[2]:+.1f} points in act 1 / 2 / 3 (sd {post[c, k, 0][1]:.1f}), better than {pct[0]}% / {pct[1]}% / {pct[2]}% of the character's cards; taken {n} times")
        elif k not in pool[c]:
            print(f"  CHANGED {CH[c]} {k}: never offered in these runs")
# statistics for the web page (tools/card_score/merge_midscan.py): points per act, mean of act 1 and 2 as before (cards added at floors 2-35)
W = load(STATS) if STATS.exists() else {"cards": {}, "base": {}}
for c in present:
    s = np.array(stats[CH[c]], float)
    kwin = float(np.cov(s[:, 0], s[:, 1])[0, 1] / s[:, 0].var()) if s[:, 0].var() > 0 else 0      # win rate per point of score
    b0 = (float(s[:, 0].mean()), float(s[:, 1].mean()))
    W["base"][CH[c]] = {"n": len(s), "win": round(b0[1], 4), "score": round(b0[0], 2), "floor": round(float(s[:, 2].mean()), 2)}
    for key in [z for z in W["cards"] if z.startswith(CH[c] + "|")]:
        del W["cards"][key]
    for k in pool[c]:
        if k not in T[CH[c]]:
            continue
        p, sd = T[CH[c]][k], [post[c, k, x][1] for x in range(3)]
        n = [fitv[c][0].get((k, x), (0, 0, 0))[2] for x in range(3)]
        if sum(n) < MIN_TAKEN:   # (almost) never offered: the number would only be the old estimate; not_offered.py lists it for the mid-run scan
            continue
        dl = (p[0] + p[1]) / 2
        W["cards"][f"{CH[c]}|{k}"] = [round(dl, 3), round((sd[0] ** 2 + sd[1] ** 2) ** .5 / 2, 3), round(dl * kwin, 4),
                                      {f"act{x + 1}": {"n": n[x], "d": round(p[x], 3), "se": round(sd[x], 3)} for x in range(3)}, sum(n),
                                      round(b0[0] + dl, 2), round(min(1, max(0, b0[1] + dl * kwin)), 4), round(b0[1], 4)]
if a_.party and a_.size == 2:
    # The bot plays with half the single-player value and half the order measured in a party, brought to the level and spread of the single-player
    # table. Tested 12/27 in 3100 runs of pairs: the party values alone -2.7 +- 0.6 points a run against the single-player table (the bot skipped too
    # often), this mixture +2.0 +- 0.6. The statistics for the web page stay the pure party measurement.
    for c in present:
        a, b = solo[CH[c]], T[CH[c]]
        both = [k for k in b if k in a and k[0] != "#"]
        m = [(np.mean([a[k][x] for k in both]), np.mean([b[k][x] for k in both]), np.std([a[k][x] for k in both]), np.std([b[k][x] for k in both])) for x in range(3)]
        mix = {k: list(v) for k, v in a.items() if k[0] == "#"}
        for k, v in b.items():
            if k[0] != "#":
                n = [m[x][0] + min(1.6, m[x][2] / max(.3, m[x][3])) * (v[x] - m[x][1]) for x in range(3)]
                mix[k] = [round(float((n[x] + a[k][x]) / 2 if k in a else n[x]), 2) for x in range(3)] + list(v[3:])
        T[CH[c]] = mix
save(T, dirs[0] / "table_new.txt")
save(W, dirs[0] / "stats_new.txt")
if a_.json:
    save({k: v for k, v in W["cards"].items() if k.split("|")[0] in {CH[c] for c in present}}, a_.json)
if a_.party:
    W["sig"] = {**W.get("sig", {}), **sigs(load(STATS.parent / "data.json"), [k for k in W["cards"] if k.split("|")[0] in {CH[c] for c in present}])}
if a_.only_changed:
    # Few runs know the difference between two cards better than the level of all cards against skipping. So the level comes from the cards that
    # did not change: new value = regression value - what the regression says too much about them (their old values are well measured).
    T0, W0 = load(TABLE), load(STATS)
    now = sigs(load(STATS.parent / "data.json"), W["cards"])
    for c in present:
        fv, old = fitv[c][0], {k.split("|")[1]: v for k, v in W0["cards"].items() if k.startswith(CH[c] + "|") and k.split("|")[1] not in CHANGED}
        off, conv = {}, {}
        for x in range(3):
            q = [(fv[k, x][0] - old[k][3][f"act{x + 1}"]["d"], fv[k, x][1] ** 2 + old[k][3][f"act{x + 1}"]["se"] ** 2 + 1) for k in old if (k, x) in fv and old[k][3][f"act{x + 1}"]["n"] >= 25]
            off[x] = (sum(d / v for d, v in q) / sum(1 / v for _, v in q), sum(1 / v for _, v in q) ** -.5) if len(q) >= 5 else None
            z = [(old[k][3][f"act{x + 1}"]["d"], T0[CH[c]][k][x]) for k in old if k in T0[CH[c]]]     # the bot's table has its own scale
            conv[x] = np.polyfit([u for u, _ in z], [v for _, v in z], 1) if len(z) >= 5 else (1., 0.)
        for k in CHANGED:
            key = f"{CH[c]}|{k}"
            acts = {x: (fv[k, x][0] - off[x][0], (max(fv[k, x][1], 20 / fv[k, x][2] ** .5) ** 2 + off[x][1] ** 2) ** .5) for x in range(3) if (k, x) in fv and off[x]}
            if key in W["cards"] and (0 in acts or 1 in acts):
                near = lambda x: acts.get(x) or acts.get(1 if x != 1 else 0) or acts[min(acts)]
                v = W["cards"][key]
                for x in range(3):
                    # drawn towards the average card by what cards differ at all (about 3 points): a few runs must not give an extreme value
                    w = 9 / (9 + near(x)[1] ** 2)
                    mid = np.mean([o[3][f"act{x + 1}"]["d"] for o in old.values()])
                    v[3][f"act{x + 1}"].update(d=round(float(mid + w * (near(x)[0] - mid)), 3), se=round(float((9 * near(x)[1] ** 2 / (9 + near(x)[1] ** 2)) ** .5), 3))
                e = [v[3][f"act{x}"] for x in (1, 2)]
                v[0], v[1] = round((e[0]["d"] + e[1]["d"]) / 2, 3), round((e[0]["se"] ** 2 + e[1]["se"] ** 2) ** .5 / 2, 3)
                T0[CH[c]][k] = [round(float(np.polyval(conv[x], v[3][f"act{x + 1}"]["d"])), 2) for x in range(3)] + list(T[CH[c]][k][3:])
                W0["cards"][key], W0.setdefault("sig", {})[key] = v, now[key]
                print(f"  NEW {key}: {W['cards'][key][0]:+.1f} points over skipping (error {W['cards'][key][1]:.1f}, taken {W['cards'][key][4]} times)")
            elif key in W0["cards"]:
                print(f"  {key}: too few choices, the old value stays and is marked as outdated")
    T, W = T0, W0
if a_.write:
    save(T, TABLE)
    save(W, STATS)
    print(f"written: {TABLE.relative_to(REPO)}, {STATS.relative_to(REPO)}")
else:
    print(f"not written to the repository (add --write); results: {dirs[0] / 'table_new.txt'}")
