using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.TestSupport;

/// <summary>一次性初始化：Godot shim、TestMode、載入 mod、ModelDb。</summary>
static class Boot
{
    static bool _done;

    public static void Init(bool loadMods)
    {
        if (_done) return;
        _done = true;
        GodotShims.Apply();
        TestMode.TurnOnInternal();
        var modAsms = loadMods ? ModLoader.Load() : new();
        typeof(ModManager).GetProperty("State")!.SetValue(null, ModManagerState.Initialized);
        if (loadMods) ModLoader.CallInitializers(modAsms);
        AssemblyInfo.Init();
        ModelDb.Init();
        MegaCrit.Sts2.Core.Multiplayer.Serialization.ModelIdSerializationCache.Init();
        ModelDb.InitIds();

        // 事件等透過 RewardsSet.Offer() 發的獎勵：逐一選取（卡牌由 BotSelector 決定拿或跳過），
        // 若有跳過的獎勵就把整組標為略過，否則 Offer 會一直等 UI 完成
        MegaCrit.Sts2.Core.Rewards.RewardsSet.testSelector = async set =>
        {
            var sync = MegaCrit.Sts2.Core.Runs.RunManager.Instance.RewardsSetSynchronizer;
            foreach (var r in set.Rewards.ToList())
            {
                // full potion belt: swap the worst potion out, as after a fight (and as the in-game autopilot does on every reward screen)
                if (SimFix.On("reward_swap") && r is MegaCrit.Sts2.Core.Rewards.PotionReward pr && pr.Potion != null && SimFix.Bot is { } bot
                    && Decisions.PotionToReplace(set.Player, pr.Potion, bot.Policy) is { } drop)
                    try { await MegaCrit.Sts2.Core.Commands.PotionCmd.Discard(drop); } catch (Exception e) { SimFix.Note("potion swap", e); }
                try { await sync.SelectLocalReward(r); } catch (Exception e) { SimFix.Note("reward " + r.GetType().Name, e); }
            }
            if (!sync.IsRewardsSetCompleted(set)) sync.SkipLocalRewardsSet();
        };
    }

    public static CharacterModel Character(string name) =>
        ModelDb.AllCharacters.FirstOrDefault(c => c.GetType().Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"角色 {name} 不存在；可用：{string.Join(", ", ModelDb.AllCharacters.Select(c => c.GetType().Name))}");

    /// <summary>單人模擬可取得的卡池：Common／Uncommon／Rare／Ancient（Mago 塔羅），排除多人專用。</summary>
    public static List<CardModel> Pool(string character) =>
        Character(character).CardPool.AllCards
            .Where(k => k.Rarity is MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Common or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Uncommon
                        or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare or MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Ancient)
            .Where(k => !CardValues.IsExcluded(k))
            .OrderBy(k => k.GetType().Name).ToList();

    /// <summary>第 1 幕全部普通／菁英／Boss 遭遇。</summary>
    public static List<string> Act1Encounters()
    {
        // 除錯：SIM_ENCOUNTERS=ID,ID 指定遭遇（例如第 2、3 幕的 Boss）
        if (Environment.GetEnvironmentVariable("SIM_ENCOUNTERS") is { Length: > 0 } only) return only.Split(',').ToList();
        var act = ActModel.GetDefaultList().First();
        return act.AllRegularEncounters.Concat(act.AllEliteEncounters).Concat(act.AllBossEncounters)
            .Select(e => e.Id.Entry).Distinct().OrderBy(x => x).ToList();
    }

    /// <summary>bench 用的隨機牌組（不含起始牌組）：由角色與種子決定的 7 張卡池卡。</summary>
    public static List<string> RandomDeck(string character, string seed, int count = 7)
    {
        var pool = Pool(character);
        var rng = new System.Random(StableHash(character + "|" + seed));
        return Enumerable.Range(0, count).Select(_ => pool[rng.Next(pool.Count)].GetType().Name).ToList();
    }

    public static int StableHash(string s)
    {
        unchecked
        {
            int h = (int)2166136261;
            foreach (var ch in s) h = (h ^ ch) * 16777619;
            return h & 0x7fffffff;
        }
    }

    public static IEnumerable<string> ModCharacters =>
        ModelDb.AllCharacters.Where(c => c.GetType().Namespace?.StartsWith("manosaba", StringComparison.OrdinalIgnoreCase) == true
                                         || c.GetType().Assembly.GetName().Name == "Manosaba")
            .Select(c => c.GetType().Name);

    /// <summary>原版角色（遊戲本體 sts2.dll）。</summary>
    public static IEnumerable<string> VanillaCharacters =>
        ModelDb.AllCharacters.Where(c => c.GetType().Assembly == typeof(ModelDb).Assembly).Select(c => c.GetType().Name);
}
