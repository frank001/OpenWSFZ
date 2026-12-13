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

    // Step 2 (FR-119): every level and function the radio lists, matched as whole tokens.

    /// <summary>Get levels by name with their range (whole tokens: <c>RF</c> is not <c>RFPOWER</c>).</summary>
    public IReadOnlyDictionary<string, RigLevelRange> GetLevels { get; init; }
        = new Dictionary<string, RigLevelRange>();

    /// <summary>Set levels by name with their range.</summary>
    public IReadOnlyDictionary<string, RigLevelRange> SetLevels { get; init; }
        = new Dictionary<string, RigLevelRange>();

    /// <summary>Names of the get functions.</summary>
    public IReadOnlyList<string> GetFuncs { get; init; } = Array.Empty<string>();

    /// <summary>Names of the set functions.</summary>
    public IReadOnlyList<string> SetFuncs { get; init; } = Array.Empty<string>();

    /// <summary>The dB steps of the <c>Preamp:</c> line (empty when none or malformed).</summary>
    public IReadOnlyList<int> PreampDb { get; init; } = Array.Empty<int>();

    /// <summary>The dB steps of the <c>Attenuator:</c> line (empty when none or malformed).</summary>
    public IReadOnlyList<int> AttenuatorDb { get; init; } = Array.Empty<int>();

    /// <summary>One entry per malformed line or token (that control is unsupported); logged once.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>The <c>min..max/step</c> of a Hamlib level token.</summary>
public readonly record struct RigLevelRange(double Min, double Max, double Step);

/// <summary>Where a control sits and when it is read (issue #252 step 2, FR-119).</summary>
public enum RigReadGate
{
    /// <summary>Read on the receiver cadence (first poll of a lease, every fifth, after a set).</summary>
    Receiver,
    /// <summary>A transmit meter, read each poll but only while keyed.</summary>
    WhileKeyed,
    /// <summary>The S-meter, read each poll but only while not keyed.</summary>
    WhileNotKeyed,
}

/// <summary>One entry of the allow-list.</summary>
/// <param name="Name">The Hamlib level or function name.</param>
/// <param name="IsFunc"><c>true</c> for a function (<c>\get_func</c>), <c>false</c> for a level.</param>
/// <param name="Gate">When it is read.</param>
/// <param name="Settable">Whether the API may set it.</param>
public sealed record RigControlSpec(string Name, bool IsFunc, RigReadGate Gate, bool Settable);

/// <summary>
/// The ONE allow-list (issue #252 step 2, FR-119): the capability filter, the poll plan, the
/// controls reply and the set validation are all derived from it. A name that is not here is never
/// read or set, even when the radio lists it.
/// </summary>
public static class RigControlCatalog
{
    /// <summary>Output power in watts (preferred), keyed only.</summary>
    public const string OutputWatts = "RFPOWER_METER_WATTS";
    /// <summary>Output power as a fraction (fallback), keyed only.</summary>
    public const string OutputFraction = "RFPOWER_METER";
    /// <summary>SWR, keyed only.</summary>
    public const string Swr = "SWR";
    /// <summary>ALC, keyed only.</summary>
    public const string Alc = "ALC";
    /// <summary>S-meter, not keyed only; dB relative to S9, never range-checked.</summary>
    public const string Strength = "STRENGTH";
    /// <summary>Preamp (dB).</summary>
    public const string Preamp = "PREAMP";
    /// <summary>Attenuator (dB).</summary>
    public const string Attenuator = "ATT";
    /// <summary>Noise blanker function.</summary>
    public const string NoiseBlanker = "NB";
    /// <summary>Noise reduction function.</summary>
    public const string NoiseReduction = "NR";
    /// <summary>AF gain.</summary>
    public const string AfGain = "AF";
    /// <summary>RF gain (not RF power).</summary>
    public const string RfGain = "RF";

    /// <summary>Every control the core reads or sets.</summary>
    public static readonly IReadOnlyList<RigControlSpec> All = new[]
    {
        new RigControlSpec(OutputWatts,    false, RigReadGate.WhileKeyed,    false),
        new RigControlSpec(OutputFraction, false, RigReadGate.WhileKeyed,    false),
        new RigControlSpec(Swr,            false, RigReadGate.WhileKeyed,    false),
        new RigControlSpec(Alc,            false, RigReadGate.WhileKeyed,    false),
        new RigControlSpec(Strength,       false, RigReadGate.WhileNotKeyed, false),
        new RigControlSpec(Preamp,         false, RigReadGate.Receiver,      true),
        new RigControlSpec(Attenuator,     false, RigReadGate.Receiver,      true),
        new RigControlSpec(AfGain,         false, RigReadGate.Receiver,      true),
        new RigControlSpec(RfGain,         false, RigReadGate.Receiver,      true),
        new RigControlSpec(NoiseBlanker,   true,  RigReadGate.Receiver,      true),
        new RigControlSpec(NoiseReduction, true,  RigReadGate.Receiver,      true),
    };

