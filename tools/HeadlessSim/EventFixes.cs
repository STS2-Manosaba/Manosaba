using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Rewards;


/// <summary>
/// 無頭環境的事件修正（預設開，--no-event-fix 關）。原版部分事件在選項裡直接呼叫 UI（NGame、NEventRoom、NDebugAudioManager…），
/// 無頭時為 null 而中斷，且常在「已扣代價、未給獎勵」的半途。這裡以 Harmony 把這些方法換成「效果相同、去掉 UI」的版本：
///   AMALGAMATOR 合成打擊／防禦、TRIAL 接受審判、CRYSTAL_SPHERE 小遊戲（bot 自動挖格）、JUNGLE_MAZE_ADVENTURE 結伴、DENSE_VEGETATION 休息；
/// 事件內開戰（EnterCombatWithoutExitingEvent，例如 BATTLEWORN_DUMMY）改記到 Pending，由 RunSim.Event 實際開戰、發獎勵並 Resume 事件。
/// 真遊戲（有 UI）中不需要這些修正，自動戰鬥時應關閉。
/// </summary>
static class EventFixes
{
    public static (EncounterModel enc, IReadOnlyList<Reward> extra, bool resume)? Pending;
    public static int Fixed;

    static readonly MethodInfo L10N = AccessTools.Method(typeof(EventModel), "L10NLookup");
    static readonly MethodInfo SetFinished = AccessTools.Method(typeof(EventModel), "SetEventFinished");
    static readonly MethodInfo SetState = AccessTools.Method(typeof(EventModel), "SetEventState");

    static LocString Loc(EventModel ev, string key) => (LocString)L10N.Invoke(ev, new object[] { key })!;
    public static void Finish(EventModel ev, string key) => SetFinished.Invoke(ev, new object[] { Loc(ev, key) });
    static Task Call(EventModel ev, string method) => (Task)AccessTools.Method(ev.GetType(), method).Invoke(ev, null)!;

