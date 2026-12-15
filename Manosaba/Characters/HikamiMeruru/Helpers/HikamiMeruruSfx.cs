using Manosaba.Audio;

namespace manosaba.Characters.HikamiMeruru.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class HikamiMeruruSfx : CharacterSfxBase
{
    public static readonly HikamiMeruruSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/meruru/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_hai.ogg", // 0103Bad02_Meruru004 はい！
        Dir + "attack_hai2.ogg", // 0104Trial01_Meruru001 は、はい……！
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_makasete.ogg", // 0205Trial05_Meruru006 ……私に任せてください。
        Dir + "cast_wakarimashita.ogg", // 0205Trial19_Meruru002 ……わかりました。
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_hi.ogg", // 0205Bad01_Meruru002 ひっ……！？
        Dir + "blockbreak_hya.ogg", // 0105Trial07_Meruru007 ひゃっ！？
        Dir + "blockbreak_uu.ogg", // 0105Trial08_Meruru021 うぅ……！？
        Dir + "blockbreak_uu2.ogg", // 0105Trial08_Meruru020 ……うぅっ！？
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_yada.ogg", // 0105Adv09_Meruru062 やだ……。
        Dir + "blockhit_e.ogg", // 0205Trial01_Meruru030 えっ……！？
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_gomennasai.ogg"; // 0105Bad01_Meruru004 ごめんなさい。
    public override string? ShopThankYou => Dir + "shop_thanks_hai.ogg"; // 0205Trial14_Meruru001 ……はい。
    public override string? ShopCantAfford => Dir + "shop_cantafford_sonna.ogg"; // 0104Trial08_Meruru008 そんな……！
    public override string? MapSelectNode => Dir + "map_select_ano.ogg"; // 0105Adv09_Meruru048 あの。
    public override string? TreasureOpen => Dir + "treasure_korewa.ogg"; // 0102Adv20_Meruru008 これは……。
    public override string? CombatStart => Dir + "combat_start_haiii.ogg"; // 0101Adv30_Meruru003 はいぃぃぃ……！
    public override string? CombatVictory => Dir + "victory_mochiron.ogg"; // 0104Adv01_Meruru011 もちろんです……！
    public override string? RestSiteHeal => Dir + "rest_heal_suiminyaku.ogg"; // 0104Trial06_Meruru007 【睡眠薬】……？
    public override string? RestSiteSmith => Dir + "rest_smith_hai.ogg"; // 0104Adv03_Meruru019 ……はい！
    public override string? RelicGet => Dir + "relic_iindesuka.ogg"; // 0105Bad02_Meruru016 ……いいんですか？
    public override string? PotionGet => Dir + "potion_sonokusuri.ogg"; // 0105Trial08_Meruru018 ……そ、その薬は……。
}
