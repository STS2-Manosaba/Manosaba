using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;

sealed class RoomLog
{
    public int Act, Floor;
    public string Type = "", Detail = "";
    /// <summary>Enemy HP left at combat end, as a fraction of their max HP (0 when all are dead).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double EnemyLeft;
    public int HpBefore, HpAfter, Turns;
    /// <summary>進房間時的牌組（"卡名[+]|稀有度"）與遺物（--room-snapshots 才記錄）；相鄰房間相減即可得知牌從哪個房間取得。</summary>
    public List<string>? Deck, Relics;
    /// <summary>--room-snapshots: max HP, held potions and potion slots on entering the room (lets a fight be replayed exactly).</summary>
    public int MaxHpBefore, Slots;
    public List<string>? Potions;
    /// <summary>Boss 戰逐回合紀錄（--boss-trace）。</summary>
    public List<string>? TurnLog;
    /// <summary>--block-audit: per player turn "incoming,startBlock,maxHandBlock,endBlock,attackCardsPlayed,energyStart".</summary>
    public List<string>? BlockLog;
}

sealed class RunResult
{
    public string Character = "", Seed = "";
    public bool Won;
    public int Act, Floor, Hp, MaxHp, Gold, Combats, Elites, Errors, BossesKilled, ActsTotal;
    public string DeathCause = "";
    public string PotionsAtDeath = "";   // potions still held when the run ended in a loss
    public List<string> Deck = new(), Relics = new(), Picks = new(), Skips = new(), MultiplayerOnlyInDeck = new(), Offers = new();
    public List<RoomLog> Rooms = new();
    public List<string> ErrorMessages = new();
    /// <summary>Engine errors that did not reach the simulator: Log.Error lines, exceptions swallowed by fire-and-forget tasks (SimFix.Note).</summary>
    public List<string> Silent = new();
    /// <summary>--card-use: card class -> [playable turns, turns played, plays, plays without a visible effect] (CardUse).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int[]>? CardUse;
    /// <summary>適合排序／調參的單一分數：每推進一層 +1，每幕 Boss +10，勝利 +30，加上剩餘 HP 比例。</summary>
    public double Score => Floor + BossesKilled * 10 + (Won ? 30 : 0) + (double)Hp / Math.Max(1, MaxHp);
}

/// <summary>
/// 沿用遊戲的地圖、房間生成、遭遇、獎勵、事件、商店與休息點模型跑完整一局；只把 UI 互動換成 Policy／BotSelector。
/// </summary>
static partial class RunSim
{
    static readonly MethodInfo RollRoomTypeFor = AccessTools.Method(typeof(RunManager), "RollRoomTypeFor");
    static readonly MethodInfo BuildBlacklist = AccessTools.Method(typeof(RunManager), "BuildRoomTypeBlacklist");
    static readonly MethodInfo CreateRoom = AccessTools.Method(typeof(RunManager), "CreateRoom");

    public static bool Verbose;
    /// <summary>card mode --add-floor A-B: add the extra cards at a per-seed floor in A..B instead of the starting deck (0 = start).</summary>
    public static int AddFloorMin, AddFloorMax;
    public static int AddFloorFor(string seed) =>
        AddFloorMax > 0 ? AddFloorMin + (int)((uint)StableHash(seed + "/addfloor") % (uint)(AddFloorMax - AddFloorMin + 1)) : 0;
    public static bool Trace => Policy.Trace;
    public static int MaxActs = 99;
    /// <summary>A fight still running after this many player turns counts as a loss (SIM_MAX_TURNS: lower it to test that path).</summary>
    /// <summary>SIM_FF=1: print what the attacks of a player take from the teammates (Murderous Impulse).</summary>
    static readonly bool FfLog = Environment.GetEnvironmentVariable("SIM_FF") == "1";
    static readonly int MaxTurns = int.TryParse(Environment.GetEnvironmentVariable("SIM_MAX_TURNS"), out var mt) ? mt : 60;
    /// <summary>
    /// Default on (12/22): roll each act from every act model of its index, seeded per run, like a real run with all acts unlocked
    /// (act 1 is Overgrowth or Underdocks). --default-acts: the engine's default list (always Overgrowth / Hive / Glory),
    /// which is what card scores before 12/22 were computed with.
    /// </summary>
    public static bool AltActs = true;
    public static IReadOnlyList<ActModel>? ActsFor(string seed) =>
        AltActs ? ActModel.GetRandomList(new MegaCrit.Sts2.Core.Random.Rng((ulong)(uint)StableHash(seed + "/acts")), UnlockState.all, isMultiplayer: true).ToList() : null;
    public static int Ascension { get => Decisions.Ascension; set => Decisions.Ascension = value; }

