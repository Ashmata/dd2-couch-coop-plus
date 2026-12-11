using System;
using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Core;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>Mouse and keyboard of the PC. The real one is PcInput. Main thread only.</summary>
    public interface IPcInput
    {
        /// <summary>The game's window is in front.</summary>
        bool Ready { get; }
        /// <summary>The F8 panel is on screen: it lets people in, so guests may not click while it is.</summary>
        bool PanelOpen { get; }
        void Move(int dx, int dy);
        void Wheel(int notches);
        /// <summary>False when the key does not exist or may not be pressed now.</summary>
        bool Press(string key, bool down);
    }

    /// <summary>
    /// The touchpad and driving buttons on the phones: the host's always, the guests' when the host allows it. A phone says
    /// about 20 times a second which buttons are held; when it goes quiet (lost connection, locked screen) its buttons are let go.
    /// The PC has one mouse, so this also remembers whose click it was. Game-free.
    /// </summary>
    public sealed class PcRemote
    {
        /// <summary>Buttons are let go after this long without a word; a tap is held at least this long so the game sees it.</summary>
        public const int QuietMs = 700, TapMs = 80, MaxMove = 600;
        /// <summary>The game acts on a click a few frames after it.</summary>
        public const int ClickMs = 300;

        private sealed class Hand
        {
            public readonly Dictionary<string, long> Down = new Dictionary<string, long>(); // button -> earliest release
            public HashSet<string> Held = new HashSet<string>();
            public long HeardAt;
        }

        private readonly IPcInput _pc;
        private readonly Dictionary<int, Hand> _hands = new Dictionary<int, Hand>();
        private int _clicker, _mover;
        private long _clickAt, _moveAt;

        public PcRemote(IPcInput pc) { _pc = pc; }

        /// <summary>The host's choice on the F8 panel.</summary>
        public bool GuestsMay;

        public bool May(int seat) { return seat == Session.HostSeat || seat > 0 && GuestsMay; }

        public bool PanelOpen { get { return _pc.PanelOpen; } }

        /// <summary>Whose click the game is seeing now. The host's, unless a guest's phone clicked within the last <paramref name="ms"/>.</summary>
        public int Clicker(long now, int ms = ClickMs) { return _clicker > 0 && now - _clickAt <= ms ? _clicker : Session.HostSeat; }

        /// <summary>Who moved the mouse from a phone in the last seconds; otherwise the host.</summary>
        public int Mover(long now) { return _mover > 0 && now - _moveAt <= 3000 ? _mover : Session.HostSeat; }

        private static string Get(Dictionary<string, string> m, string key) { string v; return m.TryGetValue(key, out v) && v != null && v.Length <= 64 ? v : ""; }

        private static int Number(Dictionary<string, string> m, string key, int max)
        {
            int n;
            return int.TryParse(Get(m, key), out n) ? Math.Max(-max, Math.Min(max, n)) : 0;
        }

        private static bool Drives(string key) { return key == "w" || key == "a" || key == "s" || key == "d"; }

        /// <summary>False = the game is not in front on the PC, so nothing was done.</summary>
        public bool Handle(int seat, Dictionary<string, string> m, long now)
        {
            Hand hand;
            if (!_hands.TryGetValue(seat, out hand)) _hands[seat] = hand = new Hand();
            hand.HeardAt = now;
            if (!May(seat) || !_pc.Ready) { Release(hand, now, true); return false; }
            int dx = Number(m, "dx", MaxMove), dy = Number(m, "dy", MaxMove), wheel = Number(m, "wheel", 5);
            if (dx != 0 || dy != 0) { _pc.Move(dx, dy); _mover = seat; _moveAt = now; }
            if (wheel != 0) _pc.Wheel(wheel);
            hand.Held = new HashSet<string>(Get(m, "keys").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (string key in hand.Held.Concat(Get(m, "tap").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).Distinct().Take(8).ToArray())
            {
                if (hand.Down.ContainsKey(key) || seat != Session.HostSeat && !Drives(key) && _pc.PanelOpen) continue;
                // Two people can hold the same button: the game sees it once.
                if (!IsDown(key) && !_pc.Press(key, true)) continue;
                hand.Down[key] = now + TapMs;
                if (!Drives(key)) { _clicker = seat; _clickAt = now; }
            }
            Release(hand, now, false);
            return true;
        }

        private bool IsDown(string key) { return _hands.Values.Any(h => h.Down.ContainsKey(key)); }

        public void Update(long now)
        {
            foreach (var kv in _hands)
            {
                if (kv.Value.Down.Count == 0) continue;
                if (kv.Key == _clicker && kv.Value.Down.Keys.Any(k => !Drives(k))) _clickAt = now; // still holding: a drag is one click
                Release(kv.Value, now, now - kv.Value.HeardAt >= QuietMs || !_pc.Ready || !May(kv.Key));
            }
        }

        private void Release(Hand hand, long now, bool all)
        {
            if (all) hand.Held.Clear();
            foreach (string key in hand.Down.Where(kv => all || !hand.Held.Contains(kv.Key) && now >= kv.Value).Select(kv => kv.Key).ToArray())
            {
                hand.Down.Remove(key);
                if (!IsDown(key)) _pc.Press(key, false);
            }
        }
    }
}
