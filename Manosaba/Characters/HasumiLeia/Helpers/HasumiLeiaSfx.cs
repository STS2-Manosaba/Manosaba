using Manosaba.Audio;

namespace manosaba.Characters.HasumiLeia.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class HasumiLeiaSfx : CharacterSfxBase
{
    public static readonly HasumiLeiaSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/leia/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_ha.ogg", // 0101Adv05_Leia003 ――ハッ！
        Dir + "attack_sokomade.ogg", // 0202Adv01_Leia003 ――そこまで！
        Dir + "attack_sokomadeda.ogg", // 0201Adv24_Leia005 ――そこまでだ！
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_makasete.ogg", // 0205Trial20_Leia001 任せてくれたまえっ！
        Dir + "cast_kocchiwomiru.ogg", // 0205Trial13_Leia003 【こっちを見るんだ】。
        Dir + "cast_goranare.ogg", // 0101Trial13_Leia012 どうぞ、ご覧あれ。
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_ku.ogg", // 0101Trial10_Leia024 ……くっ……！
        Dir + "blockbreak_ugu.ogg", // 0205Trial04_Leia036 うぐっ……！？
        Dir + "blockbreak_gaha.ogg", // 0201Trial05_Leia026 がはっ……！？
        Dir + "blockbreak_adada.ogg", // 0204Adv01_Leia005 あだだだだ！
        Dir + "blockbreak_ku2.ogg", // 0101Trial12_Leia010 くっ……！？
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_fufu.ogg", // 0201Trial11_Leia004 ……ふふ。
        Dir + "blockhit_yareyare.ogg", // 0101Trial12_Leia012 ……やれやれ。
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_aa.ogg"; // 0101Adv35_Leia018 あ、ああ、あ――。
    public override string? ShopThankYou => Dir + "shop_thanks_arigatou.ogg"; // 0101Adv21_Leia009 ありがとう。
    public override string? ShopCantAfford => Dir + "shop_cantafford_genjitsuteki.ogg"; // 0203Trial10_Leia005 現実的とは言えないだろうね。
    public override string? MapSelectNode => Dir + "map_select_naka.ogg"; // 0201Adv24_Leia001 ……中に入っていいらしい。
    public override string? TreasureOpen => Dir + "treasure_korewa.ogg"; // 0205Trial02_Leia004 こ、これは……！？
    public override string? CombatStart => Dir + "combat_start_medatsu.ogg"; // 0206Trial04_Leia003 目立つことが必要なら、私に任せたまえ。
    public override string? CombatVictory => Dir + "victory_saigonostage.ogg"; // 0101Trial15_Leia034 ――最後のステージ、見てくれてありがとう。
    public override string? RestSiteHeal => Dir + "rest_heal_oyasumi.ogg"; // 0101Adv22_Leia003 今日はこれで時間切れのようだ。みんなおやすみ。
    public override string? RestSiteSmith => Dir + "rest_smith_omoshiroi.ogg"; // 0201Trial08_Leia019 ……なるほど。面白いね。
    public override string? RelicGet => Dir + "relic_shouko.ogg"; // 0201Trial06_Leia030 やはりこれは、重要な証拠だったんだね！？
    public override string? PotionGet => Dir + "potion_yasashii.ogg"; // 0201Adv07_Leia009 優しいんだね。
}
