using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

/// <summary>
/// 遭遇（Boss／菁英／特殊敵人）專屬機制：bot 一般估值看不出來的懲罰或必要動作。
/// 依原版原始碼（Models/Powers）撰寫；回傳值加到整回合規劃的 other，負值大於收益時規劃會選擇不出那張牌。
/// --no-encounter-rules 關閉。
/// </summary>
static class EncounterRules
{
    public static bool Enabled = true;

    /// <summary>敵方（存活）身上某能力的最大層數，沒有則 0。</summary>
    static int Enemy(ICombatState combat, string power) =>
        combat.Enemies.Where(e => e.IsAlive).SelectMany(e => e.Powers).Where(p => p.GetType().Name == power).Select(p => p.Amount).DefaultIfEmpty(0).Max();

    static int Self(Player player, string power) =>
        player.Creature.Powers.Where(p => p.GetType().Name == power).Select(p => p.Amount).DefaultIfEmpty(0).Max();

    /// <summary>敵方本回合的攻擊段數（力量對每段都加傷害）。</summary>
    static int EnemyHits(ICombatState combat) =>
        Math.Max(1, combat.Enemies.Where(e => e.IsAlive && e.Monster != null)
            .Sum(e => e.Monster!.NextMove.Intents.OfType<AttackIntent>().Sum(i => i is MultiAttackIntent m ? Math.Max(1, m.Repeats) : 1)));

