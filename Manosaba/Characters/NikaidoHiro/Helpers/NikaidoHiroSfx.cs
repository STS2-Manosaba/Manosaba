using Manosaba.Audio;

namespace manosaba.Characters.NikaidoHiro.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class NikaidoHiroSfx : CharacterSfxBase
{
    public static readonly NikaidoHiroSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/hiro/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_usoda.ogg", // 0201Adv26_Hiro009 嘘だ！！
        Dir + "attack_kyakka.ogg", // 0201Adv13_Hiro025 却下。
        Dir + "attack_matta.ogg", // 0206Trial02_Hiro013 ……待った！
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_kibou.ogg", // 0205Trial10_Hiro044 【希望】だ。
        Dir + "cast_mahou.ogg", // 0203Trial10_Hiro047 ――魔法だ。
        Dir + "cast_iidarou.ogg", // 0203Trial12_Hiro057 ……いいだろう。
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_ugu.ogg", // 0203Adv10_Hiro006 うぐ……っ
        Dir + "blockbreak_ugu2.ogg", // 0202Adv14_Hiro021 うぐっ！？
        Dir + "blockbreak_guu.ogg", // 0205Trial12_Hiro064 ぐぅっ……！？
        Dir + "blockbreak_ku.ogg", // 0202Bad01_Hiro014 くっ！
        Dir + "blockbreak_kaha.ogg", // 0203Bad01_Hiro019 くっ、かはっ……。
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_kotowaru.ogg", // 0201Adv24_Hiro021 ……断る。
        Dir + "blockhit_usodane.ogg", // 0201Trial08_Hiro032 ……嘘だね。
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_sumanai.ogg"; // CommonBad11_Hiro001 すまない……。
    public override string? ShopThankYou => Dir + "shop_thanks_tasukaru.ogg"; // 0205Trial23_Hiro040 ……助かるよ。
    public override string? ShopCantAfford => Dir + "shop_cantafford_dameda.ogg"; // 0201Adv08_Hiro015 ダメだ。
    public override string? MapSelectNode => Dir + "map_select_tsugi.ogg"; // 0201Adv04_Hiro017 次！
    public override string? TreasureOpen => Dir + "treasure_korewa.ogg"; // 0202Adv10_Hiro012 これは……。
    public override string? CombatStart => Dir + "combat_start_junbi.ogg"; // 0204Adv01_Hiro010 準備はいいか？
    public override string? CombatVictory => Dir + "victory_ijou.ogg"; // 0201Adv04_Hiro028 以上！
    public override string? RestSiteHeal => Dir + "rest_heal_fuu.ogg"; // 0201Adv21_Hiro022 ……ふぅ。
    public override string? RestSiteSmith => Dir + "rest_smith_sonotoori.ogg"; // 0202Trial09_Hiro050 その通り。
    public override string? RelicGet => Dir + "relic_kansha.ogg"; // 0201Trial02_Hiro008 ……ああ、ありがとう。感謝する。
    public override string? PotionGet => Dir + "potion_majokorosu.ogg"; // 0202Adv19_Hiro006 ……【魔女を殺す薬】か。
}
