namespace OpenWSFZ.Abstractions;

/// <summary>What a CAT PTT command achieved, as far as the connection could tell (FR-135).</summary>
public enum PttOutcome
{
    /// <summary>The radio confirmed the requested state by read-back.</summary>
    Confirmed,

    /// <summary>The command was written; this command set has no read-back.</summary>
    SentUnconfirmed,

    /// <summary>Release only: the radio still reports being keyed by CAT after a second unkey.</summary>
    StillTransmitting,

    /// <summary>Release only: the radio reports it is transmitting by itself (not by CAT).</summary>
    TransmittingByItself,

    /// <summary>Release only: the unkey was written but the read-back gave no usable answer.</summary>
    Unverified,

    /// <summary>Release only: this connection has no PTT command set, so nothing was written.</summary>
    NotSupported,
}

/// <summary>
/// An <see cref="IRadioConnection"/> that can say what a PTT command achieved (FR-135). Optional:
/// a connection that does not implement it is driven through <see cref="IRadioConnection.SetPttAsync"/>.
/// </summary>
public interface IPttReportingConnection
{
    /// <summary>
    /// Keys or unkeys and reports the outcome. A key that cannot be done or confirmed throws
    /// <see cref="PttRefusedException"/>; a release throws only when the unkey cannot be written.
    /// </summary>
    Task<PttOutcome> SetPttReportedAsync(bool transmitting, CancellationToken cancellationToken = default);
}

/// <summary>
/// The CAT port answered, but not with the expected reply (FR-136): usually another program using
/// the radio's CAT, a wrong port or a wrong baud rate.
/// </summary>
public sealed class CatReplyException : InvalidOperationException
{
    /// <summary>Creates the exception with a diagnostic message.</summary>
    public CatReplyException(string message) : base(message) { }
}
