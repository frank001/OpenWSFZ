namespace OpenWSFZ.Abstractions;

/// <summary>
/// The PTT method the daemon actually registered at startup (FR-137): the configured method after
/// the unknown-value fallback, and <c>"None"</c> where there is no TX at all. A saved change only
/// takes effect after a restart, so this can differ from <c>ptt.method</c>.
/// </summary>
public sealed record PttRuntimeInfo(string Method)
{
    /// <summary>The value on a platform without TX.</summary>
    public const string None = "None";

    /// <summary>True when the running method never asserts PTT, so there is nothing to test.</summary>
    public static bool NeverKeys(string method)
        => string.Equals(method, "AudioVox", StringComparison.OrdinalIgnoreCase)
        || string.Equals(method, None, StringComparison.OrdinalIgnoreCase);
}
