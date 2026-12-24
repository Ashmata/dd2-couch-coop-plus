using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf = System.Windows.Media;

// Just enough of Unity's IMGUI, drawn with WPF, for the panel's own code to run outside the game. Only what that code uses.
namespace UnityEngine
{
    public struct Vector2 { public float x, y; public Vector2(float a, float b) { x = a; y = b; } public static Vector2 zero { get { return new Vector2(); } } }
    public struct Vector3 { public float x, y, z; public Vector3(float a, float b, float c) { x = a; y = b; z = c; } }
    /// <summary>Only the 2D part the panel uses: x' = m00 x + m01 y + m03, y' = m10 x + m11 y + m13.</summary>
    public struct Matrix4x4
    {
        public float m00, m01, m03, m10, m11, m13;
        public static Matrix4x4 identity { get { return new Matrix4x4 { m00 = 1f, m11 = 1f }; } }
        public static Matrix4x4 Scale(Vector3 v) { return new Matrix4x4 { m00 = v.x, m11 = v.y }; }
        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b)
        {
            return new Matrix4x4 { m00 = a.m00 * b.m00 + a.m01 * b.m10, m01 = a.m00 * b.m01 + a.m01 * b.m11, m03 = a.m00 * b.m03 + a.m01 * b.m13 + a.m03,
                                   m10 = a.m10 * b.m00 + a.m11 * b.m10, m11 = a.m10 * b.m01 + a.m11 * b.m11, m13 = a.m10 * b.m03 + a.m11 * b.m13 + a.m13 };
        }
    }
    public static class ImageConversion
    {
        public static bool LoadImage(Texture2D t, byte[] data, bool markNonReadable)
        {
            var b = new FormatConvertedBitmap(BitmapFrame.Create(new System.IO.MemoryStream(data), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
            int w = b.PixelWidth, h = b.PixelHeight;
            var raw = new byte[w * h * 4];
            b.CopyPixels(raw, w * 4, 0);
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[(h - 1 - i / w) * w + i % w] = new Color32(raw[i * 4 + 2], raw[i * 4 + 1], raw[i * 4], raw[i * 4 + 3]);
            t.width = w; t.height = h;
            t.SetPixels32(px);
            return true;
        }
    }
    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float a, float b, float w, float h) { x = a; y = b; width = w; height = h; }
        public float xMax { get { return x + width; } }
        public float yMax { get { return y + height; } }
        public Vector2 center { get { return new Vector2(x + width / 2f, y + height / 2f); } }
        public bool Overlaps(Rect o) { return o.xMax > x && o.x < xMax && o.yMax > y && o.y < yMax; }
        public bool Contains(Vector2 p) { return p.x >= x && p.x < xMax && p.y >= y && p.y < yMax; }
    }
    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color white { get { return new Color(1f, 1f, 1f); } }
        public static Color operator *(Color p, Color q) { return new Color(p.r * q.r, p.g * q.g, p.b * q.b, p.a * q.a); }
    }
    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static implicit operator Color(Color32 c) { return new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f); }
    }
    public static class Mathf
    {
        public static float Floor(float v) { return (float)Math.Floor(v); }
        public static float Sqrt(float v) { return (float)Math.Sqrt(v); }
        public static float Ceil(float v) { return (float)Math.Ceiling(v); }
        public static int FloorToInt(float v) { return (int)Math.Floor(v); }
        public static float Max(float a, float b) { return Math.Max(a, b); }
        public static int Max(int a, int b) { return Math.Max(a, b); }
        public static float Min(float a, float b) { return Math.Min(a, b); }
        public static int Min(int a, int b) { return Math.Min(a, b); }
        public static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
        public static float Clamp01(float v) { return Clamp(v, 0f, 1f); }
        public static int RoundToInt(float v) { return (int)Math.Round(v); }
        public static float SmoothStep(float a, float b, float t) { t = Clamp01(t); t = t * t * (3f - 2f * t); return a + (b - a) * t; }
    }
    public static class Time { public static float unscaledTime = 100f; public static int frameCount = 1; }
    public enum EventType { Layout, Repaint, MouseDown }
    public sealed class Event { public static Event current = new Event(); public EventType type; public Vector2 mousePosition = new Vector2(-999f, -999f); public void Use() { } }
    public sealed class ExitGUIException : Exception { }
    public enum HideFlags { HideAndDontSave }
    public enum FilterMode { Point, Bilinear, Trilinear }
    public enum TextureWrapMode { Repeat, Clamp }
    public enum TextureFormat { RGBA32 }
    public enum ScaleMode { ScaleToFit }
    public enum TextAnchor { UpperLeft, MiddleLeft, MiddleCenter, MiddleRight }
    public enum TextClipping { Clip }
    public enum FontStyle { Normal, Bold }
    public class Object { public string name; public HideFlags hideFlags; public static void Destroy(Object o) { } }
    public sealed class Font : Object
    {
        public bool dynamic = true;
        public Wpf.FontFamily Family;
        public bool HasCharacter(char c) { return true; }
        public static string[] GetOSInstalledFontNames() { return new[] { "Georgia" }; }
        public static Font CreateDynamicFontFromOSFont(string name, int size) { return new Font { name = name, Family = new Wpf.FontFamily(name) }; }
    }
    public static class Resources
    {
        public static readonly List<Font> Fonts = new List<Font>();
        public static T[] FindObjectsOfTypeAll<T>() where T : Object { return Fonts.ConvertAll(f => (T)(Object)f).ToArray(); }
        public static Object[] FindObjectsOfTypeAll(Type t) { return new Object[0]; }
    }
    public sealed class Texture2D : Object
    {
        public int width, height;
        public FilterMode filterMode = FilterMode.Bilinear;
        public TextureWrapMode wrapMode;
        public Color32[] Px; // rows run bottom-up, as in Unity
        private readonly Dictionary<uint, BitmapSource> _tinted = new Dictionary<uint, BitmapSource>();
        public static readonly Texture2D whiteTexture = White();
        private static Texture2D White() { var t = new Texture2D(1, 1, TextureFormat.RGBA32, false); t.SetPixels32(new[] { new Color32(255, 255, 255, 255) }); return t; }
        public Texture2D(int w, int h, TextureFormat f, bool mip) { width = w; height = h; }
        public void SetPixels32(Color32[] px) { Px = px; }
        public void Apply(bool a, bool b) { }
        private readonly Dictionary<string, BitmapSource> _parts = new Dictionary<string, BitmapSource>();
        public BitmapSource Part(Rect uv, Color c)
        {
            int x0 = Mathf.RoundToInt(uv.x * width), w = Mathf.RoundToInt(uv.width * width), h = Mathf.RoundToInt(uv.height * height), y0 = height - Mathf.RoundToInt(uv.y * height) - h;
            byte r = (byte)(255 * Mathf.Clamp01(c.r)), g = (byte)(255 * Mathf.Clamp01(c.g)), b = (byte)(255 * Mathf.Clamp01(c.b)), a = (byte)(255 * Mathf.Clamp01(c.a));
            string key = x0 + "," + y0 + "," + w + "," + h + "," + r + "," + g + "," + b + "," + a;
            BitmapSource s;
            if (_parts.TryGetValue(key, out s)) return s;
            var raw = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color32 p = Px[(height - 1 - (y0 + y)) * width + x0 + x];
                    int i = (y * w + x) * 4;
                    raw[i] = (byte)(p.b * b / 255); raw[i + 1] = (byte)(p.g * g / 255); raw[i + 2] = (byte)(p.r * r / 255); raw[i + 3] = (byte)(p.a * a / 255);
                }
            return _parts[key] = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, raw, w * 4);
        }
        public BitmapSource Tinted(Color c)
        {
            byte r = (byte)(255 * Mathf.Clamp01(c.r)), g = (byte)(255 * Mathf.Clamp01(c.g)), b = (byte)(255 * Mathf.Clamp01(c.b)), a = (byte)(255 * Mathf.Clamp01(c.a));
            uint key = (uint)(r << 24 | g << 16 | b << 8 | a);
            BitmapSource s;
            if (_tinted.TryGetValue(key, out s)) return s;
            var raw = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    Color32 p = Px[(height - 1 - y) * width + x];
                    int i = (y * width + x) * 4;
                    raw[i] = (byte)(p.b * b / 255); raw[i + 1] = (byte)(p.g * g / 255); raw[i + 2] = (byte)(p.r * r / 255); raw[i + 3] = (byte)(p.a * a / 255);
                }
            return _tinted[key] = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, raw, width * 4);
        }
    }
    public sealed class RectOffset { public int left, right, top, bottom; public RectOffset() { } public RectOffset(int l, int r, int t, int b) { left = l; right = r; top = t; bottom = b; } }
    public sealed class GUIStyleState { public Texture2D background; public Color textColor; }
    public sealed class GUIContent { public static readonly GUIContent none = new GUIContent(); public string text = ""; public GUIContent() { } public GUIContent(string t) { text = t; } }
    public sealed class GUIStyle
    {
        public static readonly GUIStyle none = new GUIStyle();
        public GUIStyle() { }
        public GUIStyle(GUIStyle o)
        {
            normal = new GUIStyleState { background = o.normal.background, textColor = o.normal.textColor };
            font = o.font; fontSize = o.fontSize; fontStyle = o.fontStyle; wordWrap = o.wordWrap; richText = o.richText;
            alignment = o.alignment; clipping = o.clipping; margin = o.margin; padding = o.padding; border = o.border;
        }
        public GUIStyleState normal = new GUIStyleState(), hover = new GUIStyleState(), active = new GUIStyleState(), focused = new GUIStyleState(),
            onNormal = new GUIStyleState(), onHover = new GUIStyleState(), onActive = new GUIStyleState(), onFocused = new GUIStyleState();
        public Font font; public int fontSize = 13; public FontStyle fontStyle; public bool wordWrap, richText, stretchWidth, stretchHeight;
        public TextAnchor alignment; public TextClipping clipping; public RectOffset margin = new RectOffset(), padding = new RectOffset(), border = new RectOffset();

        public FormattedText Lay(string text, float width, Color c)
        {
            var face = new Typeface(font == null ? new Wpf.FontFamily("Arial") : font.Family, FontStyles.Normal, fontStyle == FontStyle.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var brush = new SolidColorBrush(Wpf.Color.FromScRgb(1f, 0f, 0f, 0f)) { Color = Wpf.Color.FromArgb((byte)(255 * c.a), (byte)(255 * c.r), (byte)(255 * c.g), (byte)(255 * c.b)) };
            var f = new FormattedText(text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, fontSize, brush, 1.0);
            if (wordWrap && width > 0f) f.MaxTextWidth = Math.Max(1, width - padding.left - padding.right);
            return f;
        }
        public Vector2 CalcSize(GUIContent c) { var f = Lay(c.text, 0f, Color.white); return new Vector2((float)Math.Ceiling(f.WidthIncludingTrailingWhitespace) + padding.left + padding.right, (float)Math.Ceiling(f.Height) + padding.top + padding.bottom); }
        public float CalcHeight(GUIContent c, float width) { return (float)Lay(c.text, width, Color.white).Height + padding.top + padding.bottom; }
    }
    public sealed class GUISkin { public Font font; }
    public static class GUIUtility { public static int keyboardControl; public static string systemCopyBuffer = ""; }
    public static class GUI
    {
        public static Color color = Color.white, contentColor = Color.white, backgroundColor = Color.white;
        public static GUISkin skin = new GUISkin();
        public static DrawingContext To;
        /// <summary>Words that did not fit their place: each is a mistake in the layout.</summary>
        public static readonly List<string> Clipped = new List<string>();
        private static Vector2 _shift;

        private static System.Windows.Rect R(Rect r) { return new System.Windows.Rect(r.x, r.y, Math.Max(0f, r.width), Math.Max(0f, r.height)); }
        private static bool Painting { get { return Event.current.type == EventType.Repaint; } }
        /// <summary>As Unity's: every rectangle drawn goes through it. Only the texture calls below honour it here.</summary>
        public static Matrix4x4 matrix = Matrix4x4.identity;
        private static void Turned(Action draw)
        {
            To.PushTransform(new MatrixTransform(matrix.m00, matrix.m10, matrix.m01, matrix.m11, matrix.m03, matrix.m13));
            draw();
            To.Pop();
        }
        public static void DrawTexture(Rect r, Texture2D t) { if (Painting && t != null) Turned(() => To.DrawImage(t.Tinted(color), R(r))); }
        /// <summary>A part of the picture (uv: 0..1, from the bottom left as in Unity), tinted by GUI.color.</summary>
        public static void DrawTextureWithTexCoords(Rect r, Texture2D t, Rect uv)
        {
            if (!Painting || t == null) return;
            Turned(() => To.DrawImage(t.Part(uv, color), R(r)));
        }
        public static void DrawTexture(Rect r, Texture2D t, ScaleMode m, bool blend)
        {
            float k = Math.Min(r.width / t.width, r.height / t.height);
            DrawTexture(new Rect(r.center.x - t.width * k / 2f, r.center.y - t.height * k / 2f, t.width * k, t.height * k), t);
        }
        public static void Box(Rect r, GUIContent c, GUIStyle s)
        {
            Texture2D t = s.normal.background;
            if (!Painting || t == null) return;
            BitmapSource src = t.Tinted(color * backgroundColor);
            RectOffset b = s.border;
            int[] sx = { 0, b.left, t.width - b.right, t.width }, sy = { 0, b.top, t.height - b.bottom, t.height };
            float[] dx = { r.x, r.x + b.left, r.xMax - b.right, r.xMax }, dy = { r.y, r.y + b.top, r.yMax - b.bottom, r.yMax };
            for (int i = 0; i < 9; i++)
            {
                int cx = i % 3, cy = i / 3, w = sx[cx + 1] - sx[cx], h = sy[cy + 1] - sy[cy];
                if (w <= 0 || h <= 0 || dx[cx + 1] <= dx[cx] || dy[cy + 1] <= dy[cy]) continue;
                To.DrawImage(new CroppedBitmap(src, new Int32Rect(sx[cx], sy[cy], w, h)), new System.Windows.Rect(dx[cx], dy[cy], dx[cx + 1] - dx[cx], dy[cy + 1] - dy[cy]));
            }
        }
        public static void Label(Rect r, GUIContent c, GUIStyle s) { Label(r, c.text, s); }
        public static void Label(Rect r, string text, GUIStyle s)
        {
            if (!Painting || string.IsNullOrEmpty(text)) return;
            Box(r, null, s);
            FormattedText f = s.Lay(text, r.width, s.normal.textColor * contentColor * color);
            double w = f.WidthIncludingTrailingWhitespace, iw = r.width - s.padding.left - s.padding.right, ih = r.height - s.padding.top - s.padding.bottom;
            if (w > iw + 1 || f.Height > ih + 3) Clipped.Add("\"" + text + "\" needs " + (int)w + "x" + (int)f.Height + ", has " + (int)iw + "x" + (int)ih);
            double x = r.x + s.padding.left + (s.alignment == TextAnchor.MiddleCenter ? (iw - w) / 2 : s.alignment == TextAnchor.MiddleRight ? iw - w : 0);
            double y = r.y + s.padding.top + (s.alignment == TextAnchor.UpperLeft ? 0 : (ih - f.Height) / 2);
            To.PushClip(new RectangleGeometry(R(r)));
            To.DrawText(f, new Point(x, y));
            To.Pop();
        }
        public static bool Button(Rect r, GUIContent c, GUIStyle s) { return Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition); }
        public static bool Button(Rect r, string text, GUIStyle s) { Label(r, text, s); return false; }
        public static string TextField(Rect r, string text, int max, GUIStyle s) { Box(r, null, s); Label(r, text, s); return text; }
        public static void SetNextControlName(string n) { }
        public static string GetNameOfFocusedControl() { return ""; }
        public static Vector2 BeginScrollView(Rect at, Vector2 scroll, Rect content, bool h, bool v, GUIStyle a, GUIStyle b)
        {
            _shift = new Vector2(at.x - scroll.x, at.y - scroll.y);
            Event.current.mousePosition = new Vector2(Event.current.mousePosition.x - _shift.x, Event.current.mousePosition.y - _shift.y);
            if (Painting) { To.PushClip(new RectangleGeometry(R(at))); To.PushTransform(new TranslateTransform(_shift.x, _shift.y)); }
            return scroll;
        }
        public static void EndScrollView()
        {
            Event.current.mousePosition = new Vector2(Event.current.mousePosition.x + _shift.x, Event.current.mousePosition.y + _shift.y);
            if (Painting) { To.Pop(); To.Pop(); }
        }
    }
}
