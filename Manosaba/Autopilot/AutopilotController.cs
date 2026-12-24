using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using Godot;
using Manosaba.Compatibility;
using Manosaba.Config;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.Autopilot;

/// <summary>
/// 遊戲內自動操作（單人模式、Manosaba 模組角色限定）。畫面左上角的按鈕以滑鼠開關，可在冒險中途隨時開啟或暫停。
/// 每一幀檢查目前狀態（戰鬥回合、最上層畫面、地圖、房間），一次只執行一個步驟，全部透過與玩家相同的 UI 入口
/// （出牌、點按鈕、選卡），所以動畫、獎勵畫面、地圖移動、商店購買都照真實流程呈現。
/// 決策與 tools/HeadlessSim 的 bot 共用同一份程式（Policy、BotSelector、Decisions）。
/// </summary>
public sealed partial class AutopilotController : Node
{
    private static AutopilotController? _instance;
    private static bool _installPending;

    /// <summary>是否啟用（與設定介面的「自動操作」同一個值）。</summary>
    public static bool Active
    {
        get => ManosabaConfig.AutopilotEnabled;
        private set => ManosabaConfig.AutopilotEnabled = value;
    }

    /// <summary>Out of combat: minimum time a screen must be unchanged before acting, and pause after each action.</summary>
    private static int SettleMs => Math.Max(500, StepDelayMs);
    private string _sig = "";
    private ulong _sigSince;
    private bool _outOfCombatStep;

    /// <summary>Count of visible enabled clickable controls under a node (options fading in change the signature).</summary>
    private static int VisibleButtons(Node? n) =>
        n == null ? 0 : UiHelper.FindAll<NClickableControl>(n).Count(c => c.IsEnabled && c.IsVisibleInTree());

    private static int StepDelayMs => (int)Math.Clamp(ManosabaConfig.AutopilotStepDelayMs, 50, 3000);

    private bool _busy;
    private ulong _cooldownUntil;
    private ICombatState? _lastCombat;
    private int _lastTurn;

    private CanvasLayer? _layer;
    private AutopilotToggleButton? _toggleButton;
    private Label? _statusLabel;
    private ulong _statusUntil;

