using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 起始遺物（有等級）的特性：bot 一般估值看不出來的價值。依 Manosaba 原始碼撰寫；--relic-rules 開啟。
/// </summary>
static class RelicRules
{
    public static bool Enabled;
    /// <summary>Hiro 鋼筆的營火門檻調整（驗證效果為零，預設關閉）。</summary>
    public static bool HealTweak;
    /// <summary>Hanna 人偶收藏規則（--puppet-rules，驗證中）。</summary>
    public static bool PuppetRules;
    /// <summary>puppet_loop (pick side), copied from the policy in PuppetBonus.</summary>
    public static double PuppetLoop;
    /// <summary>驗證用：移除卡牌維持舊排序（只看品質），--old-remove。</summary>
    public static bool OldRemove;
    public static int HiroRemove;   // policy hiro_remove
    public static bool MiriaRemove;   // policy miria2_remove
    public static double AtkKeep;   // policy atk_keep
    public static double AttackShare(Player p)
    {
        var cards = p.Deck.Cards.Where(k => k.Type is not (CardType.Curse or CardType.Status)).ToList();
        return cards.Count == 0 ? 0 : (double)cards.Count(k => k.Type == CardType.Attack) / cards.Count;
    }

    static RelicModel? Relic(Player p, string cls) => p.Relics.FirstOrDefault(r => r.GetType().Name == cls);
    public static int Level(RelicModel? r) => r?.GetType().GetProperty("RelicLevel")?.GetValue(r) is int lv ? lv : 0;

    static readonly HashSet<string> HannaFlight = new() { "SoarPower", "HannaPuppetPower", "FloatingPower", "SkyIslandPower" };
    static readonly HashSet<string> GivesFlight = new() { "DreamsInjuredWings", "FlyingBroom", "HannaPuppet", "SkyIsland", "WaterWalk", "WitchIslandCanFly" };

    /// <summary>出牌額外價值。handAttackDmg = 手牌攻擊的預估總傷害。</summary>
    public static double PlayBonus(CardModel c, Player player, ICombatState combat, Policy p, int cost, double handAttackDmg)
    {
        if (!Enabled) return 0;
        double v = 0;
        if (Relic(player, "FeatherFan") is { } fan)
        {
            // 羽扇：回合結束每 1 點剩餘能量換 10 金幣（每場最多 3 點）→ 打出低價值的牌等於放棄金幣
            // fan_safe_only：只剩一隻敵人、目前格擋已擋得住本回合攻擊時才保留能量換金幣，
            // 且只保留到本場剩餘可換次數（每場最多 3 點）所需的能量
            if (fan.DynamicVars.TryGetValue("CombatUnspentEnergyGold", out var used) && used.BaseValue < 3)
            {
                if (p["fan_safe_only"] <= 0)
                    v -= p["relic_energy_gold"] * cost;
                else
                {
                    var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
                    int threat = alive.Sum(e => Policy.ThreatOf(e, player));
                    if (alive.Count == 1 && threat <= player.Creature.Block)
                    {
                        int cap = 3 - (int)used.BaseValue;
                        int left = (player.PlayerCombatState?.Energy ?? 0) - cost;
                        int shortfall = cap - Math.Max(0, left);
                        if (shortfall > 0) v -= p["relic_energy_gold"] * Math.Min(cost, shortfall) * 4;   // 確定安全時金幣價值較高，足以讓 bot 真的不打
                    }
                }
            }
            // Lv2：有翱翔／Hanna 人偶／漂浮／空島時傷害 ×1.5 → 尚未擁有時，取得它的牌價值 = 手牌攻擊傷害的 50%
            if (Level(fan) >= 2 && GivesFlight.Contains(c.GetType().Name)
                && !player.Creature.Powers.Any(pw => HannaFlight.Contains(pw.GetType().Name)))
                v += p["w_damage"] * 0.5 * handAttackDmg + 0.5;
        }
        // Hiro 死亡回溯魔法（魔女化 100 取得，Eternal）：尚未有死亡回溯時優先打出（免死一次＋依魔女化回血）
        if (PuppetRules) v += PuppetBonus(c, player, p);
        if (c.GetType().Name == "DeathLoop" && !HasPower(player, "DeathLoopPower")) v += p["relic_deathloop"];
        // Sherry 放大鏡：回合開始失去所有魔女化 → 魔女化只對本回合的攻擊有用。
        // 以「本回合手牌攻擊傷害 × 倍率增量」取代一般的每層價值（w_majoka）。
        if (Relic(player, "MagnifyingGlass") != null && MajokaMult != null
            && c.DynamicVars.TryGetValue("MajokaPower", out var mv) && mv.BaseValue > 0)
        {
            int m = Policy.MajokaOf(player);
            double x = (double)mv.BaseValue;
            double attacksAfter = handAttackDmg - (c.Type == CardType.Attack ? AttackDmg(c) : 0);
            v += -p["w_majoka"] * x + p["w_damage"] * attacksAfter * (Mult(m + x) - Mult(m));
        }
        return v;
    }

