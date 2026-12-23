using System.Globalization;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 卡牌先驗價值：讀 tools/card_score/output/cards.csv 的 relative（相對同稀有度中位數，≈1.0 為合理），
/// 給 bot 選牌、升級、移除使用；之後可由模擬結果回寫修正（overrides）。
/// </summary>
static class CardValues
{
    public record Entry(double Relative, double Score, double ScoreUpg);
    static readonly Dictionary<string, Entry> ByName = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>單卡試煉得到的模擬品質（角色 → 卡 → ≈1 為平均），由 gauntlet_report.py 產生。</summary>
    static Dictionary<string, Dictionary<string, double>> Sim = new();
    /// <summary>目前模擬的角色（RunSim 設定），用來查角色專屬的模擬品質。</summary>
    public static string? Character;
    /// <summary>模擬品質的混合權重（0 = 只用靜態先驗）。</summary>
    public static double SimWeight = 1.0;   // sim-only card values (A10 +0.29, wins 38->44); static only when no sim data

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void LoadSim(string path)
    {
        if (!File.Exists(path)) return;
        LoadSimJson(File.ReadAllText(path));
        Console.WriteLine($"    sim card values: {Sim.Sum(kv => kv.Value.Count)} entries from {path}");
    }
#endif

    /// <summary>
    /// 依幕數變化的模擬品質（角色 → 卡 → [第一幕, 第二幕, 第三幕]），card_sim_values_act.json。
    /// 用於數值隨冒險累積的卡（Coco 粉絲數）：各幕以該幕典型的累積值做起始牌組試煉。
    /// 選牌時取「目前這一幕到第三幕」的平均（剩下的冒險中這張卡的期望價值）；出牌時仍讀卡片當下顯示的數值。
    /// </summary>
    static Dictionary<string, Dictionary<string, double[]>> ActSim = new();

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void LoadActSim(string path)
    {
        if (!File.Exists(path)) return;
        ActSim = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double[]>>>(File.ReadAllText(path)) ?? new();
        Console.WriteLine($"    act card values: {ActSim.Sum(kv => kv.Value.Count)} entries from {path}");
    }
#endif

    static bool TryActSim(CardModel c, string name, out double s)
    {
        s = 0;
        if (Character == null || !ActSim.TryGetValue(Character, out var av) || !av.TryGetValue(name, out var arr) || arr.Length == 0) return false;
        int act = 0;
        try { act = c.Owner?.RunState?.CurrentActIndex ?? 0; } catch { }
        act = Math.Clamp(act, 0, arr.Length - 1);
        // 依「活到該幕的機率」加權（第一幕死了，後面再強也用不到）；只取目前這一幕之後，權重自動換成相對比例
        double sw = 0, sv = 0;
        for (int a = act; a < arr.Length; a++)
        {
            double w = a < ActWeights.Length ? ActWeights[a] : ActWeights[^1];
            sw += w; sv += w * arr[a];
        }
        s = sw > 0 ? sv / sw : arr[act];
        return true;
    }

    /// <summary>各幕權重（--act-weights "1,0.6,0.25"）：大約是活到該幕的機率。全部相同 = 單純平均（A/B −2.23，已證實變差）。</summary>
    public static double[] ActWeights = { 1.0, 0.6, 0.25 };

    /// <summary>Multiplayer team-trial quality (character -> card, single-player scale), mp_card_quality.json; blended in only when Multiplayer.</summary>
    static Dictionary<string, Dictionary<string, double>> MpSim = new();
    public static double MpWeight = 0.5;   // multiplayer 2p A/B: +1.85 floors, wins 22->24 (210 runs)

    /// <summary>Per-teammate multiplayer quality (character -> card -> teammate character -> quality), mp_card_quality_mates.json.</summary>
    static Dictionary<string, Dictionary<string, Dictionary<string, double>>> MpMates = new();
    /// <summary>Teammates' characters (set with Character); empty outside multiplayer.</summary>
    public static string[] Mates = [];
    /// <summary>Use the per-teammate values when the teammates are known (mp_mates; A/B before turning on).</summary>
    public static bool UseMates = true;   // 2p A/B 2x210 runs: wins 24->30 and 26->33, floors -0.37/+0.37

