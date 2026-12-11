using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public interface IHelperProcess
    {
        bool HasExited { get; }
        /// <summary>How the child is tied to our lifetime: "job" (Windows Job Object) or "exit-handler" (weaker fallback).</summary>
        string Containment { get; }
        /// <summary>Kills the process and anything it started. Idempotent, never throws.</summary>
        void Kill();
        /// <summary>True if it exited within the time.</summary>
        bool WaitForExit(int ms);
    }

    public interface IProcessRunner
    {
        /// <summary>Starts a windowless child with output captured line by line. May throw if the file cannot be started.</summary>
        IHelperProcess Start(string exePath, string arguments, Action<string> onOutputLine);
    }

    public sealed class SystemProcessRunner : IProcessRunner
    {
        public IHelperProcess Start(string exePath, string arguments, Action<string> onOutputLine)
        {
            var psi = new ProcessStartInfo(exePath, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            var p = new Process { StartInfo = psi };
            DataReceivedEventHandler h = (s, e) =>
            {
                if (e.Data == null) return;
                try { onOutputLine(e.Data); } catch { }
            };
            p.OutputDataReceived += h;
            p.ErrorDataReceived += h;
            p.Start();
            var hp = new SystemHelperProcess(p);
            try { p.BeginOutputReadLine(); p.BeginErrorReadLine(); } catch { }
            return hp;
        }
    }

    internal sealed class SystemHelperProcess : IHelperProcess
    {
        private readonly Process _p;
        private IntPtr _job = IntPtr.Zero;
        private readonly object _gate = new object();
        private bool _killed;
        private EventHandler _exitHook;

        public string Containment { get; private set; }

        public SystemHelperProcess(Process p)
        {
            _p = p;
            _job = WindowsJob.TryContain(p);
            if (_job != IntPtr.Zero) Containment = "job";
            else
            {
                // Weaker: only runs on an orderly exit of the game, not when it is killed.
                Containment = "exit-handler";
                _exitHook = (s, e) => Kill();
                try { AppDomain.CurrentDomain.ProcessExit += _exitHook; } catch { }
                try { AppDomain.CurrentDomain.DomainUnload += _exitHook; } catch { }
            }
        }

        public bool HasExited
        {
            get { try { return _p.HasExited; } catch { return true; } }
        }

        public bool WaitForExit(int ms)
        {
            try { return _p.WaitForExit(ms); } catch { return true; }
        }

        public void Kill()
        {
            lock (_gate)
            {
                if (_killed) return;
                _killed = true;
            }
            if (_job != IntPtr.Zero)
            {
                WindowsJob.Terminate(_job); // whole tree
                _job = IntPtr.Zero;
            }
            try
            {
                if (!_p.HasExited)
                {
#if NETCOREAPP
                    _p.Kill(true);
#else
                    _p.Kill();
#endif
                }
            }
            catch { }
            if (_exitHook != null)
            {
                try { AppDomain.CurrentDomain.ProcessExit -= _exitHook; } catch { }
                try { AppDomain.CurrentDomain.DomainUnload -= _exitHook; } catch { }
            }
        }
    }

    /// <summary>
    /// Windows Job Object with KILL_ON_JOB_CLOSE: when our process ends for any reason (even a crash or
    /// Task Manager kill) Windows closes the job handle and terminates the child. All calls are guarded.
    /// </summary>
    internal static class WindowsJob
    {
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
        private const uint PROCESS_TERMINATE = 0x0001;
        private const uint PROCESS_SET_QUOTA = 0x0100;

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>Returns the job handle (keep it open while the child should live) or IntPtr.Zero.</summary>
        public static IntPtr TryContain(Process p)
        {
            IntPtr job = IntPtr.Zero, proc = IntPtr.Zero;
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT) return IntPtr.Zero;
                job = CreateJobObjectW(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return IntPtr.Zero;
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, (uint)Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION))))
                {
                    CloseHandle(job);
                    return IntPtr.Zero;
                }
                // Open our own handle by process id: does not rely on what Process.Handle is under Mono.
                proc = OpenProcess(PROCESS_TERMINATE | PROCESS_SET_QUOTA, false, (uint)p.Id);
                if (proc == IntPtr.Zero || !AssignProcessToJobObject(job, proc))
                {
                    CloseHandle(job);
                    return IntPtr.Zero;
                }
                return job;
            }
            catch
            {
                try { if (job != IntPtr.Zero) CloseHandle(job); } catch { }
                return IntPtr.Zero;
            }
            finally
            {
                try { if (proc != IntPtr.Zero) CloseHandle(proc); } catch { }
            }
        }

        public static void Terminate(IntPtr job)
        {
            try { TerminateJobObject(job, 1); } catch { }
            try { CloseHandle(job); } catch { }
        }
    }
}
