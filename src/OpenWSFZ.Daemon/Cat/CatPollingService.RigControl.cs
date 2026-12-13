using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Web;

namespace OpenWSFZ.Daemon.Cat;

/// <summary>
/// Rig-control half of <see cref="CatPollingService"/> (issue #252, FR-112 to FR-115):
/// reconnect unkey, capability read, the per-poll power and mode reads, the power cap, the set
/// methods with read-back and the change log. Every command takes <c>_connectionLock</c> on its
/// own and releases it, so a PTT request waits for at most one in-flight command.
/// </summary>
public partial class CatPollingService
{
    /// <summary>Smallest power-fraction move that is logged as a change (meter jitter is below).</summary>
    internal const double PowerChangeLogThreshold = 0.01;

    private long _rigReadFailures;

    // Baseline of the change log: the last reading a line was written for (or first established).
    private double? _baselinePower;
    private string? _baselineMode;

    // #353: a rig set during a poll must not be overwritten (or logged as a change at the radio) by the poll's older reading.
    // Every set bumps _setSequence when it starts and again when it publishes; the poll records it before its first read and,
    // under _publishGate, discards its reading when it moved. _publishGate makes "compare, then publish" atomic against a set's publish.
    private readonly object _publishGate = new();
    private int _setSequence;

    /// <summary>Test seam (like <c>PollDelayAsync</c>): runs after a poll's reads and before it compares the set sequence and publishes. No lock is held.</summary>
    protected virtual Task BeforePollPublishAsync(CancellationToken ct) => Task.CompletedTask;

    private void NoteRigSet() => Interlocked.Increment(ref _setSequence);

    /// <summary>Number of power or mode reads that failed or timed out since the daemon started.</summary>
    public long RigReadFailureCount => Interlocked.Read(ref _rigReadFailures);

    private RigStatusFields? CurrentRigFields() =>
        _rigState is null && _launchState is null ? null : RigStatusFields.From(_rigState, _launchState);

    private string UtcStamp()
        => (_rigState?.UtcNow ?? DateTimeOffset.UtcNow).UtcDateTime
            .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // ── Reconnect unkey (FR-112) ──────────────────────────────────────────────

    private async Task UnkeyAfterConnectAsync(IRadioConnection connection, CatConfig config, CancellationToken ct)
    {
        var method = _configStore.Current.Ptt?.Method ?? "AudioVox";
        if (!string.Equals(method, "CatCommand", StringComparison.Ordinal)) return;

        // Acknowledgement is checked inside SetPttAsync (an RPRT error throws); a failure here is a
        // connect failure and takes the existing suspended path.
        PttOutcome? outcome;
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            outcome = await ReleaseOnAsync(connection, ct).ConfigureAwait(false);
        }
        finally
        {
            _connectionLock.Release();
        }

        // FR-135: no command set for this radio, so nothing was written (never a guessed command).
        if (outcome == PttOutcome.NotSupported)
            _logger.LogWarning(
                "CAT PTT: this radio's command set is not recognised; use the serial RTS/DTR method.");
        else
            _logger.LogInformation("CAT: unkeyed on connect via {RigModel} (first command after connect).", config.RigModel);

