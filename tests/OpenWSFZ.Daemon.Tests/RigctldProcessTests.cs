using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Rigctld;
using OpenWSFZ.Rig;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>Finds a real <c>rigctld</c> (environment variable <c>OPENWSFZ_RIGCTLD</c>, else PATH).</summary>
internal static class RigctldLocator
{
    public static string? Find()
    {
        var env = Environment.GetEnvironmentVariable("OPENWSFZ_RIGCTLD");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

        var name = OperatingSystem.IsWindows() ? "rigctld.exe" : "rigctld";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), name);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { /* malformed PATH entry */ }
        }
        return null;
    }
}

/// <summary>[Fact] that skips with a stated reason when no <c>rigctld</c> is installed (T14).</summary>
internal sealed class RigctldFactAttribute : FactAttribute
{
    public RigctldFactAttribute()
    {
        if (RigctldLocator.Find() is null)
            Skip = "rigctld is not on PATH and OPENWSFZ_RIGCTLD is not set; this test needs a real Hamlib rigctld.";
    }
}

/// <summary>[Fact] that runs on Windows only (the job object).</summary>
internal sealed class WindowsOnlyFactAttribute : FactAttribute
{
    public WindowsOnlyFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only: tests the kill-on-close job object.";
    }
}

/// <summary>[Fact] that runs on Linux and macOS only (the POSIX watcher).</summary>
internal sealed class PosixOnlyFactAttribute : FactAttribute
{
    public PosixOnlyFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "POSIX only: tests the sh watcher script.";
    }
}

