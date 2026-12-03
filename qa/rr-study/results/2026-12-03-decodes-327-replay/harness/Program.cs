// #327 replay (QA, spec 2026-12-03 section 4). One process per arm. Per cycle: optionally the partial pass on the first <cut> seconds (zero-filled),
// then the full-window staged decode, through the daemon's own entries. HK-037 / NFR-021: message text lives in memory only; the output file holds
// numbers and a SHA-256 of the full-window rows. Nothing else is written; logger text is dropped (only the abandoned= count of the lean: line is read).
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;

// args: <wav-list.txt> <out.csv> <cut seconds, or "off">
var wavs = File.ReadAllLines(args[0]).Where(l => l.Length > 0).ToArray();
bool on = args[2] != "off";
double cut = on ? double.Parse(args[2], CultureInfo.InvariantCulture) : 0;
int captured = on ? 180_000 - (int)Math.Round(12_000 * (15.0 - cut)) : 0;
int budgetMs = on ? (int)Math.Round((15.0 - cut) * 1000) - 200 : 0;

var log = new CountingLogger();
using var decoder = new Ft8Decoder(new Clock(), log);
// The station's decoder section (read 2026-12-03).
decoder.SetDecodeParams(5, 0.05f, 24);
decoder.SetCoherentFallbackAudio(CoherentFallbackAudio.Both);
decoder.SetCoherentFallbackResidualUngated(true);
decoder.SetCqApEnabled(true);
decoder.SetCoherentFallbackResidualCandidates(true);
decoder.SetCrossCyclePrior(true);
decoder.SetCrossCyclePriorShadow(false);
decoder.SetLeanThreads(Math.Min(Environment.ProcessorCount, 16));
decoder.SetEffort(DecoderEffort.Normal);

using var w = new StreamWriter(args[1]);
w.WriteLine("stamp,fullRows,alreadyShown,partialRows,partialOnly,partialWallMs,partialCpuMs,partialFailed,fullWallMs,abandoned,fullSha,batch1Rows,batch1Shown,laterShown");
var sw = new Stopwatch();
foreach (var path in wavs)
{
    var stamp = Path.GetFileNameWithoutExtension(path);
    var cycleStart = DateTime.ParseExact(stamp, "yyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    var pcm = ReadWav(path);

    var early = new HashSet<string>(StringComparer.Ordinal);
    double partialWall = 0, partialCpu = 0;
    bool failed = false;
    if (on)
    {
        var partial = new float[180_000];
        Array.Copy(pcm, partial, captured);
        sw.Restart();
        var r = await decoder.DecodePartialAsync(partial, captured, cycleStart, "40m", budgetMs);
        partialWall = sw.Elapsed.TotalMilliseconds;
        partialCpu = r.CpuMs;
        failed = r.Failed;
        foreach (var row in r.Rows) early.Add(row.Message);
    }

    var full = new List<(int Batch, DecodeResult Row)>();
    log.Abandoned = 0;
    sw.Restart();
    await decoder.DecodeStagedAsync(pcm, cycleStart, "40m", (n, batch) => { full.AddRange(batch.Select(x => (n, x))); return Task.CompletedTask; });
    double fullWall = sw.Elapsed.TotalMilliseconds;

    var sig = new StringBuilder();
    foreach (var (b, x) in full)
        sig.Append(b).Append('|').Append(x.Message).Append('|').Append(x.Snr).Append('|').Append(x.Dt.ToString("R", CultureInfo.InvariantCulture))
           .Append('|').Append(x.FreqHz).Append('\n');
    var fullTexts = full.Select(f => f.Row.Message).ToHashSet(StringComparer.Ordinal);
    w.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"{stamp},{full.Count},{full.Count(f => early.Contains(f.Row.Message))},{early.Count},{early.Count(t => !fullTexts.Contains(t))},{partialWall:F1},{partialCpu:F1},{(failed ? 1 : 0)},{fullWall:F1},{log.Abandoned},{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig.ToString())))},{full.Count(f => f.Batch == 1)},{full.Count(f => f.Batch == 1 && early.Contains(f.Row.Message))},{full.Count(f => f.Batch != 1 && early.Contains(f.Row.Message))}"));
}
Console.WriteLine($"done: {wavs.Length} cycles, arm {args[2]}, captured={captured}, budgetMs={budgetMs}, errors={log.Errors}");

static float[] ReadWav(string path)
{
    byte[] b = File.ReadAllBytes(path);
    if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF") throw new InvalidDataException("not a WAV file");
    int pos = 12, channels = 0, rate = 0, bits = 0, off = -1, len = 0;
    while (pos + 8 <= b.Length)
    {
        string id = Encoding.ASCII.GetString(b, pos, 4);
        int n = BitConverter.ToInt32(b, pos + 4);
        if (id == "fmt ") { channels = BitConverter.ToInt16(b, pos + 10); rate = BitConverter.ToInt32(b, pos + 12); bits = BitConverter.ToInt16(b, pos + 22); }
        else if (id == "data") { off = pos + 8; len = n; break; }
        pos += 8 + n + (n & 1);
    }
    if (channels != 1 || rate != 12_000 || bits != 16 || off < 0 || len / 2 != 180_000) throw new InvalidDataException("WAV assertion failed");
    var pcm = new float[180_000];
    for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(b, off + 2 * i) / 32768f;
    return pcm;
}

sealed class Clock : IClock { public DateTime UtcNow => DateTime.UtcNow; }

sealed class CountingLogger : ILogger<Ft8Decoder>
{
    private static readonly Regex Ab = new(@" abandoned=(\d+)", RegexOptions.Compiled);
    public int Abandoned;
    public int Errors;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
    {
        if (level >= LogLevel.Warning) Errors++;
        if (level != LogLevel.Information) return;
        var s = format(state, ex);
        if (s.Contains(" lean: ")) { var m = Ab.Match(s); if (m.Success) Abandoned += int.Parse(m.Groups[1].Value); }
    }
}
