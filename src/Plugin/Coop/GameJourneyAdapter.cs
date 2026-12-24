using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.InputGuard;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>The real game behind <see cref="IGameJourney"/>. Main thread only.</summary>
    internal sealed class GameJourneyAdapter : IGameJourney
    {
        public bool TryReadJourney(out JourneySnapshot snap, out string error) { return GameJourneyApi.TryReadJourney(out snap, out error); }
        public int ChangeTick { get { return GameJourneyApi.ChangeTick; } }
        public bool IsReplaying { get { return GameJourneyApi.IsReplaying; } }
        public bool SetHold(HoldKind kind, bool on, string reason) { return GameJourneyApi.SetHold(kind, on, reason); }

        public bool Highlight(string moment, string optionId, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.Highlight(moment, optionId, out error);
        }

        // Plugin-issued choices go through the game's own click handlers; they must never be taken for the host's click.
        public bool TryChooseFork(string optionId, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryChooseFork(optionId, out error);
        }

        public bool TryChooseNodeOption(string optionId, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryChooseNodeOption(optionId, out error);
        }

        public bool TrySelectRegion(int index, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TrySelectRegion(index, out error);
        }

        public bool TryOpenRegionSelect(out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryOpenRegionSelect(out error);
        }

        public bool TryRevealRelationships(out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryRevealRelationships(out error);
        }

        public bool TryAdvanceInn(out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryAdvanceInn(out error);
        }

        public bool TryEmbark(out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryEmbark(out error);
        }

        public bool TryChooseConfession(string id, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryChooseConfession(id, out error);
        }

        public bool TryConfirmConfession(out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryConfirmConfession(out error);
        }

        public bool TryConfirmDialog(bool yes, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryConfirmDialog(yes, out error);
        }

        public bool TryRetreat(out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryRetreat(out error);
        }

        public bool TryCloseBag(out string error)
        {
            using (NativeInputGuard.Trusted()) return GameJourneyApi.TryCloseBag(out error);
        }
    }
}