    public static void Install()
    {
        var h = new Harmony("manosaba.headless.eventfixes");
        void Pre(Type t, string m, string fix) =>
            h.Patch(AccessTools.Method(t, m), prefix: new HarmonyMethod(typeof(EventFixes), fix));
        h.Patch(AccessTools.Method(typeof(EventModel), "EnterCombatWithoutExitingEvent",
                new[] { typeof(EncounterModel), typeof(IReadOnlyList<Reward>), typeof(bool) }),
            prefix: new HarmonyMethod(typeof(EventFixes), nameof(PreEnterCombat)));
        Pre(typeof(Amalgamator), "CombineStrikes", nameof(PreCombineStrikes));
        Pre(typeof(Amalgamator), "CombineDefends", nameof(PreCombineDefends));
        Pre(typeof(CrystalSphereMinigame), nameof(CrystalSphereMinigame.PlayMinigame), nameof(PrePlayMinigame));
        Pre(typeof(JungleMazeAdventure), "SafetyInNumbers", nameof(PreSafetyInNumbers));
        Pre(typeof(DenseVegetation), "Rest", nameof(PreDenseRest));
        // Trial.Accept 是同步方法，UI 都在 LocalContext.IsMe 之內：執行期間暫時讓 IsMe 為假即可跳過 UI
        h.Patch(AccessTools.Method(typeof(Trial), "Accept"),
            prefix: new HarmonyMethod(typeof(EventFixes), nameof(PreNotMe)), postfix: new HarmonyMethod(typeof(EventFixes), nameof(PostNotMe)));
        // beta v0.115 (by name: the release version does not have it): its first option changes the picture of the event
        if (AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.Events.WaterfallOfObviousSecrets") is { } waterfall)
            h.Patch(AccessTools.Method(waterfall, "EnterWaterfall"),
                prefix: new HarmonyMethod(typeof(EventFixes), nameof(PreNotMe)), postfix: new HarmonyMethod(typeof(EventFixes), nameof(PostNotMe)));
    }

    static bool PreEnterCombat(EncounterModel canonicalEncounter, IReadOnlyList<Reward> extraRewards, bool shouldResumeAfterCombat)
    {
        Pending = (canonicalEncounter, extraRewards, shouldResumeAfterCombat);
        return false;
    }

    static bool PreCombineStrikes(EventModel __instance, ref Task __result) { __result = Amalgamate(__instance, CardTag.Strike); return false; }
    static bool PreCombineDefends(EventModel __instance, ref Task __result) { __result = Amalgamate(__instance, CardTag.Defend); return false; }

    static async Task Amalgamate(EventModel ev, CardTag tag)
    {
        var owner = ev.Owner!;
        var cards = (await CardSelectCmd.FromDeckForRemoval(owner, new CardSelectorPrefs(CardSelectorPrefs.RemoveSelectionPrompt, 2),
            c => c.Tags.Contains(tag) && c.Rarity == CardRarity.Basic && c.IsRemovable)).ToList();
        await CardPileCmd.RemoveFromDeck(cards);
        CardModel card = tag == CardTag.Strike ? owner.RunState.CreateCard<UltimateStrike>(owner) : owner.RunState.CreateCard<UltimateDefend>(owner);
        await CardPileCmd.Add(card, PileType.Deck);
        Finish(ev, tag == CardTag.Strike ? "AMALGAMATOR.pages.COMBINE_STRIKES.description" : "AMALGAMATOR.pages.COMBINE_DEFENDS.description");
        Fixed++;
    }

    static bool PrePlayMinigame(CrystalSphereMinigame __instance, ref Task __result) { __result = PlayCrystal(__instance); return false; }

    /// <summary>bot 挖格：大工具（3×3）每次選「仍隱藏格最多」的位置（同分取座標最小，確定性），玩家看不到底下物品，不作弊。</summary>
    static async Task PlayCrystal(CrystalSphereMinigame g)
    {
        int w = g.cells.GetLength(0), hgt = g.cells.GetLength(1);
        while (!g.IsFinished)
        {
            (int x, int y, int n) best = (0, 0, -1);
            for (int x = 0; x < w; x++)
                for (int y = 0; y < hgt; y++)
                {
                    int n = 0;
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int a = x + dx, b = y + dy;
                            if (a >= 0 && a < w && b >= 0 && b < hgt && g.cells[a, b].IsHidden) n++;
                        }
                    if (n > best.n) best = (x, y, n);
                }
            await g.CellClicked(g.cells[best.x, best.y]);
        }
        await (Task)AccessTools.Method(typeof(CrystalSphereMinigame), "CompleteMinigame").Invoke(g, null)!;
        Fixed++;
    }

    static bool PreSafetyInNumbers(EventModel __instance, ref Task __result) { __result = SafetyInNumbers(__instance); return false; }

    static async Task SafetyInNumbers(EventModel ev)
    {
        await PlayerCmd.GainGold(ev.DynamicVars["JoinForcesGold"].BaseValue, ev.Owner!);
        Finish(ev, "JUNGLE_MAZE_ADVENTURE.pages.JOIN_FORCES.description");
        Fixed++;
    }

    static bool PreDenseRest(EventModel __instance, ref Task __result) { __result = DenseRest(__instance); return false; }

    static async Task DenseRest(EventModel ev)
    {
        await PlayerCmd.MimicRestSiteHeal(ev.Owner!, playSfx: false);
        SetState.Invoke(ev, new object[] { Loc(ev, "DENSE_VEGETATION.pages.REST.description"),
            new[] { new EventOption(ev, () => Call(ev, "Fight"), "DENSE_VEGETATION.pages.REST.options.FIGHT") } });
        Fixed++;
    }

    static ulong? savedNetId;
    static void PreNotMe() { savedNetId = LocalContext.NetId; LocalContext.NetId = ulong.MaxValue - 7; }
    static void PostNotMe() { LocalContext.NetId = savedNetId; Fixed++; }
}
