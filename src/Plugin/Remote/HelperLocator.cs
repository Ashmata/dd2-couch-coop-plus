using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public enum HelperSource { None, Bundled, ExplicitPath, System }

    public sealed class HelperLocation
    {
        public string Path;
        public HelperSource Source;
    }

    /// <summary>
    /// Finds cloudflared.exe. Order: the mod's own "helper" folder (bundled), an explicit path setting,
    /// then common install locations and PATH as a last resort.
    /// </summary>
    public sealed class HelperLocator
    {
        public const string FileName = "cloudflared.exe";
        public string PluginFolder;   // folder that contains the plugin DLL
        public string ExplicitPath;
        public Func<string, bool> FileExists = File.Exists;
        public Func<string, string> GetEnv = Environment.GetEnvironmentVariable;

        public string BundledPath
        {
            get { return string.IsNullOrEmpty(PluginFolder) ? null : Path.Combine(Path.Combine(PluginFolder, "helper"), FileName); }
        }

        public List<HelperLocation> Candidates()
        {
            var list = new List<HelperLocation>();
            try
            {
                if (BundledPath != null) list.Add(new HelperLocation { Path = BundledPath, Source = HelperSource.Bundled });
                if (!string.IsNullOrEmpty(ExplicitPath)) list.Add(new HelperLocation { Path = ExplicitPath, Source = HelperSource.ExplicitPath });
                foreach (string v in new[] { "ProgramFiles(x86)", "ProgramFiles", "ProgramW6432" })
                {
                    string d = SafeEnv(v);
                    if (!string.IsNullOrEmpty(d)) AddSystem(list, Path.Combine(Path.Combine(d, "cloudflared"), FileName));
                }
                string la = SafeEnv("LOCALAPPDATA");
                if (!string.IsNullOrEmpty(la)) AddSystem(list, Path.Combine(la, @"Microsoft\WinGet\Links\" + FileName));
                string path = SafeEnv("PATH");
                if (!string.IsNullOrEmpty(path))
                    foreach (string dir in path.Split(';'))
                    {
                        string d = dir.Trim().Trim('"');
                        if (d.Length == 0) continue;
                        try { AddSystem(list, Path.Combine(d, FileName)); } catch { }
                    }
            }
            catch { }
            return list;
        }

        private static void AddSystem(List<HelperLocation> list, string p)
        {
            foreach (var x in list) if (string.Equals(x.Path, p, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(new HelperLocation { Path = p, Source = HelperSource.System });
        }

        private string SafeEnv(string name) { try { return GetEnv(name); } catch { return null; } }

        /// <summary>First candidate that exists, or null. Never throws.</summary>
        public HelperLocation Find()
        {
            foreach (var c in Candidates())
            {
                try { if (FileExists(c.Path)) return c; } catch { }
            }
            return null;
        }
    }

    /// <summary>SHA-256 of a file, cached per path + size + last-write time. Slow for big files: never call on the main thread.</summary>
    public static class FileHash
    {
        private static readonly Dictionary<string, string> Cache = new Dictionary<string, string>();
        /// <summary>How many times a file was actually read and hashed (for tests and diagnostics).</summary>
        public static int ComputeCount;

        /// <summary>Lower-case hex, or null if the file cannot be read. Never throws.</summary>
        public static string Sha256Hex(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return null;
                string key = fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                lock (Cache)
                {
                    string hit;
                    if (Cache.TryGetValue(key, out hit)) return hit;
                }
                string hex;
                using (var sha = SHA256.Create())
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                {
                    byte[] h = sha.ComputeHash(fs);
                    var sb = new StringBuilder(64);
                    foreach (byte b in h) sb.Append(b.ToString("x2"));
                    hex = sb.ToString();
                }
                Interlocked.Increment(ref ComputeCount);
                lock (Cache) { Cache[key] = hex; }
                return hex;
            }
            catch { return null; }
        }

        public static bool Matches(string actualHex, string pinnedHex)
        {
            return actualHex != null && pinnedHex != null &&
                   string.Equals(actualHex.Trim(), pinnedHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // UNUSED EXTENSION POINT. The helper is bundled with the mod (owner decision 2026-12-06); nothing
    // is downloaded. This contract is kept so a fetch-on-demand option could be added later without
    // reshaping TunnelHelper. There is deliberately NO download code in this library.
    // ---------------------------------------------------------------------------------------------

    public sealed class HelperFetchRequest
    {
        public string Version;          // pinned cloudflared release, e.g. "2026.11.2"
        public string Url;              // HelperRelease.UrlFor(Version)
        public string ExpectedSha256;   // lower-case hex of the official binary; the file must match before use
        public string DestinationPath;  // normally HelperLocator.BundledPath
        public bool UserConsented;      // must be true; a fetcher must refuse otherwise
    }

    public sealed class HelperFetchResult
    {
        public bool Available;
        public string Path;
        public string Explanation;
    }

    public interface IHelperFetcher
    {
        /// <summary>Blocking; call off the main thread. Must verify the SHA-256 before reporting Available.</summary>
        HelperFetchResult Fetch(HelperFetchRequest request, CancellationToken ct);
    }

    public static class HelperRelease
    {
        /// <summary>Official release asset pattern for the Windows amd64 build.</summary>
        public static string UrlFor(string version)
        {
            return "https://github.com/cloudflare/cloudflared/releases/download/" + version + "/cloudflared-windows-amd64.exe";
        }
    }

    /// <summary>STUB: always answers "not available". Not referenced by TunnelHelper.</summary>
    public sealed class NotAvailableHelperFetcher : IHelperFetcher
    {
        public HelperFetchResult Fetch(HelperFetchRequest request, CancellationToken ct)
        {
            return new HelperFetchResult { Available = false, Explanation = "Fetching the helper is not available in this version." };
        }
    }
}
