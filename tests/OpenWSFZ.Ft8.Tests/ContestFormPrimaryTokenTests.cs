using FluentAssertions;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// #225 (FR-150), the decoder-side consumers of a decode's text (T5): the primary-callsign token that the region and worked-before lookups use, and the
/// contest-form predicate the daemon's consumers share. The daemon-side parsers are covered in <c>OpenWSFZ.Daemon.Tests/ContestFormConsumerTests</c>.
/// Synthetic Q-prefix calls only (NFR-021).
/// </summary>
public sealed class ContestFormPrimaryTokenTests
{
    [Theory(DisplayName = "FR-150: T5 Ft8Decoder.ExtractPrimaryCallsignToken (region and worked-before lookups) never returns a non-callsign for either form, without throwing")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> -12", null)]               // type 0.1, hash unresolved: the sender is unknown
    [InlineData("Q1ABC RR73; Q2XYZ <Q3FOX> +04", "Q3FOX")]          // type 0.1, hash resolved: the sender is that call
    [InlineData("Q1ABC RR73; Q2XYZ <Q3FOX/P> +04", "Q3FOX")]
    [InlineData("TU; Q1ABC Q2XYZ R 579 0123", "Q2XYZ")]             // type 3: the sender is the second call
    [InlineData("Q1ABC Q2XYZ 579 0123", "Q2XYZ")]
    [InlineData("TU; Q1ABC <...> 579 0123", null)]
    [InlineData("TU; <...> Q2XYZ R 579 0123", "Q2XYZ")]
    public void ExtractPrimaryCallsignToken_ForContestForms(string row, string? expected)
    {
        Ft8Decoder.ExtractPrimaryCallsignToken(row).Should().Be(expected);
        Ft8Decoder.IsContestFormMessage(row).Should().BeTrue();
    }

    [Theory(DisplayName = "FR-150: T5 a text that is not one of the two forms is not a contest form, and ExtractPrimaryCallsignToken is unchanged for it")]
    [InlineData("CQ Q1ABC FN42", "Q1ABC")]
    [InlineData("Q1ABC Q2XYZ R FN42", "Q2XYZ")]
    [InlineData("Q1ABC Q2XYZ RR73", "Q2XYZ")]
    [InlineData("Q1ABC Q2XYZ -07", "Q2XYZ")]
    public void ExtractPrimaryCallsignToken_UnchangedForOtherTexts(string row, string expected)
    {
        Ft8Decoder.IsContestFormMessage(row).Should().BeFalse();
        Ft8Decoder.ExtractPrimaryCallsignToken(row).Should().Be(expected);
    }
}
