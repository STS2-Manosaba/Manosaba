using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 藥水效果分類（原版 + Manosaba）：判斷某瓶藥水「現在喝下去有沒有實際作用」，以及打向哪個敵人。
/// 原本 SmartPotions 在瀕死、大戰第一回合、欄位滿時不看效果直接喝，導致角色限定藥水（球位、Osty、星星、鍛造）
/// 或當下無效的藥水（手上沒牌的能量藥水、沒有可升級牌的鍛造祝福…）被白白喝掉。
/// </summary>
static class PotionRules
{
    /// <summary>不能手動喝的藥水：自動觸發（妖精瓶）、合成專用（Tredecim）、廢棄。</summary>
    public static bool NeverManual(PotionModel p) =>
        p.Usage == PotionUsage.Automatic || p.GetType().Name is "FairyInABottle" or "Tredecim" or "DeprecatedPotion";

    static string Char(Player player) => player.Character.GetType().Name;

    /// <summary>對這個角色永遠沒有作用的藥水（商店不買、欄位滿不換）。</summary>
    public static bool UselessFor(PotionModel p, Player player) => NeverManual(p) && p.GetType().Name != "FairyInABottle" || p.GetType().Name switch
    {
        "EssenceOfDarkness" or "FocusPotion" or "PotionOfCapacity" => Char(player) != "Defect",
        "BoneBrew" => Char(player) != "Necrobinder",
        "StarPotion" or "KingsCourage" => Char(player) != "Regent",
        _ => false,
    };

    /// <summary>
    /// 這瓶藥水在目前戰況是否有實際效果（false＝喝了等於浪費）。未知的藥水視為有效（維持舊行為）。
    /// </summary>
    public static bool Effective(PotionModel p, Player player, ICombatState combat)
    {
        if (NeverManual(p)) return false;
        var pcs = player.PlayerCombatState;
        var hand = pcs?.Hand.Cards.ToList() ?? new();
        var c = player.Creature;
        int energy = pcs?.Energy ?? 0;
        var enemies = combat.Enemies.Where(e => e.IsAlive).ToList();
        int piles = (pcs?.DrawPile.Cards.Count ?? 0) + (pcs?.DiscardPile.Cards.Count ?? 0);
        bool realCards(CardModel k) => k.Type is not (CardType.Status or CardType.Curse);
        switch (p.GetType().Name)
        {
            // 角色限定：球位／專注（機器人）、Osty（Necrobinder）、星星與鍛造（Regent）
            case "EssenceOfDarkness" or "FocusPotion" or "PotionOfCapacity":
                return Char(player) == "Defect";
            case "BoneBrew":
                return Char(player) == "Necrobinder";
            case "StarPotion" or "KingsCourage":
                return Char(player) == "Regent";
            // 只靠能量才有用：手上要有打不起的牌
            case "EnergyPotion" or "GreaterEnergyPotion":
                return hand.Where(k => realCards(k) && !k.Keywords.Contains(CardKeyword.Unplayable))
                    .Sum(k => k.EnergyCost.CostsX ? 1 : Math.Max(0, k.EnergyCost.GetResolved())) > energy;
            // 抽牌：抽牌堆／棄牌堆要有牌
            case "LiquidMemories" when Fix:     // takes a card from the DISCARD pile only (nothing to take on turn 1)
                return pcs?.DiscardPile.Cards.Any(realCards) == true;
            case "DropletOfPrecognition" when Fix:   // takes a card from the draw pile only
                return pcs?.DrawPile.Cards.Any(realCards) == true;
            case "FoulPotion" when Fix:         // 12 damage to every creature, the drinker included
                return c.CurrentHp + c.Block > PotVar(p, "Damage") + 0.3 * c.MaxHp;
            case "SwiftPotion" or "SneckoOil" or "Clarity" or "GamblersBrew" or "DropletOfPrecognition" or "LiquidMemories":
                return piles > 0 || p.GetType().Name == "GamblersBrew" && hand.Count > 0;
            case "CureAll":
                return piles > 0 || hand.Any(realCards);
            // 手牌操作
            case "Ashwater":                    // 消耗手牌：手上要有狀態／詛咒
                return hand.Any(k => !realCards(k));
            case "BlessingOfTheForge":          // 升級手牌
                return hand.Any(k => k.IsUpgradable);
            case "TouchOfInsanity":             // 一張手牌本場 0 費
                return hand.Any(k => realCards(k) && !k.EnergyCost.CostsX && k.EnergyCost.GetResolved() > 0);
            case "Fortifier":                   // 格擋加倍：要已有格擋
                return c.Block > 0;
            case "StableSerum":                 // 保留手牌：手上要有好牌且本回合打不完
                return hand.Count(realCards) > 0;
            // 回血：要缺血
            case "BloodPotion" or "RegenPotion" or "Ambergris" or "PainKillerPotion" or "LesserPainKillerPotion" or "GreaterPainKillerPotion":
                return c.CurrentHp < c.MaxHp
                    || AllyAware && p.TargetType is TargetType.AnyPlayer or TargetType.AnyAlly
                       && combat.PlayerCreatures.Any(a => a.IsAlive && a.Player != null && a.CurrentHp < a.MaxHp);
            // 對敵減傷：要有攻擊意圖的敵人
            case "WeakPotion" or "GreaterWeakPotion" or "ShacklingPotion" or "BeetleJuice" or "GreaterBeetleJuice" or "PotionOfBinding":
                return enemies.Any(e => Policy.ThreatOf(e, player) > 0) || p.GetType().Name == "PotionOfBinding";
        }
        // 一般格擋藥水：本回合要有傷害進來（或已在格擋規則中判斷）
        return true;
    }