    public static void LoadMpMatesJson(string json) =>
        MpMates = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, double>>>>(json) ?? new();

    /// <summary>Act-2 team-trial quality (mp_card_quality_a2.json); used when UseMpA2 (--mp-a2).</summary>
    static Dictionary<string, Dictionary<string, double>> MpSimA2 = new();
    public static bool UseMpA2;
    public static void LoadMpSimA2Json(string json) =>
        MpSimA2 = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();

    /// <summary>Blend act-1 and act-2 team values by the current act, weighted like ActWeights (act 1: 1 : 0.6, later: act 2 only).</summary>
    static double MpActValue(CardModel c, string name, double v1)
    {
        if (!UseMpA2 || !MpSimA2.TryGetValue(Character!, out var a2) || !a2.TryGetValue(name, out var v2)) return v1;
        int act = 0;
        try { act = c.Owner?.RunState?.CurrentActIndex ?? 0; } catch { }
        return act >= 1 ? v2 : (ActWeights[0] * v1 + ActWeights[1] * v2) / (ActWeights[0] + ActWeights[1]);
    }

    /// <summary>3-4 player team-trial tables (mp_card_quality_4p.json / _mates_4p.json, from 4-player snapshots);
    /// used instead of the 2-player tables when the team has 3+ players and the character has 4p values.</summary>
    static Dictionary<string, Dictionary<string, double>> MpSim4 = new();
    static Dictionary<string, Dictionary<string, Dictionary<string, double>>> MpMates4 = new();
    public static bool UseMp4 = false; // 4p tables: 2 A/B rounds (6080 games) within noise, off
    public static void LoadMpSim4Json(string json) =>
        MpSim4 = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();
    public static void LoadMpMates4Json(string json) =>
        MpMates4 = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, double>>>>(json) ?? new();
    static bool Big => UseMp4 && Mates.Length >= 2 && Character != null && MpSim4.ContainsKey(Character);
    static Dictionary<string, Dictionary<string, double>> SimTbl => Big ? MpSim4 : MpSim;
    static Dictionary<string, Dictionary<string, Dictionary<string, double>>> MatesTbl => Big && MpMates4.Count > 0 ? MpMates4 : MpMates;

    static double MpValue(string name, double fallback)
    {
        if (UseMates && Mates.Length > 0 && MatesTbl.TryGetValue(Character!, out var mm) && mm.TryGetValue(name, out var per))
        {
            var vs = Mates.Where(per.ContainsKey).Select(m => per[m]).ToList();
            if (vs.Count > 0) return vs.Average();
        }
        return fallback;
    }

    static double MpBlend(CardModel c, string name, double single) =>
        Multiplayer && MpWeight > 0 && Character != null && SimTbl.TryGetValue(Character, out var mv) && mv.TryGetValue(name, out var mq)
            ? (1 - MpWeight) * single + MpWeight * MpActValue(c, name, MpValue(name, mq)) : single;

    // multiplayer-only cards have no single-player value
    static bool MpOnly(CardModel c, string name, out double q)
    {
        q = 0;
        if (!(Multiplayer && MpWeight > 0 && Character != null && SimTbl.TryGetValue(Character, out var mv) && mv.TryGetValue(name, out q))) return false;
        q = MpActValue(c, name, MpValue(name, q));
        return true;
    }

    public static void LoadMpSimJson(string json) =>
        MpSim = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void LoadMpSim(string path)
    {
        if (!File.Exists(path)) return;
        LoadMpSimJson(File.ReadAllText(path));
        Console.WriteLine($"    mp card values: {MpSim.Sum(kv => kv.Value.Count)} entries from {path}");
    }
#endif

