namespace OpenWSFZ.Abstractions;

/// <summary>
/// How much work the lean engine does per cycle (<c>decoder.effort</c>, DR-2 step 2d, FR-108). <see cref="Normal"/> is the default (tier B on, up to three
/// subtract-and-retry rounds); <see cref="Fast"/> runs no tier B and one round. An absent key and any value that is not recognised read <see cref="Normal"/>.
/// </summary>
public enum DecoderEffort
{
    /// <summary>Tier B on, up to three rounds of subtract-and-retry. The default.</summary>
    Normal = 0,

    /// <summary>No tier B and one round of subtract-and-retry; CQ-AP and the cross-cycle stage are unchanged.</summary>
    Fast = 1,
}

/// <summary>Parsing and naming for <see cref="DecoderEffort"/>; the config file carries the effort as a string.</summary>
public static class DecoderEffortNames
{
    /// <summary>The config-file spelling of <see cref="DecoderEffort.Normal"/>.</summary>
    public const string Normal = "normal";

    /// <summary>The config-file spelling of <see cref="DecoderEffort.Fast"/>.</summary>
    public const string Fast = "fast";

    /// <summary>
    /// Reads the config string. <c>"fast"</c> (any case, surrounding white space ignored) is <see cref="DecoderEffort.Fast"/>; everything else,
    /// including <c>null</c>, an empty string and an unknown word, is <see cref="DecoderEffort.Normal"/>.
    /// </summary>
    public static DecoderEffort Parse(string? value)
        => string.Equals(value?.Trim(), Fast, StringComparison.OrdinalIgnoreCase) ? DecoderEffort.Fast : DecoderEffort.Normal;
}