    // Hanna 狀態牌體系：製造（自己的卡）與利用（消耗／抽到狀態牌時獲益）
    static readonly HashSet<string> StatusMakers = new() { "SlipFall", "Suspicion", "ToughItOut" };
    static readonly HashSet<string> StatusUsers = new() { "EmergencySuture", "Thrifty", "LittleMatchGirl" };

    /// <summary>Thrifty：消耗手牌中全部狀態牌，每張 +2（升級 +3）格檔。</summary>
    public static double ExtraBlock(CardModel c, Player player)
    {
        if (!Enabled || c.GetType().Name != "Thrifty" || player.PlayerCombatState == null) return 0;
        int n = player.PlayerCombatState.Hand.Cards.Count(k => k.Type == CardType.Status);
        return n * (c.IsUpgraded ? 3 : 2);
    }

    /// <summary>
    /// 選卡搭配：單卡試煉一次只加一張，量不到「製造 × 利用」的搭配。
    /// 牌組已有利用卡時，製造卡加分（反之亦然）；狀態牌也可能由敵人塞入，利用卡有小幅基礎加分。
    /// </summary>
    public static double PickBonus(CardModel c, Player? player)
    {
        if (!Enabled || player == null) return 0;
        var name = c.GetType().Name;
        int makers = player.Deck.Cards.Count(k => StatusMakers.Contains(k.GetType().Name));
        int users = player.Deck.Cards.Count(k => StatusUsers.Contains(k.GetType().Name));
        double pp = PuppetRules ? PuppetPick(c, player) : 0;
        if (StatusMakers.Contains(name)) return pp + 0.15 * Math.Min(users, 3);
        if (StatusUsers.Contains(name)) return pp + 0.1 + 0.15 * Math.Min(makers, 4);
        return pp;
    }

    // ───── Hanna 人偶收藏 ─────
    // 收集 13 種不同人偶（PuppetCollectionSummaryPower 層數）→ 回合結束立即獲勝；人偶之間有「本場用過 X」的連動。
    static readonly Dictionary<string, string[]> PuppetNeeds = new()
    {
        ["AlisaPuppet"] = new[] { "EmaPuppet" }, ["AnAnPuppet"] = new[] { "NoahPuppet" }, ["NoahPuppet"] = new[] { "AnAnPuppet" },
        ["HannaPuppet"] = new[] { "SherryPuppet" }, ["SherryPuppet"] = new[] { "HannaPuppet" }, ["HiroPuppet"] = new[] { "EmaPuppet" },
        ["NanokaPuppet"] = new[] { "EmaPuppet" }, ["LeiaPuppet"] = new[] { "MiriaPuppet", "CocoPuppet" },
    };
    static bool IsPuppet(CardModel c) => c.GetType().Name.EndsWith("Puppet") && c.GetType().Namespace?.Contains("TonoHanna") == true;
    static bool UsedPuppet(Player p, string puppet) => HasPower(p, puppet + "CollectionPower");

