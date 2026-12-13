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

    /// <summary><c>true</c> while Hound mode is on AND was started by a click on a Fox row (FR-161). Not persisted.</summary>
    bool IsClickStarted => false;

    /// <summary>
    /// A pick from <c>POST /api/v1/tx/engage-decode</c> (FR-161, FR-164). With Hound mode off and <paramref name="houndPick"/>
    /// set, the daemon checks the pick first and, if accepted, switches Hound mode on and starts the engagement in one step.
    /// While a click-started mode runs, an ordinary row ends it and the result has <see cref="HoundEngageResult.FallThrough"/>
    /// set, so the caller goes on down the normal path. The default does what <see cref="EngageFoxAsync"/> does.
    /// </summary>
    Task<HoundEngageResult> PickAsync(
        string message, DateTimeOffset cycleStart, bool confirmed, bool houndPick, CancellationToken ct = default)
        => EngageFoxAsync(message, cycleStart, confirmed, ct);
}

/// <summary>Outcome of a Fox pick.</summary>
/// <param name="Accepted">The engagement has started.</param>
/// <param name="Reason">
/// When refused: <c>hound-mode-off</c>, <c>busy</c>, <c>callsign-not-configured</c>, <c>own-call-not-standard</c>,
/// <c>offset-below-1000-hz</c>, <c>offset-above-3000-hz</c>, <c>fox-not-identified</c>, or the validator's text.
/// </param>
/// <param name="RequiresConfirmation">The refusal can be overridden by the operator.</param>
/// <param name="FallThrough">
/// The pick was not a Hound pick (an ordinary row during a click-started call): Hound mode has been switched off and the request
/// goes down the normal engage-decode path (FR-164, rule M2).
/// </param>
public sealed record HoundEngageResult(
    bool Accepted, string? Reason = null, bool RequiresConfirmation = false, bool FallThrough = false);
