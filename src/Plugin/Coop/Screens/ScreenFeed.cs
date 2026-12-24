using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>The kinds of screen card. The page draws one card per kind.</summary>
    public static class ScreenKinds
    {
        public const string RunEnd = "runEnd", Tutorial = "tutorial", Memory = "memory", HeroDeath = "heroDeath", Stuck = "stuck";
    }

    public sealed class ScreenOption { public string Id, Name, Desc, ItemId; }

    /// <summary>What a blocking game screen shows. <see cref="Key"/> stays the same while it is the same screen.</summary>
    public sealed class ScreenRead
    {
        public string Kind, Key, Title, Text;
        public List<string> Lines = new List<string>();
        /// <summary>Memory: the hero the memory is for (0 = not known).</summary>
        public uint Hero;
        public string HeroName;
        public List<ScreenOption> Options = new List<ScreenOption>();
    }

    /// <summary>
    /// Game screens that wait for a click and that no other card covers: the run's end, tutorials, the Altar's memory
    /// choice. Main thread only. <see cref="Read"/> is called often, so it must be cheap; it returns null when none of
    /// them is up, and a <see cref="ScreenKinds.Stuck"/> read when one is up but could not be read. The real one is
    /// <c>Adapter/Screens/GameScreensApi</c>.
    /// </summary>
    public interface IGameScreens
    {
        ScreenRead Read();
        /// <summary>The screen's own Continue / close. Null = done, else a sentence for the phone.</summary>
        string Continue(ScreenRead screen);
        /// <summary>Picks one of <see cref="ScreenRead.Options"/>. Null = done.</summary>
        string Choose(ScreenRead screen, string optionId);
    }

    /// <summary>
    /// Phone cards for screens that would otherwise leave a phone-only party stuck (2026-12-09: "Real cards
    /// for each screen"). Who may act follows the existing patterns:
    /// run end = everyone (each player says Ready, one who is away is waited for until the host plays for them or removes
    /// them; the last one presses Continue. The host's own click on the PC always closes it), tutorial = anyone may close it,
    /// memory = the hero's owner chooses, and one who is away is waited for in the same way (the host's own heroes: the
    /// host's phone, or anyone when the host has none, because the host can click on the PC), hero death = the owner is told
    /// (a card only they see, plus a notice for everyone; nothing to press on the Shared Screen).
    /// A screen that is up but cannot be read, or a read that throws, becomes "The Shared Screen needs a click" with
    /// a Continue anyone may press, so nobody is stuck. Game-free.
    ///
    /// Out: <c>{type:"screens", cards:[…]}</c>, per seat (death cards are only for their owner). In:
    /// <c>{type:"screen", key, verb:"ready"|"unready"|"continue"|"choose"|"ok", option}</c>; answer <c>{type:"screennote", ok, text}</c>.
    /// </summary>
    public sealed class ScreenFeed
    {
        public const int PollMs = 400;
        public const string StuckTitle = "The Shared Screen needs a click";
        public const string StuckText = "Something on the Shared Screen is waiting for a click that the phones cannot read. Continue presses it.";

        private readonly IGameScreens _game;
        private readonly Session _session;
        private readonly Action<string> _log;
        private ScreenRead _screen;
        private string _screenSig;
        private readonly HashSet<int> _ready = new HashSet<int>();
        private long _next;
        private bool _readErrorLogged;

        // hero deaths
        private sealed class Seen { public string Name, Cls; public int Owner; public bool Alive; }
        private readonly Dictionary<uint, Seen> _heroes = new Dictionary<uint, Seen>();
        private sealed class Death { public uint Hero; public string Name, Cls; public int Owner; public long At; }
        private readonly List<Death> _deaths = new List<Death>();
        public const int DeathCardMs = 120000;

        /// <summary>Moves whenever any seat's cards may have changed.</summary>
        public int Rev { get; private set; }

        public ScreenFeed(IGameScreens game, Session session, Action<string> log = null)
        {
            _game = game;
            _session = session;
            _log = log ?? (s => { });
        }

        /// <summary>The screen card now up, or null. For tests and the host panel.</summary>
        public ScreenRead Screen { get { return _screen; } }

        public void Update(long now, CombatSnapshot fight, PartySnapshot party)
        {
            bool changed = WatchHeroes(now, fight, party);
            if (GoIfLetGo()) changed = true;
            string memory = MemorySig();
            if (memory != _memorySig) { _memorySig = memory; changed = true; }
            if (_deaths.RemoveAll(d => now - d.At > DeathCardMs) > 0) changed = true;
            if (_game != null && now >= _next)
            {
                _next = now + PollMs;
                ScreenRead s = SafeRead();
                string sig = Sig(s);
                if (sig != _screenSig)
                {
                    if (s == null || _screen == null || s.Key != _screen.Key) _ready.Clear(); // a new screen starts with nobody ready
                    _screen = s;
                    _screenSig = sig;
                    changed = true;
                }
            }
            if (changed) Rev++;
        }

        /// <summary>Who the run's end still waits for: everyone at the table, away or not, except a guest the host plays for (the same rule as every group question).</summary>
        private List<int> NotReady()
        {
            var list = new List<int>();
            for (int i = 1; i <= Session.MaxSeats; i++)
                if (_session.SeatExists(i) && !_ready.Contains(i) && (i == Session.HostSeat || !_session.IsTakenOver(i))) list.Add(i);
            return list;
        }

        private readonly List<int> _heldBy = new List<int>(); // who was waited for at the last look
        private string _heldSig = "";

        /// <summary>The host let go of the last one missing (Play for Them, Remove): the run's end closes. True = the card changed.</summary>
        private bool GoIfLetGo()
        {
            _ready.RemoveWhere(seat => !_session.SeatExists(seat)); // the next player to get that seat starts clean
            bool up = _screen != null && _screen.Kind == ScreenKinds.RunEnd;
            bool letGo = up && _ready.Count > 0 && _heldBy.Exists(i => !_session.SeatExists(i) || _session.IsTakenOver(i));
            _heldBy.Clear();
            if (up) _heldBy.AddRange(NotReady());
            string sig = string.Join(",", _heldBy);
            bool changed = sig != _heldSig;
            _heldSig = sig;
            if (!letGo || _heldBy.Count > 0) return changed;
            ScreenRead s = SafeRead();
            if (s == null || s.Key != _screen.Key) return true;
            string problem = Done(_game.Continue(s), AllReady);
            if (problem != null) _session.AddNotice(problem);
            return true;
        }

        private string _memorySig = "";

        /// <summary>Everything about the players that decides who chooses the memory now up.</summary>
        private string MemorySig()
        {
            if (_screen == null || _screen.Kind != ScreenKinds.Memory) return "";
            int seat = MemorySeat(_screen);
            return seat + (IsAway(seat) ? " away" : "");
        }

        /// <summary>The seat a memory is up to: the hero's owner, or the host when the host plays for that owner. 0 = the hero's owner is not known.</summary>
        private int MemorySeat(ScreenRead s)
        {
            int owner = s.Hero == 0 ? 0 : _session.OwnerOf(s.Hero);
            return owner == 0 ? 0 : _session.SeatExists(owner) && !_session.IsTakenOver(owner) ? owner : Session.HostSeat;
        }

        private bool IsAway(int seat) { return seat != 0 && seat != Session.HostSeat && _session.StateOf(seat) != SeatState.Connected; }

        /// <summary>Which away player a memory or the run's end waits for, and what the host can do about it. Null when none.</summary>
        public string AwayLine(bool corner)
        {
            var names = new List<string>();
            if (_screen != null && _screen.Kind == ScreenKinds.RunEnd && _ready.Count > 0)
            {
                foreach (int i in NotReady()) if (IsAway(i)) names.Add(_session.NameOf(i));
                return Decisions.DecisionDirector.HeldLine("The end of the expedition waits for ", names, corner);
            }
            if (_screen != null && _screen.Kind == ScreenKinds.Memory && IsAway(MemorySeat(_screen))) names.Add(_session.NameOf(MemorySeat(_screen)));
            return Decisions.DecisionDirector.HeldLine("The memory waits for ", names, corner);
        }

        private const string AllReady = "Everyone is ready: the run's end is closed";

        private ScreenRead SafeRead()
        {
            try
            {
                ScreenRead s = _game.Read();
                _readErrorLogged = false;
                return s;
            }
            catch (Exception e)
            {
                if (!_readErrorLogged) _log("screen read failed (logged once): " + e.GetType().Name + " " + e.Message);
                _readErrorLogged = true;
                return Stuck("read-error");
            }
        }

        /// <summary>The fallback card. Public so the game adapter uses the same words.</summary>
        public static ScreenRead Stuck(string key)
        {
            return new ScreenRead { Kind = ScreenKinds.Stuck, Key = "stuck:" + (key ?? ""), Title = StuckTitle, Text = StuckText };
        }

        private static string Sig(ScreenRead s)
        {
            if (s == null) return null;
            var parts = new List<string> { s.Kind, s.Key, s.Title, s.Text, s.Hero.ToString(), s.HeroName };
            parts.AddRange(s.Lines);
            foreach (ScreenOption o in s.Options) parts.Add(o.Id + "\u0001" + o.Name + "\u0001" + o.Desc);
            return string.Join("\u0002", parts);
        }

        // ------------------------------------------------------------ hero deaths

        /// <summary>A party hero seen alive and now dead (in the fight's list or on the sheets) is a death, once.</summary>
        private bool WatchHeroes(long now, CombatSnapshot fight, PartySnapshot party)
        {
            bool changed = false;
            if (fight != null && fight.InCombat)
                foreach (ActorSnapshot a in fight.Actors)
                    if (a != null && a.InParty) changed |= Note(now, a.Id, a.Name, a.ClassName, a.Alive);
            if (party != null)
                foreach (HeroSheet h in party.Heroes)
                    if (h != null) changed |= Note(now, h.Id, h.Name, h.ClassName, h.Alive);
            return changed;
        }

        private bool Note(long now, uint id, string name, string cls, bool alive)
        {
            if (id == 0) return false;
            Seen seen;
            if (!_heroes.TryGetValue(id, out seen)) { _heroes[id] = seen = new Seen { Alive = alive }; }
            if (!string.IsNullOrEmpty(name)) seen.Name = name;
            if (!string.IsNullOrEmpty(cls)) seen.Cls = cls;
            if (alive) { seen.Owner = _session.OwnerOf(id); seen.Alive = true; return false; }
            if (!seen.Alive) return false;
            seen.Alive = false;
            int owner = seen.Owner != 0 ? seen.Owner : _session.OwnerOf(id);
            string who = TextClean.Plain(seen.Name, "A hero");
            _deaths.Add(new Death { Hero = id, Name = who, Cls = TextClean.Plain(seen.Cls), Owner = owner, At = now });
            _session.AddNotice(who + " has died" + (owner != 0 && _session.SeatExists(owner) ? " (" + _session.NameOf(owner) + "'s hero)" : ""));
            _log("hero " + id + " died; owner seat " + owner);
            return true;
        }

        // ------------------------------------------------------------ out

        /// <summary>The cards this seat sees, as one message.</summary>
        public string JsonFor(int seat, ICollection<int> phoneSeats)
        {
            var j = new JsonOut();
            j.Obj().Str("type", "screens").Key("cards").Arr();
            foreach (Death d in _deaths)
            {
                if (d.Owner != seat) continue;
                j.Obj().Str("kind", ScreenKinds.HeroDeath).Str("key", "death:" + d.Hero).Num("hero", d.Hero)
                 .Str("title", d.Name + " has died").Str("text", "Your hero " + d.Name + (string.IsNullOrEmpty(d.Cls) || d.Cls == d.Name ? "" : " the " + d.Cls) + " did not survive. Death in this land is permanent.")
                 .Bool("may", true).Str("button", "OK").EndObj();
            }
            ScreenRead s = _screen;
            if (s != null)
            {
                j.Obj().Str("kind", s.Kind).Str("key", s.Key).Str("title", TextClean.Plain(s.Title, s.Kind == ScreenKinds.Stuck ? StuckTitle : "")).Str("text", TextClean.Capped(s.Text, 1200) + (s.Kind == ScreenKinds.Memory && AwayLine(false) != null ? " " + AwayLine(false) : ""));
                j.Key("lines").Arr();
                foreach (string l in s.Lines) j.Val(TextClean.Plain(l));
                j.EndArr();
                if (s.Kind == ScreenKinds.Memory)
                {
                    int chooser = Chooser(s, phoneSeats);
                    j.Num("hero", s.Hero).Str("heroName", TextClean.Plain(s.HeroName)).Num("chooser", chooser);
                    if (chooser != 0) j.Str("chooserName", _session.NameOf(chooser));
                    j.Key("options").Arr();
                    foreach (ScreenOption o in s.Options) j.Obj().Str("id", o.Id).Str("name", TextClean.Plain(o.Name)).Str("desc", TextClean.Lines(o.Desc, 400)).EndObj();
                    j.EndArr();
                    j.Bool("may", chooser == 0 || chooser == seat);
                }
                else if (s.Kind == ScreenKinds.RunEnd)
                {
                    j.Key("ready").Arr();
                    foreach (int r in Sorted(_ready)) j.Val(r);
                    j.EndArr().Key("waiting").Arr();
                    foreach (int r in NotReady()) j.Val(r);
                    j.EndArr().Bool("may", true).Str("button", "Ready");
                }
                else j.Bool("may", true).Str("button", s.Kind == ScreenKinds.Tutorial ? "Got it" : "Continue");
                j.EndObj();
            }
            return j.EndArr().EndObj().ToString();
        }

        private static List<int> Sorted(IEnumerable<int> seats) { var l = new List<int>(seats); l.Sort(); return l; }

        /// <summary>The seat that chooses a memory, 0 = anyone (the owner is not known, or it is up to a host without a phone).</summary>
        private int Chooser(ScreenRead s, ICollection<int> phoneSeats)
        {
            int seat = MemorySeat(s);
            return seat == Session.HostSeat && !phoneSeats.Contains(seat) ? 0 : seat;
        }

        // ------------------------------------------------------------ in

        public string Handle(int seat, Dictionary<string, string> m, ICollection<int> phoneSeats)
        {
            string key, verb, option;
            m.TryGetValue("key", out key);
            m.TryGetValue("verb", out verb);
            m.TryGetValue("option", out option);
            string error = Act(seat, key ?? "", verb ?? "", option, phoneSeats);
            Rev++;
            if (error == "") return null; // nothing to say (a ready that is not the last one, an OK)
            return new JsonOut().Obj().Str("type", "screennote").Bool("ok", error == null).Str("text", error ?? "").EndObj().ToString();
        }

        private string Act(int seat, string key, string verb, string option, ICollection<int> phoneSeats)
        {
            if (key.StartsWith("death:", StringComparison.Ordinal))
            {
                if (verb != "ok") return "That cannot be done here";
                _deaths.RemoveAll(d => d.Owner == seat && "death:" + d.Hero == key);
                return "";
            }
            // Act on what is on the Shared Screen now, not on the card the phone last saw.
            _next = 0;
            ScreenRead s = SafeRead();
            if (s == null || _screen == null || s.Key != key) return "That screen has already moved on";
            _screen = s;
            string who = _session.NameOf(seat);
            switch (s.Kind)
            {
                case ScreenKinds.RunEnd:
                    if (verb == "unready") { _ready.Remove(seat); return ""; }
                    if (verb != "ready") return "That cannot be done here";
                    _ready.Add(seat);
                    if (NotReady().Count > 0) return "";
                    return Done(_game.Continue(s), AllReady);
                case ScreenKinds.Tutorial:
                    if (verb != "continue") return "That cannot be done here";
                    return Done(_game.Continue(s), who + " closed the tutorial");
                case ScreenKinds.Stuck:
                    if (verb != "continue") return "That cannot be done here";
                    return Done(_game.Continue(s), who + " pressed Continue on the Shared Screen");
                case ScreenKinds.Memory:
                    if (verb != "choose") return "That cannot be done here";
                    int chooser = Chooser(s, phoneSeats);
                    if (chooser != 0 && chooser != seat) return _session.NameOf(chooser) + " chooses this hero's memory";
                    ScreenOption o = s.Options.Find(x => x.Id == option);
                    if (o == null) return "That memory is no longer offered";
                    return Done(_game.Choose(s, option), who + " chose " + TextClean.Plain(o.Name, "a memory") + (string.IsNullOrEmpty(s.HeroName) ? "" : " for " + TextClean.Plain(s.HeroName)));
            }
            return "That cannot be done here";
        }

        private string Done(string error, string notice)
        {
            _ready.Clear();
            _next = 0;
            if (error != null) return error;
            _session.AddNotice(notice);
            return null;
        }
    }
}
