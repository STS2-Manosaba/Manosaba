using System.Runtime.Loader;
using System.Text.Json;

string GameData = Environment.GetEnvironmentVariable("STS2_GAME_DATA") is { Length: > 0 } gd ? gd : SimPaths.Built("GameData");
AssemblyLoadContext.Default.Resolving += (ctx, name) =>
{
    foreach (var dir in new[] { GameData, ModLoader.BaseLibDir, ModLoader.ModBin })
    {
        var p = Path.Combine(dir, name.Name + ".dll");
        if (File.Exists(p)) return ctx.LoadFromAssemblyPath(p);
    }
    return null;
};
return Cli.Main(args);

/// <summary>
/// 用法：
///   HeadlessSim run  &lt;角色|all|mod&gt; [--runs N] [--seed S] [--policy p.json] [--acts K] [-v]
///   HeadlessSim tune &lt;角色|all|mod&gt; [--runs N] [--iters K] [--policy in.json] [--out p.json] [--acts K]
///   HeadlessSim card &lt;角色&gt; --card ClassName [--runs N] [--policy p.json] [--acts K]   （加入起始牌組的 A/B 比較）
/// </summary>
static class Cli
{
    static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\.."));
    static readonly string OutDir = Path.Combine(Root, "output");

    /// <summary>One thread for bot and engine, as in the game (SIM_OFF=one_thread: pool threads, as before 12/25).</summary>
    public static int Main(string[] args) => SimFix.On("one_thread") ? SimFix.OneThread.Run(() => MainCore(args)) : MainCore(args).GetAwaiter().GetResult();

    static async Task<int> MainCore(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("用法見 Program.cs 的 Cli 說明"); return 1; }
        string mode = args[0], who = args[1];
        string? Opt(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        int runs = int.Parse(Opt("--runs") ?? "5");
        if (Environment.GetEnvironmentVariable("SIM_EXCEPTIONS") == "1")   // every exception, also the ones the game swallows
            AppDomain.CurrentDomain.FirstChanceException += (_, e) => { if (e.Exception is not (OperationCanceledException or FileNotFoundException)) Console.WriteLine($"    [exception] {e.Exception.GetType().Name}: {e.Exception.Message} @ {string.Join(" < ", (Environment.StackTrace ?? "").Split((char)10).Skip(3).Take(9).Select(l => l.Trim()))}"); };
        RunSim.Verbose = args.Contains("-v");
        RunSim.MaxActs = int.Parse(Opt("--acts") ?? "99");
        GodotShims.Verbose = args.Contains("-vv");
        if (!GodotShims.Verbose) Console.SetOut(new ModDebugFilter(Console.Out));   // mod relics print per-turn debug lines (Ribbon: ~200k lines per trial)

        Boot.Init(loadMods: !args.Contains("--no-mods"));
        DeathTrace.Install();
        SelectIntent.Install();
        SimFix.Install();
        CardValues.Load(Path.Combine(Root, @"..\card_score\output\cards.csv"));
        if (!args.Contains("--no-sim-values")) CardValues.LoadSim(Opt("--sim-values") ?? Path.Combine(OutDir, "card_sim_values.json"));
        CardValues.LoadOff(Opt("--off-values") ?? Path.Combine(OutDir, "off_pool_values.json"));
        CardValues.UseUpgSim = args.Contains("--upg-gaps-on");
CardValues.LoadUpgSim(Opt("--upg-gaps") ?? Path.Combine(OutDir, "upgrade_gaps.json"));
CardValues.LoadUpgMeasured(Opt("--upg-values") ?? Path.Combine(OutDir, "upgrade_values.json"));
CardValues.LoadMpSim(Opt("--mp-values") ?? Path.Combine(OutDir, "mp_card_quality.json"));
        { var mpm = Path.Combine(OutDir, "mp_card_quality_mates.json"); if (File.Exists(mpm)) CardValues.LoadMpMatesJson(File.ReadAllText(mpm)); }
        { var mp2 = Path.Combine(OutDir, "mp_card_quality_a2.json"); if (File.Exists(mp2)) CardValues.LoadMpSimA2Json(File.ReadAllText(mp2)); CardValues.UseMpA2 = args.Contains("--mp-a2"); }
        CardValues.UseMates = !args.Contains("--no-mp-mates");
        // 3-4 player tables (--mp4-values / output/mp_card_quality_4p.json); --mp4 turns them on (off by default)
        { var p4 = Opt("--mp4-values") ?? Path.Combine(OutDir, "mp_card_quality_4p.json"); if (File.Exists(p4)) CardValues.LoadMpSim4Json(File.ReadAllText(p4)); }
        { var m4 = Path.Combine(OutDir, "mp_card_quality_mates_4p.json"); if (File.Exists(m4)) CardValues.LoadMpMates4Json(File.ReadAllText(m4)); }
        CardValues.UseMp4 = args.Contains("--mp4");
        if (Opt("--mp-weight") is { } mw) CardValues.MpWeight = double.Parse(mw, System.Globalization.CultureInfo.InvariantCulture);
        if (!args.Contains("--no-act-values")) CardValues.LoadActSim(Opt("--act-values") ?? Path.Combine(OutDir, "card_sim_values_act.json"));
        if (Opt("--act-weights") is { } aw) CardValues.ActWeights = aw.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        CardValues.SimWeight = double.Parse(Opt("--sim-weight") ?? "1.0", System.Globalization.CultureInfo.InvariantCulture);
        if (!args.Contains("--no-bias")) CardValues.LoadBias(Opt("--bias") ?? Path.Combine(OutDir, "play_bias.json"));
        // distillation re-ranker weights (used only when the policy sets distill > 0)
        if ((Opt("--distill") ?? Path.Combine(OutDir, "distill.json")) is var djf && File.Exists(djf)) Policy.LoadDistill(File.ReadAllText(djf));
        else if (Opt("--distill") is { } djm) { Console.Error.WriteLine($"--distill not found: {Path.GetFullPath(djm)}"); return 2; }
        if (Opt("--policy") is { } pol && !File.Exists(pol)) { Console.Error.WriteLine($"--policy not found: {Path.GetFullPath(pol)}"); return 2; }
        var policy = Policy.Load(Opt("--policy") ?? Path.Combine(OutDir, "policy.json"));
        Directory.CreateDirectory(OutDir);
        Tuner.Objective = Opt("--objective") ?? "bench";
        RunSim.Ascension = int.Parse(Opt("--asc") ?? "0");
        // 出牌實測效果：預設讀取 output/effects；--learn-effects 時把本程序量到的效果寫回
        var fxDir = Opt("--effects") ?? Path.Combine(OutDir, "effects");
        CardEffects.Enabled = !args.Contains("--no-effects");
        // output/effects is not in git; its sum card_effects.json is. Without this a fresh clone would play with another bot than the game.
        var fxSum = Path.Combine(OutDir, "card_effects.json");
        if (CardEffects.Enabled && Opt("--effects") == null && !(Directory.Exists(fxDir) && Directory.EnumerateFiles(fxDir, "*.json").Any()) && File.Exists(fxSum))
        {
            CardEffects.LoadJson(File.ReadAllText(fxSum));
            Console.WriteLine($"    card effects from {fxSum}");
        }
        else if (CardEffects.Enabled) CardEffects.Load(fxDir);
        RunSim.SearchVariants = int.Parse(Opt("--search") ?? "0");
        RunSim.PathPlan = !args.Contains("--no-path-plan");
        RunSim.EliteMin = args.Contains("--elite-min");
        RelicRules.Enabled = !args.Contains("--no-relic-rules");
        RelicRules.PuppetRules = !args.Contains("--no-puppet-rules");
        RelicRules.OldRemove = args.Contains("--old-remove");
        CardValues.InnateUpgrade = !args.Contains("--no-innate-upgrade");
        Policy.PileAware = !args.Contains("--no-pile-aware");   // A10 驗證 +0.72±1.23（通關 71→76）→ 預設開
        EncounterRules.Enabled = !args.Contains("--no-encounter-rules");
        RunSim.ShopKnapsack = !args.Contains("--old-shop");
        if (args.Contains("--archetype")) Archetype.Enabled = true;
        if (args.Contains("--deck-strength")) RunSim.DeckStrength = true;
        if (args.Contains("--boss-prep")) EncounterRules.BossPrep = true;
        RunSim.RoomSnapshots = args.Contains("--room-snapshots");
        RunSim.AltActs = !args.Contains("--default-acts");  // --alt-acts kept as a no-op for old scripts
        RunSim.RestoreRelicState = !args.Contains("--no-relic-state");
        RunSim.BossTrace = args.Contains("--boss-trace");
        RunSim.BlockAudit = args.Contains("--block-audit");
        CardUse.On = args.Contains("--card-use");   // how each card is used, into the --json results (card_balance/bot_check.py)
        RunSim.CfxTurns = int.Parse(Opt("--cfx") ?? "0");
        RunSim.CfxAlts = int.Parse(Opt("--cfx-alts") ?? "3");
        RunSim.CfxAct = int.Parse(Opt("--cfx-act") ?? "1");
        if (Policy.VarDiag != null) AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            lock (Policy.VarDiag) foreach (var kv in Policy.VarDiag) Console.WriteLine($"VARDIAG {kv.Key} {kv.Value.n} {kv.Value.d / kv.Value.n:F2} {kv.Value.b / kv.Value.n:F2} {kv.Value.dr / kv.Value.n:F2} {kv.Value.en / kv.Value.n:F2}");
        };
        string? cfxOut = Opt("--cfx-out");
        if (cfxOut != null) AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            lock (RunSim.CfxRows) System.IO.File.WriteAllLines(cfxOut,
                new[] { "character,seed,floor,encounter,turn,alt,card,hp_lost,turns,died,hp_before" }.Concat(RunSim.CfxRows));
        };
        Pimc.Enabled = args.Contains("--pimc");
        Pimc.Rooms = Opt("--pimc-rooms") ?? "big";
        Pimc.K = int.Parse(Opt("--pimc-k") ?? "4");
        Pimc.N1 = int.Parse(Opt("--pimc-n1") ?? "4");
        Pimc.N2 = int.Parse(Opt("--pimc-n2") ?? "8");
        Pimc.Se = double.Parse(Opt("--pimc-se") ?? "2", System.Globalization.CultureInfo.InvariantCulture);
        Pimc.LogPath = Opt("--pimc-log");
        Pimc.Cap = int.Parse(Opt("--pimc-cap") ?? "0");
        if (Pimc.Enabled) AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Console.WriteLine($"PIMC fights {Pimc.Fights} searched {Pimc.Searched} switched {Pimc.Switched} fallbacks {Pimc.Fallbacks} rollouts {Pimc.Rollouts} invalid {Pimc.InvalidRollouts}");
            if (Pimc.LogPath != null) lock (Pimc.LogRows) System.IO.File.WriteAllLines(Pimc.LogPath,
                new[] { "character,seed,floor,encounter,decision,state,candidates,best,gain,se,n,switched,pdiff,feat" }.Concat(Pimc.LogRows));
        };
        string? dmgOut = Opt("--dmg-audit");
        RunSim.DmgAudit = dmgOut != null;
        if (dmgOut != null) AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            lock (RunSim.DmgRows) System.IO.File.WriteAllLines(dmgOut,
                new[] { "character,seed,encounter,room,turn,hp,block,incoming,pred,monsters,powers,actual" }.Concat(RunSim.DmgRows));
        };
        RunSim.FinalizeRelics = !args.Contains("--no-finalize-relics");
        if (args.Contains("--no-event-fix")) RunSim.CombatEvents = false; else EventFixes.Install();
        { int cv = Array.IndexOf(args, "--card-var"); if (cv >= 0 && cv + 1 < args.Length) CardVariants.Install(args[cv + 1]); }
        if (Opt("--sens") is { } sens) Sensitivity.Install(sens);
        { int vo = Array.IndexOf(args, "--var-override"); if (vo >= 0 && vo + 1 < args.Length) CardVariants.InstallOverrides(args[vo + 1]); }
        RunSim.AddRelic = Opt("--add-relic");
