using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using UnityEngine;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The tie-break dice in the middle of the game screen: the same pictures and timing as on the phones. The PNG
    /// sheets are made from the page's WebP ones (Unity cannot read WebP): 40 frames (8 x 5), and for each number the same
    /// grid with that number on the face that ends on top, read when a roll needs it.
    /// </summary>
    public sealed class DiceOverlay : IDisposable
    {
        private const float Cell = 360f, Slot = 250f, Height = 400f;
        // Centre of the resting die inside a cell (restBox in dice.json).
        private static readonly Vector2[] Centre = { new Vector2(0.338f, 0.603f), new Vector2(0.346f, 0.603f) };
        private readonly Texture2D[] _roll = new Texture2D[2];
        private readonly Dictionary<string, Texture2D> _num = new Dictionary<string, Texture2D>();
        private readonly Texture2D _glow;
        private HostDice _playing;
        private int _thrown, _revealed, _cast; // rounds whose throw and reveal sounds have been played

        /// <summary>Reads the pictures. Call while the game starts, so the first roll does not hitch.</summary>
        public DiceOverlay()
        {
            const int n = 128;
            _glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int i = 0; i < px.Length; i++)
            {
                float x = (i % n + 0.5f) * 2f / n - 1f, y = (i / n + 0.5f) * 2f / n - 1f, a = Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y));
                px[i] = new Color32(255, 255, 255, (byte)(255f * a * a));
            }
            _glow.SetPixels32(px);
            _glow.Apply(false, true);
            string[] v = { "a", "b" };
            for (int i = 0; i < 2; i++)
            {
                _roll[i] = Load("dice-" + v[i] + ".png");
            }
        }

        private Texture2D Number(int v, int value)
        {
            string file = "dice-" + (v == 0 ? "a-" : "b-") + value + ".png";
            Texture2D tex;
            if (!_num.TryGetValue(file, out tex)) _num[file] = tex = Load(file);
            return tex;
        }

        private void DropNumbers()
        {
            foreach (Texture2D x in _num.Values) if (x != null) UnityEngine.Object.Destroy(x);
            _num.Clear();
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
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                    if (!ImageConversion.LoadImage(tex, ms.ToArray(), true)) throw new InvalidDataException(file);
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
            if (dice == null && _playing != null) { _playing = null; DiceSound.Stop(); DropNumbers(); } // over, or called off mid-roll
            if (dice == null || dice.Rounds.Count == 0 || ev == null || ev.type != EventType.Repaint) return;
            int round;
            float tumble;
            bool last;
            bool step = dice.Stepwise, part = step && dice.Partial; // part: some dice of this round are thrown, others wait for their press
            bool rethrow = dice.Rethrow && !part; // a tie lies on the table, waiting for the tied players
            if (part) { round = dice.Thrown; tumble = 0f; last = false; }
            else if (rethrow) { round = dice.Thrown - 1; tumble = 1f; last = false; }
            else dice.At(dice.Waiting ? dice.StartMs : now, out round, out tumble, out last);
            var row = dice.Rounds[round];
            bool landed = tumble >= 1f;
            int frame = landed || PanelSettings.ReducedMotion ? HostDice.Frames - 1 : HostDice.Frame(tumble);
            // Seconds since this round's numbers appeared; the winner is named a moment after the numbers.
            float since = rethrow ? 10f : !landed ? 0f : dice.Thrown > 0 ? (now - dice.StartMs - HostDice.TumbleMs) / 1000f
                : (now - dice.StartMs - round * (long)(HostDice.TumbleMs + HostDice.TiePauseMs) - HostDice.TumbleMs) / 1000f;
            bool named = landed && last && since > 0.6f;
            if (!ReferenceEquals(dice, _playing)) 
            {
                _playing = dice;
                _thrown = _revealed = _cast = 0;
                // All numbers of this roll at once, behind the fade, so nothing hitches halfway.
                foreach (var r in dice.Rounds) foreach (HostDice.Die d in r) if (d.Value >= 1 && d.Value <= 20) Number(d.Seat % 2 == 1 ? 0 : 1, d.Value);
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

            Rect plate = Plate(dice.Rounds[0].Count, screen);
            Color old = GUI.color;
            try
            {
                // The game darkens while fate decides.
                GUI.color = new Color(0f, 0f, 0f, 0.6f * (dice.Waiting && !rethrow ? Mathf.Clamp01((now - dice.StartMs) / 350f) : 1f));
                GUI.DrawTexture(new Rect(0f, 0f, screen.x, screen.y), Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Box(plate, GUIContent.none, t.Frame);
                Text(dice.Title, t.Title, plate.center.x, plate.y + 20f);
                float first = plate.center.x - (row.Count - 1) * Slot / 2f, middle = plate.y + 180f;
                for (int i = 0; i < row.Count; i++)
                {
                    HostDice.Die die = row[i];
                    int v = die.Seat % 2 == 1 ? 0 : 1;
                    float x = first + i * Slot;
                    var cell = new Rect(x - Centre[v].x * Cell, middle - Centre[v].y * Cell, Cell, Cell);
                    // Each die tumbles from its own throw: one thrown earlier in this round already lies there with its number.
                    bool cast = step ? die.CastMs != 0 : !dice.Waiting || rethrow;
                    float turn = step && die.CastMs != 0 ? Mathf.Min(1f, (now - die.CastMs) / (float)HostDice.TumbleMs) : part ? 0f : tumble;
                    bool down = step ? cast && turn >= 1f : landed;
                    int face = down || PanelSettings.ReducedMotion ? HostDice.Frames - 1 : HostDice.Frame(turn);
                    float lain = step && cast ? (now - die.CastMs - HostDice.TumbleMs) / 1000f : since;
                    bool lost = named && die.Seat != dice.WinnerSeat;
                    if (named && !lost)
                    {
                        // Gold burst behind the winner, then a slow pulse.
                        float burst = Mathf.Clamp01((since - 0.6f) / 0.5f), r = Mathf.Lerp(120f, 250f, burst) + 10f * Mathf.Sin(since * 4f);
                        GUI.color = new Color(1f, 0.72f, 0.25f, 0.85f);
                        GUI.DrawTexture(new Rect(x - r, middle - r, 2f * r, 2f * r), _glow);
                    }
                    GUI.color = new Color(old.r, old.g, old.b, lost ? old.a * 0.4f : old.a);
                    GUI.DrawTextureWithTexCoords(cell, _roll[v], Uv(face, 8, 5));
                    if (cast && die.Value >= 1 && die.Value <= 20 && (down || !PanelSettings.ReducedMotion)) GUI.DrawTextureWithTexCoords(cell, Number(v, die.Value), Uv(face, 8, 5));
                    if (down && lain >= 0f && lain < 0.45f && !PanelSettings.ReducedMotion)
                    {
                        // White flash as the die lands.
                        float k = lain / 0.45f, r = Mathf.Lerp(70f, 230f, k);
                        GUI.color = new Color(1f, 0.95f, 0.8f, 1f - k);
                        GUI.DrawTexture(new Rect(x - r, middle - r, 2f * r, 2f * r), _glow);
                    }
                    GUI.color = old;
                    var name = new GUIContent(PanelTokens.ElideEnd(die.Name ?? "", PanelTokens.NameMaxChars) + (down ? " rolled " + die.Value : ""));
                    float w = t.BannerText.CalcSize(name).x, all = w + PanelTokens.BadgeSize + 8f;
                    D.Badge(t, new Rect(x - all / 2f, plate.y + 296f, PanelTokens.BadgeSize, PanelTokens.BadgeSize), die.Seat);
                    GUI.Label(new Rect(x - all / 2f + PanelTokens.BadgeSize + 8f, plate.y + 296f, w + 2f, PanelTokens.BadgeSize), name, t.BannerText);
                }
                if (step && dice.Waiting) { if (dice.HostPress == null && dice.Note != null) Text(dice.Note, t.BannerText, plate.center.x, plate.y + 346f); }
                else if (rethrow && !dice.MayRoll(Dd2CouchCoopPlus.Core.Session.HostSeat)) Text("Tie! Roll again on your phones.", t.BannerText, plate.center.x, plate.y + 346f);
                else if (!dice.Waiting) Text(!landed ? "The picks differ. Highest roll wins." : !last ? "Tie!" : named ? dice.WinnerText : "", t.BannerText, plate.center.x, plate.y + 346f);
            }
            finally { GUI.color = old; }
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
            UnityEngine.Object.Destroy(_glow);
            DropNumbers();
            foreach (Texture2D x in _roll) if (x != null) UnityEngine.Object.Destroy(x);
        }
    }
}
