namespace OpenWSFZ.Abstractions;

/// <summary>The one rule for <c>externalReporting.leaderUrl</c> (FR-143), for the save and the relay.</summary>
public static class LeaderUrl
{
    /// <summary>True for an absolute <c>http</c> or <c>https</c> URI.</summary>
    public static bool IsAbsoluteHttp(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
