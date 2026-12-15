using Manosaba.Audio;

namespace manosaba.Characters.HoshoMago.Helpers;

/// <summary>
/// 角色語音：掛在角色 <c>CustomAttackSfx</c> / <c>CustomCastSfx</c> / <c>CustomDeathSfx</c>，
/// 並於 <c>Entry</c> 內 <c>CharacterSfxRegistry.Register</c>。語音取自原作 Voice 資料夾（註解為原始檔與台詞）。
/// </summary>
public sealed class HoshoMagoSfx : CharacterSfxBase
{
    public static readonly HoshoMagoSfx Instance = new();

    private const string Dir = "event:/Manosaba/audio/SFX/mago/";

    private static readonly string?[] AttackPool =
    [
        Dir + "attack_kyakka.ogg", // 0105Trial06_Margo013 却下。
        Dir + "attack_usone.ogg", // 0205Trial09_Margo012 嘘ね。
        Dir + "attack_hattari.ogg", // 0201Trial11_Margo037 ハッタリね。
    ];

    private static readonly string?[] CastPool =
    [
        Dir + "cast_souiukoto.ogg", // 0102Trial02_Margo004 そういうこと♡
        Dir + "cast_fufufu.ogg", // 0205Trial09_Margo022 ……ふふふ♡
        Dir + "cast_fufu.ogg", // 0201Trial11_Margo036 ……ふふ。
    ];

    private static readonly string?[] BlockBreakPool =
    [
        Dir + "blockbreak_ku.ogg", // 0201Trial11_Margo055 くっ……！
        Dir + "blockbreak_ku2.ogg", // 0104Trial04_Margo021 くっ……！
        Dir + "blockbreak_ku3.ogg", // 0201Trial11_Margo058 くっ……！
        Dir + "blockbreak_hiaaa.ogg", // 0201Adv09_Margo001 ひあああああぁっ！
        Dir + "blockbreak_goho.ogg", // 0105Adv07_Margo017 ごほっ……。
    ];

    private static readonly string?[] BlockHitPool =
    [
        Dir + "blockhit_fuun.ogg", // 0201Trial08_Margo010 ……ふぅん？
        Dir + "blockhit_hisshine.ogg", // 0205Trial08_Margo017 ……必死ね。
    ];

    public override string? CharacterAttack => SfxPathPick.PickRandomNonEmpty(AttackPool);
    public override string? CharacterCast => SfxPathPick.PickRandomNonEmpty(CastPool);
    public override string? BlockBreak => SfxPathPick.PickRandomNonEmpty(BlockBreakPool);
    public override string? BlockHit => SfxPathPick.PickRandomNonEmpty(BlockHitPool);

    public override string? CharacterDeath => Dir + "death_watashinomake.ogg"; // 0201Trial12_Margo030 私の負け……。
    public override string? ShopThankYou => Dir + "shop_thanks_arigato.ogg"; // 0102Trial06_Margo016 ふふ、ありがと♡
    public override string? ShopCantAfford => Dir + "shop_cantafford_zannen.ogg"; // 0105Trial02_Margo008 あら、残念。
    public override string? MapSelectNode => Dir + "map_select_ara.ogg"; // 0101Adv13_Margo001 ――あら。
    public override string? TreasureOpen => Dir + "treasure_koreyo.ogg"; // 0104Trial06_Margo035 これよ。
    public override string? CombatStart => Dir + "combat_start_hajimete.ogg"; // 0102Adv26_Margo001 ええ。始めて構わないわ。
    public override string? CombatVictory => Dir + "victory_kouei.ogg"; // 0201Trial11_Margo012 あら、お褒めいただき光栄だわ♡
    public override string? RestSiteHeal => Dir + "rest_heal_yasuminasai.ogg"; // 0105Trial08_Margo010 もう、休みなさい。
    public override string? RestSiteSmith => Dir + "rest_smith_iiwayo.ogg"; // 0103Trial03_Margo007 いいわよ。
    public override string? RelicGet => Dir + "relic_naruhodone.ogg"; // 0104Trial08_Margo006 ……なるほどね。
    public override string? PotionGet => Dir + "potion_kizuwonaosu.ogg"; // 0105Trial05_Margo008 傷を治す――。
}