    internal static double PuppetBonus(CardModel c, Player player, Policy p)
    {
        PuppetLoop = p["puppet_loop"];
        if (!IsPuppet(c) || player.PlayerCombatState == null) return 0;
        string name = c.GetType().Name;
        var hand = player.PlayerCombatState.Hand.Cards;
        double v = 0;
        // 收藏：新的人偶種類加分，越接近 13 越高；第 13 種 = 本回合結束獲勝
        int collected = player.Creature.Powers.Where(pw => pw.GetType().Name == "PuppetCollectionSummaryPower").Select(pw => pw.Amount).DefaultIfEmpty(0).Max();
        if (!UsedPuppet(player, name))
            v += collected >= 12 ? 200 : p["puppet_new"] * (1 + collected / 6.0);
        // 連動：自己需要的夥伴在手上但還沒用過 → 先等夥伴（扣分）；自己是手上某張人偶的夥伴 → 先打（加分）
        if (PuppetNeeds.TryGetValue(name, out var needs) && needs.Any(n => !UsedPuppet(player, n) && hand.Any(k => k.GetType().Name == n)))
            v -= p["puppet_order"];
        if (PuppetNeeds.Any(kv => kv.Value.Contains(name) && hand.Any(k => k != c && k.GetType().Name == kv.Key)) && !UsedPuppet(player, name))
            v += p["puppet_order"];
        // 可可／艾瑪人偶：之後每打一張人偶都觸發 → 依牌組中的人偶數量加分（尚未有該能力時）
        if (name is "CocoPuppet" or "EmaPuppet" && !HasPower(player, name + "Power"))
            v += p["puppet_engine"] * player.PlayerCombatState.AllCards.Count(IsPuppet);
        // puppet_loop: Meruru puppet takes a card back from the exhaust pile - worth the best puppet there (Anan: reusable
        // Strength cut + 3 HP; a puppet not collected yet: a new collection type)
        if (p["puppet_loop"] > 0 && name == "MeruruPuppet")
        {
            var ex = player.PlayerCombatState.ExhaustPile.Cards.Where(k => k != c).ToList();
            double best = 0;
            foreach (var k in ex)
            {
                double kv = IsPuppet(k) ? 0.5 + CardValues.Quality(k) : 0.5 * CardValues.Quality(k);
                if (IsPuppet(k) && !UsedPuppet(player, k.GetType().Name)) kv += p["puppet_new"];
                if (k.GetType().Name == "AnAnPuppet") kv += 0.5;
                best = Math.Max(best, kv);
            }
            v += p["puppet_loop"] * best;
        }
        return v;
    }

    /// <summary>選卡：人偶越多，人偶相關（可可／艾瑪／奈葉香的倍增、13 種收藏）越強；新的人偶種類額外加分。</summary>
    static double PuppetPick(CardModel c, Player player)
    {
        if (!IsPuppet(c)) return 0;
        var deckPuppets = player.Deck.Cards.Where(IsPuppet).Select(k => k.GetType().Name).ToList();
        double v = 0.05 * deckPuppets.Count;
        if (!deckPuppets.Contains(c.GetType().Name)) v += 0.15;
        if (PuppetNeeds.TryGetValue(c.GetType().Name, out var needs) && needs.All(deckPuppets.Contains)) v += 0.15;
        if (PuppetNeeds.Any(kv => kv.Value.Contains(c.GetType().Name) && deckPuppets.Contains(kv.Key))) v += 0.15;
        // puppet_loop: Meruru retrieves Anan (reuse), Miria transforms cards into more puppets
        if (PuppetLoop > 0)
        {
            string n = c.GetType().Name;
            if (n == "MeruruPuppet" && deckPuppets.Contains("AnAnPuppet")) v += 0.15 * PuppetLoop;
            if (n == "AnAnPuppet" && deckPuppets.Contains("MeruruPuppet")) v += 0.1 * PuppetLoop;
            if (n == "MiriaPuppet") v += 0.02 * PuppetLoop * player.Deck.Cards.Count(k => k.Rarity == CardRarity.Basic);
        }
        return v;
    }