    /// <summary>The entry for <paramref name="name"/> and kind, or <c>null</c> when it is not allowed.</summary>
    public static RigControlSpec? Find(string? name, bool isFunc)
        => All.FirstOrDefault(s => s.IsFunc == isFunc && string.Equals(s.Name, name, StringComparison.Ordinal));
}

/// <summary>Output-power meters of the controls reply.</summary>
public sealed record RigMetersView(
    double? OutputWatts, double? OutputFraction, double? Swr, double? Alc, double? StrengthDb);

/// <summary>A level range as the window needs it.</summary>
public sealed record RigRangeView(double Min, double Max);

/// <summary>Receiver settings of the controls reply (each null when unsupported or unread).</summary>
public sealed record RigReceiverView(
    int? PreampDb, IReadOnlyList<int>? PreampOptions,
    int? AttDb, IReadOnlyList<int>? AttOptions,
    bool? Nb, bool? Nr,
    double? Af, RigRangeView? AfRange,
    double? Rf, RigRangeView? RfRange);

/// <summary>Power section of the controls reply.</summary>
public sealed record RigPowerView(double? Watts, double? Fraction, double? MinWatts, double? MaxWatts);

/// <summary>
/// The reply of <c>GET /api/v1/rig/controls</c> (FR-121). With a link that cannot report only
/// <see cref="Connected"/> and <see cref="CanReport"/> (false) are present.
/// </summary>
public sealed record RigControlsSnapshot
{
    /// <summary>The CAT link is connected.</summary>
    public bool Connected { get; init; }
    /// <summary>The link can report rig state (a <c>rigctld</c> link).</summary>
    public bool CanReport { get; init; }
    /// <summary>The transmitter is keyed.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Keyed { get; init; }
    /// <summary>Age of the step-1 reading in milliseconds.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? StateAgeMs { get; init; }
    /// <summary>The power cap in watts, or null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? CapWatts { get; init; }
    /// <summary>RF power.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RigPowerView? Power { get; init; }
    /// <summary>The mode token.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; init; }
    /// <summary>The radio's mode list.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Modes { get; init; }
    /// <summary>Meters.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RigMetersView? Meters { get; init; }
    /// <summary>Receiver settings.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RigReceiverView? Receiver { get; init; }
}

/// <summary>Read side of the extra controls; every call renews the 5 s lease and sends no command.</summary>
public interface IRigControlsView
{
    /// <summary>Returns the last readings and renews the lease.</summary>
    RigControlsSnapshot GetControls();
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

    /// <summary>Reads a level by name (<c>\get_level</c>); the name is on the allow-list.</summary>
    Task<double> GetLevelAsync(string name, CancellationToken ct = default);

    /// <summary>Sets a level by name (the caller has validated name and value).</summary>
    Task SetLevelAsync(string name, double value, CancellationToken ct = default);

    /// <summary>Reads a function by name (<c>\get_func</c>).</summary>
    Task<bool> GetFuncAsync(string name, CancellationToken ct = default);

    /// <summary>Sets a function by name.</summary>
    Task SetFuncAsync(string name, bool on, CancellationToken ct = default);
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
    string?       ReadBackMode     = null,
    double?       ReadBackLevel    = null,
    bool?         ReadBackFunc     = null);

/// <summary>Write side of the rig control, implemented by <c>CatPollingService</c>.</summary>
public interface IRigController
{
    /// <summary>Sets the RF power in watts, validates against capability and cap, reads back.</summary>
    Task<RigSetResult> SetPowerWattsAsync(double watts, CancellationToken ct = default);

    /// <summary>Sets the mode token, validates against the mode list, reads back. Refused while keyed.</summary>
    Task<RigSetResult> SetModeAsync(string mode, CancellationToken ct = default);

    /// <summary>Sets an allow-listed level (PREAMP, ATT, AF, RF), validated, read back (step 2).</summary>
    Task<RigSetResult> SetLevelAsync(string name, double value, CancellationToken ct = default);

    /// <summary>Sets an allow-listed function (NB, NR), read back (step 2).</summary>
    Task<RigSetResult> SetFuncAsync(string name, bool on, CancellationToken ct = default);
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
    /// Raised every time the supervisor's own child has been started, the first time included, once
    /// its port is listening (FR-140): a CAT link that was suspended may reconnect; a healthy one is
    /// left alone. Not raised for a child that never listens.
    /// </summary>
    event Action? ChildListening;
}

/// <summary>Thrown when a key-down is refused (FR-116, FR-134, FR-135, FR-139). A release is never refused.</summary>
public sealed class PttRefusedException : InvalidOperationException
{
    /// <summary>Creates the exception with a machine-readable reason.</summary>
    public PttRefusedException(string reason)
        : base($"Transmit refused: {reason}") => Reason = reason;

    /// <summary>
    /// One of rig-state-unknown, power-over-cap, power-unknown, mode-mismatch (rig interlock),
    /// transmit-off, cat-off, cat-not-connected, cat-ptt-unsupported, ptt-not-confirmed,
    /// output-device-missing.
    /// </summary>
    public string Reason { get; }
}
