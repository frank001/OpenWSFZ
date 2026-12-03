using System.Threading.Channels;
using FluentAssertions;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// decodes-before-slot-end (FR-127): the framer's partial window. Every test feeds a source that ends, so the framer returns by itself and the outputs
/// can be read afterwards: no delay, no polling, no clock race.
/// </summary>
public sealed class CycleFramerPartialTests
{
    private const int SamplesPerCycle = 12_000 * 15;   // 180 000
    private const int Chunk           = 4_096;         // does not divide 156 000: the trigger is overshot
    private const int Trigger13       = 156_000;       // 180 000 - 12 000 x 2.0

    private static readonly DateTime Boundary = new(2026, 12, 3, 15, 30, 0, DateTimeKind.Utc);

    private sealed record Run(
        List<(float[] Pcm, DateTime CycleStart, double? Dial)> Windows,
        List<PartialWindow> Partials,
        int ProviderCalls);

    /// <summary>Runs the framer over <paramref name="cycles"/> cycles of a running-index ramp (sample i holds i+1).</summary>
    private static async Task<Run> RunFramerAsync(
        int cycles, Func<int, (bool Enabled, double AtSeconds)>? provider, bool passPartialOutput = true, double? dial = 7.074)
    {
        var source  = Channel.CreateUnbounded<float[]>();
        var output  = Channel.CreateUnbounded<(float[], DateTime, double?)>();
        var partial = Channel.CreateUnbounded<PartialWindow>();
        int calls   = 0;

        Func<(bool, double)>? wrapped = provider is null ? null : () => provider(calls++);
        var framer = new CycleFramer(source.Reader, new FakeClock(Boundary), dialFreqProvider: () => dial, partialPassProvider: wrapped);

        long next = 0;
        // A fixed clock makes every lazy resync after the first window ask for a correction of up to one chunk: feed generously, assert on the first windows.
        long total = (long)(SamplesPerCycle + Chunk) * cycles;
        while (next < total)
        {
            int take  = (int)Math.Min(Chunk, total - next);
            var chunk = new float[take];
            for (int i = 0; i < take; i++) chunk[i] = next + i + 1;
            await source.Writer.WriteAsync(chunk);
            next += take;
        }
        source.Writer.Complete();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));   // a hang guard, never a wait
        await framer.RunAsync(output.Writer, passPartialOutput ? partial.Writer : null, cts.Token);

        var windows = new List<(float[], DateTime, double?)>();
        while (output.Reader.TryRead(out var w)) windows.Add(w);
        var partials = new List<PartialWindow>();
        while (partial.Reader.TryRead(out var p)) partials.Add(p);
        return new Run(windows, partials, calls);
    }

    [Fact(DisplayName = "FR-127: the partial window holds exactly the trigger count of real samples and zeros after, even when a chunk overshoots")]
    public async Task PartialWindow_IsExactlyTheTriggerLength_ZeroFilled()
    {
        var run = await RunFramerAsync(1, _ => (true, 13.0));

        var p = run.Partials[0];
        p.CapturedSamples.Should().Be(Trigger13);
        CycleFramer.PartialTriggerSamples(13.0).Should().Be(Trigger13);
        p.Pcm.Should().HaveCount(SamplesPerCycle);
        p.Pcm.Take(Trigger13).Select((v, i) => v == i + 1).Should().AllBeEquivalentTo(true, "the head is the real audio, sample for sample");
        p.Pcm.Skip(Trigger13).Should().AllBeEquivalentTo(0f, "everything after the trigger is zero, not the overshoot of the last chunk");

        run.Windows[0].Pcm.Select((v, i) => v == i + 1).Should().AllBeEquivalentTo(true, "the full window is untouched");
        ReferenceEquals(run.Windows[0].Pcm, p.Pcm).Should().BeFalse("the partial window is a copy");
    }

    [Fact(DisplayName = "FR-127: one partial window per window, carrying its cycle start and dial frequency; the provider is read once per window")]
    public async Task PartialWindow_OncePerWindow()
    {
        var run = await RunFramerAsync(3, call => (call % 2 == 0, 13.0), dial: 14.074);

        (run.ProviderCalls - run.Windows.Count).Should().BeInRange(0, 1, "one read per window started");
        var completed = run.Windows.Select(w => w.CycleStart).ToList();
        run.Partials.Select(p => p.CycleStart).Where(completed.Contains).Should().Equal(completed.Where((_, i) => i % 2 == 0));
        run.Partials.Should().OnlyContain(p => p.DialFrequencyMHz == 14.074);
    }

    [Fact(DisplayName = "FR-127: nothing is emitted with the setting off, no provider or no partial output, and the full windows are the same")]
    public async Task NoPartialWindow_WhenOff()
    {
        var off = await RunFramerAsync(2, _ => (false, 13.0));
        var on  = await RunFramerAsync(2, _ => (true, 13.0));

        off.Partials.Should().BeEmpty("disabled");
        (await RunFramerAsync(2, provider: null)).Partials.Should().BeEmpty("no provider");
        (await RunFramerAsync(2, _ => (true, 13.0), passPartialOutput: false)).Partials.Should().BeEmpty("no partial output");

        off.Windows.Select(w => w.CycleStart).Should().Equal(on.Windows.Select(w => w.CycleStart));
        for (int i = 0; i < off.Windows.Count; i++)
            off.Windows[i].Pcm.Should().Equal(on.Windows[i].Pcm, "a partial window changes nothing about the full windows");
    }

    [Theory(DisplayName = "FR-127: the cut is clamped to 12.0 to 14.5 seconds of audio")]
    [InlineData(13.0, 156_000)]
    [InlineData(12.0, 144_000)]
    [InlineData(14.5, 174_000)]
    [InlineData(0.0, 144_000)]
    [InlineData(20.0, 174_000)]
    [InlineData(double.NaN, 156_000)]
    public void Trigger_IsClamped(double atSeconds, int expected)
        => CycleFramer.PartialTriggerSamples(atSeconds).Should().Be(expected);
}
