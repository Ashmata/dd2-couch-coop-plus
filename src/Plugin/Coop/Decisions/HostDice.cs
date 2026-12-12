using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Decisions
{
    /// <summary>
    /// A tie-break roll on the Shared Screen. The clock here is the same one the controller page uses (TUMBLE and
    /// TIE_PAUSE in index.html), and each die's throw is worked out from the same key (<see cref="DiceTrack"/>), so
    /// both screens show the same tumble and land together. The game acts only after <see cref="TotalMs"/>.
    /// </summary>
    public sealed class HostDice
    {
        /// <summary>One round: the die is thrown, tumbles and lies still on its number at <see cref="TumbleMs"/>.</summary>
        public const int TumbleMs = 2600, TiePauseMs = 1500, ReadMs = 3500;

        /// <summary>Nobody pressed Roll for this long: the dice roll by themselves, so the game never gets stuck.</summary>
        public const int AutoRollMs = 45000;

        /// <summary>The dice lie ready: any one player presses Roll. Until then <see cref="StartMs"/> is when they came out.</summary>
        public bool Waiting;

        /// <summary>
        /// What this roll is called in every die's key (<see cref="DiceTrack.Key"/>): the decision's id as the phones
        /// know it ("d12"), so the Shared Screen and the phones work out the same throw for the same die.
        /// </summary>
        public string Key = "";

        public sealed class Die
        {
            public int Seat, Value;
            public string Name;
            /// <summary>When this die was thrown (<see cref="Stepwise"/> dice only); 0 = it still lies there.</summary>
            public long CastMs;
        }

        /// <summary>
        /// Decision dice: every die is thrown by a press (<see cref="Die.CastMs"/>), and a round is thrown
        /// (<see cref="Thrown"/> goes up) once all its dice are. A present player's press throws the dice of the players
        /// who are here; the die of a player who is away or played for is thrown by the host only ("Roll for Quinn";
        /// Ashmata, 2026-12-11). False = the Inn's dice: one press, every round in one go.
        /// </summary>
        public bool Stepwise;

        /// <summary>Stepwise: what the Shared Screen's button says and does right now ("Roll the dice", "Roll again", "Roll for Quinn"); null = no button.</summary>
        public string HostPress;
        /// <summary>Stepwise: the line shown instead of the button while the dice wait for a press that is not the host's.</summary>
        public string Note;

        /// <summary>Stepwise: some dice of the round being thrown are in the air or landed, and others still lie there.</summary>
        public bool Partial { get { return Thrown < Rounds.Count && Rounds[Thrown].Exists(d => d.CastMs != 0) && Rounds[Thrown].Exists(d => d.CastMs == 0); } }

        /// <summary>
        /// Rounds thrown so far, one press each (decision dice). 0 = the first throw has not happened, or every round
        /// is played in one go (the Inn's dice). After a tie the dice wait again (<see cref="Waiting"/> with
        /// Thrown &gt; 0) for one of the tied players to press Roll (play test 2026-12-10: the re-roll used to run by
        /// itself on the Shared Screen while the phones' prompt had closed).
        /// </summary>
        public int Thrown;

        /// <summary>Waiting for a tied player to roll again.</summary>
        public bool Rethrow { get { return Waiting && Thrown > 0 && Thrown < Rounds.Count; } }

        /// <summary>The seats whose die is thrown next: everyone for the first throw, the tied seats after a tie, minus the dice already thrown in that round.</summary>
        public List<int> NextSeats()
        {
            var list = new List<int>();
            int i = Thrown > 0 && Thrown < Rounds.Count ? Thrown : 0;
            if (Rounds.Count > 0) foreach (Die d in Rounds[i]) if (d.CastMs == 0) list.Add(d.Seat);
            return list;
        }

        /// <summary>Whether this seat's press throws: anyone for the first throw, only a tied player after a tie. (Not the whole rule for <see cref="Stepwise"/> dice: DecisionDirector.Roll.)</summary>
        public bool MayRoll(int seat) { return Waiting && (Thrown == 0 || NextSeats().Contains(seat)); }

        public string Title, WinnerText;
        public int WinnerSeat;
        public long StartMs;
        public List<List<Die>> Rounds = new List<List<Die>>();

        public static int TotalMs(int rounds) { return rounds * TumbleMs + (rounds - 1) * TiePauseMs + ReadMs; }

        /// <summary>Which round is showing at <paramref name="now"/>, how far its tumble is (0..1, 1 = landed) and whether it is the last.</summary>
        public void At(long now, out int round, out float tumble, out bool last)
        {
            long t = System.Math.Max(0, now - StartMs);
            if (Thrown > 0)
            {
                // One round per press: StartMs is when this round was thrown.
                round = System.Math.Min(Rounds.Count, Thrown) - 1;
                tumble = System.Math.Min(1f, t / (float)TumbleMs);
                last = round == Rounds.Count - 1;
                return;
            }
            round = (int)System.Math.Min(Rounds.Count - 1, t / (TumbleMs + TiePauseMs));
            tumble = System.Math.Min(1f, (t - round * (long)(TumbleMs + TiePauseMs)) / (float)TumbleMs);
            last = round == Rounds.Count - 1;
        }
    }
}
