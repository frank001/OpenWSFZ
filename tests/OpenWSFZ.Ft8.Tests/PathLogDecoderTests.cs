using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// PATH-LOG (FR-183, FR-184), the managed side against a fake native layer: path names by tier and origin, rounds, the partial pass, and the separate route of the
/// withheld rows. Q-prefix calls only (NFR-021); no delay.
/// </summary>
public sealed class PathLogDecoderTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    internal sealed record Row(string Message, byte Tier, byte Origin = LeanOrigin.None, byte Round = 0);

    internal sealed class Fake : IFt8NativeInterop
    {
        public Queue<Row[]> Cycles { get; } = new();
        public List<LeanCycleParams> Requests { get; } = [];

        public int HashStateSize() => 4;
        public void HashStateSave(byte[] buffer) { }
        public void HashStateRestore(byte[] buffer) { }

        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request)
        {
            Requests.Add(request);
            var rows = Cycles.Count > 0 ? Cycles.Dequeue() : [];
            return new LeanCycleOutcome(
                rows.Select((r, i) => new Ft8NativeResult { Message = r.Message, FreqHz = 1000 + i * 50, Snr = -12, Dt = 0.2f }).ToArray(), LeanCycleStats.None())
            {
                Tiers = rows.Select(r => r.Tier).ToArray(), Rounds = rows.Select(r => r.Round).ToArray(), Origins = rows.Select(r => r.Origin).ToArray(),
            };
        }

        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0)
        {
            var o = DecodeLeanCycle(pcm, request);
            if (onRound0 is not null)
            {
                int n0 = o.Rounds.Count(r => r == 0);
                onRound0(new LeanRound0(o.Results[..n0], o.Tiers[..n0]) { Origins = o.Origins[..n0] });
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

    internal static float[] Pcm()
    {
        var pcm = new float[180_000];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (i & 1) == 0 ? 0.01f : -0.01f;
        return pcm;
    }

    private static (Ft8Decoder, Fake) Build(bool show = false)
    {
        var fake = new Fake();
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: fake);
        d.SetOsdRescue(true);
        d.SetOsdShowUnconfirmed(show);
        return (d, fake);
    }

    [Theory(DisplayName = "FR-183: the path name follows tier, origin and the template override")]
    [InlineData(LeanTier.A, LeanOrigin.None, null, DecodePath.A)]
    [InlineData(LeanTier.A, LeanOrigin.StartCut, null, DecodePath.StartCut)]
    [InlineData(LeanTier.B, LeanOrigin.None, null, DecodePath.B)]
    [InlineData(LeanTier.CqAp, LeanOrigin.None, null, DecodePath.CqAp)]
    [InlineData(LeanTier.Qso, LeanOrigin.None, null, DecodePath.QsoAp)]
    [InlineData(LeanTier.Osd, LeanOrigin.OsdRescue, null, DecodePath.OsdRescue)]
    [InlineData(LeanTier.Osd, LeanOrigin.OsdWeak, null, DecodePath.OsdWeak)]
    [InlineData(LeanTier.Osd, LeanOrigin.OsdRescue3, null, DecodePath.OsdRescue3)]
    [InlineData(LeanTier.Osd, LeanOrigin.None, null, DecodePath.Unknown)]
    [InlineData(LeanTier.A, LeanOrigin.None, Ft8Decoder.PathTemplate, DecodePath.Template)]
    public void PathNames(byte tier, byte origin, int? pathOverride, DecodePath expected)
        => Ft8Decoder.PathOf(tier, origin, pathOverride).Should().Be(expected);

    [Fact(DisplayName = "FR-183: rows carry path and round; a later round is named; the partial pass marks its rows and has no round")]
    public async Task RowsCarryPathAndRound()
    {
        var (d, fake) = Build();
        fake.Cycles.Enqueue([new("CQ Q1ABC JO22", LeanTier.B), new("CQ Q2DEF JO33", LeanTier.CqAp), new("Q1ABC Q2DEF -05", LeanTier.Qso, Round: 2)]);
        fake.Cycles.Enqueue([new("CQ Q3GHI JO44", LeanTier.A, LeanOrigin.StartCut)]);

        var rows = await d.DecodeAsync(Pcm(), T0, null);
        var partial = await d.DecodePartialAsync(Pcm(), 156_000, T0.AddSeconds(15), null, 1000);

        rows.Select(r => (r.DecodedBy, r.DecodeRound, r.PartialPass)).Should().Equal(
            (DecodePath.B, (int?)0, false), (DecodePath.CqAp, (int?)0, false), (DecodePath.QsoAp, (int?)2, false));
        partial.Rows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.DecodedBy == DecodePath.StartCut && r.DecodeRound == null && r.PartialPass);
        fake.Requests.Should().OnlyContain(r => r.WantOrigin);
    }

    private static async Task<IReadOnlyList<DecodeResult>> HeardThen(Ft8Decoder d, Fake fake, params Row[] second)
    {
        fake.Cycles.Enqueue([new("CQ Q1ABC JO22", LeanTier.A), new("CQ Q2DEF JO33", LeanTier.A)]);
        fake.Cycles.Enqueue(second);
        await d.DecodeAsync(Pcm(), T0, null);
        d.TakeWithheld().Should().BeEmpty();
        return await d.DecodeAsync(Pcm(), T0.AddSeconds(15), null);
    }

    [Fact(DisplayName = "FR-183: a hidden and a gated row leave on their own route, are on no result list, and are taken once")]
    public async Task Withheld_HiddenAndGated()
    {
        var (d, fake) = Build();

        // Q1ABC/Q2DEF are heard but the pair never occurred: hidden. Q9XXX was never heard: gated.
        var rows = await HeardThen(d, fake, new Row("Q1ABC Q2DEF -05", LeanTier.Osd, LeanOrigin.OsdRescue), new Row("Q9XXX Q9YYY 73", LeanTier.Osd, LeanOrigin.OsdWeak));

        rows.Should().BeEmpty();
        d.TakeWithheld().Should().Equal(
            new WithheldDecode("12:00:15", -12, 0.2, 1000, DecodePath.OsdRescue, 0, DecodeWithheldReason.Hidden),
            new WithheldDecode("12:00:15", -12, 0.2, 1050, DecodePath.OsdWeak, 0, DecodeWithheldReason.Gated));
        d.TakeWithheld().Should().BeEmpty("taken once");
    }

    [Fact(DisplayName = "FR-183: with the show setting on, the same row is shown marked unconfirmed and nothing is withheld")]
    public async Task Withheld_ShownWhenAsked()
    {
        var (d, fake) = Build(show: true);

        var rows = await HeardThen(d, fake, new Row("Q1ABC Q2DEF -05", LeanTier.Osd, LeanOrigin.OsdRescue));

        rows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.OsdUnconfirmed && r.DecodedBy == DecodePath.OsdRescue && r.DecodeRound == 0);
        d.TakeWithheld().Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-183: a cycle whose only OSD row is withheld publishes no OSD batch, and still has its record")]
    public async Task Withheld_NoBatchButARecord()
    {
        var (d, fake) = Build();
        fake.Cycles.Enqueue([new("Q9XXX Q9YYY 73", LeanTier.Osd, LeanOrigin.OsdWeak)]);
        var batches = new List<(int Number, int Count)>();

        await d.DecodeStagedAsync(Pcm(), T0, null, (n, b) => { batches.Add((n, b.Count)); return Task.CompletedTask; });

        batches.Should().Equal((1, 0));
        d.TakeWithheld().Should().ContainSingle().Which.Reason.Should().Be(DecodeWithheldReason.Gated);
    }
}