    /// <summary>
    /// 移除／事件交出卡牌的排序（越低越先移除）。原本只看品質 → Hanna 的人偶（品質分偏低）常比 Strike 先被移除，
    /// 抵銷羽扇升級給的人偶。修正（一般玩家的移除順序）：可移除的詛咒 → 起始 Strike → 起始 Defend → 其他低品質卡；
    /// 不可移除（Eternal）的排最後；Hanna 的人偶受保護。--old-remove 或 --no-relic-rules 時維持原樣。
    /// </summary>
    public static double RemoveScore(CardModel c, Player? player)
    {
        double q = CardValues.PickQuality(c);
        if (!Enabled || OldRemove) return q;
        if (!c.IsRemovable) return 99;
        if (c.Type == CardType.Curse) return -10;
        if (c.Type == CardType.Status) return -8;
        // enchant_keep: an enchanted starter card is no longer a plain one (user 12/24: the shop removed an enchanted Strike)
        if (EnchantKeep && EnchantWorth(c) is > 0.1 and var ew) return (c.Rarity == CardRarity.Basic ? 0.3 : q) + ew;
        // 只有「沒有額外效果」的起始卡：Basic 稀有度且沒有任何關鍵字（例如 Leia 的 Strike 帶「劍技」，會被其他卡利用）
        if (MiriaRemove && c.GetType().Name == "TraumaSaekiMiria") return -4.5 + q * 0.01;   // after the Strikes, before the Defends
        if (HiroRemove > 0)
        {
            string n = c.GetType().Name;
            if (n is "TraumaNikaidoHiro" or "Intimidate") return -6 + q * 0.01;
            if (HiroRemove > 1 && n == "EmaNikaidoHiro") return -5.5 + q * 0.01;
        }
        bool basic = c.Rarity == CardRarity.Basic && c.Keywords.Count == 0;
        if (basic && c.Tags.Contains(CardTag.Strike))
        {
            if (AtkKeep > 0 && player != null)
            {
                var cards = player.Deck.Cards.Where(k => k.Type is not (CardType.Curse or CardType.Status)).ToList();
                int atk = cards.Count(k => k.Type == CardType.Attack);
                if (cards.Count > 1 && (double)(atk - 1) / (cards.Count - 1) < AtkKeep) return q;   // deck short of attacks: keep it
            }
            return -5 + q * 0.01;
        }
        if (basic && c.Tags.Contains(CardTag.Defend)) return -4 + q * 0.01;
        if (IsPuppet(c) && player != null && Relic(player, "FeatherFan") != null) q += 1.0;
        return q;
    }

    /// <summary>enchant_keep: set when a Policy is loaded.</summary>
    public static bool EnchantKeep;
    /// <summary>mago8_remove: set when a Policy is loaded.</summary>
    public static bool Mago8Remove;

    /// <summary>What an enchantment adds to a card, on the card quality scale (1.0 = an average card; about 0.07 per damage or Block of a play).</summary>
    public static double EnchantWorth(CardModel c)
    {
        if (c.Enchantment is not { } en) return 0;
        double n = en.Amount, dmg = Policy.Var(c, "Damage") * Math.Max(1, Policy.Var(c, "Repeat")), hits = Math.Max(1, Policy.Var(c, "Repeat")), blk = Policy.Var(c, "Block");
        bool once = c.Type == CardType.Power || c.Keywords.Contains(CardKeyword.Exhaust);
        double body = 0.07 * (dmg + blk) + 0.1;
        double v = en.GetType().Name switch
        {
            "Spiral" => body, "Glam" => 0.5 * body, "Instinct" => 0.07 * dmg, "Corrupted" => 0.035 * dmg - 0.1,
            "Sharp" => 0.07 * n * hits, "Nimble" or "Adroit" => 0.07 * n, "Momentum" => 0.1 * n * hits, "Vigorous" => 0.03 * n,
            "Inky" => 0.35, "Swift" => 0.2 * n, "Sown" => 0.3 * n, "Goopy" => 0.4, "PerfectFit" => 0.4, "RoyallyApproved" => 0.3,
            "SoulsPower" => 0.4, "Imbued" => 0.8, "Clone" => 0.4, "Steady" => 0.15, "SlumberingEssence" => 0.1,
            "Slither" => c.EnergyCost.Canonical >= 2 ? 0.2 : -0.1, "TezcatarasEmber" => 0.6, _ => 0.2,
        };
        return once && en.GetType().Name is "Sharp" or "Nimble" or "Adroit" or "Momentum" ? 0.4 * v : v;
    }

