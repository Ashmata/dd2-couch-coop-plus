using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>
    /// The pre-rendered dice pictures and the logos for the controller page, read once from the assembly and then only looked up
    /// (safe on network threads). They use the server's one image route, so the addresses end in .png although the
    /// pictures are mostly WebP; browsers go by the content type.
    /// </summary>
    public sealed class DiceAssets
    {
        private readonly Dictionary<string, byte[]> _byPath = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        public DiceAssets(Assembly asm)
        {
            // "...assets.dice-faces.webp" is served as "/icon/dice/faces.png".
            foreach (string name in asm.GetManifestResourceNames())
            {
                int at = name.IndexOf("assets.dice-", StringComparison.Ordinal);
                if (at >= 0 && name.EndsWith(".webp", StringComparison.Ordinal))
                    _byPath["/icon/dice/" + name.Substring(at + 12, name.Length - at - 17).Replace('-', '_') + ".png"] = Read(asm, name);
                // "...assets.brand-logo.webp" is served as "/icon/brand/logo.png".
                at = name.IndexOf("assets.brand-", StringComparison.Ordinal);
                if (at >= 0) _byPath["/icon/brand/" + name.Substring(at + 13, name.LastIndexOf('.') - at - 13) + ".png"] = Read(asm, name);
            }
        }

        public int Count { get { return _byPath.Count; } }

        /// <summary>Null when the path is not one of the dice pictures.</summary>
        public HttpAsset Get(string path)
        {
            byte[] body;
            return path != null && _byPath.TryGetValue(path, out body)
                ? new HttpAsset { Body = body, ContentType = body[0] == 0x89 ? "image/png" : "image/webp", CacheControl = "public, max-age=86400" }
                : null;
        }

        private static byte[] Read(Assembly asm, string name)
        {
            using (Stream st = asm.GetManifestResourceStream(name))
            using (var ms = new MemoryStream())
            {
                st.CopyTo(ms);
                return ms.ToArray();
            }
        }
    }
}