    /// <summary>出牌額外價值（加到 other）。hits = 此卡攻擊段數。</summary>
    public static double PlayBonus(CardModel c, Player player, ICombatState combat, Policy p, int hits)
    {
        if (!Enabled) return 0;
        double v = 0, hpW = p["w_hp_taken"], dmgW = p["w_damage"];
        string aff = c.Affliction?.GetType().Name ?? "";
        bool attack = c.Type == CardType.Attack, skill = c.Type == CardType.Skill;

        // The Insatiable：流沙每敵方回合 −1，歸零即被吞（即死）；FranticEscape 讓流沙 +1
        if (c.GetType().Name == "FranticEscape")
        {
            int sand = combat.Enemies.SelectMany(e => e.Powers).Where(x => x.GetType().Name == "SandpitPower" && (x.Target == null || x.Target == player.Creature)).Select(x => x.Amount).DefaultIfEmpty(99).Min();
            v += sand <= 2 ? 100 : sand <= 3 ? p["enc_sand3"] : sand <= 4 ? p["enc_sand4"] : 0.5;
            // 競速：依目前輸出估計打死 Boss 還要幾回合；比剩下的流沙多就先墊流沙（逃脫牌是隨機抽到且越打越貴）
            if (p["b2_sand"] > 0 && sand is > 2 and < 99 && player.PlayerCombatState is { } pcsS
                && combat.Enemies.Where(e => e.IsAlive).Sum(e => e.CurrentHp + e.Block) / Policy.PerTurnDamage(pcsS) > sand - 1)
                v += p["b2_sand"] * p["plan_lethal_penalty"] * NoEscape(pcsS, 5 * (sand - 1));
            if (p["enc_sand_race"] > 0 && sand is > 2 and < 99
                && combat.Enemies.FirstOrDefault(e => e.IsAlive && e.Powers.Any(x => x.GetType().Name == "SandpitPower")) is { } boss)
            {
                int done = Math.Max(0, combat.RoundNumber - 1);
                double dps = done > 0 ? Math.Max(1.0, (boss.MaxHp - boss.CurrentHp) / (double)done) : boss.MaxHp / 10.0;
                double toKill = boss.CurrentHp / dps;
                if (toKill > sand - 1) v += p["enc_sand_race"] * (sand <= 3 ? 3 : sand == 4 ? p["enc_sand_race_s4"] : 0);   // Sandpit 5+: no hurry
            }
        }
        // GrandHeal exhausts every status card in all piles, FranticEscape included -> The Insatiable's Sandpit can no longer
        // be pushed back (Meruru replay: GrandHeal before the Escapes = 7/40 losses). Cost per Escape it would remove.
        if (p["enc_gh_frantic"] > 0 && c.GetType().Name == "GrandHeal" && player.PlayerCombatState is { } pcsG
            && combat.Enemies.Any(e => e.IsAlive && e.Powers.Any(x => x.GetType().Name == "SandpitPower")))
            v -= p["enc_gh_frantic"] * pcsG.AllCards.Count(k => k.GetType().Name == "FranticEscape" && k.Pile?.Type != MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust);
        // Test Subject（Enrage）：每打一張技能，敵人 +N 力量（之後每段攻擊都更痛，估 3 回合）
        if (skill && Enemy(combat, "EnragePower") is > 0 and var enrage)
        {
            // multiplayer: the boss attacks every player, so the extra Strength hurts each living player
            int alive = p["mp_enrage"] > 0 ? Math.Max(1, combat.PlayerCreatures.Count(pc => pc.IsAlive)) : 1;
            v -= p["b2_enrage"] > 0 ? EnragePen(player, combat, p) : p["enc_enrage_mult"] * hpW * enrage * EnemyHits(combat) * 3 * alive;
        }
        // Living Fog（Smoggy）：打技能會讓所有未受影響的技能變成不能打
        if (skill && Enemy(combat, "SmoggyPower") > 0)
            v -= 0.4 * player.PlayerCombatState!.AllCards.Count(k => k.Type == CardType.Skill && k.Affliction == null && k != c);
        // Crusher／Rocket（Rage）：每打一張攻擊，敵人獲得 N 格檔
        if (attack && Enemy(combat, "RagePower") is > 0 and var rage) v -= dmgW * rage;
        // Spiny Toad（Thorns）：每段攻擊反彈 N 傷害
        // 荊棘傷害會先被格檔吸收：只計「超出敵方預告後剩餘格檔」的部分；手上還有攻擊時，格檔牌多一份吸收荊棘的價值（先補格檔再攻擊）
        if (Enemy(combat, "ThornsPower") is > 0 and var thorns)
        {
            int surplus = Math.Max(0, player.Creature.Block - Policy.IncomingDamage(player, combat));
            if (attack)
            {
                // 單體攻擊打到有荊棘敵人的機率 ≈ 有荊棘的存活敵人比例（只有一隻時必中）；全體攻擊每隻有荊棘的都會反傷
                var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
                int thornEnemies = alive.Count(e => e.Powers.Any(pw => pw.GetType().Name == "ThornsPower" && pw.Amount > 0));
                double hitShare = c.TargetType == TargetType.AllEnemies ? thornEnemies : thornEnemies / (double)Math.Max(1, alive.Count);
                v -= hpW * Math.Max(0, thorns * hits * hitShare - surplus);
            }
            else if (p["thorns_block"] > 0 && c.DynamicVars.TryGetValue("Block", out var bv) && bv.BaseValue > 0)
            {
                double pending = player.PlayerCombatState!.Hand.Cards.Where(k => k != c && k.Type == CardType.Attack).Sum(_ => thorns * 0.5);
                v += p["thorns_block"] * hpW * Math.Min((double)bv.BaseValue, Math.Max(0, pending - surplus));
            }
        }
        // Entomancer（PersonalHive）：每段攻擊把 N 張暈眩塞進抽牌堆
        if (attack && Enemy(combat, "PersonalHivePower") is > 0 and var hive) v -= p["w_hive"] * hive * hits;
        // Globe Head（Galvanic）：打出帶電卡受到 N 傷害
        if (aff == "Galvanized" && Enemy(combat, "GalvanicPower") is > 0 and var galv) v -= hpW * galv * 1.5;
        // Infested Prism（VitalSpark）：打出被污染的卡獲得 Tainted
        // 污穢（TaintedPower）：本回合受到的攻擊傷害 +層數 → 代價 = 層數 × 敵人本回合攻擊段數（不攻擊時沒有代價）
        if (aff == "Tainted" && Enemy(combat, "VitalSparkPower") > 0)
        {
            if (p["tainted_set"] > 0) { }
            else if (p["tainted_rule"] > 0)
            {
                int atkHits = combat.Enemies.Where(e => e.IsAlive && e.Monster != null)
                    .Sum(e => e.Monster!.NextMove.Intents.OfType<AttackIntent>().Sum(i => i is MultiAttackIntent m ? Math.Max(1, m.Repeats) : 1));
                v -= hpW * Math.Max(1, c.Affliction!.Amount) * atkHits;
            }
            else v -= 1.0;
        }
        // 異常圖書館典獄長（LibraryInfiniteRevival，第 8 回合前不死）：變身前打它的傷害多半白費（只有擊倒 3 次算線索），
        // 變身後 +220~250 HP、+10 力量 → 變身前優先佈局能力與格檔（整回合不受傷也是線索），攻擊降值
        if (p["library_rule"] > 0 && Enemy(combat, "LibraryInfiniteRevivalPower") > 0)
        {
            if (c.Type == CardType.Power) v += p["library_rule"] * 1.5;
            // library_puzzle：第一條線索（變身前擊倒 3 次）未完成時，能一擊擊倒典獄長的攻擊改為加分（每條線索 = 變身後 10% 最大生命）
            var warden = combat.Enemies.FirstOrDefault(e => e.IsAlive && e.Powers.Any(q => q.GetType().Name == "LibraryInfiniteRevivalPower"));
            double dmg = (Policy.Var(c, "Damage") + Policy.Var(c, "CalculatedDamage")) * Math.Max(1, hits);
            bool clue1 = warden != null && warden.Powers.Any(q => q.GetType().Name == "LibraryClueOneSolvedPower");
            if (p["library_puzzle"] > 0 && attack && warden != null && !clue1 && dmg >= warden.CurrentHp + warden.Block)
                v += p["library_puzzle"] * 3;
            else if (attack && c.TargetType != TargetType.AllEnemies) v -= p["library_rule"] * dmgW * 0.6 * (Policy.Var(c, "Damage") + Policy.Var(c, "CalculatedDamage")) * Math.Max(1, hits);
        }
        // Aeonglass（WitheringPresence）：每打 6 張塞一張 Wither 進手牌
        if (Enemy(combat, "WitheringPresencePower") > 0 || Self(player, "WitheringPresencePower") > 0) v -= p["wither_pen"];
        // Hunter Killer（Tender，在玩家身上）：每打一張失去 1 力量與 1 敏捷
        if (Self(player, "TenderPower") > 0 && p["seq_tender"] <= 0) v -= 0.25;
        // Bygone Effigy（Slow）：每打一張牌，敵人本回合受到的攻擊傷害 +10% → 便宜的非攻擊牌先打有加成
        if (!attack && Enemy(combat, "SlowPower") > 0) v += 0.3;
        // Lagavulin Matriarch／Slumbering Beetle（Asleep／Slumber）：受到傷害會醒；睡著時先佈局能力
        if (c.Type == CardType.Power && (Enemy(combat, "AsleepPower") > 0 || Enemy(combat, "SlumberPower") > 0)) v += 1.0;
        // Vantom（Slippery）：有層數時每段傷害只算 1 並扣 1 層 → 單段大傷害被浪費，多段攻擊先把層數磨掉
        // A10 驗證 −7.51±1.28（Vantom 死亡 22→59、Inklets 0→25）：扣分過重使 bot 不攻擊 → 停用，保留程式供參考
        if (false && BossPrep && attack && Enemy(combat, "SlipperyPower") is > 0 and var slip)
        {
            double per = Policy.Var(c, "Damage") + Policy.Var(c, "CalculatedDamage");
            int eaten = Math.Min(hits, slip);
            v -= dmgW * Math.Max(0, per - 1) * eaten;   // 被滑溜吃掉的傷害
            v += 0.25 * eaten;                          // 每段磨掉 1 層的價值
        }
        // multiplayer variant: Slippery scales with players (x2 for a pair), so big single hits are wasted twice as long; lighter scale than the failed solo rule
        if (p["mp_slip"] > 0 && CardValues.Multiplayer && attack && Enemy(combat, "SlipperyPower") is > 0 and var slip2)
        {
            double per = Policy.Var(c, "Damage") + Policy.Var(c, "CalculatedDamage");
            int eaten = Math.Min(hits, slip2);
            v -= p["mp_slip"] * dmgW * Math.Max(0, per - 1) * eaten / 10.0;
        }
        return v;
    }

