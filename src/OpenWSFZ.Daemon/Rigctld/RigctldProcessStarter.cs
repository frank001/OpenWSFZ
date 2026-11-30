using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenWSFZ.Daemon.Rigctld;

/// <summary>
/// Production <see cref="IRigctldProcessStarter"/> (issue #252, FR-111). The child never outlives the
/// daemon, a daemon crash included:
/// <list type="bullet">
///   <item><b>Windows:</b> the child is assigned to a job object created with
///   <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c>; when the daemon's process ends for any reason the
///   operating system closes the job handle and kills the child.</item>
///   <item><b>Linux and macOS:</b> the child runs under a fixed-text POSIX <c>sh</c> watcher. The
///   rigctld path and arguments are passed to <c>sh</c> as positional parameters (<c>"$@"</c>), so no
///   text from the configuration is ever parsed by the shell. The watcher polls the daemon's pid once
///   a second and kills the child when the daemon is gone; it also forwards a polite close
///   (SIGTERM) to the child. (<c>PR_SET_PDEATHSIG</c> was rejected: it fires when the <i>thread</i>
///   that forked ends, and a .NET thread-pool thread may end while the daemon lives.)</item>
/// </list>
/// </summary>
public sealed class RigctldProcessStarter : IRigctldProcessStarter
{
    // Fixed text. Parameters: $1 = executable, $2.. = arguments (passed through "$@").
    internal const string PosixWatcherScript =
        "trap 'kill \"$c\" 2>/dev/null; exit 143' TERM; " +
        "\"$@\" & c=$!; p=$PPID; " +
        "while kill -0 \"$c\" 2>/dev/null; do " +
        "kill -0 \"$p\" 2>/dev/null || { kill \"$c\" 2>/dev/null; wait \"$c\"; exit 1; }; " +
        "sleep 1; done; wait \"$c\"";

    /// <inheritdoc/>
    public IRigctldProcess Start(string executablePath, IReadOnlyList<string> arguments, Action<string> onOutput)
    {
        var psi = new ProcessStartInfo
        {
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            RedirectStandardInput  = false,
        };

        if (OperatingSystem.IsWindows())
        {
            psi.FileName = executablePath;
            foreach (var a in arguments) psi.ArgumentList.Add(a);
        }
        else
        {
            psi.FileName = "/bin/sh";
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(PosixWatcherScript);
            psi.ArgumentList.Add("sh");           // $0
            psi.ArgumentList.Add(executablePath); // "$@" starts here
            foreach (var a in arguments) psi.ArgumentList.Add(a);
        }

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var exited  = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) =>
        {
            try { exited.TrySetResult(process.ExitCode); }
            catch { exited.TrySetResult(-1); }
        };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onOutput(e.Data); };
        process.ErrorDataReceived  += (_, e) => { if (e.Data is not null) onOutput(e.Data); };

        process.Start();
        if (OperatingSystem.IsWindows()) WindowsJob.Assign(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        return new ChildProcess(process, exited.Task);
    }

    private sealed class ChildProcess : IRigctldProcess
    {
        private readonly Process _process;

        public ChildProcess(Process process, Task<int> exited)
        {
            _process = process;
            Exited   = exited;
        }

        public Task<int> Exited { get; }

        public void RequestClose()
        {
            if (_process.HasExited) return;
            if (OperatingSystem.IsWindows())
            {
                // A headless console process has no window to close: the kill after the grace
                // period (2 s) is the real stop. CloseMainWindow is the polite attempt.
                _process.CloseMainWindow();
            }
            else
            {
                PosixSignal.Term(_process.Id);
            }
        }

        public void Kill()
        {
            try { _process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already gone */ }
        }

        public void Dispose() => _process.Dispose();
    }

    private static class PosixSignal
    {
        [DllImport("libc", EntryPoint = "kill")]
        private static extern int KillNative(int pid, int sig);

        public static void Term(int pid) => _ = KillNative(pid, 15);
    }

    /// <summary>
    /// Test hook (T4): assigns <paramref name="process"/> to a NEW kill-on-close job, the very
    /// mechanism production uses, and returns the handle owner. Disposing it closes the job handle
    /// exactly as the operating system does when the daemon's process ends for any reason.
    /// </summary>
    internal static IDisposable AssignToKillOnCloseJobForTest(Process process)
        => WindowsJob.AssignToNewJob(process);

    private static class WindowsJob
    {
        public static IDisposable AssignToNewJob(Process process)
        {
            var job = Create();
            if (job == IntPtr.Zero || !AssignProcessToJobObject(job, process.Handle))
                throw new InvalidOperationException("Could not create or assign the job object.");
            return new JobHandle(job);
        }

        private sealed class JobHandle : IDisposable
        {
            private IntPtr _handle;
            public JobHandle(IntPtr handle) => _handle = handle;
            public void Dispose()
            {
                var h = Interlocked.Exchange(ref _handle, IntPtr.Zero);
                if (h != IntPtr.Zero) CloseHandle(h);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        private const int  JobObjectExtendedLimitInformation = 9;
        private const uint JobObjectLimitKillOnJobClose      = 0x2000;

        // One job for the daemon's lifetime; its handle is never closed explicitly, so the OS
        // closes it (and kills every assigned child) when the daemon's process ends.
        private static readonly object Gate = new();
        private static IntPtr          _job;

        public static void Assign(Process process)
        {
            try
            {
                lock (Gate)
                {
                    if (_job == IntPtr.Zero) _job = Create();
                }
                if (_job == IntPtr.Zero || !AssignProcessToJobObject(_job, process.Handle))
                    throw new InvalidOperationException("AssignProcessToJobObject failed.");
            }
            catch (Exception)
            {
                // Without the job the child could outlive a hard daemon crash. Do not leave a child
                // running that the daemon cannot guarantee to clean up.
                try { process.Kill(); } catch { /* best effort */ }
                throw;
            }
        }

        private static IntPtr Create()
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return IntPtr.Zero;

            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;

            var size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
            var ptr  = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ptr, (uint)size))
                    return IntPtr.Zero;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
            return job;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long    PerProcessUserTimeLimit;
            public long    PerJobUserTimeLimit;
            public uint    LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint    ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint    PriorityClass;
            public uint    SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS                       IoInfo;
            public UIntPtr                           ProcessMemoryLimit;
            public UIntPtr                           JobMemoryLimit;
            public UIntPtr                           PeakProcessMemoryUsed;
            public UIntPtr                           PeakJobMemoryUsed;
        }
    }
}
