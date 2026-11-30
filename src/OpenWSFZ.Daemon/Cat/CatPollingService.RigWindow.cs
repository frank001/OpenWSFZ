using System.Globalization;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon.Cat;

/// <summary>
/// The extra controls of the Radio window (issue #252 step 2, FR-119 to FR-121): the lease, the
/// lease-gated poll plan, the per-control store, <c>GET /api/v1/rig/controls</c> and the level and
/// function sets. With no lease nothing here sends a command, so polling is exactly step 1's.
/// </summary>
public partial class CatPollingService : IRigControlsView
{
    /// <summary>Length of the lease one <c>GET /api/v1/rig/controls</c> renews.</summary>
    internal static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(5);

    /// <summary>The six receiver settings are read on the first poll of a lease and on every fifth after.</summary>
    internal const int ReceiverReadEveryPolls = 5;

    private long _leaseUntilTimestamp;          // TimeProvider timestamp; 0 = no lease
    private bool _leaseWasActive;
    private int  _pollsInLease;
    private string? _convertedMode;
    private long    _convertedBand = long.MinValue;

    private readonly object _controlsLock = new();
    private ControlValues _values = new();

    /// <summary>Last readings of the extra controls (written by the poll and the sets).</summary>
    private sealed class ControlValues
    {
        public double? OutputWatts, OutputFraction, Swr, Alc, StrengthDb;
        public int? PreampDb, AttDb;
        public bool? Nb, Nr;
        public double? Af, Rf;
        public double? MinWatts, MaxWatts;
    }

    private TimeProvider Clock => _rigState?.Clock ?? TimeProvider.System;

    private bool LeaseActive()
        => Interlocked.Read(ref _leaseUntilTimestamp) is var until && until != 0 && Clock.GetTimestamp() < until;

    private void ResetControls()
    {
        lock (_controlsLock) _values = new ControlValues();
        _leaseWasActive = false;
        _convertedMode  = null;
        _convertedBand  = long.MinValue;
    }

    /// <summary>The dial's band key: whole MHz (every amateur band sits inside one or two of them).</summary>
    private static long BandOf(double freqMHz) => (long)Math.Floor(freqMHz);

    // ── Poll plan (only under a lease) ────────────────────────────────────────

    private async Task PollWindowAsync(IRigControl rig, RigCapabilities caps, double freqMHz, string? mode, CancellationToken ct)
    {
        if (!LeaseActive())
        {
            _leaseWasActive = false;   // the next lease starts as a first poll
            return;
        }

        var first = !_leaseWasActive;
        if (first)
        {
            _leaseWasActive = true;
            _pollsInLease   = 0;
        }

        // QA amendment B1: the range conversion runs only under a lease.
        if (mode is not null && caps.WattsConversion && (caps.PowerReadable || caps.PowerSettable))
        {
            var band = BandOf(freqMHz);
            double? known;
            lock (_controlsLock) known = _values.MinWatts;
            if (first || known is null || mode != _convertedMode || band != _convertedBand)
            {
                var lo = await ReadExtraAsync(() => rig.FractionToWattsAsync(caps.PowerMin, freqMHz, mode, ct), "min watts", ct).ConfigureAwait(false);
                var hi = await ReadExtraAsync(() => rig.FractionToWattsAsync(caps.PowerMax, freqMHz, mode, ct), "max watts", ct).ConfigureAwait(false);
                if (lo.Ok && hi.Ok)
                {
                    lock (_controlsLock) { _values.MinWatts = lo.Value; _values.MaxWatts = hi.Value; }
                    _convertedMode = mode;
                    _convertedBand = band;
                }
            }
        }

        if (_keyTracker?.IsKeyed == true)
        {
            // Transmit meters, keyed only; output power falls back to the fraction meter.
            if (caps.GetLevels.ContainsKey(RigControlCatalog.OutputWatts))
            {
                var r = await ReadLevelAsync(rig, RigControlCatalog.OutputWatts, ct).ConfigureAwait(false);
                lock (_controlsLock) _values.OutputWatts = r;
            }
            else if (caps.GetLevels.ContainsKey(RigControlCatalog.OutputFraction))
            {
                var r = await ReadLevelAsync(rig, RigControlCatalog.OutputFraction, ct).ConfigureAwait(false);
                lock (_controlsLock) _values.OutputFraction = r;
            }
            if (caps.GetLevels.ContainsKey(RigControlCatalog.Swr))
            {
                var r = await ReadLevelAsync(rig, RigControlCatalog.Swr, ct).ConfigureAwait(false);
                lock (_controlsLock) _values.Swr = r;
            }
            if (caps.GetLevels.ContainsKey(RigControlCatalog.Alc))
            {
                var r = await ReadLevelAsync(rig, RigControlCatalog.Alc, ct).ConfigureAwait(false);
                lock (_controlsLock) _values.Alc = r;
            }
        }
        else if (caps.GetLevels.ContainsKey(RigControlCatalog.Strength))
        {
            // The S-meter is never range-checked: real values go below the nominal range.
            var r = await ReadLevelAsync(rig, RigControlCatalog.Strength, ct).ConfigureAwait(false);
            lock (_controlsLock) _values.StrengthDb = r;
        }

        if (first || _pollsInLease % ReceiverReadEveryPolls == 0)
            await ReadReceiverAsync(rig, caps, ct).ConfigureAwait(false);

        _pollsInLease++;
    }

