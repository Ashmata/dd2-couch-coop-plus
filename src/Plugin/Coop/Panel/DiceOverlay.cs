using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using UnityEngine;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The dice in the middle of the game screen: one real d20 per player, drawn live. Every face carries its number
    /// (dice/faces.png: twenty face pictures, baked by art/dice/bake_dice.py), and each picture is laid onto its triangle
    /// of the turning die. Where a die is and how it is turned comes from <see cref="DiceTrack"/>, the same sums the
    /// controller page uses, so the Shared Screen and every phone show the same throw and the same resting die.
    /// The dice stand in one row in seat order, each in a fixed place for the whole roll: after a tie only the tied dice
    /// are thrown again, the others stay where they landed, dimmed. No glow anywhere: the winner gets one crisp ring in
    /// the player's colour and the others dim.
    /// </summary>
    public sealed class DiceOverlay : IDisposable
    {
        private const float Slot = 250f, Height = 400f, Radius = 80f, DieY = 176f;
        private const float Unit = 100f; // a face is drawn in hundredths of a die radius, so its rectangle is not tiny
        private readonly Texture2D _faces, _disc, _ring;
        private readonly Dictionary<string, DiceTrack.Throw> _throws = new Dictionary<string, DiceTrack.Throw>();
        private HostDice _playing;
        private int _thrown, _revealed, _cast; // rounds whose throw and reveal sounds have been played

        /// <summary>Reads the pictures. Call while the game starts, so the first roll does not hitch.</summary>
        public DiceOverlay()
        {
            _faces = Load("faces.png");
            // A filled circle (the die's shadow on the plate) and a ring (around the winner), both with hard edges one pixel soft.
            const int n = 256;
            _disc = Shape(n, d => Mathf.Clamp01(n / 2f - 1f - d + 0.5f));
            _ring = Shape(n, d => Mathf.Clamp01(n / 2f - 1f - d + 0.5f) * Mathf.Clamp01(d - (n / 2f - 8f) + 0.5f));
        }

        private static Texture2D Shape(int n, Func<float, float> alpha)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            for (int i = 0; i < px.Length; i++)
            {
                float x = i % n + 0.5f - n / 2f, y = i / n + 0.5f - n / 2f;
                px[i] = new Color32(255, 255, 255, (byte)(255f * alpha(Mathf.Sqrt(x * x + y * y))));
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D Load(string file)
        {
            Assembly asm = typeof(DiceOverlay).Assembly;
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.EndsWith(".Panel.dice." + file, StringComparison.Ordinal)) continue;
                using (Stream st = asm.GetManifestResourceStream(name))
                using (var ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    // With smaller copies of itself (mipmaps): the faces are drawn at every size and angle, and stay clean.
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
                    if (!ImageConversion.LoadImage(tex, ms.ToArray(), false)) throw new InvalidDataException(file);
                    tex.Apply(true, true);
                    return tex;
                }
            }
            throw new FileNotFoundException(file);
        }

        /// <summary>Where the plate with the Roll button is (in panel units); null when there is nothing to press.</summary>
        public Rect? Pressable { get; private set; }

        private static Rect Plate(int dice, Vector2 screen)
        {
            float width = Mathf.Max(620f, dice * Slot + 120f);
            return new Rect(Mathf.Floor((screen.x - width) / 2f), Mathf.Floor((screen.y - Height) / 2f), width, Height);
        }

        /// <summary>True when the Roll button was pressed.</summary>
        public bool Draw(PanelTheme t, HostDice dice, long now, Vector2 screen)
        {
            bool wait = dice != null && dice.Waiting && dice.Rounds.Count > 0;
            Pressable = wait ? Plate(dice.Rounds[0].Count, screen) : (Rect?)null;
            DrawDice(t, dice, now, screen);
            // The button is there when the host's press throws something: the dice of the players who are here ("Roll the
            // dice", after a tie "Roll again" when the host is tied), or the die of a player who is away ("Roll for Quinn").
            string press = !wait ? null : dice.Stepwise ? dice.HostPress
                : dice.MayRoll(Dd2CouchCoopPlus.Core.Session.HostSeat) ? (dice.Rethrow ? "Roll again" : "Roll the dice") : null;
            if (press == null) return false;
            Rect p = Pressable.Value;
            float w = Mathf.Max(260f, t.Primary.CalcSize(new GUIContent(press)).x + 40f);
            return GUI.Button(new Rect(p.center.x - w / 2f, p.y + 334f, w, 46f), press, t.Primary);
        }

        private void DrawDice(PanelTheme t, HostDice dice, long now, Vector2 screen)
        {
            Event ev = Event.current;
            if (dice == null && _playing != null) { _playing = null; DiceSound.Stop(); _throws.Clear(); } // over, or called off mid-roll
            if (dice == null || dice.Rounds.Count == 0 || ev == null || ev.type != EventType.Repaint) return;
            int round;
            float tumble;
            bool last;
            bool step = dice.Stepwise, part = step && dice.Partial; // part: some dice of this round are thrown, others wait for their press
            bool rethrow = dice.Rethrow && !part; // a tie lies on the table, waiting for the tied players
            if (part) { round = dice.Thrown; tumble = 0f; last = false; }
            else if (rethrow) { round = dice.Thrown - 1; tumble = 1f; last = false; }
            else dice.At(dice.Waiting ? dice.StartMs : now, out round, out tumble, out last);
            bool landed = tumble >= 1f;
            // Seconds since this round's numbers appeared; the winner is named a moment after the numbers.
            float since = rethrow ? 10f : !landed ? 0f : dice.Thrown > 0 ? (now - dice.StartMs - HostDice.TumbleMs) / 1000f
                : (now - dice.StartMs - round * (long)(HostDice.TumbleMs + HostDice.TiePauseMs) - HostDice.TumbleMs) / 1000f;
            bool named = landed && last && since > 0.6f;
            if (!ReferenceEquals(dice, _playing))
            {
                _playing = dice;
                _thrown = _revealed = _cast = 0;
                _throws.Clear();
            }
            if (step)
            {
                // One rattle per press, also when it throws only some of the dice.
                int cast = 0;
                foreach (var r in dice.Rounds) foreach (HostDice.Die d in r) if (d.CastMs != 0) cast++;
                if (cast > _cast) { _cast = cast; DiceSound.Roll(); }
            }
            else if (!dice.Waiting && _thrown <= round) { _thrown = round + 1; DiceSound.Roll(); }
            if (landed && _revealed <= round) { _revealed = round + 1; DiceSound.Reveal(!last); }

            // The round being thrown or waited for. After a tie, whoever is not in it is out: their die stays, dimmed.
            int active = dice.Waiting ? Math.Min(dice.Thrown, dice.Rounds.Count - 1) : round;
            var seats = new List<HostDice.Die>(dice.Rounds[0]);
            seats.Sort((p, q) => p.Seat.CompareTo(q.Seat)); // seat order, as on the phones
            Rect plate = Plate(seats.Count, screen);
            Color old = GUI.color;
            Matrix4x4 oldMatrix = GUI.matrix;
            try
            {
                // The game darkens while fate decides.
                GUI.color = new Color(0f, 0f, 0f, 0.6f * (dice.Waiting && !rethrow ? Mathf.Clamp01((now - dice.StartMs) / 350f) : 1f));
                GUI.DrawTexture(new Rect(0f, 0f, screen.x, screen.y), Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Box(plate, GUIContent.none, t.Frame);
                Text(dice.Title, t.Title, plate.center.x, plate.y + 20f);
                float first = plate.center.x - (seats.Count - 1) * Slot / 2f, middle = plate.y + DieY;
                for (int i = 0; i < seats.Count; i++)
                {
                    int seat = seats[i].Seat;
                    float x = first + i * Slot;
                    // The die this seat shows: its throw of the active round, else its last one (a tie lies there until it
                    // is thrown again), else the die still lies there unthrown.
                    HostDice.Die die = null;
                    int of = -1;
                    for (int r = Math.Min(active, dice.Rounds.Count - 1); r >= 0 && die == null; r--)
                    {
                        HostDice.Die d = dice.Rounds[r].Find(q => q.Seat == seat);
                        if (d != null && (step ? d.CastMs != 0 : !dice.Waiting)) { die = d; of = r; }
                    }
                    float turn = die == null ? 0f : PanelSettings.ReducedMotion ? 1f
                        : step ? Mathf.Clamp01((now - die.CastMs) / (float)HostDice.TumbleMs) : of == round ? tumble : 1f;
                    bool down = die != null && turn >= 1f;
                    bool isOut = active > 0 && !dice.Rounds[active].Exists(q => q.Seat == seat);
                    bool lost = named && seat != dice.WinnerSeat;
                    float alpha = die == null ? 0.6f : lost || isOut && !named ? 0.45f : 1f;
                    DiceTrack.Pose pose = die == null || die.Value < 1 || die.Value > 20 ? DiceTrack.Lying(dice.Key + "|" + seat)
                        : DiceTrack.At(ThrowOf(DiceTrack.Key(dice.Key, of, seat, die.Value), die.Value), turn);
                    DrawDie(pose, x, middle, Radius, alpha, old, oldMatrix);
                    if (named && !lost)
                    {
                        // The winner: one crisp ring in the player's colour.
                        float r = Radius * 1.2f;
                        GUI.color = PanelTheme.Col(T.SeatColour(seat)) * old;
                        GUI.DrawTexture(new Rect(x - r, middle - r, 2f * r, 2f * r), _ring);
                    }
                    GUI.color = new Color(old.r, old.g, old.b, lost ? old.a * 0.55f : old.a);
                    var name = new GUIContent(PanelTokens.ElideEnd(seats[i].Name ?? "", PanelTokens.NameMaxChars) + (down ? " rolled " + die.Value : ""));
                    float w = t.BannerText.CalcSize(name).x, all = w + PanelTokens.BadgeSize + 8f;
                    D.Badge(t, new Rect(x - all / 2f, plate.y + 296f, PanelTokens.BadgeSize, PanelTokens.BadgeSize), seat);
                    GUI.Label(new Rect(x - all / 2f + PanelTokens.BadgeSize + 8f, plate.y + 296f, w + 2f, PanelTokens.BadgeSize), name, t.BannerText);
                    GUI.color = old;
                }
                if (step && dice.Waiting) { if (dice.HostPress == null && dice.Note != null) Text(dice.Note, t.BannerText, plate.center.x, plate.y + 346f); }
                else if (rethrow && !dice.MayRoll(Dd2CouchCoopPlus.Core.Session.HostSeat)) Text("Tie! Roll again on your phones.", t.BannerText, plate.center.x, plate.y + 346f);
                else if (!dice.Waiting) Text(!landed ? "The picks differ. Highest roll wins." : !last ? "Tie!" : named ? dice.WinnerText : "", t.BannerText, plate.center.x, plate.y + 346f);
            }
            finally { GUI.color = old; GUI.matrix = oldMatrix; }
        }

        private DiceTrack.Throw ThrowOf(string key, int value)
        {
            DiceTrack.Throw th;
            if (!_throws.TryGetValue(key, out th)) _throws[key] = th = DiceTrack.Make(key, value);
            return th;
        }

        /// <summary>
        /// One die, its resting place at (cx, cy), radius in panel units. The same drawing as drawDie on the page: a dark
        /// shadow, then every face that looks at us: its picture sheared onto its triangle, darker the less it faces the candle.
        /// </summary>
        private void DrawDie(DiceTrack.Pose pose, float cx, float cy, float radius, float alpha, Color tint, Matrix4x4 outer)
        {
            double[] m = pose.M;
            float size = radius * (float)pose.S, x0 = cx + (float)pose.X * radius, y0 = cy - (float)pose.Y * radius;
            float sr = 0.9f * radius, sx = x0 + (0.06f + 0.3f * (float)pose.H) * radius, sy = y0 + (0.08f + 0.3f * (float)pose.H) * radius;
            GUI.color = new Color(0f, 0f, 0f, 0.5f / (1f + 1.5f * (float)pose.H) * alpha * tint.a);
            GUI.DrawTexture(new Rect(sx - sr, sy - sr, 2f * sr, 2f * sr), _disc);
            float span = (float)DiceTrack.Span * Unit;
            var where = new Rect(-span / 2f, -span / 2f - (float)DiceTrack.Lift * Unit, span, span);
            for (int n = 0; n < 20; n++)
            {
                DiceTrack.Face f = DiceTrack.Faces[n];
                double nz = m[6] * f.Normal[0] + m[7] * f.Normal[1] + m[8] * f.Normal[2];
                if (nz <= 0.01) continue; // it faces away
                double nx = m[0] * f.Normal[0] + m[1] * f.Normal[1] + m[2] * f.Normal[2], ny = m[3] * f.Normal[0] + m[4] * f.Normal[1] + m[5] * f.Normal[2];
                float lit = (float)DiceTrack.Lit(nx * DiceTrack.Light[0] + ny * DiceTrack.Light[1] + nz * DiceTrack.Light[2]);
                // From here on one unit is a hundredth of a die radius on this face: x along the numeral, y DOWN it.
                Matrix4x4 to = Matrix4x4.identity;
                float k = size / Unit;
                to.m00 = k * (float)(m[0] * f.Right[0] + m[1] * f.Right[1] + m[2] * f.Right[2]);
                to.m10 = -k * (float)(m[3] * f.Right[0] + m[4] * f.Right[1] + m[5] * f.Right[2]);
                to.m01 = -k * (float)(m[0] * f.Up[0] + m[1] * f.Up[1] + m[2] * f.Up[2]);
                to.m11 = k * (float)(m[3] * f.Up[0] + m[4] * f.Up[1] + m[5] * f.Up[2]);
                to.m03 = x0 + size * (float)(m[0] * f.Mid[0] + m[1] * f.Mid[1] + m[2] * f.Mid[2]);
                to.m13 = y0 - size * (float)(m[3] * f.Mid[0] + m[4] * f.Mid[1] + m[5] * f.Mid[2]);
                GUI.matrix = outer * to;
                GUI.color = new Color(lit * tint.r, lit * tint.g, lit * tint.b, alpha * tint.a);
                GUI.DrawTextureWithTexCoords(where, _faces, Uv(n, 5, 4));
            }
            GUI.matrix = outer;
            GUI.color = tint;
        }

        private static void Text(string text, GUIStyle style, float centreX, float y)
        {
            var c = new GUIContent(text ?? "");
            Vector2 size = style.CalcSize(c);
            GUI.Label(new Rect(Mathf.Floor(centreX - size.x / 2f), y, size.x + 2f, Mathf.Max(28f, size.y)), c, style);
        }

        /// <summary>Cells count left to right, then top to bottom; Unity's picture coordinates start at the bottom.</summary>
        private static Rect Uv(int cell, int cols, int rows)
        {
            return new Rect((cell % cols) / (float)cols, 1f - (cell / cols + 1) / (float)rows, 1f / cols, 1f / rows);
        }

        public void Dispose()
        {
            foreach (Texture2D x in new[] { _faces, _disc, _ring }) if (x != null) UnityEngine.Object.Destroy(x);
        }
    }
}
