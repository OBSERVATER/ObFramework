using Effect = ObFramework.Plugins.GAS.GameplayEffect.GameplayEffect;

namespace ObFramework.Plugins.GAS.GameplayAbility
{
    internal sealed class ApplyEffectBehavior : AAbilityBehaviour
    {
        private readonly Effect _effect;

        public ApplyEffectBehavior(Effect effect)
        {
            _effect = effect;
        }

        public override void OnActivate(ActiveAbility ability)
        {
            if (!ability.TryCommit())
            {
                ability.Cancel();
                return;
            }

            ability.Target.Effects.TryApply(_effect, ability.Owner, out _);
            ability.End();
        }
    }
}