using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon.Rigctld;

/// <summary>Result of evaluating the launch configuration (issue #252, FR-111).</summary>
/// <param name="Kind">Disabled (nothing asked for), Invalid (asked for, a condition fails) or Ready.</param>
/// <param name="Arguments">The argument list when <see cref="Kind"/> is Ready.</param>
/// <param name="InvalidReason">Why a launch that was asked for cannot happen.</param>
public sealed record RigctldLaunchPlan(
    RigctldLaunchPlanKind  Kind,
    IReadOnlyList<string>  Arguments,
    string?                InvalidReason = null)
{
    /// <summary>
    /// Evaluates <paramref name="cat"/>. A launch happens only when CAT is enabled, the rig model is
    /// <c>RigCtld</c>, the launch is enabled, the executable exists and the model number is above 0.
    /// The arguments are an argument list (each element one argument), never a shell line.
    /// </summary>
    public static RigctldLaunchPlan Evaluate(CatConfig cat, Func<string, bool> fileExists)
    {
        var launch = cat.RigctldLaunch;
        if (!launch.Enabled)
            return new RigctldLaunchPlan(RigctldLaunchPlanKind.Disabled, Array.Empty<string>());

        if (!cat.Enabled)
            return Invalid("cat.enabled is false");
        if (!string.Equals(cat.RigModel, "RigCtld", StringComparison.Ordinal))
            return Invalid($"cat.rigModel is '{cat.RigModel}', not 'RigCtld'");
        if (string.IsNullOrWhiteSpace(launch.ExecutablePath) || !fileExists(launch.ExecutablePath))
            return Invalid("the rigctld executable path does not exist");
        if (launch.ModelNumber <= 0)
            return Invalid("cat.rigctldLaunch.modelNumber is not set");
        if (cat.RigctldPort is < 1 or > 65535)
            return Invalid("cat.rigctldPort is out of range");

        var args = new List<string> { "-m", launch.ModelNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (!string.IsNullOrEmpty(launch.RigPort))
        {
            args.Add("-r");
            args.Add(launch.RigPort);
        }
        if (launch.BaudRate > 0)
        {
            args.Add("-s");
            args.Add(launch.BaudRate.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        args.Add("-T");
        args.Add("127.0.0.1");
        args.Add("-t");
        args.Add(cat.RigctldPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        args.AddRange(launch.ExtraArguments);

        return new RigctldLaunchPlan(RigctldLaunchPlanKind.Ready, args);
    }

    private static RigctldLaunchPlan Invalid(string reason)
        => new(RigctldLaunchPlanKind.Invalid, Array.Empty<string>(), reason);
}

/// <summary>Kind of a <see cref="RigctldLaunchPlan"/>.</summary>
public enum RigctldLaunchPlanKind
{
    /// <summary>The launch is not enabled.</summary>
    Disabled,
    /// <summary>The launch is enabled but a condition fails; nothing is launched.</summary>
    Invalid,
    /// <summary>Every condition holds.</summary>
    Ready,
}
