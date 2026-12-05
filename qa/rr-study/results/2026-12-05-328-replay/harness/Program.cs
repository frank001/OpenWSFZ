// #328 replay (QA, spec 2026-12-05 section 4.3). One process per build: the same cycles through the daemon's own staged decode.
// HK-037 / NFR-021: message text lives in memory only. cycles.csv holds counts and times; rows.csv holds a SHA-256 prefix of each text with numbers
// and stays in _qa-scratch. Logger text is dropped; only counts are read from the lean: line.
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;

// args: <wav-list.txt> <out-prefix>
var wavs = File.ReadAllLines(args[0]).Where(l => l.Length > 0).ToArray();
var log = new CountingLogger();
using var decoder = new Ft8Decoder(new Clock(), log);
// The station's decoder section (as the #327 replay read it, 2026-12-03).
decoder.SetDecodeParams(5, 0.05f, 24);
decoder.SetCoherentFallbackAudio(CoherentFallbackAudio.Both);
decoder.SetCoherentFallbackResidualUngated(true);
decoder.SetCqApEnabled(true);
decoder.SetCoherentFallbackResidualCandidates(true);
decoder.SetCrossCyclePrior(true);
decoder.SetCrossCyclePriorShadow(false);
decoder.SetLeanThreads(Math.Min(Environment.ProcessorCount, 16));
decoder.SetEffort(DecoderEffort.Normal);

using var c = new StreamWriter(args[1] + "-cycles.csv");
using var r = new StreamWriter(args[1] + "-rows.csv");
c.WriteLine("stamp,rows,wallMs,candidates,fitNone,fitEdge,abandoned,leanLines");
r.WriteLine("stamp,textSha,freqHz,dt,batch");
var sw = new Stopwatch();
foreach (var path in wavs)
{
    var stamp = Path.GetFileNameWithoutExtension(path);
    var cycleStart = DateTime.ParseExact(stamp, "yyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    var pcm = ReadWav(path);
    var full = new List<(int Batch, DecodeResult Row)>();
    log.Reset();
    sw.Restart();
    await decoder.DecodeStagedAsync(pcm, cycleStart, "40m", (n, batch) => { full.AddRange(batch.Select(x => (n, x))); return Task.CompletedTask; });
    double wall = sw.Elapsed.TotalMilliseconds;
    c.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{stamp},{full.Count},{wall:F1},{log.Candidates},{log.FitNone},{log.FitEdge},{log.Abandoned},{log.LeanLines}"));
    foreach (var (b, x) in full)
        r.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{stamp},{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(x.Message)))[..16]},{x.FreqHz},{x.Dt:F1},{b}"));
}
Console.WriteLine($"done: {wavs.Length} cycles, warnings+errors={log.Errors}");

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
    public int Candidates, FitNone, FitEdge, Abandoned, LeanLines, Errors;
    public void Reset() => Candidates = FitNone = FitEdge = Abandoned = LeanLines = 0;
    private static int Sum(string s, string pattern) => Regex.Matches(s, pattern).Sum(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
    {
        if (level >= LogLevel.Warning) Errors++;
        if (level != LogLevel.Information) return;
        var s = format(state, ex);
        if (!s.Contains(" lean: ")) return;
        LeanLines++;
        var m = Regex.Match(s, @" lean: candidates=(\d+)");
        Candidates += int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        FitNone += Sum(s, @"\bfitNone=(\d+)");
        FitEdge += Sum(s, @"\bfit_edge=(\d+)");
        Abandoned += Sum(s, @" abandoned=(\d+)");
    }
}
