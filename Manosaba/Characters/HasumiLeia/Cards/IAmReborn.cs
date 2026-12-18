using BaseLib.Utils;
using manosaba.Characters.HasumiLeia;
using Manosaba.Config;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;

namespace Manosaba.Characters.HasumiLeia.Cards;

[Pool(typeof(HasumiLeiaCardPool))]
public sealed class IAmReborn : PathCustomCardModel
{
    private static bool _sfxPlayedThisSession;
    private const string BgmEventPath = "event:/Manosaba/audio/bgm/i_am_reborn.mp3";

    private const int energyCost = 3;
    private const CardType type = CardType.Skill;
    private const CardRarity rarity = CardRarity.Rare;
    private const TargetType targetType = TargetType.Self;
    private const bool shouldShowInCardLibrary = true;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromKeyword(CardKeyword.Exhaust),
    ];

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];

    public IAmReborn()
        : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    public static void ResetSfxForNewRun()
    {
        _sfxPlayedThisSession = false;
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        _ = cardPlay;

        if (Owner?.Creature is not { } ownerCreature)
        {
            return;
        }

        ManosabaFxPlayMode sfxPlayMode = ManosabaConfig.IAmRebornEffectFrequency;
        if (sfxPlayMode != ManosabaFxPlayMode.Never &&
            (sfxPlayMode != ManosabaFxPlayMode.OncePerRun || !_sfxPlayedThisSession))
        {
            SfxCmd.Play(BgmEventPath, 0.8f);
            if (sfxPlayMode == ManosabaFxPlayMode.OncePerRun)
            {
                _sfxPlayedThisSession = true;
            }
        }

        List<CardModel> hand = PileType.Hand.GetPile(Owner).Cards
            .Where(card => card != this)
            .ToList();
        int exhausted = 0;
        foreach (CardModel card in hand)
        {
            await CardCmd.Exhaust(choiceContext, card);
            if (PileType.Exhaust.GetPile(Owner).Cards.Contains(card))
                exhausted++;
        }

        if (exhausted == 0 || Owner.Creature.CombatState is not { } combatState)
            return;

        CardModel[] options = Owner.Character!.CardPool
            .GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint)
            .Where(card => card.Rarity is CardRarity.Common or CardRarity.Uncommon
                && card.CanBeGeneratedInCombat
                && card.CanBeGeneratedByModifiers
                && card.CanonicalKeywords.Contains(ManosabaKeywords.SwordTechnique))
            .OrderBy(card => card.Id.Entry, StringComparer.Ordinal)
            .ToArray();

        for (int i = 0; i < exhausted && options.Length > 0; i++)
        {
            CardModel generated = combatState.CreateCard(Owner.RunState.Rng.CombatCardGeneration.NextItem(options)!, Owner);
            if (IsUpgraded)
                CardCmd.Upgrade(generated);
            generated.EnergyCost.SetThisTurnOrUntilPlayed(0);
            await CardPileCmd.AddGeneratedCardToCombat(generated, PileType.Hand, Owner);
        }
    }

    protected override void OnUpgrade()
    {
        EnergyCost.UpgradeBy(-1);
    }
}
