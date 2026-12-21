using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The screen share's own browser window (docs/screen-share.md, "Only the game" and "The share window stays out of the
    /// way"). The capture has to run in a browser (getDisplayMedia), so the mod starts its own Edge or Chrome with a profile
    /// folder of its own and two switches Chromium has for automated tests:
    ///   --auto-select-window-capture-source-by-title=&lt;the game window's title&gt;   picks that window instead of asking
    ///   --system-audio-capture-default_checked                                     the sound switch starts on (Chromium spells it with "_")
    /// Proven with tools/screenshare-test/picker_probe.py on 2026-12-10 (Chrome 147, Edge 158, Windows 11). These are
    /// test switches: a browser update may drop them. Then the share page reports that it could not pick the window by
    /// itself, the hub says so in F8 and the bridge closes this window: never a picker, and the hub checks every capture
    /// against the game's window handle anyway.
    /// The window opens parked off every screen and is asked not to take the focus (CreateProcess with SW_SHOWNOACTIVATE).
    /// <see cref="Keep"/> gives the focus back to the game if it takes it in its first seconds, and puts the window back
    /// off screen (never minimised) if it is moved or minimised later. Measured on 2026-12-11 with
    /// tools/screenshare-test/hidden_window_probe.py (Edge and Chrome, Windows 11): off screen, the capture, encoding
    /// (24-29 frames a second) and the game's sound keep running; minimised, Edge sometimes dropped to 1-2 frames a
    /// second, and Chromium ignores a "start minimised" request anyway. It still has a taskbar button. Every control is in
    /// the F8 panel; the host never needs this window.
    /// Windows only. Nothing is installed and no browser setting or registry entry is changed.
    /// </summary>
    public sealed class ShareBrowser
    {
        public const string AutoSelectSwitch = "--auto-select-window-capture-source-by-title=";
        public const string SoundOnSwitch = "--system-audio-capture-default_checked";
        /// <summary>Chromium features switched off in the share window (comma separated, one switch).</summary>
        public const string DisabledFeatures = "CalculateNativeWinOcclusion";
        /// <summary>How long after a start <see cref="Keep"/> gives the focus back to the game (the window can show itself late).</summary>
        public const float KeepSeconds = 10f;
        /// <summary>Where the window is parked: off every screen (Windows clamps it to -32768).</summary>
        public const int Parked = -32000;

        private readonly Action<string> _log;
        private Process _proc;
        // A Windows job object with "kill on close": Windows closes the handle when the game process ends, however it
        // ends (a crash too), and the share window goes with it (Remote/WindowsJob.cs).
        private IntPtr _job;
        private IntPtr _game;
        private DateTime _keepUntil, _nextLook;
        private bool _toldShown, _toldFocus;

        public ShareBrowser(Action<string> log) { _log = log ?? (s => { }); }

        /// <summary>Edge first (always present on Windows 11), then Chrome. Null when neither is found.</summary>
        public static string FindBrowser()
        {
            string pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)";
            string local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
            var places = new List<string>
            {
                Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"),
            };
            if (local.Length > 0) places.Add(Path.Combine(local, @"Google\Chrome\Application\chrome.exe"));
            foreach (string p in places)
                try { if (File.Exists(p)) return p; } catch { }
            return null;
        }

        /// <summary>The switch takes plain ASCII only; quotes or odd characters would break the command line.</summary>
        public static bool TitleUsable(string title)
        {
            if (string.IsNullOrEmpty(title) || title.Length > 200 || title.Trim().Length < 3) return false;
            foreach (char c in title) if (c < ' ' || c > '~' || c == '"' || c == '\\') return false;
            return true;
        }

        /// <summary>The command line for the share window (without the program). Public for the tests.</summary>
        public static string Arguments(string profileDir, string gameTitle, string url)
        {
            var a = new StringBuilder();
            a.Append("--user-data-dir=\"").Append(profileDir).Append("\" --no-first-run --no-default-browser-check");
            // It works out of sight: nothing in it may be slowed down for that.
            a.Append(" --disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows");
            // Chromium on Windows works out which windows are covered or off screen ("native window occlusion") and stops
            // drawing and capturing frames for them. This window is parked off screen on purpose, so switch that off: it only
            // restores the older behaviour (a window is never treated as hidden). Unknown to a future browser = ignored, so
            // the fallback is simply the browser's own default. No GPU or encoder switch is added: nothing here turns hardware
            // encoding or capture acceleration off, and forcing them on can make a driver problem worse (docs/screen-share.md).
            a.Append(" --disable-features=").Append(DisabledFeatures);
            // Parked off every screen, in case Windows or the browser shows it anyway.
            a.Append(" --autoplay-policy=no-user-gesture-required --window-size=480,640 --window-position=").Append(Parked).Append(',').Append(Parked);
            a.Append(" \"").Append(AutoSelectSwitch).Append(gameTitle).Append("\" ").Append(SoundOnSwitch);
            a.Append(" \"--app=").Append(url).Append('"');
            return a.ToString();
        }

        /// <summary>The share page's own browser window is open.</summary>
        public bool Running
        {
            get { try { return _proc != null && !_proc.HasExited; } catch { return false; } }
        }

        /// <summary>
        /// Starts the share window (closing an earlier one), off screen and without the focus. False = no Edge/Chrome, no
        /// usable game title, or Windows refused: nothing is shared, and <paramref name="why"/> says why in plain words.
        /// <paramref name="url"/> carries the share key in its #s= part and is never logged.
        /// </summary>
        public bool Open(string url, string profileDir, string gameTitle, IntPtr game, out string why)
        {
            why = null;
            Close();
            string exe = FindBrowser();
            if (exe == null) { why = "Edge or Chrome was not found"; return false; }
            if (!TitleUsable(gameTitle)) { why = "the game window's title cannot be used"; return false; }
            try
            {
                Directory.CreateDirectory(profileDir);
                _proc = StartHidden(exe, Arguments(profileDir, gameTitle, url));
                if (_proc == null) { why = "Windows did not start " + Path.GetFileName(exe); return false; }
                _job = Remote.WindowsJob.TryContain(_proc);
                if (_job == IntPtr.Zero) _log("screen share window: could not tie it to the game process; it closes with the game only on a normal exit");
                _game = game;
                _keepUntil = DateTime.UtcNow.AddSeconds(KeepSeconds);
                _toldShown = _toldFocus = false;
                _log("screen share window started off screen (" + Path.GetFileName(exe) + ", locked to \"" + gameTitle + "\")");
                return true;
            }
            catch (Exception e)
            {
                why = e.GetType().Name + " " + e.Message;
                _proc = null;
                return false;
            }
        }

        /// <summary>
        /// Call every frame. While the share window runs: if it was minimised or moved onto a screen, it goes back off
        /// screen without being activated (minimised, Edge can starve the capture). For its first seconds: if it took the
        /// focus, the game gets it back. Cheap: one look a second, one look a frame only in those first seconds.
        /// </summary>
        public void Keep()
        {
            var p = _proc;
            DateTime now = DateTime.UtcNow;
            bool early = now <= _keepUntil;
            if (p == null || (!early && now < _nextLook)) return;
            _nextLook = now.AddSeconds(1);
            try
            {
                if (p.HasExited) return;
                uint pid = (uint)p.Id;
                IntPtr fg = GetForegroundWindow();
                uint fgPid;
                GetWindowThreadProcessId(fg, out fgPid);
                foreach (IntPtr h in WindowsOf(pid))
                {
                    RECT r;
                    bool min = IsIconic(h);
                    if (!min && GetWindowRect(h, out r) && r.Right <= Parked + 2000 && r.Bottom <= Parked + 2000) continue;
                    if (min) ShowWindow(h, SW_SHOWNOACTIVATE);
                    SetWindowPos(h, IntPtr.Zero, Parked, Parked, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                    if (!_toldShown) { _toldShown = true; _log("screen share window was " + (min ? "minimised" : "on a screen") + ": put back off screen"); }
                }
                if (early && fgPid == pid && _game != IntPtr.Zero)
                {
                    SetForegroundWindow(_game);
                    if (!_toldFocus) { _toldFocus = true; _log("screen share window took the focus: given back to the game"); }
                }
            }
            catch { }
        }

        /// <summary>Closes the share window, which stops the capture at once. Safe to call any time.</summary>
        public void Close()
        {
            var p = _proc;
            _proc = null;
            IntPtr job = _job;
            _job = IntPtr.Zero;
            if (job != IntPtr.Zero) Remote.WindowsJob.Terminate(job); // the browser and every process it started
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.Dispose(); } catch { }
        }

        // ------------------------------------------------------------ Windows

        private const int SW_SHOWNOACTIVATE = 4;
        private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        private const uint STARTF_USESHOWWINDOW = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute;
            public uint dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr l);

        /// <summary>
        /// CreateProcess with STARTF_USESHOWWINDOW and SW_SHOWNOACTIVATE: asks for a first window that does not take the
        /// keyboard from the game (Process.Start cannot ask for that). Chromium does not always honour it; Keep covers that.
        /// </summary>
        private static Process StartHidden(string exe, string args)
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)), dwFlags = STARTF_USESHOWWINDOW, wShowWindow = SW_SHOWNOACTIVATE };
            PROCESS_INFORMATION pi;
            var cmd = new StringBuilder("\"" + exe + "\" " + args);
            if (!CreateProcessW(exe, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi)) return null;
            try { return Process.GetProcessById(pi.dwProcessId); }
            catch { return null; }
            finally { CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }
        }

        private static List<IntPtr> WindowsOf(uint pid)
        {
            var found = new List<IntPtr>();
            EnumWindows((h, l) =>
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p == pid && IsWindowVisible(h)) found.Add(h);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // ------------------------------------------------------------ the game's own window

        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetWindowTextW(IntPtr hWnd, string text);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);

        /// <summary>The real window titles (Win32). Used by <see cref="ShareTitleLock"/> on the game's main thread.</summary>
        public sealed class Win32Titles : IWindowTitles
        {
            public string Get(long handle)
            {
                try
                {
                    var h = new IntPtr(handle);
                    if (h == IntPtr.Zero || !IsWindow(h)) return null;
                    var sb = new StringBuilder(512);
                    GetWindowText(h, sb, sb.Capacity);
                    return sb.ToString();
                }
                catch { return null; }
            }

            public bool Set(long handle, string title)
            {
                try { return handle != 0 && SetWindowTextW(new IntPtr(handle), title ?? ""); }
                catch { return false; }
            }
        }

        /// <summary>The title of the window a capture names ("window:&lt;handle&gt;:0"), for the log; null when unknown.</summary>
        public static string TitleOfSource(string src)
        {
            long h;
            if (!TryHandleOfSource(src, out h)) return null;
            return new Win32Titles().Get(h);
        }

        /// <summary>"window:123:0" -> 123. Public for the tests.</summary>
        public static bool TryHandleOfSource(string src, out long handle)
        {
            handle = 0;
            if (string.IsNullOrEmpty(src) || !src.StartsWith("window:", StringComparison.Ordinal)) return false;
            string[] p = src.Split(':');
            return p.Length >= 2 && long.TryParse(p[1], out handle) && handle != 0;
        }

        /// <summary>
        /// The game's main window: handle and title. Call on the game's main thread. The handle is what Chromium puts in
        /// a captured window's track label ("window:&lt;handle&gt;:0"), so the hub can check the capture is this window.
        /// </summary>
        public static bool TryGameWindow(out long handle, out string title)
        {
            handle = 0; title = null;
            try
            {
                var me = Process.GetCurrentProcess();
                IntPtr h = me.MainWindowHandle;
                if (h == IntPtr.Zero)
                {
                    h = GetActiveWindow();
                    uint pid;
                    if (h != IntPtr.Zero && (GetWindowThreadProcessId(h, out pid) == 0 || pid != (uint)me.Id)) h = IntPtr.Zero;
                }
                if (h == IntPtr.Zero) return false;
                var sb = new StringBuilder(256);
                GetWindowText(h, sb, sb.Capacity);
                handle = h.ToInt64();
                title = sb.ToString();
                return true;
            }
            catch { return false; }
        }
    }
}
