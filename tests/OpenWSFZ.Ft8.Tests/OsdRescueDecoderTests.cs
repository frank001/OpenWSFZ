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

    [Fact(DisplayName = "FR-175: an OSD text that another tier publishes later in the cycle is published once, by that tier, and is heard")]
    public async Task LaterRealRow_ReplacesTheOsdRow()
    {
        var (d, fake, log) = Build();
        var batches = new List<(int Number, IReadOnlyList<DecodeResult> Rows)>();
        Task Publish(int n, IReadOnlyList<DecodeResult> b) { batches.Add((n, b)); return Task.CompletedTask; }
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0, null, Publish);
        batches.Clear();
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Ordinary("CQ Q1ABC JO22", round: 1)]);
        await d.DecodeStagedAsync(Pcm(), T0.AddMinutes(45), null, Publish);

        batches.Select(b => b.Number).Should().Equal(1, 2);
        batches[0].Rows.Should().BeEmpty("the OSD row is not in batch 1");
        batches[1].Rows.Should().ContainSingle().Which.OsdRescued.Should().BeFalse();
        log.LastLean.Should().Contain(" published=0 osd_gated_out=0 ");

        // Heard at T0 + 45 min by the real row, so still fresh 61 minutes after the first hearing.
        batches.Clear();
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0.AddMinutes(61), null, Publish);
        batches.Select(b => b.Number).Should().Equal(1, 5);
        batches[1].Rows.Should().ContainSingle().Which.OsdRescued.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-175: with the setting on, batches 1 and 2 are those of the setting off; the OSD rows follow in a last batch of their own")]
    public async Task OrdinaryBatches_AreUnchanged_OsdRowsComeLast()
    {
        async Task<List<(int Number, string Rows)>> Run(bool osd)
        {
            var (d, fake, _) = Build(osd);
            var batches = new List<(int, string)>();
            Task Publish(int n, IReadOnlyList<DecodeResult> b)
            {
                batches.Add((n, string.Join(";", b.Select(r => $"{r.Message}|{r.FreqHz}|{r.OsdRescued}"))));
                return Task.CompletedTask;
            }
            fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22"), Ordinary("CQ Q2DEF JO33")]);
            await d.DecodeStagedAsync(Pcm(), T0, null, Publish);
            // Native adds OSD rows inside round 0 only with the flag; the ordinary rows are the same. Q1ABC is also heard in THIS cycle, before the gate.
            (string, byte, byte)[] ordinary = [Ordinary("CQ Q3GHI JO44"), Ordinary("Q1ABC Q3GHI -07"), Ordinary("Q2DEF Q3GHI -09", round: 1)];
            fake.Cycles.Enqueue(osd ? [.. ordinary, Osd("CQ Q1ABC JO22"), Osd("CQ Q2DEF JO33")] : ordinary);   // after them: the fake numbers frequencies by position
            await d.DecodeStagedAsync(Pcm(), T0.AddSeconds(15), null, Publish);
            return batches;
        }

        var off = await Run(osd: false);
        var on = await Run(osd: true);

        on.Take(off.Count).Should().Equal(off);
        on.Should().HaveCount(off.Count + 1);
        on[^1].Number.Should().Be(5);
        on[^1].Rows.Should().Contain("CQ Q1ABC JO22|").And.Contain("CQ Q2DEF JO33|").And.NotContain("|False");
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

    [Fact(DisplayName = "FR-177: decoder.osdWeak sets its own flag, rescue off or on; a bare decoder starts off; the partial pass never carries it")]
    public async Task WeakRequest_CarriesItsOwnFlag()
    {
        var (d, fake, _) = Build(osd: false);
        d.OsdWeak.Should().BeFalse();
        await d.DecodeAsync(Pcm(), T0, null);
        d.SetOsdWeak(true);
        await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);
        var window = new float[180_000];
        for (int i = 0; i < 156_000; i++) window[i] = (i & 1) == 0 ? 0.01f : -0.01f;
        await d.DecodePartialAsync(window, 156_000, T0.AddSeconds(30), null, 1000);

        fake.Requests.Select(r => r.OsdWeak).Should().Equal(false, true, false);
        fake.Requests.Select(r => r.OsdRescue).Should().OnlyContain(r => !r);
    }

    [Fact(DisplayName = "FR-177: with only osdWeak on, its rows pass the gate, are published last, a refused one is counted, and the line carries the step's counts and time")]
    public async Task WeakOnly_RowsAreGatedAndTheLineCountsThem()
    {
        var (d, fake, log) = Build(osd: false);
        d.SetOsdWeak(true);
        var batches = new List<(int Number, IReadOnlyList<DecodeResult> Rows)>();
        Task Publish(int n, IReadOnlyList<DecodeResult> b) { batches.Add((n, b)); return Task.CompletedTask; }
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22")]);
        await d.DecodeStagedAsync(Pcm(), T0, null, Publish);
        batches.Clear();
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Osd("CQ Q9ZZZ JO22")]);

        await d.DecodeStagedAsync(Pcm(), T0.AddSeconds(15), null, Publish);

        batches[^1].Number.Should().Be(Ft8Decoder.LeanBatchOsd);
        batches[^1].Rows.Should().ContainSingle().Which.OsdRescued.Should().BeTrue();
        log.LastLean.Should().Contain("osd attempts=0 crc=0 published=1 osd_gated_out=1 osd_act=1 osd_unconfirmed=0 osd_qso=0 osdw attempts=0 crc=0 ")
            .And.Contain(" osdw=0.0 ").And.NotContain(" osd=0.0 ", "the rescue's time is printed only when the rescue is on");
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
