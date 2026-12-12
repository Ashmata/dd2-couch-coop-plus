using System;
using System.Security.Cryptography;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>Reads and sets a window's title. The real one is <see cref="ShareBrowser.Win32Titles"/>; tests use a fake.</summary>
    public interface IWindowTitles
    {
        /// <summary>The window's title, or null when it cannot be read.</summary>
        string Get(long handle);
        bool Set(long handle, string title);
    }

    /// <summary>
    /// Makes the game window's title unique while a screen share starts (docs/screen-share.md, "Only the game").
    /// Chromium's --auto-select-window-capture-source-by-title matches any window whose title CONTAINS the text, so a
    /// browser tab, an Explorer window on the game folder or Steam's game page named "Darkest Dungeon II" can be picked
    /// instead (seen on 2026-12-11). For a few seconds the game window is called
    /// "Darkest Dungeon II - DD2CC &lt;8 random characters&gt;", that exact text goes to the switch, and the original
    /// title comes back as soon as the capture is confirmed, refused, stopped, timed out, or the game quits.
    /// The hub still checks the captured window's handle, never its title.
    /// </summary>
    public sealed class ShareTitleLock
    {
        public const string Base = "Darkest Dungeon II - DD2CC ";
        /// <summary>The title never stays changed longer than this, even if nothing answers.</summary>
        public const double MaxSeconds = 30;

        private readonly IWindowTitles _titles;
        private readonly Func<string> _token;
        private long _handle;
        private string _original;
        private DateTime _since;

        public ShareTitleLock(IWindowTitles titles, Func<string> token = null)
        {
            _titles = titles ?? throw new ArgumentNullException(nameof(titles));
            _token = token ?? NewToken;
        }

        /// <summary>The title is changed right now.</summary>
        public bool Active { get; private set; }
        /// <summary>The unique title in use, or null.</summary>
        public string Current { get; private set; }

        /// <summary>8 random lower-case letters and digits (ASCII: the browser switch takes nothing else).</summary>
        public static string NewToken()
        {
            const string abc = "abcdefghijklmnopqrstuvwxyz0123456789";
            var b = new byte[8];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            var c = new char[8];
            for (int i = 0; i < 8; i++) c[i] = abc[b[i] % abc.Length];
            return new string(c);
        }

        /// <summary>
        /// Gives the window a fresh unique title and returns it; null when Windows would not change it (then the title is
        /// as it was and nothing may be shared). An earlier lock is restored first.
        /// </summary>
        public string Lock(long handle, DateTime now)
        {
            Restore();
            if (handle == 0) return null;
            string original = _titles.Get(handle);
            if (original == null) return null;
            string unique = Base + _token();
            bool ok = false;
            try { ok = _titles.Set(handle, unique) && _titles.Get(handle) == unique; }
            catch { ok = false; }
            if (!ok)
            {
                try { _titles.Set(handle, original); } catch { }
                return null;
            }
            _handle = handle; _original = original; _since = now;
            Active = true; Current = unique;
            return unique;
        }

        /// <summary>Puts the original title back. Safe to call any time and more than once. False = Windows refused.</summary>
        public bool Restore()
        {
            if (!Active) return true;
            Active = false; Current = null;
            try { return _titles.Set(_handle, _original); }
            catch { return false; }
        }

        /// <summary>Restores when the lock is older than <see cref="MaxSeconds"/>. True when it restored now.</summary>
        public bool RestoreIfStale(DateTime now)
        {
            if (!Active || (now - _since).TotalSeconds < MaxSeconds) return false;
            Restore();
            return true;
        }
    }
}
