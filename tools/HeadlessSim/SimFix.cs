using System.Collections.Concurrent;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.TestSupport;

/// <summary>
/// Simulator-only corrections of places where the engine (TestMode) or the simulator's own room flow differs from the real game.
/// Every correction has a name; SIM_OFF="second_boss,chest,..." turns single ones off (to measure how much each one mattered).
/// </summary>
static class SimFix
{
    static readonly HashSet<string> Off = (Environment.GetEnvironmentVariable("SIM_OFF") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    public static bool On(string name) => !Off.Contains(name) && !Off.Contains("all");

    /// <summary>
    /// SIM_TEST="shop_replan,fake_merchant": simulator-only what-if switches, off by default, to size a gap that neither the simulator bot nor
    /// the in-game autopilot covers (plan the shop again after buying; buy relics from the Fake Merchant).
    /// </summary>
    static readonly HashSet<string> Tests = (Environment.GetEnvironmentVariable("SIM_TEST") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    public static bool Test(string name) => Tests.Contains(name);

    /// <summary>SIM_RACE=1 (test only): poll the engine state without pause, so two threads touching it at once collide far more often.</summary>
    public static readonly bool Race = Environment.GetEnvironmentVariable("SIM_RACE") is "1" or "2";

    /// <summary>The selector of the run being played (bundle choice, potion swaps in reward sets).</summary>
    public static BotSelector? Bot;

    static readonly Lazy<MethodInfo?> ClearEnergy = new(() => AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "Manosaba")
        .Select(a => a.GetType("Manosaba.Characters.Common.Resources.CharacterCustomEnergyService", false, true)).FirstOrDefault(t => t != null)?.GetMethod("ClearAll"));
    /// <summary>
    /// The mod clears its per-player state in a patch of RunState.CreateForNewRun, which the simulator does not call (CreateForTest):
    /// Kotodama left over from a run lost in the middle of a fight was still there in the first fight of the next run of the process.
    /// </summary>
    public static void NewRun(BotSelector bot)
    {
        Bot = bot; TakeSilent();
        if (On("new_run")) { if (ClearEnergy.Value is { } m) m.Invoke(null, null); else Note("new run", "CharacterCustomEnergyService.ClearAll not found"); }
    }

    // ───────────── silent failures: engine Log.Error lines and exceptions swallowed by fire-and-forget tasks ─────────────

    static readonly ConcurrentQueue<string> Silent = new();
    public static void Note(string where, string text)
    {
        if (Silent.Count > 200) return;
        var lines = text.Split('\n').Select(l => l.Trim()).ToList();
        string at = string.Join(" < ", lines.Where(l => l.StartsWith("at ") && !l.Contains("System.") && !l.Contains("TaskHelper")).Take(4)
            .Select(l => Regex.Replace(l[3..], @" in .*[\\/]", " ")).Select(l => Regex.Replace(l, @"\(.*?\)", "()")));
        Silent.Enqueue(where + ": " + (lines[0].Length > 200 ? lines[0][..200] : lines[0]) + (at.Length > 0 ? " @ " + at : ""));
    }
    public static void Note(string where, Exception e) => Note(where, e.ToString());
    public static List<string> TakeSilent() { var l = new List<string>(); while (Silent.TryDequeue(out var s)) l.Add(s); return l; }

    // ───────────── TestMode branches that change gameplay ─────────────

    public static void Install()
    {
        var h = new Harmony("manosaba.headless.simfix");
        HarmonyMethod M(string n) => new(typeof(SimFix), n);
        if (On("bell")) h.Patch(AccessTools.Method(typeof(CallingBell), "GenerateRewards"), prefix: M(nameof(PreBell)));
        if (On("cauldron")) h.Patch(AccessTools.Method(typeof(Cauldron), "GenerateRewards"), prefix: M(nameof(PreCauldron)));
        if (On("bundle")) h.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseABundleScreen)), prefix: M(nameof(PreBundle)));
        if (On("potion_price")) h.Patch(AccessTools.Method(typeof(MerchantPotionEntry), nameof(MerchantPotionEntry.CalcCost)), postfix: M(nameof(PostPotionCost)));
        if (On("event_fights")) h.Patch(AccessTools.Method(typeof(PunchOff), "Nab"), prefix: M(nameof(PreNab)));
        HookCount.Install(h);
        if (Environment.GetEnvironmentVariable("SIM_RACE") == "2")
            h.Patch(AccessTools.GetDeclaredMethods(typeof(CombatManager)).First(m => m.Name == "CheckWinCondition" && m.GetParameters().Length == 1), prefix: M(nameof(SlowEngine)));
    }

    // SIM_RACE=2 (test only): the engine is slow after the player's Play phase has begun and before the turn start is finished
    static void SlowEngine() => Thread.Sleep(4);

    // TestMode: always Anchor, Gremlin Horn, Mummified Hand -> game: a random Common, Uncommon and Rare relic
    static bool PreBell(CallingBell __instance, ref List<Reward> __result)
    {
        __result = new() { new RelicReward(RelicRarity.Common, __instance.Owner), new RelicReward(RelicRarity.Uncommon, __instance.Owner), new RelicReward(RelicRarity.Rare, __instance.Owner) };
        return false;
    }

    // TestMode: Flex, Weak, Vulnerable, Strength, Dexterity -> game: five random potions
    static bool PreCauldron(Cauldron __instance, ref List<Reward> __result)
    {
        __result = Enumerable.Range(0, __instance.DynamicVars["Potions"].IntValue).Select(_ => (Reward)new PotionReward(__instance.Owner)).ToList();
        return false;
    }

    // TestMode: always the first bundle -> same rule as the in-game autopilot (highest sum of pick values)
    static bool PreBundle(Player player, IReadOnlyList<IReadOnlyList<CardModel>> bundles, ref Task<IEnumerable<CardModel>> __result)
    {
        if (Bot == null || bundles.Count == 0) return true;
        __result = Task.FromResult<IEnumerable<CardModel>>(bundles.OrderByDescending(b => b.Sum(c => Bot.Policy.PickValue(c, player))).First());
        return false;
    }

    // TestMode: fixed 50 / 75 / 100 -> game: +-5%
    static readonly FieldInfo CostField = AccessTools.Field(typeof(MerchantEntry), "_cost");
    static readonly FieldInfo EntryPlayer = AccessTools.Field(typeof(MerchantEntry), "_player");
    static void PostPotionCost(MerchantPotionEntry __instance)
    {
        var p = (Player)EntryPlayer.GetValue(__instance)!;
        CostField.SetValue(__instance, (int)Math.Round((int)CostField.GetValue(__instance)! * p.PlayerRng.Shops.NextFloat(0.95f, 1.05f)));
    }

    // screen shake goes through NGame.Instance (null here) after the curse was added and before the relic is given
    static bool PreNab(PunchOff __instance, ref Task __result) { __result = Nab(__instance); return false; }
    static async Task Nab(EventModel ev)
    {
        await CardPileCmd.AddCurseToDeck<Injury>(ev.Owner!);
        await RewardsCmd.OfferCustom(ev.Owner!, new List<Reward> { new RelicReward(ev.Owner!) });
        EventFixes.Finish(ev, "PUNCH_OFF.pages.NAB.description");
        EventFixes.Fixed++;
    }

    // ───────────── out-of-combat card choices ─────────────

    /// <summary>
    /// BotSelector decides best / worst card outside combat from the room it is in (Event = give up the worst card), not from the question:
    /// "upgrade a card" at an event upgraded the worst card, "choose a card to add" (Lead Paperweight) took the worst one.
    /// The in-game autopilot goes by the screen; this wrapper does the same from the CardSelectCmd entry point.
    /// </summary>
    public sealed class Selector(BotSelector bot) : ICardSelector
    {
        public async Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
        {
            if (bot.Context == BotSelector.Ctx.Combat || !On("select_ctx")) return await bot.GetSelectedCards(options, minSelect, maxSelect);
            var old = bot.Context;
            if (SelectIntent.Method == "FromDeckForEnchantment") { bot.Context = BotSelector.Ctx.Upgrade; minSelect = Math.Max(minSelect, Math.Min(maxSelect, 10)); }
            else bot.Context = SelectIntent.Current switch
            {
                SelectIntent.Kind.Upgrade => BotSelector.Ctx.Upgrade,
                SelectIntent.Kind.Remove or SelectIntent.Kind.Transform => BotSelector.Ctx.Remove,
                _ when SelectIntent.Method is "FromChooseACardScreen" or "FromDeckGeneric" => BotSelector.Ctx.Reward,
                _ => old,
            };
            try { return await bot.GetSelectedCards(options, minSelect, maxSelect); }
            finally { bot.Context = old; }
        }
        public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options, IReadOnlyList<MegaCrit.Sts2.Core.Entities.CardRewardAlternatives.CardRewardAlternative> alternatives)
        {
            int np = bot.Picks.Count, ns = bot.Skips.Count, no = bot.Offers.Count;
            var r = bot.GetSelectedCardReward(options, alternatives);
            // a party shares one selector: mark whose choice it was, Mine() gives every player their own list at the end of the run
            if (RunSim.Party is { Count: > 1 } party && bot.Player != null)
                foreach (var (list, n) in new[] { (bot.Picks, np), (bot.Skips, ns), (bot.Offers, no) })
                    for (int i = n; i < list.Count; i++) list[i] += "@" + party.IndexOf(bot.Player);
            return r;
        }
        /// <summary>The entries of player i of a party without their mark; entries without a mark (single player) stay.</summary>
        public static List<string> Mine(List<string> all, int i) =>
            all.Where(x => x.LastIndexOf('@') is var k && (k < 0 || x[(k + 1)..] == i.ToString())).Select(x => x.LastIndexOf('@') is var k && k >= 0 ? x[..k] : x).ToList();
    }

    // ───────────── one thread, as in the game ─────────────

    /// <summary>
    /// The game runs everything on Godot's main thread. Without a synchronization context every await that really waits resumes on
    /// a pool thread, so the bot and engine continuations ran at the same time ("Collection was modified", half-finished combat ends).
    /// </summary>
    public sealed class OneThread : SynchronizationContext
    {
        readonly BlockingCollection<(SendOrPostCallback d, object? s)> _q = new();
        public override void Post(SendOrPostCallback d, object? s) => _q.Add((d, s));
        public override void Send(SendOrPostCallback d, object? s) => d(s);
        public static T Run<T>(Func<Task<T>> main)
        {
            var ctx = new OneThread();
            SetSynchronizationContext(ctx);
            var t = main();
            t.ContinueWith(_ => ctx._q.CompleteAdding(), TaskScheduler.Default);
            foreach (var (d, s) in ctx._q.GetConsumingEnumerable())
                try { d(s); } catch (Exception e) { Note("posted", e); }
            return t.GetAwaiter().GetResult();
        }
    }
}

