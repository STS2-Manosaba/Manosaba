"""Before the long simulations: does the bot know how to play the new or changed cards? (check.ps1 runs this first, about 5 minutes)

  python bot_check.py --character TonoHanna --cards A,B --out <run folder> [--static] [--extra "..."]

1) reads the source of the card: powers and mechanics that no rule of the bot (tools/HeadlessSim/*.cs) mentions
2) plays 120 runs in which the cards are forced into random card rewards, and compares how often the bot plays them with its other cards

Exit code 0: nothing suspicious, the scripts can go on alone. 3: the bot probably does not understand a card; its strength would come out too
low. Writes bot_check.md (for the developer and the agent) and bot_check.json."""
import argparse, concurrent.futures as cf, json, os, re, shutil, subprocess, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO, SIM = HERE.parent.parent, HERE.parent / "HeadlessSim"
OUT = SIM / "output"
IDLE = 0x40 if os.name == "nt" else 0
sys.stdout.reconfigure(encoding="utf-8")
ap = argparse.ArgumentParser()
ap.add_argument("--character", required=True)
ap.add_argument("--cards", required=True)
ap.add_argument("--out", required=True)
ap.add_argument("--bin", default="bin/CB/net9.0")
ap.add_argument("--runs", type=int, default=120)
ap.add_argument("--static", action="store_true", help="only read the source, no simulation (a few seconds)")
ap.add_argument("--extra", default="", help="more options for the simulator (a sim-only variant)")
a = ap.parse_args()
cards = [c for c in a.cards.split(",") if c]
D = Path(a.out).resolve()
D.mkdir(parents=True, exist_ok=True)


def read(p):
    return re.sub(r"//.*", "", p.read_text(encoding="utf-8-sig", errors="replace"))


# ---- 1) source ----
bot = set(re.findall(r"\w+", " ".join(read(p) for p in SIM.glob("*.cs") if p.name not in ("CardVariants.cs", "CardUse.cs"))))
src, types = {}, {}
for p in (REPO / "Manosaba/Characters").rglob("*.cs"):
    if "Cards" not in p.parts:
        continue
    t = read(p)
    m = list(re.finditer(r"\bclass\s+(\w+)", t))
    for i, x in enumerate(m):
        body = t[x.start():m[i + 1].start() if i + 1 < len(m) else len(t)]
        ty = re.search(r"CardType\.(\w+)", body)
        if ty:
            types[x[1]] = ty[1]
        if x[1] in cards:
            src[x[1]] = (p, body)
missing = [c for c in cards if c not in src]
if missing:
    sys.exit(f"no card class {', '.join(missing)} under Manosaba/Characters/*/Cards")
info = {}
for c in cards:
    p, t = src[c]
    powers = sorted(set(re.findall(r"(?:Apply|PowerVar)<(\w+)>", t)))
    info[c] = {"file": p.relative_to(REPO).as_posix(), "type": types.get(c, "?"), "named": c in bot, "unknown_powers": [x for x in powers if x not in bot],
               "readable": bool(re.search(r"\b(Damage|Block|Cards|Energy|Heal|Trial\w+|Calculated\w*|Summon)Var\b|PowerVar<", t)),
               "chooses": "CardSelectCmd" in t or "FromChooseACard" in t, "mp_only": "MultiplayerOnly" in t, "problems": []}

# ---- 2) a short trial ----
env = {k: v for k, v in os.environ.items() if k != "MANOSABA_BIN"}


def sim(tag, runs, seed, *more):
    f = D / f"bot_{tag}.json"
    r = subprocess.run(["dotnet", str(SIM / a.bin / "HeadlessSim.dll"), "run", a.character, "--runs", str(runs), "--seed", str(seed), "--asc", "10", "--policy", str(D / "bot_policy.txt"),
                        "--explore-extra", str(D / "bot_cards.txt"), "--json", str(f), *more, *a.extra.split()], cwd=SIM, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, creationflags=IDLE)
    if r.returncode or not f.exists():
        sys.exit(f"the trial failed: {r.stderr.decode('utf-8', 'replace')[-600:]}")
    d = json.loads(f.read_text(encoding="utf-8"))
    f.unlink()
    return d


