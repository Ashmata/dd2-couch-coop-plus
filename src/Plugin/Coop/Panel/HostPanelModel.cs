using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>Everything the host panel shows, gathered once per frame by CoopBridge.</summary>
    public sealed class HostPanelModel
    {
        /// <summary>Red Hook's own wording for mods. Do not reword.</summary>
        public const string Legal = "DD2 Couch Co-op+ is not an official Red Hook Studios product or product modification, and Red Hook Studios Inc. is not responsible in any way for changes or damages that may result from using the mod. Furthermore, \u201CDarkest Dungeon\u201D and the Darkest Dungeon logo are trademarks of Red Hook Studios Inc. All content in the game is Copyright Red Hook Studios Inc. All rights reserved.";

        /// <summary>The hub's picture; null while the server is not running.</summary>
        public PanelModel Hub;
        public string ServerStatus;
        /// <summary>The mod's version ("1.0.1"), from the plugin's one version constant; shown under About.</summary>
        public string Version;
        /// <summary>The open ready check (retreat, leave the Inn, ...); null = none.</summary>
        public Decisions.HostReadyCheck ReadyCheck;
        /// <summary>The full join address; null when there is none.</summary>
        public string Url;
        /// <summary>"Same Wi-Fi" is switched off in the settings file: no home link is shown, and the home network is refused.</summary>
        public bool HomeOff;
        public string UrlNote;
        public int UrlIndex, UrlCount;
        /// <summary>Short note beside the Invite heading: which network the address is on and "1 of 3".</summary>
        public string Aside;
        public Texture2D Qr;
        /// <summary>The text most recently put on the clipboard, for about two seconds; else null.</summary>
        public string CopiedText;
        /// <summary>A refusal or problem to show in red for a few seconds; else null.</summary>
        public string Flash;
        /// <summary>The "Remote play" section; null = remote play does not exist here.</summary>
        public RemotePanelModel Remote;
        /// <summary>The full join link for friends outside the home network; null unless remote play is on.</summary>
        public string RemoteUrl;
        /// <summary>Which link <see cref="Qr"/> was made from: true = an internet link, false = <see cref="Url"/>.</summary>
        public bool ShowRemoteQr;
        /// <summary>The exact link <see cref="Qr"/> holds; null = no code.</summary>
        public string QrText;
        /// <summary>Why there is no code to scan ("Link too long for a code. Click the link to copy it:"); null = the usual hint.</summary>
        public string QrNote;
        /// <summary>How each waiting device reached this PC (same ids as Hub.Pending); may be null.</summary>
        public List<PendingDetail> PendingDetails;
        /// <summary>"Only change my own heroes".</summary>
        public bool ManageGuardOn;
        /// <summary>Remote play is on (at least one way is connected): the footer and the banner carry a marker.</summary>
        public bool RemoteOn;
        /// <summary>"Clicks on this panel don't reach the game".</summary>
        public bool ShieldOn;
        /// <summary>The four places while heroes are being chosen (Id = place, from 0); else null.</summary>
        public List<PanelHero> Slots;
        /// <summary>"Guests can spend candles".</summary>
        public bool GuestsSpend, GuestsDrive;
        /// <summary>The screen share as the hub sees it (docs/screen-share.md); null = no hub.</summary>
        public ShareStatus Share;
        /// <summary>Watchers (admitted or waiting); null = no hub.</summary>
        public List<ViewerDetail> Viewers;
        /// <summary>The mod's own share window is open.</summary>
        public bool ShareWindowOpen;
        /// <summary>The game runs in exclusive full screen: a screen share may capture black (CoopHub.ShareHint).</summary>
        public bool ExclusiveFullScreen;
        /// <summary>The internet join link with &amp;w=1: the watch link for friends far away; null unless remote play is on.</summary>
        public string WatchUrl;
        /// <summary>The HOST CONTROLLER QR's link with its one-time code (HostFlow.HostLink); null = no live code. A secret: never logged or copied.</summary>
        public string HostQrLink;
        /// <summary>Which link the host code is made from (the remote play link first, else same Wi-Fi), or why there is none.</summary>
        public RoomPlan HostQrPlan;
        public HostQrState HostQrState;
        public long HostQrLeftMs;
        /// <summary>The host plays from a phone right now.</summary>
        public bool HostOnPhone;
        /// <summary>The shopping cart; null = no shop, or nobody to shop with. Shop: its lines, null while it is empty.</summary>
        public InnFeed.CartView Cart;
        public List<ShopLine> Shop;
        /// <summary>A vote on "Drop from bag" the host has not answered; else null.</summary>
        public DropFeed.View Drop;
        /// <summary>The update line (Coop/Update); null = no updater.</summary>
        public Update.UpdateView Update;
    }

    public sealed class ShopLine { public string Id, Text, Icon, Coin; public int N, Cost; }

    /// <summary>
    /// What the panel's controls do. Every one of these is called while drawing, so each must only queue work
    /// (CoopBridge runs the queue in Update).
    /// </summary>
    public sealed class HostPanelActions
    {
        public Action<string> Copy;
        public Action NextAddress;
        public Action<int> Accept, Refuse;
        /// <summary>The waiting device is the host's own phone.</summary>
        public Action<int> ClaimHost;
        /// <summary>The HOST CONTROLLER QR: make a new one-time code (the old one dies), close it, or switch which link it uses.</summary>
        public Action HostQrStart, HostQrEnd, HostQrSwap;
        public Action<int, bool> SetTakeover;
        /// <summary>Answer the ready check with this id.</summary>
        public Action<int> ReadyYes, ReadyNo;
        public Action<uint> CycleOwner;
        /// <summary>Hand a place on the hero selection screen to the next player.</summary>
        public Action<int> CycleSlot;
        public Action<bool> SetGuestsSpend, SetGuestsDrive;
        /// <summary>The shopping cart: vote to check out the cart with this stamp, start the vote over, take one piece out.</summary>
        public Action<int> CartVote;
        public Action CartWait;
        public Action<string> CartTake;
        /// <summary>"Drop from bag": vote for the list with this stamp, or start the vote over.</summary>
        public Action<int> DropVote;
        public Action DropWait;
        public Action<bool> SetGuard;
        public Action<bool> SetManageGuard;
        public Action<bool> SetShield;
        /// <summary>Which link the one code on screen is made from (the plain panel's swap, the guided panel's views).</summary>
        public Action<QrLink> ShowQr;
        /// <summary>Remote play: start (also "Try again"), stop (also "Cancel"), new link (also without remote play).</summary>
        public Action RemoteStart, RemoteStop, RemoteNewLink;
        /// <summary>Make a short code to type (docs/typed-code.md); a new one replaces the old.</summary>
        public Action RemoteTypedCode;
        /// <summary>The arrows of "Invite link from" (which way's link the invite shows): -1 or 1. Turns nothing on or off.</summary>
        public Action<int> RemoteStepShown;
        /// <summary>Start with the host's own forwarded port, and whatever is in the address field (may be empty).</summary>
        public Action<string> RemoteUseManual;
        /// <summary>The on/off switch of one way under "Remote Play: How It Connects" (Players &amp; Settings).</summary>
        public Action<Remote.RemoteRoute> RemoteToggleRoute;
        /// <summary>Keep the address field's text for the own-port way, without starting anything.</summary>
        public Action<string> RemoteSetAddress;
        /// <summary>Apply beside the address field: keep the address and, if the own-port way is on, start it again with it.</summary>
        public Action<string> RemoteApplyAddress;
        /// <summary>Remove a player: the seat is freed, its heroes go to the host, and the device may join again as a new player.</summary>
        public Action<int> Remove;
        /// <summary>Starts (or restarts) the screen share: the mod's own hidden share window, locked to the game window.</summary>
        public Action OpenShare;
        public Action StopShare;
        /// <summary>The share page's quality (CoopHub.ShareQualities).</summary>
        public Action<string> SetShareQuality;
        public Action<int> RemoveViewer;
        /// <summary>Queues any other piece of work (extra buttons of the Remote play section).</summary>
        public Action<Action> Run;
        /// <summary>The update line's links (Install, Cancel, Retry, Dismiss; Notes is the panel's own).</summary>
        public Action<Update.UpdateChoice> Update;
        public Action<bool> SetCheckUpdates;
        /// <summary>Opens the studio's Ko-fi page in the host's browser (About, Players &amp; Settings). Only on the host's own click.</summary>
        public Action OpenSupport;
    }
}
