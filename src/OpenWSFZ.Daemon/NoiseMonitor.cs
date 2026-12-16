using System.Globalization;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon;

/// <summary>
/// NOISE-HUM (FR-187, FR-188): measures every full decode window off the decode path, keeps the last 240 rows, feeds the hum alert, publishes the
/// <c>noise</c> event and appends the file row.
///
/// <para>
/// <b>Off the decode path.</b> <see cref="Offer"/> never waits: it claims the single measurement slot, copies the window (720 kB, so the measurement
/// cannot race anything that touches the decoder's array) and hands the rest to the thread pool. A window that arrives while one measurement is still running is
/// skipped, counted in <see cref="SkippedCount"/> and logged once at debug level. A measurement that throws is one warning and nothing else.
/// </para>
///
/// <para>The history is memory, not the CSV: it works with <c>noiseLog</c> false and with <c>decodeLog.enabled</c> false.</para>
/// </summary>
internal sealed class NoiseMonitor : INoiseHistory
{
    private readonly Func<DateTime, DateTime, bool>        _wasKeyed;
    private readonly Func<NoiseLevelRow, Task>              _write;
    private readonly Action<NoiseLevelRow>                  _publish;
    private readonly ILogger                                _logger;
    private readonly Func<float[], NoiseMeasurementResult>  _measure;

    private readonly NoiseHumAlert _alert = new();
    private readonly Queue<NoiseLevelRow> _history = new(NoiseHistory.Capacity + 1);
    private readonly object _historyLock = new();
    private int  _inFlight;
    private long _skipped;
    private long _measured;
    private TaskCompletionSource? _idle;

    /// <param name="wasKeyed">Was the transmitter keyed at any point in <c>[from, to]</c> (UTC)?</param>
    /// <param name="write">Appends a row to the file (its own settings check).</param>
    /// <param name="publish">Sends the row to every connected page.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="measure">Test seam: the measurement. Defaults to <see cref="NoiseMeasurement.Measure(ReadOnlySpan{float})"/>.</param>
    public NoiseMonitor(
        Func<DateTime, DateTime, bool> wasKeyed,
        Func<NoiseLevelRow, Task>      write,
        Action<NoiseLevelRow>          publish,
        ILogger                        logger,
        Func<float[], NoiseMeasurementResult>? measure = null)
    {
        _wasKeyed = wasKeyed;
        _write    = write;
        _publish  = publish;
        _logger   = logger;
        _measure  = measure ?? (pcm => NoiseMeasurement.Measure(pcm));
    }

    /// <summary>Windows skipped because a measurement was still running.</summary>
    public long SkippedCount => Interlocked.Read(ref _skipped);

    /// <summary>Windows measured and published.</summary>
    public long MeasuredCount => Interlocked.Read(ref _measured);

    /// <summary>
    /// Offers one full window. Returns at once; never throws. Called by the pump after its dial-frequency check, so a discarded window is not measured.
    /// </summary>
    public void Offer(float[] pcm, DateTime cycleStart, double? dialMhz)
    {
        try
        {
            if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0)
            {
                Interlocked.Increment(ref _skipped);
                _logger.LogDebug("NOISE-HUM: window {CycleStart:HH:mm:ss} not measured, the previous measurement is still running.", cycleStart);
                return;
            }

            var copy = pcm.AsSpan().ToArray();
            var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _idle, idle);
            _ = Task.Run(async () =>
            {
                try { await RunAsync(copy, cycleStart, dialMhz).ConfigureAwait(false); }
                finally
                {
                    Volatile.Write(ref _inFlight, 0);
                    idle.TrySetResult();
                }
            });
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _inFlight, 0);
            _logger.LogWarning(ex, "NOISE-HUM: window {CycleStart:HH:mm:ss} not measured — {Message}. Decoding is unaffected.", cycleStart, ex.Message);
        }
    }

    /// <summary>Test seam: completes when the measurement in flight (if any) has finished, its row published and written.</summary>
    internal Task WhenIdleAsync() => Volatile.Read(ref _idle)?.Task ?? Task.CompletedTask;

    /// <inheritdoc/>
    public IReadOnlyList<NoiseLevelRow> Snapshot()
    {
        lock (_historyLock) return _history.ToArray();
    }

    private async Task RunAsync(float[] pcm, DateTime cycleStart, double? dialMhz)
    {
        try
        {
            var m = _measure(pcm);
            if (!m.IsFinite)
            {
                _logger.LogDebug("NOISE-HUM: window {CycleStart:HH:mm:ss} gave a non-finite number and is not recorded.", cycleStart);
                return;
            }

            bool tx = _wasKeyed(cycleStart, cycleStart + DecodePumpWindow);
            double hum = Math.Max(m.Hum50Db, m.Hum100Db);
            var (alert, baseline) = _alert.Add(hum, tx, dialMhz);
            var row = new NoiseLevelRow(
                cycleStart.ToString("yyMMdd_HHmmss", CultureInfo.InvariantCulture), dialMhz,
                m.LevelDbfs, m.FloorDb, m.Ft8BandDb, m.Hum50Db, m.Hum100Db, tx, alert, baseline);

            lock (_historyLock)
            {
                _history.Enqueue(row);
                while (_history.Count > NoiseHistory.Capacity) _history.Dequeue();
            }
            Interlocked.Increment(ref _measured);

            _publish(row);
            await _write(row).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "NOISE-HUM: window {CycleStart:HH:mm:ss} not measured — {Message}. Decoding is unaffected.", cycleStart, ex.Message);
        }
    }

    private static readonly TimeSpan DecodePumpWindow = TimeSpan.FromSeconds(15);
}
