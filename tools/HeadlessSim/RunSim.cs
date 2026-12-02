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
    public int HpBefore, HpAfter, Turns;
    /// <summary>進房間時的牌組（"卡名[+]|稀有度"）與遺物（--room-snapshots 才記錄）；相鄰房間相減即可得知牌從哪個房間取得。</summary>
    public List<string>? Deck, Relics;
    /// <summary>Boss 戰逐回合紀錄（--boss-trace）。</summary>
    public List<string>? TurnLog;
}

sealed class RunResult
{
    public string Character = "", Seed = "";
    public bool Won;
    public int Act, Floor, Hp, MaxHp, Gold, Combats, Elites, Errors, BossesKilled, ActsTotal;
    public string DeathCause = "";
    public List<string> Deck = new(), Relics = new(), Picks = new(), Skips = new(), MultiplayerOnlyInDeck = new();
    public List<RoomLog> Rooms = new();
    public List<string> ErrorMessages = new();
    /// <summary>適合排序／調參的單一分數：每推進一層 +1，每幕 Boss +10，勝利 +30，加上剩餘 HP 比例。</summary>
    public double Score => Floor + BossesKilled * 10 + (Won ? 30 : 0) + (double)Hp / Math.Max(1, MaxHp);
}

/// <summary>
/// 沿用遊戲的地圖、房間生成、遭遇、獎勵、事件、商店與休息點模型跑完整一局；只把 UI 互動換成 Policy／BotSelector。
/// </summary>
static class RunSim
{
    static readonly MethodInfo RollRoomTypeFor = AccessTools.Method(typeof(RunManager), "RollRoomTypeFor");
    static readonly MethodInfo BuildBlacklist = AccessTools.Method(typeof(RunManager), "BuildRoomTypeBlacklist");
    static readonly MethodInfo CreateRoom = AccessTools.Method(typeof(RunManager), "CreateRoom");

    public static bool Verbose;
    public static bool Trace = Environment.GetEnvironmentVariable("SIM_TRACE") == "1";
    public static int MaxActs = 99;
    public static int Ascension;