    /// <summary>
    /// policy upg2_remove: starter cards to give up first, best removal first (replayed fights with one copy removed, study _Upg/tmp/fit.py).
    /// Only the choice changes: whether / when to buy a removal still uses RemoveScore. Curses and statuses stay first,
    /// atk_keep still protects the last Strikes of a deck short of attacks.
    /// </summary>
    static readonly Dictionary<string, string[]> MeasuredRemove = new()
    {
        ["HasumiLeia"] = new[] { "StrikeHasumiLeia", "TraumaHasumiLeia", "DefendHasumiLeia" },
        ["HikamiMeruru"] = new[] { "StrikeHikamiMeruru", "AddFirewood", "DefendHikamiMeruru", "TraumaHikamiMeruru" },
        ["HoshoMago"] = new[] { "TraumaHoshoMago", "StrikeHoshoMago", "DefendHoshoMago" },
        ["JogasakiNoah"] = new[] { "TraumaJogasakiNoah", "StrikeJogasakiNoah", "DefendJogasakiNoah" },
        ["KurobeNanoka"] = new[] { "DefendKurobeNanoka", "StrikeKurobeNanoka", "TraumaKurobeNanoka" },
        ["NatsumeAnan"] = new[] { "FlashOfInspiration", "StrikeNatsumeAnan", "TraumaNatsumeAnan", "DefendNatsumeAnan" },
        ["NikaidoHiro"] = new[] { "StrikeNikaidoHiro", "DefendNikaidoHiro", "Intimidate" },
        ["SakurabaEma"] = new[] { "StrikeSakurabaEma", "DefendSakurabaEma" },
        ["SawatariCoco"] = new[] { "StrikeSawatariCoco", "DefendSawatariCoco", "TraumaSawatariCoco" },
        ["ShitoAlisa"] = new[] { "StrikeShitoAlisa", "TraumaShitoAlisa", "DefendShitoAlisa" },
        ["TachibanaSherry"] = new[] { "StrikeTachibanaSherry", "DefendTachibanaSherry" },
        ["TonoHanna"] = new[] { "StrikeTonoHanna", "TraumaTonoHanna", "DefendTonoHanna" },
    };

    public static double RemoveOrder(CardModel c, Player? player, double on)
    {
        double r = RemoveScore(c, player);
        if (Mago8Remove && player?.Character?.GetType().Name == "HoshoMago" && r > -8 && c.IsRemovable && !(EnchantKeep && EnchantWorth(c) > 0.1)
            && Policy.Mago8RemoveGain(c, player) is var g8 && !double.IsNaN(g8)) return -5 - 10 * g8;
        if (on <= 0 || !Enabled || OldRemove || player == null || r <= -8 || !c.IsRemovable
            || !MeasuredRemove.TryGetValue(player.Character?.GetType().Name ?? "", out var order)) return r;
        int i = Array.IndexOf(order, c.GetType().Name);
        if (i < 0 || EnchantKeep && EnchantWorth(c) > 0.1) return r;
        if (r > 0 && c.Rarity == CardRarity.Basic && c.Keywords.Count == 0 && c.Tags.Contains(CardTag.Strike)) return r;   // held back by atk_keep
        return -7 + 0.1 * i + CardValues.Quality(c) * 0.001;
    }

