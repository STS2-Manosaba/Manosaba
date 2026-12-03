using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.ValueProps;

/// <summary>
/// 僅模擬用的卡牌效果變體（--card-var a,b,...），用來在改遊戲程式碼之前比較平衡方案。不影響真遊戲。
/// Hanna：
///   susp_hand    懷疑的暈眩改加入手牌（本回合可被勤儉消耗；回合結束虛無自動消耗）
///   susp_draw    懷疑另外抽 1 張
///   susp_nodaze  懷疑不再加入暈眩（強度上限參考）
///   thrifty8     勤儉格擋 6 → 8
///   thrifty_draw 勤儉另外抽 1 張
/// </summary>
static class CardVariants
{
    public static HashSet<string> On = new();

    public static void Install(string spec)
    {
        On = spec.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (On.Count == 0) return;
        var h = new Harmony("manosaba.headless.cardvariants");
        if (On.Any(x => x.StartsWith("susp_")))
            h.Patch(AccessTools.Method(AccessTools.TypeByName("Manosaba.Characters.TonoHanna.Cards.Suspicion"), "OnPlay"), prefix: new HarmonyMethod(typeof(CardVariants), nameof(PreSuspicion)));
        if (On.Any(x => x.StartsWith("thrifty")))
            h.Patch(AccessTools.Method(AccessTools.TypeByName("Manosaba.Characters.TonoHanna.Cards.Thrifty"), "OnPlay"), prefix: new HarmonyMethod(typeof(CardVariants), nameof(PreThrifty)));
        Console.WriteLine("    card variants: " + string.Join(",", On));
    }

    static bool PreSuspicion(CardModel __instance, PlayerChoiceContext choiceContext, ref Task __result)
    {
        __result = Suspicion(__instance, choiceContext);
        return false;
    }

    static async Task Suspicion(CardModel card, PlayerChoiceContext ctx)
    {
        var owner = card.Owner;
        await PlayerCmd.GainEnergy(card.DynamicVars.Energy.BaseValue, owner);
        if (card.CombatState == null) return;
        if (On.Contains("susp_draw")) await CardPileCmd.Draw(ctx, 1, owner);
        if (On.Contains("susp_nodaze")) return;
        CardModel dazed = card.CombatState.CreateCard(ModelDb.Card<Dazed>(), owner);
        await CardPileCmd.AddGeneratedCardToCombat(dazed, On.Contains("susp_hand") ? PileType.Hand : PileType.Discard, owner);
    }

    static bool PreThrifty(CardModel __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        __result = Thrifty(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task Thrifty(CardModel card, PlayerChoiceContext ctx, CardPlay play)
    {
        var owner = card.Owner;
        var statuses = PileType.Hand.GetPile(owner).Cards.Where(c => c.Type == CardType.Status).ToList();
        decimal block = card.DynamicVars.Block.BaseValue + (On.Contains("thrifty8") ? 2m : 0m);
        await CreatureCmd.GainBlock(owner.Creature, block, ValueProp.Move, play);
        decimal per = card.IsUpgraded ? 3m : 2m;
        foreach (var c in statuses) await CardCmd.Exhaust(ctx, c);
        if (statuses.Count > 0) await CreatureCmd.GainBlock(owner.Creature, statuses.Count * per, ValueProp.Move, play);
        if (On.Contains("thrifty_draw")) await CardPileCmd.Draw(ctx, 1, owner);
    }
}