        if (_keyTracker?.IsKeyed == true)
        {
            _logger.LogWarning(
                "CAT: the link was re-established while the transmitter was keyed — aborting the session to idle.");
            _ = Task.Run(AbortRunningSessionAsync, CancellationToken.None);
        }
    }

    private async Task AbortRunningSessionAsync()
    {
        try
        {
            var qso = _services?.GetService<IQsoController>();
            if (qso is not null)
                await qso.AbortAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("CAT: aborting the interrupted session failed — {Message}", ex.Message);
        }
    }

    // ── Capabilities (FR-113) ─────────────────────────────────────────────────

    private async Task ReadRigCapabilitiesAsync(IRadioConnection connection, CancellationToken ct)
    {
        if (_rigState is null) return;

        if (connection is not IRigControl rig)
        {
            _rigState.SetConnected(canReport: false, capabilities: null);
            return;
        }

        RigCapabilities caps;
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            caps = await rig.ReadCapabilitiesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(
                "CAT: could not read the rig capabilities — {Message}. Power and mode will not be read.",
                ex.Message);
            caps = RigCapabilities.None;
        }
        finally
        {
            _connectionLock.Release();
        }

        _baselinePower = null;
        _baselineMode  = null;
        _rigState.SetConnected(canReport: true, capabilities: caps);
        ResetControls();
        foreach (var warning in caps.Warnings)
            _logger.LogWarning("CAT: capability dump — {Warning}", warning);
    }

    // ── Per-poll reads (FR-113) ───────────────────────────────────────────────

    /// <summary>One extra command under its own lock acquisition; a failure is counted, never thrown.</summary>
    private async Task<(bool Ok, T Value)> ReadExtraAsync<T>(Func<Task<T>> read, string what, CancellationToken ct)
    {
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return (true, await read().ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _rigReadFailures);
            _logger.LogDebug("CAT: rig {What} read failed for this poll — {Message}", what, ex.Message);
            return (false, default!);
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private async Task PollRigAsync(IRadioConnection connection, double freqMHz, CancellationToken ct)
    {
        if (_rigState is null || connection is not IRigControl rig) return;
        var caps = _rigState.Capabilities;
        if (caps is null) return;

        var setSequenceAtStart = Volatile.Read(ref _setSequence);
        var modeRead = await ReadExtraAsync(() => rig.GetModeAsync(ct), "mode", ct).ConfigureAwait(false);
        string? mode = modeRead.Ok ? modeRead.Value : null;

        double? fraction = null;
        if (caps.PowerReadable)
        {
            var p = await ReadExtraAsync(() => rig.GetRfPowerFractionAsync(ct), "power", ct).ConfigureAwait(false);
            if (p.Ok) fraction = p.Value;
        }

        double? watts = null;
        if (fraction is { } f && mode is not null && caps.WattsConversion)
        {
            var w = await ReadExtraAsync(
                () => rig.FractionToWattsAsync(f, freqMHz, mode, ct), "watts", ct).ConfigureAwait(false);
            if (w.Ok) watts = w.Value;
        }

        var reading = new RigReading(fraction, watts, mode, _rigState.UtcNow);
        await BeforePollPublishAsync(ct).ConfigureAwait(false);
        lock (_publishGate)
        {
            if (Volatile.Read(ref _setSequence) != setSequenceAtStart)
            {
                // A set ran while this poll was reading: what it read may predate the set. Publish nothing, log nothing, and skip the
                // window step too (it would cache a range conversion keyed on that possibly stale mode); the next poll reads afresh.
                _logger.LogDebug("CAT: rig poll discarded, a set ran while it was reading.");
                return;
            }
            _rigState.SetReading(reading);
            LogObservedChange(reading);
            EmitRigIfChanged();
        }

        // Step 2: the extra controls, only under a lease (nothing is sent without one).
        await PollWindowAsync(rig, caps, freqMHz, mode, ct).ConfigureAwait(false);
    }

    private void EmitRigIfChanged()
    {
        var now = CurrentRigFields();
        if (now is null || now.SameAs(_lastBroadcastRig)) return;
        _lastBroadcastRig = now;
        Publish(_catState.Status, _catState.DialFrequencyMHz, now);
    }

    // ── Change log (FR-115) ───────────────────────────────────────────────────

    private void LogObservedChange(RigReading reading)
    {
        var modeChanged  = reading.Mode is not null && _baselineMode is not null
                           && !string.Equals(reading.Mode, _baselineMode, StringComparison.Ordinal);
        var powerChanged = reading.PowerFraction is { } f && _baselinePower is { } b
                           && Math.Abs(f - b) >= PowerChangeLogThreshold;

        if (modeChanged || powerChanged)
        {
            // Only the field that changed is named, with its old and new value.
            var parts = new List<string>();
            if (modeChanged)
                parts.Add($"mode {_baselineMode} -> {reading.Mode}");
            if (powerChanged)
                parts.Add(string.Create(CultureInfo.InvariantCulture,
                    $"power fraction {_baselinePower:0.###} -> {reading.PowerFraction:0.###} (now {reading.PowerWatts?.ToString("0.#", CultureInfo.InvariantCulture) ?? "unknown"} W)"));
            _logger.LogInformation(
                "CAT: rig change observed at {Utc} (source rig) — {Change}.",
                UtcStamp(), string.Join("; ", parts));
        }

        if (modeChanged || _baselineMode is null) _baselineMode = reading.Mode ?? _baselineMode;
        if (powerChanged || _baselinePower is null) _baselinePower = reading.PowerFraction ?? _baselinePower;
    }

    // ── IRigController (FR-114) ───────────────────────────────────────────────

    private (IRadioConnection? Conn, IRigControl? Rig) ActiveRig()
    {
        var conn = _activeConnection;
        return (conn, conn as IRigControl);
    }

    /// <summary>One command under its own lock acquisition against the active connection.</summary>
    private async Task<T> RunRigCommandAsync<T>(Func<IRigControl, Task<T>> command, CancellationToken ct)
    {
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var rig = _activeConnection as IRigControl
                ?? throw new InvalidOperationException("No active rig connection — CAT is not yet connected.");
            return await command(rig).ConfigureAwait(false);
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<RigSetResult> SetPowerWattsAsync(double watts, CancellationToken ct = default)
    {
        if (double.IsNaN(watts) || double.IsInfinity(watts))
            return new RigSetResult(RigSetOutcome.BadRequest, "watts-not-a-number");

        var cfg = _configStore.Current.Cat ?? new CatConfig();
        var (conn, rig) = ActiveRig();
        if (!cfg.Enabled || conn is null)
            return new RigSetResult(RigSetOutcome.Conflict, "not-connected", watts);
        if (rig is null || _rigState?.Capabilities is not { PowerSettable: true } caps)
            return new RigSetResult(RigSetOutcome.Conflict, "power-not-settable", watts);

        // The cap is checked in watts first: a rejection sends no command at all.
        if (cfg.MaxRfPowerWatts is { } cap && watts > cap)
        {
            LogSet("power", $"{watts:0.###} W", "rejected: over-cap", null);
            return new RigSetResult(RigSetOutcome.Unprocessable, "over-cap", watts);
        }
        if (watts <= 0.0)
            return new RigSetResult(RigSetOutcome.Unprocessable, "out-of-range", watts);
        if (!caps.WattsConversion)
            return new RigSetResult(RigSetOutcome.Conflict, "watts-conversion-unsupported", watts);

        var freq = _catState.DialFrequencyMHz;
        if (freq is null)
            return new RigSetResult(RigSetOutcome.Conflict, "not-connected", watts);

        try
        {
            NoteRigSet();
            var mode = _rigState.Reading?.Mode
                       ?? await RunRigCommandAsync(r => r.GetModeAsync(ct), ct).ConfigureAwait(false);

            // Read-only conversion query (not a set): the range check needs the fraction.
            var fraction = await RunRigCommandAsync(
                r => r.WattsToFractionAsync(watts, freq.Value, mode, ct), ct).ConfigureAwait(false);
            if (fraction < caps.PowerMin || fraction > caps.PowerMax)
            {
                LogSet("power", $"{watts:0.###} W", "rejected: out-of-range", null);
                return new RigSetResult(RigSetOutcome.Unprocessable, "out-of-range", watts);
            }

            await RunRigCommandAsync(async r => { await r.SetRfPowerFractionAsync(fraction, ct).ConfigureAwait(false); return 0; }, ct)
                .ConfigureAwait(false);
            var backFraction = await RunRigCommandAsync(r => r.GetRfPowerFractionAsync(ct), ct).ConfigureAwait(false);
            var backWatts = await RunRigCommandAsync(
                r => r.FractionToWattsAsync(backFraction, freq.Value, mode, ct), ct).ConfigureAwait(false);

            // The read-back is the proof of what the rig did; it also becomes the change-log baseline.
            lock (_publishGate)
            {
                NoteRigSet();
                _baselinePower = backFraction;
                _rigState.SetReading(new RigReading(backFraction, backWatts, mode, _rigState.UtcNow));
                EmitRigIfChanged();
            }
            LogSet("power", $"{watts:0.###} W", "ok", $"{backWatts:0.###} W");
            return new RigSetResult(RigSetOutcome.Ok, null, watts, backWatts, backFraction);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogSet("power", $"{watts:0.###} W", "failed: " + ex.Message, null);
            return new RigSetResult(RigSetOutcome.Failed, ex.Message, watts);
        }
    }

    /// <inheritdoc/>
    public async Task<RigSetResult> SetModeAsync(string mode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mode))
            return new RigSetResult(RigSetOutcome.BadRequest, "mode-missing");

        var cfg = _configStore.Current.Cat ?? new CatConfig();
        var (conn, rig) = ActiveRig();
        if (!cfg.Enabled || conn is null)
            return new RigSetResult(RigSetOutcome.Conflict, "not-connected");
        if (rig is null || _rigState?.Capabilities is not { } caps)
            return new RigSetResult(RigSetOutcome.Conflict, "mode-not-settable");

        // Decision D1: a mode set is refused while the transmitter is keyed; no command is sent.
        if (_keyTracker?.IsKeyed == true)
            return new RigSetResult(RigSetOutcome.Conflict, "transmitting");

        // rigctld accepts any token, so the token is validated against the rig's own list.
        var token = caps.Modes.FirstOrDefault(m => string.Equals(m, mode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (token is null)
        {
            LogSet("mode", mode.Trim(), "rejected: not-in-mode-list", null);
            return new RigSetResult(RigSetOutcome.Unprocessable, "not-in-mode-list");
        }

        try
        {
            NoteRigSet();
            await RunRigCommandAsync(async r => { await r.SetModeAsync(token, ct).ConfigureAwait(false); return 0; }, ct)
                .ConfigureAwait(false);
            var back = await RunRigCommandAsync(r => r.GetModeAsync(ct), ct).ConfigureAwait(false);

            lock (_publishGate)
            {
                NoteRigSet();
                _baselineMode = back;
                var prev = _rigState.Reading;
                _rigState.SetReading(new RigReading(prev?.PowerFraction, prev?.PowerWatts, back, _rigState.UtcNow));
                EmitRigIfChanged();
            }
            LogSet("mode", token, "ok", back);
            return new RigSetResult(RigSetOutcome.Ok, null, ReadBackMode: back);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogSet("mode", token, "failed: " + ex.Message, null);
            return new RigSetResult(RigSetOutcome.Failed, ex.Message);
        }
    }

    private void LogSet(string what, string requested, string outcome, string? readBack)
        => _logger.LogInformation(
            "CAT: rig set at {Utc} (source api) — {What} requested {Requested}, read back {ReadBack}, outcome {Outcome}.",
            UtcStamp(), what, requested, readBack ?? "n/a", outcome);
}
