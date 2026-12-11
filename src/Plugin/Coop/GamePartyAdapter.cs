using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.InputGuard;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>The real game behind <see cref="IGameParty"/>. Main thread only.</summary>
    internal sealed class GamePartyAdapter : IGameParty
    {
        public bool TryReadParty(out PartySnapshot snap, out string error)
        {
            return GamePartyApi.TryReadParty(out snap, out error);
        }

        public bool TrySetSkillEquipped(uint heroId, string skillId, bool equipped, out string error)
        {
            // Plugin-issued changes must never be mistaken for the host's own input.
            using (NativeInputGuard.Trusted())
                return GamePartyApi.TrySetSkillEquipped(heroId, skillId, equipped, out error);
        }

        public bool TryEquipFromBag(uint heroId, string bagKey, int? slot, out string error)
        {
            using (NativeInputGuard.Trusted())
                return GamePartyApi.TryEquipFromBag(heroId, bagKey, slot, out error);
        }

        public bool TryUnequipToBag(uint heroId, string what, int slot, out string error)
        {
            using (NativeInputGuard.Trusted())
                return GamePartyApi.TryUnequipToBag(heroId, what, slot, out error);
        }
    }
}
