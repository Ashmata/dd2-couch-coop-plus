using Dd2CouchCoopPlus.Plugin.Adapter.Journey;

namespace Dd2CouchCoopPlus.Plugin.Coop.Decisions
{
    /// <summary>
    /// The journey side of the game (forks, encounters, the Inn, setting out, yes/no prompts, retreat) as far as
    /// group decisions need it. No game types, so tests and the harness can script it. Main thread only; nothing
    /// throws; every <c>error</c> is a sentence fit to show a player. The real one is <c>GameJourneyAdapter</c>
    /// over <c>GameJourneyApi</c> (docs/journey-adapter.md).
    /// </summary>
    public interface IGameJourney
    {
        bool TryReadJourney(out JourneySnapshot snap, out string error);
        /// <summary>Goes up whenever the game raised an event that may have changed the picture: read again at once.</summary>
        int ChangeTick { get; }
        /// <summary>True while one of the Try... calls below is inside the game's own click handler.</summary>
        bool IsReplaying { get; }
        /// <summary>Keeps the coach from driving on. Lasts about 2.5 s; call again every second while it is wanted.</summary>
        bool SetHold(HoldKind kind, bool on, string reason);

        /// <summary>Shows one option on the Shared Screen as resting the mouse on it does; chooses nothing. Moment is a MomentKinds value; null option = clear.</summary>
        bool Highlight(string moment, string optionId, out string error);

        bool TryChooseFork(string optionId, out string error);
        bool TryChooseNodeOption(string optionId, out string error);
        bool TrySelectRegion(int index, out string error);
        /// <summary>Opens the region screen at the Inn (what the greyed Embark button does).</summary>
        bool TryOpenRegionSelect(out string error);
        /// <summary>On the screen after the Inn: reveals every new relationship, as its "reveal all" button does.</summary>
        bool TryRevealRelationships(out string error);
        /// <summary>Presses Embark at the Inn; the game then asks "leave?" in a dialog.</summary>
        bool TryAdvanceInn(out string error);
        /// <summary>Sets out from the Embark screen at the start of a run.</summary>
        bool TryEmbark(out string error);
        bool TryChooseConfession(string id, out string error);
        bool TryConfirmConfession(out string error);
        bool TryConfirmDialog(bool yes, out string error);
        bool TryRetreat(out string error);
        /// <summary>On the road: closes the bag window the game opened because the bag was too full to drive.</summary>
        bool TryCloseBag(out string error);
    }
}
