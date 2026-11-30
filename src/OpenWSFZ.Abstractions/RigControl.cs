namespace OpenWSFZ.Abstractions;

/// <summary>
/// What the rig behind <c>rigctld</c> can do, read once per connect from <c>\dump_caps</c> (FR-113).
/// </summary>
/// <param name="PowerReadable">The <c>RFPOWER(</c> token is in the get levels.</param>
/// <param name="PowerSettable">The <c>RFPOWER(</c> token is in the set levels.</param>
/// <param name="PowerMin">Smallest settable fraction (0..1).</param>
/// <param name="PowerMax">Largest settable fraction (0..1).</param>
/// <param name="WattsConversion">Hamlib can convert fraction to watts (<c>power2mW</c>).</param>
/// <param name="Modes">The mode tokens of <c>Mode list:</c> (used only to validate a requested set).</param>
public sealed record RigCapabilities(
    bool                  PowerReadable,
    bool                  PowerSettable,
    double                PowerMin,
    double                PowerMax,
    bool                  WattsConversion,
    IReadOnlyList<string> Modes)
{
    /// <summary>Capabilities of a link that reports nothing.</summary>
    public static readonly RigCapabilities None =
        new(false, false, 0.0, 1.0, false, Array.Empty<string>());
}

/// <summary>
/// Optional rig-control contract (issue #252, FR-113), implemented by the <c>rigctld</c> connection only.
/// Separate from <see cref="IRadioConnection"/>; <c>SerialCatConnection</c> does not implement it.
/// Every call is one command; the owner serialises them (one lock acquisition per command).
/// Each call has a 500 ms timeout and throws <see cref="TimeoutException"/> or
/// <see cref="InvalidOperationException"/> on failure.
/// </summary>
public interface IRigControl
{
    /// <summary>Reads the capabilities (<c>\dump_caps</c>).</summary>
    Task<RigCapabilities> ReadCapabilitiesAsync(CancellationToken ct = default);

    /// <summary>Reads the RF power as a fraction 0..1.</summary>
    Task<double> GetRfPowerFractionAsync(CancellationToken ct = default);

    /// <summary>Converts a fraction to watts (<c>\power2mW</c>) at the given frequency and mode.</summary>
    Task<double> FractionToWattsAsync(double fraction, double frequencyMHz, string mode, CancellationToken ct = default);

    /// <summary>Converts watts to a fraction (<c>\mW2power</c>) at the given frequency and mode.</summary>
    Task<double> WattsToFractionAsync(double watts, double frequencyMHz, string mode, CancellationToken ct = default);

    /// <summary>Sets the RF power fraction (the caller has validated the range; rigctld does not).</summary>
    Task SetRfPowerFractionAsync(double fraction, CancellationToken ct = default);

    /// <summary>Reads the mode token (the passband line is consumed).</summary>
    Task<string> GetModeAsync(CancellationToken ct = default);

    /// <summary>Sets the mode with the default passband (the caller has validated the token).</summary>
    Task SetModeAsync(string modeToken, CancellationToken ct = default);
}

/// <summary>One reading of the rig state (a field is null when it could not be read).</summary>
/// <param name="PowerFraction">RF power fraction or null.</param>
/// <param name="PowerWatts">RF power in watts or null.</param>
/// <param name="Mode">Hamlib mode token or null.</param>
/// <param name="AtUtc">When the poll that produced this reading finished.</param>
public sealed record RigReading(double? PowerFraction, double? PowerWatts, string? Mode, DateTimeOffset AtUtc);

/// <summary>Read side of the rig state, for the web layer, the interlock and the ADIF fallback.</summary>
public interface IRigState
{
    /// <summary>Last reading, or null before the first one or when the link cannot report.</summary>
    RigReading? Reading { get; }

    /// <summary>Age of <see cref="Reading"/> in milliseconds, or null when there is none.</summary>
    long? AgeMs { get; }

    /// <summary><c>true</c> when the connected link implements <see cref="IRigControl"/>.</summary>
    bool CanReport { get; }

    /// <summary>The capabilities read at the last connect, or null.</summary>
    RigCapabilities? Capabilities { get; }
}

/// <summary>Outcome class of a rig set request; maps to an HTTP status in the web layer.</summary>
public enum RigSetOutcome
{
    /// <summary>Set and read back (200).</summary>
    Ok,
    /// <summary>Malformed request (400).</summary>
    BadRequest,
    /// <summary>Link not connected, power/mode not settable, or the set is not allowed now (409).</summary>
    Conflict,
    /// <summary>Above the cap, out of range or an unknown mode token; no command sent (422).</summary>
    Unprocessable,
    /// <summary>The command or its read-back failed (502).</summary>
    Failed,
}

/// <summary>Result of a rig power or mode set.</summary>
public sealed record RigSetResult(
    RigSetOutcome Outcome,
    string?       Reason           = null,
    double?       RequestedWatts   = null,
    double?       ReadBackWatts    = null,
    double?       ReadBackFraction = null,
    string?       ReadBackMode     = null);

/// <summary>Write side of the rig control, implemented by <c>CatPollingService</c>.</summary>
public interface IRigController
{
    /// <summary>Sets the RF power in watts, validates against capability and cap, reads back.</summary>
    Task<RigSetResult> SetPowerWattsAsync(double watts, CancellationToken ct = default);

    /// <summary>Sets the mode token, validates against the mode list, reads back. Refused while keyed.</summary>
    Task<RigSetResult> SetModeAsync(string mode, CancellationToken ct = default);
}

/// <summary>Keyed state of the transmitter as seen by the PTT decorator (decision D1).</summary>
public interface IPttKeyState
{
    /// <summary><c>true</c> from the moment a key-down is entered until the key-up completes.</summary>
    bool IsKeyed { get; }
}

/// <summary>State and restart count of the supervised <c>rigctld</c> child (FR-111).</summary>
public interface IRigctldLaunchState
{
    /// <summary>One of Disabled, Invalid, Starting, Running, Restarting, PortInUse.</summary>
    string State { get; }

    /// <summary>Number of restarts since the daemon started.</summary>
    int RestartCount { get; }

    /// <summary>
    /// Raised when the child has been started AGAIN (after a crash or a launch-field change) and
    /// its port is listening: the CAT link, which died with the old child, may reconnect. Never
    /// raised for the first start of the daemon's life.
    /// </summary>
    event Action? ChildRestarted;
}

/// <summary>Thrown by the PTT decorator when the interlock refuses a key-down (FR-116).</summary>
public sealed class PttRefusedException : InvalidOperationException
{
    /// <summary>Creates the exception with a machine-readable reason.</summary>
    public PttRefusedException(string reason)
        : base($"Transmit refused by the rig interlock: {reason}.") => Reason = reason;

    /// <summary>One of rig-state-unknown, power-over-cap, power-unknown, mode-mismatch.</summary>
    public string Reason { get; }
}
