using Manosaba.Audio;

namespace manosaba.Characters.SaekiMiria.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class SaekiMiriaSfx : CharacterSfxBase
{
    public static readonly SaekiMiriaSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/miria/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_waa.ogg", // 0101Adv12_Miria002 わぁっ！
        Dir + "attack_zako.ogg", // 0101Adv22_Miria002 ザコ……。
        Dir + "attack_mochiron.ogg", // 0102Adv02_Miria003 もちろん……っっ
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_ganbarimasu.ogg", // 0202Adv05_Miria006 はい、頑張ります……。
        Dir + "cast_kinishinaide.ogg", // 0102Adv11_Miria011 気にしないでいいから。
        Dir + "cast_machigau.ogg", // 0206Trial08_Miria001 人は……間違うよ。
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_itai.ogg", // 0204Adv01_Miria006 あうっ、痛い！
        Dir + "blockbreak_ugu.ogg", // 0205Trial18_Miria030 うぐっ……！
        Dir + "blockbreak_gu.ogg", // 0102Adv16_Miria001 ぐっ……。
        Dir + "blockbreak_uwa.ogg", // 0102Bad02_Miria001 うわっ！？
        Dir + "blockbreak_hie.ogg", // 0205Bad01_Miria001 ひっ、ひぇっ！？
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_kowai.ogg", // 0102Adv05_Miria018 怖い怖い、怖いって～！！
        Dir + "blockhit_haa.ogg", // 0101Adv12_Miria005 はあぁ……。
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_gomen.ogg"; // 0102Adv16_Miria005 ……みんな、ごめん。
    public override string? ShopThankYou => Dir + "shop_thanks_kiniitta.ogg"; // 0102Bad02_Miria047 気に入ってくれた？
    public override string? ShopCantAfford => Dir + "shop_cantafford_haa.ogg"; // 0101Adv12_Miria001 ……はあ。
    public override string? MapSelectNode => Dir + "map_select_nandai.ogg"; // 0102Adv05_Miria006 ん？ なんだい？
    public override string? TreasureOpen => Dir + "treasure_ringo.ogg"; // 0101Trial14_Miria007 ……リンゴだ！
    public override string? CombatStart => Dir + "combat_start_ojisan.ogg"; // 0102Adv06_Miria003 おじさんでいいよもう……。
    public override string? CombatVictory => Dir + "victory_sugoine.ogg"; // 0202Adv05_Miria008 え、もう？ すごいね……。
    public override string? RestSiteHeal => Dir + "rest_heal_oyasumi.ogg"; // 0102Bad02_Miria024 うん、おやすみ。
    public override string? RestSiteSmith => Dir + "rest_smith_tashikani.ogg"; // 0203Trial12_Miria003 た、たしかに……！
    public override string? RelicGet => Dir + "relic_attakai.ogg"; // 0102Bad02_Miria074 あったかい……。
    public override string? PotionGet => Dir + "potion_majokorosu.ogg"; // 0203Trial08_Miria008 【魔女を殺す薬】……だっけ。
}
