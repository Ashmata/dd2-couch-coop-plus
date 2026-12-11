using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.InputGuard;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>The real game behind <see cref="IGameCombat"/>. Main thread only.</summary>
    internal sealed class GameCombatAdapter : IGameCombat
    {
        public bool TryReadSnapshot(out CombatSnapshot snap, out string error)
        {
            return GameCombatApi.TryReadSnapshot(out snap, out error);
        }

        public bool TryUseSkill(uint actor, string skill, uint target, out string error)
        {
            // Plugin-issued orders must pass the native input guard.
            using (NativeInputGuard.Trusted())
                return GameCombatApi.TryUseSkill(actor, skill, target, out error);
        }

        public bool TryPass(uint actor, out string error)
        {
            using (NativeInputGuard.Trusted())
                return GameCombatApi.TryPass(actor, out error);
        }
    }
}
