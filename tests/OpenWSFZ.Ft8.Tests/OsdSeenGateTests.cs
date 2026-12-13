using FluentAssertions;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>OSD-RESCUE (FR-172): the gate on its own. Q-prefix calls only (NFR-021); the clock is an argument, so no delay anywhere.</summary>
public sealed class OsdSeenGateTests
{
    private static readonly DateTime T0 = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    [Theory(DisplayName = "FR-172: the callsign fields are the ones the desk gate measured")]
    [InlineData("CQ Q1ABC JO22", "Q1ABC", false)]
    [InlineData("CQ DX Q1ABC JO22", "Q1ABC", false)]
    [InlineData("CQ POTA Q1ABC", "Q1ABC", false)]
    [InlineData("CQ 275 Q1ABC JO22", "Q1ABC", false)]
    [InlineData("QRZ Q1ABC", "Q1ABC", false)]
    [InlineData("Q1ABC Q2DEF -12", "Q1ABC,Q2DEF", false)]
    [InlineData("<Q1ABC> Q2DEF RR73", "Q1ABC,Q2DEF", false)]
    [InlineData("TU; Q1ABC Q2DEF 599 NH", "Q1ABC,Q2DEF", false)]
    [InlineData("Q1ABC RR73; Q2DEF <Q3GHI> -10", "Q1ABC,Q2DEF,Q3GHI", false)]
    [InlineData("<...> Q2DEF RR73", "Q2DEF", true)]
    [InlineData("Q1ABC RR73; Q2DEF <...> -10", "Q1ABC,Q2DEF", true)]
    [InlineData("", "", false)]
    public void Fields(string message, string calls, bool hashed)
    {
        var got = OsdSeenGate.Fields(message);
        got.Calls.Should().Equal(calls.Length == 0 ? [] : calls.Split(','));
        got.Hashed.Should().Be(hashed);
    }

    [Fact(DisplayName = "FR-172: every call must have been heard before this cycle and at most 60 minutes ago; no pair is needed")]
    public void Passes_Rules()
    {
        var gate = new OsdSeenGate();
        gate.Record(["CQ Q1ABC JO22"], T0);
        gate.Record(["CQ Q2DEF JO33"], T0.AddMinutes(1));

        gate.Passes("Q1ABC Q2DEF -05", T0.AddMinutes(2)).Should().BeTrue("both heard, never together");
        gate.Passes("Q1ABC Q3GHI -05", T0.AddMinutes(2)).Should().BeFalse("never heard");
        gate.Passes("CQ Q2DEF JO33", T0.AddMinutes(1)).Should().BeFalse("heard only in the same cycle");
        gate.Passes("CQ Q1ABC JO22", T0.AddMinutes(60)).Should().BeTrue("exactly 60 minutes");
        gate.Passes("CQ Q1ABC JO22", T0.AddMinutes(60).AddSeconds(15)).Should().BeFalse("older than 60 minutes");
        gate.Passes("<...> Q1ABC RR73", T0.AddMinutes(2)).Should().BeFalse("a hashed field");
        gate.Passes("", T0.AddMinutes(2)).Should().BeFalse("no callsign field");
    }

    [Fact(DisplayName = "FR-172: an old entry is dropped, and a call heard again is fresh again")]
    public void Entries_ExpireAndRefresh()
    {
        var gate = new OsdSeenGate();
        gate.Record(["CQ Q1ABC JO22"], T0);
        gate.Record(["CQ Q2DEF JO33"], T0.AddMinutes(90));

        gate.Passes("CQ Q1ABC JO22", T0.AddMinutes(30)).Should().BeFalse("dropped when the newer record pruned it");
        gate.Record(["CQ Q1ABC JO22"], T0.AddMinutes(91));
        gate.Passes("CQ Q1ABC JO22", T0.AddMinutes(92)).Should().BeTrue();
    }
}