    public static double TaintOf(CardModel c) => c.Affliction is { } a && a.GetType().Name == "Tainted" ? Math.Max(1, a.Amount) : 0;
    public static int AttackHits(Creature e) =>
        e.Monster == null ? 0 : e.Monster.NextMove.Intents.OfType<AttackIntent>().Sum(i => i is MultiAttackIntent m ? Math.Max(1, m.Repeats) : 1);

    /// <summary>sand_keep: FranticEscape cards (Status) that playing c exhausts or transforms.</summary>
    public static double EscapesLost(CardModel c, MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState pcs, List<Creature> enemies)
    {
        static bool Esc(CardModel k) => k.GetType().Name == "FranticEscape";
        int hand = pcs.Hand.Cards.Count(Esc), rest = pcs.DrawPile.Cards.Count(Esc) + pcs.DiscardPile.Cards.Count(Esc);
        int sand = enemies.SelectMany(e => e.Powers).Where(x => x.GetType().Name == "SandpitPower").Select(x => x.Amount).DefaultIfEmpty(99).Min();
        double need = enemies.Sum(e => (double)(e.CurrentHp + e.Block)) / Policy.PerTurnDamage(pcs);
        // an Escape of the hand is needed now (2 left or less); with more left a spare one may go (a price at Sandpit 3+ was neutral)
        double w = sand <= 2 ? 5 : 0;
        if (c.GetType().Name is "EmergencySuture" or "FlakCannon" && sand > 2) w = need > sand - 1 ? 1 : 0;
        return w * c.GetType().Name switch
        {
            "Thrifty" or "TheHighPriestess" or "Cooking" or "Omurice" or "Compact" => hand,
            "EmergencySuture" or "FlakCannon" => hand + rest,
            "NoahPuppet" when !c.IsUpgraded && pcs.Hand.Cards.Count > 1 => hand / (double)(pcs.Hand.Cards.Count - 1),
            _ => 0,
        };
    }

