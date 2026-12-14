namespace OpenWSFZ.Abstractions;

/// <summary>
/// Which decode path made a row (PATH-LOG, FR-183). <see cref="Unknown"/> is what a row carries when the code cannot tell; the path log writes it as
/// <c>UNKNOWN</c> and no test fixture may produce it.
/// </summary>
public enum DecodePath
{
    /// <summary>Not known.</summary>
    Unknown = 0,

    /// <summary>Tier A: magnitude likelihoods, belief propagation, CRC.</summary>
    A,

    /// <summary>Tier A on the retry with the start of the message blanked (FR-167).</summary>
    StartCut,

    /// <summary>Tier B, the coherent fallback body.</summary>
    B,

    /// <summary>The CQ a-priori attempt.</summary>
    CqAp,

    /// <summary>The QSO a-priori attempt.</summary>
    QsoAp,

    /// <summary>Ordered statistics on a strong failed candidate (FR-170).</summary>
    OsdRescue,

    /// <summary>Ordered statistics on a weak failed candidate (FR-176).</summary>
    OsdWeak,

    /// <summary>The cross-cycle template stage.</summary>
    Template,

    /// <summary>Ordered statistics on a strong failed candidate, for a word that needed exactly three flipped basis bits (FR-186).</summary>
    OsdRescue3,
}

/// <summary>Why an ordered-statistics row was not published (PATH-LOG, FR-183).</summary>
public enum DecodeWithheldReason
{
    /// <summary>Failed the live test with <c>decoder.osdShowUnconfirmed</c> off.</summary>
    Hidden,

    /// <summary>Refused by the plausibility filter or the heard-callsign gate.</summary>
    Gated,
}

/// <summary>
/// A row the decoder withheld, as numbers only: it has no message and no callsign, by construction (FR-184). It exists for the path log and nothing else.
/// </summary>
/// <param name="Time">UTC cycle start, formatted as <c>HH:mm:ss</c> (as <see cref="DecodeResult.Time"/>).</param>
/// <param name="Snr">Signal-to-noise ratio in dB.</param>
/// <param name="Dt">Timing offset in seconds, rounded as <see cref="DecodeResult.Dt"/> is.</param>
/// <param name="FreqHz">Audio frequency in Hz.</param>
/// <param name="Path">The path that made the row.</param>
/// <param name="Round">The lean round, or <c>null</c>.</param>
/// <param name="Reason">Why it was withheld.</param>
public sealed record WithheldDecode(string Time, int Snr, double Dt, int FreqHz, DecodePath Path, int? Round, DecodeWithheldReason Reason);