def many(tag, runs, seed, *more):
    par = max(1, (os.cpu_count() or 4) - 3)
    per = -(-runs // par)
    with cf.ThreadPoolExecutor(par) as ex:
        return [r for d in ex.map(lambda i: sim(f"{tag}{i}", per, seed + i * per, *more), range(par)) for r in d]


use, errs = {}, {}
tried = [c for c in cards if not info[c]["mp_only"]]
if tried and not a.static:
    pol = json.loads((OUT / "policy.json").read_text(encoding="utf-8"))
    (D / "bot_policy.txt").write_text(json.dumps(dict(pol, pick_explore=0.3)), encoding="utf-8")
    (D / "bot_cards.txt").write_text(json.dumps({a.character: tried}), encoding="utf-8")
    # what an unknown card does is learned from playing it (CardEffects); only for cards without any record, so nothing else changes
    fx = OUT / "effects"
    if not any(fx.glob("*.json")):
        fx.mkdir(exist_ok=True)
        shutil.copy(OUT / "card_effects.json", fx / "fx_base.json")
    known = set()
    for f in fx.glob("*.json"):
        known |= {k.split("|")[1].rstrip("+") for k in json.loads(f.read_text(encoding="utf-8")) if k.startswith(a.character + "|")}
    new = [c for c in tried if c not in known]
    if new and not a.extra:
        many("learn", 60, 8100000, "--learn-effects", "--learn-only", ",".join(new))
    n = 0
    for r in many("use", a.runs, 8200000, "--card-use"):
        n += 1
        for k, v in (r.get("CardUse") or {}).items():
            w = use.setdefault(k, [0, 0, 0, 0])
            for i in range(4):
                w[i] += v[i]
        for e in r["ErrorMessages"] + r.get("Silent", []):
            for c in tried:
                if re.search(rf"\b{c}\b", e):
                    errs.setdefault(c, []).append(e[:200])
    for c in tried:
        i, v = info[c], use.get(c, [0, 0, 0, 0])
        rate = v[1] / v[0] if v[0] else 0
        like = sorted(w[1] / w[0] for k, w in use.items() if k not in cards and w[0] >= 40 and types.get(k) == i["type"])
        low = like[len(like) // 10] if len(like) >= 5 else 0.2
        i.update(runs=n, turns=v[0], rate=rate, plays=v[2], silent=v[3] / v[2] if v[2] else 0, usual=like[len(like) // 2] if like else None, low=low)
        if v[0] < 20:
            i["problems"].append(f"{n} 局裡只有 {v[0]} 個回合能打出這張卡：可能有 bot 達不到的使用條件，或這張卡根本進不了牌組")
        # a card with rules of its own may be held back on purpose
        elif rate < (0.05 if i["named"] else 0.6 * (i["usual"] or 0.35) if i["unknown_powers"] else min(low, 0.6 * (i["usual"] or 0.35))):
            i["problems"].append(f"能打的回合只有 {rate:.0%} 打出（同類型卡的中間值 {i['usual'] or 0:.0%}）：bot 看不出它的價值")
        if v[2] >= 10 and i["silent"] > 0.5:
            i["problems"].append(f"{i['silent']:.0%} 的出牌沒有任何立即的變化（傷害、格擋、能力、抽牌、能量都沒有）：可能打在條件不成立的時候")
        if errs.get(c):
            i["problems"].append(f"出牌時有 {len(errs[c])} 次程式錯誤，例如：{errs[c][0]}")

# ---- result ----
L = ["# bot 會不會打這張卡", ""]
for c in cards:
    i = info[c]
    L.append(f"## {c}（{i['type']}，`{i['file']}`）")
    L.append("- bot 的規則有提到這張卡。" if i["named"] else "- bot 沒有這張卡的專用規則，照一般方式評估。")
    if i["unknown_powers"]:
        L.append(f"- bot 不認得的能力：{'、'.join(i['unknown_powers'])}。" + ("能力牌會給通用估值。" if i["type"] == "Power" else "附加這個能力的價值不會算進去。"))
    if not i["readable"] and not i["named"]:
        L.append("- 沒有可讀的數值變數（DynamicVars），bot 只能靠實際打出後量到的效果評估。")
    if i["chooses"] and not i["named"]:
        L.append("- 需要選牌，bot 用一般規則選。")
    if i["mp_only"]:
        L.append("- 多人限定：單人不試打，由 apply 的雙人重測評分。")
    elif "rate" in i:
        L.append(f"- 試打 {i['runs']} 局：能打的 {i['turns']} 個回合打出 {i['rate']:.0%}" + (f"（同類型卡中間值 {i['usual']:.0%}）" if i["usual"] is not None else "") + f"，共 {i['plays']} 次。")
    for p in i["problems"]:
        L.append(f"- **可疑**：{p}")
    L.append("")
bad = [c for c in cards if info[c]["problems"]]
if a.static:
    L.append("結論：只看了程式碼，還沒試打。")
elif bad:
    L.append(f"結論：**{'、'.join(bad)} 可能沒有被正確使用，測出的強度會偏低。** 先在 `tools/HeadlessSim/CharacterRules.cs` 或 `Policy.cs` 補打法再重跑；"
             "確定打法沒問題（這張卡本來就很少該打）就加 `-SkipBotCheck` 繼續。")
else:
    L.append("結論：沒有發現問題，後面的步驟可以全部交給腳本。這只表示 bot 會打出這張卡，不保證它懂得最好的配合。")
(D / "bot_check.md").write_text("\n".join(L) + "\n", encoding="utf-8")
(D / "bot_check.json").write_text(json.dumps({"bad": bad, "cards": info}, ensure_ascii=False, indent=1), encoding="utf-8")
print("\n".join(L))
sys.exit(3 if bad else 0)
