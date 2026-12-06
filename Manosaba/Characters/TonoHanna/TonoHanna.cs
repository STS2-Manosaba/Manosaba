using BaseLib.Abstracts;
using Godot;
using manosaba.Characters.TonoHanna.Relics;
using manosaba.Extensions;
using Manosaba.Characters.Common.Cards;
using Manosaba.Characters.TonoHanna.Cards;
using manosaba.Characters.TonoHanna.Helpers;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Characters;
using MegaCrit.Sts2.Core.Models;

namespace manosaba.Characters.TonoHanna
{
    public class TonoHanna : PlaceholderCharacterModel
    {
        public const string CharacterId = "tono_hanna";

        public static readonly Color Color = new("73BF00");
        public override Color MapDrawingColor => Color;
        public override Color NameColor => Color;
        public override CharacterGender Gender => CharacterGender.Feminine;
        public override int StartingHp => 66;
        public override int StartingGold => 49;

        public override IEnumerable<CardModel> StartingDeck => [
            ModelDb.Card<StrikeTonoHanna>(),
            ModelDb.Card<StrikeTonoHanna>(),
            ModelDb.Card<StrikeTonoHanna>(),
            ModelDb.Card<DefendTonoHanna>(),
            ModelDb.Card<DefendTonoHanna>(),
            ModelDb.Card<DefendTonoHanna>(),
            ModelDb.Card<ShyGlance>(),
            ModelDb.Card<Thrifty>(),
            ModelDb.Card<Suspicion>(),
            ModelDb.Card<TraumaTonoHanna>(),
        ];

        public override IReadOnlyList<RelicModel> StartingRelics => [ModelDb.Relic<FeatherFan>()];

        public override CardPoolModel CardPool => ModelDb.CardPool<TonoHannaCardPool>();
        public override RelicPoolModel RelicPool => ModelDb.RelicPool<TonoHannaRelicPool>();
        public override PotionPoolModel PotionPool => ModelDb.PotionPool<TonoHannaPotionPool>();

        public override string? CustomIconTexturePath => null;
        public override string? CustomIconOutlineTexturePath => null;
        public override string CustomCharacterSelectIconPath => (CharacterId + "_char_select.png").CharacterImgPath(CharacterId);
        public override string CustomMapMarkerPath => (CharacterId + "_map.png").CharacterImgPath(CharacterId);
        public override string CustomCharacterSelectBg => (CharacterId + "_bg.tscn").CharacterScenePath(CharacterId);
        public override string CustomVisualPath => (CharacterId + ".tscn").CharacterScenePath(CharacterId);
        public override string CustomIconPath => (CharacterId + "_icon.tscn").CharacterScenePath(CharacterId);
        public override string CustomArmPointingTexturePath => (CharacterId + "_arm_pointing.png").CharacterImgPath(CharacterId);
        public override string CustomRestSiteAnimPath => (CharacterId + "_rest_site.tscn").CharacterScenePath(CharacterId);
        public override string CustomMerchantAnimPath => (CharacterId + "_merchant.tscn").CharacterScenePath(CharacterId);
        public override string CustomArmRockTexturePath => (CharacterId + "_arm_rock.png").CharacterImgPath(CharacterId);
        public override string CustomArmPaperTexturePath => (CharacterId + "_arm_paper.png").CharacterImgPath(CharacterId);
        public override string CustomArmScissorsTexturePath => (CharacterId + "_arm_scissors.png").CharacterImgPath(CharacterId);
        public override string CustomEnergyCounterPath => (CharacterId + "_energy_counter.tscn").CharacterScenePath(CharacterId);

        public override string CharacterSelectSfx => ManosabaCharacterSfx.CharacterSelectEvent(CharacterId);

        public override string CustomAttackSfx => TonoHannaSfx.Instance.CharacterAttack ?? null!;
        public override string CustomCastSfx => TonoHannaSfx.Instance.CharacterCast ?? null!;
        public override string CustomDeathSfx => TonoHannaSfx.Instance.CharacterDeath ?? null!;

        public override string CharacterTransitionSfx => "event:/sfx/ui/wipe_ironclad";

        // Spine body (animations/tono_hanna/) states; same mapping as TachibanaSherry.
        public override CreatureAnimator? SetupCustomAnimationStates(MegaSprite controller)
        {
            AnimState idle = new("idle", true);
            AnimState hurt = new("hurt") { NextState = idle };
            AnimState attack = new("attack") { NextState = idle };
            AnimState cast = new("cast") { NextState = idle };
            AnimState die = new("die");

            CreatureAnimator animator = new(idle, controller);
            animator.AddAnyState("Idle", idle);
            animator.AddAnyState("Relaxed", idle);
            animator.AddAnyState("Dead", die);
            animator.AddAnyState("Hit", hurt);
            animator.AddAnyState("Attack", attack);
            animator.AddAnyState("Cast", cast);
            animator.AddAnyState("PowerUp", cast);
            return animator;
        }
    }
}