    public static void LoadSimJson(string json) =>
        Sim = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void Load(string csvPath)
    {
        if (!File.Exists(csvPath)) { Console.WriteLine($"[warn] 找不到 {csvPath}，卡牌先驗一律 1.0"); return; }
        LoadCsvLines(File.ReadAllLines(csvPath));
    }
#endif

    /// <summary>以 cards.csv 內容載入（自動戰鬥從 mod 內嵌資源讀取）。</summary>
    public static void LoadCsvLines(string[] lines)
    {
        if (lines.Length == 0) return;
        var header = SplitCsv(lines[0].TrimStart('﻿'));
        int iName = header.IndexOf("name"), iRel = header.IndexOf("relative"), iScore = header.IndexOf("score"), iUpg = header.IndexOf("score_upg");
        foreach (var line in lines.Skip(1))
        {
            var f = SplitCsv(line);
            if (f.Count <= Math.Max(iRel, iUpg)) continue;
            double P(int i) => double.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
            var rel = P(iRel);
            if (double.IsNaN(rel)) continue;
            ByName[f[iName]] = new Entry(rel, P(iScore), P(iUpg));
        }
    }

    static List<string> SplitCsv(string line)
    {
        var r = new List<string>(); var sb = new System.Text.StringBuilder(); bool q = false;
        foreach (var ch in line)
        {
            if (ch == '"') q = !q;
            else if (ch == ',' && !q) { r.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        r.Add(sb.ToString());
        return r;
    }

    /// <summary>xc_native: weight of the owning character's simulated value for a card we have no value for.</summary>
    public static double NativeWeight;
    /// <summary>
    /// Off-pool card quality (character -> card -> quality on the card_sim_values scale, 1.0 = average own card),
    /// off_pool_values.json from study/_OffVal/offval.py: colorless, event, vanilla characters' and other mod characters' cards.
    /// Never overrides a card that has its own simulated value for this character.
    /// </summary>
    static Dictionary<string, Dictionary<string, double>> Off = new();
    /// <summary>ov_values: 0 = off, 1 = everywhere, 2 = pick / shop / remove only. Set when a Policy is loaded.</summary>
    public static double OffMode;

    public static void LoadOffJson(string json) =>
        Off = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void LoadOff(string path)
    {
        if (!File.Exists(path)) return;
        LoadOffJson(File.ReadAllText(path));
        Console.WriteLine($"    off-pool card values: {Off.Sum(kv => kv.Value.Count)} entries from {path}");
    }
#endif

    /// <summary>Quality for deck decisions (reward, shop, remove): also uses the off-pool values when ov_values is 2.</summary>
    public static double PickQuality(CardModel c) => Quality(c, OffMode >= 1);

    /// <summary>卡牌品質（≈1 為同稀有度平均）。狀態／詛咒為負。</summary>
    public static double Quality(CardModel c) => Quality(c, OffMode == 1);

    static double Quality(CardModel c, bool off)
    {
        if (c.Type is CardType.Status or CardType.Curse) return -1.0;
        var name = c.GetType().Name;
        double q = ByName.TryGetValue(name, out var e) ? e.Relative : DefaultFor(c);
        double? upgGap = c.IsUpgraded ? SimUpgradeGap(c) : null;
        if (c.IsUpgraded && upgGap == null && e != null && e.Score > 0 && !double.IsNaN(e.ScoreUpg)) q *= Math.Clamp(e.ScoreUpg / e.Score, 1.0, 2.0);
        if (TryActSim(c, name, out var sa))
            q = (1 - SimWeight) * q + SimWeight * sa * (q / Math.Max(0.01, e?.Relative ?? q));
        else if (Character != null && Sim.TryGetValue(Character, out var sv) && sv.TryGetValue(name, out var s))
            q = (1 - SimWeight) * q + SimWeight * MpBlend(c, name, s) * (q / Math.Max(0.01, e?.Relative ?? q));
        else if (off && Character != null && Off.TryGetValue(Character, out var ov) && ov.TryGetValue(name, out var o))
            q = MpBlend(c, name, o) * (q / Math.Max(0.01, e?.Relative ?? q));   // keep the static upgrade ratio
        else if (NativeWeight > 0 && Character != null && XcRules.Native(c) is { } nat && nat != Character && Sim.TryGetValue(nat, out var nv) && nv.TryGetValue(name, out var ns))
            q = (1 - NativeWeight) * q + NativeWeight * ns * (q / Math.Max(0.01, e?.Relative ?? q));
        else if (MpOnly(c, name, out var mo))
            q = (1 - SimWeight) * q + SimWeight * mo * (q / Math.Max(0.01, e?.Relative ?? q)); // 保留升級加成
        if (upgGap is double ug) q += ug;   // 已升級：模擬品質 + 模擬升級差距
        return q;
    }

    /// <summary>升級收益（升級後與升級前的品質差）。</summary>
    static readonly Dictionary<Type, bool> innateCache = new();

    /// <summary>升級後才獲得固有（Innate）：實際複製一張標準卡升級後比對關鍵字（依類型快取）。</summary>
    public static bool UpgradeGivesInnate(CardModel c)
    {
        var t = c.GetType();
        if (innateCache.TryGetValue(t, out var b)) return b;
        b = false;
        try
        {
            var canon = ModelDb.AllCards.First(k => k.GetType() == t);
            if (!canon.Keywords.Contains(CardKeyword.Innate))
            {
                var m = canon.ToMutable();
                Policy.UpgradeInternalCompat(m);
                m.FinalizeUpgradeInternal();
                b = m.Keywords.Contains(CardKeyword.Innate);
            }
        }
        catch { }
        return innateCache[t] = b;
    }

    /// <summary>升級優先度（--innate-upgrade）：能力牌升級得到固有 → 第一回合必定在手，越早打越好。</summary>
    public static bool InnateUpgrade;
    public static double InnateBonus = 0.6;

    public static double UpgradePriority(CardModel c) =>
        UpgradeGain(c) + (InnateUpgrade && c.IsUpgradable && c.Type == CardType.Power && UpgradeGivesInnate(c) ? InnateBonus : 0);

    /// <summary>
    /// 模擬量出的升級差距（角色 → 卡 → 升級後減未升級的品質，與模擬品質同尺度），upgrade_gaps.json（upgrade_gaps.py 產生）。
    /// 有資料時 UpgradeGain 用它取代靜態「升級後／升級前分數比」；升級後的品質 = 模擬品質 + 差距。
    /// </summary>
    static Dictionary<string, Dictionary<string, double>> UpgSim = new();
    /// <summary>bot 升級選擇是否使用模擬升級差距（--upg-gaps-on）。整局 A/B（與 upg_fit 合測）3×390 局 −0.21/−1.74/+0.60 → 預設關；資料仍供網頁使用。</summary>
    public static bool UseUpgSim = false;

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void LoadUpgSim(string path)
    {
        if (!File.Exists(path)) return;
        LoadUpgSimJson(File.ReadAllText(path));
        Console.WriteLine($"    upgrade gaps: {UpgSim.Sum(kv => kv.Value.Count)} entries from {path}");
    }
#endif

    public static void LoadUpgSimJson(string json) =>
        UpgSim = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();

    /// <summary>此角色這張卡的模擬升級差距（共用卡退回 "Common" 鍵）；沒有資料回傳 null。</summary>
    public static double? SimUpgradeGap(CardModel c)
    {
        if (!UseUpgSim) return null;
        var name = c.GetType().Name;
        if (Character != null && UpgSim.TryGetValue(Character, out var d) && d.TryGetValue(name, out var g)) return g;
        if (UpgSim.TryGetValue("Common", out var cm) && cm.TryGetValue(name, out var g2)) return g2;
        return null;
    }

    /// <summary>
    /// Measured upgrade gains, character -> card -> gain on the UpgradeGain scale ("Common" = shared cards), upgrade_values.json (study _Upg/tmp/fit.py):
    /// the same recorded fights replayed with one more copy upgraded, shrunk towards the simulated gap. Used by Policy.UpgradeValue when upg2_values > 0.
    /// </summary>
    static Dictionary<string, Dictionary<string, double>> UpgMeasured = new();
    /// <summary>A card without a measured gain (event, colorless, other characters' cards) never ranks above an average measured card.</summary>
    public const double UnmeasuredUpgradeCap = 0.2;

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void LoadUpgMeasured(string path)
    {
        if (!File.Exists(path)) return;
        LoadUpgMeasuredJson(File.ReadAllText(path));
        Console.WriteLine($"    upgrade values: {UpgMeasured.Sum(kv => kv.Value.Count)} entries from {path}");
    }
#endif

    public static void LoadUpgMeasuredJson(string json) =>
        UpgMeasured = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();

    public static bool HasMeasuredUpgrades(string? character) => character != null && UpgMeasured.ContainsKey(character);

    public static double? MeasuredUpgrade(string character, CardModel c)
    {
        var name = c.GetType().Name;
        if (UpgMeasured.TryGetValue(character, out var d) && d.TryGetValue(name, out var g)) return g;
        return UpgMeasured.TryGetValue("Common", out var cm) && cm.TryGetValue(name, out var g2) ? g2 : null;
    }

    public static double UpgradeGain(CardModel c)
    {
        if (!c.IsUpgradable) return -1;
        if (SimUpgradeGap(c) is double sg) return sg;
        if (ByName.TryGetValue(c.GetType().Name, out var e) && e.Score > 0 && !double.IsNaN(e.ScoreUpg))
            return e.Relative * (Math.Clamp(e.ScoreUpg / e.Score, 1.0, 2.0) - 1.0);
        return 0.3;
    }

    static double DefaultFor(CardModel c)
    {
        // 起始牌（Strike/Defend 等 Basic）偏弱；其餘未知卡視為平均
        return c.Rarity == CardRarity.Basic ? 0.6 : 1.0;
    }

    /// <summary>多人專用卡：單人模擬一律不選、不買、不測。</summary>
    /// <summary>從戰鬥結果學到的出牌傾向（角色 → 卡 → 加到出牌評分的偏移；-99 代表不打）。</summary>
    static Dictionary<string, Dictionary<string, double>> Bias = new();
    /// <summary>學習時暫時覆寫某張卡的傾向。</summary>
    public static (string card, double bias)? BiasOverride;

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void LoadBias(string path)
    {
        if (!File.Exists(path)) return;
        LoadBiasJson(File.ReadAllText(path));
        Console.WriteLine($"    play bias: {Bias.Sum(kv => kv.Value.Count)} entries from {path}");
    }
#endif

    public static void LoadBiasJson(string json) =>
        Bias = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) ?? new();

    public static double PlayBias(CardModel c)
    {
        var name = c.GetType().Name;
        if (BiasOverride is { } o && o.card == name) return o.bias;
        return Character != null && Bias.TryGetValue(Character, out var b) && b.TryGetValue(name, out var v) ? v : 0;
    }

    public static bool IsMultiplayerOnly(CardModel c) => c.MultiplayerConstraint == CardMultiplayerConstraint.MultiplayerOnly;

    /// <summary>需要玩家即時操作、bot 無法使用的卡（拿了只會多承受傷害）。</summary>
    static readonly HashSet<string> Realtime = new() { "WitchIslandExpedition" };

    /// <summary>單人模擬不選、不買、不測的卡：多人專用＋需即時操作。</summary>
    /// <summary>Set while simulating a multiplayer run: multiplayer-only cards become usable.</summary>
    public static bool Multiplayer;
    public static bool IsExcluded(CardModel c) => IsMultiplayerOnly(c) && !Multiplayer || Realtime.Contains(c.GetType().Name);

    public static bool IsBasicStrikeOrDefend(CardModel c) =>
        c.Rarity == CardRarity.Basic && (c.Tags.Contains(CardTag.Strike) || c.Tags.Contains(CardTag.Defend));
}
