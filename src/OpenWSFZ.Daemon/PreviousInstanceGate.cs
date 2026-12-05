using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Waits for the instance named by <c>--relaunched-from</c> to exit (FR-140): until then its rigctld
/// child still listens and its serial port is still open, so a new instance that went on would report
/// a link that is about to drop. One shared wait, logged once, bounded by <see cref="MaxWait"/>.
/// </summary>
internal sealed class PreviousInstanceGate : IPreviousInstance
{
    /// <summary>A decision value: the old instance's shutdown includes a 2 s rigctld close grace and a kill.</summary>
    internal static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(15);

    private readonly Lazy<Task> _wait;

    /// <param name="replacedPid">The PID this instance replaces, or null for an ordinary start.</param>
    /// <param name="logger">Receives the one "waiting" line.</param>
    /// <param name="waitForExit">Test seam; completes when the process is gone.</param>
    /// <param name="delay">Test seam for the bound.</param>
    public PreviousInstanceGate(
        int? replacedPid,
        ILogger logger,
        Func<int, CancellationToken, Task>? waitForExit = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        waitForExit ??= WaitForProcessExitAsync;
        delay       ??= Task.Delay;
        _wait = new Lazy<Task>(() => replacedPid is { } pid
            ? RunAsync(pid, logger, waitForExit, delay)
            : Task.CompletedTask);
    }

    /// <inheritdoc/>
    public Task WaitForExitAsync(CancellationToken cancellationToken) => _wait.Value.WaitAsync(cancellationToken);

    private static async Task RunAsync(
        int pid, ILogger logger,
        Func<int, CancellationToken, Task> waitForExit, Func<TimeSpan, CancellationToken, Task> delay)
    {
        using var cts = new CancellationTokenSource();
        var exited = waitForExit(pid, cts.Token);
        if (exited.IsCompletedSuccessfully) return;

        logger.LogInformation("Waiting for the previous instance (PID {Pid}) to exit before using the radio.", pid);
        var bound = delay(MaxWait, cts.Token);
        if (await Task.WhenAny(exited, bound).ConfigureAwait(false) == bound)
            logger.LogWarning(
                "The previous instance (PID {Pid}) has not exited after {Seconds:0} s; going on.", pid, MaxWait.TotalSeconds);
        await cts.CancelAsync().ConfigureAwait(false);
    }

    private static async Task WaitForProcessExitAsync(int pid, CancellationToken ct)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            // No such process: already gone.
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // It cannot be watched: let the bound decide.
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        }
    }
}
