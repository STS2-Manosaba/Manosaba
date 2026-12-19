using Manosaba.Compatibility;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Manosaba.Characters.JogasakiNoah.Powers
{
    public class LiquidManipulationPower : PathCustomPowerModel, IHpLostBeforeOstyModifier
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;

        public decimal ModifyHpLostBeforeOstyCompat(Creature target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource, bool isPreview)
        {
            if (base.Owner != target || base.Amount <= 0m || amount <= 0m)
            {
                return amount;
            }

            int absorbed = Math.Min(base.Amount, (int)Math.Ceiling(amount));
            if (absorbed <= 0m)
            {
                return amount;
            }

            // Consume only in the pass that applies the damage: previews and beta's VFX pass (1211+) must not consume stacks.
            if (isPreview || !DamageHitGate.IsLive(target))
            {
                return Math.Max(0m, amount - absorbed);
            }

            Flash();
            SetAmount(base.Amount - absorbed, silent: true);
            if (ShouldRemoveDueToAmount())
            {
                RemoveInternal();
            }

            return Math.Max(0m, amount - absorbed);
        }
    }
}
