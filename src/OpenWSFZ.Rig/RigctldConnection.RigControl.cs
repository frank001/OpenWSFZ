using System.Globalization;
using System.Text.RegularExpressions;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Rig;

/// <summary>
/// <see cref="IRigControl"/> half of <see cref="RigctldConnection"/> (issue #252, FR-113).
/// Every command is one send and one response read with a 500 ms timeout; the caller serialises
/// (<c>CatPollingService</c> takes its connection lock once per command). <c>rigctld</c> validates
/// nothing, so the caller validates ranges and mode tokens before sending.
/// </summary>
public sealed partial class RigctldConnection
{
    /// <summary>Timeout of every extra rig-control command (FR-113).</summary>
    internal static readonly TimeSpan ExtraCommandTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>Timeout for the multi-line capability dump.</summary>
    internal static readonly TimeSpan CapabilityDumpTimeout = TimeSpan.FromSeconds(3);

    private static readonly Regex ModeTokenPattern = ModeTokenRegex();
    private static readonly Regex PowerLevelPattern = PowerLevelRegex();

    [GeneratedRegex("^[A-Za-z0-9]{1,16}$")]
    private static partial Regex ModeTokenRegex();

    // The whole token "RFPOWER(" (never the prefix "RF", which is RF gain): "RFPOWER(min..max/step)".
    [GeneratedRegex(@"(?<![A-Za-z0-9_])RFPOWER\((?<min>-?[0-9.]+)\.\.(?<max>-?[0-9.]+)/")]
    private static partial Regex PowerLevelRegex();

