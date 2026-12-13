namespace OpenWSFZ.Abstractions;

/// <summary>
/// The daemon instance this one replaces after a restart (FR-140). Whatever touches the radio or its
/// ports waits for it to be gone first. Registered only in the daemon; absent in fixtures.
/// </summary>
public interface IPreviousInstance
{
    /// <summary>
    /// Completes when the replaced instance has exited, or after a bounded wait. Completes at once
    /// when this instance replaces none.
    /// </summary>
    Task WaitForExitAsync(CancellationToken cancellationToken);
}