    private async Task<double?> ReadLevelAsync(IRigControl rig, string name, CancellationToken ct)
    {
        var r = await ReadExtraAsync(() => rig.GetLevelAsync(name, ct), name, ct).ConfigureAwait(false);
        return r.Ok ? r.Value : null;
    }

    private async Task<bool?> ReadFuncAsync(IRigControl rig, string name, CancellationToken ct)
    {
        var r = await ReadExtraAsync(() => rig.GetFuncAsync(name, ct), name, ct).ConfigureAwait(false);
        return r.Ok ? r.Value : null;
    }

    private async Task ReadReceiverAsync(IRigControl rig, RigCapabilities caps, CancellationToken ct)
    {
        double? preamp = null, att = null, af = null, rf = null;
        bool? nb = null, nr = null;
        if (caps.GetLevels.ContainsKey(RigControlCatalog.Preamp))
            preamp = await ReadLevelAsync(rig, RigControlCatalog.Preamp, ct).ConfigureAwait(false);
        if (caps.GetLevels.ContainsKey(RigControlCatalog.Attenuator))
            att = await ReadLevelAsync(rig, RigControlCatalog.Attenuator, ct).ConfigureAwait(false);
        if (caps.GetFuncs.Contains(RigControlCatalog.NoiseBlanker))
            nb = await ReadFuncAsync(rig, RigControlCatalog.NoiseBlanker, ct).ConfigureAwait(false);
        if (caps.GetFuncs.Contains(RigControlCatalog.NoiseReduction))
            nr = await ReadFuncAsync(rig, RigControlCatalog.NoiseReduction, ct).ConfigureAwait(false);
        if (caps.GetLevels.ContainsKey(RigControlCatalog.AfGain))
            af = await ReadLevelAsync(rig, RigControlCatalog.AfGain, ct).ConfigureAwait(false);
        if (caps.GetLevels.ContainsKey(RigControlCatalog.RfGain))
            rf = await ReadLevelAsync(rig, RigControlCatalog.RfGain, ct).ConfigureAwait(false);

        lock (_controlsLock)
        {
            // A failed read nulls only its own field.
            _values.PreampDb = preamp is { } p ? (int)Math.Round(p) : null;
            _values.AttDb    = att is { } a ? (int)Math.Round(a) : null;
            _values.Nb = nb; _values.Nr = nr; _values.Af = af; _values.Rf = rf;
        }
    }

    // ── GET /api/v1/rig/controls ──────────────────────────────────────────────

    /// <inheritdoc/>
    public RigControlsSnapshot GetControls()
    {
        var rigState = _rigState;
        var clock    = Clock;
        // The lease is the only side effect. It is renewed even when the link cannot report.
        Interlocked.Exchange(ref _leaseUntilTimestamp,
            clock.GetTimestamp() + (long)(LeaseDuration.TotalSeconds * clock.TimestampFrequency));

        var connected = _catState.Status == CatConnectionStatus.Connected;
        if (rigState is null || !rigState.CanReport)
            return new RigControlsSnapshot { Connected = connected, CanReport = false };

        var caps    = rigState.Capabilities ?? RigCapabilities.None;
        var reading = rigState.Reading;
        var keyed   = _keyTracker?.IsKeyed == true;
        ControlValues v;
        lock (_controlsLock)
        {
            v = new ControlValues
            {
                OutputWatts = _values.OutputWatts, OutputFraction = _values.OutputFraction,
                Swr = _values.Swr, Alc = _values.Alc, StrengthDb = _values.StrengthDb,
                PreampDb = _values.PreampDb, AttDb = _values.AttDb, Nb = _values.Nb, Nr = _values.Nr,
                Af = _values.Af, Rf = _values.Rf, MinWatts = _values.MinWatts, MaxWatts = _values.MaxWatts,
            };
        }

        RigRangeView? Range(string name)
            => (caps.SetLevels.TryGetValue(name, out var r) || caps.GetLevels.TryGetValue(name, out r))
                ? new RigRangeView(r.Min, r.Max) : null;

        return new RigControlsSnapshot
        {
            Connected  = connected,
            CanReport  = true,
            Keyed      = keyed,
            StateAgeMs = rigState.AgeMs,
            CapWatts   = _configStore.Current.Cat?.MaxRfPowerWatts,
            Power      = new RigPowerView(reading?.PowerWatts, reading?.PowerFraction, v.MinWatts, v.MaxWatts),
            Mode       = reading?.Mode,
            Modes      = caps.Modes,
            // A meter that is only valid in the other keyed state is not reported.
            Meters = new RigMetersView(
                keyed ? v.OutputWatts : null, keyed ? v.OutputFraction : null,
                keyed ? v.Swr : null, keyed ? v.Alc : null,
                keyed ? null : v.StrengthDb),
            Receiver = new RigReceiverView(
                v.PreampDb, caps.GetLevels.ContainsKey(RigControlCatalog.Preamp) ? caps.PreampDb : null,
                v.AttDb, caps.GetLevels.ContainsKey(RigControlCatalog.Attenuator) ? caps.AttenuatorDb : null,
                v.Nb, v.Nr,
                v.Af, Range(RigControlCatalog.AfGain),
                v.Rf, Range(RigControlCatalog.RfGain)),
        };
    }

