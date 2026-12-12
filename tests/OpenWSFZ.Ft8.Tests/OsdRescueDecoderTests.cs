using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// OSD-RESCUE (FR-170, FR-172, FR-174), the managed side against a fake native layer, so that every row and tier is exact. Q-prefix calls only (NFR-021); no delay.
/// </summary>
public sealed class OsdRescueDecoderTests
{
    private static readonly DateTime T0 = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Fake : IFt8NativeInterop
    {
        public List<LeanCycleParams> Requests { get; } = [];
        public Queue<(string Message, byte Tier, byte Round)[]> Cycles { get; } = new();

        public int HashStateSize() => 4;
        public void HashStateSave(byte[] buffer) { }
        public void HashStateRestore(byte[] buffer) { }
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request)
        {
            Requests.Add(request);
            var rows = Cycles.Count > 0 ? Cycles.Dequeue() : [];
            var results = rows.Select((r, i) => new Ft8NativeResult { Message = r.Message, FreqHz = 1000 + i * 50, Snr = -12, Dt = 0.2f }).ToArray();
            return new LeanCycleOutcome(results, LeanCycleStats.None())
            {
                Tiers = rows.Select(r => r.Tier).ToArray(), Rounds = rows.Select(r => r.Round).ToArray(),
            };
        }
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0)
        {
            var o = DecodeLeanCycle(pcm, request);
            if (onRound0 is not null)
            {
                var idx = Enumerable.Range(0, o.Results.Length).Where(i => o.Rounds[i] == 0).ToArray();
                onRound0(new LeanRound0(idx.Select(i => o.Results[i]).ToArray(), idx.Select(i => o.Tiers[i]).ToArray()));
            }
            return o;
        }
        public LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections) => throw new NotSupportedException();
        public void LeanShutdown() { }
        public int GetHashTableRejectCount() => 0;
        public int GetH12DisplayingCount() => 0;
        public int GetH12AmbiguousCount() => 0;
        public int GetH12DivergentCount() => 0;
        public int GetH12SuppressedCount() => 0;
        public void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax) { }
        public (float DeltaFreqHz, float DeltaTimeS, float SyncScore, int CoarseDtSamp, int FineDtSamp) RefineCandidate(float[] pcm, int coarseFreqHz, float coarseTimeOffsetS)
            => throw new NotSupportedException();
        public float[] CoherentLlrAt(float[] pcm, float freqHz, float timeOffsetS) => throw new NotSupportedException();
        public byte[] EncodeMessage(string message) => throw new NotSupportedException();
        public (float[] Re, float[] Im) SubfeasComputeAnalytic(float[] pcm) => throw new NotSupportedException();
        public (int ReturnCode, float[] Shat) SubfeasFitSignal(float[] xARe, float[] xAIm, byte[] tones, float decodedDtS, float decodedFreqHz, IntPtr cancelFlag)
            => throw new NotSupportedException();
    }

    private sealed class Lines : ILogger<Ft8Decoder>
    {
        public List<string> All { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => All.Add(formatter(state, exception));
        public string LastLean => All.Last(l => l.Contains("lean:"));
    }

    private static float[] Pcm()
    {
        var pcm = new float[180_000];
        Array.Fill(pcm, 0.1f);
        return pcm;
    }

    private static (Ft8Decoder, Fake, Lines) Build(bool osd = true)
    {
        var fake = new Fake();
        var log = new Lines();
        var d = new Ft8Decoder(new FakeClock(T0), log, interop: fake);
        d.SetOsdRescue(osd);
        return (d, fake, log);
    }

    private static (string, byte, byte) Ordinary(string m, byte round = 0) => (m, LeanTier.A, round);
    private static (string, byte, byte) Osd(string m) => (m, LeanTier.Osd, 0);

    [Fact(DisplayName = "FR-174: the full-window cycle carries the rescue flag as set, a bare decoder starts off, and the partial pass never carries it")]
    public async Task Request_CarriesTheFlag_NotOnThePartialPass()
    {
        var (d, fake, log) = Build(osd: false);
        d.OsdRescue.Should().BeFalse();
        await d.DecodeAsync(Pcm(), T0, null);
        d.SetOsdRescue(true);
        await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);
        var window = new float[180_000];
        for (int i = 0; i < 156_000; i++) window[i] = (i & 1) == 0 ? 0.01f : -0.01f;
        await d.DecodePartialAsync(window, 156_000, T0.AddSeconds(30), null, 1000);

        fake.Requests.Select(r => r.OsdRescue).Should().Equal(false, true, false);
        log.All.First(l => l.Contains("lean:")).Should().NotContain("osd", "a flag-off cycle's line is unchanged");
    }

    [Theory(DisplayName = "FR-172: refused and counted: never heard, heard more than 60 minutes ago, heard only in the same cycle, a hashed field")]
    [InlineData("never")]
    [InlineData("old")]
    [InlineData("same-cycle")]
    [InlineData("hashed")]
    public async Task Refused(string why)
    {
        var (d, fake, log) = Build();
        var at = why == "old" ? T0.AddMinutes(60).AddSeconds(15) : T0.AddSeconds(15);
        string text = why == "hashed" ? "<...> Q1ABC RR73" : "Q1ABC Q2DEF -05";
        (string, byte, byte)[] heard = [Ordinary("CQ Q1ABC JO22"), Ordinary("CQ Q2DEF JO33")];
        fake.Cycles.Enqueue(why is "never" or "same-cycle" ? [] : heard);
        fake.Cycles.Enqueue(why == "same-cycle" ? [.. heard, Osd(text)] : [Osd(text)]);
        await d.DecodeAsync(Pcm(), T0, null);

        var rows = await d.DecodeAsync(Pcm(), at, null);

        rows.Should().NotContain(r => r.OsdRescued);
        log.LastLean.Should().Contain(" published=0 osd_gated_out=1 ");
    }

    [Fact(DisplayName = "FR-172, FR-171: a published or refused OSD row adds nothing to the seen store or to the cross-cycle prior store")]
    public async Task OsdRows_VouchForNobody()
    {
        var (d, fake, _) = Build();
        d.SetCrossCyclePrior(true);
        var batches = new List<IReadOnlyList<DecodeResult>>();
        Task Publish(int n, IReadOnlyList<DecodeResult> b) { batches.Add(b); return Task.CompletedTask; }
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0, null, Publish);
        int priors = d.CrossCyclePriorStoreCount;

        // At T0 + 45 min Q1ABC is published by an OSD row, and an OSD row of an unheard call is refused.
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Osd("CQ Q9ZZZ JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0.AddMinutes(45), null, Publish);
        batches[^1].Should().ContainSingle(r => r.OsdRescued);
        d.CrossCyclePriorStoreCount.Should().BeLessThanOrEqualTo(priors, "an OSD row is not a prior");

        // Had the OSD row refreshed Q1ABC, this would be published: the last real hearing is 61 minutes old.
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Osd("CQ Q9ZZZ JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0.AddMinutes(61), null, Publish);
        batches[^1].Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-171: a later non-OSD row of a refused word's text is published")]
    public async Task RefusedWord_DoesNotBlockTheRealOne()
    {
        var (d, fake, _) = Build();
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Ordinary("CQ Q1ABC JO22", round: 1)]);
        var all = new List<DecodeResult>();

        await d.DecodeStagedAsync(Pcm(), T0, null, (_, b) => { all.AddRange(b); return Task.CompletedTask; });

        all.Should().ContainSingle().Which.OsdRescued.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-172: a later non-OSD row of a published OSD word is not shown twice, but is heard")]
    public async Task PublishedOsdWord_LaterRealRowIsHeard()
    {
        var (d, fake, _) = Build();
        var all = new List<DecodeResult>();
        Task Publish(int n, IReadOnlyList<DecodeResult> b) { all.AddRange(b); return Task.CompletedTask; }
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0, null, Publish);
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Ordinary("CQ Q1ABC JO22", round: 1)]);
        all.Clear();
        await d.DecodeStagedAsync(Pcm(), T0.AddMinutes(45), null, Publish);

        all.Should().ContainSingle().Which.OsdRescued.Should().BeTrue();

        // Heard at T0 + 45 min by the later real row, so still fresh 61 minutes after the first hearing.
        all.Clear();
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0.AddMinutes(61), null, Publish);
        all.Should().ContainSingle();
    }

    [Fact(DisplayName = "FR-172: of an ordinary and an OSD row with the same text in one batch, the ordinary one is published, wherever it stands")]
    public async Task SameText_OrdinaryRowWins()
    {
        var (d, fake, _) = Build();
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22")]);
        await d.DecodeAsync(Pcm(), T0, null);
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Ordinary("CQ Q1ABC JO22")]);

        var rows = await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);

        rows.Should().ContainSingle().Which.OsdRescued.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-174: the cycle line counts attempts, CRC-valid words, published and gated-out rows and the step's CPU time")]
    public async Task CycleLine_ShowsTheCounts()
    {
        var (d, fake, log) = Build();
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22")]);
        await d.DecodeAsync(Pcm(), T0, null);
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Osd("CQ Q9ZZZ JO22")]);

        await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);

        log.LastLean.Should().Contain("osd attempts=0 crc=0 published=1 osd_gated_out=1").And.Contain(" osd=0.0 ");
    }
}
