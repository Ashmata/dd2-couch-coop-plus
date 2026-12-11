using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dd2CouchCoopPlus.Plugin.Crypto;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>
    /// The game's side of typed codes over the relay (docs/typed-code.md): asks the relay for a first half, keeps the
    /// code's life and its wrong tries, and runs CPace with every guest who comes with the code. A good run hands the
    /// guest the normal link key; the guest then joins like everyone else (PIN, Accept).
    /// Everything it says to the relay goes through one callback, as relay lines ("t0:", "x0:", "m&lt;guest&gt;:...",
    /// "c&lt;guest&gt;:&lt;code&gt;"). Thread-safe: the relay reader, the relay writer and the game call it.
    /// Guests on the home network, a forwarded port or the tunnel reach the same desk through the game's own web server
    /// (<see cref="ArriveHere"/>): same code, same tries, same limit of runs at once. Their runs are bound to
    /// <see cref="HomeRoom"/> instead of the relay room. Without a relay, <see cref="AskHere"/> makes the whole code here.
    /// </summary>
    public sealed class TypedCodeDesk
    {
        public const int Tries = 5, MaxRuns = 3, LifeMs = 10 * 60 * 1000, RunMs = 30000, AskAgainMs = 8000, AskTimes = 3;
        public const int CloseWrong = 4401, CloseNoCode = 4404, CloseSlow = 4408, CloseUsedUp = 4429;
        public const string NotAvailable = "The relay could not make a code right now. Try again in a minute.";
        /// <summary>CPace's room for runs that come through the game's own web server (the page there has no relay room).</summary>
        public const string HomeRoom = "home";
        public const string RanOut = "The code was tried too often and no longer works. Make a new one if a friend still needs it.";

        private sealed class Run
        {
            public CodeHostRun Cpace;
            public long Started;
            public int Step;     // 0 = waiting for Ya, 1 = waiting for the confirmation
            public bool Counted;
            public Action<string> Send;   // null = a relay guest: lines go through the relay
            public Action<int> Close;
        }

        private readonly object _lock = new object();
        private readonly string _room;
        private readonly Func<string> _linkKey;
        private readonly Action<string> _say, _log;
        private readonly Func<long> _now;
        private readonly Dictionary<string, Run> _runs = new Dictionary<string, Run>();
        private string _half, _tag, _problem;
        private long _born, _asked;
        private int _wrong, _askedTimes, _joined;
        private bool _wanted, _local;

        /// <param name="room">The relay room name (16 characters): part of every run, so a code works only for this room.</param>
        /// <param name="linkKeyText">The current link key as it appears after "#k=" (43 characters); null = none to hand out.</param>
        /// <param name="say">Sends one line to the relay.</param>
        public TypedCodeDesk(string room, Func<string> linkKeyText, Action<string> say, Action<string> log = null, Func<long> nowMs = null)
        {
            _room = room; _linkKey = linkKeyText; _say = say; _log = log ?? (s => { });
            var clock = Stopwatch.StartNew();
            _now = nowMs ?? (() => clock.ElapsedMilliseconds);
        }

        /// <summary>"K7MP-3QXD" while a code lives, else null.</summary>
        public string Code { get { lock (_lock) return Alive ? TypedCode.Display(_tag + _half) : null; } }
        public int SecondsLeft { get { lock (_lock) return Alive ? (int)Math.Max(0, (_born + LifeMs - _now() + 999) / 1000) : 0; } }
        /// <summary>The host asked and the relay has not answered yet.</summary>
        public bool Waiting { get { lock (_lock) return _wanted; } }
        /// <summary>Why there is no code, in words for the host; null = nothing wrong.</summary>
        public string Problem { get { lock (_lock) return _problem; } }
        /// <summary>Guests who got the link key with a code since the game started.</summary>
        public int Joined { get { lock (_lock) return _joined; } }

        private bool Alive { get { return _tag != null && _now() < _born + LifeMs; } }

        /// <summary>The host wants a code: a new one replaces any old one at once.</summary>
        public void Ask()
        {
            lock (_lock)
            {
                Drop(CloseNoCode, null);
                _half = TypedCode.NewHalf();
                _wanted = true;
                _askedTimes = 1;
                _asked = _now();
                _say("t0:");
            }
        }

        /// <summary>
        /// A code without the relay: both halves are made here, so it works only through the game's own web server
        /// (home network, own port forward, tunnel). A new one replaces any old one at once.
        /// </summary>
        public void AskHere()
        {
            lock (_lock)
            {
                Drop(CloseNoCode, null);
                _half = TypedCode.NewHalf();
                _tag = TypedCode.NewHalf();
                _local = true;
                _wanted = false;
                _born = _now();
                _wrong = 0;
                _problem = null;
                _log("typed code made without the relay (home network only); it works for " + LifeMs / 60000 + " minutes");
            }
        }

        /// <summary>The code was made here (<see cref="AskHere"/>): the relay does not know it.</summary>
        public bool HomeOnly { get { lock (_lock) return Alive && _local; } }

        /// <summary>The host no longer wants a code.</summary>
        public void Forget() { lock (_lock) { Drop(CloseNoCode, null); _wanted = false; } }

        /// <summary>The relay's answer to "t0:": a first half, or nothing.</summary>
        public void OnTag(string tag)
        {
            lock (_lock)
            {
                if (!_wanted) { if (TypedCode.IsHalf(tag)) _say("x0:"); return; }
                _wanted = false;
                if (!TypedCode.IsHalf(tag)) { _problem = NotAvailable; return; }
                _tag = tag; _local = false; _born = _now(); _wrong = 0; _problem = null;
                _log("typed code made; it works for " + LifeMs / 60000 + " minutes");
            }
        }

        /// <summary>The line to the relay was lost: the relay forgets our code with it.</summary>
        public void LineLost()
        {
            lock (_lock)
            {
                foreach (var p in new List<KeyValuePair<string, Run>>(_runs))
                    if (p.Value.Send == null) _runs.Remove(p.Key); // their line is gone with it
                if (_local) return;                                // a code made here does not need the relay
                bool had = _tag != null || _wanted;
                foreach (string g in new List<string>(_runs.Keys)) End(g, CloseNoCode);
                _tag = null;
                _wanted = false;
                if (had) _problem = "The line to the relay was renewed, so the code stopped working. Make a new one.";
            }
        }

        /// <summary>A guest came with a first half ("n" line).</summary>
        public void Arrive(string guest, string tag)
        {
            lock (_lock)
            {
                if (!Alive || tag != _tag || _linkKey() == null) { _say("c" + guest + ":" + CloseNoCode); return; }
                if (_runs.Count >= MaxRuns) { _say("c" + guest + ":1013"); return; }
                if (_local) { _say("c" + guest + ":" + CloseNoCode); return; } // the relay cannot know a code made here
                var run = new Run { Cpace = new CodeHostRun(_tag + _half, _room), Started = _now() };
                _runs[guest] = run;
                _say("m" + guest + ":" + run.Cpace.Hello());
            }
        }

        /// <summary>
        /// A guest on the game's own web server with a first half (<c>/ws?code=</c>). <paramref name="guest"/> must not
        /// look like a relay guest id (use a letter first). <paramref name="send"/> and <paramref name="close"/> talk to
        /// that one connection; they are called under the desk's lock, so they must not call back into the desk.
        /// </summary>
        public void ArriveHere(string guest, string tag, Action<string> send, Action<int> close)
        {
            lock (_lock)
            {
                if (!Alive || tag != _tag || _linkKey() == null) { close(CloseNoCode); return; }
                if (_runs.Count >= MaxRuns || _runs.ContainsKey(guest)) { close(1013); return; }
                var run = new Run { Cpace = new CodeHostRun(_tag + _half, HomeRoom), Started = _now(), Send = send, Close = close };
                _runs[guest] = run;
                send(run.Cpace.Hello());
            }
        }

        public bool Has(string guest) { lock (_lock) return _runs.ContainsKey(guest); }

        /// <summary>A message from a code guest.</summary>
        public void Message(string guest, string text)
        {
            lock (_lock)
            {
                Run run;
                if (!_runs.TryGetValue(guest, out run)) return;
                if (run.Step == 0)
                {
                    if (_wrong >= Tries) { End(guest, CloseUsedUp); return; }
                    _wrong++; // given back when the confirmation opens; a guest who leaves half-way also used a try
                    run.Counted = true;
                    string key = _linkKey(), answer = key == null ? null : run.Cpace.Answer(text, key);
                    if (answer == null) { End(guest, CloseWrong); return; }
                    run.Step = 1;
                    SayTo(guest, run, answer);
                    return;
                }
                if (run.Cpace.Confirm(text))
                {
                    _wrong--;
                    run.Counted = false;
                    _joined++;
                    _log("a guest typed the code and got the link (PIN and Accept still to come)");
                    End(guest, 1000);
                    return;
                }
                End(guest, CloseWrong);
            }
        }

        /// <summary>The guest left ("c" line).</summary>
        public void Left(string guest)
        {
            lock (_lock)
            {
                if (!_runs.Remove(guest)) return;
                AfterLoss();
            }
        }

        /// <summary>Call about once a second: ends slow runs and old codes, asks the relay again if it did not answer.</summary>
        public void Tick()
        {
            lock (_lock)
            {
                long now = _now();
                var slow = new List<string>();
                foreach (var p in _runs) if (now - p.Value.Started > RunMs) slow.Add(p.Key);
                foreach (string g in slow) End(g, CloseSlow);
                if (_tag != null && !Alive)
                {
                    _log("typed code ran out of time");
                    Drop(CloseNoCode, null);
                }
                if (_wanted && now - _asked > AskAgainMs)
                {
                    if (_askedTimes >= AskTimes) { _wanted = false; _problem = NotAvailable; return; }
                    _askedTimes++;
                    _asked = now;
                    _say("t0:");
                }
            }
        }

        private void End(string guest, int code)
        {
            Run run;
            if (!_runs.TryGetValue(guest, out run)) return;
            _runs.Remove(guest);
            CloseRun(guest, run, code);
            if (code != 1000) AfterLoss();
        }

        private void SayTo(string guest, Run run, string text)
        {
            if (run.Send == null) _say("m" + guest + ":" + text);
            else run.Send(text);
        }

        private void CloseRun(string guest, Run run, int code)
        {
            if (run.Close == null) _say("c" + guest + ":" + code);
            else run.Close(code);
        }

        private void AfterLoss()
        {
            if (_tag == null || _wrong < Tries) return;
            _log("typed code was tried " + Tries + " times without success; it no longer works");
            Drop(CloseUsedUp, RanOut);
        }

        /// <summary>The code dies: the relay forgets it, open runs are closed.</summary>
        private void Drop(int code, string problem)
        {
            foreach (var p in new List<KeyValuePair<string, Run>>(_runs)) { _runs.Remove(p.Key); CloseRun(p.Key, p.Value, code); }
            if (_tag != null && !_local) _say("x0:");
            _tag = null;
            _local = false;
            _wrong = 0;
            _problem = problem;
        }
    }
}