    // ── POST /api/v1/rig/level and /rig/func ─────────────────────────────────

    /// <inheritdoc/>
    public async Task<RigSetResult> SetLevelAsync(string name, double value, CancellationToken ct = default)
    {
        // An allow-list miss is refused before anything else: no command, whatever the link state.
        var spec = RigControlCatalog.Find(name, isFunc: false);
        if (spec is null || !spec.Settable)
            return new RigSetResult(RigSetOutcome.Unprocessable, "not-allowed");
        if (double.IsNaN(value) || double.IsInfinity(value))
            return new RigSetResult(RigSetOutcome.BadRequest, "value-not-a-number");

        var cfg = _configStore.Current.Cat ?? new CatConfig();
        var (conn, rig) = ActiveRig();
        if (!cfg.Enabled || conn is null)
            return new RigSetResult(RigSetOutcome.Conflict, "not-connected");
        if (rig is null || _rigState?.Capabilities is not { } caps || !caps.SetLevels.TryGetValue(name, out var range))
            return new RigSetResult(RigSetOutcome.Conflict, "not-settable");

        // rigctld validates nothing, so the daemon does.
        if (name is RigControlCatalog.Preamp or RigControlCatalog.Attenuator)
        {
            var steps = name == RigControlCatalog.Preamp ? caps.PreampDb : caps.AttenuatorDb;
            var isWhole = value == Math.Floor(value);
            if (!isWhole || !(value == 0 || steps.Contains((int)value)))
            {
                LogSet(name, Format(value), "rejected: not-a-step", null);
                return new RigSetResult(RigSetOutcome.Unprocessable, "not-a-step");
            }
        }
        else if (value < range.Min || value > range.Max)
        {
            LogSet(name, Format(value), "rejected: out-of-range", null);
            return new RigSetResult(RigSetOutcome.Unprocessable, "out-of-range");
        }

        try
        {
            await RunRigCommandAsync(async r => { await r.SetLevelAsync(name, value, ct).ConfigureAwait(false); return 0; }, ct)
                .ConfigureAwait(false);
            var back = await RunRigCommandAsync(r => r.GetLevelAsync(name, ct), ct).ConfigureAwait(false);
            lock (_controlsLock)
            {
                switch (name)
                {
                    case RigControlCatalog.Preamp:     _values.PreampDb = (int)Math.Round(back); break;
                    case RigControlCatalog.Attenuator: _values.AttDb = (int)Math.Round(back); break;
                    case RigControlCatalog.AfGain:     _values.Af = back; break;
                    case RigControlCatalog.RfGain:     _values.Rf = back; break;
                }
            }
            LogSet(name, Format(value), "ok", Format(back));
            return new RigSetResult(RigSetOutcome.Ok, ReadBackLevel: back);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogSet(name, Format(value), "failed: " + ex.Message, null);
            return new RigSetResult(RigSetOutcome.Failed, ex.Message);
        }
    }

    /// <inheritdoc/>
    public async Task<RigSetResult> SetFuncAsync(string name, bool on, CancellationToken ct = default)
    {
        var spec = RigControlCatalog.Find(name, isFunc: true);
        if (spec is null || !spec.Settable)
            return new RigSetResult(RigSetOutcome.Unprocessable, "not-allowed");

        var cfg = _configStore.Current.Cat ?? new CatConfig();
        var (conn, rig) = ActiveRig();
        if (!cfg.Enabled || conn is null)
            return new RigSetResult(RigSetOutcome.Conflict, "not-connected");
        if (rig is null || _rigState?.Capabilities is not { } caps || !caps.SetFuncs.Contains(name))
            return new RigSetResult(RigSetOutcome.Conflict, "not-settable");

        try
        {
            await RunRigCommandAsync(async r => { await r.SetFuncAsync(name, on, ct).ConfigureAwait(false); return 0; }, ct)
                .ConfigureAwait(false);
            var back = await RunRigCommandAsync(r => r.GetFuncAsync(name, ct), ct).ConfigureAwait(false);
            lock (_controlsLock)
            {
                if (name == RigControlCatalog.NoiseBlanker) _values.Nb = back; else _values.Nr = back;
            }
            LogSet(name, on ? "on" : "off", "ok", back ? "on" : "off");
            return new RigSetResult(RigSetOutcome.Ok, ReadBackFunc: back);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogSet(name, on ? "on" : "off", "failed: " + ex.Message, null);
            return new RigSetResult(RigSetOutcome.Failed, ex.Message);
        }
    }

    private static string Format(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
}