    /// <summary>Chance that none of the next n cards drawn is a FranticEscape (draw pile as a composition, then hand + discard reshuffled).</summary>
    static double NoEscape(PlayerCombatState pcs, int n)
    {
        static double Miss(int size, int hits, int draws)
        {
            double q = 1;
            for (int i = 0; i < Math.Min(draws, size); i++) q *= Math.Max(0, size - hits - i) / (double)(size - i);
            return q;
        }
        static int Esc(IEnumerable<CardModel> cs) => cs.Count(k => k.GetType().Name == "FranticEscape");
        int d = pcs.DrawPile.Cards.Count;
        double q = Miss(d, Esc(pcs.DrawPile.Cards), n);
        var rest = pcs.Hand.Cards.Concat(pcs.DiscardPile.Cards).ToList();
        return n > d ? q * Miss(rest.Count, Esc(rest), n - d) : q;
    }

    static bool Has(Creature e, string power) => e.Powers.Any(x => x.GetType().Name == power);

    /// <summary>b2_enrage: cost of one skill vs Enrage. The Strength goes when the form dies, so only the attacks left in this form count.</summary>
    public static double EnragePen(Player player, ICombatState combat, Policy p)
    {
        if (!Enabled || Enemy(combat, "EnragePower") is not (> 0 and var n) || player.PlayerCombatState is not { } pcs) return 0;
        double t = combat.Enemies.Where(e => e.IsAlive).Sum(e => e.CurrentHp + e.Block) / Policy.PerTurnDamage(pcs);   // this form only
        return p["enc_enrage_mult"] * p["w_hp_taken"] * n * EnemyHits(combat) * Math.Clamp(Math.Ceiling(t) - 1, 1, 3);
    }

    /// <summary>b2_forms: HP still to deal beyond what is on the board. Test Subject 111 -> 212 -> 313 HP, form 3 Intangible every other turn (counts about double).</summary>
    public static double FormsHp(ICombatState? combat)
    {
        if (combat?.Enemies.FirstOrDefault(e => e.Monster is MegaCrit.Sts2.Core.Models.Monsters.TestSubject) is not { } e) return 0;
        var ts = (MegaCrit.Sts2.Core.Models.Monsters.TestSubject)e.Monster!;
        double last = 1.9 * ts.ThirdFormHp;
        if (!Has(e, "AdaptablePower")) return e.IsAlive ? 0.9 * e.CurrentHp : 0;   // form 3
        return e.MaxHp < ts.SecondFormHp ? ts.SecondFormHp + last : last;
    }

    /// <summary>b2_growth: Strength (or extra claws, in Strength per hit) a boss gains per turn from its own move cycle.</summary>
    public static double BossGrowth(Creature e, int hits, int level)
    {
        switch (e.Monster?.GetType().Name)
        {
            case "TestSubject" when Has(e, "PainfulStabsPower"): return (11.0 + StrOf(e)) / Math.Max(1, hits);
            case "TorchHeadAmalgam": return 1;
            case "Aeonglass" when level >= 2: return 1.7;
            case "TestSubject" when level >= 2 && Has(e, "NemesisPower"): return 1;
            case "TheInsatiable" when level >= 2: return 1;
            case "KnowledgeDemon" when level >= 2: return 0.75;
            case "Crusher" or "Rocket" when level >= 2: return 0.6;
        }
        return 0;
    }

