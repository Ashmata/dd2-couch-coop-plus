using System;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Icons
{
    /// <summary>
    /// Sprite -> PNG bytes, in memory only. Unity main thread only.
    /// Works for atlas sprites and for textures the CPU cannot read (compressed, not readable):
    /// the sprite's rectangle is drawn by the graphics card into a small temporary target,
    /// shrunk in steps of at most 2x, read back and encoded. Nothing is written to disk.
    /// </summary>
    internal static class SpritePng
    {
        private const int MaxCropSide = 512;

        /// <summary>One line for the log: everything that decides whether conversion can work.</summary>
        public static string Describe(Sprite s)
        {
            if (s == null) return "(no sprite)";
            string text = "sprite '" + s.name + "'";
            try
            {
                Texture2D t = s.texture;
                text += t == null ? " texture=(none)"
                    : " texture '" + t.name + "' " + t.width + "x" + t.height + " " + t.format + " readable=" + t.isReadable;
            }
            catch (Exception e) { text += " texture=? (" + e.GetType().Name + ")"; }
            try { text += " packed=" + s.packed + (s.packed ? " mode=" + s.packingMode + " rotation=" + s.packingRotation : ""); }
            catch (Exception e) { text += " packed=? (" + e.GetType().Name + ")"; }
            try
            {
                Rect r = s.textureRect;
                text += " rect=" + Mathf.RoundToInt(r.x) + "," + Mathf.RoundToInt(r.y) + " " + Mathf.RoundToInt(r.width) + "x" + Mathf.RoundToInt(r.height);
            }
            catch (Exception e) { text += " rect=unavailable (" + e.GetType().Name + ")"; }
            return text;
        }

        /// <summary>Never throws. On failure <paramref name="failure"/> says why in plain words.</summary>
        public static bool TryEncode(Sprite s, int maxSide, out byte[] png, out string failure)
        {
            png = null;
            failure = null;
            RenderTexture previous = null;
            RenderTexture cur = null;
            Texture2D readable = null;
            bool activeSaved = false;
            try
            {
                if (s == null) { failure = "no sprite"; return false; }
                Texture2D tex = s.texture;
                if (tex == null) { failure = "sprite has no texture"; return false; }
                if (s.packed && s.packingRotation != SpritePackingRotation.None)
                {
                    failure = "sprite is stored rotated in its atlas (" + s.packingRotation + "); not supported";
                    return false;
                }
                Rect r;
                try { r = s.textureRect; }
                catch (Exception e)
                {
                    failure = "sprite rectangle not available (tightly packed atlas): " + e.GetType().Name;
                    return false;
                }
                int tw = tex.width, th = tex.height;
                if (r.width < 1f || r.height < 1f || tw < 1 || th < 1) { failure = "sprite rectangle is empty"; return false; }

                int sw = Mathf.Max(1, Mathf.RoundToInt(r.width)), sh = Mathf.Max(1, Mathf.RoundToInt(r.height));
                float shrink = Mathf.Min(1f, maxSide / (float)Mathf.Max(sw, sh));
                int dw = Mathf.Max(1, Mathf.RoundToInt(sw * shrink)), dh = Mathf.Max(1, Mathf.RoundToInt(sh * shrink));

                // First step: cut the sprite out of its texture (at most 512 px on the long side).
                float cropShrink = Mathf.Min(1f, MaxCropSide / (float)Mathf.Max(sw, sh));
                int cw = Mathf.Max(dw, Mathf.RoundToInt(sw * cropShrink)), ch = Mathf.Max(dh, Mathf.RoundToInt(sh * cropShrink));

                previous = RenderTexture.active;
                activeSaved = true;
                cur = Temp(cw, ch);
                Graphics.Blit(tex, cur, new Vector2(r.width / tw, r.height / th), new Vector2(r.x / tw, r.y / th));

                // Then halve until the target size is reached (keeps small icons from looking gritty).
                int guard = 0;
                while ((cw != dw || ch != dh) && guard++ < 8)
                {
                    int nw = Mathf.Max(dw, (cw + 1) / 2), nh = Mathf.Max(dh, (ch + 1) / 2);
                    RenderTexture next = Temp(nw, nh);
                    Graphics.Blit(cur, next);
                    RenderTexture.ReleaseTemporary(cur);
                    cur = next;
                    cw = nw;
                    ch = nh;
                }

                RenderTexture.active = cur;
                readable = new Texture2D(cw, ch, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                readable.ReadPixels(new Rect(0, 0, cw, ch), 0, 0, false);
                png = ImageConversion.EncodeToPNG(readable);
                if (png == null || png.Length == 0) { png = null; failure = "PNG encoder returned nothing"; return false; }
                return true;
            }
            catch (Exception e)
            {
                png = null;
                failure = e.GetType().Name + ": " + e.Message;
                return false;
            }
            finally
            {
                try { if (activeSaved) RenderTexture.active = previous; } catch { }
                try { if (cur != null) RenderTexture.ReleaseTemporary(cur); } catch { }
                try { if (readable != null) UnityEngine.Object.Destroy(readable); } catch { }
            }
        }

        private static RenderTexture Temp(int w, int h)
        {
            // sRGB target: colours come back as the same bytes an image file would hold, in either colour space setting.
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.filterMode = FilterMode.Bilinear;
            return rt;
        }
    }
}