/// <summary>
/// The real child process (issue #252: T4 no orphan, T14 against a real rigctld). T4 cannot hard-kill
/// the xunit host, so each OS mechanism is tested with its real trigger on a stand-in: the job
/// handle closing (what the operating system does when the daemon dies), and the watcher script's
/// parent dying.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigctldProcessTests
{
    private static bool IsGone(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return true;
            // A zombie (exited, not yet reaped by a container's init) counts as gone.
            if (OperatingSystem.IsLinux())
            {
                var stat = File.ReadAllText($"/proc/{pid}/stat");
                return stat[(stat.LastIndexOf(')') + 2)..].StartsWith('Z');
            }
            return false;
        }
        catch (ArgumentException) { return true; }
        catch (IOException) { return true; }
    }

    [WindowsOnlyFact(DisplayName = "FR-111: T4 (Windows): closing the job handle, as the OS does when the daemon dies, kills the child within 5 s")]
    public async Task Windows_JobHandleClosed_ChildGone()
    {
        var child = Process.Start(new ProcessStartInfo("ping.exe", "-n 300 127.0.0.1")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
        })!;
        var pid = child.Id;
        try
        {
            var job = RigctldProcessStarter.AssignToKillOnCloseJobForTest(child);
            child.HasExited.Should().BeFalse("the child runs until the job handle closes");

            job.Dispose();   // what the OS does to the daemon's handle when the daemon's process ends

            await Poll.UntilAsync(() => IsGone(pid), timeout: TimeSpan.FromSeconds(5),
                timeoutMessage: () => "the child outlived its job handle");
        }
        finally
        {
            try { if (!child.HasExited) child.Kill(); } catch { /* best effort */ }
            child.Dispose();
        }
    }

    [PosixOnlyFact(DisplayName = "FR-111: T4 (Linux/macOS): the watcher kills its child when its parent is killed hard")]
    public async Task Posix_ParentKilledHard_ChildGone()
    {
        // parent P --starts--> watcher W (the production script, "$@" = sleep 300) --starts--> G (sleep).
        var psi = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("sh -c \"$WATCHER\" sh /bin/sleep 300 & echo $!; wait");
        psi.Environment["WATCHER"] = RigctldProcessStarter.PosixWatcherScript;

        using var parent = Process.Start(psi)!;
        var watcherPid = int.Parse((await parent.StandardOutput.ReadLineAsync())!.Trim());
        int grandchildPid = 0;
        try
        {
            await Poll.UntilAsync(() =>
            {
                grandchildPid = ChildOf(watcherPid);
                return grandchildPid > 0;
            }, timeoutMessage: () => "the watcher never started its child");

            parent.Kill();   // the daemon dies hard

            await Poll.UntilAsync(() => IsGone(grandchildPid) && IsGone(watcherPid),
                timeout: TimeSpan.FromSeconds(5),
                timeoutMessage: () => "the child outlived its parent");
        }
        finally
        {
            foreach (var pid in new[] { grandchildPid, watcherPid })
                if (pid > 0) try { Process.GetProcessById(pid).Kill(); } catch { /* already gone */ }
        }
    }

    private static int ChildOf(int parentPid)
    {
        var psi = new ProcessStartInfo("pgrep") { RedirectStandardOutput = true, UseShellExecute = false };
        psi.ArgumentList.Add("-P");
        psi.ArgumentList.Add(parentPid.ToString());
        using var p = Process.Start(psi)!;
        var first = p.StandardOutput.ReadLine();
        p.WaitForExit();
        return int.TryParse(first?.Trim(), out var pid) ? pid : 0;
    }

    // ── T14: the supervisor with a real rigctld -m 1 (the built-in dummy rig) ────────────

    [RigctldFact(DisplayName = "FR-111: T14: the supervisor starts rigctld -m 1, a read and a power set read back, stop leaves no listener")]
    public async Task Supervisor_RealRigctld_ReadSetStop()
    {
        var exe  = RigctldLocator.Find()!;
        var port = FreeTcpPort();
        var cat  = new CatConfig
        {
            Enabled = true, RigModel = "RigCtld", RigctldPort = port,
            RigctldLaunch = new RigctldLaunchConfig { Enabled = true, ExecutablePath = exe, ModelNumber = 1 },
        };
        var store = new RigTestConfigStore(new AppConfig() with { Cat = cat });
        var supervisor = new RigctldSupervisor(store, new RigctldProcessStarter(), NullLogger<RigctldSupervisor>.Instance);

        await supervisor.StartAsync(CancellationToken.None);
        try
        {
            await Poll.WaitForEqualAsync(() => supervisor.State, "Running", timeout: TimeSpan.FromSeconds(10));

            using var conn = new RigctldConnection("127.0.0.1", port);
            await ConnectWhenListeningAsync(conn);
            var caps = await conn.ReadCapabilitiesAsync();
            caps.PowerSettable.Should().BeTrue("the dummy rig has RFPOWER");

            await conn.SetRfPowerFractionAsync(0.5);
            (await conn.GetRfPowerFractionAsync()).Should().BeApproximately(0.5, 0.01);
            (await conn.GetDialFrequencyMhzAsync()).Should().BeGreaterThanOrEqualTo(0);
        }
        finally
        {
            await supervisor.StopAsync(CancellationToken.None);
        }

        await Poll.UntilAsync(() => !IsListening(port), timeout: TimeSpan.FromSeconds(5),
            timeoutMessage: () => "rigctld still listens after the supervisor stopped");
    }

    private static async Task ConnectWhenListeningAsync(RigctldConnection conn)
    {
        await Poll.UntilAsync(() =>
        {
            try { conn.ConnectAsync().GetAwaiter().GetResult(); return true; }
            catch (System.Net.Sockets.SocketException) { return false; }
        }, timeout: TimeSpan.FromSeconds(10), timeoutMessage: () => "rigctld never listened");
    }

    private static int FreeTcpPort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        try { return ((System.Net.IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }

    private static bool IsListening(int port)
    {
        try
        {
            using var c = new System.Net.Sockets.TcpClient();
            return c.ConnectAsync("127.0.0.1", port).Wait(TimeSpan.FromMilliseconds(300)) && c.Connected;
        }
        catch { return false; }
    }
}
