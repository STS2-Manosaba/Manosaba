using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;

namespace Manosaba.Autopilot;

/// <summary>
/// 自動戰鬥的決策核心：與 tools/HeadlessSim 共用同一份 bot 程式（Policy、BotSelector、CardValues…，見 Manosaba.csproj 的連結編譯），
/// 資料（卡牌先驗、模擬品質、出牌傾向、權重）以內嵌資源載入。設定值比照模擬器預設（Program.cs）。
/// </summary>
internal static class AutopilotBrain
{
    private static Policy? _policy;
    private static bool _initFailed;

    /// <summary>不可使用的藥水：殺死魔女的藥對 Manosaba 角色使用會立即死亡，只用於合成。</summary>
    public static readonly HashSet<string> NeverUsePotions = ["Tredecim"];

    public static Policy? BasePolicy
    {
        get
        {
            if (_policy == null && !_initFailed) Init();
            return _policy;
        }
    }

    private static void Init()
    {
        try
        {
            if (ReadResource("cards.csv") is { } csv)
                CardValues.LoadCsvLines(csv.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToArray());
            if (ReadResource("card_sim_values.json") is { } sim) CardValues.LoadSimJson(sim);
            if (ReadResource("off_pool_values.json") is { } ofv) CardValues.LoadOffJson(ofv);   // colorless / event / other characters' cards
            if (ReadResource("upgrade_values.json") is { } uv) CardValues.LoadUpgMeasuredJson(uv);   // measured gain of upgrading one copy
            if (ReadResource("mp_card_quality.json") is { } mpq) CardValues.LoadMpSimJson(mpq);
            if (ReadResource("mp_card_quality_mates.json") is { } mpm) CardValues.LoadMpMatesJson(mpm);
        if (ReadResource("mp_card_quality_4p.json") is { } mp4) CardValues.LoadMpSim4Json(mp4);
        if (ReadResource("mp_card_quality_mates_4p.json") is { } mpm4) CardValues.LoadMpMates4Json(mpm4);
        if (ReadResource("upgrade_gaps.json") is { } upg) CardValues.LoadUpgSimJson(upg);   // 預設不用於升級選擇（CardValues.UseUpgSim）
            if (ReadResource("play_bias.json") is { } bias) CardValues.LoadBiasJson(bias);
            _policy = Policy.FromJson(ReadResource("policy.json"));
            if (ReadResource("elite_risk.json") is { } er)
                Decisions.EliteRisk = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double[]>>(er);
            if (ReadResource("event_values.json") is { } evv)
                Decisions.EventValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(evv);
            if (ReadResource("policy_char.json") is { } pc)
                Policy.CharOverrides = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(pc);
            if (ReadResource("late_values.json") is { } lv)
                Policy.LateValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(lv);
            if (ReadResource("relic_values.json") is { } rv)
                Decisions.RelicValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(rv);
            if (ReadResource("relic_char_values.json") is { } rcv)   // per character: ancients, shop
                Decisions.RelicCharValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(rcv);
            if (ReadResource("potion_values.json") is { } ptv)
                Decisions.PotionValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(ptv);
            if (ReadResource("pick_run_values.json") is { } prv)   // measured value of taking a card, per character and act
                Policy.PickRunValues = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double[]>>>(prv);
            if (ReadResource("pick_run_values_mp.json") is { } prm)   // measured value of taking a card, per character and act
                Policy.PickRunValuesMp = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double[]>>>(prm);

            // 與模擬器預設一致（tools/HeadlessSim/Program.cs）
            Policy.PileAware = true;
            RelicRules.Enabled = true;
            RelicRules.PuppetRules = true;
            CardValues.InnateUpgrade = true;
            EncounterRules.Enabled = true;
            // 出牌實測效果（人偶等變數讀不到傷害／格擋的牌）：與模擬器同一份資料，否則遊戲內這些牌只拿到延遲加分、出牌與模擬不同
            // 出牌蒸餾重排序權重（模擬器 PIMC 搜尋學出，policy 的 distill 開時才用）
            if (ReadResource("distill.json") is { } dj) Policy.LoadDistill(dj);
            var fx = ReadResource("card_effects.json");
            CardEffects.Enabled = fx != null;
            if (fx != null) CardEffects.LoadJson(fx);
            SelectIntent.Install();
        }
        catch (Exception e)
        {
            _initFailed = true;
            Log.Error($"[Manosaba Autopilot] init failed: {e}");
        }
    }

    private static string? ReadResource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Manosaba.Autopilot." + name);
        if (s == null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>自動戰鬥只支援 Manosaba 模組角色（原版角色不支援）。</summary>
    public static bool IsSupported(Player player) => player.Character.GetType().Assembly == typeof(Entry).Assembly;
}
