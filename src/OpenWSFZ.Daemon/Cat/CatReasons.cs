using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon.Cat;

/// <summary>The operator sentences about CAT and PTT (FR-135, FR-136). No maker or model name (NFR-019).</summary>
internal static class CatReasons
{
    public const string StillKeyed = "The radio may still be transmitting. Check it now.";

    public const string TransmittingByItself =
        "The radio reports it is transmitting by itself (not by CAT). Check it now.";

    public const string SentNotConfirmed = "PTT sent, not confirmed (no read-back for this command set)";

    // "Another program" first: that has been the cause seen in the field (#312).

    public const string PortInUse =
        "The port is in use by another program. Close the other program that uses the radio's CAT, then Retry.";

    public const string NoReply =
        "The radio does not answer. Another program may be using the radio's CAT; otherwise check that the radio is on, " +
        "the cable and the baud rate. Then Retry.";

    public const string BadReply =
        "Something answered, but not with a frequency. Another program may be using the radio's CAT, or the port or " +
        "baud rate is wrong. Then Retry.";

    public static string PortNotFound(string port)
        => $"Port {port} was not found. Check the cable and the CAT port setting, then Retry.";

    /// <summary>The sentence for a failure of the CAT link.</summary>
    /// <param name="ex">What failed.</param>
    /// <param name="config">The CAT settings in use.</param>
    /// <param name="connecting">True while connecting, when an I/O error means the port could not be opened.</param>
    public static string For(Exception ex, CatConfig config, bool connecting)
    {
        var serial = string.Equals(config.RigModel, "SerialCat", StringComparison.Ordinal);
        return ex switch
        {
            UnauthorizedAccessException => PortInUse,
            CatReplyException           => BadReply,
            IOException or ArgumentException when connecting && serial => PortNotFound(config.SerialPort),
            _                           => NoReply,
        };
    }
}
