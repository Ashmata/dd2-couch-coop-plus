using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Decisions
{
    /// <summary>
    /// A tie-break roll on the Shared Screen. The clock here is the same one the controller page uses (TUMBLE and
    /// TIE_PAUSE in index.html), so both screens land together. The game acts only after <see cref="TotalMs"/>.
    /// </summary>
    public sealed class HostDice
    {
        /// <summary>One round: the die rolls, teeters and tips onto its number at <see cref="TumbleMs"/>.</summary>
        public const int TumbleMs = 2600, TiePauseMs = 1500, ReadMs = 3500;

        /// <summary>Nobody pressed Roll for this long: the dice roll by themselves, so the game never gets stuck.</summary>
        public const int AutoRollMs = 45000;

        /// <summary>The dice lie ready: any one player presses Roll. Until then <see cref="StartMs"/> is when they came out.</summary>
        public bool Waiting;

        public const int Frames = 40;

        /// <summary>Which picture to show. Evenly spaced: the slowing down is in the pictures (art/dice/render_dice.py).</summary>
        public static int Frame(float tumble)
        {
            return System.Math.Max(0, System.Math.Min(Frames - 1, (int)(tumble * Frames)));
        }

        public sealed class Die
        {
            public int Seat, Value;
            public string Name;
        }

        public string Title, WinnerText;
        public int WinnerSeat;
        public long StartMs;
        public List<List<Die>> Rounds = new List<List<Die>>();

        public static int TotalMs(int rounds) { return rounds * TumbleMs + (rounds - 1) * TiePauseMs + ReadMs; }

        /// <summary>Which round is showing at <paramref name="now"/>, how far its tumble is (0..1, 1 = landed) and whether it is the last.</summary>
        public void At(long now, out int round, out float tumble, out bool last)
        {
            long t = System.Math.Max(0, now - StartMs);
            round = (int)System.Math.Min(Rounds.Count - 1, t / (TumbleMs + TiePauseMs));
            tumble = System.Math.Min(1f, (t - round * (long)(TumbleMs + TiePauseMs)) / (float)TumbleMs);
            last = round == Rounds.Count - 1;
        }
    }
}
