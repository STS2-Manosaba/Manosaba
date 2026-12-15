using Manosaba.Audio;

namespace manosaba.Characters.SakurabaEma.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class SakurabaEmaSfx : CharacterSfxBase
{
    public static readonly SakurabaEmaSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/ema/";

    private static readonly string?[] AttackPool =
    [
        Dir + "vo_attack_chigau.ogg", // 0101Adv02_Ema001 ――ちがう！
        Dir + "vo_attack_konohito.ogg", // 0102Trial07_Ema050 この人だ！
        Dir + "vo_attack_matte.ogg", // 0105Bad01_Ema001 待って！！
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "vo_cast_makasete.ogg", // 0101Trial10_Ema003 ……うん！ 任せて！
        Dir + "vo_cast_minnamite.ogg", // 0105Trial08_Ema098 みんな、見て……！
        Dir + "vo_cast_yoshi.ogg", // 0103Adv05_Ema003 ……よし！
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "vo_blockbreak_uu.ogg", // 0102Trial07_Ema017 ううっ！？
        Dir + "vo_blockbreak_gu.ogg", // 0101Bad04_Ema015 ぐっ……。
        Dir + "vo_blockbreak_ugu.ogg", // 0105Trial04_Ema008 うぐっ……！？
        Dir + "vo_blockbreak_au.ogg", // 0101Adv03_Ema008 あうっ
        Dir + "vo_blockbreak_kyan.ogg", // 0201Trial08_Ema022 きゃんっ……！？
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "vo_blockhit_waa.ogg", // 0101Adv21_Ema002 わぁっ
        Dir + "vo_blockhit_wawa.ogg", // 0102Adv17_Ema004 わわっ……！
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "vo_death_nande.ogg"; // 0205Bad01_Ema007 なん、で……。
    public override string? ShopThankYou => Dir + "vo_shop_thanks_arigatou.ogg"; // 0101Adv08_Ema003 あ、ありがとう。
    public override string? ShopCantAfford => Dir + "vo_shop_cantafford_dameka.ogg"; // 0102Adv04_Ema008 ダメかあ……。
    public override string? MapSelectNode => Dir + "vo_map_select_osanpo.ogg"; // 0104Adv01_Ema005 お散歩？ どこに行くの？
    public override string? TreasureOpen => Dir + "vo_treasure_present.ogg"; // 0103Adv09_Ema005 プレゼント……？
    public override string? CombatStart => Dir + "vo_combat_start_bokumoiku.ogg"; // 0103Adv17_Ema018 ボ、ボクも行くよ！
    public override string? CombatVictory => Dir + "vo_victory_minnaarigatou.ogg"; // 0102Adv14_Ema002 本当にみんな、ありがとう……！
    public override string? RestSiteHeal => Dir + "vo_rest_heal_tsukareta.ogg"; // 0101Adv06_Ema014 疲れた……。
    public override string? RestSiteSmith => Dir + "vo_rest_smith_un.ogg"; // 0102Trial00_Ema006 ……うん！
    public override string? RelicGet => Dir + "vo_relic_sugoi.ogg"; // 0101Adv10_Ema007 すごい……。
    public override string? PotionGet => Dir + "vo_potion_majokorosu.ogg"; // 0105Trial08_Ema060 ――【魔女を殺す薬】。
}
