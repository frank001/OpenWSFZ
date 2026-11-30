using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Web;

/// <summary>
/// The rig members shared by <c>GET /api/v1/status</c> and the CAT status event (issue #252, FR-113):
/// all null when the link cannot report.
/// </summary>
public sealed record RigStatusFields(
    double? RfPowerWatts,
    double? RfPowerFraction,
    string? Mode,
    long?   StateAgeMs,
    string? LaunchState,
    int?    RestartCount)
{
    /// <summary>Builds the fields from the (optional) rig state and launch state.</summary>
    public static RigStatusFields From(IRigState? rig, IRigctldLaunchState? launch)
    {
        var reading = rig?.CanReport == true ? rig.Reading : null;
        return new RigStatusFields(
            reading?.PowerWatts,
            reading?.PowerFraction,
            reading?.Mode,
            reading is null ? null : rig!.AgeMs,
            launch?.State,
            launch?.RestartCount);
    }

    /// <summary>Equality for event de-duplication: ignores the age, which changes every poll.</summary>
    public bool SameAs(RigStatusFields? other)
        => other is not null
        && RfPowerWatts == other.RfPowerWatts
        && RfPowerFraction == other.RfPowerFraction
        && Mode == other.Mode
        && LaunchState == other.LaunchState
        && RestartCount == other.RestartCount;
}