    static bool HasPower(Player p, string name) => p.Creature.Powers.Any(pw => pw.GetType().Name == name);

    /// <summary>
    /// 整回合規劃的承受傷害模型。
    /// 死亡回溯（Hiro）：致死時免死並回復 min(魔女化,100)% 最大生命 → 掉血大多可「退還」，
    ///   承受傷害代價降低、致死門檻 = 目前 HP + 回復量；配合鋼筆低血增傷，可刻意壓低血量。
    /// 鋼筆（無死亡回溯）：HP 20~50% 時有增傷，不套用低血量加倍的防守傾向。
    /// </summary>
    public static void HpModel(Player player, Policy p, ref double hpW, ref double lethalHp)
    {
        if (!Enabled) return;
        if (HasPower(player, "DeathLoopPower"))
        {
            double heal = player.Creature.MaxHp * Math.Min(100, Policy.MajokaOf(player)) / 100.0;
            lethalHp += Math.Max(1, heal);
            hpW = p["w_hp_taken"] * p["relic_deathloop_hpw"];
        }
        else if (Relic(player, "PenOfHiro") != null)
        {
            double f = (double)player.Creature.CurrentHp / Math.Max(1, player.Creature.MaxHp);
            if (f is > 0.2 and < 0.5) hpW = p["w_hp_taken"];
        }
    }

    static double AttackDmg(CardModel c)
    {
        double Get(string n) => c.DynamicVars.TryGetValue(n, out var d) ? (double)d.BaseValue : 0;
        return (Get("Damage") + Get("CalculatedDamage")) * Math.Max(1, Get("Repeat"));
    }

