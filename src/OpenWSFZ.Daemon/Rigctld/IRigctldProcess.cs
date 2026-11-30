namespace OpenWSFZ.Daemon.Rigctld;

/// <summary>A started <c>rigctld</c> child process (seam so the supervisor is testable, FR-111).</summary>
public interface IRigctldProcess : IDisposable
{
    /// <summary>Completes with the exit code when the process has exited.</summary>
    Task<int> Exited { get; }

    /// <summary>Asks the process to close politely (SIGTERM or the platform equivalent).</summary>
    void RequestClose();

    /// <summary>Kills the process.</summary>
    void Kill();
}

/// <summary>Starts the child (seam so the supervisor is testable without a real process, FR-111).</summary>
public interface IRigctldProcessStarter
{
    /// <summary>Starts <paramref name="executablePath"/> with <paramref name="arguments"/> (an argument list).</summary>
    /// <param name="executablePath">Full path of the executable.</param>
    /// <param name="arguments">Each element is one argument; no shell is involved in building them.</param>
    /// <param name="onOutput">Called for each stdout or stderr line (the supervisor rate-limits and logs it).</param>
    IRigctldProcess Start(string executablePath, IReadOnlyList<string> arguments, Action<string> onOutput);
}
