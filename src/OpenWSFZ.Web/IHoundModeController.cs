namespace OpenWSFZ.Web;

/// <summary>
/// The Hound mode switch and the Fox pick (FR-154, FR-155), implemented by the daemon's <c>QsoControllerRouter</c> so that
/// the web layer need not reference the daemon assembly (as <see cref="IQsoRoleSwitcher"/>).
/// </summary>
public interface IHoundModeController
{
    /// <summary><c>true</c> while Hound mode is on. Off at every daemon start; never persisted.</summary>
    bool IsHoundMode { get; }

    /// <summary>
    /// Switches Hound mode. On: ends whatever the other roles are doing and gives the Hound all events. Off: ends a running
    /// engagement and returns control to the configured role. Returns <c>false</c> when a running transmission did not stop
    /// in time and the switch was left as it was.
    /// </summary>
    Task<bool> SetHoundModeAsync(bool enabled, CancellationToken ct = default);

    /// <summary>
    /// Starts an engagement with the Fox named by a decode. A refused pick leaves a running engagement untouched.
    /// </summary>
    /// <param name="message">The decoded message the operator picked.</param>
    /// <param name="cycleStart">Start of that decode's cycle: the Fox's period.</param>
    /// <param name="confirmed">The operator has confirmed a target the engagement validator questioned.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<HoundEngageResult> EngageFoxAsync(string message, DateTimeOffset cycleStart, bool confirmed, CancellationToken ct = default);
}

/// <summary>Outcome of a Fox pick.</summary>
/// <param name="Accepted">The engagement has started.</param>
/// <param name="Reason">
/// When refused: <c>hound-mode-off</c>, <c>busy</c>, <c>callsign-not-configured</c>, <c>own-call-not-standard</c>,
/// <c>offset-below-1000-hz</c>, <c>offset-above-3000-hz</c>, <c>fox-not-identified</c>, or the validator's text.
/// </param>
/// <param name="RequiresConfirmation">The refusal can be overridden by the operator.</param>
public sealed record HoundEngageResult(bool Accepted, string? Reason = null, bool RequiresConfirmation = false);
