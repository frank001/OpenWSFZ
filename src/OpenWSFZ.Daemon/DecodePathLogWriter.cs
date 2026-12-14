using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Appends which decode path made each row to <c>decode-paths.csv</c>, in the folder of the configured ALL.TXT (PATH-LOG, FR-183). Numbers and fixed names only:
/// no message text, callsign or grid, and nothing derived from them (FR-184).
/// <para>
/// <c>shown</c> rows come from <see cref="AllTxtWriter"/>, from the very list it has just written; withheld rows come from the decoder through the pump. Both only
/// with <c>decodeLog.enabled</c> and <c>decodeLog.pathLog</c>. A write failure is one warning and changes nothing else.
/// </para>
/// </summary>
internal sealed class DecodePathLogWriter
{
    /// <summary>The file's name.</summary>
    internal const string FileName = "decode-paths.csv";

    /// <summary>The header row, written to a new or empty file only.</summary>
    internal const string Header = "utc,dial_mhz,snr,dt,freq_hz,path,round,pass,status,osd";

    private readonly IConfigStore _configStore;
    private readonly ILogger _logger;

    public DecodePathLogWriter(IConfigStore configStore, ILogger<DecodePathLogWriter> logger)
    {
        _configStore = configStore;
        _logger      = logger;
    }

    /// <summary>One <c>shown</c> row per result, in the order given: the lines ALL.TXT has just gained.</summary>
    public Task AppendShownAsync(DateTime cycleUtc, double dialMhz, IReadOnlyList<DecodeResult> results)
        => AppendAsync(results.Count, i =>
        {
            var r = results[i];
            return Row(cycleUtc, r.Time, dialMhz, r.Snr, r.Dt, r.FreqHz, r.DecodedBy, r.DecodeRound, r.PartialPass ? "partial" : "full", "shown", Flags(r));
        });

    /// <summary>One <c>hidden</c> or <c>gated</c> row per record. The partial pass withholds nothing, so these are all <c>full</c>.</summary>
    public Task AppendWithheldAsync(DateTime cycleUtc, double dialMhz, IReadOnlyList<WithheldDecode> records)
        => AppendAsync(records.Count, i =>
        {
            var r = records[i];
            return Row(cycleUtc, r.Time, dialMhz, r.Snr, r.Dt, r.FreqHz, r.Path, r.Round, "full",
                r.Reason == DecodeWithheldReason.Hidden ? "hidden" : "gated", osd: "");
        });

    /// <summary>The name a path is written under (spec section 3).</summary>
    internal static string NameOf(DecodePath path) => path switch
    {
        DecodePath.A         => "A",
        DecodePath.StartCut  => "START-CUT",
        DecodePath.B         => "B",
        DecodePath.CqAp      => "CQ-AP",
        DecodePath.QsoAp     => "QSO-AP",
        DecodePath.OsdRescue => "OSD-RESCUE",
        DecodePath.OsdWeak   => "OSD-WEAK",
        DecodePath.OsdRescue3 => "OSD-RESCUE3",
        DecodePath.Template  => "TEMPLATE",
        _                    => "UNKNOWN",
    };

    private static string Flags(DecodeResult r)
    {
        if (!r.OsdRescued) return "";
        var flags = new List<string>(3);
        if (r.OsdActionable) flags.Add("act");
        if (r.OsdUnconfirmed) flags.Add("unconf");
        if (r.OsdInQso) flags.Add("qso");
        return string.Join('+', flags);
    }

    private static string Row(DateTime cycleUtc, string time, double dialMhz, int snr, double dt, int freqHz, DecodePath path, int? round, string pass, string status, string osd)
        => string.Join(',',
            DecodeLogFormat.Timestamp(cycleUtc, time), DecodeLogFormat.Dial(dialMhz), snr.ToString(CultureInfo.InvariantCulture), DecodeLogFormat.Dt(dt),
            freqHz.ToString(CultureInfo.InvariantCulture), NameOf(path), round?.ToString(CultureInfo.InvariantCulture) ?? "", pass, status, osd);

    private async Task AppendAsync(int count, Func<int, string> row)
    {
        string? path = null;
        try
        {
            var config = _configStore.Current.DecodeLog;
            if (config is null || !config.Enabled || !config.PathLog || count == 0)
                return;

            var dir = System.IO.Path.GetDirectoryName(config.Path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            path = System.IO.Path.Combine(dir ?? "", FileName);

            bool needsHeader = !File.Exists(path) || new FileInfo(path).Length == 0;
            await using var writer = new StreamWriter(path, append: true, Encoding.ASCII) { NewLine = "\r\n" };
            if (needsHeader)
                await writer.WriteLineAsync(Header);
            for (int i = 0; i < count; i++)
                await writer.WriteLineAsync(row(i));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "FR-183: Cannot write the decode path log '{Path}' — {Message}. ALL.TXT, the panel and every feed are unaffected.",
                path ?? "(unset)", ex.Message);
        }
    }
}
