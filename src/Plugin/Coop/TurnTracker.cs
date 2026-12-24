using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Turns combat snapshots into hero-action decisions in the rules core. Game-free and single-threaded.
    /// It opens a decision when a player hero is waiting for an order, notices when an executed order has
    /// really been carried out (or was not), and closes the decision when the turn ended some other way.
    /// </summary>
    public sealed class TurnTracker
    {
        public const int InFlightTimeoutMs = 2000;
        public const string NotPerformedMessage = "The game did not carry out that order. Try again.";

        private static readonly CombatSnapshot Empty = new CombatSnapshot();

        private readonly Session _session;
        private readonly Action<string> _log;
        private readonly Dictionary<string, SkillMeta> _meta = new Dictionary<string, SkillMeta>();
        private readonly HashSet<uint> _openTargets = new HashSet<uint>();
        private string _openKey;
        private string _turnMark;     // hero, round and turn of the last opened decision; null once an order went out
        private int _reopened;
        private bool _inFlight;
        private long _executedAtMs;
        private string _signature = "";
        private string _partyKey = "";

        public TurnTracker(Session session, Action<string> log)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _log = log ?? (s => { });
            Snapshot = Empty;
            Party = new List<PartyHero>();
        }

        /// <summary>Latest snapshot applied. Never null.</summary>
        public CombatSnapshot Snapshot { get; private set; }
        /// <summary>Goes up whenever the visible content of the snapshot changed.</summary>
        public ulong Revision { get; private set; }
        /// <summary>An executed order is waiting for the game to show it happened.</summary>
        public bool InFlight { get { return _inFlight; } }
        /// <summary>Key of the situation the open decision belongs to; null when none.</summary>
        public string OpenKey { get { return _openKey; } }
        /// <summary>Party heroes as last seen in a fight (kept between fights for the host panel).</summary>
        public List<PartyHero> Party { get; private set; }

        /// <summary>Whether the heroes in this fight are the party. False while the party itself can be read: at a hero's shrine only one of the four fights.</summary>
        public System.Func<bool> CountsAsParty;

        public static bool IsHero(ActorSnapshot a) { return a != null && (a.InParty || a.Controller == "INPUT"); }

        public static bool IsCorpse(ActorSnapshot a)
        {
            return a.Team < 0 || string.Equals(a.ClassName, "Corpse", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(a.Name, "Corpse", StringComparison.OrdinalIgnoreCase);
        }

        public SkillMeta MetaOf(string skillId)
        {
            SkillMeta m;
            return skillId != null && _meta.TryGetValue(skillId, out m) ? m : null;
        }

        /// <summary>True if the actor is a legal target of the open decision (so the view must list it).</summary>
        public bool IsOpenTarget(uint actorId) { return _openTargets.Contains(actorId); }

        /// <summary>The hub calls this right after the game accepted an Execute instruction.</summary>
        public void NoteExecuted(long nowMs)
        {
            _inFlight = true;
            _executedAtMs = nowMs;
            _turnMark = null;
        }

        /// <summary>Feed every snapshot read from the game, in order.</summary>
        public void Apply(CombatSnapshot snap, long nowMs)
        {
            if (snap == null) snap = Empty;
            Snapshot = snap;

            bool canPass;
            List<HeroOption> options;
            List<SkillSnapshot> entries;
            string key = BuildKey(snap, out options, out entries, out canPass);

            if (_inFlight)
            {
                if (key != _openKey)
                {
                    // Left the select state, another actor, or the same hero with a new choice (free action).
                    _inFlight = false;
                    _session.CompleteHeroAction(true);
                    Forget();
                }
                else if (nowMs - _executedAtMs >= InFlightTimeoutMs)
                {
                    _inFlight = false;
                    _session.CompleteHeroAction(false, NotPerformedMessage);
                    _log("order not carried out within " + InFlightTimeoutMs + " ms; decision re-opened");
                }
            }

            if (!_inFlight)
            {
                if (key == null)
                {
                    if (_openKey != null)
                    {
                        _session.CloseHeroAction();
                        Forget();
                    }
                }
                else if (key != _openKey)
                {
                    Forget();
                    foreach (var e in entries)
                    {
                        _meta[e.SkillId] = new SkillMeta
                        {
                            Name = TextClean.Plain(e.DisplayName, e.SkillId),
                            Kind = e.IsMove ? "move" : e.IsCombatItem ? "item" : "skill"
                        };
                        foreach (uint t in e.TargetIds) _openTargets.Add(t);
                    }
                    _session.OpenHeroAction(snap.CurrentActorId, options, canPass);
                    _openKey = key;
                    NoteOpened(snap, canPass);
                }
            }

            // A hero given away while acting changes hands once that action is done.
            _session.NoteTurn(snap.InCombat && IsHero(snap.FindActor(snap.CurrentActorId)) ? snap.CurrentActorId : 0);
            UpdateParty(snap);

            string sig = Signature(snap, key);
            if (sig != _signature)
            {
                _signature = sig;
                Revision++;
            }
        }

        /// <summary>Log lines for "my order did nothing" reports: a turn without Pass, and the same turn opened again without a phone order (the host may have used the mouse).</summary>
        private void NoteOpened(CombatSnapshot s, bool canPass)
        {
            var inv = CultureInfo.InvariantCulture;
            string mark = s.CurrentActorId.ToString(inv) + "|" + s.Round.ToString(inv) + "|" + s.Turn.ToString(inv);
            if (mark != _turnMark)
            {
                _turnMark = mark;
                _reopened = 0;
                if (!canPass) _log("turn of " + s.CurrentActorId.ToString(inv) + " opened, pass not possible");
                return;
            }
            _reopened++;
            if (_reopened <= 5 || _reopened % 50 == 0)
                _log("turn of " + s.CurrentActorId.ToString(inv) + " opened again without a phone order (" + _reopened.ToString(inv) + "), pass " + (canPass ? "possible" : "not possible"));
        }

        private void Forget()
        {
            _openKey = null;
            _meta.Clear();
            _openTargets.Clear();
        }

        /// <summary>Null unless a player-controlled hero is waiting for an order.</summary>
        private static string BuildKey(CombatSnapshot s, out List<HeroOption> options, out List<SkillSnapshot> entries, out bool canPass)
        {
            options = null;
            entries = null;
            canPass = false;
            if (!s.InCombat || !s.IsSelectState || !s.CurrentActorIsPlayerControlled) return null;
            var actor = s.FindActor(s.CurrentActorId);
            if (actor == null || !actor.Alive) return null;

            options = new List<HeroOption>();
            entries = new List<SkillSnapshot>();
            var sb = new StringBuilder(128);
            sb.Append(s.CurrentActorId.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(s.Round.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(s.Turn.ToString(CultureInfo.InvariantCulture)).Append('|');
            foreach (var sk in s.Skills)
            {
                if (sk == null || !sk.IsLegal || string.IsNullOrEmpty(sk.SkillId)) continue;
                if (sk.IsPass) { canPass = true; continue; }
                var sorted = new List<uint>(sk.TargetIds);
                sorted.Sort();
                sb.Append(sk.SkillId).Append(':');
                foreach (uint t in sorted) sb.Append(t.ToString(CultureInfo.InvariantCulture)).Append(',');
                sb.Append(';');

                var existing = options.Find(o => o.SkillId == sk.SkillId);
                if (existing == null)
                {
                    options.Add(new HeroOption { SkillId = sk.SkillId, TargetIds = new List<uint>(sk.TargetIds) });
                    entries.Add(sk);
                }
                else
                {
                    foreach (uint t in sk.TargetIds) if (!existing.TargetIds.Contains(t)) existing.TargetIds.Add(t);
                }
            }
            sb.Append(canPass ? "|pass" : "|nopass");
            return sb.ToString();
        }

        private void UpdateParty(CombatSnapshot s)
        {
            if (!s.InCombat) return;
            var heroes = new List<PartyHero>();
            var key = new StringBuilder();
            foreach (var a in s.Actors)
            {
                if (!IsHero(a)) continue;
                heroes.Add(new PartyHero
                {
                    Id = a.Id, Alive = a.Alive,
                    Name = TextClean.Plain(a.Name, TextClean.Plain(a.ClassName, "Hero " + a.Id)),
                    Cls = TextClean.Plain(a.ClassName)
                });
            }
            if (heroes.Count == 0) return;
            heroes.Sort((x, y) => x.Id.CompareTo(y.Id));
            foreach (var h in heroes) key.Append(h.Id.ToString(CultureInfo.InvariantCulture)).Append(',');
            string k = key.ToString();
            bool changed = k != _partyKey;
            bool first = _partyKey.Length == 0;
            Party = heroes; // names and alive flags stay fresh
            if (!changed) return;
            _partyKey = k;
            var names = new List<string>();
            foreach (var h in heroes) names.Add(h.Name);
            // Unassigned heroes belong to the host; a hero joining a known party goes to the player who lost one.
            var living = new List<uint>();
            foreach (var h in heroes) if (h.Alive) living.Add(h.Id);
            if (CountsAsParty == null || CountsAsParty()) _session.NoteParty(living);
            _session.AddNotice((first ? "Party: " : "The party changed: ") + string.Join(", ", names));
            _log("party " + (first ? "seen" : "changed") + ": " + k);
        }

        /// <summary>Everything a controller could see from the snapshot, as one comparable string.</summary>
        private static string Signature(CombatSnapshot s, string key)
        {
            if (!s.InCombat) return "idle";
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(256);
            sb.Append(s.IsSelectState ? 'S' : 'N').Append(s.Round.ToString(inv)).Append('/').Append(s.CurrentActorId.ToString(inv))
              .Append(s.CurrentActorIsPlayerControlled ? 'P' : 'A').Append('#');
            foreach (var a in s.Actors)
            {
                sb.Append(a.Id.ToString(inv)).Append(':').Append(a.Team.ToString(inv)).Append(':').Append(a.Rank.ToString(inv)).Append(':')
                  .Append(a.Position.ToString(inv)).Append(':').Append(a.Alive ? '1' : '0').Append(':')
                  .Append(Math.Round(a.Hp).ToString(inv)).Append('/').Append(Math.Round(a.HpMax).ToString(inv)).Append(':')
                  .Append(a.Stress.HasValue ? Math.Round(a.Stress.Value).ToString(inv) : "-").Append(':')
                  .Append(a.InParty ? '1' : '0').Append(a.Controller).Append(':').Append(a.Name).Append(':').Append(a.ClassName).Append(';');
            }
            sb.Append('#');
            foreach (uint id in s.TurnOrderIds) sb.Append(id.ToString(inv)).Append(',');
            sb.Append('#').Append(key);
            return sb.ToString();
        }
    }
}
