using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

/// <summary>
/// 可調參數的啟發式策略：出牌順序、目標、藥水、選牌（獎勵／升級／移除／戰鬥中選擇）、地圖路線、休息點、商店。
/// 參數由 Tuner 以多次模擬的結果自動調整。
/// </summary>
sealed class Policy
{
    /// <summary>參數名稱 → (預設值, 下限, 上限)。</summary>
    public static readonly Dictionary<string, (double def, double lo, double hi)> Spec = new()
    {
        // 出牌評分
        // off_pool_values.json: measured quality of cards outside the own pool (colorless, event, vanilla, other mod characters).
        // 1 = everywhere CardValues.Quality is used, 2 = only pick / shop / remove (play keeps the static score)
        ["ov_values"] = (0, 0, 2),
        ["w_quality"] = (1.0, 0, 4),        // 卡牌先驗品質
        ["w_damage"] = (1.0, 0, 4),         // 每 10 點傷害
        ["w_block"] = (1.5, 0, 5),          // 每 10 點「需要的」格檔

        ["w_block_excess"] = (0.1, 0, 2),   // 每 10 點多餘格檔

        ["w_power"] = (3.0, 0, 8),          // 能力牌（隨回合衰減）

        ["power_decay"] = (0.25, 0, 1),     // 能力牌每回合衰減比例

        ["w_kill"] = (2.0, 0, 8),           // 可擊殺目標

        ["target_threat"] = (0.5, 0, 3),    // 選目標時意圖傷害的權重（相對剩餘 HP）

        // 卡牌變數特徵（每單位的價值；由 bench 調參學習）

        ["w_draw"] = (0.4, -1, 2),          // 每抽 1 張（Cards）

        ["w_draw_pile"] = (1.0, 0, 3),      // --pile-aware：抽牌價值 += 此值 ×（抽牌堆平均品質 − 0.8）；抽牌堆空時看棄牌堆

        ["w_energy"] = (0.8, -1, 3),        // 每 1 點能量

        ["w_vuln"] = (0.3, -1, 2),          // 每層易傷
        ["w_weak"] = (0.3, -1, 2),          // 每層虛弱
        ["w_str"] = (0.6, -1, 3),           // 每層力量
        ["w_dex"] = (0.5, -1, 3),           // 每層敏捷
        ["w_dot"] = (0.15, -1, 1),          // 每層中毒／燃燒等持續傷害
        ["w_heal"] = (0.08, -1, 1),         // 每點回復
        ["w_hploss"] = (-0.12, -2, 1),      // 每點自傷
        ["w_var_other"] = (0.05, -1, 1),    // 其他變數（多為 mod 機制層數）每單位

        ["w_majoka"] = (0.04, -0.2, 0.3),   // 每層魔女化

        ["w_majoka_cross"] = (2.0, 0, 6),   // 這張牌讓魔女化首次達到 100（取得角色魔法卡）

        ["w_self_debuff"] = (0.0, 0, 1),     // 給自己的易傷／虛弱／中毒每層代價（0 = 舊行為：當成對敵效果加分）

        ["w_self_debuff_payoff"] = (0.15, 0, 1), // 牌組有 LuckTransfer 時，自身減益每層的收益

        ["w_equip_set"] = (4.0, 0, 8),      // 可可：打出裝備牌補齊套裝的加分（部分進度按比例；0 關閉）
        ["w_equip_pick"] = (1.0, 0, 2),     // 可可：選卡時補齊同系列套裝部位的加分上限（0 關閉）
        ["w_tarot_collect"] = (1.0, 0, 3),  // 瑪格：未擁有的塔羅種類選卡加分 × (0.5 + 已擁有種類/21)（0 關閉）
        ["fan_safe_only"] = (1.0, 0, 1),    // 羽扇保留能量換金幣只在「只剩一隻敵人且格擋已足夠」時，並只留到本場剩餘可換次數（0 = 一律）
        ["w_style"] = (1.0, 0, 1),          // 只打一次（search 0）時套用角色打法偏向（RunSim.Style）；0 = 關
        ["target_illusion"] = (0.0, 0, 1),  // 有其他敵人時，不攻擊不打人的 Illusion 召喚物（會復活）（0 關閉）
        ["w_draw_energy"] = (0.4, 0, 2),    // 抽牌且打出後仍有能量可打抽到的牌時，每張額外加分（0 關閉）；A10 驗證 +0.35±1.01（通關 71→78）
        ["w_float"] = (1.0, 0, 2),      // 漂浮換算格擋／未來減傷的倍率（0 關閉）

        ["w_mahou_hold"] = (2.0, 0, 6),    // 魔法卡在魔女化 < 100 且牌組仍有魔女化來源時延後：扣 此值 ×（1 − 層數/100）（0 關閉）

        // 整回合規劃
        ["meruru_style"] = (1, 0, 2),        // Meruru one-pass style: 1 = setup (old), 0 = neutral, 2 = aggressive
        ["miria_def"] = (0, 0, 1),           // Miria: w_hp_taken x(1+v), w_block x(1+v/2)
        ["next_block"] = (0, 0, 1.5),        // EscapeRoute: block arrives next turn; value = next_block * w_block * Block / 10, none this turn
        ["guil_exact"] = (0, 0, 2),          // Guillotine: execute bonus only when the hit actually leaves a target below the threshold
        ["calc_fix"] = (0, 0, 1),            // compute CalculatedDamage/Block from combat state; ExtraDamage of calculated cards not flat; Power Damage/Block not on play
        ["w_hp_taken"] = (0.25, 0, 1.5),    // 每承受 1 點傷害的代價（低血量時加倍）

        ["plan_lethal_penalty"] = (50, 0, 200), // 計畫結果會被打死
        // 依牌組需求選卡
        ["w_need_block"] = (1.0, 0, 4),     // 牌組格檔密度不足時，格檔牌的加分

        ["w_need_damage"] = (1.0, 0, 4),    // 牌組傷害密度不足時，攻擊牌的加分

        ["w_need_aoe"] = (0.3, 0, 2),       // 牌組沒有群體攻擊時
        ["power_cap_frac"] = (0.2, 0.05, 0.5), // 能力牌占比超過此值時扣分

        // 藥水
        ["potion_danger"] = (0.35, 0, 1),   // 未擋傷害 ≥ 這個比例 HP 時用藥水
        // 選擇

        ["combat_select_best"] = (0.7, 0, 1), // 戰鬥中選牌：>0.5 選高品質，否則選低品質
        ["pick_threshold"] = (0.85, 0.3, 1.6), // 獎勵卡最低品質
        ["gambit_rule"] = (0, 0, 2),           // TheGambitPower: 1 unblocked attack HP is lethal (planner, last stand potions); 2 = also never pick/buy it
        ["gambit_risk"] = (0.25, 0, 1),        // playing TheGambit: lethal penalty x this per expected turn after this one (cap 1)
        ["pick_a1"] = (0, -0.6, 0.6),          // act 1 only: added to the pick threshold (AlphaDefect skips 4-12% in act 1, bot ~18%)
        ["deck_size_penalty"] = (0.012, 0, 0.05), // 牌組每多一張，門檻增加
        ["kd_curse"] = (0, 0, 1),                // Knowledge Demon curse choice: pick the lowest per-turn cost in HP
        ["gold_ctx"] = (0, 0, 1),               // Mago Temperance (gold at combat end) is not played while damage is unblocked
        ["hallu_rule"] = (0, 0, 3),             // Nanoka HallucinationMagic: value stacking the best cards on top of the draw pile
        ["lovers_rule"] = (0, 0, 2),            // Mago TheLovers: value the lifesteal (future attack damage x pct, capped by missing HP)
        ["potion_select"] = (0, 0, 2),          // Meruru PotionSelect: value its lesser potions (block / temp strength / heal)
        ["power_ctx"] = (0, 0, 1),             // skip LifeSentence without suspicion sources, Flux without stance cards
        ["next_energy"] = (0, 0, 1),            // next-turn energy cards do not raise this turn's energy budget
        ["temp_str_rule"] = (0, 0, 2),          // HouseKeeping temp strength = this turn's attack hits only; AttractAttention never in single player
        ["w_thin"] = (0, 0, 3),                 // 從手牌消耗 1 張的牌：本場戰鬥壓縮牌組的價值（0 關閉）
        ["w_clue"] = (0.2, 0, 1),               // Sherry 疑點每層
        ["rapier_rule"] = (1.0, 0, 1),          // Leia Rapier：被格擋的攻擊傷害有 60%（每級 +10%）反擊攻擊者（+2.08±2.07）
        ["sword_rule"] = (0.0, 0, 1),           // Leia 劍技連動（二刀、SmoothMove、StrongSake）：A10 −3.19±1.77 → 關
        ["leia_forge"] = (0, 0, 2),             // Leia FastForge: pick the 3 cards to transform by the best plan left (was: the 3 best cards); a set with it keeps 3 cards free
        ["leia_gaze"] = (0, 0, 2),              // Leia GazeGuiding: 50-100% off the target's attack damage this turn, valued as damage prevented
        ["leia_gate"] = (0, 0, 2),              // Leia GateOfBabylon: real damage of the exhausted spears (also the ones played first); held while there are none
        ["leia_hits"] = (0, 0, 1),              // Leia: hit counts not in a Repeat var (QuadruplePain 4, ParallelSting 2, StardustMirage), no double count of EnergySword / StardustMirage damage
        ["leia_true_dmg"] = (0, 0, 2),          // Leia: attack damage per hit through the game's own modifiers (Strength, Majoka, Weak); 2 = also the target's Vulnerable
        ["leia_true_blk"] = (0, 0, 1),          // Leia: card block through the game's own modifiers (Dexterity, Frail, No Block); Comedian's hand bonus
        ["leia_second_sword"] = (0, 0, 2),      // Leia second sword: every sword-technique hit deals ceil(30%) more
        ["leia_stance"] = (0, 0, 2),            // Leia DefensiveStance: each sword technique of the set takes 20% off the hits; later turns valued too
        ["leia_mastery"] = (0, 0, 2),           // Leia RapierMastery: the Rapier counter hits 1 + stacks times
        ["leia_form"] = (0, 0, 1),              // Leia BisqueDollHolic: Simple Spear form in long fights, sword form near the end
        ["leia_ufo"] = (0, 0, 1),               // Leia LookUfo: doubles the set's other damage on the target (was a flat, unscaled value)
        ["leia_spear"] = (0, 0, 2),             // Leia ForgeSpear / Projection: 50 damage x chance that the 3 parts are drawn in time, minus 3 dead draws; station / mastery count every spear source
        ["leia_idle"] = (0, 0, 1),              // Leia: no enemy alive (boss between forms) -> keep Exhaust attacks / blocks and PanicButton for the next form
        ["leia_counter"] = (0, 0, 2),           // Leia Rapier: blocking the attack of an enemy whose HP is within the counter damage kills it
        ["leia_panic"] = (0, 0, 2),             // Leia: PanicButton pays for the block cards it locks next turn
        ["leia9_center"] = (0, 0, 3),           // Leia TheCenterOfTheWorldIs (alone: Majoka 100 at the enemy turn's end): the damage multiplier on the HP still to be dealt + GazeGuiding next turn, instead of a flat power value
        ["leia9_perm"] = (0, 0, 20),            //   ...value of the GazeGuiding that Majoka 100 adds to the deck for the rest of the run (only while the deck has none)
        ["leia9_majoka"] = (0, 0, 3),           // Leia: other Majoka gains (Trauma, EgoSearch) by the same multiplier curve instead of w_majoka per stack
        ["leia9_burst"] = (0, 0, 2),            // Leia StarburstStream: 16 hits of 3 + one for every card left in the hand, played last; TreeBranch / CeremonialSword before it switch it on
        ["leia9_keep"] = (0, 0, 1),             // Leia: GazeGuiding (and TheCenterOfTheWorldIs before Majoka 100) is never given to an Exhaust / FastForge / discard choice
        ["leia9_rapier"] = (0, 0, 2),           // Leia Rapier level 5: the counter is a powered hit (Strength per hit, Majoka, Weak, Vulnerable), not 100% of the blocked damage
        ["leia9_pick"] = (0, 0, 2),             // Leia rewards / shop: measured run value of cards the bot misjudged (Leia9Picks), in place of the old value
        ["leia9_center_upg"] = (0, 0, 2),       // Leia: upgrade value of TheCenterOfTheWorldIs (3 -> 2 energy); the best measured upgrades are at 0.5-0.6
        ["leia9_hold"] = (0, 0, 2),             // Leia GazeGuiding with Retain: kept when the next turn's hit it could stop is bigger
        ["leia9_true"] = (0, 0, 3),             // Leia: from this Majoka damage multiplier on, attacks are read through the game's modifiers (Majoka, Weak, second sword); 0 = off
        ["sword_cycle"] = (1.0, 0, 1),          // Leia SmoothMove/StrongSake sword-cycle value (7f6de153, not gated by sword_rule)
        ["w_hiding"] = (0.05, 0, 2),            // Coco Hiding per stack
        ["w_livestream"] = (0.05, 0, 2),        // Coco Live Stream Mode per stack
        ["fireball_rule"] = (1.0, 0, 1),        // Alisa 火球環繞吸收格擋後的傷害（每層 3 點）
        ["fireball_cost"] = (1.0, 0, 2),        // 每消耗 1 層火球的代價
        ["w_blazing"] = (0.4, 0, 2),            // Alisa Blazing: value per stack per expected Fireball Swarm absorption
        ["gen_burst"] = (1.0, 0, 1),            // Alisa RestrictionRelease: count its 8 zero-cost Fireballs as this turn's damage (lethal checks see it)
        ["gen_burst_hand"] = (0.5, 0, 2),       // cost per quality of the other hand cards it exhausts
        ["ignite_pick"] = (1.0, 0, 1),          // 點火：選倒數最小的燃燒牌
        ["sus_rule"] = (1.0, 0, 2),             // Ema 等：嫌疑超過門檻後每回合 Bad End 傷害的代價
        ["choose_play"] = (1.0, 0, 1),          // combat choose-a-card screens (skills): pick by play value in the current situation
        ["w_skill_card"] = (0.0, 0, 8),         // 給予技能按鈕的能力牌（首回合價值，隨回合遞減）
        ["use_skills"] = (1.0, 0, 1),           // 角色技能按鈕（Ema／Coco／Sherry／Hanna）冷卻好就發動
        ["spaceout_evoke"] = (0, 0, 2),         // Noah: while SpaceOut is on, penalize evoking paint orbs (losing colors; never break a full 8-color set)
        ["noah_orbs"] = (0, 0, 1),             // Noah: the turn plan knows the orbs: Blue block at turn end, overflow / ColorBlast evokes, one blood orb per payoff card
        ["noah_endkill"] = (0, 0, 1),          // Noah: Red / Orange / Green orbs that finish an enemy at turn end stop its attack (needs noah_orbs)
        ["noah_seq"] = (0, 0, 1),              // Noah: free Majoka skills before attacks; ColorMix before / after the cards that change the colors, by its expected damage; full queue with Yellow / White in front: channel first (needs noah_orbs)
        ["noah_liquid"] = (0, 0, 1),           // Noah: LiquidManipulationPower absorbs unblocked damage at 0.3 of the HP cost
        ["noah_select"] = (0, 0, 1),           // Noah: Hyakuren picks PiercingBlood / SuperNova by the damage with the current blood orb and enemies
        ["noah_trial"] = (0, 0, 1),            // Noah: RawTellOwk fights use the Ema trial / evidence rules (needs ema_evidence / ema_trial / ema_guiltq)
        ["noah_elec"] = (0, 0, 1),             // Noah: Electrocution hits random enemies: its damage is shared, not dealt to each
        ["noah_wlm"] = (0, 0, 3),              // Noah: WitchLanguageMastery: enemies lose the damage I am dealt -> value from the attacks to come
        ["noah_conflict"] = (1.0, 0, 2),       // Noah: SpaceOut (8-color win) conflicts with Zuma (RBY only, triple clears) and blood-art orbs
        ["zuma_gap"] = (1.0, 0, 1),             // Noah: choose PaletteGap insert gap by expected Zuma chain (else always last)
        ["w_zuma"] = (1.0, 0, 3),               // Noah: weight of Zuma chain value
        ["dark_sight"] = (1.0, 0, 1),           // Nanoka DarkSight: no attack damage this turn (played last)
        ["guard_rule"] = (1.0, 0, 1),           // Nanoka Ribbon guard absorbs unblocked damage and grants majoka
        ["nano_bullet"] = (0, 0, 1),         // Nanoka: a planned set cannot spend more bullets than MagicalGun holds
        ["nano_acc"] = (0, 0, 1),            // Nanoka: Accurate boosts only the next gun attack (not every gun of the set); it is kept when no gun is played
        ["nano_acc_carry"] = (0.6, 0, 1),    //   share of the Accurate left at turn end that still pays off later
        ["nano_escape"] = (0, 0, 1.5),       // Nanoka EscapeRoute: Block comes next turn -> none now, worth the next enemy attack it stops
        ["nano_hallu"] = (0, 0, 1),          // Nanoka HallucinationMagic selection: best card for now first, then a payable hand for next turn
        ["nano_hallu_val"] = (0, 0, 3),      // Nanoka HallucinationMagic play value
        ["nano_vars"] = (0, 0, 1),           // Nanoka: Snipe extra damage counted twice, BouncingShot also hits the others, BestInfoMagic does nothing, Cooking per status
        ["nano_elec"] = (0, 0, 1),           // Nanoka: Electrocution hits random enemies, not all of them
        ["nano_supp"] = (0, 0, 1.5),         // Nanoka: SurppressiveShooting hits three times and stuns (the attack it stops counts as Block)
        ["maxhp_rule"] = (0, 0, 3),          // BalancedNutrition: value of 1 permanent Max HP
        ["nano_wlm"] = (0, 0, 3),            // Nanoka: WitchLanguageMastery returns every hit taken (blocked too) to all enemies
        ["nano_seq"] = (0, 0, 1),            // Nanoka: 0-cost Majoka skills (Trauma) before the attacks they raise
        ["nano_safe"] = (0, 0, 1.5),         // Nanoka: a turn without any unblocked damage heals / revives the guard: value of 1 guard HP relative to 1 own HP
        ["nano_suicide"] = (0, 0, 1),        // Nanoka: Suicide under WardenCommand hits us once per repeat -> skip when that is lethal
        ["nano_guard"] = (0, 0, 1),          // Nanoka: last-stand potions count the guard's HP as part of ours
        ["guard_cost"] = (0.3, 0, 1),           // cost of 1 guard HP relative to 1 player HP
        ["energy_need"] = (1.0, 0, 1),          // energy-gain cards valued only when the turn plan needs the energy
        ["coco_spire"] = (0, 0, 3),             // SlayTheSpireIi: value of keeping only the best cards for the rest of the fight, and which ones (SpireKeep)
        ["coco_spire_safe"] = (0, 0, 1),        //   ...without a loop: only when the damage that gets through is at most this share of the HP
        ["coco_spire_strict"] = (0, 0, 1),      //   ...loop only with PunkCatTop and a Block card among the kept ones, and when at most this share of the HP gets through this turn
        ["coco_loop_spire"] = (0, 0, 30),      //   ...value when the kept cards form a closed loop (LoopEngine); above 1 it is played for that only
        ["coco_spire_cost"] = (0.5, 0, 3),      //   ...price per energy when choosing the kept cards
        ["enchant_keep"] = (0, 0, 1),           // removal / hand-over order counts the enchantment (RelicRules.EnchantWorth)
        ["enchant_play"] = (0, 0, 1),           // turn plan counts Replay, draw, energy, Block, Weak and HP loss of the enchantment
        ["enchant_fit"] = (1.0, 0, 1),          // enchant target chosen by enchantment type (SelectIntent.EnchantFit)
        ["mp_self_target"] = (1, 0, 1),         // party: a card for "a player" (GuiltQuestion, QuickHeal, Instigate, ...) names its owner; the game refuses it without a target (alone it picks the owner by itself)
        ["mp_elite_mult"] = (0, 0, 5),          // party: at most this for pp_elite_mult (a teammate makes elites cheaper): two batches, 2730 runs +0.8+-0.3
        ["suture_empty"] = (1, 0, 1),           // EmergencySuture without a status card does nothing
        ["mp_ema_kill"] = (0, 0, 1),            // party (PartyRules.cs): Ema acts last and the others leave her the kills she can make this turn (her relic counts them)
        ["mp_ema_margin"] = (1.15, 0.8, 2),     //   ...her damage must beat the enemy's HP by this factor
        ["mp_team"] = (0, 0, 2),                // party (PartyRules.TeamValue): what a card does for the teammates counts, the right one is chosen, harmful gifts are held back; who gives energy, cards or Strength acts first. Weight
        ["mp_mahou"] = (0, 0, 1),               // party: mahou_stall for Hiro also with teammates (they leave the last weak enemy alive): Majoka 100 once puts DeathLoop into the deck for the rest of the run
        ["mp_mahou_cost"] = (0.25, 0, 1),       //   ...share of max HP a teammate may lose for it
        ["mp_ff_wait"] = (0, 0, 1),             // party: a player whose attacks also hit the teammates waits until they have played their block (12/28: worse, -0.6+-0.4: off)
        ["mp_ff_inh"] = (0, 0, 2),              // party: Inhibition / GrandHeal / PrisonForTwo are worth the friendly fire they stop; Inhibition is kept while there is none (with mp_ff and mp_ff_self: +0.71+-0.23 in 4680 runs: on)
        ["mp_judge"] = (0, 0, 1),               // party: JudgeJogasakiNoah / BadDraw (Majoka 100 for Noah) and TraumaReveal are valued by the damage the Majoka adds (with mp_resume -0.05+-0.24 in 4680 runs: off)
        ["mp_resume"] = (0, 0, 1),              // party: a player who had finished plays on when a teammate gives energy or cards
        ["mp_loop_pilot"] = (0, 0, 1),          // party: LoopPilot also with teammates (-0.06+-0.06: off)
        ["mp_heal"] = (0, 0, 1),                // party: hiro8_heal also with teammates - they do not kill the last enemy (PartyRules.cs) and must be able to take or block its hits meanwhile
        ["mp_heal_mate"] = (0.4, 0, 1),         //   ...every teammate keeps at least this share of max HP
        ["mp_heal_full"] = (0, 0, 1),           //   ...a teammate who waits spends the whole turn on block (they may not attack anyway), not only the usual share
        ["mp_heal_cost"] = (0.7, 0, 2),         //   ...their HP lost counts against the HP Hiro gains with this weight
        ["pick_run_mp"] = (0.0, 0, 1),          // use the measured values in a party too: pick_run_values_mp.json where it has the character, else the single-player table
        ["pick_run_values"] = (0.0, 0, 1),      // rewards / shop: measured run-score value of taking the card (pick_run_values.json) in place of the text / nudge value; weight
        ["pick_run_scale"] = (5.0, 1, 20),      // points of run score per 1.0 pick value (relic_pv uses 5 too)
        ["pick_run_dyn"] = (1.0, 0, 3),         // weight of the deck-dependent part of the old value (old value now - its usual value in this act)
        ["pick_run_skip"] = (0.0, -10, 10),     // extra points a card must be worth before it is taken
        ["late_pick_w"] = (0.0, 0, 3),          // late-game pick bonus weight (late_values.json)
        ["w_syn_pick"] = (0.0, 0, 3),           // learned pair synergy (synergy.json from leave-one-out decks); only affects which card, not whether to take one
        ["x_per_energy"] = (1.0, 0, 1),         // X-cost cards: effect scales with energy left when played; never play at 0 energy
        ["thorns_block"] = (1.0, 0, 2),         // thorns: block cards gain value for absorbing thorns from attacks still in hand
        ["loop_replay"] = (0, 0, 1),            // a card that was played and drawn again this turn may be played again (LoopGuard)
        ["loop_guard"] = (0, 0, 1),             // stop a card loop that changes nothing and play the rest of the hand (LoopGuard)
        ["loop_wv"] = (0, 0, 1),                // Majoka toward WorldVanquisher's 250 and Regen count as progress of a loop; end the turn once 250 is reached
        ["loop_cap"] = (100, 40, 300),          // play limit per turn with loop_guard on (40 without)
        ["loop_from"] = (20, 10, 60),           // plays of a turn before loop_guard looks for a stall
        ["hiro_loop"] = (0, 0, 1),              // Hiro: Flux + strikes of different stances are free and draw: Flux first, alternate the stances (LoopRules)
        ["hiro_loop_n"] = (4, 1, 20),           //   ...Flux first when the deck has at most this many circulating cards per stance strike
        ["hiro_loop_hp"] = (0.4, 0, 1),         //   ...and the turn costs at most this share of HP if the loop does not start at once
        ["loop_engine_d"] = (0, 0, 2),            // 2 = also paid draw cards before the free ones; any character: 0-cost draw cards in a deck that fits the hand - draw it all, then payoffs only while the next draw fetches everything back (LoopRules)
        ["loop_engine_n"] = (11, 5, 20),        //   ...at most this many circulating cards
        ["loop_hold"] = (0, 0, 1),              // a 0-cost draw card waits while the piles hold nothing playable (LoopGuard.Hold)
        ["loop_again"] = (0, 0, 1),             // cards set aside by loop_guard come back once the rest of the hand made progress
        ["loop_engine"] = (0, 0, 1),            // LoopEngine: when the cycle draws and pays for itself, play its draw / energy cards before the plan (Hanna, Ema, Coco)
        ["loop_pay"] = (1, 0, 5),               //   ...payoff cards kept in the cycle: surplus draw of the engine minus this (at least 1)
        ["ema_loop_magic"] = (0, 0, 1),         // do not cast MagicToKillTheWitch (turns the deck into Die / exhausts it) while WorldVanquisher wins sooner
        ["hanna_meal"] = (0, 0, 1),             // MealWithReward / Suspicion first in the turn when the hand has room (LoopEngine)
        ["loop_dead"] = (6, 0, 12),             //   ...cards outside the engine that may sit in the hand
        ["loop_res"] = (0, 0, 1),               // Live Stream and Hiding stacks (Coco) count as progress of a loop
        ["loop_pilot"] = (0, 0, 1),             // LoopPilot: play out the turn on a card model; follow the loop when this share of the playouts wins the fight this turn (0 = off)
        ["loop_pilot_keep"] = (0.15, 0, 1),     //   ...share that keeps it going once started this turn
        ["loop_pilot_part"] = (0, 0, 1),        //   ...or when the playouts take this share of all enemy HP this turn and we live (0 = off)
        ["loop_pilot_min"] = (6, 0, 40),        //   ...only when the playouts are at least this long: a short kill is left to the normal plan
        ["loop_pilot_n"] = (24, 4, 200),        //   ...playouts per first card
        ["loop_pilot_cap"] = (160, 20, 300),     //   ...plays per playout
        ["loop_thin"] = (0, 0, 2),              // a deck with a loop engine: exhaust junk only, free draws first, no forced exhaust without junk (LoopThin)
        ["loop_gap"] = (10, -10, 99),           //   ...only when at most this many junk cards are too many for the loop to start (LoopThin.Gap; 99 = always)
        ["loop_first"] = (0, 0, 1),             //   ...free draws and thinning before the cards that cost energy (needs loop_thin)
        ["loop_keep"] = (0, 0, 1),              //   ...Leia EgoSearch: keep 1 energy and EnergySword for the turn the hits kill; stop EgoSearch at x3.4 Majoka
        ["loop_mix"] = (0, 0, 1),               // a running loop: play a payoff card (attack, Majoka) between the engine cards; Urusai waits for the Kotodama of the loop
        ["loop_mix_hand"] = (6, 2, 11),         //   ...while the hand has this many cards (each payoff without a draw shrinks it)
        ["loop_mul"] = (0.1, 0, 1),             // Majoka damage multiplier gained over 10 plays that still counts as progress
        ["loop_build"] = (0, 0, 3),             // card pick / shop / upgrade: loop pieces (0-cost draw, energy + draw, WorldVanquisher) gain as the circulating deck gets small and pieces add up
        ["hiro_loop_pick"] = (0, 0, 2),         // Hiro: Flux + strikes of two or more stances (each stance change pays 1 energy = free strikes that draw): pick, shop, upgrade, removal
        ["loop_parts"] = (0, 0, 2),             // card pick / shop / upgrade: parts of the character's small-deck engine (LoopParts)
        ["loop_circ"] = (20, 8, 40),            //   ...no bonus above this many circulating cards
        ["deck_pen_act2"] = (0, 0, 0.3),        // extra deck_size_penalty from act 2 on (the first act needs the cards)
        ["deck_pen_act3"] = (0, 0, 0.3),        //   ...from act 3 on
        ["circ_size"] = (0, 0, 1),              // pick threshold counts circulating cards only (powers, Exhaust, Ethereal leave the cycle)
        ["thin_cantrip"] = (1.0, 0, 1),         // pick threshold ignores 0-cost draw cards (cantrips)
        // 地圖與房間

        ["rest_heal_below"] = (0.5, 0.1, 0.95), // HP 比例低於此值休息，否則升級
        ["rest_loss_k"] = (0.0, 0, 3),          // 休息預估：本幕普通戰平均損失 × 前方戰鬥數 × k；0 關
        ["rest_margin"] = (0.3, 0, 0.9),        // 預估抵達下一個營火／Boss 時 HP 比例低於此值就休息
        ["rest_loss_replace"] = (0.0, 0, 1),    // 1：預估取代固定門檻（非 Boss 前）
        ["rest_heal_act_step"] = (0.0, -0.3, 0.3), // 每往後一幕休息門檻加減（第一幕 0、第二幕 1×、第三幕 2×）

        ["elite_hp_min"] = (0.65, 0.2, 1.0),    // HP 比例 ≥ 此值才走菁英
        ["w_elite"] = (1.5, -2, 4),
        ["w_monster"] = (1.0, -2, 4),
        ["w_unknown"] = (1.2, -2, 4),
        ["w_rest"] = (2.0, -2, 6),              // 乘丁E(1 - HP 比侁E
        ["w_shop"] = (1.0, -2, 4),              // 金幣 ≥ 100 時

        ["w_treasure"] = (2.0, -2, 4),
        // 整幕路線規劃（--path-plan）：價值單位約等於「一次卡牌獎勵」

        ["pp_monster_loss"] = (0.12, 0.02, 0.4), // 普通戰預估損失 HP 比例（先驗，之後以本局實測更新）

        ["pp_elite_mult"] = (2.5, 1, 5),          // 菁英損失 = 普通戰 × 此值
        ["pp_elite_min"] = (0.0, 0, 0.6),         // 菁英預估損失下限（HP 比例），--elite-min 時用 0.35
        ["pp_elite_death_pen"] = (30.0, 0, 100),   // 15 in policy.json (12/22, alt acts, 13 chars x60 x6 seeds 97000-102000: +0.63+-0.30, all seeds +, wins 1406->1469; a map-specific, more cautious elite table was -0.41)
        ["ev_fight_char_w"] = (3.0, 0, 10),       // 會開戰的事件選項：依本角色典型普通戰損失扣分（0 關閉）

        ["pp_char_prior"] = (0.0, 0, 1),          // A10 驗證 −3.50±0.87，預設關。路線規劃的普通戰損失先驗改用本角色典型值（elite_risk 第三欄；0 = 全角色 pp_monster_loss）

        ["w_glow"] = (1.0, 0, 4),                 // 卡牌發金光（加成條件成立）時的出牌加分（0 關閉）

        ["w_puppet_enabler"] = (1.0, 0, 4),       // Hanna：手上人偶的前置人偶先打的加分（0 關閉）

        ["w_puppet_future"] = (0.4, 0, 2),        // Hanna：受益人偶在抽牌堆／棄牌堆時，前置人偶的未來連動加分（0 關閉）

        ["anan_retrieve"] = (1.0, 0, 1),         // Hanna：從消耗堆取牌時，敵人要攻擊就優先取回 Anan 人偶（0 關閉）

        ["potion_pre_use"] = (1.0, 0, 1),         // 欄位已滿時，打出會產生藥水的牌之前先用掉一瓶（0 關閉）

        ["select_choose_screen"] = (1.0, 0, 1),  // select_play_value 時也套用到「從生成選項選一張」（FromChooseACardScreen）

        ["potion_heal_below"] = (0.5, 0, 1),      // potion_smart：血量低於此比例才用回血藥水（或戰鬥尾聲）

        ["potion_block_leak"] = (0.3, 0, 1),      // potion_smart：漏傷 ≥ 藥水格擋 × 此值才用格擋藥水
        ["potion_hallway"] = (0.0, 0, 1),        // potion_smart 時普通戰也依戰況用藥（0 = 普通戰只在欄位滿／瀕死時用）

        // potion study 12/24 (study/_Pot)
        ["pot_offer"] = (0, 0, 2),            // Attack and Power Potion (2 = also Skill and Colorless Potion, measured no better than the old score): choose by the turn plan with the offered card at 0 cost
        ["pot_offer_q"] = (0.5, 0, 3),        //   ...weight of the card's worth on the later turns of the fight
        ["pot_offer_sim"] = (0, 0, 20),       //   ...a card that can be played: + this x (simulated quality - 1) (measured strength over a whole fight)
        ["pot_fix"] = (0, 0, 1),              // potion effects as their code defines them (Fortifier x3, Regen, Ambergris 50%, Shackling, Liquid Memories, Fruit Juice, Entropic Brew ...)
        ["pot_late"] = (0, 0, 1),             // big fights: potions that had no effect on turn 1 (or were gained later) are drunk on the first turn they work
        ["pot_hold_skill"] = (0, 0, 40),      // Skill Potion: wait until this much damage gets past the hand's block (or pot_hold_turn)
        ["pot_hold_speed"] = (0, 0, 40),      // Speed Potion: only when its Dexterity stops at least this much damage this turn
        ["pot_hold_flex"] = (0, 0, 40),       // Flex: only when the payable attack hits give at least this much damage
        ["pot_hold_energy"] = (0, 0, 5),      // energy potions: only when the hand costs at least this much more than the energy (or pot_hold_turn)
        ["pot_hold_buffer"] = (0, 0, 60),     // Lucky Tonic: wait for a leak of this size (or pot_hold_turn)
        ["pot_hold_giant"] = (0, 0, 60),      // Gigantification: wait for a payable attack of this damage (or pot_hold_turn)
        ["pot_hold_dup"] = (0, 0, 60),        // Duplicator: wait for a hand with a card this strong (damage + block + 3 x cost) or pot_hold_turn (measured worse than turn 1: leave 0)
        ["pot_hold_attack"] = (0, 0, 60),     // Attack Potion: wait until this much damage on top of the hand kills an enemy (or pot_hold_turn)
        ["pot_draw"] = (0, 0, 1),             // hand-refill potions (Swift, Gambler's Brew, Snecko Oil, Bottled Potential, Glowwater): not on top of a full hand the energy cannot pay for;
                                              //   drunk when the energy pays for the whole hand, or after the cards with energy left (DrawPotionNow)
        ["pot_hold_turn"] = (4, 1, 20),       //   ...from this turn on the held Skill / energy / Buffer potion is drunk anyway
        ["pot_first"] = (0, 0, 2),            // Gigantification active: the strongest attack of the plan is played first (2 = also Duplicator: strongest card)
        ["pot_values"] = (0, 0, 5),           // measured potion values per character (potion_values.json) instead of the rarity rule; the number is a multiplier
        ["potion_smart"] = (1.0, 0, 1),          // 依戰況逐瓶判斷用藥（0 = 舊規則：大戰第一回合／危險時全用）

        ["select_play_value"] = (0.0, 0, 1),     // 戰鬥中一般選牌依打出價值排序、可多選時選到上限（0 = 舊行為：只看品質、只選 1 張）

        ["vuln_rule"] = (0.0, 0, 1),             // 易傷先打並讓同組攻擊 ×1.5；A10 驗證 −0.28±0.49 → 預設關

        ["reduce_save"] = (0, 0, 2),             // one-shot (Exhaust) temp Strength loss: subtract this x its best use on the next turns (Dissolve)
        ["reduce_save_turns"] = (3, 1, 6),       // reduce_save look-ahead (enemy turns)
        ["w_reduce_block"] = (1.0, 0, 2),        // 對敵減傷（暫時減力量、虛弱）換算成本回合格擋的倍率（0 關閉）

        ["select_intent"] = (1.0, 0, 1),        // 戰鬥選牌依用途：消耗／捨棄選最差、升級選收益最高（0 = 一律選最好）

        ["ringing_rule"] = (1.0, 0, 1),          // Ringing（只能打 1 張）時只評估單張出牌（0 關閉）

        ["pp_boss_death_pen"] = (0.0, 0, 100),    // 規劃路線時的 Boss 死亡風險懲罰（0 關閉）

        ["pp_boss_death_base"] = (0.35, 0, 1),    // 本幕沒打菁英時的 Boss 死亡率（final2_a10 實測約 0.34）

        ["pp_boss_elite_decay"] = (0.5, 0, 1),    // 每打一場菁英，Boss 死亡率乘上此值
        ["w_boss_prep"] = (0.5, 0, 3),
        ["w_boss_fit"] = (0, 0, 5),               // data-driven fit to this act's boss (boss_fit.json: card's win delta on the boss minus its average)           // Boss 備戰選卡加分上限（EncounterRules.BossPick）

        ["w_archetype"] = (0.6, 0, 3),           // 體系選卡加分上限（Archetype.Bonus 0..1 × 此值）

        ["ev_fight_hp_min"] = (0.7, 0, 1),        // 事件戰鬥選項：HP 比例低於此值不打
        ["ev_fight_death_max"] = (0.08, 0, 1),    // 事件戰鬥選項：本角色本幕實測菁英死亡率高於此值不打

        ["pp_unknown_fight"] = (0.3, 0, 1),       // 問號房變成戰鬥的比例

        ["pp_v_card"] = (1.0, 0, 3),
        ["pp_v_relic"] = (3.0, 0, 8),
        ["pp_v_unknown"] = (1.0, 0, 3),
        ["pp_v_upgrade"] = (1.2, 0, 3),
        ["pp_v_gold"] = (0.012, 0, 0.05),         // 商店：每枚金幣的價值
        ["pp_w_hp_end"] = (8.0, 0, 20),           // 抵達 Boss 時 HP 比例的權重
        ["pp_danger"] = (0.25, 0, 0.6),           // 進戰鬥前 HP 比例低於此值即視為高風險
        ["pp_danger_pen"] = (6.0, 0, 20),
        ["shop_remove_value"] = (1.2, 0, 3),    // 商店移除基礎卡的價值
        ["shop_relic_value"] = (1.0, 0, 3),
        ["event_card_aware"] = (1.0, 0, 1),
        ["event_rules"] = (1.0, 0, 1),
        ["ev_fight_model"] = (0.0, 0, 3),       // 事件戰（燈籠鑰匙騎士、拳擊賽）預估損失倍率；0 關
        ["ev_fight_margin"] = (0.3, 0, 0.9),
        ["relic_pv"] = (0, 0, 3),              // shop / relic choice: measured points per character and act (relic_char_values.json), 5 points = 1.0; weight
        ["relic_act"] = (0, 0, 1),             // relic_pv also scaled by what is left of the run (act 2 x0.79, act 3 x0.40); cards and removal are not
        ["relic_cost"] = (0, 0, 2),            // shop: relics also pay shop_gold_value per gold (x this weight) while a later shop is left, like cards do
        ["relic_anc"] = (0, 0, 1),             // ancient events: pick by the measured per-character relic value (relic_char_values.json)
        ["pael_wing"] = (0, 0, 2),             // PaelsWing: sacrifice card rewards whose best card is not this much above the pick threshold (the bot never used the relic)
        ["rest_tent"] = (0, 0, 1),             // simulator: with MiniatureTent take every rest site option, as the in-game autopilot does
        ["relic_member"] = (0, 0, 1),          // shop: MembershipCard is planned and bought first, the rest at half price
        ["relic_char"] = (0, 0, 1),            // use per-character learned relic values ("Character|Relic") when present
        ["mp_sacrifice"] = (0, 0, 1),          // multiplayer: DyingMessage only when lethal is coming anyway; ScapeGoat valued by intercepted damage
        ["mp_ff"] = (0, 0, 1),                 // multiplayer: teammates' expected Murderous Impulse friendly fire counts as incoming damage
        ["mp_ff_self"] = (0, 0, 2),            // multiplayer: our own attacks' friendly fire on teammates counts as HP lost (x this)
        ["mp_cover_strict"] = (0, 0, 1),       // multiplayer: ScapeGoat/LeiaProtect only when the covered ally would die or is much lower
        ["mp_ally_block"] = (0, 0, 1),         // multiplayer: block given to an ally is valued against that ally's unblocked damage, not ours
        ["mp_heartburn"] = (0, 0, 1),          // multiplayer: LetHeartBurn only when doomed or its Burn covers most enemy HP
        ["mp_mend"] = (0, 0, 1),             // multiplayer rest site: MEND a teammate still low after their own rest
        ["mp_mend_below"] = (0.5, 0.2, 0.9),
        ["enc_sand3"] = (4, 0, 100),          // The Insatiable: value of FranticEscape when own Sandpit is 3
        ["enc_sand4"] = (0.5, 0, 100),        // ... when own Sandpit is 4
        ["enc_gh_frantic"] = (0, 0, 100),     // The Insatiable: GrandHeal cost per FranticEscape it would exhaust
        ["enc_smog_hand"] = (0, 0, 1),        // Living Fog: a skill's Smog cost counts only playable skills in hand (0 = all piles)
        ["enc_sand_race_s4"] = (1, 0, 3),     //   ...multiplier at Sandpit 4+ (0: race only once Sandpit <= 3)
        ["enc_sand_race"] = (0, 0, 50),       // The Insatiable: extra FranticEscape value when the boss will outlast own Sandpit at the current damage rate
        ["sloth_rule"] = (0, 0, 1),           // Sloth (Knowledge Demon): only plan as many cards as the turn still allows
        ["doom_rule"] = (0, 0, 1),            // Doom on players: lethal HP = HP - Doom; skip AllyDoom cards that would doom a player
        ["enc_enrage_mult"] = (1, 0, 3),      // Enrage skill penalty scale
        ["mp_enrage"] = (0, 0, 1),            // Enrage (Test Subject): skill penalty x living players (the boss hits everyone)
        ["leader_end"] = (0, 0, 1),           // killing the last primary enemy also kills its minions (engine) -> combat ends in the kill math
        ["fop_order"] = (0, 0, 1),            // FutureOfPotions without Meruru: only play it after the block cards (no penalty)
        ["potion_recheck"] = (0, 0, 1),       // judge the potions again after every card played (not only before the cards)
        ["confident_skip"] = (0, 0, 3),      // last 4 fights cost < confident_loss HP each: raise the pick threshold by this (free cantrips exempt)
        ["confident_loss"] = (0.05, 0, 1),
        ["confident_thin"] = (0, 0, 1),       // ... also exempt small-deck cards (draw, exhaust others, cost <= 1 powers / exhaust cards)
        ["meruru_select"] = (0, 0, 2),       // Meruru PotionSelect: choose block / strength / heal by the situation and pairs to craft
        ["heal_cap"] = (0, 0, 1),             // card Heal value capped by the HP missing (all players: the most missing)
        ["hand_hits_first"] = (0, 0, 1),      // DeathPendulum-like attacks (hits = Skills in hand) are played before those Skills
        ["pot_seq"] = (0, 0, 1),              // potions one at a time (craft and judge again after each); non-heals first so Catalyst procs feed the heals
        ["meruru_v2"] = (0, 0, 1),            // Meruru (replay of user fights 12/11): craft Flex first, keep Catalyst for crafting, PotionSelect leans Strength in big fights
        ["meruru_pot_free"] = (0, 0, 2),      // Meruru: use potions by value in normal fights too; drink heals that fit
        ["meruru_stall"] = (0, 0, 1),         // Meruru with a potion engine: keep the last harmless enemy alive and heal up (user play 12/12)
        ["stall_margin"] = (3, 0, 30),        // ... stall only while HP is more than this below max
        ["stall_max_in"] = (12, 0, 60),       // ... and the enemy's attack this turn is at most this
        ["stall_turns"] = (8, 1, 30),         // ... for at most this many turns
        ["stall_turns_ne"] = (2, 1, 30),      // ... meruru_stall 2 without an engine: at most this many turns
        ["ps_drink_now"] = (0, 0, 1),         // Meruru hallway: drink lesser/normal Block potions to cover any attack, overshoot ok
        ["ps_future"] = (0, 0, 10),          // Meruru PotionSelect: flat extra value for potions kept / Catalyst rolls
        ["cat_delay"] = (0, 0, 1),           // Meruru: hold the last hallway kill one turn so PotionSelect + Catalyst heal fits (see CatDelay)
        ["cat_delay_min"] = (12, 0, 40),      // ... HP missing at least this
        ["ps_free_heal"] = (0, 0, 1),        // Meruru PotionSelect: hallway turn with nothing getting through -> PainKillers
        ["ps_free_heal_min"] = (6, 0, 30),    // ... when at least this much HP is missing
        ["meruru_hall_block"] = (0, 0, 1),    // Meruru: block potions drunk in hallway fights when hits leak (not only in danger)
        ["suck_full"] = (0, 0, 1),            // vs Suck: block potions for any leak (no leak threshold / split)
        ["suck_growth"] = (0, 0, 2),         // Fossil Stalker Suck counted as Strength growth per turn (w_growth: kill it sooner)
        ["ps_heal_end"] = (0, 0, 2),         // Meruru: PotionSelect on the fight's last turn = heals (12 with a Catalyst)
        ["ps_heal_cat"] = (0, 0, 2),         // Meruru hallway + Catalyst: PotionSelect heals when its heal beats this x the block it saves
        ["ps_heal_cat_min"] = (8, 0, 12),    // ps_heal_cat: least missing HP
        ["mp_pot_share"] = (0, 0, 2),        // (2 = every character) Meruru multiplayer: Strength potions to the teammate who attacks most; spare heals to teammates
        ["eruption_hold"] = (0, 0, 1),      // keep Block potions (up to the eruption's damage) for Waterfall Giant's Steam Eruption
        ["ravenous_rule"] = (0, 0, 1),      // a planned kill stuns the other Ravenous enemies (Corpse Slugs): their hits do not count
        ["ps_heal_cat_turns"] = (0, 0, 4),   // ps_heal_cat: only with at most this many turns left (estimated; 0 = any)
        ["meruru_hall_use"] = (0, 0, 1),     // with meruru_hall_block: also Flex / PainKiller families in hallway fights
        ["ps_room"] = (0, 0, 1),             // Meruru: free Repeat (<=2) slots before PotionSelect, not only when the rack is full
        ["ps_craft"] = (0, 0, 1),             // ps_as_block counts PotionSelect's Block pair as crafted (12, 24 with a Catalyst)
        ["craft_split"] = (0, 0, 1),         // Meruru: lesser Block pair not crafted while the hit now is small (drink one 5, keep one)
        ["craft_split_need"] = (7, 1, 12),    // "small": unblocked damage now <= this
        ["ps_store"] = (0, 0, 2),            // PotionSelect on a turn without hits: worth its stored block potions
        ["potion_judge"] = (0, 0, 1),        // danger / last stand: drink by HP saved this turn, only as many as needed (not all)
        ["keep_catalyst"] = (0, 0, 1),       // never drink a Catalyst while holding the cauldron (crafting part)
        ["firewood_rule"] = (0, 0, 3),       // Meruru AddFirewood valued by the Catalyst chance it adds this fight (not deck quality)
        ["w_catalyst"] = (0.8, 0, 5),         //   ...value of one Catalyst (normal -> greater potion)
        ["mahou_stall"] = (0, 0, 1),         // keep a weak last enemy alive to reach Majoka 100 while the deck has no Mahou card
        ["mahou_stall_turns"] = (6, 1, 20),   //   ...only when the deck's Majoka gets there within this many turns
        ["mahou_stall_hp"] = (12, 0, 60),     //   ...give up after losing this much HP while stalling
        ["hiro2_stall_dmg"] = (0, 0, 1),     //   ...Hiro: while stalling, attacks that surely leave the enemy alive are still played with spare energy
        ["mahou_chase"] = (0, 0, 10),        // in combat: value of Majoka toward 100 while the deck has no Mahou card (x share of 100)
        ["mahou_chase_pick"] = (0, 0, 3),     // card pick: per 20 Majoka a card gives, while the deck has no Mahou card
        ["ps_as_block"] = (0, 0, 2),         // Meruru PotionSelect counted as block in the turn plan while hits get through (needs potion_recheck)
        ["select_heal_any"] = (0, 0, 1),      //   ...also without a potion engine in the deck
        ["meruru_heal_end"] = (0, 0, 1),      // Meruru, hallway, no engine: drink heals as the fight is being won
        ["select_heal"] = (0, 0, 5),        // Meruru PotionSelect: heal option bonus at 20+ missing HP (scaled below)
        ["meruru_make_room"] = (0, 0, 1),    // Meruru engine: drink loose potions so the engine's next potions fit
        ["engine_first"] = (0, 0, 3),        // pick bonus: first potion engine power (PotionFactory / AutomatedPotionMix)
        ["engine_dup"] = (0, 0, 3),           // pick penalty per engine power already in the deck (max 2)
        ["meruru_heal_hold"] = (0, 0, 1),     // Meruru, no engine, cauldron: keep normal heals for a Catalyst upgrade / fight end / danger
        ["heal_hold_unmet"] = (0.2, 0, 1),    //   ...unless unblocked damage this turn >= this share of HP
        ["meruru_heal_any"] = (0, 0, 1),      // Meruru with a potion engine: drink heal potions whenever HP is missing (keep slots open)
        ["skittish_rule"] = (0, 0, 1),        // Phantasmal Gardener Skittish: later attack cards in the turn meet its Block
        ["suck_rule"] = (0, 0, 3),            // Fossil Stalker Suck: unblocked hits give it Strength -> cost of letting damage through
        ["meruru_mp"] = (0, 0, 1),            // also apply meruru_select / meruru_v2 / meruru_pot_free / pot_seq in multiplayer (MP A/B 12/11: wins 16->12, kept solo-only)
        ["loop_stall"] = (0, 0, 1),          // Hiro DeathLoop: keep one weak attacker alive, take the lethal hit, revive near full HP
        ["loop_gain"] = (0.3, 0, 1),         //   ...only when the revive heal beats current HP by this x max HP
        ["loop_kill"] = (3, 1, 10),          //   ...and that enemy dies within this many turns of our damage afterwards
        ["loop_turns"] = (5, 1, 20),         //   ...at most this many turns of stalling
        ["atk_keep"] = (0, 0, 0.6),          // removal: a basic Strike is not a priority removal if attacks would drop below this share of the deck
        ["atk_pick"] = (0, 0, 3),            // card pick: Attack bonus atk_pick * (atk_target - attack share) / atk_target when the deck is short of attacks
        ["atk_target"] = (0.35, 0.1, 0.7),
        ["hiro_remove"] = (0, 0, 2),         // Hiro removal order: 1 = Trauma / Intimidate before Strike, 2 = also EmaNikaidoHiro (no early damage)
        ["majoka_req_fix"] = (0, 0, 1),      // card vars read by meaning (var_audit.py): requirement / cost / set-to / exhaust count are not gains
        ["wv_chase"] = (0, 0, 20),           // WorldVanquisher in a pile: Majoka step = this x share of the need (fight won at 250)
        ["wv_stall"] = (0, 0, 1),            //   keep the last weak enemy alive while Majoka reaches the need
        ["wv_turns"] = (8, 1, 30),           //   ...when the deck gets there within this many turns
        ["wv_boss"] = (0, 0, 1),             //   ...also in boss fights
        ["wv_pick"] = (0, 0, 3),             //   pick WorldVanquisher with Majoka sources in the deck, Majoka sources once it is in
        ["loop_majoka"] = (0, 0, 2),         //   ...value Majoka played while stalling as revive heal; count hand Majoka in the heal
        ["loop_die"] = (2, 0.5, 5),         //   ...only when HP + block + dog HP <= this x incoming damage (dies soon)
        ["loop_boss"] = (0, 0, 1),          //   ...also in boss fights
        ["dog_rule"] = (0, 0, 2),            // Hiro Ema dog: guard HP in the plan, dog cards deal dog HP, summon = lasting value
        ["dog_pick"] = (0, 0, 3),            //   pick bonus: dog cards per 10 deck summon (starter: 10), summon cards once dog cards are in
        ["dog_noammo"] = (0, 0, 1),         //   also use the dog model when the deck has no dog cards (hurt: -4 in the 12/17 test)
        ["dog_cost"] = (0.5, 0, 4),          //   dog HP lost to hits, charged as this x lost damage
        ["mid_nudge"] = (0, 0, 3),          // scale of MidNudge (pick rate vs midscan run value, CI clear of 1.00, 12/17)
        ["weak_nudge"] = (0, 0, 3),         // scale of WeakNudge (Meruru / Miria / Hanna pick rate vs midscan run value, 12/17)
        ["calc_fix3"] = (0, 0, 1),          // 12/18 draw/energy audit: TheFool/Relax next-turn energy, generator Cards not draw, Restlessness only-card
        ["calc_fix2"] = (0, 0, 1),          // 12/18 audit: SixSeven random outcome, Nandato / LivingPage / PunkCatTop scaling
        ["calc_target"] = (0, 0, 1),        // target-dependent damage cards (TheMoon): kill checks / target by each enemy's own damage
        ["upg2_values"] = (0, 0, 1),         // upgrade choice outside combat: gains measured by upgrading one copy in replayed fights (upgrade_values.json) instead of the static score
        ["upg2_remove"] = (0, 0, 1),         // which starter card is removed / handed over first, measured by removing one copy (RelicRules.RemoveOrder); when to remove is unchanged
        ["dream_upg"] = (0, 0, 5),          // Mago: upgrade priority added to DreamInterpretation (upgrade removes the tarot's Exhaust)
        ["mago_combo"] = (0, 0, 3),        // Mago: pick bonus for tarot cards that switch on an "if your deck has X" bonus (pairs / triples)
        ["mago_nudge"] = (0, 0, 3),        // scale of MagoNudge (tarot pick rate vs midscan run value, 12/17)
        ["elec_rule"] = (0, 0, 1),         // Electrocution hits a random enemy each time: every enemy expects its share (characters without their own version)
        // ----- shared cards / relics -----
        ["common_prepare"] = (0, 0, 1),    // Prepare: its Cards = 2 is a discard, not draw -> no draw value, played after everything else
        ["common_alibi"] = (0, 0, 1),      // Alibi REMOVES Suspicion (its SusPower var was charged as a gain)
        ["common_suicide"] = (0, 0, 1),    // WardenCommand repeats Execution cards: Suicide's self damage counts once per repeat (lethal check and cost)
        ["cl_vars"] = (0, 0, 1),           // colorless / event cards: vars read as the card uses them (MadScience type + rider, Maul / RipAndTear 2 hits, Shockwave, "Cards" that is not draw, ...)
        ["cl_unread"] = (0, 0, 3),         // value of effects without a var (Metamorphosis, TheBomb, Apotheosis, HiddenGem, tutors, generated cards)
        ["cl_hold"] = (0, 0, 1),           // not played when nothing comes of it (Restlessness, Impatience, DarkShackles, tutors without a target, TheBomb too late)
        ["cl_power"] = (0, 0, 1),          // Panache, RollingBoulder, Fasten, Automation, Nostalgia, Stratagem, Entropy: computed yield instead of the flat power value
        ["cl_flame"] = (0, 0, 6),          // BrightestFlame: price of its permanent max HP loss (x w_hp_taken x max HP)
        ["cl_set"] = (0, 0, 1),            // effects of the whole set: TheBomb due this turn, Panache counter, Prolong, Entrench, Normality limit, Regret
        ["cl_select"] = (0, 0, 1),         // choices asked by DualWield, Purity, SecretTechnique / Weapon, Wish, SeekerStrike, NeowsFury
        ["cl_pick"] = (0, 0, 3),           // pick / shop value of colorless and event cards corrected by the forced-deck measurement (ColorlessNudge)
        ["cl_tinker"] = (0, 0, 1),         // Tinker Time: best card type / rider instead of a random one
        ["common_panic"] = (0, 0, 1),      // PanicButton: after the other block cards, costs the block of the next turn; no Block from cards under NoBlock
        ["common_wlm"] = (0, 0, 3),        // WitchLanguageMastery: every enemy loses the damage I take -> value from the attacks to come (characters without their own rule)
        ["common_zero"] = (0, 0, 1),       // DeathPendulum with no Skill in hand hits 0 times -> not played (the learned average came back as damage)
        ["common_power"] = (0, 0, 3),      // WardenCommand / Prison / Wall valued by what they give over the turns left instead of a flat power value
        ["common_fop"] = (0, 0, 2),        // FutureOfPotions heals 20% of its damage (characters other than Meruru, who has meruru_fop)
        ["common_setbuff"] = (0, 0, 1),    // Majoka from a Skill of the set raises the attacks played after it
        ["common_discard"] = (0, 0, 1),    // forced discards: cards the turn plan does not play go first, Retain cards and planned cards last
        ["common_gamble"] = (0, 0, 1),     // "replace any number" (GamblingChip, GamblersBrew): replace every card the turn plan does not play
        ["common_select"] = (0, 0, 1),     // hand card put on the draw pile: a good one not played this turn; TouchOfInsanity: the most expensive card
        ["relic_block"] = (0, 0, 1),       // end-of-turn / per-card Block relics in the turn plan (Orichalcum, RippleBasin, CloakClasp, OrnamentalFan, DaughterOfTheWind, Permafrost)
        ["relic_dmg"] = (0, 0, 1),         // damage relics in the turn plan (LetterOpener, Kusarigama, LostWisp, StoneCalendar, ParryingShield)
        ["relic_hp"] = (0, 0, 1),          // TungstenRod -1 per hit, BeatingRemnant max 20 HP lost per turn
        ["relic_next"] = (0, 0, 3),        // ArtOfWar, PaelsTears, Pocketwatch, Shuriken, Kunai, Nunchaku, GamePiece, MummifiedHand
        ["relic_nodraw"] = (0, 0, 1),      // Fiddle / NoDrawPower: no draw during the turn -> draw effects are worth nothing
        ["relic_vambrace"] = (0, 0, 1),    // Vambrace doubles only the first Block card of the fight: the plan doubled all of them
        ["relic_limit"] = (0, 0, 1),       // VelvetChoker: at most 6 cards a turn; ChemicalX: X + 2
        ["true_amount"] = (0, 0, 1),       // card damage / block read through the game's own hooks (Strength, Majoka, Weak, Dexterity, Frail...), as the card face shows in game; not for characters with their own version (mago_preview, leia_true_blk, miria_true_*, hiro_dmg / hiro_blk)
        ["doom_end"] = (0, 0, 1),          // Doom kills at the end of the enemy turn, after the enemy acted
        ["mago_preview"] = (0, 0, 1),      // Mago: card damage / block read through the game's hooks (Strength, Majoka, Weak, Frail...), as the card face shows
        ["mago_doom_end"] = (0, 0, 1),     // Mago: enemy Doom kills at the END of the enemy turn (it still attacks); Doom in the set counts toward the kill
        ["mago_doom_win"] = (30, 0, 100),  //   ...every enemy dead or doomed = fight ends after this enemy turn
        ["mago_hiero"] = (0, 0, 1),        // Mago TheHierophant (TargetType Self) puts Weak / Vulnerable on ALL enemies
        ["mago_devil"] = (0, 0, 2),        // Mago TheDevil: value Bestow Trial (everyone above half HP -> half, not in boss rooms), else do not play
        ["mago_judge"] = (0, 0, 2),        // Mago Judgement: only with debuffs on self; value of removing them
        ["mago_hermit"] = (0, 0, 1),       // Mago TheHermit: Intangible lasts one enemy turn -> keep it for a big hit, no lasting-power value
        ["mago_empress"] = (0, 0, 2),      // Mago TheEmpress heals half the damage dealt (x w_hp_taken)
        ["mago_star"] = (0, 0, 2),         // Mago TheStar reflects the enemies' attack damage this turn
        ["mago_hanged"] = (0, 0, 2),       // Mago TheHangedMan: permanent enemy Strength loss, by the attacks it will reduce; target = most reduced
        ["mago_temp"] = (0, 0, 1),         // Mago Temperance: gold only -> no lasting-power value
        ["mago_justice"] = (0, 0, 1),      // Mago Justice: exhausts the whole hand -> only when the hand is mostly status / curse
        ["mago_dream_first"] = (0, 0, 1),  // Mago DreamInterpretation is played before everything else
        ["mago_dream_plan"] = (0, 0, 1),   // Mago DreamInterpretation choice: turn-plan value with each option in hand
        ["mago_lovers"] = (0, 0, 2),       // Mago TheLovers: lifesteal lasts this turn only
        ["anan_koto"] = (0, 0, 1),         // Anan: the turn plan has a Kotodama budget (costs, gains, Urusai spends the rest and gets its Clipboard block); gain cards are played first and unlock cards
        ["anan_keep"] = (0, 0, 1),         // Anan: value of each Kotodama left after the turn (needs anan_koto)
        ["anan_unlock_e"] = (0, 0, 1),     // Anan: cards too expensive now are planned when an energy-gain card in hand can pay for them
        ["anan_jigai"] = (0, 0, 1),        // Anan: JigaiPower = -N Strength this turn (cuts each hit of its target) and N unblockable damage before the enemy acts
        ["anan_flow"] = (0, 0, 2),         // Anan: Kotodama left after the turn is worth its later use: cards that will need it before income covers them, or a later Urusai (needs anan_koto)
        ["anan_fix"] = (0, 0, 1),          // Anan: never play WitchIslandExpedition (needs real-time input); a block card whose block is 0 now (NoBlock) is worth 0, not its average
        ["anan_panic"] = (0, 0, 2),        // Anan: PanicButton stops card and Clipboard Block next turn too: charge it, play it last
        ["anan_status"] = (0, 0, 1),       // Anan: Sickly replaces every status drawn (draw 1, heal 1): status intents are no threat, do not hit reviving illusions
        ["anan_electro"] = (0, 0, 1),      // Anan: Electrocution hits random single enemies, not all of them
        ["anan_setbuff"] = (0, 0, 1),      // Anan: Majoka gained by skills of the set raises the set's attacks
        ["anan_instigate"] = (0, 0, 1),    // Anan: Instigate = average card of the draw pile played for free, before the other cards
        ["mago_setbuff"] = (0, 0, 1),      // Mago: Strength / Majoka gained by cards of the set boost the set's own attacks (they are played first)
        ["mago_majoka"] = (0, 0, 2),       // Mago: Majoka valued by the damage multiplier it adds over the remaining turns (replaces flat w_majoka)
        ["mago_str"] = (0, 0, 2),          // Mago Strength: valued by attack hits per remaining turn (replaces flat w_str + lasting-power value)
        ["mago_priest"] = (0, 0, 2),       // Mago TheHighPriestess exhausts every status in hand: value the end-of-turn damage / clog removed, do not also pay to play them
        ["mago_fool"] = (0, 0, 10),        // Mago TheFool: next turn the hand auto-plays left to right -> cost x (next attack damage / HP left)
        ["mago2_replay"] = (0, 0, 1),      // Mago: a card with Replay (Echoes) is played 1+N times -> its damage / block / effects count that often
        ["mago2_echo"] = (0, 0, 2),        // Mago Echoes: value = replays x average draw-pile card x chance to draw it; not with an empty draw pile
        ["mago2_exh"] = (0, 0, 3),         // Mago TheHierophant: exhaust the hand card the turn plan does not need (plan value without it)
        ["mago2_wheel"] = (0, 0, 1),       // Mago WheelOfFortune: shuffle nothing back (the shuffled cards dilute the draw), unless the hand would overflow
        ["mago2_moon"] = (0, 0, 1),        // Mago TheMoon: the Doom put on by the same set raises its damage
        ["mago2_thorns"] = (0, 0, 1),      // Mago: Thorns of the enemies hit back per attack hit (TheChariot 3-5 hits) -> counted as incoming, block cards first
        ["mago2_star"] = (0, 0, 1),        // Mago TheStar: the reflected damage of the enemy turn counts toward killing / dooming the attacker
        ["mago2_fool"] = (0, 0, 2),        // Mago TheFool: not when the enemies' next turn attacks for >= this share of our HP (that turn is auto-played, no blocking first)
        ["mago2_devil_own"] = (0, 0, 3),   // Mago TheDevil: extra weight of our own HP lost to Bestow Trial (it is lost for the run)
        ["mago2_hiero"] = (0, 0, 3),       // Mago TheHierophant: price of the exhausted card (longer fight / less block over the remaining turns); last when the turn has no attack; no re-application on top of 2+ stacks; not in boss rooms (long fights: the debuffs are worth the card)
        ["mago2_mad"] = (0, 0, 2),         // Mago TheDevil: Awakened Madness (3 turns, unblocked damage = Madness, 100 = stun) when our damage reaches it
        ["mago2_pick"] = (0, 0, 3),        // pick (run-level check needed): scale of Mago2Nudge (midscan run value vs pick rate, by act)
        ["mago2_world"] = (0, 0, 3),       // pick (run-level check needed): missing tarot kinds once 14+ kinds are owned (21 kinds = TheWorld)
        ["mago8_world"] = (0, 0, 3),       // Mago TheWorld (Retain, wins with an empty draw pile): plan the draws so that the pile is empty right after a draw; Wheel returns exactly as many cards as needed
        ["mago8_collect"] = (0, 0, 5),     // pick / shop (run-level check needed): a missing tarot kind, by the number still missing (21 kinds = TheWorld, which wins once the draw pile is empty)
        ["mago8_parity"] = (0, 0, 2),      // pick / shop / skip with TheWorld owned: reach and keep a deck size whose hand draws end exactly on an empty draw pile
        ["mago8_nofool"] = (0, 0, 2),      // Mago TheFool is not played without TheWorld (the next hand is auto-played left to right: no blocking, no order, random exhausts); 2 = never
        ["mago8_nojustice"] = (0, 0, 1),   // Mago Justice (exhausts the whole hand for good, solo gain = 3 Block per card at most) is not played
        ["mago8_echo"] = (0, 0, 1),        // Mago Echoes: 1 = not played (2 energy for a replay on one random card of the draw pile), lower = value cut by this share
        ["mago8_pick"] = (0, 0, 100),      // Mago tarot picks / shop: threshold + this x the measured gain of the card (Mago8Vals), replaces the simulated quality and nudges; 0 = off
        ["mago8_pick_min"] = (0, -0.1, 0.1),  //   ...gain below which the reward is skipped
        ["mago8_pair"] = (0, 0, 2),        //   ...measured pair effects (Empress + Emperor, Chariot + Strength, Sun + Star, Death + Magician)
        ["mago8_remove"] = (0, 0, 1),      // Mago removal order by the measured loss / gain of one copy (TheFool, TheLovers, TheDevil before the starter cards; DreamInterpretation last)
        ["mago8_upg"] = (0, 0, 1),         // Mago smith order: share of the measured upgrade gain (Mago8Vals)
        ["mago8_echo_avoid"] = (0, 0, 60), // Mago: reaching 100 Majoka without Echoes in the deck adds it for the rest of the run (Eternal, 2 energy, measured -0.067 per later fight) -> cost of a set that crosses 100; less in later acts, none in the last fights
        ["mago8_world_up"] = (0, 0, 40),   // Mago TheWorld played early for its other effect (upgrades every card of the fight): value on turn 1, less later
        ["hiro_nudge"] = (0, 0, 3),         // scale of HiroNudge (Hiro pick rate vs midscan run value, 12/17)
        ["pick_nudge"] = (0, 0, 3),         // scale of the PickNudge table (per character / card pick corrections)
        // ---- Meruru study 12/23 (act only when the player is Meruru) ----
        ["meruru_trial"] = (0, 0, 1),         // RawTellOwk fights: use the Ema trial / evidence rules (needs ema_evidence / ema_trial / ema_guiltq)
        ["meruru_wlm"] = (0, 0, 3),           // WitchLanguageMastery: every enemy loses the damage I take (blocked too) -> value from the enemy attacks to come
        ["meruru_infirm"] = (0, 0, 2),        // MeruruInfirmary: a second one does nothing -> never; 2 = also valued by the heals it will make
        ["meruru_gheal"] = (0, 0, 1),         // GrandHeal: only its heal / status exhaust count; held while little HP is missing
        ["meruru_fop"] = (0, 0, 3),           // FutureOfPotions: heals 20% of the damage dealt (not in its vars)
        ["meruru_store"] = (0, 0, 1),         // PotionSelect without incoming damage: stored pair = crafted Block 12, Greater with a held Catalyst
        ["meruru2_stall"] = (0, 0, 1),        // keep the last weak enemy alive until Majoka 100 (GrandHeal joins the deck for good)
        ["meruru2_stall_turns"] = (30, 1, 45), //   ...only when the deck's Majoka gets there within this many turns
        ["meruru2_stall_hp"] = (15, 0, 60),   //   ...give up after losing this much HP while stalling (GrandHeal gives 20 back at once)
        ["meruru2_stall_k"] = (0.9, 0, 3),    //   ...enemy attack per turn at most this x what the deck and engine can block / heal per turn
        ["meruru2_farm"] = (0, 0, 2),         // hallway, last weak enemy: keep it alive while HP is missing (2 = also until every potion slot holds a normal+ potion)
        ["meruru2_farm_turns"] = (25, 1, 40), //   ...at most this many stall turns
        ["meruru2_farm_miss"] = (6, 1, 40),   //   ...HP missing that still counts as a reason
        ["meruru2_farm_check"] = (6, 2, 20),  //   ...every this many turns HP + potions must have grown, else stop
        ["meruru2_farm_k"] = (0.6, 0, 3),     //   ...same limit for the farming (below 1: block is wasted on quiet turns)
        ["meruru2_wait"] = (0, 0, 1),         // GrandHeal still in a pile and 12+ HP missing: keep the last weak enemy alive until it is played
        ["meruru2_wait_turns"] = (5, 1, 20),
        ["meruru2_engine"] = (0, 0, 3),       // pick (run-level check needed): a second PotionFactory / AutomatedPotionMix is still taken (half for a third)
        ["meruru2_pick"] = (0, 0, 3),         // pick (run-level check needed): Immolation, WitchLanguageMastery (midscan 2+ SE in both acts)
        ["meruru2_upg"] = (0, 0, 3),          // upgrades: MeruruInfirmary+ only adds teammates (nothing solo) -> never; engines (Innate) and GrandHeal (3 -> 2) first
        ["meruru2_throw"] = (0, 0, 2),        // PotionThrow up: discard the lesser potions that do little (5 x Majoka damage each, and a Catalyst roll); 2 = also what the engine would overflow
        ["meruru_dump"] = (0, 0, 1),          // danger potion dump: keep this-turn Strength without attacks to use it, heals without HP missing
        ["meruru_beast"] = (0, 0, 5),         // Ceremonial Beast phase 1: extra value per damage towards the Plow threshold (Strength stripped, stun)
        ["meruru_elec"] = (0, 0, 1),          // Electrocution hits random enemies: its hits are shared between them, not dealt to each
        ["meruru_seq"] = (0, 0, 1),           // Majoka cards before the attacks, Prepare (discards 2) after everything else
        ["meruru_exaid"] = (0, 0, 1),         // HikamiMeruruExaid ends the turn: played after the rest of the plan
        ["fop_pick"] = (0, 0, 3),            // FutureOfPotions without Meruru: lower its pick value by this
        ["fop_risk"] = (0, 0, 2),             // FutureOfPotions 5% self-kill without Meruru: play after block, cost 5% of a lost combat
        ["sloth_draw"] = (0, 0, 1),           // Sloth: draw worth 0 when the card slots left <= playable cards in hand
        ["hand_dmg_in"] = (0, 0, 1),          // incoming damage includes unplayable end-of-turn status cards in hand (Wither, Burn, Decay)
        ["common_late"] = (0, 0, 1),          // pick: shared Manosaba cards x this once the deck has common_late_n non-basic cards (0 = off)
        ["common_late_n"] = (4, 0, 20),
        // mer8_* (study round 8): Meruru's potion economy
        ["mer8_draw"] = (0, 0, 1),            // hand-refill potions by the pot_draw rule for her too (Glowwater exhausts the hand: not on turn 1)
        ["mer8_energy"] = (0, 0, 1),          // energy potions by the pot_hold_energy rule for her too
        ["mer8_flex_aff"] = (0, 0, 40),       // Flex families: this much damage from the attack hits the energy can pay for (she counted the whole hand)
        ["mer8_flex_hold"] = (0, 0, 20),      // elite / boss fights at least this many turns long: a normal Flex waits for a Catalyst (+5 for a turn -> +5 for the fight)
        ["mer8_cat_flex"] = (0, 0, 5),        // Catalyst held in a long fight: PotionSelect makes the Flex pair (permanent +5 Strength); weight of the damage it adds
        ["mer8_cat_turns"] = (3, 1, 20),      //   ...at least this many turns of the fight left
        ["mer8_cat_risk"] = (0.5, 0, 1.5),    //   ...not while the hit coming is above this share of the HP
        ["mer8_cat_keep"] = (0, 0, 2),        // the last Catalyst is not spent on Greater Block / PainKiller / ... while a Flex can still come in a long big fight; 2 = also between fights
        ["mer8_fire"] = (0, 0, 5),            // AddFirewood: +Firepower% x the potions still to be used in this fight x this x 1.8 (a Catalyst); Defend is worth nothing on a turn without a hit
        ["mer8_collect"] = (0, 0, 3),         // CollectPotions valued by the lesser potions it makes (and their cauldron rolls); its deck uses potions as freely as an engine deck
        ["mer8_cauldron"] = (0, 0, 3),        // WitchesCauldron card (Firepower 100): every potion still to come gives a Catalyst
        ["mer8_primal"] = (0, 0, 3),          // PrimalPotionPower: 15 damage per potion turned to rock minus what the potions were worth
        ["mer8_pick"] = (0, 0, 2),            // card rewards: these three cards (measured while the bot could not play them) get this much extra quality
        ["mer8_rack"] = (0, 0, 1),            // full rack (new potion coming, reward swap): give up the potion worth least (a lesser half) - a Greater one used to go first
        // a Greater Flex held at an act-1/2 boss is worth +38 points of win rate there (one Catalyst +17, one Flex +11): stock them in hallway fights
        ["mer8_stock"] = (0, 0, 1),           // hallway fights above this share of the HP: PotionSelect makes Flex pairs, the Catalyst is kept for them, (Greater) Flex is not drunk
        ["mer8_stock_n"] = (2, 1, 6),         //   ...until this many Greater Flex are held
        ["mer8_stock_v"] = (3, 0, 10),        //   ...plan value of the Flex pair with a Catalyst held (half without)
        ["mer8_stock_free"] = (0.15, 0, 1),   //   ...without a Catalyst only while the hit coming is at most this share of the HP
        ["mer8_late"] = (0, 0, 5),            // elite / boss fight with at most this many turns left: a Greater Flex stays in the rack for the next one
        ["mer8_clear"] = (0, 0, 1),           // fewer than two open slots (PotionSelect makes two potions): throw away Tredecim, then the second Catalyst - they are never drunk and blocked the rack; Greater Flex is not turned into Mazaleth's Gift
        ["mer8_farm"] = (0, 0, 1),            // hallway, one weak enemy left: keep it alive until mer8_stock_n Greater Flex are made
        ["mer8_farm_k"] = (1.0, 0, 3),        //   ...its average attack at most this x the block of five cards of the deck (+ engine)
        ["mer8_farm_hp"] = (0.55, 0, 1),      //   ...HP share needed
        ["mer8_farm_loss"] = (15, 0, 60),     //   ...HP given up at most
        ["mer8_farm_turns"] = (24, 1, 45),    //   ...turns at most
        ["mer8_no13"] = (0, 0, 1),            // three Catalysts are not turned into a Tredecim while a slot is open (each makes a Greater potion)
        ["hall_block_all"] = (0, 0, 1),       // any character: block potions drunk in hallway fights when hits leak (meruru_hall_block generalized)
        ["puppet_loop"] = (0, 0, 2),          // Hanna: Meruru puppet worth the best card it can take back (Anan / new puppet); pick links Meruru<->Anan, Miria
        ["blood_rule"] = (0, 0, 2),           // Noah: BloodDraw / Ketsujin valued by the damage they add to blood payoffs left in the piles (x discount)
        ["mahou_dynamic"] = (0, 0, 1),        // MemorySharing (Miria) / Brainwash (Anan) read Majoka later, not at play: no Mahou hold
        ["deathloop_rule"] = (0, 0, 1),       // Hiro DeathLoop: counts the revive in the lethal check of the set; no Mahou hold (play early)
        ["gen_last_stand"] = (0, 0, 1),       // sim: lethal turn and no card left -> drink a card potion (Skill/Colorless/Power/Attack) and keep playing
        ["potion_last_stand"] = (0, 0, 1),    // after the cards: lethal damage still coming -> drink every effective potion
        ["fortify_late"] = (0, 0, 30),        // use Fortifier after the cards when it would stop at least this much damage (0 = off)
        ["slumber_rule"] = (0, 0, 2),         // Slumbering Beetle: penalty per free turn lost to hits that get through its block (x hpW x Rollout)
        ["mp_pick_threshold"] = (0, 0, 1.6),   // multiplayer: reward/shop pick threshold (0 = use pick_threshold)
        ["wither_pen"] = (0.15, 0, 2),        // Aeonglass WitheringPresence: cost per card played (every 6 cards add a Wither to hand)
        ["fortify_big_only"] = (0, 0, 1),     // fortify_late only in elite / boss fights (keep Fortifier out of hallway fights)
        ["elite_pot_save"] = (0, 0, 1),       // elite fights above this HP ratio: no blanket turn-1 potion use (save for the boss)
        ["distill"] = (0, 0, 1),              // card play re-ranker fitted on PIMC search decisions (output/distill.json)
        ["distill_k"] = (4, 2, 6),            // ... distinct candidates compared
        ["distill_margin"] = (2, 0, 50),      // ... predicted HP-unit gain needed to swap
        ["vuln_cycle"] = (0, 0, 2),           // Vulnerable on later turns valued by our expected damage in those turns (replaces flat w_vuln)
        ["weak_cycle"] = (0, 0, 2),          // Weak on later turns valued by the enemy's move cycle (replaces flat w_weak per stack)
        ["energy_potion_plan"] = (0, 0, 1),   // energy potions: drink when the turn plan gains more than keep x energy
        ["energy_potion_keep"] = (1.5, 0, 10), // ... kept value per energy in normal fights
        ["energy_potion_keep_big"] = (0.5, 0, 10), // ... in elite / boss fights
        ["block_potion_plan"] = (0, 0, 1),    // block potions: drink when the turn plan gains more than the potion's kept value
        ["block_potion_keep"] = (1.0, 0, 5),   // ... kept value in normal fights = this x w_hp_taken x potion block
        ["block_potion_keep_big"] = (0.6, 0, 5), // ... in elite / boss fights
        ["slumber_dot"] = (0, 0, 2),          // with slumber_rule: new Poison/Burn on a sleeping Slumbering Beetle also costs free turns
        ["enemy_slippery"] = (0, 0, 1),     // Vantom Slippery: cap the set's HP damage at hits within the stacks + later hits' share
        ["slip_strip"] = (0, 0, 2),           // with enemy_slippery: value per Slippery stack stripped (later hit lands in full)
        ["race_rule"] = (0, 0, 2),          // long fights: damage worth hpW x incoming/turn / our damage/turn per point (x this)
        ["race_boss_only"] = (1, 0, 1),       // race_rule only in boss fights
        ["race_min_turns"] = (2, 0, 10),      // race_rule only while the fight should last at least this many more turns
        ["boss_hp_mult"] = (1.3, 0.2, 2),    // boss fights: w_hp_taken multiplier (was hard-coded 1.3)
        ["boss_dmg_mult"] = (1, 0.5, 2),      // boss fights: w_damage multiplier
        ["mp_boss_hp_mult"] = (1, 0.5, 3),   // multiplayer boss fights: multiply w_hp_taken
        ["stabs_rule"] = (0, 0, 3),           // PainfulStabs (Test Subject form 2): unblocked hits add Wounds -> penalty x hits
        // b2_*: act 2-3 bosses, all characters
        ["b2_idle"] = (0, 0, 1),             // no enemy alive (boss between forms): keep Exhaust attacks / blocks / enemy-target cards, PanicButton, guns (bullets)
        ["b2_ghost"] = (0, 0, 1),            // every enemy Intangible (Test Subject form 3, every other turn): keep Exhaust attacks and guns, 1 damage per hit
        ["b2_enrage"] = (0, 0, 1),           // Enrage: the Strength is lost when the form dies -> only its attacks still to come count, none when it dies this turn
        ["b2_potion"] = (0, 0, 1),           // potions: Test Subject forms / Intangible turns -> hold what would be lost, use it later
        ["b8_eblock"] = (0, 0, 1),           // damage that only eats an enemy's Block is worth nothing (it is gone at its next turn anyway): Aeonglass 33 every third turn, Queen 20 a turn
        ["b8_rest"] = (0, 0, 1),             // rest site right before the last act's boss: heal below this HP share (0 = the usual threshold, 0.8): one upgrade is worth less than 10-20% HP there
        ["b2_growth"] = (0, 0, 2),           // built-in scaling as growth: 1 = Test Subject form 2 (+1 claw a turn), Amalgam; 2 = also the other bosses
        ["b2_crab"] = (0, 0, 1),             // Kaiser Crab: focus one claw (lower HP) instead of keeping both even
        ["b2_forms"] = (0, 0, 2),            // Test Subject: fight length (value of powers) counts the forms still to come, also on the turn with no enemy; form 3 Intangible every other turn
        ["b2_chain"] = (0, 0, 5),            // Queen's Chains of Binding (3 cards a turn Bound, one of them playable): draw worth +x while energy would be left over
        ["b2_endturn"] = (0, 0, 1),          // plan: blockable damage at the end of our own turn (Disintegration, Constrict, unplayable Burn / Wither... in hand) eats Block before the enemies hit
        ["b2_queen"] = (0, 0, 3),            // Queen: hit her before the Amalgam when that ends the fight sooner (x = share of the deck's damage per turn assumed; her death ends it, but she gains 20 Block a turn from turn 3)
        ["b2_sand"] = (0, 0, 2),             // The Insatiable: FranticEscape at Sandpit 3+ worth x lethal penalty x the chance that no other Escape is drawn before it runs out
        ["adapt_rule"] = (0, 0, 1),          // Adaptable (Test Subject forms 1-2): killing it is not the end of the combat (+100 skipped)
        ["paper_rule"] = (0, 0, 3),          // PaperCuts (Scroll of Biting): unblocked hits cost max HP -> penalty x Amount x hits
        ["enemy_take_mul"] = (0, 0, 1),      // enemy-side damage multipliers (Vulnerable on it, Flutter): kill math in card units
        ["enemy_intangible"] = (0, 0, 1),     // Intangible enemies take 1 per hit: cap planned damage at the set's hit count
        ["constrict_rule"] = (0, 0, 1),       // Constrict: add its end-of-turn damage to the incoming damage to block
        ["plow_rule"] = (0, 0, 2),            // Ceremonial Beast Plow: value of pushing it to Plow HP (stun + Strength removed)
        ["b1_giant"] = (0, 0, 1),             // Waterfall Giant after it falls (HP shown as infinite): damage is worth nothing, only block / Weak against the eruption counts
        ["b1_beckon"] = (0, 0, 1),            // playable cards that take HP at the end of the turn while in hand (Beckon): the ones the plan leaves count in the lethal check, at the low-HP weight
        ["b1_break"] = (0, 0, 1),             // Plow (Ceremonial Beast) and Shriek (Terror Eel): a plan that reaches the threshold stuns the enemy, so its attack this turn does not come
        ["b1_steam"] = (0, 0, 2),             // Waterfall Giant: HP the Steam Eruption will take (beyond a turn of block) is already spent -> low-HP weight sooner
        ["b1_slip"] = (0, 0, 1),              // Vantom's Slippery: a hit within the stacks deals 1 and strips a stack whatever its size -> it is worth the deck's average hit, not its own damage
        ["mp_slip"] = (0, 0, 2),              // multiplayer Vantom Slippery: penalty for damage a hit loses to Slippery (scaled /10 like damage values)
        ["mp_damage_mult"] = (1, 0.5, 2),     // multiplayer: multiply w_damage (enemy HP scales with players, fights last longer)
        ["mp_block_mult"] = (1, 0.5, 2),      // multiplayer: multiply w_block
        ["mp_potion_ally"] = (0, 0, 1),       // multiplayer: heal / block potions that can target any player go to the teammate who needs them most
        ["mp_noop_skip"] = (0, 0, 1),         // multiplayer: skip ally cards that would do nothing (BorrowYourBody with no ally Strength)
        ["mp_hold_suspicion"] = (0, 0, 1),     // multiplayer: never pass GuiltSuspicion on (costs 1 energy; holding it only grants Guilt)
        ["mp_team_debuff"] = (0, 0, 2),        // multiplayer: enemy Vulnerable/Weak value x (1 + this x living teammates)
        ["mp_event_vote"] = (0, 0, 1),         // multiplayer shared events: majority of each player's event pick (ties: weakest player)
        ["mp_vote"] = (0, 0, 1),              // multiplayer map path: 0 leader decides, 1 majority of each player planner (ties: weakest player)
        ["mp_interleave"] = (1, 0, 4),         // multiplayer: players play one card at a time in turn (simultaneous play, queued resolution)
        ["ally_target"] = (1, 0, 2),           // multiplayer: AnyAlly cards go to the ally with the most unblocked incoming damage
        ["library_puzzle"] = (0, 0, 3),         // library: bonus for attacks that can knock out the warden until clue 1 (3 knockouts) is solved
        ["ev_sit_override"] = (0, 0, 15),       // bitmask: situational event rule overrides learned value (1 card events, 2 unrest, 4 tablet, 8 cheese)    // 打完預估 HP 比例低於此值就不打
        ["library_rule"] = (1.0, 0, 2),         // 典獄長變身前：能力加分、單體攻擊降值（12/08 固定牌組 520 場：勝率 0.20→0.32；2 為 0.32）
        ["ev_library_avoid"] = (1.0, 0, 1),     // 異常圖書館不選 FIGHT（12/08 6 種子 +0.73/+0.48、勝 +29）
        ["event_ctx"] = (0.0, 0, 1),            // 事件學習值依進事件時血量比例（lo <50%／hi）分組，優先使用；3×390 局 −0.87/+1.09/−1.34 → 關
        ["unlock_status"] = (5.0, 0, 10),
        ["facing_rule"] = (1.0, 0, 1),
        ["w_next_threat"] = (0.3, 0, 1),
        ["w_growth"] = (0.5, 0, 2),             // enemies gaining strength every turn (Ritual, Demon Form, High Voltage, Territorial): kill them sooner        // weight of surviving enemies' predicted next-turn damage (move state machine)          // Surrounded: end the turn facing the side with the larger attack (last targeted card)
        ["focus_leader"] = (1.0, 0, 1),         // minions flee when their leader dies: hit the leader unless a minion dies this turn
        ["reattach_balance"] = (0.0, 0, 1),     // Reattach (Decimillipede): spread damage so segments die close together (A10 −0.70±0.42 → off)
        ["damage_caps"] = (1.0, 0, 1),          // HardToKill (max 9 per hit) and HardenedShell (max N HP lost per turn)
        ["w_stun"] = (0.7, 0, 2),               // stun value: break Burrowed block (Tunneler) / fully block Imbalanced (BowlbugRock)
        ["tainted_rule"] = (1.0, 0, 1),         // Infested Prism: Tainted skills raise this turn's incoming attack damage per hit
        ["artifact_rule"] = (1.0, 0, 1),        // debuffs on an Artifact target are negated (only strip one stack)
        ["w_hive"] = (0.3, 0, 2),               // Entomancer (PersonalHive): cost per attack hit (each hit shuffles Dazed into the draw pile)
        ["rest_explore"] = (0.0, 0, 1),         // exploration: probability of a random heal / smith choice (data collection only)
        ["pick_explore"] = (0.0, 0, 1),         // exploration: probability of a uniformly random card-reward choice (data collection only)
        ["w_pick_learn"] = (0.0, 0, 3),         // weight of learned pick values (pick_values.json)
        ["bound_rule"] = (1.0, 0, 1),           // Bound affliction (Queen's Chains of Binding): only one Bound card per turn
        ["hand_hazard"] = (0.0, 0, 2),          // on in policy.json (12/22 --alt-acts 13 chars x240: +0.34+-0.14, Underdocks +0.61, Soul Fysh deaths 117->96; 12/03 mid-char -0.48 was Overgrowth-only) play cards that hurt at end of turn while in hand (Beckon, Toxic, Burn) to avoid the damage
        ["status_payoff"] = (0.0, 0, 2),        // cards that cash in Status cards in hand (Hanna Thrifty, Defect Compact): count the per-status bonus and the end-of-turn damage they clear
        ["ethereal_bonus"] = (0.0, 0, 2),       // (mid-char A/B -0.58 -> off) good Ethereal cards vanish if unplayed: extra value for playing them now
        ["focus_leader_hp"] = (150.0, 0, 500),  // leader max HP needed for focus_leader (boss-sized)
        ["crab_balance"] = (1.0, 0, 1),         // Crab Rage: spread damage so both parts die together
        ["crab_kill_pen"] = (6.0, 0, 20),       // penalty for killing one Crab Rage part while another lives       // play a status card that blocks every other card (Enthralled) first
        ["potion_swap"] = (1.0, 0, 1),          // potion slots full + potion reward: discard the worst potion if the new one is better
        ["potion_swap_margin"] = (0.05, 0, 1),  // minimum value gain to swap          // situational event rules (card offers, heal by missing HP, unseen events)    // events that remove a shown card (Slippery Bridge): keep good cards by paying HP
        ["shop_reserve"] = (1.0, 0, 2),
        ["shop_reserve_act"] = (1.0, 0, 2),     // reserve gold only from this act index on (0 = act 1); act 1 spends freely         // 之後還有商店時，留錢給下一次移除的價值比例（最後一間商店不留）
        ["relic_energy_gold"] = (0.25, 0, 1),    // 羽扇：保留 1 點能量換金幣的價值（--relic-rules）

        ["relic_energy_value"] = (2.0, 0, 6),    // 羽扇 Lv4：每 100 金幣＝每場 +1 能量，花掉跨過百位的價值
        ["relic_deathloop"] = (4.0, 0, 20),       // Hiro：尚未有死亡回溯時打出死亡回溯魔法的價值
        ["relic_deathloop_hpw"] = (0.6, 0, 1),    // 有死亡回溯時，承受傷害代價的倍率
        ["puppet_new"] = (0.5, 0, 3),           // 打出本場新的人偶種類（越接近 13 種越高）

        ["puppet_order"] = (0.8, 0, 3),         // 人偶連動：夥伴先打
        ["puppet_engine"] = (0.15, 0, 1),       // 可可／艾瑪人偶能力：每張人偶的價值
        ["shop_potion_value"] = (0.3, 0, 2),
        ["relic_learn_w"] = (1.0, 0, 3),        // learned relic value weight (relic_values.json)
        ["potion_rarity"] = (1.0, 0, 1),        // scale shop potion value by rarity
        ["coco_game_hold"] = (1.0, 0, 1),
        ["ema_present_play"] = (1.0, 0, 1),
        // Ema rules (study 12/22), all off by default; they only act for SakurabaEma
        ["ema_magic"] = (0, 0, 2),            // MagicToKillTheWitch: hold until Majoka 100, cast last (it ends the turn), valued by the race it starts
        ["ema_magic_chase"] = (0, 0, 10),     //   value of the whole way from 0 to Majoka 100 while the Magic is still in a combat pile
        ["ema_magic_margin"] = (1.0, 0, 3),   //   expected HP loss of the Magic race is multiplied by this in the survival check
        ["ema_end_turn"] = (0, 0, 1),         // PsychicPhotograph / Magic at 100 end the turn: play them after everything else
        ["ema_trial"] = (0, 0, 1),            // Trial attacks: real damage (Interrogation progress bonuses, Guilt per hit, halved per attack)
        ["ema_powered"] = (0, 0, 1),          // normal attacks: Strength and the Majoka multiplier (card vars show the base value in the sim)
        ["ema_strangle"] = (0, 0, 1),         // Strangle: play first, each card after it deals StranglePower damage this turn
        ["ema_verdict"] = (0, 0, 1),          // CulpritVerdict: only with the highest Guilt alone (else enemies get the buff too), valued by turns left
        ["ema_guiltq"] = (0, 0, 1),           // GuiltQuestion: last (its two status cards take hand slots), valued by next turn's Guilt
        ["ema_evidence"] = (0, 0, 1),         // evidence choice by what it does now (Burn / Strength stay all fight, Vigor needs a powered attack)
        ["alisa_burn"] = (0, 0, 2),          // Alisa: Burn of the set ticks before the enemy acts and on every later turn (never decays; ThisIsFine, Scorching, FireTornado X, FireOnFire / SpreadBurn / FireJudgementCourt conditions)
        ["alisa_swarm"] = (0, 0, 2),         // Alisa: Fireball Swarm gained / spent by the set (also the amounts not on the card's vars) absorbs this turn and is kept for later
        ["alisa_power"] = (0, 0, 2),         // Alisa: Scorching / ThisIsFine / DisasterGirl / ScaldingTouch valued by their effect over the turns left
        ["alisa_red"] = (0, 0, 1),           // Alisa MagicianRed stuns its target: no attack from it this turn
        ["alisa_court"] = (0, 0, 2),         // Alisa FireJudgementCourt (Exhaust): hold it while its next draw, at a higher Majoka, is worth more
        ["alisa_random"] = (0, 0, 1),        // Alisa: Electrocution hits a random enemy each time, not every enemy
        ["alisa_target"] = (0, 0, 1),        // Alisa: pure Burn cards aim where the Burn deals the most
        ["ema_burn"] = (0, 0, 1),             // Burn never decays: value = stacks x turns left
        ["sherry_seq"] = (0, 0, 1),          // Sherry: Strength gained / lost inside the set changes its later attacks, the MagnifyingGlass cut and the Reward block
        ["sherry_future"] = (0, 0, 2),       // Sherry: permanent Strength (hidden, conditional and negative amounts too) valued by hits and damage cut of the turns left
        ["sherry_clue"] = (0, 0, 2),         // Sherry: clues valued by the Strength / investigation damage they still turn into
        ["sherry_vars"] = (0, 0, 1),         // Sherry: TruthIsOnlyOne block, HangingKill multiplier, FryFryFry heal
        ["sherry_loop_hold"] = (0, 0, 5),    // Sherry: with TrustingLeap and 2+ MasterKey / YukiBackflip in the deck, keep up to this many BrokenLock for the turn that starts the loop
        ["sherry_lock"] = (0, 0, 3),         // Sherry: hold the retained BrokenLock (draw 2) while the energy left is below this
        ["sherry_token"] = (0, 0, 1),        // Sherry: "Could it be that" options scored by what they do to us (poison, damage, HP to 1 are costs)
        ["sherry_panic"] = (0, 0, 2),        // Sherry: PanicButton played last and charged for the block it locks; no block value while No Block is on
        ["sherry_idle"] = (0, 0, 1),         // Sherry: no enemy alive (boss between forms) -> keep Exhaust cards, PanicButton and Strength losses
        ["sherry_witch"] = (0, 0, 2),        // Sherry: WitchLanguageMastery = every attack on us is also dealt to all enemies
        ["ema_doom"] = (0, 0, 1),             // enemy Doom kills after its attack, not before it: still block that attack
        ["ema_pick_majoka"] = (0, 0, 3),      // UNTESTED (needs full runs): card pick, per Fever / PsychicPhotograph while the deck has fewer than two such cards
        // study _9ema (12/26), all off by default, Ema only
        ["ema9_foe"] = (0, 0, 1),             // Magic plan (ema_magic) only at Aeonglass, cast at the first chance there; with 13 stacks never at Majoka 100 elsewhere
        ["ema9_hp"] = (0, 0, 2000),           //   ...and only while its HP is at most this (0 = any): the plan was measured on 535 HP, with teammates Aeonglass has more than twice as much
        ["ema9_chase"] = (0, 0, 20),          //   a Majoka card is worth this x the share of the Majoka still missing to 100; played first
        ["ema9_dig"] = (0, 0, 20),            //   draw cards while Majoka 100 is there and the Magic is in the draw pile
        ["ema9_block"] = (0, 0, 1),           // SuspiciousIWasntInvited / NanokaIsARobot: real block (Unpowered, + AllyBlock x Suspicion at interrogation progress)
        ["ema9_friends"] = (0, 0, 1),         // BestFriendsGroupPower: each Skill also gains its amount as block
        ["ema9_fever"] = (0, 0, 3),           // Fever: its Weak is on Ema herself (x w_weak taken off), played after the attacks of the turn
        ["ema9_aeo_pick"] = (0, 0, 5),        // act with Aeonglass ahead and less than 100 Majoka in the deck: pick value added to Fever (half to PsychicPhotograph)
        ["ema9_aeo_upg"] = (0, 0, 5),         //   ...upgrade value added to Trauma / Fever
        ["ema9_aeo_early"] = (0, 0, 1),       //   ...share of both already in act 2 (its bosses are not known yet: two runs of three meet Aeonglass)
        ["ema_present"] = (0, 0, 2),          // cards that present evidence are worth the best evidence available (EnoughRedTape: three)
        ["ema_good"] = (0, 0, 5),             // YouDidWell 11+: value of a turn without HP loss (two / three in a row = +1 energy and 5 block for the fight)
        ["reflect_rule"] = (0.0, 0, 1),         // 米莉亞 異議：反射被格擋的攻擊傷害（同 Rapier 換算）；Miria 2×60 −1.43/−1.96 → 關
        ["healing_power"] = (0.0, 0, 1),        // 治療 HealingPower 依總回血量 N(N+1)/2 × w_heal；Miria 2×60 −0.62/−0.85 → 關
        ["self_poison"] = (0.0, 0, 1),          // 自身中毒打出後下回合會致死 → 不打；Miria 2×60 −0.83/0.00 → 關
        ["x_hits"] = (0.0, 0, 1),               // X 費攻擊段數 = 能量；13 角色 390 局 −0.64±0.46 → 關
        ["w_soft_threat"] = (1.0, 0, 3),        // 敵人非攻擊招式（塞狀態牌／減益／強化／召喚）換算威脅的權重，只影響擊殺與集火；固定牌組 52452 對 +0.0003±0.0006 中性保留
        ["soft_turns"] = (0.0, 0, 1),           // scale soft threat by expected remaining turns ((T-1)/3, clamped 0.25..2)
        ["upg_fit"] = (0.0, 0, 3),             // 升級選擇的牌組搭配：牌組缺傷害／格擋時，升級增加的傷害／格擋加分；與升級差距合測 3×390 局平均 −0.45 → 關
        ["next_lethal"] = (0.0, 0, 50),        // 下回合致死風險扣分（下回合威脅 − 預期格擋 ≥ 剩餘生命）；8：固定牌組 52452 對 −0.0007±0.0009 → 關
        ["energy_carry"] = (0.5, 0, 2),        // 能量會保留時（冰淇淋／冰箱裡的能量），每點剩餘能量 × w_energy × 此值；1.0：冰淇淋 +0.0037、冰箱 −0.046；0.5：冰箱 −0.0008 → 0.5
        ["retain_hold"] = (0.7, 0, 2),         // 保留牌現在打出的機會成本（下回合價值 × 此權重）
        ["energy_power"] = (0, 0, 2),          // per-turn energy powers: value per energy per remaining turn
        ["perm_stat"] = (0, 0, 2),             // non-power self Strength / Dexterity loss valued by turns left x hits / block cards per turn
        ["power_turns"] = (1.0, 0, 1),        // 能力牌價值依預計剩餘回合（取代依回合數衰減）
        ["hiro_dmg"] = (0, 0, 1),            // Hiro: attack damage per hit through the game's own modifiers (Majoka, Strength, stance, pen, Weak), not the base number
        ["hiro_blk"] = (0, 0, 1),            // Hiro: card block through the game's own modifiers (stance, Dexterity, Frail)
        ["hiro_dog"] = (0, 0, 1),            // Hiro Ema dog: its HP takes the unblocked powered hits first (overkill goes on to Hiro); dog cards deal dog HP
        ["hiro_dog_keep"] = (0.7, 0, 2),     //   value of dog HP left after this turn (it stays until hit), x w_hp_taken per HP
        ["hiro_dog_ammo"] = (1, 0, 2),       //   + x w_damage per 10 HP while the deck has dog cards / the dog attacks each turn
        ["hiro_revive"] = (0, 0, 1),         // Hiro DeathLoop up: the lethal hit's overkill is erased and HP becomes min(Majoka,100)% of max: no point blocking part of it
        ["hiro_stance"] = (0, 0, 1),         // Hiro: best order of the set's stance cards (each attack / block in its best stance), Flux energy, stance left for next turn
        ["hiro_stance_next"] = (0.3, 0, 2),  //   weight of next turn's damage / block in the stance the set ends in
        ["hiro_life"] = (0, 0, 2),           // Hiro LifeSentence: turn-end block = Suspicion x stacks counted this turn; playing it / Suspicion valued for the turns left
        ["coco_live"] = (0, 0, 1),           // Coco: live-stream givers (OnAir, Phone, InmuKing, ForMyOshi's OnAir) go before the cards that need Live Stream mode (FlameBait +20, PunkCat / Cybercat +4, PunkCatTop hits, ShowerStream, ...), and the set counts those bonuses
        ["coco_live_end"] = (0, 0, 1),       // Coco: turn-end live-stream damage kills the only enemy left before it attacks
        ["coco_live_val"] = (0, 0, 3),       // Coco: Live Stream stacks = their turn-end damage over the turns left (stacks decay by 1) instead of w_livestream
        ["coco_majoka"] = (0, 0, 3),         // Coco: Majoka gain = damage saved on the enemy HP left (multiplier curve) instead of w_majoka; TreeHollow raises Majoka TO 100
        ["coco_seq"] = (0, 0, 1),            // Coco: Majoka skills (Trauma, TreeHollow, ...) of the set go before its attacks and raise them
        ["coco_hiding"] = (0, 0, 3),         // Coco: Hiding = 1 block + 1 Majoka per later turn, by the turns left, instead of w_hiding
        ["coco_clair"] = (0, 0, 3),          // Coco Clairvoyance: turns = Majoka / 10; 5 Block per attack intent, Strength per other intent each turn; held while the stacks are too few
        ["coco_vars"] = (0, 0, 1),           // Coco: MysteriousCatShoes / Pants energy only when live / per fan; CutieCatsShoes stun = the whole attack of the target
        ["coco_race"] = (0, 0, 2),           // Coco: enemies whose Strength grows every turn (Ritual, ..., Ceremonial Beast until its Plow HP): HP left costs the growing hits of the turns still needed (was capped at 5 turns = no reason to attack)
        ["coco_equip"] = (0, 0, 2),          // Coco: outfit choice screen by reachable set + score; no set bonus for a set the deck cannot complete; score milestones (3000 Dex, 6000 Str, 10000 Majoka 20)
        ["hiro_majoka"] = (0, 0, 3),         // Hiro: Majoka gain = damage saved on the enemy HP left (multiplier curve) instead of a flat w_majoka per stack
        ["hiro_mk_heal"] = (0, 0, 2),        //   + with DeathLoop in play / in the piles: x hpW x max HP x gain% (bigger revive)
        ["hiro_seq"] = (0, 0, 1),            // Hiro: Majoka / Suspicion skills of the set are played before its attacks and raise them (Majoka multiplier, pen +sus/4 per hit, Ronpa)
        ["hiro2_vigor"] = (0, 0, 1),         // Vigor (Wall, Akabeko...) counts for one attack of the set, the one that gains most from it, and that attack goes first. General: any character whose damage is read through the hooks
        ["hiro2_weak"] = (0, 0, 1),          // single-target Weak / Strength loss: the damage cut belongs to the enemy it is played on (attacker, not one the set kills). General
        ["hiro2_lab"] = (0, 0, 2),           // Hiro LaboursOfHiro: attacks give 10 Majoka per energy, the dog's death gives 3 Strength
        ["hiro2_cards"] = (0, 0, 1),         // Hiro Perjury / Accomplice need Suspicion, MusouKen ends the turn and halves the hits, WitchesSabbath spends the Majoka
        ["hiro2_dl_late"] = (0, 0, 20),      // Hiro DeathLoop: this much less value while the fight looks safe (HP left after about half of the expected hits stays above hiro2_dl_safe x max HP)
        ["hiro2_dl_safe"] = (0.35, 0, 1),
        ["hiro2_pick"] = (0, 0, 3),          // scale of Hiro2Nudge (pick rate of 1440 runs vs midscan run value); needs full runs, not checked by fights
        ["anan2_power"] = (0, 0, 3),         // Anan: Bocchan / MovableTypePrinting / Cat / Kokoro valued by what they give (scale)
        ["anan2_extra"] = (0, 0, 1),         // Anan Brainwash: the enemies do not act after this turn -> no block, all attack; the extra turn has a value
        ["anan2_book"] = (0, 0, 1),          // Anan BookOfGreatOldOnes: page values, Sanity budget, all 7 page kinds exhausted = win; ignores book_turns
        ["anan2_book_x"] = (14, 1, 40),      //   ...play the Book at this much Kotodama (14 = the 13 energy of one page of each kind survives)
        ["anan2_book_t"] = (4, 0, 20),       //   ...only when the fight is expected to last this many turns
        ["anan2_save"] = (0, 0, 3),          //   ...while the Book is in the piles and its Kotodama is in reach: cost of spending one (x Clipboard block)
        ["anan2_mk0"] = (0, 0, 1),           // Anan: free Majoka skills (Trauma, Kokoro's Suicides) before every attack and Instigate
        ["anan2_pick_koto"] = (0, 0, 3),     // card pick: cards that spend Kotodama are worth more while the deck leaves income unspent, gain cards less (needs full runs)
        ["anan2_pick"] = (0, 0, 3),          // scale of Anan2Nudge (card swapped for a Strike in 98 fights, midscan run value); needs full runs
        ["anan2_upg"] = (0, 0, 1),           // upgrade choice: order measured by upgrading one copy in replayed fights (Anan2Upg) instead of the static score; needs full runs
        ["hiro2_dl_upg"] = (0, 0, 5),        // Hiro: upgrade priority bonus of DeathLoop (cost 3 -> 2)
        ["hiro2_mk0"] = (0, 0, 2),           // Hiro: 0-cost Majoka skills before every attack (also before the drawing ones); 2 = the paid ones of the set too
        ["hiro8_dl_hold"] = (0, 0, 1),       // Hiro: a second DeathLoop is kept in hand while DeathLoopPower is up (Single: another play adds no second revive)
        ["hiro8_heal"] = (0, 0, 1),          // Hiro: DeathLoop as a full heal - the last weak enemy is kept alive until DeathLoop is up, Majoka is near 100 and Hiro has died once (HealStall)
        ["hiro8_heal_gain"] = (0.2, 0, 1),   //   ...only when the HP after the revive beats the current HP by this share of max HP
        ["hiro8_heal_many"] = (0, 0, 1),     //   ...with several enemies left the turn may not end the fight either when one of them qualifies; checked again when an enemy dies
        ["hiro8_heal_wait"] = (0, 0, 1),     //   ...keep blocking while Majoka is short of 90 and the deck still makes Majoka (every turn more is a bigger revive)
        ["hiro8_heal_grow"] = (0, 0, 1),     //   ...also with a growing enemy (Ritual, ...) when DeathLoop is up or playable now and the enemy dies the turn after the revive
        ["hiro8_heal_boss"] = (0, 0, 2),     //   ...also in the first of two act bosses (A10 act 3), same condition as hiro8_heal_grow; 2 = every act-3 boss (test)
        ["hiro8_heal_turns"] = (20, 1, 40),  //   ...at most this many turns
        ["hiro8_heal_min"] = (4, 0, 20),     //   ...the enemy deals at least this much a turn on average
        ["hiro8_heal_safe"] = (2, 0, 10),    //   ...before DeathLoop is up: HP above this many times the biggest hit of the next turns
        ["hiro8_stall"] = (0, 0, 1),         // Hiro mahou_stall with hiro8_heal: Majoka 100 puts DeathLoop in the hand and its revive heals - HP spent on the stall comes back, so only a real risk of dying ends it
        ["hiro8_loopfix"] = (0, 0, 1),       // Hiro loop_stall: only a blow that would kill the kept enemy is forbidden; cards aimed at it may go to the other enemies (the turn was wasted)
        ["hiro8_pot"] = (0, 0, 1),           // Hiro DeathLoopPower up: a lethal hit is not lethal - last-stand / danger potions read HP + revive heal
        ["hiro8_wall"] = (0, 0, 2),          // Hiro Wall: unblocked damage becomes Vigor = damage of the next attack
        ["hiro8_pen"] = (0, 0, 2),           // Hiro PenOfHiro with DeathLoopPower up: HP below 50% / 20% after this turn = more damage on the next turns
        ["hiro2_single"] = (0, 0, 1),        // power cards whose power does not stack (StackType Single: Wall, Flux, LaboursOfHiro...): a second copy does nothing. General
        ["stance_rule"] = (0, 0, 1),         // Hiro: Ten/Jin/Chi switch stance -> rest of the set gets the new +-20% damage/block, stance card first
        ["stance_next"] = (0.5, 0, 2),       // stance_rule: weight of the stance left for next turn (x lookahead next-turn damage / block)
        ["lookahead"] = (0.5, 0, 1),           // 兩回合前瞻（模型）：下回合先手擊殺、留下的易傷／力量／虛弱；1.0：+0.49/−1.08；0.5：−0.04/+1.16/+0.21（1170 局）→ 0.5
        ["accurate_rule"] = (0.0, 0, 1),       // 奈葉香 精準：依手上槍擊傷害換算；Nanoka 2×60 −1.49/+0.68 → 關
        ["warden_rule"] = (1.0, 0, 3),         // 典獄長的號令：處刑牌 ×(1+層數)；打出號令依剩餘處刑牌數加分
        ["guillotine_rule"] = (0.0, 0, 1),     // 斷頭台處死門檻換算傷害；390 局 −1.28±0.57 → 關
        ["jigai_rule"] = (0.0, 0, 1),          // 安安 自害城：換算成敵人減力量（減傷）＋ N 點傷害；Anan 2×60 −1.09/−0.58 → 關
        ["kotodama_block"] = (1.0, 0, 1),      // 安安 寫字板：言靈花費換算格擋
        ["drawback_rule"] = (0.0, 0, 1),    // FinalCountdown / Justice / BookOfGreatOldOnes play guards
        ["fc_turns"] = (8.0, 0, 30),        // FinalCountdown: min expected remaining turns
        ["book_turns"] = (3.0, 0, 30),      // BookOfGreatOldOnes: min expected remaining turns
        ["book_rule"] = (0.0, 0, 1),        // Sanity guard + Yog-Sothoth / Cthulhu page values + Book min Kotodama
        ["book_min_x"] = (6.0, 0, 30),
        ["book_dpe"] = (0.0, 0, 30),        // Book: play only if Kotodama × damage-per-energy of pages ≥ enemies' HP + block (0 = off)
        ["self_damage"] = (0.0, 0, 3),      // self-damage cards (Suicide etc.): Damage is HP loss, not enemy damage
        ["skill_recheck"] = (1.0, 0, 1),    // re-check character skill readiness after each card play (same-turn use)
        ["w_gen"] = (0.0, 0, 3),            // play value of cards that generate other cards (quality of hover-tip cards)      // BookOfGreatOldOnes: min Kotodama (= starting Sanity)
        ["gen_cards_fix"] = (0.0, 0, 1),    // GenCards.Table: a card whose Cards var is a generation count (IceCube, MovieViewing...) is not a draw card
        ["gen_count"] = (0.0, 0, 1),        // GenValue counts generated copies (GenCards.Table) and discounts by destination pile
        ["gen_draw_disc"] = (0.6, 0, 1),    // generated into the draw pile: worth this share of a card in hand (discard pile: half of it)
        ["gen_cap"] = (5.0, 1, 10),         // at most this many generated copies are valued
        // Miria (SaekiMiria) mechanics; every one is off at 0 and checked against the character (MiriaOn)
        // Hanna (TonoHanna) mechanics; every one is off at 0 and checked against the character (HannaRules.On)
        ["hanna_miria"] = (0, 0, 2),        // MiriaPuppet: transform the worst playable cards (Strike, Defend, ...), never a Status / Curse; 2 = also looks at the turn plan (cards it plays now are kept, unless plain Strikes)
        ["hanna_miria_prio"] = (-1, -1, 5), //   ...its place in the turn (-1 = unchanged, 1 = before the other cards, 5 = last)
        ["hanna_miria_cut"] = (0.7, 0, 3),  //   ...a non-basic card is transformed only below this quality
        ["hanna_fan"] = (0, 0, 1),          // FeatherFan Lv2+: a flight card (Floating / HannaPuppet / SkyIsland) in the set makes its attacks x1.5 and is played first
        ["hanna_half"] = (0, 0, 1),         // HannaPuppet / SkyIsland halve this turn's hits, WaterWalk's Buffer stops the biggest one
        ["hanna_trig"] = (0, 0, 1),         // each puppet played triggers EmaPuppet (AoE) / CocoPuppet (Block), also for puppets played after them in the set
        ["hanna_sherry"] = (0, 0, 1),       // SherryPuppet: the next attack is played twice -> best attack of the set counts twice and is played first
        ["hanna_noah"] = (0, 0, 1),         // NoahPuppet exhausts a random hand card: played last; Weak on all enemies once AnAnPuppet was used
        ["hanna_end"] = (0, 0, 1),          // GoodnightYoungLady ends the turn: played last
        ["hanna_sewing"] = (0, 0, 3),       // Sewing makes an upgraded puppet when no puppet is left in hand (value of that card): played after the hand's puppets
        ["hanna_sky"] = (0, 0, 1),          // SkyIsland gives Majoka/20 layers (rounded down): never played for 0 layers, else valued by its layers
        ["hanna_meruru"] = (0, 0, 1),       // MeruruPuppet: held while the Exhaust pile has no Attack / Skill / Power to take back
        ["hanna_leia"] = (0, 0, 1),         // LeiaPuppet: every puppet played puts 2 Vulnerable on a random enemy -> with one enemy, puppets go before the attacks
        ["sand_keep"] = (0, 0, 30),         // The Insatiable: price per FranticEscape that a status exhauster (Thrifty, TheHighPriestess, Cooking, Omurice, Compact, EmergencySuture, FlakCannon) would take out of the fight; without Escapes the Sandpit kills
        ["tainted_set"] = (0, 0, 1),       // Infested Prism: the Tainted skills of a set raise every hit of this turn -> added to the incoming damage of the set (Block and lethal checks see it) instead of a flat price per card
        ["seq_tender"] = (0, 0, 1),         // Hunter Killer's Tender: every card played takes 1 Strength and 1 Dexterity for the rest of the turn -> the set is played hits / Block first, the other cards last, and each card is valued at its place
        ["seq_slow"] = (0, 0, 1),           // Bygone Effigy's Slow: every card played raises attack damage on it by 10% -> attacks after the other cards, the biggest one last, valued at their place
        ["common_burn"] = (0, 0, 2),        // Burn never decays (N damage every enemy turn left): cards of every character that put it on enemies (Immolation, Hanna AlisaPuppet, ...) are valued by the turns left, not a flat w_dot (Alisa and Ema have their own rules)
        ["hanna_engine"] = (0, 0, 2),       // EmaPuppet / CocoPuppet / MargoPuppet / LeiaPuppet valued by the puppets still to be played on the turns left instead of the flat power value
        ["hanna_exh"] = (0, 0, 2),          // NoahPuppet exhausts a card of the hand (random, the upgraded one by choice): the cards the set leaves in the hand are what it can hit -> price / credit of that card for the rest of the fight
        ["hanna_true"] = (0, 0, 1),         // puppets: the flat bonuses for a new kind / a glowing card / a partner are replaced by what the condition really gives (+3 Block, Weak, a free Boulders, 2 Strength, ...)
        ["hanna_anan"] = (0, 0, 20),        // AnAnPuppet (Exhaust, Strength loss this turn only) is held unless it cuts at least this much damage now
        ["miria_shard"] = (0, 0, 30),       // MindShard: counts as this much single-target damage (free attack, best of 3 offered) and is played before the other attacks
        ["miria_shard_upg"] = (4, 0, 15),   //   ...extra damage when upgraded (the offered cards are upgraded)
        ["miria_doom"] = (0, 0, 1),         // Doom on us: HP left after this turn's hits <= Doom = death at the end of the next turn (x plan_lethal_penalty)
        ["miria_true_dmg"] = (0, 0, 1),     // attack damage with our current Strength / Weak / Majoka ... (the simulator never refreshes card previews, so the planner saw base numbers)
        ["miria_true_blk"] = (0, 0, 1),     // block with our current Dexterity / Frail / NoBlock (PanicButton) ...
        ["miria_panic"] = (0, 0, 2),        // PanicButton: no block from cards for the rest of this turn and next turn -> played after the other block cards, costs next turn's block
        ["miria2_pick"] = (0, 0, 1),        // MindShard / MindExpansion offers: value of the best turn plan with the offer in hand (MindShard's is free this turn), not its isolated play value
        ["miria2_pick_q"] = (0.5, 0, 5),    //   ...weight of the offer's general quality (it stays in the deck for the rest of the fight)
        ["miria2_read"] = (0, 0, 1),        // attacks taken from the other characters: hit counts written in the card code (QuadruplePain 4, ParallelSting 2, StardustMirage 0 without sword cards), Strength of Ignite / SanFindsClue
        ["miria2_power"] = (0, -1, 2),       // her setup cards valued by what they give over the turns left (MovieNoise, CabinetExpansion, MindExpansion, MemorySharing, Friendly, Slimification, WalkingMisfortune) or at once (MovieViewing, AbsoluteCinema)
        ["miria2_heal"] = (0, 0, 2),        // Healing N restores N + (N-1) + ... HP (stacks add up, capped by the missing HP and the turns left), Poison on us costs the same way: valued like HP (PepperRamen, RomanticMovie)
        ["miria2_ramen"] = (0, 0, 1),       // PepperRamen in the deck (not Exhaust): keep the last weak enemy alive and heal up before finishing it
        ["miria2_ramen_turns"] = (12, 1, 30), //  ...for at most this many turns
        ["miria2_ramen_in"] = (12, 0, 40),  //   ...only while the enemy's attack is at most this
        ["miria2_remove"] = (0, 0, 1),      // removal (run-level check needed): Trauma right after the Strikes, before the Defends (one copy less in replayed fights: Trauma +.025 +- .016, Strike +.025 +- .012, Defend +.004)
        ["miria2_nudge"] = (0, 0, 3),       // pick (run-level check needed): scale of Miria2Nudge (run value of a forced copy vs pick rate, by act)
        ["miria2_ramen_pick"] = (0, 0, 3),  // pick / upgrade (run-level check needed): first PepperRamen and its upgrade, for miria2_ramen
        ["miria2_upg"] = (0, 0, 1),         // upgrade choice (run-level check needed): order measured by upgrading one copy in replayed fights (Miria2Upg) instead of the static score; MindShard and Sabotage first
        ["miria_pick"] = (0, 0, 20),        // MindShard / MindExpansion offers: penalty for a card whose own play condition is not met now (MagicianRed needs 4 Fireball Swarm, ...)
        ["miria_doom_cost"] = (0, 0, 10),   // self-Doom card (NarehateFeeding): cost by the margin (expected HP later - Doom) instead of a flat cost per stack; Doom only lasts the fight
        ["miria_doom_margin"] = (15, 1, 60), //  ...free above this margin, full cost at 0
        ["miria_endturn"] = (0, 0, 1),      // Plating (block before the enemy turn) and Unlucky (blockable hit at turn end) enter the block math; Poison / Burn on us the lethal check
        ["miria_thorns"] = (0, 0, 1),       // Thorns: damage reflected by the set's own attack hits counts in the lethal check
        ["miria_slam"] = (0, 0, 1),         // Miria BodySlam: after the block cards, damage includes their block; its self-Vulnerable raises this turn's hits x1.5
        ["miria_law"] = (0, 0, 1),          // LawKnower on: each power stack a card gives us is that much block
        ["miria_luck"] = (0, 0, 1),         // LuckTransfer: x4 copy valued by the real effect of each debuff, played last
        ["miria_sentence"] = (0, 0, 1),     // UnjustSentence: the other single-target attacks of the set deal double damage
        ["miria_bomb"] = (0, 0, 1),         // BombDefusalMaster: permanent -X Strength on its target
        ["miria_share"] = (0, 0, 1),        // TraumaSharing: skipped when it does nothing (one enemy, or no debuffs on the enemies)
        ["miria_cinema"] = (0, 0, 1),       // AbsoluteCinema before MovieViewing (it only affects the next generated movie)
        // cards of another character (study 12/23, XcRules.cs): vanilla characters' and other Manosaba characters' cards in our hands
        ["xc_cards"] = (0, 0, 1),           // another Manosaba character's card is read with that character's own rules (leia_*, mago_*, alisa_* ... values of its policy_char)
        ["xc_play"] = (0, 0, 1),            // vanilla characters' cards: orbs (1 slot), Osty, Shivs, Souls, Forge, energy next turn; a card that does nothing for us is not played
        ["xc_vars"] = (0, 0, 1),            // vanilla characters' cards: variables that are a threshold / later gain / generation count are not read as energy, draw or damage
        ["xc_fx"] = (0, 0, 1),              // measured effects of a foreign card: the other characters' measurements when ours are missing
        ["xc_use"] = (0, 0, 1),             // pick: foreign card x how far it works with our deck and relics (stars, orbs, Osty, bullets, Kotodama ...)
        ["xc_native"] = (0, 0, 1),          // pick: another Manosaba character's card without a value of ours: that character's simulated value (weight) instead of the text score
        ["xc_select"] = (0, 0, 1),          // choose-a-card screens: options that cannot be played now or do nothing go last; Sea Glass takes every card worth taking
        ["self_doom"] = (1.0, 0, 1),        // 自身災厄打出後會 ≥ 生命 → 不打
        ["intangible_block"] = (1.0, 0, 1),     // 自身無實體牌換算成擋下本回合來襲傷害
        ["w_guilt"] = (0.05, 0, 2),             // Ema 罪惡每層價值；0.3 在 4×60 局平均 −0.4（−0.97/+2.86/−3.30/−0.13）→ 維持 0.05（同 w_var_other）
        ["ema_search_play"] = (0.0, 0, 3),      // A/B 2×60 −0.73/−0.57 → 關閉；Ema 搜查時間中每打一張牌的加分（推進 Raw Tell Owk）     // Ema 出示證據：從百科選證據依打出價值（0 = 只看品質）       // 可可：I want to play a game 生效時保留 PLAY蝦咪GAME，魔女化本回合結束將達 150 才打出解除
        ["rest_relic_opts"] = (1.0, 0, 1),     // 休息處使用遺物選項：孵蛋 > 挖掘 > 舉重 > 烹飪（≥2 張爛牌）> 鍛造；需要回血時無休息則用 MEND
        ["potion_effect"] = (1.0, 0, 1),       // 藥水只在有實際效果時喝（PotionRules.Effective），減傷藥水打威脅最高者
        ["status_clear"] = (0.5, 0, 3),         // 可打出且會消耗的狀態／詛咒牌（黏液 Slimed）：用剩餘能量打掉，本場不再抽到
        ["pre_turn_dot"] = (1.0, 0, 1),         // 敵人行動前的傷害（毒、灼燒：敵方回合開始；災厄：我方回合結束）足以致死 → 視為已擊殺，不再投入攻擊與格檔
        ["shop_gold_value"] = (0.004, 0, 0.03), // 商店買卡的金幣機會成本（每枚金幣；之後沒有商店時為 0）
        ["pp_death_model"] = (1.0, 0, 1),       // 路線規劃：戰鬥損失視為常態分布，依死亡機率扣分（取代「平均損失 < HP 就當沒事」）
        ["pp_loss_sd"] = (0.6, 0, 2),           // 單場損失標準差 = pp_loss_sd × 平均損失 + 0.04
        ["pp_death_cost"] = (100.0, 0, 300),    // 死亡的代價（與舊模型的 −100 相同尺度）
    };

    public Dictionary<string, double> P { get; } = Spec.ToDictionary(kv => kv.Key, kv => kv.Value.def);
    public double this[string k] => P[k];

    /// <summary>搜尋變體用：有藥水就用。</summary>
    public bool PotionLiberal;
    /// <summary>搜尋變體用：沒有即時效果（延遲／佈局型）的卡加分。</summary>
    public double DelayedBonus;

    Policy? burnP;
    public Policy Clone() { var p = new Policy { PotionLiberal = PotionLiberal, DelayedBonus = DelayedBonus }; foreach (var kv in P) p.P[kv.Key] = kv.Value; return p; }

    /// <summary>各角色的參數覆寫（policy_char.json：角色 → 參數 → 值），由各角色分別調參得到。</summary>
    public static Dictionary<string, Dictionary<string, double>>? CharOverrides;

    sealed class StallState { public int Turn = -1, StartTurn = -1, LastHp = -1; public bool Active, Aborted; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, StallState> StallStates = new();
    static readonly HashSet<string> NoStallPowers = new() { "EscapeArtistPower", "ThieveryPower", "SandpitPower", "RitualPower", "DemonFormPower", "HeistPower", "SurprisePower" };

    /// <summary>
    /// meruru_stall (user play 12/12): Meruru with a potion engine power, one enemy left that hits for little and does not
    /// scale -> do not kill it yet; block and drink potions until HP is near full, then finish it. Ends when HP stops rising,
    /// after stall_turns turns, or once the enemy hits harder.
    /// </summary>
    /// <summary>The stall state Stalling decided for the current turn (no recompute).</summary>
    public static bool StallActive(ICombatState combat) => StallStates.TryGetValue(combat, out var st) && st.Active;

    /// <summary>miria2_ramen: PepperRamen is not exhausted, so with one weak enemy left she can heal to full before finishing it.</summary>
    bool RamenStall(Player player, ICombatState combat, int turn)
    {
        if (player.RunState.Players.Count > 1 || player.PlayerCombatState is not { } pcs) return false;
        var st = StallStates.GetOrCreateValue(combat);
        if (st.Turn == turn) return st.Active;
        st.Turn = turn;
        var c = player.Creature;
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        int incoming = IncomingDamage(player, combat);
        bool ok = !st.Aborted && alive.Count == 1 && combat.Encounter?.RoomType is not (MegaCrit.Sts2.Core.Rooms.RoomType.Boss or MegaCrit.Sts2.Core.Rooms.RoomType.Elite)
                  && FutureAttacks(alive[0], player, 4).Average() <= this["miria2_ramen_in"] && alive[0].CurrentHp <= 2.5 * PerTurnDamage(pcs) && pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k.GetType().Name == "PepperRamen")
                  && c.CurrentHp < c.MaxHp - this["stall_margin"]
                  && incoming <= this["miria2_ramen_in"] && incoming < c.CurrentHp && Growth(alive[0]).growth <= 0
                  && !alive[0].Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name));
        // LastHp = HP when the stall began: stop for good when it does not pay or takes too long
        if (ok && st.StartTurn >= 0 && (c.CurrentHp < st.LastHp - 8 || turn - st.StartTurn >= this["miria2_ramen_turns"])) { st.Aborted = true; ok = false; }
        if (ok && st.StartTurn < 0) { st.StartTurn = turn; st.LastHp = c.CurrentHp; }
        st.Active = ok;
        if (Trace && ok) Console.WriteLine($"      [stall] T{turn} HP {c.CurrentHp}/{c.MaxHp} enemy {alive[0].Monster?.GetType().Name} {alive[0].CurrentHp} incoming {incoming}");
        return ok;
    }

    public bool Stalling(Player player, ICombatState combat, int turn)
    {
        if (this["miria2_ramen"] > 0 && MiriaOn(player)) return RamenStall(player, combat, turn);
        if (this["meruru_stall"] <= 0 || !MeruruOn(player) || player.Character?.GetType().Name != "HikamiMeruru") return false;
        var st = StallStates.GetOrCreateValue(combat);
        if (st.Turn == turn) return st.Active;
        st.Turn = turn;
        var c = player.Creature;
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        int incoming = IncomingDamage(player, combat);
        bool engine = c.Powers.Any(pw => pw.GetType().Name is "PotionFactoryPower" or "AutomatedPotionMixPower");
        // meruru_stall 2 (user 12/13 Toadpoles): no engine yet, but heal makers in the deck (PotionSelect pairs, QuickHeal)
        bool noEngine = !engine && this["meruru_stall"] >= 2
                        && player.Deck.Cards.Any(k => k.GetType().Name is "PotionSelect" or "QuickHeal");
        if (noEngine && st.Active && turn - st.StartTurn >= this["stall_turns_ne"]) { st.Aborted = true; st.Active = false; return false; }
        engine |= noEngine;
        // meruru_stall 3 (user 12/13: "with a Catalyst, stall"): Catalyst held and a PainKiller source -> stall even in a
        // one-enemy hallway fight and against a slowly growing enemy, until the Greater PainKiller is made (Catalyst used)
        bool cat = this["meruru_stall"] >= 3 && player.Potions.Any(p => p.GetType().Name == "Catalyst")
                   && (player.Potions.Any(p => p.GetType().Name.Contains("PainKiller"))
                       || player.PlayerCombatState is { } pcsSt && pcsSt.Hand.Cards.Concat(pcsSt.DrawPile.Cards).Any(k => k.GetType().Name == "PotionSelect"))
                   && c.MaxHp - c.CurrentHp >= 8;
        // user: "when the minions are down to one" - fights that started with several enemies, not a lone boss / elite in a quiet turn
        int startEnemies = 0;
        try { startEnemies = combat.Encounter?.MonstersWithSlots.Count ?? 0; } catch { }
        bool ok = !st.Aborted && engine && alive.Count == 1 && (cat || Math.Max(startEnemies, combat.Enemies.Count) >= 2)
                  && combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Boss
                  && (!cat || combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Elite)
                  && c.CurrentHp < c.MaxHp - this["stall_margin"]
                  && incoming <= this["stall_max_in"] && (cat || Growth(alive[0]).growth <= 0)
                  && !alive[0].Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name))
                  && !combat.Enemies.Any(e => e.Powers.Any(pw => pw.GetType().Name == "SandpitPower"));
        if (ok && st.Active)
        {
            // losing ground or too long: stop for the rest of the fight
            if (c.CurrentHp < st.LastHp - 2 || turn - st.StartTurn >= this["stall_turns"]) { st.Aborted = true; ok = false; }
        }
        if (ok && !st.Active) st.StartTurn = turn;
        st.Active = ok;
        st.LastHp = c.CurrentHp;
        if (Trace && ok) Console.WriteLine($"      [stall] T{turn} HP {c.CurrentHp}/{c.MaxHp} enemy {alive[0].Monster?.GetType().Name} {alive[0].CurrentHp} incoming {incoming}");
        return ok;
    }

    sealed class Mer2State { public int Turn = -1, StartTurn = -1, CheckTurn, Peak; public readonly Dictionary<Creature, int> Str0 = new(); public double CheckVal; public bool Active, Aborted; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, Mer2State> Mer2States = new();
    /// <summary>The stall state Mer2Stall decided for the current turn (no recompute).</summary>
    public static bool Mer2Active(ICombatState combat) => Mer2States.TryGetValue(combat, out var st) && st.Active;

    /// <summary>Rough HP worth of a held potion while stalling (progress check, what to give up first).</summary>
    public static double Mer2Worth(PotionModel p)
    {
        string n = p.GetType().Name;
        return n.StartsWith("Greater") || n == "Tredecim" ? 10 : n.StartsWith("Lesser") ? 1.5 : n == "Catalyst" ? 4 : 5;
    }

    /// <summary>
    /// One weak enemy left in a hallway fight: Meruru makes potions every deck cycle (PotionSelect, engine powers, Cauldron), so each
    /// further turn is worth HP and potions. Reasons to keep it alive: meruru2_farm (HP missing / empty slots), meruru2_stall (Majoka 100
    /// puts GrandHeal in the deck), meruru2_wait (GrandHeal still in a pile and its HP missing).
    /// </summary>
    public bool Mer2Stall(Player player, ICombatState combat, int turn)
    {
        if (this["meruru2_stall"] <= 0 && this["meruru2_wait"] <= 0 && this["meruru2_farm"] <= 0 && this["mer8_farm"] <= 0 || player.RunState.Players.Count > 1
            || player.Character?.GetType().Name != "HikamiMeruru" || player.PlayerCombatState is not { } pcs) return false;
        var st = Mer2States.GetOrCreateValue(combat);
        var c = player.Creature;
        int missing = c.MaxHp - c.CurrentHp;
        if (st.Turn == turn) return st.Active;
        st.Turn = turn;
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        // an enemy that has gained Strength or calls others in is no harmless one
        foreach (var e in alive)
        {
            int str = HasPwAmt(e, "StrengthPower");
            if (!st.Str0.TryAdd(e, str) && str > st.Str0[e] && alive.Count == 1) st.Aborted = true;
            if (alive.Count == 1 && e.Monster?.NextMove?.Intents.Any(k => k.GetType().Name.Contains("Summon")) == true) st.Aborted = true;
        }
        if (st.Aborted) return st.Active = false;
        if (alive.Count != 1 || turn > 45
            // TheGambit: any unblocked attack damage kills
            || player.Deck.Cards.Any(k => k.GetType().Name == "TheGambit") || c.Powers.Any(pw => pw.GetType().Name == "TheGambitPower")
            || combat.Encounter?.RoomType is MegaCrit.Sts2.Core.Rooms.RoomType.Boss or MegaCrit.Sts2.Core.Rooms.RoomType.Elite
            || Growth(alive[0]).growth > 0 || alive[0].Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name))) return st.Active = false;
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        int majoka = MajokaOf(player);
        bool engine = c.Powers.Any(pw => pw.GetType().Name is "PotionFactoryPower" or "AutomatedPotionMixPower");
        double avg = FutureAttacks(alive[0], player, 6).Average() - (st.Active ? 1 : 0);   // started: small swings of the move pattern do not end it
        int unmet = Math.Max(0, IncomingDamage(player, combat) - c.Block);
        int spent = st.StartTurn < 0 ? 0 : turn - st.StartTurn;
        bool safe = c.CurrentHp > 0.25 * c.MaxHp && unmet < 0.5 * c.CurrentHp;

        double perTurn = all.Count == 0 ? 0 : all.Sum(k => MajokaGain(k)) * 5.0 / all.Count;
        // what one turn can stop: Block of 5 of the deck's cards (PotionSelect pair = 12, CollectPotions 5, QuickHeal + its heal), 6 per 1 energy at
        // most, and the potions the engine powers make
        double cap = all.Count == 0 ? 0 : Math.Min(6.0 * 3, all.Sum(k => k.GetType().Name switch { "PotionSelect" => 12, "CollectPotions" => 5, "GrandHeal" => 0,
            _ => k.EnergyCost.CostsX ? 0 : (Var(k, "Block") + (k.GetType().Name == "QuickHeal" ? Var(k, "Heal") : 0)) / Math.Max(1, k.EnergyCost.GetResolved() - 1) }) * 5.0 / all.Count);
        foreach (var pw in c.Powers) cap += pw.GetType().Name switch { "AutomatedPotionMixPower" => 3.0 * pw.Amount, "PotionFactoryPower" => 4.0 * pw.Amount, _ => 0 };
        if (HasPwAmt(c, "FrailPower") > 1) cap *= 0.85;
        bool stock = false;
        if (this["mer8_farm"] > 0 && StockWant(player, combat) && c.CurrentHp >= this["mer8_farm_hp"] * c.MaxHp && spent < this["mer8_farm_turns"]
            && (engine || all.Any(k => k.GetType().Name is "PotionSelect" or "CollectPotions")))
        {
            double blk5 = Math.Min(18, all.Sum(k => k.EnergyCost.CostsX ? 0 : (Var(k, "Block") + (k.GetType().Name == "QuickHeal" ? Var(k, "Heal") : 0)) / Math.Max(1, k.EnergyCost.GetResolved() - 1)) * 5.0 / all.Count);
            foreach (var pw in c.Powers) blk5 += pw.GetType().Name switch { "AutomatedPotionMixPower" => 3.0 * pw.Amount, "PotionFactoryPower" => 4.0 * pw.Amount, _ => 0 };
            stock = avg <= this["mer8_farm_k"] * blk5 && st.Peak - c.CurrentHp <= this["mer8_farm_loss"];
        }
        bool chase = this["meruru2_stall"] > 0 && !HasMahou(player) && majoka < 100 && avg <= this["meruru2_stall_k"] * cap && perTurn > 0
                     && (100 - majoka) / perTurn <= this["meruru2_stall_turns"] - spent && st.Peak - c.CurrentHp <= this["meruru2_stall_hp"];
        if (chase && spent >= 5)
        {   // at the rate HP was lost so far the rest of the way must stay within the budget
            double lost = Math.Max(0, st.Peak - c.CurrentHp);
            if (lost + lost / spent * (100 - majoka) / perTurn > this["meruru2_stall_hp"] + 5) chase = false;
        }
        bool wait = this["meruru2_wait"] > 0 && missing >= 12 && all.Any(k => k.GetType().Name == "GrandHeal")
                    && avg <= 1.2 * cap && spent <= this["meruru2_wait_turns"];
        bool farm = this["meruru2_farm"] > 0 && spent < this["meruru2_farm_turns"] && st.Peak - c.CurrentHp <= 9
                    && avg <= this["meruru2_farm_k"] * cap
                    && (engine || all.Any(k => k.GetType().Name is "PotionSelect" or "CollectPotions" or "QuickHeal"))
                    && (missing >= this["meruru2_farm_miss"] || this["meruru2_farm"] >= 2
                        && player.Potions.Count(p => !p.GetType().Name.StartsWith("Lesser") && p.GetType().Name != "Catalyst") < player.MaxPotionCount);
        double val = c.CurrentHp + player.Potions.Sum(Mer2Worth);
        if (farm && st.Active && turn - st.CheckTurn >= this["meruru2_farm_check"])
        {
            if (val < st.CheckVal + 2) { farm = false; if (!chase) st.Aborted = true; }
            st.CheckTurn = turn; st.CheckVal = val;
        }
        bool ok = safe && !st.Aborted && (chase || wait || farm || stock);
        if (st.Peak - c.CurrentHp > 20) st.Aborted = true;
        if (ok && st.StartTurn < 0) { st.StartTurn = st.CheckTurn = turn; st.CheckVal = val; }
        if (ok) st.Peak = Math.Max(st.Peak, c.CurrentHp);
        st.Active = ok;
        if (Trace && ok) Console.WriteLine($"      [mkstall] T{turn} majoka {majoka} HP {c.CurrentHp} enemy {alive[0].Monster?.GetType().Name} {alive[0].CurrentHp} avg {avg:F1} cap {cap:F1} chase {chase} wait {wait} farm {farm} stock {stock}");
        return ok;
    }

    /// <summary>
    /// meruru2_throw: potions to discard at the end of the turn's cards while PotionThrow is up. Every potion if the throws finish the
    /// fight; else lone lesser Strength / heals, and (2) the least useful ones the engine's next potions would push out.
    /// </summary>
    public List<PotionModel> ThrowPotions(Player player, ICombatState combat)
    {
        var res = new List<PotionModel>();
        int n = HasPwAmt(player.Creature, "PotionThrowPower");
        if (this["meruru2_throw"] <= 0 || n <= 0 || player.Character?.GetType().Name != "HikamiMeruru" || Mer2Active(combat)) return res;
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        if (alive.Count == 0) return res;
        var pots = player.Potions.Where(p => p.GetType().Name is not ("Tredecim" or "VitalPotion")).OrderBy(Mer2Worth).ToList();
        double per = 5.0 * n * RelicRules.MajokaMultiplier(MajokaOf(player));
        if (alive.Count == 1 && alive[0].CurrentHp + alive[0].Block <= per * pots.Count(p => !p.GetType().Name.StartsWith("Greater")))
            return pots.Where(p => !p.GetType().Name.StartsWith("Greater")).ToList();
        res.AddRange(pots.Where(p => p.GetType().Name is "LesserFlexPotion" or "LesserPainKillerPotion"));
        if (this["meruru2_throw"] >= 2)
        {
            int make = player.Creature.Powers.Where(pw => pw.GetType().Name is "PotionFactoryPower" or "AutomatedPotionMixPower").Sum(pw => (int)pw.Amount);
            int need = make - (player.MaxPotionCount - player.Potions.Count()) - res.Count;
            foreach (var p in pots.Where(p => !res.Contains(p) && !p.GetType().Name.StartsWith("Greater")).Take(Math.Max(0, need)).ToList()) res.Add(p);
        }
        return res;
    }

    /// <summary>Potions while stalling: block that is needed now, heals that fit; Strength / damage / debuffs stay for the next big fight.</summary>
    List<PotionModel> Mer2StallPotions(List<PotionModel> pots, Player player, int unmet, int missing, bool freeOne)
    {
        double Need(PotionModel p)
        {
            double block = PVar(p, "Block"), heal = PVar(p, "Heal"); bool lesser = p.GetType().Name.StartsWith("Lesser");
            if (block > 0) return unmet >= this["potion_block_leak"] * block ? 2 + block / 10 : 0;
            if (heal > 0) return missing >= heal && (!lesser || this["mer8_farm"] > 0 || player.MaxPotionCount - player.Potions.Count() <= 1) ? 1 + heal / 10 : 0;
            return 0;
        }
        if (freeOne) return pots.OrderByDescending(Need).ThenBy(Mer2Worth).Take(1).ToList();
        return pots.Where(p => Need(p) > 0).OrderByDescending(Need).ToList();
    }

    sealed class CatDelayState { public int Turn = -1; public bool Active, Used; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, CatDelayState> CatDelayStates = new();

    /// <summary>
    /// cat_delay (user 12/13, confirmed "with a Catalyst I stall"): Meruru holds a Catalyst, one enemy is left in a hallway fight,
    /// HP is 12+ below max, PotionSelect comes next turn for sure (draw pile no bigger than the draw, or in hand but this turn's
    /// energy cannot pay for it) and this turn's hand blocks the whole attack -> skip attacks for ONE turn, so next turn
    /// PotionSelect -> PainKiller pair -> + Catalyst -> Greater PainKiller (12 HP) fits in the finishing turn.
    /// </summary>
    public bool CatDelay(Player player, ICombatState combat, int turn)
    {
        if (this["cat_delay"] <= 0 || player.Character?.GetType().Name != "HikamiMeruru" || player.PlayerCombatState is not { } pcs) return false;
        var st = CatDelayStates.GetOrCreateValue(combat);
        if (st.Turn == turn) return st.Active;
        st.Turn = turn;
        st.Active = false;
        if (st.Used) return false;
        var c = player.Creature;
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        if (alive.Count != 1 || combat.Encounter?.RoomType is MegaCrit.Sts2.Core.Rooms.RoomType.Elite or MegaCrit.Sts2.Core.Rooms.RoomType.Boss) return false;
        if (c.MaxHp - c.CurrentHp < this["cat_delay_min"] || !player.Potions.Any(p => p.GetType().Name == "Catalyst")) return false;
        if (!player.HasOpenPotionSlots) return false;
        if (alive[0].Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name))) return false;
        int energy = pcs.Energy;
        bool psHand = pcs.Hand.Cards.Any(k => k.GetType().Name == "PotionSelect");
        bool psNext = !psHand && pcs.DrawPile.Cards.Count <= 5 && pcs.DrawPile.Cards.Any(k => k.GetType().Name == "PotionSelect");
        if (!psNext && !(psHand && energy < 3)) return false;
        // this turn's hand must block the whole attack (block cards by block per energy)
        int need = Math.Max(0, IncomingDamage(player, combat) - c.Block);
        int blk = 0, e = energy;
        foreach (var k in pcs.Hand.Cards.Where(k => k.Type != CardType.Attack && Var(k, "Block") > 0 && k.CanPlay(out _, out _))
                     .OrderByDescending(k => Var(k, "Block") / Math.Max(0.5, k.EnergyCost.GetResolved())))
        {
            int cost = Math.Max(0, k.EnergyCost.GetResolved());
            if (cost > e) continue;
            e -= cost; blk += (int)Var(k, "Block");
        }
        if (blk < need) return false;
        st.Active = st.Used = true;
        if (Trace) Console.WriteLine($"      [cat_delay] T{turn} HP {c.CurrentHp}/{c.MaxHp} enemy {alive[0].Monster?.GetType().Name} {alive[0].CurrentHp} need {need} blk {blk}");
        return true;
    }

    sealed class MkStallState { public int Left, Turn = -1, StartTurn = -1, StartHp = -1; public bool Active, Aborted; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, MkStallState> MkStallStates = new();

    /// <summary>
    /// mahou_stall (user's Meruru: Majoka 100 in one fight puts GrandHeal in the deck for good): while the deck has no Mahou
    /// card, one weak non-scaling enemy is left (not a boss) and the deck's Majoka sources can reach 100 within mahou_stall_turns,
    /// do not kill it; play Majoka cards and block. Stops at Majoka 100, after the turn limit, or once mahou_stall_hp HP is lost.
    /// </summary>
    public bool MajokaStall(Player player, ICombatState combat, int turn)
    {
        bool party = player.RunState.Players.Count > 1;
        if (this["mahou_stall"] <= 0 || HasMahou(player) || player.Creature.IsDead || party && (this["mp_mahou"] <= 0 || !IsHiro(player) || player.RunState.Players.Count(IsHiro) > 1)) return false;
        var st = MkStallStates.GetOrCreateValue(combat);
        int left = party ? combat.Enemies.Count(e => e.IsAlive) : 0;      // in a party the others may kill all but one during the turn
        if (st.Turn == turn && st.Left == left) return st.Active;
        st.Turn = turn; st.Left = left;
        var c = player.Creature;
        var pcs = player.PlayerCombatState;
        int majoka = MajokaOf(player);
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        bool h8 = this["hiro8_stall"] > 0 && this["hiro8_heal"] > 0 && IsHiro(player);
        if (h8 && !st.Aborted && pcs != null && majoka < 100 && alive.Count == 1 && combat.Encounter?.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Monster
            && !alive[0].Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name) || pw.GetType().Name is "PaperCutsPower" || pw.ShouldStopCombatFromEnding()) && Growth(alive[0]).growth <= 0 && !Summons(alive[0]))
        {
            var piles = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
            var fut = FutureAttacks(alive[0], player, 4);
            double per = piles.Sum(k => MajokaGain(k)) * 5.0 / Math.Max(5, piles.Count) + PowerAmt(c, "PrisonPower"), blk = 0.5 * PerTurnBlock(pcs);
            double turns = per <= 0 ? 99 : (100 - majoka) / per;
            // HP lost until Majoka 100, and the biggest hit of the turns ahead must leave Hiro alive
            double need = Math.Max(1.3 * Math.Max(fut[0], fut[1]), (st.Active ? 0.6 : 0.8) * turns * Math.Max(0, fut.Average() - blk) + 0.1 * c.MaxHp);
            bool go = turns <= this["mahou_stall_turns"] - (st.Active ? turn - st.StartTurn : 0) && c.CurrentHp > need && turn < 40;
            if (go && !st.Active) { st.StartTurn = turn; st.StartHp = c.CurrentHp; }
            if (!go && st.Active) st.Aborted = true;
            st.Active = go;
            if (Trace) Console.WriteLine($"      [mkstall8] T{turn} go {go} majoka {majoka} HP {c.CurrentHp} need {need:F0} turns {turns:F1} enemy {alive[0].Monster?.GetType().Name} {alive[0].CurrentHp}");
            return go;
        }
        bool ok = !st.Aborted && pcs != null && majoka < 100 && alive.Count == 1
                  && combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Boss && (this["hiro2_stall_dmg"] <= 0 || combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Elite)
                  && IncomingDamage(player, combat) <= this["stall_max_in"] && Growth(alive[0]).growth <= 0
                  && !alive[0].Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name))
                  && c.CurrentHp > 0.35 * c.MaxHp;
        if (ok)
        {
            // Majoka per turn: the deck's Majoka spread over its cards, about 5 drawn a turn
            var all = pcs!.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
            double perTurn = all.Count == 0 ? 0 : all.Sum(k => MajokaGain(k)) * 5.0 / all.Count;
            ok = perTurn > 0 && (100 - majoka) / perTurn <= this["mahou_stall_turns"] - (st.Active ? turn - st.StartTurn : 0);
            // every attack hits every player: the others must be able to wait
            if (ok && party)
            {
                double avg = FutureAttacks(alive[0], player, 4).Average(), t = (100 - majoka) / perTurn;
                ok = combat.Players.Where(m => m != player && !m.Creature.IsDead).All(m => m.PlayerCombatState is { } mp && m.Creature.CurrentHp > 0.35 * m.Creature.MaxHp
                    && t * Math.Max(0.1 * avg, avg - 0.8 * FullBlock(mp)) <= (st.Active ? 1.3 : 1) * this["mp_mahou_cost"] * m.Creature.MaxHp);
            }
        }
        if (ok && st.Active && st.StartHp - c.CurrentHp > this["mahou_stall_hp"]) { st.Aborted = true; ok = false; }
        if (ok && !st.Active) { st.StartTurn = turn; st.StartHp = c.CurrentHp; }
        st.Active = ok;
        if (Trace && ok) Console.WriteLine($"      [mkstall] T{turn} majoka {majoka} HP {c.CurrentHp} enemy {alive[0].Monster?.GetType().Name} {alive[0].CurrentHp}");
        return ok;
    }

    /// <summary>
    /// loop_stall (Hiro, user idea 12/17): with DeathLoopPower up, dying revives at min(Majoka,100)% max HP. When that heal beats
    /// the current HP by loop_gain x max HP, pick one attacker to keep alive (killable later: HP <= loop_kill x our per-turn
    /// damage, not scaling; the lowest-HP one), the "loop target". Other enemies are still fought; the target is not hit and
    /// nothing is blocked, so a hit lands the lethal blow, Hiro revives near full and then finishes the target. Stops once
    /// revived (power gone), after loop_turns turns, or when no enemy qualifies.
    /// </summary>
    sealed class LoopState { public int Turn = -1, StartTurn = -1; public bool Aborted; public Creature? Target; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, LoopState> LoopStates = new();
    public Creature? LoopTarget(Player player, ICombatState combat, int turn)
    {
        if (this["loop_stall"] <= 0 || player.RunState.Players.Count > 1) return null;
        var st = LoopStates.GetOrCreateValue(combat);
        if (st.Turn == turn) return st.Target;
        st.Turn = turn;
        var c = player.Creature;
        var pcs = player.PlayerCombatState;
        double heal = c.MaxHp * Math.Min(100, MajokaOf(player)) / 100.0;
        // loop_majoka: the heal reads Majoka at death; count the Majoka cards in hand that can still be played first
        if (this["loop_majoka"] > 0 && pcs != null)
            heal = c.MaxHp * Math.Min(100, MajokaOf(player) + pcs.Hand.Cards.Where(k => k.CanPlay()).Sum(k => MajokaGain(k))) / 100.0;
        Creature? tgt = null;
        bool stalling = st.Target != null && st.StartTurn >= 0;
        bool dl = c.Powers.Any(pw => pw.GetType().Name == "DeathLoopPower" && pw.Amount >= 1);
        if (!st.Aborted && pcs != null && dl)
        {
            double kill = this["loop_kill"] * Math.Max(1, PerTurnDamage(pcs));
            bool Ok(Creature e) => e.IsAlive && ThreatOf(e, player) > 0 && Growth(e).growth <= 0
                && !e.Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name)) && e.CurrentHp + e.Block <= kill;
            if (stalling)
                // trace 12/17 (Owl Magistrate): the enemy buffed one turn, the stall ended and the fight was won at 7 HP instead of
                // reviving. Once started, keep the same target until the revive (power gone), its death or the turn limit.
                tgt = st.Target!.IsAlive ? st.Target : null;
            else if (heal >= c.CurrentHp + this["loop_gain"] * c.MaxHp
                && (this["loop_boss"] > 0 || combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Boss)
                && IncomingDamage(player, combat) > 0
                // trace 12/17: stalls at HP 36 vs 13 incoming wasted turns and HP without dying. Start only when the hits (minus
                // the dog that takes them first) finish Hiro within loop_die turns.
                && c.CurrentHp + c.Block + DogHp(pcs) <= this["loop_die"] * IncomingDamage(player, combat)
                // ...and the whole rest of the fight is short (the revive is the fight's insurance: used up on 3 Exoskeletons or
                // Living Shield + Turret Operator, Hiro then died later in the same fight)
                && combat.Enemies.Where(e => e.IsAlive).Sum(e => e.CurrentHp + e.Block) <= kill)
                tgt = combat.Enemies.Where(Ok).OrderBy(e => e.CurrentHp + e.Block).FirstOrDefault();
        }
        if (tgt != null && st.StartTurn >= 0 && turn - st.StartTurn >= this["loop_turns"]) { st.Aborted = true; tgt = null; }
        if (tgt != null && st.StartTurn < 0) st.StartTurn = turn;
        st.Target = tgt;
        if (Trace && tgt != null) Console.WriteLine($"      [loopstall] T{turn} HP {c.CurrentHp}/{c.MaxHp} heal {heal:F0} keep {tgt.Monster?.GetType().Name} {tgt.CurrentHp}");
        return tgt;
    }

    /// <summary>Another boss waits behind this one (A10: two bosses in act 3), so the HP left still counts.</summary>
    bool BossFollows(Player player)
    {
        if (player.RunState is not MegaCrit.Sts2.Core.Runs.RunState rs || rs.CurrentActIndex < 2) return false;
        if (this["hiro8_heal_boss"] >= 2) return true;
        try { return rs.Map.SecondBossMapPoint is { } sb && rs.CurrentMapCoord != sb.coord; } catch { return false; }
    }
    static bool Summons(Creature e)
    {
        try
        {
            return e.Monster?.MoveStateMachine?.States.Values.OfType<MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState>()
                .Any(m => m.Intents.Any(i => i.GetType().Name is "SummonIntent" or "EscapeIntent" or "DeathBlowIntent")) == true;
        }
        catch { return false; }
    }
    sealed class HealState { public int Turn = -1, StartTurn = -1; public bool Active, Aborted, WasUp, Want, Had; public int Alive; public double Keep, Per, TDl, Big; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, HealState> HealStates = new();
    /// <summary>The state HealStall decided for the current turn (no recompute).</summary>
    public static bool HealActive(ICombatState combat) => HealStates.TryGetValue(combat, out var st) && st.Active;
    /// <summary>HP the last enemy should keep while the party waits for Hiro's revive (HealStall); 0 = no wait. Want: do not finish the last one with an area attack.</summary>
    public static double HealKeep(ICombatState combat) => HealStates.TryGetValue(combat, out var st) && !st.Aborted ? st.Active ? Math.Max(1, st.Keep) : st.Want ? 1 : 0 : 0;

    /// <summary>Block of an average turn when everything goes into it: five cards of the deck, the block cards among them, limited by the energy.</summary>
    static double FullBlock(PlayerCombatState pcs)
    {
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        var b = all.Select(k => (b: Var(k, "Block") + Var(k, "CalculatedBlock"), c: Math.Max(0, k.EnergyCost.CostsX ? 3 : k.EnergyCost.GetResolved()))).Where(x => x.b > 0).ToList();
        if (b.Count == 0) return 0;
        double drawn = 5.0 * b.Count / all.Count, cost = b.Average(x => x.c), energy = Math.Max(1, pcs.MaxEnergy);
        return b.Average(x => x.b) * (cost <= 0 ? drawn : Math.Min(drawn, energy / cost));
    }

    /// <summary>
    /// hiro8_heal: DeathLoopPower turns the lethal hit into HP = min(Majoka, 100)% of max HP, whatever HP was left before. With one
    /// weak, not growing enemy left the fight is not finished: DeathLoop goes down, Majoka is built up, and Hiro takes the hits until the
    /// revive; then the enemy is killed. 0 = no, 1 = DeathLoop not up yet (block, find it), 2 = up (build Majoka, take the hits).
    /// </summary>
    public int HealStall(Player player, ICombatState combat, int turn)
    {
        if (this["hiro8_heal"] <= 0 || !IsHiro(player) || player.PlayerCombatState is not { } pcs) return 0;
        if (player.RunState.Players.Count > 1 && (this["mp_heal"] <= 0 || player.RunState.Players.Count(IsHiro) > 1)) return 0;
        var st = HealStates.GetOrCreateValue(combat);
        var me = player.Creature;
        bool up = HasPw(me, "DeathLoopPower");
        if (st.Active && st.WasUp && !up) { st.Active = false; st.Aborted = true; }   // revived
        if (up) st.WasUp = true;
        if (st.Aborted) return 0;
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        bool many = this["hiro8_heal_many"] > 0;
        if (st.Turn == turn && (!many || st.Active || st.Alive == alive.Count && st.Had == (up || pcs.Hand.Cards.Any(k => k.GetType().Name == "DeathLoop")))) return st.Active ? up ? 2 : 1 : 0;
        st.Turn = turn; st.Alive = alive.Count; st.Had = up || pcs.Hand.Cards.Any(k => k.GetType().Name == "DeathLoop"); st.Want = false;
        bool Decide(Creature e)
        {
            bool bossF = combat.Encounter?.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss;
            if (bossF && !(this["hiro8_heal_boss"] > 0 && BossFollows(player)) || turn > (many ? 50 : 45)) return false;
            // PaperCuts: each unblocked hit costs max HP for good; summoners do not stay alone
            bool grow = bossF || Growth(e).growth > 0 || this["hiro8_heal_grow"] > 0 && e.Powers.Any(pw => pw.GetType().Name is "RitualPower" or "DemonFormPower");
            bool soon = up || pcs.Hand.Cards.Any(k => k.GetType().Name == "DeathLoop" && k.CanPlay(out _, out _));
            if (e.Powers.Any(pw => pw.GetType().Name is var pn && NoStallPowers.Contains(pn) && !(grow && pn is ("RitualPower" or "DemonFormPower"))
                    || pw.GetType().Name is "PaperCutsPower" or "MinionPower" || pw.ShouldStopCombatFromEnding()) || DiesBeforeActing(e)) return false;
            if (grow && (!soon || !bossF && this["hiro8_heal_grow"] <= 0)) return false;
            if (!st.Active && Summons(e)) return false;
            var piles = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
            if (!up && !piles.Any(k => k.GetType().Name == "DeathLoop")) return false;
            // with DeathLoop up the way is short: go through with it
            if (st.Active && turn - st.StartTurn >= this["hiro8_heal_turns"] && !(many && up)) { st.Aborted = true; return false; }
            var fut = FutureAttacks(e, player, 6);
            double avg = fut.Average(), big = Math.Max(fut[0], fut[1]);
            if (avg < this["hiro8_heal_min"]) return false;
            double hp = me.CurrentHp, mx = me.MaxHp;
            if (!up && !pcs.Hand.Cards.Any(k => k.GetType().Name == "DeathLoop" && k.CanPlay(out _, out _)) && hp <= this["hiro8_heal_safe"] * big) return false;
            // turns until DeathLoop is played and until the hits have eaten the HP left
            double cycle = Math.Max(1, piles.Count / 5.0);
            double tDl = up || pcs.Hand.Cards.Any(k => k.GetType().Name == "DeathLoop") ? 0
                : pcs.DrawPile.Cards.Any(k => k.GetType().Name == "DeathLoop") ? pcs.DrawPile.Cards.Count / 10.0 + 0.5 : pcs.DrawPile.Cards.Count / 5.0 + cycle / 2;
            double per = piles.Where(k => k.GetType().Name != "DeathLoop").Sum(k => MajokaGain(k)) / cycle + PowerAmt(me, "PrisonPower");
            double tDie = Math.Ceiling((hp + me.Block + DogHp(pcs)) / avg);
            st.Per = per;
            if (this["hiro8_heal_wait"] > 0 && per >= 4)
            {
                // blocking on until Majoka is near 100 buys more turns
                double left = this["hiro8_heal_turns"] - 5 - tDl - (st.Active ? turn - st.StartTurn : 0);
                double slow = Math.Ceiling((hp + me.Block + DogHp(pcs)) / Math.Max(0.35 * avg, avg - 0.7 * PerTurnBlock(pcs)));
                double wantT = Math.Ceiling((90 - MajokaOf(player) - (up ? 0 : 50)) / per);
                tDie = Math.Max(tDie, Math.Min(Math.Min(slow, wantT + 1), left));
            }
            double mk = Math.Min(100, MajokaOf(player) + (up ? 0 : 50) + per * (tDl + tDie - 1));
            // what our own Thorns / the enemy's Poison and Burn take from it until then
            int hits = Math.Max(1, Growth(e).hits);
            double leak = PowerAmt(me, "ThornsPower") * hits + PowerAmt(e, "PoisonPower") + PowerAmt(e, "BurnPower") + avg * 0.5 * PowerAmt(me, "WitchLanguageMasteryPower");
            double foe = e.CurrentHp + e.Block;
            st.TDl = tDl; st.Big = big;
            st.Keep = 6 + leak * (tDl + tDie);
            if (!st.Active && foe <= st.Keep - (this["hiro8_heal_grow"] > 0 ? 5 : 0)) return false;
            // the attacks go on until only Keep is left; the rest is killed after the revive, the hits of those turns come off the heal
            double ptd = PerTurnDamage(pcs), ptd2 = ptd * MajokaMul(mk) / MajokaMul(MajokaOf(player));
            // the teammates bring the enemy down to its reserve and finish it with us
            double team = this["mp_heal_full"] > 0 ? combat.Players.Where(m => m != player && !m.Creature.IsDead && m.PlayerCombatState != null).Sum(m => PerTurnDamage(m.PlayerCombatState!)) : 0;
            ptd += team; ptd2 += team;
            double foe2 = Math.Max(Math.Min(foe, st.Keep), foe - 0.8 * ptd * (tDl + tDie));
            double after = Math.Max(0, Math.Ceiling(foe2 / ptd2) - 1) * avg * 0.7;
            double end = mk / 100 * mx - after;
            if (grow && !st.Active && foe2 > 0.7 * ptd2) return false;
            if (Trace) Console.WriteLine($"      [healstall] T{turn} HP {hp}/{mx} up {up} foe {e.Monster?.GetType().Name} {foe} avg {avg:F1} tDL {tDl:F1} tDie {tDie} mk {MajokaOf(player)}->{mk:F0} end {end:F0} active {st.Active}");
            if (combat.Players.Count > 1)
            {
                // every enemy attack hits every player: what the others lose until the revive and the kill
                double lost = 0;
                foreach (var m in combat.Players.Where(m => m != player && !m.Creature.IsDead))
                {
                    if (m.PlayerCombatState is not { } mp) return false;
                    double each = Math.Max(0.1 * avg, avg - (this["mp_heal_full"] > 0 ? 0.85 * FullBlock(mp) : 0.8 * PerTurnBlock(mp))), mateEnd = m.Creature.CurrentHp + m.Creature.Block - each * (tDl + tDie + 1);
                    if (m.Creature.CurrentHp <= 1.5 * big || mateEnd < this["mp_heal_mate"] * m.Creature.MaxHp) { if (Trace) Console.WriteLine($"      [healno] mate {m.Creature.CurrentHp}/{m.Creature.MaxHp} end {mateEnd:F0} big {big} each {each:F1} t {tDl + tDie:F1} gain {end - hp:F0}"); return false; }
                    lost += Math.Max(0, m.Creature.CurrentHp - mateEnd);
                }
                if (!st.Active && end < hp + this["hiro8_heal_gain"] * mx + this["mp_heal_cost"] * lost) { if (Trace) Console.WriteLine($"      [healno] cost {lost:F0} gain {end - hp:F0}"); return false; }
            }
            if (st.Active) return end >= hp - 0.1 * mx;
            return tDl + tDie <= this["hiro8_heal_turns"] && end >= hp + this["hiro8_heal_gain"] * mx;
        }
        bool ok = alive.Count == 1 && Decide(alive[0]);
        // several enemies: go on fighting, but do not kill the last one together with the others
        if (many && alive.Count > 1 && !st.Active && me.CurrentHp + me.Block > (up ? 0 : IncomingDamage(player, combat))) st.Want = alive.Any(Decide);
        if (ok && !st.Active) st.StartTurn = turn;
        st.Active = ok;
        return ok ? up ? 2 : 1 : 0;
    }

    /// <summary>
    /// wv_stall: WorldVanquisher in a pile and one non-scaling enemy left (bosses with wv_boss): do not kill it while the deck's
    /// Majoka (about 5 cards drawn a turn) reaches the need within wv_turns turns; stops after the limit or once mahou_stall_hp is lost.
    /// </summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, MkStallState> WvStates = new();
    public bool WvStall(Player player, ICombatState combat, int turn)
    {
        if (this["wv_stall"] <= 0 || player.PlayerCombatState is not { } pcs || !HasWv(pcs)) return false;
        var st = WvStates.GetOrCreateValue(combat);
        if (st.Turn == turn) return st.Active;
        st.Turn = turn;
        var c = player.Creature;
        int majoka = MajokaOf(player);
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        double need = WvNeed(all.FirstOrDefault(k => k.GetType().Name == "WorldVanquisher"), player);
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        double perTurn = all.Count == 0 ? 0 : all.Sum(k => MajokaGain(k)) * 5.0 / all.Count;
        bool ok = !st.Aborted && majoka < need && alive.Count == 1 && perTurn > 0
                  && (this["wv_boss"] > 0 || combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Boss)
                  && Growth(alive[0]).growth <= 0 && !alive[0].Powers.Any(pw => NoStallPowers.Contains(pw.GetType().Name))
                  && (need - majoka) / perTurn <= this["wv_turns"] - (st.Active ? turn - st.StartTurn : 0)
                  && c.CurrentHp > 0.35 * c.MaxHp;
        if (ok && st.Active && st.StartHp - c.CurrentHp > this["mahou_stall_hp"]) { st.Aborted = true; ok = false; }
        if (ok && !st.Active) { st.StartTurn = turn; st.StartHp = c.CurrentHp; }
        st.Active = ok;
        if (Trace && ok) Console.WriteLine($"      [wvstall] T{turn} majoka {majoka}/{need} HP {c.CurrentHp} enemy {alive[0].Monster?.GetType().Name} {alive[0].CurrentHp}");
        return ok;
    }

    /// <summary>Meruru potion rules (and pot_seq) run solo only unless meruru_mp is on.</summary>
    public bool MeruruOn(Player p) => p.RunState.Players.Count <= 1 || this["meruru_mp"] > 0;
    public bool PotSeq(Player p) => this["pot_seq"] > 0 && MeruruOn(p);

    readonly Dictionary<string, Policy> guests = new();
    /// <summary>xc_cards: this policy plus the switches of another character's own rules (values from policy_char), to read that character's cards.</summary>
    Policy Guest(string character)
    {
        lock (guests)
        {
            if (guests.TryGetValue(character, out var g)) return g;
            g = Clone();
            if (XcRules.Prefix.TryGetValue(character, out var pre) && CharOverrides != null && CharOverrides.TryGetValue(character, out var ov))
                foreach (var kv in ov) if (kv.Key.StartsWith(pre) && g.P.ContainsKey(kv.Key)) g.P[kv.Key] = kv.Value;
            return guests[character] = g;
        }
    }

    /// <summary>套用該角色的參數覆寫；沒有覆寫則回傳自己。</summary>
    public Policy ForCharacter(string? character)
    {
        if (character == null || CharOverrides == null) return this;
        CharOverrides.TryGetValue(character, out var ov);
        Dictionary<string, double>? party = null;   // "<Character>+mp": on top of it, only in a run with teammates
        if (CardValues.Multiplayer) CharOverrides.TryGetValue(character + "+mp", out party);
        if ((ov?.Count ?? 0) + (party?.Count ?? 0) == 0) return this;
        var q = Clone();
        foreach (var o in new[] { ov, party })
            if (o != null) foreach (var kv in o) if (q.P.ContainsKey(kv.Key)) q.P[kv.Key] = kv.Value;
        XcRules.Vars = q["xc_vars"] > 0; CardEffects.Guests = q["xc_fx"] > 0; CardValues.NativeWeight = q["xc_native"];
        CardValues.OffMode = q["ov_values"]; RelicRules.EnchantKeep = q["enchant_keep"] > 0; RelicRules.Mago8Remove = q["mago8_remove"] > 0; SpireOn = q["coco_spire"] > 0;
        ClVars = q["cl_vars"] > 0; GenFix = q["gen_cards_fix"] > 0; MajokaReqFix = q["majoka_req_fix"] > 0; CommonPrepare = q["common_prepare"] > 0; CommonAlibi = q["common_alibi"] > 0; CalcFix = q["calc_fix"] > 0; CalcFix2 = q["calc_fix2"] > 0; CalcFix3 = q["calc_fix3"] > 0; RelicRules.HiroRemove = (int)q["hiro_remove"]; RelicRules.AtkKeep = q["atk_keep"]; RelicRules.MiriaRemove = q["miria2_remove"] > 0;
        return q;
    }

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static Policy Load(string? path) => FromJson(path != null && File.Exists(path) ? File.ReadAllText(path) : null);
#endif

    /// <summary>以 JSON 覆寫預設參數（自動戰鬥從 mod 內嵌資源讀取）。</summary>
    public static Policy FromJson(string? json)
    {
        var p = new Policy();
        if (!string.IsNullOrWhiteSpace(json))
            foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, double>>(json)!)
                if (p.P.ContainsKey(kv.Key)) p.P[kv.Key] = kv.Value;
        XcRules.Vars = p["xc_vars"] > 0; CardEffects.Guests = p["xc_fx"] > 0; CardValues.NativeWeight = p["xc_native"];
        CardValues.OffMode = p["ov_values"]; RelicRules.EnchantKeep = p["enchant_keep"] > 0; RelicRules.Mago8Remove = p["mago8_remove"] > 0; SpireOn = p["coco_spire"] > 0;
        ClVars = p["cl_vars"] > 0; GenFix = p["gen_cards_fix"] > 0; MajokaReqFix = p["majoka_req_fix"] > 0; CommonPrepare = p["common_prepare"] > 0; CommonAlibi = p["common_alibi"] > 0; CalcFix = p["calc_fix"] > 0; CalcFix2 = p["calc_fix2"] > 0; CalcFix3 = p["calc_fix3"] > 0; RelicRules.HiroRemove = (int)p["hiro_remove"]; RelicRules.AtkKeep = p["atk_keep"]; RelicRules.MiriaRemove = p["miria2_remove"] > 0;
        return p;
    }

    /// <summary>決策細節輸出到主控台（模擬器以 SIM_TRACE=1 開啟）。</summary>
    public static bool Trace = Environment.GetEnvironmentVariable("SIM_TRACE") == "1";
    /// <summary>Per-turn candidate values (SIM_TRACE_CANDS=1): damage / block / other of each card the plan may play.</summary>
    static readonly bool TraceCands = Environment.GetEnvironmentVariable("SIM_TRACE_CANDS") == "1";

    /// <summary>
    /// 只打一次（模擬器 search 0／遊戲內自動戰鬥）時套用的角色打法偏向，取自 search 5 各打法勝出比例明顯偏高的角色：
    /// 佈局（希羅 16%、安安 12%、梅露露 12%，平均 7%）、進攻（雪莉 14.5%，平均 10%），Boss 戰防守（18% vs 普通戰 15%）。
    /// 強度約為搜尋變體的一半；只調模組角色。w_style = 0 關閉。
    /// </summary>
    public static Policy Style(Policy p, string? character, bool boss)
    {
        double s = p.P.TryGetValue("w_style", out var ws) ? ws : 1.0;
        if (s <= 0) return p;
        var q = p.Clone();
        switch (character)
        {
            case "HikamiMeruru" when p.P.TryGetValue("meruru_style", out var mst) && mst != 1:
                // 0 = neutral, 2 = aggressive (Sherry-like)
                if (mst >= 2) { q.P["w_hp_taken"] = p["w_hp_taken"] * (1 - 0.3 * s); q.P["w_damage"] = p["w_damage"] * (1 + 0.25 * s); }
                break;
            case "SaekiMiria" when p.P.TryGetValue("miria_def", out var mdf) && mdf > 0:
                q.P["w_hp_taken"] = p["w_hp_taken"] * (1 + mdf); q.P["w_block"] = p["w_block"] * (1 + 0.5 * mdf); break;
            case "NikaidoHiro" or "NatsumeAnan" or "HikamiMeruru":
                q.P["w_power"] = p["w_power"] * (1 + 0.5 * s); q.P["w_majoka"] = p["w_majoka"] * (1 + 0.5 * s); q.DelayedBonus = Math.Max(q.DelayedBonus, 0.5 * s); break;
            case "TachibanaSherry":
                q.P["w_hp_taken"] = p["w_hp_taken"] * (1 - 0.3 * s); q.P["w_damage"] = p["w_damage"] * (1 + 0.25 * s); break;
        }
        // boss fights: HP left after an act boss mostly returns (the next act's Ancient heals 80% of missing HP at A10),
        // after the final boss it does not matter -> boss_hp_mult < 1 trades HP for damage (lethal checks are unchanged)
        if (boss)
        {
            double bhm = p.P.TryGetValue("boss_hp_mult", out var bx) ? bx : 1.3;
            q.P["w_hp_taken"] = q.P["w_hp_taken"] * (1 + (bhm - 1) * s);
            if (p.P.TryGetValue("boss_dmg_mult", out var bd)) q.P["w_damage"] = q.P["w_damage"] * bd;
        }
        if (CardValues.Multiplayer && q.P.TryGetValue("mp_block_mult", out var bm)) q.P["w_block"] = q.P["w_block"] * bm;
        if (CardValues.Multiplayer && q.P.TryGetValue("mp_damage_mult", out var dm)) q.P["w_damage"] = q.P["w_damage"] * dm;
        if (CardValues.Multiplayer && boss && q.P.TryGetValue("mp_boss_hp_mult", out var bh)) q.P["w_hp_taken"] = q.P["w_hp_taken"] * bh;
        return q;
    }

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public void Save(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(P, new JsonSerializerOptions { WriteIndented = true }));
#endif

    // ───────────── 戰鬥 ─────────────

    /// <summary>pre_turn_dot 開關（ChooseCard 時依目前 Policy 設定）；IncomingDamage 等靜態估算也據此略過行動前就會死的敵人。</summary>
    public static bool PreTurnDotAware = true;
    /// <summary>ema_doom: an enemy's Doom kills at the END of the enemy turn (DoomPower.BeforeSideTurnEnd), after its attack.</summary>
    public static bool DoomLate;

    /// <summary>Cards with an extra effect on a specific teammate (character or power on the target): prefer that ally (3+ players).</summary>
    static readonly Dictionary<string, string> AllyCharBonus = new()
    {
        ["DuoCombination"] = "NikaidoHiro", ["LifelongFriend"] = "TonoHanna", ["FlyingBroom"] = "TachibanaSherry",
    };

    public static double AllyBonusMatch(CardModel c, Creature a)
    {
        var cn = c.GetType().Name;
        if (AllyCharBonus.TryGetValue(cn, out var ch))
            return a.Player?.Character?.GetType().Name.StartsWith(ch) == true ? 1 : 0;
        if (cn == "Agreement") return a.Powers.FirstOrDefault(pw => pw.GetType().Name == "ArgumentPower")?.Amount ?? 0;
        return 0;
    }

    /// <summary>mp_ff (set in ChooseCard): add teammates' expected Murderous Impulse friendly fire to incoming damage.</summary>
    public static bool FriendlyFireAware;
    static double? ffMult;
    /// <summary>Real damage of an attack on an enemy (PartyRules.Hit; only set in the simulator).</summary>
    public static Func<CardModel, Creature, double>? HitHook;
    /// <summary>Expected friendly fire of a player on an ally this turn / in a later turn, and of one attack (PartyRules; only set in the simulator).</summary>
    public static Func<Player, Creature, ICombatState, (double now, double turn)>? FfHook;
    public static Func<Player, Creature, double, double>? FfHitHook;

    /// <summary>Lobby friendly-fire multiplier per Murderous Impulse stack (Manosaba lobby setting, default 10%).</summary>
    public static double FriendlyFireMult()
    {
        if (ffMult is double m) return m;
        m = 0.1;
        try
        {
            var t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ManosabaLobbyDifficultyState") ?? a.GetTypes().FirstOrDefault(x => x.Name == "ManosabaLobbyDifficultyState"))
                .FirstOrDefault(x => x != null);
            if (t?.GetMethod("GetMurderousImpulseAllyDamageMultiplierForGameplay")?.Invoke(null, null) is decimal d) m = (double)d;
        }
        catch { }
        ffMult = m;
        return m;
    }

    /// <summary>HP of Hiro's summoned Ema dog (0 when none / dead).</summary>
    static double DogHp(PlayerCombatState pcs) =>
        pcs.Pets.FirstOrDefault(pt => pt.IsAlive && pt.Monster?.GetType().Name == "SakurabaEmaDog")?.CurrentHp ?? 0;
    static bool DogAttacking(PlayerCombatState pcs) =>
        pcs.Pets.Any(pt => pt.IsAlive && pt.Monster?.GetType().Name == "SakurabaEmaDog" && pt.Powers.Any(pw => pw.GetType().Name == "EmaDogAttackPower"));
    static bool IsDogCard(CardModel k) => k.GetType().Name is "EmaDogBite" or "EmaDogRush" or "EmaDogAttack";

    /// <summary>
    /// Majoka a card gives. WorldVanquisher (win at 250 total) and WitchesSabbath (needs 100 on every player) carry a
    /// "MajokaPower" var that is a requirement, not a gain: with majoka_req_fix they count 0 (they were read as +250 / +100).
    /// </summary>
    internal static bool MajokaReqFix;
    static readonly HashSet<string> MajokaReqCards = new() { "WorldVanquisher", "WitchesSabbath" };
    internal static double MajokaGain(CardModel c) => Var(c, "MajokaPower");
    /// <summary>WorldVanquisher still in a combat pile (it plays itself from any pile at turn end once total Majoka > 250 per player).</summary>
    static bool HasWv(PlayerCombatState pcs) =>
        pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k.GetType().Name == "WorldVanquisher");
    static double WvNeed(CardModel? wv, Player player) =>
        (wv != null && wv.DynamicVars.TryGetValue("MajokaPower", out var nv) ? (double)nv.BaseValue : 250) * Math.Max(1, player.RunState.Players.Count);

    static readonly Dictionary<Type, System.Reflection.PropertyInfo?> playableProp = new();
    /// <summary>The card's own play condition (CardModel.IsPlayable, protected) - energy and pile are not part of it.</summary>
    internal static bool ConditionMet(CardModel c)
    {
        var t = c.GetType();
        if (!playableProp.TryGetValue(t, out var pi))
        {
            for (var b = t; b != null && pi == null; b = b.BaseType)
                pi = b.GetProperty("IsPlayable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
            playableProp[t] = pi;
        }
        try { return pi?.GetValue(c) is not false; } catch { return true; }
    }
    internal static bool MiriaOn(Player p) => p.Character?.GetType().Name is "SaekiMiria" or "SaekiMiriaCharacter";
    static bool MiriaCard(CardModel c, string name) => c.GetType().Name == name && c.GetType().Namespace?.Contains("SaekiMiria") == true;
    static bool IsMovie(CardModel c) => c.GetType().BaseType?.Name == "MovieBase";
    /// <summary>miria2_power: what her setup card gives from now to the end of the fight (null = not one of them). A movie is a free
    /// card that replaces itself and adds 1 Strength / Dexterity / Healing / energy / card or 10 Majoka: about 1.3 in plan units.</summary>
    double? MiriaSetup(CardModel c, Player player, PlayerCombatState pcs, List<Creature> enemies, double turns)
    {
        const double movie = 1.3;
        double later = Math.Clamp(turns - 1, 0, 8), noise = PowerAmt(player.Creature, "MovieNoisePower");
        double perTurn = 0.85 * (1 + PowerAmt(player.Creature, "CabinetExpansionPower"));   // Cabinet Key: one movie a turn into the draw pile
        double threat = enemies.Sum(e => (ThreatOf(e, player) + (double)NextThreat(e, player)) / 2);
        double each = movie + this["w_damage"] * noise / 10;
        return c.GetType().Name switch
        {
            "MovieNoise" => this["w_damage"] * BaseVar(c, "Damage") * (pcs.Hand.Cards.Count(IsMovie) + perTurn * later) / 10,
            "CabinetExpansion" => 0.85 * each * later,
            "MovieViewing" => (Var(c, "Cards") - 0.5) * each,
            "AbsoluteCinema" => Math.Min(1, later) * Var(c, "AbsoluteCinemaPower") * movie,
            "MindExpansion" => 1.5 * later,
            "MemorySharing" => 0.9 * later,
            "Friendly" => 0.2 * 0.8 * threat * this["w_block"] * later / 10,
            "Slimification" => 0.15 * later * Math.Max(1, enemies.Count),
            "WalkingMisfortune" => (this["w_energy"] - 0.1 * Var(c, "UnluckyPower")) * later,
            _ => null
        };
    }
    /// <summary>Damage our own attack hits take back from Thorns (single-target cards: on their planned target).</summary>
    static double ThornsBack(List<Cand> set, List<Creature> enemies)
    {
        double d = 0;
        foreach (var k in set)
        {
            if (k.Card.Type != CardType.Attack || k.Single + k.Aoe <= 0) continue;
            int hits = Math.Max(1, Hits(k.Card));
            if (k.Card.TargetType == TargetType.AllEnemies || k.Aoe > 0) d += hits * enemies.Sum(e => PowerAmt(e, "ThornsPower"));
            else if (k.Target != null) d += hits * PowerAmt(k.Target, "ThornsPower");
        }
        return d;
    }
    /// <summary>Stacks a card puts on ourselves (LawKnower: block per stack).</summary>
    static readonly string[] SelfPowerVars = { "MajokaPower", "StrengthPower", "DexterityPower", "HealingPower", "PoisonPower", "UnluckyPower",
        "PlatingPower", "DoomPower", "BurnPower", "WeakPower", "VulnerablePower", "AbsoluteCinemaPower", "CabinetExpansionPower", "SlimificationPower", "WalkingMisfortunePower" };
    static double SelfPowerStacks(CardModel c) =>
        c.TargetType == TargetType.Self ? SelfPowerVars.Sum(n => Math.Max(0, Var(c, n))) : MiriaCard(c, "BodySlam") ? 1 : 0;

    /// <summary>What a card is worth per turn in the deck SlayTheSpireIi leaves (it comes back every turn or two; powers and Exhaust cards work once).</summary>
    double SpireScore(CardModel c, Player player, ICombatState combat, double turns)
    {
        if (c.Type is CardType.Status or CardType.Curse || c.Keywords.Contains(CardKeyword.Unplayable)) return -3;
        double v = 0.5 * CardValues.Quality(c);
        try { v += PlayValue(c, player, combat, 2, 12, out _); } catch { }
        if (c.Type == CardType.Power || c.Keywords.Contains(CardKeyword.Exhaust)) v *= Math.Clamp(turns / 4, 0, 1) * 0.6;
        return v;
    }

    /// <summary>SlayTheSpireIi: the n cards to keep. Value less the energy they need every turn, at least two Block and three damage cards when there are any.</summary>
    public List<CardModel> SpireKeep(List<CardModel> all, int n, Player player, ICombatState combat)
    {
        if (this["coco_loop_spire"] > 0 && LoopEngine.Keep(this, all, n, player, combat) is { } lk) return lk;
        double T = RemainingTurns(player, player.PlayerCombatState!, combat.Enemies.Where(e => e.IsAlive).ToList()), price = this["coco_spire_cost"];
        var sc = all.ToDictionary(c => c, c => SpireScore(c, player, combat, T) - price * (c.EnergyCost.CostsX ? 1 : Math.Max(0, c.EnergyCost.GetResolved())));
        static bool Blk(CardModel c) => Var(c, "Block") + Var(c, "CalculatedBlock") + Var(c, "HidingPower") > 0;
        static bool Dmg(CardModel c) => c.Type == CardType.Attack;
        var keep = new List<CardModel>();
        void Add(IEnumerable<CardModel> q, int k) { foreach (var c in q.Where(c => !keep.Contains(c)).OrderByDescending(c => sc[c]).Take(k).ToList()) if (keep.Count < n) keep.Add(c); }
        Add(all.Where(c => Blk(c) && sc[c] > -2), 2);
        Add(all.Where(c => Dmg(c) && sc[c] > -2), Math.Min(3, n / 2));
        foreach (var c in all.OrderByDescending(c => sc[c]))
        {
            if (keep.Count >= n) break;
            if (keep.Contains(c)) continue;
            if (c.Type == CardType.Power && keep.Any(k => k.GetType() == c.GetType())) continue;
            keep.Add(c);
        }
        Add(all, n - keep.Count);
        return keep;
    }

    /// <summary>Cards by their worth for the rest of the fight (payoffs next to a loop engine).</summary>
    internal IEnumerable<CardModel> SpireRank(List<CardModel> all, Player player, ICombatState combat)
    {
        double T = RemainingTurns(player, player.PlayerCombatState!, combat.Enemies.Where(e => e.IsAlive).ToList());
        return all.OrderByDescending(c => SpireScore(c, player, combat, T) + (c.GetType().Name == "PunkCatTop" ? 6 : c.GetType().Name is "TraumaSawatariCoco" or "PhoneLiveStream" ? 3 : 0)
            - (c.Type == CardType.Attack ? 0.5 : 1) * (c.EnergyCost.CostsX ? 1 : Math.Max(0, c.EnergyCost.GetResolved())));
    }

    /// <summary>Gain of SlayTheSpireIi now: later turns draw from the kept cards instead of the whole deck.</summary>
    double SpireGain(CardModel card, Player player, ICombatState combat, double turns)
    {
        var pcs = player.PlayerCombatState!;
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(c => c != card).ToList();
        int n = (int)BaseVar(card, "Cards");
        if (n <= 0 || all.Count <= n + 2) return -2;
        if (this["coco_loop_spire"] > 0 && LoopEngine.Keep(this, all, n, player, combat) != null)
            return turns > 1.5 && (this["coco_spire_strict"] <= 0 || IncomingDamage(player, combat) - player.Creature.Block <= this["coco_spire_strict"] * player.Creature.CurrentHp) && !LoopEngine.Looping(this, all, player, combat) ? this["coco_loop_spire"] : -2;
        if (this["coco_loop_spire"] > 1) return -2;
        // coco_spire_safe: the card costs the whole turn - only when what comes in is covered already
        if (this["coco_spire_safe"] > 0 && IncomingDamage(player, combat) - player.Creature.Block > this["coco_spire_safe"] * player.Creature.CurrentHp) return -2;
        double S(IEnumerable<CardModel> q) => q.Average(c => Math.Max(-1, SpireScore(c, player, combat, turns)));
        double gain = S(SpireKeep(all, n, player, combat)) - S(all);
        return Math.Clamp(turns - 1.5, 0, 6) * 3 * gain;   // about three cards played per turn
    }

    internal static double RegenOf(Creature c) => PowerAmt(c, "RegenPower");
    CardModel? WvCard(Player p) => p.PlayerCombatState is { } s
        ? s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards).FirstOrDefault(k => k.GetType().Name == "WorldVanquisher") : null;
    /// <summary>Majoka still missing for WorldVanquisher (0 = not in the deck or reached).</summary>
    internal double WvLeft(Player p) => WvCard(p) is { } w ? Math.Max(0, WvNeed(w, p) - MajokaOf(p)) : 0;
    /// <summary>Turns until WorldVanquisher's 250 with the Majoka cards still in the piles (99 = no such card).</summary>
    internal double WvTurns(Player p)
    {
        if (WvCard(p) is null || p.PlayerCombatState is not { } s) return 99;
        var all = s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards).Where(c => c.Type is not (CardType.Status or CardType.Curse)).ToList();
        double mult = PowerAmt(p.Creature, "LegRingMajokaPower") is > 0 and var m ? m / 100.0 : 1;
        double sum = all.Where(c => !c.Keywords.Contains(CardKeyword.Exhaust) && c.GetType().Name != "WorldVanquisher").Sum(MajokaGain) * mult;
        double seen = Math.Min(1, (5 + all.Count(c => c.EnergyCost.GetResolved() <= 0 && Var(c, "Cards") > 0)) / Math.Max(1.0, all.Count));
        return sum <= 0 ? 99 : WvLeft(p) / (sum * seen);
    }
    internal bool WvReady(Player p) => WvCard(p) is { } w && MajokaOf(p) >= WvNeed(w, p);
    internal static double MajokaMultiplier(Creature c) => MajokaMul(PowerAmt(c, "MajokaPower"));
    internal static double OwnerStrengthOf(Creature c) => PowerAmt(c, "StrengthPower") + PowerAmt(c, "DexterityPower");
    static int PowerAmt(Creature c, string name) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == name)?.Amount ?? 0;

    /// <summary>Friendly fire a creature with Murderous Impulse deals per point of attack damage (0 when inhibited).</summary>
    public static double FfPerDamage(Creature c) =>
        PowerAmt(c, "InhibitionPower") >= 1 ? 0 : PowerAmt(c, "MurderousImpulsePower") * FriendlyFireMult();

    /// <summary>Expected friendly fire on `me` from teammates still in their play phase: their hand's affordable attack damage x stacks x multiplier, split over valid targets.</summary>
    public static int ExpectedFriendlyFire(Player me, ICombatState combat)
    {
        if (FfHook != null) return (int)Math.Round(combat.Players.Where(m => m != me && !m.Creature.IsDead).Sum(m => FfHook(m, me.Creature, combat).now));
        var allies = combat.PlayerCreatures.Where(a => a.IsAlive && a.Player != null).ToList();
        double total = 0;
        foreach (var m in allies)
        {
            if (m == me.Creature || m.Player!.PlayerCombatState is not { } ps || ps.Phase != PlayerTurnPhase.Play) continue;
            double per = FfPerDamage(m);
            if (per <= 0) continue;
            int energy = ps.Energy;
            double dmg = 0;
            foreach (var k in ps.Hand.Cards.Where(k => k.Type == CardType.Attack).OrderBy(k => Math.Max(0, k.EnergyCost.GetResolved())))
            {
                int cost = Math.Max(0, k.EnergyCost.GetResolved());
                if (cost > energy) break;
                energy -= cost;
                dmg += HitHook != null && combat.Enemies.FirstOrDefault(e => e.IsAlive) is { } fe ? HitHook(k, fe) : AttackDamage(k) * Hits(k);
            }
            int targets = allies.Count(a => a != m);
            if (targets > 0) total += dmg * per / targets;
        }
        return (int)Math.Round(total);
    }

    /// <summary>
    /// 敵人在攻擊前會受到、且無視格檔的傷害：毒與灼燒（PoisonPower／Manosaba BurnPower 等，敵方回合開始 AfterSideTurnStart 觸發，
    /// 以各自的 CalculateTotalDamageNextTurn 計算次數與增減傷）；災厄（DoomPower：我方回合結束時生命 ≤ 層數即死亡）。
    /// </summary>
    public static double PreTurnDamage(Creature e)
    {
        double d = 0;
        foreach (var pw in e.Powers)
        {
            if (pw.Amount <= 0) continue;
            var name = pw.GetType().Name;
            if (name == "DoomPower") { if (!DoomAfterAct && !DoomLate) d += pw.Amount; continue; }
            var m = pw.GetType().GetMethod("CalculateTotalDamageNextTurn", Type.EmptyTypes);
            if (m == null || m.ReturnType != typeof(int)) continue;
            try { d += (int)m.Invoke(pw, null)!; } catch { if (name is "PoisonPower" or "BurnPower") d += pw.Amount; }
        }
        return d;
    }

    /// <summary>敵人行動前就會被持續傷害／災厄殺死（不必再打它，也不會受到它的攻擊）。</summary>
    public static bool DiesBeforeActing(Creature e) =>
        PreTurnDotAware && e.IsAlive && PreTurnDamage(e) >= e.CurrentHp;

    public static bool EndTurnAware;
    /// <summary>b2_endturn: damage to the player at the end of the player's turn that Block stops (powers, unplayable status cards in hand).</summary>
    static double EndTurnDamage(Player player)
    {
        double d = player.Creature.Powers.Where(pw => pw.GetType().Name is "DisintegrationPower" or "ConstrictPower").Sum(pw => (double)Math.Max(0, pw.Amount));
        if (player.PlayerCombatState is { } pcs)
            d += pcs.Hand.Cards.Where(k => k.HasTurnEndInHandEffect && k.Keywords.Contains(CardKeyword.Unplayable)).Sum(k => k.DynamicVars.TryGetValue("Damage", out var dv) ? (double)dv.BaseValue : 0);
        return d;
    }
    public static bool ConstrictAware;
    public static bool HandHazardAware;

    public static int IncomingDamage(Player player, ICombatState combat)
    {
        int total = 0;
        foreach (var e in combat.Enemies.Where(e => e.IsAlive && e.Monster != null && !DiesBeforeActing(e)))
            foreach (var intent in e.Monster!.NextMove.Intents.OfType<AttackIntent>())
            {
                try { total += intent.GetTotalDamage(new[] { player.Creature }, e); } catch { }
            }
        if (FriendlyFireAware) total += ExpectedFriendlyFire(player, combat);
        // Constrict (Slithering Strangler): blockable damage to the player at the end of the player's turn
        if (ConstrictAware) total += player.Creature.Powers.Where(pw => pw.GetType().Name == "ConstrictPower").Sum(pw => Math.Max(0, pw.Amount));
        // Unplayable status cards that hit at the end of the turn while in hand (Wither, Burn, Decay, Infection): blockable damage
        if (HandHazardAware && player.PlayerCombatState is { } hpcs)
            total += (int)hpcs.Hand.Cards.Where(k => k.HasTurnEndInHandEffect && k.Keywords.Contains(CardKeyword.Unplayable)).Sum(k => Var(k, "Damage"));
        if (NoahOrbAware) total = Math.Max(0, total - NoahBlueBlock(player));
        if (EndTurnAware) total += (int)EndTurnDamage(player);
        return total;
    }

    /// <summary>
    /// 攻擊段數（CalculatedHits：EmergencySuture 的狀態牌數、DeathPendulum…，在戰鬥中是實際次數，可為 0）

    /// 原本只讀 Repeat 會當成 1 次；修正納入 --relic-rules 開關以便 A/B。

    /// </summary>
    static System.Reflection.MethodInfo? _kotoGet;
    static int KotodamaGet(CardModel c)
    {
        _kotoGet ??= c.GetType().Assembly.GetType("manosaba.Characters.NatsumeAnan.KotodamaEnergy")?.GetMethod("Get", new[] { typeof(Player) });
        try { return _kotoGet?.Invoke(null, new object[] { c.Owner }) is int n ? n : 1; } catch { return 1; }
    }
    internal static int Hits(CardModel c)
    {
        if (RelicRules.Enabled && c.CombatState != null && c.DynamicVars.TryGetValue("CalculatedHits", out var h)
            && h is MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar cv)
        {
            try { return (int)Math.Max(0, cv.Calculate(null)); } catch { }
        }
        if (CalcFix && c.Owner?.Creature is { } oc)
        {
            switch (c.GetType().Name)
            {
                case "DoublePunch": return Math.Min(5, Math.Max(1, oc.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>() + 1));
                case "FinalAttack": return 3;
                case "Urusai": return Math.Max(0, KotodamaGet(c));
                case "PageHastur": return (int)Math.Max(1, Var(c, "Hits"));
            }
        }
        // calc_fix2: Coco PunkCatTop hit count grows with Live Stream mode (LiveStreamHitCountVar.GetHitCount)
        if (CalcFix2 && c.GetType().Name == "PunkCatTop" && c.DynamicVars.TryGetValue("Repeat", out var rv))
        {
            try
            {
                var m = rv.GetType().GetMethod("GetHitCount");
                if (m != null) return Math.Max(1, Convert.ToInt32(m.Invoke(rv, new object[] { c })));
            }
            catch { }
        }
        return (int)Math.Max(1, Var(c, "Repeat"));
    }

    /// <summary>gen_cards_fix (set when the policy is loaded): Cards of a generator card is a generation count, not draw.</summary>
    internal static bool GenFix;
    internal static bool IsGenCount(CardModel c) => GenCards.Table.TryGetValue(c.GetType().Name, out var g) && g.CardsVar;

    /// <summary>SIM_VARDIAG=1: per card, the damage / block the play score assumed (printed at exit; compare with learned effects).</summary>
    public static readonly Dictionary<string, (int n, double d, double b, double dr, double en)>? VarDiag =
        Environment.GetEnvironmentVariable("SIM_VARDIAG") == "1" ? new() : null;
    public static bool CalcFix;
    static bool DeckHas(CardModel c, string name) => c.Owner?.Deck?.Cards.Any(k => k.GetType().Name == name) == true;
    /// <summary>calc_fix: Mago tarot "if your deck has X" bonuses (deck = Owner.Deck, as the cards check). null = no change.</summary>
    static readonly string[][] MagoCombos =
    {
        new[] { "TheChariot", "Strength" }, new[] { "WheelOfFortune", "TheHangedMan" }, new[] { "TheTower", "Death" },
        new[] { "TheLovers", "TheDevil" }, new[] { "Justice", "Temperance" },
        new[] { "TheSun", "TheMoon", "TheStar" }, new[] { "Judgement", "TheHierophant", "TheHighPriestess", "Justice" },
    };
    static double? MagoVar(CardModel c, string key)
    {
        double Base(string k) => c.DynamicVars.TryGetValue(k, out var d) ? (double)d.BaseValue : 0;
        switch (c.GetType().Name, key)
        {
            case ("TheChariot", "Repeat"): return Base("Repeat") + (DeckHas(c, "Strength") ? Base("StrengthRepeatBonus") : 0);
            case ("TheStar", "Block"): return Base("Block") * (DeckHas(c, "TheSun") && DeckHas(c, "TheMoon") && DeckHas(c, "TheStar") ? 2 : 1);
            case ("TheMagician", "MajokaPower"):
                return Base("MajokaPower") * (c.Owner?.Deck?.Cards.Where(IsTarot).Select(k => k.GetType().Name).Distinct().Count() ?? 1);
            case ("WheelOfFortune", "Cards"): return Base("Cards") + (DeckHas(c, "TheHangedMan") ? Base("HangedManCards") : 0);
            case ("Judgement", "Energy"):
            {
                int deb = c.Owner?.Creature?.Powers.Count(pw => pw.Type == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff) ?? 0;
                return deb * (DeckHas(c, "TheHierophant") && DeckHas(c, "TheHighPriestess") && DeckHas(c, "Justice") ? 2 : 1);
            }
            case ("TheTower", "DoomPower"): return DeckHas(c, "Death") ? Base("DeathDoom") : 0;
            case ("TheLovers", "TheLoversPower"): return Base("TheLoversPower") + (DeckHas(c, "TheDevil") ? Base("DevilBonus") : 0);
            case ("Temperance", "JusticeBlock"): return DeckHas(c, "Justice") ? Base("JusticeBlock") : 0;
        }
        return null;
    }
    public static bool CalcFix2, CalcFix3;
    /// <summary>calc_fix2 (12/18 VARDIAG audit): cards whose vars are not the amount the card gives. null = no change.</summary>
    static double? SpecialVar(CardModel c, string key)
    {
        double Base(string k) => c.DynamicVars.TryGetValue(k, out var d) ? (double)d.BaseValue : 0;
        switch (c.GetType().Name, key)
        {
            // SixSeven: one random outcome - Str 67%, Clue 13%, Dex 13%, Plating 6%, Block 1%
            case ("SixSeven", "StrengthPower"): return 0.67 * Base(key);
            case ("SixSeven", "CluePower"): return 0.13 * Base(key);
            case ("SixSeven", "DexterityPower"): return 0.13 * Base(key);
            case ("SixSeven", "PlatingPower"): return 0.06 * Base(key);
            case ("SixSeven", "Block"): return 0.01 * Base(key);
            // Nandato: draws Cards, Block = their total cost x BlockPerCost (average cost of the draw pile)
            case ("Nandato", "Block"):
            {
                var pile = c.Owner?.PlayerCombatState?.DrawPile?.Cards;
                double avg = pile != null && pile.Count > 0 ? pile.Average(k => Math.Max(0, k.EnergyCost.GetResolved())) : 1.0;
                return Base("Cards") * Base("BlockPerCost") * avg;
            }
            // LivingPage: Damage + uses so far this combat x DamagePerUse
            case ("LivingPage", "Damage"):
            {
                int uses = c.Owner?.Creature?.Powers.FirstOrDefault(pw => pw.GetType().Name == "LivingPageUseCountPower")?.Amount ?? 0;
                return Base("Damage") + uses * Base("DamagePerUse");
            }
        }
        return null;
    }
    // ───── HoshoMago rules (mago_*) ─────
    static bool AnanOn(Player p) => p.Character?.GetType().Name == "NatsumeAnan";
    /// <summary>Kotodama per turn without cards: Clipboard (1 / 2 / 3 by relic level) and Bocchan.</summary>
    static double AnanIncome(Player p) => PowerAmt(p.Creature, "BocchanPower")
        + (p.Relics.FirstOrDefault(r => r.GetType().Name == "Clipboard") is { } ck && ck.DynamicVars.TryGetValue("KotodamaEnergy", out var v) ? (double)v.BaseValue : 0);
    static double KotoCost(CardModel c) => c.DynamicVars.TryGetValue("KotodamaCost", out var v) ? Math.Max(0, (double)v.BaseValue) : 0;
    static double KotoGain(CardModel c) => c.GetType().Name is "FlashOfInspiration" or "Reading" or "PaperMaking" or "Endurance"
        && c.DynamicVars.TryGetValue("KotodamaGain", out var v) ? Math.Max(0, (double)v.BaseValue) : 0;
    /// <summary>Anan: the card is unplayable only for lack of Kotodama / energy that gain cards in hand (playable now) can supply this turn.</summary>
    bool AnanLocked(CardModel c, PlayerCombatState pcs, int koto, int energy)
    {
        if (c.Type is CardType.Status or CardType.Curse || c.EnergyCost.CostsX || c.GetType().Name is "BookOfGreatOldOnes" or "Urusai") return false;
        if (c.CanPlay(out var why, out _)) return false;
        double kc = KotoCost(c); int ec = Math.Max(0, c.EnergyCost.GetResolved());
        bool needK = kc > koto, needE = ec > energy;
        var rest = why;
        if (needK && this["anan_koto"] > 0) rest &= ~UnplayableReason.BlockedByCardLogic;
        if (needE && this["anan_unlock_e"] > 0) rest &= ~UnplayableReason.EnergyCostTooHigh;
        if (rest != UnplayableReason.None || !needK && !needE) return false;
        double kg = 0, eg = 0;
        foreach (var k in pcs.Hand.Cards)
        {
            if (k == c || !k.CanPlay(out _, out _)) continue;
            kg += KotoGain(k);
            if (k.GetType().Name is not "Relax" && !NextTurnEnergyCards.Contains(k.GetType().Name)) eg += Var(k, "Energy");
        }
        return (!needK || koto + kg >= kc) && (!needE || energy + eg >= ec);
    }
    static bool IsMago(Player p) => p.Character?.GetType().Name == "HoshoMago";
    static Player? MagoPrev;        // mago_preview: the Mago player whose cards are read through the hooks
    static bool MagoHieroAll, DoomAfterAct;
    static Dictionary<(CardModel, string, double), double>? modCache;
    void SetMagoFlags(Player player)
    {
        bool m = IsMago(player);
        MagoPrev = this["true_amount"] > 0 || m && this["mago_preview"] > 0 ? player : null;
        MagoHieroAll = m && this["mago_hiero"] > 0;
        DoomAfterAct = this["doom_end"] > 0 || m && this["mago_doom_end"] > 0;
    }
    /// <summary>Target type of the card's debuffs: TheHierophant is declared Self but debuffs every enemy.</summary>
    static TargetType FxT(CardModel c) => MagoHieroAll && c.GetType().Name == "TheHierophant" ? TargetType.AllEnemies : c.TargetType;
    static int DoomOf(Creature e) => PowerAmt(e, "DoomPower");
    /// <summary>mago_preview: amount after the game's own damage / block hooks, no target (what the card face shows in the UI;
    /// headless runs never refresh PreviewValue, so Strength / Majoka / Weak / Frail were invisible to the plan).</summary>
    static double ModAmount(CardModel c, string key, double amount)
    {
        if (MagoPrev == null || amount <= 0 || c.Owner != MagoPrev || c.Owner.Creature.CombatState is not { } cs) return amount;
        if (!c.DynamicVars.TryGetValue(key, out var v)) return amount;
        MegaCrit.Sts2.Core.ValueProps.ValueProp props; bool isDmg;
        switch (v)
        {
            case MegaCrit.Sts2.Core.Localization.DynamicVars.DamageVar d: props = d.Props; isDmg = true; break;
            case MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedDamageVar cd: props = cd.Props; isDmg = true; break;
            case MegaCrit.Sts2.Core.Localization.DynamicVars.BlockVar b: props = b.Props; isDmg = false; break;
            case MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedBlockVar cb: props = cb.Props; isDmg = false; break;
            default: return amount;
        }
        var ck = (c, key, amount);
        if (modCache != null && modCache.TryGetValue(ck, out var hit)) return hit;
        double r = amount;
        try
        {
            r = Math.Max(0, (double)(isDmg
                ? MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(c.Owner.RunState, cs, null, c.Owner.Creature, (decimal)amount, props, c, null,
                    MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All, CardPreviewMode.Normal, out _)
                : MegaCrit.Sts2.Core.Hooks.Hook.ModifyBlock(cs, c.Owner.Creature, (decimal)amount, props, c, null, out _)));
        }
        catch { }
        if (modCache != null) modCache[ck] = r;
        return r;
    }

    /// <summary>TheDevil's Bestow Trial: every creature above half HP drops to half (enemies are skipped in boss rooms).
    /// Worth the enemy turns it saves (HP removed / our damage per turn x their average attack), minus our own HP lost.</summary>
    public double DevilTrialValue(Player player, ICombatState combat)
    {
        if (player.PlayerCombatState is not { } pcs) return 0;
        var me = player.Creature;
        double own = Math.Max(0, me.CurrentHp - me.MaxHp / 2);
        if (combat.Encounter?.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss) return -1 - own;
        var es = combat.Enemies.Where(e => e.IsAlive).ToList();
        double removed = es.Sum(e => Math.Max(0, e.CurrentHp - e.MaxHp / 2));
        double unmet = Math.Max(0, IncomingDamage(player, combat) - me.Block);
        if (own > 0 && me.CurrentHp - own <= unmet) return -50;
        double thr = 0.5 * es.Sum(e => ThreatOf(e, player) + NextThreat(e, player));
        double saved = Math.Min(5, removed / PerTurnDamage(pcs));
        return this["w_hp_taken"] * (0.7 * thr * saved - (1 + this["mago2_devil_own"]) * own);
    }

    /// <summary>mago2_mad: Awakened Madness on us for 3 of our turns; an enemy at 100 Madness loses its next move. 0 = the damage does not reach it.</summary>
    public double DevilMadValue(Player player, ICombatState combat)
    {
        if (this["mago2_mad"] <= 0 || player.PlayerCombatState is not { } pcs || HasPw(player.Creature, "AwakenedMadnessPower")) return 0;
        var es = combat.Enemies.Where(e => e.IsAlive).ToList();
        if (es.Count == 0) return 0;
        var e0 = es.OrderByDescending(e => ThreatOf(e, player) + NextThreat(e, player)).First();
        double perTurn = PerTurnDamage(pcs) * RelicRules.MajokaMultiplier(MajokaOf(player));
        if (es.Count > 1) perTurn *= 0.7;
        double sum = PowerAmt(e0, "MadnessPower") + 3 * perTurn - 10;
        if (sum < 100 || (e0.CurrentHp + e0.Block) / perTurn < 3) return 0;
        return this["mago2_mad"] * this["w_hp_taken"] * 0.6 * 0.5 * (ThreatOf(e0, player) + NextThreat(e0, player));
    }

    /// <summary>mago8_nojustice: everything else in hand is a status / curse.</summary>
    static bool JusticePays(CardModel c, Player player, PlayerCombatState pcs)
    {
        var rest = pcs.Hand.Cards.Where(k => k != c).ToList();
        return rest.Count > 0 && rest.All(k => k.Type is CardType.Status or CardType.Curse);
    }

    /// <summary>Mago card rules inside the turn plan. false = do not play the card now.</summary>
    bool MagoAdjust(CardModel c, Player player, ICombatState combat, PlayerCombatState pcs, List<Creature> enemies, double rem, double powerVal,
        int energyLeft, ref double dmg, ref double block, ref double other, ref int prio, ref Creature? tgt)
    {
        string n = c.GetType().Name;
        var me = player.Creature;
        double hpw = this["w_hp_taken"];
        double missing = me.MaxHp - me.CurrentHp;
        if (this["mago2_replay"] > 0)
        {
            int rp = 0; try { rp = c.GetEnchantedReplayCount(); } catch { }
            if (rp > 0) { dmg *= 1 + rp; block *= 1 + rp; other += this["mago2_replay"] * rp * Math.Max(0.5, other); }
        }
        if (this["mago2_thorns"] > 0 && block > 0 && dmg <= 0 && enemies.Any(e => PowerAmt(e, "ThornsPower") > 0)) prio = Math.Min(prio, 2);
        if (n == "Echoes" && this["mago8_echo"] >= 1) return false;
        if (n == "Echoes" && this["mago2_echo"] > 0)
        {
            var pool = pcs.DrawPile.Cards.Where(k => k.Type is CardType.Attack or CardType.Skill or CardType.Power && !k.Keywords.Contains(CardKeyword.Unplayable) && k.GetEnchantedReplayCount() < 1).ToList();
            if (pool.Count == 0) return false;
            int times = 1 + (int)(4 * Math.Min(1.0, MajokaOf(player) / 100.0));
            double av = pool.Average(k => Math.Max(0.5, 0.5 * CardValues.Quality(k) + (this["w_damage"] * AttackDamage(k) * Hits(k) * (k.TargetType == TargetType.AllEnemies ? enemies.Count : 1) + this["w_block"] * CardBlock(k)) / 10.0));
            double pDraw = Math.Min(1.0, 5 * Math.Clamp(rem - 1, 0, 6) / Math.Max(5, pcs.DrawPile.Cards.Count));
            dmg = 0; other = (1 - this["mago8_echo"]) * this["mago2_echo"] * times * av * pDraw * 0.7; prio = 3;   // after the Majoka cards of the turn (replays = 1 + 4 x Majoka / 100)
            return true;
        }
        if (n == "TheFool" && this["mago8_nofool"] > 0 && (this["mago8_nofool"] > 1 || !(this["mago8_world"] > 0 && WorldInHand(pcs) != null))) return false;
        if (n == "Justice" && this["mago8_nojustice"] > 0 && !JusticePays(c, player, pcs)) return false;
        if (n == "Justice" && this["mago8_world"] > 0 && WorldInHand(pcs) != null) return false;   // it would exhaust TheWorld
        double unmet = Math.Max(0, IncomingDamage(player, combat) - me.Block);
        if (this["mago_majoka"] > 0 && MajokaGain(c) is var mg && mg > 0)
        {
            double m0 = MajokaOf(player);
            other += this["mago_majoka"] * this["w_damage"] / 10.0 * PerTurnDamage(pcs) * Math.Clamp(rem - 1, 0, 4) * (RelicRules.MajokaMultiplier(m0 + mg) / RelicRules.MajokaMultiplier(m0) - 1)
                     - this["w_majoka"] * mg;
        }
        switch (n)
        {
            case "Strength" when this["mago_str"] > 0:
            {
                var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c && k.Type is not (CardType.Status or CardType.Curse)).ToList();
                double st = Var(c, "StrengthPower");
                if (all.Count > 0)
                {
                    double avgCost = Math.Max(0.5, all.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
                    double hitsTurn = Math.Min(5, pcs.MaxEnergy / avgCost) * all.Where(k => k.Type == CardType.Attack)
                        .Sum(k => Hits(k) * (k.TargetType == TargetType.AllEnemies ? enemies.Count : 1)) / all.Count;
                    other += this["mago_str"] * this["w_damage"] / 10.0 * st * hitsTurn * RelicRules.MajokaMultiplier(MajokaOf(player)) * Math.Clamp(rem - 1, 0, 6)
                             - this["w_str"] * st - powerVal;
                }
                break;
            }
            case "DreamInterpretation" when this["mago_dream_first"] > 0:
                prio = -2; other += 1; break;
            case "TheHierophant" when this["mago2_hiero"] > 0 && combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Boss:
            {
                var others = pcs.Hand.Cards.Where(k => k != c).ToList();
                if (others.Count > 0) other -= this["mago2_hiero"] * Math.Max(-0.5, others.Min(k => MagoCardLoss(k, player, pcs, enemies)));
                if (enemies.Count > 0 && enemies.All(e => PowerAmt(e, "WeakPower") >= 2 && PowerAmt(e, "VulnerablePower") >= 2)) return false;
                if (!pcs.Hand.Cards.Any(k => k.Type == CardType.Attack && k.CanPlay(out _, out _) && k.EnergyCost.GetResolved() <= energyLeft)) prio = 5;
                break;
            }
            case "TheFool" when this["mago2_fool"] > 0:
                if (!DeckHas(c, "TheWorld") && (enemies.Sum(e => (double)NextThreat(e, player)) >= this["mago2_fool"] * me.CurrentHp
                    || pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k.GetType().Name == "FranticEscape"))) return false;   // Sandpit: the auto-played turn may miss the escape
                break;
            case "TheDevil" when this["mago_devil"] > 0:
            {
                double v = Math.Max(this["mago_devil"] * DevilTrialValue(player, combat), DevilMadValue(player, combat));
                if (v <= 0.3) return false;
                other += v; prio = -1; break;
            }
            case "Judgement" when this["mago_judge"] > 0:
            {
                double v = 0; int cnt = 0;
                foreach (var pw in me.Powers)
                {
                    if (pw.Type == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff)
                    {
                        cnt++;
                        v += pw.GetType().Name switch
                        {
                            "VulnerablePower" => hpw * unmet * 0.33 + 0.3,
                            "WeakPower" => this["w_damage"] * 0.33 * pcs.Hand.Cards.Where(k => k.Type == CardType.Attack).Sum(k => AttackDamage(k) * Hits(k)) / 10.0 + 0.3,
                            "FrailPower" => hpw * Math.Min(unmet, 3) + 0.3,
                            "DoomPower" => hpw * 0.5 * pw.Amount,
                            _ => 0.6,
                        };
                    }
                    else if (pw.Amount < 0) { cnt++; v += this["w_str"] * -pw.Amount; }
                }
                if (cnt == 0) return false;
                other += this["mago_judge"] * v; break;
            }
            case "TheHermit" when this["mago_hermit"] > 0:
            {
                double fut = 0;
                for (int t = 1; t <= 3; t++) { double s = 0; foreach (var e in enemies) s += FutureAttacks(e, player, t + 1)[t]; fut = Math.Max(fut, s); }
                bool retain = c.Keywords.Contains(CardKeyword.Retain);
                if (unmet < me.CurrentHp && (unmet < 8 || unmet < (retain ? 0.8 : 0.5) * fut)) return false;
                other -= powerVal; break;
            }
            case "TheHighPriestess" when this["mago_priest"] > 0:
                foreach (var k in pcs.Hand.Cards)
                    if (k.Type == CardType.Status)
                        other += this["mago_priest"] * (0.4 + (k.HasTurnEndInHandEffect ? hpw * (k.DynamicVars.TryGetValue("Damage", out var kd) ? (double)kd.BaseValue : Var(k, "HpLoss")) : 0));
                if (pcs.Hand.Cards.Any(k => k.Type == CardType.Status)) prio = Math.Min(prio, 1);
                break;
            case "TheEmpress" when this["mago_empress"] > 0:
                other += this["mago_empress"] * hpw * Math.Min(missing, 0.5 * dmg); break;
            case "TheStar" when this["mago_star"] > 0:
            {
                double mult = Var(c, "ReflectMultiplier"), r = 0;
                foreach (var e in enemies) r += Math.Min(e.CurrentHp + e.Block, mult * ThreatOf(e, player));
                other += this["mago_star"] * this["w_damage"] * r / 10.0 - CardValues.PlayBias(c); break;
            }
            case "TheHangedMan" when this["mago_hanged"] > 0:
            {
                double amt = Var(c, "StrengthPower"), best = -1, bestNow = 0;
                int T = (int)Math.Clamp(Math.Ceiling(rem), 1, 5);
                foreach (var e in enemies)
                {
                    if (HasPw(e, "ArtifactPower")) continue;
                    var red = FutureAttacks(e, player, T, mv =>
                    {
                        double r = 0;
                        foreach (var it in mv.Intents.OfType<AttackIntent>())
                        {
                            double tot = 0; try { tot = it.GetTotalDamage(new[] { me }, e); } catch { }
                            r += Math.Min(tot, amt * (it is MultiAttackIntent mi ? Math.Max(1, mi.Repeats) : 1));
                        }
                        return r;
                    });
                    double val = red.Sum();
                    if (val > best) { best = val; bestNow = red[0]; tgt = e; }
                }
                if (best <= 0) return false;
                block += this["mago_hanged"] * bestNow;
                other += this["mago_hanged"] * 0.6 * hpw * (best - bestNow) - this["w_str"] * amt; break;
            }
            case "Temperance" when this["mago_temp"] > 0:
                other -= powerVal; block += Var(c, "JusticeBlock"); break;
            case "Justice" when this["mago_justice"] > 0:
            {
                int bad = pcs.Hand.Cards.Count(k => k != c && k.Type is CardType.Status or CardType.Curse);
                int good = pcs.Hand.Cards.Count(k => k != c && k.Type is not (CardType.Status or CardType.Curse));
                if (bad == 0 || good > bad) return false;
                break;
            }
            case "TheLovers" when this["mago_lovers"] > 0:
            {
                // removed at the end of the enemy turn: only this turn's attacks heal
                double pct = Var(c, "TheLoversPower") / 100.0, sum = 0; int e0 = energyLeft;
                foreach (var k in pcs.Hand.Cards.Where(k => k != c && k.Type == CardType.Attack && !k.EnergyCost.CostsX).OrderByDescending(k => AttackDamage(k) * Hits(k) / Math.Max(1, k.EnergyCost.GetResolved())))
                {
                    int cst = Math.Max(0, k.EnergyCost.GetResolved());
                    if (cst > e0) continue;
                    e0 -= cst; sum += AttackDamage(k) * Hits(k);
                }
                double heal = Math.Min(missing, pct * sum);
                if (heal < 2) return false;
                other += this["mago_lovers"] * hpw * heal - CardValues.PlayBias(c);
                break;
            }
        }
        return true;
    }

    /// <summary>1 when a deck of n cards runs out exactly at a hand draw (5 a turn, first-turn draw relics included).</summary>
    static double WorldParity(Player player, int n)
    {
        int first = 5;
        foreach (var r in player.Relics) if (r.GetType().Name is "BagOfPreparation" or "RingOfTheSnake" or "BoomingConch") first += 2;
        return n >= first && (n - first) % 5 == 0 ? 1 : 0;
    }
    // ----- mago8_world: TheWorld (Innate, Retain) costs 0 and wins at once while the draw pile is empty -----
    /// <summary>Cards drawn at the start of the next turn (relics / powers; first-turn relics are not counted again).</summary>
    static int NextHandDraw(Player player, ICombatState combat)
    {
        double n = 5;
        try { n = (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyHandDraw(combat, player, 5m, out _); } catch { }
        if (player.PlayerCombatState?.TurnNumber == 1)
            foreach (var r in player.Relics)
                if (r.GetType().Name is "BagOfPreparation" or "RingOfTheSnake" or "RingOfTheDrake" or "BoomingConch")
                    n -= r.GetType().Name == "RingOfTheDrake" ? 0 : Math.Max(0, (double)(r.ModifyHandDraw(player, 5m) - 5m));
        return Math.Max(1, (int)n);
    }
    static CardModel? WorldInHand(PlayerCombatState pcs) => pcs.Hand.Cards.FirstOrDefault(k => k.GetType().Name == "TheWorld");
    /// <summary>How many hand cards WheelOfFortune should shuffle back (null = no World plan). They go back before it draws, so the
    /// pile ends at pile + back - draw: 0 wins now, a multiple of the hand draw wins at the start of a later turn.</summary>
    public int? WorldWheelBack(Player player, ICombatState combat, int handOthers, int draw)
    {
        if (this["mago8_world"] <= 0 || player.PlayerCombatState is not { } pcs || WorldInHand(pcs) == null) return null;
        int pile = pcs.DrawPile.Cards.Count, max = Math.Min(draw, handOthers);
        if (draw - pile >= 0 && draw - pile <= max) return draw - pile;
        int nd = NextHandDraw(player, combat);
        for (int back = 0; back <= max; back++)
            if (pile + back - draw > 0 && (pile + back - draw) % nd == 0) return back;
        return null;
    }
    /// <summary>The draw pile can be emptied right now: WheelOfFortune with the right number of returned cards, or a card that draws exactly the rest.</summary>
    (CardModel card, Creature? target)? WorldNow(Player player, ISet<CardModel> tried)
    {
        if (player.PlayerCombatState is not { } pcs || WorldInHand(pcs) is not { } w || tried.Contains(w)) return null;
        int pile = pcs.DrawPile.Cards.Count, hand = pcs.Hand.Cards.Count;
        if (pile == 0) return w.CanPlay(out _, out _) ? (w, null) : null;
        foreach (var k in pcs.Hand.Cards)
        {
            if (k == w || tried.Contains(k) || k.Type != CardType.Skill || k.TargetType != TargetType.Self || !k.CanPlay(out _, out _)) continue;
            int n = (int)LoopDraw(k);
            if (n <= 0) continue;
            int others = hand - 2;   // without this card and TheWorld
            if (k.GetType().Name == "WheelOfFortune" ? n >= pile && n - pile <= others : n == pile && hand - 1 + n <= 10) return (k, null);
        }
        return null;
    }
    /// <summary>Turns until the draw pile is empty right after a hand draw (0 = not in this pass through the deck).</summary>
    static int WorldTurns(int pile, int nd) => pile > 0 && pile % nd == 0 ? pile / nd : 0;

    /// <summary>mago_dream_plan: value of the turn plan with option c added to the hand, plus half its general quality.</summary>
    public double OptionPlanValue(CardModel c, Player player, ICombatState combat, int turn)
    {
        try
        {
            VirtualHand = c;
            ChooseCard(player, combat, turn, new HashSet<CardModel>());
            return LastPlanValue + 0.5 * CardValues.Quality(c);
        }
        finally { VirtualHand = null; }
    }
    /// <summary>
    /// pot_offer: worth of taking card c from an Attack / Skill / Power / Colorless Potion. Now = the turn plan with c in hand at 0 cost
    /// minus the plan without it (a big attack, a kill, block against this turn's hits, a power's whole-fight value; 0 when it cannot be
    /// played). Later = the copies drawn again in this fight at the normal cost, against the average card of the deck it dilutes.
    /// Declining the offer is worth 0.
    /// </summary>
    public double PotionOfferValue(CardModel c, Player player, ICombatState combat, int turn, double basePlan)
    {
        var pcs = player.PlayerCombatState!;
        int cost = c.EnergyCost.CostsX ? 0 : c.EnergyCost.GetResolved();
        double now = 0; bool played = false;
        if (cost > 0) c.EnergyCost.SetThisTurnOrUntilPlayed(0);
        try
        {
            VirtualHand = c;
            ChooseCard(player, combat, turn, new HashSet<CardModel>());
            if (!double.IsNaN(LastPlanValue)) { now = LastPlanValue - basePlan; played = LastSet?.Contains(c) == true; }
        }
        finally
        {
            VirtualHand = null;
            if (cost > 0) c.EnergyCost.AfterCardPlayedCleanup();
        }
        var deck = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        double avg = deck.Count == 0 ? 1 : deck.Average(k => k.Type is CardType.Status or CardType.Curse ? 0 : CardValues.Quality(k));
        double turns = RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList());
        bool gone = played ? c.Type == CardType.Power || c.Keywords.Contains(CardKeyword.Exhaust) : c.Keywords.Contains(CardKeyword.Ethereal);
        double cycles = gone ? 0 : Math.Clamp((turns - 1) * 5 / Math.Max(5, deck.Count + 1), 0, 2);
        double q = CardValues.Quality(c) * (ConditionMet(c) && !XcRules.DeadNow(c, player) ? 1 : 0.5);
        double v = now + this["pot_offer_q"] * cycles * (q - avg) + (played ? this["pot_offer_sim"] * (q - 1) : 0);
        if (Trace) Console.WriteLine($"      [pot offer] {c.GetType().Name} cost {cost} now {now:F2} played {played} q {q:F2} avg {avg:F2} cycles {cycles:F2} -> {v:F2}");
        return v;
    }

    public static readonly HashSet<string> OfferPotions = new() { "AttackPotion", "SkillPotion", "PowerPotion", "ColorlessPotion" };

    /// <summary>pot_offer: the option to take; null = take nothing (every option makes the hand / deck worse).</summary>
    public CardModel? PotionOfferPick(IReadOnlyList<CardModel> list, Player player, ICombatState combat)
    {
        int turn = player.PlayerCombatState!.TurnNumber;
        ChooseCard(player, combat, turn, new HashSet<CardModel>());
        double v0 = double.IsNaN(LastPlanValue) ? 0 : LastPlanValue;
        var best = list.Select(c => (c, v: PotionOfferValue(c, player, combat, turn, v0))).OrderByDescending(t => t.v).First();
        return best.v < 0 ? null : best.c;
    }
    CardModel? VirtualHand;
    /// <summary>The planner's reading of VirtualHand in the last probe (trace only).</summary>
    Cand? VirtualCand;

    /// <summary>miria2_pick: plan value of the turn with offer c in hand; free = MindShard's offer (costs 0 this turn).</summary>
    public double MiriaOfferValue(CardModel c, Player player, ICombatState combat, int turn, bool free)
    {
        int left = c.EnergyCost.CostsX ? 0 : c.EnergyCost.GetResolved();
        if (free && left > 0) c.EnergyCost.SetThisTurnOrUntilPlayed(0);
        try
        {
            VirtualHand = c; VirtualCand = null;
            ChooseCard(player, combat, turn, new HashSet<CardModel>());
            double v = double.IsNaN(LastPlanValue) ? 0 : LastPlanValue;
            if (Trace) Console.WriteLine($"      [offer] {c.GetType().Name}{(c.IsUpgraded ? "+" : "")} cost {left} plan {v:F2} q {CardValues.Quality(c):F2} {(VirtualCand is { } k ? $"s{k.Single:F0} a{k.Aoe:F0} b{k.Block:F2} c{k.Cut:F2} o{k.Other:F2}" : "not a candidate")}");
            // a free attack that cannot be played or does nothing now (Nanigaiitai / Urusai without Kotodama, StardustMirage)
            if (free && c.Type == CardType.Attack && (VirtualCand == null || VirtualCand.Single + VirtualCand.Aoe + VirtualCand.Block <= 0) && ConditionMet(c)) v -= this["miria_pick"];
            return v + this["miria2_pick_q"] * CardValues.Quality(c);
        }
        finally
        {
            VirtualHand = null;
            if (free && left > 0) c.EnergyCost.AfterCardPlayedCleanup();
        }
    }

    /// <summary>Price (plan units) of losing card c for the rest of the fight: the turns it adds (attack damage per turn of the deck
    /// without it) x average enemy damage, and the block per turn lost. Negative = the deck is better without it.</summary>
    double MagoCardLoss(CardModel c, Player player, PlayerCombatState pcs, List<Creature> enemies)
    {
        if (c.Keywords.Contains(CardKeyword.Ethereal)) return 0;
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        double hp = enemies.Sum(e => e.CurrentHp + e.Block), thr = enemies.Sum(e => FutureAttacks(e, player, 4).Average());
        (double d, double b) Rate(CardModel? skip)
        {
            double n = 0, cost = 0, d = 0, b = 0;
            foreach (var k in all)
            {
                if (k == skip || k.Keywords.Contains(CardKeyword.Ethereal)) continue;
                n++;
                if (k.Type is CardType.Status or CardType.Curse) continue;
                cost += k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved());
                if (k.Type == CardType.Attack) d += AttackDamage(k) * Hits(k) * (k.TargetType == TargetType.AllEnemies ? enemies.Count : 1);
                b += CardBlock(k) + 8 * Var(k, "StrengthPower") * (k.Type == CardType.Power ? 1 : 0);
                d += Var(k, "EnemyDoom") * enemies.Count;
            }
            if (n == 0) return (1, 0);
            double cards = Math.Min(5, n), play = Math.Min(1.0, pcs.MaxEnergy / Math.Max(0.1, cards * cost / n));
            return (Math.Max(2, cards * play * d / n), cards * play * b / n);
        }
        var (d0, b0) = Rate(null); var (d1, b1) = Rate(c);
        double t0 = Math.Min(12, hp / d0), t1 = Math.Min(16, hp / d1);
        return this["w_hp_taken"] * (0.6 * thr * (t1 - t0) + 0.7 * Math.Max(0, t0 - 1) * (Math.Min(b0, thr) - Math.Min(b1, thr)));
    }

    /// <summary>mago2_exh: the hand card to exhaust = highest plan value of the turn without it, minus its general quality.</summary>
    public CardModel? MagoExhaustPick(List<CardModel> list, Player player, ICombatState combat, int turn)
    {
        CardModel? best = null; double bv = double.NegativeInfinity;
        foreach (var c in list)
        {
            if (this["mago8_world"] > 0 && c.GetType().Name == "TheWorld" && list.Count > 1) continue;   // the win condition
            double v = 0;
            ChooseCard(player, combat, turn, new HashSet<CardModel> { c });
            if (!double.IsNaN(LastPlanValue)) v = LastPlanValue;
            if (this["mago2_hiero"] > 0 && player.PlayerCombatState is { } pcs && combat.Encounter?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Boss)
                v -= this["mago2_hiero"] * MagoCardLoss(c, player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList()) + 0.2 * CardValues.Quality(c);
            else v -= c.Keywords.Contains(CardKeyword.Ethereal) ? 0 : c.Type is CardType.Status or CardType.Curse ? -1 : this["mago2_exh"] * (CardValues.Quality(c) - 0.6);
            if (Trace) Console.WriteLine($"      [exh] {c.GetType().Name} {v:F2}");
            if (v > bv) { bv = v; best = c; }
        }
        return best;
    }

    /// <summary>Set by ChooseCard (miria_true_dmg / miria_true_blk): card damage / block go through the game's own modifiers.</summary>
    static bool TrueDmg, TrueBlk;
    internal static double Var(CardModel c, string key)
    {
        double raw = VarRaw(c, key);
        if (!TrueDmg && !TrueBlk || raw <= 0 || c.CombatState == null || c.Owner?.Creature is not { } me) return raw;
        bool dmgKey = TrueDmg && key is "Damage" or "CalculatedDamage", blkKey = TrueBlk && key is "Block" or "CalculatedBlock";
        if (!(dmgKey && TrueDmg && c.Type == CardType.Attack && !IsSelfDamage(c)) && !(blkKey && TrueBlk && c.Type is CardType.Attack or CardType.Skill)) return raw;
        if (!c.DynamicVars.TryGetValue(key, out var v)) return raw;
        // the game refreshes the previews of cards in hand: already modified
        if (v is not MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar && v.PreviewValue > 0 && v.PreviewValue != v.BaseValue) return raw;
        try
        {
            var props = v is MegaCrit.Sts2.Core.Localization.DynamicVars.DamageVar dv ? dv.Props
                : v is MegaCrit.Sts2.Core.Localization.DynamicVars.BlockVar bv ? bv.Props : MegaCrit.Sts2.Core.ValueProps.ValueProp.Move;
            if (key is "Damage" or "CalculatedDamage")
                return Math.Max(0, (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(c.Owner.RunState, c.CombatState, null, me, (decimal)raw, props, c, null,
                    MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All, CardPreviewMode.None, out _));
            return Math.Max(0, (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyBlock(c.CombatState, me, (decimal)raw, props, c, null, out _));
        }
        catch { return raw; }
    }
    static bool CommonPrepare, CommonAlibi, SpireOn;
    internal static bool ClVars;
    static double VarRaw(CardModel c, string key)
    {
        if (ClVars && ColorlessRules.VarOf(c, key) is { } clv) return clv;
        if (CommonPrepare && key == "Cards" && c.GetType().Name == "Prepare") return 0;      // discards 2
        if (SpireOn && key == "Cards" && c.GetType().Name == "SlayTheSpireIi") return 0;    // cards kept, not drawn
        if (CommonAlibi && key == "SusPower" && c.GetType().Name == "Alibi") return 0;       // removes 2
        if (GenFix && key == "Cards" && IsGenCount(c)) return 0;
        // calc_fix3: Cards of generator cards is a generation count (Zuma 7, Metamorphosis 3), not draw;
        // Restlessness draws / gives energy only when it is the only card in hand
        if (CalcFix3 && key == "Cards" && (IsGenCount(c) || c.GetType().Name == "Metamorphosis")) return 0;
        if (CalcFix3 && key is "Cards" or "Energy" && c.GetType().Name == "Restlessness"
            && (c.Owner?.PlayerCombatState?.Hand?.Cards.Count ?? 1) > 1) return 0;
        if (CalcFix && IsTarot(c) && MagoVar(c, key) is { } mv) return ModAmount(c, key, mv);
        if (CalcFix2 && SpecialVar(c, key) is { } sv) return sv;
        if (!c.DynamicVars.TryGetValue(key, out var v)) return 0;
        if (XcRules.Vars && XcRules.Fix(c, key) is { } xf) return xf;
        if (CalcFix)
        {
            // headless runs never refresh card previews: compute calculated vars from the combat state
            // (single-target cards: the best living enemy, e.g. TheMoon scales with the target's Poison / Doom / Burn)
            if (v is MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar cv && c.CombatState != null)
            {
                try
                {
                    double r = (double)cv.Calculate(null);
                    if (c.TargetType == TargetType.AnyEnemy)
                        foreach (var e in c.CombatState.Enemies.Where(e => e.IsAlive)) r = Math.Max(r, (double)cv.Calculate(e));
                    return ModAmount(c, key, r);
                }
                catch { }
            }
            // ExtraDamage / ExtraBlock of a calculated card is a per-unit multiplier, not flat damage
            if ((key == "ExtraDamage" && c.DynamicVars.ContainsKey("CalculatedDamage")) || (key == "ExtraBlock" && c.DynamicVars.ContainsKey("CalculatedBlock"))) return 0;
            // FingerSupportLine: each X gains a random 0..Block -> expected Block / 2
            if (key == "Block" && c.GetType().Name == "FingerSupportLine") return (double)v.BaseValue / 2;
            // Toxic-like statuses: Damage hits the owner at turn end while held, it is not dealt on play
            if (key == "Damage" && c.Type is CardType.Status or CardType.Curse) return 0;
            // a Power's Damage / Block is a triggered effect, not dealt on play
            if (c.Type == CardType.Power && key is "Damage" or "Block") return 0;
        }
        var pv = (double)v.PreviewValue;
        double val = pv > 0 ? pv : (double)v.BaseValue;
        if (MagoPrev != null && ModAmount(c, key, (double)v.BaseValue) is var mvv && mvv != (double)v.BaseValue) val = mvv;
        return MajokaReqFix ? VarFixed(c, key, val) : val;
    }

    /// <summary>
    /// var_audit.py (12/17): vars whose name reads as a gain but the card text uses as a requirement, cost or set-to value.
    /// WorldVanquisher / WitchesSabbath MajokaPower = requirement; GiveItATry / HikamiMeruruExaid / PsychicPhotograph /
    /// SteelBallRun "raise Majoka to X" = gain max(0, X - current); Perjury SusPower = Suspicion spent; SmokeOutEvidence Cards =
    /// cards exhausted; MiriaPuppet Cards = cards transformed (not draw).
    /// </summary>
    static readonly HashSet<string> MajokaSetTo = new() { "GiveItATry", "HikamiMeruruExaid", "PsychicPhotograph", "SteelBallRun" };
    static readonly HashSet<(string, string)> NotGain = new()
    {
        ("WorldVanquisher", "MajokaPower"), ("WitchesSabbath", "MajokaPower"), ("Perjury", "SusPower"),
        ("SmokeOutEvidence", "Cards"), ("MiriaPuppet", "Cards"),
    };
    static double VarFixed(CardModel c, string key, double val)
    {
        string n = c.GetType().Name;
        if (NotGain.Contains((n, key))) return 0;
        if (key == "MajokaPower" && (MajokaSetTo.Contains(n) || CocoSetTo && n == "TreeHollow"))
        {
            int cur = c.Owner?.Creature?.Powers.FirstOrDefault(p => p.GetType().Name == "MajokaPower")?.Amount ?? 0;
            return Math.Max(0, val - cur);
        }
        return val;
    }

    /// <summary>估計打出 card 的即時價值（未除以費用）。</summary>
    /// <summary>Set by the simulator for a party: value of a card with its effect on the teammates, may change the target.</summary>
    public delegate double TeamHook(Policy policy, CardModel c, Player player, ICombatState combat, double value, ref Creature? target);
    public static TeamHook? Team;

    public double PlayValue(CardModel c, Player player, ICombatState combat, int turn, int unmetIncoming, out Creature? target)
    {
        double v = PlayValueSelf(c, player, combat, turn, unmetIncoming, out target);
        return Team != null && v > -1000 && this["mp_team"] > 0 ? Team(this, c, player, combat, v, ref target) : v;
    }

    double PlayValueSelf(CardModel c, Player player, ICombatState combat, int turn, int unmetIncoming, out Creature? target)
    {
        target = null;
        var enemies = combat.Enemies.Where(e => e.IsAlive).ToList();
        int hits = Hits(c);
        double dmg = c.GetType().Name == "EnergySword"
            ? Var(c, "Damage") + EnergySwordPowerHits(c) * Var(c, "ExtraDamage")
            : AttackDamage(c, includeExtra: true) * hits;
        double block = CardBlock(c);
        double v = this["w_quality"] * CardValues.Quality(c) + Features(c, enemies.Count);
        if (this["self_damage"] > 0 && IsSelfDamage(c) && dmg > 0) { v -= this["self_damage"] * this["w_block"] * dmg / 10.0; dmg = 0; }
        if (Var(c, "HpLoss") >= player.Creature.CurrentHp) return -1000;   // 自傷致死
        v += CardValues.PlayBias(c);
        if (c.TargetType == TargetType.AllEnemies) dmg *= Math.Max(1, enemies.Count);
        if (dmg > 0)
        {
            v += this["w_damage"] * dmg / 10.0;
            if (c.TargetType == TargetType.AnyEnemy && enemies.Count > 0)
            {
                // 先打能擊殺的；否則依 (剩餘 HP − 威脅) 最低

                // Illusion（會復活的召喚物）：打倒只讓它少行動一回合，有其他敵人時不當成擊殺目標
                bool skipIll = (this["target_illusion"] > 0 || this["anan_status"] > 0 && AnanOn(player) && HasPw(player.Creature, "SicklyPower")) && enemies.Any(e => !IsIllusion(e));
                bool crab = CrabBalance(enemies);
                // calc_target: target-dependent damage (CalculatedDamage, e.g. TheMoon by the target's Poison / Doom / Burn):
                // dmg above is the best enemy's value, so kill checks and the target must use each enemy's own damage
                Func<Creature, double> dOf = _ => dmg;
                if (this["calc_target"] > 0 && c.DynamicVars.TryGetValue("CalculatedDamage", out var cdv)
                    && cdv is MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar ccv)
                {
                    var per = new Dictionary<Creature, double>();
                    try { foreach (var e in enemies) per[e] = (ModAmount(c, "CalculatedDamage", (double)ccv.Calculate(e)) + Var(c, "Damage")) * hits; } catch { per.Clear(); }
                    if (per.Count == enemies.Count && per.Values.Max() > per.Values.Min() + 1)
                    {
                        dOf = e => per[e];
                        var best = enemies.Where(e => !(skipIll && IsIllusion(e))).DefaultIfEmpty(enemies[0]).OrderByDescending(e => per[e]).First();
                        if (!enemies.Any(e => e.CurrentHp + e.Block <= per[e]))
                        {
                            target = best;
                            goto calcTargetDone;
                        }
                    }
                }
                var killable = enemies.Where(e => e.CurrentHp + e.Block <= dOf(e) && !(skipIll && IsIllusion(e) && ThreatOf(e, player) == 0)
                                                  && !(crab && HasPw(e, "CrabRagePower")))
                    .OrderByDescending(e => ThreatOf(e, player)).FirstOrDefault();
                target = QueenFirst(player, enemies) is { } queenT ? queenT : CrabFocus(enemies) ? enemies.OrderBy(e => e.CurrentHp).First() : killable ?? (crab
                    ? enemies.OrderByDescending(e => e.CurrentHp + e.Block).First()
                    : enemies.OrderBy(e => e.CurrentHp + e.Block - this["target_threat"] * ThreatOf(e, player)
                                           + (skipIll && IsIllusion(e) ? 1000 : 0) + (MinionLow(e, enemies) ? 500 : 0)).First());
                if (killable != null) v += this["w_kill"] * ((skipIll && IsIllusion(killable) ? 0 : 1) + ThreatOf(killable, player) / 10.0);
                calcTargetDone:;
            }
        }
        if (block > 0)
        {
            double useful = Math.Min(block, unmetIncoming);
            v += this["w_block"] * useful / 10.0 + this["w_block_excess"] * (block - useful) / 10.0;
        }
        if (SwordCards.Contains(c.GetType().Name) && player.PlayerCombatState is { } swordState)
            v += SwordCycleValue(player, RemainingTurns(player, swordState, enemies), c.EnergyCost.GetResolved());
        if (ModeledEffect(c.GetType().Name) && player.PlayerCombatState is { } engineState)
        {
            v += EngineValue(c, player, engineState, RemainingTurns(player, engineState, enemies), enemies, out var dash);
            v += dash.Score(engineState.Energy);
            if (c.GetType().Name == "TheIdolOfTheStage") v += this["w_energy"] * (c.IsUpgraded ? 3 : 2);
        }
        else if (c.Type == CardType.Power) v += this["w_power"] * Math.Max(0, 1 - this["power_decay"] * (turn - 1));
        // 安安 書頁（book_rule）：猶格索托斯 全體暈眩 ≈ 擋下本回合全部來襲；克蘇魯 每回合受傷上限 15 ≈ 擋下超過 15 的部分（並每回合 +1 力量）
        if (this["book_rule"] > 0)
        {
            var cn = c.GetType().Name;
            if (cn == "PageYogSothoth") v += this["w_block"] * unmetIncoming / 10.0;
            if (cn == "PageCthulhu" && !HasPw(player.Creature, "CallOfCthulhuPower"))
                v += this["w_block"] * Math.Max(0, unmetIncoming - 15) / 10.0 + this["w_power"] * 0.5;
        }
        // 產生衍生卡的牌（gen_value）：以提示中引用的卡（衍生卡）的品質估值；X 費 × 能量張數（例如 蕾雅 投影 → 鍛造長矛、你未曾見過的 → 極限衝刺）
        v += GenValue(c, player);
        if (this["mp_sacrifice"] > 0)
        {
            var cn = c.GetType().Name;
            var mates = combat.PlayerCreatures.Where(a => a != player.Creature && a.IsAlive && a.Player != null).ToList();
            if (cn == "DyingMessage")
            {
                // kills its owner: only worth it when the incoming hit is lethal anyway and someone is left to receive the buff
                if (mates.Count == 0 || unmetIncoming < player.Creature.CurrentHp) return -1000;
                return this["w_power"] + mates.Count;
            }
            if (cn == "LetHeartBurn" && this["mp_heartburn"] > 0)
            {
                // drops us to 1 HP for that much Burn on every enemy: only when a teammate can carry the fight
                // and either we die this turn anyway or the Burn covers most of the enemies' HP
                int loss = player.Creature.CurrentHp - 1;
                double enemyHp = enemies.Sum(e => e.CurrentHp + e.Block);
                if (mates.Count == 0 || loss <= 0) return -1000;
                bool doomed = unmetIncoming >= player.Creature.CurrentHp;
                if (!doomed && loss * enemies.Count < 0.6 * enemyHp) return -1000;
                if (!doomed && unmetIncoming > 0 && loss * enemies.Count < enemyHp) return -1000;
                return this["w_kill"] + this["w_power"];
            }
            if (cn is "ScapeGoat" or "LeiaProtect")
            {
                // our block; the covered ally's attack damage is redirected to us
                if (mates.Count == 0) return -1000;
                double Need(Creature a) => Math.Max(0, IncomingDamage(a.Player!, combat) - a.Block);
                double Share(Creature a) => (double)a.CurrentHp / Math.Max(1, a.MaxHp);
                var t = mates.OrderByDescending(Need).ThenBy(Share).First();
                double take = unmetIncoming + Need(t);
                if (take - block >= player.Creature.CurrentHp) return -1000;
                // mp_cover_strict: only redirect when it saves the ally or moves damage to a clearly healthier player
                if (this["mp_cover_strict"] > 0 && Need(t) > 0 && Need(t) < t.CurrentHp && Share(t) > Share(player.Creature) - 0.2) return -1000;
                target = t;
                double sv = this["w_quality"] * CardValues.Quality(c) + this["w_block"] * Math.Min(block, take) / 10.0;
                if (Need(t) >= t.CurrentHp) sv += this["w_kill"];   // saves the ally from dying
                sv += this["w_block"] * Need(t) / 10.0 * Math.Max(0, Share(player.Creature) - Share(t)); // move damage to the healthier player
                return sv;
            }
        }
        if (c.TargetType == TargetType.AnyEnemy && target == null && enemies.Count > 0)
        {
            bool skipIll = (this["target_illusion"] > 0 || this["anan_status"] > 0 && AnanOn(player) && HasPw(player.Creature, "SicklyPower")) && enemies.Any(e => !IsIllusion(e));
            target = enemies.OrderBy(e => e.CurrentHp + e.Block - this["target_threat"] * ThreatOf(e, player) + (skipIll && IsIllusion(e) ? 1000 : 0)).First();
        }
        if (c.TargetType == TargetType.AnyAlly)
        {
            // multiplayer: give it to the ally with the most unblocked incoming damage (ties: lowest HP share);
            // block value is re-based on that ally's need instead of our own
            var allies = combat.PlayerCreatures.Where(a => a != player.Creature && a.IsAlive && a.Player != null).ToList();
            target = null;
            if (allies.Count > 0 && this["ally_target"] >= 2)
            {
                // effect-based: value the card's block/heal/strength/dexterity/energy/draw on each ally, give it to the best one
                target = allies.OrderByDescending(a => AllyGain(c.DynamicVars, a, combat)).ThenBy(a => (double)a.CurrentHp / Math.Max(1, a.MaxHp)).First();
                v += AllyGain(c.DynamicVars, target, combat) - AllyGain(c.DynamicVars, player.Creature, combat);
            }
            else if (allies.Count > 0 && this["ally_target"] > 0)
            {
                double Need(Creature a) => Math.Max(0, IncomingDamage(a.Player!, combat) - a.Block);
                target = allies.OrderByDescending(a => AllyBonusMatch(c, a)).ThenByDescending(Need).ThenBy(a => (double)a.CurrentHp / Math.Max(1, a.MaxHp)).First();
                if (block > 0)
                    v += this["w_block"] * (Math.Min(block, Need(target)) - Math.Min(block, unmetIncoming)) / 10.0;
            }
        }
        else if (c.TargetType == TargetType.AnyPlayer && c.GetType().Name == "Inhibition"
                 && combat.PlayerCreatures.Where(a => a.IsAlive && a.Player != null).OrderByDescending(a => PowerAmt(a, "InhibitionPower") >= 1 ? -1 : PowerAmt(a, "MurderousImpulsePower"))
                        .ThenBy(a => a == player.Creature ? 1 : 0).FirstOrDefault() is { } inh)
        {
            // Inhibition only stops Murderous Impulse friendly fire: put it on the player with the most stacks
            target = inh;
        }
        else if (c.TargetType == TargetType.AnyPlayer && this["ally_target"] >= 2
                 && combat.PlayerCreatures.Where(a => a != player.Creature && a.IsAlive && a.Player != null).ToList() is { Count: > 0 } mates)
        {
            // may target self or an ally: switch to an ally only if the effect is worth more there
            var best = mates.OrderByDescending(a => AllyGain(c.DynamicVars, a, combat)).First();
            double gSelf = AllyGain(c.DynamicVars, player.Creature, combat), gBest = AllyGain(c.DynamicVars, best, combat);
            if (gBest > gSelf + 1e-9) { target = best; v += gBest - gSelf; }
        }
        return v;
    }

    /// <summary>
    /// Value of a card's or potion's self-type effects if applied to creature a (multiplayer targeting):
    /// block vs that creature's unblocked incoming damage, heal vs missing HP, strength/vigor vs attacks in its hand,
    /// dexterity, and energy/draw only while that player is still in its play phase.
    /// </summary>
    public double AllyGain(MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVarSet vars, Creature a, ICombatState combat)
    {
        double V(string k) => vars.TryGetValue(k, out var d) ? (double)d.BaseValue : 0;
        var pl = a.Player;
        if (pl == null || !a.IsAlive) return 0;
        bool turn = pl.PlayerCombatState?.Phase == PlayerTurnPhase.Play;
        int attacks = turn ? pl.PlayerCombatState!.Hand.Cards.Count(k => k.Type == CardType.Attack) : 0;
        double need = Math.Max(0, IncomingDamage(pl, combat) - a.Block);
        double g = 0;
        double blk = V("Block");
        if (blk > 0) g += this["w_block"] * Math.Min(blk, need) / 10.0 + this["w_block_excess"] * Math.Max(0, blk - need) / 10.0;
        double heal = V("Heal");
        if (heal > 0) g += this["w_heal"] * Math.Min(heal, a.MaxHp - a.CurrentHp);
        double str = V("StrengthPower") + V("VigorPower");
        if (str > 0) g += this["w_damage"] * str * attacks / 10.0 + this["w_str"] * V("StrengthPower") * 0.5;
        double dex = V("DexterityPower");
        if (dex > 0) g += this["w_dex"] * dex;
        if (turn) g += this["w_energy"] * V("Energy") + this["w_draw"] * V("Cards");
        return g;
    }

    static bool IsTarot(CardModel c)
    {
        for (var b = c.GetType().BaseType; b != null; b = b.BaseType)
            if (b.Name == "HoshoMagoArcanaBase") return true;
        return false;
    }

    static bool IsIllusion(Creature e) => e.Powers.Any(pw => pw.GetType().Name == "IllusionPower");

    /// <summary>
    /// 被包圍（SurroundedPower，Kaiser Crab）：玩家面向一側，背後的敵人攻擊 ×1.5；打出指定目標的牌會轉向面對該目標那一側。
    /// side：+1 = 帶 BackAttackLeft（玩家面向 Left 時在前方）、−1 = 帶 BackAttackRight、0 = 沒有方位。
    /// </summary>
    static int Side(Creature e) => HasPw(e, "BackAttackLeftPower") ? 1 : HasPw(e, "BackAttackRightPower") ? -1 : 0;

    /// <summary>目前面向的那一側（+1 / −1）；沒有被包圍則 0。</summary>
    static int FacingSide(Player player)
    {
        var pw = player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "SurroundedPower");
        if (pw == null) return 0;
        string f = pw.GetType().GetProperty("Facing")?.GetValue(pw)?.ToString() ?? "";
        return f == "Left" ? 1 : f == "Right" ? -1 : 0;
    }

    static bool HasPw(Creature e, string n) => e.Powers.Any(pw => pw.GetType().Name == n);

    /// <summary>爪牙（MinionPower）：領袖（非爪牙）死亡後爪牙放棄戰鬥 → 領袖活著時，打不死的爪牙排在後面。</summary>
    bool MinionLow(Creature e, IList<Creature> enemies) =>
        this["focus_leader"] > 0 && HasPw(e, "MinionPower")
        && enemies.Any(o => o != e && o.IsAlive && !HasPw(o, "MinionPower") && o.MaxHp >= this["focus_leader_hp"]);   // 只對 Boss 級領袖（例如 KinPriest）；第一幕小怪群集中打領袖反而吃虧

    /// <summary>螃蟹之怒（CrabRagePower）：一個死掉另一個 +5 力量 +99 格擋 → 平均削血，先打血多的。</summary>
    bool CrabBalance(IList<Creature> enemies) =>
        this["crab_balance"] > 0 && this["b2_crab"] <= 0 && enemies.Count(o => o.IsAlive && HasPw(o, "CrabRagePower")) >= 2
        // 重新接合（ReattachPower，Decimillipede）：一節死後 2 回合以 25 血復活（其他節活著時）→ 同樣平均削血，讓各節接連死掉
        || this["reattach_balance"] > 0 && enemies.Count(o => o.IsAlive && HasPw(o, "ReattachPower")) >= 2;

    /// <summary>b2_crab: both claws alive -> the one with less HP dies first (half the attacks gone beats +6 Strength; the 99 Block is gone at its next turn).</summary>
    bool CrabFocus(IList<Creature> enemies) =>
        this["b2_crab"] > 0 && enemies.Count(o => o.IsAlive && HasPw(o, "CrabRagePower")) >= 2;

    /// <summary>b2_queen: the Queen when killing her first (the Amalgam is her minion) takes fewer turns than Amalgam then Queen; else null.</summary>
    Creature? QueenFirst(Player player, IList<Creature> enemies)
    {
        if (this["b2_queen"] <= 0 || player.PlayerCombatState is not { } pcs) return null;
        var q = enemies.FirstOrDefault(e => e.IsAlive && e.Monster?.GetType().Name == "Queen");
        var a = enemies.FirstOrDefault(e => e.IsAlive && e.Monster?.GetType().Name == "TorchHeadAmalgam");
        if (q == null || a == null) return null;
        double d = this["b2_queen"] * PerTurnDamage(pcs), qh = q.CurrentHp + q.Block, free = Math.Max(1, 4 - (player.Creature.CombatState?.RoundNumber ?? 1));
        double tq = qh <= free * d ? qh / d : d <= 20 ? 99 : free + (qh - free * d) / (d - 20);
        return tq < (qh + a.CurrentHp) / d ? q : null;
    }

    /// <summary>b2_idle / b2_ghost: cards that would be used up for nothing while no enemy can take damage.</summary>
    static bool UsedUp(CardModel c, bool ghost) => c.Type != CardType.Power
        && (IsGun(c) || !ghost && c.GetType().Name is "PanicButton"
            || c.Keywords.Contains(CardKeyword.Exhaust) && (c.Type == CardType.Attack || !ghost && (Var(c, "Block") > 0 || c.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies)));

    static readonly HashSet<string> HandledVars = new()
    {
        "Damage", "CalculatedDamage", "ExtraDamage", "Repeat", "Block", "CalculatedBlock",
        "CalculationBase", "CalculationExtra", "Calculated", "Gold", "MaxHp",
    };

    /// <summary>calc_fix: vars that are not an effect amount (vardump 12/18): costs, requirements, caps, per-unit multipliers,
    /// scores, conditional bonus amounts (folded into Var by MagoVar) and amounts other rules already value.</summary>
    static readonly HashSet<string> NotEffectVars = new()
    {
        "EquipmentScore", "BulletCost", "MajokaRequired", "EnergyThreshold", "MinCards", "StrengthCap", "MaxPlays", "MaxHits",
        "BattlesRemaining", "Progress", "BeheadedThreshold", "DamagePerCard", "DamagePerProgress", "BlockPerArgument", "BlockPerCost",
        "Multiplier", "BaseMultiplier", "ElevatorMultiplier", "DoubleElevatorDamage", "DoubleEelDamage", "DamageMultiplier",
        "BlockMultiplier", "SelfDamageMultiplier", "ReflectMultiplier", "Hits", "DevilBonus", "HangedManCards", "StrengthRepeatBonus",
        "DeathDoom", "TemperanceBlock", "ExhaustedCards", "BonusPerGun", "FireballGainPerSpread", "NanokaPieces", "Firepower",
        "TheLoversPower", "Summon", "SusPower", "BlazingPower", "BonusBlock", "AllyBlock", "AllyDoom", "DamageReductionPercent",
        "Attacks", "Draw", "Transform", "Evidence", "MajokaThreshold", "Threshold", "VulnerableThreshold", "DamagePerUse", "BonusDamage",
    };
    /// <summary>calc_fix: vanilla-like effects that have a weight of their own instead of w_var_other.</summary>
    static string? CalcFixBucket(string key) => key switch
    {
        "VigorPower" or "TemporaryStrength" or "FleetingStrengthPower" => "w_str",
        "FleetingDexterityPower" => "w_dex",
        "BleedPower" => "w_dot",
        "HealingPower" or "RegenPower" => "w_heal",
        "PlatingPower" => "w_dex",
        "EnemyDoom" => "w_dot",
        _ => null,
    };

    /// <summary>卡牌其他變數（抽牌、能量、施加能力…）換算的價值；權重由 bench 調參學習。</summary>
    double Features(CardModel c, int enemyCount)
    {
        // These variables describe triggers, not immediate stats or draw.
        if (c.GetType().Name is "SmoothMove" or "StrongSake" or "GameOfSurvival" or "BisqueDollHolic") return 0;
        if (c.GetType().Name == "NanokaExtremeDash") return DrawWeight * Var(c, "Cards");
        double v = 0;
        if (ClVars && ColorlessRules.Aliased(c))
            return (this["w_vuln"] * Var(c, "VulnerablePower") + this["w_weak"] * Var(c, "WeakPower")) * (c.TargetType == TargetType.AllEnemies ? Math.Max(1, enemyCount) : 1)
                + this["w_str"] * Var(c, "StrengthPower") + this["w_dex"] * Var(c, "DexterityPower") + this["w_energy"] * Var(c, "Energy") + DrawWeight * Var(c, "Cards");
        // calc_fix: tarot amounts that exist only through a deck condition / combat state (no var of their own)
        if (CalcFix && IsTarot(c))
        {
            if (!c.DynamicVars.ContainsKey("DoomPower")) v += this["w_dot"] * Var(c, "DoomPower") * (c.TargetType == TargetType.AllEnemies ? Math.Max(1, enemyCount) : 1);
            if (!c.DynamicVars.ContainsKey("Energy")) v += this["w_energy"] * Var(c, "Energy");
        }
        foreach (var dv in c.DynamicVars.Values)
        {
            var key = dv.Name;
            if (HandledVars.Contains(key)) continue;
            if (GenFix && key == "Cards" && IsGenCount(c)) continue;   // generation count, valued by GenValue
            if (key is "StrengthLoss" or "EnemyStrengthLoss" && this["w_reduce_block"] > 0) continue;   // 已換算成本回合格擋

            if (key == "FloatingPower" && this["w_float"] > 0) continue;   // 漂浮另外換算
            if (key == "AccuratePower" && this["accurate_rule"] > 0) continue;   // 精準另外依槍擊傷害換算
            if (key == "JigaiPower" && JigaiAware) continue;  // 已換算成減傷＋傷害
            if (key == "KotodamaCost" && this["kotodama_block"] > 0) continue;
  // 花費不是收益（寫字板格擋另外換算）

            if (CalcFix && NotEffectVars.Contains(key)) continue;   // costs, thresholds, multipliers, scores, values handled elsewhere
            double x = CalcFix ? Var(c, key) : (double)(dv.PreviewValue > 0 ? dv.PreviewValue : dv.BaseValue);
            if (MajokaReqFix && !CalcFix) x = VarFixed(c, key, x);
            if (x == 0) continue;
            string w = CalcFix && CalcFixBucket(key) is { } cb ? cb : key switch
            {
                "Cards" => "_draw",
                "Energy" => "w_energy",
                "VulnerablePower" => "w_vuln",
                "WeakPower" => "w_weak",
                "StrengthPower" => "w_str",
                "DexterityPower" => "w_dex",
                "PoisonPower" or "BurnPower" or "DoomPower" => "w_dot",
                "Heal" => "w_heal",
                "HpLoss" => "w_hploss",
                "MajokaPower" => "w_majoka",
                "GuiltPower" => "w_guilt",              // Ema：罪惡＝審判攻擊加傷（每次審判攻擊後減半）
                "CluePower" => "w_clue",               // Sherry：每 5 層 +1 力量與 1 次調查時刻（放大鏡：力量另減受到的攻擊傷害）
                "HidingPower" => "w_hiding",            // Coco: each turn +1 block +1 majoka per stack (lasts the combat)
                "LiveStreamModePower" => "w_livestream", // Coco: end of turn damage = stacks, then -1 stack; hit enemies become fans
                _ => "w_var_other",
            };
            double mult = FxT(c) == TargetType.AllEnemies && w is "w_vuln" or "w_weak" or "w_dot" ? Math.Max(1, enemyCount) : 1;
            // multiplayer: Vulnerable on an enemy boosts every teammate's attacks, Weak cuts its attacks on every player
            // (monster attacks hit all players) -> worth more per living teammate
            if (this["mp_team_debuff"] > 0 && w is "w_vuln" or "w_weak" && c.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies
                && c.Owner?.Creature.CombatState?.PlayerCreatures.Count(a => a != c.Owner.Creature && a.IsAlive) is > 0 and var mates)
                mult *= 1 + this["mp_team_debuff"] * mates;
            // 給自己的減益（米莉亞等）：不是對敵效果。牌組有轉移減益的牌（LuckTransfer）時算正收益，否則算代價
            // 治療（HealingPower，類似再生）：N 層總共回 N(N+1)/2
            if (key == "HealingPower" && this["healing_power"] > 0) { v += this["w_heal"] * x * (x + 1) / 2; continue; }
            // heal_cap: a heal is worth only the HP it can restore (GrandHeal at 78/80 was played as a 20-HP heal)
            if (key == "Heal" && this["heal_cap"] > 0 && c.Owner?.Creature is { } hc)
            {
                var team = hc.CombatState?.PlayerCreatures.Where(a => a.IsAlive && a.Player != null).ToList() ?? new() { hc };
                x = c.TargetType is TargetType.AllAllies or TargetType.AnyAlly or TargetType.AnyPlayer && team.Count > 1
                    ? team.Max(a => Math.Min(x, a.MaxHp - a.CurrentHp)) : Math.Min(x, hc.MaxHp - hc.CurrentHp);
            }
            if (this["w_self_debuff"] > 0 && c.TargetType == TargetType.Self && w is "w_vuln" or "w_weak" or "w_dot")
            {
                v += (debuffPayoff ? this["w_self_debuff_payoff"] : -this["w_self_debuff"]) * x;
                continue;
            }
            v += (w == "_draw" ? DrawWeight : this[w]) * x * mult;
        }
        return v;
    }

    /// <summary>本回合敵方攻擊因此卡減少的傷害：暫時減力量（StrengthLoss／EnemyStrengthLoss）每段少 N（以每段傷害為上限）；虛弱少 25%（已虛弱不重複）。

    /// 單體卡取威脅最高的敵人、E/summary>
    /// <summary>jigai_rule 開關（ChooseCard 時設定）：安安 自害城 JigaiPower＝敵人本回合暫時減力量 N，敵方回合開始受 N 點無法格擋傷害。</summary>
    public static bool JigaiAware;

    /// <summary>產生衍生卡的牌（w_gen）：提示中引用的卡的品質平均 × 張數（X 費 = 能量）。</summary>
    double GenValue(CardModel c, Player player)
    {
        if (this["w_gen"] <= 0 || c.GetType().Name == "BookOfGreatOldOnes" || ModeledEffect(c.GetType().Name)) return 0;
        try
        {
            var gens = c.HoverTips.OfType<MegaCrit.Sts2.Core.HoverTips.CardHoverTip>().Select(t => t.Card)
                .Where(k => k.GetType() != c.GetType()).ToList();
            if (gens.Count == 0) return 0;
            double n = c.EnergyCost.CostsX ? Math.Max(0, player.PlayerCombatState?.Energy ?? 0) : 1;
            if (this["gen_count"] > 0 && GenCards.Table.TryGetValue(c.GetType().Name, out var g))
            {
                double copies = g.Count * (g.CardsVar && c.DynamicVars.TryGetValue("Cards", out var cv) ? Math.Max(1, (double)cv.BaseValue) : 1);
                n = Math.Min(n * copies, this["gen_cap"]);
                n *= g.Pile switch { "Draw" => this["gen_draw_disc"], "Discard" => 0.5 * this["gen_draw_disc"], _ => 1.0 };
            }
            return this["w_gen"] * n * gens.Average(k => CardValues.Quality(k));
        }
        catch { return 0; }
    }

    static readonly HashSet<string> SelfDamageCards = new() { "Suicide", "DirtyEhe", "UnsteadyLegs", "FinalCountdown", "BloodDraw" };
    /// <summary>Damage 變數是打自己的牌（自刎歸天與其子類別等）。</summary>
    internal static bool IsSelfDamage(CardModel c)
    {
        for (var t = c.GetType(); t != null && t != typeof(CardModel); t = t.BaseType)
            if (SelfDamageCards.Contains(t.Name)) return true;
        return false;
    }

    /// <summary>處刑關鍵字（ManosabaKeywords.Execution，自訂 CardKeyword）。</summary>
    internal static bool IsExecution(CardModel c)
    {
        ExecKw ??= AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => { try { return a.GetTypes().FirstOrDefault(t => t.Name == "ManosabaKeywords"); } catch { return null; } })
            .FirstOrDefault(t => t != null)?.GetField("Execution")?.GetValue(null) is CardKeyword k0 ? k0 : (CardKeyword)(-1);
        return (int)ExecKw.Value != -1 && c.Keywords.Contains(ExecKw.Value);
    }
    static CardKeyword? ExecKw;

    static System.Reflection.MethodInfo? kotodamaGet;
    static bool kotodamaLooked;
    /// <summary>安安的言靈（KotodamaEnergy.Get，反射取得；非安安為 0）。</summary>
    internal static int KotodamaOf(Player player)
    {
        try
        {
            if (!kotodamaLooked)
            {
                kotodamaLooked = true;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] ts; try { ts = a.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { ts = e.Types.Where(t => t != null).ToArray()!; } catch { continue; }
                    if (ts.FirstOrDefault(t => t.Name == "KotodamaEnergy") is { } kt) { kotodamaGet = kt.GetMethod("Get", new[] { typeof(Player) }); break; }
                }
            }
            return kotodamaGet?.Invoke(null, new object[] { player }) is int k ? k : 0;
        }
        catch { return 0; }
    }

    /// <summary>預計剩餘回合數（含本回合）：敵人總生命＋格擋 ÷ 我方每回合平均輸出（全牌堆平均攻擊傷害 × 預期打出張數，至少 6）。</summary>
    /// <summary>gambit_rule: TheGambitPower is on (any unblocked attack damage kills).</summary>
    bool GambitOn(Player player) =>
        this["gambit_rule"] > 0 && player.Creature.Powers.Any(pw => pw.GetType().Name == "TheGambitPower");

    /// <summary>HP that an enemy attack must get through to kill: 1 under TheGambit (gambit_rule).</summary>
    int LethalAttackHp(Player player) => GambitOn(player) ? 1 : player.Creature.CurrentHp + DlSpare(player);
    /// <summary>hiro8_pot: HP that the DeathLoop revive gives back when the next hit kills Hiro.</summary>
    int DlSpare(Player player) => this["hiro8_pot"] > 0 && IsHiro(player) && HasPw(player.Creature, "DeathLoopPower")
        ? Math.Max(1, player.Creature.MaxHp * Math.Min(100, MajokaOf(player)) / 100) : 0;

    internal static double RemainingTurns(Player player, PlayerCombatState pcs, List<Creature> enemies)
        => (enemies.Sum(e => e.CurrentHp + e.Block) + (BossForms > 0 ? BossForms * EncounterRules.FormsHp(player.Creature.CombatState) : 0)) / PerTurnDamage(pcs);
    internal static double BossForms;

    /// <summary>Expected card Block per turn from the whole combat deck.</summary>
    internal static double PerTurnBlock(PlayerCombatState pcs)
    {
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        if (all.Count == 0) return 0;
        return Math.Min(5, pcs.MaxEnergy / Math.Max(0.5, all.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())))) * all.Sum(k => CardBlock(k)) / all.Count;
    }

    /// <summary>Expected attack damage per turn from the whole combat deck (min 6).</summary>
    internal static double PerTurnDamage(PlayerCombatState pcs)
    {
        if (ptdCache == null) return PerTurnDamageNow(pcs);
        if (!ptdCache.TryGetValue(pcs, out var d)) ptdCache[pcs] = d = PerTurnDamageNow(pcs);
        return d;
    }

    /// <summary>Set while one card is chosen: nothing is played meanwhile, so the value of the deck stays the same (a deck of hundreds of copies was read again for every card).</summary>
    [ThreadStatic] static Dictionary<PlayerCombatState, double>? ptdCache;

    static double PerTurnDamageNow(PlayerCombatState pcs)
    {
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards)
            .Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        double perTurn = 6;
        if (all.Count > 0)
        {
            double avgCost = Math.Max(0.5, all.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
            double played = Math.Min(5, pcs.MaxEnergy / avgCost);
            perTurn = Math.Max(6, played * all.Where(k => k.Type == CardType.Attack).Sum(k => AttackDamage(k) * Hits(k)) / all.Count);
        }
        return perTurn;
    }

    /// <summary>
    /// 非攻擊招式的長期代價（換算成生命）：塞狀態牌每張 2.5、對玩家減益 3（強力 6）、卡牌減益 3、自身強化 3、召喚 5。
    /// 只用於擊殺／集火的優先順序（本回合殺掉就不會發動），不計入本回合來襲傷害。
    /// </summary>
    static double SoftThreat(Creature e, bool sickly = false)
    {
        if (e.Monster == null) return 0;
        double s = 0;
        try
        {
            foreach (var it in e.Monster.NextMove.Intents)
                s += it switch
                {
                    MegaCrit.Sts2.Core.MonsterMoves.Intents.StatusIntent st => sickly ? 0 : 2.5 * Math.Max(1, st.CardCount),
                    MegaCrit.Sts2.Core.MonsterMoves.Intents.DebuffIntent d => d.IntentType.ToString().Contains("Strong") ? 6 : 3,
                    MegaCrit.Sts2.Core.MonsterMoves.Intents.CardDebuffIntent => 3,
                    MegaCrit.Sts2.Core.MonsterMoves.Intents.BuffIntent => 3,
                    MegaCrit.Sts2.Core.MonsterMoves.Intents.SummonIntent => 5,
                    _ => 0,
                };
        }
        catch { }
        return s;
    }

    static int HasPwAmt(Creature e, string name) => e.Powers.FirstOrDefault(pw => pw.GetType().Name == name)?.Amount ?? 0;

    /// <summary>奈葉香槍械牌（繼承 GunBase）。</summary>
    internal static bool IsGun(CardModel c)
    {
        for (var t = c.GetType(); t != null; t = t.BaseType) if (t.Name == "GunBase") return true;
        return false;
    }

    /// <summary>hiro2_weak: damage of enemy e this turn that the card's Strength loss / Weak cuts when played on e.</summary>
    static double CutOn(CardModel c, Creature e, Player player)
    {
        double strLoss = Var(c, "StrengthLoss") + Var(c, "EnemyStrengthLoss") + (JigaiAware ? Var(c, "JigaiPower") : 0), weak = Var(c, "WeakPower");
        int total = ThreatOf(e, player);
        if (total <= 0 || e.Monster == null || HasPw(e, "ArtifactPower")) return 0;
        int hitsE = e.Monster.NextMove.Intents.OfType<AttackIntent>().Sum(i => i is MultiAttackIntent m ? Math.Max(1, m.Repeats) : 1);
        double r = Math.Min(total, strLoss * Math.Max(1, hitsE));
        if (weak > 0 && !HasPw(e, "WeakPower")) r = Math.Min(total, r + 0.25 * (total - r));
        return r;
    }

    internal static double EnemyReduction(CardModel c, List<Creature> enemies, Player player)
    {
        double strLoss = Var(c, "StrengthLoss") + Var(c, "EnemyStrengthLoss") + (JigaiAware ? Var(c, "JigaiPower") : 0);
        double weak = Var(c, "WeakPower");
        if (strLoss <= 0 && weak <= 0) return 0;
        double Red(Creature e)
        {
            int total = ThreatOf(e, player);
            if (total <= 0 || e.Monster == null) return 0;
            int hitsE = e.Monster.NextMove.Intents.OfType<AttackIntent>().Sum(i => i is MultiAttackIntent m ? Math.Max(1, m.Repeats) : 1);
            double r = Math.Min(total, strLoss * Math.Max(1, hitsE));
            if (weak > 0 && !e.Powers.Any(pw => pw.GetType().Name == "WeakPower")) r = Math.Max(r, Math.Min(total, r + 0.25 * (total - r)));
            return r;
        }
        return FxT(c) == TargetType.AllEnemies ? enemies.Sum(Red) : enemies.Select(Red).DefaultIfEmpty(0).Max();
    }

    /// <summary>reduce_save: best damage this card's temp Strength loss would cut on one of the enemies' next turns (1..turns),
    /// per hit and capped by each attack, from the move state machine (all enemies summed for AllEnemies cards).</summary>
    static double FutureReductionBest(CardModel c, List<Creature> enemies, Player player, int turns)
    {
        double strLoss = Var(c, "StrengthLoss") + Var(c, "EnemyStrengthLoss");
        if (strLoss <= 0 || turns <= 0) return 0;
        var each = new List<double[]>();
        foreach (var e in enemies)
        {
            if (!e.IsAlive) continue;
            each.Add(FutureAttacks(e, player, turns + 1, mv =>
            {
                double r = 0;
                foreach (var intent in mv.Intents.OfType<AttackIntent>())
                {
                    double tot = 0;
                    try { tot = intent.GetTotalDamage(new[] { player.Creature }, e); } catch { }
                    int hits = intent is MultiAttackIntent mi ? Math.Max(1, mi.Repeats) : 1;
                    r += Math.Min(tot, strLoss * hits);
                }
                return r;
            }));
        }
        if (each.Count == 0) return 0;
        double best = 0;
        for (int t = 1; t <= turns; t++)
            best = Math.Max(best, c.TargetType == TargetType.AllEnemies ? each.Sum(a => a[t]) : each.Max(a => a[t]));
        return best;
    }

    /// <summary>Hanna 人偶連動：key 人偶用過後，value 人偶發金光（加成成立）。依 TonoHanna/Cards/*Puppet.cs 的 ShouldGlowGoldInternal。</summary>
    static readonly Dictionary<string, string[]> PuppetUnlocks = new()
    {
        ["NoahPuppet"] = new[] { "AnAnPuppet" },
        ["AnAnPuppet"] = new[] { "NoahPuppet" },
        ["SherryPuppet"] = new[] { "HannaPuppet" },
        ["HannaPuppet"] = new[] { "SherryPuppet" },
        ["EmaPuppet"] = new[] { "AlisaPuppet", "HiroPuppet", "NanokaPuppet" },
        ["MiriaPuppet"] = new[] { "LeiaPuppet" },   // Leia 需要 Miria「及」Coco 都用過；先打任一張都在推進條件
        ["CocoPuppet"] = new[] { "LeiaPuppet" },
    };

    /// <summary>cards 中有另一張人偶以 c 為前置條件、且尚未發光（c 還沒用過）。</summary>
    static bool PuppetEnables(CardModel c, IEnumerable<CardModel> hand)
    {
        if (!PuppetUnlocks.TryGetValue(c.GetType().Name, out var targets)) return false;
        foreach (var k in hand)
        {
            if (k == c || !targets.Contains(k.GetType().Name)) continue;
            bool g = false;
            try { g = k.ShouldGlowGold; } catch { }
            if (!g) return true;
        }
        return false;
    }

    /// <summary>牌組（本場所有牌堆）有把自身減益轉給敵人的牌。</summary>
    bool debuffPayoff;
    static readonly HashSet<string> DebuffTransfer = new() { "LuckTransfer" };

    /// <summary>Attacks whose hit count comes from the cards in hand (DeathPendulum: Skills in hand).</summary>
    static readonly HashSet<string> HandHitCards = new() { "DeathPendulum" };

    static readonly HashSet<string> MahouCards = new()
    {
        "DeathLoop", "GrandHeal", "LiquidManipulation", "SuperPunch", "MemorySharing", "SkyIsland", "Echoes",
        "GazeGuiding", "HallucinationMagic", "FireJudgementCourt", "Brainwash", "Clairvoyance",
    };
    /// <summary>The deck already holds the character's Mahou card (Ema has none in the map: treated as holding it).</summary>
    static bool HasMahou(Player player) =>
        player.Character?.GetType().Name == "SakurabaEma" || player.Deck.Cards.Any(k => MahouCards.Contains(k.GetType().Name));

    /// <summary>Product of the enemy's own powers' multipliers on a powered card attack from this player (clamped 0.1..4).</summary>
    static double TakeMul(Creature e, Player player)
    {
        double m = 1;
        foreach (var pw in e.Powers)
            try { m *= (double)pw.ModifyDamageMultiplicative(e, 10m, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, player.Creature, null, null); } catch { }
        return Math.Clamp(m, 0.1, 4);
    }

    static bool Vulnerable(Creature e) => e.Powers.Any(pw => pw.GetType().Name == "VulnerablePower");

    internal static int ThreatOf(Creature e, Player player)
    {
        if (e.Monster == null || DiesBeforeActing(e)) return 0;
        int t = 0;
        foreach (var intent in e.Monster.NextMove.Intents.OfType<AttackIntent>())
            try { t += intent.GetTotalDamage(new[] { player.Creature }, e); } catch { }
        return t;
    }

    /// <summary>
    /// 下回合預期傷害：依招式狀態機的下一招（MoveState.FollowUpState／FollowUpStateId）。
    /// 固定招式直接算；隨機分支依權重取平均；條件分支與無法判斷者回傳 0。傷害用目前力量等狀態估算。
    /// </summary>
    /// <summary>
    /// 每回合自動增加的力量（儀式、惡魔型態、高壓 2、地盤 1）與攻擊段數；拖越久每下越痛。
    /// </summary>
    /// <summary>Policy suck_growth, set by ChooseCard (Growth is static).</summary>
    internal static double SuckGrowth;
    internal static int BossGrowth;
    internal static (double growth, int hits) Growth(Creature e)
    {
        double g = 0;
        foreach (var pw in e.Powers)
        {
            switch (pw.GetType().Name)
            {
                case "RitualPower": g += Math.Max(1, pw.Amount); break;
                case "DemonFormPower": g += Math.Max(3, pw.Amount); break;
                case "HighVoltagePower": g += 2; break;
                case "TerritorialPower": g += 1; break;
                // suck_growth (user 12/12: the Stalker gains Strength, so kill it sooner even at some HP): Suck gives Amount
                // Strength on each attack that gets through - counted as that much growth per turn
                case "SuckPower": g += SuckGrowth * pw.Amount; break;
            }
        }
        int hits = 1;
        try
        {
            var atk = e.Monster?.NextMove.Intents.OfType<AttackIntent>().ToList();
            if (atk is { Count: > 0 }) hits = Math.Max(1, atk.Sum(a => (int)(a.GetType().GetProperty("Repeats")?.GetValue(a) ?? 1)));
        }
        catch { }
        if (BossGrowth > 0) g += EncounterRules.BossGrowth(e, hits, BossGrowth);
        return (g, hits);
    }

    /// <summary>
    /// Attack damage of enemy e on its next n moves (index 0 = the move it shows now), following its move state machine.
    /// Random branches give the weighted average; past an unknown branch the rest repeat the average so far.
    /// </summary>
    internal static double[] FutureAttacks(Creature e, Player player, int n,
        Func<MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState, double>? score = null)
    {
        var res = new double[Math.Max(0, n)];
        if (n <= 0) return res;
        try
        {
            var m = e.Monster;
            var sm = m?.MoveStateMachine;
            if (m == null || sm == null) return res;
            double Dmg(MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState mv)
            {
                if (score != null) return score(mv);
                double t = 0;
                foreach (var intent in mv.Intents.OfType<AttackIntent>())
                    try { t += intent.GetTotalDamage(new[] { player.Creature }, e); } catch { }
                return t;
            }
            object? st = m.NextMove;
            int i = 0;
            for (; i < n; i++)
            {
                if (st is MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState mv)
                {
                    res[i] = Dmg(mv);
                    st = mv.FollowUpState ?? (mv.FollowUpStateId != null && sm.States.TryGetValue(mv.FollowUpStateId, out var s2) ? s2 : null);
                }
                else if (st is MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.RandomBranchState rb)
                {
                    double sum = 0, wsum = 0;
                    foreach (var b in rb.States)
                    {
                        double w;
                        try { w = b.GetWeight(); } catch { continue; }
                        if (w <= 0 || !sm.States.TryGetValue(b.stateId, out var bs) || bs is not MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState bm) continue;
                        sum += w * Dmg(bm); wsum += w;
                    }
                    res[i] = wsum > 0 ? sum / wsum : (i > 0 ? res.Take(i).Average() : 0);
                    i++;
                    break;
                }
                else break;
            }
            double avg = i > 0 ? res.Take(i).Average() : 0;
            for (; i < n; i++) res[i] = avg;
        }
        catch { }
        return res;
    }

    internal static double NextThreat(Creature e, Player player)
    {
        try
        {
            var m = e.Monster;
            var sm = m?.MoveStateMachine;
            if (m == null || sm == null) return 0;
            var cur = m.NextMove;
            var next = cur.FollowUpState ?? (cur.FollowUpStateId != null && sm.States.TryGetValue(cur.FollowUpStateId, out var s) ? s : null);
            double Dmg(MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState mv)
            {
                double t = 0;
                foreach (var intent in mv.Intents.OfType<AttackIntent>())
                    try { t += intent.GetTotalDamage(new[] { player.Creature }, e); } catch { }
                return t;
            }
            switch (next)
            {
                case MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState mv:
                    return Dmg(mv);
                case MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.RandomBranchState rb:
                {
                    double sum = 0, wsum = 0;
                    foreach (var b in rb.States)
                    {
                        double w;
                        try { w = b.GetWeight(); } catch { continue; }
                        if (w <= 0 || !sm.States.TryGetValue(b.stateId, out var st) || st is not MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState bm) continue;
                        sum += w * Dmg(bm); wsum += w;
                    }
                    return wsum > 0 ? sum / wsum : 0;
                }
            }
        }
        catch { }
        return 0;
    }

    /// <summary>Draw piles are visible in game: draw value depends on what is left to draw (draw pile, else discard which reshuffles).</summary>
    public static bool PileAware;
    double drawW = double.NaN;
    bool noDraw;
    /// <summary>Cards of the last planned turn set (null: no plan, empty: end the turn).</summary>
    public HashSet<CardModel>? LastSet;
    static bool HasRelic(Player p, string name) => p.Relics.Any(r => r.GetType().Name == name);
    /// <summary>common_discard: the cards the turn plan would still play from this hand (null when it cannot be evaluated).</summary>
    public HashSet<CardModel>? PlannedCards(Player player, ICombatState combat)
    {
        try { ChooseCard(player, combat, player.PlayerCombatState!.TurnNumber, new HashSet<CardModel>()); return LastSet ?? new(); }
        catch { return null; }
    }
    double DrawWeight => double.IsNaN(drawW) ? this["w_draw"] : drawW;

    static readonly HashSet<string> StanceCards = new() { "StrikeChi", "StrikeJin", "StrikeTen", "MusouKen", "SeveringSpin" };
    static readonly HashSet<string> BloodPayoffs = new() { "PiercingBlood", "SuperNova", "Kesseiseki", "Karibarai", "Shiou", "Hyakuren" };
    static string? StanceOf(CardModel c) => c.GetType().Name switch { "StrikeTen" => "High", "StrikeJin" => "Mid", "StrikeChi" => "Low", _ => null };
    static double StanceDmg(string s) => s == "High" ? 1.2 : s == "Low" ? 0.8 : 1.0;
    static double StanceBlk(string s) => s == "High" ? 0.8 : s == "Low" ? 1.2 : 1.0;
    static readonly Dictionary<string, double> EnergyPerTurnPowers = new() { ["EnergyInFridge"] = 1, ["MysteriousJungler"] = 1 };
    static readonly HashSet<string> NextTurnEnergyCards =new() { "PicnicTime", "Prepare", "Dancing", "EnvironmentExplore", "NanokaSearch", "Persuasion", "WitchIslandCanFly" };
    static readonly HashSet<string> ThinCards =new() { "RapierTrick", "PaperMaking", "CleanUp", "Cotton", "WhatDoYouMean" };

    static double PileQuality(PlayerCombatState pcs)
    {
        var pile = pcs.DrawPile.Cards.Count > 0 ? pcs.DrawPile.Cards : pcs.DiscardPile.Cards;
        if (pile.Count == 0) return 0;
        return pile.Average(c => c.Type is CardType.Status or CardType.Curse ? -0.5 : CardValues.Quality(c));
    }

    public static int MajokaOf(Player player) =>
        player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "MajokaPower")?.Amount ?? 0;

    // Energy Sword deals its base hit and its Power-card scaling as separate hits.
    // Use the same combat-scoped history used by the card implementation.
    internal static double AttackDamage(CardModel c, bool includeExtra = false)
    {
        if (c.GetType().Name == "EnergySword")
            return Var(c, "Damage") + (includeExtra ? Var(c, "ExtraDamage") : 0);
        if (HiroDmg && c.CombatState != null && IsHiro(c.Owner)) return HiroHit(c, includeExtra);
        return Var(c, "Damage") + Var(c, "CalculatedDamage") + (includeExtra ? Var(c, "ExtraDamage") : 0);
    }

    /// <summary>hiro2_vigor: share of the attack's damage per hit that comes from the Vigor held now (it is spent by one attack).</summary>
    static double VigorShare(CardModel c, double vigor)
    {
        if (c.CombatState == null) return 0;
        var props = MegaCrit.Sts2.Core.ValueProps.ValueProp.Move;
        if (c.DynamicVars.TryGetValue("Damage", out var dv) && dv is MegaCrit.Sts2.Core.Localization.DynamicVars.DamageVar d0) props = d0.Props;
        else if (c.DynamicVars.TryGetValue("CalculatedDamage", out var cv) && cv is MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedDamageVar c0) props = c0.Props;
        if (props.HasFlag(MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered)) return 0;
        try
        {
            double H(decimal b) => (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(c.Owner.RunState, c.CombatState, null, c.Owner.Creature, b, props, c, null,
                MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All, CardPreviewMode.None, out _);
            double per = AttackDamage(c, includeExtra: true);
            return per <= 0 ? 0 : Math.Clamp(vigor * (H(110) - H(10)) / 100 / per, 0, 1);
        }
        catch { return 0; }
    }

    static readonly Dictionary<Type, string?> singlePower = new();
    /// <summary>hiro2_single: name of the non-stacking power this Power card gives when that is all it does, else null.</summary>
    static string? SinglePowerOf(CardModel c)
    {
        var t = c.GetType();
        if (singlePower.TryGetValue(t, out var nm)) return nm;
        string? res = null;
        try
        {
            string pn = t.Name + "Power";
            Type?[] all; try { all = t.Assembly.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException ex) { all = ex.Types; }
            var pt = all.FirstOrDefault(x => x != null && x.Name == pn && !x.IsAbstract && typeof(PowerModel).IsAssignableFrom(x));
            if (pt != null && ModelDb.GetById<PowerModel>(ModelDb.GetId(pt)).StackType.ToString() == "Single"
                && c.DynamicVars.Values.All(v => v.Name == pn)) res = pn;
        }
        catch { }
        return singlePower[t] = res;
    }

    // ----- Hiro (study): real damage / block numbers -----
    static bool HiroDmg, HiroBlk;
    static bool CocoSetTo;   // coco_majoka / coco_seq: TreeHollow raises Majoka to 100, not by 100
    static bool IsHiro(Player? p) => p?.Character?.GetType().Name == "NikaidoHiro";
    /// <summary>hiro_dmg: one hit after the game's player-side modifiers (no target: enemy-side Vulnerable etc. are not included).</summary>
    static double HiroHit(CardModel c, bool includeExtra)
    {
        double raw = Var(c, "Damage") + Var(c, "CalculatedDamage") + (includeExtra ? Var(c, "ExtraDamage") : 0);
        if (raw <= 0 || IsSelfDamage(c) || c.Type is CardType.Status or CardType.Curse or CardType.Power) return raw;
        var props = MegaCrit.Sts2.Core.ValueProps.ValueProp.Move;
        double b = 0;
        if (c.DynamicVars.TryGetValue("Damage", out var dv))
        {
            // in the game a hand card's preview already holds the modifiers: start from the base number
            b = SpecialVar(c, "Damage") ?? (double)dv.BaseValue;
            if (dv is MegaCrit.Sts2.Core.Localization.DynamicVars.DamageVar d0) props = d0.Props;
        }
        if (c.DynamicVars.TryGetValue("CalculatedDamage", out var cv))
        {
            b += Var(c, "CalculatedDamage");
            if (cv is MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedDamageVar c0) props = c0.Props;
        }
        if (includeExtra) b += Var(c, "ExtraDamage");
        try
        {
            return (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(c.Owner.RunState, c.CombatState, null, c.Owner.Creature, (decimal)b, props, c, null,
                MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All, CardPreviewMode.None, out _);
        }
        catch { return raw; }
    }
    /// <summary>Card block (Block + CalculatedBlock); hiro_blk: after the game's own modifiers.</summary>
    static double CardBlock(CardModel c)
    {
        double raw = Var(c, "Block") + Var(c, "CalculatedBlock");
        if (!HiroBlk || raw <= 0 || c.Type == CardType.Power || c.CombatState == null || !IsHiro(c.Owner) || SpecialVar(c, "Block") != null) return raw;
        try
        {
            var props = MegaCrit.Sts2.Core.ValueProps.ValueProp.Move;
            double b = Var(c, "CalculatedBlock");
            if (c.DynamicVars.TryGetValue("Block", out var bv))
            {
                b += (double)bv.BaseValue;
                if (bv is MegaCrit.Sts2.Core.Localization.DynamicVars.BlockVar b0) props = b0.Props;
            }
            return (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyBlock(c.CombatState, c.Owner.Creature, (decimal)b, props, c, null, out _);
        }
        catch { return raw; }
    }
    static readonly System.Reflection.MethodInfo? MajokaMultM = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType("Manosaba.Characters.Common.Powers.MajokaPower")).FirstOrDefault(t => t != null)?.GetMethod("GetMajokaDamageMultiplier");
    /// <summary>Majoka damage multiplier at the given stacks (the game's curve).</summary>
    internal static double MajokaMul(double stacks)
    {
        if (stacks <= 0) return 1;
        try { if (MajokaMultM != null) return (double)(decimal)MajokaMultM.Invoke(null, new object[] { (decimal)stacks })!; } catch { }
        double r = Math.Pow(stacks / 166.6, 1.8365);
        return 1 + 3 * r / (1 + r);
    }
    /// <summary>Suspicion a card gives its owner (Perjury / Accomplice spend it).</summary>
    static double SusGain(CardModel c) => c.GetType().Name is "Perjury" or "Accomplice" ? 0 : Var(c, "SusPower") + Var(c, "Sus");

    internal static int EnergySwordPowerHits(CardModel c)
    {
        // HeadlessSim deliberately does not reference the gameplay assembly at
        // compile time. Resolve the same combat-scoped history API after the
        // Manosaba assembly has been loaded.
        try
        {
            Type? history = Type.GetType("Manosaba.Combat.EnergySwordHistory, Manosaba");
            return history?.GetMethod("GetPowerCardsPlayed")?.Invoke(null, [c]) as int? ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    static double OwnerStrength(CardModel c) => MagoPrev != null ? 0 :   // already in Var(c, "Damage")
        c.Owner?.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "StrengthPower")?.Amount ?? 0;

    static bool ModeledEffect(string name) => name is "GameOfSurvival" or "BisqueDollHolic" or
        "TheIdolOfTheStage" or "EgoSearch" or "ShowThem" or "NanokaExtremeDash" or
        "SmoothMove" or "StrongSake" or "ShowYouTheUnseen" or "ExtremeDash" or "FastForge"
        or "DefensiveStance" or "Clusterphobia" or "SpearMastery" or "PortableFletchingStation"
        or "GateOfBabylon" or "GuardBreak" or "IAmReborn" or "Linear" or "StardustMirage"
        or "ForgeSpear" or "Projection" or "AdvancedProjection" or "UnlimitedSpearWork" or "SmartSpear"
        or "TreeBranch" or "RapierTrick" or "LookUfo" or "TourLive";

    // A cantrip with energy available gets the same follow-up credit as
    // an explicit Cards variable. The learned base draw weight can be negative.
    double DrawFollowUp(PlayerCombatState pcs, double count, int left)
    {
        if (count <= 0 || noDraw || this["w_draw_energy"] <= 0) return 0;
        var pile = pcs.DrawPile.Cards.Count > 0 ? pcs.DrawPile.Cards : pcs.DiscardPile.Cards;
        double zero = pile.Count == 0 ? 0 : pile.Count(k => !k.EnergyCost.CostsX && k.EnergyCost.GetResolved() == 0
            && k.Type is not (CardType.Status or CardType.Curse)) / (double)pile.Count;
        return this["w_draw_energy"] * Math.Min(count, Math.Max(0, left) + count * zero);
    }

    double SwordCycleValue(Player player, double turns, int cost)
    {
        if (this["sword_cycle"] <= 0) return 0;
        int Stacks(string name) => player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == name)?.Amount ?? 0;
        var pcs = player.PlayerCombatState!;
        int count = Stacks("SmoothMovePower");
        return DrawWeight * count + DrawFollowUp(pcs, count, pcs.Energy - cost)
            + this["w_energy"] * Math.Clamp(turns - 1, 0, 1) * Stacks("StrongSakePower");
    }

    // Each generated Dash is shuffled into the draw pile. Only expected draws
    // contribute. Two Nanoka Dashes both reaching play add one scaling increment.
    internal readonly record struct DashPlan(double DrawSlots, int Pile, double Value, double Increment)
    {
        public double Score(int x)
        {
            if (x <= 0 || DrawSlots <= 0) return 0;
            double total = Pile + x;
            double seen = Math.Min(total, DrawSlots);
            double singles = x * seen / total;
            double pairs = x < 2 ? 0 : x * (x - 1.0) / 2 * seen * Math.Max(0, seen - 1) / (total * (total - 1));
            return singles * Value + pairs * Increment;
        }
    }

    // Estimates are marginal play value, never immediate attack damage, block
    // or spendable energy. The planner already accounts for the cost of a play.
    readonly record struct ExhaustForecast(double Now, double Later, double CraftNow, double CraftLater)
    {
        public double ForSurvival(int parts) => Now + Later + parts * (CraftNow + CraftLater);
    }

    static int SpearPartIndex(CardModel c) => c.GetType().Name switch
    {
        "SSArrow" => 0, "SSBroom" => 1, "SSRibbon" => 2, "SSRapier" => 3, _ => -1
    };

    static double Combinations(int n, int k)
    {
        if (k < 0 || k > n) return 0;
        k = Math.Min(k, n - k);
        double result = 1;
        for (int i = 1; i <= k; i++) result *= (n - k + i) / (double)i;
        return result;
    }

    // Expected complete sets in a hand-sized draw without replacement.
    // Smart Spear retrieves missing types after each drawn component.
    static double CraftWindow(int[] available, int[] held, int other, int draw, int smart)
    {
        int n = available.Sum() + other;
        draw = Math.Min(Math.Clamp(draw, 0, 10), n);
        if (draw == 0) return 0;
        double denominator = Combinations(n, draw), result = 0;
        int types = available.Length;
        var drawn = new int[types];
        void Visit(int index, int left, double ways)
        {
            if (index == types)
            {
                if (left > other) return;
                int partDraws = drawn.Sum();
                if (partDraws == 0) return;
                int[] inHand = held.Zip(drawn, (a, b) => a + b).ToArray();
                int[] remaining = available.Zip(drawn, (a, b) => a - b).ToArray();
                int retrieves = Math.Min(smart * partDraws, remaining.Sum());
                while (retrieves-- > 0)
                {
                    int best = Enumerable.Range(0, types).Where(i => remaining[i] > 0)
                        .OrderBy(i => inHand[i]).First();
                    inHand[best]++;
                    remaining[best]--;
                }
                result += ways * Combinations(other, left) / denominator * inHand.Min();
                return;
            }
            for (int i = 0; i <= Math.Min(available[index], left); i++)
            {
                drawn[index] = i;
                Visit(index + 1, left - i, ways * Combinations(available[index], i));
            }
        }
        Visit(0, draw, 1);
        return result;
    }

    ExhaustForecast ForecastExhausts(CardModel candidate, Player player, PlayerCombatState pcs,
        List<CardModel> cards, double future, double cost, int extraBisque = 0)
    {
        double energyLeft = Math.Max(0, pcs.Energy - cost);
        bool Ready(CardModel k) => pcs.Hand.Cards.Contains(k) && !k.EnergyCost.CostsX
            && k.EnergyCost.GetResolved() <= energyLeft && k.CanPlay(out _, out _);
        double reach = Math.Min(1, 5 * future / Math.Max(1, cards.Count));
        double directNow = 0, directLater = 0;
        foreach (var k in cards)
        {
            bool exhaust = k.Keywords.Contains(CardKeyword.Exhaust);
            bool ethereal = k.Keywords.Contains(CardKeyword.Ethereal);
            if (!exhaust && !ethereal) continue;
            // A card with both keywords can exhaust only once.
            double now = Ready(k) ? (exhaust ? 1 : 0.5) :
                ethereal && pcs.Hand.Cards.Contains(k) ? 1 : 0;
            directNow += now;
            directLater += (1 - now) * reach * (exhaust ? 1 : 0.5);
        }
        double ordinaryNow = directNow, ordinaryLater = directLater;
        // These effects exhaust selected cards or the whole hand. Reserve
        // only cards not already counted as exhausting through their keyword.
        int handNonParts = pcs.Hand.Cards.Count(k => k != candidate && SpearPartIndex(k) < 0);
        double roomNow = Math.Max(0, handNonParts - directNow);
        double roomLater = Math.Max(0, cards.Count(k => SpearPartIndex(k) < 0) - directNow - directLater - roomNow);
        double rapierNow = cards.Count(k => k.GetType().Name == "RapierTrick" && Ready(k));
        bool twoSwords = player.Creature.Powers.Any(p => p.Amount > 0 && p.GetType().Name is "SecondSwordPower" or "TreeBranchSecondSwordPower");
        bool canAcquireSwords = twoSwords || cards.Any(k => k.GetType().Name is "CeremonialSword" or "TreeBranch")
            || player.Relics.Any(r => r.GetType().Name == "Rapier");
        double burstNow = twoSwords ? cards.Count(k => k.GetType().Name == "StarburstStream" && Ready(k)) : 0;
        double chosenNow = Math.Min(roomNow, rapierNow + burstNow * Math.Max(0, handNonParts - 1));
        int bisque = player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "BisqueDollHolicPower")?.Amount ?? 0;
        double chosenLater = Math.Min(roomLater,
            cards.Count(k => k.GetType().Name == "RapierTrick") * reach +
            (canAcquireSwords ? cards.Count(k => k.GetType().Name == "StarburstStream") * reach * 3 : 0) +
            (bisque + extraBisque) * future);
        ordinaryNow += chosenNow;
        ordinaryLater += chosenLater;

        int types = player.Character.GetType().Name == "HasumiLeia" ? 3 : 4;
        int[] Counts(IEnumerable<CardModel> source)
        {
            int[] counts = new int[types];
            foreach (var k in source)
            {
                int index = SpearPartIndex(k);
                if (index >= 0 && index < types) counts[index]++;
            }
            return counts;
        }
        var hand = pcs.Hand.Cards.Where(k => k != candidate).ToList();
        var drawPile = pcs.DrawPile.Cards.Where(k => k != candidate).ToList();
        int[] held = Counts(hand), drawParts = Counts(drawPile);
        int smart = player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "SmartSpearPower")?.Amount ?? 0;
        // Count only affordable draw effects that can occur after setup.
        double spare = energyLeft;
        int extraDraw = 0;
        foreach (var k in hand.Where(k => Ready(k) && k.Type == CardType.Skill && !k.EnergyCost.CostsX)
            .OrderBy(k => k.EnergyCost.GetResolved()))
        {
            if (GenCards.Table.ContainsKey(k.GetType().Name)) continue;
            int count = (int)Math.Max(0, Var(k, "Cards"));
            int price = Math.Max(0, k.EnergyCost.GetResolved());
            if (count == 0 || price > spare) continue;
            extraDraw += count;
            spare -= price;
        }
        int smooth = player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "SmoothMovePower")?.Amount ?? 0;
        if (smooth > 0) extraDraw += Math.Min(2, hand.Count(k => SwordCards.Contains(k.GetType().Name) && Ready(k))) * smooth;
        double craftNow = CraftWindow(drawParts, held, drawPile.Count - drawParts.Sum(), Math.Min(3, extraDraw), smart);

        // Forge shuffles parts into the draw pile. Estimate use from accessible
        // copies and energy, then average adjacent whole-batch scenarios.
        double forges = 0;
        bool forgeReady = false;
        foreach (var k in cards)
        {
            string name = k.GetType().Name;
            if (name is not ("ForgeSpear" or "Projection" or "AdvancedProjection" or "UnlimitedSpearWork")) continue;
            double required = k.EnergyCost.CostsX ? 1 : Math.Max(0, k.EnergyCost.GetResolved());
            if (name is "Projection" or "AdvancedProjection" or "UnlimitedSpearWork") required += 1;
            if (required > pcs.MaxEnergy) continue;
            double access = Math.Min(1, (Ready(k) ? 1 : 0) + reach);
            forgeReady |= Ready(k);
            double repeat = name == "ForgeSpear" && !k.Keywords.Contains(CardKeyword.Exhaust)
                ? Math.Max(1, 5 * future / Math.Max(1, cards.Count)) : 1;
            forges += access * repeat * 0.75;
        }
        int unlimited = player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "UnlimitedSpearWorkPower")?.Amount ?? 0;
        forges += unlimited * future * 0.75;
        forges = Math.Clamp(forges, 0, 8);
        var allParts = Counts(cards);
        double baseWindow = CraftWindow(allParts, new int[types], Math.Max(0, cards.Count - allParts.Sum()), 5, smart);
        double CraftLater(int batches)
        {
            int[] supply = allParts.Select(x => x + batches).ToArray();
            int total = cards.Count + types * batches;
            double perWindow = CraftWindow(supply, new int[types], Math.Max(0, total - supply.Sum()), 5, smart);
            // Parts cannot be drawn before a Forge is played. A Forge
            // drawn later contributes only to the remaining draw windows.
            double afterForge = Math.Max(0, future - (forgeReady ? 0.5 : 1));
            double expected = baseWindow * future + (perWindow - baseWindow) * afterForge;
            return Math.Min(Math.Max(0, supply.Min() - craftNow), Math.Max(0, expected));
        }
        int low = (int)Math.Floor(forges);
        double craftLater = CraftLater(low) * (1 - (forges - low)) + CraftLater(low + 1) * (forges - low);
        // Removing parts for a craft triggers Game of Survival directly.
        // Only the subsequently played Simple Spear reaches the Exhaust pile.
        double spearNow = craftNow * 0.8;
        double spearLater = craftLater * 0.8;
        return new ExhaustForecast(ordinaryNow + spearNow, ordinaryLater + spearLater, craftNow, craftLater);
    }


    double EngineValue(CardModel c, Player player, PlayerCombatState pcs, double turns, IEnumerable<Creature> enemies, out DashPlan dash)
    {
        dash = default;
        string name = c.GetType().Name;
        // Bound uncertain future value to four turns, using the same five-card
        // draw estimate as the permanent-stat heuristic.
        double future = Math.Clamp(turns - 1, 0, 4);
        int Power(string key) => player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == key)?.Amount ?? 0;
        double damage = this["w_damage"] / 10, energy = this["w_energy"];
        double slots = 5 * future;
        double draw = Math.Max(0, DrawWeight + DrawFollowUp(pcs, 1, pcs.MaxEnergy));
        var pile = pcs.DrawPile.Cards;
        var cards = pcs.Hand.Cards.Concat(pile).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
        double n = Math.Max(1, cards.Count);
        double cost = c.EnergyCost.CostsX ? pcs.Energy : Math.Max(0, c.EnergyCost.GetResolved());
        bool Affordable(CardModel k) => pcs.Hand.Cards.Contains(k) && !k.EnergyCost.CostsX
            && k.EnergyCost.GetResolved() <= pcs.Energy - cost;
        // Short fights leave little time to earn back a setup turn.
        double setup = energy * cost / (1 + future);

        if (name == "EgoSearch")
        {
            // Features already values this play's Majoka. Copies enter discard,
            // so value their next cycle only after the current draw pile runs out.
            double cycle = Math.Clamp((slots - pile.Count) / (n + 3), 0, 1);
            double copies = cards.Count(k => k.GetType().Name == name) + 3;
            double room = Math.Max(0, 100 - MajokaOf(player) - Var(c, "MajokaPower"));
            double next = this["w_majoka"] * Math.Min(room, 2 * cycle * Var(c, "MajokaPower"));
            return DrawWeight + DrawFollowUp(pcs, 1, pcs.Energy) + next - draw * 2 * cycle * copies / (n + 3);
        }

        if (name == "FastForge")
        {
            int selectable = Math.Max(0, pcs.Hand.Cards.Count(k => k != c));
            if (selectable < 3) return -setup;
            double qualityLoss = pcs.Hand.Cards.Where(k => k != c).OrderBy(CardValues.Quality).Take(3)
                .Sum(k => Math.Max(0, CardValues.Quality(k))) * this["w_quality"];
            double spear = damage * 50;
            return spear + draw * Var(c, "Cards") - qualityLoss - setup;
        }

        if (name == "EnergySword")
        {
            int powersPlayed = EnergySwordPowerHits(c);
            double baseHit = Var(c, "Damage") + OwnerStrength(c);
            double extraHit = Var(c, "ExtraDamage") + OwnerStrength(c);
            return damage * (baseHit + extraHit * powersPlayed) + SwordCycleValue(player, future, (int)cost) - setup;
        }

        if (name == "DefensiveStance")
        {
            int techniques = cards.Count(k => SwordCards.Contains(k.GetType().Name) && k.Type == CardType.Attack && Affordable(k));
            double threatened = player.Creature.CombatState is { } stanceCombat
                ? IncomingDamage(player, stanceCombat)
                : enemies.Sum(e => ThreatOf(e, player));
            int activeStacks = Power("DefensiveStancePower") + 1;
            return this["w_block"] * threatened * (1 - Math.Pow(0.8, techniques * activeStacks)) / 10.0 - setup;
        }

        if (name == "Clusterphobia")
        {
            int unplayable = pcs.Hand.Cards.Count(k => k != c && k.Keywords.Contains(CardKeyword.Unplayable));
            int stacks = Math.Max(1, (int)Var(c, "ClusterphobiaPower"));
            double futureHits = cards.Where(k => k.Type == CardType.Attack).Sum(Hits) * Math.Max(1, future) / Math.Max(1, cards.Count);
            return damage * unplayable * stacks * futureHits - setup;
        }

        if (name == "SpearMastery")
        {
            double forgePlays = cards.Count(k => k.GetType().Name == "ForgeSpear" && Affordable(k));
            double futureShare = Math.Clamp(future / Math.Max(1, cards.Count), 0, 1);
            forgePlays += cards.Count(k => k.GetType().Name == "ForgeSpear") * futureShare;
            forgePlays += cards.Count(k => k.GetType().Name is "Projection" or "AdvancedProjection") * futureShare;
            forgePlays += Math.Max(0, future) * Power("UnlimitedSpearWorkPower");
            return this["w_energy"] * forgePlays
                + DrawWeight * Var(c, "SpearDraw") * forgePlays - setup;
        }

        if (name == "PortableFletchingStation")
        {
            var spearForecast = ForecastExhausts(c, player, pcs, cards, future, cost);
            double expectedSpears = spearForecast.CraftNow + spearForecast.CraftLater;
            double ordinaryUpgrade = expectedSpears * damage * 25;
            double bonusGeneration = expectedSpears * 0.5 * damage * 75;
            return ordinaryUpgrade + bonusGeneration - setup;
        }

        if (name is "ForgeSpear" or "Projection" or "AdvancedProjection" or "UnlimitedSpearWork" or "SmartSpear")
        {
            var spearForecast = ForecastExhausts(c, player, pcs, cards, future, cost);
            double expectedCrafts = spearForecast.CraftNow + spearForecast.CraftLater;
            if (name == "ForgeSpear")
                expectedCrafts += Math.Clamp(future, 0, 1);
            if (name is "Projection" or "AdvancedProjection")
                expectedCrafts += Math.Clamp(future - 0.5, 0, 1);
            if (name == "UnlimitedSpearWork")
                expectedCrafts += Math.Max(0, future) * Math.Max(1, Power("UnlimitedSpearWorkPower"));
            return damage * 75 * expectedCrafts + DrawWeight * spearForecast.CraftLater - setup;
        }

        if (name == "GateOfBabylon")
        {
            int spears = pcs.ExhaustPile.Cards.Count(k => k.GetType().Name == "SimpleSpear");
            double spearDamage = pcs.ExhaustPile.Cards.Where(k => k.GetType().Name == "SimpleSpear")
                .Sum(k => AttackDamage(k) + OwnerStrength(c) + (c.IsUpgraded && !k.IsUpgraded ? 25 : 0));
            double freeForge = damage * 50 * Math.Clamp(future / 2, 0, 1);
            return damage * spearDamage + freeForge - setup;
        }

        if (name == "GuardBreak")
        {
            double targetBlock = enemies.Where(e => e.IsAlive).Select(e => (double)e.Block).DefaultIfEmpty(0).Max();
            return this["w_energy"] * (targetBlock > 0 ? 1 : 0)
                + this["w_block"] * targetBlock / 10.0 - setup;
        }

        if (name == "IAmReborn")
        {
            int exhaustable = pcs.Hand.Cards.Count(k => k != c);
            var swordRewards = cards.Where(k => SwordCards.Contains(k.GetType().Name)
                && k.Rarity is CardRarity.Common or CardRarity.Uncommon).ToList();
            double rewardDamage = swordRewards.Count == 0
                ? damage * 6
                : swordRewards.Average(k => AttackDamage(k) * Hits(k));
            double exhaustedQuality = pcs.Hand.Cards.Where(k => k != c)
                .Sum(k => Math.Max(0, CardValues.Quality(k))) * this["w_quality"] / Math.Max(1, pcs.Hand.Cards.Count);
            return damage * exhaustable * rewardDamage * Math.Min(1, future + 1) * 0.75
                - exhaustedQuality - setup;
        }

        if (name == "Linear")
        {
            double techniques = cards.Count(k => SwordCards.Contains(k.GetType().Name));
            return damage * Var(c, "Damage") + this["w_quality"] * techniques / Math.Max(1, cards.Count) - setup;
        }

        if (name == "StardustMirage")
        {
            double density = pile.Count == 0 ? 0 : pile.Count(k => SwordCards.Contains(k.GetType().Name)) / (double)pile.Count;
            double expectedTechniques = Math.Min(5, pile.Count) * density;
            double perHit = Var(c, "Damage") + OwnerStrength(c);
            return damage * perHit * 3 * expectedTechniques - setup;
        }

        if (name == "TreeBranch")
        {
            double techniques = cards.Count(k => SwordCards.Contains(k.GetType().Name));
            return damage * techniques * 0.3 * Math.Max(1, future) - setup;
        }

        if (name == "RapierTrick")
        {
            double worst = pcs.Hand.Cards.Where(k => k != c).Select(CardValues.Quality).DefaultIfEmpty(0).Min();
            return draw * Var(c, "Cards") - this["w_quality"] * Math.Min(0, worst) - setup;
        }

        if (name == "LookUfo")
        {
            double attacks = cards.Where(k => k.Type == CardType.Attack && Affordable(k))
                .Sum(k => AttackDamage(k) * Hits(k));
            return attacks * 0.5 - setup;
        }

        if (name == "TourLive")
        {
            return this["w_quality"] * Var(c, "Gold") / 10 + damage * Var(c, "StrengthPower") * Math.Max(1, future) - setup;
        }

        // A Leia Dash exhausts after its attack. Strength gained from it
        // benefits subsequent attacks, including later generated Dashes.
        double survival = Power("GameOfSurvivalPower");
        double dashReadyHits = cards.Where(k => k.Type == CardType.Attack && Affordable(k)).Sum(Hits);
        if (name == "ExtremeDash")
            return DrawWeight + DrawFollowUp(pcs, 1, pcs.Energy) + damage * dashReadyHits;

        if (name is "ShowThem" or "NanokaExtremeDash")
        {
            var guns = cards.Where(k => k.Type == CardType.Attack && IsGun(k)).ToList();
            double Shot(CardModel k) => AttackDamage(k) * Hits(k);
            double ready = guns.Where(k => pcs.Hand.Cards.Contains(k) && k.EnergyCost.GetResolved() <= pcs.Energy
                && k.CanPlay(out _, out _)).Select(Shot).DefaultIfEmpty().Max();
            double later = guns.Select(Shot).DefaultIfEmpty().Average() * Math.Min(1, guns.Count * slots / n);
            double bonus = Power("NanokaExtremeDashScalingPower");
            if (name == "NanokaExtremeDash")
                return damage * Math.Max(ready, later * 0.5) * (Var(c, "BaseAccurate") + bonus) / 100;
            double step = c.IsUpgraded ? 70 : 50;
            double payoff = damage * later / 100;
            dash = new(slots, pile.Count, (step + bonus) * payoff, step * payoff);
            return 0;
        }

        if (name == "ShowYouTheUnseen")
        {
            double smooth = Power("SmoothMovePower"), sake = Power("StrongSakePower");
            // The Dash replaces its draw slot, deals damage, then triggers both powers.
            dash = new(slots, pile.Count, damage * (c.IsUpgraded ? 12 : 8) +
                smooth * draw + sake * energy * Math.Clamp(future - 1, 0, 1)
                + damage * survival * dashReadyHits / 2, damage * survival);
            return 0;
        }
        if (name is "SmoothMove" or "StrongSake")
        {
            var swords = cards.Where(k => SwordCards.Contains(k.GetType().Name)).ToList();
            double now = swords.Count(Affordable);
            double generated = cards.Any(k => k.GetType().Name == "ShowYouTheUnseen")
                ? Math.Min(2, pcs.MaxEnergy) * Math.Clamp(future - 1, 0, 1) : 0;
            double perTurn = Math.Min(3, 5 * swords.Count / n);
            // Complementary powers improve the chance of drawing and paying
            // for another technique. Do not count unplayed powers as active.
            if (name == "SmoothMove") perTurn += Math.Min(1, Power("StrongSakePower")) * swords.Count / n;
            else perTurn += Math.Min(1, Power("SmoothMovePower")) * swords.Count / n;
            if (name == "SmoothMove")
                return draw * Var(c, "Cards") * (now + perTurn * future + generated) - setup;
            // Strong Sake pays on the next turn, never during this set of plays.
            double triggers = now * Math.Min(1, future) + perTurn * Math.Max(0, future - 1) +
                generated * Math.Clamp(future - 2, 0, 1);
            return energy * Var(c, "StrongSakePower") * triggers - setup;
        }

        var forecast = ForecastExhausts(c, player, pcs, cards, future, cost,
            name == "BisqueDollHolic" ? (int)Var(c, "Stacks") : 0);
        int parts = player.Character.GetType().Name == "HasumiLeia" ? 3 : 4;
        double immediate = forecast.Now + parts * forecast.CraftNow;
        double exhausts = forecast.ForSurvival(parts);
        if (name == "GameOfSurvival")
        {
            var attacks = cards.Where(k => k.Type == CardType.Attack).ToList();
            double laterHits = attacks.Sum(Hits) * slots / n;
            double readyHits = attacks.Where(k => Affordable(k) && !k.Keywords.Contains(CardKeyword.Exhaust)).Sum(Hits);
            // Exhaust triggers after the attack itself. Later triggers on
            // average affect half the remaining hits.
            double boostedHits = immediate * (readyHits * 0.5 + laterHits) + (exhausts - immediate) * laterHits / 2;
            return damage * Var(c, "StrengthPower") * boostedHits - setup;
        }
        if (name == "TheIdolOfTheStage")
        {
            double block = c.IsUpgraded ? 7 : 5;
            double idolExhausts = forecast.Now + forecast.Later;
            double refunds = Math.Min(1, forecast.Now) + Math.Min(future, forecast.Later);
            return this["w_block"] * block * idolExhausts / 10 + energy * refunds;
        }
        if (name != "BisqueDollHolic") return 0;
        // Bisque replaces the least valuable available card with a zero-cost
        // choice. Exhausting upgraded cards also upgrades their replacement.
        double fodder = cards.Count(k => k.Type is CardType.Curse or CardType.Status) / n;
        double reward = energy + draw * cards.Count(k => k.IsUpgraded) / n;
        double loss = draw * (1 - fodder) + this["w_quality"] * Math.Max(0, PileQuality(pcs)) / 2;
        double progress = pcs.ExhaustPile.Cards.Count;
        var active = player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "BisqueDollHolicPower");
        if (active != null) progress = (double)active.DynamicVars["Progress"].BaseValue;
        bool granted = Power("TheIdolOfTheStagePower") > 0 || cards.Any(k => k.GetType().Name == "TheIdolOfTheStage");
        // The seventh distinct Exhaust grants one Final Form. Discount
        // projected progress and never credit an already granted copy.
        double final = granted ? 0 : progress >= 7 ? 1 :
            Math.Min(1, (exhausts + future) / (7 - progress));
        double marginalExhausts = survival > 0 && future > 0
            ? Math.Max(0, forecast.Later - ForecastExhausts(c, player, pcs, cards, future, cost).Later) : 0;
        double bisqueStrength = damage * survival * marginalExhausts * forecast.Later / 2;
        return future * (reward - loss) + bisqueStrength + final * this["w_power"] - setup;
    }

    /// <summary>Leia 劍技牌（ManosabaKeywords.SwordTechnique）。</summary>
    static readonly HashSet<string> SwordCards = new() { "ExtremeDash", "FinalAttack", "GuardBreak", "Linear", "Lunge", "ParallelSting", "QuadruplePain",
        "EnergySword", "StarburstStream", "StardustMirage", "StarSplash", "StrikeHasumiLeia", "SweepingEdge" };

    /// <summary>Cards that end the turn (DarkSight: discard hand, end turn, no attack damage this turn) are played last.</summary>
    static bool EndsTurn(CardModel c) => c.GetType().Name == "DarkSight" || XcRules.Vars && c.GetType().Name == "VoidForm";
    internal static bool IsStanceCard(CardModel c) => StanceCards.Contains(c.GetType().Name);

    // ───── Leia ─────
    static bool IsLeia(Player p) => p.Character.GetType().Name == "HasumiLeia";

    /// <summary>One hit of an attack after the player-side modifiers (Strength, Majoka, Weak, relics), without a target.</summary>
    static double LeiaHit(CardModel c, Player player, double baseDamage)
    {
        try
        {
            return Math.Floor((double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(player.RunState, player.Creature.CombatState, null, player.Creature,
                (decimal)baseDamage, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, c, null,
                MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All, CardPreviewMode.None, out _));
        }
        catch { return baseDamage; }
    }

    static double LeiaBlock(CardModel c, Player player, double baseBlock)
    {
        try
        {
            return Math.Floor((double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyBlock(player.Creature.CombatState!, player.Creature,
                (decimal)baseBlock, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, c, null, out _));
        }
        catch { return baseBlock; }
    }

    static double BaseVar(CardModel c, string key) => c.DynamicVars.TryGetValue(key, out var v) ? (double)v.BaseValue : 0;

    /// <summary>Hits of the Leia attacks whose count is written in the card code, not in a Repeat var.</summary>
    static int LeiaHits(CardModel c, Player player, int hits) => c.GetType().Name switch
    {
        "QuadruplePain" => 4,
        "ParallelSting" => 2,
        // 3 hits for each sword technique among the top 5 cards: expected from the composition of the draw pile
        "StardustMirage" => player.PlayerCombatState is { } p && p.DrawPile.Cards.Count is > 0 and var n
            ? (int)Math.Round(3.0 * Math.Min(5, n) * p.DrawPile.Cards.Count(k => SwordCards.Contains(k.GetType().Name)) / n) : 0,
        _ => hits
    };

    static double SpearHit(CardModel c, Player player, bool upgraded, bool trueDmg)
    {
        double b = upgraded ? 75 : 50;
        return trueDmg ? LeiaHit(c, player, b) : b + OwnerStrength(c);
    }

    /// <summary>
    /// FastForge removes three hand cards from this combat for good. Keep the hand whose turn plan (energy left now) is the best,
    /// minus what the removed cards would still have been worth on later turns.
    /// </summary>
    public List<CardModel> LeiaForgePick(List<CardModel> options, int n, Player player, ICombatState combat)
    {
        var pcs = player.PlayerCombatState!;
        double turnsLeft = Math.Clamp((RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList()) - 1) / 4.0, 0, 1);
        double Later(CardModel k)
        {
            if (k.Type is CardType.Status or CardType.Curse) return -1;
            if (SpearPartIndex(k) >= 0) return 1.2;   // completes another spear
            if (k.GetType().Name == "SimpleSpear") return 20;
            if (Leia9Keep(k, player)) return 30;
            double q = CardValues.Quality(k);
            if (k.Rarity == CardRarity.Basic) q = Math.Min(q, 0.3);
            return Math.Max(0, q) * turnsLeft;
        }
        var saved = (LastPlanValue, LastFirst, drawW, debuffPayoff);
        var cards = options.ToList();
        // every set of n is a full turn plan: with 19 cards in hand (free-card turns) that never finished. Give the least valuable cards then.
        if (cards.Count > 10) return cards.OrderBy(Later).Take(n).ToList();
        List<CardModel>? best = null;
        double bestV = double.NegativeInfinity;
        for (int mask = 0; mask < 1 << cards.Count; mask++)
        {
            if (System.Numerics.BitOperations.PopCount((uint)mask) != n) continue;
            var gone = new HashSet<CardModel>();
            for (int i = 0; i < cards.Count; i++) if ((mask & 1 << i) != 0) gone.Add(cards[i]);
            double v = -this["leia_forge"] * gone.Sum(Later);
            try { ChooseCard(player, combat, pcs.TurnNumber, gone); if (!double.IsNaN(LastPlanValue)) v += LastPlanValue; } catch { }
            if (v > bestV) { bestV = v; best = gone.ToList(); }
        }
        (LastPlanValue, LastFirst, drawW, debuffPayoff) = saved;
        return best ?? cards.OrderBy(Later).Take(n).ToList();
    }

    /// <summary>leia9_keep: GazeGuiding stops 50-100% of an enemy's attack each time it is drawn; TheCenterOfTheWorldIs makes the first one.</summary>
    internal bool Leia9Keep(CardModel c, Player player) => this["leia9_keep"] > 0 && IsLeia(player)
        && (c.GetType().Name == "GazeGuiding" || c.GetType().Name == "TheCenterOfTheWorldIs" && MajokaOf(player) < 100);

    internal bool Leia9WantsCenter(Player player, ICombatState combat) => IsLeia(player) && MajokaOf(player) < 100 && player.PlayerCombatState is { } pcs
        && RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList()) > 2;

    static bool HasSecondSword(Creature c) => HasPw(c, "SecondSwordPower") || HasPw(c, "TreeBranchSecondSwordPower");

    /// <summary>Points of Majoka going from a to b: the share of the enemy HP left after this turn that no longer has to be dealt.</summary>
    double Leia9Majoka(double a, double b, PlayerCombatState pcs, List<Creature> enemies, Player player)
    {
        double foes = enemies.Sum(e => (double)(e.CurrentHp + e.Block)) + (BossForms > 0 ? BossForms * EncounterRules.FormsHp(player.Creature.CombatState) : 0);
        foes = Math.Max(0, foes - PerTurnDamage(pcs) * MajokaMul(a));
        return this["w_damage"] * foes * (1 - MajokaMul(a) / MajokaMul(b)) / 10.0;
    }

    /// <summary>leia9_*: value of the cards the generic reading gets wrong.</summary>
    void Leia9Adjust(CardModel c, Player player, PlayerCombatState pcs, List<Creature> enemies, int majoka, int energy, ref double dmg, ref double other, ref int prio)
    {
        string n = c.GetType().Name;
        double chase = HasMahou(player) ? 0 : this["leia9_perm"];
        if (this["leia9_center"] > 0 && n == "TheCenterOfTheWorldIs")
        {
            if (majoka >= 100 || HasPw(player.Creature, "TheCenterOfTheWorldIsPendingPower")) { other = -3; return; }
            bool lasts = RemainingTurns(player, pcs, enemies) > 1.3;
            double hit = enemies.Count == 0 ? 0 : enemies.Max(e => (double)NextThreat(e, player));
            other = this["leia9_center"] * (Leia9Majoka(majoka, 100, pcs, enemies, player) + (lasts ? this["w_hp_taken"] * 0.8 * hit : 0)) + (lasts ? chase : 0.3 * chase);
        }
        if (this["leia9_hold"] > 0 && n == "GazeGuiding" && c.Keywords.Contains(CardKeyword.Retain) && enemies.Count > 0)
        {
            double pct = 0.5 + 0.5 * Math.Min(1, majoka / 100.0);
            double nowHit = enemies.Select(e => (double)ThreatOf(e, player)).DefaultIfEmpty(0).Max(), next = enemies.Select(e => (double)NextThreat(e, player)).DefaultIfEmpty(0).Max();
            if (RemainingTurns(player, pcs, enemies) > 1.3) other -= this["leia9_hold"] * this["w_hp_taken"] * 0.7 * pct * Math.Max(0, next - nowHit);
        }
        double mk = MajokaGain(c);
        if (this["leia9_majoka"] > 0 && mk > 0 && n != "TheCenterOfTheWorldIs")
            other += this["leia9_majoka"] * Leia9Majoka(majoka, majoka + mk, pcs, enemies, player) + chase * Math.Min(mk, Math.Max(0, 100 - majoka)) / 100.0 - this["w_majoka"] * mk;
        if (this["leia9_burst"] > 0)
        {
            if (n == "StarburstStream") { dmg = Leia9Burst(c, player); prio = 6; }
            else if (n is "TreeBranch" or "CeremonialSword" && !HasSecondSword(player.Creature))
            {
                int left = energy - Math.Max(0, c.EnergyCost.GetResolved());
                var piles = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
                if (pcs.Hand.Cards.FirstOrDefault(k => k.GetType().Name == "StarburstStream" && k.EnergyCost.GetResolved() <= left) is { } sb)
                    other += this["leia9_burst"] * this["w_damage"] * 0.8 * (Leia9Burst(sb, player) + Leia9BurstPerCard(sb, player) * Math.Max(0, pcs.Hand.Cards.Count - 3)) / 10.0;
                else if (n == "TreeBranch" && c.Keywords.Contains(CardKeyword.Exhaust) && piles.Any(k => k.GetType().Name == "StarburstStream")
                    && !piles.Any(k => k.GetType().Name == "CeremonialSword")) other -= 2;
            }
        }
    }
    double Leia9Burst(CardModel c, Player player) => 16 * LeiaHit(c, player, 3) * (c.IsUpgraded ? 1.3 : 1);
    double Leia9BurstPerCard(CardModel c, Player player) => 1.6 * (LeiaHit(c, player, 13) - LeiaHit(c, player, 3)) * (c.IsUpgraded ? 1.3 : 1);

    /// <summary>BisqueDollHolic form: a free ForgeSpear (50 damage once its 3 parts are drawn) while the fight is long enough to draw them.</summary>
    public string LeiaForm(Player player, ICombatState combat)
    {
        var pcs = player.PlayerCombatState!;
        double turns = RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList());
        int parts = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Count(k => SpearPartIndex(k) >= 0);
        double cycle = (pcs.DrawPile.Cards.Count + parts + 3) / 5.0;
        return turns >= 1 + Math.Max(2, 0.75 * cycle) && parts < 9 ? "LeiaSimpleSpearForm" : "LeiaSwordTechniqueForm";
    }

    /// <summary>relic_*: relics whose trigger depends on what is played this turn, read once per plan.</summary>
    sealed class RelicPlan
    {
        public bool Any, Vambrace, Parry, Rod; public int PlayLimit = int.MaxValue, XBonus;
        public int Opener = -1, Kusa = -1, Fan = -1, Shuriken = -1, Kunai = -1, Nunchaku = -1, Watch = -1;
        public double Wisp, Wind, Permafrost, Clasp, Ripple, Orichalcum, Calendar, Remnant = double.PositiveInfinity;
        bool artOfWar, tears, piece, mummy;
        static readonly Dictionary<(Type, string), System.Reflection.MemberInfo?> members = new();
        static object? Get(RelicModel r, string name)
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var key = (r.GetType(), name);
            System.Reflection.MemberInfo? m;
            lock (members) if (!members.TryGetValue(key, out m)) members[key] = m = (System.Reflection.MemberInfo?)r.GetType().GetProperty(name, F) ?? r.GetType().GetField(name, F);
            try { return m is System.Reflection.PropertyInfo pi ? pi.GetValue(r) : (m as System.Reflection.FieldInfo)?.GetValue(r); } catch { return null; }
        }
        static int Int(RelicModel r, string name) => Get(r, name) is { } o ? Convert.ToInt32(o) : 0;
        static double V(RelicModel r, string name, double def) => r.DynamicVars.TryGetValue(name, out var d) ? (double)d.BaseValue : def;
        /// <summary>Triggers of an "every n cards" relic when k more are played (count so far -1 = relic not owned).</summary>
        public int Every(int count, int k, int n) => count < 0 ? 0 : (count % n + k) / n;

        public static RelicPlan Make(Policy p, Player player, PlayerCombatState pcs, ICombatState combat)
        {
            var o = new RelicPlan();
            bool blk = p["relic_block"] > 0, dmg = p["relic_dmg"] > 0, hp = p["relic_hp"] > 0, next = p["relic_next"] > 0, lim = p["relic_limit"] > 0;
            if (!blk && !dmg && !hp && !next && !lim && p["relic_vambrace"] <= 0) return o;
            foreach (var r in player.Relics)
                switch (r.GetType().Name)
                {
                    case "Orichalcum" or "FakeOrichalcum" when blk: o.Orichalcum += V(r, "Block", 6); break;
                    case "RippleBasin" when blk:
                        if (!MegaCrit.Sts2.Core.Combat.CombatManager.Instance.History.CardPlaysFinished.Any(e => e.HappenedThisTurn(combat)
                            && e.CardPlay.Card.Type == CardType.Attack && e.CardPlay.Card.Owner == player)) o.Ripple = V(r, "Block", 4);
                        break;
                    case "CloakClasp" when blk: o.Clasp = V(r, "Block", 1); break;
                    case "OrnamentalFan" when blk: o.Fan = Int(r, "AttacksPlayedThisTurn"); break;
                    case "DaughterOfTheWind" when blk: o.Wind = V(r, "Block", 1); break;
                    case "Permafrost" when blk: if (Get(r, "ActivatedThisCombat") is false) o.Permafrost = V(r, "Block", 7); break;
                    case "LetterOpener" when dmg: o.Opener = Int(r, "SkillsPlayedThisTurn"); break;
                    case "Kusarigama" when dmg: o.Kusa = Int(r, "AttacksPlayedThisTurn"); break;
                    case "LostWisp" when dmg: o.Wisp = 1; break;
                    case "ParryingShield" when dmg: o.Parry = true; break;
                    case "StoneCalendar" when dmg: if (pcs.TurnNumber == (int)V(r, "DamageTurn", 7)) o.Calendar = V(r, "Damage", 52); break;
                    case "TungstenRod" when hp: o.Rod = true; break;
                    case "BeatingRemnant" when hp: o.Remnant = Math.Max(0, V(r, "MaxHpLoss", 20) - (Get(r, "DamageReceivedThisTurn") is decimal d ? (double)d : 0)); break;
                    case "ArtOfWar" when next: o.artOfWar = Get(r, "AnyAttacksPlayedThisTurn") is false; break;
                    case "PaelsTears" when next: o.tears = true; break;
                    case "Pocketwatch" when next: o.Watch = Int(r, "_cardsPlayedThisTurn"); break;
                    case "Shuriken" when next: o.Shuriken = Int(r, "AttacksPlayedThisTurn"); break;
                    case "Kunai" when next: o.Kunai = Int(r, "AttacksPlayedThisTurn"); break;
                    case "Nunchaku" when next: o.Nunchaku = Int(r, "AttacksPlayed"); break;
                    case "GamePiece" when next: o.piece = true; break;
                    case "MummifiedHand" when next: o.mummy = true; break;
                    case "Vambrace" when p["relic_vambrace"] > 0: o.Vambrace = Get(r, "BlockGainedThisCombat") is false; break;
                    case "VelvetChoker" when lim: o.PlayLimit = Math.Max(0, (int)V(r, "Cards", 6) - Int(r, "_cardsPlayedThisTurn")); break;
                    case "ChemicalX" when lim: o.XBonus = (int)V(r, "Increase", 2); break;
                }
            o.Any = o.Vambrace || o.Opener >= 0 || o.Kusa >= 0 || o.Fan >= 0 || o.Wisp > 0 || o.Wind > 0 || o.Permafrost > 0 || o.Clasp > 0 || o.Ripple > 0
                || o.Orichalcum > 0 || o.artOfWar || o.tears || o.piece || o.mummy || o.Watch >= 0 || o.Shuriken >= 0 || o.Kunai >= 0 || o.Nunchaku >= 0;
            return o;
        }

        /// <summary>What the turn's plays give for later turns: energy, cards, Strength / Dexterity.</summary>
        public double Next(Policy p, int atk, int sk, int pw, int cards, double energyLeft, double turns)
        {
            double k = p["relic_next"], v = 0;
            if (k <= 0) return 0;
            double later = Math.Clamp(turns - 1, 0, 1), stat = Math.Clamp((turns - 1) / 3.0, 0, 1.5);
            if (artOfWar && atk == 0) v += p["w_energy"] * later;
            if (tears && energyLeft > 0) v += 2 * p["w_energy"] * later;
            if (Watch >= 0 && Watch + cards <= 3) v += 1.0 * later;
            v += p["w_str"] * 1.5 * stat * Every(Shuriken, atk, 3) + p["w_dex"] * 1.5 * stat * Every(Kunai, atk, 3);
            v += p["w_energy"] * Every(Nunchaku, atk, 10);
            if (piece && !p.noDraw) v += 0.4 * pw;
            if (mummy) v += p["w_energy"] * pw;
            return k * v;
        }
    }

    internal sealed record Cand(CardModel Card, int Cost, bool X, double Single, double Aoe, double Block, double Other, Creature? Target, int Priority, int Vuln = 0, double Gain = 0, DashPlan Dash = default, double Cut = 0, double Live = 0, double Vig = 0);

    /// <summary>
    /// 整回合規劃：列舉手牌在能量內的所有組合，模擬「傷害分配 → 擊殺 → 剩餘敵人意圖 − 格擋 = 承受傷害」，

    /// 選總價值最高的組合，再從中挑先打的牌（抽牌／能量 → 能力 → 減益 → 攻擊 → 格擋）。每打一張就重新規劃。

    /// </summary>
    /// <summary>Block assumed already gained this turn (block-potion planning); 0 in normal play.</summary>
    public double VirtualBlock;
    /// <summary>Energy assumed already gained this turn (energy-potion planning); 0 in normal play.</summary>
    public int VirtualEnergy;
    /// <summary>Value of the best card set found by the last ChooseCard (NaN when it had no candidates).</summary>
    public double LastPlanValue = double.NaN;

    // ---- distillation (12/21, AlphaDefect-style): sim-only PIMC search labels -> linear re-ranker of the bot's top candidates ----
    /// <summary>Planner components of the card the last ChooseCard returned.</summary>
    public (double Single, double Aoe, double Block, double Other, int Cost) LastFirst;
    /// <summary>Re-ranker weights (output/distill.json, fitted by tools/HeadlessSim/distill_fit.py); null = off.</summary>
    public static double[]? DistillW;
    public static void LoadDistill(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var w = doc.RootElement.GetProperty("w").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        DistillW = w.Length == DistillFeatureCount ? w : null;
    }
    public sealed record DistillCand(int Rank, (CardModel card, Creature? target) Pick, string Key, double Plan, double Single, double Aoe, double Block, double Other, int Cost);

    public static string DistillKey((CardModel card, Creature? target) p, ICombatState combat)
    {
        int ti = p.target == null ? -1 : combat.Enemies.ToList().IndexOf(p.target);
        return p.card.GetType().Name + (p.card.IsUpgraded ? "+" : "") + (ti >= 0 ? "@" + ti : "");
    }

    /// <summary>The bot's top distinct choices: rank r = its choice after excluding its first r choices (same as the PIMC search).</summary>
    public List<DistillCand> DistillCandidates(Player player, ICombatState combat, int turn, ISet<CardModel> tried, int k)
    {
        var list = new List<DistillCand>();
        var ex = new HashSet<CardModel>(tried);
        var keys = new HashSet<string>();
        for (int r = 0; r < k + 4 && list.Count < k; r++)
        {
            var alt = ChooseCard(player, combat, turn, ex);
            if (alt == null) break;
            string key = DistillKey(alt.Value, combat);
            if (keys.Add(key))
                list.Add(new DistillCand(r, alt.Value, key, LastPlanValue, LastFirst.Single, LastFirst.Aoe, LastFirst.Block, LastFirst.Other, LastFirst.Cost));
            ex.Add(alt.Value.card);
        }
        return list;
    }

    public const int DistillFeatureCount = 36;
    /// <summary>Features of playing candidate c instead of the bot's first choice g (differences scaled to ~1).</summary>
    public static double[] DistillFeatures(Player player, ICombatState combat, int turn, DistillCand g, DistillCand c)
    {
        var cr = player.Creature;
        double mx = Math.Max(1, cr.MaxHp);
        int inc = IncomingDamage(player, combat);
        double left = (cr.CurrentHp + cr.Block - inc) / mx;
        double lethal = left <= 0 ? 1 : 0, danger = left > 0 && left < 0.25 ? 1 : 0, safe = inc <= cr.Block ? 1 : 0;
        double hpFrac = cr.CurrentHp / mx;
        var foes = combat.Enemies.Where(e => e.IsAlive).ToList();
        double foeHp = foes.Sum(e => e.CurrentHp + e.Block) / mx;
        double energy = (player.PlayerCombatState?.Energy ?? 0) / 3.0;
        double dPlan = double.IsFinite(c.Plan) && double.IsFinite(g.Plan) ? Math.Clamp(c.Plan - g.Plan, -100, 100) / 10.0 : 0;
        double dDmg = (c.Single + c.Aoe - g.Single - g.Aoe) / 10.0, dAoe = (c.Aoe - g.Aoe) / 10.0, dBlock = (c.Block - g.Block) / 10.0;
        double dOther = Math.Clamp(c.Other - g.Other, -20, 20) / 10.0, dCost = c.Cost - g.Cost;
        double cA = c.Pick.card.Type == CardType.Attack ? 1 : 0, cS = c.Pick.card.Type == CardType.Skill ? 1 : 0, cP = c.Pick.card.Type == CardType.Power ? 1 : 0;
        double gA = g.Pick.card.Type == CardType.Attack ? 1 : 0, gS = g.Pick.card.Type == CardType.Skill ? 1 : 0, gP = g.Pick.card.Type == CardType.Power ? 1 : 0;
        double t1 = turn <= 1 ? 1 : 0;
        return new[]
        {
            1, dPlan, dDmg, dAoe, dBlock, dOther, dCost, cA - gA, cS - gS, cP - gP,
            lethal * dPlan, lethal * dDmg, lethal * dBlock, lethal * (cA - gA), lethal * (cP - gP),
            danger * dPlan, danger * dDmg, danger * dBlock, danger * (cA - gA), danger * (cP - gP),
            safe * dPlan, safe * dDmg, safe * dBlock, safe * (cA - gA), safe * (cP - gP),
            hpFrac * dBlock, hpFrac * (cA - gA), t1 * (cP - gP), t1 * dDmg, energy * dCost, energy * (cP - gP),
            Math.Min(foes.Count, 4) / 4.0 * dAoe, foeHp * dDmg, foeHp * (cP - gP), lethal, danger,
        };
    }

    /// <summary>Card play entry point: ChooseCard, then (distill on) the re-ranker may swap to one of the next distinct choices.</summary>
    public (CardModel card, Creature? target)? ChoosePlay(Player player, ICombatState combat, int turn, ISet<CardModel> tried)
    {
        if (this["loop_engine"] > 0 && LoopEngine.First(this, player, combat, turn, tried) is { } eng) return OnSelf(eng, player, combat);
        if (this["loop_pilot"] > 0 && LoopPilot.Pick(this, player, combat, turn, tried) is { } loopPick) return OnSelf(loopPick, player, combat);
        if (this["distill"] <= 0 || DistillW == null) return ChooseCard(player, combat, turn, tried);
        var cs = DistillCandidates(player, combat, turn, tried, (int)this["distill_k"]);
        if (cs.Count == 0) return null;
        if (cs.Count == 1) return cs[0].Pick;
        int best = 0; double bestV = this["distill_margin"];
        for (int i = 1; i < cs.Count; i++)
        {
            var f = DistillFeatures(player, combat, turn, cs[0], cs[i]);
            double v = 0;
            for (int j = 0; j < f.Length; j++) v += f[j] * DistillW[j];
            if (v > bestV) { bestV = v; best = i; }
        }
        DistillSwitches += best > 0 ? 1 : 0;
        return cs[best].Pick;
    }
    public static int DistillSwitches;

    /// <summary>
    /// Block potions (user 12/10): judge a block potion by the whole turn plan, not by leftover damage alone. Drinking it first
    /// lets the energy of the Defends it replaces go to attacks or setup. Value of the turn plan with the potion's block assumed,
    /// minus without; NaN when the plan cannot be evaluated.
    /// </summary>
    public double BlockPotionGain(Player player, ICombatState combat, int turn, double block)
    {
        try
        {
            VirtualBlock = 0; ChooseCard(player, combat, turn, new HashSet<CardModel>()); double v0 = LastPlanValue;
            VirtualBlock = block; ChooseCard(player, combat, turn, new HashSet<CardModel>()); double v1 = LastPlanValue;
            return v1 - v0;
        }
        finally { VirtualBlock = 0; }
    }

    public static double PotionBlock(PotionModel p) => PVar(p, "Block");
    public static double PotionEnergy(PotionModel p) => PVar(p, "Energy");

    /// <summary>
    /// Next potion to drink before the cards because the turn plan gains more than the potion's kept value
    /// (block_potion_plan, energy_potion_plan); null when none. Shared by the simulator and the in-game autopilot.
    /// </summary>
    public PotionModel? NextPlanPotion(Player player, ICombatState combat, int turn, bool big, ISet<string> never)
    {
        if (this["hiro8_heal"] > 0 && HealStall(player, combat, turn) > 0) return null;
        if (this["block_potion_plan"] > 0)
            foreach (var bp in player.Potions.Where(pt => PotionRules.IsBlock(pt.GetType().Name) && !never.Contains(pt.GetType().Name)).ToList())
            {
                if (PotionRules.AllyTarget(bp, player, combat) is { } at && at != player.Creature) continue;
                double pb = PotionBlock(bp);
                if (pb <= 0) continue;
                double gain = BlockPotionGain(player, combat, turn, pb);
                double keep = (big ? this["block_potion_keep_big"] : this["block_potion_keep"]) * this["w_hp_taken"] * pb;
                if (!double.IsNaN(gain) && gain > keep) return bp;
            }
        if (this["energy_potion_plan"] > 0)
            foreach (var ep in player.Potions.Where(pt => PotionEnergy(pt) > 0 && !never.Contains(pt.GetType().Name)).ToList())
            {
                int pe = (int)PotionEnergy(ep);
                double gain = EnergyPotionGain(player, combat, turn, pe);
                double keep = (big ? this["energy_potion_keep_big"] : this["energy_potion_keep"]) * pe;
                if (!double.IsNaN(gain) && gain > keep) return ep;
            }
        return null;
    }

    /// <summary>
    /// Fortifier (double current Block) after the cards (fortify_late): it was only checked before them, when Block is usually 0.
    /// Use it when Block > 0 and the damage that still gets through is at least fortify_late.
    /// </summary>
    public PotionModel? FortifyLatePotion(Player player, ICombatState combat, bool big)
    {
        if (this["fortify_late"] <= 0 || !(big || this["fortify_big_only"] <= 0) || player.Creature.IsDead || player.Creature.Block <= 0) return null;
        if (player.Potions.FirstOrDefault(pt => pt.GetType().Name == "Fortifier") is not { } fort) return null;
        return Math.Min(player.Creature.Block * (this["pot_fix"] > 0 ? 2 : 1), IncomingDamage(player, combat) - player.Creature.Block) >= this["fortify_late"] * (this["pot_fix"] > 0 ? 2 : 1) ? fort : null;
    }

    /// <summary>Last stand (potion_last_stand): if the damage still coming after the cards is lethal, every potion that does something now.</summary>
    static readonly string[] GenPotionOrder = { "SkillPotion", "ColorlessPotion", "PowerPotion", "AttackPotion" };

    int NanoGuard(Player player) => this["nano_guard"] > 0 && NanokaRules.Is(player) ? (int)NanokaRules.GuardHp(player) : 0;

    static readonly HashSet<string> RefillPotions = new() { "SwiftPotion", "GamblersBrew", "SneckoOil", "BottledPotential", "GlowwaterPotion" };

    /// <summary>pot_draw: no card left to play but energy left -> refill the hand (big fights; called after the cards of the turn).</summary>
    PotionModel? DrawPotionNow(Player player, ICombatState combat)
    {
        if (this["pot_draw"] <= 0 || player.Creature.IsDead || player.PlayerCombatState is not { Energy: >= 1 } pcs || !combat.Enemies.Any(e => e.IsAlive)
            || combat.Encounter?.RoomType is not (MegaCrit.Sts2.Core.Rooms.RoomType.Elite or MegaCrit.Sts2.Core.Rooms.RoomType.Boss)
            || HasPw(player.Creature, "NoDrawPower") || pcs.DrawPile.Cards.Count + pcs.DiscardPile.Cards.Count == 0) return null;
        return player.Potions.Where(p => RefillPotions.Contains(p.GetType().Name) && (p.GetType().Name != "GamblersBrew" || pcs.Hand.Cards.Count >= 2))
            .OrderBy(p => p.GetType().Name == "GamblersBrew" ? 0 : 1).FirstOrDefault();
    }

    /// <summary>gen_last_stand: no card left to play and the enemy turn is still lethal -> a card potion
    /// (Skill/Colorless/Power/Attack: the chosen card costs 0 this turn), so the turn can go on. Shared by sim and autopilot.</summary>
    public PotionModel? GenLastStandPotion(Player player, ICombatState combat)
    {
        if (DrawPotionNow(player, combat) is { } dr) return dr;
        if (this["gen_last_stand"] <= 0 || player.Creature.IsDead
            || IncomingDamage(player, combat) - player.Creature.Block < player.Creature.CurrentHp + NanoGuard(player) + DlSpare(player)) return null;
        return player.Potions.Where(pt => Array.IndexOf(GenPotionOrder, pt.GetType().Name) >= 0)
            .OrderBy(pt => Array.IndexOf(GenPotionOrder, pt.GetType().Name)).FirstOrDefault();
    }

    double HealOf(PotionModel p, Creature c) => this["pot_fix"] > 0 ? PotionRules.HealNow(p, c) : PVar(p, "Heal");

    public List<PotionModel> LastStandPotions(Player player, ICombatState combat, ISet<string> never)
    {
        if (this["potion_last_stand"] <= 0 || player.Creature.IsDead || !player.Potions.Any()
            || IncomingDamage(player, combat) - player.Creature.Block < LethalAttackHp(player) + NanoGuard(player)) return new();
        var pots = player.Potions.Where(pt => !never.Contains(pt.GetType().Name) && PotionRules.Effective(pt, player, combat)
                                          && !(pt.GetType().Name == "Catalyst" && KeepCatalyst(player))).ToList();
        if (this["potion_judge"] <= 0) return pots;
        // potion_judge: after the cards only potions that change this enemy turn count (block, heal, Weak, killing an
        // attacker), best first, and only as many as it takes to live; energy / draw / Strength do nothing now
        var c = player.Creature;
        int unmet = IncomingDamage(player, combat) - c.Block, missing = c.MaxHp - c.CurrentHp;
        double left = unmet, hp = LethalAttackHp(player) + NanoGuard(player);
        bool gambit = GambitOn(player);   // healing does not save a TheGambit death
        var res = new List<PotionModel>();
        foreach (var p in pots.OrderByDescending(p => SaveNow(p, player, combat, unmet) + (gambit ? 0 : Math.Min(missing, HealOf(p, c)))))
        {
            if (left < hp) break;
            double s = SaveNow(p, player, combat, unmet), h = gambit ? 0 : Math.Min(missing, HealOf(p, c));
            if (s <= 0 && h <= 0) continue;
            res.Add(p); left -= s; hp += h; missing -= (int)h;
        }
        return res;
    }

    /// <summary>
    /// potion_pre_use: does this card need potion slots freed first? Normally when the rack is full and the card may make a
    /// potion; ps_room: PotionSelect makes Repeat potions one by one, so it needs that many open slots (up to 2) - with one
    /// slot the second lesser potion was lost (F9 trace).
    /// </summary>
    public bool NeedsRoom(Player player, CardModel card)
    {
        if (this["potion_pre_use"] <= 0 || !player.Potions.Any()) return false;
        int open = player.MaxPotionCount - player.Potions.Count();
        // PotionSelect makes its potions through the chosen token card, so the IL scan (CardMayProcure) does not see it
        if (this["ps_room"] > 0 && card.GetType().Name == "PotionSelect" && MeruruOn(player))
            return open < (int)Math.Min(2, Math.Max(1, Var(card, "Repeat")));
        return open < 1 && PotionGen.CardMayProcure(card);
    }

    /// <summary>suck_full: an enemy attacking this turn has SuckPower (gains Strength from unblocked hits).</summary>
    public static bool SuckAttacker(Player player, ICombatState combat) =>
        combat.Enemies.Any(e => e.IsAlive && e.Powers.Any(pw => pw.GetType().Name == "SuckPower") && ThreatOf(e, player) > 0);

    /// <summary>ps_heal_end: the attacks in hand payable with this much energy kill every enemy (best damage per energy first).</summary>
    public static bool FinishesWith(Player player, ICombatState combat, int energy)
    {
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        if (alive.Count == 0 || energy < 0) return false;
        double need = alive.Sum(e => e.CurrentHp + e.Block), dmg = 0;
        var hand = player.PlayerCombatState?.Hand.Cards.Where(k => k.Type == CardType.Attack && !k.EnergyCost.CostsX && k.CanPlay(out _, out _)).ToList() ?? new();
        double D(CardModel k) => AttackDamage(k) * Hits(k)
                                 * (k.TargetType == TargetType.AllEnemies ? alive.Count : 1);
        foreach (var k in hand.OrderByDescending(k => D(k) / Math.Max(0.5, k.EnergyCost.GetResolved())))
        {
            int c = Math.Max(0, k.EnergyCost.GetResolved());
            if (c > energy) continue;
            energy -= c; dmg += D(k);
        }
        return dmg >= need;
    }

    /// <summary>
    /// ps_heal_cat (user 12/12 F2/F5: PotionSelect -> two lesser PainKillers -> PainKiller + held Catalyst -> Greater PainKiller,
    /// 12 HP kept for the next fights): in a hallway fight with a Catalyst held, PotionSelect heals when the HP it gives back
    /// (up to 12) beats the damage its Block pair (12) would stop this turn.
    /// </summary>
    public bool PsHealCat(Player player, ICombatState combat, int unmet)
    {
        if (this["ps_heal_cat"] <= 0 || !MeruruOn(player)) return false;
        if (combat.Encounter?.RoomType is MegaCrit.Sts2.Core.Rooms.RoomType.Elite or MegaCrit.Sts2.Core.Rooms.RoomType.Boss) return false;
        if (!player.Potions.Any(p => p.GetType().Name == "Catalyst")) return false;
        if (!player.Relics.Any(r => r.GetType().Name == "PhotoOfTheGreatWitch")) return false;
        int heal = Math.Min(12, player.Creature.MaxHp - player.Creature.CurrentHp);
        // only near the fight's end (user: 2 HP / 12 HP left); earlier, the Block pairs are kept for the bigger hits to come
        // (Sewer Clam trace: heals on its Buff turns, then 23-31 damage hits with no Block potion)
        if (this["ps_heal_cat_turns"] > 0 && player.PlayerCombatState is { } pcs
            && RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList()) > this["ps_heal_cat_turns"]) return false;
        return heal >= this["ps_heal_cat_min"] && heal > this["ps_heal_cat"] * Math.Min(unmet, 12);
    }

    /// <summary>
    /// eruption_hold: damage of a Steam Eruption still to come (Waterfall Giant: after it falls it blows for its SteamEruption
    /// amount); 0 when off, none, or the eruption is this turn's move (then the normal rules block it).
    /// </summary>
    public int EruptionLeft(Player player, ICombatState combat)
    {
        if (this["eruption_hold"] <= 0) return 0;
        foreach (var e in combat.Enemies)
        {
            var pw = e.Powers.FirstOrDefault(x => x.GetType().Name == "SteamEruptionPower");
            if (pw == null) continue;
            bool now = e.Monster?.NextMove?.Intents.Any(i => i.GetType().Name == "DeathBlowIntent") == true;
            if (!now) return (int)pw.Amount;
        }
        return 0;
    }

    /// <summary>potion_judge: HP a potion saves from the damage coming this turn (0 = nothing against it; heals counted apart).</summary>
    public double SaveNow(PotionModel p, Player player, ICombatState combat, int unmet)
    {
        string n = p.GetType().Name;
        if (unmet <= 0) return 0;
        if (n.Contains("Ghost") || PVar(p, "IntangiblePower") > 0) return unmet;
        double block = PVar(p, "Block");
        if (block > 0) return Math.Min(unmet, block);
        if (PotionRules.AllyTarget(p, player, combat) is { } at && at != player.Creature) return 0;
        if (this["pot_fix"] > 0)
        {
            if (n == "Fortifier") return Math.Min(unmet, 2 * player.Creature.Block);   // gains twice the Block held
            if (n == "ShacklingPotion") return Math.Min(unmet, 7 * combat.Enemies.Where(e => e.IsAlive).Sum(AttackHits));
            if (PVar(p, "BufferPower") > 0)   // Buffer stops one hit: the first that gets through
                return Math.Min(unmet, combat.Enemies.Where(e => e.IsAlive).Select(e => ThreatOf(e, player) / (double)Math.Max(1, AttackHits(e))).DefaultIfEmpty(0).Max());
        }
        if (n is "WeakPotion" or "GreaterWeakPotion" or "ShacklingPotion" or "BeetleJuice" or "GreaterBeetleJuice" or "PotionOfBinding")
            return 0.25 * combat.Enemies.Where(e => e.IsAlive).Select(e => ThreatOf(e, player)).DefaultIfEmpty(0).Max();
        double dmg = PVar(p, "Damage");
        if (dmg > 0)
        {
            var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
            if (p.TargetType == TargetType.AllEnemies) return alive.Where(e => e.CurrentHp + e.Block <= dmg).Sum(e => ThreatOf(e, player));
            return PotionRules.EnemyTarget(p, player, combat) is { } t && t.CurrentHp + t.Block <= dmg ? ThreatOf(t, player) : 0;
        }
        return 0;
    }

    /// <summary>Attack hits the enemy has announced for this turn.</summary>
    static int AttackHits(Creature e) =>
        e.Monster?.NextMove?.Intents.OfType<MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent>().Sum(i => Math.Max(1, i.Repeats)) ?? 0;

    /// <summary>potion_judge: potions that help only through the cards still to play (energy, draw, Strength with attacks, Dexterity with block cards).</summary>
    bool Enabler(PotionModel p, Player player)
    {
        var hand = player.PlayerCombatState?.Hand.Cards.ToList() ?? new();
        if (PVar(p, "StrengthPower") + PVar(p, "Strength") > 0 || p.GetType().Name.Contains("Flex")) return hand.Any(k => k.Type == CardType.Attack);
        if (PVar(p, "DexterityPower") + PVar(p, "Dexterity") > 0) return hand.Any(k => Var(k, "Block") > 0);
        return PVar(p, "Energy") > 0 || PVar(p, "Cards") > 0 || PVar(p, "Draw") > 0
               || p.GetType().Name is "SwiftPotion" or "SneckoOil" or "Clarity" or "GamblersBrew" or "DropletOfPrecognition" or "LiquidMemories"
                   or "EnergyPotion" or "GreaterEnergyPotion" or "TouchOfInsanity" or "BlessingOfTheForge" or "Ashwater";
    }

    // ---- mer8: Catalyst + Flex = +5 Strength for the whole fight ----
    static bool BigRoom(ICombatState combat) => combat.Encounter?.RoomType is MegaCrit.Sts2.Core.Rooms.RoomType.Elite or MegaCrit.Sts2.Core.Rooms.RoomType.Boss;
    static bool FlexSource(CardModel k) => k.GetType().Name is "PotionSelect" or "CollectPotions" or "PotionFactory" or "AutomatedPotionMix";

    /// <summary>Damage +5 Strength adds over the rest of the fight (attack hits per turn of the combat deck; the fight gets shorter by it).</summary>
    internal static double FlexGain(Player player, ICombatState combat, out double turns)
    {
        turns = 0;
        if (player.PlayerCombatState is not { } pcs) return 0;
        var foes = combat.Enemies.Where(e => e.IsAlive).ToList();
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        if (foes.Count == 0 || all.Count == 0) return 0;
        double played = Math.Min(5, pcs.MaxEnergy / Math.Max(0.5, all.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved()))));
        double hits = played * all.Where(k => k.Type == CardType.Attack).Sum(k => Hits(k) * (k.TargetType == TargetType.AllEnemies ? foes.Count : 1)) / all.Count;
        double per = PerTurnDamage(pcs), hp = foes.Sum(e => e.CurrentHp + e.Block) + (BossForms > 0 ? BossForms * EncounterRules.FormsHp(combat) : 0);
        turns = hp / per;
        return 5 * hits * hp / (per + 5 * hits);
    }

    /// <summary>Firepower of the cauldron relic: % chance of a Catalyst per potion used (0 without it).</summary>
    internal static int Firepower(Player player) =>
        player.Relics.FirstOrDefault(r => r.GetType().Name == "WitchesCauldron") is { } wc ? (int)(wc.GetType().GetProperty("Firepower")?.GetValue(wc) ?? 20) : 0;

    /// <summary>mer8_fire: potions Meruru will still use in this fight (each rolls the cauldron): the rack, PotionSelect / CollectPotions once per deck cycle, the engine powers every turn.</summary>
    internal static double PotionsToCome(Player player, ICombatState combat)
    {
        if (player.PlayerCombatState is not { } pcs) return 0;
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        double t = Math.Min(15, RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList()));
        double n = 0.7 * player.Potions.Count(p => p.GetType().Name is not ("Catalyst" or "Tredecim"));
        n += Math.Max(0, t - 0.5) * 5 / Math.Max(5, all.Count) * 1.2 * all.Count(k => k.GetType().Name is "PotionSelect" or "CollectPotions");
        n += Math.Max(0, t - 1) * 0.6 * player.Creature.Powers.Where(pw => pw.GetType().Name is "PotionFactoryPower" or "AutomatedPotionMixPower").Sum(pw => (double)pw.Amount);
        return n;
    }

    /// <summary>mer8_rack: what a held potion is worth to Meruru (in normal potions); the least goes first when the rack is full.</summary>
    internal static double RackWorth(PotionModel p)
    {
        string n = p.GetType().Name;
        return n == "GreaterFlexPotion" || n == "Tredecim" ? 3 : n.StartsWith("Greater") ? 1.8 : n is "LesserPainKillerPotion" ? 0.3 : n.StartsWith("Lesser") ? 0.4 : n == "Catalyst" ? 1.2
            : p.Rarity switch { MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Rare => 1.8, MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Uncommon => 1.35, _ => 1.0 };
    }
    double RackOrder(PotionModel p) => this["mer8_rack"] > 0 && p.Owner?.Character?.GetType().Name == "HikamiMeruru" ? RackWorth(p) : 0;

    static bool Mer8Lab(Player player) => player.Character?.GetType().Name == "HikamiMeruru" && player.Relics.Any(r => r.GetType().Name == "PhotoOfTheGreatWitch");

    /// <summary>Greater Flex to hold; two slots stay open for the pair PotionSelect makes.</summary>
    double StockN(Player player) => Math.Min(this["mer8_stock_n"], player.MaxPotionCount - 2);
    static int GreaterFlexes(Player player) => player.Potions.Count(p => p.GetType().Name == "GreaterFlexPotion");

    /// <summary>mer8_stock: this hallway fight is used to make Greater Flex for the next elite / boss.</summary>
    internal bool StockWant(Player player, ICombatState combat) =>
        this["mer8_stock"] > 0 && Mer8Lab(player) && player.RunState.Players.Count <= 1 && !BigRoom(combat)
        && player.Relics.Any(r => r.GetType().Name == "WitchesCauldron") && GreaterFlexes(player) < StockN(player)
        && player.Creature.CurrentHp >= this["mer8_stock"] * player.Creature.MaxHp;

    /// <summary>mer8_cat_flex: plan value of a Flex pair made now with the Catalyst held (0 = make something else).</summary>
    internal double CatFlex(Player player, ICombatState combat)
    {
        if (this["mer8_clear"] > 0 && player.MaxPotionCount - player.Potions.Count() + player.Potions.Count(p => p.GetType().Name == "LesserFlexPotion") < 2) return 0;   // no room for the pair
        if (this["mer8_cat_flex"] <= 0 && this["mer8_stock"] <= 0 || !Mer8Lab(player) || !MeruruOn(player) || !player.HasOpenPotionSlots) return 0;
        int unmet = Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block);
        bool cat = player.Potions.Any(p => p.GetType().Name == "Catalyst");
        if (StockWant(player, combat))
        {
            if (cat) return unmet > this["mer8_cat_risk"] * player.Creature.CurrentHp ? 0 : this["mer8_stock_v"];
            return unmet > this["mer8_stock_free"] * player.Creature.CurrentHp || player.Potions.Any(p => p.GetType().Name == "FlexPotion") ? 0 : 0.5 * this["mer8_stock_v"];
        }
        if (!cat || this["mer8_cat_flex"] <= 0) return 0;
        if (unmet > this["mer8_cat_risk"] * player.Creature.CurrentHp) return 0;
        double g = FlexGain(player, combat, out var turns);
        return turns < this["mer8_cat_turns"] ? 0 : this["mer8_cat_flex"] * this["w_damage"] * g / 10.0;
    }

    /// <summary>mer8_clear: next potion to throw away because it only blocks the rack (asked by RelicRules.CraftPotions); null = none.</summary>
    internal PotionModel? RackClear(Player player)
    {
        if (this["mer8_clear"] <= 0 || !Mer8Lab(player) || !MeruruOn(player) || player.MaxPotionCount - player.Potions.Count() >= 2) return null;
        if (player.Potions.FirstOrDefault(p => p.GetType().Name == "Tredecim" && !p.IsQueued) is { } t) return t;
        var cats = player.Potions.Where(p => p.GetType().Name == "Catalyst" && !p.IsQueued).ToList();
        return cats.Count > 1 ? cats[0] : null;
    }

    /// <summary>mer8_cat_keep / mer8_no13: recipes left alone for now (asked by RelicRules.CraftPotions).</summary>
    internal bool CraftHold(Player player, string result)
    {
        if (!Mer8Lab(player)) return false;
        int open = player.MaxPotionCount - player.Potions.Count(), cats = player.Potions.Count(p => p.GetType().Name == "Catalyst");
        if (result == "MazalethsGift" && this["mer8_clear"] > 0) return true;
        if (result == "Tredecim") return this["mer8_no13"] > 0 && open >= 1;
        var combat = player.Creature.CombatState;
        // farming for a Catalyst: two lesser potions used one by one roll the cauldron twice
        if (result is "BlockPotion" or "PainKillerPotion" && combat != null && cats == 0 && open >= 1 && Mer2Active(combat) && StockWant(player, combat)) return true;
        if (this["mer8_cat_keep"] <= 0 && this["mer8_stock"] <= 0 || cats != 1 || !result.StartsWith("Greater") || result == "GreaterFlexPotion") return false;
        if (combat == null || !combat.Enemies.Any(e => e.IsAlive)) return (this["mer8_cat_keep"] >= 2 || this["mer8_stock"] > 0) && open >= 1;
        if (this["mer8_stock"] > 0 && !BigRoom(combat))
            return open >= 1 && StockWant(player, combat) && Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block) <= this["mer8_cat_risk"] * player.Creature.CurrentHp;
        if (this["mer8_cat_keep"] <= 0) return false;
        if (!BigRoom(combat) || player.PlayerCombatState is not { } pcs || open < 1) return false;
        if (Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block) > this["mer8_cat_risk"] * player.Creature.CurrentHp) return false;
        bool src = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(FlexSource)
                   || player.Creature.Powers.Any(pw => pw.GetType().Name is "PotionFactoryPower" or "AutomatedPotionMixPower");
        if (!src) return false;
        FlexGain(player, combat, out var turns);
        return turns >= this["mer8_cat_turns"] + 1;
    }

    /// <summary>mer8_flex_hold: a normal Flex waits for the Catalyst that makes it permanent.</summary>
    bool FlexHold(Player player, ICombatState combat)
    {
        if (this["mer8_flex_hold"] <= 0 || !Mer8Lab(player) || !BigRoom(combat) || !player.HasOpenPotionSlots
            || !player.Relics.Any(r => r.GetType().Name == "WitchesCauldron")) return false;
        FlexGain(player, combat, out var turns);
        return turns >= this["mer8_flex_hold"];
    }

    /// <summary>Block the hand can still give this turn: block cards, cheapest per block first, within the energy.</summary>
    double HandBlockEstimate(Player player)
    {
        var pcs = player.PlayerCombatState; if (pcs == null) return 0;
        int e = pcs.Energy; double blk = 0;
        foreach (var k in pcs.Hand.Cards.Where(k => Var(k, "Block") > 0 && k.CanPlay(out _, out _) && !k.EnergyCost.CostsX)
                     .OrderByDescending(k => Var(k, "Block") / Math.Max(0.5, k.EnergyCost.GetResolved())))
        {
            int cost = Math.Max(0, k.EnergyCost.GetResolved());
            if (cost > e) continue;
            e -= cost; blk += Var(k, "Block");
        }
        return blk;
    }

    /// <summary>keep_catalyst: with the cauldron, Catalysts are crafting parts only (drinking one wastes it).</summary>
    public bool KeepCatalyst(Player player) =>
        this["keep_catalyst"] > 0 && player.Relics.Any(r => r.GetType().Name == "WitchesCauldron");

    /// <summary>Energy potions judged the same way: turn plan with the potion's energy minus without (NaN when not evaluable).</summary>
    public double EnergyPotionGain(Player player, ICombatState combat, int turn, int energy)
    {
        try
        {
            VirtualEnergy = 0; ChooseCard(player, combat, turn, new HashSet<CardModel>()); double v0 = LastPlanValue;
            VirtualEnergy = energy; ChooseCard(player, combat, turn, new HashSet<CardModel>()); double v1 = LastPlanValue;
            return v1 - v0;
        }
        finally { VirtualEnergy = 0; }
    }

    public (CardModel card, Creature? target)? ChooseCard(Player player, ICombatState combat, int turn, ISet<CardModel> tried)
    {
        if (ptdCache != null) return OnSelf(ChooseCardIn(player, combat, turn, tried), player, combat);
        ptdCache = new();
        try { return OnSelf(ChooseCardIn(player, combat, turn, tried), player, combat); }
        finally { ptdCache = null; }
    }

    (CardModel card, Creature? target)? OnSelf((CardModel card, Creature? target)? pick, Player player, ICombatState combat) =>
        pick is { target: null, card.TargetType: TargetType.AnyPlayer } p && combat.Players.Count > 1 && this["mp_self_target"] > 0 ? (p.card, player.Creature) : pick;

    (CardModel card, Creature? target)? ChooseCardIn(Player player, ICombatState combat, int turn, ISet<CardModel> tried)
    {
        if (LoopPick(player, combat, turn, tried) is { } lp) return lp;
        SetMagoFlags(player);
        if (this["mago8_world"] > 0 && VirtualHand == null && IsMago(player) && WorldNow(player, tried) is { } wn) return wn;
        if (MagoPrev == null) return PotFirst(player, combat, turn, tried, ChooseCardCore(player, combat, turn, tried));
        modCache = new();
        try { return PotFirst(player, combat, turn, tried, ChooseCardCore(player, combat, turn, tried)); }
        finally { modCache = null; }
    }

    bool inLoop;
    internal static double LoopDraw(CardModel c) => c.GetType().Name is "SmokedEvidence" or "MiriaPuppet" ? 0 : Var(c, "Cards");
    internal static double LoopVar(CardModel c, string v) => Var(c, v);
    /// <summary>LoopRules: the card that keeps a card loop going; the normal plan picks its target.</summary>
    (CardModel card, Creature? target)? LoopPick(Player player, ICombatState combat, int turn, ISet<CardModel> tried)
    {
        if (inLoop) return null;
        bool hl = this["hiro_loop"] > 0 && IsHiro(player);
        if (this["hiro8_heal"] > 0 && IsHiro(player) && (HealStall(player, combat, turn) > 0 || MajokaStall(player, combat, turn))) return null;
        if (!hl && this["loop_engine_d"] <= 0) return null;
        inLoop = true;
        try
        {
            var c = (hl ? LoopRules.Hiro(this, player, combat, tried) : null) ?? (this["loop_engine_d"] > 0 ? LoopRules.Engine(this, player, combat, tried) : null);
            if (c == null) return null;
            var rest = new HashSet<CardModel>(player.PlayerCombatState!.Hand.Cards.Where(k => k != c));
            if (ChooseCard(player, combat, turn, rest) is { } r && r.card == c) return r;
            var foe = combat.Enemies.Where(e => e.IsAlive && e.IsHittable).OrderBy(e => e.CurrentHp + e.Block).FirstOrDefault();
            return (c, c.TargetType == TargetType.AnyEnemy ? foe : c.TargetType == TargetType.AnyPlayer ? player.Creature : null);
        }
        finally { inLoop = false; }
    }

    /// <summary>Rough size of one play: damage (all enemies counted) + block + 3 per energy printed on the card; attacks only = damage only.</summary>
    static double PlayWeight(CardModel k, Player player, ICombatState combat, bool attackOnly) =>
        k.EnergyCost.CostsX ? 6 * (player.PlayerCombatState?.Energy ?? 0)
        : AttackDamage(k) * Math.Max(1, Hits(k)) * (k.TargetType == TargetType.AllEnemies ? combat.Enemies.Count(e => e.IsAlive) : 1)
          + (attackOnly ? 0 : Var(k, "Block") + Var(k, "CalculatedBlock") + 3 * Math.Max(0, k.EnergyCost.Canonical));

    /// <summary>pot_first: the next card is played twice (Duplicator) or the next attack deals triple damage (Gigantification) ->
    /// of the cards in the plan the strongest one goes first, not the cheap setup card.</summary>
    (CardModel card, Creature? target)? PotFirst(Player player, ICombatState combat, int turn, ISet<CardModel> tried, (CardModel card, Creature? target)? r)
    {
        if (this["pot_first"] <= 0 || r == null || VirtualHand != null || LastSet is not { Count: > 1 } set) return r;
        bool dup = this["pot_first"] >= 2 && HasPw(player.Creature, "DuplicationPower"), giant = HasPw(player.Creature, "GigantificationPower");
        if (!dup && !(giant && r.Value.card.Type == CardType.Attack)) return r;
        var pcs = player.PlayerCombatState!;
        double W(CardModel k) => PlayWeight(k, player, combat, giant && !dup);
        var pool = set.Where(k => (dup || k.Type == CardType.Attack) && k.CanPlay(out _, out _)).ToList();
        if (pool.Count == 0 || pool.MaxBy(W) is not { } best || best == r.Value.card || W(best) <= W(r.Value.card)) return r;
        double v = LastPlanValue; var first = LastFirst;
        var only = new HashSet<CardModel>(tried);
        foreach (var k in pcs.Hand.Cards) if (k != best) only.Add(k);
        var alt = ChooseCardCore(player, combat, turn, only);
        LastPlanValue = v; LastSet = set;
        if (alt == null) { LastFirst = first; return r; }
        return alt;
    }

    (CardModel card, Creature? target)? ChooseCardCore(Player player, ICombatState combat, int turn, ISet<CardModel> tried)
    {
        LastPlanValue = double.NaN; LastFirst = default; LastSet = null;
        SuckGrowth = this["suck_growth"]; BossGrowth = (int)this["b2_growth"]; BossForms = this["b2_forms"];
        TrueDmg = this["miria_true_dmg"] > 0 && MiriaOn(player);
        TrueBlk = this["miria_true_blk"] > 0 && MiriaOn(player);
        bool hiro = IsHiro(player);
        HiroDmg = hiro && this["hiro_dmg"] > 0; HiroBlk = hiro && this["hiro_blk"] > 0;
        bool hiroDog = hiro && this["hiro_dog"] > 0 || this["xc_cards"] > 0 && !hiro
            && (DogHp(player.PlayerCombatState!) > 0 || player.PlayerCombatState!.Hand.Cards.Any(k => XcRules.Foreign(k, player) == "NikaidoHiro" && (IsDogCard(k) || Var(k, "Summon") > 0)));
        double vigor = this["hiro2_vigor"] > 0 && !(player.Character.GetType().Name == "SakurabaEma" && this["ema_powered"] > 0) && (MagoPrev != null || HiroDmg) ? PowerAmt(player.Creature, "VigorPower") : 0;
        bool coco = CocoRules.IsCoco(player);
        CocoSetTo = coco && (this["coco_majoka"] > 0 || this["coco_seq"] > 0);
        bool cocoLive = coco && this["coco_live"] > 0;
        double live0 = coco ? PowerAmt(player.Creature, "LiveStreamModePower") : 0;
        var cocoDep = new Dictionary<CardModel, CocoRules.Dep>(ReferenceEqualityComparer.Instance);
        var pcs = player.PlayerCombatState!;
        int energy = pcs.Energy + VirtualEnergy;
        PreTurnDotAware = this["pre_turn_dot"] > 0;
        FriendlyFireAware = this["mp_ff"] > 0;
        JigaiAware = this["jigai_rule"] > 0;
        ConstrictAware = this["constrict_rule"] > 0; EndTurnAware = this["b2_endturn"] > 0;
        HandHazardAware = this["hand_dmg_in"] > 0;
        double? remTurns = null;
        var enemies = combat.Enemies.Where(e => e.IsAlive).ToList();
        int majoka = MajokaOf(player);
        bool emaOn = EmaRules.On(this, player);
        NoahOrbAware = this["noah_orbs"] > 0;
        var noah = player.Character?.GetType().Name == "JogasakiNoah" && (this["noah_orbs"] > 0 || this["noah_liquid"] > 0 || this["noah_elec"] > 0 || this["noah_wlm"] > 0)
            ? new NoahPlan(this, player, enemies) : null;
        // xc_cards: characters whose cards are in our hand; their own rules read those cards (gP = that character's policy)
        Dictionary<string, Policy>? gP = null;
        bool strangleG = false;
        if (this["xc_cards"] > 0)
        {
            foreach (var k in VirtualHand == null ? pcs.Hand.Cards : pcs.Hand.Cards.Append(VirtualHand))
            {
                if (XcRules.Foreign(k, player) is { } fc && !XcRules.IsVanilla(fc)) (gP ??= new())[fc] = Guest(fc);
                if (k.GetType().Name == "Strangle" && !emaOn) strangleG = true;
            }
            if (!emaOn && enemies.Any(e => HasPw(e, "StranglePower"))) strangleG = true;
        }
        Policy? GP(string ch) => gP != null && gP.TryGetValue(ch, out var g) ? g : null;
        Policy strangleP = strangleG ? Guest("SakurabaEma") : this;
        bool alisa = AlisaRules.On(this, player);
        var aP = !alisa && GP("ShitoAlisa") is { } ga ? ga : this;
        AlisaRules.Ctx? alCtx = null;
        DoomLate = emaOn && this["ema_doom"] > 0;
        bool sherry = SherryRules.On(this, player);
        drawW = PileAware ? this["w_draw"] + this["w_draw_pile"] * (PileQuality(pcs) - 0.8) : double.NaN;
        // Sloth (Knowledge Demon): when the cards left to play this turn are fewer than the playable cards already in hand,
        // a drawn card cannot be played -> draw is worth nothing (found in a Leia loss: Shrug x2 over a free FinalAttack)
        if (this["sloth_draw"] > 0 && player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "SlothPower") is { } slothD
            && slothD.Amount - slothD.DisplayAmount <= pcs.Hand.Cards.Count(k => k.CanPlay(out _, out _)))
            drawW = 0;
        noDraw = this["relic_nodraw"] > 0 && (HasRelic(player, "Fiddle") || HasPw(player.Creature, "NoDrawPower"));
        if (noDraw) drawW = 0;
        if (this["b2_chain"] > 0 && HasPw(player.Creature, "ChainsOfBindingPower"))
        {
            var can = pcs.Hand.Cards.Where(k => !k.EnergyCost.CostsX && k.CanPlay(out _, out _)).ToList();
            bool B(CardModel k) => k.Affliction?.GetType().Name == "Bound";
            double use = can.Where(k => !B(k)).Sum(k => Math.Max(0, k.EnergyCost.GetResolved()))
                         + can.Where(B).Select(k => (double)Math.Max(0, k.EnergyCost.GetResolved())).DefaultIfEmpty(0).Max();
            if (energy > use) drawW = DrawWeight + this["b2_chain"] * Math.Min(1, (energy - use) / 2.0);
        }
        debuffPayoff = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => DebuffTransfer.Contains(k.GetType().Name));
        // 自身減益層數（LuckTransfer 會以 ×4 轉給敵人）

        double selfDebuff = player.Creature.Powers.Where(pw => pw.TypeForCurrentAmount == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff).Sum(pw => (double)Math.Max(0, pw.Amount));
        var cands = new List<Cand>();
        bool clOn = this["cl_vars"] > 0 || this["cl_unread"] > 0 || this["cl_hold"] > 0 || this["cl_power"] > 0 || this["cl_flame"] > 0, clSet = this["cl_set"] > 0;
        bool leia = IsLeia(player);
        bool miria = MiriaOn(player);
        bool hanna = HannaRules.On(this, player);
        var hP = GP("TonoHanna") ?? this;
        if (hP != this) hanna = true;
        bool sandOnMe = this["sand_keep"] > 0 && enemies.Any(e => HasPw(e, "SandpitPower"));
        var taintHits = this["tainted_set"] > 0 && enemies.Any(e => HasPw(e, "VitalSparkPower")) ? enemies.Select(e => (double)EncounterRules.AttackHits(e)).ToArray() : null;
        bool seqTender = this["seq_tender"] > 0 && PowerAmt(player.Creature, "TenderPower") > 0;
        bool seqSlow = this["seq_slow"] > 0 && enemies.Count == 1 && HasPw(enemies[0], "SlowPower");
        var hLoss = hanna && hP["hanna_exh"] > 0 && pcs.Hand.Cards.Any(k => k.GetType().Name == "NoahPuppet") ? HannaRules.ExhaustLoss(this, player, enemies) : null;
        bool burnAll = !alisa && aP == this && this["common_burn"] > 0 && !(emaOn && this["ema_burn"] > 0) && pcs.Hand.Cards.Any(AlisaRules.PutsBurn);
        if (burnAll)
        {
            aP = burnP ??= AlisaRules.BurnPolicy(this, this["common_burn"]);
            alCtx = AlisaRules.Make(aP, player, enemies);
        }
        var mP = GP("SaekiMiria") ?? this;
        var lP = GP("HasumiLeia") ?? this;
        double lawBlock = miria && this["miria_law"] > 0 ? this["miria_law"] * PowerAmt(player.Creature, "LawKnowerPower") : 0;
        double handAtk = RelicRules.Enabled ? pcs.Hand.Cards.Where(k => k.Type == CardType.Attack)
            .Sum(k => AttackDamage(k) * Hits(k)) : 0;
        // 狀態牌擋住其他牌（例如 Enthralled：手上有它時其他牌都不能打）：其他非狀態牌全都不能打、但手上有非狀態牌時，打掉可打的狀態牌解鎖
        bool othersBlocked = this["unlock_status"] > 0
            && pcs.Hand.Cards.Any(k => k.Type is not (CardType.Status or CardType.Curse))
            && !pcs.Hand.Cards.Any(k => k.Type is not (CardType.Status or CardType.Curse) && k.CanPlay(out _, out _));
        bool isMago = IsMago(player);
        bool meruru = player.Character?.GetType().Name == "HikamiMeruru";
        bool anan = AnanOn(player), ananKoto = anan && this["anan_koto"] > 0, ananJigai = anan && this["anan_jigai"] > 0;
        int koto = ananKoto || anan && this["anan_unlock_e"] > 0 ? KotodamaOf(player) : 0;
        double clipBlock = anan && player.Relics.FirstOrDefault(r => r.GetType().Name == "Clipboard") is { } clipR && clipR.DynamicVars.TryGetValue("Block", out var clipV) ? (double)clipV.BaseValue : 0;
        // Anan's Book: page kinds already exhausted, Sanity left
        var bookSeen = anan && this["anan2_book"] > 0 ? pcs.ExhaustPile.Cards.Select(k => k.GetType().Name).Where(x => x.StartsWith("Page")).ToHashSet() : new HashSet<string>();
        int sanity2 = anan && this["anan2_book"] > 0 ? PowerAmt(player.Creature, "SanityPower") : 0;
        var locked = new HashSet<CardModel>();
        bool nano = NanokaRules.Is(player);
        string chName = player.Character?.GetType().Name ?? "";
        bool ownPanic = leia && this["leia_panic"] > 0 || miria && this["miria_panic"] > 0 || anan && this["anan_panic"] > 0 || sherry && this["sherry_panic"] > 0;
        bool ownWlm = meruru && this["meruru_wlm"] > 0 || nano && this["nano_wlm"] > 0 || sherry && this["sherry_witch"] > 0
            || chName == "JogasakiNoah" && this["noah_wlm"] > 0;
        bool setBuff = this["common_setbuff"] > 0 && !(coco && this["coco_seq"] > 0) && !(hiro && this["hiro_seq"] > 0) && !(isMago && this["mago_setbuff"] > 0)
            && !(anan && this["anan_setbuff"] > 0) && !(sherry && this["sherry_seq"] > 0) && !(chName == "JogasakiNoah" && this["noah_seq"] > 0);
        // A set has at most 12 cards: of plain copies of one card (EgoSearch in an unlimited hand) more than 12 change nothing.
        var copies = pcs.Hand.Cards.Count > 12 ? new Dictionary<(Type, int, int), int>() : null;
        foreach (var c in VirtualHand == null ? pcs.Hand.Cards : pcs.Hand.Cards.Append(VirtualHand))
        {
            if (tried.Contains(c)) continue;
            if (copies != null && c.Enchantment == null && c.Affliction == null)
            {
                var ck = (c.GetType(), c.CurrentUpgradeLevel, c.EnergyCost.GetResolved());
                copies[ck] = copies.GetValueOrDefault(ck) + 1;
                if (copies[ck] > 12) continue;
            }
            string? xf = gP != null ? XcRules.Foreign(c, player) : null;
            bool leiaC = leia || xf == "HasumiLeia", miriaC = miria || xf == "SaekiMiria";
            bool cocoLocked = false;
            if (cocoLive && live0 <= 0 && !tried.Contains(c) && CocoRules.LiveOnly.Contains(c.GetType().Name) && !c.CanPlay(out _, out _))
                cocoLocked = c.EnergyCost.GetResolved() < energy && pcs.Hand.Cards.Any(k => k != c && !tried.Contains(k) && CocoRules.LiveGiver(k) && k.CanPlay(out _, out _)
                    && CocoRules.GiverCost(k) + c.EnergyCost.GetResolved() <= energy);
            if (anan && this["anan_fix"] > 0 && c.GetType().Name == "WitchIslandExpedition") continue;
            if (!cocoLocked && !c.CanPlay(out _, out _))
            {
                if (!(ananKoto || anan && this["anan_unlock_e"] > 0) || !AnanLocked(c, pcs, koto, energy)) continue;
                locked.Add(c);
            }
            if (Var(c, "HpLoss") >= player.Creature.CurrentHp) continue;
            if (this["mp_sacrifice"] > 0 && PlayValue(c, player, combat, turn, Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block), out _) <= -1000) continue;
            if (this["mp_hold_suspicion"] > 0 && c.GetType().Name == "GuiltSuspicion") continue;
            if (this["suture_empty"] > 0 && c.GetType().Name == "EmergencySuture" && !pcs.AllCards.Any(k => k.Type == CardType.Status && k.Pile?.Type != PileType.Exhaust)) continue;
            // BorrowYourBody copies the target ally's Strength: nothing happens when no ally has any
            if (this["mp_noop_skip"] > 0 && c.GetType().Name == "BorrowYourBody"
                && !combat.PlayerCreatures.Any(a => a != player.Creature && a.IsAlive && (a.Powers.FirstOrDefault(pw => pw.GetType().Name == "StrengthPower")?.Amount ?? 0) > 0)) continue;
            // 給自己災厄（米莉亞 餵食殘骸）：我方回合結束時災厄 ≥ 生命即死亡，災厄不會消退 → 會致死就不打；接近時扣分
            if (this["self_doom"] > 0 && c.TargetType == TargetType.Self && Var(c, "DoomPower") is var sd && sd > 0)
            {
                int curDoom = player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "DoomPower")?.Amount ?? 0;
                if (curDoom + sd >= player.Creature.CurrentHp - Var(c, "HpLoss")) continue;
            }
            // Cards that put Doom on every player (Mago's Death: AllyDoom): a player dies at the end of the player turn when HP <= Doom.
            // Skip when the new Doom would reach any living player's HP after the damage they are about to take.
            if (this["doom_rule"] > 0 && Var(c, "AllyDoom") is var ad && ad > 0)
            {
                bool kills = false;
                foreach (var pc in combat.PlayerCreatures.Where(pc => pc.IsAlive))
                {
                    int doomNow = pc.Powers.FirstOrDefault(pw => pw.GetType().Name == "DoomPower")?.Amount ?? 0;
                    int unmetP = pc.Player != null ? Math.Max(0, IncomingDamage(pc.Player, combat) - pc.Block) : 0;
                    if (doomNow + ad >= pc.CurrentHp - unmetP - (pc == player.Creature ? Var(c, "HpLoss") : 0)) { kills = true; break; }
                }
                if (kills) continue;
            }
            // 給自己中毒（米莉亞 監獄餐等）：中毒在回合開始扣血（每次 −1），下回合的毒傷 + 本回合未擋傷害 ≥ 生命就不打
            if (this["self_poison"] > 0 && c.TargetType == TargetType.Self && Var(c, "PoisonPower") is var sp0 && sp0 > 0)
            {
                int curPoison = player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "PoisonPower")?.Amount ?? 0;
                int unmetNow = Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block);
                if (curPoison + sp0 + unmetNow >= player.Creature.CurrentHp) continue;
            }
            // 有重大代價的卡（drawback_rule）：升級減費後 bot 更常打出反而變差（升級差距為負）
            if (this["drawback_rule"] > 0)
            {
                var cn = c.GetType().Name;
                // 亞里莎 最終倒數：自傷 20，20 回合後勝利 → 只在預計還要打很久、且自傷後仍安全時打
                if (cn == "FinalCountdown")
                {
                    int unmetNow = Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block);
                    if (RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList()) < this["fc_turns"]
                        || player.Creature.CurrentHp - Var(c, "Damage") - unmetNow <= 25) continue;
                }
                // 瑪格 正義：消耗整張手牌 → 最後打（手上還有付得起的其他牌就先打那些）
                if (cn == "Justice")
                {
                    int left = pcs.Energy - Math.Max(0, c.EnergyCost.GetResolved());
                    if (pcs.Hand.Cards.Any(k => k != c && k.Type is not (CardType.Status or CardType.Curse) && k.CanPlay(out _, out _)
                                                && !k.EnergyCost.CostsX && k.EnergyCost.GetResolved() <= Math.Max(left, pcs.Energy))) continue;
                }
                // 安安 舊日支配者之書：移除牌組換成書頁 → 戰鬥快結束時不打
                if (cn == "BookOfGreatOldOnes" && !(anan && this["anan2_book"] > 0) && RemainingTurns(player, pcs, combat.Enemies.Where(e => e.IsAlive).ToList()) < this["book_turns"]) continue;
            }
            if (this["book_rule"] > 0)
            {
                // 理智（SanityPower）：每花 1 能量 −1，歸零即死亡 → 會讓理智歸零的牌不打
                int sanity = player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "SanityPower")?.Amount ?? 0;
                if (sanity > 0 && (c.EnergyCost.CostsX ? pcs.Energy : Math.Max(0, c.EnergyCost.GetResolved())) >= sanity) continue;
                // 舊日支配者之書：理智 = 言靈 X；言靈太少時書頁很快就會把理智用完
                if (c.GetType().Name == "BookOfGreatOldOnes" && KotodamaOf(player) < this["book_min_x"]) continue;
                // 依敵人剩餘血量：理智（= 言靈）× 書頁每能量傷害 要夠打完這場才打
                if (c.GetType().Name == "BookOfGreatOldOnes" && this["book_dpe"] > 0
                    && KotodamaOf(player) * this["book_dpe"] < enemies.Sum(e => e.CurrentHp + e.Block)) continue;
            }
            bool grantsReflect = this["reflect_rule"] > 0 && c.GetType().Name == "Objection"
                && !player.Creature.Powers.Any(pw => pw.GetType().Name == "PoweredReflectPower");
            // 轉移減益：沒有自身減益時打出無效

            bool luck = miriaC && mP["miria_luck"] > 0 && c.GetType().Name == "LuckTransfer";
            if (this["w_self_debuff"] > 0 && DebuffTransfer.Contains(c.GetType().Name) && selfDebuff <= 0 && !luck) continue;
            // TraumaSharing copies the target's debuffs to the other enemies: nothing to copy, or nobody to copy to
            if (miriaC && mP["miria_share"] > 0 && c.GetType().Name == "TraumaSharing"
                && (enemies.Count < 2 || !enemies.Any(e => e.Powers.Any(pw => pw.TypeForCurrentAmount == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff)))) continue;
            // 可可 PLAY蝦咪GAME：會解除 I want to play a game（每回合結束 +30 魔女化，達 150 後每回合開始被接管）。
            // 選了這張牌就是要疊魔女化 → 保留效果，只在本回合結束後會達到 150（下回合將被接管）時才打出解除
            if (this["coco_game_hold"] > 0 && c.GetType().Name == "PlayWhatGame"
                && player.Creature.Powers.Any(pw => pw.GetType().Name == "IWantToPlayAGamePower" && pw.Amount > 0)
                && majoka + 30 < 150) continue;
            bool x = c.EnergyCost.CostsX;
            int cost = x ? energy : Math.Max(0, c.EnergyCost.GetResolved());
            int hits = Hits(c);
            // X 費攻擊（電刑：X 次傷害）：段數 = 可用能量（沒有 Repeat／CalculatedHits 時）
            if (x && this["x_hits"] > 0 && c.Type == CardType.Attack && Var(c, "Repeat") <= 0 && !c.DynamicVars.ContainsKey("CalculatedHits"))
                hits = Math.Max(0, energy);
            if (miria && this["miria2_read"] > 0) hits = LeiaHits(c, player, hits);
            if (this["common_zero"] > 0 && hits <= 0 && HandHitCards.Contains(c.GetType().Name)) continue;
            double dmg = AttackDamage(c, includeExtra: true) * hits;
            if (c.GetType().Name == "EnergySword")
            {
                // The game resolves these as independent attacks. Keep the
                // combat-history count and per-hit values separate from the
                // generic multi-hit calculation.
                int powersPlayed = EnergySwordPowerHits(c);
                double strength = OwnerStrength(c);
                dmg = Var(c, "Damage") + strength
                    + (Var(c, "ExtraDamage") + strength) * powersPlayed;
            }
            bool l9true = leia && this["leia9_true"] > 0 && MajokaMul(majoka) >= this["leia9_true"];
            bool leiaSword = leiaC && c.Type == CardType.Attack && SwordCards.Contains(c.GetType().Name);
            double sword2 = 0;
            if (leiaC && c.Type == CardType.Attack && c.GetType().Name != "StarburstStream"
                && (lP["leia_hits"] > 0 || this["leia_true_dmg"] > 0 || this["leia_second_sword"] > 0 || l9true))
            {
                string an = c.GetType().Name;
                if (lP["leia_hits"] > 0) hits = LeiaHits(c, player, hits);
                // (base damage, count) of each hit group; EnergySword adds one small hit per Power played
                double b0 = c.DynamicVars.ContainsKey("CalculatedDamage") ? AttackDamage(c, includeExtra: true)
                    : BaseVar(c, "Damage") + (an == "EnergySword" ? 0 : Var(c, "ExtraDamage"));
                if (b0 <= 0) b0 = AttackDamage(c, includeExtra: true);
                var groups = new List<(double b, int n)> { (b0, hits) };
                if (an == "EnergySword") { hits = 1; groups = new() { (BaseVar(c, "Damage"), 1), (BaseVar(c, "ExtraDamage"), EnergySwordPowerHits(c)) }; }
                if (dmg > 0 || an == "StardustMirage")
                {
                    bool real = this["leia_true_dmg"] > 0 || l9true;
                    double st = !real && an == "EnergySword" ? OwnerStrength(c) : 0;
                    double total = 0;
                    foreach (var (b, cnt) in groups)
                    {
                        double h = real ? LeiaHit(c, player, b) : b + st;
                        total += h * cnt;
                        if (h > 0) sword2 += Math.Ceiling(h * 0.3) * cnt;
                    }
                    dmg = total;
                }
                if (l9true && leiaSword && this["leia_second_sword"] <= 0 && HasSecondSword(player.Creature)) dmg += sword2;
                if (leiaSword && this["leia_second_sword"] > 0 && (HasPw(player.Creature, "SecondSwordPower") || HasPw(player.Creature, "TreeBranchSecondSwordPower")))
                    dmg += this["leia_second_sword"] * sword2;
            }
            // 斷頭台：打完目標生命 < 門檻% 即處死 → 對低血敵人等同多 門檻%×最大生命 的傷害
            if (this["guillotine_rule"] > 0 && Var(c, "BeheadedThreshold") is var bt && bt > 0 && enemies.Count > 0)
            {
                if (this["guil_exact"] > 0)
                {
                    // exact: bonus only when the hit leaves some enemy alive below the threshold (it is then executed)
                    double best = 0;
                    foreach (var e in enemies)
                    {
                        double thr = bt + (e.Powers.Any(pw => pw.GetType().Name == "DeathSentencePower") ? 5 : 0);
                        double left = e.CurrentHp + e.Block - dmg;
                        if (left > 0 && left < thr / 100.0 * e.MaxHp) best = Math.Max(best, left);
                    }
                    dmg += this["guil_exact"] * best;
                }
                else dmg += bt / 100.0 * enemies.Select(e => e.MaxHp).DefaultIfEmpty(0).Min();
            }
            double block = CardBlock(c); block += RelicRules.ExtraBlock(c, player);
            if (leia && this["leia_true_blk"] > 0 && c.Type != CardType.Power)
            {
                double bb = c.DynamicVars.ContainsKey("CalculatedBlock") ? block : BaseVar(c, "Block") + RelicRules.ExtraBlock(c, player);
                // Comedian: +BonusBlock for each other hand card outside the normal rarities (parts, curses, statuses, tokens)
                if (c.GetType().Name == "Comedian")
                    bb = 8 + BaseVar(c, "BonusBlock") * pcs.Hand.Cards.Count(k => k != c && k.Rarity is not (CardRarity.Basic or CardRarity.Common
                        or CardRarity.Uncommon or CardRarity.Rare or CardRarity.Ancient));
                if (bb > 0) block = LeiaBlock(c, player, bb);
            }
            double other = this["w_quality"] * CardValues.Quality(c) * 0.5 + Features(c, enemies.Count) + CardValues.PlayBias(c);
            // calc_fix: playing a held turn-end self-damage status (Toxic) exhausts it -> saves that HP
            if (CalcFix && c.Type == CardType.Status && c.HasTurnEndInHandEffect && c.DynamicVars.TryGetValue("Damage", out var tdv))
                other += this["w_hp_taken"] * (double)tdv.BaseValue;
            // next_block: EscapeRoute gains its Block, removes it, and grants it next turn (BlockNextTurnPower) -> no block this turn
            if (this["next_block"] > 0 && c.GetType().Name == "EscapeRoute")
            {
                other += this["next_block"] * this["w_block"] * block / 10.0;
                block = 0;
            }
            // 自傷牌（self_damage）：Damage 是打自己（自刎歸天等），不是對敵傷害 → 不算輸出、扣血換算成負的格擋價值；會致死就不打
            if (this["self_damage"] > 0 && IsSelfDamage(c) && dmg > 0)
            {
                int unmetNow = Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block);
                if (this["common_suicide"] > 0 && !(nano && this["nano_suicide"] > 0) && IsExecution(c)) dmg *= 1 + PowerAmt(player.Creature, "WardenCommandPower");
                if (dmg + unmetNow >= player.Creature.CurrentHp) continue;
                other -= this["self_damage"] * this["w_block"] * dmg / 10.0;
                dmg = 0;
            }
            // 典獄長的號令（WardenCommandPower）：處刑牌每層多打出 1 次 → 傷害／格擋／效果 ×(1+層數)
            if (this["warden_rule"] > 0 && IsExecution(c) && player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "WardenCommandPower") is { } wp && wp.Amount > 0)
            {
                double m = 1 + wp.Amount;
                dmg *= m; block *= m; other += (m - 1) * Features(c, enemies.Count);
            }
            // 打出號令本身：本場剩餘（手牌＋抽牌堆＋棄牌堆）處刑牌越多越值得
            if (this["warden_rule"] > 0 && c.GetType().Name == "WardenCommand")
                other += this["warden_rule"] * pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Count(IsExecution);
            // 持家：本回合力量（HouseKeepingPower），不是永久力量 → 只算本回合手上付得起的其他攻擊段數
            if (this["maxhp_rule"] > 0 && c.GetType().Name == "BalancedNutrition")
                other += this["maxhp_rule"] * Var(c, "MaxHp") - (this["power_turns"] > 0 ? 0.5 : 0);
            if (this["temp_str_rule"] > 0 && c.GetType().Name == "HouseKeeping")
            {
                int leftE = energy - cost;
                int tempHits = pcs.Hand.Cards.Where(k => k != c && k.Type == CardType.Attack && !k.EnergyCost.CostsX
                    && k.EnergyCost.GetResolved() <= leftE && k.CanPlay(out _, out _)).Sum(k => Hits(k));
                other -= this["w_str"] * Var(c, "StrengthPower");
                other += this["temp_str_rule"] * this["w_damage"] * Var(c, "StrengthPower") * tempHits / 10.0;
            }
            // perm_stat: a non-power card's own Strength / Dexterity loss lasts the combat -> value it by the turns left and
            // the deck's attack hits / block cards per turn (flat w_str ignored the fight length; DexterityLoss fell into w_var_other as a gain)
            if (this["perm_stat"] > 0 && c.TargetType == TargetType.Self && c.Type != CardType.Power
                && c.GetType().Name is not ("HouseKeeping" or "ShowOff")   // temporary Strength / own power, valued elsewhere
                && (Var(c, "StrengthPower") > 0 || Var(c, "DexterityLoss") > 0))
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                var deckAll = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
                double nDeck = Math.Max(1, deckAll.Count), turnsLeft = Math.Max(0, remTurns.Value - 1) + 0.5;
                double hitsPerTurn = deckAll.Where(k => k.Type == CardType.Attack).Sum(k => Hits(k)) / nDeck * 5;
                double blockPerTurn = deckAll.Count(k => Var(k, "Block") > 0) / nDeck * 5;
                double s = Var(c, "StrengthPower"), dl = Var(c, "DexterityLoss");
                other -= this["w_str"] * s + this["w_var_other"] * dl;
                other += this["perm_stat"] * turnsLeft * (this["w_damage"] * s * hitsPerTurn - 0.5 * this["w_block"] * dl * blockPerTurn) / 10.0;
            }
            // 藥水選擇（Meruru）：重複 Repeat 次，三選一 輕效格擋（5）／輕效力量（本回合 2）／輕效止痛（回 2）
            if (this["potion_select"] > 0 && c.GetType().Name == "PotionSelect")
            {
                double rep = Math.Max(1, Var(c, "Repeat"));
                int unmetPs = Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block);
                int leftE = energy - cost;
                int psHits = pcs.Hand.Cards.Where(k => k != c && k.Type == CardType.Attack && !k.EnergyCost.CostsX
                    && k.EnergyCost.GetResolved() <= leftE && k.CanPlay(out _, out _)).Sum(k => Hits(k));
                double asBlock = this["w_block"] * Math.Min(unmetPs, 5 * rep) / 10.0;
                double asStr = this["w_damage"] * 2 * rep * psHits / 10.0;
                // ps_as_block (user F9: PotionSelect -> two lesser Block -> craft -> drink, so the Stalker's hits are blocked):
                // while hits get through, its lesser Block potions enter the plan as real block (drunk after the card by
                // potion_recheck), so incoming damage and per-hit penalties (Suck, ...) see them
                bool psEnd = this["ps_heal_end"] > 0 && MeruruOn(player) && FinishesWith(player, combat, energy - cost)
                             && player.Creature.MaxHp - player.Creature.CurrentHp >= 5;
                if (!psEnd && rep >= 2 && PsHealCat(player, combat, unmetPs)) psEnd = true;
                double catFlex = rep >= 2 && (!psEnd || StockWant(player, combat)) ? CatFlex(player, combat) : 0;
                if (catFlex > 0) other += catFlex;
                else if (!psEnd && this["ps_as_block"] > 0 && unmetPs > 0 && this["potion_recheck"] > 0)
                {
                    // ps_craft (user F9: PotionSelect -> Block pair -> 12, + a held Catalyst -> Greater Block 24 for the Strength-
                    // scaled hit): the pair is crafted on arrival, so it counts as the crafted potion, not 5+5
                    double psBlock = 5 * rep;
                    if (this["ps_craft"] > 0 && rep >= 2 && MeruruOn(player) && player.Relics.Any(r => r.GetType().Name == "PhotoOfTheGreatWitch"))
                        psBlock = player.Potions.Any(p => p.GetType().Name == "Catalyst") && unmetPs > 12 ? 24 : 12;
                    block += this["ps_as_block"] * psBlock;
                }
                // ps_store (F6 trace: a Buff turn spent on Defends, then 27 damage with no potion): on a turn without hits,
                // the lesser potions are stored for the next attack (two lessers craft into one, so one slot holds a pair)
                // ps_heal_end (user F3 T4: last turn of a hallway fight -> PotionSelect heals -> PainKiller, + Catalyst -> Greater
                // PainKiller 12): when the energy left after it still kills every enemy, its potions are a heal for free
                else if (psEnd)
                {
                    double healAmt = Math.Min(player.Creature.MaxHp - player.Creature.CurrentHp,
                                              player.Potions.Any(p => p.GetType().Name == "Catalyst") ? 12 : 5);
                    other += this["ps_heal_end"] * this["w_block"] * healAmt / 10.0;
                }
                else if (this["ps_store"] > 0 && unmetPs == 0)
                {
                    int open = player.MaxPotionCount - player.Potions.Count();
                    double kept = Math.Min(rep, open <= 0 ? 0 : open + 1);
                    double storeBlk = 5 * kept;
                    if (this["meruru_store"] > 0 && kept >= 2)
                        storeBlk = player.Potions.Any(p => p.GetType().Name == "Catalyst") ? 20 : 12;
                    other += this["ps_store"] * this["w_block"] * storeBlk / 10.0;
                }
                else other += this["potion_select"] * Math.Max(asBlock, Math.Max(asStr, this["w_heal"] * 2 * rep));
                // ps_future (user 12/12-13: PotionSelect played ~3x per hallway fight, bot ~0.5x): potions not needed now are
                // kept for later fights, and every potion drunk rolls the Cauldron's Catalyst (20%+) -> heals / bigger blocks
                if (this["ps_future"] > 0 && MeruruOn(player) && player.HasOpenPotionSlots) other += this["ps_future"];
            }
            // 戀人（Mago）：之後打這名敵人的傷害 × 層數% 回血 → 估本回合手上攻擊傷害 × 剩餘回合（上限 4），不超過已損失生命
            if (this["lovers_rule"] > 0 && c.GetType().Name == "TheLovers")
            {
                double pct = (Var(c, "TheLoversPower") + (player.Deck.Cards.Any(k => k.GetType().Name == "TheDevil") ? Var(c, "DevilBonus") : 0)) / 100.0;
                double perTurn = pcs.Hand.Cards.Where(k => k != c && k.Type == CardType.Attack).Sum(k => AttackDamage(k) * Hits(k));
                double turnsL = Math.Min(4, RemainingTurns(player, pcs, enemies));
                double heal = Math.Min(player.Creature.MaxHp - player.Creature.CurrentHp + 10, pct * perTurn * turnsL);
                other += this["lovers_rule"] * this["w_heal"] * heal;
            }
            // 幻覺魔法（Nanoka）：把抽牌堆＋棄牌堆中最好的牌（最多 N 張，隨魔女化增加）放到抽牌堆頂 → 下回合抽到好牌
            if (this["hallu_rule"] > 0 && c.GetType().Name == "HallucinationMagic")
            {
                var poolH = pcs.DrawPile.Cards.Concat(pcs.DiscardPile.Cards).Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
                int kH = (int)Math.Min(5, Math.Min(Var(c, "SelectableCardsVar"), poolH.Count));
                if (kH > 0 && pcs.DrawPile.Cards.Count > 0)
                {
                    double topQ = poolH.Select(CardValues.Quality).OrderByDescending(q => q).Take(kH).Average();
                    other += this["hallu_rule"] * DrawWeight * kH * Math.Max(0, topQ - PileQuality(pcs));
                }
            }
            // 出風頭：只對隊友有益，自己受到的強化攻擊加倍 → 單人模式不打
            if (this["temp_str_rule"] > 0 && c.GetType().Name == "AttractAttention" && combat.Players.Count <= 1) continue;
            // reduce_save (Dissolve 12/13: spent on the first small single hit, or as filler with no attack coming): a one-shot
            // (Exhaust) temp Strength loss on enemies is held unless this turn's cut is at least reduce_save x its best cut on
            // one of the next few enemy turns (multi-hit attacks, big hits); never played when nothing attacks now
            if (this["reduce_save"] > 0 && c.Keywords.Contains(CardKeyword.Exhaust) && c.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies
                && Var(c, "StrengthLoss") + Var(c, "EnemyStrengthLoss") > 0)
            {
                double redNow = EnemyReduction(c, enemies, player);
                if (redNow <= 0 || redNow < this["reduce_save"] * FutureReductionBest(c, enemies, player, (int)this["reduce_save_turns"])) continue;
            }
            // 情境能力：沒有觸發來源時不打（牢底坐穿要嫌疑、流轉要切換架式的牌）
            if (this["power_ctx"] > 0)
            {
                var pile = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
                string cn2 = c.GetType().Name;
                if (cn2 == "LifeSentence" && !player.Creature.Powers.Any(pw => pw.GetType().Name == "SusPower" && pw.Amount > 0)
                    && !pile.Any(k => k.DynamicVars.ContainsKey("SusPower") || k.DynamicVars.ContainsKey("Sus"))) continue;
                if (cn2 == "Flux" && !pile.Any(k => StanceCards.Contains(k.GetType().Name))) continue;
            }
            // 節制（Mago）：戰鬥結束才給金幣，對戰鬥沒幫助 → 有未擋傷害時不打（能量留給格擋／攻擊）
            if (this["gold_ctx"] > 0 && c.GetType().Name == "Temperance"
                && IncomingDamage(player, combat) - player.Creature.Block > 0) continue;
            bool aoeFx = false;
            var rule = CharacterRules.PlayBonus(c, player);
            other += rule.other;
            other += GenValue(c, player);
            other += EncounterRules.PlayBonus(c, player, combat, this, hits);
            other += RelicRules.PlayBonus(c, player, combat, this, cost, handAtk);
            // 連動：卡牌發金光（遊戲標示加成條件成立，例如人偶搭檔已用過、魔女化 100）→ 趁現在打

            bool glow = false;
            try { glow = c.ShouldGlowGold; } catch { }
            if (glow) other += this["w_glow"];
            // 瑪格「世界」（保留）：抽牌堆空時打出即勝利 → 留到那時；條件成立時最優先
            if (c.GetType().Name == "TheWorld") other += glow ? 100 : -5;
            if (coco && this["coco_equip"] > 0 && CocoRules.Equip(c) != null)
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double tE = Math.Clamp(remTurns.Value - 0.5, 0, 6);
                if (CocoRules.CanComplete(c, player)) other += CocoRules.PlayBonus(c, player, this["w_equip_set"]) * Math.Clamp(tE / 3, 0.2, 1.5);
                other += this["coco_equip"] * CocoRules.Milestones(c, player, tE, (from, gain) => this["w_damage"] * enemies.Sum(e => (double)(e.CurrentHp + e.Block)) * (1 - MajokaMul(from) / MajokaMul(from + gain)) / 10.0);
            }
            else other += CocoRules.PlayBonus(c, player, this["w_equip_set"]);
            // 小牌組：抽到的牌要有能量才能打。打出後還剩能量（或抽牌堆有 0 費牌）時，每張抽牌額外加分，上限為可用能量張數
            if (c.GetType().Name != "SmoothMove" && this["w_draw_energy"] > 0 && (Var(c, "Cards") is var nd && nd > 0))
            {
                int left = energy - cost + (int)Var(c, "Energy");
                other += DrawFollowUp(pcs, nd, left);
            }
            if (this["w_self_debuff"] > 0 && DebuffTransfer.Contains(c.GetType().Name) && !luck)
                other += this["w_vuln"] * Math.Max(1, Var(c, "Multiplier")) * selfDebuff;
            // Hanna 人偶先後：手上另一張人偶以此人偶為前置條件且尚未發光 → 先打此人偶
            bool enabler = this["w_puppet_enabler"] > 0 && PuppetEnables(c, pcs.Hand.Cards);
            if (enabler) other += this["w_puppet_enabler"];
            // 未來連動（較少）：受益人偶還在抽牌堆／棄牌堆 → 小加分；當下價值（例如安安的減傷換算格擋）照常另計

            else if (this["w_puppet_future"] > 0 && PuppetEnables(c, pcs.DrawPile.Cards.Concat(pcs.DiscardPile.Cards)))
                other += this["w_puppet_future"];
            if (block <= 0) block = rule.block;
            if (dmg <= 0) dmg = rule.dmg;
            bool shard = miriaC && mP["miria_shard"] > 0 && c.GetType().Name == "MindShard";
            if (shard) dmg = mP["miria_shard"] + (c.IsUpgraded ? this["miria_shard_upg"] : 0);
            bool slam = miriaC && mP["miria_slam"] > 0 && MiriaCard(c, "BodySlam");
            if (miria && this["miria_doom_cost"] > 0 && c.TargetType == TargetType.Self && Var(c, "DoomPower") is var ds && ds > 0)
            {
                other += (debuffPayoff ? -this["w_self_debuff_payoff"] : this["w_self_debuff"]) * ds;   // take back the flat value from Features
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double hit = enemies.Sum(e => (ThreatOf(e, player) + (double)NextThreat(e, player)) / 2);
                double hpLater = player.Creature.CurrentHp - 0.35 * hit * Math.Min(6, remTurns.Value);
                double margin = hpLater - PowerAmt(player.Creature, "DoomPower") - ds, mm = this["miria_doom_margin"];
                other -= this["miria_doom_cost"] * Math.Clamp((mm - margin) / mm, 0, 1.5);
            }
            if (lawBlock > 0) block += lawBlock * SelfPowerStacks(c);
            // Makeup: its Plating blocks this turn already, its Unlucky hits the same block
            if (miria && this["miria_endturn"] > 0 && c.TargetType == TargetType.Self && Var(c, "PlatingPower") + Var(c, "UnluckyPower") > 0)
                block += this["miria_endturn"] * Math.Max(0, Var(c, "PlatingPower") - Var(c, "UnluckyPower"));
            // dog_rule (Hiro): the summoned Ema dog's HP is the damage of DogBite (x Repeat) / DogRush / the EmaDogAttack power
            // (each turn), and it takes the unblocked powered hits meant for Hiro. Summon = dog HP that lasts the fight: worth
            // damage later while the deck has dog cards (or the dog already attacks each turn), else only a small shield value.
            if (this["dog_rule"] > 0)
            {
                double dogHp = DogHp(pcs);
                double summon = Var(c, "Summon");
                if (c.GetType().Name == "Accomplice") summon *= PowerAmt(player.Creature, "SusPower");
                string dn = c.GetType().Name;
                if (dn == "EmaDogBite") dmg = dogHp * Hits(c);
                else if (dn == "EmaDogRush") dmg = dogHp + summon;
                else if (dn == "EmaDogAttack" && dogHp > 0 && !DogAttacking(pcs))
                    other += this["w_damage"] * dogHp * Math.Min(4, RemainingTurns(player, pcs, enemies)) / 10.0;
                if (summon > 0)
                {
                    bool ammo = DogAttacking(pcs) || pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k != c && IsDogCard(k));
                    if (ammo || this["dog_noammo"] > 0) other += this["dog_rule"] * this["w_damage"] * summon * (ammo ? 1.0 : 0.3) / 10.0;
                }
            }
            if (hiroDog)
            {
                double dogHp = DogHp(pcs), summon = Var(c, "Summon");
                string dn = c.GetType().Name;
                if (dn == "EmaDogBite") dmg = dogHp * Hits(c);
                else if (dn == "EmaDogRush") dmg = dogHp + summon;
                else if (dn == "EmaDogAttack" && dogHp > 0 && !DogAttacking(pcs))
                {
                    remTurns ??= RemainingTurns(player, pcs, enemies);
                    other += this["w_damage"] * dogHp * Math.Min(4, remTurns.Value) / 10.0;
                }
            }
            // 無實體（瑪格「隱者」等）：本回合每次受傷變 1 → 換算成擋下本回合來襲傷害的格擋（已無實體則不重複）
            if (this["intangible_block"] > 0 && c.TargetType == TargetType.Self && Var(c, "IntangiblePower") > 0
                && !player.Creature.Powers.Any(pw => pw.GetType().Name == "IntangiblePower"))
                block += this["intangible_block"] * Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block);
            // 奈葉香 精準（AccuratePower）：下一次槍擊（GunBase 攻擊）傷害 ×(1+層數/100)，用後消耗（已有精準則不疊加估值）
            if (c.GetType().Name != "NanokaExtremeDash" && this["accurate_rule"] > 0 && Var(c, "AccuratePower") is var acc && acc > 0
                && !player.Creature.Powers.Any(pw => pw.GetType().Name == "AccuratePower"))
            {
                static bool Gun(CardModel k) => k.Type == CardType.Attack && IsGun(k);
                var gunsHand = pcs.Hand.Cards.Where(k => k != c && Gun(k)).ToList();
                double gd = gunsHand.Count > 0 ? gunsHand.Max(k => Var(k, "Damage") * Hits(k))
                    : 0.3 * pcs.DrawPile.Cards.Concat(pcs.DiscardPile.Cards).Where(Gun).Select(k => Var(k, "Damage") * Hits(k)).DefaultIfEmpty(0).Average();
                dmg += acc / 100.0 * gd;
            }
            if (JigaiAware && Var(c, "JigaiPower") is var jg && jg > 0 && dmg <= 0) dmg = jg;   // 敵方回合開始的無法格擋傷害
            // 安安 寫字板：每花 1 言靈得 N 格擋（遺物 Block 變數）→ 言靈花費的牌附帶隱藏格擋
            if (this["kotodama_block"] > 0 && Var(c, "KotodamaCost") is var kc && kc > 0
                && player.Relics.FirstOrDefault(r => r.GetType().Name == "Clipboard") is { } clip
                && clip.DynamicVars.TryGetValue("Block", out var cb))
                block += this["kotodama_block"] * kc * (double)cb.BaseValue;
            if (grantsReflect)
                other += this["w_damage"] * Math.Min(IncomingDamage(player, combat), player.Creature.Block + block) / 10.0;
            DashPlan dashPlan = default;
            bool modeled = ModeledEffect(c.GetType().Name);
            if (modeled)
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                other += EngineValue(c, player, pcs, remTurns.Value, enemies, out dashPlan);
                if (leiaC) LeiaEngine();
                if (x && this["x_per_energy"] <= 0) other += dashPlan.Score(energy);
            }
            else if (CardEffects.Get(c) is { } fx)
            {
                // 變數讀不到的效果改用實測平均

                if (dmg <= 0 && fx.dmg > 0) { dmg = fx.dmg; if (fx.hits > 1.3) { aoeFx = true; dmg = fx.dmg / fx.hits; } }
                if (block <= 0 && !(anan && this["anan_fix"] > 0 && VarRaw(c, "Block") > 0)) block = fx.block;
                if (Var(c, "Cards") <= 0 && !(SwordCards.Contains(c.GetType().Name) && HasPw(player.Creature, "SmoothMovePower")))
                    other += DrawWeight * fx.draw;
                if (Var(c, "Energy") <= 0) other += this["w_energy"] * fx.energy;
                if (Var(c, "HpLoss") <= 0) other += this["w_hploss"] * fx.hpLoss;
                if (fx.dmg + fx.block + fx.draw + fx.energy < 0.5 && dmg <= 0 && block <= 0) other += DelayedBonus;
            }
            // Leia: replace the engine value where the card's effect can be put in the set as real damage / prevention
            void LeiaEngine()
            {
                string ln = c.GetType().Name;
                double future = Math.Clamp(remTurns!.Value - 1, 0, 4), unit = this["w_damage"] / 10;
                bool real = this["leia_true_dmg"] > 0;
                if (lP["leia_hits"] > 0)
                {
                    // the same damage is already in the set's damage pool
                    if (ln == "EnergySword") other -= unit * (Var(c, "Damage") + OwnerStrength(c) + (Var(c, "ExtraDamage") + OwnerStrength(c)) * EnergySwordPowerHits(c));
                    // Linear keeps its extra value: it stands for the generated sword technique (cost -1)
                    if (ln == "StardustMirage")
                    {
                        var dp = pcs.DrawPile.Cards;
                        double tech = dp.Count == 0 ? 0 : Math.Min(5, dp.Count) * dp.Count(k => SwordCards.Contains(k.GetType().Name)) / (double)dp.Count;
                        other -= unit * (Var(c, "Damage") + OwnerStrength(c)) * 3 * tech;
                    }
                }
                if (this["leia_forge"] > 0 && ln == "FastForge")
                {
                    other -= unit * 50;
                    dmg = SpearHit(c, player, HasPw(player.Creature, "PortableFletchingStationPower"), real);
                }
                if (lP["leia_gate"] > 0 && ln == "GateOfBabylon")
                {
                    var spears = pcs.ExhaustPile.Cards.Where(k => k.GetType().Name == "SimpleSpear").ToList();
                    other -= EngineValue(c, player, pcs, remTurns.Value, enemies, out _);
                    dmg = spears.Sum(k => SpearHit(c, player, k.IsUpgraded || c.IsUpgraded, real));
                    // the free ForgeSpear is worth a spear if its parts are still drawn; the card waits (Retain) for a first spear only
                    // when something else makes one, else its own ForgeSpear is what starts the engine
                    var allG = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
                    bool wait = spears.Count == 0 && !pcs.Hand.Cards.Any(k => k.GetType().Name == "SimpleSpear")
                        && allG.Any(k => k.GetType().Name is "SimpleSpear" or "FastForge" or "ForgeSpear" or "Projection" or "AdvancedProjection" || SpearPartIndex(k) >= 0);
                    double seenG = Math.Clamp(5 * Math.Min(10, remTurns.Value - 1) / (pcs.DrawPile.Cards.Count + 3), 0, 1);
                    other += unit * 50 * Math.Pow(seenG, 2) - (wait ? 2 * lP["leia_gate"] : 0);
                }
                if (this["leia_spear"] > 0 && ln is "ForgeSpear" or "Projection" or "AdvancedProjection" or "PortableFletchingStation" or "SpearMastery")
                {
                    other -= EngineValue(c, player, pcs, remTurns.Value, enemies, out _);
                    double T = Math.Min(10, remTurns.Value - 1);
                    var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
                    double reach = Math.Clamp(5 * T / Math.Max(1, all.Count), 0, 1);
                    int station = PowerAmt(player.Creature, "PortableFletchingStationPower");
                    double spear = station > 0 ? 75 * (1 + 0.5 * station) : 50;
                    // the parts land at random places of the draw pile: all three drawn within T turns of 5 cards
                    double lag = ln == "Projection" ? 1.5 : 0;
                    double seen = Math.Clamp(5 * Math.Max(0, T - lag) / (pcs.DrawPile.Cards.Count + 3), 0, 1);
                    double done = Math.Pow(seen, PowerAmt(player.Creature, "SmartSpearPower") > 0 ? 1.5 : 3);
                    double spend = this["w_energy"] * cost / (1 + future);
                    if (ln is "ForgeSpear" or "Projection" or "AdvancedProjection")
                    {
                        double forge = unit * spear * done - 0.3 * 3 * Math.Min(1, seen * 1.5);
                        if (ln != "ForgeSpear" && PowerAmt(player.Creature, "SpearMasteryPower") == 0) forge -= 0.4;   // the ForgeSpear still costs 1
                        if (PowerAmt(player.Creature, "SpearMasteryPower") > 0 && ln == "ForgeSpear") forge += DrawWeight + 0.4;
                        other += this["leia_spear"] * forge - spend;
                    }
                    else
                    {
                        // spears still to come: FastForge makes one at once, forges need their parts drawn
                        double fast = all.Count(k => k.GetType().Name == "FastForge");
                        double slow = all.Count(k => k.GetType().Name is "ForgeSpear" or "Projection" or "AdvancedProjection")
                            + (all.Any(k => SpearPartIndex(k) >= 0) ? 1 : 0) + PowerAmt(player.Creature, "UnlimitedSpearWorkPower") * T * 0.5;
                        if (ln == "PortableFletchingStation") other += unit * (25 + 0.5 * 75) * (fast * reach + slow * reach * 0.6) - spend;
                        else other += (this["w_energy"] + 0.4) * slow * reach - spend;
                    }
                }
                if (lP["leia_ufo"] > 0 && ln == "LookUfo") other -= EngineValue(c, player, pcs, remTurns.Value, enemies, out _);
                if (this["leia_stance"] > 0 && ln == "DefensiveStance")
                {
                    other -= EngineValue(c, player, pcs, remTurns.Value, enemies, out _);
                    var allS = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
                    double perTurn = Math.Min(3, 5.0 * allS.Count(k => SwordCards.Contains(k.GetType().Name)) / Math.Max(1, allS.Count));
                    double hit = enemies.Sum(e => Math.Max(ThreatOf(e, player), (double)NextThreat(e, player)));
                    other += this["leia_stance"] * this["w_hp_taken"] * Math.Max(hit, 12) * (1 - Math.Pow(0.8, perTurn)) * future;
                }
            }
            if (VarDiag != null && c.CanPlay(out _, out _))
                lock (VarDiag)
                {
                    string dk = (CardValues.Character ?? "?") + "|" + c.GetType().Name;
                    VarDiag.TryGetValue(dk, out var dv);
                    VarDiag[dk] = (dv.n + 1, dv.d + dmg, dv.b + block, dv.dr + Var(c, "Cards"), dv.en + Var(c, "Energy"));
                }
            else
            {
                if (CardEffects.Learning) other += CardEffects.ExploreBonus;
                if (dmg <= 0 && block <= 0) other += DelayedBonus;
            }
            // Noah: PaletteGap value from the best gap's expected Zuma chain; Zuma itself when not yet active
            if (this["zuma_gap"] > 0 && c.GetType().Name == "PaletteGap")
                other += this["w_zuma"] * 0.3 * NoahRules.BestGap(player, Math.Max(1, (int)Var(c, "Repeat"))).value;
            if (this["zuma_gap"] > 0 && c.GetType().Name == "Zuma" && !NoahRules.HasZuma(player)) other += this["w_zuma"] * 1.5;
            other += this["noah_conflict"] * NoahRules.PlayConflict(c, player);
            if (this["spaceout_evoke"] > 0) other -= this["spaceout_evoke"] * NoahRules.SpaceOutEvokeLoss(c, player);
            // 嫌疑（SusPower）：超過 10 層（櫻羽艾瑪? 存活時 20 層）後每回合塞一張不能打的 Bad End，回合結束在手上受 5 傷害。
            // 越過門檻的那張牌承擔之後數回合的傷害；門檻下每層小代價（越接近門檻越貴）
            if (this["sus_rule"] > 0 && Var(c, "SusPower") + Var(c, "Sus") is var sg && sg > 0)
            {
                int sus = player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "SusPower")?.Amount ?? 0;
                int th = player.PlayerCombatState!.Pets.Any(pt => pt.IsAlive && pt.Monster?.GetType().Name.Contains("Ema") == true) ? 20 : 10;
                double susCost = 0.05 * sg * (1 + sus / (double)th);
                if (sus <= th && sus + sg > th) susCost += this["w_hp_taken"] * 5 * Math.Max(1, 4 - 0.5 * (turn - 1));
                other -= this["sus_rule"] * susCost;
            }
            if (CommonAlibi && c.GetType().Name == "Alibi" && PowerAmt(player.Creature, "SusPower") is var sus0 && sus0 > 0)
            {
                int th0 = player.PlayerCombatState!.Pets.Any(pt => pt.IsAlive && pt.Monster?.GetType().Name.Contains("Ema") == true) ? 20 : 10;
                other += this["sus_rule"] * 0.05 * 2 * (1 + sus0 / (double)th0);
                if (sus0 > th0 && sus0 - 2 <= th0) other += this["sus_rule"] * this["w_hp_taken"] * 5 * 2;   // no BadEnd next turns
            }
            // 給予技能按鈕的能力牌：之後每隔數回合可免費發動技能，前期打出價值高（後期回合少，隨回合遞減）
            if (this["use_skills"] > 0 && CharacterSkills.GrantsNewSkill(c, player))
                other += this["w_skill_card"] * Math.Max(0.3, 1 - 0.1 * (turn - 1));
            if (!modeled && c.Type == CardType.Power)
            {
                if (this["power_turns"] > 0)
                {
                    // 依預計剩餘回合：剩 1 回合 ≈ 0，剩 4 回合以上 = 1，長戰最多 1.5
                    remTurns ??= RemainingTurns(player, pcs, enemies);
                    other += this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5);
                }
                else other += this["w_power"] * Math.Max(0, 1 - this["power_decay"] * (turn - 1));
                // energy_power: powers that give energy every turn (sensitivity 12/14: +1 energy/turn is the strongest lever
                // for weak characters) are worth k per energy per remaining turn on top of the generic power value
                if (this["energy_power"] > 0 && EnergyPerTurnPowers.TryGetValue(c.GetType().Name, out double ept))
                {
                    remTurns ??= RemainingTurns(player, pcs, enemies);
                    other += this["energy_power"] * ept * Math.Max(0, remTurns.Value - 1);
                }
            }
            // Alisa Blazing: each stack retaliates (Burn, Final Countdown, Blast) on every Fireball Swarm absorption;
            // expected absorptions = current swarm stacks + swarm likely gained over the remaining turns
            if (this["w_blazing"] > 0 && Var(c, "BlazingPower") is var blz && blz > 0)
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double swarmNow = player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "FireballSwarmPower")?.Amount ?? 0;
                double absorbs = Math.Min(swarmNow + 0.5 * Math.Max(0, remTurns.Value - 1), 6);
                other += this["w_blazing"] * blz * absorbs;
            }
            double mk = MajokaGain(c);
            double cocoLg = 0;
            if (coco)
            {
                string cn3 = c.GetType().Name;
                double foes = enemies.Sum(e => (double)(e.CurrentHp + e.Block));
                double rem3 = remTurns ??= RemainingTurns(player, pcs, enemies);
                if (this["coco_majoka"] > 0 && mk > 0)
                {
                    other -= this["w_majoka"] * mk;
                    other += this["coco_majoka"] * this["w_damage"] * foes * (1 - MajokaMul(majoka) / MajokaMul(majoka + mk)) / 10.0;
                }
                cocoLg = cn3 == "InfiniteMirror" ? live0 : Var(c, "LiveStreamModePower");
                if (this["coco_live_val"] > 0 && cocoLg > 0)
                {
                    if (cn3 != "InfiniteMirror") other -= this["w_livestream"] * cocoLg;
                    int tl = (int)Math.Clamp(Math.Ceiling(rem3), 1, 8);
                    other += this["coco_live_val"] * this["w_damage"] * CocoRules.LiveDamage(live0, cocoLg, tl) / 10.0;
                    if (CocoRules.RelicLevel(player) >= 4)
                        other += this["coco_live_val"] * this["w_energy"] * Math.Max(0, Math.Min(tl - 1, live0 + cocoLg - 1) - Math.Min(tl - 1, Math.Max(0, live0 - 1)));
                }
                if (this["coco_hiding"] > 0 && Var(c, "HidingPower") is var hid && hid > 0)
                {
                    double tl = Math.Clamp(rem3 - 1, 0, 8);
                    other -= this["w_hiding"] * hid;
                    other += this["coco_hiding"] * hid * (0.6 * this["w_hp_taken"] * tl
                        + this["w_damage"] * foes * (1 - MajokaMul(majoka) / MajokaMul(majoka + tl / 2)) / 10.0);
                }
                if (this["coco_vars"] > 0)
                {
                    if (cn3 == "MysteriousCatShoes" && live0 <= 0)
                    {
                        if (!cocoLive || !pcs.Hand.Cards.Any(k => k != c && !tried.Contains(k) && CocoRules.LiveGiver(k) && k.CanPlay(out _, out _) && CocoRules.GiverCost(k) <= energy)) continue;
                        cocoLocked = true;
                    }
                    if (cn3 == "MysteriousCatPants" && !enemies.Any(e => HasPw(e, "FanPower"))) continue;
                }
                if (cn3 == "Clairvoyance" && this["coco_clair"] > 0)
                {
                    int st = Math.Min(10, majoka / 10);
                    if (st <= 0) continue;
                    double T = Math.Max(1, Math.Ceiling(rem3)), turns = Math.Min(st, Math.Min(8, T)), val = 0;
                    double perStr = this["w_damage"] * 2.0 * MajokaMul(majoka) / 10.0;
                    block = 0;
                    foreach (var e in enemies)
                    {
                        int atkNow = CocoRules.AttackIntents(e);
                        block += 5 * atkNow;
                        if (atkNow == 0) val += perStr * Math.Min(T, 5);
                        var fa = FutureAttacks(e, player, (int)turns);
                        // later turns: the enemy may be dead by then
                        for (int t = 1; t < (int)turns; t++)
                            val += Math.Max(0.3, 1 - t / (T + 1)) * (fa[t] > 0 ? 0.8 * this["w_hp_taken"] * Math.Min(5, fa[t]) : perStr * Math.Max(0, Math.Min(T, 6) - t));
                    }
                    double want = Math.Min(10, T);
                    if (st < want && pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k != c && MajokaGain(k) > 0))
                        val -= this["w_mahou_hold"] * (1 - st / want);
                    // the generic Mahou hold below is replaced by the one above
                    other = this["w_quality"] * CardValues.Quality(c) * 0.5 + this["coco_clair"] * val
                        + (majoka < 100 && pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k != c && MajokaGain(k) > 0) ? this["w_mahou_hold"] * (1 - majoka / 100.0) : 0);
                }
                if (cocoLive && live0 <= 0)
                {
                    double dS = 0, dB = 0;
                    if (cn3 is "FlameBait" or "PunkCatSkirt" or "PunkCatShoes" && c.DynamicVars.TryGetValue("CalculationBase", out var cb0) && c.DynamicVars.TryGetValue("ExtraDamage", out var xd0))
                        dS = Math.Max(0, ModAmount(c, "CalculatedDamage", (double)(cb0.BaseValue + xd0.BaseValue)) - dmg);
                    if (cn3 == "CybercatShoes" && c.DynamicVars.TryGetValue("CalculationBase", out var cb1))
                        dB = Math.Max(0, ModAmount(c, "CalculatedBlock", (double)cb1.BaseValue + 4) - block);
                    if (cocoLocked || dS > 0 || dB > 0) cocoDep[c] = new CocoRules.Dep(cocoLocked, dS, dB, 0);
                }
                if (cocoLive && cn3 == "PunkCatTop") cocoDep[c] = new CocoRules.Dep(false, 0, 0, ModAmount(c, "Damage", BaseVar(c, "Damage")));
            }
            if (hiro && this["hiro_majoka"] > 0 && mk > 0)
            {
                // the multiplier acts on every later hit: value = share of the enemy HP left that it saves, in damage
                double foes = enemies.Sum(e => (double)(e.CurrentHp + e.Block));
                other -= this["w_majoka"] * mk;
                other += this["hiro_majoka"] * this["w_damage"] * foes * (1 - MajokaMul(majoka) / MajokaMul(majoka + mk)) / 10.0;
            }
            if (hiro && this["hiro_mk_heal"] > 0 && mk > 0 && majoka < 100
                && (player.Creature.Powers.Any(pw => pw.GetType().Name == "DeathLoopPower") || c.GetType().Name != "DeathLoop"
                    && pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k.GetType().Name == "DeathLoop")))
                other += this["hiro_mk_heal"] * this["w_hp_taken"] * player.Creature.MaxHp * Math.Min(mk, 100 - majoka) / 100.0;
            // LifeSentence: the turn-end block of the later turns (this turn's part is in the set evaluation)
            if (hiro && this["hiro_life"] > 0)
            {
                double lsNow = PowerAmt(player.Creature, "LifeSentencePower"), lsAdd = Var(c, "LifeSentencePower");
                double sg0 = SusGain(c), susNow = PowerAmt(player.Creature, "SusPower");
                if (lsAdd > 0 || lsNow > 0 && sg0 > 0)
                {
                    remTurns ??= RemainingTurns(player, pcs, enemies);
                    double hit = Math.Max(8, enemies.Sum(e => (double)NextThreat(e, player)));
                    double before = Math.Min(hit, lsNow * susNow), after = Math.Min(hit, (lsNow + lsAdd) * (susNow + sg0));
                    other += this["hiro_life"] * this["w_hp_taken"] * (after - before) * Math.Min(6, Math.Max(0, remTurns.Value - 1));
                }
            }
            if (hiro && this["hiro2_lab"] > 0 && c.Type == CardType.Attack && HasPw(player.Creature, "LaboursOfHiroPower"))
            {
                double lm = 10 * (x ? energy : cost);
                other += this["hiro2_lab"] * this["w_majoka"] * lm; mk += lm;
            }
            if (majoka < 100 && majoka + mk >= 100) other += this["w_majoka_cross"];
            // mahou_chase (user's Meruru: Suicide picked to reach Majoka 100 -> GrandHeal joins the deck for good): while the
            // deck has no Mahou card yet, every Majoka step toward 100 in this fight is worth a share of that permanent card
            if (this["mahou_chase"] > 0 && mk > 0 && majoka < 100 && !HasMahou(player))
                other += this["mahou_chase"] * Math.Min(mk, 100 - majoka) / 100.0;
            // wv_chase: with WorldVanquisher in a pile, the fight is won at turn end once Majoka reaches its need (250 solo):
            // every Majoka step is a share of winning this fight outright
            if (this["wv_chase"] > 0 && mk > 0 && HasWv(pcs))
            {
                double need = WvNeed(pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).FirstOrDefault(k => k.GetType().Name == "WorldVanquisher"), player);
                if (majoka < need) other += this["wv_chase"] * Math.Min(mk, need - majoka) / need;
            }
            // 魔法卡（MajokaPower.mahouCardsMap）效果隨 min(魔女化/100, 1) 放大：層數不足且牌組還有魔女化來源時延後

            if (this["w_mahou_hold"] > 0 && majoka < 100 && MahouCards.Contains(c.GetType().Name)
                && !(lP["leia_gaze"] > 0 && c.GetType().Name == "GazeGuiding")   // valued by the damage it stops now
                && !(this["deathloop_rule"] > 0 && c.GetType().Name == "DeathLoop")   // its heal reads Majoka at death: play early, stack later
                && !(this["mahou_dynamic"] > 0 && c.GetType().Name is "MemorySharing" or "Brainwash")   // read Majoka every turn / live
                && pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k != c && MajokaGain(k) > 0))
                other -= this["w_mahou_hold"] * (1 - majoka / 100.0);
            // blood_rule (Noah): blood orbs are stored damage - each blood payoff (PiercingBlood, SuperNova, ...) evokes the highest
            // orb and adds its value. BloodDraw makes orbs (3 layers, +1 per turn), Ketsujin adds layers to every orb; the planner
            // saw neither (Ketsujin picked 70x, played 0/80). Value = damage they add to the payoffs still in the combat piles.
            if (this["blood_rule"] > 0 && c.GetType().Name is "BloodDraw" or "Ketsujin")
            {
                var pool = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
                int payoffs = pool.Count(k => BloodPayoffs.Contains(k.GetType().Name));
                var bloodOrbs = pcs.OrbQueue?.Orbs.Where(o => o.GetType().Name == "BloodOrb").ToList() ?? new();
                double perLayer = bloodOrbs.Count > 0 && bloodOrbs[0].GetType().GetProperty("Layers")?.GetValue(bloodOrbs[0]) is decimal ly && ly > 0
                    ? (double)bloodOrbs[0].PassiveVal / (double)ly : 1.0;
                double add = c.GetType().Name == "BloodDraw"
                    ? Math.Min(Var(c, "Repeat"), Math.Max(0, payoffs - bloodOrbs.Count)) * 5.0 * perLayer
                    : Math.Min(bloodOrbs.Count, payoffs) * Var(c, "BloodOrbPassive") * perLayer;
                other += this["blood_rule"] * this["w_damage"] * add / 10.0;
            }
            PlayValue(c, player, combat, turn, 0, out var tgt);
            if (this["mp_ally_block"] > 0 && c.TargetType == TargetType.AnyAlly && block > 0 && tgt != null && tgt != player.Creature
                && c.GetType().Name is not ("ScapeGoat" or "LeiaProtect"))
            {
                double need = Math.Max(0, IncomingDamage(tgt.Player!, combat) - tgt.Block);
                other += this["w_block"] * Math.Min(block, need) / 10.0 + this["w_block_excess"] * Math.Max(0, block - need) / 10.0;
                block = 0;
            }
            if (this["mp_ff_self"] > 0 && c.Type == CardType.Attack && dmg > 0 && enemies.Count > 0 && FfPerDamage(player.Creature) is var ffp && ffp > 0
                && combat.PlayerCreatures.Any(a => a != player.Creature && a.IsAlive))
            {   // our attack also hits a teammate: what their block does not stop is HP lost; never the blow that kills them, unless it ends the fight
                double full = HitHook == null ? 0 : c.TargetType == TargetType.AllEnemies ? enemies.Sum(e => HitHook(c, e)) : HitHook(c, tgt ?? enemies[0]);
                double hit = (full > 0 ? full : dmg * (c.TargetType == TargetType.AllEnemies ? enemies.Count : 1));
                var mates = combat.PlayerCreatures.Where(a => a != player.Creature && a.IsAlive && a.Player != null).ToList();
                double On(Creature a) => FfHitHook != null ? FfHitHook(player, a, hit) : hit * ffp / mates.Count;
                other -= this["mp_ff_self"] * this["w_block"] * mates.Sum(a => 0.4 * On(a) + 0.6 * Math.Max(0, On(a) - a.Block)) / 10.0;   // their block is needed against the enemies as well
                if (mates.Any(a => On(a) * mates.Count >= a.CurrentHp + a.Block) && !enemies.All(e => dmg >= e.CurrentHp + e.Block && (enemies.Count == 1 || c.TargetType == TargetType.AllEnemies)))
                    other -= 20 * this["mp_ff_self"];
            }
            // Alisa RestrictionRelease: exhausts the hand and adds 8 zero-cost Fireballs -> treat their total damage as a
            // single-target damage pool (the set planner spreads it and counts kills), minus the value of the exhausted hand
            if (this["gen_burst"] > 0 && c.GetType().Name == "RestrictionRelease" && dmg <= 0)
            {
                var fb = c.HoverTips.OfType<MegaCrit.Sts2.Core.HoverTips.CardHoverTip>().Select(t => t.Card).FirstOrDefault(k => k.GetType().Name == "Fireball");
                if (fb != null)
                {
                    double fbStr = player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "StrengthPower")?.Amount ?? 0;
                    dmg = 8 * Math.Max(0, Var(fb, "Damage") + fbStr);
                    other -= GenValue(c, player);
                    other -= this["gen_burst_hand"] * pcs.Hand.Cards.Where(k => k != c && k.Type is not (CardType.Status or CardType.Curse))
                        .Sum(k => Math.Max(0, CardValues.Quality(k)));
                }
            }
            // 人工製品（ArtifactPower）：抵消下一次負面狀態 → 對有人工製品的目標，易傷／虛弱／減力量／持續傷害只剩「拔掉一層」的小價值
            double artiShare = 0;
            if (this["artifact_rule"] > 0 && FxT(c) is TargetType.AnyEnemy or TargetType.AllEnemies)
            {
                var hitList = FxT(c) == TargetType.AllEnemies ? enemies : (tgt != null ? new List<Creature> { tgt } : enemies.Take(1).ToList());
                if (hitList.Count > 0) artiShare = hitList.Count(e => HasPw(e, "ArtifactPower")) / (double)hitList.Count;
                if (artiShare > 0)
                {
                    double debuffVal = this["w_vuln"] * Var(c, "VulnerablePower") + this["w_weak"] * Var(c, "WeakPower")
                                       + this["w_dot"] * (Var(c, "PoisonPower") + Var(c, "BurnPower"));
                    other -= artiShare * Math.Max(0, debuffVal - 0.3);
                }
            }
            double cut = 0; bool cutCard = false;
            if (leiaC && lP["leia_gaze"] > 0 && c.GetType().Name == "GazeGuiding" && enemies.Count > 0)
            {
                tgt = enemies.OrderByDescending(e => ThreatOf(e, player)).First();
                double pct = 0.5 + 0.5 * Math.Min(1, majoka / 100.0);
                // another Gaze already on it leaves less to cut: ThreatOf reads the current modifiers
                cut = pct * ThreatOf(tgt, player);
                other = 0;
                if (cut <= 0) continue;
            }
            if (leia && tgt != null && dmg > 0 && this["leia_true_dmg"] >= 2 && c.TargetType == TargetType.AnyEnemy)
                dmg *= Math.Max(1, TakeMul(tgt, player));   // Vulnerable / LookUfo already on it
            if (leia && this["leia_panic"] > 0 && c.GetType().Name == "PanicButton")
            {
                // No Block from cards next turn as well
                var allP = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
                double perTurnBlk = Math.Min(3, pcs.MaxEnergy) * allP.Where(k => Var(k, "Block") > 0).Select(k => Var(k, "Block")).DefaultIfEmpty(0).Average()
                    * Math.Min(1, 5.0 * allP.Count(k => Var(k, "Block") > 0) / Math.Max(1, allP.Count) / 3);
                double nextHit = enemies.Count == 0 ? 25 : enemies.Sum(e => (double)NextThreat(e, player));
                other -= this["leia_panic"] * this["w_hp_taken"] * Math.Min(perTurnBlk, nextHit);
            }
            // 對敵人的減傷（暫時減力量、虛弱）換算成本回合格擋：敵人這回合不攻擊時價值趨近 0，帶消耗的牌自然留到需要時
            if (this["w_reduce_block"] > 0 && FxT(c) is TargetType.AnyEnemy or TargetType.AllEnemies)
            {
                if (this["hiro2_weak"] > 0 && FxT(c) == TargetType.AnyEnemy && !anan) cutCard = true;   // Anan: own target choice
                else
                {
                    double red = EnemyReduction(c, enemies, player);
                    block += this["w_reduce_block"] * red * (1 - artiShare);
                }
            }
            // Weak on later enemy turns, by the enemy's move cycle (user 12/10: plan around known intents): -25% of the attacks it
            // makes during the turns the new stacks cover (this turn is in EnemyReduction) instead of a flat value per stack
            if (this["weak_cycle"] > 0 && Var(c, "WeakPower") is var wkv && wkv > 0 && c.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies)
            {
                var wl = c.TargetType == TargetType.AllEnemies ? enemies : (tgt != null ? new List<Creature> { tgt } : enemies.Take(1).ToList());
                double fut = 0;
                int wk = (int)wkv;
                foreach (var e in wl)
                {
                    int w0 = e.Powers.FirstOrDefault(pw => pw.GetType().Name == "WeakPower")?.Amount ?? 0;
                    var fa = FutureAttacks(e, player, w0 + wk);
                    for (int t = Math.Max(1, w0); t < w0 + wk; t++) fut += fa[t];
                }
                other += (1 - artiShare) * (this["weak_cycle"] * this["w_hp_taken"] * 0.25 * fut - this["w_weak"] * wk * wl.Count);
            }
            // Vulnerable on later turns, priced by the damage we can still deal (user 12/10): +50% of the expected per-turn attack
            // damage (team's in multiplayer) during the turns the new stacks cover, capped by the target's HP; replaces flat w_vuln
            if (this["vuln_cycle"] > 0 && Var(c, "VulnerablePower") is var vkv && vkv > 0 && c.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies
                && enemies.Count > 0)
            {
                var vl = c.TargetType == TargetType.AllEnemies ? enemies : (tgt != null ? new List<Creature> { tgt } : enemies.Take(1).ToList());
                int vk = (int)vkv;
                int mates = player.Creature.CombatState?.PlayerCreatures.Count(a => a != player.Creature && a.IsAlive) ?? 0;
                double perEnemy = PerTurnDamage(pcs) * (1 + mates) / enemies.Count;
                double extra = 0;
                foreach (var e in vl)
                {
                    int v0 = e.Powers.FirstOrDefault(pw => pw.GetType().Name == "VulnerablePower")?.Amount ?? 0;
                    int turns = v0 + vk - Math.Max(1, v0);
                    if (turns > 0) extra += 0.5 * Math.Min(perEnemy * turns, e.CurrentHp + e.Block);
                }
                other += (1 - artiShare) * (this["vuln_cycle"] * this["w_damage"] * extra / 10.0 - this["w_vuln"] * vk * vl.Count);
            }
            // 漂浮（FloatingPower）：受到的攻擊傷害 −20%，每層撐一個敵方回合。尚未漂浮 → 本回合威脅 ×20% 換算格擋；其餘層數算未來減傷
            if (this["w_float"] > 0 && Var(c, "FloatingPower") is var fl && fl > 0)
            {
                bool floating = player.Creature.Powers.Any(pw => pw.GetType().Name == "FloatingPower" && pw.Amount > 0);
                double thr = enemies.Sum(e => ThreatOf(e, player));
                if (!floating) block += this["w_float"] * 0.2 * thr;
                other += this["w_float"] * 0.2 * Math.Max(thr, 8) * this["w_hp_taken"] * (fl - (floating ? 0 : 1));
            }
            int prio = Var(c, "Cards") > 0 || Var(c, "Energy") > 0 ? 0 : c.Type == CardType.Power ? 1 : dmg == 0 && block == 0 ? 2 : dmg > 0 ? 3 : 4;
            if (c.GetType().Name is "EgoSearch" or "ExtremeDash" or "TheIdolOfTheStage") prio = 0;
            if (c.GetType().Name == "SmoothMove") prio = 1;
            if (enabler) prio = Math.Min(prio, 1);
            if (shard) prio = 1;            // see the offered card before planning the other attacks
            if (miria && this["miria_panic"] > 0 && c.GetType().Name == "PanicButton")
            {
                prio = 5;
                other -= this["miria_panic"] * this["w_hp_taken"] * Math.Min(12, enemies.Sum(e => (double)NextThreat(e, player)));
            }
            if (slam || luck) prio = 5;     // after the block cards / the self debuffs of this turn
            if (miria && this["miria_cinema"] > 0 && c.GetType().Name == "AbsoluteCinema") prio = -1;
            // hits counted from the hand (DeathPendulum: one hit per Skill in hand): play it before the Skills that feed it
            if (this["hand_hits_first"] > 0 && HandHitCards.Contains(c.GetType().Name) && hits > 0) prio = -1;
            // FutureOfPotions (common card): without Meruru in the run, 5% to take damage equal to current HP (Unpowered, so Block
            // stops it). Play it after the block cards, and charge 5% of a lost combat unless Block already covers the HP.
            if ((this["fop_risk"] > 0 || this["fop_order"] > 0) && c.GetType().Name == "FutureOfPotions"
                && !player.RunState.Players.Any(pl => pl.Character?.GetType().Name == "HikamiMeruru"))
            {
                prio = 5;
                if (player.Creature.Block + block < player.Creature.CurrentHp) other -= this["fop_risk"] * 0.05 * 100;
            }
            if (leiaC)
            {
                if (lP["leia_gate"] > 0 && c.GetType().Name == "GateOfBabylon") prio = 4;   // after the spears of this turn are in the Exhaust pile
                if (lP["leia_ufo"] > 0 && c.GetType().Name == "LookUfo") prio = 1;
                if (lP["leia_hits"] > 0 && c.GetType().Name == "GuardBreak" && tgt is { Block: > 0 }) prio = -1;   // strips the Block before the other attacks
            }
            bool aoe = c.TargetType == TargetType.AllEnemies || aoeFx;
            // 易傷：0 無、1 單體、2 全體（目標已有易傷則不計）；上易傷的牌先於其他攻擊打出
            int vuln = 0;
            if (this["vuln_rule"] > 0 && Var(c, "VulnerablePower") > 0 && FxT(c) is TargetType.AnyEnemy or TargetType.AllEnemies)
            {
                bool all = FxT(c) == TargetType.AllEnemies;
                bool already = all ? enemies.All(Vulnerable) : (tgt ?? enemies.FirstOrDefault()) is { } te && Vulnerable(te);
                if (!already && artiShare < 1 && !slam) { vuln = all ? 2 : 1; if (prio >= 2) prio = 2; }
            }
            // Leia 劍技連動：二刀（SecondSword／TreeBranchSecondSword）劍技攻擊再打一次 30%；
            // SmoothMove 打出劍技牌抽層數張；StrongSake 打出劍技牌下回合獲得層數能量
            if (c.Type != CardType.Power && SwordCards.Contains(c.GetType().Name))
            {
                int Pw(string n) => player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;
                if (this["sword_rule"] > 0 && c.Type == CardType.Attack && (Pw("SecondSwordPower") > 0 || Pw("TreeBranchSecondSwordPower") > 0)) dmg *= 1.3;
                if (Pw("SmoothMovePower") > 0 || Pw("StrongSakePower") > 0)
                {
                    remTurns ??= RemainingTurns(player, pcs, enemies);
                    other += SwordCycleValue(player, remTurns.Value, cost);
                }
            }
            if (othersBlocked && c.Type is CardType.Status or CardType.Curse) other += this["unlock_status"];
            // Ema 搜查時間：每打一張牌推進 1，滿了得到 Raw Tell Owk（開始審問）→ 搜查中每張牌額外加分（越接近完成越高）
            if (this["ema_search_play"] > 0 && player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "SearchTimePower") is { } sp
                && sp.DynamicVars.TryGetValue("RequiredCards", out var rq) && rq.IntValue > 0)
                other += this["ema_search_play"] * (0.5 + 0.5 * Math.Min(1.0, (sp.Amount + 1.0) / rq.IntValue));
            // 可打出且打出後消耗的狀態／詛咒牌（黏液）：品質 −1 會讓它永遠不被打出。改成正值：有剩餘能量就打掉，本場戰鬥不再抽到它
            if (this["status_clear"] > 0 && c.Type is CardType.Status or CardType.Curse && c.Keywords.Contains(CardKeyword.Exhaust))
                other += this["status_clear"] - this["w_quality"] * CardValues.Quality(c) * 0.5;
            // 小牌組：從手牌消耗 1 張的牌 → 本場戰鬥不再抽到最差的牌。價值 = w_thin ×（抽牌堆平均品質 − 手上最差牌品質）× 剩餘回合比例
            if (this["w_thin"] > 0 && ThinCards.Contains(c.GetType().Name))
            {
                var others = pcs.Hand.Cards.Where(k => k != c).ToList();
                if (others.Count > 0)
                {
                    double worst = others.Min(k => k.Type is CardType.Status or CardType.Curse ? -0.5 : CardValues.Quality(k));
                    double turnsLeft = Math.Min(4, RemainingTurns(player, pcs, enemies)) / 4.0;
                    other += this["w_thin"] * Math.Max(0, PileQuality(pcs) - worst) * turnsLeft;
                }
            }
            // 回合結束還在手上會受傷的牌（Beckon、Toxic、Burn、Bad End…）：打掉它＝避免那份傷害（不能打的照常跳過）
            if (this["hand_hazard"] > 0 && c.HasTurnEndInHandEffect)
            {
                double hurt = Var(c, "Damage") + Var(c, "HpLoss");
                if (hurt > 0) other += this["hand_hazard"] * this["w_hp_taken"] * hurt;
            }
            // 兌現手上狀態牌的牌：勤儉（每張 +2/+3 格擋並消耗）、壓縮 Compact（每張轉成燃料 Fuel）。
            // 卡面變數只寫基礎格擋，這裡補上「手上狀態牌數 × 每張收益」，以及清掉毒素／灼燒等回合結束傷害
            if (this["status_payoff"] > 0 && c.GetType().Name is "Thrifty" or "Compact")
            {
                var st = player.PlayerCombatState?.Hand.Cards.Where(k => k != c && k.Type == CardType.Status).ToList() ?? new();
                if (st.Count > 0)
                {
                    if (c.GetType().Name == "Thrifty") block += this["status_payoff"] * st.Count * (c.IsUpgraded ? 3 : 2);
                    else other += this["status_payoff"] * this["w_energy"] * 0.8 * st.Count;
                    double cleared = st.Where(k => k.HasTurnEndInHandEffect).Sum(k => Var(k, "Damage") + Var(k, "HpLoss"));
                    other += this["status_payoff"] * this["w_hp_taken"] * cleared;
                }
            }
            // 虛無（Ethereal）的好牌：本回合不打就消失 → 打出時補上它的未來價值
            if (this["ethereal_bonus"] > 0 && c.Type is not (CardType.Status or CardType.Curse) && c.Keywords.Contains(CardKeyword.Ethereal))
                other += this["ethereal_bonus"] * Math.Max(0, CardValues.Quality(c));
            // 難以殺死（HardToKill，外骨骼蟲）：每次受到的傷害最多 9 → 單發重擊打它不划算，多段攻擊划算
            if (this["damage_caps"] > 0 && dmg > 0 && hits > 0)
            {
                var hit = c.TargetType == TargetType.AllEnemies ? enemies.FirstOrDefault(e => HasPw(e, "HardToKillPower")) : tgt;
                if (hit != null && HasPw(hit, "HardToKillPower") && dmg / hits > 9) dmg = 9.0 * hits;
            }
            // X 費：效果依打出時剩餘能量計算。這裡換算成「每 1 點能量」的值，組合評估時再乘上剩餘能量（x_per_energy=0 為舊行為）
            if (x && this["x_per_energy"] > 0)
            {
                bool scaled = c.DynamicVars.ContainsKey("CalculatedHits") && hits >= Math.Max(1, energy) && energy > 1;
                double per = scaled ? 1.0 / Math.Max(1, energy) : 1.0;
                dmg *= per; block *= per;
            }
            // energy gain counts only when the rest of the chosen set needs it (energy_need=1): no flat bonus, budget grows instead
            double gain = 0;
            if (c.GetType().Name == "TheIdolOfTheStage")
            {
                int refund = c.IsUpgraded ? 3 : 2;
                if (this["energy_need"] > 0) gain = refund;
                else other += this["w_energy"] * refund;
            }
            // 下回合才給能量的牌（EnergyNextTurnPower）不能拿來付本回合的其他牌 → 保留原本的固定價值，不增加本回合預算
            bool nextTurnEnergy = this["next_energy"] > 0 && (NextTurnEnergyCards.Contains(c.GetType().Name) || CalcFix3 && c.GetType().Name is "TheFool" or "Relax" || ClVars && c.GetType().Name == "Outmaneuver");
            if (this["energy_need"] > 0 && !x && !nextTurnEnergy && Var(c, "Energy") is var eg && eg > 0) { gain = eg; other -= this["w_energy"] * eg; }
            // firewood_rule (user F3: the bot played AddFirewood over Strikes and took 7-11 turns on a 41 HP enemy): its worth is
            // only the Catalyst chance it adds (+Firepower% per potion used this fight, reset each fight), not its deck quality
            if (this["firewood_rule"] > 0 && c.GetType().Name == "AddFirewood"
                && player.Relics.FirstOrDefault(r => r.GetType().Name == "WitchesCauldron") is { } cauldron)
            {
                int fire = (int)(cauldron.GetType().GetProperty("Firepower")?.GetValue(cauldron) ?? 20);
                double potsAhead = player.Potions.Count(pt => pt.GetType().Name != "Catalyst")
                    + 2 * pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Count(k => k.GetType().Name == "PotionSelect" && k != c)
                    + 2 * player.Creature.Powers.Where(pw => pw.GetType().Name is "PotionFactoryPower" or "AutomatedPotionMixPower").Sum(pw => (double)pw.Amount);
                double cat = this["w_catalyst"];
                other = fire >= 100 ? cat : this["firewood_rule"] * Math.Min(1.0, Var(c, "Firepower") / 100.0) * potsAhead * cat;
                if (this["mer8_fire"] > 0 && fire < 100)
                    other = this["mer8_fire"] * 1.8 * Math.Min(100 - fire, Var(c, "Firepower")) / 100.0 * PotionsToCome(player, combat);
            }
            if (meruru && !MeruruRules.Adjust(this, c, player, combat, pcs, enemies, energy - cost, ref dmg, ref other, ref prio)) continue;
            if (this["coco_spire"] > 0 && c.GetType().Name == "SlayTheSpireIi")
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                other = this["coco_spire"] * SpireGain(c, player, combat, remTurns.Value); prio = -1;
            }
            if (this["enchant_play"] > 0 && c.Enchantment is { } ench)
            {
                int rp = 0; try { rp = isMago && this["mago2_replay"] > 0 ? 0 : c.GetEnchantedReplayCount(); } catch { }
                if (rp > 0 && c.Type != CardType.Power) { dmg *= 1 + rp; block *= 1 + rp; other += 0.5 * rp * Math.Max(0, other); }
                bool fresh = ench.Status == MegaCrit.Sts2.Core.Entities.Enchantments.EnchantmentStatus.Normal;
                switch (ench.GetType().Name)
                {
                    case "Adroit": block += ench.Amount; break;
                    case "Sown" when fresh: other += this["w_energy"] * ench.Amount; prio = Math.Min(prio, -1); break;
                    case "Inky": other += this["w_weak"] * (c.TargetType == TargetType.AllEnemies ? enemies.Count : 1); break;
                    case "Corrupted": other -= this["w_hp_taken"] * 2; if (player.Creature.CurrentHp <= 2) continue; break;
                }
            }
            if (isMago)
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double pwVal = c.Type != CardType.Power || modeled ? 0 : this["power_turns"] > 0
                    ? this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5) : this["w_power"] * Math.Max(0, 1 - this["power_decay"] * (turn - 1));
                if (!MagoAdjust(c, player, combat, pcs, enemies, remTurns.Value, pwVal, energy - cost, ref dmg, ref block, ref other, ref prio, ref tgt)) continue;
            }
            else if (xf == "HoshoMago")
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double pwVal = c.Type != CardType.Power || modeled ? 0 : this["power_turns"] > 0
                    ? this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5) : this["w_power"] * Math.Max(0, 1 - this["power_decay"] * (turn - 1));
                if (!gP![xf].MagoAdjust(c, player, combat, pcs, enemies, remTurns.Value, pwVal, energy - cost, ref dmg, ref block, ref other, ref prio, ref tgt)) continue;
            }
            if (anan)
            {
                string an = c.GetType().Name;
                if (ananKoto && KotoGain(c) > 0) prio = -1;
                if (ananKoto && an == "Urusai")
                {
                    // per Kotodama: one hit and the Clipboard block; the plan multiplies by what the set leaves
                    dmg = Var(c, "Damage"); block = clipBlock; prio = 5;
                }
                if (this["anan2_book"] > 0 && (an == "BookOfGreatOldOnes" || an.StartsWith("Page")))
                {
                    remTurns ??= RemainingTurns(player, pcs, enemies);
                    double Tb = Math.Clamp(remTurns.Value - 1, 0, 6);
                    if (an == "BookOfGreatOldOnes")
                    {
                        if (koto < this["anan2_book_x"] || remTurns.Value < this["anan2_book_t"]) continue;
                        dmg = 0; block = clipBlock; prio = 9; other = 12;
                    }
                    else if (an == "PageNyarlathotep") prio = Math.Min(prio, 0);
                    else if (an == "PageCthugha") other += this["w_damage"] * 2.5 * Math.Max(Tb, 3);
                    else if (an == "PageCthulhu")
                    {
                        if (HasPw(player.Creature, "CallOfCthulhuPower") && bookSeen.Contains(an)) continue;
                        other += HasPw(player.Creature, "CallOfCthulhuPower") ? 0
                            : this["w_hp_taken"] * 0.5 * Tb * Math.Max(0, enemies.Sum(e => (double)NextThreat(e, player)) - 15) + 0.3 * Tb;
                    }
                }
                if (this["anan_panic"] > 0 && an == "PanicButton")
                {
                    prio = 5;
                    other -= this["anan_panic"] * this["w_hp_taken"] * Math.Min(12, enemies.Sum(e => (double)NextThreat(e, player)));
                }
                if (this["anan_electro"] > 0 && an == "Electrocution") { aoe = false; tgt = null; }
                if (ananJigai && Var(c, "JigaiPower") is var jn && jn > 0)
                {
                    other -= JigaiAware ? 0 : this["w_var_other"] * jn;
                    double jb = double.NegativeInfinity;
                    foreach (var e in enemies)
                    {
                        if (HasPw(e, "ArtifactPower")) continue;
                        int th = ThreatOf(e, player);
                        int hs = e.Monster?.NextMove.Intents.OfType<AttackIntent>().Sum(i => i is MultiAttackIntent mi ? Math.Max(1, mi.Repeats) : 1) ?? 0;
                        double rd = Math.Min(th, jn * Math.Max(1, hs));
                        bool dies = e.CurrentHp <= jn + PowerAmt(e, "JigaiPower");
                        double sc = dies ? 100 + th : rd - 0.001 * e.CurrentHp;
                        if (sc > jb) { jb = sc; tgt = e; cut = rd; }
                    }
                    if (double.IsNegativeInfinity(jb)) { cut = 0; if (block <= 0) continue; }
                }
                if (this["anan_instigate"] > 0 && an == "Instigate")
                {
                    var pile = pcs.DrawPile.Cards.Count > 0 ? pcs.DrawPile.Cards : pcs.DiscardPile.Cards;
                    if (pile.Count > 0)
                    {
                        dmg = pile.Sum(k => k.Type != CardType.Attack ? 0 : AttackDamage(k) * (k.EnergyCost.CostsX ? 0 : Hits(k))) / pile.Count;
                        block += pile.Sum(k => CardBlock(k)) / pile.Count;
                    }
                    prio = Math.Min(prio, 0);
                }
            }
            if (alisa && !AlisaRules.Adjust(this, alCtx ??= AlisaRules.Make(this, player, enemies), c, player, enemies, turn, modeled, artiShare,
                remTurns ??= RemainingTurns(player, pcs, enemies), ref dmg, ref other, ref prio, ref tgt)) continue;
            if (xf == "ShitoAlisa" && !AlisaRules.Adjust(aP, alCtx ??= AlisaRules.Make(aP, player, enemies), c, player, enemies, turn, modeled, artiShare,
                remTurns ??= RemainingTurns(player, pcs, enemies), ref dmg, ref other, ref prio, ref tgt)) continue;
            if (strangleG && c.GetType().Name == "Strangle") prio = -1;
            if (xf == "SakurabaEma" && !emaOn && !EmaRules.GuestAdjust(gP![xf], c, player, enemies, ref dmg, ref other, ref prio)) continue;
            if (emaOn && !EmaRules.Adjust(this, c, player, combat, enemies, turn, energy, cost, hits, ref dmg, ref block, ref other, ref prio, ref aoe)) continue;
            if (coco)
            {
                string cn4 = c.GetType().Name;
                if (this["coco_seq"] > 0 && c.Type != CardType.Attack && MajokaGain(c) > 0) prio = Math.Min(prio, 1);
                if (cocoLive && CocoRules.LiveGiver(c)) prio = Math.Min(prio, 1);
                if (cocoLive && live0 <= 0 && cocoDep.TryGetValue(c, out var dp0) && dp0.Need) prio = Math.Max(prio, 2);
                if (this["coco_vars"] > 0 && cn4 == "MysteriousCatPants") gain = enemies.Count(e => HasPw(e, "FanPower"));
                if (this["coco_vars"] > 0 && cn4 == "CutieCatsShoes" && enemies.Count > 0)
                {
                    tgt = enemies.OrderByDescending(e => ThreatOf(e, player)).First();
                    cut = ThreatOf(tgt, player);
                    if (cut <= 0) continue;
                }
                // ForMyOshi puts an OnAir in the hand: with 1 more energy the set also has Live Stream mode
                if (cocoLive && cn4 == "ForMyOshi" && cost + 1 <= energy)
                {
                    prio = 1;
                    int tl = (int)Math.Clamp(Math.Ceiling(remTurns ?? 3), 1, 8);
                    double oa = this["coco_live_val"] > 0 ? this["coco_live_val"] * this["w_damage"] * CocoRules.LiveDamage(live0, 3, tl) / 10.0 : 3 * this["w_livestream"] + 0.2;
                    cands.Add(new Cand(c, cost + 1, x, dmg, 0, block, other + oa, tgt, prio, vuln, gain, dashPlan, cut, 3));
                }
            }
            if (sandOnMe) other -= this["sand_keep"] * EncounterRules.EscapesLost(c, pcs, enemies);
            if (leia) Leia9Adjust(c, player, pcs, enemies, majoka, energy, ref dmg, ref other, ref prio);
            double trigAoe = 0;
            if (burnAll && AlisaRules.PutsBurn(c) && !AlisaRules.Adjust(aP, alCtx, c, player, enemies, turn, modeled, artiShare,
                remTurns ??= RemainingTurns(player, pcs, enemies), ref dmg, ref other, ref prio, ref tgt)) continue;
            if (hanna && hP["hanna_true"] > 0 && HannaRules.IsPuppet(c))
                other += HannaRules.TrueLinks(hP, c, player, enemies, remTurns ??= RemainingTurns(player, pcs, enemies))
                    - (glow ? this["w_glow"] : 0) - (enabler ? this["w_puppet_enabler"]
                        : this["w_puppet_future"] > 0 && PuppetEnables(c, pcs.DrawPile.Cards.Concat(pcs.DiscardPile.Cards)) ? this["w_puppet_future"] : 0);
            if (hanna && hP["hanna_engine"] > 0) other += hP["hanna_engine"] * HannaRules.Engine(hP, c, player, enemies, remTurns ??= RemainingTurns(player, pcs, enemies));
            if (hanna && !HannaRules.Adjust(hP, c, player, enemies, handAtk, ref dmg, ref block, ref other, ref prio, ref aoe, ref trigAoe, ref vuln))
                continue;
            if (noah != null)
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                noah.Adjust(c, remTurns.Value, ref dmg, ref block, ref other, ref prio, ref gain);
            }
            double nAoe = 0;
            if (nano && !NanokaRules.Adjust(this, c, player, combat, pcs, enemies, energy - cost, ref dmg, ref nAoe, ref block, ref other, ref prio, ref tgt)) continue;
            if (xf == "KurobeNanoka" && !NanokaRules.Adjust(gP![xf], c, player, combat, pcs, enemies, energy - cost, ref dmg, ref nAoe, ref block, ref other, ref prio, ref tgt)) continue;
            if (sherry || xf == "TachibanaSherry")
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                if (!SherryRules.Adjust(xf == "TachibanaSherry" ? gP![xf] : this, c, player, enemies, energy, remTurns.Value, ref dmg, ref block, ref other, ref prio, ref tgt)) continue;
            }
            if (this["elec_rule"] > 0 && enemies.Count > 1 && c.GetType().Name == "Electrocution") dmg /= enemies.Count;
            if (clOn && !ColorlessRules.Adjust(this, c, player, pcs, enemies, energy, cost, remTurns ??= RemainingTurns(player, pcs, enemies), modeled, tried,
                ref dmg, ref block, ref other, ref prio, ref aoe, ref gain, ref cut, ref tgt)) continue;
            if (CommonPrepare && c.GetType().Name == "Prepare") prio = Math.Max(prio, 8);   // discards what is left of the hand
            if (this["common_panic"] > 0)
            {
                if (c.GetType().Name == "PanicButton" && !ownPanic)
                {
                    prio = 5;
                    other -= this["common_panic"] * this["w_hp_taken"] * Math.Min(12, enemies.Sum(e => (double)NextThreat(e, player)));
                }
                if (block > 0 && c.Type != CardType.Power && HasPw(player.Creature, "NoBlockPower") && c.DynamicVars.ContainsKey("Block")) block = 0;
            }
            if (this["common_wlm"] > 0 && !ownWlm && c.GetType().Name == "WitchLanguageMastery")
            {
                // every enemy loses the damage I am dealt, blocked or not (all enemies lose the whole sum)
                remTurns ??= RemainingTurns(player, pcs, enemies);
                int nW = (int)Math.Clamp(Math.Ceiling(remTurns.Value), 1, 6);
                double sumW = enemies.Sum(e => FutureAttacks(e, player, nW).Sum());
                other += this["common_wlm"] * this["w_damage"] * enemies.Sum(e => Math.Min(e.CurrentHp + e.Block, sumW)) / 10.0
                    - this["w_quality"] * CardValues.Quality(c) * 0.5 - CardValues.PlayBias(c) - this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5);
            }
            if (setBuff && c.Type == CardType.Skill && dmg <= 0 && MajokaGain(c) > 0) prio = Math.Min(prio, 1);
            if (this["common_fop"] > 0 && c.GetType().Name == "FutureOfPotions" && !(meruru && this["meruru_fop"] > 0))
                other += this["common_fop"] * this["w_hp_taken"] * 0.8 * Math.Min(player.Creature.MaxHp - player.Creature.CurrentHp, 0.2 * dmg);
            if (this["common_power"] > 0 && !cocoLocked && c.GetType().Name is "WardenCommand" or "Prison" or "Wall")
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double later = Math.Clamp(remTurns.Value - 1, 0, 8), gen = this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5), val;
                var allC = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
                if (c.GetType().Name == "WardenCommand")
                {
                    // each later turn: the Execution cards drawn are played twice, and one more (random, Ethereal) arrives, also played twice
                    int ex = allC.Count(IsExecution);
                    if (this["warden_rule"] > 0) other -= this["warden_rule"] * (ex + (IsExecution(c) ? 1 : 0));
                    val = later * (Math.Min(2, 5.0 * ex / Math.Max(1, allC.Count)) + 1.2);
                }
                else if (c.GetType().Name == "Prison")
                {
                    double per = Var(c, "PrisonPower"), foesHp = enemies.Sum(e => (double)(e.CurrentHp + e.Block));
                    other -= this["w_var_other"] * per;
                    val = foesHp * (1 - MajokaMul(majoka) / MajokaMul(majoka + per * later / 2)) / 10.0
                        + (majoka < 100 && majoka + per * later >= 100 && !HasMahou(player) ? this["w_majoka_cross"] : 0);
                }
                else if (HasPw(player.Creature, "WallPower")) val = -5;   // Single stack: a second copy does nothing
                else val = later * 0.4 * enemies.Sum(e => (ThreatOf(e, player) + (double)NextThreat(e, player)) / 2) / 10.0;
                other += this["common_power"] * val - gen;
            }
            if (miria && this["miria2_read"] > 0 && c.GetType().Name is "Ignite" or "SanFindsClue")
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                other += this["miria2_read"] * this["w_damage"] * 2 * MajokaMul(majoka) * Math.Clamp(remTurns.Value - 0.5, 0, 6) / 10.0;
            }
            if (miria && this["miria2_heal"] > 0 && c.TargetType == TargetType.Self && Var(c, "HealingPower") + Var(c, "PoisonPower") > 0)
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                int ticks = this["miria2_ramen"] > 0 && StallActive(combat) ? 8 : (int)Math.Clamp(Math.Round(remTurns.Value), 0, 8);
                double Ticks(double have, double add) => Enumerable.Range(0, ticks).Sum(t => Math.Max(0, have + add - t) - Math.Max(0, have - t));
                double hn = Var(c, "HealingPower"), pn = Var(c, "PoisonPower"), missing = player.Creature.MaxHp - player.Creature.CurrentHp;
                double heal = Math.Min(Ticks(PowerAmt(player.Creature, "HealingPower"), hn), missing + 4), hurt = Ticks(PowerAmt(player.Creature, "PoisonPower"), pn);
                other -= this["w_heal"] * hn - (debuffPayoff ? 0 : this["w_self_debuff"] * pn);
                other += this["miria2_heal"] * this["w_hp_taken"] * (heal - hurt);
                if (PowerAmt(player.Creature, "PoisonPower") + pn >= player.Creature.CurrentHp) continue;
            }
            if (miria && this["miria2_power"] != 0 && MiriaSetup(c, player, pcs, enemies, remTurns ??= RemainingTurns(player, pcs, enemies)) is { } su)
            {
                double gen = c.Type == CardType.Power ? this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5) : 0;
                other += this["miria2_power"] * (su - gen);
                if (c.GetType().Name == "MovieNoise" && pcs.Hand.Cards.Any(IsMovie)) prio = -1;   // the movies of this turn already hit
            }
            if (this["anan2_mk0"] > 0 && anan && c.Type == CardType.Skill && cost == 0 && MajokaGain(c) > 0) prio = Math.Min(prio, -1);
            if (anan && c.Type == CardType.Power && (this["anan2_power"] > 0 || this["anan2_extra"] > 0))
            {
                string an2 = c.GetType().Name;
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double T = Math.Clamp(remTurns.Value - 1, 0, 8), gen = modeled ? 0 : this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5), hp1 = this["w_hp_taken"];
                if (this["anan2_extra"] > 0 && an2 == "Brainwash")
                {
                    other += this["w_damage"] * PerTurnDamage(pcs) / 10.0 + hp1 * 6 - gen;
                    if (this["w_mahou_hold"] > 0 && majoka < 100 && this["mahou_dynamic"] <= 0
                        && pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(k => k != c && MajokaGain(k) > 0))
                        other += this["w_mahou_hold"] * (1 - majoka / 100.0);
                }
                else if (this["anan2_power"] > 0 && an2 is "Bocchan" or "MovableTypePrinting" or "Wagahaiwanekodearu" or "Kokoro")
                {
                    var allC = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
                    double seen = 5.0 / Math.Max(5, allC.Count), val;
                    if (an2 == "Kokoro")
                    {
                        // five free draw-1 cards with 20 Majoka each: the ones drawn raise all later damage
                        double drawn = 5 * Math.Clamp(5.0 * T / (pcs.DrawPile.Cards.Count + 5), 0, 1), foes = enemies.Sum(e => (double)(e.CurrentHp + e.Block));
                        val = HasPw(player.Creature, "KokoroPower") ? -5
                            : this["w_damage"] * 0.5 * foes * (1 - MajokaMul(majoka) / MajokaMul((int)(majoka + 20 * drawn))) / 10.0;
                    }
                    else if (an2 == "Wagahaiwanekodearu")
                        val = HasPw(player.Creature, "CatPower") ? -5
                            : 0.25 * hp1 * (enemies.Sum(e => (double)ThreatOf(e, player)) + T * enemies.Sum(e => (ThreatOf(e, player) + (double)NextThreat(e, player)) / 2));
                    else
                    {
                        // Kotodama per turn that the deck can spend beyond the Clipboard income: Clipboard block + the cards it pays for
                        double kn = an2 == "Bocchan" ? Var(c, "BocchanPower") : pcs.MaxEnergy / 3.0;
                        double sink = seen * allC.Sum(k => k.GetType().Name is "Urusai" ? 4 : k.GetType().Name is "Brainwash" ? 5 : KotoCost(k));
                        double use = Math.Min(kn, Math.Max(0.25 * kn, sink - AnanIncome(player)));
                        val = T * use * (hp1 * 0.6 * clipBlock + 0.3);
                    }
                    other += this["anan2_power"] * val - gen - this["w_var_other"] * Var(c, an2 == "Wagahaiwanekodearu" ? "CatPower" : an2 + "Power");
                }
            }
            if (this["hiro2_single"] > 0 && c.Type == CardType.Power && SinglePowerOf(c) is { } sgl
                && (HasPw(player.Creature, sgl) || sgl == "EmaDogAttackPower" && DogAttacking(pcs))) continue;
            if (hiro && this["hiro8_dl_hold"] > 0 && c.GetType().Name == "DeathLoop" && HasPw(player.Creature, "DeathLoopPower")) continue;
            if (hiro && this["hiro2_mk0"] > 0 && c.Type != CardType.Attack && c.Type != CardType.Power && !x && (cost == 0 || this["hiro2_mk0"] >= 2) && MajokaGain(c) > 0) prio = -1;
            if (hiro && this["hiro2_dl_late"] > 0 && c.GetType().Name == "DeathLoop")
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double hitAvg = enemies.Sum(e => (ThreatOf(e, player) + (double)NextThreat(e, player)) / 2);
                if (player.Creature.CurrentHp - 0.5 * hitAvg * remTurns.Value > this["hiro2_dl_safe"] * player.Creature.MaxHp) other -= this["hiro2_dl_late"];
            }
            if ((hiro ? this : xf == "NikaidoHiro" ? gP![xf] : null) is { } hc2 && hc2["hiro2_cards"] > 0)
            {
                double susNow = PowerAmt(player.Creature, "SusPower");
                string hn = c.GetType().Name;
                if (hn is "Perjury" or "Accomplice" && susNow <= 0) continue;
                if (hn == "Perjury" && c.DynamicVars.TryGetValue("SusPower", out var pjv))
                {
                    remTurns ??= RemainingTurns(player, pcs, enemies);
                    double str = Math.Min(susNow, (double)pjv.BaseValue);
                    // more Suspicion can still come from this hand: wait for it
                    if (str < (double)pjv.BaseValue && pcs.Hand.Cards.Any(k => k != c && !tried.Contains(k) && SusGain(k) > 0 && k.EnergyCost.GetResolved() <= energy && k.CanPlay(out _, out _))) other -= 0.5;
                    double hitsTurn = 2 + pcs.Hand.Cards.Where(k => k.Type == CardType.Attack).Select(k => (double)Hits(k)).DefaultIfEmpty(0).Average();
                    other += this["w_damage"] * str * MajokaMul(majoka) * hitsTurn * Math.Clamp(remTurns.Value, 1, 6) / 10.0;
                    prio = -1;
                }
                if (hn == "MusouKen")
                {
                    double mb = c.DynamicVars.TryGetValue("MusouKenPower", out var mkv) ? (double)mkv.BaseValue : 50;
                    double hitM = mb * MajokaMul(majoka) * 1.2;
                    other += this["w_damage"] * Math.Min(hitM, tgt == null ? hitM : tgt.CurrentHp + tgt.Block) / 10.0;
                    prio = 9;
                }
                if (hn == "WitchesSabbath")
                {
                    double left = enemies.Sum(e => Math.Max(0, e.CurrentHp + e.Block - dmg));
                    other -= this["w_damage"] * left * (1 - 1 / MajokaMul(majoka)) / 10.0;
                    if (left > 0 && HasPw(player.Creature, "DeathLoopPower")) other -= this["w_hp_taken"] * player.Creature.MaxHp * Math.Min(100, majoka) / 100.0;
                    prio = 8;
                }
            }
            if (this["xc_play"] > 0 && XcRules.Foreign(c, player) != null)
            {
                remTurns ??= RemainingTurns(player, pcs, enemies);
                double pwX = c.Type != CardType.Power || modeled ? 0 : this["power_turns"] > 0
                    ? this["w_power"] * Math.Clamp((remTurns.Value - 1) / 3.0, 0, 1.5) : this["w_power"] * Math.Max(0, 1 - this["power_decay"] * (turn - 1));
                double xDmg = aoe ? 0 : dmg, xAoe = aoe ? dmg : nAoe;
                if (!XcRules.Adjust(this, c, player, pcs, enemies, energy, remTurns.Value, pwX, majoka, ref xDmg, ref xAoe, ref block, ref other, ref prio)) continue;
                aoe = false; dmg = xDmg; nAoe = xAoe;
            }
            double vigShare = vigor > 0 && c.Type == CardType.Attack && dmg > 0 && !(hiro && IsDogCard(c)) ? VigorShare(c, vigor) : 0;
            if (cutCard && cut <= 0)
            {
                var cl = enemies.Select(e => (e, r: this["w_reduce_block"] * CutOn(c, e, player))).Where(t => t.r > 0).OrderByDescending(t => t.r).Take(2).ToList();
                bool plain = dmg <= 0 && !aoe && nAoe <= 0;
                if (cl.Count > 0 && plain) { tgt = cl[0].e; cut = cl[0].r; }
                else if (tgt != null) cut = cl.Where(t => t.e == tgt).Sum(t => t.r);
                foreach (var (e, r) in cl)
                    if (e != tgt) cands.Add(new Cand(c, cost, x, aoe ? 0 : dmg, (aoe ? dmg : nAoe) + trigAoe, block, other, e, prio, vuln, gain, dashPlan, r, cocoLg, vigShare));
            }
            cands.Add(new Cand(c, cost, x, aoe ? 0 : dmg, (aoe ? dmg : nAoe) + trigAoe, block, other, tgt, prio, vuln, gain, dashPlan, cut, cocoLg, vigShare));
            // 被包圍：指定目標的牌另提供「打向另一側」的版本，讓組合評估能安排回合結束的朝向（同一張牌只會選一個版本）
            if (this["facing_rule"] > 0 && c.TargetType == TargetType.AnyEnemy && tgt != null && FacingSide(player) != 0 && Side(tgt) != 0)
            {
                var alt = enemies.Where(e => Side(e) == -Side(tgt)).OrderByDescending(e => ThreatOf(e, player)).FirstOrDefault();
                if (alt != null) cands.Add(new Cand(c, cost, x, aoe ? 0 : dmg, aoe ? dmg : 0, block, other, alt, prio, vuln, gain, dashPlan));
            }
        }
        LastPlanValue = double.NaN;
        if (VirtualHand != null) VirtualCand = cands.FirstOrDefault(k => k.Card == VirtualHand);
        Creature? keepFoe = null; double keepCap = 0;   // hiro8_loopfix
        bool noFinish = this["hiro8_heal_many"] > 0 && hiro && HealStall(player, combat, turn) == 0 && HealStates.TryGetValue(combat, out var hsw) && hsw.Want;
        double stallKeep = double.PositiveInfinity;   // hiro2_stall_dmg: the set's damage must stay below this
        // stall (user play 12/12): with a potion engine and one harmless enemy left, keep it alive and heal up first
        if (Stalling(player, combat, turn) || CatDelay(player, combat, turn)) cands = cands.Where(k => k.Single + k.Aoe <= 0 || miria && IsMovie(k.Card)).ToList();
        else if (HealStall(player, combat, turn) is > 0 and var hs)
        {
            if (Environment.GetEnvironmentVariable("SIM_TRACE_CANDS") == "1") Console.WriteLine("      [hs cands] " + string.Join(", ", cands.Select(k => $"{k.Card.GetType().Name} s{k.Single:F0} a{k.Aoe:F0} b{k.Block:F2} c{k.Cut:F2} o{k.Other:F2}")));
            double keepHp = HealStates.GetOrCreateValue(combat).Keep;
            cands = cands.Where(k => k.Card.GetType().Name != "EmaDogAttack" && (k.Single + k.Aoe <= 0 || !k.X && Var(k.Card, "BurnPower") + Var(k.Card, "PoisonPower") + Var(k.Card, "DoomPower") + Var(k.Card, "BeheadedThreshold") <= 0)).ToList();
            stallKeep = Math.Max(Math.Min(2, enemies[0].CurrentHp + enemies[0].Block - 1), enemies[0].CurrentHp + enemies[0].Block - keepHp) / Math.Max(1, TakeMul(enemies[0], player));
            int mk0 = majoka;
            // HP comes back with the revive: no blocking while it lasts until DeathLoop is down
            if (hs == 1 && this["hiro8_heal_many"] > 0 && HealStates.GetOrCreateValue(combat) is var hq && mk0 + 50 >= 90
                && player.Creature.CurrentHp > (this["hiro8_heal_safe"] + hq.TDl) * hq.Big)
                cands = cands.Where(k => k.Block < 2 && k.Cut <= 0 && Var(k.Card, "Summon") <= 0).ToList();
            if (hs == 1)
                cands = cands.Select(k => k.Card.GetType().Name == "DeathLoop" ? k with { Other = k.Other + 30 } : Var(k.Card, "Cards") > 0 ? k with { Other = k.Other + 0.5 * Var(k.Card, "Cards") } : k).ToList();
            else
            {
                // the hits have to get through, except a lethal one while Majoka is still short of 100
                bool wait = mk0 < 90 && (this["hiro8_heal_wait"] > 0 && HealStates.GetOrCreateValue(combat).Per >= 4
                    || IncomingDamage(player, combat) - player.Creature.Block - DogHp(pcs) >= player.Creature.CurrentHp) && turn - HealStates.GetOrCreateValue(combat).StartTurn < this["hiro8_heal_turns"] - 5;
                if (!wait) cands = cands.Where(k => k.Block < 2 && k.Cut <= 0 && (MajokaGain(k.Card) > 0 && mk0 < 100 || Var(k.Card, "Summon") <= 0)).ToList();
                cands = cands.Select(k => MajokaGain(k.Card) is var mk && mk > 0
                    ? k with { Other = k.Other + this["w_hp_taken"] * player.Creature.MaxHp * Math.Min(mk, Math.Max(0, 100 - mk0)) / 100.0 } : k).ToList();
            }
        }
        else if (LoopTarget(player, combat, turn) is { } keep)
        {
            // do not hit the kept enemy (no AoE, no single hit on it), do not block; other enemies are still attacked
            if (this["hiro8_loopfix"] > 0)
            {
                keepFoe = keep; keepCap = (keep.CurrentHp + keep.Block - 2) / Math.Max(1, TakeMul(keep, player));
                cands = cands.Where(k => k.Block < 2 && k.Cut <= 0 && !(Var(k.Card, "BurnPower") + Var(k.Card, "PoisonPower") + Var(k.Card, "DoomPower") + Var(k.Card, "BeheadedThreshold") > 0 && (k.Aoe > 0 || k.Target == keep))).ToList();
                foreach (var k in cands.Where(k => k.Single > 0 && k.Target == keep && k.Card.TargetType == TargetType.AnyEnemy).ToList())
                    foreach (var o in enemies.Where(o => o != keep && o.IsHittable).OrderBy(o => o.CurrentHp + o.Block).Take(1)) cands.Add(k with { Target = o });
            }
            else cands = cands.Where(k => k.Block <= 0 && (this["hiro2_weak"] <= 0 || k.Cut <= 0) && k.Aoe <= 0 && !(k.Single > 0 && (k.Target == keep || k.Target == null))).ToList();
            // loop_majoka (user 12/17): the revive heals min(Majoka at death, 100)% max HP and Majoka never drops in a fight, so
            // every Majoka step played before the lethal hit is that much more heal
            int mk0 = MajokaOf(player);
            if (this["loop_majoka"] > 0 && mk0 < 100)
                cands = cands.Select(k => Var(k.Card, "MajokaPower") is var mk && mk > 0
                    ? k with { Other = k.Other + this["loop_majoka"] * this["w_hp_taken"] * player.Creature.MaxHp * Math.Min(mk, 100 - mk0) / 100.0 }
                    : k).ToList();
        }
        else if (WvStall(player, combat, turn))
            cands = cands.Where(k => k.Single + k.Aoe <= 0 || k.Card.TargetType == TargetType.Self || MajokaGain(k.Card) > 0).ToList();
        else if ((hiro || miria) && this["hiro2_stall_dmg"] > 0 && MajokaStall(player, combat, turn) || meruru && Mer2Stall(player, combat, turn))
        {
            cands = cands.Where(k => k.Card.GetType().Name != "EmaDogAttack" && (k.Single + k.Aoe <= 0 || !k.X && Var(k.Card, "BurnPower") + Var(k.Card, "PoisonPower") + Var(k.Card, "DoomPower") + Var(k.Card, "BeheadedThreshold") <= 0)).ToList();
            if (enemies.Count > 0) stallKeep = (enemies[0].CurrentHp + enemies[0].Block - 4) / Math.Max(1, TakeMul(enemies[0], player));
            // measured side effects put a damage of 0.02 on every card: with the enemy at 4 HP or less no card could be played
            if (this["hiro8_heal"] > 0 && enemies.Count > 0) stallKeep = Math.Max(stallKeep, Math.Min(2, enemies[0].CurrentHp + enemies[0].Block - 1));
        }
        else if (MajokaStall(player, combat, turn))
            cands = cands.Where(k => k.Single + k.Aoe <= 0 || k.Card.TargetType == TargetType.Self || Var(k.Card, "MajokaPower") > 0).ToList();
        // enc_smog_hand (Living Fog): Smoggy is on the player; the first skill played smogs every other skill this turn, but the
        // planner thinks they can all be played (it played a 0-cost Trauma, then QuickHeal was locked). Keep only the best skill.
        if (this["enc_smog_hand"] > 0 && player.Creature.Powers.Any(pw => pw.GetType().Name == "SmoggyPower")
            && cands.Count(k => k.Card.Type == CardType.Skill) > 1)
        {
            var best = cands.Where(k => k.Card.Type == CardType.Skill).MaxBy(k => k.Other + (k.Block + k.Single + k.Aoe) / 10.0);
            cands = cands.Where(k => k.Card.Type != CardType.Skill || k == best).ToList();
        }
        if (leia && this["leia_idle"] > 0 && enemies.Count == 0)
            cands = cands.Where(k => k.Card.Type == CardType.Power || k.Card.GetType().Name is not ("PanicButton" or "FastForge" or "GateOfBabylon")
                && !(k.Card.Keywords.Contains(CardKeyword.Exhaust) && k.Single + k.Aoe + k.Block > 0)).ToList();
        if (sherry && this["sherry_idle"] > 0 && enemies.Count == 0) cands = cands.Where(k => !SherryRules.KeepWhenIdle(k.Card)).ToList();
        if (this["b2_idle"] > 0 && enemies.Count == 0) cands = cands.Where(k => !UsedUp(k.Card, false)).ToList();
        if (this["b2_ghost"] > 0 && enemies.Count > 0 && enemies.All(e => HasPw(e, "IntangiblePower"))
            && enemies.Sum(e => e.CurrentHp + e.Block) > cands.Where(k => k.Card.Type == CardType.Attack).Sum(k => Math.Max(1, Hits(k.Card))))
            cands = cands.Where(k => !UsedUp(k.Card, true)).ToList();
        if (cands.Count == 0) return null;
        if (TraceCands && tried.Count == 0)
            Console.WriteLine("      [cands] " + string.Join(", ", cands.Select(k => $"{k.Card.GetType().Name} s{k.Single:F0} a{k.Aoe:F0} b{k.Block:F2} c{k.Cut:F2} o{k.Other:F2}")));
        if (cands.Count > 12) cands = cands.OrderByDescending(k => k.Other + k.Single / 10 + k.Aoe / 10 + k.Block / 10).Take(12).ToList();

        if (this["b1_slip"] > 0 && enemies.Count == 1 && enemies[0].CurrentHp > 60 && HasPwAmt(enemies[0], "SlipperyPower") is > 0 and var slipS)
        {
            var atk = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k.Type == CardType.Attack).ToList();
            double hitsAll = atk.Sum(k => (double)Math.Max(1, Hits(k))), avgHit = hitsAll > 0 ? atk.Sum(k => AttackDamage(k) * Math.Max(1, Hits(k))) / hitsAll : 0;
            cands = cands.Select(k =>
            {
                double d = k.Single + k.Aoe;
                if (k.Card.Type != CardType.Attack || d <= 0 || avgHit <= 0) return k;
                double h = Math.Max(1, Hits(k.Card)), inS = Math.Min(h, slipS), nd = inS * avgHit + (h - inS) * d / h;
                return k with { Single = k.Single * nd / d, Aoe = k.Aoe * nd / d };
            }).ToList();
        }
        // b1_giant: the fallen Waterfall Giant blows up at the end of this or the next turn and dies: its HP no longer matters
        bool giantUp = this["b1_giant"] > 0 && enemies.Count == 1 && enemies[0].CurrentHp > 100_000_000;
        if (giantUp)
        {
            bool blow = enemies[0].Monster?.NextMove?.Intents.OfType<MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent>().Any() == true;
            int boom = blow ? IncomingDamage(player, combat) : 0;
            bool weakOn = HasPwAmt(enemies[0], "WeakPower") > 0;
            cands = cands.Select(k =>
            {
                double o = k.Other;
                bool guards = k.Block > 0 || new[] { "DexterityPower", "IntangiblePower", "BufferPower", "PlatingPower", "HealingPower", "FloatPower", "ReflectPower" }.Any(n => Var(k.Card, n) > 0);
                if (k.Card.Type is CardType.Power or CardType.Attack && !guards) o = Math.Min(o, blow ? 0.05 : 0.5);
                if (blow && !weakOn && Var(k.Card, "WeakPower") > 0 && k.Card.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies) o += this["w_hp_taken"] * 0.25 * boom;
                return k with { Single = 0, Aoe = 0, Other = o };
            }).ToList();
        }
        double hpFrac = (double)player.Creature.CurrentHp / Math.Max(1, player.Creature.MaxHp);
        double hpW = this["w_hp_taken"] * (1 + (1 - hpFrac));
        if (this["b1_steam"] > 0 && enemies.Count == 1 && !giantUp && HasPwAmt(enemies[0], "SteamEruptionPower") is > 0 and var steamS)
        {
            double free = Math.Max(0, player.Creature.CurrentHp - this["b1_steam"] * Math.Max(0, steamS + 3 - 14));
            hpW = this["w_hp_taken"] * (2 - free / Math.Max(1, player.Creature.MaxHp));
        }
        // b1_beckon: HP the still playable end-of-turn cards in hand take when they are not played
        var handHurt = this["b1_beckon"] > 0 ? pcs.Hand.Cards.Where(k => k.HasTurnEndInHandEffect && !k.Keywords.Contains(CardKeyword.Unplayable))
            .Select(k => (Card: k, Hurt: Var(k, "Damage") + Var(k, "HpLoss"))).Where(x => x.Hurt > 0).ToList() : new List<(CardModel Card, double Hurt)>();
        double lethalHp = player.Creature.CurrentHp;
        RelicRules.HpModel(player, this, ref hpW, ref lethalHp);
        bool gambitOn = GambitOn(player);
        // Doom on the player: death at the end of a player turn with HP <= Doom, so only HP above Doom can be lost
        if (this["doom_rule"] > 0 && player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "DoomPower") is { Amount: > 0 } myDoom)
            lethalHp = Math.Max(0, lethalHp - myDoom.Amount);
        var threat = enemies.Select(e => ThreatOf(e, player)).ToArray();
        bool anyReal = enemies.Any(e => !IsIllusion(e));
        bool ananStatus = anan && this["anan_status"] > 0 && HasPw(player.Creature, "SicklyPower");
        var ill = enemies.Select(e => (this["target_illusion"] > 0 || ananStatus) && anyReal && IsIllusion(e) && ThreatOf(e, player) == 0).ToArray();
        // Nanoka Ribbon guard: unblocked damage goes to the guard (alive, or first time this combat summons it);
        // each guard hit gives +10 majoka (until 100). Damage to the guard is cheap, so the bot need not over-block.
        double guardHp = 0;
        if (this["guard_rule"] > 0 && player.Relics.FirstOrDefault(r => r.GetType().Name == "Ribbon") is { } ribbon)
        {
            var g = pcs.Pets.FirstOrDefault(pt => pt.Monster?.GetType().Name == "Jailer" && pt.IsAlive);
            if (g != null) guardHp = g.CurrentHp;
            else if (ribbon.GetType().GetField("_hasSummonedThisCombat", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(ribbon) is false
                     && ribbon.DynamicVars.TryGetValue("Summon", out var sv)) guardHp = (double)sv.BaseValue;
        }
        double guardHeal = nano && this["nano_safe"] > 0 ? NanokaRules.SafeTurnHeal(player, guardHp) : 0;
        double guardMajoka = majoka < 100 ? this["w_majoka"] * 10 : 0;
        // dog_rule (Hiro): the Ema dog takes unblocked powered hits meant for Hiro (IkiteyoHirochanPower); summons in the set add to it
        bool dogAmmo = this["dog_rule"] > 0 && (DogAttacking(pcs) || pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(IsDogCard));
        // forced dog-deck test 12/17: the guard model helped with dog cards (+7) but hurt without them (-4): off without ammo unless dog_noammo
        bool dogOn = dogAmmo || (this["dog_rule"] > 0 && this["dog_noammo"] > 0);
        double dogGuard = dogOn ? DogHp(pcs) : 0;
        // Alisa 火球環繞：格擋之後每消耗 1 層少受最多 3 點傷害（只算整層）→ 隱藏的格擋；消耗層數有代價（LegIrons Lv4 回合結束依層數回血）
        double rapier = 0;
        if (this["rapier_rule"] > 0 && player.Relics.FirstOrDefault(r => r.GetType().Name == "Rapier") is { } rap)
            rapier = 0.6 + 0.1 * Math.Max(0, RelicRules.Level(rap) - 1);
        // leia9_rapier: at level 5 the counter goes through the game's damage modifiers (ValueProp.Move)
        double l9Counter = leia && enemies.Count > 0 && player.Relics.FirstOrDefault(r => r.GetType().Name == "Rapier") is { } rap5 && RelicRules.Level(rap5) >= 5 ? this["leia9_rapier"] : 0;
        double l9Slope = 1, l9Flat = 0, l9Hits = 0;
        if (l9Counter > 0)
        {
            var foe = enemies.OrderByDescending(e => ThreatOf(e, player)).First();
            double F(double x)
            {
                try
                {
                    return (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(player.RunState, player.Creature.CombatState, foe, player.Creature, (decimal)x,
                        MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, null, null, MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All, CardPreviewMode.None, out _);
                }
                catch { return x; }
            }
            double f1 = F(10), f2 = F(30);
            l9Slope = (f2 - f1) / 20; l9Flat = f1 - 10 * l9Slope;
            l9Hits = enemies.Sum(e => (double)EncounterRules.AttackHits(e));
        }
        // 反射（米莉亞 異議 PoweredReflectPower）：被格擋的攻擊傷害 100% 反彈攻擊者
        if (this["reflect_rule"] > 0 && player.Creature.Powers.Any(pw => pw.GetType().Name == "PoweredReflectPower")) rapier += 1.0;
        int fireball = this["fireball_rule"] > 0 ? player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "FireballSwarmPower")?.Amount ?? 0 : 0;
        var minionLow = enemies.Select(e => MinionLow(e, enemies)).ToArray();
        var growth = enemies.Select(Growth).ToArray();
        var burrowed = enemies.Select(e => HasPw(e, "BurrowedPower")).ToArray();
        var imbalanced = enemies.Select(e => HasPw(e, "ImbalancedPower")).ToArray();
        var shellCap = enemies.Select(e => this["damage_caps"] > 0 && e.Powers.FirstOrDefault(pw => pw.GetType().Name == "HardenedShellPower") is { } sp
            ? (double)Math.Max(1, sp.Amount > 0 ? sp.Amount : 20) : double.PositiveInfinity).ToArray();
        var nextThreat = this["w_next_threat"] > 0 ? enemies.Select(e => NextThreat(e, player) + (BossGrowth > 0 ? EncounterRules.NextExtra(e, player) : 0)).ToArray() : new double[enemies.Count];
        // 被包圍：各敵人「在前方時」的威脅（目前在背後者 ÷1.5）；應面對攻擊總量較大的那側
        int facing = this["facing_rule"] > 0 ? FacingSide(player) : 0;
        var side = enemies.Select(Side).ToArray();
        var rawThreat = enemies.Select((e, i) => facing != 0 && side[i] != 0 && side[i] != facing ? threat[i] / 1.5 : (double)threat[i]).ToArray();
        int faceSide = facing == 0 ? 0
            : Enumerable.Range(0, enemies.Count).Where(i => side[i] == 1).Sum(i => rawThreat[i]) >= Enumerable.Range(0, enemies.Count).Where(i => side[i] == -1).Sum(i => rawThreat[i]) ? 1 : -1;
        bool crabBal = CrabBalance(enemies), crabFocus = CrabFocus(enemies);
        var queenFirst = QueenFirst(player, enemies);
        double endDmg = this["b2_endturn"] > 0 ? EndTurnDamage(player) : 0;
        double enragePen = this["b2_enrage"] > 0 ? EncounterRules.EnragePen(player, combat, this) : 0;
        // powers that keep the combat going after their owner dies (Adaptable, Infested -> Wrigglers, SteamEruption, Stock, Surprise)
        bool adaptable = enemies.Any(e => e.Powers.Any(pw => pw.ShouldStopCombatFromEnding()));
        // Enemy-side damage taken multipliers (Vulnerable already on it x1.5, Flutter x0.5, ...): card previews have no target, so
        // the set's damage is in card units -> the enemy's HP and cap in card units are HP / mul (block is not multiplied)
        var takeMul = enemies.Select(e => this["enemy_take_mul"] > 0 ? TakeMul(e, player) : 1.0).ToArray();
        // 行動前的毒／灼燒／災厄傷害（無視格檔）：擊殺門檻 = 生命 − 該傷害 + 格檔；已足以致死者門檻為 0
        var preDot0 = enemies.Select(e => PreTurnDotAware ? PreTurnDamage(e) : 0).ToArray();
        var skittish = enemies.Select(e => this["skittish_rule"] > 0 && e.Powers.OfType<MegaCrit.Sts2.Core.Models.Powers.SkittishPower>().FirstOrDefault() is { } sp
            && !sp.HasGainedBlockThisTurn ? this["skittish_rule"] * sp.Amount
            : this["skittish_rule"] > 0 && e.Powers.FirstOrDefault(pw => pw.GetType().Name == "CurlUpPower") is { Amount: > 0 } cu ? this["skittish_rule"] * cu.Amount : 0.0).ToArray();
        // 非攻擊招式的長期代價（塞狀態牌、減益、強化、召喚）：影響擊殺價值與集火順序
        // soft_turns: long-term cost grows with how many turns the fight still lasts (status cards and debuffs keep hurting)
        double softScale = this["soft_turns"] > 0 ? Math.Clamp((RemainingTurns(player, pcs, enemies) - 1) / 3.0, 0.25, 2.0) : 1.0;
        var soft = enemies.Select(e => this["w_soft_threat"] > 0 ? this["w_soft_threat"] * softScale * SoftThreat(e, ananStatus) : 0).ToArray();
        // 兩回合前瞻：估計我方下回合輸出（全戰鬥牌堆的平均每張攻擊傷害 × 預期打出張數）
        double look = this["lookahead"];
        double nextDmg = 0, nextAttacks = 0, nextBlock = 0;
        if (look > 0)
        {
            var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards)
                .Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
            if (all.Count > 0)
            {
                double avgCost = Math.Max(0.5, all.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
                double played = Math.Min(5, pcs.MaxEnergy / avgCost);
                var atk = all.Where(k => k.Type == CardType.Attack).ToList();
                nextDmg = look * played * atk.Sum(k => AttackDamage(k) * Hits(k)) / all.Count;
                nextAttacks = played * atk.Count / (double)all.Count;
                nextBlock = played * all.Sum(k => CardBlock(k)) / all.Count;
            }
        }
        bool energyCarry = this["energy_carry"] > 0 && (player.Relics.Any(r => r.GetType().Name == "IceCream")
            || player.Creature.Powers.Any(pw => pw.GetType().Name == "EnergyInFridgePower"));
        double nextThreatSum =enemies.Select(e => (double)NextThreat(e, player)).Sum();
        // Race value (user 12/10): in a long fight each point of damage shortens it by 1/perTurn turns, and each turn saved
        // is a turn of enemy attacks not taken -> damage is worth hpW x (average incoming per turn / our damage per turn).
        double raceK = 0;
        if (this["race_rule"] > 0 && (this["race_boss_only"] <= 0 || combat.Encounter?.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss))
        {
            double perTurnDmg = PerTurnDamage(pcs);
            double turnsLeft = enemies.Sum(e => e.CurrentHp + e.Block) / perTurnDmg;
            if (turnsLeft >= this["race_min_turns"])
                raceK = this["race_rule"] * (threat.Sum() + nextThreatSum) / 2.0 / perTurnDmg;
        }
        bool stanceOn = this["stance_rule"] > 0;
        string curStance = player.Creature.Powers.Any(pw => pw.GetType().Name == "HighStancePower") ? "High"
            : player.Creature.Powers.Any(pw => pw.GetType().Name == "LowStancePower") ? "Low" : "Mid";
        bool doomOn = DoomAfterAct && (enemies.Any(e => DoomOf(e) > 0) || cands.Any(k => Var(k.Card, "EnemyDoom") > 0 || k.Card.GetType().Name == "TheTower" && DeckHas(k.Card, "Death")));
        double echoCost = !isMago || this["mago8_echo_avoid"] <= 0 || player.Deck.Cards.Any(k => k.GetType().Name == "Echoes") ? 0
            : this["mago8_echo_avoid"] * ((player.RunState?.CurrentActIndex ?? 0) switch { 0 => 1.0, 1 => 0.8, _ => combat.Encounter?.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss ? 0 : 0.4 });
        CardModel? worldCard = isMago && this["mago8_world"] > 0 ? WorldInHand(pcs) : null;
        int worldDraw = worldCard != null ? NextHandDraw(player, combat) : 5;
        double worldRem = worldCard != null ? RemainingTurns(player, pcs, enemies) : 0;
        bool starOn = isMago && this["mago2_star"] > 0 && (HasPw(player.Creature, "TheStarPower") || cands.Any(k => k.Card.GetType().Name == "TheStar"));
        double starNow = starOn ? PowerAmt(player.Creature, "TheStarPower") / 100.0 : 0;
        var doomCur = enemies.Select(e => doomOn ? (double)DoomOf(e) : 0).ToArray();
        bool deckMagician = doomOn && player.Deck.Cards.Any(k => k.GetType().Name == "TheMagician");
        bool leiaForge = leia && this["leia_forge"] > 0;
        bool leiaGate = lP["leia_gate"] > 0 && (leia || lP != this), leiaUfo = lP["leia_ufo"] > 0 && (leia || lP != this);
        bool leiaBurst = leia && this["leia9_burst"] > 0 && cands.Any(k => k.Card.GetType().Name == "StarburstStream");
        double burstPer = leiaBurst ? Leia9BurstPerCard(cands.First(k => k.Card.GetType().Name == "StarburstStream").Card, player) : 0;
        double burstLoss = leiaBurst ? 0.5 * Math.Clamp((RemainingTurns(player, pcs, enemies) - 2) / 4.0, 0, 1) : 0;
        double stanceStacks = leia && this["leia_stance"] > 0 ? PowerAmt(player.Creature, "DefensiveStancePower") : -1;
        double mastery = leia && this["leia_mastery"] > 0 ? this["leia_mastery"] * PowerAmt(player.Creature, "RapierMasteryPower") : 0;
        // Miria: self debuffs, Plating / Unlucky at turn end, LuckTransfer, UnjustSentence, BombDefusalMaster (see the miria_* parameters)
        int Me(string n) => PowerAmt(player.Creature, n);
        int mUnlucky = Me("UnluckyPower"), mPoison = Me("PoisonPower"), mBurn = Me("BurnPower"), mDoom = Me("DoomPower"), mVuln = Me("VulnerablePower"),
            mWeak = Me("WeakPower"), mHeal = Me("HealingPower");
        double mEndBlock = miria && this["miria_endturn"] > 0 ? this["miria_endturn"] * (Me("PlatingPower") - mUnlucky) : 0;
        int mDot = miria && this["miria_endturn"] > 0 ? mPoison + mBurn : 0;
        double mRem = miria || mP != this ? RemainingTurns(player, pcs, enemies) : 0;
        bool penOn = player.Relics.Any(r => r.GetType().Name == "PenOfHiro");
        double lifeAmt = PowerAmt(player.Creature, "LifeSentencePower"), susHere = PowerAmt(player.Creature, "SusPower");
        bool lifeOn = hiro && this["hiro_life"] > 0;
        bool cocoRace = coco && this["coco_race"] > 0;
        bool loopUp = player.Creature.Powers.Any(pw => pw.GetType().Name == "DeathLoopPower");
        // hiro8_wall: damage one point of Vigor adds to the best attack of the deck (its hits, targets for AoE, multipliers now)
        bool h8Wall = hiro && this["hiro8_wall"] > 0 && HasPw(player.Creature, "WallPower");
        double h8Best = 0;
        if (hiro && this["hiro8_wall"] > 0 && (h8Wall || cands.Any(k => k.Card.GetType().Name == "Wall")))
        {
            var atkW = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k.Type == CardType.Attack && !IsDogCard(k) && !IsSelfDamage(k))
                .Select(k => (double)Hits(k) * (k.TargetType == TargetType.AllEnemies ? enemies.Count : 1)).ToList();
            if (atkW.Count > 0) h8Best = (atkW.Average() + atkW.Max()) / 2 * MajokaMul(majoka);
        }
        double h8Pen = hiro && penOn && loopUp ? this["hiro8_pen"] : 0;
        double h8Pct = h8Pen > 0 && player.Relics.First(r => r.GetType().Name == "PenOfHiro").DynamicVars.TryGetValue("HalfHpDamageBonusPercent", out var h8v) ? (double)h8v.BaseValue / 100 : 0;
        bool stSeq = hiro && this["hiro_stance"] > 0, fluxOn = player.Creature.Powers.Any(pw => pw.GetType().Name == "FluxPower");
        bool hiroAmmo = hiroDog && (DogAttacking(pcs) || pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Any(IsDogCard));
        // Anan: Kotodama costs / gains per candidate, the gain of skills' Majoka, Jigai already on the enemies
        var kCost = new double[cands.Count]; var kGain = new double[cands.Count]; var kX = new bool[cands.Count];
        if (ananKoto)
            for (int i = 0; i < cands.Count; i++) { kCost[i] = KotoCost(cands[i].Card); kGain[i] = KotoGain(cands[i].Card); kX[i] = cands[i].Card.GetType().Name == "Urusai" || cands[i].Card.GetType().Name == "BookOfGreatOldOnes" && this["anan2_book"] > 0; }
        bool ananExtra = anan && this["anan2_extra"] > 0, ananExtraNow = ananExtra && HasPw(player.Creature, "BrainwashExtraTurnPower");
        double BookNeed(HashSet<string> seen) => BookPages.Where(q => !seen.Contains(q.Key)).Sum(q => q.Value);
        double saveCost = 0;
        if (ananKoto && this["anan2_book"] > 0 && this["anan2_save"] > 0 && sanity2 <= 0
            && pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList() is var bAll && bAll.Any(k => k.GetType().Name == "BookOfGreatOldOnes"))
        {
            double inc2 = PowerAmt(player.Creature, "BocchanPower") + 4.0 * bAll.Sum(KotoGain) / Math.Max(5, bAll.Count);
            if (player.Relics.FirstOrDefault(r => r.GetType().Name == "Clipboard") is { } ck2 && ck2.DynamicVars.TryGetValue("KotodamaEnergy", out var ckv2)) inc2 += (double)ckv2.BaseValue;
            double wait = Math.Max(0, this["anan2_book_x"] - koto) / Math.Max(0.5, inc2);
            if (wait <= 6 && RemainingTurns(player, pcs, enemies) >= wait + this["anan2_book_t"]) saveCost = this["anan2_save"] * hpW * clipBlock;
        }
        double kotoKeep = ananKoto ? this["anan_keep"] : 0;
        // anan_flow: later need for Kotodama within the next turns, beyond the income of those turns; unit = Clipboard block (partly wasted)
        double kfNeed = 0, kfUnit = 0, kfUru = 0;
        bool kotoFlow = ananKoto && this["anan_flow"] > 0;
        if (kotoFlow)
        {
            var allK = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
            double T = Math.Clamp(RemainingTurns(player, pcs, enemies) - 1, 0, 4), share = T / Math.Max(1.0, allK.Count / 5.0);
            double inc = PowerAmt(player.Creature, "BocchanPower");
            if (player.Relics.FirstOrDefault(r => r.GetType().Name == "Clipboard") is { } ck && ck.DynamicVars.TryGetValue("KotodamaEnergy", out var ckv)) inc += (double)ckv.BaseValue;
            kfNeed = Math.Max(0, share * (allK.Sum(k => k.GetType().Name is "Brainwash" ? 0 : KotoCost(k)) - 0.7 * allK.Sum(KotoGain)) - inc * T);
            kfUnit = this["anan_flow"] * hpW * 0.6 * clipBlock;
            var uru = allK.Where(k => k.GetType().Name == "Urusai").ToList();
            if (uru.Count > 0)
                kfUru = this["anan_flow"] * Math.Min(1, uru.Count * share) * (this["w_damage"] * uru.Average(k => Var(k, "Damage")) / 10.0 + hpW * 0.4 * clipBlock);
        }
        double KotoLater(double left)
        {
            double a = Math.Min(left, kfNeed), b = Math.Max(0, left - kfNeed);
            return a * Math.Max(kfUnit, kfUru) + b * kfUru;
        }
        var jigaiNow = enemies.Select(e => ananJigai ? PowerAmt(e, "JigaiPower") : 0).ToArray();
        int nBullets = nano && this["nano_bullet"] > 0 ? NanokaRules.Bullets(player) : int.MaxValue;
        bool nAcc = nano && this["nano_acc"] > 0;
        double accNow = nAcc ? PowerAmt(player.Creature, "AccuratePower") : 0, accGun = nAcc ? NanokaRules.GunBaseDamage(pcs, accNow) : 0;
        double? remAll = null;
        var rl = RelicPlan.Make(this, player, pcs, combat);
        // cl_set: a bomb that goes off at the end of this turn (before the enemies act), the Panache counters, Regret in hand
        double clBomb = 0; int clRegret = 0; List<(double d, int left)>? clPan = null;
        if (clSet)
        {
            clBomb = player.Creature.Powers.Where(pw => pw.GetType().Name == "TheBombPower" && pw.Amount == 1).Sum(pw => pw.DynamicVars.TryGetValue("Damage", out var bdv) ? (double)bdv.BaseValue : 40);
            clRegret = pcs.Hand.Cards.Count(k => k.GetType().Name == "Regret");
            clPan = player.Creature.Powers.Where(pw => pw.GetType().Name == "PanachePower")
                .Select(pw => ((double)pw.Amount, pw.DynamicVars.TryGetValue("CardsLeft", out var clv) ? clv.IntValue : 5)).ToList();
        }
        double baseline = Evaluate(new List<Cand>());
        double bestV = double.NegativeInfinity;
        List<Cand>? bestSet = null;
        int n = cands.Count;
        // Ceremonial Beast 的 Ringing：本回合只能打 1 張牌 → 只評估單張組合
        bool oneCard = this["ringing_rule"] > 0 && player.Creature.Powers.Any(pw => pw.GetType().Name == "RingingPower");
        // Knowledge Demon's Sloth: at most Amount cards per turn (DisplayAmount = cards played this turn) -> only sets that fit the slots left
        int slothSlots = rl.PlayLimit;
        if (this["sloth_rule"] > 0 && player.Creature.Powers.FirstOrDefault(pw => pw.GetType().Name == "SlothPower") is { } sloth)
            slothSlots = Math.Min(slothSlots, Math.Max(0, sloth.Amount - sloth.DisplayAmount));
        // Normality in hand: three cards per turn
        if (clSet && pcs.Hand.Cards.FirstOrDefault(k => k.GetType().Name == "Normality") is { } norm
            && norm.DynamicVars.TryGetValue("CalculatedCards", out var nv) && nv is MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar ncv)
            slothSlots = Math.Min(slothSlots, Math.Max(0, (int)ncv.Calculate(null)));
        // Equal cards (copies with the same values, target and state): any choice of k of them is worth the same, so only the first k are tried.
        // The lowest mask comes first and wins ties, so the plan is the one the full enumeration finds. Twelve EgoSearch: 12 sets instead of 4095.
        var twin = new int[n];   // the closest earlier candidate that is equal, as a bit
        for (int i = 1; i < n; i++)
            for (int j = i - 1; j >= 0; j--)
                if (Twins(cands[i], cands[j]) && Alone(i) && Alone(j) && kCost[i] == kCost[j] && kGain[i] == kGain[j] && kX[i] == kX[j] && locked.Contains(cands[i].Card) == locked.Contains(cands[j].Card)) { twin[i] = 1 << j; break; }
        bool Alone(int i) => cands.Count(k => ReferenceEquals(k.Card, cands[i].Card)) == 1;   // a card listed once per target: "one copy on each enemy" has no first-k form
        static bool Twins(Cand a, Cand b) => !ReferenceEquals(a.Card, b.Card) && a.Card.GetType() == b.Card.GetType() && a.Card.CurrentUpgradeLevel == b.Card.CurrentUpgradeLevel
            && a.Card.Enchantment == null && b.Card.Enchantment == null && a.Card.Affliction == null && b.Card.Affliction == null && (a with { Card = b.Card }).Equals(b);
        bool Redundant(int mask) { for (int i = 1; i < n; i++) if (twin[i] != 0 && (mask & 1 << i) != 0 && (mask & twin[i]) == 0) return true; return false; }
        for (int mask = 1; mask < 1 << n; mask++)
        {
            if (Redundant(mask)) continue;
            if (oneCard && (mask & (mask - 1)) != 0) continue;
            if (slothSlots < n && System.Numerics.BitOperations.PopCount((uint)mask) > slothSlots) continue;
            int cost = 0; bool hasX = false;
            var set = new List<Cand>();
            bool dup = false;
            for (int i = 0; i < n; i++)
                if ((mask & 1 << i) != 0)
                {
                    if (set.Any(k => ReferenceEquals(k.Card, cands[i].Card))) { dup = true; break; }
                    set.Add(cands[i]); if (cands[i].X) hasX = true; else cost += cands[i].Cost;
                }
            if (dup) continue;
            if (this["hiro2_single"] > 0 && set.Count > 1 && set.Where(k => k.Card.Type == CardType.Power).GroupBy(k => k.Card.GetType()).Any(g => g.Count() > 1 && SinglePowerOf(g.First().Card) != null)) continue;
            if (nBullets < int.MaxValue && set.Sum(k => NanokaRules.BulletCost(k.Card)) > nBullets) continue;
            // FastForge takes three other hand cards out of the combat: the rest of the set must leave three to give up
            if (leiaForge && set.Count(k => k.Card.GetType().Name == "FastForge") is > 0 and var nForge
                && pcs.Hand.Cards.Count - tried.Count(k => pcs.Hand.Cards.Contains(k)) - set.Count < 3 + (nForge - 1)) continue;
            double kotoLeft = 0;
            if (ananKoto)
            {
                double kc = 0, kg = 0; int xi = -1; bool bad = false;
                for (int i = 0, j = 0; i < n; i++)
                    if ((mask & 1 << i) != 0)
                    {
                        kc += kCost[i]; kg += kGain[i];
                        if (kX[i]) { if (xi >= 0) bad = true; xi = j; }
                        j++;
                    }
                kotoLeft = koto + kg - kc;
                if (kotoLeft < 0 || bad) continue;
                if (xi >= 0)
                {
                    if (kotoLeft <= 0) continue;
                    set[xi] = set[xi] with { Single = set[xi].Single * kotoLeft, Block = set[xi].Block * kotoLeft };
                    kotoLeft = 0;
                }
            }
            if (locked.Count > 0 && set.All(k => locked.Contains(k.Card))) continue;
            int gains = (int)set.Sum(k => k.Gain);
            if (cost > energy + gains || hasX && set.Count(k => k.X) > 1) continue;
            // 禁縛（Bound，Queen 的束縛之鏈）：每回合只能打出 1 張禁縛牌
            if (this["bound_rule"] > 0 && set.Count(k => k.Card.Affliction?.GetType().Name == "Bound") > 1) continue;
            if (hasX && this["x_per_energy"] > 0)
            {
                int rem = energy + gains - cost + rl.XBonus;
                if (rem <= 0) continue;   // X 費牌在 0 能量時打出沒有效果
                for (int i = 0; i < set.Count; i++)
                    if (set[i].X) set[i] = set[i] with { Single = set[i].Single * rem, Aoe = set[i].Aoe * rem, Block = set[i].Block * rem,
                        Other = set[i].Other + set[i].Dash.Score(rem) };
            }
            if (keepFoe != null && set.Sum(k => k.Aoe + (k.Target == keepFoe ? k.Single : 0)) >= keepCap) continue;
            if (stallKeep < 1e9 && set.Sum(k => k.Single + k.Aoe) is var sd && sd > 0 && sd * (set.Any(k => k.Vuln > 0) ? 1.5 : 1) >= stallKeep) continue;
            double v = Evaluate(set);
            if (kotoFlow) v += KotoLater(kotoLeft) - KotoLater(koto);
            if (kotoKeep > 0) v += kotoKeep * (kotoLeft - koto);
            if (saveCost > 0 && kotoLeft < koto && !set.Any(k => k.Card.GetType().Name == "BookOfGreatOldOnes")) v -= saveCost * (koto - kotoLeft);
            if (sanity2 > 0 && v < 90)
            {
                if (cost >= sanity2) continue;
                var after = new HashSet<string>(bookSeen);
                foreach (var k in set) after.Add(k.Card.GetType().Name);
                double n0 = BookNeed(bookSeen), n1 = BookNeed(after);
                if (n0 > 0 && sanity2 > n0)
                {
                    if (n1 <= 0) v += 100;   // the seven kinds are exhausted: the fight is won at the end of this turn
                    else if (sanity2 - cost <= n1) v -= 20;
                    else v += 1.5 * (n0 - n1) + 1.0 * (after.Count - bookSeen.Count);
                }
            }
            if (v > bestV) { bestV = v; bestSet = set; }
        }
        LastPlanValue = Math.Max(bestV, baseline);
        if (bestSet == null || bestV <= baseline + 1e-6) { LastSet = new(); return null; }
        LastSet = bestSet.Select(k => k.Card).ToHashSet();
        // hiro_stance: a card whose best stance is the current one goes before the switch, the others after it
        var stFirst = stSeq && StancePlan(bestSet) is { } spB && spB.any ? spB.first : null;
        if (sherry && this["sherry_seq"] > 0 && bestSet.Any(k => k.Card.GetType().Name == "TrustingLeap"))
            bestSet = bestSet.Where(k => k.X || k.Cost <= energy).ToList();   // Leap goes last: it pays for the cards that do not fit yet
        var first = bestSet.OrderBy(k => locked.Contains(k.Card) ? 1 : 0).ThenBy(k => stFirst == null || stFirst.Contains(k.Card) ? 0 : 1).ThenBy(k => k.X || EndsTurn(k.Card) || meruru && this["meruru_exaid"] > 0 && k.Card.GetType().Name == "HikamiMeruruExaid" || emaOn && EmaRules.EndsTurn(this, k.Card, player) || hanna && HannaRules.EndsTurn(this, k.Card) ? 2 : facing != 0 && k.Target != null && Side(k.Target) == faceSide ? 1 : 0)
            .ThenBy(k => stanceOn && StanceOf(k.Card) is { } fs && fs != curStance ? 0 : 1)
            .ThenBy(k => hiro && this["hiro_seq"] > 0 && k.Priority > 2 && k.Card.Type != CardType.Attack && MajokaGain(k.Card) + SusGain(k.Card) > 0 ? 2 : noah != null ? noah.Prio(k, bestSet) : k.Priority)
            .ThenByDescending(k => hanna ? HannaRules.OrderKey(hP, k.Card, k.Single + k.Aoe * enemies.Count, bestSet.Select(b => b.Card), player) : 0)
            .ThenByDescending(k => k.Other).First();
        if (seqTender || seqSlow) first = SeqOrder(bestSet).First();
        if (nAcc) first = NanoFirst(bestSet, first);
        if (vigor > 0 && first.Vig > 0 && VigCarrier(bestSet) is { } vf && !ReferenceEquals(vf, first)
            && (vf.X ? first.X : vf.Cost <= energy)) first = vf;
        LastFirst = (first.Single, first.Aoe, first.Block, first.Other, first.X ? energy : first.Cost);
        return (first.Card, first.Target);

        // Best order of the set's Strike-Ten / Jin / Chi: every other card is played in the stance (current, or after one of them) that
        // suits it best; each stance card itself still has the stance before it. Damage / block of the set change by dS / dA / dB.
        (bool any, double dS, double dA, double dB, string end, HashSet<CardModel>? first) StancePlan(List<Cand> set)
        {
            var sc = set.Where(k => StanceOf(k.Card) != null).ToList();
            if (sc.Count == 0 || sc.Count > 4) return (false, 0, 0, 0, curStance, null);
            var rest = set.Where(k => StanceOf(k.Card) == null).ToList();
            double d0 = StanceDmg(curStance), b0 = StanceBlk(curStance);
            double bestScore = double.NegativeInfinity; (bool, double, double, double, string, HashSet<CardModel>?) best = (false, 0, 0, 0, curStance, null);
            void Go(List<Cand> left, List<Cand> done)
            {
                if (left.Count > 0) { foreach (var k in left) Go(left.Where(x => x != k).ToList(), done.Append(k).ToList()); return; }
                double dS = 0, dA = 0, dB = 0; string st = curStance; int switches = 0;
                var stances = new List<string> { st };
                foreach (var k in done)
                {
                    dS += k.Single * (StanceDmg(st) / d0 - 1); dB += k.Block * (StanceBlk(st) / b0 - 1);
                    string ns = StanceOf(k.Card)!;
                    if (ns != st) switches++;
                    st = ns; stances.Add(st);
                }
                var firstSet = new HashSet<CardModel>();
                foreach (var k in rest)
                {
                    double Gain(string x) => this["w_damage"] * (k.Single + k.Aoe * enemies.Count) * (StanceDmg(x) / d0 - 1) / 10.0 + hpW * k.Block * (StanceBlk(x) / b0 - 1);
                    int bi = 0; double bg = Gain(stances[0]);
                    // later is preferred on a tie: the stance cards draw, so play them first
                    for (int i = 1; i < stances.Count; i++) if (Gain(stances[i]) >= bg - 1e-9) { bg = Gain(stances[i]); bi = i; }
                    dS += k.Single * (StanceDmg(stances[bi]) / d0 - 1); dA += k.Aoe * (StanceDmg(stances[bi]) / d0 - 1);
                    dB += k.Block * (StanceBlk(stances[bi]) / b0 - 1);
                    if (bi == 0) firstSet.Add(k.Card);
                }
                double score = this["w_damage"] * (dS + dA * enemies.Count) / 10.0 + hpW * dB + (fluxOn ? this["w_energy"] * switches : 0)
                    + this["hiro_stance_next"] * ((StanceDmg(st) / d0 - 1) * this["w_damage"] * nextDmg / Math.Max(0.1, look) / 10.0 + (StanceBlk(st) / b0 - 1) * hpW * Math.Min(nextBlock, nextThreatSum));
                if (score > bestScore + 1e-9)
                {
                    bestScore = score;
                    if (firstSet.Count == 0) firstSet.Add(done[0].Card);
                    best = (true, dS, dA, dB, st, firstSet);
                }
            }
            Go(sc, new List<Cand>());
            return best;
        }

        // Accurate: skills that give it go before the guns, then the gun it is meant for (one that makes Vulnerable, else the biggest)
        Cand NanoFirst(List<Cand> set, Cand f)
        {
            if (!NanokaRules.IsGunAttack(f.Card)) return f;
            var giver = set.FirstOrDefault(k => NanokaRules.GivesAccurate(k.Card));
            if (giver != null) return giver;
            if (accNow <= 0) return f;
            return AccGun(set) is { } g && g.Single + g.Aoe > 1.15 * (f.Single + f.Aoe) ? g : f;
        }
        Cand? AccGun(List<Cand> set) => set.Where(k => NanokaRules.IsGunAttack(k.Card) && k.Single + k.Aoe > 0)
            .OrderByDescending(k => k.Vuln > 0 ? 1 : 0).ThenByDescending(k => k.Single + k.Aoe * enemies.Count).FirstOrDefault();

        Cand? VigCarrier(List<Cand> set) => vigor <= 0 ? null : set.Where(k => k.Vig > 0).MaxBy(k => k.Vig * (k.Single + k.Aoe * enemies.Count));

        // order in which a set is played while Tender / Slow counts the cards of the turn
        List<Cand> SeqOrder(List<Cand> set)
        {
            if (set.Count < 2) return set;
            double spare = energy + set.Sum(k => k.Gain) - set.Where(k => !k.X).Sum(k => k.Cost);
            bool pays = set.Where(k => !k.X).Sum(k => k.Cost) > energy;
            double Key(Cand k)
            {
                if (k.X || EndsTurn(k.Card)) return 9;
                if (k.Gain > 0 && pays) return -3;
                double dmg = k.Single + k.Aoe * enemies.Count;
                if (seqSlow && !seqTender) return dmg > 0 ? 1 + dmg / 1000 : k.Block > 0 ? 0.5 : 0;
                if (k.Vuln > 0) return -2;
                if (spare > 0 && Var(k.Card, "Cards") > 0) return -1;
                double w = dmg > 0 ? this["w_damage"] / 10 * Hits(k.Card) * (k.Aoe > 0 ? enemies.Count : 1) : 0;
                if (k.Block > 0 && VarRaw(k.Card, "Block") > 0) w += hpW;
                return w > 0 ? 1 - Math.Min(1, w) : 2;
            }
            return set.OrderBy(Key).ToList();
        }
        List<Cand> SeqValues(List<Cand> set) => SeqOrder(set).Select((k, i) =>
        {
            if (i == 0) return k;
            if (seqSlow) k = k with { Single = k.Single * (1 + 0.1 * i), Aoe = k.Aoe * (1 + 0.1 * i) };
            if (!seqTender) return k;
            double lose = i * Math.Max(1, Hits(k.Card));
            return k with { Single = k.Single > 0 ? Math.Max(0, k.Single - lose) : k.Single, Aoe = k.Aoe > 0 ? Math.Max(0, k.Aoe - lose) : k.Aoe,
                Block = k.Block > 0 && VarRaw(k.Card, "Block") > 0 ? Math.Max(0, k.Block - i) : k.Block };
        }).ToList();

        double Evaluate(List<Cand> set)
        {
            if ((seqTender || seqSlow) && set.Count > 1) set = SeqValues(set);
            if (vigor > 0 && set.Count(k => k.Vig > 0) > 1)
            {
                var vc = VigCarrier(set);
                set = set.Select(k => k.Vig <= 0 || ReferenceEquals(k, vc) ? k : k with { Single = k.Single * (1 - k.Vig), Aoe = k.Aoe * (1 - k.Vig) }).ToList();
            }
            double lg = cocoLive ? set.Sum(k => k.Live) : 0;
            if (cocoDep.Count > 0)
            {
                if (live0 <= 0 && lg <= 0 && set.Any(k => cocoDep.TryGetValue(k.Card, out var d) && d.Need)) return -1e9;
                if (lg > 0)
                    set = set.Select(k => !cocoDep.TryGetValue(k.Card, out var d) ? k : k with
                    {
                        Single = k.Single + d.Dmg + d.PerStack * lg, Block = k.Block + d.Block,
                    }).ToList();
            }
            if (coco && this["coco_seq"] > 0)
            {
                double mkS = set.Where(k => k.Card.Type != CardType.Attack).Sum(k => MajokaGain(k.Card));
                if (mkS > 0 && set.Any(k => k.Card.Type == CardType.Attack))
                {
                    double r = MajokaMul(majoka + mkS) / MajokaMul(majoka);
                    set = set.Select(k => k.Card.Type != CardType.Attack ? k : k with { Single = k.Single * r, Aoe = k.Aoe * r }).ToList();
                }
            }
            if (setBuff && set.Count > 1 && set.Where(k => k.Card.Type == CardType.Skill).Sum(k => MajokaGain(k.Card)) is var mkC && mkC > 0)
            {
                double r = MajokaMul(majoka + mkC) / MajokaMul(majoka);
                set = set.Select(k => k.Card.Type != CardType.Attack ? k : k with { Single = k.Single * r, Aoe = k.Aoe * r }).ToList();
            }
            double v = set.Sum(k => k.Other);
            if (hiro && this["hiro2_lab"] > 0 && set.Any(k => k.Card.GetType().Name == "LaboursOfHiro") && !HasPw(player.Creature, "LaboursOfHiroPower"))
                v += this["hiro2_lab"] * this["w_majoka"] * 10 * set.Where(k => k.Card.Type == CardType.Attack).Sum(k => k.Cost);
            if (nAcc)
            {
                double accAll = accNow + set.Where(k => NanokaRules.GivesAccurate(k.Card)).Sum(k => Var(k.Card, "AccuratePower"));
                if (accAll > 0)
                {
                    if (AccGun(set) is { } ag)
                    {
                        double f0 = 1 + accNow / 100, f1 = 1 + accAll / 100;
                        set = set.Select(k => !NanokaRules.IsGunAttack(k.Card) ? k : ReferenceEquals(k, ag)
                            ? k with { Single = k.Single * f1 / f0, Aoe = k.Aoe * f1 / f0 } : k with { Single = k.Single / f0, Aoe = k.Aoe / f0 }).ToList();
                    }
                    else v += this["nano_acc_carry"] * this["w_damage"] * accAll / 100 * accGun / 10.0;
                }
            }
            // the statuses are exhausted by TheHighPriestess of the same set: playing them too gains nothing
            if (isMago && this["mago_priest"] > 0 && set.Any(k => k.Card.GetType().Name == "TheHighPriestess"))
                v -= set.Where(k => k.Card.Type == CardType.Status).Sum(k => k.Other + 0.2);
            if (isMago && this["mago_setbuff"] > 0)
            {
                double sAdd = set.Sum(k => k.Card.TargetType == TargetType.Self ? Var(k.Card, "StrengthPower") : 0), mAdd = set.Sum(k => MajokaGain(k.Card));
                if (sAdd > 0 || mAdd > 0)
                {
                    double m0 = RelicRules.MajokaMultiplier(majoka), ratio = RelicRules.MajokaMultiplier(majoka + mAdd) / m0;
                    set = set.Select(k => k.Card.Type != CardType.Attack || k.Single + k.Aoe <= 0 ? k : k with
                    {
                        Single = k.Single > 0 ? (k.Single + sAdd * Hits(k.Card) * m0) * ratio : 0,
                        Aoe = k.Aoe > 0 ? (k.Aoe + sAdd * Hits(k.Card) * m0) * ratio : 0,
                    }).ToList();
                }
            }
            if (isMago && this["mago2_echo"] > 0 && set.FirstOrDefault(k => k.Card.GetType().Name == "Echoes") is { } ec && set.Sum(k => MajokaGain(k.Card)) is var mE && mE > 0)
            {
                int t0 = 1 + (int)(4 * Math.Min(1.0, majoka / 100.0)), t1 = 1 + (int)(4 * Math.Min(1.0, (majoka + mE) / 100.0));
                v += ec.Other * ((double)t1 / t0 - 1);
            }
            if (isMago && this["mago2_moon"] > 0 && set.Any(k => k.Card.GetType().Name == "TheMoon") && set.Any(k => Var(k.Card, "EnemyDoom") > 0))
            {
                double dAdd = set.Sum(k => Math.Max(0, Var(k.Card, "EnemyDoom")));
                bool mag = player.Deck.Cards.Any(k => k.GetType().Name == "TheMagician");
                set = set.Select(k =>
                {
                    if (k.Card.GetType().Name != "TheMoon") return k;
                    int dn = k.Target != null ? DoomOf(k.Target) : 0;
                    if (k.Target != null && HasPw(k.Target, "ArtifactPower")) return k;
                    double extra = (dn + dAdd) * (mag ? 1.5 : 1) - dn, pct = (double)k.Card.DynamicVars["ExtraDamage"].BaseValue / 100
                        * (DeckHas(k.Card, "TheSun") && DeckHas(k.Card, "TheStar") ? 2 : 1);
                    return k with { Single = k.Single + extra * pct * RelicRules.MajokaMultiplier(majoka) };
                }).ToList();
            }
            if (anan && this["anan_setbuff"] > 0 && set.Count > 1)
            {
                double mAdd = set.Where(k => k.Card.Type != CardType.Attack).Sum(k => MajokaGain(k.Card));
                if (mAdd > 0)
                {
                    double ratio = RelicRules.MajokaMultiplier(majoka + mAdd) / RelicRules.MajokaMultiplier(majoka);
                    if (ratio > 1) set = set.Select(k => k.Card.Type != CardType.Attack || k.Single + k.Aoe <= 0 ? k : k with { Single = k.Single * ratio, Aoe = k.Aoe * ratio }).ToList();
                }
            }
            if (echoCost > 0 && majoka < 100 && set.Count > 0 && majoka + set.Sum(k => MajokaGain(k.Card)) >= 100) v -= echoCost;
            if (worldCard != null)
            {
                bool played = set.Any(k => k.Card == worldCard);
                int pile = pcs.DrawPile.Cards.Count, left = pile, back = 0;
                foreach (var k in set)
                {
                    int dc = (int)LoopDraw(k.Card);
                    left -= dc;
                    if (k.Card.GetType().Name == "WheelOfFortune") back = Math.Max(back, Math.Min(dc, pcs.Hand.Cards.Count - set.Count - 1));
                }
                int T = 0;
                if (!played && set.Any(k => k.Card.GetType().Name == "TheFool")) T = left == 9 ? 1 : 0;   // that turn is auto-played, TheWorld (kept in hand) first
                else if (!played)
                    for (int b = 0; b <= back && T == 0; b++) T = WorldTurns(left + b, worldDraw);
                if (T > 0) v += this["mago8_world"] * 30 * Math.Pow(0.6, T - 1) * Math.Clamp((worldRem - T + 1) / 3.0, 0.1, 1);
                if (played && this["mago8_world_up"] > 0) v += 5 + this["mago8_world_up"] * Math.Clamp((worldRem - 2) / 4.0, 0, 1) * Math.Max(0, 1 - 0.25 * (turn - 1));
            }
            var nr = default(NoahRes);
            if (noah != null) { nr = noah.Eval(ref set); v += nr.Other; }
            double endBlk = mEndBlock + nr.EndBlock;
            double sherryCut = 1, sherryBlock = 0;
            if (sherry && this["sherry_seq"] > 0 && set.Count > 0) set = SherryRules.Sequence(set, player, energy, majoka, out sherryCut, out sherryBlock);
            double aoe = set.Sum(k => k.Aoe), single = set.Sum(k => k.Single), block = set.Sum(k => k.Block) + VirtualBlock + sherryBlock;
            double emaExtra = (emaOn || strangleG) && set.Count > 0 ? EmaRules.SetDamage(strangleP, set.Select(k => k.Card).ToList(), player, enemies) : 0;
            // 留能量（冰淇淋、漢娜「冰箱裡的能量」）：沒用完的能量帶到下回合 → 剩餘能量有價值
            if (energyCarry)
                v += this["energy_carry"] * this["w_energy"] * Math.Max(0, energy + set.Sum(k => k.Gain) - set.Where(k => !k.X).Sum(k => k.Cost) - (set.Any(k => k.X) ? energy : 0));
            // 保留牌：不打會留到下回合（一般牌會被棄掉）→ 現在打出要扣掉它下回合的預期價值
            if (this["retain_hold"] > 0)
                foreach (var k in set)
                    if (k.Card.Keywords.Contains(CardKeyword.Retain) && k.Card.Type is not (CardType.Status or CardType.Curse))
                        v -= this["retain_hold"] * (this["w_damage"] * (k.Single + k.Aoe * Math.Max(1, enemies.Count)) / 10.0 + hpW * Math.Min(k.Block, nextThreatSum));
            // 同組出牌先上易傷：其他攻擊的單體傷害 ×1.5（全體易傷時群傷也 ×1.5）

            // GateOfBabylon also replays the spears played before it this turn
            if (leiaGate && set.FirstOrDefault(k => k.Card.GetType().Name == "GateOfBabylon") is { } gate)
                single += set.Where(k => k.Card.GetType().Name == "SimpleSpear").Sum(k => k.Single + (gate.Card.IsUpgraded && !k.Card.IsUpgraded ? 25 : 0));
            // StarburstStream exhausts what is left in the hand: +1 damage a hit for each card, but the good ones are gone for this fight
            if (leiaBurst && set.FirstOrDefault(k => k.Card.GetType().Name == "StarburstStream") is { } sbc)
            {
                var rest = pcs.Hand.Cards.Where(k => set.All(q => !ReferenceEquals(q.Card, k))).ToList();
                single += burstPer * rest.Count;
                v -= burstLoss * rest.Sum(k => k.Type is CardType.Status or CardType.Curse ? -0.3 : Math.Max(0, CardValues.Quality(k)));
            }
            if (leiaUfo && enemies.Count > 0 && set.FirstOrDefault(k => k.Card.GetType().Name == "LookUfo") is { } ufo)   // none between the phases of Test Subject
            {
                bool on = HasPw(ufo.Target ?? enemies[0], "IncomeDamageMultiplyPower");
                single *= on ? 1.5 : 2;
                aoe *= enemies.Count == 1 ? (on ? 1.5 : 2) : 1;
            }
            if (set.Any(k => k.Vuln > 0))
            {
                var vc = set.Where(k => k.Vuln > 0).OrderByDescending(k => k.Vuln).First();
                single = set.Sum(k => k == vc ? k.Single : k.Single * 1.5);
                if (vc.Vuln == 2) aoe = set.Sum(k => k == vc ? k.Aoe : k.Aoe * 1.5);
                // ema_trial: Trial attacks are Unpowered, Vulnerable does not raise them
                if (emaOn && this["ema_trial"] > 0) single -= set.Where(k => k != vc && EmaRules.Unpowered(k.Card)).Sum(k => 0.5 * k.Single);
            }
            single += emaExtra;
            double hannaCut = 1, hannaBuffer = 0;
            if (hanna && set.Count > 0)
            {
                // Sherry first: the doubled attack is one of the set's own cards, before the shared multipliers
                double atkS = set.Where(k => k.Card.Type == CardType.Attack).Sum(k => k.Single), atkA = set.Where(k => k.Card.Type == CardType.Attack).Sum(k => k.Aoe);
                if (hP["hanna_sherry"] > 0 && HannaRules.Doubles(set.Select(k => k.Card), player))
                {
                    var bestA = set.Where(k => k.Card.Type == CardType.Attack && k.Single + k.Aoe > 0).MaxBy(k => k.Single + k.Aoe * enemies.Count);
                    if (bestA != null) { single += bestA.Single; aoe += bestA.Aoe; atkS += bestA.Single; atkA += bestA.Aoe; }
                    else if (!HasPw(player.Creature, "SherryPuppetPower")) v -= 1.5;   // nothing to double: the card would be wasted
                }
                if (hP["hanna_sewing"] > 0 && set.Any(k => k.Card.GetType().Name == "Sewing"))
                    v += hP["hanna_sewing"] * (pcs.Hand.Cards.Any(k => HannaRules.IsPuppet(k) && !set.Any(q => q.Card == k)) ? 0.2 : 1);
                if (hLoss != null && set.FirstOrDefault(k => k.Card.GetType().Name == "NoahPuppet") is { } np)
                    v -= hP["hanna_exh"] * HannaRules.ExhaustCost(hLoss, set.Select(k => k.Card).ToHashSet(), set.Count(k => k.Card.GetType().Name == "NoahPuppet"), np.Card.IsUpgraded);
                var hs = HannaRules.SetEffect(hP, set.Select(k => k.Card).ToList(), player);
                if (hs.mult > 1) { single += (hs.mult - 1) * atkS; aoe += (hs.mult - 1) * atkA; }
                aoe += hs.aoe; block += hs.block; hannaCut = hs.cut; hannaBuffer = hs.buffer;
            }
            aoe += nr.Aoe; block += nr.Block;
            if (clSet && set.Count > 0)
            {
                foreach (var (pd, pl) in clPan!) if (set.Count >= pl) aoe += pd * (1 + (set.Count - pl) / 5);
                if (clRegret > 0) v += hpW * clRegret * set.Count;
                if (set.Any(k => k.Card.GetType().Name == "Entrench")) block += player.Creature.Block + block;
                if (set.Any(k => k.Card.GetType().Name == "Prolong"))
                    v += 0.8 * hpW * Math.Min(player.Creature.Block + block, nextThreatSum) - (player.Creature.Block + block <= 0 ? 2 : 0);
            }
            bool mSlam = false;
            if (miria || mP != this)
            {
                // BodySlam is played after the block cards of the set: their block is damage too
                if (mP["miria_slam"] > 0 && set.Any(k => MiriaCard(k.Card, "BodySlam")))
                {
                    mSlam = true;
                    single += set.Where(k => !MiriaCard(k.Card, "BodySlam")).Sum(k => k.Block);
                }
                // UnjustSentence: powered attack damage to its target x2 this turn
                if (this["miria_sentence"] > 0 && set.Any(k => k.Card.GetType().Name == "UnjustSentence"))
                    single += this["miria_sentence"] * single;
                if (mP["miria_luck"] > 0 && set.FirstOrDefault(k => k.Card.GetType().Name == "LuckTransfer") is { } lt)
                {
                    double S(string n) => set.Where(k => k.Card.TargetType == TargetType.Self).Sum(k => Var(k.Card, n));
                    double mul = Math.Max(1, Var(lt.Card, "Multiplier"));
                    double turnsT = Math.Clamp(mRem, 1, 6);
                    double Dot(double a) { double sum = 0; for (int t = 0; t < (int)Math.Ceiling(turnsT) && a - t > 0; t++) sum += a - t; return sum; }
                    // Doom kills at HP <= stacks and stays: worth its stacks in damage; Unlucky hits every turn for the rest of the fight
                    double worth = mul * (mDoom + S("DoomPower")) + Dot(mul * (mPoison + S("PoisonPower"))) + Dot(mul * (mBurn + S("BurnPower")))
                                   + mul * (mUnlucky + S("UnluckyPower")) * turnsT;
                    double cap = lt.Target != null ? lt.Target.CurrentHp + lt.Target.Block : enemies.Select(e => e.CurrentHp + e.Block).DefaultIfEmpty(0).Max();   // a boss between two forms: nobody there
                    double soft2 = this["w_vuln"] * Math.Min(mul * (mVuln + S("VulnerablePower")), turnsT) + this["w_weak"] * Math.Min(mul * (mWeak + S("WeakPower")), turnsT);
                    v += mP["miria_luck"] * (this["w_damage"] * Math.Min(worth, cap) / 10.0 + soft2);
                    if (worth + soft2 <= 0) v -= 10;
                }
                if (mP["miria_bomb"] > 0 && set.FirstOrDefault(k => k.Card.GetType().Name == "BombDefusalMaster") is { } bd)
                {
                    int rem = (int)(energy + set.Sum(k => k.Gain) - set.Where(k => !k.X).Sum(k => k.Cost)) + (bd.Card.IsUpgraded ? 1 : 0);
                    int ti = Math.Max(0, bd.Target == null ? 0 : enemies.IndexOf(bd.Target));
                    v += mP["miria_bomb"] * hpW * rem * Math.Max(1, growth[ti].hits) * 0.7 * Math.Clamp(mRem, 1, 5);
                }
            }
            // hiro_seq: Majoka / Suspicion skills are played first and raise the attacks of the set
            if (hiro && this["hiro_seq"] > 0)
            {
                double mkS = set.Where(k => k.Card.Type != CardType.Attack).Sum(k => MajokaGain(k.Card));
                double sgS = set.Where(k => k.Card.Type != CardType.Attack).Sum(k => SusGain(k.Card));
                if ((mkS > 0 || sgS > 0) && set.Any(k => k.Card.Type == CardType.Attack))
                {
                    double m0 = MajokaMul(majoka), m1 = MajokaMul(majoka + mkS);
                    if (sgS > 0)
                    {
                        double susA = PowerAmt(player.Creature, "SusPower");
                        foreach (var k in set.Where(k => k.Card.Type == CardType.Attack && k.Single + k.Aoe > 0 && !IsDogCard(k.Card)))
                        {
                            double add = penOn ? Hits(k.Card) * sgS / 4.0 : 0;
                            if (k.Card.GetType().Name == "RonpaNikaidoHiro" && k.Card.DynamicVars.TryGetValue("ExtraDamage", out var xd))
                                add += (double)xd.BaseValue * (Math.Floor((susA + sgS + 1) / 2) - Math.Floor((susA + 1) / 2));
                            if (k.Aoe > 0) aoe += add * m0; else single += add * m0;
                        }
                    }
                    single *= m1 / m0; aoe *= m1 / m0;
                }
            }
            if (lifeOn)
            {
                double ls = lifeAmt + set.Sum(k => Var(k.Card, "LifeSentencePower"));
                if (ls > 0)
                {
                    double susE = susHere + set.Sum(k => SusGain(k.Card));
                    if (set.Any(k => k.Card.GetType().Name == "RonpaNikaidoHiro")) susE -= Math.Floor((susE + 1) / 2);
                    if (set.Any(k => k.Card.GetType().Name is "Accomplice" or "WitchesSabbath")) susE = 0;
                    foreach (var k in set.Where(k => k.Card.GetType().Name == "Perjury"))
                        susE -= Math.Min(susE, k.Card.DynamicVars.TryGetValue("SusPower", out var pj) ? (double)pj.BaseValue : 2);
                    block += ls * Math.Max(0, susE);
                }
            }
            if (stSeq && StancePlan(set) is { } sp1 && sp1.any)
            {
                single += sp1.dS; aoe += sp1.dA; block += sp1.dB;
                double rd = StanceDmg(sp1.end) / StanceDmg(curStance) - 1, rb = StanceBlk(sp1.end) / StanceBlk(curStance) - 1;
                v += this["hiro_stance_next"] * (rd * this["w_damage"] * nextDmg / Math.Max(0.1, look) / 10.0 + rb * hpW * Math.Min(nextBlock, nextThreatSum));
            }
            // stance_rule (Hiro): a Strike-Ten/Jin/Chi switches stance after its own hit -> the other cards of the set
            // (played after it) get the new stance's damage/block multiplier, and the stance stays for next turn
            if (stanceOn && set.Where(k => StanceOf(k.Card) is { } s0 && s0 != curStance).Select(k => StanceOf(k.Card)).Distinct().Count() == 1)
            {
                var sc = set.First(k => StanceOf(k.Card) is { } s1 && s1 != curStance);
                string ns = StanceOf(sc.Card)!;
                double rd = StanceDmg(ns) / StanceDmg(curStance), rb = StanceBlk(ns) / StanceBlk(curStance);
                double dS = set.Where(k => k != sc).Sum(k => k.Single), dA = set.Where(k => k != sc).Sum(k => k.Aoe), dB = set.Where(k => k != sc).Sum(k => k.Block);
                single += (rd - 1) * dS; aoe += (rd - 1) * dA; block += (rb - 1) * dB;
                v += this["stance_next"] * ((rd - 1) * this["w_damage"] * nextDmg / 10.0 + (rb - 1) * hpW * Math.Min(nextBlock, nextThreatSum));
            }
            if (rl.Any)
            {
                int atkN = 0, skN = 0, pwN = 0; double bMax = 0, bSum = 0;
                foreach (var k in set)
                {
                    if (k.Card.Type == CardType.Attack) atkN++; else if (k.Card.Type == CardType.Skill) skN++; else if (k.Card.Type == CardType.Power) pwN++;
                    if (rl.Vambrace && k.Card.Type is CardType.Attack or CardType.Skill && k.Block > 0) { bMax = Math.Max(bMax, k.Block); bSum += k.Block; }
                }
                if (rl.Vambrace && bSum > bMax) block -= (bSum - bMax) / 2;
                aoe += 5 * rl.Every(rl.Opener, skN, 3) + 8 * rl.Wisp * pwN;
                single += 6 * rl.Every(rl.Kusa, atkN, 3);
                double cardBlk = 4 * rl.Every(rl.Fan, atkN, 3) + rl.Wind * atkN + (pwN > 0 ? rl.Permafrost : 0);
                bool noBlk = player.Creature.Block + block + cardBlk <= 0;
                block += cardBlk;
                if (rl.Clasp > 0) block += rl.Clasp * Math.Max(0, pcs.Hand.Cards.Count - set.Count);
                if (rl.Ripple > 0 && atkN == 0) block += rl.Ripple;
                if (rl.Orichalcum > 0 && noBlk) block += rl.Orichalcum;
                v += rl.Next(this, atkN, skN, pwN, set.Count, energy + set.Sum(k => k.Gain) - set.Where(k => !k.X).Sum(k => k.Cost) - (set.Any(k => k.X) ? 99 : 0),
                    remAll ??= RemainingTurns(player, pcs, enemies));
            }
            // 擊殺模擬：群傷先套用，單體傷害依「威脅 / 剩餘 HP」高者優先集中
            // 硬化外殼：每回合最多失去 cap 點生命（格擋另計）
            var room = enemies.Select((e, i) => shellCap[i]).ToArray();
            // Intangible enemy (Test Subject's Nemesis every other turn): each hit deals 1 -> the set can take at most its number of hits
            if (this["enemy_intangible"] > 0)
            {
                double setHits = set.Where(k => k.Card.Type == CardType.Attack).Sum(k => Math.Max(1, Hits(k.Card)));
                for (int i = 0; i < enemies.Count; i++)
                    if (enemies[i].Powers.Any(pw => pw.GetType().Name == "IntangiblePower" && pw.Amount > 0)) room[i] = Math.Min(room[i], setHits);
            }
            // Vantom's Slippery (S stacks, x players): each damage instance takes at most 1 HP and uses a stack ->
            // HP the set can take = hits within the stacks + the share of damage carried by the hits after them
            if (this["enemy_slippery"] > 0)
            {
                double setHits = set.Where(k => k.Card.Type == CardType.Attack).Sum(k => Math.Max(1, Hits(k.Card)));
                double setDmg = set.Sum(k => k.Single + k.Aoe);
                for (int i = 0; i < enemies.Count; i++)
                    if (enemies[i].Powers.FirstOrDefault(pw => pw.GetType().Name == "SlipperyPower") is { Amount: > 0 } sl && setHits > 0)
                    {
                        room[i] = Math.Min(room[i], setHits <= sl.Amount ? setHits : sl.Amount + setDmg * (setHits - sl.Amount) / setHits);
                        // each stack stripped now lets a later hit land in full: value ~ (average hit damage - 1)
                        v += this["slip_strip"] * this["w_damage"] * Math.Min(setHits, sl.Amount) * Math.Max(0, setDmg / setHits - 1) / 10.0;
                    }
            }
            if (this["enemy_take_mul"] > 0)
                for (int i = 0; i < enemies.Count; i++) room[i] /= takeMul[i];
            var al = alCtx != null ? AlisaRules.Plan(aP, alCtx, set.Select(k => (k.Card, k.Target)).ToList(), enemies,
                (int)(energy + set.Sum(k => k.Gain) - set.Where(k => !k.X).Sum(k => k.Cost))) : null;
            if (al != null) { aoe += al.Aoe; single += al.Single; }
            var preDot = al != null ? preDot0.Select((d, i) => d + al.Pre[i]).ToArray() : preDot0;
            var hp = enemies.Select((e, i) => (e.CurrentHp <= preDot[i] ? 0 : (e.CurrentHp - preDot[i]) / takeMul[i] + e.Block) - Math.Min(aoe, room[i] + e.Block)).ToArray();
            // Phantasmal Gardener's Skittish: after the first attack card that gets through each turn it gains Amount Block,
            // so a set with two or more attack cards meets that Block on the later ones
            if (skittish.Any(x => x > 0) && set.Count(k => k.Single + k.Aoe > 0) >= 2)
                for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0) hp[i] += skittish[i];
            for (int i = 0; i < enemies.Count; i++) room[i] = Math.Max(0, room[i] - Math.Max(0, aoe - enemies[i].Block));
            double dealt = aoe * enemies.Count;
            var dmgTo = new double[enemies.Count];
            var order = Enumerable.Range(0, enemies.Count).Where(i => hp[i] > 0)
                .OrderBy(i => ill[i] ? 1 : 0).ThenBy(i => queenFirst != null && enemies[i] != queenFirst ? 1 : 0).ThenBy(i => minionLow[i] && hp[i] > single ? 1 : 0)
                .ThenByDescending(i => crabFocus ? -hp[i] : crabBal ? hp[i] : (threat[i] + soft[i] + 1) / Math.Max(1, hp[i])).ToList();
            double pool = single;
            // mago_doom_end: HP share of hp[i] (without block); an enemy whose HP falls to its Doom dies after its attack
            var doom = doomCur;
            if (doomOn && set.Count > 0)
            {
                doom = (double[])doomCur.Clone();
                foreach (var k in set)
                {
                    double add = Var(k.Card, "EnemyDoom"); bool dm = add > 0;
                    if (!dm && k.Card.GetType().Name == "TheTower") add = Var(k.Card, "DoomPower");
                    if (add <= 0) continue;
                    for (int i = 0; i < doom.Length; i++)
                        if (!HasPw(enemies[i], "ArtifactPower")) doom[i] = (doom[i] + add) * (dm && deckMagician ? 1.5 : 1);
                }
            }
            double[]? blkLeft = doomOn ? enemies.Select((e, i) => Math.Max(0, e.Block - aoe)).ToArray() : null;
            double starMul = starOn ? starNow + set.Where(k => k.Card.GetType().Name == "TheStar").Sum(k => Var(k.Card, "ReflectMultiplier")) : 0;
            bool Doomed(int i) => doomOn && hp[i] > 0 && doom[i] > 0 && hp[i] - blkLeft![i] <= doom[i] / takeMul[i]
                || starMul > 0 && hp[i] > 0 && threat[i] > 0 && hp[i] - (blkLeft?[i] ?? Math.Max(0, enemies[i].Block - aoe - dmgTo[i])) <= (starMul * threat[i] + doom[i]) / takeMul[i]
                   && !enemies[i].Powers.Any(pw => pw.GetType().Name is "IntangiblePower" or "SlipperyPower" or "HardToKillPower" or "HardenedShellPower");
            if (doomOn)
            {
                // full kill when the pool reaches it, else just enough to bring it under its Doom
                foreach (var i in order)
                {
                    if (pool <= 0) break;
                    double lim = room[i] + enemies[i].Block;
                    double full = Math.Min(hp[i], lim);
                    double need = pool >= hp[i] && lim >= hp[i] ? hp[i] : doom[i] <= 0 ? full : Doomed(i) ? 0 : Math.Min(lim, Math.Max(0, hp[i] - doom[i] / takeMul[i]));
                    double use0 = Math.Min(pool, need);
                    hp[i] -= use0; pool -= use0; dealt += use0; dmgTo[i] += use0; blkLeft![i] = Math.Max(0, blkLeft[i] - use0);
                    if (!double.IsInfinity(room[i])) room[i] -= use0;
                }
            }
            foreach (var i in order)
            {
                if (pool <= 0) break;
                double use = Math.Min(pool, Math.Min(hp[i], room[i] + enemies[i].Block));
                if (doomOn) blkLeft![i] = Math.Max(0, blkLeft[i] - use);
                hp[i] -= use; pool -= use; dealt += use; dmgTo[i] += use;
                if (!double.IsInfinity(room[i])) room[i] -= use;
            }
            // Jigai: N unblockable damage at the start of the enemy turn, before its move
            if (ananJigai)
                for (int i = 0; i < enemies.Count; i++)
                {
                    if (hp[i] <= 0) continue;
                    double jn = 0;
                    foreach (var k in set) if (k.Target == enemies[i] && k.Card.GetType().Name == "Jigaishiro") jn += Var(k.Card, "JigaiPower");
                    if (jn + jigaiNow[i] <= 0) continue;
                    double body = Math.Min(hp[i], hp[i] - Math.Max(0, enemies[i].Block - aoe - dmgTo[i]));
                    dealt += Math.Min(jn, body);
                    if (body <= jn + jigaiNow[i]) hp[i] = 0;
                    else hp[i] -= jn;
                }
            // Engine: when the last primary enemy dies and only secondary enemies (Minion: KinFollower, ...) are left, they die too.
            // So killing the leader (KinPriest) ends the combat; the kill math used to keep the followers' attacks coming.
            if ((this["leader_end"] > 0 || this["b2_queen"] > 0 && enemies.Any(e => e.Monster?.GetType().Name == "Queen")) && enemies.Count > 0)
            {
                bool anyPrimary = false, primaryAlive = false;
                for (int i = 0; i < enemies.Count; i++)
                    if (!enemies[i].IsSecondaryEnemy) { anyPrimary = true; if (hp[i] > 0) primaryAlive = true; }
                if (anyPrimary && !primaryAlive)
                    for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0) hp[i] = 0;
            }
            // Coco: the turn-end live-stream damage (random enemy = the only one left) comes before the enemy turn
            if (coco && this["coco_live_end"] > 0 && live0 + set.Sum(k => k.Live) is var liveNow && liveNow > 0)
            {
                int left = -1, cnt = 0;
                for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0) { left = i; cnt++; }
                if (cnt == 1 && hp[left] * takeMul[left] <= liveNow && room[left] >= hp[left] * takeMul[left]
                    && !enemies[left].Powers.Any(pw => pw.GetType().Name is "IntangiblePower" or "SlipperyPower" && pw.Amount > 0)) hp[left] = 0;
            }
            if (al != null)
                for (int i = 0; i < enemies.Count; i++) dealt += Math.Min(al.Pre[i], Math.Max(0, enemies[i].CurrentHp - preDot0[i]));
            bool broke = false;   // b1_break: the phase change stuns the enemy, its move this turn does not come
            if (this["b1_break"] > 0 && enemies.Count == 1 && hp[0] > 0)
            {
                var be = enemies[0];
                int thr = Math.Max(HasPwAmt(be, "PlowPower"), HasPwAmt(be, "ShriekPower"));
                broke = thr > 0 && be.CurrentHp > thr && Math.Min(be.CurrentHp - preDot[0], hp[0] * takeMul[0]) <= thr;
            }
            if (clBomb > 0)
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && !enemies[i].Powers.Any(pw => pw.GetType().Name is "IntangiblePower" or "SlipperyPower" && pw.Amount > 0))
                    {
                        double bd = Math.Min(clBomb / takeMul[i], room[i]);
                        dealt += Math.Min(bd, hp[i]); hp[i] = Math.Max(0, hp[i] - bd);
                    }
            if (rl.Calendar > 0) for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0) hp[i] = Math.Max(0, hp[i] - Math.Min(rl.Calendar / takeMul[i], room[i]));
            if (rl.Parry && player.Creature.Block + block >= 10)
            {
                int living = 0, li = -1;
                for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0) { living++; li = i; }
                if (living == 1 && hp[li] * takeMul[li] <= 6 && room[li] >= hp[li]) hp[li] = 0;
                else if (living > 0) v += this["w_damage"] * 0.6;
            }
            int kills = 0, doomKills = 0; double incoming = 0;
            // noah_endkill: n end-of-turn orb hits of p each on random living enemies, before the enemies act
            double nEndCut = 0;
            if (nr.EndHits > 0 && nr.EndHit > 0)
            {
                int living = hp.Count(h => h > 0);
                for (int i = 0; i < enemies.Count; i++)
                {
                    if (hp[i] <= 0 || enemies[i].Powers.Any(pw => pw.GetType().Name is "IntangiblePower" or "SlipperyPower" or "ArtifactPower" or "HardenedShellPower")) continue;
                    double pk = NoahPlan.Tail(nr.EndHits, (int)Math.Ceiling(hp[i] * takeMul[i] / nr.EndHit), 1.0 / living);
                    if (pk >= 0.999) { hp[i] = 0; continue; }
                    if (pk <= 0.02) continue;
                    v += pk * this["w_kill"] * ((ill[i] ? 0 : 1) + (threat[i] + soft[i]) / 10.0);
                    nEndCut += pk * threat[i];
                }
            }
            // 回合結束時的朝向：組合中有打向某側的牌 → 依排序，最後打向「應面對的那側」（faceSide）；否則維持目前朝向
            int endFacing = facing;
            if (facing != 0)
            {
                if (set.Any(k => k.Target != null && Side(k.Target) == faceSide)) endFacing = faceSide;
                else if (set.Any(k => k.Target != null && Side(k.Target) == -faceSide)) endFacing = -faceSide;
            }
            bool noAttack = this["dark_sight"] > 0 && set.Any(k => k.Card.GetType().Name == "DarkSight");
            // ravenous_rule (user 12/12 F9 Corpse Slugs): any enemy death stuns every other Ravenous enemy (its move this turn
            // is replaced; it gains Strength, which comes with every death anyway) -> a kill also cancels their attacks
            bool ravStun = this["ravenous_rule"] > 0 && Enumerable.Range(0, enemies.Count).Any(i => hp[i] <= 0);
            for (int i = 0; i < enemies.Count; i++)
            {
                if (ravStun && hp[i] > 0 && HasPw(enemies[i], "RavenousPower")) continue;
                if (al != null && al.Stun == i && hp[i] > 0) continue;
                if (broke && hp[i] > 0) continue;
                if (hp[i] <= 0)
                {
                    kills++; v += this["w_kill"] * ((ill[i] ? 0 : 1) + (threat[i] + soft[i]) / 10.0);
                    // 螃蟹之怒：另一個部位還活著 → 它獲得 +5 力量與 99 格擋
                    if (crabBal && HasPw(enemies[i], "CrabRagePower") && Enumerable.Range(0, enemies.Count).Any(j => j != i && hp[j] > 0 && HasPw(enemies[j], "CrabRagePower")))
                        v -= this["crab_kill_pen"];
                }
                else if (Doomed(i))
                {
                    doomKills++; v += this["w_kill"] * (ill[i] ? 0 : 1);
                    if (!noAttack) incoming += facing != 0 && side[i] != 0 ? rawThreat[i] * (side[i] == endFacing ? 1.0 : 1.5) : threat[i];
                }
                else if (!noAttack) incoming += facing != 0 && side[i] != 0 ? rawThreat[i] * (side[i] == endFacing ? 1.0 : 1.5) : threat[i];
            }
            if (taintHits != null && !noAttack)
            {
                double tn = set.Sum(k => EncounterRules.TaintOf(k.Card));
                if (tn > 0) for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0) incoming += tn * taintHits[i];
            }
            // Brainwash: our extra turn comes before the enemies act, and this turn's block is gone by then
            if (ananExtra && (ananExtraNow || set.Any(k => k.Card.GetType().Name == "Brainwash"))) incoming = 0;
            if (anan && this["anan2_book"] > 0 && set.Count > 0)
            {
                if (set.Any(k => k.Card.GetType().Name == "PageYogSothoth")) incoming = 0;
                foreach (var k in set) if (k.Card.GetType().Name == "PageNyarlathotep") v += this["w_damage"] * 0.5 * set.Where(q => q != k && (q.Target == k.Target || q.Aoe > 0)).Sum(q => q.Single + q.Aoe) / 10.0;
            }
            if (mSlam && mVuln <= 0) incoming *= 1.5;   // BodySlam makes us Vulnerable before the enemy turn
            double thornsBack = miria && this["miria_thorns"] > 0 ? ThornsBack(set, enemies) : 0;
            double mThorns = isMago && this["mago2_thorns"] > 0 ? ThornsBack(set, enemies) : 0;
            if (mThorns > 0)
            {
                if (mThorns - player.Creature.Block - block >= player.Creature.CurrentHp) return v - this["plan_lethal_penalty"];
                incoming += mThorns;
            }
            if (thornsBack > 0 && thornsBack - player.Creature.Block >= player.Creature.CurrentHp) return v - this["plan_lethal_penalty"];
            // Test Subject's Adaptable: "killing" it only starts its next form (it respawns instead of attacking) -> not the end of the combat
            if (enragePen > 0 && kills == enemies.Count) v += enragePen * set.Count(k => k.Card.Type == CardType.Skill);
            if (noFinish && kills == enemies.Count) return v - 1000;
            if (enemies.Count > 0 && kills == enemies.Count && !(adaptable && this["adapt_rule"] > 0)) return v + 100 + this["w_damage"] * dealt / 10.0; // 本回合結束戰鬥
            if (doomKills > 0 && kills + doomKills == enemies.Count && !(adaptable && this["adapt_rule"] > 0)) v += this["mago_doom_win"];
            // 擊暈（等於少挨一回合攻擊）：鑽地（Tunneler）格擋被全部打掉；失衡（BowlbugRock）攻擊被完全格擋
            if (this["w_stun"] > 0)
            {
                bool allBlocked = player.Creature.Block + block >= incoming && incoming > 0;
                for (int i = 0; i < enemies.Count; i++)
                {
                    if (hp[i] <= 0) continue;
                    var e = enemies[i];
                    if (burrowed[i] && e.Block > 0 && aoe + dmgTo[i] >= e.Block)
                        v += this["w_stun"] * hpW * Math.Max(threat[i], nextThreat[i]);
                    if (imbalanced[i] && threat[i] > 0 && allBlocked)
                        v += this["w_stun"] * hpW * Math.Max(threat[i], nextThreat[i]);
                    if (meruru && this["meruru_beast"] > 0 && e.Powers.FirstOrDefault(pw => pw.GetType().Name == "PlowPower") is { Amount: > 0 } plowM
                        && e.CurrentHp > plowM.Amount)
                        v += this["meruru_beast"] * (e.CurrentHp - Math.Max(hp[i], plowM.Amount)) / 10.0;
                    // Ceremonial Beast's Plow: dropping it to Plow HP or below stuns it and strips all its Strength
                    if (this["plow_rule"] > 0 && e.Powers.FirstOrDefault(pw => pw.GetType().Name == "PlowPower") is { Amount: > 0 } plow
                        && e.CurrentHp > plow.Amount && hp[i] <= plow.Amount)
                    {
                        int str = e.Powers.FirstOrDefault(pw => pw.GetType().Name == "StrengthPower")?.Amount ?? 0;
                        v += this["plow_rule"] * ((broke ? 0 : this["w_stun"]) * hpW * Math.Max(threat[i], nextThreat[i]) + hpW * Math.Max(0, str) * 3);
                    }
                }
            }
            // Slumbering Beetle (Slumber S): -1 per enemy turn and per damage instance that gets through its block; Rollout starts S+1
            // enemy turns from now when left alone, but on the next-but-one turn when woken by hits -> each unblocked hit costs a free turn
            // Poison / Burn tick as Unblockable damage at the start of the enemy turn: each tick also takes a stack (ignoring Plating),
            // so a new DoT makes Slumber drop 2 per enemy turn -> about S/2 free turns lost (slumber_dot)
            if (this["slumber_rule"] > 0)
            {
                double sHits = set.Where(k => k.Card.Type == CardType.Attack).Sum(k => Math.Max(1, Hits(k.Card)));
                double sDmg = set.Sum(k => k.Single + k.Aoe);
                for (int i = 0; i < enemies.Count; i++)
                {
                    if (hp[i] <= 0) continue;
                    var e = enemies[i];
                    if (e.Powers.FirstOrDefault(pw => pw.GetType().Name == "SlumberPower") is not { Amount: > 1 } slum) continue;
                    double through = sHits > 0 ? aoe + dmgTo[i] - e.Block : 0;
                    double hitLost = through <= 0 ? 0 : Math.Min(slum.Amount - 1, Math.Ceiling(through / Math.Max(1, sDmg / sHits)));
                    double dotLost = 0;
                    if (this["slumber_dot"] > 0 && !e.Powers.Any(pw => pw.GetType().Name is "PoisonPower" or "BurnPower")
                        && set.Any(k => (Var(k.Card, "PoisonPower") > 0 || Var(k.Card, "BurnPower") > 0)
                            && (k.Target == e || k.Card.TargetType == TargetType.AllEnemies)))
                        dotLost = Math.Floor((slum.Amount - hitLost) / 2);
                    double lost = Math.Min(slum.Amount - 1, hitLost + this["slumber_dot"] * dotLost);
                    if (lost <= 0) continue;
                    int str = e.Powers.FirstOrDefault(pw => pw.GetType().Name == "StrengthPower")?.Amount ?? 0;
                    v -= this["slumber_rule"] * hpW * lost * (18 + Math.Max(0, str));
                }
            }
            // 會成長的敵人：預估還要 T 回合才殺得掉，期間每回合多 growth 力量 × 段數 → 額外傷害 g·h·T(T+1)/2（早點打它，代價就小）
            if (cocoRace)
            {
                double rate = Math.Max(6, nextDmg / Math.Max(0.1, look));
                for (int i = 0; i < enemies.Count; i++)
                {
                    if (hp[i] <= 0 || ill[i] || Doomed(i)) continue;
                    double g = growth[i].growth, need = hp[i];
                    if (enemies[i].Powers.FirstOrDefault(pw => pw.GetType().Name == "PlowPower") is { Amount: > 0 } plw) { g = Math.Max(g, 2); need = hp[i] - plw.Amount / takeMul[i]; }
                    if (g <= 0 || need <= 0) continue;
                    double T = Math.Min(10, need / rate);
                    v -= this["coco_race"] * hpW * (Math.Max(0, Math.Max(threat[i], nextThreat[i]) - nextBlock) * T + g * growth[i].hits * T * T / 2);
                }
            }
            else if (this["w_growth"] > 0)
            {
                double rate = Math.Max(6, dealt);
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && !ill[i] && growth[i].growth > 0 && !Doomed(i))
                    {
                        double T = Math.Min(5, Math.Ceiling(hp[i] / rate));
                        v -= this["w_growth"] * hpW * growth[i].growth * growth[i].hits * T * (T + 1) / 2;
                    }
            }
            // 兩回合前瞻：我方下回合先出手 → 用剩餘血量模擬下回合擊殺；殺得掉的敵人不計下回合威脅。
            // 本組留到下回合的易傷（≥2 層）使下回合對其傷害 ×1.5、力量使每張攻擊 +力量；留下的虛弱使威脅 ×0.75
            bool[] deadNext = new bool[enemies.Count];
            if (look > 0)
            {
                double str = set.Sum(k => k.Card.TargetType == TargetType.Self ? Var(k.Card, "StrengthPower") : 0);
                double pool2 = nextDmg + str * nextAttacks;
                bool VulnNext(int i) => HasPwAmt(enemies[i], "VulnerablePower") >= 2 && this["enemy_take_mul"] <= 0
                    || set.Any(k => Var(k.Card, "VulnerablePower") >= 2 && (FxT(k.Card) == TargetType.AllEnemies || k.Target == enemies[i]));
                var ord2 = Enumerable.Range(0, enemies.Count).Where(i => hp[i] > 0 && !ill[i])
                    .OrderByDescending(i => (nextThreat[i] + threat[i] + 1) / Math.Max(1, hp[i] / (VulnNext(i) ? 1.5 : 1))).ToList();
                foreach (var i in ord2)
                {
                    if (Doomed(i)) { deadNext[i] = true; continue; }
                    double need = Math.Max(0, hp[i] - (al?.Tick2[i] ?? 0)) / (VulnNext(i) ? 1.5 : 1);
                    if (need <= pool2) { pool2 -= need; deadNext[i] = true; }
                }
            }
            // 下回合威脅：存活敵人的下一招預期傷害（蓄力後重擊的敵人會被優先處理）
            if (this["w_next_threat"] > 0)
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && !ill[i])
                    {
                        double nt = nextThreat[i];
                        if (Doomed(i)) continue;
                        if (look > 0)
                        {
                            if (deadNext[i]) nt *= 1 - look;
                            else if (HasPwAmt(enemies[i], "WeakPower") < 2 && set.Any(k => Var(k.Card, "WeakPower") >= 2 && (FxT(k.Card) == TargetType.AllEnemies || k.Target == enemies[i]))) nt *= 1 - 0.25 * look;
                        }
                        v -= this["w_next_threat"] * hpW * nt;
                    }
            // DefensiveStance: every sword technique played takes 20% off the hits until next turn (the power itself is played first)
            if (stanceStacks >= 0)
            {
                double st = stanceStacks + set.Count(k => k.Card.GetType().Name == "DefensiveStance");
                if (st > 0) incoming *= Math.Pow(0.8, st * set.Count(k => SwordCards.Contains(k.Card.GetType().Name)));
            }
            double gaze = set.Sum(k => k.Cut);
            if (gaze > 0)
            {
                // a killed target no longer attacks: nothing left to cut
                int gi = enemies.IndexOf(set.First(k => k.Cut > 0).Target!);
                if (this["hiro2_weak"] > 0 && !ananJigai)
                {
                    for (int i = 0; i < enemies.Count; i++)
                    {
                        if (hp[i] <= 0) continue;
                        var on = set.Where(k => k.Cut > 0 && k.Target == enemies[i]).ToList();
                        if (on.Count == 0) continue;
                        // Weak does not add up: only the best of the cards whose cut is Weak alone counts
                        bool WeakOnly(Cand k) => Var(k.Card, "WeakPower") > 0 && Var(k.Card, "StrengthLoss") + Var(k.Card, "EnemyStrengthLoss") <= 0;
                        double ci = on.Where(k => !WeakOnly(k)).Sum(k => k.Cut) + on.Where(WeakOnly).Select(k => k.Cut).DefaultIfEmpty(0).Max();
                        incoming = Math.Max(0, incoming - Math.Min(ci, threat[i]));
                    }
                }
                else if (ananJigai)
                {
                    for (int i = 0; i < enemies.Count; i++)
                        if (hp[i] > 0 && set.Where(k => k.Target == enemies[i]).Sum(k => k.Cut) is var ci && ci > 0) incoming = Math.Max(0, incoming - Math.Min(ci, threat[i]));
                }
                else if (gi >= 0 && hp[gi] > 0) incoming = Math.Max(0, incoming - Math.Min(gaze, threat[gi]));
            }
            if (hannaCut < 1) incoming *= hannaCut;
            if (hannaBuffer > 0)
            {
                double big = 0;
                for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0 && threat[i] > 0) big = Math.Max(big, threat[i] / Math.Max(1.0, growth[i].hits));
                incoming = Math.Max(0, incoming - big * hannaCut);
            }
            incoming = Math.Max(0, incoming - nEndCut);
            incoming *= sherryCut;
            if (hiro && this["hiro2_cards"] > 0 && set.Any(k => k.Card.GetType().Name == "MusouKen")) incoming *= 0.5;
            double endTaken = 0, blkAll = player.Creature.Block + block;
            if (endDmg > 0) { endTaken = Math.Max(0, endDmg - blkAll); blkAll = Math.Max(0, blkAll - endDmg); }
            double taken = Math.Max(0, incoming - blkAll - endBlk);
            if (sanity2 > 0 && taken > 15 && set.Any(k => k.Card.GetType().Name == "PageCthulhu")) taken = 15;
            if (nr.Liquid > 0 && taken > 0)
            {
                double ab = Math.Min(taken, nr.Liquid);
                taken -= ab; v -= 0.3 * hpW * ab;
            }
            if (isMago && this["mago_fool"] > 0 && set.Any(k => k.Card.GetType().Name == "TheFool") && !HasPw(player.Creature, "TheFoolPower"))
            {
                double nxt = 0;
                for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0 && !Doomed(i)) nxt += nextThreat[i];
                v -= this["mago_fool"] * Math.Min(1.5, nxt / Math.Max(1, player.Creature.CurrentHp - taken));
            }
            // Scroll of Biting's PaperCuts: each unblocked powered hit also costs Amount max HP for the rest of the run
            if (this["paper_rule"] > 0 && taken > 0 && !noAttack)
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && threat[i] > 0 && enemies[i].Powers.FirstOrDefault(pw => pw.GetType().Name == "PaperCutsPower") is { Amount: > 0 } pc)
                        v -= this["paper_rule"] * hpW * pc.Amount * growth[i].hits;
            // Test Subject form 2's PainfulStabs: each unblocked hit shuffles a Wound into the deck (clogs later draws) -> ~2 HP per hit
            if (this["stabs_rule"] > 0 && taken > 0 && !noAttack)
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && threat[i] > 0 && HasPw(enemies[i], "PainfulStabsPower"))
                        v -= this["stabs_rule"] * hpW * 2 * growth[i].hits;
            // Fossil Stalker's Suck: each hit that gets through gives it Amount Strength -> every later hit (about 3 more attack
            // turns) hurts Amount more
            if (this["suck_rule"] > 0 && taken > 0 && !noAttack)
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && threat[i] > 0 && enemies[i].Powers.FirstOrDefault(pw => pw.GetType().Name == "SuckPower") is { Amount: > 0 } sk)
                        v -= this["suck_rule"] * hpW * sk.Amount * growth[i].hits * 3 * growth[i].hits;
            // 下回合致死風險：下回合仍存活敵人的威脅 − 我方下回合預期格擋 ≥ 本回合後剩餘生命 → 扣分（傾向先殺／削弱會出大招的敵人）
            if (this["next_lethal"] > 0 && look > 0)
            {
                double nt2 = 0;
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && !ill[i] && !deadNext[i])
                    {
                        double t = nextThreat[i];
                        if (HasPwAmt(enemies[i], "WeakPower") < 2 && set.Any(k => Var(k.Card, "WeakPower") >= 2 && (FxT(k.Card) == TargetType.AllEnemies || k.Target == enemies[i]))) t *= 0.75;
                        nt2 += t;
                    }
                double hpAfter = player.Creature.CurrentHp - taken;
                if (hpAfter > 0 && nt2 - nextBlock >= hpAfter) v -= this["next_lethal"];
            }
            if (l9Counter > 0)
            {
                double blk = Math.Min(incoming, player.Creature.Block + block);
                if (blk > 0) v += this["w_damage"] * (1 + mastery) * (l9Slope * blk + l9Flat * l9Hits * blk / Math.Max(1, incoming)) / 10.0;
            }
            else if (rapier > 0) v += this["w_damage"] * rapier * (1 + mastery) * Math.Min(incoming, player.Creature.Block + block) / 10.0;
            // the counter lands on the attacker during its attack: a last enemy within its damage dies there
            if (rapier > 0 && leia && this["leia_counter"] > 0 && taken < lethalHp && enemies.Count - kills == 1)
                for (int i = 0; i < enemies.Count; i++)
                    if (hp[i] > 0 && threat[i] > 0 && !adaptable && hp[i] <= rapier * (1 + PowerAmt(player.Creature, "RapierMasteryPower")) * Math.Min(incoming, player.Creature.Block + block))
                        v += this["leia_counter"] * (this["w_kill"] * (1 + threat[i] / 10.0) + this["w_next_threat"] * hpW * nextThreat[i]);
            double wasted = Math.Max(0, block - Math.Max(0, incoming + endDmg - player.Creature.Block - endBlk));
            int fireballs = fireball;
            if (al != null)
            {
                v += AlisaRules.Later(aP, alCtx!, al, hp, hpW, player);
                if (aP["alisa_swarm"] > 0) fireballs = Math.Clamp(fireball + al.Swarm, 0, 12);
            }
            if (fireballs > 0 && taken > 0)
            {
                int stacks = Math.Min(fireballs, (int)Math.Ceiling(taken / 3.0));
                double absorbed = Math.Min(taken, stacks * 3.0);
                taken -= absorbed;
                v -= this["fireball_cost"] * stacks;
            }
            if (taken > 0 && !noAttack && (rl.Rod || rl.Remnant < double.PositiveInfinity))
            {
                double hitsR = 0;
                for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0 && threat[i] > 0) hitsR += Math.Max(1, growth[i].hits);
                if (rl.Rod && hitsR > 0 && incoming > 0) taken = Math.Max(0, taken - Math.Min(hitsR, Math.Ceiling(taken / (incoming / hitsR))));
                taken = Math.Min(taken, rl.Remnant);
            }
            if (guardHeal > 0 && (noAttack || taken <= 0)) v += this["nano_safe"] * hpW * guardHeal;
            double toGuard = Math.Min(taken, guardHp);
            if (toGuard > 0) { taken -= toGuard; v += -this["guard_cost"] * hpW * toGuard + guardMajoka; }
            if (dogOn && taken > 0 && !noAttack)
            {
                double dg = dogGuard + set.Sum(k => Var(k.Card, "Summon") * (k.Card.GetType().Name == "Accomplice" ? PowerAmt(player.Creature, "SusPower") : 1));
                double toDog = Math.Min(taken, dg);
                // dog HP lost = dog damage lost later (while it is ammunition), else a cheap shield
                if (toDog > 0) { taken -= toDog; v -= this["dog_cost"] * (dogAmmo ? 1.0 : 0.3) * this["w_damage"] * toDog / 10.0; }
            }
            if (hiroDog)
            {
                double dg = DogHp(pcs) + set.Sum(k => Var(k.Card, "Summon") * (k.Card.GetType().Name == "Accomplice" ? susHere : 1));
                if (dg > 0)
                {
                    double toDog = noAttack ? 0 : Math.Min(taken, dg);
                    taken -= toDog;
                    double left = dg - toDog;
                    if (toDog > 0 && left <= 0 && this["hiro2_lab"] > 0
                        && (HasPw(player.Creature, "LaboursOfHiroPower") || set.Any(k => k.Card.GetType().Name == "LaboursOfHiro")))
                        v += this["hiro2_lab"] * this["w_str"] * 3;
                    v += this["hiro_dog_keep"] * this["w_hp_taken"] * Math.Min(left, 40);
                    if (hiroAmmo) v += this["hiro_dog_ammo"] * this["w_damage"] * left / 10.0;
                }
            }
            bool hiroRevived = false;
            if (hiro && this["hiro_revive"] > 0 && taken >= player.Creature.CurrentHp && !noAttack
                && (loopUp || set.Any(k => k.Card.GetType().Name == "DeathLoop")))
            {
                double mkEnd = majoka + set.Sum(k => MajokaGain(k.Card));
                double heal = Math.Max(1, player.Creature.MaxHp * Math.Min(100, mkEnd) / 100.0);
                int hitsIn = 0;
                for (int i = 0; i < enemies.Count; i++) if (hp[i] > 0 && threat[i] > 0) hitsIn += Math.Max(1, growth[i].hits);
                double rest = (taken - player.Creature.CurrentHp) * (hitsIn <= 1 ? 0 : 1 - 1.0 / hitsIn);
                hiroRevived = true;
                if (rest >= heal) v -= this["plan_lethal_penalty"];
                taken = player.Creature.CurrentHp + rest;
            }
            taken += endTaken;
            if (this["b8_eblock"] > 0)
                for (int i = 0; i < enemies.Count; i++)
                    if (enemies[i].Block > 0 && hp[i] > 0 && !burrowed[i] && !HasPw(enemies[i], "BarricadePower"))
                        dealt -= this["b8_eblock"] * Math.Min(enemies[i].Block, aoe + dmgTo[i]);
            if (h8Best > 0 && taken > endTaken && !noAttack && (h8Wall || set.Any(k => k.Card.GetType().Name == "Wall")))
            {
                // Wall: every unblocked point is Vigor for each hit of the next attack (Vigor already held is spent first)
                double foesLeft = 0;
                for (int i = 0; i < enemies.Count; i++) foesLeft += Math.Max(0, hp[i]);
                v += this["hiro8_wall"] * this["w_damage"] * Math.Min(foesLeft, (taken - endTaken) * h8Best) / 10.0;
            }
            if (h8Pen > 0)
            {
                double after = player.Creature.CurrentHp - taken, mh = Math.Max(1, player.Creature.MaxHp);
                if (after <= 0) after = mh * Math.Min(100, majoka + set.Sum(k => MajokaGain(k.Card))) / 100.0;
                double B(double h) => h / mh < 0.2 ? 2 * h8Pct : h / mh < 0.5 ? h8Pct : 0;
                v += h8Pen * this["w_damage"] * nextDmg / Math.Max(0.1, look) * (B(after) - B(player.Creature.CurrentHp)) / (1 + B(player.Creature.CurrentHp)) / 10.0;
            }
            v += this["w_damage"] * dealt / 10.0 - hpW * taken + this["w_block_excess"] * wasted / 10.0;
            if (raceK > 0) v += raceK * hpW * dealt;
            // deathloop_rule (Hiro): playing DeathLoop now (+50 Majoka) means a lethal hit revives at min(Majoka,100)% max HP
            double lethalSet = lethalHp;
            if (this["deathloop_rule"] > 0 && !player.Creature.Powers.Any(pw => pw.GetType().Name == "DeathLoopPower")
                && set.Any(k => k.Card.GetType().Name == "DeathLoop"))
                lethalSet += Math.Max(1, player.Creature.MaxHp * Math.Min(100, majoka + 50) / 100.0);
            // gambit_rule: TheGambitPower (stays all combat) kills on any unblocked attack damage -> 1 HP is lethal;
            // playing TheGambit now also risks every later turn (gambit_risk x lethal penalty per expected extra turn)
            if (this["gambit_rule"] > 0)
            {
                bool playsGambit = set.Any(k => k.Card.GetType().Name == "TheGambit");
                if ((gambitOn || playsGambit) && !noAttack) lethalSet = Math.Min(lethalSet, 1);
                if (playsGambit && !gambitOn)
                    v -= this["plan_lethal_penalty"] * Math.Min(1, this["gambit_risk"] * Math.Max(0, (remAll ??= RemainingTurns(player, pcs, enemies)) - 1));
            }
            if (nr.Heal > 0)
            {
                double nh = Math.Min(nr.Heal, player.Creature.MaxHp - player.Creature.CurrentHp);
                lethalSet += nh; v += hpW * Math.Min(nr.EndHeal, nh);
            }
            double left2 = 0;
            foreach (var x in handHurt) if (!set.Any(k => ReferenceEquals(k.Card, x.Card))) left2 += x.Hurt;
            if (left2 > 0) v -= Math.Max(0, hpW - this["hand_hazard"] * this["w_hp_taken"]) * left2;
            if (!hiroRevived && taken + thornsBack + mDot + left2 >= lethalSet) v -= this["plan_lethal_penalty"];
            else if (miria && this["miria_doom"] > 0)
            {
                // Doom >= HP at the end of our turn kills us (this turn: self_doom skips the card; next turn: checked here)
                double ownDoom = mDoom + set.Sum(k => k.Card.TargetType == TargetType.Self ? Math.Max(0, Var(k.Card, "DoomPower")) : 0);
                double heal = mHeal + set.Sum(k => k.Card.TargetType == TargetType.Self ? Math.Max(0, Var(k.Card, "HealingPower")) : 0);
                double hpNext = Math.Min(player.Creature.MaxHp, player.Creature.CurrentHp - taken - mPoison - mBurn + heal);
                if (ownDoom > 0 && hpNext <= ownDoom) v -= this["miria_doom"] * this["plan_lethal_penalty"] * (mRem <= 2 ? 0.4 : 0.8);
            }
            if (emaOn && taken <= 0) v += EmaRules.GoodTurn(this, player);
            return v;
        }
    }

    // ───────────── Jogasaki Noah: orbs in the turn plan (noah_*) ─────────────
    // Paint orbs (JogasakiNoah/Orbs): at turn end Blue gives its passive as Block, Red / Orange / Green / Purple hit a random enemy (damage, Burn,
    // Poison, Doom); at turn start Yellow = energy, White = draw, Black = Majoka. A channel into a full queue evokes the front orb: Red / Orange /
    // Green / Purple on every enemy, Blue Block, Yellow energy, White draw. Blood payoffs use up the highest blood orb, one each.
    static bool NoahOrbAware;
    static string OrbName(object o) => o.GetType().Name.Replace("PaintOrb", "");
    static int NoahBlueBlock(Player player)
    {
        if (player.Character?.GetType().Name != "JogasakiNoah" || player.PlayerCombatState?.OrbQueue is not { } q) return 0;
        try { return (int)q.Orbs.Where(o => OrbName(o) == "Blue").Sum(o => o.PassiveVal); } catch { return 0; }
    }

    /// <summary>Hyakuren: PiercingBlood (30, one enemy, 1 energy) or SuperNova (4 x 4 to every enemy, 2 energy); both add the highest blood orb to each hit.</summary>
    public CardModel NoahBloodPick(List<CardModel> list, Player player)
    {
        var foes = player.Creature.CombatState!.Enemies.Where(e => e.IsAlive).Select(e => (double)e.CurrentHp + e.Block).ToList();
        double orb = 0;
        if (player.PlayerCombatState?.OrbQueue is { } q)
            foreach (var o in q.Orbs.Where(o => OrbName(o) == "BloodOrb")) orb = Math.Max(orb, (double)o.PassiveVal);
        if (orb > 0) orb += 2;   // Hyakuren adds its layers after the choice
        double mul = MajokaMul(MajokaOf(player));
        double Score(CardModel c)
        {
            double b = c.DynamicVars.TryGetValue("CalculationBase", out var bv) ? (double)bv.BaseValue : 0;
            double hit = (b + orb + PowerAmt(player.Creature, "StrengthPower")) * mul;
            return c.GetType().Name == "SuperNova" ? foes.Sum(h => Math.Min(h, 4 * hit)) - 10 : foes.Max(h => Math.Min(h, hit));
        }
        return foes.Count == 0 ? list[0] : list.OrderByDescending(Score).First();
    }

    struct NoahRes { public double Aoe, Block, EndBlock, Heal, EndHeal, Other, Liquid, EndHit; public int EndHits; }

    sealed class NoahPlan
    {
        readonly Policy p; readonly Player pl; readonly List<Creature> foes;
        readonly List<(string n, double pass, double ev)> q0 = new();
        readonly int cap; readonly double maj, m0, str, liquid; readonly bool orbs, seq, sekirin;
        static readonly string[] All8 = { "Red", "Yellow", "Blue", "Orange", "Green", "Purple", "Black", "White" };

        public NoahPlan(Policy p, Player pl, List<Creature> foes)
        {
            this.p = p; this.pl = pl; this.foes = foes;
            orbs = p["noah_orbs"] > 0; seq = orbs && p["noah_seq"] > 0;
            maj = MajokaOf(pl); m0 = MajokaMul(maj); str = PowerAmt(pl.Creature, "StrengthPower");
            sekirin = PowerAmt(pl.Creature, "SekirinyakudouPower") > 0;
            liquid = p["noah_liquid"] > 0 ? PowerAmt(pl.Creature, "LiquidManipulationPower") : 0;
            var q = pl.PlayerCombatState?.OrbQueue;
            cap = Math.Max(1, q?.Capacity ?? 0);
            if (q != null) foreach (var o in q.Orbs) q0.Add((OrbName(o), (double)o.PassiveVal, (double)o.EvokeVal));
        }

        /// <summary>P(at least k of n hits land on one enemy that each hit picks with chance pr).</summary>
        public static double Tail(int n, int k, double pr)
        {
            if (k <= 0) return 1; if (k > n) return 0; if (pr >= 1) return 1;
            double sum = 0, c = 1;
            for (int i = 0; i <= n; i++) { if (i > 0) c = c * (n - i + 1) / i; if (i >= k) sum += c * Math.Pow(pr, i) * Math.Pow(1 - pr, n - i); }
            return sum;
        }

        static bool Payoff(string n) => n is "PiercingBlood" or "SuperNova" or "Kesseiseki" or "Karibarai" or "Shiou" or "Sekibaku";
        static int Rep(CardModel c, int d) => c.DynamicVars.TryGetValue("Repeat", out var v) ? (int)v.BaseValue : d;
        /// <summary>Orbs a card channels: "Pal" = Red 40 / Blue 40 / Yellow 20, "Any" = one of the eight, or a color.</summary>
        IEnumerable<string> Channels(CardModel c)
        {
            switch (c.GetType().Name)
            {
                case "Palette": return new[] { "Pal" };
                case "PaletteGap": return Enumerable.Repeat("Pal", Rep(c, 1));
                case "Confusion": return Enumerable.Repeat("Any", Rep(c, 2));
                case "InkPainting": return new[] { "Black" };
                case "BloodDraw": return Enumerable.Repeat("BloodOrb", Rep(c, 2));
                case "ComplementaryColor":
                    if (q0.Count == 0) return Array.Empty<string>();
                    return new[] { q0[^1].n switch { "Red" => "Green", "Green" => "Red", "Blue" => "Orange", "Orange" => "Blue", "Yellow" => "Purple", "Purple" => "Yellow", "Black" => "White", "White" => "Black", var o => o } };
                default: return Array.Empty<string>();
            }
        }
        static bool Channeler(string n) => n is "Palette" or "PaletteGap" or "Confusion" or "InkPainting" or "BloodDraw" or "ComplementaryColor" or "ColorBlast";

        public void Adjust(CardModel c, double turns, ref double dmg, ref double block, ref double other, ref int prio, ref double gain)
        {
            string n = c.GetType().Name;
            if (orbs)
            {
                // measured averages (orb hits of the turn) and BloodDraw's self damage are not damage of the card: the orb plan counts them
                if (n is "Palette" or "Confusion" or "ColorBlast" or "BloodDraw" or "ComplementaryColor" or "InkPainting")
                {
                    dmg = 0;
                    block = n == "Palette" ? CardBlock(c) : 0;
                }
                if (n == "ColorBlast") gain = q0.Where(o => o.n == "Yellow").Sum(o => o.ev);
                else if (Channeler(n) && n != "PaletteGap" && q0.Count >= cap && q0[0].n == "Yellow") gain += q0[0].ev;
            }
            if (seq && c.Type != CardType.Attack && MajokaGain(c) > 0 && c.EnergyCost.GetResolved() == 0) prio = -1;
            if (n == "Electrocution" && p["noah_elec"] > 0 && foes.Count > 1) dmg /= foes.Count;
            if (n == "WitchLanguageMastery" && p["noah_wlm"] > 0)
            {
                // every enemy loses the damage I am dealt, blocked or not
                int t = (int)Math.Clamp(Math.Ceiling(turns), 1, 6);
                double sum = foes.Sum(e => FutureAttacks(e, pl, t).Sum());
                double generic = p["w_quality"] * CardValues.Quality(c) * 0.5 + CardValues.PlayBias(c) + p["w_power"] * Math.Clamp((turns - 1) / 3.0, 0, 1.5);
                other += p["noah_wlm"] * p["w_damage"] * foes.Sum(e => Math.Min(e.CurrentHp + e.Block, sum)) / 10.0 - generic;
            }
        }

        public int Prio(Cand k, List<Cand> set)
        {
            if (!seq) return k.Priority;
            string n = k.Card.GetType().Name;
            bool mix = set.Any(x => x.Card.GetType().Name == "ColorMix"), chan = Channeler(n);
            if (mix && (chan || n == "ColorMix") && set.Any(x => Channeler(x.Card.GetType().Name)))
            {
                double g = MixGain(set);
                if (g > 0 && n == "ColorMix") return 5;
                if (g < 0 && chan) return Math.Max(4, k.Priority);
            }
            // full queue: the front Yellow / White pays out now, see it before planning the rest
            if (n == "ColorBlast" && q0.Any(o => o.n is "Yellow" or "White")) return 0;
            if (n is "Palette" or "Confusion" or "ComplementaryColor" && q0.Count >= cap && q0[0].n is "Yellow" or "White") return 0;
            if (n == "SuperNova") return Math.Min(k.Priority, 2);
            return k.Priority;
        }

        static double MixDmg(int colors) => 5 + 5 * (colors >= 6 ? 9 : colors >= 5 ? 5 : colors >= 4 ? 2 : colors >= 3 ? 1 : 0);
        static int Bit(string n) { int i = Array.IndexOf(All8, n); return i < 0 ? 0 : 1 << i; }
        static int Bits(int m) => System.Numerics.BitOperations.PopCount((uint)m);
        static (string c, double w)[] Outcomes(string what) =>
            what == "Pal" ? new[] { ("Red", 0.4), ("Blue", 0.4), ("Yellow", 0.2) } : what == "Any" ? All8.Select(a => (a, 0.125)).ToArray() : new[] { (what, 1.0) };
        /// <summary>Expected change of ColorMix's base damage when it is played after the channel cards of the set.</summary>
        double MixGain(List<Cand> set)
        {
            int now = q0.Aggregate(0, (a, o) => a | Bit(o.n));
            var old = new List<string>(q0.Select(o => o.n)); int fresh = 0;
            var dist = new Dictionary<int, double> { [0] = 1 };
            void Add(string what)
            {
                if (old.Count + fresh >= cap) { if (old.Count > 0) old.RemoveAt(0); else fresh--; }
                fresh++;
                var nd = new Dictionary<int, double>();
                foreach (var (mask, pr) in dist)
                    foreach (var (c, w) in Outcomes(what)) { int m = mask | Bit(c); nd[m] = nd.GetValueOrDefault(m) + pr * w; }
                dist = nd;
            }
            foreach (var k in set)
            {
                if (k.Card.GetType().Name == "ColorBlast")
                {
                    int cnt = old.Count + fresh;
                    for (int i = 0; i < cnt; i++) { if (old.Count > 0) old.RemoveAt(0); else fresh--; Add("Any"); }
                }
                else foreach (var o in Channels(k.Card)) Add(o);
            }
            int kept = old.Aggregate(0, (a, o) => a | Bit(o));
            return dist.Sum(d => d.Value * MixDmg(Bits(d.Key | kept))) - MixDmg(Bits(now));
        }

        public NoahRes Eval(ref List<Cand> set)
        {
            var res = new NoahRes { Liquid = liquid };
            if (!orbs) return res;
            double mk = seq ? set.Where(k => k.Card.Type != CardType.Attack && k.Card.EnergyCost.GetResolved() == 0).Sum(k => MajokaGain(k.Card)) : 0;
            double ratio = mk > 0 ? MajokaMul(maj + mk) / m0 : 1;
            double fresh3 = Math.Max(1, Math.Floor(3 * m0 * ratio + 1e-6)), fresh5 = Math.Max(1, Math.Floor(5 * m0 * ratio + 1e-6));
            // the queue: blood makers, then payoffs (highest blood orb first), then the other channels
            var q = q0.Select(o => (o.n, pass: ratio > 1 ? Math.Floor(o.pass * ratio + 1e-6) : o.pass, ev: ratio > 1 ? Math.Floor(o.ev * ratio + 1e-6) : o.ev)).ToList();
            double b0 = q0.Where(o => o.n == "BloodOrb").Select(o => o.pass).DefaultIfEmpty(0).Max();
            int alive = Math.Max(1, foes.Count);
            double wd = p["w_damage"] / 10.0;
            double eAoe = 0, eBlock = 0, eOther = 0, eHeal = 0;
            void Evoke((string n, double pass, double ev) o)
            {
                switch (o.n)
                {
                    case "Red": eAoe += o.ev; break;
                    case "Blue": eBlock += o.ev; break;
                    case "Orange": eOther += wd * o.ev * alive * 2.0; break;
                    case "Green": eOther += wd * o.ev * alive * 1.5; break;
                    case "Purple": eOther += wd * o.ev * alive * 0.8; break;
                    case "White": eOther += 0.4 * o.ev; break;
                    case "BloodOrb": eHeal += o.ev; break;
                }
            }
            void Channel(string n)
            {
                if (q.Count >= cap && q.Count > 0) { Evoke(q[0]); q.RemoveAt(0); }
                q.Add((n, fresh3, fresh5));
            }
            foreach (var k in set) if (k.Card.GetType().Name == "BloodDraw") foreach (var o in Channels(k.Card)) Channel(o);
            double layers = set.Where(k => k.Card.GetType().Name is "Ketsujin" or "Hyakuren").Sum(k => Var(k.Card, "BloodOrbPassive"));
            if (layers > 0) q = q.Select(o => o.n == "BloodOrb" ? (o.n, o.pass + layers * m0 * ratio, o.ev) : o).ToList();
            bool blood = set.Any(k => Payoff(k.Card.GetType().Name)), mix = seq && set.Any(k => k.Card.GetType().Name == "ColorMix");
            if (blood || mix || ratio > 1)
            {
                double mixGain = mix ? Math.Max(0, MixGain(set)) : 0;
                var bonus = new Dictionary<CardModel, double>();
                foreach (var k in set.Where(k => Payoff(k.Card.GetType().Name))
                             .OrderBy(k => k.Card.GetType().Name == "SuperNova" ? 0 : k.Card.Type == CardType.Attack ? 1 : 2).ThenByDescending(k => k.Other))
                {
                    int bi = -1;
                    for (int i = 0; i < q.Count; i++) if (q[i].n == "BloodOrb" && (bi < 0 || q[i].pass > q[bi].pass)) bi = i;
                    bonus[k.Card] = bi < 0 ? 0 : q[bi].pass;
                    if (bi >= 0) { eHeal += q[bi].ev; q.RemoveAt(bi); }
                }
                double nowMix = MixDmg(Bits(q0.Aggregate(0, (x, o) => x | Bit(o.n)))) + str;
                set = set.Select(k =>
                {
                    double s = k.Single, a = k.Aoe; string n = k.Card.GetType().Name;
                    double cb = k.Card.DynamicVars.TryGetValue("CalculationBase", out var bv) ? (double)bv.BaseValue : 0;
                    bool pay = bonus.TryGetValue(k.Card, out var bn);
                    if (n == "Shiou") return k with { Block = Math.Max(0, k.Block * (cb + bn) / Math.Max(1, cb + b0)) };
                    if (k.Card.Type != CardType.Attack || s + a <= 0) return k;
                    if (pay && bn != b0) { double f = Math.Max(0, cb + str + bn) / Math.Max(1, cb + str + b0); s *= f; a *= f; }
                    if (n == "ColorMix" && mixGain > 0) s *= (nowMix + mixGain) / Math.Max(1, nowMix);
                    return k with { Single = s * ratio, Aoe = a * ratio };
                }).ToList();
            }
            foreach (var k in set)
            {
                string n = k.Card.GetType().Name;
                if (n == "BloodDraw") continue;
                if (n == "ColorBlast") { int cnt = q.Count; for (int i = 0; i < cnt; i++) { Evoke(q[0]); q.RemoveAt(0); q.Add(("Any", fresh3, fresh5)); } }
                else foreach (var o in Channels(k.Card)) Channel(o);
            }
            res.Aoe = eAoe; res.Block = eBlock; res.Other = eOther; res.Heal = eHeal;
            foreach (var o in q)
                res.EndBlock += o.n == "Blue" ? o.pass : o.n == "Pal" ? 0.4 * o.pass : o.n == "Any" ? 0.125 * o.pass : 0;
            if (p["noah_endkill"] > 0)
            {
                var hits = q.Where(o => o.n is "Red" or "Orange" or "Green").ToList();
                res.EndHits = hits.Count; res.EndHit = hits.Count > 0 ? hits.Min(o => o.pass) : 0;
            }
            // Sekirinyakudou evokes the two highest blood orbs at the end of my turn (before the enemies act): each heals
            if (sekirin) { res.EndHeal = q.Where(o => o.n == "BloodOrb").Take(2).Sum(o => o.ev); res.Heal += res.EndHeal; }
            return res;
        }
    }

    /// <summary>
    /// 選卡價值：卡牌品質，加上牌組目前缺什麼（格檔密度、傷害密度、群體攻擊、能力牌占比）。

    /// </summary>
    /// <summary>Cantrip: 0-cost card that draws at least one (replaces itself, does not dilute the deck).</summary>
    public static bool IsCantrip(CardModel c) => c.EnergyCost.Canonical == 0 && Var(c, "Cards") >= 1;

    /// <summary>Deck size used for the pick threshold: thin_cantrip=1 ignores cantrips.</summary>
    public int EffectiveDeckSize(Player player) =>
        player.Deck.Cards.Count(c => !(this["thin_cantrip"] > 0 && IsCantrip(c)) && !(this["circ_size"] > 0 && !Circulates(c)));

    /// <summary>Still in the draw / discard cycle after it was played once.</summary>
    public static bool Circulates(CardModel c) => c.Type != CardType.Power && !c.Keywords.Contains(CardKeyword.Exhaust) && !c.Keywords.Contains(CardKeyword.Ethereal);

    /// <summary>
    /// How much a card drives a card loop: cards drawn beyond itself and energy gained beyond its cost, per play.
    /// 1 = a free card that replaces itself, more = it also pays for others. 0 = no piece. Upgrade-only pieces (SleepingPill) count 0.6.
    /// </summary>
    public static double LoopPiece(CardModel c)
    {
        string n = c.GetType().Name;
        if (n == "SleepingPill") return c.IsUpgraded ? 1 : 0.6;
        if (n == "EgoSearch") return 1.2;               // a power, but leaves two copies of itself
        if (!Circulates(c) || c.EnergyCost.CostsX || c.Type is CardType.Status or CardType.Curse) return 0;
        double draw = Var(c, "Cards"), gain = Var(c, "Energy"), cost = Math.Max(0, c.EnergyCost.Canonical);
        if (n == "SlayTheSpireIi" || draw <= 0 && gain <= 0) return 0;
        double net = draw + gain - cost;
        return cost == 0 ? net : draw >= 2 && net >= 1 ? 0.5 * net : 0;
    }

    static readonly string[] HiroStrikes = { "StrikeTen", "StrikeChi", "StrikeJin" };
    double HiroLoopBonus(CardModel c, Player player)
    {
        double w = this["hiro_loop_pick"];
        if (w <= 0 || player.Character?.GetType().Name != "NikaidoHiro") return 0;
        var names = player.Deck.Cards.Select(k => k.GetType().Name).ToList();
        string n = c.GetType().Name;
        int st = names.Count(HiroStrikes.Contains), kinds = names.Where(HiroStrikes.Contains).Distinct().Count(), own = names.Count(x => x == n);
        bool flux = names.Contains("Flux");
        switch (n)
        {
            case "Flux": return flux ? -1 : w * (st >= 3 && kinds >= 2 ? 2.0 : 0.7);
            case "StrikeJin": return own >= 3 ? 0 : w * (flux ? 1.2 : 0.4);
            case "StrikeTen": return own >= 3 ? 0 : w * (flux ? 1.0 : 0.3);
            case "StrikeChi": return own >= 2 ? 0 : w * (flux ? 0.8 : 0.2);
            case "LaboursOfHiro": return own == 0 && flux && st >= 4 ? w * 0.5 : 0;
        }
        return flux && st >= 4 && Circulates(c) && Var(c, "Cards") <= 0 && c.EnergyCost.Canonical > 0 ? -0.5 * w : 0;
    }

    double LoopBuildBonus(CardModel c, Player player)
    {
        double w = this["loop_build"];
        if (w <= 0) return 0;
        var deck = player.Deck.Cards;
        string n = c.GetType().Name;
        double piece = LoopPiece(c), have = deck.Sum(LoopPiece);
        int circ = deck.Count(k => Circulates(k) && LoopPiece(k) <= 0);
        double small = Math.Clamp((this["loop_circ"] - circ) / 8.0, 0, 1.25);
        double chain = 0.25 + 0.25 * Math.Min(3, have);
        double q = Math.Min(2, piece) * small * chain;
        // WorldVanquisher ends any fight at 250 Majoka: worth it with sources that repeat (0-cost Majoka cards + draw pieces)
        if (n == "WorldVanquisher") q += small * Math.Min(1, 0.3 * deck.Count(k => MajokaGain(k) >= 5 && k.EnergyCost.Canonical == 0) + 0.2 * have);
        else if (deck.Any(k => k.GetType().Name == "WorldVanquisher") && MajokaGain(c) >= 5) q += 0.4 * small * (c.EnergyCost.Canonical == 0 ? 1 : 0.4);
        return w * q;
    }

    /// <summary>Reward/shop pick threshold: base + deck_size_penalty per card above 12 (effective size).</summary>
    public double PickThreshold(Player player) =>
        BasePickThreshold + (this["deck_size_penalty"] + ((player.RunState?.CurrentActIndex ?? 0) >= 1 ? this["deck_pen_act2"] : 0)
            + ((player.RunState?.CurrentActIndex ?? 0) >= 2 ? this["deck_pen_act3"] : 0)) * Math.Max(0, EffectiveDeckSize(player) - 12)
        + (Confident() ? this["confident_skip"] : 0)
        + (player.RunState?.CurrentActIndex == 0 ? this["pick_a1"] : 0);

    /// <summary>
    /// The deck already wins comfortably (user play 12/11): the last 4 hallway / elite fights each cost little HP on
    /// average. Then most card rewards are skipped (higher threshold); free cantrips stay pickable (PickValue).
    /// </summary>
    bool Confident()
    {
        if (this["confident_skip"] <= 0 || Decisions.RestFights is not { } fs) return false;
        var last = fs.Where(f => f.Type is "Monster" or "Elite").TakeLast(4).ToList();
        return last.Count == 4 && last.Average(f => f.Loss) < this["confident_loss"];
    }

    /// <summary>
    /// Small-deck model (user 12/11): once the deck is strong, still take cards that keep the in-combat deck small —
    /// draw cards, cards that exhaust other cards (ThinCards), and low-cost (≤ 1) powers or self-exhausting cards.
    /// </summary>
    static bool ThinFriendly(CardModel c)
    {
        if (c.Type is CardType.Status or CardType.Curse || c.EnergyCost.CostsX) return false;
        int cost = c.EnergyCost.GetResolved();
        if (Var(c, "Cards") >= 1 && cost <= 1) return true;
        if (ThinCards.Contains(c.GetType().Name)) return true;
        return cost <= 1 && (c.Type == CardType.Power || c.Keywords.Contains(CardKeyword.Exhaust));
    }

    /// <summary>0-cost card that draws (SleepingPill...): adds no weight to the deck.</summary>
    static bool FreeCantrip(CardModel c) =>
        !c.EnergyCost.CostsX && c.EnergyCost.GetResolved() == 0 && Var(c, "Cards") >= 1 && c.Type is not (CardType.Status or CardType.Curse);

    /// <summary>pick_threshold, or mp_pick_threshold in multiplayer when set (> 0).</summary>
    public double BasePickThreshold =>
        CardValues.Multiplayer && this["mp_pick_threshold"] > 0 ? this["mp_pick_threshold"] : this["pick_threshold"];

    /// <summary>Learned pick values from exploration runs (pick_values.json).</summary>
    public static Dictionary<string, Dictionary<string, double>>? PickLearned;
    /// <summary>學到的兩卡搭配（synergy.py）：角色 → "X|Y" → 品質單位；值 = X 與 Y 同在牌組時兩者的額外貢獻（已對稱、收縮）。</summary>
    public static Dictionary<string, Dictionary<string, double>>? Synergy;
    /// <summary>"角色|BOSS_ID" → 卡名 → 本幕王適性（boss_fit.json，由單卡對戰的各遭遇結果計算）。</summary>
    public static Dictionary<string, Dictionary<string, double>>? BossFit;

    /// <summary>Late-game pick bonus per character and card (late_values.json).</summary>
    public static Dictionary<string, Dictionary<string, double>>? LateValues;

    // main: UpgradeInternal(); beta: UpgradeInternal(bool silent = false). Bound by reflection so one DLL runs on both.
    static readonly System.Reflection.MethodInfo? UpgradeInternalMethod =
        typeof(CardModel).GetMethod("UpgradeInternal", Type.EmptyTypes) ?? typeof(CardModel).GetMethod("UpgradeInternal", new[] { typeof(bool) });
    internal static void UpgradeInternalCompat(CardModel c) =>
        UpgradeInternalMethod?.Invoke(c, UpgradeInternalMethod.GetParameters().Length == 0 ? Array.Empty<object>() : new object[] { false });
    static readonly Dictionary<Type, (double dmg, double blk)> UpgDeltaCache = new();

    /// <summary>升級增加的傷害（含段數）與格擋：複製標準卡升級後比對變數（依類型快取）。</summary>
    static (double dmg, double blk) UpgradeDelta(CardModel c)
    {
        var t = c.GetType();
        if (UpgDeltaCache.TryGetValue(t, out var d)) return d;
        d = (0, 0);
        try
        {
            var canon = ModelDb.AllCards.First(k => k.GetType() == t);
            var m = canon.ToMutable();
            double D(CardModel k) => (Var(k, "Damage") + Var(k, "CalculatedDamage")) * Math.Max(1, Var(k, "Repeat"));
            double B(CardModel k) => Var(k, "Block") + Var(k, "CalculatedBlock");
            double d0 = D(m), b0 = B(m);
            UpgradeInternalCompat(m); m.FinalizeUpgradeInternal();
            d = (Math.Max(0, D(m) - d0), Math.Max(0, B(m) - b0));
        }
        catch { }
        return UpgDeltaCache[t] = d;
    }

    /// <summary>
    /// 營火／事件升級的優先度：升級收益（有模擬升級差距時用它）＋ 牌組搭配（upg_fit）：
    /// 牌組傷害（格擋）密度不足時，升級增加的傷害（格擋）加分，同選卡的「牌組缺什麼」。
    /// </summary>
    public double UpgradeValue(CardModel c, Player? player, bool inCombat = false)
    {
        // SleepingPill only stays in the cycle once upgraded; WorldVanquisher draws 2 instead of 1
        if (this["loop_build"] > 0 && !inCombat && c.IsUpgradable && player != null && c.GetType().Name is "SleepingPill" or "WorldVanquisher")
            return UpgradeValueCore(c, player, inCombat) + this["loop_build"] * 0.25 * Math.Min(2, player.Deck.Cards.Sum(LoopPiece));
        if (this["loop_parts"] > 0 && !inCombat && c.IsUpgradable && player != null && LoopParts.Upgrade(c, player) is > 0 and var lu)
            return UpgradeValueCore(c, player, inCombat) + this["loop_parts"] * lu;
        if (this["hiro_loop_pick"] > 0 && !inCombat && c.IsUpgradable && c.GetType().Name == "Flux" && player != null && player.Deck.Cards.Count(k => HiroStrikes.Contains(k.GetType().Name)) >= 3)
            return UpgradeValueCore(c, player, inCombat) + 0.6 * this["hiro_loop_pick"];
        if (this["mago8_upg"] > 0 && !inCombat && c.IsUpgradable && player != null && IsMago(player) && Mago8Vals.TryGetValue(c.GetType().Name, out var mu8))
            return (1 - this["mago8_upg"]) * UpgradeValueCore(c, player, inCombat) + this["mago8_upg"] * 6 * mu8.up;
        if (this["ema9_aeo_upg"] > 0 && !inCombat && player != null) return UpgradeValueCore(c, player, inCombat) + EmaRules.AeonBonus(this, c, player, upgrade: true);
        return UpgradeValueCore(c, player, inCombat);
    }

    double UpgradeValueCore(CardModel c, Player? player, bool inCombat)
    {
        if (this["leia9_center_upg"] > 0 && !inCombat && c.IsUpgradable && c.GetType().Name == "TheCenterOfTheWorldIs" && player != null && IsLeia(player))
            return this["leia9_center_upg"];
        double w = this["upg2_values"];
        if (w > 0 && !inCombat && c.IsUpgradable && player != null && CardValues.HasMeasuredUpgrades(player.Character?.GetType().Name))
        {
            double stat = UpgradeValueStatic(c, null), rule = UpgradeValueStatic(c, player);
            if (rule < 0) return rule;                                        // a rule says never (MeruruInfirmary solo)
            double m = CardValues.MeasuredUpgrade(player.Character!.GetType().Name, c) ?? Math.Min(stat, CardValues.UnmeasuredUpgradeCap);
            double mix = (1 - w) * stat + w * m;
            // cards with their own bonus (hiro2_dl_upg, meruru2_upg, dream_upg) keep that priority; max, not a sum: the measured gain already contains the effect
            return UpgradeRuleBonus(c, player) > 0 ? Math.Max(mix, rule) : mix;
        }
        return UpgradeValueStatic(c, player);
    }

    /// <summary>Character-specific upgrade bonus already contained in UpgradeValueStatic (0 = none).</summary>
    double UpgradeRuleBonus(CardModel c, Player player) => c.GetType().Name switch
    {
        "DreamInterpretation" => this["dream_upg"],
        "DeathLoop" => this["hiro2_dl_upg"],
        "PotionFactory" or "AutomatedPotionMix" or "GrandHeal" => player.Character?.GetType().Name == "HikamiMeruru" ? this["meruru2_upg"] : 0,
        _ => 0,
    };

    double UpgradeValueStatic(CardModel c, Player? player)
    {
        double v = CardValues.UpgradePriority(c);
        // dream_upg: DreamInterpretation+ keeps the chosen tarot (no Exhaust); no var changes, so the measured gap misses it
        if (this["dream_upg"] > 0 && c.IsUpgradable && c.GetType().Name == "DreamInterpretation") v += this["dream_upg"];
        if (this["miria2_ramen_pick"] > 0 && c.IsUpgradable && c.GetType().Name == "PepperRamen") v += this["miria2_ramen_pick"];
        if (this["miria2_upg"] > 0 && player != null && c.IsUpgradable && MiriaOn(player))
            return (1 - this["miria2_upg"]) * v + this["miria2_upg"] * (Miria2Upg.TryGetValue(c.GetType().Name, out var mu) ? mu : Math.Min(v, 0.2)) + (c.GetType().Name == "PepperRamen" ? this["miria2_ramen_pick"] : 0);
        if (this["anan2_upg"] > 0 && player != null && c.IsUpgradable && AnanOn(player))
            return (1 - this["anan2_upg"]) * v + this["anan2_upg"] * (Anan2Upg.TryGetValue(c.GetType().Name, out var au2) ? au2 : Math.Min(v, 0.2));
        if (this["hiro2_dl_upg"] > 0 && c.IsUpgradable && c.GetType().Name == "DeathLoop") v += this["hiro2_dl_upg"];
        if (this["meruru2_upg"] > 0 && c.IsUpgradable && player?.Character?.GetType().Name == "HikamiMeruru")
        {
            if (c.GetType().Name == "MeruruInfirmary" && player.RunState.Players.Count <= 1) return -0.5;
            if (c.GetType().Name is "PotionFactory" or "AutomatedPotionMix" or "GrandHeal") v += this["meruru2_upg"];
        }
        if (player == null || this["upg_fit"] <= 0 || !c.IsUpgradable) return v;
        var deck = player.Deck.Cards.ToList();
        int n = Math.Max(1, deck.Count);
        double blockDen = deck.Sum(k => Var(k, "Block") + Var(k, "CalculatedBlock")) / n;
        double dmgDen = deck.Sum(k => (Var(k, "Damage") + Var(k, "CalculatedDamage")) * Math.Max(1, Var(k, "Repeat"))) / n;
        const double target = 3.0;
        var (dd, db) = UpgradeDelta(c);
        double fit = this["w_need_damage"] * Math.Min(1, dd / 12) * Math.Max(0, target - dmgDen) / target
                   + this["w_need_block"] * Math.Min(1, db / 10) * Math.Max(0, target - blockDen) / target;
        return v + this["upg_fit"] * fit;
    }

    /// <summary>Pick-value corrections from run-level forced-card checks: Anan + SleepingPill +7.6 / +5.3 / +7.0 run score.</summary>
    // 12/17 Hiro: bot pick rate vs midscan run value (rel, 1.00 = typical same-rarity card). Under-picked strong cards up,
    // over-picked weak ones down. StrikeJin 8% picked / rel 1.46, Bullseye 20% / 1.35, StrikeTen 23% / 1.21, Wall 12% / 1.25,
    // BathroomTalk 2% / 1.28, LaboursOfHiro 30% / 1.41; GoodSleep 67% / 0.92, Electrocution 60% / 0.78, ForgeSpear 51% / 0.68,
    // YukiBackflip 14% / 0.67.
    // 12/17 Mago tarot: TheHierophant 12% picked / rel 1.37, Strength 38% / 1.29, TheHighPriestess 44% / 1.42;
    // TheTower 56% / 0.88, WheelOfFortune 37% / 0.77, TheMoon 35% / 0.75, Justice 23% / 0.59
    // 12/17 Hanna (weak characters pass), looser cut than MidNudge (pick rate vs midscan rel, hv_ANK30 runs)
    static readonly Dictionary<(string, string), double> WeakNudge = new()
    {
        // Meruru / Miria entries tested 12/17 (4x60): Meruru -0.6 / -0.3, Miria -1.1 / -3.1 -> dropped; Hanna +10.3 / +13.5
        [("TonoHanna", "MiriaPuppet")] = 0.4, [("TonoHanna", "NanokaPuppet")] = 0.3, [("TonoHanna", "DreamsInjuredWings")] = 0.4,
        [("TonoHanna", "SlipFall")] = 0.2, [("TonoHanna", "HiroPuppet")] = -0.2, [("TonoHanna", "LittleMatchGirl")] = -0.3,
        [("TonoHanna", "FingerSupportLine")] = -0.3, [("TonoHanna", "LeiaPuppet")] = -0.3, [("TonoHanna", "WitchIslandCanFly")] = -0.2,
        [("TonoHanna", "GiveHannaABeer")] = -0.2,
    };
    /// <summary>12/25, fight utility (win + 0.5 - 0.5 x HP lost) gained per copy, from fights with random tarot decks (rnd.py + fit.py, study/_8mago/tmp):
    /// first copy / one more copy over all acts, the same for act 2 and 3 fights, and upgrading one copy.</summary>
    static readonly Dictionary<string, (double first, double dup, double late, double lateDup, double up)> Mago8Vals = new()
    {
        ["TheFool"] = (-0.088, -0.053, -0.070, -0.014, 0.008),
        ["TheMagician"] = (0.137, 0.022, 0.150, 0.013, 0.043),
        ["TheHighPriestess"] = (0.003, -0.026, 0.027, -0.048, 0.072),
        ["TheEmpress"] = (0.124, 0.050, 0.114, 0.042, 0.084),
        ["TheEmperor"] = (0.075, -0.013, 0.055, -0.030, 0.072),
        ["TheHierophant"] = (0.105, 0.008, 0.107, -0.009, -0.002),
        ["TheLovers"] = (-0.051, -0.023, -0.054, 0.006, 0.026),
        ["TheChariot"] = (0.037, 0.041, 0.047, 0.064, 0.080),
        ["Strength"] = (0.092, 0.043, 0.088, 0.031, 0.044),
        ["TheHermit"] = (0.054, 0.012, 0.069, 0.020, 0.012),
        ["WheelOfFortune"] = (0.010, -0.041, 0.023, -0.016, 0.037),
        ["Justice"] = (-0.029, -0.065, -0.000, -0.043, 0.040),
        ["TheHangedMan"] = (0.011, 0.026, 0.018, 0.027, 0.049),
        ["Death"] = (0.008, -0.023, -0.042, -0.027, 0.017),
        ["Temperance"] = (-0.030, -0.029, -0.020, -0.033, -0.000),
        ["TheDevil"] = (-0.035, -0.104, -0.039, -0.100, 0.031),
        ["TheTower"] = (0.016, -0.050, -0.014, -0.059, 0.009),
        ["TheStar"] = (0.152, 0.092, 0.121, 0.098, 0.043),
        ["TheMoon"] = (0.034, -0.011, 0.025, -0.003, 0.027),
        ["TheSun"] = (0.072, -0.030, 0.083, -0.045, 0.030),
        ["Judgement"] = (-0.012, -0.065, -0.023, -0.052, 0.044),
        ["StrikeHoshoMago"] = (0, 0, 0, 0, 0.025), ["DefendHoshoMago"] = (0, 0, 0, 0, 0.026),
        ["TraumaHoshoMago"] = (0, 0, 0, 0, 0.011), ["DreamInterpretation"] = (0, 0, 0, 0, 0.030),
    };
    static readonly (string, string, double)[] Mago8Pairs =
        { ("TheEmpress", "TheEmperor", 0.05), ("TheChariot", "Strength", 0.03), ("TheSun", "TheStar", 0.05), ("Death", "TheMagician", 0.05) };
    /// <summary>mago8_remove: measured change of the fight utility when one copy of c leaves the deck (NaN = not measured).</summary>
    public static double Mago8RemoveGain(CardModel c, Player player)
    {
        string n = c.GetType().Name;
        double up = c.IsUpgraded && Mago8Vals.TryGetValue(n, out var u) ? u.up : 0;
        switch (n)
        {
            case "DefendHoshoMago": return 0.039 - up;
            case "StrikeHoshoMago": return 0.018 - up;
            case "TraumaHoshoMago": return 0 - up;
            case "DreamInterpretation": return -0.076 - up;
        }
        if (!IsTarot(c) || n == "TheWorld" || !Mago8Vals.TryGetValue(n, out var m)) return double.NaN;
        bool late = (player.RunState?.CurrentActIndex ?? 0) >= 1, more = player.Deck.Cards.Any(k => k != c && k.GetType() == c.GetType());
        return -(late ? more ? m.lateDup : m.late : more ? m.dup : m.first) - up;
    }
    static readonly Dictionary<string, double> MagoNudge = new()
    {
        ["TheHierophant"] = 0.4, ["Strength"] = 0.2, ["TheHighPriestess"] = 0.2,
        ["TheTower"] = -0.3, ["WheelOfFortune"] = -0.3, ["TheMoon"] = -0.3, ["Justice"] = -0.2,
    };
    // 12/23 midscan run value by act vs pick rate (act 1 value, act 2 value - 1, halved), only clear gaps
    static readonly Dictionary<string, (double a1, double a2)> Mago2Nudge = new()
    {
        ["TheEmpress"] = (0.4, 0), ["TheHangedMan"] = (0.3, 0.3), ["TheSun"] = (0.3, 0.2), ["TheHermit"] = (0.3, 0), ["TheMoon"] = (0.4, 0),
        ["Judgement"] = (-0.2, -0.3), ["Death"] = (0, -0.5), ["TheChariot"] = (0.1, -0.3), ["TheEmperor"] = (0, -0.3), ["Strength"] = (0, -0.4),
        ["TheHighPriestess"] = (0, -0.5), ["TheDevil"] = (0, -0.2), ["TheLovers"] = (0, -0.3),
    };
    // 12/23, gain of upgrading one copy in the training fights x 6: Sabotage .077 +- .021, MindShard .063 +- .011, Boulders .051, Bullseye .043,
    // Hotpot .042, NarehateFeeding .036, Defend .034 +- .007, Trauma .025, Objection .025, Strike .018, Clumsy .017 per fight (hp / win utility).
    // The others: 0.7 x the simulated upgrade gap (upgrade_gaps.json).
    static readonly Dictionary<string, double> Miria2Upg = new()
    {
        ["Sabotage"] = 0.45, ["MindShard"] = 0.40, ["Boulders"] = 0.31, ["Bullseye"] = 0.255, ["Hotpot"] = 0.25, ["NarehateFeeding"] = 0.215,
        ["DefendSaekiMiria"] = 0.205, ["TraumaSaekiMiria"] = 0.15, ["Objection"] = 0.16, ["StrikeSaekiMiria"] = 0.11, ["Clumsy"] = 0.105,
        ["PepperRamen"] = 0.6, ["Electrocution"] = 0.45, ["MemorySharing"] = 0.35, ["Gallows"] = 0.35, ["WardenCommand"] = 0.37, ["DeathPendulum"] = 0.35,
        ["SimpleSpear"] = 0.33, ["FutureOfPotions"] = 0.3, ["LuckTransfer"] = 0.3, ["HeartStopper"] = 0.3, ["IronMaiden"] = 0.3, ["ConcentratedFire"] = 0.28,
        ["Makeup"] = 0.28, ["MovieNoise"] = 0.25, ["Prison"] = 0.25, ["PicnicTime"] = 0.2, ["MovieViewing"] = 0.2, ["YukiBackflip"] = 0.2, ["Slimification"] = 0.2,
        ["Immolation"] = 0.2, ["PiercingDeathSpear"] = 0.145, ["WitchLanguageMastery"] = 0.13, ["Wall"] = 0.13, ["AbsoluteCinema"] = 0.13, ["Guillotine"] = 0.12,
        ["WalkingMisfortune"] = 0.1, ["CabinetExpansion"] = 0.1, ["Peacemaker"] = 0.07, ["SnsExchange"] = 0.05, ["BombDefusalMaster"] = 0.04, ["Friendly"] = 0.03,
        ["Dissolve"] = 0.01, ["OpeningStatement"] = 0.01, ["PrisonMeal"] = 0.01, ["HouseKeeping"] = 0.01, ["Suicide"] = 0, ["RawTellOwk"] = 0, ["CutterKnife"] = 0,
        ["Prepare"] = 0, ["ForgeSpear"] = 0, ["UncleWriting"] = 0, ["BodySlam"] = 0,
    };
    // 12/23: run value of a card added mid-run (midscan, act 1 / act 2) against the bot's pick rate, only clear gaps
    static readonly Dictionary<string, (double a1, double a2)> Miria2Nudge = new()
    {
        ["Friendly"] = (0.3, 0.6), ["PepperRamen"] = (0.4, 0.4), ["IronMaiden"] = (0.2, 0), ["MovieNoise"] = (0.2, 0), ["Dissolve"] = (0.3, 0),
        ["Slimification"] = (0, 0.3), ["YukiBackflip"] = (0, 0.2),
        ["Guillotine"] = (-0.3, 0), ["Wall"] = (-0.3, -0.3), ["WalkingMisfortune"] = (-0.3, 0), ["Bullseye"] = (-0.1, 0),
        ["Suicide"] = (0, -0.4), ["Prepare"] = (0, -0.4), ["NarehateFeeding"] = (0, -0.1), ["PicnicTime"] = (0, -0.3), ["Peacemaker"] = (0, -0.3),
    };
    static readonly Dictionary<string, int> BookPages = new()
    {
        ["PageAzathoth"] = 1, ["PageNyarlathotep"] = 1, ["PageShubNiggurath"] = 1, ["PageYogSothoth"] = 3, ["PageHastur"] = 2, ["PageCthugha"] = 3, ["PageCthulhu"] = 2,
    };
    static readonly Dictionary<string, double> Anan2Nudge = new()
    {
        ["Urusai"] = 0.6, ["Nandato"] = 0.4, ["Nanigaiitai"] = 0.4, ["NovelCreation"] = 0.4, ["Wagahaiwanekodearu"] = 0.4, ["GeniusIdea"] = 0.3,
        ["Kokoro"] = 0.2, ["WitchLanguageMastery"] = 0.2, ["Prison"] = 0.2, ["RawTellOwk"] = 0.2, ["Bocchan"] = 0.1,
        ["Guillotine"] = -0.3, ["Hotpot"] = -0.3, ["PaperMaking"] = -0.3, ["Endurance"] = -0.2,
    };
    // utility gained by upgrading one copy in 98 replayed fights x 5 (SE about 0.1)
    static readonly Dictionary<string, double> Anan2Upg = new()
    {
        ["Instigate"] = 0.45, ["Hotpot"] = 0.36, ["Bullseye"] = 0.35, ["Jigaishiro"] = 0.35, ["Electrocution"] = 0.32, ["DefendNatsumeAnan"] = 0.24, ["TraumaNatsumeAnan"] = 0.23,
        ["Nanigaiitai"] = 0.23, ["Guillotine"] = 0.22, ["Nandato"] = 0.21, ["GeniusIdea"] = 0.19, ["YukiBackflip"] = 0.18, ["StrikeNatsumeAnan"] = 0.16, ["OpeningStatement"] = 0.15,
        ["Urusai"] = 0.13, ["Boulders"] = 0.12, ["Immolation"] = 0.07, ["NovelCreation"] = 0.05, ["SleepingPill"] = 0.04, ["FlashOfInspiration"] = 0.02, ["RawTellOwk"] = 0,
        // not measured: energy cost -1
        ["Wagahaiwanekodearu"] = 0.25, ["Kokoro"] = 0.25,
    };
    static readonly Dictionary<string, double> Hiro2Nudge = new()
    {
        ["BathroomTalk"] = 0.3, ["IronMaiden"] = 0.3, ["Perjury"] = 0.3, ["WitchesSabbath"] = 0.4, ["StrikeChi"] = 0.2,
        ["Wall"] = -0.3, ["Bullseye"] = -0.3, ["WardenCommand"] = -0.3, ["LifeSentence"] = -0.2,
    };
    static readonly Dictionary<string, double> HiroNudge = new()
    {
        ["StrikeJin"] = 0.5, ["Bullseye"] = 0.3, ["StrikeTen"] = 0.3, ["Wall"] = 0.3, ["BathroomTalk"] = 0.3, ["LaboursOfHiro"] = 0.3,
        ["GoodSleep"] = -0.3, ["Electrocution"] = -0.4, ["ForgeSpear"] = -0.4, ["YukiBackflip"] = -0.3,
    };
    // 12/17 all characters: picked >= 40% with midscan CI below 1.00, or picked <= 30% with CI above 1.00 (pickgap_all)
    static readonly Dictionary<(string, string), double> MidNudge = new()
    {
        [("HasumiLeia", "UnlimitedSpearWork")] = -0.6, [("HasumiLeia", "RapierMastery")] = 0.4,
        [("HikamiMeruru", "MeruruInfirmary")] = 0.4,
        [("JogasakiNoah", "WardenCommand")] = 0.4, [("JogasakiNoah", "WitchLanguageMastery")] = 0.4,
        [("JogasakiNoah", "Prison")] = 0.3, [("JogasakiNoah", "IronMaiden")] = 0.3,
        [("SaekiMiria", "Makeup")] = 0.4, [("SaekiMiria", "UncleWriting")] = 0.4,
        [("SakurabaEma", "Omurice")] = 0.4, [("SakurabaEma", "Question")] = 0.3, [("SakurabaEma", "Dissolve")] = 0.3,
        [("SawatariCoco", "InmuKing")] = 0.6,
        [("ShitoAlisa", "OpeningStatement")] = 0.4, [("ShitoAlisa", "Dissolve")] = 0.3,
    };
    static readonly Dictionary<(string, string), double> PickNudge = new()
    {
        [("NatsumeAnan", "SleepingPill")] = 0.4,
        // 12/17 mid-run forced add (3 seeds x 40, floors 3-20): GiveItATry -5.1 (bot value 1.82), SearchAnalyzeSolve -17.1,
        // DirtyEhe -10.7, Meruru NanokaPuzzle -13.0
        [("TachibanaSherry", "GiveItATry")] = -1.0,
        [("TachibanaSherry", "SearchAnalyzeSolve")] = -0.5,
        [("TachibanaSherry", "DirtyEhe")] = -0.5,
        [("HikamiMeruru", "NanokaPuzzle")] = -0.5,
    };

    /// <summary>cl_pick: colorless / event cards whose text score is far from what the card does in forced decks (all characters).</summary>
    static readonly Dictionary<string, double> ColorlessNudge = new()
    {
        ["PanicButton"] = -2.2, ["Prowess"] = -2.2, ["TheBomb"] = -0.8, ["MindBlast"] = -1.1, ["Restlessness"] = -1.4, ["Panache"] = -0.9, ["Omnislice"] = 0.1, ["Equilibrium"] = -0.15, ["RollingBoulder"] = -0.1, ["Fisticuffs"] = 0.75, ["Nostalgia"] = -0.3, ["HiddenGem"] = -0.45, ["Jackpot"] = -0.3, ["Splash"] = 0.2, ["DarkShackles"] = 0.1, ["Discovery"] = 0.35, ["SecretWeapon"] = 0.5, ["SecretTechnique"] = 0.5, ["Catastrophe"] = 0.25, ["Fasten"] = 0.2,
    };

    public double PickValue(CardModel c, Player? player, bool synergy = true)
    {
        double q = PickValueCore(c, player, synergy);
        if (this["xc_use"] > 0 && player != null) q = XcRules.PickAdjust(c, player, q);
        if (this["pick_run_values"] > 0 && player != null) q = PickRun(c, player, q);
        if (this["ema9_aeo_pick"] > 0 && player != null) q += EmaRules.AeonBonus(this, c, player, upgrade: false);
        return this["leia9_pick"] > 0 && player != null && IsLeia(player) ? Leia9Pick(c, player, q) : q;
    }

    /// <summary>
    /// leia9_pick: pick value over the threshold (CeremonialSword and FastForge are at about 0.45), from 2040 runs with 30% random reward choices.
    /// and the same cards added to 255 boss-fight decks. (first copy, further copies): a second TheCenterOfTheWorldIs does nothing.
    /// </summary>
    static readonly Dictionary<string, (double first, double dup)> Leia9Picks = new()
    {
        ["TheCenterOfTheWorldIs"] = (2.5, -0.5), ["StarburstStream"] = (-0.2, -0.5), ["StarSplash"] = (0.2, 0), ["SmoothMove"] = (0.42, -0.1), ["DefensiveStance"] = (0.6, 0.4),
    };
    /// <summary>Relics with which Rapier gives the second sword at the start of every fight.</summary>
    static bool SwordRelic(Player p) => p.Relics.Any(r => r.GetType().Name is "SwordOfJade" or "SwordOfStone" or "RitualSword" or "RitualSwordBloodied");
    double Leia9Pick(CardModel c, Player player, double q)
    {
        string n = c.GetType().Name;
        var deck = player.Deck.Cards.Where(k => k != c).ToList();
        bool Has(string x) => deck.Any(k => k.GetType().Name == x);
        if (Leia9Picks.TryGetValue(n, out var m))
        {
            double v = Has(n) ? m.dup : m.first;
            if (n == "StarburstStream" && !Has(n)) v += Has("CeremonialSword") || SwordRelic(player) ? 0.5 : 0;
            if (n == "DefensiveStance" && this["leia_stance"] <= 0) v = q - PickThreshold(player);   // the planner does not see it without leia_stance
            v *= 1 + this["pick_run_values"];   // the measured values of the other cards spread about twice as wide as the old ones
            return (1 - Math.Min(1, this["leia9_pick"])) * q + this["leia9_pick"] * v + Math.Min(1, this["leia9_pick"]) * PickThreshold(player);
        }
        return q;
    }


    /// <summary>
    /// Measured value of taking a card (pick_run_values.json, study/_8pick): character -> card -> points of run score over skipping the reward
    /// [act 1, 2, 3, usual old pick value in act 1, 2, 3]; "#..." rows hold the character's parameters:
    /// #line [a1, b1, a2, b2, a3, b3] points of a card without a row = a + b x (old value - threshold); #dup [1, 2, 3+ copies owned];
    /// #size [points per card, usual size] x 3 acts; #dyn [points per 1.0 of the deck-dependent part] x 3 acts.
    /// </summary>
    public static Dictionary<string, Dictionary<string, double[]>>? PickRunValues;
    /// <summary>The same table measured with two players (pick_run_mp).</summary>
    public static Dictionary<string, Dictionary<string, double[]>>? PickRunValuesMp;

    /// <summary>
    /// pick_run_values: old value blended with threshold + points / pick_run_scale, so every caller's comparison with PickThreshold becomes
    /// "worth more than skipping". The old value enters only through (old value now - its usual value in this act): the fixed nudges are in both
    /// and cancel; needs of the deck (block, damage, AoE, sets, combos, relics, upgraded offers) stay.
    /// </summary>
    double PickRun(CardModel c, Player player, double q)
    {
        if (PickRunValues == null || CardValues.Multiplayer && this["pick_run_mp"] <= 0 || c.Type is CardType.Status or CardType.Curse
            || CardValues.Character is not { } ch) return q;
        Dictionary<string, double[]>? tbl = null;
        if (!(CardValues.Multiplayer && PickRunValuesMp?.TryGetValue(ch, out tbl) == true) && !PickRunValues.TryGetValue(ch, out tbl)) return q;
        int act = Math.Clamp(player.RunState?.CurrentActIndex ?? 0, 0, 2);
        double th = PickThreshold(player), pts;
        if (tbl.TryGetValue(c.GetType().Name, out var row))
        {
            pts = row[act] + this["pick_run_dyn"] * (tbl.TryGetValue("#dyn", out var dyn) ? dyn[act] : 0) * Math.Clamp(q - row[3 + act], -1, 1);
            int own = Math.Min(3, player.Deck.Cards.Count(k => k.GetType() == c.GetType()));
            if (own > 0 && tbl.TryGetValue("#dup", out var dup)) pts += dup[own - 1];
        }
        else if (tbl.TryGetValue("#line", out var ln)) pts = ln[2 * act] + ln[2 * act + 1] * (q - th);
        else return q;
        if (tbl.TryGetValue("#size", out var sz)) pts += sz[2 * act] * (player.Deck.Cards.Count - sz[2 * act + 1]);
        double w = this["pick_run_values"];
        return (1 - w) * q + w * (th + (pts - this["pick_run_skip"]) / this["pick_run_scale"]);
    }

    double PickValueCore(CardModel c, Player? player, bool synergy)
    {
        double q = CardValues.PickQuality(c);
        if (player == null || c.Type is CardType.Status or CardType.Curse) return q;
        var deck = player.Deck.Cards.ToList();
        int n = Math.Max(1, deck.Count);
        double blockDen = deck.Sum(k => Var(k, "Block") + Var(k, "CalculatedBlock")) / n;
        double dmgDen = deck.Sum(k => (Var(k, "Damage") + Var(k, "CalculatedDamage")) * Math.Max(1, Var(k, "Repeat"))) / n;
        bool hasAoe = deck.Any(k => k.TargetType == TargetType.AllEnemies && Var(k, "Damage") > 0);
        int powers = deck.Count(k => k.Type == CardType.Power);
        const double target = 3.0; // 起始牌組約 3 傷害、2.5 格檔／張
        double cb = Var(c, "Block") + Var(c, "CalculatedBlock");
        double cd = (Var(c, "Damage") + Var(c, "CalculatedDamage")) * Math.Max(1, Var(c, "Repeat"));
        if (CardEffects.Get(c) is { } fx) { if (cb <= 0) cb = fx.block; if (cd <= 0) cd = fx.dmg; }
        if (cb > 0) q += this["w_need_block"] * Math.Min(1, cb / 10) * Math.Max(0, target - blockDen) / target;
        if (cd > 0) q += this["w_need_damage"] * Math.Min(1, cd / 12) * Math.Max(0, target - dmgDen) / target;
        if (!hasAoe && c.TargetType == TargetType.AllEnemies && cd > 0) q += this["w_need_aoe"];
        if (c.Type == CardType.Power && powers + 1 > this["power_cap_frac"] * n) q -= 0.3;
        q += RelicRules.PickBonus(c, player);
        if (synergy) q += this["w_archetype"] * Archetype.Bonus(c, player);
        if (synergy && this["w_syn_pick"] > 0 && Synergy != null && CardValues.Character is { } chs && Synergy.TryGetValue(chs, out var sy))
        {
            var nm = c.GetType().Name;
            foreach (var y in deck.Select(k => k.GetType().Name).Distinct())
                if (y != nm && sy.TryGetValue(string.CompareOrdinal(nm, y) < 0 ? nm + "|" + y : y + "|" + nm, out var sv)) q += this["w_syn_pick"] * sv;
        }
        q += this["w_equip_pick"] * CocoRules.PickBonus(c, player);
        if (this["ema_pick_majoka"] > 0) q += this["ema_pick_majoka"] * EmaRules.PickBonus(c, player);
        q += LoopBuildBonus(c, player) + HiroLoopBonus(c, player) + (this["loop_parts"] > 0 ? this["loop_parts"] * LoopParts.Pick(c, player) : 0);
        if (Confident() && (FreeCantrip(c) || this["confident_thin"] > 0 && ThinFriendly(c))) q += this["confident_skip"];
        // run-level checks (card_pairs_scan.ps1, 3 seeds all positive) the fight-level values miss
        if (this["mid_nudge"] > 0 && CardValues.Character is { } mch && MidNudge.TryGetValue((mch, c.GetType().Name), out var mn))
            q += this["mid_nudge"] * mn;
        if (this["weak_nudge"] > 0 && CardValues.Character is { } wch && WeakNudge.TryGetValue((wch, c.GetType().Name), out var wn))
            q += this["weak_nudge"] * wn;
        if (this["mago_nudge"] > 0 && CardValues.Character == "HoshoMago" && MagoNudge.TryGetValue(c.GetType().Name, out var mgn))
            q += this["mago_nudge"] * mgn;
        if (this["hiro_nudge"] > 0 && CardValues.Character == "NikaidoHiro" && HiroNudge.TryGetValue(c.GetType().Name, out var hn))
            q += this["hiro_nudge"] * hn;
        if (this["anan2_pick_koto"] > 0 && player != null && AnanOn(player))
        {
            string kn2 = c.GetType().Name;
            double kcp = kn2 == "Urusai" ? 3 : kn2 == "Brainwash" ? 0 : KotoCost(c), kgp = kn2 == "Bocchan" ? 4 : KotoGain(c);
            if (kcp > 0 || kgp > 0)
            {
                var dk2 = player.Deck.Cards.Where(k => k.Type is not CardType.Curse).ToList();
                double per = 5.0 / Math.Max(5, dk2.Count + 1);
                double surplus = AnanIncome(player) + per * dk2.Sum(k => KotoGain(k) - (k.GetType().Name == "Urusai" ? 3 : k.GetType().Name == "Brainwash" ? 0 : KotoCost(k)));
                if (kcp > 0) q += this["anan2_pick_koto"] * 0.15 * kcp * Math.Clamp(surplus / Math.Max(0.1, kcp * per), -0.5, 1);
                else q += this["anan2_pick_koto"] * 0.15 * kgp * Math.Clamp(-surplus / Math.Max(0.1, kgp * per), -1, 1);
            }
        }
        if (this["anan2_pick"] > 0 && CardValues.Character == "NatsumeAnan" && Anan2Nudge.TryGetValue(c.GetType().Name, out var an2n))
            q += this["anan2_pick"] * an2n;
        if (this["hiro2_pick"] > 0 && CardValues.Character == "NikaidoHiro" && Hiro2Nudge.TryGetValue(c.GetType().Name, out var hn2))
            q += this["hiro2_pick"] * hn2;
        if (this["pick_nudge"] > 0 && CardValues.Character is { } nch && PickNudge.TryGetValue((nch, c.GetType().Name), out var nudge))
            q += this["pick_nudge"] * nudge;
        // gambit_rule 2: forced into the start deck TheGambit costs every character (12/19: -56 run score, -14 even with
        // gambit_rule 1), but its 50 Block for 0 looks great -> never pick or buy it
        if (this["gambit_rule"] >= 2 && c.GetType().Name == "TheGambit") q -= 3;
        if (this["cl_pick"] > 0 && ColorlessNudge.TryGetValue(c.GetType().Name, out var cln)) q += this["cl_pick"] * cln;
        // dog_pick (Hiro): pick values come from starter-deck fights where the dog has only 5 HP. Dog cards hit for the dog's HP, so
        // they gain with the deck's summon total; summon cards gain with the dog cards already in the deck.
        if (this["dog_pick"] > 0 && player.Character?.GetType().Name == "NikaidoHiro")
        {
            var dk = player.Deck.Cards;
            double summons = dk.Sum(k => Var(k, "Summon"));
            int dogs = dk.Count(IsDogCard);
            if (IsDogCard(c)) q += this["dog_pick"] * summons / 10.0 / (1 + dogs);
            else if (Var(c, "Summon") > 0 && dogs > 0) q += this["dog_pick"] * 0.5 * Math.Min(2, dogs);
        }
        // FutureOfPotions without Meruru: forced into every starting deck it costs ~7-9 run score (5% self-kill per play adds up)
        if (this["fop_pick"] > 0 && c.GetType().Name == "FutureOfPotions"
            && !player.RunState.Players.Any(pl => pl.Character?.GetType().Name == "HikamiMeruru")) q -= this["fop_pick"];
        // 瑪格：集滿其餘 21 種塔羅牌 → 塔羅牌組加入「世界」（抽牌堆空時打出即勝利）。未擁有的塔羅種類加分，越接近集滿越高
        if (this["w_tarot_collect"] > 0 && IsTarot(c) && c.GetType().Name != "TheWorld")
        {
            var owned = deck.Where(IsTarot).Select(k => k.GetType().Name).ToHashSet();
            if (!owned.Contains(c.GetType().Name) && !owned.Contains("TheWorld"))
                q += this["w_tarot_collect"] * (0.5 + owned.Count / 21.0);
        }
        if (this["mer8_pick"] > 0 && player.Character?.GetType().Name == "HikamiMeruru" && c.GetType().Name is "CollectPotions" or "WitchesCauldron" or "PrimalPotionPower"
            && !deck.Any(k => k.GetType() == c.GetType())) q += this["mer8_pick"];
        if (this["meruru2_pick"] > 0 && player.Character?.GetType().Name == "HikamiMeruru" && c.GetType().Name is "Immolation" or "WitchLanguageMastery"
            && !deck.Any(k => k.GetType() == c.GetType())) q += this["meruru2_pick"] * 0.4;
        if (this["miria2_nudge"] > 0 && CardValues.Character == "SaekiMiria" && Miria2Nudge.TryGetValue(c.GetType().Name, out var mi2))
            q += this["miria2_nudge"] * ((player.RunState?.CurrentActIndex ?? 0) == 0 ? mi2.a1 : mi2.a2);
        if (this["miria2_ramen_pick"] > 0 && c.GetType().Name == "PepperRamen" && MiriaOn(player) && !deck.Any(k => k.GetType().Name == "PepperRamen"))
            q += this["miria2_ramen_pick"];
        if (this["mago2_pick"] > 0 && CardValues.Character == "HoshoMago" && Mago2Nudge.TryGetValue(c.GetType().Name, out var mg2))
            q += this["mago2_pick"] * ((player.RunState?.CurrentActIndex ?? 0) == 0 ? mg2.a1 : mg2.a2);
        if (this["mago2_world"] > 0 && IsTarot(c) && c.GetType().Name != "TheWorld")
        {
            var ownedW = deck.Where(IsTarot).Select(k => k.GetType().Name).ToHashSet();
            if (ownedW.Count >= 14 && !ownedW.Contains(c.GetType().Name) && !ownedW.Contains("TheWorld"))
                q += this["mago2_world"] * (ownedW.Count - 13) / 7.0;
        }
        if (this["mago8_pick"] > 0 && IsTarot(c) && IsMago(player) && Mago8Vals.TryGetValue(c.GetType().Name, out var m8))
        {
            bool late8 = (player.RunState?.CurrentActIndex ?? 0) >= 1, own8 = deck.Any(k => k != c && k.GetType() == c.GetType());
            double g8 = (late8 ? own8 ? m8.lateDup : m8.late : own8 ? m8.dup : m8.first) + (c.IsUpgraded ? m8.up : 0);
            if (this["mago8_pair"] > 0 && !own8)
                foreach (var (x, y, b8) in Mago8Pairs)
                    if (c.GetType().Name == x || c.GetType().Name == y)
                        g8 += this["mago8_pair"] * b8 * (deck.Any(k => k.GetType().Name == (c.GetType().Name == x ? y : x)) ? 0.45 : -0.55);
            q = PickThreshold(player) + this["mago8_pick"] * (g8 - this["mago8_pick_min"]);
        }
        if (this["mago8_collect"] > 0 && IsTarot(c) && c.GetType().Name != "TheWorld" && IsMago(player))
        {
            var kinds = deck.Where(IsTarot).Select(k => k.GetType().Name).ToHashSet();
            int missing = 21 - kinds.Count;   // this card included
            if (!kinds.Contains("TheWorld") && !kinds.Contains(c.GetType().Name) && missing is >= 1 and <= 6)
                q += this["mago8_collect"] * Math.Pow(0.6, missing - 1);
        }
        if (this["mago8_parity"] > 0 && IsMago(player) && deck.Any(k => k.GetType().Name == "TheWorld"))
            q += this["mago8_parity"] * (WorldParity(player, deck.Count + 1) - WorldParity(player, deck.Count));
        // mago_combo: the card's own or a deck card's bonus switches on (MajorArcana.cs deck checks). Pair = 1, triple = 1 when this card
        // completes the set, 0.4 when it is the second piece. Counted once per set; owning the card already gives nothing.
        if (this["mago_combo"] > 0 && IsTarot(c))
        {
            var own = deck.Where(IsTarot).Select(k => k.GetType().Name).ToHashSet();
            var nm = c.GetType().Name;
            if (!own.Contains(nm))
            {
                double mcb = 0;
                foreach (var set in MagoCombos)
                {
                    if (!set.Contains(nm)) continue;
                    int have = set.Count(s => own.Contains(s));
                    if (have == set.Length - 1) mcb += 1;
                    else if (set.Length >= 3 && have >= 1) mcb += 0.4;
                }
                q += this["mago_combo"] * mcb;
            }
        }   // 可可：補齊同系列套裝的部位（也影響拿不拿）   // 只影響「選哪張」，不影響「拿不拿」（門檻判斷傳 synergy: false）

        // mahou_chase_pick: Majoka sources are how the Mahou card is first earned (Majoka 100 in one fight)
        // atk_pick: pick what the deck needs - attacks when the attack share is low
        if (this["atk_pick"] > 0 && player != null && c.Type == CardType.Attack)
        {
            double share = RelicRules.AttackShare(player), tgt = this["atk_target"];
            if (share < tgt) q += this["atk_pick"] * (tgt - share) / tgt;
        }
        if (this["mahou_chase_pick"] > 0 && MajokaGain(c) > 0 && !HasMahou(player))
            q += this["mahou_chase_pick"] * MajokaGain(c) / 20.0;
        // wv_pick (user 12/17: Hiro's Majoka build ends fights with WorldVanquisher at 250 Majoka): take it once the deck has
        // Majoka sources, and Majoka sources once it is in the deck
        if (this["wv_pick"] > 0)
        {
            var dk = player.Deck.Cards;
            double deckMk = dk.Sum(k => MajokaGain(k));
            if (c.GetType().Name == "WorldVanquisher" && !dk.Any(k => k.GetType().Name == "WorldVanquisher"))
                q += this["wv_pick"] * Math.Min(1.5, deckMk / 40.0);
            else if (MajokaGain(c) > 0 && dk.Any(k => k.GetType().Name == "WorldVanquisher"))
                q += this["wv_pick"] * Math.Min(1.0, MajokaGain(c) / 20.0);
        }
        // potion engine powers (user 12/12): the first one matters a lot, after it the slots already overflow
        if ((this["engine_dup"] > 0 || this["engine_first"] > 0) && c.GetType().Name is "PotionFactory" or "AutomatedPotionMix")
        {
            int have = deck.Count(k => k.GetType().Name is "PotionFactory" or "AutomatedPotionMix");
            q += have == 0 ? this["engine_first"] : -this["engine_dup"] * Math.Min(have, 2);
            if (this["meruru2_engine"] > 0 && player.Character?.GetType().Name == "HikamiMeruru")
                q += this["meruru2_engine"] * (have == 1 ? 1 : have == 2 ? 0.5 : have == 0 && c.GetType().Name == "PotionFactory" ? 1 : 0);
        }
        q += this["w_boss_prep"] * EncounterRules.BossPick(c, player);
        // 本幕王適性（資料驅動，boss_fit.json）：這張卡打本幕王的表現比它平均表現好多少；王已擊敗則不加
        if (this["w_boss_fit"] > 0 && BossFit != null && player != null
            && (player.RunState as MegaCrit.Sts2.Core.Runs.RunState)?.Act?.BossEncounter?.Id.Entry is { } bossId
            && BossFit.TryGetValue(player.Character.GetType().Name + "|" + bossId, out var fitMap)
            && fitMap.TryGetValue(c.GetType().Name, out var fit))
            q += this["w_boss_fit"] * fit;
        q += this["noah_conflict"] * NoahRules.PickConflict(c, player);
        // late-game value (late_values.py: z-score change from act-1 to act-2 snapshot gauntlet); 0.1 per z
        if (this["late_pick_w"] > 0 && LateValues != null && CardValues.Character is { } ch
            && LateValues.TryGetValue(ch, out var lv) && lv.TryGetValue(c.GetType().Name, out var lb))
            q += this["late_pick_w"] * 0.1 * lb;
        // 探索選卡學到的價值（pick_values.py，分數單位）：每 10 分 ≈ 0.5 品質
        if (this["w_pick_learn"] > 0 && PickLearned != null && CardValues.Character is { } chp
            && PickLearned.TryGetValue(chp, out var pl) && pl.TryGetValue(c.GetType().Name, out var pv))
            q += this["w_pick_learn"] * 0.05 * pv;
        return q;
    }

    /// <summary>本回合要用幾瓶藥水：危險或大戰第一回合全用；藥水欄滿了用一瓶（避免新藥水浪費）。</summary>
    internal static double PVar(PotionModel p, string key) =>
        p.DynamicVars.TryGetValue(key, out var v) ? (double)v.BaseValue : 0;

    /// <summary>
    /// 依當下戰況逐瓶判斷要用哪些藥水（potion_smart=1，所有角色通用）：

    /// 格擋：漏傷 ≥ 藥水格擋 ×0.6；回血：缺血夠多且（血量 &lt; 40% 或本回合手牌攻擊可結束戰鬥）；

    /// 力量：手牌攻擊段數 × 力量 ≥ 8；傷害：可擊殺一隻或大戰；虛弱：敵方預告 ≥ 12；

    /// 其他（抽牌、能量…）：大戰第一回合或危險時。瀕死時全部用掉；欄位滿時用當下價值最高的一瓶。

    /// </summary>
    public List<PotionModel> SmartPotions(Player player, ICombatState combat, int turn, bool bigFight, ISet<string> never, bool freeOne = false)
    {
        var res = new List<PotionModel>();
        var pots = player.Potions.Where(p => !never.Contains(p.GetType().Name)).ToList();
        PotionRules.Fix = this["pot_fix"] > 0;
        if (this["hiro8_heal"] > 0 && HealStall(player, combat, turn) > 0) return res;
        // 只考慮現在喝下去有實際效果的藥水（角色限定、當下無效、自動觸發的都排除）
        if (this["potion_effect"] > 0) pots = pots.Where(p => PotionRules.Effective(p, player, combat)).ToList();
        // user 12/12: a Catalyst is never drunk - it is kept to craft (normal + Catalyst -> greater, 3 Catalysts -> Tredecim)
        if (KeepCatalyst(player)) pots = pots.Where(p => p.GetType().Name != "Catalyst").ToList();
        if (this["b2_potion"] > 0) pots = pots.Where(p => !EncounterRules.HoldPotion(p, combat)).ToList();
        if (this["mer8_stock"] > 0 && Mer8Lab(player) && player.RunState.Players.Count <= 1 && !BigRoom(combat)
            && player.Creature.CurrentHp >= this["mer8_stock"] * player.Creature.MaxHp)
        {   // kept for the next elite / boss: the wanted Greater Flex and one Flex waiting for its Catalyst
            int gf = 0, fl = GreaterFlexes(player) < StockN(player) ? 0 : 1;
            pots = pots.Where(p => !(p.GetType().Name == "GreaterFlexPotion" && gf++ < StockN(player) || p.GetType().Name == "FlexPotion" && fl++ < 1)).ToList();
        }
        if (pots.Count == 0) return res;
        bool lateBoss = this["b2_potion"] > 0 && EncounterRules.PotionBoss(combat);
        var c = player.Creature;
        int unmet = Math.Max(0, IncomingDamage(player, combat) - c.Block);
        // potion_judge (user 12/12: judge the real effect, not drink everything): danger no longer dumps the rack - the normal
        // rules run, then only what this hit needs is added (see the end of this method)
        // potion_judge 0.5 = last stand only (danger keeps the old dump)
        bool judgeDanger = this["potion_judge"] >= 1 && unmet >= this["potion_danger"] * (c.CurrentHp + DlSpare(player));
        if (!judgeDanger && unmet >= this["potion_danger"] * (c.CurrentHp + DlSpare(player)))                 // 瀕死：全部用掉
        {
            // Meruru hold: a normal heal is not needed to survive a non-lethal hit - keep it for its Catalyst upgrade;
            // drink the rest first so the cauldron may give that Catalyst
            if (this["meruru_heal_hold"] > 0 && unmet < c.CurrentHp && this["meruru_v2"] > 0 && MeruruOn(player)
                && player.Character?.GetType().Name == "HikamiMeruru" && player.Relics.Any(r => r.GetType().Name == "WitchesCauldron")
                && !(this["meruru_pot_free"] >= 2 && player.Deck.Cards.Any(k => k.GetType().Name is "PotionFactory" or "AutomatedPotionMix")))
            {
                var keep = pots.Where(p => PVar(p, "Heal") <= 0 || p.GetType().Name.StartsWith("Greater")).ToList();
                return keep.OrderBy(p => PVar(p, "Heal") > 0 ? 1 : 0).ToList();
            }
            if (this["meruru_dump"] > 0 && player.Character?.GetType().Name == "HikamiMeruru")
                return MeruruRules.DangerDump(pots, player).Where(p => p.GetType().Name != "FlexPotion" || !FlexHold(player, combat)).ToList();
            return pots;
        }

        var hand = player.PlayerCombatState?.Hand.Cards.ToList() ?? new();
        var enemies = combat.Enemies.Where(e => e.IsAlive).ToList();
        int atkHits = hand.Where(k => k.Type == CardType.Attack).Sum(Hits);
        int affHits = 0;
        {   // attack hits the energy left can pay for, cheapest first
            int e = player.PlayerCombatState?.Energy ?? 0;
            foreach (var k in hand.Where(k => k.Type == CardType.Attack && !k.EnergyCost.CostsX && k.CanPlay(out _, out _))
                         .OrderBy(k => k.EnergyCost.GetResolved()))
            {
                int cost = Math.Max(0, k.EnergyCost.GetResolved());
                if (cost > e) break;
                e -= cost; affHits += Hits(k);
            }
        }
        double handDmg = hand.Where(k => k.Type == CardType.Attack).Sum(k => AttackDamage(k) * Hits(k));
        bool finishing = enemies.Count > 0 && enemies.Sum(e => e.CurrentHp + e.Block) <= handDmg;
        int missing = c.MaxHp - c.CurrentHp;
        int incoming = IncomingDamage(player, combat);
        // elite fights: no blanket turn-1 use; each potion only on its own condition (strength with attacks in hand, damage that
        // kills, Weak vs a big hit) or in danger, so more potions reach the act boss (user 12/10: hold potions for the known boss)
        // Meruru makes potions every turn (PotionSelect, AutomatedPotionMix, PotionFactory): use them in normal fights too and
        // drink heals that fit, so the slots stay open for new ones (user play 12/11)
        // meruru_pot_free 2: only once the deck has a potion engine power (user: "we also get potions from PotionFactory /
        // AutomatedPotionMix"); before that, potions are kept for the act boss
        bool engineFree = this["meruru_pot_free"] > 0 && MeruruOn(player) && player.Character?.GetType().Name == "HikamiMeruru"
                          && (this["meruru_pot_free"] < 2 || player.Deck.Cards.Any(k => k.GetType().Name is "PotionFactory" or "AutomatedPotionMix" || this["mer8_collect"] > 0 && k.GetType().Name == "CollectPotions"));
        bool eliteSave = this["elite_pot_save"] > 0 && combat.Encounter?.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Elite
                         && c.CurrentHp >= this["elite_pot_save"] * c.MaxHp;
        bool merV2 = this["meruru_v2"] > 0 && MeruruOn(player) && player.Character?.GetType().Name == "HikamiMeruru";
        if (player.Character?.GetType().Name == "HikamiMeruru")
        {   // only the crafting player sets these (multiplayer)
            RelicRules.CraftByValue = merV2;
            RelicRules.CraftSplit = merV2 && this["craft_split"] > 0;
            RelicRules.CraftSplitNeed = (int)this["craft_split_need"];
            RelicRules.RackClear = merV2 && this["mer8_clear"] > 0 ? RackClear : null;
            RelicRules.CraftHold = merV2 && (this["mer8_cat_keep"] > 0 || this["mer8_clear"] > 0 || this["mer8_stock"] > 0 || this["mer8_no13"] > 0) ? CraftHold : null;
        }
        bool stall = Stalling(player, combat, turn), stall2 = Mer2Stall(player, combat, turn);
        // suck_full (user 12/12, Fossil Stalker): an attacker with Suck gains Strength from any hit that gets through,
        // so block potions aim at a full block (no leak threshold, no "one 5 is enough" split)
        bool suckFull = this["suck_full"] > 0 && SuckAttacker(player, combat);
        bool healAny = this["meruru_heal_any"] > 0 && engineFree;
        // mp_pot_share 2: every character shares Strength / spare heals, not only Meruru
        bool share = player.RunState.Players.Count > 1
                     && (this["mp_pot_share"] >= 2 || this["mp_pot_share"] > 0 && player.Character?.GetType().Name == "HikamiMeruru");
        PotionRules.ShareStr = share;
        bool holdHeal = this["meruru_heal_hold"] > 0 && merV2 && !engineFree && player.Relics.Any(r => r.GetType().Name == "WitchesCauldron");

        // a potion that is not a crafting part (Catalyst, lesser halves) nor an upgraded one worth saving
        static bool Loose(PotionModel p) => p.GetType().Name is var n && n != "Catalyst" && n != "Tredecim"
                                            && !n.StartsWith("Lesser") && !n.StartsWith("Greater");
        double Value(PotionModel p)
        {
            string n = p.GetType().Name;
            double block = PVar(p, "Block"), heal = PVar(p, "Heal"), str = PVar(p, "StrengthPower") + PVar(p, "Strength"),
                dmg = PVar(p, "Damage"), weak = PVar(p, "WeakPower");
            if (n.Contains("Flex") && str <= 0) str = 2;
            // Meruru v2: Catalyst is a crafting part (normal + Catalyst -> greater), a lone lesser potion waits for its pair
            if (merV2 && n == "Catalyst") return 0;
            if (merV2 && n.StartsWith("Lesser") && block <= 0 && heal <= 0 && !(str > 0 && atkHits * str >= 8)) return 0;
            if (merV2 && n == "FlexPotion" && FlexHold(player, combat)) return 0;
            if (merV2 && this["mer8_flex_aff"] > 0 && n is "FlexPotion" or "LesserFlexPotion")
                return affHits * str >= (n == "FlexPotion" ? this["mer8_flex_aff"] : Math.Min(8, this["mer8_flex_aff"])) ? 1 + affHits * str / 10.0 : 0;
            if (merV2 && n == "GreaterFlexPotion" && this["mer8_late"] > 0 && bigFight && Mer8Lab(player) && turn > 1 && player.HasOpenPotionSlots && c.CurrentHp >= 0.25 * c.MaxHp)
            {
                FlexGain(player, combat, out var turnsLeft);
                if (turnsLeft <= this["mer8_late"]) return 0;
            }
            // Greater Flex is permanent Strength: drink it at once in any fight that lasts
            if (merV2 && n == "GreaterFlexPotion" && (bigFight || turn <= 2 || this["meruru_hall_use"] > 0 && !finishing) && atkHits > 0) return 2;
            if (this["potion_effect"] > 0 && heal <= 0)
                heal = n switch { "BloodPotion" => 0.2 * c.MaxHp, "RegenPotion" => 15, "Ambergris" => 0.1 * c.MaxHp, _ => 0 };
            if (this["pot_fix"] > 0)
                switch (n)
                {
                    case "Ambergris": heal = 0.5 * c.MaxHp; break;   // 50% of max HP (and an extra turn), not 10%
                    case "RegenPotion":   // 5+4+3+2+1 over five turns: drunk while the fight still lasts, worthless as it ends
                        double rt = player.PlayerCombatState is { } pr ? RemainingTurns(player, pr, enemies) : 0;
                        return (bigFight || c.CurrentHp < this["potion_heal_below"] * c.MaxHp) && missing >= 8 && !finishing && rt >= 2.5 ? 2.5 : 0;
                    case "FruitJuice": return 3;                      // +5 max HP for the run: nothing to wait for, frees the slot
                    case "EntropicBrew": return player.HasOpenPotionSlots || pots.Count > 1 && bigFight ? 0.5 : 0;   // fills the open slots
                    case "LiquidMemories": return bigFight && !eliteSave ? 1 : 0;
                    // enemy Strength -7 this turn / attacks -30% for four turns: judged by the hits announced, not as our Strength
                    case "ShacklingPotion": return bigFight && SaveNow(p, player, combat, unmet) >= 12 ? 2 : 0;
                    case "BeetleJuice" or "GreaterBeetleJuice" when turn > 1: return bigFight && incoming >= 10 ? 1.5 : 0;
                }
            if (this["pot_draw"] > 0 && RefillPotions.Contains(n) && (!merV2 || this["mer8_draw"] > 0))
            {
                var play = hand.Where(k => k.Type is not (CardType.Status or CardType.Curse) && !k.Keywords.Contains(CardKeyword.Unplayable) && (k.EnergyCost.CostsX || k.CanPlay(out _, out _))).ToList();
                bool poor = !play.Any(k => k.EnergyCost.CostsX) && play.Sum(k => Math.Max(0, k.EnergyCost.GetResolved())) < (player.PlayerCombatState?.Energy ?? 0);
                // Bottled Potential / Glowwater replace the hand: only once it is played out
                if (n is "BottledPotential" or "GlowwaterPotion") return bigFight && poor && play.Count <= 1 ? 1 : 0;
                return bigFight && !eliteSave && (poor || turn >= this["pot_hold_turn"] + 1) ? 1 : 0;
            }
            // potions held back for the turn they do something (pot_hold_*)
            switch (n)
            {
                case "SkillPotion" when this["pot_hold_skill"] > 0:
                    return bigFight && !eliteSave && (turn >= this["pot_hold_turn"] || unmet - HandBlockEstimate(player) >= this["pot_hold_skill"]) ? 1 : 0;
                case "AttackPotion" when this["pot_hold_attack"] > 0:
                {
                    int e = player.PlayerCombatState?.Energy ?? 0; double d = 0;
                    foreach (var k in hand.Where(k => k.Type == CardType.Attack && !k.EnergyCost.CostsX && k.CanPlay(out _, out _)).OrderByDescending(k => AttackDamage(k) * Hits(k) / Math.Max(0.5, k.EnergyCost.GetResolved())))
                        if (Math.Max(0, k.EnergyCost.GetResolved()) is var ac && ac <= e) { e -= ac; d += AttackDamage(k) * Hits(k); }
                    bool kill = enemies.Any(x => x.CurrentHp + x.Block > d && x.CurrentHp + x.Block <= d + this["pot_hold_attack"]);
                    return bigFight && !eliteSave && (kill || turn >= this["pot_hold_turn"]) ? 1 : 0;
                }
                case "SpeedPotion" when this["pot_hold_speed"] > 0:
                {
                    int e = player.PlayerCombatState?.Energy ?? 0, k5 = 0;
                    foreach (var k in hand.Where(k => Var(k, "Block") > 0 && !k.EnergyCost.CostsX && k.CanPlay(out _, out _)).OrderBy(k => k.EnergyCost.GetResolved()))
                    {
                        int cost = Math.Max(0, k.EnergyCost.GetResolved());
                        if (cost > e) break;
                        e -= cost; k5++;
                    }
                    double g = Math.Min(unmet - HandBlockEstimate(player), 5.0 * k5);
                    return bigFight && g >= this["pot_hold_speed"] ? 1 + g / 10 : 0;
                }
                case "FlexPotion" when this["pot_hold_flex"] > 0 && !merV2:
                    return bigFight && affHits * str >= this["pot_hold_flex"] ? 1 + affHits * str / 10.0 : 0;
                case "EnergyPotion" or "GreaterEnergyPotion" when this["pot_hold_energy"] > 0 && (!merV2 || this["mer8_energy"] > 0):
                {
                    int need = hand.Where(k => k.Type is not (CardType.Status or CardType.Curse) && !k.Keywords.Contains(CardKeyword.Unplayable)).Sum(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved()))
                               - (player.PlayerCombatState?.Energy ?? 0);
                    return bigFight && !eliteSave && (need >= this["pot_hold_energy"] || turn >= this["pot_hold_turn"] && need > 0) ? 1 : 0;
                }
                case "Duplicator" or "GigantificationPotion" when this[n == "Duplicator" ? "pot_hold_dup" : "pot_hold_giant"] > 0:
                {
                    bool atkOnly = n != "Duplicator";
                    double w = hand.Where(k => k.Type is not (CardType.Status or CardType.Curse) && (!atkOnly || k.Type == CardType.Attack) && k.CanPlay(out _, out _))
                        .Select(k => PlayWeight(k, player, combat, atkOnly)).DefaultIfEmpty(0).Max();
                    return bigFight && !eliteSave && (w >= this[atkOnly ? "pot_hold_giant" : "pot_hold_dup"] || turn >= this["pot_hold_turn"] && w > 0) ? 1 : 0;
                }
                case "LuckyTonic" when this["pot_hold_buffer"] > 0:
                    return bigFight && !eliteSave && (turn >= this["pot_hold_turn"] || unmet - HandBlockEstimate(player) >= this["pot_hold_buffer"]) ? 1 : 0;
            }
            // 大戰第一回合：進攻／輔助藥水照舊規則直接用（避免帶著藥水死掉）；只有格擋、回血依狀況

            if (bigFight && (turn == 1 || lateBoss) && block <= 0 && heal <= 0 && !(this["energy_potion_plan"] > 0 && PVar(p, "Energy") > 0) && !eliteSave) return 1;
            // mp_pot_share: a Strength potion headed to a teammate is judged by that teammate's attacks
            if (share && str > 0 && PotionRules.AllyTarget(p, player, combat) is { } ts && ts != c)
            {
                bool perm = PotionRules.IsPermStr(n);
                double h = PotionRules.StrHits(ts, perm);
                if (perm) return (bigFight || turn <= 2) && h > 0 ? 2 : 0;
                return h * str >= 8 ? 1 + h * str / 10.0 : 0;
            }
            if ((block > 0 || heal > 0) && PotionRules.AllyTarget(p, player, combat) is { } t && t != c)
            {   // multiplayer: judge by the teammate the potion would go to
                int tUnmet = Math.Max(0, IncomingDamage(t.Player!, combat) - t.Block), tMiss = t.MaxHp - t.CurrentHp;
                if (block > 0) return tUnmet > 0 && tUnmet >= this["potion_block_leak"] * block ? 1 + Math.Min(tUnmet, block) / 10.0 : 0;
                // mp_pot_share: potions Meruru makes again (engine) or that would overflow the rack heal a teammate freely
                if (share && (engineFree || player.MaxPotionCount - player.Potions.Count() <= 1)) return tMiss >= heal * 0.8 ? 1 + heal / 10.0 : 0;
                return tMiss >= heal * 0.8 && (t.CurrentHp < this["potion_heal_below"] * t.MaxHp || tUnmet >= t.CurrentHp) ? 1 + heal / 10.0 : 0;
            }
            // suck_full: vs Suck any leak gives the attacker Strength -> any leak is worth a block potion
            if (block > 0 && suckFull) return unmet > 0 ? 1 + Math.Min(unmet, block) / 10.0 : 0;
            if (block > 0) return unmet > 0 && unmet >= this["potion_block_leak"] * block ? 1 + Math.Min(unmet, block) / 10.0 : 0;
            // user 12/12: with the engine running, heals are not kept - drink them whenever HP is missing, or to open a slot
            if (heal > 0 && (stall || healAny)) return missing > 0 || player.MaxPotionCount - player.Potions.Count() <= 1 ? 1 + heal / 10.0 : 0;
            if (stall && dmg > 0) return 0;   // keep the last enemy alive while healing up
            if (heal > 0 && engineFree) return missing >= heal ? 1 + heal / 10.0 : 0;   // potion engine: overflowing heals free a slot
            // no engine yet: a normal heal is worth 2x once a Catalyst upgrades it (cauldron) - keep it until the fight's end,
            // danger (checked above) or a full rack (user F6: Clarity first for the Catalyst, then Greater PainKiller)
            if (heal > 0 && holdHeal && !n.StartsWith("Greater") && !finishing && player.HasOpenPotionSlots
                && unmet < this["heal_hold_unmet"] * c.CurrentHp) return 0;
            if (heal > 0) return missing >= heal * 0.8 && (c.CurrentHp < this["potion_heal_below"] * c.MaxHp || finishing) ? 1 + heal / 10.0 : 0;
            // meruru_hall_use: this-turn Strength (Flex, lesser Flex) counts only the attacks the energy left can pay for
            // (F6 trace: a Flex crafted mid-turn was drunk with one Strike playable)
            if (str > 0 && this["meruru_hall_use"] > 0 && merV2 && !bigFight && n != "GreaterFlexPotion")
                return affHits * str >= 8 ? 1 + affHits * str / 10.0 : 0;
            if (str > 0) return atkHits * str >= 8 ? 1 + atkHits * str / 10.0 : 0;
            if (dmg > 0) return bigFight && !eliteSave || enemies.Any(e => e.CurrentHp + e.Block <= dmg) ? 1 + dmg / 10.0 : 0;
            if (weak > 0) return incoming >= 12 ? 1 + incoming / 20.0 : 0;
            if (this["energy_potion_plan"] > 0 && PVar(p, "Energy") > 0) return 0;   // energy potions: judged by the turn plan (RunSim)
            return bigFight && (turn == 1 || this["pot_late"] > 0) && !eliteSave ? 1 : 0;           // 抽牌、能量、未知：沿用大戰第一回合
        }
        // 只需騰出一格（即將產生藥水）：用當下價值最高的一瓶
        if (stall2) return Mer2StallPotions(pots, player, unmet, missing, freeOne);
        if (freeOne) return new List<PotionModel> { pots.OrderByDescending(Value).ThenBy(RackOrder).ThenBy(p => p.GetType().Name == "Catalyst" ? 2 : p.GetType().Name.StartsWith("Lesser") ? 1 : 0).First() };
        // 普通戰把藥水留給菁英／Boss：只在欄位滿（下方）或瀕死（上方）時用；大戰才依戰況逐瓶判斷
        if (bigFight || this["potion_hallway"] > 0 || engineFree)
        {
            foreach (var p in pots) if (Value(p) > 0) res.Add(p);
        }
        // meruru_hall_block (user F3-F9: block potions drunk in hallway fights whenever hits get through; PotionSelect makes
        // more, and ps_as_block already planned them as block): block potions by the leak rule in normal fights too
        else if (this["meruru_hall_block"] > 0 && merV2 || this["hall_block_all"] > 0)
        {
            // meruru_hall_use (F3 trace: a Greater Flex made on T2 was held all fight): the PotionSelect families (Block, Flex,
            // PainKiller - lesser, normal, greater) are made again every fight, so they are used by their own rules here too
            // normal / lesser PainKillers wait for a Catalyst (5 -> 12; user F6: Clarity first, then Greater PainKiller)
            static bool Family(PotionModel p) => p.GetType().Name is var n && (n.Contains("Block") || n.Contains("Flex") || n == "GreaterPainKillerPotion");
            foreach (var p in pots)
                if ((PVar(p, "Block") > 0 || this["meruru_hall_use"] > 0 && Family(p)) && Value(p) > 0) res.Add(p);
            // ps_drink_now (user 12/13, confirmed: "on purpose, to free the slot and roll the Catalyst"): whenever an attack
            // comes, lesser / normal Block potions are drunk until it is covered, overshoot allowed (Greater Block keeps its rule)
            if (this["ps_drink_now"] > 0)
            {
                int needB = Math.Max(0, IncomingDamage(player, combat) - c.Block) - (int)res.Sum(p => PVar(p, "Block"));
                foreach (var p in pots.Where(p => !res.Contains(p) && PVar(p, "Block") > 0 && !p.GetType().Name.StartsWith("Greater"))
                             .OrderBy(p => PVar(p, "Block")))
                {
                    if (needB <= 0) break;
                    res.Add(p); needB -= (int)PVar(p, "Block");
                }
            }
            // ps_heal_cat: the Greater PainKiller it made is drunk once its heal is missing (made again next fight)
            if (this["ps_heal_cat"] > 0)
                foreach (var p in pots.Where(p => !res.Contains(p) && p.GetType().Name == "GreaterPainKillerPotion" && missing >= 0.8 * PVar(p, "Heal")))
                    res.Add(p);
        }
        else if (suckFull)   // any character, hallway: block potions to stop a Suck attacker from growing
        {
            foreach (var p in pots) if (PVar(p, "Block") > 0 && Value(p) > 0) res.Add(p);
        }
        else if (PotionRules.AllyAware)                                   // 普通戰：隊友這回合會死才用
        {
            foreach (var q in pots)
                if (PotionRules.AllyTarget(q, player, combat) is { } at && at != c
                    && Math.Max(0, IncomingDamage(at.Player!, combat) - at.Block) >= at.CurrentHp && Value(q) > 0) res.Add(q);
        }
        if (this["pot_fix"] > 0)
        {
            // hallway fights too: Fruit Juice at once, Entropic Brew while a slot is open (it returns at least two potions for one)
            foreach (var p in pots.Where(p => !res.Contains(p) && (p.GetType().Name == "FruitJuice" || p.GetType().Name == "EntropicBrew" && player.HasOpenPotionSlots))) res.Add(p);
            // the brew goes last: every potion drunk before it is one more slot filled
            res = res.OrderBy(p => p.GetType().Name == "EntropicBrew" ? 1 : 0).ToList();
        }
        // eruption_hold (user 12/12 Waterfall Giant: Block potions saved for the 41-damage eruption after it falls; the bot drank
        // them on 16-damage turns and took 27 from the eruption): while the eruption is still to come, Block potions are kept
        // as long as the held Block does not exceed it
        if (EruptionLeft(player, combat) is var erupt && erupt > 0)
        {
            double held = pots.Sum(p => PVar(p, "Block"));
            foreach (var p in res.Where(p => PVar(p, "Block") > 0).OrderBy(p => PVar(p, "Block")).ToList())
                if (held - PVar(p, "Block") < erupt) res.Remove(p);
                else held -= PVar(p, "Block");
        }
        // user 12/12: with the engine running, reward potions that are hard to pair (Vulnerable, Weak, Energy, Beetle...) are
        // used freely to make room - drink as many as the engine will make before the next turn (AutomatedPotionMix at this
        // turn's end, PotionFactory at the next start) minus the open slots, best-fitting first
        if (this["meruru_make_room"] > 0 && merV2)
        {
            int make = c.Powers.Where(pw => pw.GetType().Name is "PotionFactoryPower" or "AutomatedPotionMixPower").Sum(pw => (int)pw.Amount);
            int need = make - (player.MaxPotionCount - player.Potions.Count()) - res.Count;
            if (need > 0)
                foreach (var p in pots.Where(p => !res.Contains(p) && Loose(p)).OrderByDescending(Value).Take(need)) res.Add(p);
        }
        // meruru_heal_end (user 12/12: early on HP is kept up by blocking and PotionSelect heals): in hallway fights without
        // the engine, heals are drunk as the fight is won (they are made again next fight), when the HP they give is missing
        if (this["meruru_heal_end"] > 0 && merV2 && !bigFight && !engineFree && finishing)
            foreach (var p in pots.Where(p => !res.Contains(p) && PVar(p, "Heal") > 0 && missing >= PVar(p, "Heal") * 0.8)) res.Add(p);
        if (judgeDanger)
        {
            // the cards in hand block first; then potions by HP saved this turn (block, Weak on the big hitter, a kill of an
            // attacker) until the hit is no longer dangerous; heals only when it is still lethal; energy / draw / Strength /
            // Dexterity only when that is not enough (they work through the cards)
            double thr = this["potion_danger"] * (c.CurrentHp + DlSpare(player));
            double left = unmet - HandBlockEstimate(player) - res.Sum(p => SaveNow(p, player, combat, unmet));
            foreach (var p in pots.Where(p => !res.Contains(p)).OrderByDescending(p => SaveNow(p, player, combat, unmet)).ToList())
            {
                if (left < thr) break;
                double s = SaveNow(p, player, combat, unmet);
                if (s <= 0) break;
                res.Add(p); left -= s;
            }
            double hp = c.CurrentHp + DlSpare(player) + res.Sum(p => Math.Min(missing, HealOf(p, c)));
            foreach (var p in pots.Where(p => !res.Contains(p) && HealOf(p, c) > 0).OrderByDescending(p => HealOf(p, c)).ToList())
            {
                if (left < hp) break;
                res.Add(p); hp += Math.Min(missing, HealOf(p, c));
            }
            if (left >= thr)
                foreach (var p in pots.Where(p => !res.Contains(p) && SaveNow(p, player, combat, unmet) <= 0 && PVar(p, "Heal") <= 0
                                                  && Enabler(p, player)).ToList())
                    res.Add(p);
        }
        if (!player.HasOpenPotionSlots && res.Count == 0)               // 欄位滿：用當下價值最高的一瓶，避免新藥水浪費
            // ties: crafting parts last (a Catalyst or a lesser half was drunk for nothing in the F3 replay)
            res.Add(pots.OrderByDescending(Value).ThenBy(RackOrder).ThenBy(p => p.GetType().Name == "Catalyst" ? 2 : p.GetType().Name.StartsWith("Lesser") ? 1 : 0).First());
        // craft_split: block potions only as many as the hit needs (the recheck after a card drinks the whole list at once:
        // three lesser Blocks went into a 7-damage hit) - the next one only while the rest still leaks by the leak rule
        if (this["craft_split"] > 0 && merV2 && res.Count(p => PVar(p, "Block") > 0) > 1)
        {
            double leftB = unmet;
            foreach (var p in res.Where(p => PVar(p, "Block") > 0).OrderByDescending(p => PVar(p, "Block") <= unmet ? PVar(p, "Block") : -PVar(p, "Block")).ToList())
            {
                if (leftB <= 0 || !suckFull && leftB < this["potion_block_leak"] * PVar(p, "Block")) res.Remove(p);
                else leftB -= PVar(p, "Block");
            }
        }
        // pot_seq: the caller drinks only the first, then crafts and asks again -> heals last (a Catalyst from the cauldron
        // can still turn a normal heal into a greater one), otherwise by value
        if (PotSeq(player) && res.Count > 1)
            res = res.OrderBy(p => PVar(p, "Heal") > 0 ? 1 : 0).ThenByDescending(Value).ToList();
        return res;
    }

    public int PotionsToUse(Player player, ICombatState combat, int turn, bool bigFight)
    {
        int unmet = Math.Max(0, IncomingDamage(player, combat) - player.Creature.Block);
        if ((bigFight && turn == 1) || unmet >= this["potion_danger"] * player.Creature.CurrentHp) return 99;
        if (PotionLiberal || CharacterRules.PotionEngine(player)) return 1;
        return player.HasOpenPotionSlots ? 0 : 1;
    }
}

/// <summary>所有自動選擇的入口（實作遊戲的 ICardSelector），依 RunSim 設定的情境決定選擇方式。</summary>
sealed class BotSelector : ICardSelector
{
    public enum Ctx { Combat, Reward, Upgrade, Remove, Event }
    public Ctx Context = Ctx.Combat;
    public Policy Policy;
    public Player? Player;
    public readonly List<string> Picks = new();
    public readonly List<string> Skips = new();

    public BotSelector(Policy p) => Policy = p;

    /// <summary>卡上的自燃（ShitoCombustDynamicVar）目前倒數；沒有則 null。</summary>
    static int? CombustLeft(CardModel c)
    {
        foreach (var dv in c.DynamicVars.Values)
            if (dv.GetType().Name == "ShitoCombustDynamicVar" && dv.GetType().GetProperty("CurrentCombust")?.GetValue(dv) is decimal cur)
                return (int)cur;
        return null;
    }

    public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
    {
        var list = options.ToList();
        int n = Math.Clamp(Math.Max(minSelect, Math.Min(maxSelect, 1)), 0, list.Count);
        var intent = SelectIntent.Current;
        SelectIntent.Current = SelectIntent.Kind.Other;
        if (Policy.Trace && Context == Ctx.Combat)
            Console.WriteLine($"      [select-dbg] intent {intent} {SelectIntent.Method} n {n} [{string.Join(", ", list.Select(c => c.GetType().Name))}]");
        if (Context == Ctx.Combat && Policy["cl_select"] > 0 && Player != null && ColorlessRules.Select(Policy, list, minSelect, maxSelect, Player) is { } clPick
            && clPick.Count >= minSelect)
        {
            if (Policy.Trace) Console.WriteLine($"      [select] colorless [{string.Join(", ", list.Select(c => c.GetType().Name))}] -> [{string.Join(", ", clPick.Select(c => c.GetType().Name))}]");
            return Task.FromResult(clPick.AsEnumerable());
        }
        if (Context == Ctx.Combat && Policy["loop_thin"] > 0 && SelectIntent.Method == "FromHand" && minSelect >= 1 && minSelect == maxSelect && list.Count > minSelect
            && (intent == SelectIntent.Kind.Exhaust || intent == SelectIntent.Kind.Other && minSelect == 3 && Player?.Character.GetType().Name == "HasumiLeia")
            && Player?.PlayerCombatState is { } pcT && LoopThin.Engine(pcT, Policy["loop_gap"]))
        {
            var give = LoopThin.Give(list, minSelect, pcT);
            if (Policy.Trace) Console.WriteLine($"      [select] loop_thin gives [{string.Join(", ", give.Select(c => c.GetType().Name))}] of [{string.Join(", ", list.Select(c => c.GetType().Name))}]");
            return Task.FromResult(give.AsEnumerable());
        }
        if (Context == Ctx.Combat && Player?.Creature.CombatState is { } csL && Player.Character.GetType().Name == "HasumiLeia")
        {
            // FastForge ("Select exactly three cards to forge."): no Exhaust / Remove keyword in the prompt, so the three BEST cards went
            if (Policy["leia_forge"] > 0 && minSelect == 3 && maxSelect == 3 && SelectIntent.Method == "FromHand" && list.Count > 3
                && intent == SelectIntent.Kind.Other)
            {
                var give = Policy.LeiaForgePick(list, 3, Player, csL);
                if (Policy.Trace) Console.WriteLine($"      [select] leia_forge gives [{string.Join(", ", give.Select(c => c.GetType().Name))}] of [{string.Join(", ", list.Select(c => c.GetType().Name))}]");
                return Task.FromResult(give.AsEnumerable());
            }
            if (Policy["leia_form"] > 0 && n == 1 && list.Any(c => c.GetType().Name == "LeiaSimpleSpearForm"))
            {
                string form = Policy.LeiaForm(Player, csL);
                if (list.FirstOrDefault(c => c.GetType().Name == form) is { } lf)
                {
                    if (Policy.Trace) Console.WriteLine($"      [select] leia_form {form}");
                    return Task.FromResult(new[] { lf }.AsEnumerable());
                }
            }
        }
        if (Context == Ctx.Combat && Player != null && Policy["coco_equip"] > 0 && CocoRules.IsCoco(Player) && CocoRules.PickOutfit(list, Player) is { } outfit)
        {
            if (Policy.Trace) Console.WriteLine($"      [select] outfit [{string.Join(", ", list.Select(c => c.GetType().Name))}] -> [{outfit.GetType().Name}]");
            return Task.FromResult(new[] { outfit }.AsEnumerable());
        }
        if (Context == Ctx.Combat && Policy["hanna_miria"] > 0 && Player != null && Player.Creature.CombatState is { } csH && maxSelect > 0
            && SelectIntent.Method == "FromHand" && (intent is SelectIntent.Kind.Other or SelectIntent.Kind.Transform) && HannaRules.PlayingMiria(Player))
        {
            var give = HannaRules.TransformPick(Policy, list, maxSelect, Player, csH);
            if (Policy.Trace) Console.WriteLine($"      [select] hanna_miria gives [{string.Join(", ", give.Select(c => c.GetType().Name))}] of [{string.Join(", ", list.Select(c => c.GetType().Name))}]");
            return Task.FromResult(give.AsEnumerable());
        }
        if (Context == Ctx.Combat && Player?.Character?.GetType().Name == "HoshoMago" && Player.Creature.CombatState is { } csX && SelectIntent.Method == "FromHand" && list.Count > 1)
        {
            if (Policy["mago2_exh"] > 0 && intent == SelectIntent.Kind.Exhaust && minSelect == 1 && maxSelect == 1
                && Policy.MagoExhaustPick(list, Player, csX, Player.PlayerCombatState!.TurnNumber) is { } exh)
                return Task.FromResult(new[] { exh }.AsEnumerable());
            if (Policy["mago8_world"] > 0 && intent == SelectIntent.Kind.Discard && minSelect == 0 && maxSelect >= 1 && list.Any(c => c.GetType().Name == "TheWorld"))
            {
                var others = list.Where(c => c.GetType().Name != "TheWorld").ToList();
                var drawN = Player.PlayerCombatState!.PlayPile.Cards.Where(c => c.GetType().Name == "WheelOfFortune").Select(c => (int)Policy.LoopDraw(c)).DefaultIfEmpty(maxSelect).Max();
                if (Policy.WorldWheelBack(Player, csX, others.Count, drawN) is { } wb)
                {
                    var keep = Policy.PlannedCards(Player, csX);
                    var gv = others.OrderBy(c => keep?.Contains(c) == true ? 1 : 0).ThenBy(CardValues.Quality).Take(wb).ToList();
                    if (Policy.Trace) Console.WriteLine($"      [select] world wheel returns {wb}: [{string.Join(", ", gv.Select(c => c.GetType().Name))}]");
                    return Task.FromResult(gv.AsEnumerable());
                }
            }
            if (Policy["mago2_wheel"] > 0 && intent == SelectIntent.Kind.Discard && minSelect == 0 && maxSelect >= 4)
            {
                int over = Math.Clamp(list.Count + maxSelect - 10, 0, maxSelect);
                return Task.FromResult(list.OrderBy(CardValues.Quality).Take(over).ToList().AsEnumerable());
            }
        }
        if (Context == Ctx.Combat && Policy["select_intent"] > 0 && intent != SelectIntent.Kind.Other)
        {
            if (intent == SelectIntent.Kind.Upgrade)
                return Task.FromResult(list.OrderByDescending(c => Policy.UpgradeValue(c, Player, inCombat: true)).Take(n).ToList().AsEnumerable());
            // 消耗／捨棄／移除／變化：交出最差的（狀態、詛咒、基本牌優先）；可多選時，額外交出所有負價值牌（狀態／詛咒）

            // 戰鬥中消耗不受「不可移除」限制（例如 Ascender's Bane），狀態／詛咒一律最先交出
            // FranticEscape is a status card but the only way to push The Insatiable's Sandpit back: keep it while Sandpit is on
            bool sandOn = Player?.Creature.CombatState?.Enemies.Any(e => e.IsAlive && e.Powers.Any(pw => pw.GetType().Name == "SandpitPower")) == true;
            bool worldKeep = Policy["mago8_world"] > 0 && Player != null && Player.Character?.GetType().Name == "HoshoMago";
            double Worst(CardModel c) => worldKeep && c.GetType().Name == "TheWorld" ? 95 : sandOn && c.GetType().Name == "FranticEscape" ? 100
                : Player != null && EmaRules.Keep(Policy, c, Player) ? 90
                : Player != null && Policy.Leia9Keep(c, Player) ? 90
                : c.Type is CardType.Status or CardType.Curse ? -10
                : RelicRules.RemoveScore(c, Player) is var r && r < 50 ? r : CardValues.Quality(c);
            // common_discard / common_gamble: cards the turn plan does not play leave the hand at the end of the turn anyway -> give those up first
            // (Retain ones stay in hand: after them), planned cards last. "Replace any number": every one of them is a free redraw.
            bool any = minSelect == 0 && maxSelect >= 10;
            if (intent == SelectIntent.Kind.Discard && SelectIntent.Method is "FromHand" or "FromHandForDiscard" && Policy[any ? "common_gamble" : "common_discard"] > 0
                && Player?.Creature.CombatState is { } csP && csP.Enemies.Any(e => e.IsAlive) && Policy.PlannedCards(Player, csP) is { } plan)
            {
                if (any)
                {
                    var swap = Policy["relic_nodraw"] > 0 && Player.Relics.Any(r => r.GetType().Name == "Fiddle") ? new List<CardModel>()
                        : list.Where(c => !plan.Contains(c) && Worst(c) < 90 && !(c.Keywords.Contains(CardKeyword.Retain) && c.Type is not (CardType.Status or CardType.Curse))).ToList();
                    if (Policy.Trace) Console.WriteLine($"      [select] gamble gives [{string.Join(", ", swap.Select(c => c.GetType().Name))}] of [{string.Join(", ", list.Select(c => c.GetType().Name))}]");
                    return Task.FromResult(swap.AsEnumerable());
                }
                double Keep(CardModel c) => c.Type is CardType.Status or CardType.Curse || Worst(c) >= 90 ? 0
                    : (plan.Contains(c) ? 200 : 0) + (c.Keywords.Contains(CardKeyword.Retain) ? 20 : 0);
                int badD = list.Count(c => c.Type is CardType.Status or CardType.Curse && Worst(c) < 90);
                var give = list.OrderBy(c => Worst(c) + Keep(c)).Take(Math.Clamp(Math.Max(n, Math.Min(maxSelect, badD)), 0, list.Count)).ToList();
                if (Policy.Trace) Console.WriteLine($"      [select] discard gives [{string.Join(", ", give.Select(c => c.GetType().Name))}] keeps plan [{string.Join(", ", plan.Select(c => c.GetType().Name))}]");
                return Task.FromResult(give.AsEnumerable());
            }
            var worst = list.OrderBy(Worst).ToList();
            int bad = list.Count(c => c.Type is CardType.Status or CardType.Curse && !(sandOn && c.GetType().Name == "FranticEscape"));
            int k = Math.Clamp(Math.Max(n, Math.Min(maxSelect, bad)), 0, list.Count);
            return Task.FromResult(worst.Take(k).ToList().AsEnumerable());
        }
        // 戰鬥中其他用途（選一張打出／加入手牌／保留／放到牌堆…）：依當下戰況的打出價值 + 品質排序；可多選時選到上限
        // Hanna：Meruru 人偶從消耗堆取回牌時，敵人要攻擊就取回 Anan 人偶（全體減力量 + 取回回 3 血）

        if (Context == Ctx.Combat && Policy["anan_retrieve"] > 0 && n >= 1 && Player?.Creature.CombatState is { } cs0
            && list.FirstOrDefault(c => c.GetType().Name == "AnAnPuppet") is { } anan && Policy.IncomingDamage(Player, cs0) > 0)
            return Task.FromResult(new[] { anan }.Concat(list.Where(c => c != anan).OrderByDescending(CardValues.Quality)).Take(n).ToList().AsEnumerable());
        bool chooseScreen = SelectIntent.Method == "FromChooseACardScreen";
        if (Context == Ctx.Combat && Policy["common_select"] > 0 && SelectIntent.Method == "FromHand" && n >= 1 && list.Count > n && Player?.Creature.CombatState is { } csF)
        {
            IEnumerable<CardModel>? put = null;
            if (SelectIntent.Source == "TouchOfInsanity")
                put = list.OrderByDescending(c => (c.EnergyCost.CostsX ? -1 : Math.Max(0, c.EnergyCost.GetResolved())) + (c.Type == CardType.Power || c.Keywords.Contains(CardKeyword.Exhaust) ? -1 : 0)
                    + 0.5 * CardValues.Quality(c));
            else if (SelectIntent.Source is "ThinkingAhead" or "Glimmer" or "PhotonCut" && Policy.PlannedCards(Player, csF) is { } planF)
                put = list.OrderBy(c => c.Type is CardType.Status or CardType.Curse ? 2 : planF.Contains(c) ? 1 : 0).ThenByDescending(CardValues.Quality);
            if (put != null) return Task.FromResult(put.Take(n).ToList().AsEnumerable());
        }
        // 知識惡魔的知識詛咒（二選一，選了就套用）：依每回合代價（換算 HP）選最輕的
        if (Context == Ctx.Combat && Policy["kd_curse"] > 0 && n == 1 && list.Count > 1
            && list.All(c => c.GetType().Name is "Disintegration" or "MindRot" or "Sloth" or "WasteAway"))
        {
            double Cost(CardModel c) => c.GetType().Name switch
            {
                "Disintegration" => Policy.Var(c, "DisintegrationPower"),
                "MindRot" => 5,
                "Sloth" => SlothCost(),
                "WasteAway" => 9,
                _ => 0
            };
            // 每回合最多打 3 張：依牌組平均費用估每回合可打張數（0 費多的牌組代價大）
            double SlothCost()
            {
                var pcsS = Player?.PlayerCombatState;
                if (pcsS == null) return 4;
                var allS = pcsS.Hand.Cards.Concat(pcsS.DrawPile.Cards).Concat(pcsS.DiscardPile.Cards)
                    .Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
                if (allS.Count == 0) return 4;
                double avgCost = Math.Max(0.3, allS.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
                double plays = Math.Min(8, pcsS.MaxEnergy / avgCost);
                return plays > 3 ? 2 + 4 * (plays - 3) : 2;
            }
            var best = list.OrderBy(Cost).First();
            if (Policy.Trace) Console.WriteLine($"      [select] kd_curse [{string.Join(", ", list.Select(c => $"{c.GetType().Name} {Cost(c):F0}"))}] -> [{best.GetType().Name}]");
            return Task.FromResult(new[] { best }.AsEnumerable());
        }
        // Nanoka HallucinationMagic: the first card is drawn now, the next ones are next turn's hand
        if (Context == Ctx.Combat && Player != null && Policy["nano_hallu"] > 0 && NanokaRules.Is(Player) && maxSelect > 0 && list.Count > 1
            && SelectIntent.Method == "FromSimpleGrid" && Player.Creature.CombatState is { } csN && NanokaRules.HalluCasting(Player))
        {
            var pickN = NanokaRules.HalluPick(Policy, list.ToList(), Math.Min(maxSelect, list.Count), Player, csN);
            if (Policy.Trace) Console.WriteLine($"      [select] hallu max {maxSelect} -> [{string.Join(", ", pickN.Select(c => c.GetType().Name))}]");
            return Task.FromResult(pickN.AsEnumerable());
        }
        // Ema: a card fetched from a pile (VentEvidence, Headbutt...) -> the Magic at Majoka 100, else a Majoka card while the Magic is in the fight
        if (Context == Ctx.Combat && Player != null && n == 1 && list.Count > 1 && SelectIntent.Method == "FromSimpleGrid" && !list.All(EmaRules.IsEncyclopedia)
            && EmaRules.Fetch(Policy, list, Player) is { } fetch)
            return Task.FromResult(new[] { fetch }.AsEnumerable());
        // Ema's Magic at 8-12 YouDidWell stacks: "every card gains Exhaust" empties the deck after one cycle -> decline
        if (Context == Ctx.Combat && Player != null && EmaRules.On(Policy, Player) && Policy["ema_magic"] > 0
            && list.FirstOrDefault(c => c.GetType().Name == "DeclineExhaustMagic") is { } decline)
            return Task.FromResult(new[] { decline }.AsEnumerable());
        // PowerPotion & co: a free TheCenterOfTheWorldIs is Majoka 100 at once and GazeGuiding for the rest of the run
        if (Context == Ctx.Combat && chooseScreen && Policy["leia9_center"] > 0 && n == 1 && list.Count > 1 && Player?.Creature.CombatState is { } csC
            && list.FirstOrDefault(c => c.GetType().Name == "TheCenterOfTheWorldIs") is { } centre && Policy.Leia9WantsCenter(Player, csC))
            return Task.FromResult(new[] { centre }.AsEnumerable());
        if (Context == Ctx.Combat && !chooseScreen && Player != null && EmaRules.On(Policy, Player) && Policy["ema_evidence"] > 0 && n == 1 && list.Count > 1
            && SelectIntent.Method == "FromSimpleGrid" && list.All(EmaRules.IsEncyclopedia) && Player.Creature.CombatState is { } csE)
        {
            var bestE = list.OrderByDescending(c => EmaRules.EvidenceValue(Policy, c, Player, csE)).First();
            if (Policy.Trace) Console.WriteLine($"      [select] evidence [{string.Join(", ", list.Select(c => $"{c.GetType().Name} {EmaRules.EvidenceValue(Policy, c, Player, csE):F1}"))}] -> [{bestE.GetType().Name}]");
            return Task.FromResult(new[] { bestE }.AsEnumerable());
        }
        // Ema 出示證據／反駁：從魔女百科（非一般牌堆）選一張證據自動打出 → 也依打出價值選
        if (!chooseScreen && Policy["ema_present_play"] > 0 && SelectIntent.Method == "FromSimpleGrid" && list.Count > 1
            && list.All(c => c.Pile == null || c.Pile.Type is not (PileType.Hand or PileType.Draw or PileType.Discard or PileType.Exhaust or PileType.Deck or PileType.Play)))
            chooseScreen = true;
        // Meruru PotionSelect (user play 12/11): lesser potions are crafted in pairs (2 lesser -> normal, + Catalyst -> greater,
        // greater Flex = permanent Strength). Block when damage leaks now, Strength with many attack hits (multi-hit attacks),
        // heal only when low; completing a pair already in the slots is worth extra.
        if (Context == Ctx.Combat && Policy["meruru_select"] > 0 && Player != null && Policy.MeruruOn(Player) && list.Count > 1 && n == 1
            && list.All(c => c.GetType().Name.StartsWith("PotionSelectLesser")) && Player?.Creature.CombatState is { } csM)
        {
            var me = Player.Creature;
            int unmetM = Math.Max(0, Policy.IncomingDamage(Player, csM) - me.Block);
            var handM = Player.PlayerCombatState?.Hand.Cards.Where(k => k.Type == CardType.Attack && k.CanPlay(out _, out _)).ToList() ?? new();
            int hitsM = handM.Sum(Policy.Hits);
            int missingM = me.MaxHp - me.CurrentHp;
            double lowM = me.CurrentHp < 0.5 * me.MaxHp ? 1.5 : 0.5;
            int Have(string potion) => Player.Potions.Count(p => p.GetType().Name == potion);
            bool engineM = Player.Deck.Cards.Any(k => k.GetType().Name is "PotionFactory" or "AutomatedPotionMix");
            // ps_heal_end: this turn's attacks end the fight -> block is wasted, heals pair (+ Catalyst) into a big heal
            bool endM = Policy["ps_heal_end"] > 0 && missingM >= 5 && Policy.FinishesWith(Player, csM, Player.PlayerCombatState?.Energy ?? 0)
                        || Policy.PsHealCat(Player, csM, unmetM)
                        // stalling the last enemy to heal up -> heals
                        || Policy["meruru_stall"] > 0 && Policy.StallActive(csM)
                        // ps_free_heal (user 12/13, stunned Corpse Slug turn): a hallway turn where nothing gets through -> heals, not Flex
                        || Policy["ps_free_heal"] > 0 && unmetM == 0 && missingM >= Policy["ps_free_heal_min"]
                           && csM.Encounter?.RoomType is not (MegaCrit.Sts2.Core.Rooms.RoomType.Elite or MegaCrit.Sts2.Core.Rooms.RoomType.Boss);
            // mer8_cat_flex: the Flex pair for the Catalyst held (the plan counted it), further choices as usual
            bool catFlexM = (!endM || Policy.StockWant(Player, csM)) && Have("LesserFlexPotion") < 2 && Policy.CatFlex(Player, csM) > 0;
            double ScoreM(CardModel c)
            {
                string nm = c.GetType().Name;
                if (catFlexM) return nm.Contains("Flex") ? 5 : nm.Contains("Block") ? 1 : 0;
                if (endM) return nm.Contains("PainKiller") ? 5 : nm.Contains("Block") ? 1 : 0;
                // ps_as_block planned this card as block while hits get through: pick the block so the plan happens
                if (nm.Contains("Block")) return 0.25 * Math.Min(5, unmetM) + 0.6 + (Have("LesserBlockPotion") % 2 == 1 ? 1.0 : 0)
                    + (Policy["ps_as_block"] > 0 && Policy["potion_recheck"] > 0 && unmetM > 0 ? 3 : 0)
                    // eruption_hold: stock Block for the Steam Eruption still to come
                    + (Policy.EruptionLeft(Player, csM) is var erM && erM > 0 && Player.Potions.Sum(p => Policy.PVar(p, "Block")) < erM ? 3 : 0);
                if (nm.Contains("Flex")) return 0.2 * hitsM + 0.8 + (Have("LesserFlexPotion") % 2 == 1 ? 1.0 : 0)
                    + (Policy["meruru_v2"] > 0 ? (csM.Encounter?.RoomType is MegaCrit.Sts2.Core.Rooms.RoomType.Elite or MegaCrit.Sts2.Core.Rooms.RoomType.Boss ? 0.8 : 0)
                                                 + (Have("Catalyst") > 0 || Have("FlexPotion") > 0 ? 0.4 : 0) : 0);
                // select_heal (user 12/12: heals picked whenever HP is missing): a lesser heal pairs into PainKiller and then
                // Greater PainKiller (12), so its worth grows with the HP that is missing, not with its own 2 HP
                return 0.25 * Math.Min(2, missingM) * lowM + (Have("LesserPainKillerPotion") % 2 == 1 ? 0.3 : 0)
                       + (unmetM == 0 && (engineM || Policy["select_heal_any"] > 0) ? Policy["select_heal"] * Math.Min(1.0, missingM / 20.0) : 0);   // block first while hits get through
            }
            double Score2(CardModel c)
            {
                // stall turn without a hit coming: heals while HP is missing, else finish a pair, else stock Strength then Block for the boss
                string nm = c.GetType().Name;
                double v = nm.Contains("PainKiller") ? (missingM >= 5 ? 5 : 0) : nm.Contains("Flex") ? (Have("GreaterFlexPotion") + Have("FlexPotion") < 2 ? 1.5 : 0.5) : 1;
                string kind = nm.Contains("PainKiller") ? "LesserPainKillerPotion" : nm.Contains("Flex") ? "LesserFlexPotion" : "LesserBlockPotion";
                return v + (Have(kind) % 2 == 1 ? 2 : 0);
            }
            var bestM = list.OrderByDescending(c => unmetM == 0 && !catFlexM && Policy.Mer2Active(csM) ? Score2(c) : ScoreM(c)).First();
            if (Policy.Trace) Console.WriteLine($"      [select] meruru [{string.Join(", ", list.Select(c => $"{c.GetType().Name.Replace("PotionSelect", "").Replace("PotionToken", "")} {ScoreM(c):F2}"))}]");
            return Task.FromResult(new[] { bestM }.AsEnumerable());
        }
        if (Context == Ctx.Combat && Player?.Creature.CombatState is { } csD && Player.PlayerCombatState is { } pcsD && n == 1 && list.Count > 1
            && Player.Character?.GetType().Name == "HoshoMago")
        {
            // TheDevil: Bestow Trial when it pays, else the harmless Awakened Madness (Eye alone stays under the Madness threshold)
            if (Policy["mago_devil"] > 0 && list.All(c => c.GetType().Name.StartsWith("TheDevil") && c.GetType().Name.EndsWith("Token")))
            {
                string want = Policy.DevilTrialValue(Player, csD) is var tv && tv > 0 && Policy["mago_devil"] * tv >= Policy.DevilMadValue(Player, csD) ? "TheDevilBestowTrialToken" : "TheDevilAwakenedMadnessPowerToken";
                var tk = list.First(c => c.GetType().Name == want);
                if (Policy.Trace) Console.WriteLine($"      [select] devil {Policy.DevilTrialValue(Player, csD):F2} -> {want}");
                return Task.FromResult(new[] { tk }.AsEnumerable());
            }
            if (Policy["mago_dream_plan"] > 0 && chooseScreen && list.All(c => c.EnergyCost != null && c.GetType().BaseType?.Name == "HoshoMagoArcanaBase"))
            {
                var sc = list.Select(c => (c, v: Policy.OptionPlanValue(c, Player, csD, pcsD.TurnNumber))).ToList();
                if (sc.All(t => !double.IsNaN(t.v)))
                {
                    var bestD = sc.OrderByDescending(t => t.v).First().c;
                    if (Policy.Trace) Console.WriteLine($"      [select] dream [{string.Join(", ", sc.Select(t => $"{t.c.GetType().Name} {t.v:F2}"))}] -> {bestD.GetType().Name}");
                    return Task.FromResult(new[] { bestD }.AsEnumerable());
                }
            }
        }
        if (Context == Ctx.Combat && Policy["sherry_token"] > 0 && Player?.Creature.CombatState is { } csS && n <= 1 && list.Count > 1
            && list.All(c => c.GetType().Name.StartsWith("CouldItBeThat")))
        {
            var bestS = list.OrderByDescending(c => SherryRules.TokenValue(c, Player, csS)).First();
            if (Policy.Trace) Console.WriteLine($"      [select] sherry [{string.Join(", ", list.Select(c => $"{c.GetType().Name} {SherryRules.TokenValue(c, Player, csS):F1}"))}] -> {bestS.GetType().Name}");
            OnChoice?.Invoke(list, new[] { bestS });
            return Task.FromResult(new[] { bestS }.AsEnumerable());
        }
        // pot_offer: a card potion's three options (free this turn), judged by the whole turn plan; canSkip -> may take none
        if (Context == Ctx.Combat && chooseScreen && Policy["pot_offer"] > 0 && (Policy["pot_offer"] >= 2 ? Policy.OfferPotions.Contains(SelectIntent.Asker) : SelectIntent.Asker is "AttackPotion" or "PowerPotion") && list.Count > 0
            && Player?.Creature.CombatState is { } csO && Player.PlayerCombatState != null)
        {
            var pickO = Policy.PotionOfferPick(list, Player, csO);
            if (Policy.Trace) Console.WriteLine($"      [select] {SelectIntent.Asker} [{string.Join(", ", list.Select(c => c.GetType().Name))}] -> [{pickO?.GetType().Name ?? "none"}]");
            if (pickO == null && minSelect <= 0) return Task.FromResult(Enumerable.Empty<CardModel>());
            pickO ??= list.OrderByDescending(CardValues.Quality).First();
            OnChoice?.Invoke(list, new[] { pickO });
            return Task.FromResult(new[] { pickO }.AsEnumerable());
        }
        // skill / effect "choose 1 of N and auto-play" (FromChooseACardScreen in combat): score each option by its play value now (choose_play)
        if (Context == Ctx.Combat && (Policy["select_play_value"] > 0 && (!chooseScreen || Policy["select_choose_screen"] > 0) || chooseScreen && Policy["choose_play"] > 0)
            && Player?.Creature.CombatState is { } cs && Player.PlayerCombatState is { } pcs)
        {
            int unmet = Math.Max(0, Policy.IncomingDamage(Player, cs) - Player.Creature.Block);
            // the offer of MindShard (already out of the hand here) and of the Attack / Skill / Power potions costs nothing this turn, MindExpansion's power does
            Dictionary<CardModel, double>? offer = null;
            if (chooseScreen && Policy["miria2_pick"] > 0 && Policy.MiriaOn(Player))
            {
                var inPlay = PileType.Play.GetPile(Player).Cards;
                bool shard = inPlay.Any(k => k.GetType().Name == "MindShard") || inPlay.Count == 0 && !Player.Creature.Powers.Any(pw => pw.GetType().Name == "MindExpansionPower");
                offer = list.ToDictionary(c => c, c => Policy.MiriaOfferValue(c, Player, cs, pcs.TurnNumber, shard) - (Policy.ConditionMet(c) ? 0 : Policy["miria_pick"]));
            }
            double Score(CardModel c)
            {
                if (offer != null) return offer[c];
                double v = 0.5 * CardValues.Quality(c);
                try { v += Policy.PlayValue(c, Player, cs, pcs.TurnNumber, unmet, out _); }
                catch (Exception ex) { if (Policy.Trace) Console.WriteLine($"      [select-err] {c.GetType().Name}: {ex.GetType().Name} {ex.Message}"); }
                // Alisa 的 Ignite：自燃倒數越小越好（歸零即免費自動打出）

                if (CombustLeft(c) is int left) v += 3.0 / Math.Max(1, left);
                if (chooseScreen && Policy["xc_select"] > 0 && Player != null && XcRules.DeadNow(c, Player)) v -= 20;
                // pot_offer: the offer is free this turn only - an own card whose play condition (Majoka, bullets ...) is not met wastes that
                if (chooseScreen && Policy["pot_offer"] > 0 && Policy.OfferPotions.Contains(SelectIntent.Asker) && !Policy.ConditionMet(c)) v -= 20;
                if (chooseScreen && Policy["miria_pick"] > 0 && Player != null && Policy.MiriaOn(Player) && !Policy.ConditionMet(c)) v -= Policy["miria_pick"];
                return v;
            }
            if (Policy["noah_select"] > 0 && list.Count == 2 && list.Any(c => c.GetType().Name == "PiercingBlood") && list.Any(c => c.GetType().Name == "SuperNova"))
            {
                var pickN = Policy.NoahBloodPick(list, Player);
                if (Policy.Trace) Console.WriteLine($"      [select] noah -> {pickN.GetType().Name}");
                return Task.FromResult(new[] { pickN }.AsEnumerable());
            }
            int m = maxSelect > 1 && maxSelect <= 10 ? Math.Min(maxSelect, list.Count) : n;   // 無上限（例如 999999999）不全選
            var pick = list.OrderByDescending(Score).Take(Math.Max(n, m)).ToList();
            if (chooseScreen && list.Count > 1) OnChoice?.Invoke(list, pick);
            if (Policy.Trace) Console.WriteLine($"      [select] min {minSelect} max {maxSelect} options [{string.Join(", ", list.Select(c => $"{c.GetType().Name} {Score(c):F2}"))}] -> [{string.Join(", ", pick.Select(c => c.GetType().Name))}]");
            return Task.FromResult(pick.AsEnumerable());
        }
        // 附魔（任何情境，例如事件給的附魔）：依附魔類型挑對象；舊行為在事件情境會交出最差的牌
        // Sea Glass (15 cards of another character, take any number): the event context below would hand over the worst one
        if (Policy["xc_select"] > 0 && Context != Ctx.Combat && SelectIntent.Method == "FromSimpleGridForRewards" && Player != null)
        {
            double th = Policy.PickThreshold(Player);
            var take = list.Where(c => !CardValues.IsExcluded(c)).Select(c => (c, v: Policy.PickValue(c, Player, synergy: false))).OrderByDescending(x => x.v).ToList();
            return Task.FromResult(take.Where((x, i) => i < minSelect || i < maxSelect && x.v >= th).Select(x => x.c).ToList().AsEnumerable());
        }
        if (Context == Ctx.Combat && Policy["coco_spire"] > 0 && SelectIntent.Method == "FromSimpleGrid" && minSelect == maxSelect && minSelect >= 6 && list.Count > minSelect
            && Player?.Creature.CombatState is { } csSp && PileType.Play.GetPile(Player).Cards.Any(k => k.GetType().Name == "SlayTheSpireIi"))
        {
            var kept = Policy.SpireKeep(list, minSelect, Player, csSp);
            if (Policy.Trace) Console.WriteLine($"      [select] spire keeps [{string.Join(", ", kept.Select(c => c.GetType().Name))}]");
            return Task.FromResult(kept.AsEnumerable());
        }
        bool enchanting = SelectIntent.Enchantment != null && SelectIntent.Method == "FromDeckForEnchantment" && Policy["enchant_fit"] > 0;
        IEnumerable<CardModel> ordered = enchanting ? list.OrderByDescending(c => SelectIntent.EnchantFit(SelectIntent.Enchantment, c)) : Context switch
        {
            Ctx.Upgrade => list.OrderByDescending(c => Policy.UpgradeValue(c, Player)),
            Ctx.Remove => list.OrderBy(c => RelicRules.RemoveOrder(c, Player, Policy["upg2_remove"])),
            Ctx.Event => list.OrderBy(c => RelicRules.RemoveOrder(c, Player, Policy["upg2_remove"])),        // 事件多為移除／變化：交出最差的

            _ when Policy["ignite_pick"] > 0 && list.Count > 0 && list.All(k => CombustLeft(k) != null) => list.OrderBy(k => CombustLeft(k)).ThenByDescending(CardValues.Quality),
            _ => Policy["combat_select_best"] > 0.5 ? list.OrderByDescending(CardValues.Quality) : list.OrderBy(CardValues.Quality),
        };
        var res0 = ordered.Take(n).ToList();
        if (Context == Ctx.Combat && chooseScreen && list.Count > 1) OnChoice?.Invoke(list, res0);
        if (Policy.Trace && Context == Ctx.Combat) Console.WriteLine($"      [select-old] min {minSelect} max {maxSelect} options [{string.Join(", ", list.Select(c => c.GetType().Name))}] -> [{string.Join(", ", res0.Select(c => c.GetType().Name))}]");
        return Task.FromResult(res0.AsEnumerable());
    }

    /// <summary>戰鬥中「從幾張中選一」（例如角色技能的選項）時通知：自動戰鬥用來在畫面顯示選項與選擇。</summary>
    public static Action<IReadOnlyList<CardModel>, IReadOnlyList<CardModel>>? OnChoice;

    /// <summary>探索選卡（pick_explore）：每次卡牌獎勵記錄「樓層|提供的卡|選擇|是否探索」，供 pick_values.py 學習。</summary>
    public readonly List<string> Offers = new();
    /// <summary>探索選卡的亂數（每局由 RunSim 依種子設定，結果可重現）。</summary>
    public System.Random ExploreRng = new(1);
    /// <summary>Set by the simulator (--explore-extra): which of the offered cards stay and which others join them in a random decision.</summary>
    public static Func<Player?, List<CardModel>, System.Random, (List<CardModel> kept, List<string> extra, Action<string> add)?>? ExploreExtra;

    public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options, IReadOnlyList<CardRewardAlternative> alternatives)
    {
        var offered = options.Select(o => o.Card).Where(c => !CardValues.IsExcluded(c)).ToList();
        string floor = Player?.RunState is { } rs ? $"{rs.CurrentActIndex + 1}-{rs.ActFloor}" : "?";
        // 探索：以 pick_explore 機率在「提供的卡＋略過」中均勻隨機選（產生無偏的對照資料）
        if (Policy["pick_explore"] > 0 && offered.Count > 0 && ExploreRng.NextDouble() < Policy["pick_explore"])
        {
            if (ExploreExtra?.Invoke(Player, offered, ExploreRng) is { } more)
            {   // two cards that are seldom offered take part in the draw (explore.py / party.py: --boost); a chosen one goes straight into the deck
                var opts = more.kept.Select(c => c.GetType().Name).Concat(more.extra).ToList();
                int j = ExploreRng.Next(opts.Count + 1);
                Offers.Add($"{floor}|{string.Join("/", opts)}|{(j < opts.Count ? opts[j] : "-")}|1");
                if (j < more.kept.Count) { Picks.Add(opts[j]); return new CardRewardSelection { card = more.kept[j] }; }
                if (j < opts.Count) { more.add(opts[j]); Picks.Add(opts[j]); } else Skips.Add(string.Join("/", opts));
                return new CardRewardSelection();
            }
            int k = ExploreRng.Next(offered.Count + 1);
            var pick = k < offered.Count ? offered[k] : null;
            Offers.Add($"{floor}|{string.Join("/", offered.Select(c => c.GetType().Name))}|{pick?.GetType().Name ?? "-"}|1");
            if (pick != null) { Picks.Add(pick.GetType().Name); return new CardRewardSelection { card = pick }; }
            Skips.Add(string.Join("/", offered.Select(c => c.GetType().Name)));
            return new CardRewardSelection();
        }
        double threshold = Player != null ? Policy.PickThreshold(Player) : Policy.BasePickThreshold;
        // common_late (user idea 12/14): once the deck already has common_late_n non-basic picks (enough for act 1), shared
        // Manosaba cards (Boulders, Hotpot, ...) are discounted -> the character's own cards win ties, or the reward is skipped
        bool late = Policy["common_late"] > 0 && Player != null
            && Player.Deck.Cards.Count(k => k.Rarity is not (CardRarity.Basic or CardRarity.Curse or CardRarity.Status)) >= Policy["common_late_n"];
        double Mul(CardModel c) => late && c.GetType().Namespace == "Manosaba.Characters.Common.Cards"
            ? Policy["common_late"] + (1 - Policy["common_late"]) * Policy["pick_run_values"] : 1.0;   // the measured value already knows shared cards
        var best = options.Select(o => o.Card).Where(c => !CardValues.IsExcluded(c)).OrderByDescending(c => Policy.PickValue(c, Player) * Mul(c)).FirstOrDefault();
        // pael_wing: PaelsWing turns every second sacrificed card reward into a relic; give up rewards whose best card is worth less than that over the threshold
        if (Policy["pael_wing"] > 0 && alternatives.FirstOrDefault(a => a.OptionId == "SACRIFICE") is { } sac
            && (best == null || Policy.PickValue(best, Player, synergy: false) * Mul(best) < threshold + Policy["pael_wing"]))
        {
            Offers.Add($"{floor}|{string.Join("/", offered.Select(c => c.GetType().Name))}|sacrifice|0");
            return new CardRewardSelection { alternative = sac };
        }
        if (best != null && Policy.PickValue(best, Player, synergy: false) * Mul(best) >= threshold)
        {
            Picks.Add(best.GetType().Name);
            Offers.Add($"{floor}|{string.Join("/", offered.Select(c => c.GetType().Name))}|{best.GetType().Name}|0");
            return new CardRewardSelection { card = best };
        }
        if (best != null) Skips.Add(string.Join("/", options.Select(o => o.Card.GetType().Name)));
        Offers.Add($"{floor}|{string.Join("/", offered.Select(c => c.GetType().Name))}|-|0");
        return new CardRewardSelection();
    }
}
