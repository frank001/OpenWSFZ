using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Appends decoded FT8 messages to an ALL.TXT file in WSJT-X compatible format
/// after each decode cycle (FR-028).
///
/// <para>
/// Line format (exactly matching WSJT-X ALL.TXT):
/// <code>
/// YYMMDD_HHMMSS     D.DDD Rx FT8 {snr,6} {dt,4:F1} {freq,4} {message}
/// </code>
/// </para>
///
/// <para>
/// The dial frequency is supplied by the caller as a <c>double</c> parameter
/// (<c>dialMhz</c>) rather than read from live state.  The caller (decode pump in
/// <c>Program.cs</c>) holds the frequency snapshot that was taken when the cycle's
/// audio window opened; using that snapshot — not the current live value — prevents
/// band-change boundary mislabeling (FR-032, defect dial-freq-snapshot).
/// </para>
///
/// <para>
/// The file is opened in append mode, written, and closed once per cycle (D2).
/// File write failures are logged at Warning and do not throw — the decode
/// pipeline and WebSocket broadcast are unaffected (D1).
/// </para>
/// </summary>
public sealed class AllTxtWriter
{
    private readonly IConfigStore          _configStore;
    private readonly ILogger<AllTxtWriter> _logger;
    private readonly DecodePathLogWriter?  _pathLog;

    /// <param name="configStore">Provides enabled/path config for the decode log.</param>
    /// <param name="logger">Logger for write-failure warnings.</param>
    public AllTxtWriter(
        IConfigStore           configStore,
        ILogger<AllTxtWriter>  logger)
        : this(configStore, logger, pathLog: null) { }

    /// <summary>As above, with the path log (FR-183) fed from every list this writer writes.</summary>
    internal AllTxtWriter(IConfigStore configStore, ILogger<AllTxtWriter> logger, DecodePathLogWriter? pathLog)
    {
        _pathLog     = pathLog;
        _configStore = configStore;
        _logger      = logger;
    }

    /// <summary>
    /// Appends one line per result to the configured ALL.TXT file.
    /// Returns immediately if decode logging is disabled, <paramref name="results"/> is empty,
    /// or the decode log configuration is unavailable (<c>null</c> — D-010 defence in depth).
    /// </summary>
    /// <param name="cycleUtc">
    ///   UTC wall-clock time at which the 15-second capture window began (the cycle-start
    ///   timestamp from <c>CycleFramer</c>).  The date component of each line is derived
    ///   from this value (D3).
    /// </param>
    /// <param name="dialMhz">
    ///   Dial frequency in MHz snapshotted at window-open time by the decode pump (FR-032).
    ///   Written verbatim to the D.DDD column — the caller is responsible for applying any
    ///   CAT/config fallback before calling this method.
    /// </param>
    /// <param name="results">Decoded messages from this cycle.</param>
    public async Task AppendAsync(DateTime cycleUtc, double dialMhz, IReadOnlyList<DecodeResult> results)
    {
        // D-010 defence in depth: read _configStore.Current.DecodeLog inside the try
        // block so this method cannot throw unguarded even if some future code path
        // reintroduces a null DecodeLog into IConfigStore.Current (the actual root
        // cause — a null-persisting POST /api/v1/config body — is fixed at the
        // source in WebApp.cs, but this method should be self-defending regardless).
        string? path = null;
        try
        {
            var config = _configStore.Current.DecodeLog;

            if (config is null || !config.Enabled || results.Count == 0)
                return;

            path = config.Path;

            // Create parent directories if they do not exist.
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            // Open in append mode (create if absent), write all lines, close (D2).
            await using (var writer = new StreamWriter(path, append: true, System.Text.Encoding.ASCII)
            {
                NewLine = "\r\n"
            })
            {
                foreach (var result in results)
                {
                    // D5: exact WSJT-X column layout.
                    string line = $"{DecodeLogFormat.Timestamp(cycleUtc, result.Time)}     {DecodeLogFormat.Dial(dialMhz)} Rx FT8 " +
                        $"{result.Snr,6} {DecodeLogFormat.Dt(result.Dt),4} {result.FreqHz,4} {result.Message}";
                    await writer.WriteLineAsync(line);
                }
            }

            // FR-183: the same list, after its lines are on disk. The path writer keeps its own failures to itself.
            if (_pathLog is not null)
                await _pathLog.AppendShownAsync(cycleUtc, dialMhz, results);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex,
                "FR-028: Failed to write decode log to '{Path}' — {Message}. " +
                "Decode results and WebSocket broadcast are unaffected.",
                path ?? "(unset)", ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex,
                "FR-028: Access denied writing decode log to '{Path}' — {Message}. " +
                "Decode results and WebSocket broadcast are unaffected.",
                path ?? "(unset)", ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "FR-028: Cannot write decode log to '{Path}' — {Message}. " +
                "Decode results and WebSocket broadcast are unaffected.",
                path ?? "(unset)", ex.Message);
        }
    }
}
