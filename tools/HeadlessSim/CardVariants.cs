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
        On = On.SelectMany(x => x.Split('+')).ToHashSet();
        var h = new Harmony("manosaba.headless.cardvariants");
        if (On.Any(x => x.StartsWith("susp_")))
            h.Patch(AccessTools.Method(AccessTools.TypeByName("Manosaba.Characters.TonoHanna.Cards.Suspicion"), "OnPlay"), prefix: new HarmonyMethod(typeof(CardVariants), nameof(PreSuspicion)));
        if (On.Any(x => x.StartsWith("thrifty")))
            h.Patch(AccessTools.Method(AccessTools.TypeByName("Manosaba.Characters.TonoHanna.Cards.Thrifty"), "OnPlay"), prefix: new HarmonyMethod(typeof(CardVariants), nameof(PreThrifty)));
        // 保留原效果、在後面追加效果的改版（Hanna 弱卡）
        foreach (var (code, card) in Extra)
            if (On.Contains(code))
                h.Patch(AccessTools.Method(AccessTools.TypeByName("Manosaba.Characters.TonoHanna.Cards." + card), "OnPlay"),
                    postfix: new HarmonyMethod(typeof(CardVariants), nameof(PostExtra)));
        if (On.Contains("leia_vuln") || On.Contains("leia_vuln2")) InstallLeia(h);
        if (On.Contains("fridge_noretain"))
            h.Patch(AccessTools.Method(AccessTools.TypeByName("Manosaba.Characters.TonoHanna.Powers.EnergyInFridgePower"), "ShouldPlayerResetEnergy"),
                prefix: new HarmonyMethod(typeof(CardVariants), nameof(PreResetTrue)));
        Console.WriteLine("    card variants: " + string.Join(",", On));
    }

    /// <summary>
    /// 追加效果代號 → 卡名：
    ///   diw_draw2   夢的翅膀已經受了傷：另外抽 2 張
    ///   sew_tutor   縫紉：若手牌沒有可升級的人偶牌，從抽牌堆隨機將 1 張人偶牌放入手牌並升級
    ///   fly_energy  魔女島能飛♫：下回合獲得 1 能量
    ///   devil_dmg   惡魔的骰子：對目標造成「本回合被降低力量 ×2」的傷害
    ///   angel_draw  天使的骰子：另外抽 1 張
    /// </summary>
    static readonly (string code, string card)[] Extra =
    {
        ("diw_draw2", "DreamsInjuredWings"), ("sew_tutor", "Sewing"), ("fly_energy", "WitchIslandCanFly"),
        ("devil_dmg", "DevilsDice"), ("angel_draw", "AngelsDice"),
        // 第二批（更有感）：
        ("fridge_nostr", "EnergyInFridge"),     // diagnosis: cancel the -2 Strength
        ("diw_energy", "DreamsInjuredWings"),   // 夢的翅膀：再獲得 1 能量
        ("devil_weak", "DevilsDice"),           // 惡魔的骰子：再給 1 層虛弱
        ("angel_energy", "AngelsDice"),         // 天使的骰子：點數 ≥4 時（格擋 ≥8）再獲得 1 能量
        ("fly_draw", "WitchIslandCanFly"),      // 魔女島能飛：再抽 1 張
        ("diw_draw1", "DreamsInjuredWings"),    // 夢的翅膀：抽 1 張（與 diw_energy 搭配的較弱版）
        ("miria_draw", "MiriaPuppet"),          // 米莉亞人偶：轉化後再抽 1 張
        ("meal_energy", "MealWithReward"),      // 吃完有獎勵：再獲得 1 能量
        ("meal_draw1", "MealWithReward"),       // 吃完有獎勵：多抽 1 張（共 3）
        ("meal_draw2", "MealWithReward"),       // 吃完有獎勵：多抽 2 張（共 4）
    };

    /// <summary>
    /// leia_vuln：蕾雅人偶（能力）在場時，每打出一張人偶牌，給予隨機敵人 1 層易傷。
    /// 掛在所有 Hanna 人偶牌的 OnPlay 之後，以「擁有 LeiaPuppetPower」判斷是否生效。
    /// </summary>
    static void InstallLeia(Harmony h)
    {
        var asm = AccessTools.TypeByName("Manosaba.Characters.TonoHanna.Cards.LeiaPuppet")?.Assembly;
        if (asm == null) return;
        foreach (var t in asm.GetTypes().Where(t => t.Namespace == "Manosaba.Characters.TonoHanna.Cards" && t.Name.EndsWith("Puppet") && typeof(CardModel).IsAssignableFrom(t)))
        {
            var m = AccessTools.DeclaredMethod(t, "OnPlay");
            if (m != null) h.Patch(m, postfix: new HarmonyMethod(typeof(CardVariants), nameof(PostLeia)));
        }
    }

    static void PostLeia(CardModel __instance, PlayerChoiceContext choiceContext, ref Task __result) =>
        __result = ChainLeia(__result, __instance, choiceContext);

    static async Task ChainLeia(Task original, CardModel card, PlayerChoiceContext ctx)
    {
        await original;
        var owner = card.Owner;
        if (owner?.Creature == null || card.CombatState == null) return;
        if (!owner.Creature.Powers.Any(p => p.GetType().Name == "LeiaPuppetPower")) return;
        var alive = card.CombatState.Enemies.Where(e => e.IsAlive).ToList();
        if (alive.Count == 0) return;
        var t = alive[owner.RunState.Rng.CombatTargets.NextInt(alive.Count)];
        await PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.VulnerablePower>(ctx, t, On.Contains("leia_vuln2") ? 2 : 1, owner.Creature, card);
    }

    static void PostExtra(CardModel __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        var code = Extra.Where(e => On.Contains(e.code) && e.card == __instance.GetType().Name).Select(e => e.code).ToList();
        if (code.Count > 0) __result = ChainExtra(__result, __instance, choiceContext, cardPlay, code);
    }

    static async Task ChainExtra(Task original, CardModel card, PlayerChoiceContext ctx, CardPlay play, List<string> codes)
    {
        await original;
        var owner = card.Owner;
        if (owner?.Creature == null || card.CombatState == null) return;
        foreach (var code in codes)
        {
            switch (code)
            {
                case "diw_draw2": await CardPileCmd.Draw(ctx, 2, owner); break;
                case "fridge_nostr": await PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>(ctx, owner.Creature, 2m, owner.Creature, card); break;
                case "angel_draw": await CardPileCmd.Draw(ctx, 1, owner); break;
                case "fly_draw": await CardPileCmd.Draw(ctx, 1, owner); break;
                case "diw_draw1": await CardPileCmd.Draw(ctx, 1, owner); break;
                case "miria_draw": await CardPileCmd.Draw(ctx, 1, owner); break;
                case "meal_energy": await PlayerCmd.GainEnergy(1, owner); break;
                case "meal_draw1": await CardPileCmd.Draw(ctx, 1, owner); break;
                case "meal_draw2": await CardPileCmd.Draw(ctx, 2, owner); break;
                case "diw_energy": await PlayerCmd.GainEnergy(1, owner); break;
                case "angel_energy":
                    if (owner.Creature.Block >= 8) await PlayerCmd.GainEnergy(1, owner);
                    break;
                case "devil_weak":
                    if (play.Target is { IsAlive: true } wt)
                        await PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.WeakPower>(ctx, wt, 1, owner.Creature, card);
                    break;
                case "fly_energy":
                    await PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.EnergyNextTurnPower>(ctx, owner.Creature, 1, owner.Creature, card);
                    break;
                case "sew_tutor":
                {
                    static bool Puppet(CardModel c) => c.GetType().Name.Contains("Puppet");
                    if (PileType.Hand.GetPile(owner).Cards.Any(c => Puppet(c) && c.IsUpgradable)) break;
                    var pool = PileType.Draw.GetPile(owner).Cards.Where(Puppet).ToList();
                    if (pool.Count == 0) break;
                    var pick = pool[owner.RunState.Rng.CombatTargets.NextInt(pool.Count)];
                    await CardPileCmd.Add(pick, PileType.Hand);
                    if (pick.IsUpgradable) CardCmd.Upgrade(pick);
                    break;
                }
                case "devil_dmg":
                {
                    if (play.Target is not { } t || !t.IsAlive) break;
                    var p = t.Powers.FirstOrDefault(x => x.GetType().Name == "TemporaryStrengthDownPower");
                    decimal amt = p?.Amount ?? 0;
                    if (amt > 0) await DamageCmd.Attack(amt * 2).FromCard(card, play).Targeting(t).Execute(ctx);
                    break;
                }
            }
        }
    }

    /// <summary>--var-override "Card.Var=值;Card.Var=值"：模擬中改卡牌 DynamicVar 的基礎值（升級加成照原卡）。</summary>
    static readonly Dictionary<Type, List<(string var, decimal val)>> Overrides = new();

    public static void InstallOverrides(string spec)
    {
        var h = new Harmony("manosaba.headless.varoverride");
        foreach (var item in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (lhs, rhs) = (item.Split('=')[0], decimal.Parse(item.Split('=')[1], System.Globalization.CultureInfo.InvariantCulture));
            var (card, var) = (lhs[..lhs.IndexOf('.')], lhs[(lhs.IndexOf('.') + 1)..]);
            var t = AccessTools.AllTypes().FirstOrDefault(x => x.Name == card && typeof(CardModel).IsAssignableFrom(x))
                    ?? throw new ArgumentException("找不到卡牌 " + card);
            if (!Overrides.TryGetValue(t, out var list))
            {
                Overrides[t] = list = new();
                h.Patch(AccessTools.PropertyGetter(t, "CanonicalVars"), postfix: new HarmonyMethod(typeof(CardVariants), nameof(PostVars)));
            }
            list.Add((var, rhs));
        }
        Console.WriteLine("    var overrides: " + spec);
    }

    /// <summary>--cost-override "Card=費用;..."：模擬中改卡牌的印刷費用（建構子之後直接改 CardEnergyCost 的基礎值）。</summary>
    static readonly Dictionary<Type, int> Costs = new();

    public static void InstallCosts(string spec)
    {
        var h = new Harmony("manosaba.headless.costoverride");
        foreach (var item in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (card, cost) = (item.Split('=')[0], int.Parse(item.Split('=')[1]));
            var t = AccessTools.AllTypes().FirstOrDefault(x => x.Name == card && typeof(CardModel).IsAssignableFrom(x))
                    ?? throw new ArgumentException("找不到卡牌 " + card);
            Costs[t] = cost;
            foreach (var ctor in AccessTools.GetDeclaredConstructors(t))
                h.Patch(ctor, postfix: new HarmonyMethod(typeof(CardVariants), nameof(PostCtorCost)));
            // 原型（ModelDb 中的 canonical 卡）在這之前就建好了；複製出的卡沿用原型的費用，所以原型也要改
            foreach (var c in ModelDb.AllCards.Where(c => c.GetType() == t)) PostCtorCost(c);
        }
        Console.WriteLine("    cost overrides: " + spec);
    }

    static void PostCtorCost(CardModel __instance)
    {
        if (!Costs.TryGetValue(__instance.GetType(), out var cost)) return;
        var ec = __instance.EnergyCost;
        AccessTools.Field(ec.GetType(), "_base")?.SetValue(ec, cost);
        AccessTools.Field(ec.GetType(), "<Canonical>k__BackingField")?.SetValue(ec, cost);
    }

    static void PostVars(object __instance, ref IEnumerable<MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar> __result)
    {
        if (!Overrides.TryGetValue(__instance.GetType(), out var list)) return;
        var vars = __result.ToList();
        foreach (var (name, val) in list)
            foreach (var v in vars.Where(v => v.Name == name)) v.BaseValue = val;
        __result = vars;
    }

    static bool PreResetTrue(ref bool __result) { __result = true; return false; }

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
