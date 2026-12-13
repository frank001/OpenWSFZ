using System.Globalization;

namespace OpenWSFZ.Daemon;

/// <summary>The columns ALL.TXT and the path log share (FR-183): one formatter, so a row of one can be joined to a line of the other.</summary>
internal static class DecodeLogFormat
{
    /// <summary><c>yyMMdd_HHmmss</c> from the cycle's date and a decode's <c>HH:mm:ss</c> time.</summary>
    public static string Timestamp(DateTime cycleUtc, string time)
        => $"{cycleUtc.ToString("yyMMdd", CultureInfo.InvariantCulture)}_{time.Replace(":", "", StringComparison.Ordinal)}";

    /// <summary>The dial frequency in MHz.</summary>
    public static string Dial(double dialMhz) => dialMhz.ToString("F3", CultureInfo.InvariantCulture);

    /// <summary>The timing offset in seconds.</summary>
    public static string Dt(double dt) => dt.ToString("F1", CultureInfo.InvariantCulture);
}