    public static void EnsureInstalled()
    {
        if (_instance != null && GodotObject.IsInstanceValid(_instance)) return;
        if (_installPending) return;
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null) return;
        _installPending = true;
        ManosabaConfig.AutopilotEnabled = false;   // never start the game with autopilot on
        _instance = new AutopilotController { Name = nameof(AutopilotController) };
        tree.Root.CallDeferred(Node.MethodName.AddChild, _instance);
    }

    public override void _EnterTree()
    {
        if (ReferenceEquals(_instance, this)) _installPending = false;
    }

    public override void _Ready()
    {
        _layer = new CanvasLayer { Layer = 100, Visible = false };
        AddChild(_layer);
        var box = new HBoxContainer { Position = new Vector2(20, 150) };
        box.AddThemeConstantOverride("separation", 8);
        _layer.AddChild(box);

        _toggleButton = new AutopilotToggleButton();
        _toggleButton.Pressed += OnTogglePressed;
        box.AddChild(_toggleButton);

        _statusLabel = new Label { Visible = false, VerticalAlignment = VerticalAlignment.Center };
        _statusLabel.AddThemeFontSizeOverride("font_size", 18);
        _statusLabel.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.35f));
        _statusLabel.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
        _statusLabel.AddThemeConstantOverride("outline_size", 5);
        box.AddChild(_statusLabel);
        // 戰鬥中「從幾張中選一」（例如角色技能的兩個選項）：只寫進決策紀錄，畫面不另外顯示
        BotSelector.OnChoice = (options, picked) =>
        {
            if (!Active) return;
            LogDecision($"  choose [{string.Join(", ", options.Select(CardName))}] -> [{string.Join(", ", picked.Select(CardName))}]");
        };
    }

    private static string Text(string key, string fallback) =>
        LocString.GetIfExists("settings_ui", "MANOSABA-" + key)?.GetFormattedText() ?? fallback;

    private void OnTogglePressed()
    {
        Active = !Active;
        // 重新開啟時，目前這個回合也交給 bot
        _lastCombat = null;
        _lastTurn = 0;
        LogDecision(Active ? "== autopilot on" : "== autopilot off");
    }

    private void ShowStatus(string text, int ms = 2500)
    {
        if (_statusLabel == null) return;
        _statusLabel.Text = text;
        _statusLabel.Visible = true;
        _statusUntil = Time.GetTicksMsec() + (ulong)ms;
    }

    public override void _Process(double delta)
    {
        bool usable = TryGetRun(out var run, out var player);
        UpdateUi(usable);
        if (!usable) return;
        TrackFights(run!, player!);
        // 戰鬥中全程由 bot 決定選牌（例如回合開始時遺物要求消耗一張手牌，發生在出牌階段之前）
        bool wantSelector = Active && CombatManager.Instance.IsInProgress;
        if (wantSelector && _combatSelector == null && AutopilotBrain.BasePolicy is { } bp)
            _combatSelector = GameApiCompat.PushSelector(player!, new BotSelector(bp) { Player = player, Context = BotSelector.Ctx.Combat });
        else if (!wantSelector && _combatSelector != null && !_busy)
        {
            _combatSelector.Dispose();
            _combatSelector = null;
        }
        if (!Active || _busy || Time.GetTicksMsec() < _cooldownUntil) return;

        Func<Task>? step;
        try { step = NextStep(run!, player!); }
        catch (Exception e) { Fail("plan", e); return; }
        if (step == null)
        {
            // 開著卻長時間沒有動作：記錄一次當下畫面狀態，方便找出卡住的畫面
            ulong now = Time.GetTicksMsec();
            // 敵人回合（或回合轉換中）本來就在等，不算卡住
            bool waitingEnemy = CombatManager.Instance.IsInProgress && player!.PlayerCombatState?.Phase != PlayerTurnPhase.Play;
            if (waitingEnemy) _idleSince = 0;
            else if (_idleSince == 0) _idleSince = now;
            else if (!_idleLogged && now - _idleSince > 6000) { _idleLogged = true; LogDecision("?? idle: " + StateDump(run!)); }
            return;
        }
        _idleSince = 0;
        _idleLogged = false;
        _busy = true;
        _ = RunStep(step);
    }

    private IDisposable? _combatSelector;
    private ulong _idleSince;
    private bool _idleLogged;

    /// <summary>診斷用：最上層畫面、地圖狀態、房間節點與其前進鈕、戰鬥與幕數。</summary>
    private string StateDump(RunState run)
    {
        var parts = new List<string>();
        try
        {
            var top = TopOverlay();
            parts.Add($"top={top?.GetType().Name ?? "-"}{(top is CanvasItem tc ? (tc.IsVisibleInTree() ? "" : "(hidden)") : "")}");
            var m = NMapScreen.Instance;
            parts.Add(m == null ? "map=-" : $"map open={m.IsOpen} vis={m.IsVisibleInTree()} travel={m.IsTravelEnabled} traveling={m.IsTraveling} points={UiHelper.FindAll<NMapPoint>(m).Count(p => p.IsEnabled)}");
            parts.Add($"act={run.CurrentActIndex} visited={run.VisitedMapCoords.Count} room={run.CurrentRoom?.RoomType} combat={CombatManager.Instance.IsInProgress}");
            if (Root.GetNodeOrNull(RoomRoot.TrimEnd('/')) is { } rc)
                foreach (var ch in rc.GetChildren())
                    parts.Add($"roomnode={ch.Name}:{ch.GetType().Name} vis={(ch as CanvasItem)?.IsVisibleInTree()}"
                        + (ch is IRoomWithProceedButton pr ? $" proceed(en={pr.ProceedButton?.IsEnabled} vis={pr.ProceedButton?.IsVisibleInTree()})" : ""));
            parts.Add($"sig={_sig} travelLock={_travelRoom}");
        }
        catch (Exception e) { parts.Add("dump failed: " + e.Message); }
        return string.Join(" | ", parts);
    }

    private void UpdateUi(bool usable)
    {
        if (_layer == null) return;
        _layer.Visible = usable;
        if (!usable) return;
        _toggleButton!.Active = Active;
        _toggleButton.Text = Active ? Text("AUTOPILOT_ENABLED.buttonOn", "Auto: ON") : Text("AUTOPILOT_ENABLED.buttonOff", "Auto: OFF");
        if (_statusLabel!.Visible && Time.GetTicksMsec() > _statusUntil) _statusLabel.Visible = false;
    }

    private async Task RunStep(Func<Task> step)
    {
        try { await step(); }
        catch (Exception e) { Fail("step", e); }
        finally
        {
            _busy = false;
            _cooldownUntil = Time.GetTicksMsec() + (ulong)(_outOfCombatStep ? SettleMs : StepDelayMs);
            _outOfCombatStep = false;
        }
    }

    /// <summary>出錯時暫停自動操作並交還玩家，避免卡住。</summary>
    private void Fail(string where, Exception e)
    {
        Log.Error($"[Manosaba Autopilot] {where} failed, autopilot paused: {e}");
        LogDecision($"!! {where} failed: {e.GetType().Name}: {e.Message}");
        Active = false;
        ShowStatus(Text("AUTOPILOT_ENABLED.paused", "Autopilot paused (error)"));
    }

    private static bool TryGetRun(out RunState? run, out Player? player)
    {
        run = null;
        player = null;
        if (!RunManager.Instance.IsInProgress) return false;
        if (RunManager.Instance.NetService?.Type != NetGameType.Singleplayer) return false;
        run = RunManager.Instance.DebugOnlyGetState();
        player = LocalContext.GetMe(run);
        return run != null && player != null && AutopilotBrain.IsSupported(player);
    }

    /// <summary>決定下一個步驟；null 表示目前沒有要做的事（等待動畫、等待玩家、或不支援的畫面）。</summary>
    private Func<Task>? NextStep(RunState run, Player player)
    {
        if (AutopilotBrain.BasePolicy is not { } basePolicy) return null;
        CardValues.Character = player.Character.GetType().Name;
        CardValues.Multiplayer = run.Players.Count > 1;
        CardValues.Mates = run.Players.Where(p => p != player).Select(p => p.Character.GetType().Name).ToArray();
        var policy = basePolicy.ForCharacter(CardValues.Character);
        if (player.Creature.IsDead) return null;

        var top = TopOverlay();
        var mapScreen = NMapScreen.Instance;
        bool mapOpen = mapScreen != null && mapScreen.IsOpen && mapScreen.IsVisibleInTree();
        if (CombatManager.Instance.IsInProgress)
        {
            // 地圖蓋在戰鬥上（例如移動途中又被按開）：先關閉
            if (mapOpen)
                return () => { LogDecision("close map (in combat)"); mapScreen!.Close(); return Task.CompletedTask; };
            if (top != null) return OverlayStep(top, run, player, policy);
            return CombatStep(run, player, policy);
        }
        // 剛點了地圖節點：等房間切換完成，避免再按到舊房間的前進鈕把地圖重新打開
        ulong roomId = CurrentRoomId();
        if (_travelRoom != 0)
        {
            if ((roomId == _travelRoom || mapOpen) && Time.GetTicksMsec() < _travelUntil) return null;
            _travelRoom = 0;
        }
        // Screen must stay unchanged for SettleMs before acting (lets animations finish and the player see options)
        string sig = $"{top?.GetInstanceId()}|{mapOpen}|{roomId}|{VisibleButtons(top ?? (Node?)Root.GetNodeOrNull(RoomRoot))}";
        ulong now = Time.GetTicksMsec();
        if (sig != _sig) { _sig = sig; _sigSince = now; return null; }
        if (now - _sigSince < (ulong)SettleMs) return null;
        // 地圖開著時只處理地圖（獎勵畫面在地圖下方仍會是最上層 overlay，不能再按它的前進）
        var step = mapOpen ? MapStep(run, player, policy) : top != null ? OverlayStep(top, run, player, policy) : RoomStep(run, player, policy);
        _outOfCombatStep = step != null;
        return step;
    }

    // ───────────── 戰鬥 ─────────────

    private Func<Task>? CombatStep(RunState run, Player player, Policy basePolicy)
    {
        var combat = player.Creature.CombatState;
        var pcs = player.PlayerCombatState;
        if (combat == null || pcs == null || pcs.Phase != PlayerTurnPhase.Play) return null;
        if (ReferenceEquals(combat, _lastCombat) && pcs.TurnNumber <= _lastTurn) return null;
        _lastCombat = combat;
        _lastTurn = pcs.TurnNumber;
        return () => PlayTurn(run, player, combat, basePolicy);
    }

    private static bool StillMyTurn(Player player, int turn) =>
        Active && CombatManager.Instance.IsInProgress && !player.Creature.IsDead
        && player.PlayerCombatState is { Phase: PlayerTurnPhase.Play } pcs && pcs.TurnNumber == turn;

    private async Task Pause(int ms) => await ToSignal(GetTree().CreateTimer(ms / 1000.0), SceneTreeTimer.SignalName.Timeout);

    private async Task PlayTurn(RunState run, Player player, ICombatState combat, Policy basePolicy)
    {
        int turn = player.PlayerCombatState!.TurnNumber;
        var roomType = run.CurrentRoom?.RoomType;
        bool boss = roomType == RoomType.Boss;
        bool big = boss || roomType == RoomType.Elite;
        var policy = Policy.Style(basePolicy, CardValues.Character, boss);
        // multiplayer: heal / block (and, for Meruru, Strength) potions may go to a teammate, same as the sim and the AI teammate
        PotionRules.AllyAware = player.RunState.Players.Count > 1 && policy["mp_potion_ally"] > 0;

        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
        await Pause(StepDelayMs);
        if (!StillMyTurn(player, turn)) return;
        LogDecision($"T{turn} HP {player.Creature.CurrentHp}/{player.Creature.MaxHp} block {player.Creature.Block} energy {player.PlayerCombatState!.Energy} incoming {Policy.IncomingDamage(player, combat)}");
        // 手牌與敵人狀態：事後比對出牌邏輯（為何留能量、為何不格擋）
        LogDecision($"  hand [{string.Join(", ", player.PlayerCombatState!.Hand.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "") + "(" + (c.EnergyCost.CostsX ? "X" : c.EnergyCost.GetResolved().ToString()) + ")"))}]"
            + $" enemies [{string.Join(", ", combat.Enemies.Where(e => e.IsAlive).Select(e => $"{e.Monster?.GetType().Name ?? e.GetType().Name} {e.CurrentHp}hp{(e.Block > 0 ? $" {e.Block}blk" : "")} {string.Join("/", e.Powers.Where(p => p.Amount != 0).Select(p => p.GetType().Name.Replace("Power", "") + p.Amount))}"))}]");

        // 自己回合內出牌引發的選牌（例如「消耗一張手牌」）由 bot 直接決定；回合外與戰鬥後的選擇畫面另由畫面處理照常顯示
        var selector = new BotSelector(policy) { Player = player, Context = BotSelector.Ctx.Combat };
        using (GameApiCompat.PushSelector(player, selector))
        {
            // 角色技能（技能按鈕）：冷卻好就在出牌前發動
            if (policy["use_skills"] > 0 && CharacterSkills.Ready(player) is { } sk && CharacterSkills.TryUse(player))
            {
                LogDecision($"  skill {sk.action.Replace("SkillGameAction", "")}");
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                await Pause(StepDelayMs);
            }
            if (player.Potions.Any() && policy["potion_smart"] > 0)
            {
                await RelicRules.CraftPotions(player);
                if (policy.PotSeq(player))
                    // one potion at a time, crafting and judging again after each (same as the sim)
                    for (int pq = 0; pq < 15 && StillMyTurn(player, turn); pq++)
                    {
                        var one = policy.SmartPotions(player, combat, turn, big, AutopilotBrain.NeverUsePotions);
                        if (one.Count == 0) break;
                        int before = player.Potions.Count();
                        await UsePotions(player, combat, [one[0]], turn);
                        await RelicRules.CraftPotions(player);
                        if (player.Potions.Contains(one[0]) && player.Potions.Count() >= before) break;   // not used: stop instead of retrying
                    }
                else await UsePotions(player, combat, policy.SmartPotions(player, combat, turn, big, AutopilotBrain.NeverUsePotions), turn);
            }
            // 格擋／能量藥水：喝與不喝各規劃一次整回合，價值差大於保留價值才喝（與模擬器同一套規則）
            for (int pg = 0; pg < 5 && StillMyTurn(player, turn) && policy.NextPlanPotion(player, combat, turn, big, AutopilotBrain.NeverUsePotions) is { } planPot; pg++)
                await UsePotions(player, combat, [planPot], turn);

            var tried = new HashSet<CardModel>();
            int genTries = 0;
            var loop = new LoopGuard(policy, player, combat, tried);
            while (StillMyTurn(player, turn) && loop.Next())
            {
                var pick = policy.ChoosePlay(player, combat, turn, tried);
                if (pick == null && loop.NoPick()) continue;   // a payoff-only choice of the loop guard: ask again with the whole hand
                if (pick == null)
                {
                    // gen_last_stand（與模擬器同一規則）：沒牌可打且敵方回合仍致命 → 喝產生卡牌的藥水再繼續出牌
                    if (genTries < 2 && policy.GenLastStandPotion(player, combat) is { } gp)
                    {
                        genTries++;
                        LogDecision($"  gen potion {gp.GetType().Name}");
                        await UsePotions(player, combat, [gp], turn);
                        continue;
                    }
                    break;
                }
                tried.Add(pick.Value.card);
                // 藥水欄已滿且這張牌會產生藥水：先合成，仍滿就用掉當下價值最高的一瓶
                if (policy.NeedsRoom(player, pick.Value.card))
                {
                    await RelicRules.CraftPotions(player);
                    // PotionSelect may need two open slots (ps_room): free up to two, stop if nothing was drunk
                    for (int fr = 0; fr < 2 && policy.NeedsRoom(player, pick.Value.card); fr++)
                    {
                        int before = player.Potions.Count();
                        await UsePotions(player, combat, policy.SmartPotions(player, combat, turn, big, AutopilotBrain.NeverUsePotions, freeOne: true), turn);
                        if (player.Potions.Count() >= before) break;
                    }
                }
                if (!StillMyTurn(player, turn)) break;
                if (policy["zuma_gap"] > 0) NoahRules.BeforePlay(pick.Value.card, player);
                if (!pick.Value.card.TryManualPlay(pick.Value.target)) continue;
                LogDecision($"  play {CardName(pick.Value.card)}{(pick.Value.target != null ? " -> " + pick.Value.target.Monster?.GetType().Name : "")}");
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                loop.Played(pick.Value.card, true);
                await Pause(StepDelayMs);
                // 出牌後技能才就緒（例如打出能力牌後）：當回合就發動，不等下回合
                if (policy["use_skills"] > 0 && policy["skill_recheck"] > 0 && StillMyTurn(player, turn)
                    && CharacterSkills.Ready(player) is { } sk2 && CharacterSkills.TryUse(player))
                {
                    LogDecision($"  skill {sk2.action.Replace("SkillGameAction", "")}");
                    await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                    await Pause(StepDelayMs);
                }
                // judge the potions again on the state after this card (same rule as the simulator: potion_recheck)
                if (policy["potion_recheck"] > 0 && policy["potion_smart"] > 0 && StillMyTurn(player, turn) && player.Potions.Any())
                {
                    await RelicRules.CraftPotions(player);
                    await UsePotions(player, combat, policy.SmartPotions(player, combat, turn, big, AutopilotBrain.NeverUsePotions), turn);
                }
            }
        }

        // 出牌後：Fortifier（格擋加倍）與瀕死全用（剩餘傷害仍致命就喝掉所有有效藥水），與模擬器同一套規則
        if (StillMyTurn(player, turn) && policy.FortifyLatePotion(player, combat, big) is { } fort)
            await UsePotions(player, combat, [fort], turn);
        // craft first: two lesser halves made this turn (PotionSelect) are one stronger potion, not two weak ones
        if (StillMyTurn(player, turn) && player.Potions.Any() && policy["potion_last_stand"] > 0) await RelicRules.CraftPotions(player);
        if (StillMyTurn(player, turn) && policy.LastStandPotions(player, combat, AutopilotBrain.NeverUsePotions) is { Count: > 0 } last)
            await UsePotions(player, combat, last, turn);

        if (StillMyTurn(player, turn))
        {
            LogDecision("  end turn");
            PlayerCmd.EndTurn(player, canBackOut: false);
        }
    }

    private async Task UsePotions(Player player, ICombatState combat, List<PotionModel> potions, int turn)
    {
        foreach (var potion in potions)
        {
            if (!StillMyTurn(player, turn)) return;
            Creature? target = null;
            if (potion.TargetType == TargetType.AnyEnemy)
                target = PotionRules.EnemyTarget(potion, player, combat);
            else if (potion.TargetType is TargetType.AnyAlly or TargetType.AnyPlayer)
                target = PotionRules.AllyTarget(potion, player, combat) ?? player.Creature;
            else if (potion.TargetType == TargetType.Self)
                target = player.Creature;
            if (potion.TargetType == TargetType.AnyEnemy && target == null) continue;
            LogDecision($"  potion {potion.GetType().Name}{(target != null && target != player.Creature && target.Player != null ? $" -> teammate {target.Player.NetId}" : "")}");
            potion.EnqueueManualUse(target);
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            await Pause(StepDelayMs);
        }
    }

    // ───────────── 本局戰鬥紀錄（路線規劃用） ─────────────

    private RunState? _fightRun;
    private readonly List<Decisions.Fight> _fights = [];
    private ICombatState? _fightCombat;
    private (int act, string type, int hpBefore, int maxHp)? _fightStart;

    /// <summary>記錄本局每場戰鬥的損血（Decisions.PlanPath 以此估計後續戰鬥的損失）。存檔讀檔後從頭累積。</summary>
    private void TrackFights(RunState run, Player player)
    {
        if (!ReferenceEquals(run, _fightRun))
        {
            _fightRun = run;
            // new run or continued save: always start with autopilot off so the player can react
            if (Active) { Active = false; LogDecision("== autopilot off (run started/loaded)"); }
            _fights.Clear();
            _fightCombat = null;
            _fightStart = null;
            _eventChosen.Clear();
            _rooms.Clear();
            _screens.Clear();
            Decisions.Ascension = run.AscensionLevel;
            _rng = new System.Random(run.Rng.StringSeed.GetHashCode());
        }
        var combat = player.Creature.CombatState;
        if (CombatManager.Instance.IsInProgress && combat != null && !ReferenceEquals(combat, _fightCombat))
        {
            _fightCombat = combat;
            _fightStart = (run.CurrentActIndex + 1, run.CurrentRoom?.RoomType.ToString() ?? "Monster", player.Creature.CurrentHp, player.Creature.MaxHp);
            // 戰鬥開始摘要：每場都有完整起點（牌組、遺物、藥水），分析時不必另外擷取
            LogDecision($"fight start ({_fightStart.Value.type}) {player.Character.GetType().Name} A{run.AscensionLevel} act {run.CurrentActIndex + 1} floor {run.TotalFloor}"
                + $" HP {player.Creature.CurrentHp}/{player.Creature.MaxHp} gold {player.Gold}"
                + $" | enemies [{string.Join(", ", combat.Enemies.Select(e => e.Monster?.GetType().Name ?? e.GetType().Name))}]");
            LogDecision($"  deck [{string.Join(", ", player.Deck.Cards.Select(CardName))}]");
            LogDecision($"  relics [{string.Join(", ", player.Relics.Select(r => r.GetType().Name))}] potions [{string.Join(", ", player.Potions.Select(p => p.GetType().Name))}]");
            // replay data (tools/HeadlessSim replay mode): exact encounter, potion slots and relic saved state (levels, counters)
            LogDecision($"  encounter {combat.Encounter?.Id.Entry} slots {player.MaxPotionCount} relicstate [{string.Join(", ", player.Relics.Select(r => r.GetType().Name + "|" + RelicSavedState(r)).Where(x => !x.EndsWith('|')))}]");
        }
        else if (!CombatManager.Instance.IsInProgress && _fightStart is { } s)
        {
            _fights.Add(new Decisions.Fight(s.act, s.type, Math.Max(0, s.hpBefore - player.Creature.CurrentHp) / (double)Math.Max(1, s.maxHp)));
            LogDecision($"fight done ({s.type}) HP {s.hpBefore} -> {player.Creature.CurrentHp}");
            _fightStart = null;
        }
    }

    // ───────────── 決策紀錄 ─────────────

    internal static string CardName(CardModel c) => c.GetType().Name + (c.IsUpgraded ? "+" : "");

    /// <summary>A relic's [SavedProperty] simple values as Prop=val;Prop=val (same format as the sim's RunSim.RelicState).</summary>
    internal static string RelicSavedState(RelicModel r)
    {
        try
        {
            return string.Join(";", r.GetType().GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(p => p.CanRead && p.GetCustomAttributes(typeof(MegaCrit.Sts2.Core.Saves.Runs.SavedPropertyAttribute), true).Length > 0
                            && (p.PropertyType.IsPrimitive || p.PropertyType == typeof(decimal) || p.PropertyType == typeof(string)))
                .Select(p => p.Name + "=" + Convert.ToString(p.GetValue(r), System.Globalization.CultureInfo.InvariantCulture)));
        }
        catch { return ""; }
    }

    /// <summary>
    /// decisions.log（自動戰鬥決策與手動遊玩對照紀錄）的總開關。發布版關閉，不在玩家電腦額外寫檔；
    /// 調整平衡、要分析玩家打法時改回 true 重建。
    /// </summary>
    internal const bool DecisionLogEnabled = false;

    internal static void LogDecision(string line)
    {
        if (!DecisionLogEnabled) return;
        string stamped = $"{DateTime.Now:HH:mm:ss} {line}";
        try
        {
            // Workshop rule 5: no global filesystem access. Write through the game's ModStorage
            // (beta 1211+, via reflection so main still builds); main has no ModStorage -> game log.
            if (DecisionStorage.Value is { } storage && AppendTextMethod != null)
                AppendTextMethod.Invoke(storage, ["decisions.log", stamped + System.Environment.NewLine]);
            else
                Log.Info("[Manosaba decisions] " + stamped);
        }
        catch
        {
            // 記錄失敗不影響自動操作
        }
    }

    private static readonly Type? ModStorageType = HarmonyLib.AccessTools.TypeByName("MegaCrit.Sts2.Core.Modding.ModStorage");
    private static readonly System.Reflection.MethodInfo? AppendTextMethod =
        ModStorageType == null ? null : HarmonyLib.AccessTools.Method(ModStorageType, "AppendText", [typeof(string), typeof(string)]);
    private static readonly Lazy<object?> DecisionStorage = new(() =>
        ModStorageType == null ? null : HarmonyLib.AccessTools.Method(ModStorageType, "For", [typeof(string)])?.Invoke(null, ["Manosaba"]));
}
