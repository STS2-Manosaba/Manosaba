using Manosaba.Audio;

namespace manosaba.Characters.JogasakiNoah.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class JogasakiNoahSfx : CharacterSfxBase
{
    public static readonly JogasakiNoahSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/noah/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_noamoyaru.ogg", // 0206Trial04_Noah002 のあもやる！
        Dir + "attack_muu.ogg", // 0201Adv09_Noah001 むー。
        Dir + "attack_muu2.ogg", // 0202Adv14_Noah005 む～。
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_kaicha.ogg", // 0201Adv08_Noah011 ここで描いちゃダメ？
        Dir + "cast_oekaki.ogg", // 0202Adv14_Noah002 …………お絵描き。
        Dir + "cast_funfufun.ogg", // 0101Adv09_Noah001 ふんふふ～ん♪
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_wa.ogg", // 0205Bad01_Noah005 わっ……！？
        Dir + "blockbreak_wa2.ogg", // 0205Trial05_Noah004 わっ！？
        Dir + "blockbreak_hyaa.ogg", // 0205Trial06_Noah002 ひゃあっ！？
        Dir + "blockbreak_uuu.ogg", // 0205Trial06_Noah004 ううー！？
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_horane.ogg", // 0203Trial12_Noah011 ……ほらね？
        Dir + "blockhit_fuun.ogg", // 0201Trial07_Noah007 ふーん？
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_a.ogg"; // 0201Bad02_Noah015 あっ……。
    public override string? ShopThankYou => Dir + "shop_thanks_arigatou.ogg"; // 0201Adv08_Noah014 ありがとう、えっと……。
    public override string? ShopCantAfford => Dir + "shop_cantafford_kechi.ogg"; // 0203Adv14_Noah021 けちー。
    public override string? MapSelectNode => Dir + "map_select_n.ogg"; // 0201Adv04_Noah001 ん？
    public override string? TreasureOpen => Dir + "treasure_waai.ogg"; // 0201Adv11_Noah002 わーい！
    public override string? CombatStart => Dir + "combat_start_haai.ogg"; // 0201Bad02_Noah001 はーい。
    public override string? CombatVictory => Dir + "victory_yattane.ogg"; // 0202Adv07_Noah006 やったねー、レイアちゃん。
    public override string? RestSiteHeal => Dir + "rest_heal_eigamiru.ogg"; // 0202Adv14_Noah008 ……映画見る。
    public override string? RestSiteSmith => Dir + "rest_smith_souda.ogg"; // 0202Adv20_Noah001 あ、そうだ！
    public override string? RelicGet => Dir + "relic_honto.ogg"; // 0202Adv20_Noah013 ほんと？
    public override string? PotionGet => Dir + "potion_issho.ogg"; // 0206Trial06_Noah006 のあと一緒だね！
}
