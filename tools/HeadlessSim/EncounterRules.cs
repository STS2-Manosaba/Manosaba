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
            v -= p["enc_enrage_mult"] * hpW * enrage * EnemyHits(combat) * 3 * alive;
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
            if (p["tainted_rule"] > 0)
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
        if (Self(player, "TenderPower") > 0) v -= 0.25;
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
