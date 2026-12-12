// SHADOW replay (QA, Architect spec 2026-12-12-1535 section 2): the whole night in order on main's decoder with T1-ROUND0 ON (today's default) and crossCyclePriorShadow ON.
// HK-037 / NFR-021: <prefix>-rows.csv holds message text and lives only under _qa-scratch\call-check; the other outputs are numbers.
// args: <wav-list.txt> <out-prefix>
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;
using OpenWSFZ.Ft8.Interop;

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
decoder.SetCrossCyclePriorShadow(true);                 // the ONLY difference from the START-CUT OFF arm: the shadow null runs (counted, never published)
decoder.SetCoherentFallbackPrimaryUngated(true);       // today's default (T1-ROUND0 ON)
decoder.SetLeanThreads(Math.Min(Environment.ProcessorCount, 16));
decoder.SetEffort(DecoderEffort.Normal);

using var c = new StreamWriter(args[1] + "-cycles.csv");
using var r = new StreamWriter(args[1] + "-rows.csv");
c.WriteLine("stamp,rows,wallMs,candidates,fitNone,fitEdge,abandoned,leanLines,bElig,bAtt,bCrc,bF1b,bGated,bPub,bEdge,bSkip");
r.WriteLine("stamp	freqHz	dt	snr	batch	text");
using var xw = new StreamWriter(args[1] + "-xc.tsv");
xw.WriteLine("stamp\tkind\tage\tsstar\tsp\toffHz\toffS\tpriorFreq\tpriorDt\tpriorBatch\tvetoed");
var xc = new XcSink();
decoder.CrossCyclePriorProbe = xc;
using var xl = new StreamWriter(args[1] + "-xcline.csv");
xl.WriteLine("stamp,outcome,testedLive,testedShadow,detected,shadowDetected,published,abandoned,shadowAbandoned,vetoed,shadowVetoed,parityRejected,shadowParityRejected");
var sw = new Stopwatch();
foreach (var path in wavs)
{
    var stamp = Path.GetFileNameWithoutExtension(path);
    var cycleStart = DateTime.ParseExact(stamp, "yyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    var pcm = ReadWav(path);
    var full = new List<(int Batch, DecodeResult Row)>();
    log.ResetRest(); log.Reset(); xc.Rows.Clear();
    sw.Restart();
    await decoder.DecodeStagedAsync(pcm, cycleStart, "40m", (n, batch) => { full.AddRange(batch.Select(x => (n, x))); return Task.CompletedTask; });
    double wall = sw.Elapsed.TotalMilliseconds;
    c.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{stamp},{full.Count},{wall:F1},{log.Candidates},{log.FitNone},{log.FitEdge},{log.Abandoned},{log.LeanLines},{log.BElig},{log.BAtt},{log.BCrc},{log.BF1b},{log.BGated},{log.BPub},{log.BEdge},{log.BSkip}"));
    foreach (var (b, x) in full)
        r.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{stamp}	{x.FreqHz}	{x.Dt:F1}	{x.Snr}	{b}	{x.Message}"));
    foreach (var q in xc.Rows)
        xw.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{stamp}\t{(int)q.Kind}\t{q.AgeCycles}\t{q.SStar:F5}\t{q.SP:F5}\t{q.OffsetHz:F3}\t{q.OffsetS:F3}\t{q.PriorFreqHz:F2}\t{q.PriorDt:F3}\t{q.PriorBatch}\t{(q.Vetoed ? 1 : 0)}"));
    xl.WriteLine(stamp + "," + log.Xc);
    c.Flush(); r.Flush(); xw.Flush(); xl.Flush();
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
    public int Candidates, FitNone, FitEdge, Abandoned, LeanLines, Errors, BElig, BAtt, BCrc, BF1b, BGated, BPub, BEdge, BSkip;
    public string Xc = ",,,,,,";
    public void Reset() => Xc = ",,,,,,";
    public void ResetRest() => Candidates = FitNone = FitEdge = Abandoned = LeanLines = BElig = BAtt = BCrc = BF1b = BGated = BPub = BEdge = BSkip = 0;
    private static int Sum(string s, string pattern) => Regex.Matches(s, pattern).Sum(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
    {
        if (level >= LogLevel.Warning) Errors++;
        if (level != LogLevel.Information) return;
        var s = format(state, ex);
        if (s.StartsWith("Cross-cycle prior:", StringComparison.Ordinal))   // counts and numbers only (the line carries no text)
        {
            string Get(string k) => Regex.Match(s, @"\b" + k + @"=([A-Za-z0-9_\-\.]+?)(?:,|\.$|$)").Groups[1].Value;
            Xc = string.Join(",", Get("outcome"), Get("testedLive"), Get("testedShadow"), Get("detected"), Get("shadowDetected"), Get("published"), Get("abandoned"), Get("shadowAbandoned"),
                             Get("vetoedColocated"), Get("shadowVetoedColocated"), Get("parityRejected"), Get("shadowParityRejected"));
            return;
        }
        if (!s.Contains(" lean: ")) return;
        LeanLines++;
        var m = Regex.Match(s, @" lean: candidates=(\d+)");
        Candidates += int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        FitNone += Sum(s, @"\bfitNone=(\d+)");
        FitEdge += Sum(s, @"\bfit_edge=(\d+)");
        Abandoned += Sum(s, @" abandoned=(\d+)");
        BElig += Sum(s, @"tierB: eligible=(\d+)"); BAtt += Sum(s, @" attempted=(\d+)"); BCrc += Sum(s, @" crc=(\d+)"); BF1b += Sum(s, @" f1b=(\d+)");
        BGated += Sum(s, @" gated=(\d+)"); BPub += Sum(s, @" published=(\d+)"); BEdge += Sum(s, @" edge=(\d+)"); BSkip += Sum(s, @" skipped=(\d+)");
    }
}

sealed class XcSink : ICrossCyclePriorProbe
{
    public readonly List<CrossCycleTestRecord> Rows = new();
    public void OnTemplateTested(in CrossCycleTestRecord record) => Rows.Add(record);
}
