using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// OSD-ACT (FR-179..FR-181): the live pair / grid test on ordered-statistics rows, as pure rules and through the decoder against a fake native layer. Q-prefix calls only
/// (NFR-021); no delay.
/// </summary>
public sealed class OsdActDecoderTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Fake : IFt8NativeInterop
    {
        public Queue<(string Message, byte Tier)[]> Cycles { get; } = new();

        public int HashStateSize() => 4;
        public void HashStateSave(byte[] buffer) { }
        public void HashStateRestore(byte[] buffer) { }
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request)
        {
            var rows = Cycles.Count > 0 ? Cycles.Dequeue() : [];
            var results = rows.Select((r, i) => new Ft8NativeResult { Message = r.Message, FreqHz = 1000 + i * 50, Snr = -12, Dt = 0.2f }).ToArray();
            return new LeanCycleOutcome(results, LeanCycleStats.None()) { Tiers = rows.Select(r => r.Tier).ToArray(), Rounds = new byte[rows.Length] };
        }
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0)
        {
            var o = DecodeLeanCycle(pcm, request);
            onRound0?.Invoke(new LeanRound0(o.Results, o.Tiers));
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

    private static (Ft8Decoder, Fake, Lines) Build(bool show = false)
    {
        var fake = new Fake();
        var log = new Lines();
        var d = new Ft8Decoder(new FakeClock(T0), log, interop: fake);
        d.SetOsdRescue(true);
        d.SetOsdShowUnconfirmed(show);
        return (d, fake, log);
    }

    private static (string, byte) Ordinary(string m) => (m, LeanTier.A);
    private static (string, byte) Osd(string m) => (m, LeanTier.Osd);

    private static OsdActTest Store(params (double Minutes, string Message)[] heard)
    {
        var store = new OsdActTest();
        foreach (var (minutes, message) in heard) store.Record([message], T0.AddMinutes(minutes));
        return store;
    }

    // ── The rules ────────────────────────────────────────────────────────────

    [Theory(DisplayName = "FR-179: pair: seen together within 60 minutes passes, either way round; separately, 61 minutes ago or in the same cycle fails")]
    [InlineData("Q1ABC Q2DEF RR73", 0.0, 60.0, true)]
    [InlineData("Q2DEF Q1ABC -10", 0.0, 15.0, true)]
    [InlineData("Q1ABC Q2DEF 73", 0.0, 61.0, false)]
    [InlineData("Q1ABC Q2DEF 73", 15.0, 15.0, false)]
    public void Pair(string message, double heardAt, double at, bool actionable)
        => Store((heardAt, "Q2DEF Q1ABC -05")).IsActionable(message, T0.AddMinutes(at)).Should().Be(actionable);

    [Fact(DisplayName = "FR-179: pair: the two calls heard only apart do not pass")]
    public void Pair_Apart_Fails()
        => Store((0, "CQ Q1ABC JO22"), (0, "CQ Q2DEF JO33"), (0, "Q1ABC Q3GHI -05")).IsActionable("Q1ABC Q2DEF -05", T0.AddMinutes(1)).Should().BeFalse();

    [Theory(DisplayName = "FR-179: grid: the same grid from the same call passes (any earlier time); another grid, or a call that never sent one, fails")]
    [InlineData("CQ Q1ABC JO22", true)]
    [InlineData("CQ DX Q1ABC JO22", true)]
    [InlineData("CQ Q1ABC JO23", false)]
    [InlineData("CQ Q4JKL JO22", false)]
    public void Grid(string message, bool actionable)
        => Store((0, "CQ Q1ABC JO22"), (0, "CQ Q4JKL")).IsActionable(message, T0.AddHours(5)).Should().Be(actionable);

    [Fact(DisplayName = "FR-179: every applicable test must pass: a pair seen together with a grid its sender never sent is not actionable")]
    public void BothTests()
    {
        var store = Store((0, "Q1ABC Q2DEF -05"), (0, "CQ Q2DEF JO33"));
        store.IsActionable("Q1ABC Q2DEF JO33", T0.AddMinutes(1)).Should().BeTrue();
        store.IsActionable("Q1ABC Q2DEF JO34", T0.AddMinutes(1)).Should().BeFalse();
        store.IsActionable("Q1ABC Q2DEF JO33", T0.AddMinutes(90)).Should().BeFalse("the grid still passes, the pair no longer does");
    }

    [Theory(DisplayName = "FR-179: a row to which neither test applies is not actionable")]
    [InlineData("CQ Q1ABC")]
    [InlineData("Q1ABC <...> -05")]
    [InlineData("Q1ABC RR73; Q2DEF <Q3GHI> -12")]
    [InlineData("TNXFER73GL")]
    public void NothingToTest(string message)
        => Store((0, message)).IsActionable(message, T0.AddMinutes(1)).Should().BeFalse();

    [Theory(DisplayName = "FR-179: the sending call and grid, as the desk rule reads them")]
    [InlineData("CQ Q1ABC JO22", "Q1ABC", "JO22")]
    [InlineData("CQ POTA Q1ABC JO22", "Q1ABC", "JO22")]
    [InlineData("Q1ABC <Q2DEF> R JO33", "Q2DEF", "JO33")]
    [InlineData("TU; Q1ABC Q2DEF JO33", "Q2DEF", "JO33")]
    [InlineData("Q1ABC <...> JO33", null, null)]
    [InlineData("Q1ABC Q2DEF RR73", null, null)]
    [InlineData("Q1ABC Q2DEF -05", null, null)]
    [InlineData("CQ Q1ABC", null, null)]
    [InlineData("Q1ABC Q2DEF SS99", null, null)]
    public void SenderGrid(string message, string? call, string? grid)
    {
        var got = OsdActTest.SenderGrid(message);
        if (call is null) got.Should().BeNull();
        else got.Should().Be((call, grid!));
    }

    // ── Through the decoder ──────────────────────────────────────────────────

    [Fact(DisplayName = "FR-180: an actionable row is published unmarked; a failing one is by default nowhere and only counted")]
    public async Task Default_ActionablePublished_FailingHidden()
    {
        var (d, fake, log) = Build();
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22"), Ordinary("CQ Q2DEF JO33")]);
        await d.DecodeAsync(Pcm(), T0, null);
        fake.Cycles.Enqueue([Osd("CQ Q1ABC JO22"), Osd("Q1ABC Q2DEF -05")]);   // the second passes the gate (both heard) but the pair was never seen

        var rows = await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);

        rows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.Message == "CQ Q1ABC JO22" && r.OsdRescued && r.OsdActionable && !r.OsdUnconfirmed);
        log.LastLean.Should().Contain(" published=1 osd_gated_out=0 osd_act=1 osd_unconfirmed=1");
    }

    [Fact(DisplayName = "FR-181: with the show setting on, a failing row is published marked unconfirmed, and only that row")]
    public async Task Shown_IsMarked()
    {
        var (d, fake, log) = Build(show: true);
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22"), Ordinary("CQ Q2DEF JO33")]);
        await d.DecodeAsync(Pcm(), T0, null);
        fake.Cycles.Enqueue([Ordinary("CQ Q3GHI JO44"), Osd("Q1ABC Q2DEF -05")]);

        var rows = await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);

        rows.Where(r => r.OsdUnconfirmed).Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.OsdRescued && !r.OsdActionable);
        rows.Where(r => !r.OsdRescued).Should().OnlyContain(r => !r.OsdUnconfirmed && !r.OsdActionable);
        log.LastLean.Should().Contain(" published=1 osd_gated_out=0 osd_act=0 osd_unconfirmed=1");
    }

    [Fact(DisplayName = "FR-179: an ordered-statistics row enters neither store, actionable or not")]
    public async Task OsdRows_FeedNeitherStore()
    {
        var (d, fake, _) = Build(show: true);
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22"), Ordinary("CQ Q2DEF JO33")]);
        await d.DecodeAsync(Pcm(), T0, null);
        fake.Cycles.Enqueue([Osd("Q1ABC Q2DEF -05"), Osd("CQ Q1ABC JO22")]);
        await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);
        fake.Cycles.Enqueue([Osd("Q1ABC Q2DEF -07")]);

        var rows = await d.DecodeAsync(Pcm(), T0.AddSeconds(30), null);

        rows.Should().ContainSingle().Which.OsdUnconfirmed.Should().BeTrue("the earlier OSD row did not make the pair seen");
    }

    private static Ft8ApConstraints Engaged(string mycall, string hiscall) => new(Ft8CallsignPacker.Pack28(mycall), Ft8CallsignPacker.Pack28(hiscall));

    [Theory(DisplayName = "FR-182: from the engaged partner means addressed to our call, second call the partner's")]
    [InlineData("Q1ABC Q2DEF -05", true)]
    [InlineData("Q1ABC <Q2DEF> RR73", true)]
    [InlineData("Q2DEF Q1ABC -05", false)]
    [InlineData("Q1ABC Q3GHI -05", false)]
    [InlineData("Q3GHI Q2DEF -05", false)]
    [InlineData("CQ Q2DEF JO22", false)]
    [InlineData("Q1ABC <...> -05", false)]
    public void FromPartner(string message, bool expected)
    {
        Ft8Decoder.IsFromEngagedPartner(message, Engaged("Q1ABC", "Q2DEF")).Should().Be(expected);
        Ft8Decoder.IsFromEngagedPartner(message, null).Should().BeFalse("idle or calling CQ: no partner");
    }

    [Fact(DisplayName = "FR-182: engaged, a partner row that fails the live test is published unmarked, marked for the QSO; idle it is hidden")]
    public async Task Engaged_PartnerRow_IsPublished()
    {
        foreach (bool engaged in new[] { true, false })
        {
            var (d, fake, log) = Build();
            if (engaged) d.SetApConstraints(Engaged("Q1ABC", "Q2DEF"));
            fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22"), Ordinary("CQ Q2DEF JO33")]);   // both calls heard: the gate passes, the pair was never seen
            await d.DecodeAsync(Pcm(), T0, null);
            fake.Cycles.Enqueue([Osd("Q1ABC Q2DEF R-12")]);

            var rows = await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);

            if (engaged)
            {
                rows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.OsdInQso && r.OsdActionable && !r.OsdUnconfirmed);
                log.LastLean.Should().Contain(" osd_act=1 osd_unconfirmed=0 osd_qso=1");
            }
            else
            {
                rows.Should().BeEmpty();
                log.LastLean.Should().Contain(" osd_act=0 osd_unconfirmed=1 osd_qso=0");
            }
        }
    }

    [Fact(DisplayName = "FR-182: engaged, the partner's row skips the heard-earlier gate although our call was never heard; every other never-heard row is still refused")]
    public async Task Engaged_PartnerRow_SkipsTheSeenGate()
    {
        var (d, fake, log) = Build(show: true);   // shown: a refusal below is the gate's, not the live test's
        d.SetApConstraints(Engaged("Q1ABC", "Q2DEF"));
        fake.Cycles.Enqueue(
        [
            Osd("Q1ABC Q2DEF R-12"),   // ours, from the partner: nothing has been heard at all
            Osd("Q1ABC Q3GHI -05"),    // to us, another station
            Osd("Q2DEF Q1ABC -05"),    // the two calls the other way round
            Osd("CQ Q2DEF JO33"),      // the partner calling CQ
        ]);

        var rows = await d.DecodeAsync(Pcm(), T0, null);

        rows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.Message == "Q1ABC Q2DEF R-12" && r.OsdInQso && r.OsdActionable);
        log.LastLean.Should().Contain(" published=1 osd_gated_out=3 osd_act=1 osd_unconfirmed=0 osd_qso=1");
    }

    [Theory(DisplayName = "FR-180: with no ordered-statistics row, the published rows are the same whatever the show setting, and carry no new field")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoOsdRows_Unchanged(bool show)
    {
        var (d, fake, _) = Build(show);
        d.SetOsdRescue(false);
        fake.Cycles.Enqueue([Ordinary("CQ Q1ABC JO22"), Ordinary("Q1ABC Q2DEF -05")]);

        var rows = await d.DecodeAsync(Pcm(), T0, null);

        rows.Select(r => r.Message).Should().Equal("CQ Q1ABC JO22", "Q1ABC Q2DEF -05");
        rows.Should().OnlyContain(r => !r.OsdRescued && !r.OsdActionable && !r.OsdUnconfirmed);
        System.Text.Json.JsonSerializer.Serialize(rows[0]).Should().NotContain("Osd");
    }
}
