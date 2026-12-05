using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Decorator around the selected <see cref="IPttController"/> (issue #252, FR-116). Always
/// installed. With <c>tx.transmitAllowed</c> false it refuses every key-down (FR-134). Otherwise,
/// with <c>tx.rigInterlock.enabled</c> false it is a pass-through that tracks the keyed state
/// (decision D1); with it true it refuses every <see cref="KeyDownAsync"/> (the
/// QSO services and the PTT test endpoint alike) when the rig is not as required and throws
/// <see cref="PttRefusedException"/> without ever calling the inner controller.
/// </summary>
public sealed class RigPttGuard : IPttController, IPttKeyState
{
    private readonly IPttController   _inner;
    private readonly IConfigStore     _configStore;
    private readonly IRigState?       _rig;
    private readonly PttKeyTracker    _tracker;
    private readonly ILogger          _logger;
    private readonly TimeProvider     _time;

    /// <summary>Creates the guard around <paramref name="inner"/>.</summary>
    public RigPttGuard(
        IPttController inner,
        IConfigStore   configStore,
        IRigState?     rig,
        PttKeyTracker  tracker,
        ILogger        logger,
        TimeProvider?  time = null)
    {
        _inner       = inner;
        _configStore = configStore;
        _rig         = rig;
        _tracker     = tracker;
        _logger      = logger;
        _time        = time ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public bool IsKeyed => _tracker.IsKeyed;

    /// <inheritdoc/>
    public void LoadAudio(float[] samples) => _inner.LoadAudio(samples);

    /// <inheritdoc/>
    public async Task KeyDownAsync(CancellationToken ct = default)
    {
        // FR-134: checked first. Every TX path comes through here, so this one test stops them all.
        if (!(_configStore.Current.Tx?.TransmitAllowed ?? true))
        {
            _logger.LogWarning("PTT: transmit refused — transmitting is switched off (tx.transmitAllowed=false).");
            throw new PttRefusedException("transmit-off");
        }

        var refusal = EvaluateInterlock();
        if (refusal is not null)
        {
            _logger.LogWarning("PTT interlock: transmit refused — {Reason}.", refusal);
            throw new PttRefusedException(refusal);
        }

        _tracker.Set(true);
        try
        {
            await _inner.KeyDownAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // Nothing was keyed by a failed key-down, or the controller has already unkeyed.
            _tracker.Set(false);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task KeyUpAsync(CancellationToken ct = default)
    {
        try
        {
            await _inner.KeyUpAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _tracker.Set(false);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The inner controller is owned (and disposed) by the DI container as its own registration;
    /// disposing it here as well would dispose it twice.
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        _tracker.Set(false);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The refusal reason, or <c>null</c> when the interlock is off or every condition holds.
    /// Reasons: rig-state-unknown, power-over-cap, power-unknown, mode-mismatch.
    /// </summary>
    internal string? EvaluateInterlock()
    {
        var interlock = _configStore.Current.Tx?.RigInterlock;
        if (interlock is not { Enabled: true }) return null;

        var reading = _rig is { CanReport: true } ? _rig.Reading : null;
        if (reading is null) return "rig-state-unknown";

        var maxAge = TimeSpan.FromSeconds(Math.Max(1, interlock.MaxStateAgeSeconds));
        if (_time.GetUtcNow() - reading.AtUtc > maxAge) return "rig-state-unknown";

        // The cap check applies only when a cap is configured; with none, power is not checked.
        if (_configStore.Current.Cat?.MaxRfPowerWatts is { } cap)
        {
            if (reading.PowerWatts is not { } watts) return "power-unknown";
            if (watts > cap) return "power-over-cap";
        }

        if (!string.IsNullOrEmpty(interlock.RequiredMode)
            && !string.Equals(reading.Mode, interlock.RequiredMode, StringComparison.OrdinalIgnoreCase))
            return "mode-mismatch";

        return null;
    }
}
