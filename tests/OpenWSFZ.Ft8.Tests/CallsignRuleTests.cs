using FluentAssertions;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>The one base-callsign rule and the CQ caller (FR-142; spec T2, T4). Q-prefix calls only (NFR-021).</summary>
public sealed class CallsignRuleTests
{
    [Theory(DisplayName = "FR-142: T2: the base callsign is the half that parses, preferring the left")]
    [InlineData("Q1ABC",     "Q1ABC")]
    [InlineData("Q1ABC/P",   "Q1ABC")]
    [InlineData("QA4/Q1ABC", "Q1ABC")]
    [InlineData("Q1ABC/QA4", "Q1ABC")]
    [InlineData("XX/YY",     "XX")]
    [InlineData("A/B/C",     "A")]
    public void BaseCallsign(string token, string expected)
        => Ft8Decoder.BaseCallsign(token).Should().Be(expected);

    [Theory(DisplayName = "FR-142: T4: the caller of a CQ is the callsign, not the modifier")]
    [InlineData("CQ POTA Q1ABC")]
    [InlineData("CQ 123 Q1ABC")]
    [InlineData("CQ Q1ABC FN42")]
    [InlineData("CQ DX Q1ABC")]
    [InlineData("CQ POTA Q1ABC FN42")]
    [InlineData("CQ QA4/Q1ABC")]
    public void CqCaller(string message)
        => Ft8Decoder.ExtractPrimaryCallsignToken(message).Should().Be("Q1ABC");
}