    /// <summary>pot_fix: read the effects as the potion code defines them (set from the policy).</summary>
    public static bool Fix;
    static double PotVar(PotionModel p, string key) => p.DynamicVars.TryGetValue(key, out var v) ? (double)v.BaseValue : 0;

    /// <summary>HP the potion gives this turn (heals written as a percentage or as Regen have no Heal variable).</summary>
    public static double HealNow(PotionModel p, Creature c) => PotVar(p, "Heal") is > 0 and var h ? h
        : PotVar(p, "HealPercent") is > 0 and var pc ? c.MaxHp * pc / 100.0 : PotVar(p, "RegenPower");

    /// <summary>Multiplayer: let heal / block potions that target any player go to a teammate (set from policy mp_potion_ally).</summary>
    public static bool AllyAware;

    static bool IsHeal(string n) => n is "BloodPotion" or "RegenPotion" or "Ambergris" or "PainKillerPotion" or "LesserPainKillerPotion" or "GreaterPainKillerPotion";
    public static bool IsBlock(string n) => n is "BlockPotion" or "LesserBlockPotion" or "GreaterBlockPotion";

    /// <summary>mp_pot_share (Meruru multiplayer): Strength potions also go to the teammate who attacks most (set per player).</summary>
    public static bool ShareStr;

    public static bool IsStr(string n) => n.Contains("Flex") || n == "StrengthPotion";
    /// <summary>Whole-combat Strength (Greater Flex, Strength Potion) vs this turn only (Flex, Lesser Flex).</summary>
    public static bool IsPermStr(string n) => n is "GreaterFlexPotion" or "StrengthPotion";

    /// <summary>
    /// mp_pot_share: attack hits a player gets out of Strength - this turn: the hand's attacks the energy left pays for;
    /// whole combat: attack hits per card in the combat deck x 5 cards a turn.
    /// </summary>
    public static double StrHits(Creature a, bool perm)
    {
        var pcs = a.Player?.PlayerCombatState;
        if (pcs == null) return 0;
        if (perm)
        {
            var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
            return all.Count == 0 ? 0 : 5.0 * all.Where(k => k.Type == CardType.Attack).Sum(Policy.Hits) / all.Count;
        }
        int e = pcs.Energy, hits = 0;
        foreach (var k in pcs.Hand.Cards.Where(k => k.Type == CardType.Attack && !k.EnergyCost.CostsX && k.CanPlay(out _, out _))
                     .OrderBy(k => k.EnergyCost.GetResolved()))
        {
            int cost = Math.Max(0, k.EnergyCost.GetResolved());
            if (cost > e) break;
            e -= cost; hits += Policy.Hits(k);
        }
        return hits;
    }

    /// <summary>Player target for an AnyPlayer / AnyAlly heal or block potion; null = no special choice.</summary>
    public static Creature? AllyTarget(PotionModel p, Player player, ICombatState combat)
    {
        if (!AllyAware) return null;
        string n = p.GetType().Name;
        if (ShareStr && IsStr(n) && p.TargetType == TargetType.AnyPlayer)
        {
            bool perm = IsPermStr(n);
            var mates = combat.PlayerCreatures.Where(a => a.IsAlive && a.Player != null).ToList();
            if (mates.Count < 2) return null;
            // a teammate only when it gets clearly more out of it (ties stay with the drinker)
            var best = mates.OrderByDescending(a => StrHits(a, perm) - (a == player.Creature ? 0 : 0.5)).First();
            return best == player.Creature ? null : best;
        }
        if (!IsHeal(n) && !IsBlock(n)) return null;
        var team = combat.PlayerCreatures.Where(a => a.IsAlive && a.Player != null
            && (a != player.Creature || p.TargetType == TargetType.AnyPlayer)).ToList();
        if (team.Count == 0) return null;
        if (IsHeal(n))
            return team.Where(a => a.CurrentHp < a.MaxHp)
                .OrderBy(a => a.CurrentHp - Math.Max(0, Policy.IncomingDamage(a.Player!, combat) - a.Block))
                .ThenByDescending(a => a.MaxHp - a.CurrentHp).FirstOrDefault();
        return team.OrderByDescending(a => Math.Max(0, Policy.IncomingDamage(a.Player!, combat) - a.Block))
            .ThenBy(a => a.CurrentHp).First();
    }

    /// <summary>敵方目標：減傷類打威脅最高者；其餘打最容易擊殺（生命＋格擋最低）者。</summary>
    public static Creature? EnemyTarget(PotionModel p, Player player, ICombatState combat)
    {
        var enemies = combat.Enemies.Where(e => e.IsAlive).ToList();
        if (enemies.Count == 0) return null;
        if (p.GetType().Name is "WeakPotion" or "BeetleJuice" or "ShacklingPotion")
            return enemies.OrderByDescending(e => Policy.ThreatOf(e, player)).ThenBy(e => e.CurrentHp).First();
        if (p.GetType().Name is "PoisonPotion" or "PotionOfDoom" or "PowderedDemise" or "VulnerablePotion")
            return enemies.OrderByDescending(e => e.CurrentHp + e.Block).First();
        return enemies.OrderBy(e => e.CurrentHp + e.Block).First();
    }
}
