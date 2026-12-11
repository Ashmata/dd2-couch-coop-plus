using System.Collections.Generic;
using System.Linq;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// What each player is pointing at, by a name every screen knows ("unit:12"), so each can be drawn in the player's
    /// colour. A mark goes when the player points elsewhere, after a while, or when the moment it belonged to is over. Game-free.
    /// </summary>
    public sealed class Pointers
    {
        public const int KeepMs = 12000, MaxName = 140;

        private sealed class Mark { public string Name; public long Until; }

        private readonly SortedDictionary<int, Mark> _marks = new SortedDictionary<int, Mark>();
        private readonly SortedDictionary<int, string> _rooms = new SortedDictionary<int, string>();
        private string _moment = "";

        public int Rev { get; private set; }

        /// <summary>The skill selected on the Shared Screen, so the other controllers can follow along; "" = none.</summary>
        public string Picked { get; private set; } = "";
        public void Pick(string skill) { if (skill != Picked) { Picked = skill; Rev++; } }

        public void Point(int seat, string name, long now)
        {
            bool good = !string.IsNullOrEmpty(name) && name.Length <= MaxName && name.IndexOf(':') > 0;
            Mark m;
            if (!good) { if (_marks.Remove(seat)) Rev++; return; }
            if (!_marks.TryGetValue(seat, out m)) _marks[seat] = m = new Mark();
            m.Until = now + KeepMs;
            if (m.Name == name) return;
            m.Name = name;
            Rev++;
        }

        /// <summary>Which shop or room a player has open on the phone ("Trainer"); empty = none.</summary>
        public void Enter(int seat, string room)
        {
            string was;
            _rooms.TryGetValue(seat, out was);
            room = room != null && room.Length <= 30 ? TextClean.Plain(room) : "";
            if ((was ?? "") == room) return;
            if (room == "") _rooms.Remove(seat); else _rooms[seat] = room;
            Rev++;
        }

        public IEnumerable<KeyValuePair<int, string>> Rooms { get { return _rooms; } }
        public string At(int seat) { Mark m; return _marks.TryGetValue(seat, out m) ? m.Name : null; }

        /// <param name="moment">Changes with every turn and every vote: marks never carry over.</param>
        public void Update(long now, string moment)
        {
            bool over = moment != _moment;
            _moment = moment;
            foreach (int seat in _marks.Where(kv => over || now >= kv.Value.Until).Select(kv => kv.Key).ToArray()) { _marks.Remove(seat); Rev++; }
        }

        /// <summary>Name, then the seats pointing at it.</summary>
        public List<KeyValuePair<string, List<int>>> All()
        {
            return _marks.GroupBy(kv => kv.Value.Name, kv => kv.Key).Select(g => new KeyValuePair<string, List<int>>(g.Key, g.ToList())).ToList();
        }

        public string Json()
        {
            var j = new JsonOut();
            j.Obj().Str("type", "at").Key("marks").Arr();
            foreach (var kv in _marks) j.Obj().Num("seat", kv.Key).Str("name", kv.Value.Name).EndObj();
            j.EndArr().Key("rooms").Arr();
            foreach (var kv in _rooms) j.Obj().Num("seat", kv.Key).Str("room", kv.Value).EndObj();
            return j.EndArr().Str("picked", Picked).EndObj().ToString();
        }
    }
}
