using System.Text.Json.Serialization;

namespace OpenWSFZ.Abstractions;

/// <summary>
/// Optional transmit interlock (issue #252, FR-116): refuse to key when the rig is not as required.
/// Off by default; with it off the build behaves exactly as before.
/// </summary>
public sealed record RigInterlockConfig
{
    /// <summary>Default for <see cref="MaxStateAgeSeconds"/>.</summary>
    public const int DefaultMaxStateAgeSeconds = 5;

    /// <summary>Deserialization constructor (parameter defaults mirror the initialisers, lesson 6).</summary>
    [JsonConstructor]
    public RigInterlockConfig(
        bool   enabled            = false,
        string requiredMode       = "",
        int    maxStateAgeSeconds = DefaultMaxStateAgeSeconds)
    {
        Enabled            = enabled;
        RequiredMode       = requiredMode ?? string.Empty;
        MaxStateAgeSeconds = maxStateAgeSeconds;
    }

    /// <summary>Whether the interlock is active. Default <c>false</c>.</summary>
    public bool Enabled { get; init; } = false;

    /// <summary>Hamlib mode token the rig must be in; empty means not checked. Default empty.</summary>
    public string RequiredMode { get; init; } = string.Empty;

    /// <summary>Oldest rig reading (seconds) the interlock accepts. Default 5.</summary>
    public int MaxStateAgeSeconds { get; init; } = DefaultMaxStateAgeSeconds;
}
