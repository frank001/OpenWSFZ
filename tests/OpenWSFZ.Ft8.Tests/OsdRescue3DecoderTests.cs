using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// OSD-RESCUE3 (FR-185, FR-186), the managed side against a fake native layer: what is requested, and that an order-3 row is gated, hidden, marked and made
/// actionable exactly as an order-2 row. Q-prefix calls only (NFR-021); no delay.
/// </summary>
public sealed class OsdRescue3DecoderTests
{
    private static readonly DateTime T0 = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    private static (Ft8Decoder, PathLogDecoderTests.Fake) Build(bool rescue = true, bool order3 = true, bool show = false)
    {
        var fake = new PathLogDecoderTests.Fake();
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: fake);
        d.SetOsdRescue(rescue);
        d.SetOsdRescueOrder3(order3);
        d.SetOsdShowUnconfirmed(show);
        return (d, fake);
    }

    [Theory(DisplayName = "FR-185: order 3 is requested only when its setting and the rescue's are both on")]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task Requested_OnlyWithTheRescue(bool rescue, bool order3, bool expected)
    {
        var (d, fake) = Build(rescue, order3);

        await d.DecodeAsync(PathLogDecoderTests.Pcm(), T0, null);

        fake.Requests.Should().ContainSingle().Which.OsdRescueOrder3.Should().Be(expected);
    }

    [Fact(DisplayName = "FR-185: the setting is off until it is set")]
    public async Task OffByDefault()
    {
        var fake = new PathLogDecoderTests.Fake();
        var d = new Ft8Decoder(new FakeClock(T0), null, interop: fake);
        d.SetOsdRescue(true);

        await d.DecodeAsync(PathLogDecoderTests.Pcm(), T0, null);

        d.OsdRescueOrder3.Should().BeFalse();
        fake.Requests.Should().ContainSingle().Which.OsdRescueOrder3.Should().BeFalse();
    }

    private static async Task<(IReadOnlyList<DecodeResult> Rows, IReadOnlyList<WithheldDecode> Withheld)> Run(byte origin, bool show)
    {
        var (d, fake) = Build(show: show);
        fake.Cycles.Enqueue([new("CQ Q1ABC JO22", LeanTier.A), new("CQ Q2DEF JO33", LeanTier.A)]);
        // Heard calls with a live grid (actionable), heard calls whose pair never occurred (hidden or marked), and calls never heard (gated).
        fake.Cycles.Enqueue([new("CQ Q1ABC JO22", LeanTier.Osd, origin), new("Q1ABC Q2DEF -05", LeanTier.Osd, origin), new("Q9XXX Q9YYY 73", LeanTier.Osd, origin)]);
        await d.DecodeAsync(PathLogDecoderTests.Pcm(), T0, null);
        d.TakeWithheld();
        var rows = await d.DecodeAsync(PathLogDecoderTests.Pcm(), T0.AddSeconds(15), null);
        return (rows, d.TakeWithheld());
    }

    [Theory(DisplayName = "FR-185: an order-3 row passes the same gate and carries the same marks as an order-2 row; only its path name differs")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameGateAndExclusions(bool show)
    {
        var order2 = await Run(LeanOrigin.OsdRescue, show);
        var order3 = await Run(LeanOrigin.OsdRescue3, show);

        order3.Rows.Should().NotBeEmpty().And.OnlyContain(r => r.OsdRescued && r.DecodedBy == DecodePath.OsdRescue3);
        order3.Withheld.Should().NotBeEmpty().And.OnlyContain(w => w.Path == DecodePath.OsdRescue3);
        order3.Rows.Select(r => r with { DecodedBy = DecodePath.OsdRescue }).Should().Equal(order2.Rows);
        order3.Withheld.Select(w => w with { Path = DecodePath.OsdRescue }).Should().Equal(order2.Withheld);
    }
}
