using System;
using System.IO;
using System.Reflection;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>The web pages built into the plugin file.</summary>
    public static class PageFiles
    {
        /// <summary>The controller page; null if missing.</summary>
        public static byte[] LoadPage(Assembly asm) { return LoadResource(asm, "Web.page.index.html"); }

        /// <summary>An embedded file whose resource name ends with <paramref name="suffix"/>, or null.</summary>
        public static byte[] LoadResource(Assembly asm, string suffix)
        {
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (!name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                using (var st = asm.GetManifestResourceStream(name))
                using (var ms = new MemoryStream())
                {
                    if (st == null) return null;
                    st.CopyTo(ms);
                    return ms.ToArray();
                }
            }
            return null;
        }
    }
}
