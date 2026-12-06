using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.DynamicVars;

namespace Manosaba.Characters.ShitoAlisa.Cards;

/// <summary>Base class for Shito Alisa cards.</summary>
public abstract class ShitoAlisaCardModel : PathCustomCardModel
{
    protected ShitoAlisaCardModel(int energyCost, CardType type, CardRarity rarity, TargetType targetType, bool shouldShowInCardLibrary)
        : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected static IEnumerable<DynamicVar> Vars(params DynamicVar[] vars) => vars;
}