    private async Task<string> ExchangeLineAsync(string command, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ExtraCommandTimeout);
        try
        {
            await _tcp.SendAsync(command + "\n", timeout.Token).ConfigureAwait(false);
            return (await _tcp.ReceiveLineAsync(timeout.Token).ConfigureAwait(false)).Trim();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await DiscardWireAsync().ConfigureAwait(false);
            throw new TimeoutException($"rigctld: no response to '{command}' within 500 ms.");
        }
    }

    /// <summary>
    /// After an extra command timed out its reply may still arrive; left on the wire it would be read
    /// as the answer to the NEXT command (the next poll's frequency read) and fail the link. The
    /// transport is therefore replaced by a fresh connection: whatever was on the old one is dropped.
    /// If the reconnect fails the link really is down and the next frequency read reports it.
    /// </summary>
    private async Task DiscardWireAsync()
    {
        try
        {
            _tcp.Close();
            using var cts = new CancellationTokenSource(ExtraCommandTimeout);
            await _tcp.ConnectAsync(_host, _port, cts.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Not connected now: the next command fails and the owner handles the link loss.
        }
    }

    private static void ThrowIfError(string line, string command)
    {
        if (line.StartsWith("RPRT", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"rigctld returned '{line}' for '{command}'.");
    }

    private async Task ExpectOkAsync(string command, CancellationToken ct)
    {
        var ack = await ExchangeLineAsync(command, ct).ConfigureAwait(false);
        if (!ack.Equals("RPRT 0", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"rigctld returned '{ack}' for '{command}'.");
    }

    private static double ParseNumber(string line, string command)
    {
        ThrowIfError(line, command);
        // Invariant culture; an integer text such as "0" is a valid fraction.
        if (!double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            || double.IsNaN(v) || double.IsInfinity(v))
            throw new InvalidOperationException($"rigctld returned unexpected value '{line}' for '{command}'.");
        return v;
    }

    private static string RequireToken(string token)
        => ModeTokenPattern.IsMatch(token)
            ? token
            : throw new ArgumentException("Mode token must be 1-16 letters or digits.", nameof(token));

    /// <inheritdoc/>
    public async Task<RigCapabilities> ReadCapabilitiesAsync(CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CapabilityDumpTimeout);
        var lines = new List<string>();
        try
        {
            await _tcp.SendAsync(@"\dump_caps" + "\n", timeout.Token).ConfigureAwait(false);
            // The dump is a block of lines closed by a final "RPRT n" line.
            while (true)
            {
                var line = await _tcp.ReceiveLineAsync(timeout.Token).ConfigureAwait(false);
                if (line.StartsWith("RPRT", StringComparison.Ordinal))
                {
                    if (!line.Trim().Equals("RPRT 0", StringComparison.Ordinal))
                        throw new InvalidOperationException($"rigctld returned '{line.Trim()}' for dump_caps.");
                    break;
                }
                lines.Add(line);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("rigctld: capability dump did not finish within 3 s.");
        }
        return ParseCapabilities(lines);
    }

    /// <summary>Parses the lines of the capability dump (everything before the final <c>RPRT</c>).</summary>
    internal static RigCapabilities ParseCapabilities(IReadOnlyList<string> lines)
    {
        string? getLevel = null, setLevel = null, modeList = null;
        var watts = false;
        foreach (var line in lines)
        {
            // Only the unindented top-level lines count; nested sections repeat "Mode list:" indented.
            if (getLevel is null && line.StartsWith("Get level:", StringComparison.Ordinal)) getLevel = line;
            else if (setLevel is null && line.StartsWith("Set level:", StringComparison.Ordinal)) setLevel = line;
            else if (modeList is null && line.StartsWith("Mode list:", StringComparison.Ordinal)) modeList = line;
            else if (line.StartsWith("Can get power2mW:", StringComparison.Ordinal))
                watts = line.TrimEnd().EndsWith('Y');
        }

        var readable = getLevel is not null && PowerLevelPattern.IsMatch(getLevel);
        var settable = setLevel is not null && PowerLevelPattern.IsMatch(setLevel);

        double min = 0.0, max = 1.0;
        var m = settable ? PowerLevelPattern.Match(setLevel!)
              : readable ? PowerLevelPattern.Match(getLevel!)
              : null;
        if (m is { Success: true }
            && double.TryParse(m.Groups["min"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)
            && double.TryParse(m.Groups["max"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var hi))
        {
            min = lo;
            max = hi;
        }

        IReadOnlyList<string> modes = modeList is null
            ? Array.Empty<string>()
            : modeList["Mode list:".Length..].Split(
                ' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new RigCapabilities(readable, settable, min, max, watts, modes);
    }

    /// <inheritdoc/>
    public async Task<double> GetRfPowerFractionAsync(CancellationToken ct = default)
    {
        const string cmd = @"\get_level RFPOWER";
        return ParseNumber(await ExchangeLineAsync(cmd, ct).ConfigureAwait(false), cmd);
    }

    /// <inheritdoc/>
    public async Task<double> FractionToWattsAsync(
        double fraction, double frequencyMHz, string mode, CancellationToken ct = default)
    {
        var cmd = string.Create(CultureInfo.InvariantCulture,
            $@"\power2mW {fraction:0.######} {(long)Math.Round(frequencyMHz * 1_000_000.0)} {RequireToken(mode)}");
        return ParseNumber(await ExchangeLineAsync(cmd, ct).ConfigureAwait(false), cmd) / 1000.0;
    }

    /// <inheritdoc/>
    public async Task<double> WattsToFractionAsync(
        double watts, double frequencyMHz, string mode, CancellationToken ct = default)
    {
        var cmd = string.Create(CultureInfo.InvariantCulture,
            $@"\mW2power {(long)Math.Round(watts * 1000.0)} {(long)Math.Round(frequencyMHz * 1_000_000.0)} {RequireToken(mode)}");
        return ParseNumber(await ExchangeLineAsync(cmd, ct).ConfigureAwait(false), cmd);
    }

    /// <inheritdoc/>
    public Task SetRfPowerFractionAsync(double fraction, CancellationToken ct = default)
        => ExpectOkAsync(string.Create(CultureInfo.InvariantCulture, $@"\set_level RFPOWER {fraction:0.######}"), ct);

    /// <inheritdoc/>
    public async Task<string> GetModeAsync(CancellationToken ct = default)
    {
        const string cmd = @"\get_mode";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ExtraCommandTimeout);
        try
        {
            await _tcp.SendAsync(cmd + "\n", timeout.Token).ConfigureAwait(false);
            var token = (await _tcp.ReceiveLineAsync(timeout.Token).ConfigureAwait(false)).Trim();
            ThrowIfError(token, cmd);
            // Second line: the passband. Always consumed so the stream stays aligned.
            await _tcp.ReceiveLineAsync(timeout.Token).ConfigureAwait(false);
            if (!ModeTokenPattern.IsMatch(token))
                throw new InvalidOperationException($"rigctld returned unexpected mode '{token}'.");
            return token;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await DiscardWireAsync().ConfigureAwait(false);
            throw new TimeoutException("rigctld: no response to 'get_mode' within 500 ms.");
        }
    }

    /// <inheritdoc/>
    public Task SetModeAsync(string modeToken, CancellationToken ct = default)
        => ExpectOkAsync($@"\set_mode {RequireToken(modeToken)} 0", ct);
}
