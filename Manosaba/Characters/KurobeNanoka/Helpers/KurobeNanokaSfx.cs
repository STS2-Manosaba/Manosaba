using Manosaba.Audio;

namespace manosaba.Characters.KurobeNanoka.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class KurobeNanokaSfx : CharacterSfxBase
{
    public static readonly KurobeNanokaSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/nanoka/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_damatte.ogg", // 0102Bad02_Nanoka010 もう黙って。
        Dir + "attack_yamenasai.ogg", // 0205Trial12_Nanoka035 ――やめなさい！！
        Dir + "attack_fuzakenaide.ogg", // 0101Bad07_Nanoka002 ……ふざけないで。
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_dekiruwa.ogg", // 0205Trial16_Nanoka002 ……できるわ。
        Dir + "cast_wakattawa.ogg", // 0201Adv16_Nanoka010 ……わかったわ。
        Dir + "cast_souzouryoku.ogg", // 0103Trial05_Nanoka001 ……想像力を働かせなさい。
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_ku.ogg", // 0201Bad01_Nanoka005 くっ！！
        Dir + "blockbreak_uku.ogg", // 0205Trial21_Nanoka006 ――うくっ！
        Dir + "blockbreak_gu.ogg", // 0201Bad01_Nanoka007 ぐっ……！？
        Dir + "blockbreak_ku2.ogg", // 0201Adv16_Nanoka001 くっ！
        Dir + "blockbreak_kaha.ogg", // 0102Bad02_Nanoka012 っ……かはっ！
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_rongai.ogg", // 0205Trial10_Nanoka003 ……論外ね。
        Dir + "blockhit_jishin.ogg", // 0102Trial11_Nanoka004 ……随分な自信ね。
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_haguga.ogg"; // 0102Bad02_Nanoka013 はっ……ぐ、がっ……。
    public override string? ShopThankYou => Dir + "shop_thanks_toubun.ogg"; // 0202Adv09_Nanoka013 糖分……ね。
    public override string? ShopCantAfford => Dir + "shop_cantafford_muri.ogg"; // 0206Trial07_Nanoka002 無理よ。
    public override string? MapSelectNode => Dir + "map_select_dokoe.ogg"; // 0104Adv06_Nanoka002 一体どこへ行くつもり？
    public override string? TreasureOpen => Dir + "treasure_sonnatokoro.ogg"; // 0101Trial10_Nanoka002 ……そんなところにあったのね。
    public override string? CombatStart => Dir + "combat_start_youshanai.ogg"; // 0205Bad01_Nanoka002 私はまだ死ねない。悪いけど、容赦しないわ。
    public override string? CombatVictory => Dir + "victory_machigainai.ogg"; // 0202Trial09_Nanoka004 ……そうね。間違いないわ。
    public override string? RestSiteHeal => Dir + "rest_heal_fuu.ogg"; // 0102Adv29_Nanoka002 ……ふぅ。
    public override string? RestSiteSmith => Dir + "rest_smith_souyo.ogg"; // 0101Trial04_Nanoka002 ……ええ、そうよ。
    public override string? RelicGet => Dir + "relic_ribon.ogg"; // 0202Adv01_Nanoka002 リボンよ。
    public override string? PotionGet => Dir + "potion_kusuri.ogg"; // 0202Adv19_Nanoka008 薬をよこして。
}
