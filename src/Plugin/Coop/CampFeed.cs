using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    public sealed class PickHero { public uint Id; public string DataId, Name, ClassName; }
    public sealed class PickPath { public string Id, Name; public List<string> Lines = new List<string>(); public bool Active, Locked; }

    public sealed class PickSnapshot
    {
        /// <summary>Hero in each place, 0 = empty.</summary>
        public List<uint> Slots = new List<uint>();
        public List<PickHero> Heroes = new List<PickHero>();
        public bool Confirmed;
    }

    public sealed class AltarEntry
    {
        public string Id, Name, Next, Why;
        /// <summary>Hero data id for the picture; may be null.</summary>
        public string Hero;
        /// <summary>Interface picture ("ui/..."), used when there is no hero; may be null.</summary>
        public string Pic;
        public int Have, Total, Cost;
        /// <summary>Tracks only: candles put in, candles for the whole track, and what each milestone needs in total.</summary>
        public int Spent, Goal;
        public List<int> Marks = new List<int>();
        /// <summary>CanBuy: the next unlock at its full price. CanGive: single candles towards it.</summary>
        public bool CanBuy, CanGive;
    }

    public sealed class AltarArea
    {
        public string Id, Name, Why, Pic;
        public bool Locked, HostOnly;
        public List<AltarEntry> Entries = new List<AltarEntry>();
    }

    public sealed class AltarSnapshot
    {
        public int Candles;
        /// <summary>Embark went through; the game is on its way out.</summary>
        public bool Leaving;
        public List<AltarArea> Areas = new List<AltarArea>();
    }

    /// <summary>The screens before a run. Main thread only; nothing throws. The real one is GameCampApi.</summary>
    public interface IGameCamp
    {
        /// <summary>"heroSelect", "altar" or null. Called often, so it must be cheap.</summary>
        string Screen();
        bool TryReadHeroes(out PickSnapshot snap);
        bool TryReadHero(uint id, out HeroSheet sheet, out List<PickPath> paths);
        bool TryPlace(int slot, uint hero, out string error);
        bool TryShowHero(uint hero, out string error);
        /// <summary>Presses the game's own Embark button on hero selection or at the Altar. The game may ask a question first.</summary>
        bool TryEmbark(out string error);
        /// <summary>Continues past a reward card at the Altar, as a click on it would. True while one is still showing.</summary>
        bool CloseReward();
        bool TrySetPath(uint hero, string path, out string error);
        bool TrySetSkill(uint hero, string skill, bool on, out string error);
        bool TryReadAltar(out AltarSnapshot snap);
        /// <summary>Spends <paramref name="give"/> candles (less than the price only on tracks). Refused unless the price is still <paramref name="cost"/>.</summary>
        bool TryBuy(string id, int cost, int give, out string got, out string error);
        bool TryShowArea(string id, out string error);
    }

    /// <summary>
    /// Hero selection and the Altar of Hope for the phones: one "camp" message, sent when it changes. Keeps who plays
    /// which of the four places and hands the heroes over as they are placed. Game-free.
    /// </summary>
    public sealed class CampFeed
    {
        public const int PollMs = 400, AltarPollMs = 1000, RewardPollMs = 200, RewardWaitMs = 10000;
        private readonly IGameCamp _game;
        private readonly Session _session;
        private readonly Action<string> _log;
        private readonly int[] _seats = { 1, 1, 1, 1 };
        private readonly HashSet<string> _done = new HashSet<string>();
        private PickSnapshot _pick;
        private AltarSnapshot _altar;
        private string _screen;
        private long _next;
        private sealed class Reader { public uint Hero; public HeroSheet Sheet; public string Sent; }
        private readonly Dictionary<int, Reader> _readers = new Dictionary<int, Reader>(); // by seat: the hero each player is reading about
        private int _readersAt = -1;  // picture count when they were last brought up to date
        private CombatSnapshot _feed;
        private string _feedKey;
        private readonly HashSet<int> _ready = new HashSet<int>();
        private string _readyFor; // the party the players said yes to
        private long _now, _goBy, _goNext; // _goBy: everyone is ready and a reward card is closing first; 0 = not waiting
        private int _goSeat; // who pressed last
        /// <summary>How a refusal ends when only the Shared Screen has to catch up (a reward card closing, an area opening): the purchase is kept and made as soon as it can be.</summary>
        public const string Soon = "Hold again in a moment";
        public const string Queued = "Unlocking as soon as the Shared Screen is ready";
        public const int LaterMax = 8;
        private sealed class Later { public int Seat, Cost, Give; public string Entry; public long Until; }
        private readonly List<Later> _later = new List<Later>(); // purchases waiting for the Shared Screen, oldest first
        private readonly List<KeyValuePair<int, string>> _lateNotes = new List<KeyValuePair<int, string>>();
        private long _laterNext;
        /// <summary>Whose click on the PC it was (a guest can use the PC's mouse from a phone). Null = the host's.</summary>
        public Func<int> Clicker;
        private bool _placed; // someone chose who plays what during this selection

        public string Json { get; private set; }
        public int Rev { get; private set; }
        /// <summary>Host option: guests may buy at the Altar.</summary>
        public bool GuestsMaySpend = true;

        public CampFeed(IGameCamp game, Session session, Action<string> log) { _game = game; _session = session; _log = log ?? (s => { }); }

        /// <summary>What an Altar pointer ("offer:track:leper") stands for; for the Shared Screen.</summary>
        public bool Describe(string pointer, out string name, out string detail, out string icon)
        {
            name = detail = icon = null;
            if (_altar == null || pointer == null) return false;
            string id = pointer.Substring(pointer.IndexOf(':') + 1);
            foreach (AltarArea a in _altar.Areas)
                foreach (AltarEntry e in a.Entries)
                    if (e.Id == id)
                    {
                        name = TextClean.Plain(e.Name);
                        detail = e.Have >= e.Total ? "complete" : e.Cost + (e.Cost == 1 ? " candle" : " candles");
                        icon = e.Hero != null ? IconStore.Key(IconStore.Hero, e.Hero) : e.Pic != null ? IconStore.Key("ui", e.Pic) : null;
                        return true;
                    }
            return false;
        }

        /// <summary>The places for the host panel while heroes are being chosen; else null.</summary>
        public List<PanelHero> PanelSlots()
        {
            if (_screen != "heroSelect" || _pick == null || _pick.Confirmed) return null;
            var list = new List<PanelHero>();
            for (int i = 0; i < _pick.Slots.Count && i < 4; i++)
            {
                PickHero h = Hero(_pick.Slots[i]);
                int seat = SeatOf(i);
                list.Add(new PanelHero { Id = (uint)i, Name = "Place " + (i + 1), Cls = h == null ? "Empty" : TextClean.Plain(h.ClassName), OwnerSeat = seat, OwnerName = _session.NameOf(seat) });
            }
            return list;
        }

        // ---------------------------------------------------------------- ready to embark

        private bool Full { get { return _screen == "heroSelect" && _pick != null && !_pick.Confirmed && _pick.Slots.Count >= 4 && !_pick.Slots.Contains(0u); } }

        /// <summary>The players can say they are ready: four heroes are placed, or the Altar is open.</summary>
        private bool Asking { get { return Full || _screen == "altar" && _altar != null && !_altar.Leaving; } }

        /// <summary>Everyone at the table, away or not, except a guest the host plays for: the same rule as a vote (2026-12-23).</summary>
        private bool Counts(int seat) { return _session.SeatExists(seat) && (seat == Session.HostSeat || !_session.IsTakenOver(seat)); }

        private List<int> NotReady()
        {
            var list = new List<int>();
            for (int i = 1; i <= Session.MaxSeats; i++) if (!_ready.Contains(i) && Counts(i)) list.Add(i);
            return list;
        }

        private int ReadyCount { get { int n = 0; foreach (int seat in _ready) if (Counts(seat)) n++; return n; } }

        /// <summary>Ready is a yes to this party: another hero or another player in a place asks everyone again.</summary>
        private void CheckParty()
        {
            string party = "";
            if (_pick != null) for (int i = 0; i < _pick.Slots.Count && i < 4; i++) party += _pick.Slots[i] + ":" + SeatOf(i) + " ";
            if (party == _readyFor) return;
            _readyFor = party;
            if (_ready.Count == 0) return;
            _ready.Clear();
            _session.AddNotice("The party changed: press Ready again");
        }

        private readonly List<int> _heldBy = new List<int>(); // who was waited for at the last look (GoIfLetGo)

        /// <summary>The host let go of the last one missing (Play for Them, Remove): the others are ready, so it goes on, as a vote settles then.</summary>
        private void GoIfLetGo()
        {
            _ready.RemoveWhere(seat => !_session.SeatExists(seat)); // the next player to get that seat starts clean
            bool letGo = _heldBy.Exists(i => !_session.SeatExists(i) || _session.IsTakenOver(i));
            _heldBy.Clear();
            if (letGo && _screen == "heroSelect") { Own(); CheckParty(); } // their places went to someone else: another party, so everyone is asked again
            if (_goBy != 0 || !Asking || _ready.Count == 0) return;
            _heldBy.AddRange(NotReady());
            if (!letGo || _heldBy.Count > 0) return;
            string problem = Ready(Session.HostSeat, true); // nobody is missing, so the host is ready already
            if (problem != null) _session.AddNotice(problem);
            _next = 0;
        }

        /// <summary>Guests who are away and hold up the others now. Empty while nobody is ready.</summary>
        private List<int> Away() { return !Asking || _ready.Count == 0 ? new List<int>() : NotReady().FindAll(i => i != Session.HostSeat && _session.StateOf(i) != SeatState.Connected); }

        /// <summary>"The party waits for Quinn, who is away. ..." for F8 and the Shared Screen, or null.</summary>
        public string AwayLine(bool corner)
        {
            List<int> away = Away();
            // Their empty places hold up the others too: only they or the host can fill those.
            if (_screen == "heroSelect" && _pick != null && !_pick.Confirmed)
                for (int i = 0; i < _pick.Slots.Count && i < 4; i++)
                {
                    int seat = SeatOf(i);
                    if (_pick.Slots[i] == 0u && seat != Session.HostSeat && !away.Contains(seat) && !_session.IsTakenOver(seat) && _session.StateOf(seat) != SeatState.Connected) away.Add(seat);
                }
            return Decisions.DecisionDirector.HeldLine("The party waits for ", away.ConvertAll(i => _session.NameOf(i)), corner);
        }

        /// <summary>Only a press can set out (or the host letting go of the last one missing), never someone's phone dropping off.</summary>
        private string Ready(int seat, bool on, bool onPc = false)
        {
            if (_screen == "heroSelect") { PickSnapshot p; if (_game.TryReadHeroes(out p)) { _pick = p; Own(); } }
            if (_screen != "altar") CheckParty();
            if (!Asking) return _screen == "altar" ? "The party is already setting out" : "Fill all four places first";
            if (!on) { if (_ready.Remove(seat)) _session.AddNotice(_session.NameOf(seat) + " is not ready yet"); return null; }
            bool first = _ready.Add(seat);
            if (NotReady().Count > 0) { if (first) _session.AddNotice(_session.NameOf(seat) + " is ready to embark"); return null; }
            // Players on phones cannot click the card away, so Embark does it. On the PC the game handles its own button.
            if (_screen == "altar" && !onPc && _game.CloseReward())
            {
                if (_goBy == 0) { _goBy = _now + RewardWaitMs; _log("altar: everyone is ready, closing the reward card first"); }
                _goSeat = seat;
                return null;
            }
            return Go(seat);
        }

        /// <summary>The reward card is closing: set out as soon as it is gone, unless someone is no longer ready.</summary>
        private void GoAfterReward()
        {
            if (_goBy == 0) return;
            if (!Asking || NotReady().Count > 0) { _goBy = 0; return; }
            if (_now < _goNext) return;
            _goNext = _now + RewardPollMs;
            if (_game.CloseReward() && _now < _goBy) return;
            string problem = Go(_goSeat);
            if (problem != null) _session.AddNotice(problem);
            _next = 0;
        }

        private string Go(int seat)
        {
            _goBy = 0;
            _log(_screen + ": everyone is ready, embarking");
            string error;
            if (!_game.TryEmbark(out error))
            {
                _log(_screen + ": not embarking: " + error);
                _ready.Remove(seat); // the others stay ready: one more press tries again
                return error ?? "The game did not set out. Press Embark on the PC";
            }
            _ready.Clear();
            _session.AddNotice("Everyone is ready");
            return null;
        }

        /// <summary>Embark was pressed on the PC: that is the presser's Ready. True = let the game carry on by itself.</summary>
        public bool EmbarkPressed()
        {
            int seat = Clicker == null ? Session.HostSeat : Clicker();
            _ready.Add(seat);
            bool alone = NotReady().Count == 0;
            _ready.Remove(seat);
            if (!_session.AnyGuestCounted || _screen != "heroSelect" && !Asking) return true;
            string problem = Ready(seat, true, true);
            _next = 0;
            return alone && problem != null; // on any doubt the host gets on with it
        }

        /// <summary>"1 of 3 Ready to Embark" and who is missing, for the Shared Screen. Null when there is nobody to wait for.</summary>
        private string Count
        {
            get
            {
                if (!Asking || !_session.AnyGuestCounted) return null;
                int ready = ReadyCount;
                var names = new List<string>();
                foreach (int i in NotReady()) names.Add(_session.NameOf(i) + (i != Session.HostSeat && _session.StateOf(i) != SeatState.Connected ? " (away)" : ""));
                return ready + " of " + (ready + names.Count) + " Ready to Embark" + (ready == 0 || names.Count == 0 ? "" : ". Waiting for " + string.Join(", ", names.ToArray()));
            }
        }

        /// <summary>The count on hero selection: the banner at the top.</summary>
        public string Waiting { get { return _screen == "heroSelect" ? Count : null; } }

        /// <summary>The count at the Altar: drawn at the game's own Embark button, clear of its title.</summary>
        public string AltarWaiting { get { return _screen == "altar" ? Count : null; } }

        public bool ChoosingHeroes { get { return _screen == "heroSelect"; } }

        public void CycleSlot(int slot)
        {
            if (slot < 0 || slot > 3) return;
            int now = SeatOf(slot);
            for (int i = 1; i <= Session.MaxSeats; i++)
            {
                int s = (now - 1 + i) % Session.MaxSeats + 1;
                if (_session.SeatExists(s)) { Give(slot, s); return; }
            }
        }

        private int SeatOf(int slot) { return _session.SeatExists(_seats[slot]) ? _seats[slot] : Session.HostSeat; }

        private void Give(int slot, int seat)
        {
            _seats[slot] = seat;
            _placed = true;
            _next = 0;
            Own();
        }

        private PickHero Hero(uint id) { return id == 0 || _pick == null ? null : _pick.Heroes.Find(h => h.Id == id); }

        /// <summary>The hero in a place belongs to whoever plays that place. Heroes keep their ids when the run starts.</summary>
        private void Own()
        {
            if (_pick == null || !_placed) return;
            for (int i = 0; i < _pick.Slots.Count && i < 4; i++)
                if (_pick.Slots[i] != 0 && _session.OwnerOf(_pick.Slots[i]) != SeatOf(i)) _session.AssignHero(Session.HostSeat, _pick.Slots[i], SeatOf(i));
        }

        public void Update(long now, IIconIndex icons)
        {
            string screen = _game.Screen();
            _now = now;
            if (screen != _screen)
            {
                _goBy = 0;
                _later.Clear();
                _screen = screen;
                _readers.Clear();
                _next = 0;
                _pick = null;
                _altar = null;
                _ready.Clear();
                _readyFor = null;
                if (screen == "heroSelect") Spread();
            }
            GoIfLetGo();
            GoAfterReward();
            BuyLater();
            if (now < _next) return;
            _next = now + (screen == "altar" ? AltarPollMs : PollMs);
            if (screen == "heroSelect") { PickSnapshot p; if (_game.TryReadHeroes(out p)) { _pick = p; Own(); CheckParty(); } }
            else if (screen == "altar") { AltarSnapshot a; if (_game.TryReadAltar(out a)) _altar = a; }
            string json = Build(icons);
            if (json == Json) return;
            Json = json;
            Rev++;
        }

        /// <summary>A new selection starts with the places shared out evenly: 2 players get 2 each, 3 get 2, 1 and 1. A player who is away gets theirs too.</summary>
        private void Spread()
        {
            var seats = new List<int>();
            for (int s = 1; s <= Session.MaxSeats; s++) if (_session.SeatExists(s)) seats.Add(s);
            _placed = seats.Count > 1;
            if (seats.Count == 0) seats.Add(Session.HostSeat);
            for (int i = 0; i < 4; i++) _seats[i] = seats[i * seats.Count / 4 < seats.Count ? (seats.Count >= 4 ? i : i * seats.Count / 4) : 0];
        }

        private static void Icon(JsonOut j, IIconIndex icons, string kind, string id)
        {
            string key = icons == null ? null : IconStore.Key(kind, id);
            if (key != null && icons.Has(key)) j.Str("icon", IconStore.Url(key));
        }

        private string Build(IIconIndex icons)
        {
            var j = new JsonOut();
            j.Obj().Str("type", "camp").Str("screen", _screen == "heroSelect" && _pick != null ? _screen : _screen == "altar" && _altar != null ? _screen : "");
            if (_screen == "heroSelect" && _pick != null || _screen == "altar" && _altar != null)
            {
                j.Key("ready").Arr();
                foreach (int seat in _ready) j.Val(seat);
                j.EndArr().Key("wait").Arr();
                foreach (int seat in NotReady()) j.Val(seat);
                j.EndArr().Num("in", ReadyCount);
            }
            if (_screen == "heroSelect" && _pick != null)
            {
                j.Bool("set", _pick.Confirmed).Bool("full", Full).Key("slots").Arr();
                for (int i = 0; i < _pick.Slots.Count && i < 4; i++) j.Obj().Num("hero", _pick.Slots[i]).Num("seat", SeatOf(i)).EndObj();
                j.EndArr().Key("heroes").Arr();
                foreach (PickHero h in _pick.Heroes)
                {
                    j.Obj().Num("id", h.Id).Str("name", TextClean.Plain(h.Name)).Str("cls", TextClean.Plain(h.ClassName));
                    Icon(j, icons, IconStore.Hero, h.DataId);
                    j.EndObj();
                }
                j.EndArr();
            }
            else if (_screen == "altar" && _altar != null)
            {
                j.Bool("set", _altar.Leaving).Num("candles", _altar.Candles).Bool("guests", GuestsMaySpend).Key("areas").Arr();
                foreach (AltarArea a in _altar.Areas)
                {
                    j.Obj().Str("id", a.Id).Str("name", TextClean.Plain(a.Name)).Bool("locked", a.Locked).Bool("hostOnly", a.HostOnly).Str("why", TextClean.Plain(a.Why));
                    if (a.Pic != null) Icon(j, icons, "ui", a.Pic);
                    j.Key("entries").Arr();
                    foreach (AltarEntry e in a.Entries)
                    {
                        j.Obj().Str("id", e.Id).Str("name", TextClean.Plain(e.Name)).Str("next", TextClean.Capped(e.Next, 200)).Str("why", TextClean.Plain(e.Why))
                         .Num("have", e.Have).Num("total", e.Total).Num("cost", e.Cost).Bool("can", e.CanBuy);
                        if (e.Marks.Count > 0)
                        {
                            j.Bool("give", e.CanGive).Num("spent", e.Spent).Num("goal", e.Goal).Key("marks").Arr();
                            foreach (int mark in e.Marks) j.Val(mark);
                            j.EndArr();
                        }
                        if (e.Hero != null) Icon(j, icons, IconStore.Hero, e.Hero);
                        else if (e.Pic != null) Icon(j, icons, "ui", e.Pic);
                        j.EndObj();
                    }
                    j.EndArr().EndObj();
                }
                j.EndArr();
            }
            return j.EndObj().ToString();
        }

        /// <summary>Dressed up as a fight because the icon harvester only takes fight pictures; null when nothing is missing.</summary>
        public CombatSnapshot IconFeed(IIconIndex icons)
        {
            if (_screen == "altar" && _altar != null)
            {
                var want = new List<string>();
                foreach (AltarArea a in _altar.Areas) foreach (AltarEntry e in a.Entries) if (e.Hero != null && Missing(icons, IconStore.Hero, e.Hero)) want.Add(e.Hero);
                if (want.Count == 0) return null;
                string faceKey = "altar " + want.Count;
                if (faceKey == _feedKey) return _feed;
                _feedKey = faceKey;
                _feed = new CombatSnapshot { InCombat = true, BattleState = "ICON_FEED" };
                for (int i = 0; i < want.Count; i++) _feed.Actors.Add(new ActorSnapshot { Id = 4000000000u + (uint)i, DataId = want[i], Name = want[i], ClassName = want[i], Team = 0, Alive = true, InParty = true, Controller = "INPUT" });
                return _feed;
            }
            if (_screen != "heroSelect" || _pick == null) return null;
            bool faces = false, skills = false;
            foreach (PickHero h in _pick.Heroes) faces |= Missing(icons, IconStore.Hero, h.DataId);
            HeroSheet seen = null; // a hero someone is reading about whose skill pictures are not all here
            foreach (Reader r in _readers.Values)
                if (!skills) { seen = r.Sheet; foreach (SheetSkill k in seen.Skills) skills |= Missing(icons, IconStore.Skill, k.Id); }
            if (!faces && !skills) return null;
            string key = _pick.Heroes.Count + "|" + (seen == null ? 0u : seen.Id);
            if (key == _feedKey) return _feed;
            _feedKey = key;
            uint first = seen != null ? seen.Id : _pick.Heroes.Count > 0 ? _pick.Heroes[0].Id : 0u;
            _feed = new CombatSnapshot { InCombat = true, IsSelectState = true, CurrentActorIsPlayerControlled = true, CurrentActorId = first, BattleState = "ICON_FEED" };
            foreach (PickHero h in _pick.Heroes)
                _feed.Actors.Add(new ActorSnapshot { Id = h.Id, DataId = h.DataId, Name = h.Name, ClassName = h.ClassName, Team = 0, Alive = true, InParty = true, Controller = "INPUT" });
            if (seen != null) foreach (SheetSkill k in seen.Skills) _feed.Skills.Add(new SkillSnapshot { SkillId = k.Id, DisplayName = k.Name });
            return _feed;
        }

        private static bool Missing(IIconIndex icons, string kind, string id) { string key = IconStore.Key(kind, id); return key != null && !icons.Has(key); }

        private static string Get(Dictionary<string, string> m, string key) { string v; return m.TryGetValue(key, out v) && v != null && v.Length <= 128 ? v : ""; }

        /// <summary>One request from a seated player. Returns the answer, or null when there is none.</summary>
        public string Handle(int seat, Dictionary<string, string> m, IIconIndex icons)
        {
            string verb = Get(m, "verb"), error = null, got = null, id = Get(m, "id");
            uint hero;
            int n;
            uint.TryParse(Get(m, "hero"), out hero);
            if (!int.TryParse(Get(m, "slot"), out n)) n = -1;
            // The page resends when the connection dropped: never spend twice for one press.
            if (verb == "buy" && (id.Length == 0 || !_done.Add(seat + "|" + id))) return null;
            int at = _pick == null || hero == 0 ? -1 : _pick.Slots.IndexOf(hero);
            bool mine = at >= 0 && at < 4 && (SeatOf(at) == seat || seat == Session.HostSeat);
            switch (verb)
            {
                case "info": return Info(seat, hero, icons);
                case "show": _game.TryShowHero(hero, out error); break;
                case "seat":
                    // Anyone may take a place the host holds, or give their own back; the host may take any.
                    if (_screen != "heroSelect" || n < 0 || n > 3) error = "Heroes are not being chosen right now";
                    else if (SeatOf(n) == seat) Give(n, Session.HostSeat);
                    else if (SeatOf(n) == Session.HostSeat || seat == Session.HostSeat) Give(n, seat);
                    else error = _session.NameOf(SeatOf(n)) + " plays that place";
                    break;
                case "place":
                    if (_screen != "heroSelect" || n < 0 || n > 3) error = "Heroes are not being chosen right now";
                    else if (SeatOf(n) != seat && seat != Session.HostSeat) error = _session.NameOf(SeatOf(n)) + " plays that place";
                    else if (at >= 0 && !mine) error = _session.NameOf(SeatOf(at)) + " plays that hero";
                    else _game.TryPlace(n, hero, out error);
                    break;
                case "ready": error = Ready(seat, Get(m, "on") == "true"); break;
                case "path":
                    if (!mine) error = "Put the hero in one of your places first";
                    else _game.TrySetPath(hero, Get(m, "path"), out error);
                    break;
                case "skill":
                    if (!mine) error = "Put the hero in one of your places first";
                    else _game.TrySetSkill(hero, Get(m, "skill"), Get(m, "on") == "true", out error);
                    break;
                case "area": _game.TryShowArea(Get(m, "area"), out error); break;
                case "buy":
                    int cost, give = 0;
                    string part = Get(m, "give"); // single candles towards a track; nothing = the whole price
                    if (!GuestsMaySpend && seat != Session.HostSeat) error = "The host has turned off spending for guests";
                    else if (!int.TryParse(Get(m, "cost"), out cost) || cost <= 0 || part.Length > 0 && (!int.TryParse(part, out give) || give < 1 || give > cost)) error = "Malformed request.";
                    else
                    {
                        if (part.Length == 0) give = cost;
                        // Behind a purchase that is already waiting, or the Shared Screen has to catch up first: keep it and
                        // make it by itself (BuyLater), so unlocking one thing after another needs no second hold.
                        bool wait = _later.Count > 0;
                        if (!wait && !_game.TryBuy(Get(m, "entry"), cost, give, out got, out error)) wait = IsSoon(error);
                        else if (!wait) got = Bought(seat, cost, give, got);
                        if (wait && _later.Count >= LaterMax) error = "Too many purchases are waiting. Try again in a moment";
                        else if (wait)
                        {
                            long from = _later.Count > 0 ? _later[_later.Count - 1].Until : _now;
                            _later.Add(new Later { Seat = seat, Entry = Get(m, "entry"), Cost = cost, Give = give, Until = from + RewardWaitMs });
                            error = null; got = Queued;
                        }
                    }
                    break;
                default: return null;
            }
            _next = 0;
            if (verb == "show" || verb == "area" && error == null) return null;
            string text = error ?? (got ?? "");
            string info = error == null && (verb == "path" || verb == "skill") ? Info(seat, hero, icons) : null;
            return info ?? new JsonOut().Obj().Str("type", "campnote").Bool("ok", error == null).Str("text", text).EndObj().ToString();
        }

        private static bool IsSoon(string error) { return error != null && error.EndsWith(Soon, StringComparison.Ordinal); }

        private string Bought(int seat, int cost, int give, string got)
        {
            if (_log != null) _log("altar: seat " + seat + " spent " + give);
            return give < cost ? give + (give == 1 ? " candle put in" : " candles put in") : "Unlocked: " + TextClean.Plain(got, "an upgrade");
        }

        /// <summary>The oldest waiting purchase, tried again until the Shared Screen lets it through or its time is up; its player is told how it went (LateNotes).</summary>
        private void BuyLater()
        {
            if (_later.Count == 0 || _now < _laterNext) return;
            _laterNext = _now + RewardPollMs;
            Later l = _later[0];
            string got, error;
            bool ok = _session.SeatExists(l.Seat) && (GuestsMaySpend || l.Seat == Session.HostSeat);
            if (!ok) { _later.RemoveAt(0); return; }
            ok = _game.TryBuy(l.Entry, l.Cost, l.Give, out got, out error);
            if (!ok && IsSoon(error) && _now < l.Until) return;
            _later.RemoveAt(0);
            string text = ok ? Bought(l.Seat, l.Cost, l.Give, got) : error ?? "The game did not accept it";
            _lateNotes.Add(new KeyValuePair<int, string>(l.Seat, new JsonOut().Obj().Str("type", "campnote").Bool("ok", ok).Str("text", text).EndObj().ToString()));
            _next = 0;
        }

        /// <summary>Answers to purchases that had to wait for the Shared Screen, each once. Seat, message.</summary>
        public List<KeyValuePair<int, string>> LateNotes()
        {
            var list = new List<KeyValuePair<int, string>>(_lateNotes);
            _lateNotes.Clear();
            return list;
        }

        /// <summary>Pictures arrive a moment after a hero is opened: the page again for whoever is reading it. Seat, message.</summary>
        public List<KeyValuePair<int, string>> FreshInfos(IIconIndex icons)
        {
            var list = new List<KeyValuePair<int, string>>();
            if (icons == null || _readers.Count == 0 || icons.Revision == _readersAt) return list;
            _readersAt = icons.Revision;
            foreach (int seat in new List<int>(_readers.Keys))
            {
                string was = _readers[seat].Sent, json = Info(seat, _readers[seat].Hero, icons);
                if (json != null && json != was) list.Add(new KeyValuePair<int, string>(seat, json));
            }
            return list;
        }

        private string Info(int seat, uint hero, IIconIndex icons)
        {
            HeroSheet h;
            List<PickPath> paths;
            if (!_game.TryReadHero(hero, out h, out paths) || h == null) return null;
            string json = HeroInfo(hero, h, paths, icons);
            _readers[seat] = new Reader { Hero = hero, Sheet = h, Sent = json };
            return json;
        }

        /// <summary>Everything about one hero before they are in the party: at the hero pick, and at the Inn for an empty place.</summary>
        internal static string HeroInfo(uint hero, HeroSheet h, List<PickPath> paths, IIconIndex icons)
        {
            var j = new JsonOut();
            j.Obj().Str("type", "heroinfo").Num("id", hero).Num("hpMax", h.HpMax).Num("slots", h.SkillSlots).Str("quote", TextClean.Capped(h.Quote, 200));
            CoopView.HeroFacts(j, h);
            j.Key("quirks").Arr();
            foreach (QuirkLine q in h.Quirks) j.Obj().Str("name", TextClean.Plain(q.Name, q.Id)).Bool("good", q.Good).Str("desc", TextClean.Lines(q.Description, 200)).EndObj();
            j.EndArr().Key("skills").Arr();
            foreach (SheetSkill k in h.Skills)
            {
                j.Obj().Str("id", k.Id).Str("name", TextClean.Plain(k.Name, k.Id)).Bool("on", k.Equipped).Bool("locked", k.Locked).Str("desc", TextClean.Capped(k.Description, 400));
                CoopView.SkillFacts(j, k);
                Icon(j, icons, IconStore.Skill, k.Id);
                j.EndObj();
            }
            j.EndArr().Key("paths").Arr();
            foreach (PickPath p in paths)
            {
                j.Obj().Str("id", p.Id).Str("name", TextClean.Plain(p.Name, p.Id)).Bool("on", p.Active).Bool("locked", p.Locked).Key("lines").Arr();
                foreach (string line in p.Lines) j.Val(TextClean.Capped(line, 300));
                j.EndArr().EndObj();
            }
            return j.EndArr().EndObj().ToString();
        }
    }
}