    static readonly System.Reflection.MethodInfo? MajokaMult = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType("Manosaba.Characters.Common.Powers.MajokaPower")).FirstOrDefault(t => t != null)
        ?.GetMethod("GetMajokaDamageMultiplier");
    public static double MajokaMultiplier(double stacks) => MajokaMult == null ? 1 : Mult(stacks);
    static double Mult(double stacks) => (double)(decimal)MajokaMult!.Invoke(null, new object[] { (decimal)stacks })!;

    /// <summary>休息點回血門檻。Hiro 鋼筆：HP &lt; 50% 時攻擊傷害提高 → 不急著回血（低於 35% 或 Boss 前才休息）。</summary>
    public static double HealBelow(Player player, double healBelow, bool preBoss)
    {
        if (!Enabled || !HealTweak || preBoss || Relic(player, "PenOfHiro") == null) return healBelow;
        return Math.Min(healBelow, 0.35);
    }

    static readonly Type? CraftSvc = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType("Manosaba.Characters.HikamiMeruru.PotionCraft.PotionCraftService")).FirstOrDefault(t => t != null);
    public static int Crafts;
    public static bool BestRecipe = true;
    /// <summary>Policy meruru_v2: choose among craftable recipes by result kind (Strength first), set by Policy.SmartPotions.</summary>
    public static bool CraftByValue;
    /// <summary>Policy craft_split: keep a lesser Block pair apart while the hit now is small (set by Policy.SmartPotions).</summary>
    public static bool CraftSplit;
    public static int CraftSplitNeed = 7;
    /// <summary>Policy mer8_cat_keep / mer8_no13: recipe results not made now (set by Policy.SmartPotions).</summary>
    public static Func<Player, string, bool>? CraftHold;
    /// <summary>Policy mer8_clear: potion to throw away because it only blocks the rack (set by Policy.SmartPotions).</summary>
    public static Func<Player, MegaCrit.Sts2.Core.Models.PotionModel?>? RackClear;

    static object? BestCraftable(Player player)
    {
        var table = CraftSvc!.Assembly.GetType("Manosaba.Characters.HikamiMeruru.PotionCraft.PotionRecipeTable");
        if (table?.GetField("Recipes")?.GetValue(null) is not System.Collections.IEnumerable recipes) return null;
        object? best = null; int bestTier = -1;
        foreach (var r in recipes)
        {
            var can = r.GetType().GetMethod("CanCraft");
            if (can == null || can.Invoke(r, new object[] { player.PotionSlots }) is not true) continue;
            string res = (r.GetType().GetProperty("ResultPotionType")?.GetValue(r))?.GetType().Name ?? "";
            if (CraftHold != null && CraftHold(player, res)) continue;
            // craft_split (user 12/12): two lesser Blocks make 12, better than 5+5 - unless only ~6 is needed now: then one 5
            // is drunk and the other kept, instead of spending 12 on 6
            if (CraftSplit && res == "BlockPotion" && player.Creature.CombatState is { } cs
                && player.Potions.Count(p => p.GetType().Name == "LesserBlockPotion") >= 2
                && Math.Max(0, Policy.IncomingDamage(player, cs) - player.Creature.Block) is var need && need > 0 && need <= CraftSplitNeed)
                continue;
            int tier = res.StartsWith("Greater") ? 2 : res is "VitalPotion" or "Tredecim" ? 3 : res.StartsWith("Lesser") ? 0 : 1;
            if (CraftByValue)
            {   // user play: Catalyst goes to Strength first (permanent), heal last unless low; Tredecim only when no greater is craftable
                bool low = player.Creature.CurrentHp < 0.5 * player.Creature.MaxHp;
                double kind = res.Contains("Flex") ? 6 : res.Contains("Energy") ? 5 : res.Contains("Block") ? 4 : res.Contains("Weak") ? 3
                    : res.Contains("Beetle") ? 2 : res.Contains("PainKiller") ? (low ? 7 : 1) : 0;
                tier = res == "Tredecim" ? 15 : res == "VitalPotion" ? 40 : tier * 10 + (int)kind;
            }
            if (tier > bestTier) { bestTier = tier; best = r; }
        }
        return best;
    }

    /// <summary>
    /// Meruru 大魔女的相片：藥水合成（遊戲中為拖曳藥水的 UI 操作，bot 原本從未使用）。
    /// 配方都是升級（2 下級 → 一般、一般 + 催化劑 → 上級…），能合就合。
    /// </summary>
    public static async Task CraftPotions(Player player)
    {
        if (!Enabled || CraftSvc == null || Relic(player, "PhotoOfTheGreatWitch") == null) return;
        var find = CraftSvc.GetMethod("FindFirstCraftableRecipe")!;
        var craft = CraftSvc.GetMethod("TryCraft")!;
        for (int i = 0; i < 6; i++)
        {
            // 可合成的配方中選結果等級最高的（最高級 > 上級 > 一般）；BestRecipe=false 時沿用配方表第一個
            var recipe = BestRecipe ? BestCraftable(player) : find.Invoke(null, new object[] { player.PotionSlots });
            if (recipe == null) break;
            if (Policy.Trace) Console.WriteLine($"      craft {recipe}");
            if (craft.Invoke(null, new object[] { player, player.PotionSlots, recipe }) is not Task<bool> t || !await t) return;
            Crafts++;
        }
        for (int i = 0; i < 4 && RackClear?.Invoke(player) is { } junk; i++)
        {
            if (Policy.Trace) Console.WriteLine($"      throw away {junk.GetType().Name}");
            await MegaCrit.Sts2.Core.Commands.PotionCmd.Discard(junk);
        }
    }

    /// <summary>商店：花錢的額外代價（羽扇 Lv4：每 100 金幣每場戰鬥 +1 能量）。</summary>
    public static double SpendCost(Player player, int cost, Policy p)
    {
        if (!Enabled || Relic(player, "FeatherFan") is not { } fan || Level(fan) < 4) return 0;
        int g = player.Gold;
        return p["relic_energy_value"] * (g / 100 - Math.Max(0, g - cost) / 100);
    }
}
