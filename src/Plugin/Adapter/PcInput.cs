using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Dd2CouchCoopPlus.Plugin.Coop;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>
    /// Mouse and keyboard for the phones. Only ever reaches the game: nothing is sent unless the game's own window is
    /// in front, the pointer stays inside it, and a click needs the game to be what is under the pointer. Only the keys listed here exist.
    /// </summary>
    internal sealed class PcInput : IPcInput
    {
        // Scan codes: the game reads physical keys, so these work on any keyboard layout.
        private static readonly Dictionary<string, ushort> Keys = new Dictionary<string, ushort>
        {
            { "w", 0x11 }, { "a", 0x1E }, { "s", 0x1F }, { "d", 0x20 }, { "space", 0x39 }, { "enter", 0x1C }, { "esc", 0x01 }
        };

        [StructLayout(LayoutKind.Sequential)] private struct Pt { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct Box { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] private struct MouseIn { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] private struct KeyIn { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Explicit)] private struct Either { [FieldOffset(0)] public MouseIn Mouse; [FieldOffset(0)] public KeyIn Key; }
        [StructLayout(LayoutKind.Sequential)] private struct In { public uint Type; public Either U; }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Box box);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Pt point);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pt point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Pt point);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, In[] inputs, int size);

        /// <summary>When a phone or a guest's computer last pressed a mouse button (Environment.TickCount); for the log.</summary>
        public static int LastClick = int.MinValue;

        private readonly uint _me = (uint)Process.GetCurrentProcess().Id;

        private bool Ours(IntPtr window)
        {
            uint process;
            return window != IntPtr.Zero && GetWindowThreadProcessId(window, out process) != 0 && process == _me;
        }

        public bool Ready { get { return Ours(GetForegroundWindow()); } }

        public bool PanelOpen { get { return Dd2CouchCoopPlus.Plugin.InputGuard.NativeInputGuard.UiShieldRect.HasValue && !Dd2CouchCoopPlus.Plugin.InputGuard.NativeInputGuard.ShieldIsDice; } }

        private static void Mouse(uint flags, int x, int y, int data)
        {
            var i = new In { Type = 0 };
            i.U.Mouse = new MouseIn { Dx = x, Dy = y, Data = unchecked((uint)data), Flags = flags };
            SendInput(1, new[] { i }, Marshal.SizeOf(typeof(In)));
        }

        public void Move(int dx, int dy)
        {
            IntPtr game = GetForegroundWindow();
            Box box;
            Pt at, corner = default(Pt);
            if (!Ours(game) || !GetClientRect(game, out box) || !ClientToScreen(game, ref corner) || !GetCursorPos(out at)) return;
            int x = Math.Max(corner.X + 2, Math.Min(corner.X + box.R - 3, at.X + dx)), y = Math.Max(corner.Y + 2, Math.Min(corner.Y + box.B - 3, at.Y + dy));
            // Absolute position over all monitors, in the 0..65535 units Windows wants.
            int left = GetSystemMetrics(76), top = GetSystemMetrics(77), wide = Math.Max(2, GetSystemMetrics(78)), high = Math.Max(2, GetSystemMetrics(79));
            Mouse(0x8000 | 0x4000 | 0x0001, (int)Math.Ceiling((x - left) * 65536.0 / wide), (int)Math.Ceiling((y - top) * 65536.0 / high), 0);
        }

        public void Wheel(int notches) { if (OverGame()) Mouse(0x0800, 0, 0, notches * 120); }

        private bool OverGame()
        {
            Pt at;
            return Ready && GetCursorPos(out at) && Ours(WindowFromPoint(at));
        }

        public bool Press(string key, bool down)
        {
            ushort scan;
            bool click = key == "lmb"; // no right click: the game closes windows with it
            if (!click && !Keys.TryGetValue(key, out scan)) return false;
            // Letting go always goes through, so nothing can stay pressed.
            if (down && !(click ? OverGame() : Ready)) return false;
            if (click) { if (down) LastClick = Environment.TickCount; Mouse(down ? 0x0002u : 0x0004u, 0, 0, 0); return true; }
            var i = new In { Type = 1 };
            i.U.Key = new KeyIn { Scan = Keys[key], Flags = 0x0008u | (down ? 0u : 0x0002u) };
            SendInput(1, new[] { i }, Marshal.SizeOf(typeof(In)));
            return true;
        }
    }
}