    static int StrOf(Creature e) => e.Powers.Where(x => x.GetType().Name == "StrengthPower").Select(x => x.Amount).DefaultIfEmpty(0).Max();

    /// <summary>Test Subject form 2 claws once more every turn: its next move has one hit more than the state machine shows now.</summary>
    public static double NextExtra(Creature e, Player player) =>
        e.Monster?.GetType().Name == "TestSubject" && Has(e, "PainfulStabsPower") ? Math.Max(0, 11 + StrOf(e)) : 0;

    static readonly HashSet<string> EnemyDebuffPotions = new()
    {
        "BeetleJuice", "GreaterBeetleJuice", "PoisonPotion", "PotionOfBinding", "PotionOfDoom", "PowderedDemise", "VulnerablePotion",
        "WeakPotion", "GreaterWeakPotion", "ShacklingPotion",
    };
    /// <summary>Potions worth one good turn: damage, one-turn Strength, free cards, energy, draw.</summary>
    static readonly HashSet<string> BurstPotions = new()
    {
        "FirePotion", "ExplosiveAmpoule", "PotionShapedRock", "AttackPotion", "SkillPotion", "ColorlessPotion", "OrobicAcid", "CosmicConcoction",
        "DistilledChaos", "Duplicator", "FlexPotion", "LesserFlexPotion", "GigantificationPotion", "EnergyPotion", "GreaterEnergyPotion",
        "SpeedPotion", "CureAll", "SwiftPotion", "SneckoOil", "LiquidMemories", "BottledPotential", "GlowwaterPotion", "DropletOfPrecognition",
    };

    /// <summary>Bosses whose potions wait for a moment later than turn 1 (b2_potion).</summary>
    public static bool PotionBoss(ICombatState combat) => combat.Enemies.Any(e => e.Monster?.GetType().Name == "TestSubject");

    /// <summary>
    /// b2_potion: the potion would be lost now. Test Subject: debuffs go when a form dies (form 1 has 111 HP), nothing to hit between forms,
    /// form 3 is Intangible every other turn -> first turn of form 2, or the next turn it can be hurt.
    /// </summary>
    public static bool HoldPotion(MegaCrit.Sts2.Core.Models.PotionModel p, ICombatState combat)
    {
        if (!Enabled) return false;
        string n = p.GetType().Name;
        bool debuff = EnemyDebuffPotions.Contains(n), burst = BurstPotions.Contains(n);
        if (!debuff && !burst) return false;
        var ts = combat.Enemies.FirstOrDefault(e => e.Monster?.GetType().Name == "TestSubject");
        if (ts != null)
            return !ts.IsAlive || Has(ts, "IntangiblePower") || Has(ts, "EnragePower");
        return false;
    }

    /// <summary>Boss 備戰（預設關，--boss-prep 開）：依本幕 Boss 預先偏好合適的牌。A10 驗證 −1.78±0.95。</summary>
    public static bool BossPrep = false;

    /// <summary>選卡加分：本幕 Boss 尚未擊敗時，依 Boss 機制給候選卡加分（0..1，乘上 w_boss_prep）。</summary>
    public static double BossPick(CardModel c, Player player)
    {
        if (!BossPrep || c.Type != CardType.Attack) return 0;
        var boss = (player.RunState as MegaCrit.Sts2.Core.Runs.RunState)?.Act?.BossEncounter?.GetType().Name;
        if (boss == null) return 0;
        double per = Policy.Var(c, "Damage") + Policy.Var(c, "CalculatedDamage");
        int hits = Math.Max(1, (int)Policy.Var(c, "Repeat"));
        int cost = Math.Max(1, c.EnergyCost.CostsX ? 2 : c.EnergyCost.GetResolved());
        return boss switch
        {
            "VantomBoss" => hits >= 2 ? Math.Min(1, (hits - 1) / 2.0) : 0,                       // 多段磨滑溜
            "TheKinBoss" => c.TargetType == TargetType.AllEnemies && per > 0 ? 1 : 0,             // 祭司＋兩個手下：群體攻擊
            "CeremonialBeastBoss" => Math.Min(1, Math.Max(0, per * hits / cost - 6) / 8),         // 爆發傷害，盡早破犁
            _ => 0,
        };
    }
}
