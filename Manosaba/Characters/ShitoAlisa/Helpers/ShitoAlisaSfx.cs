using Manosaba.Audio;

namespace manosaba.Characters.ShitoAlisa.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class ShitoAlisaSfx : CharacterSfxBase
{
    public static readonly ShitoAlisaSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/alisa/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_kuraiyagare.ogg", // 0201Bad01_Alisa004 くらいやがれ！
        Dir + "attack_oraaa.ogg", // 0201Bad01_Alisa010 おらああああっ！
        Dir + "attack_buttobasu.ogg", // 0204Trial08_Alisa013 ブッ飛ばすぞ！
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_tsukaikata.ogg", // 0201Bad01_Alisa003 こういう使い方もできる。
        Dir + "cast_hakka.ogg", // 0201Bad01_Alisa002 ウチの魔法は【発火】だ。
        Dir + "cast_honoo.ogg", // 0204Adv01_Alisa006 ウチの炎に勝てるやつなんざいねえんだよ！
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_guu.ogg", // 0204Adv01_Alisa007 ぐぅっ！
        Dir + "blockbreak_gu.ogg", // 0203Trial05_Alisa006 ぐっ……！
        Dir + "blockbreak_gu2.ogg", // 0205Trial21_Alisa022 ぐっ……！？
        Dir + "blockbreak_gu3.ogg", // 0205Trial20_Alisa019 ぐっ……！
        Dir + "blockbreak_ku.ogg", // 0101Adv05_Alisa001 くっ……！
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_chi.ogg", // 0202Trial01_Alisa017 ……チッ。
        Dir + "blockhit_waratte.ogg", // 0204Adv01_Alisa005 笑ってられんのも今のうちだ。
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_kaerenee.ogg"; // 0104Adv02_Alisa008 もう帰れねえよ。
    public override string? ShopThankYou => Dir + "shop_thanks_iize.ogg"; // 0203Trial08_Alisa015 ……いいぜ。
    public override string? ShopCantAfford => Dir + "shop_cantafford_chi.ogg"; // 0101Adv05_Alisa003 チッ……。
    public override string? MapSelectNode => Dir + "map_select_oi.ogg"; // 0205Trial19_Alisa001 ――おい。
    public override string? TreasureOpen => Dir + "treasure_nandasore.ogg"; // 0101Trial12_Alisa005 なんだそれ？
    public override string? CombatStart => Dir + "combat_start_kakattekoi.ogg"; // 0205Trial21_Alisa006 文句があんならかかってこいよ！
    public override string? CombatVictory => Dir + "victory_konnamonka.ogg"; // 0202Adv07_Alisa001 よし、こんなもんか。
    public override string? RestSiteHeal => Dir + "rest_heal_neru.ogg"; // 0202Adv07_Alisa004 寝るために決まってんだろ。
    public override string? RestSiteSmith => Dir + "rest_smith_konnatoko.ogg"; // 0103Trial09_Alisa014 ……こんなとこか。
    public override string? RelicGet => Dir + "relic_naruhodona.ogg"; // 0204Trial00_Alisa014 ……なるほどな。
    public override string? PotionGet => Dir + "potion_kureteyaru.ogg"; // 0102Adv13_Alisa009 そんなに欲しいならくれてやるよ！
}
