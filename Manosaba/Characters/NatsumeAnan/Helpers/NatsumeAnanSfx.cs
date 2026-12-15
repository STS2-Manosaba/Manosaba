using Manosaba.Audio;

namespace manosaba.Characters.NatsumeAnan.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class NatsumeAnanSfx : CharacterSfxBase
{
    public static readonly NatsumeAnanSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/anan/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_damare.ogg", // 0205Trial15_AnAn032 【黙れ】！
        Dir + "attack_mate.ogg", // 0206Trial02_AnAn001 【待て】！
        Dir + "attack_nigeruna.ogg", // 0206Trial09_AnAn001 【逃げるな】！
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_omoe.ogg", // 0102Trial11_AnAn013 ……【思え】っ！！
        Dir + "cast_touhyou.ogg", // 0102Trial14_AnAn004 【投票しろ】！
        Dir + "cast_yoshi.ogg", // 0201Trial06_AnAn008 ……よし、と。
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_ugu.ogg", // 0205Trial15_AnAn026 うぐっ……！
        Dir + "blockbreak_gu.ogg", // 0102Trial11_AnAn003 ぐっ……！？
        Dir + "blockbreak_ku.ogg", // 0102Trial13_AnAn008 くっ……！
        Dir + "blockbreak_hyau.ogg", // 0202Adv20_AnAn001 ひゃうっ！？
        Dir + "blockbreak_guu.ogg", // 0205Trial15_AnAn028 ぐぅ……！？
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_bakamono.ogg", // 0101Trial14_AnAn004 ばかもの。
        Dir + "blockhit_fun.ogg", // 0102Trial10_AnAn025 ……だが、そんなことは不可能だ。
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_kaha.ogg"; // 0205Bad01_AnAn005 か……はっ……。
    public override string? ShopThankYou => Dir + "shop_thanks_sumanai.ogg"; // 0203Adv06_AnAn010 す……すまない……。
    public override string? ShopCantAfford => Dir + "shop_cantafford_wazurawashii.ogg"; // 0102Trial07_AnAn007 ……わずらわしい話だ。
    public override string? MapSelectNode => Dir + "map_select_iku.ogg"; // 0102Adv06_AnAn001 …………いく。
    public override string? TreasureOpen => Dir + "treasure_engi.ogg"; // 0201Trial04_AnAn003 ……縁起がいい。
    public override string? CombatStart => Dir + "combat_start_sakini.ogg"; // 0202Trial04_AnAn009 ……先に言っておこう。
    public override string? CombatVictory => Dir + "victory_fufun.ogg"; // 0203Adv14_AnAn002 ふふん。
    public override string? RestSiteHeal => Dir + "rest_heal_soredeii.ogg"; // 0205Trial16_AnAn018 ……それでいいじゃないか……。
    public override string? RestSiteSmith => Dir + "rest_smith_sugoi.ogg"; // 0203Bad01_AnAn007 何度見てもすごい。
    public override string? RelicGet => Dir + "relic_hou.ogg"; // 0203Bad01_AnAn005 ……ほう。
    public override string? PotionGet => Dir + "potion_ichiri.ogg"; // 0201Trial02_AnAn001 ……一理ある。
}
