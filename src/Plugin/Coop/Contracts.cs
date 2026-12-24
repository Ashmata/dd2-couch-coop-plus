using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>The game, as far as the bridge needs it. No game types, so tests can script it.</summary>
    public interface IGameCombat
    {
        bool TryReadSnapshot(out CombatSnapshot snap, out string error);
        bool TryUseSkill(uint actor, string skill, uint target, out string error);
        bool TryPass(uint actor, out string error);
    }

    /// <summary>
    /// Character sheets and the shared bag, as far as the bridge needs them. No game types.
    /// Main thread only; nothing throws; <c>error</c> is a sentence fit to show a player. See docs/party-adapter.md.
    /// </summary>
    public interface IGameParty
    {
        bool TryReadParty(out PartySnapshot snap, out string error);
        bool TrySetSkillEquipped(uint heroId, string skillId, bool equipped, out string error);
        /// <param name="slot">0-based trinket slot, or null to let the game choose (always null for combat items).</param>
        bool TryEquipFromBag(uint heroId, string bagKey, int? slot, out string error);
        /// <param name="what">"trinket" or "combat".</param>
        bool TryUnequipToBag(uint heroId, string what, int slot, out string error);
    }

    /// <summary>Outgoing side of the controller connections. Must never block.</summary>
    public interface ICoopTransport
    {
        bool Send(int connId, string text);
        void Close(int connId, int code, string reason);
    }

    public sealed class PartyHero
    {
        public uint Id;
        public string Name;
        public string Cls;
        public bool Alive;
    }

    /// <summary>What the tracker remembers about one entry of the open hero decision.</summary>
    public sealed class SkillMeta
    {
        public string Name;
        /// <summary>"skill", "move" or "item".</summary>
        public string Kind;
    }

    // ---------- host panel read model (rebuilt only when something changed) ----------

    public sealed class PanelPending { public int Id; public string Name; public bool Watch; /* wants to watch, not to play (docs/screen-share.md) */ }

    public sealed class PanelSeat
    {
        public int Seat;
        public string Name;
        public bool Connected;
        public bool Takeover;
        public bool IsHost;
    }

    public sealed class PanelHero
    {
        public uint Id;
        public string Name;
        public string Cls;
        public int OwnerSeat;
        public string OwnerName;
        /// <summary>Read-only loadout summary ("5/5 skills · Sharpening Stone"); null when the sheet is not known.</summary>
        public string Detail;
    }

    public sealed class PanelModel
    {
        public List<PanelPending> Pending = new List<PanelPending>();
        public List<PanelSeat> Seats = new List<PanelSeat>();
        public List<PanelHero> Party = new List<PanelHero>();
        public bool InCombat;
        public bool GuardEnabled;
        public bool GuardBlocked;
        public string GuardReason;
        /// <summary>"Management: open" or "Management: closed (In a fight)"; null when the bridge has no party access.</summary>
        public string ManageLine;
        /// <summary>Whose turn and who may act.</summary>
        public string Status;
        /// <summary>One line for the Shared Screen while the panel is hidden; null = draw nothing.</summary>
        public string Banner;
        /// <summary>What of <see cref="Banner"/> is drawn: all of it in a fight, where the corner is empty. Elsewhere only what the host cannot see on a phone of their own (Hub/ViewsAndStatus.cs).</summary>
        public string Corner;
    }

    /// <summary>What a player says right now: a ping in the words of a speech bubble, and the hero who says it (0 = none on the field).</summary>
    public struct Speech
    {
        public int Seat;
        public uint Hero;
        public string Words;
    }

    /// <summary>One button of the host panel's "Remote play" section.</summary>
    public sealed class RemotePanelAction
    {
        public string Label;
        /// <summary>Drawn as the red main button.</summary>
        public bool Primary;
        /// <summary>Called on the main thread from the bridge's Update, never while drawing.</summary>
        public System.Action Run;
    }

    /// <summary>Which of its four faces the "Remote play" section shows.</summary>
    public enum RemotePanelState { Off, Working, On, Failed }

    /// <summary>One device that is connected from outside the home network, shown as "Remote play" in Who's Here.</summary>
    public sealed class RemotePanelDevice
    {
        public int Seat;
        public string Name;
        /// <summary>"internet (relay), 73.12.x.x"</summary>
        public string Where;
    }

    /// <summary>One connection way under "Remote Play: How It Connects": its name, its switch, its state and its words.</summary>
    public sealed class RemotePanelWay
    {
        /// <summary>"Auto Relay (Recommended)"; the plain line about it; the same in the usual technical words.</summary>
        public string Label, Hint, Tech;
        public bool On;
        /// <summary>"Connected", "Switched off", "On when you start remote play", "Starting: …", "Not connected: why".</summary>
        public string State;
        /// <summary>The state is a problem: shown in red.</summary>
        public bool Bad;
    }

    /// <summary>
    /// What the host panel's "Remote play" section shows. Plain data, made by <c>RemotePanelPresenter</c> from the
    /// remote library's status and the hub; the panel only draws it. <c>Available</c> false = the section stays
    /// closed and reads "Not available". Treat as read-only once handed to the panel.
    /// </summary>
    public sealed class RemotePanelModel
    {
        public bool Available;
        public RemotePanelState State;
        /// <summary>Short state shown beside the heading: "Off", "Starting", "On", "Not connected".</summary>
        public string Summary;
        /// <summary>Explanatory lines, top to bottom. While working: the current step.</summary>
        public List<string> Lines = new List<string>();
        /// <summary>On: "Reachable from the internet".</summary>
        public string Headline;
        /// <summary>On: how, in plain words ("Auto Relay", "Direct connection through your router").</summary>
        public string MethodText;
        /// <summary>On: the join link for friends outside the home network; shown in a box with its own Copy button. Null = none.</summary>
        public string Link;
        /// <summary>A problem to show in red (why it failed); null = none.</summary>
        public string Alert;
        /// <summary>Typed codes (docs/typed-code.md): the line about the code, and the button's words; null = not offered.</summary>
        public string TypedCode, TypedCodeButton;
        /// <summary>Off: the name of the relay the game would call, so the host knows before saying yes; null = not through the relay.</summary>
        public string RelayHost;
        /// <summary>On: the remote library's warnings, word for word.</summary>
        public List<string> Warnings = new List<string>();
        /// <summary>On, but the game has lost its line to the relay: the link opens nothing until it is back.</summary>
        public bool LinkDown;
        public List<RemotePanelDevice> Devices = new List<RemotePanelDevice>();
        /// <summary>Auto Relay: the one way "Remote Play: How It Connects" shows by default.</summary>
        public RemotePanelWay Relay;
        /// <summary>The two direct ways, under the "Advanced" fold: through the router (UPnP or NAT-PMP), the host's own port forward.</summary>
        public RemotePanelWay Router, OwnPort;
        /// <summary>
        /// One line per direct way that is switched on ("Direct through your router (Connected)"), shown outside the
        /// closed fold so nothing that is on is hidden. Empty = both are off.
        /// </summary>
        public List<string> DirectOn = new List<string>();
        /// <summary>"Invite link from": the way whose link the invite and the QR codes use, in words, and where it is in the row of ways.</summary>
        public string ShownLabel;
        public int ShownIndex, ShownCount;
        /// <summary>Show the "Invite link from" chooser: a direct way is switched on, or the link shown is not Auto Relay's.</summary>
        public bool ShownChoice;
        /// <summary>On, but the way whose link is shown is not: why there is no link, instead of quietly showing another way's.</summary>
        public string ShownNote;
        /// <summary>"Router Steps": the port-forwarding steps with this PC's address and port filled in.</summary>
        public string InstructionsTitle;
        public List<string> InstructionSteps = new List<string>();
        /// <summary>Extra buttons under the section (none today). Run is called from the bridge's Update.</summary>
        public List<RemotePanelAction> Actions = new List<RemotePanelAction>();
    }
}