    public static async Task<RunResult> Run(string character, string seed, Policy policy, IEnumerable<string>? extraDeck = null)
    {
        var res = new RunResult { Character = character, Seed = seed };
        CardValues.Character = character;
        policy = policy.ForCharacter(character);
        var player = Player.CreateForNewRun(Boot.Character(character), UnlockState.all, 1uL);
        if (AuditPath != null) AuditContext.Value = new { character, seed };
        // --add-floor A-B: extra cards join the deck before a floor drawn per seed from A..B (like picking them up mid-run)
        int addAt = AddFloorFor(seed);
        var deferred = addAt > 0 ? extraDeck?.ToList() : null;
        if (deferred == null) foreach (var id in extraDeck ?? Array.Empty<string>()) AddCardToDeck(player, id);
        var run = RunState.CreateForTest(new[] { player }, acts: ActsFor(seed), ascensionLevel: Ascension, seed: seed);
        LocalContext.NetId = player.NetId;
        RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
        var selector = new BotSelector(policy) { Player = player, ExploreRng = new System.Random(StableHash(seed + "/explore")) };
        SimFix.NewRun(selector);
        using var _ = SimCompat.UseSelector(player, new SimFix.Selector(selector));
        var rng = new System.Random(StableHash(seed) ^ 0x5eed);
        try
        {
            RunManager.Instance.GenerateRooms();
            // 真遊戲建立新局時會對起始遺物呼叫 AfterObtained（例如 Miria 的 CabinetKey 單人時移除 Social／Exchange）
            if (FinalizeRelics) await RunManager.Instance.FinalizeStartingRelics();
            if (AuditPath != null) Audit(new { seed, start = AuditPlayer(player) });
            int floor = 0;
            for (int act = 0; act < Math.Min(run.Acts.Count, MaxActs); act++)
            {
                res.Act = act;
                await RunManager.Instance.SetActInternal(act);
                var map = run.Map;
                MapPoint? point = map.StartingMapPoint;
                while (point != null)
                {
                    floor++;
                    res.Floor = floor;
                    if (deferred != null && floor >= addAt)
                    {
                        foreach (var id in deferred)
                        {
                            var canon = FindCard(player, id) ?? throw new ArgumentException("card not found " + id);
                            await CardPileCmd.Add(run.CreateCard(canon, player), PileType.Deck);
                        }
                        deferred = null;
                    }
                    var log = new RoomLog { Act = act + 1, Floor = floor, HpBefore = player.Creature.CurrentHp };
                    if (RoomSnapshots)
                    {
                        log.Deck = player.Deck.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "") + "|" + c.Rarity).ToList();
                        log.Relics = player.Relics.Select(r => r.GetType().Name + "|" + r.Rarity + "|" + RelicState(r)).ToList();
                        log.MaxHpBefore = player.Creature.MaxHp;
                        log.Potions = player.Potions.Select(x => x.GetType().Name).ToList();
                        log.Slots = player.MaxPotionCount;
                    }
                    int bossesBefore = res.BossesKilled;
                    var roomRng = new System.Random(StableHash(seed + "/" + floor));
                    PreBoss = point.Children.Any(c => c.PointType == MapPointType.Boss);
                    Decisions.RestPoint = point;
                    Decisions.RestFights = res.Rooms.Select(r => new Decisions.Fight(r.Act, r.Type, Math.Max(0, r.HpBefore - r.HpAfter) / (double)player.Creature.MaxHp)).ToList();
                    if (Pimc.Enabled && Party == null && Pimc.RoomOk(point.PointType))
                    {
                        var snap = RunManager.Instance.ToSave(null);
                        (run, player) = await PimcVisit(snap, point.coord, policy, selector, res, log, seed, floor);
                        map = run.Map;
                        point = map.GetPoint(point.coord)!;
                        selector.Player = player;
                    }
                    else if (CfxTurns > 0 && point.PointType == MapPointType.Monster && run.CurrentActIndex == CfxAct && Party == null)
                    {
                        // counterfactual: from the room save, force the first card of turn T to the j-th ranked choice
                        // (j = 0 is the bot's own play), let the bot finish the fight, record HP lost and turns
                        var snap = RunManager.Instance.ToSave(null);
                        var coord = point.coord;
                        var rows = new List<string>();
                        for (int T = 1; T <= CfxTurns; T++)
                            for (int j = 0; j <= CfxAlts; j++)
                            {
                                var (r2, pl2) = await Restore(snap);
                                var pt2 = r2.Map.GetPoint(coord)!;
                                selector.Player = pl2; int np = selector.Picks.Count, ns = selector.Skips.Count, no = selector.Offers.Count;
                                CfxTurn = T; CfxIndex = j; CfxCard = null; CfxInvalid = false;
                                var tmp = new RunResult { Character = character, Seed = seed };
                                var l2 = new RoomLog();
                                int hp0 = pl2.Creature.CurrentHp;
                                try { await Visit(r2, pl2, pt2, policy, selector, tmp, l2, new System.Random(StableHash(seed + "/" + floor))); }
                                finally
                                {
                                    CfxTurn = 0;
                                    selector.Picks.RemoveRange(np, selector.Picks.Count - np);
                                    selector.Skips.RemoveRange(ns, selector.Skips.Count - ns);
                                    selector.Offers.RemoveRange(no, selector.Offers.Count - no);
                                }
                                if (CfxInvalid || CfxCard == null) break;
                                int hpLost = hp0 - Math.Max(0, pl2.Creature.CurrentHp);
                                rows.Add($"{character},{seed},{floor},{l2.Detail},{T},{j},{CfxCard},{hpLost},{l2.Turns},{(pl2.Creature.IsDead ? 1 : 0)},{hp0}");
                                if (l2.Turns < T) break;
                            }
                        lock (CfxRows) CfxRows.AddRange(rows);
                        (run, player) = await Restore(snap);
                        map = run.Map;
                        point = map.GetPoint(coord)!;
                        selector.Player = player;
                        await Visit(run, player, point, policy, selector, res, log, new System.Random(StableHash(seed + "/" + floor)));
                    }
                    else if (SearchVariants > 0 && point.PointType is MapPointType.Monster or MapPointType.Elite or MapPointType.Boss or MapPointType.Unknown)
                    {
                        // 戰鬥級搜尋：存檔 → 各種打法各打一次 → 讀檔 → 用最好的打法正式打
                        var snap = RunManager.Instance.ToSave(null);
                        var coord = point.coord;
                        int best = await PickVariant(snap, coord, policy, seed, floor, character, selector);
                        (run, player) = await Restore(snap);
                        map = run.Map;
                        point = map.GetPoint(coord)!;
                        selector.Player = player;
                        await Visit(run, player, point, Variant(policy, best), selector, res, log, new System.Random(StableHash(seed + "/" + floor)));
                        log.Detail += $" [v{best}]";
                    }
                    else await Visit(run, player, point, policy, selector, res, log, roomRng);
                    if (log.Type == "Boss" && res.BossesKilled == bossesBefore && !player.Creature.IsDead)
                    {
                        log.HpAfter = player.Creature.CurrentHp;
                        res.Rooms.Add(log);
                        res.DeathCause = log.Detail + " (Boss 未擊敗：戰鬥異常)";
                        return Finish(res, player, selector, false);
                    }
                    log.HpAfter = player.Creature.CurrentHp;
                    res.Rooms.Add(log);
                    HookCount.Hold(player);
                    // SIM_RUN_RELIC="LordsParasol@2,Anchor@1": give relics right after the first room of an act, where the ancients give theirs (value tests in full runs).
                    // Before that room there is no map history entry yet: relics that offer card or potion rewards threw and ended the run at floor 0
                    if (point == map.StartingMapPoint && Environment.GetEnvironmentVariable("SIM_RUN_RELIC") is { Length: > 0 } rr)
                        foreach (var ra in rr.Split(',').Select(x => x.Split('@')).Where(x => x.Length == 2 && int.Parse(x[1]) == act + 1))
                        {
                            selector.Context = BotSelector.Ctx.Event;
                            try { await RelicCmd.Obtain(ModelDb.AllRelics.First(r => r.GetType().Name == ra[0]).ToMutable(), player); }
                            catch (Exception e) { res.ErrorMessages.Add($"relic {ra[0]}: {Inner(e).GetType().Name}"); }   // needs set-up by the event that gives it (ArchaicTooth, DustyTome, SeaGlass)
                        }
                    if (run.Map != map && SimFix.On("new_map"))   // GoldenCompass replaced the act map: go on from the same place on the new one
                    {
                        map = run.Map;
                        point = map.GetPoint(point.coord) ?? map.StartingMapPoint;
                    }
                    if (Verbose) Console.WriteLine($"  A{log.Act} F{log.Floor,2} {log.Type,-9} {log.Detail,-40} HP {log.HpBefore}->{log.HpAfter}/{player.Creature.MaxHp} gold {player.Gold} deck {player.Deck.Cards.Count}");
                    if (player.Creature.IsDead) { res.DeathCause = log.Detail; res.PotionsAtDeath = string.Join("/", player.Potions.Select(x => x.GetType().Name)); return Finish(res, player, selector, false); }
                    // A10 (Double Boss): the last act goes on to a second boss right after the first one, without rewards or a rest in between
                    if (point == map.SecondBossMapPoint || point == map.BossMapPoint && (map.SecondBossMapPoint == null || !SimFix.On("second_boss"))) break;
                    point = ChoosePath(point, player, policy, rng, res, act);
                }
            }
            res.ActsTotal = Math.Min(run.Acts.Count, MaxActs);
            int second = SimFix.On("second_boss") && run.Acts.Take(res.ActsTotal).Any(a => a.HasSecondBoss) ? 1 : 0;
            return Finish(res, player, selector, !player.Creature.IsDead && res.BossesKilled >= res.ActsTotal + second);
        }
        catch (Exception e)
        {
            res.Errors++;
            res.ErrorMessages.Add("run: " + Inner(e).GetType().Name + ": " + Inner(e).Message + " @ " + Inner(e).StackTrace?.Split('\n').FirstOrDefault()?.Trim());
            return Finish(res, player, selector, false);
        }
        finally
        {
            try { RunManager.Instance.CleanUp(graceful: true); } catch { }
            try { CombatManager.Instance.Reset(graceful: false); } catch { }
        }
    }

    /// <summary>
    /// 戰鬥試煉：牌組 = 起始牌組 + extraDeck，依序打 encounters（每場前回滿 HP、不給獎勵），
    /// 回傳每場 (勝負, 損失 HP 比例, 回合數)。用於單卡邊際價值的低變異比較。
    /// </summary>
    public static async Task<List<(string enc, bool win, double hpLoss, int turns)>> Gauntlet(
        string character, string seed, Policy policy, IEnumerable<string> extraDeck, IReadOnlyList<string> encounters)
    {
        var outList = new List<(string, bool, double, int)>();
        CardValues.Character = character;
        policy = policy.ForCharacter(character);
        // SIM_VARIANT=n: play every fight with search variant n only (per-encounter style analysis without best-of selection)
        if (int.TryParse(Environment.GetEnvironmentVariable("SIM_VARIANT"), out var fixedVariant) && fixedVariant > 0)
            policy = Variant(policy, fixedVariant);
        var extra = extraDeck.ToList();
        foreach (var encId in encounters)
        {
            // 搜尋：每種打法各打一次（同種子、同抽牌），取勝利且損失最少者
            (string, bool, double, int)? best = null;
            for (int v = 0; v < Math.Max(1, Math.Min(SearchVariants, VariantNames.Length)); v++)
            {
                (string, bool, double, int) r1;
                if (AuditPath != null) AuditContext.Value = new { character, seed, encId, extra, attempt = v };
                try { r1 = await GauntletOne(character, seed, Variant(policy, v), extra, encId, v); }
                catch (Exception e) when (AuditPath != null)
                {
                    Audit(new { character, seed, encId, extra, attempt = v, outcome = Outcome(Inner(e), false, false, false), error = e.ToString() });
                    throw;
                }
                if (best == null || (r1.Item2 && !best.Value.Item2) || (r1.Item2 == best.Value.Item2 && r1.Item3 < best.Value.Item3 - 1e-9)) best = r1;
            }
            outList.Add(best!.Value);
        }
        return outList;
    }

    // Optional JSONL diagnostics. Each search attempt is independent of the legacy CSV score.
    static readonly string? AuditPath = Environment.GetEnvironmentVariable("HEADLESS_AUDIT");
    static readonly AsyncLocal<object?> AuditContext = new();
    static readonly object AuditLock = new();
    static void Audit(object row)
    {
        lock (AuditLock)
            File.AppendAllText(AuditPath!, System.Text.Json.JsonSerializer.Serialize(row) + Environment.NewLine);
    }
    // A failed task can report after the next fight has started. Keep its originating context.
    internal static void AuditError(string text)
    {
        if (AuditPath != null) Audit(new { context = AuditContext.Value, engineError = text });
    }
    static object AuditPlayer(Player p) => new {
        character = p.Character.GetType().Name, p.NetId, p.Creature.CurrentHp, p.Creature.MaxHp,
        deck = p.Deck.Cards.Select(k => k.GetType().Name + (k.IsUpgraded ? "+" : "")).ToArray(),
        relics = p.Relics.Select(r => r.GetType().Name).ToArray()
    };
    internal static string Outcome(Exception? error, bool limit, bool invalid, bool dead) =>
        error is TimeoutException ? "timeout" : error != null ? "exception" :
        limit ? "turn_limit" : invalid ? "invalid" : dead ? "defeat" : "victory";

    static Task<(string, bool, double, int)> GauntletOne(string character, string seed, Policy policy, List<string> extra, string encId, int attempt) =>
        Pimc.Enabled ? PimcGauntlet(character, seed, policy, extra, encId, attempt) : GauntletOneCore(character, seed, policy, extra, encId, attempt);

    /// <summary>--pimc in gauntlet mode: the trial fight is rebuilt from scratch (deterministic) for every replay.</summary>
    static async Task<(string, bool, double, int)> PimcGauntlet(string character, string seed, Policy policy, List<string> extra, string encId, int attempt)
    {
        var script = new List<int>();
        Pimc.Script = script;
        Pimc.Fps = new List<string>();
        Pimc.Fights++;
        async Task<double?> Roll(int rank, int s)
        {
            Pimc.Mode = 2; Pimc.Decision = 0; Pimc.Invalid = false; Pimc.BranchRank = rank; Pimc.SampleSeed = s; Pimc.LastUtility = null;
            try { await GauntletOneCore(character, seed, policy, extra, encId, attempt); }
            catch (PimcPause) { }
            finally { Pimc.Mode = 0; }
            return Pimc.LastUtility;
        }
        for (int it = 0; it < 600; it++)
        {
            Pimc.Mode = 1; Pimc.Decision = 0; Pimc.Invalid = false;
            try { return await GauntletOneCore(character, seed, policy, extra, encId, attempt); }
            catch (PimcPause) { }
            finally { Pimc.Mode = 0; }
            if (Pimc.Invalid) break;
            var ranks = Pimc.PauseRanks.ToList();
            if (ranks.Count <= 1) { script.Add(0); continue; }
            script.Add(await PimcChoose(ranks, Pimc.PauseNames.ToList(), Pimc.PauseInfo, encId, seed + "/" + encId, 0, Roll));
        }
        Pimc.Fallbacks++;
        return await GauntletOneCore(character, seed, policy, extra, encId, attempt);
    }

    static async Task<(string, bool, double, int)> GauntletOneCore(string character, string seed, Policy policy, List<string> extra, string encId, int attempt)
    {
        {
            var player = Player.CreateForNewRun(Boot.Character(character), UnlockState.all, 1uL);
            // 實戰牌組快照試煉：以跑局中的真實牌組（含升級）與遺物取代起始牌組
            if (SnapDeck != null)
            {
                foreach (var k in player.Deck.Cards.ToList()) player.Deck.RemoveInternal(k);
                foreach (var id in SnapDeck) AddCardToDeck(player, id.TrimEnd('+'), id.EndsWith('+'));
                foreach (var entry in SnapRelics ?? new())
                {
                    var parts = entry.Split('|');
                    string rn = parts[0];
                    var have = player.Relics.FirstOrDefault(r => r.GetType().Name == rn);
                    if (have == null && ModelDb.AllRelics.FirstOrDefault(r => r.GetType().Name == rn) is { } rel)
                        try { have = rel.ToMutable(); player.AddRelicInternal(have, silent: true); } catch { have = null; }
                    // 還原遺物的存檔狀態（等級經驗值、Coco 粉絲數、LegRing 旗標…）；舊快照沒有狀態欄則維持全新
                    if (have != null && parts.Length > 2 && RestoreRelicState) SetRelicState(have, parts[2]);
                }
            }
            foreach (var id in extra)
            {
                // "-Name"：從牌組移除一張該卡（基礎卡試煉的「少一張」）
                if (id.StartsWith('-'))
                {
                    var k = player.Deck.Cards.FirstOrDefault(x => x.GetType().Name == id[1..]);
                    if (k != null) player.Deck.RemoveInternal(k);
                }
                else AddCardToDeck(player, id.TrimEnd('+'), id.EndsWith('+') || UpgradeExtra);
            }
            var run = RunState.CreateForTest(new[] { player }, ascensionLevel: Ascension, seed: seed + "/" + encId);
            LocalContext.NetId = player.NetId;
            RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
            var selector = new BotSelector(policy) { Player = player };
            using var _ = SimCompat.UseSelector(player, selector);
            var res = new RunResult { Character = character, Seed = seed };
            try
            {
                RunManager.Instance.GenerateRooms();
                // 快照牌組已包含起始遺物的效果（例如 Mago 的開局塔羅牌），不再重複觸發
                if (FinalizeRelics && SnapDeck == null) await RunManager.Instance.FinalizeStartingRelics();
                if (SnapDeck == null && StartRelicState is { } srs && player.Relics.FirstOrDefault(r => r.GetType().Name == srs.relic) is { } sr)
                    SetRelicState(sr, srs.state);
                // --add-relic Name：測試用，開戰前加入指定遺物（例如 WhisperingEarring 的第一回合接管）
                if (AddRelic != null && player.Relics.All(r => r.GetType().Name != AddRelic) && ModelDb.AllRelics.FirstOrDefault(r => r.GetType().Name == AddRelic) is { } ar)
                    player.AddRelicInternal(ar.ToMutable(), silent: true);
                await RunManager.Instance.SetActInternal(EncAct.TryGetValue(encId, out var ea) ? ea : 0);
                if (StartMaxHp is { } smh) player.Creature.SetMaxHpInternal(smh);
                if (StartHp is { } sh) player.Creature.SetCurrentHpInternal(sh);
                // A10 ascension effects add an Ascender's Bane on run setup; a snapshot deck already has its own, so trim extras
                if (SnapDeck != null)
                {
                    int want = SnapDeck.Count(x => x.TrimEnd('+') == "AscendersBane");
                    foreach (var k in player.Deck.Cards.Where(x => x.GetType().Name == "AscendersBane").Skip(want).ToList())
                        player.Deck.RemoveInternal(k);
                }
                if (StartPotions != null)
                {
                    foreach (var p in player.Potions.ToList()) player.DiscardPotionInternal(p, silent: true);
                    if (StartSlots is { } ss && ss > player.MaxPotionCount) player.AddToMaxPotionCount(ss - player.MaxPotionCount);
                    else if (StartSlots is { } ss2 && ss2 < player.MaxPotionCount) player.SubtractFromMaxPotionCount(player.MaxPotionCount - ss2);
                    if (StartPotions.Count > player.MaxPotionCount) player.AddToMaxPotionCount(StartPotions.Count - player.MaxPotionCount);
                    foreach (var pn in StartPotions)
                        if (FindPotion(pn) is { } pm) player.AddPotionInternal(pm.ToMutable(), silent: true);
                        else res.ErrorMessages.Add("unknown potion " + pn);
                }
                var enc = (ModelDb.AllEncounters.FirstOrDefault(e => e.Id.Entry == encId)
                    ?? AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => { try { return a.GetTypes(); } catch { return Type.EmptyTypes; } })
                        .Where(t => typeof(EncounterModel).IsAssignableFrom(t) && !t.IsAbstract && ModelDb.Contains(t) && ModelDb.GetEntry(t) == encId)
                        .Select(t => ModelDb.GetById<EncounterModel>(ModelDb.GetId(t))).First()).ToMutable();   // event-only encounters (mod events) are not in AllEncounters
                var room = new CombatRoom(enc, run);
                var log = new RoomLog { Type = room.RoomType.ToString() };
                run.PushRoom(room);
                int max = player.Creature.MaxHp;
                int potStart = player.Potions.Count();
                var start = AuditPath == null ? null : AuditPlayer(player);
                Exception? failure = null;
                try { await Combat(run, player, room, policy, selector, res, log, giveRewards: false); }
                catch (Exception e) when (Inner(e) is not PimcPause) { failure = Inner(e); res.Errors++; res.ErrorMessages.Add(encId + ": " + Inner(e).Message); }
                finally
                {
                    try { await room.Exit(run); } catch { }
                    try { CombatManager.Instance.Reset(graceful: true); } catch { }
                    if (run.CurrentRoom == room) run.PopCurrentRoom();
                }
                bool win = !player.Creature.IsDead && res.Errors == 0;
                if (Pimc.Mode == 2 && res.Errors == 0) Pimc.LastUtility = Pimc.Utility(player, log.EnemyLeft);
                // replay: heal still held in potions (carried to the next fight), so keeping a heal is not scored as lost HP
                for (int tr = 0; ; tr++)   // a late engine continuation may still change the potion list: retry
                    try { LastLeftHeal = player.Potions.ToList().Sum(p => (int)Policy.PVar(p, "Heal")); break; }
                    catch (InvalidOperationException) when (tr < 20) { await Task.Delay(5); }
                LastPotionsLeft = string.Join(",", player.Potions.ToList().Select(p => p.GetType().Name));
                LastPotionsUsed = potStart - player.Potions.Count();   // net: crafted potions (Meruru) offset drunk ones
                LastEnemyLeft = log.EnemyLeft; LastTurns = log.Turns;
                // --loss-depth: a loss scores 1 + enemy HP left (1..2), so fights the deck never wins still rank cards by damage dealt
                if (AuditPath != null)
                    Audit(new { character, seed, encId, extra, attempt, start, log.Turns, hp = player.Creature.CurrentHp,
                        outcome = Outcome(failure, log.Detail.Contains("(stalemate)"), res.Errors != 0 || res.ErrorMessages.Count != 0 || max <= 0 || log.Turns == 0, player.Creature.IsDead),
                        error = failure?.ToString(), res.ErrorMessages });
                return (encId, win, win ? 1.0 - (double)player.Creature.CurrentHp / max : LossDepth ? 1.0 + log.EnemyLeft : 1.0, log.Turns);
            }
            finally
            {
                try { RunManager.Instance.CleanUp(graceful: true); } catch { }
                try { CombatManager.Instance.Reset(graceful: false); } catch { }
            }
        }
    }

    // ───────────── 戰鬥級搜尋（存檔／讀檔） ─────────────

    /// <summary>每場戰鬥試打的打法數（0 = 不搜尋）。</summary>
    public static int SearchVariants;

    static readonly string[] VariantNames = { "base", "defensive", "aggressive", "setup", "potions" };

    /// <summary>打法變體：0 基準、1 防守、2 進攻、3 佈局（能力／延遲效果／魔女化）、4 積極用藥水。</summary>
    public static Policy Variant(Policy p, int v)
    {
        if (v == 0) return p;
        var q = p.Clone();
        switch (v)
        {
            case 1: q.P["w_hp_taken"] = p["w_hp_taken"] * 2.5; break;
            case 2: q.P["w_hp_taken"] = p["w_hp_taken"] * 0.4; q.P["w_damage"] = p["w_damage"] * 1.5; break;
            case 3: q.P["w_power"] = p["w_power"] * 2; q.P["w_majoka"] = p["w_majoka"] * 2.5; q.DelayedBonus = 1.0; break;
            case 4: q.PotionLiberal = true; break;
        }
        return q;
    }

    /// <summary>讀檔：把整局還原到存檔時的狀態（玩家、牌組、遺物、藥水、RNG、地圖、遭遇佇列）。</summary>
    static async Task<(RunState run, Player player)> Restore(SerializableRun snap)
    {
        try { RunManager.Instance.CleanUp(graceful: true); } catch { }
        try { CombatManager.Instance.Reset(graceful: false); } catch { }
        var st = RunState.FromSerializable(snap);
        await RunManager.Instance.SetUpSavedSingleplayer(st, snap);
        var pl = st.Players[0];
        LocalContext.NetId = pl.NetId;
        SimCompat.ReattachSelector(pl);
        await RunManager.Instance.GenerateMap();
        return (st, pl);
    }

    /// <summary>每種打法各從存檔打一次這個房間，回傳結果最好的打法（非戰鬥房直接回傳 0）。</summary>
    static async Task<int> PickVariant(SerializableRun snap, MapCoord coord, Policy p, string seed, int floor, string character, BotSelector sel)
    {
        double bestU = double.NegativeInfinity;
        int best = 0;
        for (int v = 0; v < Math.Min(SearchVariants, VariantNames.Length); v++)
        {
            var (r, pl) = await Restore(snap);
            var pt = r.Map.GetPoint(coord)!;
            var vp = Variant(p, v);
            sel.Policy = vp; sel.Player = pl; int np = sel.Picks.Count, ns = sel.Skips.Count;
            try {
            var tmp = new RunResult { Character = character, Seed = seed };
            var log = new RoomLog();
            await Visit(r, pl, pt, vp, sel, tmp, log, new System.Random(StableHash(seed + "/" + floor)));
            if (v == 0 && log.Type is not ("Monster" or "Elite" or "Boss")) return 0;
            double u = pl.Creature.IsDead ? -1000 : pl.Creature.CurrentHp + 4 * pl.Potions.Count() + (tmp.BossesKilled > 0 ? 100 : 0) - 50 * tmp.Errors;
            if (Verbose) Console.WriteLine($"      search F{floor} {log.Detail} v{v}({VariantNames[v]}): HP {pl.Creature.CurrentHp} potions {pl.Potions.Count()} turns {log.Turns} u={u:F0}");
            if (u > bestU + 1e-9) { bestU = u; best = v; }
            }
            finally
            {
                sel.Policy = p;
                sel.Picks.RemoveRange(np, sel.Picks.Count - np);
                sel.Skips.RemoveRange(ns, sel.Skips.Count - ns);
            }
        }
        return best;
    }

    /// <summary>Rollouts stop when the fight ends (no rewards).</summary>
    public static bool NoRewards;

    /// <summary>
    /// --pimc: play this room's fight with card-play search (see Pimc). Each decision: replay the fight from the room save
    /// up to it, list the bot's top distinct cards, roll each out in shared resampled worlds, keep the greedy card unless
    /// another is better by Se standard errors. Returns the run state after the real (final) replay.
    /// </summary>
    static async Task<(RunState run, Player player)> PimcVisit(SerializableRun snap, MapCoord coord, Policy policy, BotSelector sel,
        RunResult res, RoomLog log, string seed, int floor)
    {
        var script = new List<int>();
        Pimc.Script = script;
        Pimc.Fps = new List<string>();
        Pimc.Fights++;
        System.Random RoomRng() => new System.Random(StableHash(seed + "/" + floor));
        for (int it = 0; it < 600; it++)
        {
            var (r, pl) = await Restore(snap);
            var pt = r.Map.GetPoint(coord)!;
            sel.Player = pl;
            int np = sel.Picks.Count, ns = sel.Skips.Count, no = sel.Offers.Count;
            int c0 = res.Combats, e0 = res.Elites, er0 = res.Errors, m0 = res.ErrorMessages.Count, b0 = res.BossesKilled;
            Pimc.Mode = 1; Pimc.Decision = 0; Pimc.Invalid = false;
            bool paused = false;
            try { await Visit(r, pl, pt, policy, sel, res, log, RoomRng()); }
            catch (PimcPause) { paused = true; }
            finally { Pimc.Mode = 0; }
            if (!paused) return (r, pl);
            // undo what the stopped replay recorded
            sel.Picks.RemoveRange(np, sel.Picks.Count - np);
            sel.Skips.RemoveRange(ns, sel.Skips.Count - ns);
            sel.Offers.RemoveRange(no, sel.Offers.Count - no);
            res.Combats = c0; res.Elites = e0; res.Errors = er0; res.BossesKilled = b0;
            res.ErrorMessages.RemoveRange(m0, res.ErrorMessages.Count - m0);
            if (Pimc.Invalid) break;
            var ranks = Pimc.PauseRanks.ToList();
            var names = Pimc.PauseNames.ToList();
            string info = Pimc.PauseInfo;
            if (ranks.Count <= 1) { script.Add(0); continue; }
            async Task<double?> Roll(int rank, int s)
            {
                var (rr, rp) = await Restore(snap);
                sel.Player = rp;
                int rnp = sel.Picks.Count, rns = sel.Skips.Count, rno = sel.Offers.Count;
                var tmp = new RunResult { Character = CardValues.Character, Seed = seed };
                var lg = new RoomLog();
                Pimc.Mode = 2; Pimc.Decision = 0; Pimc.Invalid = false; Pimc.BranchRank = rank; Pimc.SampleSeed = s;
                NoRewards = true;
                try { await Visit(rr, rp, rr.Map.GetPoint(coord)!, policy, sel, tmp, lg, RoomRng()); }
                catch (PimcPause) { }
                finally
                {
                    Pimc.Mode = 0; NoRewards = false;
                    sel.Picks.RemoveRange(rnp, sel.Picks.Count - rnp);
                    sel.Skips.RemoveRange(rns, sel.Skips.Count - rns);
                    sel.Offers.RemoveRange(rno, sel.Offers.Count - rno);
                }
                return Pimc.Invalid || tmp.Errors > 0 ? null : Pimc.Utility(rp, lg.EnemyLeft);
            }
            script.Add(await PimcChoose(ranks, names, info, log.Detail, seed, floor, Roll));
        }
        // the replay stopped matching the real line: play the fight without search
        Pimc.Fallbacks++;
        var (r2, pl2) = await Restore(snap);
        sel.Player = pl2;
        await Visit(r2, pl2, r2.Map.GetPoint(coord)!, policy, sel, res, log, RoomRng());
        return (r2, pl2);
    }

    /// <summary>
    /// One search decision. roll(rank, sampleSeed) replays to the decision, plays the rank-th card in that sample's world,
    /// finishes the fight and returns its utility (null = invalid replay). Same sample seeds for every candidate.
    /// </summary>
    static async Task<int> PimcChoose(List<int> ranks, List<string> names, string info, string enc, string seed, int floor,
        Func<int, int, Task<double?>> roll)
    {
        Pimc.Searched++;
        int d = Pimc.Script.Count;
        var u = ranks.ToDictionary(x => x, _ => new List<double?>());
        int sBase = StableHash(seed + "/" + floor + "/" + d);
        async Task<double?> Roll(int rank, int s)
        {
            var v = await roll(rank, sBase + 7919 * s);
            Pimc.Rollouts++;
            if (v == null) Pimc.InvalidRollouts++;
            return v;
        }
        for (int s = 0; s < Pimc.N1; s++)
            foreach (var rk in ranks) u[rk].Add(await Roll(rk, s));
        // nothing to learn when every candidate gave the same result in every sample
        bool same = ranks.All(rk => u[rk].SequenceEqual(u[0]));
        int best = ranks.Where(rk => rk != 0).MaxBy(rk => Pimc.Paired(u[rk], u[0]).mean);
        if (!same && Pimc.Paired(u[best], u[0]).mean > 0)
            for (int s = Pimc.N1; s < Pimc.N1 + Pimc.N2; s++)
            {
                u[0].Add(await Roll(0, s));
                u[best].Add(await Roll(best, s));
            }
        var (m, se, n) = Pimc.Paired(u[best], u[0]);
        bool sw = n >= 4 && m > Pimc.MinGain && m > Pimc.Se * se;
        if (sw) Pimc.Switched++;
        if (Pimc.LogPath != null)
        {
            string Mean(int rk) { var v = u[rk].Where(x => x.HasValue).Select(x => x!.Value).ToList(); return v.Count > 0 ? v.Average().ToString("F1", Inv) : "na"; }
            lock (Pimc.LogRows) Pimc.LogRows.Add(string.Join(",", CardValues.Character, seed, floor, enc, d, info.Replace(",", ";"),
                string.Join("/", ranks.Select((rk, i) => names[i] + "=" + Mean(rk))), names[ranks.IndexOf(best)], m.ToString("F2", Inv),
                se.ToString("F2", Inv), n, sw ? 1 : 0,
                // distillation targets: paired mean of each candidate vs the first choice (same samples), and the features
                string.Join("/", ranks.Select(rk => Pimc.Paired(u[rk], u[0]) is var p && p.n > 0 ? p.mean.ToString("F2", Inv) : "na")),
                Pimc.PauseFeat));
        }
        if (Verbose) Console.WriteLine($"      pimc F{floor} d{d} {info} | {string.Join(" ", ranks.Select((rk, i) => names[i]))} -> {(sw ? names[ranks.IndexOf(best)] : names[0])} (gain {m:F1} se {se:F1} n {n})");
        return sw ? best : 0;
    }

    static RunResult Finish(RunResult res, Player player, BotSelector sel, bool won)
    {
        res.Won = won;
        res.Silent = SimFix.TakeSilent();
        res.Hp = Math.Max(0, player.Creature.CurrentHp);
        res.MaxHp = player.Creature.MaxHp;
        res.Gold = player.Gold;
        res.Deck = player.Deck.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "")).ToList();
        res.MultiplayerOnlyInDeck = player.Deck.Cards.Where(CardValues.IsMultiplayerOnly).Select(c => c.GetType().Name).ToList();
        // 有等級的 Manosaba 遺物（LevelingPathCustomRelicModel.RelicLevel）記為 名稱@等級
        res.Relics = player.Relics.Select(r => r.GetType().Name + ((r.GetType().GetProperty("RelicLevel") ?? r.GetType().GetProperty("Stacks"))?.GetValue(r) is int lv ? "@" + lv : "")).ToList();
        int me = Party is { Count: > 1 } ? Party.IndexOf(player) : 0;
        res.Picks = SimFix.Selector.Mine(sel.Picks, me);
        res.Offers = SimFix.Selector.Mine(sel.Offers, me);
        res.Skips = SimFix.Selector.Mine(sel.Skips, me);
        return res;
    }

    /// <summary>快照試煉的基準牌組（"卡名[+]"）與遺物；null 表示用起始牌組。</summary>
    public static List<string>? SnapDeck, SnapRelics;
    /// <summary>快照試煉還原遺物存檔狀態（--no-relic-state 關閉）。</summary>
    public static bool RestoreRelicState = true;
    /// <summary>
    /// --relic-state "Relic|Prop=值;Prop=值"：非快照試煉（起始牌組）開戰前，把指定遺物的存檔狀態設成這個值。
    /// 例如 Coco 的直播設備粉絲數：起始牌組試煉預設是 0，但玩家拿到卡時通常已累積數個粉絲。
    /// </summary>
    public static (string relic, string state)? StartRelicState;
    /// <summary>--add-relic Name：試煉開戰前加入的遺物（測試用）。</summary>
    public static string? AddRelic;
    /// <summary>replay 模式：開戰時的 HP／最大 HP 與藥水欄（null 表示不覆寫）。</summary>
    public static int? StartHp, StartMaxHp, StartSlots;
    public static string LastPotionsLeft = "";
    public static int LastLeftHeal; public static int LastPotionsUsed; public static double LastEnemyLeft; public static int LastTurns;
    public static List<string>? StartPotions;

    public static PotionModel? FindPotion(string name) =>
        ModelDb.AllPotions.FirstOrDefault(p => p.GetType().Name == name)
        ?? AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => { try { return a.GetTypes(); } catch { return Type.EmptyTypes; } })
            .Where(t => t.Name == name && typeof(PotionModel).IsAssignableFrom(t) && !t.IsAbstract && ModelDb.Contains(t))
            .Select(t => ModelDb.GetById<PotionModel>(ModelDb.GetId(t))).FirstOrDefault();

    /// <summary>--upgraded：試煉加入的受測卡以升級版加入（量升級差距）。</summary>
    public static bool UpgradeExtra;
    public static bool LossDepth;

    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    static IEnumerable<PropertyInfo> SavedProps(object o) =>
        o.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(p => p.CanRead && p.GetCustomAttribute<MegaCrit.Sts2.Core.Saves.Runs.SavedPropertyAttribute>(true) != null
                        && (p.PropertyType.IsPrimitive || p.PropertyType == typeof(decimal) || p.PropertyType == typeof(string)));

    /// <summary>遺物的 [SavedProperty] 簡單型別屬性，格式 Prop=val;Prop=val。</summary>
    public static string RelicState(RelicModel r)
    {
        try { return string.Join(";", SavedProps(r).Select(p => p.Name + "=" + Convert.ToString(p.GetValue(r), Inv))); }
        catch { return ""; }
    }

    public static void SetRelicState(RelicModel r, string state)
    {
        var props = SavedProps(r).ToDictionary(p => p.Name);
        foreach (var kv in state.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int i = kv.IndexOf('=');
            if (i <= 0 || !props.TryGetValue(kv[..i], out var p)) continue;
            try { p.SetValue(r, Convert.ChangeType(kv[(i + 1)..], p.PropertyType, Inv)); } catch { }
        }
    }
    /// <summary>目前戰鬥是菁英或 Boss。</summary>
    public static bool BigFight;
    /// <summary>遭遇 → 所屬幕（0 起算），試煉時切到該幕。</summary>
    public static readonly Dictionary<string, int> EncAct = new();

    /// <summary>
    /// Card by class name. Mod and vanilla share some class names (BodySlam, Juggling, Strangle, Clumsy; see `cardinfo` DUP lines):
    /// prefer the one in the player's own card pool, else the vanilla one. Before 12/22 the first match won, so snapshot / card trials
    /// of Miria BodySlam, Leia Juggling and Ema Strangle used the vanilla card, and a vanilla Clumsy curse became Miria's Clumsy.
    /// </summary>
    static ILookup<string, CardModel>? cardsByName;
    public static CardModel? FindCard(Player? player, string name)
    {
        var all = (cardsByName ??= ModelDb.AllCards.ToLookup(c => c.GetType().Name, StringComparer.OrdinalIgnoreCase))[name].ToList();
        if (all.Count <= 1) return all.FirstOrDefault();
        var pool = player?.Character?.CardPool.AllCards.Select(c => c.GetType()).ToHashSet();
        return all.FirstOrDefault(c => pool != null && pool.Contains(c.GetType()))
               ?? all.FirstOrDefault(c => c.GetType().Namespace?.StartsWith("MegaCrit") == true) ?? all[0];
    }

    /// <summary>A card that joins the deck during a run (known to the run, unlike a card of the starting deck).</summary>
    internal static void AddCardInRun(Player player, string cardClass)
    {
        var card = player.RunState.CreateCard(FindCard(player, cardClass) ?? throw new ArgumentException("card not found " + cardClass), player);
        card.FloorAddedToDeck = player.RunState.TotalFloor;
        player.Deck.AddInternal(card);
    }

    static void AddCardToDeck(Player player, string cardClass, bool upgraded = false)
    {
        // "StrikeX@Spiral:1" = enchanted copy (study decks)
        string? ench = null; int enchN = 1;
        if (cardClass.IndexOf('@') is > 0 and var at) { var q = cardClass[(at + 1)..].Split(':'); ench = q[0]; if (q.Length > 1) enchN = int.Parse(q[1]); cardClass = cardClass[..at]; if (cardClass.EndsWith('+')) { upgraded = true; cardClass = cardClass.TrimEnd('+'); } }
        var canonical = FindCard(player, cardClass)
                        ?? throw new ArgumentException("找不到卡牌 " + cardClass);
        var card = canonical.ToMutable();
        // replay/snapshot decks name MadScience without its Tinker Time setup (type None throws on play -> the fight counted as a loss):
        // default to the plain Attack form, no rider
        if (card is MegaCrit.Sts2.Core.Models.Cards.MadScience ms && ms.TinkerTimeType == CardType.None) ms.TinkerTimeType = CardType.Attack;
        if (upgraded && card.IsUpgradable) { try { Policy.UpgradeInternalCompat(card); card.FinalizeUpgradeInternal(); } catch { } }
        card.FloorAddedToDeck = 1;
        player.Deck.AddInternal(card);
        if (ench != null)
        {
            var em = ModelDb.AllAbstractModelSubtypes.First(t => t.Name == ench && typeof(EnchantmentModel).IsAssignableFrom(t));
            CardCmd.Enchant(((EnchantmentModel)ModelDb.GetById<EnchantmentModel>(ModelDb.GetId(em))).ToMutable(), card, enchN);
        }
    }

    /// <summary>整幕路線規劃（--path-plan）。</summary>
    public static bool PathPlan;
    /// <summary>驗證用：菁英預估損失下限 0.35（--elite-min）。</summary>
    public static bool RoomSnapshots, BossTrace, BlockAudit;
    /// <summary>--cfx T: counterfactual first-card alternatives for turns 1..T of act (CfxAct, 0-based) hallway fights.</summary>
    public static int CfxTurns, CfxAlts = 3, CfxAct = 1, CfxTurn, CfxIndex;
    public static string? CfxCard;
    public static bool CfxInvalid;
    public static readonly List<string> CfxRows = new();
    /// <summary>--dmg-audit out.csv: end-of-turn predicted unblocked damage vs actual HP lost (single player).</summary>
    public static bool DmgAudit;
    public static readonly List<string> DmgRows = new();
    public static bool FinalizeRelics = true;
    public static bool EliteMin { get => Decisions.EliteMin; set => Decisions.EliteMin = value; }
    /// <summary>"角色|難度(0/10)|幕" → [菁英平均損失 HP 比例, 菁英戰死亡率]；--no-elite-risk 時為 null。</summary>
    public static Dictionary<string, double[]>? EliteRisk { get => Decisions.EliteRisk; set => Decisions.EliteRisk = value; }
    public static bool DeckStrength { get => Decisions.DeckStrength; set => Decisions.DeckStrength = value; }   // --deck-strength 開；A10 驗證 −2.17±0.80
    /// <summary>目前房間的下一步是 Boss（休息點據此決定回血）。</summary>
    static bool PreBoss;

    /// <summary>
    /// 列舉到 Boss 為止的所有路線，以本局實測的戰鬥損失模擬 HP，
    /// 評估「獎勵總和 + 抵達 Boss 時的 HP − 低血量進戰鬥的風險」，選最好路線的第一步。
    /// </summary>
    static MapPoint? PlanPath(List<MapPoint> kids, Player player, Policy p, RunResult res, int act)
    {
        double max = player.Creature.MaxHp;
        var fights = res.Rooms.Select(r => new Decisions.Fight(r.Act, r.Type, Math.Max(0, r.HpBefore - r.HpAfter) / max)).ToList();
        return Decisions.PlanPath(kids, player, p, fights, res.Character, act);
    }

    static MapPoint? ChoosePath(MapPoint from, Player player, Policy p, System.Random rng, RunResult res, int act)
    {
        // WingedBoots (3 times) and the Flight modifier: any point of the next row
        IEnumerable<MapPoint> next = from.Children;
        if (SimFix.On("free_travel") && player.RunState.Map is { } fm)
            next = MapTravel.GetTravelablePointsFrom(player.RunState, from).ToList() is { Count: > 0 } free ? free : from.Children;
        var kids = next.OrderBy(c => c.coord.row).ThenBy(c => c.coord.col).ToList();
        if (kids.Count == 0) return null;
        if (PathPlan && kids.Count > 1) return PlanPath(kids, player, p, res, act);
        double hpFrac = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
        double Score(MapPoint m) => m.PointType switch
        {
            MapPointType.Elite => hpFrac >= p["elite_hp_min"] ? p["w_elite"] : -3,
            MapPointType.Monster => p["w_monster"],
            MapPointType.Unknown => p["w_unknown"],
            MapPointType.RestSite => p["w_rest"] * (1 - hpFrac),
            MapPointType.Shop => player.Gold >= 100 ? p["w_shop"] : -1,
            MapPointType.Treasure => p["w_treasure"],
            _ => 0,
        } + rng.NextDouble() * 0.01;
        return kids.OrderByDescending(Score).First();
    }

    static async Task Visit(RunState run, Player player, MapPoint point, Policy policy, BotSelector sel, RunResult res, RoomLog log, System.Random rng)
    {
        run.AddVisitedMapCoord(point.coord);
        run.ActFloor = point.coord.row + 1;   // as EnterMapPointInternal; only the floor in Offers reads it (it was always 0)
        RoomHookDone = false;
        var blacklist = BuildBlacklist.Invoke(RunManager.Instance, new object?[] { run.CurrentMapPointHistoryEntry, point.Children });
        var roomType = (RoomType)RollRoomTypeFor.Invoke(RunManager.Instance, new[] { point.PointType, blacklist })!;
        var room = (AbstractRoom)CreateRoom.Invoke(RunManager.Instance, new object?[] { roomType, point.PointType, null })!;
        // --force-event Class:KEY+KEY: the first event room of act 2 becomes this event, answered with these options (value of an option, paired by seed)
        if (ForceEvent is { } fe && !ReferenceEquals(ForcedRun, run) && run.CurrentActIndex >= 1 && room is EventRoom)
        {
            ForcedRun = run;
            room = new EventRoom(ModelDb.AllEvents.First(e => e.GetType().Name == fe.name));
        }
        run.AppendToMapPointHistory(point.PointType, room.RoomType, room.ModelId);
        log.Type = room.RoomType.ToString();
        run.PushRoom(room);
        try
        {
            // 與 RunManager.EnterRoomInternal 相同的進房流程
            await Hook.BeforeRoomEntered(run, room);
            run.Act.MarkRoomVisited(room.RoomType);
            if (room is not CombatRoom) RunManager.Instance.ActionExecutor.Unpause();
            switch (room)
            {
                case CombatRoom cr: await Combat(run, player, cr, policy, sel, res, log); break;
                case EventRoom er: await EventParty(run, player, er, policy, sel, res, log, rng); break;
                case RestSiteRoom rr: await RestParty(run, player, rr, policy, sel, log); break;
                case MerchantRoom mr: foreach (var q in Party ?? new() { player }) await Shop(run, q, mr, SwitchTo(q, sel) ?? policy, sel, log); break;
                case TreasureRoom tr: foreach (var q in Party ?? new() { player }) { SwitchTo(q, sel); await Treasure(run, q, tr, sel, log); } break;
            }
        }
        catch (Exception e) when (Inner(e) is not PimcPause)
        {
            res.Errors++;
            var ie = Inner(e);
            SimFix.Note("room " + log.Detail, ie);
            res.ErrorMessages.Add($"{log.Type} {log.Detail}: {ie.GetType().Name}: {ie.Message} @ {ie.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Manosaba") || l.Contains("MegaCrit"))?.Trim()}");
            if (ie.Message.Contains("combat ID database") && Trace) Console.WriteLine("    [cardid] " + ie);
        }
        finally
        {
            try { await room.Exit(run); } catch { }
            try { CombatManager.Instance.Reset(graceful: true); } catch { }
            if (run.CurrentRoom == room) run.PopCurrentRoom();
        }
    }

    // ───────────── 戰鬥 ─────────────

    /// <summary>Multiplayer: all players in the run, each with its own policy and character (null = single player).</summary>
    public static List<Player>? Party;
    static Policy? PolicyOf(Player p) => PartyInfo.TryGetValue(p, out var i) ? i.pol : null;
    /// <summary>Plays given up for a teammate who wants the kill (mp_ema_kill).</summary>
    public static int KillsLeft;
    public static Dictionary<Player, (Policy pol, string ch)> PartyInfo = new();
    /// <summary>Switch the acting player (net id, selector, card values); returns that player's policy.</summary>
    static Policy? SwitchTo(Player q, BotSelector sel)
    {
        LocalContext.NetId = q.NetId;
        sel.Player = q;
        // synchronizers keep their own local player id (set at run start): point them at the acting player
        if (Party != null)
            foreach (var s in new object[] { RunManager.Instance.RewardsSetSynchronizer, RunManager.Instance.EventSynchronizer })
                AccessTools.Field(s.GetType(), "_localPlayerId")?.SetValue(s, q.NetId);
        if (!PartyInfo.TryGetValue(q, out var info)) return null;
        CardValues.Character = info.ch;
        CardValues.Mates = PartyInfo.Where(kv => kv.Key != q).Select(kv => kv.Value.ch).ToArray();
        sel.Policy = info.pol;
        return info.pol;
    }

    static async Task Combat(RunState run, Player player, CombatRoom room, Policy policy, BotSelector sel, RunResult res, RoomLog log, bool giveRewards = true)
    {
        var combat = room.CombatState;
        var enc = room.Encounter;
        log.Detail = enc.Id.Entry;
        res.Combats++;
        if (room.RoomType == RoomType.Elite) res.Elites++;
        foreach (var q in Party ?? new() { player }) if (!combat.Players.Contains(q)) combat.AddPlayer(q);
        if (!enc.HaveMonstersBeenGenerated) enc.GenerateMonstersWithSlots(run);
        foreach (var (monster, slot) in enc.MonstersWithSlots)
            combat.AddCreature(combat.CreateCreature(monster, CombatSide.Enemy, slot));
        // the combat is over when CombatEnded fires: IsInProgress goes false before the end-of-combat relics have run
        // (subscribe before the fight starts: Whispering Earring / Fur Coat fights can be won inside AfterCombatRoomLoaded)
        bool ended = false;
        void OnEnded(CombatRoom _) => ended = true;
        CombatManager.Instance.CombatEnded += OnEnded;
        using var unhook = new Undo(() => CombatManager.Instance.CombatEnded -= OnEnded);
        CombatManager.Instance.SetUpCombat(combat);
        await Hook.AfterRoomEntered(run, room);
        CombatManager.Instance.AfterCombatRoomLoaded();

        sel.Context = BotSelector.Ctx.Combat;
        bool big = room.RoomType is RoomType.Elite or RoomType.Boss;
        BigFight = big;
        if (SearchVariants == 0) policy = Policy.Style(policy, CardValues.Character, room.RoomType == RoomType.Boss);
        int turns = 0;
        var tl = BossTrace ? new List<string>() : null;   // Boss 戰全部保留；其他戰鬥只在死亡時保留
        if (tl != null) log.TurnLog = tl;
        var party = Party ?? new List<Player> { player };
        // A prevented death (Hiro DeathLoop) leaves HP at 0 for a moment before the heal: polled then, the fight was cut off and,
        // healed a moment later, scored as a win with the enemies still alive. A real wipe is one the engine acknowledged
        // (LoseCombat -> pending loss, or combat over); fall back to "dead for 2 s" in case it never does.
        var deadFor = new System.Diagnostics.Stopwatch();
        bool Wiped()
        {
            if (!party.All(q => q.Creature.IsDead)) { deadFor.Reset(); return false; }
            if (!CombatManager.Instance.IsInProgress || CombatManager.Instance.IsAboutToLose) return true;
            if (!deadFor.IsRunning) deadFor.Start();
            return deadFor.ElapsedMilliseconds > 2000;
        }
        // --dmg-audit: predicted unblocked damage at the end of each player turn vs HP actually lost by the next turn start
        string? dmgRow = null; int dmgHp = 0;
        void DmgFlush(int hpNow)
        {
            if (dmgRow == null) return;
            lock (DmgRows) DmgRows.Add($"{dmgRow},{dmgHp - hpNow}");
            dmgRow = null;
        }
        // an extra turn belongs to one player: the others are marked ready by the engine and do not start a turn
        var seenTurn = new Dictionary<Player, int>();
        // ... so they must not act in it either: a potion with a card choice (Skill Potion, Gambler's Brew) drunk by a teammate who takes no part un-ended
        // that teammate's turn and the fight hung (0.2% of the runs). The game itself has this hole in 0.111.1; the beta closed it (CanUnEndTurn).
        bool InTurn(Player q) => !q.Creature.IsDead && (Party == null || q.PlayerCombatState?.Phase == PlayerTurnPhase.Play);
        bool Fresh(Player q) => !q.Creature.IsDead && q.PlayerCombatState?.Phase == PlayerTurnPhase.Play && q.PlayerCombatState.TurnNumber > seenTurn.GetValueOrDefault(q);
        while (turns < MaxTurns)
        {
            // won before the first play phase (Whispering Earring plays cards by itself, Fur Coat enemies start at 1 HP): over as well
            await WaitUntil(() => !CombatManager.Instance.IsInProgress && (turns > 0 || !combat.Enemies.Any(e => e.IsAlive)) || Wiped()
                                  || party.Any(Fresh) && party.All(q => q.Creature.IsDead || Fresh(q) || Party != null && CombatManager.Instance.IsPlayerReadyToEndTurn(q))
                                  || Party != null && party.Any(q => q.PlayerCombatState?.TurnNumber > turns + 30));
            // multiplayer runaway: the engine keeps cycling turns without a play phase (seen after a teammate dies) -> stalemate
            if (Party != null && CombatManager.Instance.IsInProgress && party.Any(q => q.PlayerCombatState?.TurnNumber > turns + 30)) { turns = MaxTurns; break; }
            if (!CombatManager.Instance.IsInProgress || Wiped()) break;
            DmgFlush(Math.Max(0, player.Creature.CurrentHp));
            turns++;
            foreach (var q in party.Where(Fresh)) seenTurn[q] = q.PlayerCombatState!.TurnNumber;
            Policy PolOf(Player q)
            {
                var qp = SwitchTo(q, sel) ?? policy;
                if (Party != null && SearchVariants == 0) qp = Policy.Style(qp, CardValues.Character, room.RoomType == RoomType.Boss);
                return qp;
            }
            if (Party != null && policy["mp_interleave"] > 0)
            {
                // multiplayer: everyone plays at the same time; cards resolve in queue order -> round-robin one card per player
                var alive = party.Where(InTurn).ToList();
                var triedOf = alive.ToDictionary(q => q, _ => new HashSet<CardModel>());
                foreach (var q in alive) { if (!CombatManager.Instance.IsInProgress) break; await PlayerTurn(q, PolOf(q), true, 0, triedOf[q]); }
                if (policy["mp_interleave"] >= 2)
                {
                    // phased (players talk it over): first everyone plays setup cards (powers, debuffs, ally buffs, draw/energy),
                    // then attacks and block are played round-robin, so nobody attacks before a teammate's Vulnerable or Strength lands
                    bool Setup(CardModel k) => policy["mp_interleave"] >= 3
                        ? Policy.Var(k, "VulnerablePower") > 0 || Policy.Var(k, "WeakPower") > 0 || Policy.Var(k, "StrengthPower") > 0 || Policy.Var(k, "VigorPower") > 0
                        : k.Type != CardType.Attack && Policy.Var(k, "Block") <= 0 && Policy.Var(k, "CalculatedBlock") <= 0;
                    var setupActive = alive.ToList();
                    for (int round = 0; round < 40 && setupActive.Count > 0 && CombatManager.Instance.IsInProgress; round++)
                        foreach (var q in setupActive.ToList())
                        {
                            if (!CombatManager.Instance.IsInProgress) break;
                            var hand = q.PlayerCombatState?.Hand.Cards.ToList() ?? new();
                            var blocked = new HashSet<CardModel>(triedOf[q].Concat(hand.Where(k => !Setup(k))));
                            if (policy["mp_interleave"] >= 4)
                            {
                                // value-aware: a player joins the setup phase only while its own best card is a setup card
                                var qpol = PolOf(q);
                                var top = q.Creature.IsDead || q.PlayerCombatState?.Phase != PlayerTurnPhase.Play ? null
                                    : qpol.ChooseCard(q, combat, turns, new HashSet<CardModel>(triedOf[q]));
                                if (top == null || !Setup(top.Value.card)) { setupActive.Remove(q); continue; }
                                blocked = new HashSet<CardModel>(triedOf[q].Concat(hand.Where(k => k != top.Value.card)));
                            }
                            int before = blocked.Count;
                            int n = q.Creature.IsDead ? 0 : await PlayerTurn(q, PolOf(q), false, 1, blocked);
                            foreach (var k in blocked.Skip(before)) triedOf[q].Add(k);
                            if (n == 0) setupActive.Remove(q);
                        }
                }
                var active = alive.ToList();
                var done = new Dictionary<Player, (int energy, int cards)>();   // what a player who has finished still had
                (int energy, int cards) Means(Player q) => (q.PlayerCombatState?.Energy ?? 0, q.PlayerCombatState?.Hand.Cards.Count ?? 0);
                for (int round = 0; round < (policy["mp_ff_wait"] > 0 ? 80 : 40) && active.Count > 0 && CombatManager.Instance.IsInProgress; round++)
                    foreach (var q in active.ToList())
                    {
                        if (!CombatManager.Instance.IsInProgress) break;
                        if (policy["mp_ff_wait"] > 0 && !q.Creature.IsDead && PartyRules.Wait(q, active, combat)) continue;
                        if (q.Creature.IsDead || await PlayerTurn(q, PolOf(q), false, 1, triedOf[q]) == 0) { active.Remove(q); done[q] = Means(q); }
                        if (policy["mp_resume"] > 0)
                            foreach (var o in alive.Where(o => o != q && !active.Contains(o) && !o.Creature.IsDead && done.ContainsKey(o)).ToList())
                                if (Means(o) is var m && (m.energy > done[o].energy || m.cards > done[o].cards)) { triedOf[o].Clear(); active.Add(o); }
                    }
            }
            else
                foreach (var q in PartyRules.Order(party.Where(InTurn), policy).ToList())
                {
                    if (!CombatManager.Instance.IsInProgress) break;
                    if (q.Creature.IsDead) continue;
                    await PlayerTurn(q, PolOf(q));
                }
            if (Party != null) SwitchTo(player, sel);
            if (!CombatManager.Instance.IsInProgress || Wiped()) break;
            if (DmgAudit && Party == null)
            {
                int inc = Policy.IncomingDamage(player, combat), blk = player.Creature.Block;
                string mons = string.Join("/", combat.Enemies.Where(e => e.IsAlive && e.Monster != null).Select(e =>
                    e.Monster!.GetType().Name + ":" + string.Join("+", e.Monster.NextMove.Intents.Select(i => i.GetType().Name.Replace("Intent", "")))));
                string pw = string.Join("/", player.Creature.Powers.Select(x => x.GetType().Name.Replace("Power", "")));
                dmgHp = player.Creature.CurrentHp;
                dmgRow = $"{CardValues.Character},{res.Seed},{log.Detail},{room.RoomType},{turns},{dmgHp},{blk},{inc},{Math.Max(0, inc - blk)},{mons},{pw}";
            }
            foreach (var q in party.Where(q => !q.Creature.IsDead && q.PlayerCombatState?.Phase == PlayerTurnPhase.Play))
            { LocalContext.NetId = q.NetId; PlayerCmd.EndTurn(q, canBackOut: false); }
            // a teammate who died during this turn is not marked ready by the engine (only dead players at turn start are), so the turn never ends
            if (Party != null)
                foreach (var q in party.Where(q => q.Creature.IsDead && CombatManager.Instance.IsInProgress && !CombatManager.Instance.IsPlayerReadyToEndTurn(q)))
                    try { CombatManager.Instance.SetReadyToEndTurn(q, canBackOut: false); } catch { }
            LocalContext.NetId = player.NetId;
        }
        async Task<int> PlayerTurn(Player player, Policy policy, bool pre = true, int maxCards = 40, HashSet<CardModel>? triedIn = null)
        {
            int playedN = 0; PotionPolicy = policy; PotionRules.AllyAware = Party != null && policy["mp_potion_ally"] > 0;
            // block audit: what the hand could block at turn start (block cards only, best set within the energy)
            int auInc = 0, auBlk0 = 0, auMax = 0, auE = 0, auAtk = 0;
            if (BlockAudit && pre && Party == null && player.PlayerCombatState is { } aps)
            {
                auInc = Policy.IncomingDamage(player, combat); auBlk0 = player.Creature.Block; auE = aps.Energy;
                var bc = aps.Hand.Cards.Where(k => k.CanPlay(out _, out _) && !k.EnergyCost.CostsX)
                    .Select(k => (cost: Math.Max(0, k.EnergyCost.GetResolved()), blk: (int)(Policy.Var(k, "Block") + Policy.Var(k, "CalculatedBlock"))))
                    .Where(t => t.blk > 0).ToList();
                var best = new int[auE + 1];
                foreach (var (cost, blk) in bc)
                    for (int e = auE; e >= cost; e--) best[e] = Math.Max(best[e], best[e - cost] + blk);
                auMax = best[auE];
            }
            if (pre) {
            // 角色技能（技能按鈕，免費、冷卻制）：冷卻好就在出牌前發動
            if (policy["use_skills"] > 0 && CharacterSkills.TryUse(player))
            {
                try { await RunManager.Instance.ActionExecutor.FinishedExecutingActions(); } catch (Exception e) { res.ErrorMessages.Add("skill: " + Inner(e).Message); }
                SkillUses++;
            }
            if (player.Potions.Any() && policy["potion_smart"] > 0)
            {
                await RelicRules.CraftPotions(player);
                if (policy.PotSeq(player))
                    for (int pq = 0; pq < 15 && CombatManager.Instance.IsInProgress; pq++)
                    {
                        var one = policy.SmartPotions(player, combat, turns, big, NeverUsePotions);
                        if (one.Count == 0) break;
                        await UsePotionList(player, combat, new List<PotionModel> { one[0] });
                        if (player.Potions.Contains(one[0])) break;   // not used: stop instead of retrying
                        await RelicRules.CraftPotions(player);
                    }
                else await UsePotionList(player, combat, policy.SmartPotions(player, combat, turns, big, NeverUsePotions));
            }
            else if (player.Potions.Any() && policy.PotionsToUse(player, combat, turns, big) is > 0 and var np) await UsePotions(player, combat, np);
            // Block / energy potions judged by the whole turn plan (user 12/10): drinking first frees the energy of the Defends it replaces
            for (int pg = 0; pg < 5 && CombatManager.Instance.IsInProgress && policy.NextPlanPotion(player, combat, turns, big, NeverUsePotions) is { } planPot; pg++)
            {
                await UsePotionList(player, combat, new List<PotionModel> { planPot });
                BlockPlanUses++;
            }
            }
            var tried = triedIn ?? new HashSet<CardModel>();
            int genTries = 0;
            var loop = new LoopGuard(policy, player, combat, tried);
            var useStart = CardUse.On && player.PlayerCombatState != null ? CardUse.TurnStart(res, player) : null;
            for (int guard = 0; (maxCards < 40 ? guard < maxCards : loop.Next()) && CombatManager.Instance.IsInProgress && !player.Creature.IsDead; guard++)
            {
                if (player.PlayerCombatState?.Phase != PlayerTurnPhase.Play) break;
                var pick = policy.ChoosePlay(player, combat, turns, tried);
                if (Party != null && pick is { } pk && PartyRules.Avoid(policy, player, combat, pk.card, pk.target, Party, turns, PolicyOf))
                {
                    var ex = new HashSet<CardModel>(tried);   // not marked as tried: the card may still go to another enemy later
                    for (int lk = 0; lk < 12 && pick is { } p2 && PartyRules.Avoid(policy, player, combat, p2.card, p2.target, Party, turns, PolicyOf); lk++) { ex.Add(p2.card); pick = policy.ChoosePlay(player, combat, turns, ex); }
                    KillsLeft++;
                }
                if (CfxTurn > 0 && turns == CfxTurn && guard == 0 && pre && Party == null)
                {
                    // j-th ranked first card: the bot's best plan after excluding its first j choices
                    var ex = new HashSet<CardModel>(tried);
                    var alt = pick;
                    for (int i = 0; i < CfxIndex && alt != null; i++) { ex.Add(alt.Value.card); alt = policy.ChooseCard(player, combat, turns, ex); }
                    if (alt == null) CfxInvalid = true;
                    else { pick = alt; CfxCard = alt.Value.card.GetType().Name; }
                }
                if (Pimc.Mode != 0 && pick != null && Party == null)
                    pick = Pimc.OnDecision(policy, player, combat, turns, tried, pick.Value);
                if (Trace && guard == 0)
                    Console.WriteLine($"    T{turns} HP {player.Creature.CurrentHp} blk {player.Creature.Block} E {player.PlayerCombatState!.Energy} incoming {Policy.IncomingDamage(player, combat)} " +
                        $"enemies [{string.Join(", ", combat.Enemies.Where(e => e.IsAlive).Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp}+{e.Block} {string.Join("/", e.Monster!.NextMove.Intents.Select(i => i.GetType().Name.Replace("Intent", "")))}{string.Concat(e.Powers.Where(x => x.GetType().Name == "SandpitPower").Select(x => $" sand{x.Amount}"))}"))}] " +
                        $"hand [{string.Join(", ", player.PlayerCombatState.Hand.Cards.Select(c => c.GetType().Name))}] pots [{string.Join(", ", player.Potions.Select(pt => pt.GetType().Name))}]");
                if (tl != null && guard == 0)
                    tl.Add($"T{turns} HP {player.Creature.CurrentHp} blk {player.Creature.Block} E {player.PlayerCombatState!.Energy} in {Policy.IncomingDamage(player, combat)} " +
                        $"| {string.Join(", ", combat.Enemies.Where(e => e.IsAlive).Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp}+{e.Block} {string.Join("/", e.Monster!.NextMove.Intents.Select(i => i.GetType().Name.Replace("Intent", "")))} [{string.Join(",", e.Powers.Select(pw => pw.GetType().Name.Replace("Power", "") + pw.Amount))}]"))} " +
                        $"| hand {string.Join(",", player.PlayerCombatState.Hand.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "")))}");
                if (pick == null && loop.NoPick()) continue;
                if (pick == null)
                {
                    // gen_last_stand: no card left to play and the enemy turn is still lethal -> drink a card potion
                    // (Skill/Colorless/Attack/Power: the chosen card costs 0 this turn) and keep playing; deaths held them unused
                    if (genTries < 2 && CombatManager.Instance.IsInProgress && policy.GenLastStandPotion(player, combat) is { } gp)
                    {
                        genTries++;
                        tl?.Add($"  * gen potion {gp.GetType().Name}");
                        await UsePotionList(player, combat, new List<PotionModel> { gp });
                        continue;
                    }
                    break;
                }
                tl?.Add($"  > {pick.Value.card.GetType().Name} -> {pick.Value.target?.Monster?.GetType().Name}");
                if (Trace) Console.WriteLine($"      play {pick.Value.card.GetType().Name} -> {pick.Value.target?.Monster?.GetType().Name}");
                tried.Add(pick.Value.card);
                if (pick.Value.card.Type == CardType.Attack) auAtk++;
                // 欄位已滿且這張牌會產生藥水：先合成，仍滿就用掉當下價值最高的一瓶，避免新藥水浪費
                if (policy.NeedsRoom(player, pick.Value.card))
                {
                    await RelicRules.CraftPotions(player);
                    for (int fr = 0; fr < 2 && policy.NeedsRoom(player, pick.Value.card); fr++)
                    {
                        int before = player.Potions.Count();
                        PotionPreUses++;
                        await UsePotionList(player, combat, policy.SmartPotions(player, combat, turns, big, NeverUsePotions, freeOne: true));
                        if (player.Potions.Count() >= before) break;
                    }
                }
                var fxSnap = CardEffects.Before(player, combat, pick.Value.card);
                var useSnap = useStart != null ? CardUse.State(player, combat) : null;
                int useCost = useSnap == null ? 0 : useSnap.Energy - fxSnap.Energy;
                EnsureCardId(pick.Value.card);
                if (policy["zuma_gap"] > 0) NoahRules.BeforePlay(pick.Value.card, player);
                var ffHp = FfLog && Party != null ? party.Where(q => q != player && !q.Creature.IsDead).Select(q => (q, hp: q.Creature.CurrentHp, blk: q.Creature.Block)).ToList() : null;
                bool accepted = pick.Value.card.TryManualPlay(pick.Value.target);
                if (AuditPath != null && !giveRewards) Audit(new { context = AuditContext.Value, play = pick.Value.card.GetType().Name, upgraded = pick.Value.card.IsUpgraded });
                playedN++;
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                loop.Played(pick.Value.card, accepted);
                if (ffHp != null && pick.Value.card.Type == CardType.Attack)
                    foreach (var (q, hp, blk) in ffHp)
                        if (q.Creature.CurrentHp < hp || q.Creature.Block < blk) Console.WriteLine($"FF {res.Seed} {room.RoomType} T{turns} {player.Character.GetType().Name} -> {q.Character.GetType().Name} hp {hp - q.Creature.CurrentHp} block {blk - q.Creature.Block} dead {q.Creature.IsDead}");
                if (Trace) Console.WriteLine($"        -> [{string.Join(", ", combat.Enemies.Where(e => e.IsAlive).Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp} {string.Join("/", e.Monster!.NextMove.Intents.Select(i => i.GetType().Name.Replace("Intent", "")))}"))}]");
                try { CardEffects.After(player, combat, pick.Value.card, fxSnap); } catch { }
                if (useSnap != null && accepted && player.PlayerCombatState != null) CardUse.Played(res, pick.Value.card, useStart, useCost, useSnap, CardUse.State(player, combat));
                // 出牌後技能才就緒（例如雪莉 打出能力牌後可用「搜查・分析・解明」）：當回合就發動，不等下回合
                if (policy["use_skills"] > 0 && policy["skill_recheck"] > 0 && CombatManager.Instance.IsInProgress && CharacterSkills.TryUse(player))
                {
                    try { await RunManager.Instance.ActionExecutor.FinishedExecutingActions(); } catch (Exception e) { res.ErrorMessages.Add("skill: " + Inner(e).Message); }
                    SkillUses++;
                }
                // potions are not a fixed step before the cards (user 12/11): after every card (draws, new potions, enemies
                // dying, block gained) judge the potions again on the current state
                if (policy["potion_recheck"] > 0 && policy["potion_smart"] > 0 && CombatManager.Instance.IsInProgress && player.Potions.Any())
                {
                    await RelicRules.CraftPotions(player);
                    var again = policy.SmartPotions(player, combat, turns, big, NeverUsePotions);
                    if (again.Count > 0) { PotionRechecks += again.Count; await UsePotionList(player, combat, again); }
                }
            }
            // Fortifier after the cards (fortify_late) and last stand (potion_last_stand): shared with the in-game autopilot (Policy)
            if (CombatManager.Instance.IsInProgress && policy.FortifyLatePotion(player, combat, big) is { } fort)
            {
                await UsePotionList(player, combat, new List<PotionModel> { fort });
                FortifyUses++;
            }
            // craft first: two lesser halves made this turn (PotionSelect) are one stronger potion, not two weak ones
            if (CombatManager.Instance.IsInProgress && player.Potions.Any() && policy["potion_last_stand"] > 0) await RelicRules.CraftPotions(player);
            if (CombatManager.Instance.IsInProgress && policy.LastStandPotions(player, combat, NeverUsePotions) is { Count: > 0 } last)
            {
                await UsePotionList(player, combat, last);
                LastStandUses++;
            }
            tl?.Add($"  end HP {player.Creature.CurrentHp} blk {player.Creature.Block} E {player.PlayerCombatState?.Energy} [{string.Join(",", player.Creature.Powers.Select(pw => pw.GetType().Name.Replace("Power", "") + pw.Amount))}] | pot {string.Join(",", player.Potions.Select(pt => pt.GetType().Name))} | left {string.Join(",", (player.PlayerCombatState?.Hand.Cards ?? []).Select(c => c.GetType().Name + (c.CanPlay(out _, out _) ? "" : "!") + ":" + (c.EnergyCost.CostsX ? -1 : c.EnergyCost.GetResolved())))}");
            if (BlockAudit && pre && Party == null)
                (log.BlockLog ??= new()).Add($"{auInc},{auBlk0},{auMax},{player.Creature.Block},{auAtk},{auE},{player.Creature.CurrentHp}");
            if (Trace) Console.WriteLine($"    end T{turns} HP {player.Creature.CurrentHp} blk {player.Creature.Block} powers [{string.Join(", ", player.Creature.Powers.Select(pw => pw.GetType().Name + " " + pw.Amount))}] dead={player.Creature.IsDead}"
                + (player.PlayerCombatState?.OrbQueue is { } oq && oq.Orbs.Count > 0 ? $" orbs {oq.Orbs.Count}/{oq.Capacity} [{string.Join(",", oq.Orbs.Select(o => o.GetType().Name.Replace("PaintOrb", "")))}]" : ""));
            return playedN;
        }
        // a pending audit row counts only if the enemy turn happened: the player died (or the fight went on); a won fight drops it
        if (dmgRow != null && player.Creature.IsDead) DmgFlush(0);
        dmgRow = null;
        log.Turns = turns;
        {
            var en = combat.Enemies.ToList();
            double maxSum = en.Sum(e => (double)e.MaxHp);
            log.EnemyLeft = maxSum > 0 ? en.Where(e => e.IsAlive).Sum(e => (double)e.CurrentHp) / maxSum : 0;
        }
        if (turns >= MaxTurns && CombatManager.Instance.IsInProgress) { foreach (var q in party) q.Creature.SetCurrentHpInternal(0); log.Detail += " (stalemate)"; return; }   // counted as a loss; the engine never ends this fight, waiting for it only added a time-out error
        if (Wiped()) return;
        if (tl != null && room.RoomType != RoomType.Boss) log.TurnLog = null;
        await WaitUntil(() => !CombatManager.Instance.IsInProgress);
        if (SimFix.On("combat_end"))
            try { await WaitUntil(() => ended, 3000); } catch (TimeoutException) { SimFix.Note("combat end", "CombatEnded did not fire: " + log.Detail); }
        if (room.RoomType == RoomType.Boss && combat.Enemies.All(e => !e.IsAlive)) res.BossesKilled++;
        if (!giveRewards || NoRewards) return;
        if (!enc.ShouldGiveRewards && SimFix.On("no_reward_fights")) return;   // Battleworn Dummy: only what its event gives

        foreach (var q in party.Where(q => !q.Creature.IsDead))
            await Reward(q, SwitchTo(q, sel) ?? policy);
        if (Party != null) SwitchTo(player, sel);
        async Task Reward(Player player, Policy policy)
        {
            // 獎勵：遊戲自己的 RewardsSet（金幣、藥水、卡牌、菁英遺物…）
            sel.Context = BotSelector.Ctx.Reward;
            // 先合成騰出欄位，避免藥水獎勵因欄位滿而浪費
            if (policy["potion_smart"] > 0)
                try { await RelicRules.CraftPotions(player); } catch (Exception e) { res.ErrorMessages.Add("craft: " + Inner(e).Message); }
            var rewards = new RewardsSet(player).WithRewardsFromRoom(room);
            await rewards.GenerateWithoutOffering();
            if (SimFix.On("reward_hook")) await Hook.BeforeCombatRewardOffered(rewards, player.RunState, room);   // LastingCandy counts here
            foreach (var r in rewards.Rewards.ToList())
            {
                // 藥水欄滿：新藥水比最差的一瓶好就先丟掉那瓶
                if (r is PotionReward pr && Decisions.PotionToReplace(player, pr.Potion, policy) is { } drop)
                    try { await PotionCmd.Discard(drop); } catch (Exception e) { res.ErrorMessages.Add("potion swap: " + Inner(e).Message); }
                try { await r.SelectUnsynchronized(); }
                catch (Exception e) { res.Errors++; res.ErrorMessages.Add($"reward {r.GetType().Name}: {Inner(e).Message}"); }
            }
            try { await RelicRules.CraftPotions(player); } catch (Exception e) { res.ErrorMessages.Add("craft: " + Inner(e).Message); }
        }
    }

    static readonly MethodInfo IdCard = AccessTools.Method(typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.NetCombatCardDb), "IdCardIfNecessary");
    /// <summary>補登記卡牌 ID 的次數（搜尋讀檔後偶爾有牌沒被登記，打出時會拋例外中止戰鬥）。</summary>
    public static int CardIdRepairs;
    public static int PotionPreUses;
    public static int FortifyUses, LastStandUses, BlockPlanUses, PotionRechecks;
    public static int SkillUses;
    /// <summary>事件修正（預設開，--no-event-fix 關）：戰鬥型事件改為實際開戰、Amalgamator 自行實作、UI 例外的選項改選其他。</summary>
    public static bool CombatEvents = true;
    public static int EventFails;

    static void EnsureCardId(CardModel card)
    {
        var db = MegaCrit.Sts2.Core.GameActions.Multiplayer.NetCombatCardDb.Instance;
        if (db.TryGetCardId(card, out _)) return;
        IdCard.Invoke(db, new object[] { card });
        CardIdRepairs++;
        if (Trace) Console.WriteLine($"    [cardid] repaired {card.GetType().Name}");
    }

    /// <summary>不可使用的藥水：Tredecim（殺死魔女的藥）對 Manosaba 角色使用會立即死亡，只用於合成。</summary>
    static readonly HashSet<string> NeverUsePotions = new() { "Tredecim" };

    static async Task UsePotions(Player player, ICombatState combat, int max = 99)
    {
        await RelicRules.CraftPotions(player);
        await UsePotionList(player, combat, player.Potions.Where(p => !NeverUsePotions.Contains(p.GetType().Name)).Take(max).ToList());
    }

    /// <summary>Policy of the player using potions (multiplayer effect-based potion targets).</summary>
    public static Policy? PotionPolicy;

    static async Task UsePotionList(Player player, ICombatState combat, List<PotionModel> potions)
    {
        foreach (var potion in potions)
        {
            if (!CombatManager.Instance.IsInProgress || player.Creature.IsDead) return;   // died by the card just played: the potion would never finish
            if (Trace) Console.WriteLine($"      potion {potion.GetType().Name}");
            Creature? target = null;
            if (potion.TargetType == TargetType.AnyEnemy)
                target = PotionRules.EnemyTarget(potion, player, combat);
            else if (potion.TargetType is TargetType.AnyAlly or TargetType.AnyPlayer && PotionRules.AllyTarget(potion, player, combat) is { } at)
                target = at;
            else if (potion.TargetType is TargetType.AnyAlly or TargetType.Self or TargetType.AnyPlayer)
                target =potion.TargetType is TargetType.AnyAlly or TargetType.AnyPlayer && combat.PlayerCreatures.Where(a => (a != player.Creature || potion.TargetType == TargetType.AnyPlayer) && a.IsAlive && a.Player != null).ToList() is { Count: > 0 } allies
                    && (allies.Count > 1 || allies[0] != player.Creature)
                    ? (PotionPolicy is { } pp && pp["ally_target"] >= 2
                        ? allies.OrderByDescending(a => pp.AllyGain(potion.DynamicVars, a, combat) + (a == player.Creature ? 1e-6 : 0)).First()
                        : potion.TargetType == TargetType.AnyAlly
                            ? allies.OrderByDescending(a => Math.Max(0, Policy.IncomingDamage(a.Player!, combat) - a.Block)).ThenBy(a => (double)a.CurrentHp / Math.Max(1, a.MaxHp)).First()
                            : player.Creature)
                    : player.Creature;
            if (potion.TargetType == TargetType.AnyEnemy && target == null) continue;
            try { potion.EnqueueManualUse(target); await RunManager.Instance.ActionExecutor.FinishedExecutingActions(); } catch (Exception e) { SimFix.Note("potion " + potion.GetType().Name, e); }
        }
    }

    static async Task WaitUntil(Func<bool> cond, int timeoutMs = 10000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"combat stuck (inProgress={CombatManager.Instance.IsInProgress})" + (Party == null ? "" : " party " + string.Join(";", Party.Select(q => $"{q.NetId}:{q.PlayerCombatState?.Phase}/{q.PlayerCombatState?.TurnNumber}/dead={q.Creature.IsDead}/ready={CombatManager.Instance.IsPlayerReadyToEndTurn(q)}")) + $" side {CombatManager.Instance.DebugOnlyGetState()?.CurrentSide} action {RunManager.Instance.ActionExecutor.CurrentlyRunningAction}"));
            if (SimFix.Race) await Task.Yield(); else await Task.Delay(1);
        }
    }

    // ───────────── 其他房間 ─────────────

    public static (string name, string[] keys)? ForceEvent;
    static RunState? ForcedRun;
    /// <summary>事件選項學習值（output/event_values.json，--event-values 開啟）。</summary>
    public static Dictionary<string, double>? EventValues { get => Decisions.EventValues; set => Decisions.EventValues = value; }

    static bool RoomHookDone;

    /// <summary>Multiplayer: non-shared events are played by every player on their own copy; shared or combat events by the leader.</summary>
    static async Task EventParty(RunState run, Player player, EventRoom er, Policy policy, BotSelector sel, RunResult res, RoomLog log, System.Random rng)
    {
        var canon = er.CanonicalEvent;
        if (Party == null || canon.IsShared || canon.CanonicalEncounter != null) { await Event(run, player, er, policy, sel, res, log, rng); return; }
        string detail = "";
        foreach (var q in Party.Where(q => !q.Creature.IsDead))
        {
            var qp = SwitchTo(q, sel) ?? policy;
            var tmp = new RunResult { Character = PartyInfo.TryGetValue(q, out var inf) ? inf.ch : res.Character, Seed = res.Seed };
            var ql = new RoomLog();
            await Event(run, q, er, qp, sel, tmp, ql, rng);
            res.Errors += tmp.Errors; res.ErrorMessages.AddRange(tmp.ErrorMessages);
            detail = detail == "" ? ql.Detail : detail + " | " + ql.Detail[(ql.Detail.IndexOf(' ') is var k && k > 0 ? k + 1 : 0)..];
        }
        SwitchTo(player, sel);
        log.Detail = detail;
    }

    static async Task Event(RunState run, Player player, EventRoom room, Policy policy0, BotSelector sel, RunResult res, RoomLog log, System.Random rng)
    {
        var ev = room.CanonicalEvent.ToMutable();
        log.Detail = ev.Id.Entry;
        // 只有 Combat layout 的事件是「整個事件就是一場戰鬥」；Default layout 帶遭遇的事件（異常圖書館、地下室探索、燈籠鑰匙）有戰鬥／離開選項，照選項流程走
        // (single player: these events have options too - THE_LANTERN_KEY 100 gold or fight for the key, PUNCH_OFF Injury + relic or fight for relic + potion)
        bool pureFight = Party != null || !SimFix.On("event_fights");
        if (ev.CanonicalEncounter != null && (!CombatEvents || pureFight && ev.LayoutType == MegaCrit.Sts2.Core.Events.EventLayoutType.Combat))
        {
            // 戰鬥型事件（整個事件就是一場戰鬥）：直接開該遭遇並照常發獎勵（事件額外獎勵略過）
            if (!CombatEvents) { log.Detail += " (skipped: combat event)"; return; }
            log.Detail += " (combat)";
            var cr = new CombatRoom(ev.CanonicalEncounter.ToMutable(), run);
            run.PushRoom(cr);
            try { await Combat(run, player, cr, policy0, sel, res, log); }
            finally { try { CombatManager.Instance.Reset(graceful: true); } catch { } if (run.CurrentRoom == cr) run.PopCurrentRoom(); }
            return;
        }
        sel.Context = BotSelector.Ctx.Event;
        // 可能開戰的事件（CanonicalEncounter）必須帶戰鬥同步器；實際開戰由 EventFixes 攔下交給 RunSim.Event
        await ev.BeginEvent(player, ev.CanonicalEncounter != null ? new MegaCrit.Sts2.Core.Multiplayer.Game.EventCombatSynchronizer(run, run) : null, false);
        if (!RoomHookDone) { RoomHookDone = true; await Hook.AfterRoomEntered(run, room); }
        var chosen = new List<string>();
        var failed = new HashSet<string>();
        for (int i = 0; i < 20 && !ev.IsFinished && !player.Creature.IsDead; i++)
        {
            var opts = ev.CurrentOptions.Where(o => !o.IsLocked && !failed.Contains(o.TextKey)).ToList();
            var opt = Decisions.EventPick(ev.Id.Entry, opts, player, policy0, res.Character, run.CurrentActIndex, i == 0, rng, CombatEvents);
            if (ForceEvent is { } fe && fe.name == ev.GetType().Name)
                opt = opts.FirstOrDefault(o => fe.keys.Any(k => o.TextKey.EndsWith("." + k))) ?? (opts.Count == 1 ? opts[0] : opt);
            if (opt != null && Party != null && room.CanonicalEvent.IsShared && policy0["mp_event_vote"] > 0)
            {
                // shared event: every living player votes with its own planner; majority wins, ties go to the weakest player's choice
                var ballots = new List<(Player q, string key)>();
                foreach (var q in Party.Where(q => !q.Creature.IsDead))
                {
                    if (q == player) { ballots.Add((q, opt.TextKey)); continue; }
                    var qp = SwitchTo(q, sel) ?? policy0;
                    PartyInfo.TryGetValue(q, out var inf);
                    var qo = Decisions.EventPick(ev.Id.Entry, opts, q, qp, inf.ch ?? res.Character, run.CurrentActIndex, i == 0, new System.Random(StableHash(ev.Id.Entry) + i), CombatEvents);
                    if (qo != null) ballots.Add((q, qo.TextKey));
                }
                SwitchTo(player, sel);
                var top = ballots.GroupBy(b => b.key).Select(g => (g.Key, n: g.Count())).ToList();
                int max = top.Max(t => t.n);
                var tied = top.Where(t => t.n == max).Select(t => t.Key).ToHashSet();
                string win = tied.Count == 1 ? tied.First()
                    : ballots.Where(b => tied.Contains(b.key)).OrderBy(b => (double)b.q.Creature.CurrentHp / Math.Max(1, b.q.Creature.MaxHp)).First().key;
                opt = opts.FirstOrDefault(o => o.TextKey == win) ?? opt;
            }
            if (opt == null) break;
            chosen.Add(opt.TextKey);
            if (!CombatEvents) { await opt.Chosen(); }
            else
            {
                // 無頭環境下部分選項會因 UI（NGame/NEventRoom 為 null）丟例外：記下並改選其他選項
                try { await opt.Chosen(); }
                catch (Exception e) when (Inner(e) is NullReferenceException) { SimFix.Note("event " + opt.TextKey, e); failed.Add(opt.TextKey); chosen[^1] += "(fail)"; EventFails++; continue; }
            }
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            if (EventFixes.Pending is { } pd)
            {
                // 事件內開戰（EventFixes 攔下 EnterCombatWithoutExitingEvent）：照 EventCombatSynchronizer 建房、開戰、發獎勵，需要時回到事件
                EventFixes.Pending = null;
                var cr = new CombatRoom(pd.enc.ToMutable(), run) { ShouldResumeParentEventAfterCombat = pd.resume, ParentEventId = ev.Id };
                foreach (var r in pd.extra) cr.AddExtraReward(player, r);
                var detail = log.Detail;
                run.PushRoom(cr);
                await Hook.BeforeRoomEntered(run, cr);   // EnterRoomWithoutExitingCurrentRoom enters the fight like any room
                try { await Combat(run, player, cr, policy0, sel, res, log); }
                finally { try { CombatManager.Instance.Reset(graceful: true); } catch { } if (run.CurrentRoom == cr) run.PopCurrentRoom(); }
                chosen[^1] += $"(combat {pd.enc.Id.Entry} T{log.Turns})";
                log.Detail = detail;
                sel.Context = BotSelector.Ctx.Event;
                if (player.Creature.IsDead || !pd.resume) break;
                await ev.Resume(cr);
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                continue;
            }
            if (opt.IsProceed) break;
        }
        if (ev is MegaCrit.Sts2.Core.Models.Events.FakeMerchant fm && SimFix.Test("fake_merchant"))
            foreach (var e in fm.Inventory.RelicEntries.Where(e => e.Model != null && e.Model.GetType().Name != "FakeSneckoEye")
                         .OrderBy(e => Array.IndexOf(new[] { "FakeLeesWaffle", "FakeAnchor", "FakeMango", "FakeVenerableTeaSet", "FakeHappyFlower", "FakeBloodVial", "FakeOrichalcum", "FakeStrikeDummy" }, e.Model!.GetType().Name)).ToList())
            {
                string nm = e.Model!.GetType().Name;
                if (e.EnoughGold && await SimCompat.TryPurchase(e, fm.Inventory)) chosen.Add(nm);
            }
        if (chosen.Count > 0) log.Detail += " [" + string.Join(">", chosen.Select(k => k.Split('.').Last())) + "]";
    }

    /// <summary>
    /// 多人營火：先決定每人選項，再讓原本不休息的人在「隊友自己休息後仍低於 mp_mend_below」時改用 MEND 幫隊友補血。
    /// MEND 一律由這裡直接結算（原版 OnSelect 要等 UI 選目標）。
    /// </summary>
    static async Task RestParty(RunState run, Player player, RestSiteRoom room, Policy policy, BotSelector sel, RoomLog log)
    {
        var party = Party ?? new() { player };
        if (!RoomHookDone) { RoomHookDone = true; await Hook.AfterRoomEntered(run, room); }
        var plans = new List<(Player q, Policy p, List<RestSiteOption> opts, RestSiteOption? pick)>();
        foreach (var q in party)
        {
            var qp = SwitchTo(q, sel) ?? policy;
            var opts = RestSiteOption.Generate(q);
            plans.Add((q, qp, opts, Decisions.RestPick(opts, q, qp, PreBoss, PathPlan)));
        }
        var mendTo = new Dictionary<Player, Player>();
        if (party.Count > 1 && policy["mp_mend"] > 0)
        {
            double After(Player t) => ((double)t.Creature.CurrentHp
                + (plans.First(x => x.q == t).pick is HealRestSiteOption ? (double)HealRestSiteOption.GetBaseHealAmount(t.Creature) : 0)
                + mendTo.Count(kv => kv.Value == t) * (double)MendRestSiteOption.GetHealAmount(t)) / t.Creature.MaxHp;
            foreach (var pl in plans.Where(x => x.pick is not HealRestSiteOption && x.opts.Any(o => o.OptionId == "MEND" && o.IsEnabled)))
            {
                var t = party.Where(o => o != pl.q && !o.Creature.IsDead).OrderBy(After).FirstOrDefault();
                if (t != null && After(t) < policy["mp_mend_below"]) mendTo[pl.q] = t;
            }
        }
        foreach (var (q, qp, opts, pick0) in plans)
        {
            SwitchTo(q, sel);
            var pick = pick0;
            if (pick?.OptionId == "MEND" && !mendTo.ContainsKey(q))
            {
                var t = party.Where(o => o != q && !o.Creature.IsDead).OrderBy(o => (double)o.Creature.CurrentHp / o.Creature.MaxHp).FirstOrDefault();
                if (t != null) mendTo[q] = t; else pick = opts.FirstOrDefault(o => o.OptionId != "MEND");
            }
            if (mendTo.TryGetValue(q, out var target))
            {
                log.Detail = "Mend";
                MendCount++;
                await CreatureCmd.Heal(target.Creature, MendRestSiteOption.GetHealAmount(target));
                await Hook.AfterRestSiteHeal(target.RunState, target, isMimicked: false);
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                continue;
            }
            // rest_explore: data collection only - heal or smith by a coin flip; logged as "Heal ?hp/max" / "Smith ?hp/max"
            string flip = "";
            if (qp["rest_explore"] > 0 && opts.OfType<HealRestSiteOption>().FirstOrDefault(o => o.IsEnabled) is { } oh && opts.OfType<SmithRestSiteOption>().FirstOrDefault(o => o.IsEnabled) is { } os
                && q.Creature.CurrentHp < q.Creature.MaxHp && sel.ExploreRng.NextDouble() < qp["rest_explore"])
            {
                bool own = pick is HealRestSiteOption; pick = sel.ExploreRng.Next(2) == 0 ? oh : os;
                flip = $" ?{q.Creature.CurrentHp}/{q.Creature.MaxHp}{(PreBoss ? " boss" : "")} rule {(own ? "heal" : "other")}";
            }
            await Rest(run, q, room, qp, sel, log, pick);
            log.Detail += flip;
            // rest_tent: MiniatureTent leaves the other options open (the in-game autopilot already takes them one by one); the simulator stopped after one
            if (qp["rest_tent"] > 0 && pick != null)
            {
                var left = opts.Where(o => o != pick && o.OptionId != "MEND").ToList(); string all = log.Detail;
                while (left.Count > 0 && !Hook.ShouldDisableRemainingRestSiteOptions(run, q) && Decisions.RestPick(left, q, qp, PreBoss, PathPlan) is { IsEnabled: true } more)
                {
                    await Rest(run, q, room, qp, sel, log, more);
                    all += "+" + log.Detail; left.Remove(more);
                }
                log.Detail = all;
            }
        }
    }

    public static int MendCount;

    static async Task Rest(RunState run, Player player, RestSiteRoom room, Policy p, BotSelector sel, RoomLog log, RestSiteOption? pick)
    {
        if (pick == null) return;
        sel.Context = pick is SmithRestSiteOption ? BotSelector.Ctx.Upgrade : pick is CookRestSiteOption ? BotSelector.Ctx.Remove : BotSelector.Ctx.Event;
        log.Detail = pick.GetType().Name.Replace("RestSiteOption", "");
        await pick.OnSelect();
        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
    }

    /// <summary>商店改為預算內最佳組合（預設開啟，--old-shop 關閉）。</summary>
    public static bool ShopKnapsack = true;

    /// <summary>
    /// 列出所有值得買的項目（卡＝選卡價值超過門檻的部分、移除、遺物、藥水），
    /// 在目前金幣內列舉組合取總價值最高者；昂貴的好東西不會被便宜的小東西擠掉。
    /// </summary>
    static async Task ShopPlan(Player player, MerchantInventory inv, Policy p, BotSelector sel, List<string> bought)
    {
        foreach (var (e, ctx, name) in Decisions.ShopPlan(player, inv, p))
        {
            if (!e.EnoughGold) continue;
            sel.Context = ctx;
            if (e is MerchantCardRemovalEntry { Used: true }) continue;
            if (!await SimCompat.TryPurchase(e, inv)) continue;
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            bought.Add(name);
        }
    }

    static async Task Shop(RunState run, Player player, MerchantRoom room, Policy p, BotSelector sel, RoomLog log)
    {
        // the room is not entered through EnterInternal: give it its run and inventories first (Lord's Parasol buys from them on entry)
        var inv = SimCompat.ShopInventory(run, player, room);
        // the shop screen marks the removal as used (one per shop); without it the entry stayed for sale after LordsParasol's free removal
        if (SimFix.On("removal_used") && inv.CardRemovalEntry is { } re0) re0.PurchaseCompleted += (_, _) => re0.SetUsed();
        if (!RoomHookDone)
        {
            RoomHookDone = true;
            await Hook.AfterRoomEntered(run, room);
            if (player.Relics.Any(r => r.GetType().Name == "LordsParasol"))   // runs detached (TaskHelper.RunSafely); the free removal is its last step
            {
                sel.Context = BotSelector.Ctx.Remove;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 3000 && (inv.CardEntries.Any(e => e.IsStocked) || inv.RelicEntries.Any(e => e.IsStocked) || inv.PotionEntries.Any(e => e.IsStocked) && player.HasOpenPotionSlots
                    || inv.CardRemovalEntry is { IsStocked: true })) await Task.Delay(1);
                // its last step is the free removal (OnTryPurchaseWrapper sets nothing: SetUsed comes from the shop screen, here from PurchaseCompleted above)
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            }
        }
        var bought = new List<string>();
        if (ShopKnapsack && SimFix.Test("shop_replan"))
        {
            for (int k = 0, n = -1; k < 12 && n != bought.Count; k++) { n = bought.Count; await ShopPlan(player, inv, p, sel, bought); if (bought.Count > n && k > 0) bought.Insert(n, "/"); }
            log.Detail = bought.Count > 0 ? "bought " + string.Join(",", bought) : "nothing"; return;
        }
        if (ShopKnapsack) { await ShopPlan(player, inv, p, sel, bought); log.Detail = bought.Count > 0 ? "bought " + string.Join(",", bought) : "nothing"; return; }
        for (int i = 0; i < 6; i++)
        {
            int deck = player.Deck.Cards.Count;
            double threshold = p.BasePickThreshold + p["deck_size_penalty"] * Math.Max(0, deck - 12);
            var cands = new List<(MerchantEntry e, double v, BotSelector.Ctx ctx, string name)>();
            if (!bought.Contains("remove") && inv.CardRemovalEntry is { } rem && rem.EnoughGold && player.Deck.Cards.Any(c => RelicRules.RemoveScore(c, player) < 0.7))
                cands.Add((rem, p["shop_remove_value"], BotSelector.Ctx.Remove, "remove"));
            foreach (var ce in inv.CardEntries.Where(e => e.EnoughGold && e.CreationResult != null && !CardValues.IsExcluded(e.CreationResult.Card)))
            {
                double q = p.PickValue(ce.CreationResult!.Card, player, synergy: false) - threshold;
                if (q > 0) cands.Add((ce, q, BotSelector.Ctx.Reward, ce.CreationResult.Card.GetType().Name));
            }
            foreach (var re in inv.RelicEntries.Where(e => e.EnoughGold && e.Model != null))
                cands.Add((re, p["shop_relic_value"], BotSelector.Ctx.Reward, re.Model!.GetType().Name));
            if (cands.Count == 0) break;
            var best = cands.OrderByDescending(c => c.v / Math.Max(50, c.e.Cost)).First();
            sel.Context = best.ctx;
            if (!await SimCompat.TryPurchase(best.e, inv)) break;
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            bought.Add(best.name);
        }
        log.Detail = bought.Count > 0 ? "bought " + string.Join(",", bought) : "nothing";
    }

    static async Task Treasure(RunState run, Player player, TreasureRoom room, BotSelector sel, RoomLog log)
    {
        sel.Context = BotSelector.Ctx.Reward;
        int before = player.Relics.Count();
        if (!RoomHookDone) { RoomHookDone = true; await Hook.AfterRoomEntered(run, room); }
        if (SimFix.On("chest"))
        {
            // the chest's gold (42-52, x0.75 at A3+), Spoils Map's 600 gold; nothing at all in SilverCrucible's first chest
            var one = RunManager.Instance.OneOffSynchronizer;
            await (Task)AccessTools.Method(one.GetType(), "DoTreasureRoomRewards").Invoke(one, new object[] { player })!;
            await (await MegaCrit.Sts2.Core.Commands.RewardsCmd.GenerateForRoomEnd(player, room)).Offer();
            if (!Hook.ShouldGenerateTreasure(run, player)) { log.Detail = "(empty)"; return; }
            if (Party == null)
            {
                // relic from the shared bag (no character relics) with the treasure room's own random stream
                var sync = RunManager.Instance.TreasureRoomRelicSynchronizer;
                sync.BeginRelicPicking();
                var got = sync.CurrentRelics?.FirstOrDefault()?.ToMutable();
                AccessTools.Method(sync.GetType(), "EndRelicVoting").Invoke(sync, null);
                if (got != null) await RelicCmd.Obtain(got, player);
                log.Detail = got?.GetType().Name ?? "";
                return;
            }
        }
        var reward = new RelicReward(player);
        reward.Populate();
        await reward.SelectUnsynchronized();
        log.Detail = player.Relics.Skip(before).FirstOrDefault()?.GetType().Name ?? "";
    }

    public static int StableHash(string s)
    {
        unchecked
        {
            int h = (int)2166136261;
            foreach (var ch in s) h = (h ^ ch) * 16777619;
            return h & 0x7fffffff;
        }
    }

    sealed class Undo(Action a) : IDisposable { public void Dispose() => a(); }

    static Exception Inner(Exception e)
    {
        while (e is TargetInvocationException or AggregateException or TypeInitializationException && e.InnerException != null) e = e.InnerException!;
        return e;
    }
}