    public static async Task<RunResult> Run(string character, string seed, Policy policy, IEnumerable<string>? extraDeck = null)
    {
        var res = new RunResult { Character = character, Seed = seed };
        CardValues.Character = character;
        var player = Player.CreateForNewRun(Boot.Character(character), UnlockState.all, 1uL);
        foreach (var id in extraDeck ?? Array.Empty<string>()) AddCardToDeck(player, id);
        var run = RunState.CreateForTest(new[] { player }, ascensionLevel: Ascension, seed: seed);
        LocalContext.NetId = player.NetId;
        RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
        var selector = new BotSelector(policy) { Player = player };
        using var _ = CardSelectCmd.UseSelector(selector);
        var rng = new System.Random(StableHash(seed) ^ 0x5eed);
        try
        {
            RunManager.Instance.GenerateRooms();
            // 真遊戲建立新局時會對起始遺物呼叫 AfterObtained（例如 Miria 的 CabinetKey 單人時移除 Social／Exchange）
            if (FinalizeRelics) await RunManager.Instance.FinalizeStartingRelics();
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
                    var log = new RoomLog { Act = act + 1, Floor = floor, HpBefore = player.Creature.CurrentHp };
                    if (RoomSnapshots)
                    {
                        log.Deck = player.Deck.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "") + "|" + c.Rarity).ToList();
                        log.Relics = player.Relics.Select(r => r.GetType().Name + "|" + r.Rarity).ToList();
                    }
                    int bossesBefore = res.BossesKilled;
                    var roomRng = new System.Random(StableHash(seed + "/" + floor));
                    PreBoss = point.Children.Any(c => c.PointType == MapPointType.Boss);
                    if (SearchVariants > 0 && point.PointType is MapPointType.Monster or MapPointType.Elite or MapPointType.Boss or MapPointType.Unknown)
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
                    if (Verbose) Console.WriteLine($"  A{log.Act} F{log.Floor,2} {log.Type,-9} {log.Detail,-40} HP {log.HpBefore}->{log.HpAfter}/{player.Creature.MaxHp} gold {player.Gold} deck {player.Deck.Cards.Count}");
                    if (player.Creature.IsDead) { res.DeathCause = log.Detail; return Finish(res, player, selector, false); }
                    if (point == map.BossMapPoint || point == map.SecondBossMapPoint && map.SecondBossMapPoint != null) break;
                    point = ChoosePath(point, player, policy, rng, res, act);
                }
            }
            res.ActsTotal = Math.Min(run.Acts.Count, MaxActs);
            return Finish(res, player, selector, !player.Creature.IsDead && res.BossesKilled >= res.ActsTotal);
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
        var extra = extraDeck.ToList();
        foreach (var encId in encounters)
        {
            // 搜尋：每種打法各打一次（同種子、同抽牌），取勝利且損失最少者
            (string, bool, double, int)? best = null;
            for (int v = 0; v < Math.Max(1, Math.Min(SearchVariants, VariantNames.Length)); v++)
            {
                var r1 = await GauntletOne(character, seed, Variant(policy, v), extra, encId);
                if (best == null || (r1.Item2 && !best.Value.Item2) || (r1.Item2 == best.Value.Item2 && r1.Item3 < best.Value.Item3 - 1e-9)) best = r1;
            }
            outList.Add(best!.Value);
        }
        return outList;
    }

    static async Task<(string, bool, double, int)> GauntletOne(string character, string seed, Policy policy, List<string> extra, string encId)
    {
        {
            var player = Player.CreateForNewRun(Boot.Character(character), UnlockState.all, 1uL);
            // 實戰牌組快照試煉：以跑局中的真實牌組（含升級）與遺物取代起始牌組
            if (SnapDeck != null)
            {
                foreach (var k in player.Deck.Cards.ToList()) player.Deck.RemoveInternal(k);
                foreach (var id in SnapDeck) AddCardToDeck(player, id.TrimEnd('+'), id.EndsWith('+'));
                foreach (var rn in SnapRelics ?? new())
                    if (!player.Relics.Any(r => r.GetType().Name == rn) && ModelDb.AllRelics.FirstOrDefault(r => r.GetType().Name == rn) is { } rel)
                        try { player.AddRelicInternal(rel.ToMutable(), silent: true); } catch { }
            }
            foreach (var id in extra) AddCardToDeck(player, id);
            var run = RunState.CreateForTest(new[] { player }, ascensionLevel: Ascension, seed: seed + "/" + encId);
            LocalContext.NetId = player.NetId;
            RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
            var selector = new BotSelector(policy) { Player = player };
            using var _ = CardSelectCmd.UseSelector(selector);
            var res = new RunResult { Character = character, Seed = seed };
            try
            {
                RunManager.Instance.GenerateRooms();
                // 快照牌組已包含起始遺物的效果（例如 Mago 的開局塔羅牌），不再重複觸發
                if (FinalizeRelics && SnapDeck == null) await RunManager.Instance.FinalizeStartingRelics();
                await RunManager.Instance.SetActInternal(EncAct.TryGetValue(encId, out var ea) ? ea : 0);
                var enc = ModelDb.AllEncounters.First(e => e.Id.Entry == encId).ToMutable();
                var room = new CombatRoom(enc, run);
                var log = new RoomLog { Type = room.RoomType.ToString() };
                run.PushRoom(room);
                int max = player.Creature.MaxHp;
                try { await Combat(run, player, room, policy, selector, res, log, giveRewards: false); }
                catch (Exception e) { res.Errors++; res.ErrorMessages.Add(encId + ": " + Inner(e).Message); }
                finally
                {
                    try { await room.Exit(run); } catch { }
                    try { CombatManager.Instance.Reset(graceful: true); } catch { }
                    if (run.CurrentRoom == room) run.PopCurrentRoom();
                }
                bool win = !player.Creature.IsDead && res.Errors == 0;
                return (encId, win, win ? 1.0 - (double)player.Creature.CurrentHp / max : 1.0, log.Turns);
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

    static RunResult Finish(RunResult res, Player player, BotSelector sel, bool won)
    {
        res.Won = won;
        res.Hp = Math.Max(0, player.Creature.CurrentHp);
        res.MaxHp = player.Creature.MaxHp;
        res.Gold = player.Gold;
        res.Deck = player.Deck.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "")).ToList();
        res.MultiplayerOnlyInDeck = player.Deck.Cards.Where(CardValues.IsMultiplayerOnly).Select(c => c.GetType().Name).ToList();
        // 有等級的 Manosaba 遺物（LevelingPathCustomRelicModel.RelicLevel）記為 名稱@等級
        res.Relics = player.Relics.Select(r => r.GetType().Name + (r.GetType().GetProperty("RelicLevel")?.GetValue(r) is int lv ? "@" + lv : "")).ToList();
        res.Picks = sel.Picks.ToList();
        res.Skips = sel.Skips.ToList();
        return res;
    }

    /// <summary>快照試煉的基準牌組（"卡名[+]"）與遺物；null 表示用起始牌組。</summary>
    public static List<string>? SnapDeck, SnapRelics;
    /// <summary>目前戰鬥是菁英或 Boss。</summary>
    public static bool BigFight;
    /// <summary>遭遇 → 所屬幕（0 起算），試煉時切到該幕。</summary>
    public static readonly Dictionary<string, int> EncAct = new();

    static void AddCardToDeck(Player player, string cardClass, bool upgraded = false)
    {
        var canonical = ModelDb.AllCards.FirstOrDefault(c => c.GetType().Name.Equals(cardClass, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException("找不到卡牌 " + cardClass);
        var card = canonical.ToMutable();
        if (upgraded && card.IsUpgradable) { try { card.UpgradeInternal(); card.FinalizeUpgradeInternal(); } catch { } }
        card.FloorAddedToDeck = 1;
        player.Deck.AddInternal(card);
    }

    /// <summary>整幕路線規劃（--path-plan）。</summary>
    public static bool PathPlan;
    /// <summary>驗證用：菁英預估損失下限 0.35（--elite-min）。</summary>
    public static bool RoomSnapshots, BossTrace;
    public static bool FinalizeRelics = true;
    public static bool EliteMin;
    /// <summary>"角色|難度(0/10)|幕" → [菁英平均損失 HP 比例, 菁英戰死亡率]；--no-elite-risk 時為 null。</summary>
    public static Dictionary<string, double[]>? EliteRisk;
    public static bool DeckStrength = false;   // --deck-strength 開；A10 驗證 −2.17±0.80
    /// <summary>目前房間的下一步是 Boss（休息點據此決定回血）。</summary>
    static bool PreBoss;

    /// <summary>
    /// 列舉到 Boss 為止的所有路線，以本局實測的戰鬥損失模擬 HP，
    /// 評估「獎勵總和 + 抵達 Boss 時的 HP − 低血量進戰鬥的風險」，選最好路線的第一步。
    /// </summary>
    static MapPoint? PlanPath(List<MapPoint> kids, Player player, Policy p, RunResult res, int act)
    {
        double max = player.Creature.MaxHp;
        var mons = res.Rooms.Where(r => r.Act == act + 1 && r.Type == "Monster").Select(r => Math.Max(0, r.HpBefore - r.HpAfter) / max).ToList();
        double prior = p["pp_monster_loss"];
        // 角色專屬路線：先驗改用本角色本幕的典型普通戰損失（起始牌組弱的角色一開局就偏向事件／商店／營火）
        if (p["pp_char_prior"] > 0 && EliteRisk != null
            && EliteRisk.TryGetValue($"{res.Character}|{(Ascension >= 5 ? 10 : 0)}|{act + 1}", out var erp) && erp.Length > 2 && erp[2] > 0)
            prior = erp[2];
        double L = (mons.Sum() + prior * 2) / (mons.Count + 2);
        var els = res.Rooms.Where(r => r.Act == act + 1 && r.Type == "Elite").Select(r => Math.Max(0, r.HpBefore - r.HpAfter) / max).ToList();
        double LE = Math.Max(EliteMin ? 0.35 : p["pp_elite_min"], (els.Sum() + L * p["pp_elite_mult"] * 2) / (els.Count + 2));
        // 依角色 × 難度 × 幕的實測菁英風險（elite_risk.py 由完整跑局產生）：損失取較大者，死亡率另計懲罰
        double eliteDeath = 0;
        if (EliteRisk != null && EliteRisk.TryGetValue($"{res.Character}|{(Ascension >= 5 ? 10 : 0)}|{act + 1}", out var er))
        {
            // 牌組強度修正（--no-deck-strength 關）：本局普通戰實測損失 ÷ 該角色典型損失，至少 2 場才算；強牌組降低菁英風險、弱牌組提高
            double f = 1;
            if (DeckStrength && er.Length > 2 && er[2] > 0 && mons.Count >= 2)
                f = Math.Clamp((mons.Sum() + er[2] * 2) / (mons.Count + 2) / er[2], 0.4, 2.0);
            LE = Math.Max(LE, er[0] * f);
            eliteDeath = Math.Min(1, er[1] * f);
        }

        double Fight(double hp, double loss, ref double v)
        {
            if (hp < p["pp_danger"]) v -= p["pp_danger_pen"] * (p["pp_danger"] - hp) / p["pp_danger"];
            return hp - loss;
        }
        int n = 0;
        // 本幕已打的菁英數：牌組強度代理，影響 Boss 死亡率
        int elites0 = els.Count;
        // Boss 死亡風險：base × decay^菁英數 × (1.5 − 入場 HP)，乘上懲罰（pp_boss_death_pen=0 關閉）
        double BossDeathPen(int ne, double hp) =>
            p["pp_boss_death_pen"] * p["pp_boss_death_base"] * Math.Pow(p["pp_boss_elite_decay"], ne) * (1.5 - Math.Clamp(hp, 0, 1));
        double Best(MapPoint m, double hp, double gold, int ne)
        {
            if (++n > 200000) return 0;
            double v = 0;
            switch (m.PointType)
            {
                case MapPointType.Monster: hp = Fight(hp, L, ref v); v += p["pp_v_card"]; gold += 15; break;
                case MapPointType.Elite: ne++; v -= eliteDeath * p["pp_elite_death_pen"] * (1.5 - Math.Min(1, hp)); hp = Fight(hp, LE, ref v); v += p["pp_v_relic"] + p["pp_v_card"]; gold += 30; break;
                case MapPointType.Unknown: hp = Fight(hp, L * p["pp_unknown_fight"], ref v); v += p["pp_v_unknown"]; break;
                case MapPointType.RestSite: if (hp < p["rest_heal_below"] + 0.1) hp = Math.Min(1, hp + 0.3); else v += p["pp_v_upgrade"]; break;
                case MapPointType.Shop: v += p["pp_v_gold"] * gold; gold = 0; break;
                case MapPointType.Treasure: v += p["pp_v_relic"]; break;
                case MapPointType.Boss: return hp <= 0 ? -100 : p["pp_w_hp_end"] * hp - BossDeathPen(ne, hp);
            }
            if (hp <= 0) return -100 + v;
            if (m.Children.Count == 0) return v + p["pp_w_hp_end"] * hp - BossDeathPen(ne, hp);
            return v + m.Children.Max(c => Best(c, hp, gold, ne));
        }
        double hp0 = player.Creature.CurrentHp / max;
        return kids.OrderByDescending(k => Best(k, hp0, player.Gold, elites0)).ThenBy(k => k.coord.col).First();
    }

    static MapPoint? ChoosePath(MapPoint from, Player player, Policy p, System.Random rng, RunResult res, int act)
    {
        var kids = from.Children.OrderBy(c => c.coord.row).ThenBy(c => c.coord.col).ToList();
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
        var blacklist = BuildBlacklist.Invoke(RunManager.Instance, new object?[] { run.CurrentMapPointHistoryEntry, point.Children });
        var roomType = (RoomType)RollRoomTypeFor.Invoke(RunManager.Instance, new[] { point.PointType, blacklist })!;
        var room = (AbstractRoom)CreateRoom.Invoke(RunManager.Instance, new object?[] { roomType, point.PointType, null })!;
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
                case EventRoom er: await Event(run, player, er, policy, sel, res, log, rng); break;
                case RestSiteRoom rr: await Rest(run, player, rr, policy, sel, log); break;
                case MerchantRoom mr: await Shop(run, player, mr, policy, sel, log); break;
                case TreasureRoom tr: await Treasure(run, player, tr, sel, log); break;
            }
        }
        catch (Exception e)
        {
            res.Errors++;
            var ie = Inner(e);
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

    static async Task Combat(RunState run, Player player, CombatRoom room, Policy policy, BotSelector sel, RunResult res, RoomLog log, bool giveRewards = true)
    {
        var combat = room.CombatState;
        var enc = room.Encounter;
        log.Detail = enc.Id.Entry;
        res.Combats++;
        if (room.RoomType == RoomType.Elite) res.Elites++;
        if (!combat.Players.Contains(player)) combat.AddPlayer(player);
        if (!enc.HaveMonstersBeenGenerated) enc.GenerateMonstersWithSlots(run);
        foreach (var (monster, slot) in enc.MonstersWithSlots)
            combat.AddCreature(combat.CreateCreature(monster, CombatSide.Enemy, slot));
        CombatManager.Instance.SetUpCombat(combat);
        await Hook.AfterRoomEntered(run, room);
        CombatManager.Instance.AfterCombatRoomLoaded();

        sel.Context = BotSelector.Ctx.Combat;
        bool big = room.RoomType is RoomType.Elite or RoomType.Boss;
        BigFight = big;
        int turns = 0;
        var tl = BossTrace ? new List<string>() : null;   // Boss 戰全部保留；其他戰鬥只在死亡時保留
        if (tl != null) log.TurnLog = tl;
        while (turns < 60)
        {
            await WaitUntil(() => !CombatManager.Instance.IsInProgress && turns > 0 || player.Creature.IsDead
                                  || player.PlayerCombatState?.Phase == PlayerTurnPhase.Play && player.PlayerCombatState.TurnNumber > turns);
            if (!CombatManager.Instance.IsInProgress || player.Creature.IsDead) break;
            turns++;
            if (player.Potions.Any() && policy["potion_smart"] > 0)
            {
                await RelicRules.CraftPotions(player);
                await UsePotionList(player, combat, policy.SmartPotions(player, combat, turns, big, NeverUsePotions));
            }
            else if (player.Potions.Any() && policy.PotionsToUse(player, combat, turns, big) is > 0 and var np) await UsePotions(player, combat, np);
            var tried = new HashSet<CardModel>();
            for (int guard = 0; guard < 40 && CombatManager.Instance.IsInProgress && !player.Creature.IsDead; guard++)
            {
                if (player.PlayerCombatState?.Phase != PlayerTurnPhase.Play) break;
                var pick = policy.ChooseCard(player, combat, turns, tried);
                if (Trace && guard == 0)
                    Console.WriteLine($"    T{turns} HP {player.Creature.CurrentHp} blk {player.Creature.Block} E {player.PlayerCombatState!.Energy} incoming {Policy.IncomingDamage(player, combat)} " +
                        $"enemies [{string.Join(", ", combat.Enemies.Where(e => e.IsAlive).Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp}+{e.Block} {string.Join("/", e.Monster!.NextMove.Intents.Select(i => i.GetType().Name.Replace("Intent", "")))}"))}] " +
                        $"hand [{string.Join(", ", player.PlayerCombatState.Hand.Cards.Select(c => c.GetType().Name))}]");
                if (tl != null && guard == 0)
                    tl.Add($"T{turns} HP {player.Creature.CurrentHp} blk {player.Creature.Block} E {player.PlayerCombatState!.Energy} in {Policy.IncomingDamage(player, combat)} " +
                        $"| {string.Join(", ", combat.Enemies.Where(e => e.IsAlive).Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp}+{e.Block} {string.Join("/", e.Monster!.NextMove.Intents.Select(i => i.GetType().Name.Replace("Intent", "")))} [{string.Join(",", e.Powers.Select(pw => pw.GetType().Name.Replace("Power", "") + pw.Amount))}]"))} " +
                        $"| hand {string.Join(",", player.PlayerCombatState.Hand.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "")))}");
                if (pick == null) break;
                tl?.Add($"  > {pick.Value.card.GetType().Name} -> {pick.Value.target?.Monster?.GetType().Name}");
                if (Trace) Console.WriteLine($"      play {pick.Value.card.GetType().Name} -> {pick.Value.target?.Monster?.GetType().Name}");
                tried.Add(pick.Value.card);
                // 欄位已滿且這張牌會產生藥水：先合成，仍滿就用掉當下價值最高的一瓶，避免新藥水浪費
                if (policy["potion_pre_use"] > 0 && !player.HasOpenPotionSlots && player.Potions.Any() && PotionGen.CardMayProcure(pick.Value.card))
                {
                    await RelicRules.CraftPotions(player);
                    if (!player.HasOpenPotionSlots)
                    {
                        PotionPreUses++;
                        await UsePotionList(player, combat, policy.SmartPotions(player, combat, turns, big, NeverUsePotions, freeOne: true));
                    }
                }
                var fxSnap = CardEffects.Before(player, combat, pick.Value.card);
                EnsureCardId(pick.Value.card);
                pick.Value.card.TryManualPlay(pick.Value.target);
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                try { CardEffects.After(player, combat, pick.Value.card, fxSnap); } catch { }
            }
            tl?.Add($"  end HP {player.Creature.CurrentHp} blk {player.Creature.Block} E {player.PlayerCombatState?.Energy} [{string.Join(",", player.Creature.Powers.Select(pw => pw.GetType().Name.Replace("Power", "") + pw.Amount))}]");
            if (Trace) Console.WriteLine($"    end T{turns} HP {player.Creature.CurrentHp} blk {player.Creature.Block} powers [{string.Join(", ", player.Creature.Powers.Select(pw => pw.GetType().Name + " " + pw.Amount))}] dead={player.Creature.IsDead}");
            if (!CombatManager.Instance.IsInProgress || player.Creature.IsDead) break;
            if (player.PlayerCombatState?.Phase == PlayerTurnPhase.Play) PlayerCmd.EndTurn(player, canBackOut: false);
        }
        log.Turns = turns;
        if (turns >= 60 && CombatManager.Instance.IsInProgress) { player.Creature.SetCurrentHpInternal(0); log.Detail += " (stalemate)"; }
        if (player.Creature.IsDead) return;
        if (tl != null && room.RoomType != RoomType.Boss) log.TurnLog = null;
        await WaitUntil(() => !CombatManager.Instance.IsInProgress);
        if (room.RoomType == RoomType.Boss && combat.Enemies.All(e => !e.IsAlive)) res.BossesKilled++;
        if (!giveRewards) return;

        // 獎勵：遊戲自己的 RewardsSet（金幣、藥水、卡牌、菁英遺物…）
        sel.Context = BotSelector.Ctx.Reward;
        // 先合成騰出欄位，避免藥水獎勵因欄位滿而浪費
        if (policy["potion_smart"] > 0)
            try { await RelicRules.CraftPotions(player); } catch (Exception e) { res.ErrorMessages.Add("craft: " + Inner(e).Message); }
        var rewards = new RewardsSet(player).WithRewardsFromRoom(room);
        await rewards.GenerateWithoutOffering();
        foreach (var r in rewards.Rewards.ToList())
        {
            try { await r.SelectUnsynchronized(); }
            catch (Exception e) { res.Errors++; res.ErrorMessages.Add($"reward {r.GetType().Name}: {Inner(e).Message}"); }
        }
        try { await RelicRules.CraftPotions(player); } catch (Exception e) { res.ErrorMessages.Add("craft: " + Inner(e).Message); }
    }

    static readonly MethodInfo IdCard = AccessTools.Method(typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.NetCombatCardDb), "IdCardIfNecessary");
    /// <summary>補登記卡牌 ID 的次數（搜尋讀檔後偶爾有牌沒被登記，打出時會拋例外中止戰鬥）。</summary>
    public static int CardIdRepairs;
    public static int PotionPreUses;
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

    static async Task UsePotionList(Player player, ICombatState combat, List<PotionModel> potions)
    {
        foreach (var potion in potions)
        {
            if (!CombatManager.Instance.IsInProgress) return;
            Creature? target = null;
            if (potion.TargetType == TargetType.AnyEnemy)
                target = combat.Enemies.Where(e => e.IsAlive).OrderBy(e => e.CurrentHp).FirstOrDefault();
            else if (potion.TargetType is TargetType.AnyAlly or TargetType.Self or TargetType.AnyPlayer)
                target = player.Creature;
            if (potion.TargetType == TargetType.AnyEnemy && target == null) continue;
            try { potion.EnqueueManualUse(target); await RunManager.Instance.ActionExecutor.FinishedExecutingActions(); } catch { }
        }
    }

    static async Task WaitUntil(Func<bool> cond, int timeoutMs = 10000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"combat stuck (inProgress={CombatManager.Instance.IsInProgress})");
            await Task.Delay(1);
        }
    }

    // ───────────── 其他房間 ─────────────

    /// <summary>選了之後會開戰的事件選項（直接 FIGHT，或像 DENSE_VEGETATION 的 REST 先回血再強制開戰）。</summary>
    static bool LeadsToFight(string ev, string key) =>
        key.EndsWith(".FIGHT") || ev == "DENSE_VEGETATION" && key.EndsWith(".REST");

    /// <summary>事件選項學習值（output/event_values.json，--event-values 開啟）。</summary>
    public static Dictionary<string, double>? EventValues;

    static async Task Event(RunState run, Player player, EventRoom room, Policy policy0, BotSelector sel, RunResult res, RoomLog log, System.Random rng)
    {
        var ev = room.CanonicalEvent.ToMutable();
        log.Detail = ev.Id.Entry;
        // 只有 Combat layout 的事件是「整個事件就是一場戰鬥」；Default layout 帶遭遇的事件（異常圖書館、地下室探索、燈籠鑰匙）有戰鬥／離開選項，照選項流程走
        if (ev.CanonicalEncounter != null && (!CombatEvents || ev.LayoutType == MegaCrit.Sts2.Core.Events.EventLayoutType.Combat))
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
        await ev.BeginEvent(player, null, false);
        await Hook.AfterRoomEntered(run, room);
        var chosen = new List<string>();
        var failed = new HashSet<string>();
        for (int i = 0; i < 20 && !ev.IsFinished && !player.Creature.IsDead; i++)
        {
            var opts = ev.CurrentOptions.Where(o => !o.IsLocked && !failed.Contains(o.TextKey)).ToList();
            var safe = opts.Where(o => o.WillKillPlayer == null || !o.WillKillPlayer(player)).ToList();
            if (safe.Count > 0) opts = safe;
            if (opts.Count == 0) break;
            // 事件戰鬥選項（*.FIGHT）視同菁英：血量不足或本角色本幕菁英死亡率高時改選其他選項
            if (CombatEvents && opts.Count > 1)
            {
                double hpFrac = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
                double death = EliteRisk != null && EliteRisk.TryGetValue($"{res.Character}|{(Ascension >= 5 ? 10 : 0)}|{run.CurrentActIndex + 1}", out var er) ? er[1] : 0.1;
                if (hpFrac < policy0["ev_fight_hp_min"] || death > policy0["ev_fight_death_max"])
                {
                    var noFight = opts.Where(o => !o.TextKey.EndsWith(".FIGHT")).ToList();
                    if (noFight.Count > 0) opts = noFight;
                }
            }
            var opt = opts[rng.Next(opts.Count)];
            if (EventValues != null && i == 0)
            {
                // 學到的選項價值（event_values.py）：只在本事件有任何選項上榜時使用，未上榜選項視為 0
                var known = opts.Select(o => (o, v: EventValues.TryGetValue(ev.Id.Entry + "|" + o.TextKey.Split('.').Last(), out var x) ? (double?)x : null)).ToList();
                // 會接著強制開戰的選項（*.FIGHT、DENSE_VEGETATION 的 REST）：學到的價值是全角色平均，
                // 依本角色本幕典型普通戰損失（elite_risk 第三欄）扣分 → 起始牌組弱的角色避開
                if (policy0["ev_fight_char_w"] > 0 && EliteRisk != null
                    && EliteRisk.TryGetValue($"{res.Character}|{(Ascension >= 5 ? 10 : 0)}|{run.CurrentActIndex + 1}", out var er2) && er2.Length > 2)
                {
                    double pen = policy0["ev_fight_char_w"] * Math.Max(0, er2[2] - 0.06) / 0.06;
                    known = known.Select(k => (k.o, k.v is { } v && LeadsToFight(ev.Id.Entry, k.o.TextKey) ? v - pen : k.v)).ToList();
                }
                if (known.Any(k => k.v != null)) opt = known.OrderByDescending(k => k.v ?? 0).First().o;
            }
            chosen.Add(opt.TextKey);
            if (!CombatEvents) { await opt.Chosen(); }
            else
            {
                // 無頭環境下部分選項會因 UI（NGame/NEventRoom 為 null）丟例外：記下並改選其他選項
                try { await opt.Chosen(); }
                catch (Exception e) when (Inner(e) is NullReferenceException) { failed.Add(opt.TextKey); chosen[^1] += "(fail)"; EventFails++; continue; }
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
        if (chosen.Count > 0) log.Detail += " [" + string.Join(">", chosen.Select(k => k.Split('.').Last())) + "]";
    }

    static async Task Rest(RunState run, Player player, RestSiteRoom room, Policy p, BotSelector sel, RoomLog log)
    {
        await Hook.AfterRoomEntered(run, room);
        var opts = RestSiteOption.Generate(player);
        double hpFrac = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
        bool canUpgrade = player.Deck.Cards.Any(c => c.IsUpgradable);
        double healBelow = PathPlan && PreBoss ? Math.Max(p["rest_heal_below"], 0.8) : p["rest_heal_below"];
        healBelow = RelicRules.HealBelow(player, healBelow, PreBoss);
        RestSiteOption? pick = hpFrac < healBelow || !canUpgrade
            ? opts.OfType<HealRestSiteOption>().FirstOrDefault()
            : opts.OfType<SmithRestSiteOption>().FirstOrDefault();
        pick ??= opts.FirstOrDefault();
        if (pick == null) return;
        sel.Context = pick is SmithRestSiteOption ? BotSelector.Ctx.Upgrade : BotSelector.Ctx.Event;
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
        int deck = player.Deck.Cards.Count;
        double threshold = p["pick_threshold"] + p["deck_size_penalty"] * Math.Max(0, deck - 12);
        var items = new List<(MerchantEntry e, double v, BotSelector.Ctx ctx, string name)>();
        if (inv.CardRemovalEntry is { } rem && player.Deck.Cards.Any(c => RelicRules.RemoveScore(c, player) < 0.7))
            items.Add((rem, p["shop_remove_value"] * (RelicRules.Enabled && !RelicRules.OldRemove && player.Deck.Cards.Any(k => k.Type == CardType.Curse && k.IsRemovable) ? 2 : 1), BotSelector.Ctx.Remove, "remove"));
        foreach (var ce in inv.CardEntries.Where(e => e.CreationResult != null && !CardValues.IsExcluded(e.CreationResult.Card)))
        {
            double q = p.PickValue(ce.CreationResult!.Card, player, synergy: false) - threshold;
            if (q > 0) items.Add((ce, q, BotSelector.Ctx.Reward, ce.CreationResult.Card.GetType().Name));
        }
        foreach (var re in inv.RelicEntries.Where(e => e.Model != null))
            items.Add((re, p["shop_relic_value"], BotSelector.Ctx.Reward, re.Model!.GetType().Name));
        int freeSlots = player.MaxPotionCount - player.Potions.Count();
        foreach (var pe in inv.PotionEntries.Where(e => e.Model != null).Take(Math.Max(0, freeSlots)))
            items.Add((pe, p["shop_potion_value"], BotSelector.Ctx.Reward, pe.Model!.GetType().Name));
        items = items.OrderByDescending(x => x.v).Take(14).ToList();
        int gold = player.Gold, bestMask = 0;
        double bestV = 0;
        for (int mask = 1; mask < 1 << items.Count; mask++)
        {
            int cost = 0; double v = 0;
            for (int i = 0; i < items.Count; i++) if ((mask >> i & 1) != 0) { cost += items[i].e.Cost; v += items[i].v; }
            if (cost <= gold && v - RelicRules.SpendCost(player, cost, p) > bestV + 1e-9) { bestV = v - RelicRules.SpendCost(player, cost, p); bestMask = mask; }
        }
        // 先買移除（價格會隨次數上漲，且不影響其他項目），再依價值由高到低買
        foreach (var i in Enumerable.Range(0, items.Count).Where(i => (bestMask >> i & 1) != 0).OrderBy(i => items[i].name == "remove" ? 0 : 1).ThenByDescending(i => items[i].v))
        {
            if (!items[i].e.EnoughGold) continue;
            sel.Context = items[i].ctx;
            if (!await items[i].e.OnTryPurchaseWrapper(inv)) continue;
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            bought.Add(items[i].name);
        }
    }

    static async Task Shop(RunState run, Player player, MerchantRoom room, Policy p, BotSelector sel, RoomLog log)
    {
        await Hook.AfterRoomEntered(run, room);
        var inv = MerchantInventory.CreateForNormalMerchant(player);
        var bought = new List<string>();
        if (ShopKnapsack) { await ShopPlan(player, inv, p, sel, bought); log.Detail = bought.Count > 0 ? "bought " + string.Join(",", bought) : "nothing"; return; }
        for (int i = 0; i < 6; i++)
        {
            int deck = player.Deck.Cards.Count;
            double threshold = p["pick_threshold"] + p["deck_size_penalty"] * Math.Max(0, deck - 12);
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
            if (!await best.e.OnTryPurchaseWrapper(inv)) break;
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            bought.Add(best.name);
        }
        log.Detail = bought.Count > 0 ? "bought " + string.Join(",", bought) : "nothing";
    }

    static async Task Treasure(RunState run, Player player, TreasureRoom room, BotSelector sel, RoomLog log)
    {
        sel.Context = BotSelector.Ctx.Reward;
        int before = player.Relics.Count();
        await Hook.AfterRoomEntered(run, room);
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

    static Exception Inner(Exception e)
    {
        while (e is TargetInvocationException or AggregateException or TypeInitializationException && e.InnerException != null) e = e.InnerException!;
        return e;
    }
}
