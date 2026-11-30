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

    /// <summary>Timeout of one reconnect attempt after an extra command timed out.</summary>
    internal static readonly TimeSpan ReconnectAttemptTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Reconnect attempts after an extra command timed out.</summary>
    internal const int ReconnectAttempts = 3;

    /// <summary>Timeout for the multi-line capability dump.</summary>
    internal static readonly TimeSpan CapabilityDumpTimeout = TimeSpan.FromSeconds(3);

    private static readonly Regex ModeTokenPattern = ModeTokenRegex();

    [GeneratedRegex("^[A-Za-z0-9]{1,16}$")]
    private static partial Regex ModeTokenRegex();


    private async Task<string> ExchangeLineAsync(string command, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_commandTimeout);
        try
        {
            await _tcp.SendAsync(command + "\n", timeout.Token).ConfigureAwait(false);
            return (await _tcp.ReceiveLineAsync(timeout.Token).ConfigureAwait(false)).Trim();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await DiscardWireAsync(ct).ConfigureAwait(false);
            throw new TimeoutException($"rigctld: no response to '{command}' within 500 ms.");
        }
    }

    /// <summary>
    /// After an extra command timed out its reply may still arrive; left on the wire it would be read
    /// as the answer to the NEXT command (the next poll's frequency read) and fail the link. The
    /// transport is therefore replaced by a fresh connection: whatever was on the old one is dropped.
    /// The reconnect is generous: a slow or starved moment must not end a healthy link, so it tries
    /// <see cref="ReconnectAttempts"/> times with <see cref="ReconnectAttemptTimeout"/> each (not the
    /// 500 ms of a command). If every attempt fails the link really is down and the next frequency
    /// read reports it. The caller's cancellation is honoured.
    /// </summary>
    private async Task DiscardWireAsync(CancellationToken ct)
    {
        _tcp.Close();
        for (var attempt = 0; attempt < ReconnectAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_reconnectAttemptTimeout);
            try
            {
                await _tcp.ConnectAsync(_host, _port, cts.Token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // This attempt timed out or was refused: try again.
                _tcp.Close();
            }
        }
        // Not connected: the next command fails and the owner handles the link loss.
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

    /// <summary>One <c>NAME(min..max/step)</c> level token, whole (a prefix never matches).</summary>
    private static readonly Regex LevelTokenPattern = LevelTokenRegex();

    [GeneratedRegex(@"^(?<name>[A-Z][A-Z0-9_]*)\((?<min>-?[0-9.]+)\.\.(?<max>-?[0-9.]+)/(?<step>-?[0-9.]+)\)$")]
    private static partial Regex LevelTokenRegex();

    private static readonly Regex DbTokenPattern = DbTokenRegex();

    [GeneratedRegex(@"^(?<db>[0-9]+)dB$")]
    private static partial Regex DbTokenRegex();

    private static bool TryParseNumber(string text, out double value)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// Parses the lines of the capability dump (everything before the final <c>RPRT</c>). Only the
    /// unindented top-level lines count. Every name is matched as a whole token, so <c>RF(</c>,
    /// <c>RFPOWER(</c> and <c>RFPOWER_METER(</c> are three names. A malformed token makes only that
    /// control unsupported and adds one warning; nothing here throws.
    /// </summary>
    internal static RigCapabilities ParseCapabilities(IReadOnlyList<string> lines)
    {
        string? getLevel = null, setLevel = null, getFunc = null, setFunc = null, modeList = null, preamp = null, att = null;
        var watts = false;
        foreach (var line in lines)
        {
            if (getLevel is null && line.StartsWith("Get level:", StringComparison.Ordinal)) getLevel = line;
            else if (setLevel is null && line.StartsWith("Set level:", StringComparison.Ordinal)) setLevel = line;
            else if (getFunc is null && line.StartsWith("Get functions:", StringComparison.Ordinal)) getFunc = line;
            else if (setFunc is null && line.StartsWith("Set functions:", StringComparison.Ordinal)) setFunc = line;
            else if (modeList is null && line.StartsWith("Mode list:", StringComparison.Ordinal)) modeList = line;
            else if (preamp is null && line.StartsWith("Preamp:", StringComparison.Ordinal)) preamp = line;
            else if (att is null && line.StartsWith("Attenuator:", StringComparison.Ordinal)) att = line;
            else if (line.StartsWith("Can get power2mW:", StringComparison.Ordinal))
                watts = line.TrimEnd().EndsWith('Y');
        }

        var warnings = new List<string>();
        var getLevels = ParseLevels(getLevel, "Get level:", warnings);
        var setLevels = ParseLevels(setLevel, "Set level:", warnings);

        var readable = getLevels.ContainsKey("RFPOWER");
        var settable = setLevels.ContainsKey("RFPOWER");
        double min = 0.0, max = 1.0;
        if (settable) { min = setLevels["RFPOWER"].Min; max = setLevels["RFPOWER"].Max; }
        else if (readable) { min = getLevels["RFPOWER"].Min; max = getLevels["RFPOWER"].Max; }

        IReadOnlyList<string> modes = modeList is null
            ? Array.Empty<string>()
            : modeList["Mode list:".Length..].Split(
                ' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new RigCapabilities(readable, settable, min, max, watts, modes)
        {
            GetLevels    = getLevels,
            SetLevels    = setLevels,
            GetFuncs     = ParseNames(getFunc, "Get functions:"),
            SetFuncs     = ParseNames(setFunc, "Set functions:"),
            PreampDb     = ParseDb(preamp, "Preamp:", warnings),
            AttenuatorDb = ParseDb(att, "Attenuator:", warnings),
            Warnings     = warnings,
        };
    }

    private static Dictionary<string, RigLevelRange> ParseLevels(string? line, string prefix, List<string> warnings)
    {
        var result = new Dictionary<string, RigLevelRange>(StringComparer.Ordinal);
        if (line is null) return result;

        foreach (var token in line[prefix.Length..].Split(
                     ' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = LevelTokenPattern.Match(token);
            if (m.Success
                && TryParseNumber(m.Groups["min"].Value, out var lo)
                && TryParseNumber(m.Groups["max"].Value, out var hi)
                && TryParseNumber(m.Groups["step"].Value, out var st))
            {
                result[m.Groups["name"].Value] = new RigLevelRange(lo, hi, st);
            }
            else
            {
                var open = token.IndexOf('(');
                warnings.Add($"{prefix} malformed token '{(open > 0 ? token[..open] : token)}' — that control is unsupported.");
            }
        }
        return result;
    }

    private static IReadOnlyList<string> ParseNames(string? line, string prefix)
        => line is null
            ? Array.Empty<string>()
            : line[prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IReadOnlyList<int> ParseDb(string? line, string prefix, List<string> warnings)
    {
        if (line is null) return Array.Empty<int>();
        var result = new List<int>();
        foreach (var token in line[prefix.Length..].Split(
                     ' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.Equals("None", StringComparison.OrdinalIgnoreCase)) continue;
            var m = DbTokenPattern.Match(token);
            if (m.Success && int.TryParse(m.Groups["db"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var db))
            {
                result.Add(db);
            }
            else
            {
                warnings.Add($"{prefix} malformed entry '{token}' — the list is unsupported.");
                return Array.Empty<int>();
            }
        }
        return result;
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
        timeout.CancelAfter(_commandTimeout);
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
            await DiscardWireAsync(ct).ConfigureAwait(false);
            throw new TimeoutException("rigctld: no response to 'get_mode' within 500 ms.");
        }
    }

    /// <inheritdoc/>
    public Task SetModeAsync(string modeToken, CancellationToken ct = default)
        => ExpectOkAsync($@"\set_mode {RequireToken(modeToken)} 0", ct);

    private static readonly Regex NamePattern = NameRegex();

    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,31}$")]
    private static partial Regex NameRegex();

    private static string RequireName(string name)
        => NamePattern.IsMatch(name)
            ? name
            : throw new ArgumentException("Control name must be upper-case letters, digits and underscores.", nameof(name));

    /// <inheritdoc/>
    public async Task<double> GetLevelAsync(string name, CancellationToken ct = default)
    {
        var cmd = $@"\get_level {RequireName(name)}";
        return ParseNumber(await ExchangeLineAsync(cmd, ct).ConfigureAwait(false), cmd);
    }

    /// <inheritdoc/>
    public Task SetLevelAsync(string name, double value, CancellationToken ct = default)
        => ExpectOkAsync(string.Create(CultureInfo.InvariantCulture, $@"\set_level {RequireName(name)} {value:0.######}"), ct);

    /// <inheritdoc/>
    public async Task<bool> GetFuncAsync(string name, CancellationToken ct = default)
    {
        var cmd = $@"\get_func {RequireName(name)}";
        var v = ParseNumber(await ExchangeLineAsync(cmd, ct).ConfigureAwait(false), cmd);
        return v != 0;
    }

    /// <inheritdoc/>
    public Task SetFuncAsync(string name, bool on, CancellationToken ct = default)
        => ExpectOkAsync($@"\set_func {RequireName(name)} {(on ? 1 : 0)}", ct);
}
