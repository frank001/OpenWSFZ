using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Appends one row per measured window to <c>noise-levels.csv</c>, in the folder of the configured ALL.TXT (NOISE-HUM, FR-188). Numbers, the cycle stamp and
/// <c>0</c>/<c>1</c> only: no message text, callsign or grid, and nothing derived from them. Follows <see cref="DecodePathLogWriter"/>: header only to a new or empty
/// file, CRLF, ASCII, appended, never rotated, one warning on an I/O failure. Not called from <see cref="AllTxtWriter"/>: ALL.TXT has no row for a silent cycle and
/// this file must.
/// </summary>
internal sealed class NoiseLevelWriter
{
    /// <summary>The file's name.</summary>
    internal const string FileName = "noise-levels.csv";

    /// <summary>The header row, written to a new or empty file only.</summary>
    internal const string Header = "utc,dial_mhz,level_dbfs,floor_db,ft8_band_db,hum50_db,hum100_db,tx,alert";

    private readonly IConfigStore _configStore;
    private readonly ILogger _logger;

    public NoiseLevelWriter(IConfigStore configStore, ILogger<NoiseLevelWriter> logger)
    {
        _configStore = configStore;
        _logger      = logger;
    }

    /// <summary>Appends the row, if decode logging and <c>decodeLog.noiseLog</c> are both on. A failure is one warning and changes nothing else.</summary>
    public async Task AppendAsync(NoiseLevelRow row)
    {
        string? path = null;
        try
        {
            var config = _configStore.Current.DecodeLog;
            if (config is null || !config.Enabled || !config.NoiseLog)
                return;

            var dir = System.IO.Path.GetDirectoryName(config.Path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            path = System.IO.Path.Combine(dir ?? "", FileName);

            bool needsHeader = !File.Exists(path) || new FileInfo(path).Length == 0;
            await using var writer = new StreamWriter(path, append: true, Encoding.ASCII) { NewLine = "\r\n" };
            if (needsHeader)
                await writer.WriteLineAsync(Header);
            await writer.WriteLineAsync(Format(row));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "FR-188: Cannot write the noise level file '{Path}' — {Message}. ALL.TXT, the decoder and the status bar are unaffected.",
                path ?? "(unset)", ex.Message);
        }
    }

    /// <summary>One CSV line (no line ending): <c>F1</c> numbers, invariant culture, <c>-0.0</c> written as <c>0.0</c>.</summary>
    internal static string Format(NoiseLevelRow row)
        => string.Join(',',
            row.Utc,
            row.DialMhz is { } dial ? DecodeLogFormat.Dial(dial) : "",
            F1(row.LevelDbfs), F1(row.FloorDb), F1(row.Ft8BandDb), F1(row.Hum50Db), F1(row.Hum100Db),
            row.Tx ? "1" : "0",
            row.Alert ? "1" : "0");

    private static string F1(double v)
    {
        var text = v.ToString("F1", CultureInfo.InvariantCulture);
        return text == "-0.0" ? "0.0" : text;
    }
}
