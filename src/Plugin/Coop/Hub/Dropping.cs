using System;
using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Core;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>One stack in the shared bag. Why: the game would not let go of it; null = it can be dropped.</summary>
    public sealed class BagStack { public string ItemId, Name, Why; public int Qty; }

    public sealed class DropRead
    {
        /// <summary>Why nothing can be dropped right now (a fight, an encounter), or null.</summary>
        public string Why;
        public List<BagStack> Items = new List<BagStack>();
    }

    /// <summary>The shared bag's way out. Main thread only; <see cref="Read"/> may throw. The real one is <c>Adapter/Dropping/GameDropApi</c>.</summary>
    public interface IGameDrop
    {
        /// <summary>Null = no expedition is running.</summary>
        DropRead Read();
        /// <summary>Throws away this many of an item. Wait = the host has a question or an item in hand; ask again shortly.</summary>
        InnBuy Drop(string itemId, int n, out int dropped, out string error);
    }

    /// <summary>
    /// "Drop from bag" (2026-12-24): one list for the whole table, like the shopping cart. Anyone puts bag items
    /// in or takes them out; more than half of the connected players press Drop, and only then are they thrown away.
    /// Any change to the list, or a player who drops out, starts the vote again, and a vote names the list it saw. Items are counted by kind, not
    /// by place in the bag, so sorting the bag changes nothing. Game-free.
    ///
    /// Out, the same for every seat: <c>{type:"drop", open, why, stamp, need, of, busy, votes:[seat], keep:[{id, why}],
    /// items:[{id, name, n, have, by}]}</c>. In: <c>{type:"drop", verb:"add"|"take"|"vote"|"wait", item, n, list}</c>;
    /// answer <c>addonnote</c> with <c>about:"drop"</c>.
    /// </summary>
    public sealed class DropFeed
    {
        public const int PollMs = 700, RetryMs = 250, WaitMs = 20000, MaxLines = 40;
        public const string StuckWhy = "The bag could not be read. Drop items on the Shared Screen";

        /// <summary>One line: N of the Have pieces in the bag, put in by this seat first.</summary>
        public sealed class Line { public string ItemId, Name; public int N, Have, By; }

        /// <summary>The open vote for the Shared Screen.</summary>
        public sealed class View { public int Stamp; public string Status; public List<Line> Lines; }

        private readonly IGameDrop _game;
        private readonly Session _session;
        private readonly Action<string> _log;
        private readonly List<Line> _lines = new List<Line>();
        private readonly HashSet<int> _votes = new HashSet<int>();
        private readonly HashSet<int> _voters = new HashSet<int>(); // who had a say at the last look
        private DropRead _read;
        private int _stamp = 1;
        private bool _busy, _errorLogged;
        private long _next, _until, _now;

        public string Json { get; private set; }
        /// <summary>Moves whenever the message changed.</summary>
        public int Rev { get; private set; }

        public DropFeed(IGameDrop game, Session session, Action<string> log = null)
        {
            _game = game;
            _session = session;
            _log = log ?? (s => { });
        }

        public void Update(long now)
        {
            _now = now;
            CheckVoters();
            if (now < _next) return;
            _next = now + PollMs;
            Look();
            if (_read == null || _read.Why != null) Stop(); // a fight started: the list stays, the vote does not
            else TryDrop();
            if (_busy) Run();
            Publish();
        }

        /// <summary>
        /// Someone lost their say (their phone dropped off, the host plays for them, they were removed). Fewer voters need
        /// fewer votes, but what is dropped is gone for good: only a press made after that may drop it, never the drop-out itself.
        /// </summary>
        private void CheckVoters()
        {
            List<int> now = InnFeed.Voters(_session);
            bool lost = false;
            foreach (int seat in _voters) if (!now.Contains(seat)) lost = true;
            if (!lost && now.Count == _voters.Count) return;
            _voters.Clear();
            _voters.UnionWith(now);
            _next = 0;
            if (!lost || _busy || _lines.Count == 0) return;
            if (_votes.Count > 0) _session.AddNotice("A player dropped out: press Drop again");
            Changed();
        }

        private void Look()
        {
            try { _read = _game.Read(); _errorLogged = false; }
            catch (Exception e)
            {
                if (!_errorLogged) _log("drop: bag read failed (logged once): " + e.GetType().Name + " " + e.Message);
                _errorLogged = true;
                _read = new DropRead { Why = StuckWhy };
                return; // keep the list: it is not known to be wrong
            }
            if (_read == null) { if (_lines.Count > 0) { _lines.Clear(); Changed(); } return; }
            foreach (Line l in _lines.ToArray())
            {
                l.Have = Have(l.ItemId);
                if (l.N <= l.Have) continue;
                l.N = l.Have; // used, given to a hero or sold meanwhile
                if (l.N == 0) _lines.Remove(l);
                Changed();
            }
        }

        private int Have(string id) { return _read.Items.Where(x => x.ItemId == id && x.Why == null).Sum(x => x.Qty); }

        private void Changed() { _stamp++; _votes.Clear(); }

        private void Stop()
        {
            if (_busy) _session.AddNotice("Not dropped: " + (_read == null || _read.Why == null ? "the expedition is over" : Lower(_read.Why)));
            _busy = false;
            _votes.Clear();
        }

        private static string Lower(string s) { return char.ToLowerInvariant(s[0]) + s.Substring(1); }

        private static string Names(IEnumerable<KeyValuePair<string, int>> list)
        {
            var all = list.Select(x => TextClean.Plain(x.Key) + (x.Value > 1 ? " x" + x.Value : "")).ToList();
            return string.Join(", ", all.Take(4).ToArray()) + (all.Count > 4 ? " and " + (all.Count - 4) + " more" : "");
        }

        private string Listed() { return Names(_lines.Select(l => new KeyValuePair<string, int>(l.Name, l.N))); }

        private void TryDrop()
        {
            if (_busy || _lines.Count == 0 || _votes.Count == 0) return;
            List<int> voters = InnFeed.Voters(_session);
            if (voters.Count(_votes.Contains) < InnFeed.Need(voters.Count)) return;
            _log("drop: voted by seats " + string.Join(", ", voters.Where(_votes.Contains)) + " of " + voters.Count + ": " + string.Join(", ", _lines.Select(l => l.ItemId + " x" + l.N)));
            _votes.Clear();
            _busy = true;
            _until = _now + WaitMs;
        }

        private void Run()
        {
            var gone = new List<KeyValuePair<string, int>>();
            string missed = null;
            foreach (Line l in _lines.ToArray())
            {
                int n;
                string error;
                InnBuy r = _game.Drop(l.ItemId, l.N, out n, out error);
                if (r == InnBuy.Wait)
                {
                    if (_now < _until) { _next = _now + RetryMs; break; }
                    missed = "something is open on the Shared Screen";
                    break;
                }
                if (n > 0) gone.Add(new KeyValuePair<string, int>(l.Name, n));
                l.N -= n;
                l.Have -= n;
                if (l.N <= 0) _lines.Remove(l);
                else missed = TextClean.Plain(l.Name) + ": " + Lower(error ?? "The game refused");
            }
            if (gone.Count > 0) { Changed(); _session.AddNotice("Dropped: " + Names(gone)); }
            if (missed == null && _lines.Count > 0) return; // waiting; asked again shortly
            if (missed != null) { _session.AddNotice("Not dropped: " + missed); _log("drop: stopped, " + missed); }
            _busy = false;
            _next = 0;
        }

        // ---------------------------------------------------------------- in

        /// <summary>A phone's press, or one on the Shared Screen. Null = done, else a sentence.</summary>
        public string Handle(int seat, Dictionary<string, string> m)
        {
            string verb, id, text;
            int n;
            m.TryGetValue("verb", out verb);
            m.TryGetValue("item", out id);
            if (!m.TryGetValue("n", out text) || !int.TryParse(text, out n)) n = 1;
            n = Math.Max(1, Math.Min(999, n));
            string error;
            switch (verb)
            {
                case "add": error = Add(seat, id, n); break;
                case "take": error = Take(id, n); break;
                case "vote":
                    int stamp;
                    m.TryGetValue("list", out text);
                    int.TryParse(text, out stamp);
                    error = Vote(seat, stamp);
                    break;
                case "wait": error = Keep(seat); break;
                default: return "That cannot be done here";
            }
            _next = 0;
            return error;
        }

        private string Add(int seat, string id, int n)
        {
            if (_busy) return "Dropping. One moment";
            Look(); // what is in the bag now, not at the last look
            if (_read == null) return "No expedition is running";
            if (_read.Why != null) return _read.Why;
            BagStack any = _read.Items.Find(x => x.ItemId == id);
            if (any == null) return "That item is no longer in the bag";
            int have = Have(id);
            if (have == 0) return any.Why;
            Line l = _lines.Find(x => x.ItemId == id);
            if (l != null && l.N >= have) return "All of it is in the list";
            if (l == null && _lines.Count >= MaxLines) return "The list is full";
            if (l == null) _lines.Add(l = new Line { ItemId = id, Name = any.Name, By = seat });
            l.Have = have;
            l.N = Math.Min(have, l.N + n);
            Changed();
            return null;
        }

        public string Take(string id, int n)
        {
            if (_busy) return "Dropping. One moment";
            Line l = _lines.Find(x => x.ItemId == id);
            if (l == null) return null;
            l.N -= n;
            if (l.N <= 0) _lines.Remove(l);
            Changed();
            _next = 0;
            return null;
        }

        /// <summary>A vote to drop the list with this stamp. Null = counted.</summary>
        public string Vote(int seat, int stamp)
        {
            if (_busy) return null;
            CheckVoters();
            if (_read == null) return "No expedition is running";
            if (_read.Why != null) return _read.Why;
            if (_lines.Count == 0) return "The list is empty";
            if (stamp != _stamp) return "The list just changed. Have another look";
            if (!_voters.Contains(seat)) return "The host is playing for you, so the host votes";
            if (_votes.Add(seat) && _votes.Count == 1) _session.AddNotice(_session.NameOf(seat) + " wants to drop " + Listed());
            _next = 0;
            return null;
        }

        /// <summary>Not yet: the vote starts over; the list stays.</summary>
        public string Keep(int seat)
        {
            if (_busy || _votes.Count == 0) return null;
            _votes.Clear();
            _session.AddNotice(_session.NameOf(seat) + " does not want to drop this yet");
            _next = 0;
            return null;
        }

        // ---------------------------------------------------------------- out

        /// <summary>The open vote while the host still has to say something, for the Shared Screen; else null (the picture stays clean).</summary>
        public View HostView()
        {
            if (_votes.Count == 0 || _votes.Contains(Session.HostSeat) || _busy) return null;
            string[] yes = _votes.OrderBy(x => x).Select(x => _session.NameOf(x)).ToArray();
            return new View { Stamp = _stamp, Lines = _lines, Status = string.Join(", ", yes) + (yes.Length == 1 ? " wants" : " want") + " to drop this" };
        }

        private void Publish()
        {
            var j = new JsonOut().Obj().Str("type", "drop").Bool("open", _read != null);
            if (_read != null)
            {
                List<int> voters = InnFeed.Voters(_session);
                j.Str("why", _read.Why ?? "").Num("stamp", _stamp).Num("need", InnFeed.Need(voters.Count)).Num("of", voters.Count).Bool("busy", _busy).Key("votes").Arr();
                foreach (int seat in _votes.OrderBy(x => x)) j.Val((long)seat);
                j.EndArr().Key("keep").Arr();
                foreach (BagStack x in _read.Items.Where(x => x.Why != null).GroupBy(x => x.ItemId).Select(g => g.First())) j.Obj().Str("id", x.ItemId).Str("why", x.Why).EndObj();
                j.EndArr().Key("items").Arr();
                foreach (Line l in _lines) j.Obj().Str("id", l.ItemId).Str("name", TextClean.Plain(l.Name, l.ItemId)).Num("n", l.N).Num("have", l.Have).Num("by", l.By).EndObj();
                j.EndArr();
            }
            string json = j.EndObj().ToString();
            if (json == Json) return;
            Json = json;
            Rev++;
        }
    }

    /// <summary>Wires <see cref="DropFeed"/> into the hub: one <c>drop</c> message per seat when it changed, and the phones' <c>drop</c> requests.</summary>
    public sealed partial class CoopHub
    {
        /// <summary>Null = nothing can be dropped from phones (tests without it, or no game).</summary>
        public DropFeed Dropping { get; set; }

        private readonly ExtrasFeed _droppingFeed = new ExtrasFeed();

        private void PumpDropping(long now)
        {
            if (Dropping == null) return;
            Dropping.Update(now);
            PushExtras(_droppingFeed, Dropping.Rev, seat => Dropping.Json);
        }

        private void DropMessage(Conn c, Dictionary<string, string> m)
        {
            if (c.Seat == 0 || Dropping == null) return;
            string error = Dropping.Handle(c.Seat, m);
            AddonNote(c, "drop", error == null, error);
        }
    }
}
