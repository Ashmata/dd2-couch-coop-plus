using System;
using System.Collections.Generic;
using System.Linq;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Puts what the game reports about one attack (damage, crits, resists, healing, effects) into one line of the log:
    /// "Dismas used Wicked Slice: Cultist 7 damage (crit), resisted Bleed". Game-free.
    /// </summary>
    public sealed class HitLog
    {
        /// <summary>A line is written once nothing was added for this long, so it does not spoil the hit on the Shared Screen.</summary>
        public const int QuietMs = 1200, MaxText = 220;
        private readonly Action<string> _say;
        private readonly List<KeyValuePair<string, List<string>>> _who = new List<KeyValuePair<string, List<string>>>();
        private string _head;
        /// <summary>Lines of their own (a meltdown) waiting for the attack line they happened in.</summary>
        private readonly List<string> _after = new List<string>();
        private bool _open, _overTime;
        private long _at;

        public HitLog(Action<string> say) { _say = say; }

        /// <summary>Someone used a skill. Resists are reported just before this, everything else after.</summary>
        public void Skill(string who, string skill, long now)
        {
            if (_open && (_head != null || _overTime)) Write();
            _open = true;
            _head = who + (string.IsNullOrEmpty(skill) ? " acted" : " used " + skill);
            _at = now;
        }

        /// <param name="overTime">Bleed, blight and burn at the start of a turn: not part of anyone's attack.</param>
        public void Part(string who, string text, bool overTime, long now)
        {
            if (string.IsNullOrEmpty(who) || string.IsNullOrEmpty(text)) return;
            if (_open && overTime != _overTime && (overTime || _head == null)) Write();
            if (!_open) { _open = true; _overTime = overTime; }
            _at = now;
            int i = _who.FindIndex(x => x.Key == who);
            if (i < 0) { i = _who.Count; _who.Add(new KeyValuePair<string, List<string>>(who, new List<string>())); }
            _who[i].Value.Add(text);
        }

        public void Update(long now) { if (_open && now - _at >= QuietMs) Write(); }

        /// <summary>
        /// A hero broke under stress: "Vann has a Meltdown!" as a log line of its own (phones look for it at the start of a
        /// line). If an attack line is still being gathered, it comes right after that line, so the order reads true.
        /// </summary>
        public void Meltdown(string who, long now)
        {
            if (string.IsNullOrEmpty(who)) return;
            string line = who + " has a Meltdown!";
            if (_open) { _after.Add(line); _at = now; }
            else _say(line);
        }

        private void Write()
        {
            string what = string.Join("; ", _who.Select(x => x.Key + " " + string.Join(", ", x.Value.ToArray())).ToArray());
            string text = _head == null ? what : what.Length == 0 ? _head : _head + ": " + what;
            _open = _overTime = false;
            _head = null;
            _who.Clear();
            if (text.Length > 0) _say(text.Length > MaxText ? text.Substring(0, MaxText - 3) + "..." : text);
            if (_after.Count > 0) { var later = _after.ToArray(); _after.Clear(); foreach (string x in later) _say(x); }
        }
    }
}
