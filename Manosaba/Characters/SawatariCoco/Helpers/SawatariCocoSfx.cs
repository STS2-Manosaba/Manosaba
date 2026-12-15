using Manosaba.Audio;

namespace manosaba.Characters.SawatariCoco.Helpers;

/// <summary>
/// 與 <see cref="manosaba.Characters.TonoHanna.Helpers.TonoHannaSfx"/> 相同原理：掛在角色 <c>CustomAttackSfx</c> /
/// <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。
/// 語音取自原作 Voice 資料夾（檔名註解為原始檔）。
/// </summary>
public sealed class SawatariCocoSfx : CharacterSfxBase
{
    public static readonly SawatariCocoSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/coco/";

    // ===== A 區：角色層級（TriggerAnim Attack/Cast 觸發）=====
    private static readonly string?[] AttackPool =
    [
        Dir + "attack_zako.ogg",       // 0101Adv22_Coco008 ザコは黙ってろ！
        Dir + "attack_jamasunna.ogg",  // 0205Trial13_Coco012 邪魔すんじゃねー！！
        Dir + "attack_kenkauru.ogg",   // 0101Trial11_Coco004 はぁ！？喧嘩売ってる！？
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_zettaimiro.ogg",   // 0201Adv16_Coco008 絶対見ろよ！
        Dir + "cast_mieteru.ogg",      // 0201Adv05_Coco013 そっちのことも見えてっから。
        Dir + "cast_mahousugoku.ogg",  // 0201Adv16_Coco014 どう、あてぃしの魔法すごくね？
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? CharacterDeath => Dir + "death_shinitakunai.ogg"; // 0104Adv04_Coco010

    // ===== C 區：戰鬥框架附加音效 =====
    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_gya.ogg",    // 0101Trial07_Coco030
        Dir + "blockbreak_ugu.ogg",    // 0101Trial07_Coco037
        Dir + "blockbreak_u.ogg",      // 0102Trial07_Coco007
        Dir + "blockbreak_gya2.ogg",   // 0103Trial03_Coco021
        Dir + "blockbreak_gu.ogg",     // 0205Trial13_Coco026
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_yowayowa.ogg",       // 0104Trial01_Coco001 セキュリティ、よわよわじゃん。
        Dir + "blockhit_choshinonnasi.ogg",  // 0101Trial05_Coco003 調子ノんなし。
    ];

    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    // ===== D 區：非戰鬥場景附加音效 =====
    public override string? ShopThankYou   => Dir + "shop_thanks_iijan.ogg";      // 0101Adv22_Coco007
    public override string? ShopCantAfford => Dir + "shop_cantafford_majika.ogg"; // 0105Adv04_Coco009
    public override string? MapSelectNode  => Dir + "map_select_hon.ogg";         // 0206Trial07_Coco017
    public override string? TreasureOpen   => Dir + "treasure_jajan.ogg";         // 0201Adv19_Coco003
    public override string? CombatStart    => Dir + "combatstart_yahho.ogg";      // 0101Adv22_Coco001
    public override string? CombatVictory  => Dir + "victory_matamitene.ogg";     // 0101Adv22_Coco009
    public override string? RestSiteHeal   => Dir + "rest_heal_nemu.ogg";         // 0102Adv14_Coco001
    public override string? RestSiteSmith  => Dir + "rest_smith_batchishi.ogg";   // 0206Trial07_Coco019
    public override string? RelicGet       => Dir + "relic_o_shouko.ogg";         // 0105Adv04_Coco026
    public override string? PotionGet      => Dir + "potion_majo_korosu.ogg";     // 0201Adv19_Coco004
}