RunSim.UpgradeExtra = args.Contains("--upgraded");
RunSim.LossDepth = args.Contains("--loss-depth");
        { int rs = Array.IndexOf(args, "--relic-state"); if (rs >= 0 && rs + 1 < args.Length && args[rs + 1].Split('|') is { Length: 2 } p) RunSim.StartRelicState = (p[0], p[1]); }
        { int co = Array.IndexOf(args, "--cost-override"); if (co >= 0 && co + 1 < args.Length) CardVariants.InstallCosts(args[co + 1]); }
        var erFile = Path.Combine(OutDir, Opt("--elite-risk") ?? "elite_risk.json");
        if (!args.Contains("--no-elite-risk") && File.Exists(erFile)) RunSim.EliteRisk = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double[]>>(File.ReadAllText(erFile));
        if ((Opt("--boss-fit") ?? Path.Combine(OutDir, "boss_fit.json")) is var bfp && File.Exists(bfp)) Policy.BossFit = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(bfp));
        if ((Opt("--synergy")?? Path.Combine(OutDir, "synergy.json")) is var syp && File.Exists(syp)) Policy.Synergy = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(syp));
        if (File.Exists(Path.Combine(OutDir, "pick_values.json"))) Policy.PickLearned = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(Path.Combine(OutDir, "pick_values.json")));
        if ((Opt("--late-values") ?? Path.Combine(OutDir, "late_values.json")) is var lvp && File.Exists(lvp)) Policy.LateValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(lvp));
        if ((Opt("--pick-run-values") ?? Path.Combine(OutDir, "pick_run_values.json")) is var prv && File.Exists(prv)) Policy.PickRunValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double[]>>>(File.ReadAllText(prv));
        if ((Opt("--pick-run-values-mp") ?? Path.Combine(OutDir, "pick_run_values_mp.json")) is var prm && File.Exists(prm)) Policy.PickRunValuesMp = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double[]>>>(File.ReadAllText(prm));
        if (Opt("--explore-extra") is { } xx)   // {"Character": ["Card", ...]}: cards that are seldom offered, drawn into the random card choices
        {
            var few = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(xx))!;
            BotSelector.ExploreExtra = (p, offered, rng) =>
            {
                if (p == null || !few.TryGetValue(p.Character.GetType().Name, out var l)) return null;
                var left = l.Where(n => offered.All(c => c.GetType().Name != n) && p.Deck.Cards.All(c => c.GetType().Name != n)).ToList();
                if (left.Count == 0) return null;
                var extra = left.OrderBy(_ => rng.Next()).Distinct().Take(2).ToList();   // a card may be in the list several times: more likely
                return (offered.OrderBy(_ => rng.Next()).Take(2).ToList(), extra, n => RunSim.AddCardInRun(p, n));
            };
        }
        var charPol = Opt("--char-policy") ?? Path.Combine(OutDir, "policy_char.json");
        if (!args.Contains("--no-char-policy") && File.Exists(charPol))
            Policy.CharOverrides = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(charPol));
        if (!args.Contains("--no-relic-values") && File.Exists(Path.Combine(OutDir, "relic_values.json"))) Decisions.RelicValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(Path.Combine(OutDir, "relic_values.json")));
        if ((Opt("--relic-char-values") ?? Path.Combine(OutDir, "relic_char_values.json")) is var rcv && File.Exists(rcv)) Decisions.RelicCharValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(rcv));
        if ((Opt("--potion-values") ?? Path.Combine(OutDir, "potion_values.json")) is var pvf && File.Exists(pvf)) Decisions.PotionValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(pvf));
        if (Opt("--force-event")?.Split(':') is { Length: 2 } fev) RunSim.ForceEvent = (fev[0], fev[1].Split('+'));
        var evPath = Opt("--event-values") ?? Path.Combine(OutDir, "event_values.json");  // --event-values <path>: A/B a candidate table
        if (!args.Contains("--no-event-values") && File.Exists(evPath)) RunSim.EventValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(evPath));
        CharacterRules.Enabled = args.Contains("--rules");
        CardEffects.Learning = args.Contains("--learn-effects");
        if (Opt("--learn-only") is { } lo) CardEffects.LearnOnly = lo.Split(',').ToHashSet();
        if (CardEffects.Learning) AppDomain.CurrentDomain.ProcessExit += (_, _) => CardEffects.Save(fxDir);

        var chars = who switch
        {
            "all" => Boot.ModCharacters.ToList(),
            "mod" => Boot.ModCharacters.ToList(),
            "vanilla" => Boot.VanillaCharacters.ToList(),
            _ => who.Split(',').ToList(),
        };
        int seedBase = int.Parse(Opt("--seed") ?? "1");

        switch (mode)
        {
            case "run":
            {
                var all = new List<RunResult>();
                foreach (var c in chars)
                {
                    var rs = new List<RunResult>();
                    for (int i = 0; i < runs; i++)
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        if (RunSim.Verbose) Console.WriteLine($"── {c} seed R{seedBase + i}");
                        var r = await RunSim.Run(c, $"R{seedBase + i}", policy);
                        rs.Add(r);
                        Console.WriteLine($"{c,-16} R{seedBase + i,-4} {(r.Won ? "勝利" : "失敗")} act {r.Act + 1} floor {r.Floor,2} HP {r.Hp}/{r.MaxHp} deck {r.Deck.Count,2} relics {r.Relics.Count} " +
                                          $"errors {r.Errors} {(r.Won ? "" : "死因 " + r.DeathCause)} ({sw.ElapsedMilliseconds} ms)");
                        foreach (var e in r.ErrorMessages.Take(3)) Console.WriteLine("    ! " + e);
                    }
                    Console.WriteLine($"== {c}: {Tuner.Summary(rs)}, cardid repairs {RunSim.CardIdRepairs}, event fails {RunSim.EventFails}, event fixes {EventFixes.Fixed}, crafts {RelicRules.Crafts}");
                    all.AddRange(rs);
                }
                var path = Opt("--json") ?? Path.Combine(OutDir, $"runs_{DateTime.Now:yyyyMMdd_HHmmss}.json");
                File.WriteAllText(path, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }));
                Console.WriteLine($"結果：{path}");
                return 0;
            }
            case "capcheck":  // capcheck A,B: Gallows against every power that limits damage
                return await CapCheck.Run(chars.ToArray()) == 0 ? 0 : 1;
            case "compat":    // does the mod fit the game files in use (one build for the release and the beta)
                return CompatCheck.Run(Opt("--built-against")) == 0 ? 0 : 1;
