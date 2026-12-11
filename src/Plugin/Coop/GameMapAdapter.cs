using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>The real game behind <see cref="IGameMap"/>. Main thread only.</summary>
    internal sealed class GameMapAdapter : IGameMap
    {
        public bool TryReadSignature(out int signature) { return GameMapApi.TryReadMapSignature(out signature); }
        public bool TryReadMap(out MapSnapshot map) { string error; return GameMapApi.TryReadMap(out map, out error); }
        public bool TryReadCoach(out CoachProgress coach) { return GameMapApi.TryReadCoachProgress(out coach); }
    }
}