/// <summary>
/// SIM_HOOKS=out.tsv: counts how often every method overridden by a relic / potion / power / enchantment class is entered
/// (while the program runs), and how often a relic flashed. A relic held in many runs whose hook count is 0 has no effect in the simulator.
/// </summary>
static class HookCount
{
    static readonly ConcurrentDictionary<MethodBase, int> N = new();
    static readonly ConcurrentDictionary<string, int> Held = new();
    public static readonly string? Out = Environment.GetEnvironmentVariable("SIM_HOOKS");
    public static void Hold(Player p) { if (Out != null) foreach (var r in p.Relics) Held.AddOrUpdate(r.GetType().FullName!, 1, (_, v) => v + 1); }

    public static void Install(Harmony h)
    {
        if (Out == null) return;
        var pre = new HarmonyMethod(typeof(HookCount), nameof(Count));
        var kinds = new[] { typeof(RelicModel), typeof(PotionModel), typeof(PowerModel), typeof(EnchantmentModel) };
        foreach (var t in ModelDb.AllAbstractModelSubtypes.Where(t => !t.IsAbstract && kinds.Any(k => k.IsAssignableFrom(t))))
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!m.IsVirtual || m.IsSpecialName || m.IsAbstract || m.IsGenericMethodDefinition || m.GetBaseDefinition().DeclaringType == t || m.DeclaringType != t) continue;
                try { h.Patch(m, prefix: pre); N.TryAdd(m, 0); } catch { }
            }
        h.Patch(AccessTools.Method(typeof(RelicModel), "Flash", new[] { typeof(IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature>) }), prefix: new HarmonyMethod(typeof(HookCount), nameof(CountFlash)));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => File.AppendAllLines(Out, Flashed.Select(kv => $"Flash\t{kv.Key}\tFlash\t{kv.Value}\t0"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => File.AppendAllLines(Out, N
            .Select(kv => (k: kv.Key, n: kv.Value)).OrderBy(x => x.k.DeclaringType!.FullName)
            .Select(x => $"{kinds.First(k => k.IsAssignableFrom(x.k.DeclaringType!)).Name}\t{x.k.DeclaringType!.Name}\t{x.k.Name}\t{x.n}\t{(Held.TryGetValue(x.k.DeclaringType!.FullName!, out var hv) ? hv : 0)}"));
    }
    static readonly ConcurrentDictionary<string, int> Flashed = new();
    static void CountFlash(RelicModel __instance) => Flashed.AddOrUpdate(__instance.GetType().Name, 1, (_, v) => v + 1);
    static void Count(MethodBase __originalMethod) => N.AddOrUpdate(__originalMethod, 1, (_, v) => v + 1);
}