#if AI_PROBE
            case "aihost":    // aihost Human,Ai --enc ENC_ID --runs N: the AI teammate of the mod in a hosted fight
            {
                int bad = 0;
                for (int i = 0; i < runs; i++) if (!await AiHostProbe.Run(chars.ToArray(), $"H{seedBase + i}", policy, Opt("--enc") ?? "SHRINKER_BEETLE_WEAK")) bad++;
                return bad == 0 ? 0 : 1;
            }
#endif
            case "mpprobe":   // mpprobe A,B --enc ENC_ID
                Console.WriteLine(await RunSim.MultiProbe(chars.ToArray(), $"M{seedBase}", policy, Opt("--enc") ?? "SHRINKER_BEETLE_WEAK"));
                return 0;
            case "mpgauntlet":
            {
                // P3 multiplayer card trial: mpgauntlet Char --team-dir D --snap-act N --runs S [--cards A,B] [--shard i/n] [--csv-prefix P]
                // Team snapshots: output/D/<Char>.json from `mprun Char --random-mates K --room-snapshots` (player 1 = Char).
                // Each card is added to player 1's deck; the team fights act N elites+boss and all act N+1 fights; paired with the no-card baseline.
                var shard = (Opt("--shard") ?? "0/1").Split('/').Select(int.Parse).ToArray();
                var acts = MegaCrit.Sts2.Core.Models.ActModel.GetDefaultList().ToList();
                var dir = Opt("--team-dir") ?? "mpsnap";
                int snapAct = int.Parse(Opt("--snap-act") ?? "1");
                var only = Opt("--cards")?.Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var c in chars)
                {
                    var A = acts[snapAct - 1]; var B = acts[Math.Min(snapAct, acts.Count - 1)];
                    foreach (var e in A.AllEliteEncounters.Concat(A.AllBossEncounters)) RunSim.EncAct[e.Id.Entry] = snapAct - 1;
                    foreach (var e in B.AllRegularEncounters.Concat(B.AllEliteEncounters).Concat(B.AllBossEncounters)) RunSim.EncAct[e.Id.Entry] = Math.Min(snapAct, acts.Count - 1);
                    var encs = Opt("--only-encs")?.Split(',').ToList() ?? A.AllEliteEncounters.Concat(A.AllBossEncounters).Select(e => e.Id.Entry)
                        .Concat(B.AllRegularEncounters.Concat(B.AllEliteEncounters).Concat(B.AllBossEncounters).Select(e => e.Id.Entry)).Distinct().OrderBy(x => x).ToList();
                    // team snapshots: rows of one seed are the team in player order; take each member's deck before the act-N boss
                    var teams = new List<List<RunSim.TeamMember>>();
                    var rows = JsonSerializer.Deserialize<List<RunResult>>(File.ReadAllText(Path.Combine(OutDir, dir, c + ".json")), new JsonSerializerOptions { IncludeFields = true })!;
                    foreach (var g in rows.GroupBy(r => r.Seed))
                    {
                        var members = new List<RunSim.TeamMember>();
                        foreach (var r in g)
                            if (r.Rooms.FirstOrDefault(x => x.Type == "Boss" && x.Act == snapAct && x.Deck != null) is { } bx)
                                members.Add(new RunSim.TeamMember(r.Character, bx.Deck!, bx.Relics ?? new()));
                        if (members.Count == g.Count() && members[0].Character == c) teams.Add(members);
                    }
                    if (teams.Count == 0) { Console.WriteLine($"{c}: no act-{snapAct} team snapshots in {dir}"); continue; }
                    var seeds = Enumerable.Range(seedBase, runs).Select(i => $"T{i}").ToList();
                    List<RunSim.TeamMember> TeamFor(int i) => teams[(int)((long)i * teams.Count / seeds.Count)];
                    var pool = Boot.Character(c).CardPool.AllCards
                        .Where(k => k.Rarity is MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Common or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Uncommon
                                    or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Ancient)
                        .Where(k => !CardValues.IsMultiplayerOnly(k) ? !CardValues.IsExcluded(k) : true)
                        .Where(k => only == null || only.Contains(k.GetType().Name))
                        .OrderBy(k => k.GetType().Name).Where((_, i) => i % shard[1] == shard[0]).ToList();
                    var path = Path.Combine(OutDir, (Opt("--csv-prefix") ?? "mpgauntlet_") + $"{c}_{shard[0]}of{shard[1]}.csv");
                    using var w = new StreamWriter(path) { AutoFlush = true };
                    w.WriteLine("character,card,rarity,type,cost,mp_only,mates,seed,encounter,win,hp_loss,turns,base_win,base_hp_loss,base_turns");
                    var baseline = new Dictionary<string, List<(bool win, double loss, int turns)>>();
                    for (int i = 0; i < seeds.Count; i++)
                    {
                        var l = new List<(bool, double, int)>();
                        foreach (var e in encs) l.Add(await RunSim.TeamTrial(TeamFor(i), 0, Array.Empty<string>(), seeds[i], e, policy));
                        baseline[seeds[i]] = l;
                    }
                    Console.WriteLine($"[{c} shard {shard[0]}/{shard[1]}] {pool.Count} cards x {seeds.Count} seeds x {encs.Count} fights, {teams.Count} team snapshots; base win {baseline.Values.SelectMany(x => x).Average(x => x.win ? 1.0 : 0):P0} base_hp_loss {baseline.Values.SelectMany(x => x).Average(x => x.loss):F4}");
                    foreach (var card in pool)
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        string nm = card.GetType().Name;
                        for (int i = 0; i < seeds.Count; i++)
                        {
                            var team = TeamFor(i);
                            string mates = string.Join("+", team.Skip(1).Select(m => m.Character));
                            for (int j = 0; j < encs.Count; j++)
                            {
                                var r = await RunSim.TeamTrial(team, 0, new[] { nm }, seeds[i], encs[j], policy);
                                var b = baseline[seeds[i]][j];
                                w.WriteLine($"{c},{nm},{card.Rarity},{card.Type},{(card.EnergyCost.CostsX ? "X" : card.EnergyCost.Canonical.ToString())},{(CardValues.IsMultiplayerOnly(card) ? 1 : 0)},{mates},{seeds[i]},{encs[j]}," +
                                            $"{(r.win ? 1 : 0)},{r.loss:F4},{r.turns},{(b.win ? 1 : 0)},{b.loss:F4},{b.turns}");
                            }
                        }
                        Console.WriteLine($"  {nm} ({sw.ElapsedMilliseconds / 1000}s)");
                    }
                }
                Console.WriteLine("SHARD DONE");
                return 0;
            }
            case "cardvars":   // cardvars <out.json>: the real numbers of every mod card, plain and upgraded, for the text on the web page (card_score.py)
            {
                Dictionary<string, object> Vars(MegaCrit.Sts2.Core.Models.CardModel c) => c.DynamicVars.Values.GroupBy(v => v.Name).ToDictionary(g => g.Key, g =>
                    g.First() is MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar ? (object)"calc" : g.First().BaseValue);
                var table = new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards.Where(c => c.GetType().Assembly.GetName().Name == "Manosaba"))
                {
                    var plain = c.ToMutable();
                    Dictionary<string, object>? up = null;
                    if (plain.IsUpgradable) { var m = c.ToMutable(); Policy.UpgradeInternalCompat(m); m.FinalizeUpgradeInternal(); up = Vars(m); }
                    table[c.GetType().Name] = new { b = Vars(plain), u = up };
                }
                File.WriteAllText(who, System.Text.Json.JsonSerializer.Serialize(table).Replace("},\"", "},\n\"") + "\n");
                Console.WriteLine($"{table.Count} cards -> {who}");
                return 0;
            }
            case "mprun":   // mprun A,B[,C] --runs N --seed S [--json out.json]: one party, N seeds
            {
                var all = new List<RunResult>();
                for (int i = 0; i < runs; i++)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    // --random-mates K: chars[0] plus K teammates drawn per seed from the other characters (team snapshots for P3)
                    var team = chars.ToArray();
                    if (Opt("--random-mates") is { } rmk)
                    {
                        var rnd = new Random(RunSim.StableHash(chars[0] + "/mates/" + (seedBase + i)));
                        team = new[] { chars[0] }.Concat(Boot.ModCharacters.Where(x => x != chars[0]).OrderBy(_ => rnd.Next()).Take(int.Parse(rmk))).ToArray();
                    }
                    var rs = await RunSim.MultiRun(team, $"P{seedBase + i}", policy);
                    all.AddRange(rs);
                    Console.WriteLine($"P{seedBase + i} {(rs[0].Won ? "WIN " : "LOSS")} act {rs[0].Act + 1} floor {rs[0].Floor} " + string.Join("  ", rs.Select(r => $"{r.Character} {r.Hp}/{r.MaxHp} deck {r.Deck.Count}"))
                        + $" errors {rs[0].Errors} {(rs[0].Won ? "" : rs[0].DeathCause)} ({sw.ElapsedMilliseconds} ms)");
                    foreach (var e in rs[0].ErrorMessages.Take(3)) Console.WriteLine("    ! " + e);
                }
                var path = Opt("--json") ?? Path.Combine(OutDir, $"mprun_{DateTime.Now:yyyyMMdd_HHmmss}.json");
                File.WriteAllText(path, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }));
                return 0;
            }
            case "upgrades":
            {
                // 盤點升級內容：實際升級一張複製卡，比對費用／關鍵字／數值；輸出 output/upgrades.csv
                var path = Path.Combine(OutDir, "upgrades.csv");
                using var w = new StreamWriter(path);
                w.WriteLine("character,card,type,cost,cost_delta,kw_added,kw_removed,var_changes,upgrade_gain");
                foreach (var c in chars)
                    foreach (var k in Boot.Character(c).CardPool.AllCards.Where(k => k.IsUpgradable).OrderBy(k => k.GetType().Name))
                    {
                        try
                        {
                            var m = k.ToMutable();
                            int cost0 = m.EnergyCost.GetResolved();
                            var kw0 = m.Keywords.ToHashSet();
                            var v0 = m.DynamicVars.Values.ToDictionary(v => v.Name, v => v.BaseValue);
                            Policy.UpgradeInternalCompat(m); m.FinalizeUpgradeInternal();
                            int cost1 = m.EnergyCost.GetResolved();
                            var kw1 = m.Keywords.ToHashSet();
                            var vc = m.DynamicVars.Values.Where(v => !v0.TryGetValue(v.Name, out var b) || b != v.BaseValue)
                                .Select(v => $"{v.Name}:{(v0.TryGetValue(v.Name, out var b) ? b : 0):0.##}->{v.BaseValue:0.##}");
                            w.WriteLine($"{c},{k.GetType().Name},{k.Type},{cost0},{cost1 - cost0},{string.Join("|", kw1.Except(kw0))},{string.Join("|", kw0.Except(kw1))}," +
                                        $"{string.Join("|", vc)},{CardValues.UpgradeGain(k):F3}");
                        }
                        catch (Exception e) { w.WriteLine($"{c},{k.GetType().Name},{k.Type},,,,,ERROR {e.GetType().Name},"); }
                    }
                Console.WriteLine($"輸出：{path}");
                return 0;
            }
            case "probe":   // probe Char [--only A,B]: every relic / potion on its own, what it changes (SimProbe.cs)
                foreach (var c in chars) await RunSim.Probe(c, policy, Opt("--only")?.Split(',').ToHashSet(), Opt("--kind") ?? "RPDNC");
                return 0;
            case "eventprobe":   // eventprobe Char [--only A,B]: every path of options of the events (SimEventProbe.cs)
                foreach (var c in chars) await RunSim.EventProbe(c, policy, Opt("--only")?.Split(',').ToHashSet());
                return 0;
            case "potiongen":
                // 列出打出時可能產生藥水的卡（PotionGen 的 IL 掃描結果）
                foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards.Where(PotionGen.CardMayProcure).OrderBy(k => k.GetType().Name))
                    Console.WriteLine($"  {c.GetType().Name}");
                return 0;
            case "archetypes":
                foreach (var c in chars) { Console.WriteLine("== " + c); foreach (var l in Archetype.Describe(Boot.Character(c))) Console.WriteLine("  " + l); }
                return 0;
            case "innate":
            {
                // 列出各角色卡池中「升級後才獲得固有」的卡
                foreach (var c in chars)
                {
                    var list = Boot.Character(c).CardPool.AllCards.Where(k => CardValues.UpgradeGivesInnate(k))
                        .Select(k => $"{k.GetType().Name}({k.Type})").ToList();
                    Console.WriteLine($"{c,-16} {list.Count,2}: {string.Join(", ", list)}");
                }
                return 0;
            }
            case "bench":
            {
                // 隨機牌組試煉：起始牌組 + 種子決定的 7 張卡池卡，打第 1 幕 18 場；輸出每個 (角色|種子) 的平均效用 ×100
                var encs = Boot.Act1Encounters();
                var scores = new Dictionary<string, double>();
                foreach (var c in chars)
                    for (int i = 0; i < runs; i++)
                    {
                        var s = $"B{seedBase + i}";
                        var r = await RunSim.Gauntlet(c, s, policy, Boot.RandomDeck(c, s), encs);
                        scores[$"{c}|{s}"] = r.Average(Utility) * 100;
                    }
                Console.WriteLine($"bench mean {scores.Values.Average():F2} over {scores.Count}");
                if (Opt("--json") is { } jp) File.WriteAllText(jp, JsonSerializer.Serialize(scores));
                return 0;
            }
            case "learnbias":
            {
                // 每張卡的出牌傾向：在含該卡的隨機牌組中試 {-3, 0, +1.5}，以配對比較選最好的（需優於 0 超過 1.5 SE）
                var shard = (Opt("--shard") ?? "0/1").Split('/').Select(int.Parse).ToArray();
                var encs = Boot.Act1Encounters();
                var biases = new[] { -3.0, 0.0, 1.5 };
                foreach (var c in chars)
                {
                    var mine = Boot.Pool(c).Where((_, i) => i % shard[1] == shard[0]).ToList();
                    var path = Path.Combine(OutDir, $"bias_{c}_{shard[0]}of{shard[1]}.csv");
                    using var w = new StreamWriter(path) { AutoFlush = true };
                    w.WriteLine("character,card,best_bias,u_neg,u_zero,u_pos,se_neg,se_pos");
                    foreach (var card in mine)
                    {
                        var name = card.GetType().Name;
                        var u = new Dictionary<double, List<double>>();
                        foreach (var b in biases)
                        {
                            CardValues.BiasOverride = (name, b);
                            u[b] = new List<double>();
                            for (int i = 0; i < runs; i++)
                            {
                                var s = $"L{seedBase + i}";
                                var deck = Boot.RandomDeck(c, s, 6).Append(name).Append(name).ToList(); // 兩張，讓出牌時機更常發生
                                var r = await RunSim.Gauntlet(c, s, policy, deck, encs);
                                u[b].Add(r.Average(Utility) * 100);
                            }
                        }
                        CardValues.BiasOverride = null;
                        (double m, double se) Paired(double b)
                        {
                            var d = u[b].Zip(u[0.0], (x, y) => x - y).ToList();
                            double m = d.Average();
                            return (m, d.Count > 1 ? Math.Sqrt(d.Sum(x => (x - m) * (x - m)) / (d.Count - 1) / d.Count) : double.PositiveInfinity);
                        }
                        var (mn, sn) = Paired(-3); var (mp, sp) = Paired(1.5);
                        double best = 0;
                        if (mp > 1.5 * sp && mp >= mn) best = 1.5;
                        else if (mn > 1.5 * sn) best = -3;
                        w.WriteLine($"{c},{name},{best},{u[-3].Average():F2},{u[0].Average():F2},{u[1.5].Average():F2},{sn:F2},{sp:F2}");
                        Console.WriteLine($"  {name,-28} best {best,4}  (-3:{mn:+0.0;-0.0}±{sn:F1}  +1.5:{mp:+0.0;-0.0}±{sp:F1})");
                    }
                }
                return 0;
            }
            case "tune":
                await Tuner.Tune(chars, runs, int.Parse(Opt("--iters") ?? "30"), policy,
                    Opt("--out") ?? Path.Combine(OutDir, "policy.json"), seedBase);
                return 0;
            case "gauntlet":
            {
                // 單卡邊際價值：每張卡加入起始牌組，打第 1 幕全部普通／菁英／Boss 遭遇，與基準（不加卡）配對比較
                var shard = (Opt("--shard") ?? "0/1").Split('/').Select(int.Parse).ToArray();
                var acts = MegaCrit.Sts2.Core.Models.ActModel.GetDefaultList().ToList();
                var act = acts.First();
                // --snap-dir X：實戰牌組快照試煉。基準牌組取自 output/X/<角色>.json 中第一幕 Boss 前的牌組與遺物；
                // 遭遇改為第一幕菁英＋Boss 與第二幕全部遭遇（更接近「玩家拿到這張卡之後」的戰鬥）。輸出 dgauntlet_*.csv
                var snapDir = Opt("--snap-dir");
                // --snap-act-map Char=2,...：指定角色改用第 N 幕 Boss 前的快照，打第 N 幕菁英＋Boss 與第 N+1 幕全部遭遇（牌組強的角色用，讓基準勝率落在敏感區間）
                var snapActMap = (Opt("--snap-act-map") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Split('=')).ToDictionary(x => x[0], x => int.Parse(x[1]), StringComparer.OrdinalIgnoreCase);
                List<string> EncsFor(int a1)   // a1：快照所在幕（1 起算）
                {
                    var A = acts[a1 - 1]; var B = acts[Math.Min(a1, acts.Count - 1)];
                    foreach (var e in A.AllEliteEncounters.Concat(A.AllBossEncounters)) RunSim.EncAct[e.Id.Entry] = a1 - 1;
                    foreach (var e in B.AllRegularEncounters.Concat(B.AllEliteEncounters).Concat(B.AllBossEncounters)) RunSim.EncAct[e.Id.Entry] = Math.Min(a1, acts.Count - 1);
                    return A.AllEliteEncounters.Concat(A.AllBossEncounters).Select(e => e.Id.Entry)
                        .Concat(B.AllRegularEncounters.Concat(B.AllEliteEncounters).Concat(B.AllBossEncounters).Select(e => e.Id.Entry))
                        .Distinct().OrderBy(x => x).ToList();
                }
                var encs = snapDir == null
                    ? act.AllRegularEncounters.Concat(act.AllEliteEncounters).Concat(act.AllBossEncounters).Select(e => e.Id.Entry).Distinct().OrderBy(x => x).ToList()
                    : EncsFor(1);
                // --anchor：所有角色都額外測 mod 共用卡（各 mod 角色卡池的交集），作為跨角色基準的錨
                var anchorNames = new HashSet<string>();
                if (args.Contains("--anchor"))
                {
                    HashSet<string>? inter = null;
                    foreach (var mc in new[] { "HasumiLeia", "TonoHanna", "TachibanaSherry" })
                    {
                        var names = Boot.Character(mc).CardPool.AllCards.Select(k => k.GetType().Name).ToHashSet();
                        inter = inter == null ? names : inter.Intersect(names).ToHashSet();
                    }
                    anchorNames = inter ?? anchorNames;
                }
                // --snap-rooms Elite,Boss：快照改取第 N 幕這些房間前的牌組（抽掉試煉擴大樣本用）
                var snapRooms = Opt("--snap-rooms")?.Split(',').ToHashSet();
                static int CountSnaps(string dir, string ch, int a)
                {
                    int n = 0;
                    foreach (var r in System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(OutDir, dir, ch + ".json"))).RootElement.EnumerateArray())
                        foreach (var room in r.GetProperty("Rooms").EnumerateArray())
                            if (room.GetProperty("Type").GetString() == "Boss" && room.GetProperty("Act").GetInt32() == a && room.TryGetProperty("Deck", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.Array) n++;
                    return n;
                }
                var seeds = Enumerable.Range(seedBase, runs).Select(i => snapDir == null ? $"G{i}" : $"S{i}").ToList();
                var only = Opt("--cards")?.Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var c in chars)
                {
                    int snapAct = snapActMap.TryGetValue(c, out var sa) ? sa : 1;
                    // --snap-act-all N：所有角色都用第 N 幕快照（分階段試煉）；該幕快照少於 5 份時退回前一幕
                    if (Opt("--snap-act-all") is { } saa && snapDir != null)
                    {
                        snapAct = int.Parse(saa);
                        while (snapAct > 1 && CountSnaps(snapDir, c, snapAct) < 5) snapAct--;
                    }
                    if (snapDir != null) encs = EncsFor(snapAct);
                    // --only-encs A,B：只跑指定遭遇（死因追蹤用）
                    if (Opt("--only-encs") is { } oe) encs = oe.Split(',').ToList();   // used as given, including ids outside the act pool (event fights)
                    // 共用卡也放進瑪格的試煉：她拿不到共用卡，但共用卡是跨角色對齊的量尺（merge_dsim 只用來算偏移，不計入共用卡分數）
                    var anchorCards = anchorNames.Count == 0 ? new List<MegaCrit.Sts2.Core.Models.CardModel>() : Boot.Character("HasumiLeia").CardPool.AllCards
                        .Where(k => anchorNames.Contains(k.GetType().Name)).ToList();
                    var pool = Boot.Character(c).CardPool.AllCards
                        .Concat(anchorCards.Where(k => !Boot.Character(c).CardPool.AllCards.Any(x => x.GetType() == k.GetType())))
                        .Where(k => k.Rarity is MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Common
                                    or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Uncommon
                                    or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare
                                    or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Ancient) // HoshoMago 的塔羅牌為 Ancient
                        .Where(k => k.MultiplayerConstraint != MegaCrit.Sts2.Core.Entities.Cards.CardMultiplayerConstraint.MultiplayerOnly)
                        .Where(k => !CardValues.IsExcluded(k))   // realtime cards (WitchIslandExpedition) are unusable by the bot
                        .Where(k => only == null || only.Contains(k.GetType().Name))
                        .OrderBy(k => k.GetType().Name).ToList();
                    // --basic：基礎卡試煉。用起始牌組，對每種起始卡各測「多一張」(+) 與「少一張」(-)；輸出 bgauntlet_*.csv
                    bool basicMode = args.Contains("--basic");
                    var variants = basicMode
                        ? MegaCrit.Sts2.Core.Entities.Players.Player.CreateForNewRun(Boot.Character(c), MegaCrit.Sts2.Core.Unlocks.UnlockState.all, 1uL).Deck.Cards
                            .GroupBy(k => k.GetType().Name).OrderBy(g => g.Key)
                            .SelectMany(g => new[] { (name: g.Key, id: g.Key, card: g.First(), tag: "+1"), (name: g.Key, id: "-" + g.Key, card: g.First(), tag: "-1") })
                            .Where((_, i) => i % shard[1] == shard[0]).ToList()
                        : pool.Where((_, i) => i % shard[1] == shard[0]).Select(k => (name: k.GetType().Name, id: k.GetType().Name, card: k, tag: "")).ToList();
                    var mine = variants;
                    // 情境試煉：--base-filter X --base-count N → 每個種子的基準牌組先放入 N 張名稱含 X 的隨機卡（例如人偶），
                    // 測「在已有同類卡的牌組中」多加一張的邊際價值；輸出 ctxgauntlet_*.csv，不混入正式評分
                    var baseFilter = Opt("--base-filter");
                    int baseCount = int.Parse(Opt("--base-count") ?? "0");
                    var basePool = baseFilter == null ? new List<string>() : Boot.Character(c).CardPool.AllCards
                        .Where(k => (baseFilter.StartsWith("rarity:") ? k.Rarity.ToString() == baseFilter[7..] : System.Text.RegularExpressions.Regex.IsMatch(k.GetType().Name, baseFilter)) && !CardValues.IsExcluded(k))
                        .Select(k => k.GetType().Name).OrderBy(x => x).ToList();
                    var baseExtra = seeds.ToDictionary(s => s, s =>
                    {
                        var rnd = new Random(RunSim.StableHash(c + "/" + s + "/base"));
                        return basePool.OrderBy(_ => rnd.Next()).Take(baseCount).ToList();
                    });
                    // 快照：每個種子對應一份第一幕 Boss 前的實戰牌組（從跑局中平均挑選）
                    var snaps = new Dictionary<string, (List<string> deck, List<string> relics)>();
                    if (snapDir != null)
                    {
                        var all = new List<(List<string>, List<string>)>();
                        foreach (var r in System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(OutDir, snapDir, c + ".json"))).RootElement.EnumerateArray())
                            foreach (var room in r.GetProperty("Rooms").EnumerateArray())
                                if ((snapRooms == null ? room.GetProperty("Type").GetString() == "Boss" && room.GetProperty("Act").GetInt32() == snapAct
                                        : snapRooms.Contains(room.GetProperty("Type").GetString()!) && room.GetProperty("Act").GetInt32() == snapAct)
                                    && room.TryGetProperty("Deck", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.Array)
                                    all.Add((d.EnumerateArray().Select(x => x.GetString()!.Split('|')[0]).ToList(),
                                             room.GetProperty("Relics").EnumerateArray().Select(x => x.GetString()!).ToList()));
                        if (all.Count == 0) throw new InvalidOperationException($"{snapDir}/{c}.json 沒有第一幕 Boss 前的快照");
                        for (int i = 0; i < seeds.Count; i++) snaps[seeds[i]] = all[(int)((long)i * all.Count / seeds.Count)];
                    }
                    void UseSnap(string s) { (RunSim.SnapDeck, RunSim.SnapRelics) = snaps.TryGetValue(s, out var sn) ? (sn.deck, sn.relics) : (null, null); }
                    // --loo：抽掉試煉。對每份快照牌組中的每種非基礎卡，抽掉一張換成起始打擊，與完整牌組配對比較；
                    // 輸出 loogauntlet_*.csv（win/hp_loss 為抽掉後，base_* 為完整牌組；貢獻 = base − 抽掉）。依種子分片。
                    if (args.Contains("--loo") && snapDir != null)
                    {
                        var starter = MegaCrit.Sts2.Core.Entities.Players.Player.CreateForNewRun(Boot.Character(c), MegaCrit.Sts2.Core.Unlocks.UnlockState.all, 1uL).Deck.Cards;
                        var filler = (starter.FirstOrDefault(k => k.GetType().Name.Contains("Strike")) ?? starter.First(k => k.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)).GetType().Name;
                        var info = pool.ToDictionary(k => k.GetType().Name, k => k);
                        var lpath = Path.Combine(OutDir, $"loogauntlet_{c}_{shard[0]}of{shard[1]}.csv");
                        using var lw = new StreamWriter(lpath) { AutoFlush = true };
                        lw.WriteLine("character,card,rarity,type,cost,seed,encounter,win,hp_loss,turns,base_win,base_hp_loss,base_turns");
                        foreach (var s in seeds.Where((_, i) => i % shard[1] == shard[0]))
                        {
                            UseSnap(s);
                            var full = await RunSim.Gauntlet(c, s, policy, new List<string>(), encs);
                            var names = RunSim.SnapDeck!.Select(x => x.TrimEnd('+')).Distinct().Where(info.ContainsKey).OrderBy(x => x).ToList();
                            foreach (var nm in names)
                            {
                                var card = info[nm];
                                var r = await RunSim.Gauntlet(c, s, policy, new List<string> { "-" + nm, filler }, encs);
                                for (int i = 0; i < r.Count; i++)
                                    lw.WriteLine($"{c},{nm},{card.Rarity},{card.Type},{(card.EnergyCost.CostsX ? "X" : card.EnergyCost.Canonical.ToString())},{s},{r[i].enc}," +
                                                 $"{(r[i].win ? 1 : 0)},{r[i].hpLoss:F4},{r[i].turns},{(full[i].win ? 1 : 0)},{full[i].hpLoss:F4},{full[i].turns}");
                            }
                            Console.WriteLine($"  [{c}] {s} act {snapAct}: {names.Count} 張");
                        }
                        Console.WriteLine($"輸出：{lpath}");
                        continue;
                    }
                    var path = Path.Combine(OutDir, (Opt("--csv-prefix") ?? (basicMode ? (Opt("--ctx-tag") is { } bt ? $"vgauntlet_{bt}_" : "bgauntlet_") : snapDir != null ? "dgauntlet_" : baseFilter == null ? "gauntlet_" : $"ctxgauntlet_{Opt("--ctx-tag") ?? baseFilter}{baseCount}_")) + $"{c}_{shard[0]}of{shard[1]}.csv");   // --csv-prefix: own file name (parallel jobs)
                    using var w = new StreamWriter(path) { AutoFlush = true };
                    w.WriteLine("character,card,rarity,type,cost,seed,encounter,win,hp_loss,turns,base_win,base_hp_loss,base_turns");
                    var baseline = new Dictionary<string, List<(string enc, bool win, double hpLoss, int turns)>>();
                    foreach (var s in seeds) { UseSnap(s); baseline[s] = await RunSim.Gauntlet(c, s, policy, baseExtra[s], encs); }
                    Console.WriteLine($"[{c} shard {shard[0]}/{shard[1]}] {mine.Count} 張卡 × {seeds.Count} 種子 × {encs.Count} 遭遇；基準勝率 " +
                                      $"{baseline.Values.SelectMany(x => x).Average(x => x.win ? 1.0 : 0):P0} base_hp_loss {baseline.Values.SelectMany(x => x).Average(x => x.hpLoss):F4}" +
                                      $" base_win_exact {baseline.Values.SelectMany(x => x).Average(x => x.win ? 1.0 : 0):F4} n {baseline.Values.Sum(x => x.Count)}");
                    foreach (var (vname, vid, card, vtag) in mine)
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        double du = 0; int n = 0;
                        foreach (var s in seeds)
                        {
                            UseSnap(s);
                            var r = await RunSim.Gauntlet(c, s, policy, baseExtra[s].Append(vid), encs);
                            for (int i = 0; i < r.Count; i++)
                            {
                                var b = baseline[s][i];
                                w.WriteLine($"{c},{vname}{vtag},{card.Rarity},{card.Type},{(card.EnergyCost.CostsX ? "X" : card.EnergyCost.Canonical.ToString())},{s},{r[i].enc}," +
                                            $"{(r[i].win ? 1 : 0)},{r[i].hpLoss:F4},{r[i].turns},{(b.win ? 1 : 0)},{b.hpLoss:F4},{b.turns}");
                                du += Utility(r[i]) - Utility(b); n++;
                            }
                        }
                        Console.WriteLine($"  {vname + vtag,-28} Δ={du / n:+0.000;-0.000} ({sw.ElapsedMilliseconds} ms)");
                    }
                    Console.WriteLine($"輸出：{path}");
                }
                return 0;
            }
            case "reliccheck":
                await RunSim.RelicCheck(Opt("--spec")!, policy);
                return 0;
            case "xcpick":
                RunSim.XcPick(Opt("--spec")!, policy);
                return 0;
            case "replay":
            {
                // replay X --spec output/replay_meruru.json --runs N [--floors 14,25]：
                // 以玩家實戰開戰時的牌組／遺物／藥水／HP 重打同一場遭遇（spec 由 replay_extract.py 產生），比較 bot 與玩家的結束 HP
                var spec = JsonDocument.Parse(File.ReadAllText(Opt("--spec") ?? throw new ArgumentException("--spec 必填"))).RootElement;
                var floors = Opt("--floors")?.Split(',').Select(int.Parse).ToHashSet();
                var acts = MegaCrit.Sts2.Core.Models.ActModel.GetDefaultList().ToList();
                static List<string> Arr(JsonElement e, string k) => e.TryGetProperty(k, out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToList() : new();
                var specList = spec.EnumerateArray().ToList();
                for (int fi = 0; fi < specList.Count; fi++)
                {
                    var f = specList[fi];
                    int floor = f.GetProperty("floor").GetInt32(), act = f.GetProperty("act").GetInt32();
                    if (floors != null && !floors.Contains(floor)) continue;
                    string ch = f.GetProperty("character").GetString()!, type = f.GetProperty("type").GetString()!;
                    var enemies = Arr(f, "enemies");
                    var want = enemies.Distinct().OrderBy(x => x).ToList();
                    var A = acts[Math.Min(act, acts.Count) - 1];
                    var pool = (type switch { "Elite" => A.AllEliteEncounters, "Boss" => A.AllBossEncounters, _ => A.AllRegularEncounters })
                        .Concat(MegaCrit.Sts2.Core.Models.ModelDb.AllEncounters).Distinct().ToList();
                    List<string> Mons(MegaCrit.Sts2.Core.Models.EncounterModel e) { try { return e.AllPossibleMonsters.Select(m => m.GetType().Name).Distinct().OrderBy(x => x).ToList(); } catch { return new(); } }
                    string? recEnc = f.TryGetProperty("encounter", out var re) ? re.GetString() : null;
                    var enc = (recEnc != null ? MegaCrit.Sts2.Core.Models.ModelDb.AllEncounters.FirstOrDefault(e => e.Id.Entry == recEnc) : null)
                        ?? pool.FirstOrDefault(e => Mons(e).SequenceEqual(want)) ?? pool.FirstOrDefault(e => want.All(Mons(e).Contains));
                    if (enc == null) { Console.WriteLine($"F{floor} {string.Join("/", enemies)}: 找不到遭遇"); continue; }
                    string encId = enc.Id.Entry;
                    RunSim.EncAct[encId] = act - 1;
                    RunSim.Ascension = f.GetProperty("asc").GetInt32();
                    RunSim.SnapDeck = Arr(f, "deck");
                    var rstate = f.TryGetProperty("relicState", out var rsj) ? rsj.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString() ?? "") : new();
                    RunSim.SnapRelics = Arr(f, "relics").Select(r => rstate.TryGetValue(r, out var st) ? r + "||" + st : r).ToList();
                    RunSim.StartSlots = f.TryGetProperty("slots", out var sl) ? sl.GetInt32() : null;
                    RunSim.StartPotions = Arr(f, "potions");
                    int maxHp = f.GetProperty("maxHp").GetInt32();
                    RunSim.StartHp = f.GetProperty("hp").GetInt32(); RunSim.StartMaxHp = maxHp;
                    var missing = RunSim.StartPotions.Where(p => RunSim.FindPotion(p) == null).ToList();
                    int userEnd = f.TryGetProperty("hpEnd", out var he) ? he.GetInt32() : -1;
                    var ends = new List<int>(); var effs = new List<int>(); int wins = 0; var hls = new List<double>(); var pus = new List<int>(); var tus = new List<int>(); var els = new List<double>();
                    // effective HP: end HP + heal still held in potions (user: the next fight's starting potions)
                    int userLeft = fi + 1 < specList.Count ? Arr(specList[fi + 1], "potions").Sum(pn => RunSim.FindPotion(pn) is { } pm ? (int)Policy.PVar(pm, "Heal") : 0) : 0;
                    int userEff = userEnd < 0 ? -1 : Math.Min(maxHp, userEnd + userLeft);
                    var lefts = new List<string>();
                    for (int i = 0; i < runs; i++)
                    {
                        if (Policy.Trace) Console.WriteLine($"── F{floor} {encId} seed P{seedBase + i}");
                        var r = (await RunSim.Gauntlet(ch, $"P{seedBase + i}", policy, Array.Empty<string>(), new[] { encId }))[0];
                        lefts.Add(RunSim.LastPotionsLeft); if (r.win) wins++; hls.Add(r.hpLoss); pus.Add(RunSim.LastPotionsUsed); tus.Add(RunSim.LastTurns); if (!r.win) els.Add(RunSim.LastEnemyLeft);
                        ends.Add(r.win ? (int)Math.Round((1 - r.hpLoss) * maxHp) : 0);
                        effs.Add(r.win ? Math.Min(maxHp, ends[^1] + RunSim.LastLeftHeal) : 0);
                        if (Policy.Trace) Console.WriteLine($"   result {(r.win ? "WIN" : "LOSS")} HP {ends[^1]}");
                    }
                    ends.Sort();
                    Console.WriteLine($"F{floor,2} {type,-7} {encId,-34} start {RunSim.StartHp}/{maxHp} you {userEnd,3} | bot win {wins}/{runs} avg {ends.Average():F1} med {ends[ends.Count / 2]} min {ends[0]} | eff you {userEff} bot {effs.Average():F1}" +
                                      (missing.Count > 0 ? $"  !unknown potions {string.Join(",", missing)}" : "") + $" | hl {hls.Average():F4} n {runs} pu {pus.Average():F2} tu {tus.Average():F1} el {(els.Count > 0 ? els.Average() : -1):F2} pl {string.Join(";", lefts)} rh {string.Join(",", hls.Select(x => x.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)))}");
                }
                RunSim.SnapDeck = null; RunSim.SnapRelics = null; RunSim.StartPotions = null; RunSim.StartSlots = null; RunSim.StartHp = null; RunSim.StartMaxHp = null;
                return 0;
            }
            case "cardinfo":
            {
                // cardinfo A,B,...: type / cost / keywords of the cards as the loaded game dll defines them
                // cardinfo ALL: every card (vanilla and mod) with rarity, target, keywords and DynamicVars
                if (args.Length > 1 && args[1] == "ALL")
                {
                    foreach (var k in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        try { Console.WriteLine($"CA|{k.GetType().FullName}|{k.Type}|{k.Rarity}|{k.TargetType}|{(k.EnergyCost.CostsX ? -1 : k.EnergyCost.GetResolved())}|{string.Join(",", k.Keywords)}|" + string.Join(";", k.DynamicVars.Values.Select(v => $"{v.Name}={v.BaseValue.ToString(System.Globalization.CultureInfo.InvariantCulture)}"))); }
                        catch (Exception e) { Console.WriteLine($"CX|{k.GetType().FullName}|{e.GetType().Name}"); }
                    return 0;
                }
                foreach (var n in (args.Length > 1 ? args[1] : "").Split(','))
                    if (MegaCrit.Sts2.Core.Models.ModelDb.AllCards.FirstOrDefault(c => c.GetType().Name == n) is { } k)
                        Console.WriteLine($"CI|{n}|{k.Type}|{k.EnergyCost.GetResolved()}|{string.Join(",", k.Keywords)}|endturn {k.HasTurnEndInHandEffect}");
                    else Console.WriteLine($"CI|{n}|missing");
                // class-name collisions (mod vs vanilla): name lookups (snapshots, replay specs) pick only one of them
                foreach (var g in MegaCrit.Sts2.Core.Models.ModelDb.AllCards.Cast<object>().Concat(MegaCrit.Sts2.Core.Models.ModelDb.AllRelics)
                             .Concat(MegaCrit.Sts2.Core.Models.ModelDb.AllPotions).GroupBy(m => (m is MegaCrit.Sts2.Core.Models.CardModel ? "card" : m is MegaCrit.Sts2.Core.Models.RelicModel ? "relic" : "potion") + ":" + m.GetType().Name)
                             .Where(g => g.Select(m => m.GetType().FullName).Distinct().Count() > 1))
                    Console.WriteLine($"DUP|{g.Key}|{string.Join(" ; ", g.Select(m => m.GetType().FullName).Distinct())}");
                return 0;
            }
            case "vardump":
            {
                // every mod card (all character pools): type, target and its DynamicVars (name=value, var class)
                foreach (var o in Boot.ModCharacters)
                    foreach (var k in Boot.Character(o).CardPool.AllCards.GroupBy(x => x.GetType().Name).Select(g => g.First()))
                        Console.WriteLine($"VD|{o}|{k.GetType().Name}|{k.Type}|{k.TargetType}|" + string.Join(";", k.DynamicVars.Values.Select(v => $"{v.Name}={v.BaseValue}:{v.GetType().Name}")));
                // tokens / generated cards outside the pools: every concrete CardModel type of the mod assembly
                var pooled = Boot.ModCharacters.SelectMany(o => Boot.Character(o).CardPool.AllCards).Select(k => k.GetType()).ToHashSet();
                var modAsm = Boot.Character(Boot.ModCharacters.First()).CardPool.AllCards.First().GetType().Assembly;
                foreach (var ty in modAsm.GetTypes().Where(x => !x.IsAbstract && typeof(MegaCrit.Sts2.Core.Models.CardModel).IsAssignableFrom(x) && !pooled.Contains(x)).OrderBy(x => x.Name))
                {
                    MegaCrit.Sts2.Core.Models.CardModel? k = null;
                    try { k = (MegaCrit.Sts2.Core.Models.CardModel)typeof(MegaCrit.Sts2.Core.Models.ModelDb).GetMethod("Card")!.MakeGenericMethod(ty).Invoke(null, null)!; } catch { }
                    if (k == null) continue;
                    Console.WriteLine($"VD|Token|{ty.Name}|{k.Type}|{k.TargetType}|" + string.Join(";", k.DynamicVars.Values.Select(v => $"{v.Name}={v.BaseValue}:{v.GetType().Name}")));
                }
                return 0;
            }
            case "midscan":
            {
                // Run-level card value: every pool card (or --cards) is added at a per-seed floor (--add-floor A-B, default 2-35)
                // of a full run; paired with the same seed without it. One CSV row per (card, seed): midscan_<char>_<i>of<n>.csv
                var af = (Opt("--add-floor") ?? "2-35").Split('-');
                RunSim.AddFloorMin = int.Parse(af[0]); RunSim.AddFloorMax = int.Parse(af[^1]);
                var sh = (Opt("--shard") ?? "0/1").Split('/').Select(int.Parse).ToArray();
                var only = Opt("--cards")?.Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
                var seeds = Enumerable.Range(seedBase, runs).Select(i => $"M{i}").ToList();
                foreach (var c in chars)
                {
                    // --any-pool: with --cards, also take named cards from other characters' pools (cards excluded for c)
                    var src = Boot.Character(c).CardPool.AllCards;
                    if (only != null && args.Contains("--any-pool"))
                        src = src.Concat(Boot.ModCharacters
                            .SelectMany(o => Boot.Character(o).CardPool.AllCards)).ToList();
                    var pool = src
                        .Where(k => k.Rarity is MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Common
                                    or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Uncommon
                                    or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare
                                    or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Ancient)
                        .Where(k => k.MultiplayerConstraint != MegaCrit.Sts2.Core.Entities.Cards.CardMultiplayerConstraint.MultiplayerOnly)
                        .Where(k => !CardValues.IsExcluded(k))
                        .Where(k => only == null || only.Contains(k.GetType().Name))
                        .Select(k => k.GetType().Name).Distinct().OrderBy(x => x)
                        .Where((_, i) => i % sh[1] == sh[0]).ToList();
                    var path = Path.Combine(OutDir, Opt("--csv-prefix") ?? "", $"midscan_{c}_{sh[0]}of{sh[1]}.csv");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    // resume: skip cards already complete in the csv
                    var done = File.Exists(path) ? File.ReadAllLines(path).Skip(1).Select(l => l.Split(',')[1]).GroupBy(x => x)
                        .Where(g => g.Count() >= seeds.Count).Select(g => g.Key).ToHashSet() : new HashSet<string>();
                    if (!File.Exists(path)) File.WriteAllText(path, "char,card,seed,add_floor,base_score,card_score,base_won,card_won,base_floor,card_floor,base_err,card_err\n");
                    else { var keep = File.ReadAllLines(path).Where((l, i) => i == 0 || done.Contains(l.Split(',')[1])); File.WriteAllLines(path, keep); }
                    var bases = new Dictionary<string, RunResult>();
                    foreach (var card in pool.Where(k => !done.Contains(k)))
                    {
                        var rows = new List<string>();
                        foreach (var s in seeds)
                        {
                            if (!bases.TryGetValue(s, out var b)) bases[s] = b = await RunSim.Run(c, s, policy);
                            // the run ended before the pickup floor: the card run is the same run (deterministic per seed)
                            var r = b.Floor < RunSim.AddFloorFor(s) && !b.Won ? b : await RunSim.Run(c, s, policy, new[] { card });
                            rows.Add(string.Join(",", c, card, s, RunSim.AddFloorFor(s), b.Score.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                                r.Score.ToString("F3", System.Globalization.CultureInfo.InvariantCulture), b.Won ? 1 : 0, r.Won ? 1 : 0, b.Floor, r.Floor, b.Errors, r.Errors));
                        }
                        File.AppendAllLines(path, rows);
                        Console.WriteLine($"{c} {card} done");
                    }
                }
                Console.WriteLine("SHARD DONE");
                return 0;
            }
            case "card":
            {
                var card = Opt("--card") ?? throw new ArgumentException("--card 必填");
                if (Opt("--add-floor") is { } af) { var p = af.Split('-'); RunSim.AddFloorMin = int.Parse(p[0]); RunSim.AddFloorMax = int.Parse(p[^1]); }
                var seeds = Enumerable.Range(seedBase, runs).Select(i => $"C{i}").ToList();
                var a = new List<RunResult>(); var b = new List<RunResult>();
                foreach (var c in chars)
                    foreach (var s in seeds)
                    {
                        a.Add(await RunSim.Run(c, s, policy));
                        b.Add(await RunSim.Run(c, s, policy, card.Split(',')));   // comma list: several forced cards
                    }
                double diff = b.Average(r => r.Score) - a.Average(r => r.Score);
                Console.WriteLine($"基準：{Tuner.Summary(a)} score {a.Average(r => r.Score):F2}");
                Console.WriteLine($"+{card}：{Tuner.Summary(b)} score {b.Average(r => r.Score):F2}");
                Console.WriteLine($"差異 {diff:+0.00;-0.00}（配對標準誤 {PairedSe(a, b):F2}）");
                return 0;
            }
        }
        Console.WriteLine("未知模式 " + mode);
        return 1;
    }

    /// <summary>單場效用：勝利 = 1 − 損血比例；戰敗 = −0.5。</summary>
    public static double Utility((string enc, bool win, double hpLoss, int turns) r) => r.win ? 1 - r.hpLoss : -0.5;

    static double PairedSe(List<RunResult> a, List<RunResult> b)
    {
        var d = a.Zip(b, (x, y) => y.Score - x.Score).ToList();
        if (d.Count < 2) return double.NaN;
        double m = d.Average();
        return Math.Sqrt(d.Sum(x => (x - m) * (x - m)) / (d.Count - 1) / d.Count);
    }
}
