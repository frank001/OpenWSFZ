using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// decodes-before-slot-end (FR-131): <see cref="Ft8Decoder.DecodePartialAsync"/>. The managed cases run against a recording fake; the identity cases run
/// the REAL native library and compare the full-window staged decode with and without a partial pass before it (batches, native state image, cross-cycle
/// store), with a positive control that shows the comparison can fail when the state is not restored. NFR-021: Q-prefix content only.
/// </summary>
public sealed class PartialPassDecoderTests
{
    private static readonly DateTime T0 = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    private const int Captured = 156_000;   // 13.0 s

    // ── Fake: what the entry asks the native side to do ───────────────────────

    private class Recording : IFt8NativeInterop
    {
        public List<string> Calls { get; } = [];
        public LeanCycleParams? Request { get; private set; }
        public float[]? Input { get; private set; }
        public Exception? Throw { get; init; }
        public Ft8NativeResult[] Results { get; init; } = [];
        public int Error { get; init; }

        public int HashStateSize() => 4;
        public void HashStateSave(byte[] buffer) => Calls.Add("save");
        public void HashStateRestore(byte[] buffer) => Calls.Add("restore");
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request)
        {
            Calls.Add("decode");
            Request = request;
            Input = pcm;
            if (Throw is not null) throw Throw;
            return new LeanCycleOutcome(Results, LeanCycleStats.None(Error));
        }
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0) => DecodeLeanCycle(pcm, request);
        public LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections)
            => throw new NotSupportedException("The partial pass has no extra round.");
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
    }

    /// <summary>A zero-filled partial window of a constant-amplitude square wave.</summary>
    private static float[] SquareWindow(int captured, float amplitude)
    {
        var pcm = new float[180_000];
        for (int i = 0; i < captured; i++) pcm[i] = (i & 1) == 0 ? amplitude : -amplitude;
        return pcm;
    }

    [Fact(DisplayName = "FR-131: the partial pass asks for round 0 only, with no residual, inside a state save and restore, and writes no cycle log line")]
    public async Task Partial_RequestsRoundZeroOnly()
    {
        var log = new Lines();
        var fake = new Recording { Results = [new Ft8NativeResult { Message = "CQ Q1ABC JO22", FreqHz = 900, Snr = -7, Dt = 0.2f }] };
        var d = new Ft8Decoder(new FakeClock(T0), log, interop: fake);
        d.SetCrossCyclePrior(true);

        var result = await d.DecodePartialAsync(SquareWindow(Captured, 0.01f), Captured, T0, "20m", 1500);

        fake.Calls.Should().Equal("save", "decode", "restore");
        var q = fake.Request!.Value;
        q.Rounds.Should().BeFalse();
        q.WantResidual.Should().BeFalse();
        q.BudgetMs.Should().Be(1500);
        q.NoTierB.Should().BeFalse("effort normal");
        result.Failed.Should().BeFalse();
        var row = result.Rows.Should().ContainSingle().Which;
        (row.Message, row.Snr, row.FreqHz, row.Time, row.Band).Should().Be(("CQ Q1ABC JO22", -7, 900, "12:00:00", "20m"));
        d.CrossCyclePriorStoreCount.Should().Be(0);
        log.All.Should().NotContain(l => l.Contains("lean:") || l.Contains("decode(s) found"));
    }

    [Theory(DisplayName = "FR-168: the partial pass carries the start-cut retry when set, whatever the effort")]
    [InlineData(false, DecoderEffort.Normal)]
    [InlineData(true,  DecoderEffort.Normal)]
    [InlineData(true,  DecoderEffort.Fast)]
    public async Task Partial_CarriesTheStartCutRetry(bool enabled, DecoderEffort effort)
    {
        var fake = new Recording();
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: fake);
        d.SetStartCutRetry(enabled);
        d.SetEffort(effort);

        await d.DecodePartialAsync(SquareWindow(Captured, 0.01f), Captured, T0, null, 1000);

        fake.Request!.Value.StartRetry.Should().Be(enabled);
    }

    [Fact(DisplayName = "FR-131: the input level is that of the captured samples only, and the tail stays zero")]
    public async Task Partial_NormalisesByTheCapturedSamples()
    {
        var fake = new Recording();
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: fake);
        var pcm = SquareWindow(Captured, 0.01f);

        await d.DecodePartialAsync(pcm, Captured, T0, null, 1000);

        fake.Input!.Take(Captured).Select(Math.Abs).Should().OnlyContain(v => Math.Abs(v - 0.20f) < 1e-4f, "the captured audio enters at the full window's target level");
        fake.Input!.Skip(Captured).Should().OnlyContain(v => v == 0f);
        pcm[0].Should().Be(0.01f, "the caller's buffer is not touched");
    }

    [Fact(DisplayName = "FR-131: effort fast gives no tier B; a throwing native call still restores the state")]
    public async Task Partial_RestoresWhenTheCallThrows()
    {
        var fake = new Recording { Throw = new InvalidOperationException("boom") };
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: fake);
        d.SetEffort(DecoderEffort.Fast);

        var act = () => d.DecodePartialAsync(SquareWindow(Captured, 0.01f), Captured, T0, null, 1000);

        await act.Should().ThrowAsync<InvalidOperationException>();
        fake.Calls.Should().Equal("save", "decode", "restore");
        fake.Request!.Value.NoTierB.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-131: silent captured audio is not decoded")]
    public async Task Partial_SkipsSilence()
    {
        var fake = new Recording();
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: fake);

        (await d.DecodePartialAsync(new float[180_000], Captured, T0, null, 1000)).Rows.Should().BeEmpty();

        fake.Calls.Should().BeEmpty();
    }

    // ── Real library: the full window is the same with and without the pass ────

    /// <summary>The real library, forwarding what a lean cycle uses; <see cref="Restore"/> false leaves the partial pass's state in place (the positive control).</summary>
    private sealed class Real : IFt8NativeInterop
    {
        public bool Restore { get; init; } = true;
        public int HashStateSize() => Ft8LibInterop.HashStateSize();
        public void HashStateSave(byte[] buffer) => Ft8LibInterop.HashStateSave(buffer);
        public void HashStateRestore(byte[] buffer) { if (Restore) Ft8LibInterop.HashStateRestore(buffer); }
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request) => Ft8LibInterop.DecodeLeanCycle(pcm, request);
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0) => Ft8LibInterop.DecodeLeanCycle(pcm, request, onRound0);
        public LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections)
            => Ft8LibInterop.DecodeLeanXcRound(pcm, request, residual, detections);
        public void LeanShutdown() { }
        public int GetHashTableRejectCount() => Ft8LibInterop.GetHashTableRejectCount();
        public int GetH12DisplayingCount() => 0;
        public int GetH12AmbiguousCount() => 0;
        public int GetH12DivergentCount() => 0;
        public int GetH12SuppressedCount() => 0;
        public void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax) { }
        public (float DeltaFreqHz, float DeltaTimeS, float SyncScore, int CoarseDtSamp, int FineDtSamp) RefineCandidate(float[] pcm, int coarseFreqHz, float coarseTimeOffsetS)
            => throw new NotSupportedException();
        public float[] CoherentLlrAt(float[] pcm, float freqHz, float timeOffsetS) => throw new NotSupportedException();
        public byte[] EncodeMessage(string message) { var t = new byte[79]; Ft8LibInterop.EncodeMessage(message, t); return t; }
        public (float[] Re, float[] Im) SubfeasComputeAnalytic(float[] pcm) => throw new NotSupportedException();
        public (int ReturnCode, float[] Shat) SubfeasFitSignal(float[] xARe, float[] xAIm, byte[] tones, float decodedDtS, float decodedFreqHz, IntPtr cancelFlag)
            => throw new NotSupportedException();
    }

    private static byte[] SaveState()
    {
        var image = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.HashStateSave(image);
        return image;
    }

    private static float[] Cut(float[] full)
    {
        var cut = new float[180_000];
        Array.Copy(full, cut, Captured);
        return cut;
    }

    private sealed record FullRun(List<string> Rows, byte[] State, List<string> Store, int StoreCount, int PartialRows);

    /// <summary>From <paramref name="start"/>: optionally one partial pass on <paramref name="partialAudio"/>, then the full-window staged decode.</summary>
    private static async Task<FullRun> RunAsync(byte[] start, float[] full, float[]? partialAudio, bool restore = true)
    {
        Ft8LibInterop.HashStateRestore(start);
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: new Real { Restore = restore });
        d.SetCrossCyclePrior(true);
        d.SetLeanThreads(4);

        int partialRows = 0;
        if (partialAudio is not null)
            partialRows = (await d.DecodePartialAsync(partialAudio, Captured, T0, null, 10_000)).Rows.Count;

        var rows = new List<string>();
        await d.DecodeStagedAsync(full, T0, null, (batch, results) =>
        {
            rows.AddRange(results.Select(r => $"b{batch} '{r.Message}' snr={r.Snr} dt={r.Dt} f={r.FreqHz}"));
            return Task.CompletedTask;
        });

        var store = (CrossCyclePriorStore)typeof(Ft8Decoder).GetField("_crossCycleStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(d)!;
        return new FullRun(rows, SaveState(), store.CurrentCycleDecodes().Select(x => x.ToString()!).ToList(), d.CrossCyclePriorStoreCount, partialRows);
    }

    [Fact(DisplayName = "FR-131: the full-window batches, the native state and the cross-cycle store are identical with and without a partial pass first")]
    public async Task FullWindow_IsIdentical_WithAndWithoutThePartialPass()
    {
        float[] full = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);   // a strong signal and one only a later round finds
        byte[] start = SaveState();
        try
        {
            var without = await RunAsync(start, full, partialAudio: null);
            var with    = await RunAsync(start, full, Cut(full));

            with.PartialRows.Should().BeGreaterThan(0, "the partial pass must have decoded something for this to test anything");
            without.Rows.Should().NotBeEmpty();
            with.Rows.Should().Equal(without.Rows);
            with.State.Should().Equal(without.State);
            with.Store.Should().Equal(without.Store);
            with.StoreCount.Should().Be(without.StoreCount);

            var unrestored = await RunAsync(start, full, Cut(full), restore: false);
            unrestored.State.Should().NotEqual(without.State, "positive control: with the restore disabled the state comparison fails");
        }
        finally
        {
            Ft8LibInterop.HashStateRestore(start);
        }
    }

    [Fact(DisplayName = "FR-131: positive control with a hashed call: a callsign only the partial audio announced does not resolve in the full window, and does if the restore is disabled")]
    public async Task HashedCall_LearnedByThePartialPass_IsForgotten()
    {
        const string nonstandard = "Q0PARTPS";   // fictional, used by this test only
        float[] announce  = Type4Cq(nonstandard, 1000.0);
        float[] reference = Encoded($"Q1TST {nonstandard} JO33", 1000.0);
        byte[] start = SaveState();
        try
        {
            var restored   = await RunAsync(start, reference, Cut(announce));
            var unrestored = await RunAsync(start, reference, Cut(announce), restore: false);

            restored.PartialRows.Should().BeGreaterThan(0);
            restored.Rows.Should().Contain(r => r.Contains("<...>")).And.NotContain(r => r.Contains(nonstandard));
            unrestored.Rows.Should().Contain(r => r.Contains(nonstandard));
        }
        finally
        {
            Ft8LibInterop.HashStateRestore(start);
        }
    }

    private static float[] Type4Cq(string call, double freqHz)
    {
        byte[] cw = TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(TestFt8Encoder.PackType4CqAnnounce(call)));
        return TestFt8Encoder.SymbolsToPcm(TestFt8Encoder.BitsToSymbols(cw), freqHz);
    }

    private static float[] Encoded(string message, double freqHz)
    {
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(message, tones);
        return TestFt8Encoder.SymbolsToPcm(tones.Select(t => (int)t).ToArray(), freqHz);
    }
}
