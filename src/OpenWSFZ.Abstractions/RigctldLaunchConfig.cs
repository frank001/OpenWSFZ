using System.Text.Json.Serialization;

namespace OpenWSFZ.Abstractions;

/// <summary>
/// Optional launch of the Hamlib <c>rigctld</c> child process by the daemon (issue #252, FR-111).
/// Everything is off or empty by default, so a config without this block behaves exactly as before.
/// </summary>
public sealed record RigctldLaunchConfig
{
    /// <summary>Deserialization constructor (parameter defaults mirror the initialisers, lesson 6).</summary>
    [JsonConstructor]
    public RigctldLaunchConfig(
        bool                   enabled        = false,
        string                 executablePath = "",
        int                    modelNumber    = 0,
        string                 rigPort        = "",
        int                    baudRate       = 0,
        IReadOnlyList<string>? extraArguments = null)
    {
        Enabled        = enabled;
        ExecutablePath = executablePath ?? string.Empty;
        ModelNumber    = modelNumber;
        RigPort        = rigPort ?? string.Empty;
        BaudRate       = baudRate;
        ExtraArguments = extraArguments ?? Array.Empty<string>();
    }

    /// <summary>Whether the daemon launches <c>rigctld</c>. Default <c>false</c>.</summary>
    public bool Enabled { get; init; } = false;

    /// <summary>Full path of the <c>rigctld</c> executable. Default empty.</summary>
    public string ExecutablePath { get; init; } = string.Empty;

    /// <summary>Hamlib model number (<c>-m</c>); 0 means not set. Default 0.</summary>
    public int ModelNumber { get; init; } = 0;

    /// <summary>Rig port (<c>-r</c>); empty means not passed. Default empty.</summary>
    public string RigPort { get; init; } = string.Empty;

    /// <summary>Serial speed (<c>-s</c>); 0 means the Hamlib default (not passed). Default 0.</summary>
    public int BaudRate { get; init; } = 0;

    /// <summary>Further arguments, each passed as one argument (never through a shell). Default empty.</summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = Array.Empty<string>();

    /// <summary>
    /// <c>true</c> when <paramref name="other"/> differs in a field that changes the launched command.
    /// </summary>
    public bool LaunchFieldsDiffer(RigctldLaunchConfig other)
        => Enabled        != other.Enabled
        || ExecutablePath != other.ExecutablePath
        || ModelNumber    != other.ModelNumber
        || RigPort        != other.RigPort
        || BaudRate       != other.BaudRate
        || !ExtraArguments.SequenceEqual(other.ExtraArguments);
}
